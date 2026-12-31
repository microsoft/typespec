// This script wraps logic in @azure-tools/extension to resolve
// the path to Python 3 so that a Python script file can be run
// from an npm script in package.json.  It uses the same Python 3
// path resolution algorithm as AutoRest so that the behavior
// is fully consistent (and also supports AUTOREST_PYTHON_EXE).
//
// Invoke it like so: "tsx run-python3.ts script.py"

import cp from "child_process";
import { patchPythonPath } from "./system-requirements.js";

export async function runPython3(...args: string[]) {
  const [executable, ...execArgs] = await patchPythonPath(["python", ...args], {
    version: ">=3.10",
    environmentVariable: "AUTOREST_PYTHON_EXE",
  });
  cp.execFileSync(executable, execArgs, {
    stdio: [0, 1, 2],
  });
}
