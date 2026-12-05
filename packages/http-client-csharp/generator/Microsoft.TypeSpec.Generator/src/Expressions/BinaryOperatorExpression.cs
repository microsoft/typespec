// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.TypeSpec.Generator.Expressions
{
    public sealed record BinaryOperatorExpression(string Operator, ValueExpression Left, ValueExpression Right, bool AddParentheses = true) : ValueExpression
    {
        internal override void Write(CodeWriter writer) => Write(writer, ExpressionPrecedence.Primary);

        internal override void Write(CodeWriter writer, int parentPrecedence)
        {
            int precedence = GetPrecedence(Operator);
            bool needsParens = AddParentheses && (precedence == 0 || precedence <= parentPrecedence);
            (int leftPrecedence, int rightPrecedence) = GetChildPrecedences(precedence);

            writer.AppendRawIf("(", needsParens);
            Left.Write(writer, leftPrecedence);
            writer.AppendRawIf(" ", !Left.IsEmptyExpression());
            writer.AppendRaw(Operator);
            writer.AppendRawIf(" ", !Right.IsEmptyExpression());
            Right.Write(writer, rightPrecedence);
            writer.AppendRawIf(")", needsParens);
        }

        private (int Left, int Right) GetChildPrecedences(int precedence)
        {
            if (precedence == 0 || Operator == "??")
            {
                return (ExpressionPrecedence.Primary, ExpressionPrecedence.Primary);
            }

            int defaultChild = Operator switch
            {
                "||" or "&&" => ExpressionPrecedence.LogicalAnd,
                "or" or "and" => ExpressionPrecedence.PatternAnd,
                "|" or "^" or "&" => ExpressionPrecedence.BitwiseAnd,
                _ => precedence
            };

            bool isLeftAssociativeChain = Operator is "||" or "&&" or "or" or "and" or "|" or "^" or "&" or "+" or "*" &&
                ExpressionPrecedence.Unwrap(Left) is BinaryOperatorExpression leftBinary &&
                leftBinary.Operator == Operator;

            return (isLeftAssociativeChain ? precedence - 1 : defaultChild, defaultChild);
        }

        private static int GetPrecedence(string op) => op switch
        {
            "or" => ExpressionPrecedence.PatternOr,
            "and" => ExpressionPrecedence.PatternAnd,
            "??" => ExpressionPrecedence.NullCoalesce,
            "||" => ExpressionPrecedence.LogicalOr,
            "&&" => ExpressionPrecedence.LogicalAnd,
            "|" => ExpressionPrecedence.BitwiseOr,
            "^" => ExpressionPrecedence.BitwiseXor,
            "&" => ExpressionPrecedence.BitwiseAnd,
            "==" or "!=" => ExpressionPrecedence.Equality,
            "<" or "<=" or ">" or ">=" or "is" or "is not" or "as" => ExpressionPrecedence.Relational,
            "+" or "-" => ExpressionPrecedence.Additive,
            "*" or "/" or "%" => ExpressionPrecedence.Multiplicative,
            _ => 0
        };
    }
}
