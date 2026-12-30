import semverParse from "semver/functions/parse.js";
import semverSatisfies from "semver/functions/satisfies.js";

export interface PackageManagerConfig {
  /**
   * Node entry point of the package manager, keyed by the semver range of versions it applies to.
   * Mirrors Corepack's `config.json` instead of trusting the `bin` field returned by the registry.
   */
  bin: Record<string, string>;
  commands: {
    install: string[];
  };
}

export type SupportedPackageManager = "npm" | "pnpm";

const SupportedPackageManagersConfig: Record<SupportedPackageManager, PackageManagerConfig> = {
  npm: {
    bin: {
      "*": "bin/npm-cli.js",
    },
    commands: {
      install: ["install"],
    },
  },
  pnpm: {
    bin: {
      "<6.0.0": "bin/pnpm.js",
      "6.x || 7.x || 8.x || 9.x || 10.x": "bin/pnpm.cjs",
      ">=11.0.0": "bin/pnpm.mjs",
    },
    commands: {
      install: ["install"],
    },
  },
  // yarn: {},
} as const;

export function isSupportedPackageManager(value: string): value is SupportedPackageManager {
  return value in SupportedPackageManagersConfig;
}
export function getPackageManagerConfig(name: SupportedPackageManager): PackageManagerConfig {
  return SupportedPackageManagersConfig[name];
}

/** Resolve the Node entry point of the given package manager version. */
export function getPackageManagerBin(
  name: SupportedPackageManager,
  version: string,
): string | undefined {
  const parsed = semverParse(version);
  if (parsed === null) {
    return undefined;
  }
  // Like Corepack, ignore prerelease tags so `11.0.0-rc.0` resolves like `11.0.0`.
  const release = `${parsed.major}.${parsed.minor}.${parsed.patch}`;
  for (const [range, bin] of Object.entries(SupportedPackageManagersConfig[name].bin)) {
    if (semverSatisfies(release, range)) {
      return bin;
    }
  }
  return undefined;
}
