// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator
{
    internal class MemberRemoverRewriter : CSharpSyntaxRewriter
    {
        public override SyntaxNode? Visit(SyntaxNode? node) => node switch
        {
            CompilationUnitSyntax cu => VisitCompilationUnit(cu),
            NamespaceDeclarationSyntax ns => VisitNamespaceDeclaration(ns),
            FileScopedNamespaceDeclarationSyntax fileNs => VisitFileScopedNamespaceDeclaration(fileNs),
            _ => node
        };

        public override SyntaxNode? VisitCompilationUnit(CompilationUnitSyntax node)
        {
            var members = VisitList(node.Members);
            if (!members.Any())
            {
                return SyntaxFactory.CompilationUnit();
            }
            return members == node.Members ? node : node.WithMembers(members);
        }

        public override SyntaxNode? VisitNamespaceDeclaration(NamespaceDeclarationSyntax node)
        {
            var members = VisitList(node.Members);
            if (!members.Any())
            {
                return null;
            }
            return members == node.Members ? node : node.WithMembers(members);
        }

        public override SyntaxNode? VisitFileScopedNamespaceDeclaration(FileScopedNamespaceDeclarationSyntax node)
        {
            var members = VisitList(node.Members);
            return members == node.Members ? node : node.WithMembers(members);
        }
    }
}
