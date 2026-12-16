// Node.js-specific helpers for downloading and extracting npm packages.
// For browser-safe registry types and fetch functions, use ./npm-registry.js
import { createHash } from "crypto";
import { extract as tarX } from "tar";
import type { Hash } from "../install/spec.js";
import { fetchPackageManifest, NpmRegistryError, type NpmPackageVersion } from "./npm-registry.js";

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
  const readChunk = async () => {
    const chunk = await reader.read();
    if (!chunk.done) {
      hash.update(chunk.value);
    }
    return chunk;
  };
  const input = (async function* () {
    for (let chunk = await readChunk(); !chunk.done; chunk = await readChunk()) {
      yield chunk.value;
    }
  })();

  try {
    await tarX({ input, strip: 1, cwd: dest });

    // The extractor can stop at the end of the archive before reading the whole response.
    let chunk = await readChunk();
    while (!chunk.done) {
      chunk = await readChunk();
    }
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
