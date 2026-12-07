// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;

namespace Microsoft.TypeSpec.Generator
{
    /// <summary>
    /// Collects identifier names declared on or inherited by a <see cref="TypeProvider"/>
    /// (members, parameters, type parameters, nested types, custom views, and base hierarchies)
    /// that could shadow an unqualified type name inside that type's scope.
    /// </summary>
    internal static class TypeScopeBlockedNameCollector
    {
        internal static TypeScopeBlockedNames Collect(TypeProvider provider, CompilationTypeNameIndex index)
        {
            var blocked = TypeScopeBlockedNames.CloneFrom(index.ObjectMemberNames);
            var visitedProviders = new HashSet<TypeProvider>(ReferenceEqualityComparer.Instance);
            var visitedMetadataNames = new HashSet<string>(StringComparer.Ordinal);

            var owner = provider.SerializationProviderOwner ?? provider;
            CollectProviderWithHierarchy(owner, index, blocked, visitedProviders, visitedMetadataNames);
            CollectProviderWithHierarchy(provider, index, blocked, visitedProviders, visitedMetadataNames);

            for (var declaring = owner.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
            {
                CollectProviderWithHierarchy(declaring, index, blocked, visitedProviders, visitedMetadataNames);
            }

            return blocked;
        }

        private static void CollectProviderWithHierarchy(
            TypeProvider? provider,
            CompilationTypeNameIndex index,
            TypeScopeBlockedNames blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<string> visitedMetadataNames)
        {
            if (provider is null || !visitedProviders.Add(provider))
            {
                return;
            }

            CollectDeclaredMembers(provider, blocked);

            foreach (var serialization in provider.SerializationProviders)
            {
                CollectProviderWithHierarchy(serialization, index, blocked, visitedProviders, visitedMetadataNames);
            }

            foreach (var nested in provider.NestedTypes)
            {
                blocked.TypeNames.Add(nested.Type.Name);
                CollectProviderWithHierarchy(nested, index, blocked, visitedProviders, visitedMetadataNames);
            }

            if (provider.CustomCodeView is { } customView)
            {
                CollectProviderWithHierarchy(customView, index, blocked, visitedProviders, visitedMetadataNames);
            }

            if (provider.BaseTypeProvider is { } baseProvider)
            {
                CollectProviderWithHierarchy(baseProvider, index, blocked, visitedProviders, visitedMetadataNames);
            }

            if (provider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Interface))
            {
                foreach (var implemented in provider.Implements)
                {
                    CollectTypeHierarchyMembers(implemented, index, blocked, visitedProviders, visitedMetadataNames);
                }
            }

            CollectTypeHierarchyMembers(provider.Type, index, blocked, visitedProviders, visitedMetadataNames);
        }

        private static void CollectDeclaredMembers(TypeProvider provider, TypeScopeBlockedNames blocked)
        {
            if (provider.DeclaringTypeProvider is not null)
            {
                blocked.TypeNames.Add(provider.Type.Name);
            }

            foreach (var typeArg in provider.Type.Arguments)
            {
                blocked.TypeNames.Add(typeArg.Name);
            }

            foreach (var field in provider.Fields)
            {
                blocked.ValueNames.Add(field.Name);
            }

            foreach (var property in provider.Properties)
            {
                blocked.ValueNames.Add(property.Name);
                switch (property.Body)
                {
                    case MethodPropertyBody methodBody:
                        CollectStatementDeclarations(methodBody.Getter, blocked.ValueNames);
                        CollectStatementDeclarations(methodBody.Setter, blocked.ValueNames);
                        break;
                    case ExpressionPropertyBody exprBody:
                        CollectExpressionDeclarations(exprBody.Getter, blocked.ValueNames);
                        CollectExpressionDeclarations(exprBody.Setter, blocked.ValueNames);
                        break;
                }
            }

            foreach (var ctor in provider.Constructors)
            {
                foreach (var param in ctor.Signature.Parameters)
                {
                    blocked.ValueNames.Add(param.Name);
                }
                CollectStatementDeclarations(ctor.BodyStatements, blocked.ValueNames);
            }

            foreach (var method in provider.Methods)
            {
                blocked.ValueNames.Add(method.Signature.Name);
                foreach (var param in method.Signature.Parameters)
                {
                    blocked.ValueNames.Add(param.Name);
                }
                if (method.Signature.GenericArguments is { } genericArgs)
                {
                    foreach (var genericArg in genericArgs)
                    {
                        blocked.TypeNames.Add(genericArg.Name);
                    }
                }
                CollectStatementDeclarations(method.BodyStatements, blocked.ValueNames);
                CollectExpressionDeclarations(method.BodyExpression, blocked.ValueNames);
            }
        }

