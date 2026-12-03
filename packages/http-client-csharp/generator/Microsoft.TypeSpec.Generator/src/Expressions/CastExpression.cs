// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Primitives;

namespace Microsoft.TypeSpec.Generator.Expressions
{
    /// <summary>
    /// Represents a cast expression.
    /// </summary>
    /// <param name="Inner">The inner value expression that is being casted.</param>
    /// <param name="Type">The type to cast to.</param>
    public sealed record CastExpression(ValueExpression Inner, CSharpType Type) : ValueExpression
    {
        internal override void Write(CodeWriter writer) => Write(writer, ExpressionPrecedence.Primary);

        internal override void Write(CodeWriter writer, int parentPrecedence)
        {
            // Retain outer parentheses on receivers, unknown contexts, and sensitive operands.
            bool needsParens = parentPrecedence >= ExpressionPrecedence.Cast || RequiresOuterParens(Inner);
            writer.AppendRawIf("(", needsParens);
            writer.Append($"({Type})");
            Inner.Write(writer);
            writer.AppendRawIf(")", needsParens);
        }

        private static bool RequiresOuterParens(ValueExpression inner) => ExpressionPrecedence.Unwrap(inner) switch
        {
            UnaryOperatorExpression => true,
            FuncExpression => true,
            NewArrayExpression { IsStackAlloc: true } => true,
            TernaryConditionalExpression => true,
            AssignmentExpression => true,
            SwitchExpression => true,
            AsExpression => true,
            BinaryOperatorExpression { AddParentheses: false } => true,
            _ => false
        };
    }
}
