import { expect, it } from "vitest";
import { getPackageManagerBin } from "../../src/install/config.js";

it.each([
  ["5.18.10", "bin/pnpm.js"],
  ["6.0.0-rc.1", "bin/pnpm.cjs"],
  ["10.34.0", "bin/pnpm.cjs"],
  ["11.0.0-rc.0", "bin/pnpm.mjs"],
  ["12.26.0", "bin/pnpm.mjs"],
])("resolves pnpm %s to %s", (version, bin) => {
  expect(getPackageManagerBin("pnpm", version)).toBe(bin);
});
