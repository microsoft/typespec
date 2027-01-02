import type { Printer } from "prettier";
import type { Node, TextRange, TypeSpecScriptNode } from "../../core/types.js";
import { SyntaxKind } from "../../core/types.js";
import { util } from "./util.js";

interface CommentNode extends TextRange {
  readonly kind: SyntaxKind.LineComment | SyntaxKind.BlockComment;
  precedingNode?: Node;
  enclosingNode?: Node;
  followingNode?: Node;
}

/**
 * Override the default behavior to attach comments to syntax node.
 */
export const commentHandler: Printer<Node>["handleComments"] = {
  ownLine: (comment, text, options, ast, isLastComment) =>
    [
      addEmptyDeclarationComment,
      addCommentBetweenAnnotationsAndNode,
      addOwnLineCommentAfterMemberName,
      addCommentBeforeMultilineDefault,
      handleOnlyComments,
    ].some((x) => x({ comment, text, options, ast: ast as TypeSpecScriptNode, isLastComment })),
  remaining: (comment, text, options, ast, isLastComment) =>
    [addInlineCommentAfterMemberName, addCommentBeforeMultilineDefault, handleOnlyComments].some(
      (x) => x({ comment, text, options, ast: ast as TypeSpecScriptNode, isLastComment }),
    ),
  endOfLine: (comment, text, options, ast, isLastComment) =>
    [addCommentAfterMemberName, addCommentBeforeMultilineDefault, handleOnlyComments].some((x) =>
      x({ comment, text, options, ast: ast as TypeSpecScriptNode, isLastComment }),
    ),
};

interface CommentContext {
  comment: CommentNode;
  text: string;
  options: any;
  ast: TypeSpecScriptNode;
  isLastComment: boolean;
}
/**
 * When a comment is inside an empty declaration body, attach it to the declaration instead of
 * the last node in the declaration header.
 *
 * @example
 *
 * union Foo extends Bar {
 *   // My comment
 * }
 */
function addEmptyDeclarationComment({ comment }: CommentContext) {
  const { precedingNode, enclosingNode } = comment;

  if (!enclosingNode || !precedingNode) {
    return false;
  }

  let isEmptyDeclarationBody = false;
  switch (enclosingNode.kind) {
    case SyntaxKind.InterfaceStatement:
      isEmptyDeclarationBody =
        enclosingNode.operations.length === 0 &&
        (precedingNode.kind === SyntaxKind.Identifier ||
          (enclosingNode.extends as readonly Node[]).includes(precedingNode));
      break;
    case SyntaxKind.EnumStatement:
    case SyntaxKind.EnumDeclarationExpression:
      isEmptyDeclarationBody =
        enclosingNode.members.length === 0 && precedingNode === enclosingNode.id;
      break;
    case SyntaxKind.ModelStatement:
    case SyntaxKind.ModelDeclarationExpression:
      isEmptyDeclarationBody =
        enclosingNode.properties.length === 0 &&
        (precedingNode === enclosingNode.is ||
          precedingNode === enclosingNode.id ||
          precedingNode === enclosingNode.extends);
      break;
    case SyntaxKind.ScalarStatement:
    case SyntaxKind.ScalarDeclarationExpression:
      isEmptyDeclarationBody =
        enclosingNode.members.length === 0 &&
        (precedingNode === enclosingNode.id || precedingNode === enclosingNode.extends);
      break;
    case SyntaxKind.UnionStatement:
      isEmptyDeclarationBody =
        enclosingNode.options.length === 0 &&
        (precedingNode === enclosingNode.id || precedingNode === enclosingNode.extends);
      break;
    case SyntaxKind.UnionDeclarationExpression:
      isEmptyDeclarationBody =
        enclosingNode.options.length === 0 && precedingNode === enclosingNode.id;
      break;
  }

  if (isEmptyDeclarationBody) {
    util.addDanglingComment(enclosingNode, comment, undefined);
    return true;
  }
  return false;
}

/**
 * When a comment is in between a node and its annotations(Decorator, directives, doc comments).
 *
 * @example
 *
 * @foo
 * // My comment
 * @bar
 * model Foo {
 * }
 */
