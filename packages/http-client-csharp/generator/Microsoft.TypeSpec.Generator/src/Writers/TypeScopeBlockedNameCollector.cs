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
        internal static HashSet<string> Collect(TypeProvider provider, CompilationTypeNameIndex index)
        {
            var blocked = new HashSet<string>(index.ObjectMemberNames, StringComparer.Ordinal);
            var visitedProviders = new HashSet<TypeProvider>(ReferenceEqualityComparer.Instance);
            var visitedMetadataNames = new HashSet<string>(StringComparer.Ordinal);

            var owner = provider.SerializationProviderOwner ?? provider;
            HashSet<string>? enclosingDeclared = null;
            if (owner.DeclaringTypeProvider is not null)
            {
                var declaringChain = new List<TypeProvider>();
                for (var declaring = owner.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
                {
                    declaringChain.Add(declaring);
                }

                for (int i = declaringChain.Count - 1; i >= 0; i--)
                {
                    enclosingDeclared = CollectProviderWithHierarchy(
                        declaringChain[i],
                        index,
                        blocked,
                        visitedProviders,
                        visitedMetadataNames,
                        enclosingDeclared);
                }
            }

            CollectProviderWithHierarchy(owner, index, blocked, visitedProviders, visitedMetadataNames, enclosingDeclared);
            CollectProviderWithHierarchy(provider, index, blocked, visitedProviders, visitedMetadataNames, enclosingDeclared);

            return blocked;
        }

        private static HashSet<string>? CollectProviderWithHierarchy(
            TypeProvider? provider,
            CompilationTypeNameIndex index,
            HashSet<string> blocked,
            HashSet<TypeProvider> visitedProviders,
            HashSet<string> visitedMetadataNames,
            HashSet<string>? enclosingDeclared = null)
        {
            if (provider is null || !visitedProviders.Add(provider))
            {
                return enclosingDeclared;
            }

            var typeDeclared = CollectDeclaredMembers(provider, blocked, enclosingDeclared);

            foreach (var serialization in provider.SerializationProviders)
            {
                CollectProviderWithHierarchy(serialization, index, blocked, visitedProviders, visitedMetadataNames, enclosingDeclared);
            }

            foreach (var nested in provider.NestedTypes)
            {
                AddBlockedName(nested.Type.Name, blocked);
                CollectProviderWithHierarchy(nested, index, blocked, visitedProviders, visitedMetadataNames, typeDeclared);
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
            return typeDeclared;
        }

        private static HashSet<string>? CollectDeclaredMembers(
            TypeProvider provider,
            HashSet<string> blocked,
            HashSet<string>? enclosingDeclared)
        {
            if (provider.DeclaringTypeProvider is not null)
            {
                AddBlockedName(provider.Type.Name, blocked);
            }

            foreach (var typeArg in provider.Type.Arguments)
            {
                AddBlockedName(typeArg.Name, blocked);
            }

            HashSet<string>? typeDeclared = enclosingDeclared is not null
                ? new HashSet<string>(enclosingDeclared, StringComparer.Ordinal)
                : null;
            if (provider.Fields.Count > 0)
            {
                typeDeclared ??= new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in provider.Fields)
                {
                    AddDeclarationName(field.Name, typeDeclared, blocked);
                    CollectExpressionDeclarations(field.InitializationValue, typeDeclared, blocked);
                }
            }

            var memberDeclared = new HashSet<string>(StringComparer.Ordinal);

            foreach (var property in provider.Properties)
            {
                AddBlockedName(property.Name, blocked);
                var indexerParam = (property as IndexPropertyProvider)?.IndexerParameter;
                switch (property.Body)
                {
                    case AutoPropertyBody { InitializationExpression: { } initExpr }:
                        typeDeclared ??= new HashSet<string>(StringComparer.Ordinal);
                        CollectExpressionDeclarations(initExpr, typeDeclared, blocked);
                        break;
                    case MethodPropertyBody methodBody:
                        ResetMemberScope(memberDeclared, typeDeclared, indexerParam, blocked);
                        CollectStatementDeclarations(methodBody.Getter, memberDeclared, blocked);
                        if (methodBody.Setter is not null)
                        {
                            blocked.Add("value");
                            ResetMemberScope(memberDeclared, typeDeclared, indexerParam, blocked);
                            CollectStatementDeclarations(methodBody.Setter, memberDeclared, blocked);
                        }
                        break;
                    case ExpressionPropertyBody exprBody:
                        ResetMemberScope(memberDeclared, typeDeclared, indexerParam, blocked);
                        CollectExpressionDeclarations(exprBody.Getter, memberDeclared, blocked);
                        if (exprBody.Setter is not null)
                        {
                            blocked.Add("value");
                            CollectExpressionDeclarations(exprBody.Setter, memberDeclared, blocked);
                        }
                        break;
                }
            }

            foreach (var ctor in provider.Constructors)
            {
                ResetMemberScope(memberDeclared, typeDeclared);
                foreach (var param in ctor.Signature.Parameters)
                {
                    AddParameterName(param, memberDeclared, blocked);
                }
                if (ctor.Signature.Initializer is { } initializer)
                {
                    foreach (var arg in initializer.Arguments)
                    {
                        CollectExpressionDeclarations(arg, memberDeclared, blocked);
                    }
                }
                CollectStatementDeclarations(ctor.BodyStatements, memberDeclared, blocked);
                CollectExpressionDeclarations(ctor.BodyExpression, memberDeclared, blocked);
            }

            foreach (var method in provider.Methods)
            {
                AddBlockedName(method.Signature.Name, blocked);
                ResetMemberScope(memberDeclared, typeDeclared);
                foreach (var param in method.Signature.Parameters)
                {
                    AddParameterName(param, memberDeclared, blocked);
                }
                if (method.Signature.GenericArguments is { } genericArgs)
                {
                    foreach (var genericArg in genericArgs)
                    {
                        AddBlockedName(genericArg.Name, blocked);
                    }
                }
                CollectStatementDeclarations(method.BodyStatements, memberDeclared, blocked);
                CollectExpressionDeclarations(method.BodyExpression, memberDeclared, blocked);
            }

            return typeDeclared;
        }

        private static void ResetMemberScope(
            HashSet<string> memberDeclared,
            HashSet<string>? typeDeclared,
            ParameterProvider? indexerParameter = null,
            HashSet<string>? blocked = null)
        {
            memberDeclared.Clear();
            if (typeDeclared is not null)
            {
                memberDeclared.UnionWith(typeDeclared);
            }

            if (indexerParameter is not null && blocked is not null)
            {
                AddParameterName(indexerParameter, memberDeclared, blocked);
            }
        }

        private static void AddParameterName(ParameterProvider parameter, HashSet<string> scopeDeclared, HashSet<string> blocked)
        {
            AddBlockedName(parameter.Name, blocked);
            AddDeclarationName(parameter.AsVariable().Declaration.RequestedName, scopeDeclared, blocked);
        }

        private static void CollectStatementDeclarations(MethodBodyStatement? statement, HashSet<string> scopeDeclared, HashSet<string> blocked)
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
                        CollectStatementDeclarations(child, scopeDeclared, blocked);
                    }
                    break;
                case DeclareLocalFunctionStatement localFunc:
                    AddDeclarationName(localFunc.Name.RequestedName, scopeDeclared, blocked);
                    foreach (var param in localFunc.Parameters)
                    {
                        AddDeclarationName(param.Name, scopeDeclared, blocked);
                    }
                    CollectStatementDeclarations(localFunc.BodyStatement, scopeDeclared, blocked);
                    CollectExpressionDeclarations(localFunc.BodyExpression, scopeDeclared, blocked);
                    break;
                case ExpressionStatement exprStmt:
                    CollectExpressionDeclarations(exprStmt.Expression, scopeDeclared, blocked);
                    break;
                case IfStatement ifStmt:
                    CollectExpressionDeclarations(ifStmt.Condition, scopeDeclared, blocked);
                    CollectStatementDeclarations(ifStmt.Body, scopeDeclared, blocked);
                    break;
                case IfElseStatement ifElseStmt:
                    CollectStatementDeclarations(ifElseStmt.If, scopeDeclared, blocked);
                    foreach (var elseIf in ifElseStmt.ElseIfs)
                    {
                        CollectStatementDeclarations(elseIf, scopeDeclared, blocked);
                    }
                    CollectStatementDeclarations(ifElseStmt.Else, scopeDeclared, blocked);
                    break;
                case IfElsePreprocessorStatement preprocStmt:
                    CollectStatementDeclarations(preprocStmt.If, scopeDeclared, blocked);
                    CollectStatementDeclarations(preprocStmt.Else, scopeDeclared, blocked);
                    break;
                case ForEachStatement forEachStmt:
                    AddDeclarationName(forEachStmt.Item.RequestedName, scopeDeclared, blocked);
                    CollectExpressionDeclarations(forEachStmt.Enumerable, scopeDeclared, blocked);
                    CollectStatements(forEachStmt.Body, scopeDeclared, blocked);
                    break;
                case ForStatement forStmt:
                    CollectExpressionDeclarations(forStmt.IndexExpression, scopeDeclared, blocked);
                    CollectExpressionDeclarations(forStmt.Condition, scopeDeclared, blocked);
                    CollectExpressionDeclarations(forStmt.IncrementExpression, scopeDeclared, blocked);
                    CollectStatements(forStmt.Body, scopeDeclared, blocked);
                    break;
                case WhileStatement whileStmt:
                    CollectExpressionDeclarations(whileStmt.Condition, scopeDeclared, blocked);
                    CollectStatementDeclarations(whileStmt.Body, scopeDeclared, blocked);
                    break;
                case DoWhileStatement doWhileStmt:
                    CollectStatementDeclarations(doWhileStmt.Body, scopeDeclared, blocked);
                    CollectExpressionDeclarations(doWhileStmt.Condition, scopeDeclared, blocked);
                    break;
                case SuppressionStatement suppressionStmt:
                    CollectStatementDeclarations(suppressionStmt.Inner, scopeDeclared, blocked);
                    break;
                case SwitchStatement switchStmt:
                    CollectExpressionDeclarations(switchStmt.MatchExpression, scopeDeclared, blocked);
                    foreach (var switchCase in switchStmt.Cases)
                    {
                        CollectStatementDeclarations(switchCase, scopeDeclared, blocked);
                    }
                    break;
                case SwitchCaseStatement switchCaseStmt:
                    foreach (var match in switchCaseStmt.Matches)
                    {
                        CollectExpressionDeclarations(match, scopeDeclared, blocked);
                    }
                    CollectStatementDeclarations(switchCaseStmt.Statement, scopeDeclared, blocked);
                    break;
                case TryCatchFinallyStatement tryStmt:
                    CollectStatementDeclarations(tryStmt.Try.Body, scopeDeclared, blocked);
                    foreach (var catchStmt in tryStmt.Catches)
                    {
                        CollectExpressionDeclarations(catchStmt.Exception, scopeDeclared, blocked);
                        CollectStatementDeclarations(catchStmt.Body, scopeDeclared, blocked);
                    }
                    CollectStatementDeclarations(tryStmt.Finally?.Body, scopeDeclared, blocked);
                    break;
                case UsingScopeStatement usingStmt:
                    AddDeclarationName(usingStmt.Variable.RequestedName, scopeDeclared, blocked);
                    CollectExpressionDeclarations(usingStmt.Value, scopeDeclared, blocked);
                    CollectStatements(usingStmt.Body, scopeDeclared, blocked);
                    break;
                case YieldReturnStatement yieldStmt:
                    CollectExpressionDeclarations(yieldStmt.Value, scopeDeclared, blocked);
                    break;
            }
        }

        private static void CollectStatements(IEnumerable<MethodBodyStatement> statements, HashSet<string> scopeDeclared, HashSet<string> blocked)
        {
            foreach (var child in statements)
            {
                CollectStatementDeclarations(child, scopeDeclared, blocked);
            }
        }

        private static void CollectExpressionDeclarations(ValueExpression? expression, HashSet<string> scopeDeclared, HashSet<string> blocked)
        {
            switch (expression)
            {
                case DeclarationExpression decl:
                    AddDeclarationName(decl.Variable.Declaration.RequestedName, scopeDeclared, blocked);
                    break;
                case VariableTupleExpression tupleExpr:
                    foreach (var variable in tupleExpr.Variables)
                    {
                        AddDeclarationName(variable.Declaration.RequestedName, scopeDeclared, blocked);
                    }
                    break;
                case FuncExpression funcExpr:
                    foreach (var param in funcExpr.Parameters)
                    {
                        if (param is not null)
                        {
                            AddDeclarationName(param.RequestedName, scopeDeclared, blocked);
                        }
                    }
                    CollectExpressionDeclarations(funcExpr.Inner, scopeDeclared, blocked);
                    break;
                case AssignmentExpression assign:
                    CollectExpressionDeclarations(assign.Variable, scopeDeclared, blocked);
                    CollectExpressionDeclarations(assign.Value, scopeDeclared, blocked);
                    break;
                case InvokeMethodExpression invoke:
                    CollectExpressionDeclarations(invoke.InstanceReference, scopeDeclared, blocked);
                    foreach (var arg in invoke.Arguments)
                    {
                        CollectExpressionDeclarations(arg, scopeDeclared, blocked);
                    }
                    break;
                case NewInstanceExpression newExpr:
                    foreach (var param in newExpr.Parameters)
                    {
                        CollectExpressionDeclarations(param, scopeDeclared, blocked);
                    }
                    CollectExpressionDeclarations(newExpr.InitExpression, scopeDeclared, blocked);
                    break;
                case ObjectInitializerExpression objInit:
                    foreach (var kvp in objInit.Values)
                    {
                        CollectExpressionDeclarations(kvp.Key, scopeDeclared, blocked);
                        CollectExpressionDeclarations(kvp.Value, scopeDeclared, blocked);
                    }
                    break;
                case CollectionInitializerExpression collInit:
                    foreach (var item in collInit.Items)
                    {
                        CollectExpressionDeclarations(item, scopeDeclared, blocked);
                    }
                    break;
                case NewArrayExpression newArray:
                    CollectExpressionDeclarations(newArray.Size, scopeDeclared, blocked);
                    CollectExpressionDeclarations(newArray.Items, scopeDeclared, blocked);
                    break;
                case ArrayInitializerExpression arrayInit:
                    if (arrayInit.Elements is { } elements)
                    {
                        foreach (var element in elements)
                        {
                            CollectExpressionDeclarations(element, scopeDeclared, blocked);
                        }
                    }
                    break;
                case BinaryOperatorExpression binary:
                    CollectExpressionDeclarations(binary.Left, scopeDeclared, blocked);
                    CollectExpressionDeclarations(binary.Right, scopeDeclared, blocked);
                    break;
                case UnaryOperatorExpression unary:
                    CollectExpressionDeclarations(unary.Operand, scopeDeclared, blocked);
                    break;
                case TernaryConditionalExpression ternary:
                    CollectExpressionDeclarations(ternary.Condition, scopeDeclared, blocked);
                    CollectExpressionDeclarations(ternary.Consequent, scopeDeclared, blocked);
                    CollectExpressionDeclarations(ternary.Alternative, scopeDeclared, blocked);
                    break;
                case KeywordExpression keyword:
                    CollectExpressionDeclarations(keyword.Expression, scopeDeclared, blocked);
                    break;
                case CastExpression cast:
                    CollectExpressionDeclarations(cast.Inner, scopeDeclared, blocked);
                    break;
                case AsExpression asExpr:
                    CollectExpressionDeclarations(asExpr.Inner, scopeDeclared, blocked);
                    break;
                case MemberExpression member:
                    CollectExpressionDeclarations(member.Inner, scopeDeclared, blocked);
                    break;
                case NullConditionalExpression nullCond:
                    CollectExpressionDeclarations(nullCond.Inner, scopeDeclared, blocked);
                    break;
                case ArgumentExpression argExpr:
                    CollectExpressionDeclarations(argExpr.Expression, scopeDeclared, blocked);
                    break;
                case PositionalParameterReferenceExpression posParam:
                    CollectExpressionDeclarations(posParam.ParameterValue, scopeDeclared, blocked);
                    break;
                case IndexerExpression indexer:
                    CollectExpressionDeclarations(indexer.Inner, scopeDeclared, blocked);
                    CollectExpressionDeclarations(indexer.Index, scopeDeclared, blocked);
                    if (indexer.Elements is { } indexerElements)
                    {
                        foreach (var element in indexerElements)
                        {
                            CollectExpressionDeclarations(element, scopeDeclared, blocked);
                        }
                    }
                    break;
                case SwitchExpression switchExpr:
                    CollectExpressionDeclarations(switchExpr.MatchExpression, scopeDeclared, blocked);
                    foreach (var switchCase in switchExpr.Cases)
                    {
                        CollectExpressionDeclarations(switchCase, scopeDeclared, blocked);
                    }
                    break;
                case SwitchCaseExpression switchCaseExpr:
                    CollectExpressionDeclarations(switchCaseExpr.Case, scopeDeclared, blocked);
                    CollectExpressionDeclarations(switchCaseExpr.Expression, scopeDeclared, blocked);
                    break;
                case SwitchCaseWhenExpression switchWhenExpr:
                    CollectExpressionDeclarations(switchWhenExpr.Case, scopeDeclared, blocked);
                    CollectExpressionDeclarations(switchWhenExpr.Condition, scopeDeclared, blocked);
                    break;
                case TupleExpression tuple:
                    foreach (var item in tuple.ValueExpressions)
                    {
                        CollectExpressionDeclarations(item, scopeDeclared, blocked);
                    }
                    break;
                case FormattableStringExpression formattable:
                    foreach (var arg in formattable.Args)
                    {
                        CollectExpressionDeclarations(arg, scopeDeclared, blocked);
                    }
                    break;
                case ScopedApi scoped:
                    CollectExpressionDeclarations(scoped.Original, scopeDeclared, blocked);
                    break;
                case IndexableExpression indexable:
                    CollectExpressionDeclarations(indexable.Original, scopeDeclared, blocked);
                    break;
                case ListExpression list:
                    CollectExpressionDeclarations(list.Original, scopeDeclared, blocked);
                    break;
                case DictionaryExpression dict:
                    CollectExpressionDeclarations(dict.Original, scopeDeclared, blocked);
                    break;
                case KeyValuePairExpression kvp:
                    CollectExpressionDeclarations(kvp.Original, scopeDeclared, blocked);
                    break;
                case TryExpression tryExpr:
                    CollectStatementDeclarations(tryExpr.Body, scopeDeclared, blocked);
                    break;
                case CatchExpression catchExpr:
                    CollectExpressionDeclarations(catchExpr.Exception, scopeDeclared, blocked);
                    CollectStatementDeclarations(catchExpr.Body, scopeDeclared, blocked);
                    break;
                case FinallyExpression finallyExpr:
                    CollectStatementDeclarations(finallyExpr.Body, scopeDeclared, blocked);
                    break;
            }
        }

        private static void AddDeclarationName(string requestedName, HashSet<string> scopeDeclared, HashSet<string> blocked)
        {
            if (scopeDeclared.Add(requestedName))
            {
                AddBlockedName(requestedName, blocked);
                return;
            }

            // CodeWriter.GetTemporaryVariable disambiguates duplicate CodeWriterDeclarations by appending 0..(MaxTemporaryVariableSuffix - 1).
            for (int i = 0; i < CodeWriter.MaxTemporaryVariableSuffix; i++)
            {
                var candidate = requestedName + i;
                if (scopeDeclared.Add(candidate))
                {
                    AddBlockedName(candidate, blocked);
                    return;
                }
            }
        }

        private static void AddBlockedName(string name, HashSet<string> blocked)
        {
            blocked.Add(name.Length > 0 && name[0] == '@' ? name[1..] : name);
        }

        private static void CollectTypeHierarchyMembers(
            CSharpType type,
            CompilationTypeNameIndex index,
            HashSet<string> blocked,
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
