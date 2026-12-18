import pc from "picocolors";
import type { Colors, Formatter } from "picocolors/types.js";
import { createScanner, isComment, isKeyword, Token, type TokenFlags } from "../scanner.js";
import type { SourceFile } from "../types.js";

/** @internal */
export type HighlightColors = Pick<Colors, "cyan" | "gray" | "green" | "magenta" | "yellow">;

const lineBreak = /\r\n|[\r\n]/;
const cache = new WeakMap<SourceFile, string[]>();

/**
 * Split a TypeSpec file into lines with terminal syntax highlighting.
 * Each line is styled independently so it can be printed on its own.
 * @internal
 */
export function getHighlightedLines(file: SourceFile, colors: HighlightColors = pc): string[] {
  const useCache = colors === pc;
  let lines = useCache ? cache.get(file) : undefined;
  if (lines === undefined) {
    lines = highlightTypeSpec(file, colors).split(lineBreak);
    if (useCache) {
      cache.set(file, lines);
    }
  }
  return lines;
}

function highlightTypeSpec(file: SourceFile, colors: HighlightColors): string {
  const scanner = createScanner(file, () => {});
  // Template expressions (`${...}`) are scanned as regular tokens; track brace depth to know
  // when the closing `}` resumes the enclosing string template.
  const templates: { flags: TokenFlags; braceDepth: number }[] = [];
  let braceDepth = 0;
  let isDirectiveOrDecoratorName = false;
  let output = file.text.slice(0, scanner.position);

  while (scanner.scan() !== Token.EndOfFile) {
    let token = scanner.token;
    if (token === Token.OpenBrace || token === Token.HashBrace) {
      braceDepth++;
    } else if (token === Token.CloseBrace) {
      const template = templates.at(-1);
      if (template && template.braceDepth === braceDepth) {
        token = scanner.reScanStringTemplate(template.flags);
        if (token === Token.StringTemplateTail) {
          templates.pop();
        }
      } else {
        braceDepth--;
      }
    }
    if (token === Token.StringTemplateHead) {
      templates.push({ flags: scanner.tokenFlags, braceDepth });
    }

    const style = getStyle(token, isDirectiveOrDecoratorName, colors);
    output += style ? stylePerLine(scanner.getTokenText(), style) : scanner.getTokenText();
    isDirectiveOrDecoratorName = token === Token.At || token === Token.AtAt || token === Token.Hash;
  }
  return output;
}

function getStyle(
  token: Token,
  isDirectiveOrDecoratorName: boolean,
  colors: HighlightColors,
): Formatter | undefined {
  switch (token) {
    case Token.StringLiteral:
    case Token.StringTemplateHead:
    case Token.StringTemplateMiddle:
    case Token.StringTemplateTail:
      return colors.green;
    case Token.NumericLiteral:
      return colors.magenta;
    case Token.At:
    case Token.AtAt:
    case Token.Hash:
      return colors.yellow;
    case Token.Identifier:
      return isDirectiveOrDecoratorName ? colors.yellow : undefined;
    default:
      if (isComment(token)) {
        return colors.gray;
      }
      if (isKeyword(token)) {
        return isDirectiveOrDecoratorName ? colors.yellow : colors.cyan;
      }
      return undefined;
  }
}

/** Style each line of a (possibly multi-line) token separately so styles never span line breaks. */
function stylePerLine(text: string, style: Formatter): string {
  return text
    .split(/(\r\n|[\r\n])/)
    .map((part, index) => (index % 2 === 0 && part ? style(part) : part))
    .join("");
}
