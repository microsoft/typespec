import { execFile } from "node:child_process";
import { once } from "node:events";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { createServer } from "node:http";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { promisify } from "node:util";
import { expect, it } from "vitest";

const exec = promisify(execFile);
const script = fileURLToPath(new URL("./Update-TypeSpecNextDependencies.ps1", import.meta.url));
const hasPowerShell = await exec("pwsh", ["-NoProfile", "-Version"]).then(
  () => true,
  () => false,
);

it.runIf(hasPowerShell).each([
  ["^1.2.0", "^1.2.0 || >=1.3.0-0 <1.3.0"],
  ["^1.3.0-dev.0", "^1.3.0-dev.0"],
  ["^1.1.0 <1.2.0", "^1.1.0 <1.2.0 || >=1.3.0-0 <1.3.0"],
])(
  "resolves @next from npm's configured registry with peer range %s",
  async (range, expected) => {
    const dir = await mkdtemp(join(tmpdir(), "typespec-next-"));
    const requests: string[] = [];
    const server = createServer((request, response) => {
      const name = decodeURIComponent(request.url?.slice(1) ?? "");
      requests.push(name);
      if (name !== "@typespec/compiler") {
        response.writeHead(404).end();
        return;
      }

      response.setHeader("Content-Type", "application/json");
      response.end(
        JSON.stringify({
          name,
          "dist-tags": { latest: "1.2.0", next: "1.3.0-dev.1" },
          versions: {
            "1.2.0": { name, version: "1.2.0" },
            "1.3.0-dev.1": { name, version: "1.3.0-dev.1" },
          },
        }),
      );
    });

    try {
      server.listen(0, "127.0.0.1");
      await once(server, "listening");
      const address = server.address();
      if (!address || typeof address === "string") {
        throw new Error("Expected a TCP listener.");
      }
      const npmrc = join(dir, "registry.npmrc");
      const registry = `http://127.0.0.1:${address.port}/`;
      await writeFile(npmrc, `registry=${registry}\n`);
      const manifest = join(dir, "package.json");
      await writeFile(
        manifest,
        JSON.stringify({
          peerDependencies: { "@typespec/compiler": range },
          devDependencies: { "@typespec/compiler": "1.2.0", typescript: "~5.8.2" },
        }),
      );

      await exec("pwsh", ["-NoProfile", "-File", script], {
        cwd: dir,
        env: { ...process.env, NPM_CONFIG_USERCONFIG: npmrc, NPM_CONFIG_FETCH_RETRIES: "0" },
      });

      expect(requests.length).toBeGreaterThan(0);
      expect(requests.every((name) => name === "@typespec/compiler")).toBe(true);
      expect(JSON.parse(await readFile(manifest, "utf8"))).toEqual({
        peerDependencies: { "@typespec/compiler": expected },
        devDependencies: { "@typespec/compiler": "1.3.0-dev.1", typescript: "~5.8.2" },
      });
    } finally {
      server.close();
      await rm(dir, { recursive: true, force: true });
    }
  },
  15_000,
);
