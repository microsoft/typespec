// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Snippets;

namespace Microsoft.TypeSpec.Generator.Expressions
{
    /// <summary>
    /// Represents a cast expression.
    /// </summary>
    /// <param name="Inner">The inner value expression that is being casted.</param>
    /// <param name="Type">The type to cast to.</param>
    public sealed record CastExpression(ValueExpression Inner, CSharpType Type) : ValueExpression
    {
        internal override void Write(CodeWriter writer)
        {
            // wrap the cast expression with parenthesis, so that it would not cause ambiguity for leading recursive calls
            // if the parenthesis are not needed, the roslyn reducer will remove it.
            writer.AppendRaw("(");
            if (IsSafeCastOperand(Inner))
            {
                writer.Append($"({Type})");
            }
            else
            {
                // Per ECMA-334 §12.9.8, (T)x is parsed as binary subtraction/addition/etc. when T is a simple
                // identifier and x starts with '-', '+', '*', or '&'. Retain global:: so Roslyn parses it as a cast.
                using (writer.SuppressNamespaceShortening())
                {
                    writer.Append($"({Type})");
                }
            }
            Inner.Write(writer);
            writer.AppendRaw(")");
        }

        private static bool IsSafeCastOperand(ValueExpression expression) => expression switch
        {
            VariableExpression => true,
            NewInstanceExpression => true,
            NewArrayExpression => true,
            CastExpression => true,
            TypeOfExpression => true,
            TypeReferenceExpression => true,
            KeywordExpression keyword => keyword.Keyword.Length > 0 && char.IsLetter(keyword.Keyword[0]),
            MemberExpression member => member.Inner is null || IsSafeCastOperand(member.Inner),
            InvokeMethodExpression invoke => invoke.InstanceReference is null || IsSafeCastOperand(invoke.InstanceReference),
            NullConditionalExpression nullCond => IsSafeCastOperand(nullCond.Inner),
            IndexerExpression indexer => indexer.Inner is not null && IsSafeCastOperand(indexer.Inner),
            ScopedApi scoped => IsSafeCastOperand(scoped.Original),
            IndexableExpression indexable => IsSafeCastOperand(indexable.Original),
            ListExpression list => IsSafeCastOperand(list.Original),
            DictionaryExpression dict => IsSafeCastOperand(dict.Original),
            KeyValuePairExpression kvp => IsSafeCastOperand(kvp.Original),
            _ => false,
        };
    }
}
