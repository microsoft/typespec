// cspell:ignore ustar
// Minimal tar reader/extractor used to unpack npm package tarballs.
// Supports ustar, pax extended headers and GNU long names. Only regular files and directories are
// extracted; links and other special entries are ignored. Entries with paths that would escape the
// destination are rejected.
import { mkdir, writeFile } from "fs/promises";
import { isAbsolute, join, relative, resolve, sep } from "path";
import { promisify } from "util";
import { gunzip } from "zlib";

const BLOCK_SIZE = 512;
const MAX_DECOMPRESSED_SIZE = 128 * 1024 * 1024;
const MAX_DECOMPRESSION_RATIO = 1000;
const decoder = new TextDecoder();

export interface TarEntry {
  readonly path: string;
  readonly type: "file" | "directory" | "other";
  readonly mode: number;
  readonly content: Uint8Array;
}

export interface ExtractTarballOptions {
  /** Number of leading path segments to remove from each entry. */
  readonly strip?: number;
}

/**
 * Extract a gzipped tarball into the `dest` directory.
 */
export async function extractTarball(
  gzipped: Uint8Array,
  dest: string,
  options: ExtractTarballOptions = {},
): Promise<void> {
  const maxOutputLength = Math.max(
    1,
    Math.min(MAX_DECOMPRESSED_SIZE, gzipped.byteLength * MAX_DECOMPRESSION_RATIO),
  );
  let data: Buffer;
  try {
    data = await promisify(gunzip)(gzipped, { maxOutputLength });
  } catch (error) {
    if (error instanceof RangeError && "code" in error && error.code === "ERR_BUFFER_TOO_LARGE") {
      throw new Error(
        `Tar archive exceeds the maximum decompressed size of ${maxOutputLength} bytes.`,
        {
          cause: error,
        },
      );
    }
    throw error;
  }
  if (data.length < BLOCK_SIZE) {
    throw new Error("Tar archive is too short to contain a header.");
  }
  const root = resolve(dest);
  const strip = options.strip ?? 0;
  const createdDirs = new Set<string>();
  const ensureDir = async (dir: string) => {
    if (!createdDirs.has(dir)) {
      await mkdir(dir, { recursive: true });
      createdDirs.add(dir);
    }
  };

  await ensureDir(root);
  for (const entry of readTarEntries(data)) {
    if (entry.type === "other") continue;
    const target = resolveEntryPath(root, entry.path, strip);
    if (target === undefined) continue;

    if (entry.type === "directory") {
      await ensureDir(target);
    } else {
      await ensureDir(resolve(target, ".."));
      await writeFile(target, entry.content, { mode: entry.mode & 0o111 ? 0o755 : 0o644 });
    }
  }
}

/** Resolve the entry path inside root, or undefined if the entry is entirely stripped away. */
function resolveEntryPath(root: string, entryPath: string, strip: number): string | undefined {
  const segments = entryPath.split(/[/\\]/).filter((x) => x !== "" && x !== ".");
  if (/^[/\\]/.test(entryPath) || /^[a-zA-Z]:/.test(entryPath) || segments.includes("..")) {
    throw unsafeEntryError(entryPath);
  }
  const stripped = segments.slice(strip);
  if (stripped.length === 0) return undefined;
  const target = join(root, ...stripped);
  const rel = relative(root, target);
  if (rel === "" || rel === ".." || rel.startsWith(`..${sep}`) || isAbsolute(rel)) {
    throw unsafeEntryError(entryPath);
  }
  return target;
}

function unsafeEntryError(entryPath: string): Error {
  return new Error(`Tar entry "${entryPath}" points outside the extraction directory.`);
}

/**
 * Iterate over the entries of an uncompressed tar archive.
 */
