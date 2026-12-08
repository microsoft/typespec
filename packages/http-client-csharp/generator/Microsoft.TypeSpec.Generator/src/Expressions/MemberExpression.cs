// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Statements;

namespace Microsoft.TypeSpec.Generator.Expressions
{
    public sealed record MemberExpression(ValueExpression? Inner, string MemberName) : ValueExpression
    {
        public ValueExpression? Inner { get; internal set; } = Inner;
        public string MemberName { get; private set; } = MemberName;
        internal CodeWriterDeclaration? Declaration { get; set; }
        internal override void Write(CodeWriter writer)
        {
            if (Inner is not null)
            {
                if (Inner is TypeReferenceExpression { Type: not null } typeRef)
                {
                    writer.AppendStaticReceiverType(typeRef.Type);
                }
                else
                {
                    Inner.Write(writer);
                }
                writer.AppendRaw(".");
            }

            if (Declaration is not null)
            {
                writer.Append(Declaration, referenceOnly: true);
            }
            else
            {
                // workaround to avoid Roslyn reducing properties named Object to object
                // Should come up with a better approach - https://github.com/microsoft/typespec/issues/4724
                writer.AppendRaw(MemberName == "Object" && Inner == null ? $"this.{MemberName}" : MemberName);
            }
        }

        internal override ValueExpression? Accept(LibraryVisitor visitor, MethodProvider method)
        {
            var expression = visitor.VisitMemberExpression(this, method);
            if (expression is not MemberExpression memberExpression)
            {
                return expression?.Accept(visitor, method);
            }

            var newInner = memberExpression.Inner?.Accept(visitor, method);

            memberExpression.Inner = newInner;
            return memberExpression;
        }

        public void Update(ValueExpression? inner = null, string? memberName = null)
        {
            if (inner != null)
            {
                Inner = inner;
            }
            if (memberName != null)
            {
                MemberName = memberName;
            }
        }
    }
}