function addCommentBetweenAnnotationsAndNode({ comment }: CommentContext) {
  const { precedingNode, enclosingNode } = comment;

  if (
    precedingNode &&
    (precedingNode.kind === SyntaxKind.DecoratorExpression ||
      precedingNode.kind === SyntaxKind.DirectiveExpression ||
      precedingNode.kind === SyntaxKind.Doc) &&
    enclosingNode &&
    (enclosingNode.kind === SyntaxKind.NamespaceStatement ||
      enclosingNode.kind === SyntaxKind.ModelStatement ||
      enclosingNode.kind === SyntaxKind.ModelDeclarationExpression ||
      enclosingNode.kind === SyntaxKind.EnumStatement ||
      enclosingNode.kind === SyntaxKind.EnumDeclarationExpression ||
      enclosingNode.kind === SyntaxKind.OperationStatement ||
      enclosingNode.kind === SyntaxKind.ScalarStatement ||
      enclosingNode.kind === SyntaxKind.ScalarDeclarationExpression ||
      enclosingNode.kind === SyntaxKind.InterfaceStatement ||
      enclosingNode.kind === SyntaxKind.ModelProperty ||
      enclosingNode.kind === SyntaxKind.EnumMember ||
      enclosingNode.kind === SyntaxKind.UnionVariant ||
      enclosingNode.kind === SyntaxKind.UnionStatement ||
      enclosingNode.kind === SyntaxKind.UnionDeclarationExpression)
  ) {
    util.addTrailingComment(precedingNode, comment);
    return true;
  }
  return false;
}

/**
 * Returns the member whose name the comment follows, when the comment is between a member name
 * and its value. The member name is printed as plain text, so a comment attached to it would
 * never be printed.
 */
function getMemberWithCommentAfterName({ precedingNode, enclosingNode }: CommentNode) {
  switch (enclosingNode?.kind) {
    case SyntaxKind.ModelProperty:
    case SyntaxKind.EnumMember:
    case SyntaxKind.UnionVariant:
    case SyntaxKind.ObjectLiteralProperty:
      if (
        precedingNode !== undefined &&
        precedingNode === enclosingNode.id &&
        enclosingNode.value
      ) {
        return enclosingNode;
      }
  }
  return undefined;
}

/** Find the comments in a range that has only punctuation, whitespace and comments. */
function findComments(text: string, pos: number, end: number): TextRange[] {
  return [...text.slice(pos, end).matchAll(/\/\/.*|\/\*[\s\S]*?\*\//g)].map((m) => ({
    pos: pos + m.index,
    end: pos + m.index + m[0].length,
  }));
}

function isDocComment(comment: TextRange, text: string) {
  return text.startsWith("/**", comment.pos);
}

/**
 * Returns the comments between the type of a model property and its multi-line default, when one
 * of them is a line comment. That one can't stay there, see `isLineCommentBeforeMultilineDefault`,
 * so every comment from the property name to the default moves with it to keep their order.
 */
function getCommentsMovedFromMultilineDefault(member: Node, text: string): TextRange[] {
  if (
    member.kind !== SyntaxKind.ModelProperty ||
    member.default === undefined ||
    !text.slice(member.default.pos, member.default.end).includes("\n")
  ) {
    return [];
  }
  const comments = findComments(text, member.value.end, member.default.pos);
  return comments.some((c) => text.startsWith("//", c.pos)) ? comments : [];
}

/**
 * Attach a comment between a member name and its value with `attach` (above the member when
 * omitted), unless the comment would change meaning or order there:
 * - A doc comment (starting with `/**`) stays after the member name: above the member or before a
 *   declaration expression value it would become documentation.
 * - A comment followed by a comment on a later line goes above the member with it, so their order
 *   is kept.
 * - A line comment before a multi-line default goes above the member, see
 *   `isLineCommentBeforeMultilineDefault`. The comments before it go with it.
 * - When the group has a doc comment, every comment in it stays after the member name, in order.
 */