export function* readTarEntries(data: Uint8Array): Generator<TarEntry> {
  let offset = 0;
  let paxPath: string | undefined;
  let paxSize: number | undefined;
  let longName: string | undefined;
  let hasPaxHeader = false;

  while (offset + BLOCK_SIZE <= data.length) {
    const header = data.subarray(offset, offset + BLOCK_SIZE);
    if (header.every((x) => x === 0)) break;
    validateChecksum(header);

    const typeFlag = String.fromCharCode(header[156]);
    const isMetadata = typeFlag === "x" || typeFlag === "g" || typeFlag === "K" || typeFlag === "L";
    const size = validateSize((isMetadata ? undefined : paxSize) ?? readNumber(header, 124, 12));
    const contentStart = offset + BLOCK_SIZE;
    if (size > data.length - contentStart) {
      throw new Error("Unexpected end of tar archive.");
    }
    const contentEnd = contentStart + size;
    const content = data.subarray(contentStart, contentEnd);
    offset = contentStart + Math.ceil(size / BLOCK_SIZE) * BLOCK_SIZE;

    switch (typeFlag) {
      case "x": {
        // Multiple local PAX headers are interpreted inconsistently by tar readers.
        if (hasPaxHeader) {
          throw new Error("Multiple PAX headers for the same tar entry.");
        }
        hasPaxHeader = true;
        const records = parsePaxRecords(content);
        paxPath = records.path;
        if (records.size === undefined) {
          paxSize = undefined;
        } else {
          if (!/^[0-9]+$/.test(records.size)) {
            throw new Error("Invalid tar entry size.");
          }
          paxSize = validateSize(Number(records.size));
        }
        continue;
      }
      case "g":
      case "K":
        continue;
      case "L":
        longName = readString(content, 0, content.length);
        continue;
    }

    const path = paxPath ?? longName ?? readHeaderPath(header);
    paxPath = undefined;
    paxSize = undefined;
    longName = undefined;
    hasPaxHeader = false;

    yield {
      path,
      type:
        typeFlag === "0" || typeFlag === "\0" || typeFlag === "7"
          ? "file"
          : typeFlag === "5"
            ? "directory"
            : "other",
      mode: readNumber(header, 100, 8),
      content,
    };
  }
}

function validateSize(size: number): number {
  if (!Number.isSafeInteger(size) || size < 0) {
    throw new Error("Invalid tar entry size.");
  }
  return size;
}

function readHeaderPath(header: Uint8Array): string {
  const name = readString(header, 0, 100);
  // Only POSIX ustar uses the prefix field; the GNU format stores other data there.
  const isUstar = readString(header, 257, 6) === "ustar" && header[262] === 0;
  const prefix = isUstar ? readString(header, 345, 155) : "";
  return prefix ? `${prefix}/${name}` : name;
}

function validateChecksum(header: Uint8Array) {
  const expected = readNumber(header, 148, 8);
  let actual = 0;
  for (let i = 0; i < BLOCK_SIZE; i++) {
    actual += i >= 148 && i < 156 ? 0x20 : header[i];
  }
  if (expected !== actual) {
    throw new Error("Invalid tar header checksum.");
  }
}

function readString(buffer: Uint8Array, offset: number, length: number): string {
  const slice = buffer.subarray(offset, offset + length);
  const end = slice.indexOf(0);
  return decoder.decode(end === -1 ? slice : slice.subarray(0, end));
}

function readNumber(buffer: Uint8Array, offset: number, length: number): number {
  if (buffer[offset] & 0x80) {
    // GNU base-256 encoding for large values.
    let value = buffer[offset] & 0x7f;
    for (let i = 1; i < length; i++) {
      value = value * 256 + buffer[offset + i];
    }
    return value;
  }
  const value = readString(buffer, offset, length).trim();
  return value === "" ? 0 : /^[0-7]+$/.test(value) ? parseInt(value, 8) : NaN;
}

function parsePaxRecords(content: Uint8Array): Record<string, string> {
  const records: Record<string, string> = {};
  let offset = 0;
  while (offset < content.length) {
    const space = content.indexOf(0x20, offset);
    if (space === -1) throw new Error("Invalid PAX record length.");
    const lengthText = decoder.decode(content.subarray(offset, space));
    if (!/^[0-9]+$/.test(lengthText)) {
      throw new Error("Invalid PAX record length.");
    }
    const length = Number(lengthText);
    const recordEnd = offset + length;
    if (
      !Number.isSafeInteger(length) ||
      length <= space - offset + 2 ||
      recordEnd > content.length ||
      content[recordEnd - 1] !== 0x0a
    ) {
      throw new Error("Invalid PAX record length.");
    }
    const record = decoder.decode(content.subarray(space + 1, recordEnd - 1));
    const eq = record.indexOf("=");
    if (eq !== -1) {
      records[record.slice(0, eq)] = record.slice(eq + 1);
    }
    offset = recordEnd;
  }
  return records;
}
