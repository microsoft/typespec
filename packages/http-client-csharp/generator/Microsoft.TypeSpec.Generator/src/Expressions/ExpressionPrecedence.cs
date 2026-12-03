// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Snippets;

namespace Microsoft.TypeSpec.Generator.Expressions
{
    internal static class ExpressionPrecedence
    {
        public const int Root = 0;
        public const int PatternOr = 1;
        public const int PatternAnd = 2;
        public const int Ternary = 3;
        public const int NullCoalesce = 4;
        public const int LogicalOr = 5;
        public const int LogicalAnd = 6;
        public const int BitwiseOr = 7;
        public const int BitwiseXor = 8;
        public const int BitwiseAnd = 9;
        public const int Equality = 10;
        public const int Relational = 11;
        public const int Additive = 12;
        public const int Multiplicative = 13;
        public const int Cast = 14;
        public const int Primary = 100;

        public static ValueExpression Unwrap(ValueExpression expression)
        {
            while (expression is ScopedApi scopedApi)
            {
                expression = scopedApi.Original;
            }

            return expression;
        }
    }
}
