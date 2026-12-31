import fs from "fs";
import os from "os";
import path from "path";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const { execSync, existsSync, realExistsSync } = vi.hoisted(() => ({
  execSync: vi.fn(),
  existsSync: vi.fn(),
  realExistsSync: { fn: undefined as unknown as (p: fs.PathLike) => boolean },
}));

vi.mock("child_process", () => ({ execSync }));
vi.mock("fs", async (importOriginal) => {
  const actual = await importOriginal<typeof import("fs")>();
  realExistsSync.fn = actual.existsSync;
  const mocked = { ...actual, existsSync };
  return { ...mocked, default: mocked };
});
vi.mock("../src/external-process.js", () => ({
  saveCodeModelAsYaml: vi.fn().mockResolvedValue("/tmp/code-model.yaml"),
}));
vi.mock("../src/run-python3.js", () => ({ runPython3: vi.fn() }));

const { runNodeEmit } = await import("../src/node-runner.js");

describe("typespec-python: native emit", () => {
  let tempDir: string;

  beforeEach(() => {
    tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "http-client-python-"));
    // Pretend the native venv is set up, so the native (not pyodide) path runs.
    existsSync.mockImplementation((p: fs.PathLike) =>
      /[\\/]venv([\\/]bin)?$/.test(String(p)) ? true : realExistsSync.fn(p),
    );
  });

  afterEach(() => {
    fs.rmSync(tempDir, { recursive: true, force: true });
    execSync.mockReset();
    existsSync.mockReset();
  });

  function emitTo(outputDir: string) {
    return runNodeEmit({
      context: {
        program: { compilerOptions: {}, hasError: () => false },
        emitterOutputDir: outputDir,
      } as any,
      parsedYamlMap: {},
      commandArgs: {},
      resolvedOptions: {},
      runPyodideGeneration: vi.fn(),
    });
  }

  const commands = () => execSync.mock.calls.map(([command]) => String(command));

  // With nothing to generate (no clients, models or enums) the generator writes no output folder,
  // and running black on a folder that doesn't exist fails the whole emit.
  it("skips black and pylint when generation writes no output folder", async () => {
    await emitTo(path.join(tempDir, "not-generated"));

    expect(commands()).toHaveLength(1);
    expect(commands()[0]).toContain("run_tsp.py");
    expect(commands().some((command) => command.includes("black"))).toBe(false);
  });

  it("runs black on the output folder when generation writes one", async () => {
    const outputDir = path.join(tempDir, "generated");
    fs.mkdirSync(outputDir);

    await emitTo(outputDir);

    expect(commands()).toHaveLength(2);
    expect(commands()[0]).toContain("run_tsp.py");
    expect(commands()[1]).toContain("-m black");
    expect(commands()[1]).toContain(outputDir);
  });
});
