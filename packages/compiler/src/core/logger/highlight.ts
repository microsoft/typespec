import pc from "picocolors";
import type { Colors, Formatter } from "picocolors/types.js";
import type { Scanner, TokenFlags } from "../scanner.js";
import {
  createScanner,
  isComment,
  isKeyword,
  isModifier,
  isReservedKeyword,
  isTrivia,
  Token,
} from "../scanner.js";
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
  let annotation: AnnotationState;
  let output = file.text.slice(0, scanner.position);

  for (let token = scanToken(); token !== Token.EndOfFile; token = scanToken()) {
    const text = scanner.getTokenText();
    const isName = isAnnotationName(token, annotation);
    const style = isName ? colors.yellow : getStyle(token, colors);
    output += style ? stylePerLine(text, style) : text;
    annotation = advanceAnnotation(token, annotation, isName);
  }
  return output;
}

type AnnotationState = "decorator-name" | "decorator-separator" | "directive-name" | undefined;

function isAnnotationName(token: Token, state: AnnotationState): boolean {
  return (
    (state === "decorator-name" &&
      (token === Token.Identifier || isModifier(token) || isReservedKeyword(token))) ||
    (state === "directive-name" && token === Token.Identifier)
  );
}

function advanceAnnotation(token: Token, state: AnnotationState, isName: boolean): AnnotationState {
  if (isTrivia(token)) return state;
  if (token === Token.At || token === Token.AtAt) return "decorator-name";
  if (token === Token.Hash) return "directive-name";
  if (state === "decorator-separator" && (token === Token.Dot || token === Token.ColonColon)) {
    return "decorator-name";
  }
  if (state === "decorator-name" && isName) return "decorator-separator";
  return undefined;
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

function getStyle(token: Token, colors: HighlightColors) {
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
    default:
      if (isComment(token)) {
        return colors.gray;
      }
      if (isKeyword(token)) {
        return colors.cyan;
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
