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
      handleOnlyComments,
    ].some((x) => x({ comment, text, options, ast: ast as TypeSpecScriptNode, isLastComment })),
  remaining: (comment, text, options, ast, isLastComment) =>
    [addInlineCommentAfterMemberName, handleOnlyComments].some((x) =>
      x({ comment, text, options, ast: ast as TypeSpecScriptNode, isLastComment }),
    ),
  endOfLine: (comment, text, options, ast, isLastComment) =>
    [addCommentAfterMemberName, handleOnlyComments].some((x) =>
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
        enclosingNode.operations.length === 0 && precedingNode.kind === SyntaxKind.Identifier;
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

/**
 * Attach a comment between a member name and its value with `attach`, unless the comment would
 * change meaning or order there:
 * - A doc comment (starting with `/**`) stays after the member name: above the member or before a declaration
 *   expression value it would become documentation.
 * - A comment followed by a comment on its own line goes above the member with it, so their order
 *   is kept.
 */
function addCommentAfterMemberNameWith(
  { comment, text }: CommentContext,
  attach: (member: Node, value: Node, comment: CommentNode) => void,
) {
  const member = getMemberWithCommentAfterName(comment);
  if (!member?.value) {
    return false;
  }
  if (comment.kind === SyntaxKind.BlockComment && text[comment.pos + 2] === "*") {
    util.addDanglingComment(member, comment, undefined);
  } else if (
    text
      .slice(comment.end, member.value.pos)
      .split("\n")
      .slice(1)
      .some((line) => line.trimStart().startsWith("/"))
  ) {
    util.addLeadingComment(member, comment);
  } else {
    attach(member, member.value, comment);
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
  return addCommentAfterMemberNameWith(context, (_, value, comment) =>
    util.addTrailingComment(value, comment),
  );
}

/**
 * Print a block comment between a member name and its value, such as one before the colon,
 * just before the value.
 */
function addInlineCommentAfterMemberName(context: CommentContext) {
  return addCommentAfterMemberNameWith(context, (_, value, comment) =>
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
  return addCommentAfterMemberNameWith(context, (member, _, comment) =>
    util.addLeadingComment(member, comment),
  );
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
