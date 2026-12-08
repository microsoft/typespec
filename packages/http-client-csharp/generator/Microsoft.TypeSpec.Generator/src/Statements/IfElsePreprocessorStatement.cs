// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Providers;

namespace Microsoft.TypeSpec.Generator.Statements
{
    public sealed class IfElsePreprocessorStatement : MethodBodyStatement
    {
        public string Condition { get; }
        public MethodBodyStatement If { get; private set; }
        public MethodBodyStatement? Else { get; private set; }

        public IfElsePreprocessorStatement(string condition, MethodBodyStatement ifStatement, MethodBodyStatement? elseStatement = null)
        {
            Condition = condition;
            If = ifStatement;
            Else = elseStatement;
        }

        internal override void Write(CodeWriter writer)
        {
            var isSimpleSymbol = IsSimplePreprocessorSymbol(Condition);
            writer.WriteLine($"#if {Condition}");
            using (writer.SuppressNamespaceShortening())
            {
                If.Write(writer);
            }

            if (Else is not null)
            {
                writer.WriteRawLine("#else");
                if (isSimpleSymbol)
                {
                    Else.Write(writer);
                }
                else
                {
                    using (writer.SuppressNamespaceShortening())
                    {
                        Else.Write(writer);
                    }
                }
            }

            writer.WriteRawLine("#endif");
        }

        private static bool IsSimplePreprocessorSymbol(string condition)
        {
            if (string.IsNullOrEmpty(condition) ||
                string.Equals(condition, "true", StringComparison.Ordinal) ||
                string.Equals(condition, "false", StringComparison.Ordinal))
            {
                return false;
            }

            if (!(char.IsAsciiLetter(condition[0]) || condition[0] == '_'))
            {
                return false;
            }

            for (int i = 1; i < condition.Length; i++)
            {
                var c = condition[i];
                if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
                {
                    return false;
                }
            }

            return true;
        }

        internal override MethodBodyStatement? Accept(LibraryVisitor visitor, MethodProvider methodProvider)
        {
            var updated = visitor.VisitIfElsePreprocessorStatement(this, methodProvider);
            if (updated is not IfElsePreprocessorStatement updatedIfElseStatement)
            {
                return updated?.Accept(visitor, methodProvider);
            }

            var updatedIf = updatedIfElseStatement.If.Accept(visitor, methodProvider);
            var updatedElse = updatedIfElseStatement.Else?.Accept(visitor, methodProvider);
            updatedIfElseStatement.If = updatedIf ?? throw new InvalidOperationException("If statement cannot be null.");
            updatedIfElseStatement.Else = updatedElse;
            return updatedIfElseStatement;
        }
    }
}
