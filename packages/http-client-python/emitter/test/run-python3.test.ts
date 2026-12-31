import { beforeEach, describe, expect, it, vi } from "vitest";

const { execFileSyncMock, patchPythonPathMock } = vi.hoisted(() => ({
  execFileSyncMock: vi.fn(),
  patchPythonPathMock: vi.fn(),
}));

vi.mock("child_process", () => ({
  default: {
    execFileSync: execFileSyncMock,
  },
  execFileSync: execFileSyncMock,
}));

vi.mock("../src/system-requirements.js", () => ({
  patchPythonPath: patchPythonPathMock,
}));

import { runPython3 } from "../src/run-python3.js";

describe("typespec-python: runPython3", () => {
  beforeEach(() => {
    execFileSyncMock.mockReset();
    patchPythonPathMock.mockReset();
  });

  it("invokes execFileSync with separate executable and argument array", async () => {
    patchPythonPathMock.mockResolvedValue([
      "/path with spaces/python3",
      "-u",
      "/dir with spaces/install.py",
      "--option=a b",
    ]);

    await runPython3("/dir with spaces/install.py", "--option=a b");

    expect(execFileSyncMock).toHaveBeenCalledTimes(1);
    expect(execFileSyncMock).toHaveBeenCalledWith(
      "/path with spaces/python3",
      ["-u", "/dir with spaces/install.py", "--option=a b"],
      { stdio: [0, 1, 2] },
    );
  });
});
