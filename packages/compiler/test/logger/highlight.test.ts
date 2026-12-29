import { describe, expect, it } from "vitest";
import { getHighlightedLines, type HighlightColors } from "../../src/core/logger/highlight.js";
import { createSourceFile } from "../../src/index.js";

const tag = (name: string) => (text: unknown) => `<${name}>${text}</${name}>`;
const colors: HighlightColors = {
  cyan: tag("keyword"),
  gray: tag("comment"),
  green: tag("string"),
  magenta: tag("number"),
  yellow: tag("decorator"),
};

function highlight(code: string): string[] {
  return getHighlightedLines(createSourceFile(code, "main.tsp"), colors);
}

describe("compiler: logger: highlight", () => {
  it("highlights keywords, decorators, directives, literals and comments", () => {
    expect(highlight(`#suppress "x" // why\n@maxValue(10) model Foo extends Bar {}`)).toEqual([
      `<decorator>#</decorator><decorator>suppress</decorator> <string>"x"</string> <comment>// why</comment>`,
      `<decorator>@</decorator><decorator>maxValue</decorator>(<number>10</number>) <keyword>model</keyword> Foo <keyword>extends</keyword> Bar {}`,
    ]);
  });

  it("highlights qualified decorator names across trivia without coloring their arguments", () => {
    expect(highlight("@ /* note */ Foo . bar(Target)\n@@Foo.bar(Target);")).toEqual([
      "<decorator>@</decorator> <comment>/* note */</comment> <decorator>Foo</decorator> . <decorator>bar</decorator>(Target)",
      "<decorator>@@</decorator><decorator>Foo</decorator>.<decorator>bar</decorator>(Target);",
    ]);
  });

  it("styles each line of a multi-line token separately", () => {
    expect(highlight(`/* a\nb */ model`)).toEqual([
      "<comment>/* a</comment>",
      "<comment>b */</comment> <keyword>model</keyword>",
    ]);
  });

  it("resumes a string template after an interpolated expression containing braces", () => {
    expect(highlight('alias A = "a ${{x: 1}} b";')).toEqual([
      '<keyword>alias</keyword> A = <string>"a ${</string>{x: <number>1</number>}<string>} b"</string>;',
    ]);
  });
});
