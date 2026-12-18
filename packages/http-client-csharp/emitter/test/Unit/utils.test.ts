import { listAllServiceNamespaces } from "@azure-tools/typespec-client-generator-core";
import { EventEmitter } from "events";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { getClientNamespaceStringHelper } from "../../src/lib/utils.js";
import type { CSharpEmitterContext } from "../../src/sdk-context.js";
import {
  createCSharpSdkContext,
  createEmitterContext,
  createEmitterTestHost,
  typeSpecCompile,
} from "./utils/test-util.js";

const { spawnMock } = vi.hoisted(() => ({ spawnMock: vi.fn() }));
vi.mock("child_process", () => ({ spawn: spawnMock }));

describe("execCSharpGenerator tests", () => {
  let execCSharpGenerator: typeof import("../../src/lib/exec-utils.js").execCSharpGenerator;
  let sdkContext: CSharpEmitterContext;
  beforeEach(async () => {
    // Other files share the module cache (isolate: false). Reload the caller
    // after registering this mock so a cached real spawn cannot escape it.
    vi.resetModules();
    vi.clearAllMocks();
    ({ execCSharpGenerator } = await import("../../src/lib/exec-utils.js"));
    const runner = await createEmitterTestHost();
    const program = await typeSpecCompile(``, runner);
    const context = createEmitterContext(program);
    sdkContext = await createCSharpSdkContext(context);

    const mockProc = new EventEmitter() as any;
    mockProc.stdout = new EventEmitter();
    mockProc.stderr = new EventEmitter();

    spawnMock.mockReturnValue(mockProc);

    setTimeout(() => {
      mockProc.stdout.emit("data", Buffer.from('"mock stdout output"'));
      mockProc.stderr.emit("data", Buffer.from('"mock stderr output"'));
    }, 10);

    setTimeout(() => {
      mockProc.stdout.emit("end");
      mockProc.stderr.emit("end");
      mockProc.emit("exit", 0); // `execCSharpGenerator` waits for this
    }, 20);
  });

  it("should pass --new-project to dotnet command when newProject is TRUE", async () => {
    const result = await execCSharpGenerator(sdkContext, {
      generatorPath: "/path/to/generator",
      outputFolder: "/output/folder",
      generatorName: "TestGenerator",
      newProject: true,
      debug: false,
    });

    expect(spawnMock).toHaveBeenCalledWith(
      "dotnet",
      [
        "--roll-forward",
        "Major",
        "/path/to/generator",
        "/output/folder",
        "-g",
        "TestGenerator",
        "--new-project",
      ],
      { stdio: "pipe" },
    );
    expect(result.exitCode).toBe(0);
  });

  it("should NOT pass --new-project to dotnet command when newProject is FALSE", async () => {
    const result = await execCSharpGenerator(sdkContext, {
      generatorPath: "/path/to/generator",
      outputFolder: "/output/folder",
      generatorName: "TestGenerator",
      newProject: false,
      debug: false,
    });

    expect(spawnMock).toHaveBeenCalledWith(
      "dotnet",
      ["--roll-forward", "Major", "/path/to/generator", "/output/folder", "-g", "TestGenerator"],
      { stdio: "pipe" },
    );
    expect(result.exitCode).toBe(0);
  });
});

describe("getClientNamespaceStringHelper", () => {
  it("should return the formatted package name when namespace is undefined", () => {
    expect(getClientNamespaceStringHelper(undefined, "client-plane-generated")).toBe(
      "Client.Plane.Generated",
    );
    expect(getClientNamespaceStringHelper(undefined, "client-plane-Generated")).toBe(
      "Client.Plane.Generated",
    );
    expect(getClientNamespaceStringHelper(undefined, "client-Plane-generated")).toBe(
      "Client.Plane.Generated",
    );
  });

  it("should handle dots in package name", () => {
    expect(getClientNamespaceStringHelper(undefined, "client.plane.generated")).toBe(
      "Client.Plane.Generated",
    );
  });

  it("should return namespace override when provided", async () => {
    expect(getClientNamespaceStringHelper("Namespace.Override", "Package.Name")).toBe(
      "Namespace.Override",
    );
  });

  it("should fallback to Namespace from spec when namespace and package are not provided", async () => {
    const runner = await createEmitterTestHost();
    const program = await typeSpecCompile(``, runner, { IsVersionNeeded: false });

    const context = createEmitterContext(program);
    const sdkContext = await createCSharpSdkContext(context);
    const primaryNamespace = listAllServiceNamespaces(sdkContext)[0];

    expect(getClientNamespaceStringHelper(undefined, undefined, primaryNamespace)).toBe(
      "Azure.Csharp.Testing",
    );
  });
});
