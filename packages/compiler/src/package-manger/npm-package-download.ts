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

/**
 * Download and extract the package tarball. When `expectedHash` is provided, the tarball is
 * verified against it before anything is extracted.
 */
export async function downloadAndExtractPackage(
  manifest: NpmPackageVersion,
  dest: string,
  expectedHash?: Hash,
): Promise<ExtractedTarballResult> {
  return downloadAndExtractTarball(manifest.dist.tarball, dest, expectedHash);
}

export interface ExtractedTarballResult {
  readonly dest: string;
  readonly hash: Hash;
}
async function downloadAndExtractTarball(
  url: string,
  dest: string,
  expectedHash?: Hash,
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

  const hashAlgorithm = expectedHash?.algorithm ?? "sha512";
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
  } catch (error) {
    const message = error instanceof Error ? `: ${error.message}` : "";
    let cause: unknown = error;
    try {
      await reader.cancel(error);
    } catch (cancelError) {
      cause = new AggregateError([error, cancelError], "Failed to cancel the tarball response.");
    }
    throw new NpmRegistryError(`Failed to download package from ${url}${message}`, { cause });
  } finally {
    reader.releaseLock();
  }

  const actualHash: Hash = { algorithm: hashAlgorithm, value: hash.digest("hex") };
  if (expectedHash && expectedHash.value !== actualHash.value) {
    throw new NpmRegistryError(
      `Mismatch hash for ${url}. (${hashAlgorithm})\n  Expected: ${expectedHash.value}\n  Actual:   ${actualHash.value}`,
    );
  }

  try {
    await extractTarball(Buffer.concat(chunks, compressedSize), dest, { strip: 1 });
  } catch (error) {
    const message = error instanceof Error ? `: ${error.message}` : "";
    throw new NpmRegistryError(`Failed to extract package from ${url}${message}`, {
      cause: error,
    });
  }

  return { dest, hash: actualHash };
}
