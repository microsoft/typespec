// Node.js-specific helpers for downloading and extracting npm packages.
// For browser-safe registry types and fetch functions, use ./npm-registry.js
import { createHash } from "crypto";
import type { Hash } from "../install/spec.js";
import { fetchPackageManifest, NpmRegistryError, type NpmPackageVersion } from "./npm-registry.js";
import { extractTarball } from "./tar.js";

const MAX_COMPRESSED_TARBALL_SIZE = 64 * 1024 * 1024;

export async function downloadPackageVersion(
  packageName: string,
  version: string,
  dest: string,
): Promise<ExtractedTarballResult> {
  const manifest = await fetchPackageManifest(packageName, version);
  return downloadAndExtractTarball(manifest.dist.tarball, dest);
}

export async function downloadAndExtractPackage(
  manifest: NpmPackageVersion,
  dest: string,
  hashAlgorithm: string = "sha512",
): Promise<ExtractedTarballResult> {
  return downloadAndExtractTarball(manifest.dist.tarball, dest, hashAlgorithm);
}

export interface ExtractedTarballResult {
  readonly dest: string;
  readonly hash: Hash;
}
async function downloadAndExtractTarball(
  url: string,
  dest: string,
  hashAlgorithm: string = "sha512",
): Promise<ExtractedTarballResult> {
  let res: Response;
  try {
    res = await fetch(url);
  } catch (error) {
    const message = error instanceof Error ? `: ${error.message}` : "";
    throw new NpmRegistryError(`Request to ${url} failed${message}`);
  }
  if (!res.ok) {
    throw new NpmRegistryError(`Request to ${url} failed with status ${res.status}.`);
  }
  if (res.body === null) {
    throw new NpmRegistryError(`Request to ${url} returned an empty response.`);
  }

  const hash = createHash(hashAlgorithm);
  const reader = res.body.getReader();
  const chunks: Uint8Array[] = [];
  let compressedSize = 0;
  try {
    let result = await reader.read();
    while (!result.done) {
      compressedSize += result.value.byteLength;
      if (compressedSize > MAX_COMPRESSED_TARBALL_SIZE) {
        throw new Error(
          `Compressed tarball exceeds the maximum size of ${MAX_COMPRESSED_TARBALL_SIZE} bytes.`,
        );
      }
      chunks.push(result.value);
      hash.update(result.value);
      result = await reader.read();
    }

    await extractTarball(Buffer.concat(chunks, compressedSize), dest, { strip: 1 });
  } catch (error) {
    const message = error instanceof Error ? `: ${error.message}` : "";
    let cause: unknown = error;
    try {
      await reader.cancel(error);
    } catch (cancelError) {
      cause = new AggregateError([error, cancelError], "Failed to cancel the tarball response.");
    }
    throw new NpmRegistryError(`Failed to extract package from ${url}${message}`, { cause });
  } finally {
    reader.releaseLock();
  }

  return { dest, hash: { algorithm: hashAlgorithm, value: hash.digest("hex") } };
}