function addCommentAfterMemberNameWith(
  { comment, text }: CommentContext,
  attach?: (value: Node, comment: CommentNode) => void,
) {
  const member = getMemberWithCommentAfterName(comment);
  if (!member?.value) {
    return false;
  }
  const value = member.value;
  // The comment follows the member name, so it is the preceding node.
  const nameEnd = comment.precedingNode?.end ?? comment.pos;
  const moved = getCommentsMovedFromMultilineDefault(member, text);
  const others = [...findComments(text, nameEnd, value.pos), ...moved].filter(
    (c) => c.pos !== comment.pos,
  );
  const goesAboveMember =
    !attach ||
    moved.length > 0 ||
    isLineCommentBeforeMultilineDefault(comment, text) ||
    others.some((c) => c.pos > comment.pos && text.slice(comment.end, c.pos).includes("\n"));
  if ([comment, ...others].some((c) => isDocComment(c, text))) {
    util.addDanglingComment(member, comment, undefined);
  } else if (goesAboveMember) {
    util.addLeadingComment(member, comment);
  } else {
    attach(value, comment);
  }
  return true;
}

/**
 * Attach a comment between a member name and its value to the value, so it is printed at the end
 * of the member's line.
 *
 * @example
 *
 * model Foo {
 *   bar: // My comment
 *     string;
 * }
 */
function addCommentAfterMemberName(context: CommentContext) {
  return addCommentAfterMemberNameWith(context, (value, comment) =>
    util.addTrailingComment(value, comment),
  );
}

/**
 * Print a block comment between a member name and its value, such as one before the colon,
 * just before the value.
 */
function addInlineCommentAfterMemberName(context: CommentContext) {
  return addCommentAfterMemberNameWith(context, (value, comment) =>
    util.addLeadingComment(value, comment),
  );
}

/**
 * Print a comment on its own line between a member name and its value before the member.
 *
 * @example
 *
 * model Foo {
 *   bar:
 *     // My comment
 *     string;
 * }
 */
function addOwnLineCommentAfterMemberName(context: CommentContext) {
  return addCommentAfterMemberNameWith(context);
}

/**
 * A line comment is printed at the end of the line, so before a multi-line default it would end up
 * inside the default. After opening triple quotes that is invalid.
 */
function isLineCommentBeforeMultilineDefault({ kind, enclosingNode }: CommentNode, text: string) {
  return (
    kind === SyntaxKind.LineComment &&
    enclosingNode?.kind === SyntaxKind.ModelProperty &&
    enclosingNode.default !== undefined &&
    text.slice(enclosingNode.default.pos, enclosingNode.default.end).includes("\n")
  );
}

/**
 * Print the comments between the type of a model property and its multi-line default before the
 * property, or after its name when one of the property's comments is a doc comment.
 */
function addCommentBeforeMultilineDefault({ comment, text }: CommentContext) {
  const { enclosingNode, precedingNode } = comment;
  if (enclosingNode?.kind !== SyntaxKind.ModelProperty || precedingNode !== enclosingNode.value) {
    return false;
  }
  const moved = getCommentsMovedFromMultilineDefault(enclosingNode, text);
  if (!moved.some((c) => c.pos === comment.pos)) {
    return false;
  }
  const group = [...findComments(text, enclosingNode.id.end, enclosingNode.value.pos), ...moved];
  if (group.some((c) => isDocComment(c, text))) {
    util.addDanglingComment(enclosingNode, comment, undefined);
  } else {
    util.addLeadingComment(enclosingNode, comment);
  }
  return true;
}

function handleOnlyComments({ comment, ast, isLastComment }: CommentContext) {
  const { enclosingNode } = comment;
  if (ast?.statements?.length === 0) {
    if (isLastComment) {
      util.addDanglingComment(ast, comment, undefined);
    } else {
      util.addLeadingComment(ast, comment);
    }
    return true;
  }

  if (
    enclosingNode?.kind === SyntaxKind.TypeSpecScript &&
    enclosingNode.statements.length === 0 &&
    enclosingNode.directives?.length === 0
  ) {
    if (isLastComment) {
      util.addDanglingComment(enclosingNode, comment, undefined);
    } else {
      util.addLeadingComment(enclosingNode, comment);
    }
    return true;
  }

  return false;
}
