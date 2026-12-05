// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Microsoft.TypeSpec.Generator.Expressions
{
    public sealed record SwitchCaseWhenExpression(ValueExpression Case, ValueExpression Condition) : ValueExpression
    {
        internal override void Write(CodeWriter writer)
        {
            Case.Write(writer, ExpressionPrecedence.Root);
            writer.AppendRaw(" when ");
            Condition.Write(writer, ExpressionPrecedence.Root);
        }
    }
}
