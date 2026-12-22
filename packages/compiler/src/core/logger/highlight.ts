import pc from "picocolors";
import type { Colors, Formatter } from "picocolors/types.js";
import type { Scanner, TokenFlags } from "../scanner.js";
import { createScanner, isComment, isKeyword, Token } from "../scanner.js";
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
  const scanToken = createTemplateTokenScanner(scanner);
  let afterAnnotationPrefix = false;
  let output = file.text.slice(0, scanner.position);

  for (let token = scanToken(); token !== Token.EndOfFile; token = scanToken()) {
    const text = scanner.getTokenText();
    const style = getStyle(token, afterAnnotationPrefix, colors);
    output += style ? stylePerLine(text, style) : text;
    afterAnnotationPrefix = token === Token.At || token === Token.AtAt || token === Token.Hash;
  }
  return output;
}

function createTemplateTokenScanner(scanner: Scanner): () => Token {
  // Template expressions (`${...}`) are scanned as regular tokens; track brace depth to know
  // when the closing `}` resumes the enclosing string template.
  const templates: { flags: TokenFlags; braceDepth: number }[] = [];
  let braceDepth = 0;

  return function scanToken() {
    const token = scanner.scan();
    switch (token) {
      case Token.OpenBrace:
      case Token.HashBrace:
        braceDepth++;
        break;
      case Token.CloseBrace: {
        const template = templates.at(-1);
        if (template?.braceDepth === braceDepth) {
          const templateToken = scanner.reScanStringTemplate(template.flags);
          if (templateToken === Token.StringTemplateTail) {
            templates.pop();
          }
          return templateToken;
        }
        braceDepth--;
        break;
      }
      case Token.StringTemplateHead:
        templates.push({ flags: scanner.tokenFlags, braceDepth });
        break;
    }
    return token;
  };
}

function getStyle(token: Token, afterAnnotationPrefix: boolean, colors: HighlightColors) {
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
      return afterAnnotationPrefix ? colors.yellow : undefined;
    default:
      if (isComment(token)) {
        return colors.gray;
      }
      if (isKeyword(token)) {
        return afterAnnotationPrefix ? colors.yellow : colors.cyan;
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