        private static void CollectStatementDeclarations(MethodBodyStatement? statement, HashSet<string> blocked)
        {
            if (statement is null)
            {
                return;
            }

            switch (statement)
            {
                case MethodBodyStatements statements:
                    foreach (var child in statements.Statements)
                    {
                        CollectStatementDeclarations(child, blocked);
                    }
                    break;
                case DeclareLocalFunctionStatement localFunc:
                    blocked.Add(localFunc.Name.RequestedName);
                    foreach (var param in localFunc.Parameters)
                    {
                        blocked.Add(param.Name);
                    }
                    CollectStatementDeclarations(localFunc.BodyStatement, blocked);
                    CollectExpressionDeclarations(localFunc.BodyExpression, blocked);
                    break;
                case ExpressionStatement exprStmt:
                    CollectExpressionDeclarations(exprStmt.Expression, blocked);
                    break;
                case IfStatement ifStmt:
                    CollectExpressionDeclarations(ifStmt.Condition, blocked);
                    CollectStatementDeclarations(ifStmt.Body, blocked);
                    break;
                case IfElseStatement ifElseStmt:
                    CollectStatementDeclarations(ifElseStmt.If, blocked);
                    CollectStatementDeclarations(ifElseStmt.Else, blocked);
                    break;
                case IfElsePreprocessorStatement preprocStmt:
                    CollectStatementDeclarations(preprocStmt.If, blocked);
                    CollectStatementDeclarations(preprocStmt.Else, blocked);
                    break;
                case ForEachStatement forEachStmt:
                    blocked.Add(forEachStmt.Item.RequestedName);
                    CollectExpressionDeclarations(forEachStmt.Enumerable, blocked);
                    CollectStatements(forEachStmt.Body, blocked);
                    break;
                case ForStatement forStmt:
                    CollectExpressionDeclarations(forStmt.IndexExpression, blocked);
                    CollectExpressionDeclarations(forStmt.Condition, blocked);
                    CollectExpressionDeclarations(forStmt.IncrementExpression, blocked);
                    CollectStatements(forStmt.Body, blocked);
                    break;
                case WhileStatement whileStmt:
                    CollectExpressionDeclarations(whileStmt.Condition, blocked);
                    CollectStatementDeclarations(whileStmt.Body, blocked);
                    break;
                case SwitchStatement switchStmt:
                    CollectExpressionDeclarations(switchStmt.MatchExpression, blocked);
                    foreach (var switchCase in switchStmt.Cases)
                    {
                        CollectStatementDeclarations(switchCase.Statement, blocked);
                    }
                    break;
                case TryCatchFinallyStatement tryStmt:
                    CollectStatementDeclarations(tryStmt.Try.Body, blocked);
                    foreach (var catchStmt in tryStmt.Catches)
                    {
                        CollectExpressionDeclarations(catchStmt.Exception, blocked);
                        CollectStatementDeclarations(catchStmt.Body, blocked);
                    }
                    CollectStatementDeclarations(tryStmt.Finally?.Body, blocked);
                    break;
                case UsingScopeStatement usingStmt:
                    blocked.Add(usingStmt.Variable.RequestedName);
                    CollectExpressionDeclarations(usingStmt.Value, blocked);
                    CollectStatements(usingStmt.Body, blocked);
                    break;
            }
        }

        private static void CollectStatements(IEnumerable<MethodBodyStatement> statements, HashSet<string> blocked)
        {
            foreach (var child in statements)
            {
                CollectStatementDeclarations(child, blocked);
            }
        }

        private static void CollectExpressionDeclarations(ValueExpression? expression, HashSet<string> blocked)
        {
            switch (expression)
            {
                case DeclarationExpression decl:
                    blocked.Add(decl.Variable.Declaration.RequestedName);
                    break;
                case AssignmentExpression assign:
                    CollectExpressionDeclarations(assign.Variable, blocked);
                    CollectExpressionDeclarations(assign.Value, blocked);
                    break;
                case InvokeMethodExpression invoke:
                    CollectExpressionDeclarations(invoke.InstanceReference, blocked);
                    foreach (var arg in invoke.Arguments)
                    {
                        CollectExpressionDeclarations(arg, blocked);
                    }
                    break;
                case NewInstanceExpression newExpr:
                    foreach (var param in newExpr.Parameters)
                    {
                        CollectExpressionDeclarations(param, blocked);
                    }
                    break;
                case BinaryOperatorExpression binary:
                    CollectExpressionDeclarations(binary.Left, blocked);
                    CollectExpressionDeclarations(binary.Right, blocked);
                    break;
                case UnaryOperatorExpression unary:
                    CollectExpressionDeclarations(unary.Operand, blocked);
                    break;
                case TernaryConditionalExpression ternary:
                    CollectExpressionDeclarations(ternary.Condition, blocked);
                    CollectExpressionDeclarations(ternary.Consequent, blocked);
                    CollectExpressionDeclarations(ternary.Alternative, blocked);
                    break;
                case KeywordExpression keyword:
                    CollectExpressionDeclarations(keyword.Expression, blocked);
                    break;
                case CastExpression cast:
                    CollectExpressionDeclarations(cast.Inner, blocked);
                    break;
                case MemberExpression member:
                    CollectExpressionDeclarations(member.Inner, blocked);
                    break;
                case ScopedApi scoped:
                    CollectExpressionDeclarations(scoped.Original, blocked);
                    break;
            }
        }

        private static void CollectTypeHierarchyMembers(
            CSharpType type,
            CompilationTypeNameIndex index,
            TypeScopeBlockedNames blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<string> visitedMetadataNames)
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                var metadataName = CompilationTypeNameIndex.GetFullMetadataName(current);
                if (!visitedMetadataNames.Add(metadataName))
                {
                    continue;
                }

                if (index.TryGetGeneratedProvider(metadataName, out var generatedProvider))
                {
                    CollectProviderWithHierarchy(generatedProvider, index, blocked, visitedProviders, visitedMetadataNames);
                }

                blocked.UnionWith(index.GetCompilationHierarchyMembers(metadataName));
            }
        }
    }
}
