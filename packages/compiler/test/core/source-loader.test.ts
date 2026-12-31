import { deepStrictEqual } from "assert";
import { it } from "vitest";
import { createSourceLoader } from "../../src/core/source-loader.js";
import { NoTarget } from "../../src/core/types.js";
import { resolveVirtualPath } from "../../src/testing/fs.js";
import { createTestCompilerHost } from "../../src/testing/test-compiler-host.js";

it("queries each path once while resolving imports", async () => {
  const files = new Map(
    Object.entries({
      "main.tsp": `import "./a.tsp";\nimport "./b.tsp";`,
      "a.tsp": `import "my-lib";`,
      "b.tsp": `import "my-lib";`,
      "node_modules/my-lib/package.json": JSON.stringify({
        name: "my-lib",
        exports: { ".": { typespec: "./main.tsp" } },
      }),
      "node_modules/my-lib/main.tsp": "",
    }).map(([path, content]) => [resolveVirtualPath(path), content]),
  );
  const host = createTestCompilerHost(files, new Map());
  const calls: string[] = [];
  const { stat, realpath } = host;
  host.stat = (path) => {
    calls.push(`stat ${path}`);
    return stat(path);
  };
  host.realpath = (path) => {
    calls.push(`realpath ${path}`);
    return realpath(path);
  };

  const loader = await createSourceLoader(host);
  await loader.importFile(resolveVirtualPath("main.tsp"), NoTarget);

  const lib = resolveVirtualPath("node_modules/my-lib/main.tsp");
  deepStrictEqual([...loader.resolution.sourceFiles.keys()].includes(lib), true);
  // Both `a.tsp` and `b.tsp` resolve "my-lib", which must look up the package only once.
  // The `stat` of the imported file itself does not go through module resolution.
  const resolutionCalls = calls.filter(
    (call) => call.includes("/node_modules/my-lib") && call !== `stat ${lib}`,
  );
  deepStrictEqual(resolutionCalls, [...new Set(resolutionCalls)]);
});
