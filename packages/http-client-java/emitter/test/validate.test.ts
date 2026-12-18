import { createTester, expectDiagnosticEmpty, expectDiagnostics } from "@typespec/compiler/testing";
import { fileURLToPath } from "node:url";
import { describe, expect, it, vi } from "vitest";
import { spawnAsync } from "../src/utils.js";
import {
  findJavaRuntimeVersion,
  getJavaMajorVersion,
  validateDependencies,
} from "../src/validate.js";

vi.mock("../src/utils.js", async (importOriginal) => {
  const actual = await importOriginal<typeof import("../src/utils.js")>();
  return {
    ...actual,
    spawnAsync: vi.fn().mockResolvedValue({ stdout: "", stderr: 'openjdk version "17.0.11"' }),
  };
});

describe("validate", () => {
  const tester = createTester(fileURLToPath(new URL("../..", import.meta.url)), {
    libraries: [],
  });

  it("checks Java without spawning javac", async () => {
    await validateDependencies(undefined);
    expect(spawnAsync).toHaveBeenCalledOnce();
    expect(spawnAsync).toHaveBeenCalledWith("java", ["-version"], { stdio: "pipe" });
  });

  it.each(["11.0.25", "16.0.2"])(
    "rejects Java %s before running the generator",
    async (version) => {
      vi.mocked(spawnAsync).mockResolvedValueOnce({
        stdout: "",
        stderr: `openjdk version "${version}"`,
      });
      const { program } = await tester.compile("");
      await validateDependencies(program, true);
      expectDiagnostics(program.diagnostics, {
        code: "@typespec/http-client-java/invalid-java-sdk-dependency",
        severity: "error",
        message: `Java Runtime in PATH is version '${version}'. Please install JDK 17 or above. Microsoft Build of OpenJDK can be downloaded from https://learn.microsoft.com/java/openjdk/download`,
      });
    },
  );

  it.each(["17.0.11", "21.0.3"])("accepts Java %s", async (version) => {
    vi.mocked(spawnAsync).mockResolvedValueOnce({
      stdout: "",
      stderr: `openjdk version "${version}"`,
    });
    const { program } = await tester.compile("");
    await validateDependencies(program, true);
    expectDiagnosticEmpty(program.diagnostics);
  });

  it("getJavaMajorVersion", () => {
    expect(getJavaMajorVersion("1.8.0")).toBe(8);
    expect(getJavaMajorVersion("21.0.3")).toBe(21);
    expect(getJavaMajorVersion("24")).toBe(24);
  });

  it("findJavaRuntimeVersion", () => {
    expect(findJavaRuntimeVersion('java version "1.8.0_422"')).toBe("1.8.0");
    expect(findJavaRuntimeVersion('openjdk version "21.0.3" 2024-04-16')).toBe("21.0.3");
    expect(findJavaRuntimeVersion('openjdk version "17.0.11" 2024-04-16')).toBe("17.0.11");
  });
});
