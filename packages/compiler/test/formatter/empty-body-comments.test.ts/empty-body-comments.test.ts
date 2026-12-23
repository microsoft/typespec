import { strictEqual } from "assert";
import * as prettier from "prettier";
import { describe, it } from "vitest";
import * as plugin from "../../src/formatter/index.js";

async function format(code: string): Promise<string> {
  return prettier.format(code, { parser: "typespec", plugins: [plugin] });
}

describe("comments in an empty declaration body", () => {
  it("keeps a comment inside an empty enum body", async () => {
    const code = `
enum Foo {
  // empty enum

  
}
`;
    const expected = `
enum Foo {
  // empty enum
}
`;
    strictEqual((await format(code)).trim(), expected.trim());
  });

  it("keeps a comment inside an empty interface body with extends", async () => {
    const code = `
interface Foo extends Bar {
  // empty interface
}
`;
    strictEqual((await format(code)).trim(), code.trim());
  });
});
