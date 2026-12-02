// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.TypeSpec.Generator;

/// <summary>
/// Proves lexical use of existing namespace imports. Most callers require already-used
/// imports; explicitly opted-in callers can additionally activate an import with a proved,
/// unsuppressed Hidden CS8019. Neither profile permits new imports or reporting-policy changes.
/// </summary>
internal sealed class ExistingNamespaceImportSafety
{
    private readonly SemanticModel _model;
    private readonly UsingDirectiveSyntax[] _usedImports;
    private readonly UsingDirectiveSyntax[] _activatableImports = [];

    internal ExistingNamespaceImportSafety(SyntaxNode root, SemanticModel model)
    {
        _model = model;
        // Absence of CS8019 proves use only when the compiler reports it.
        // DocumentationMode.None omits it; suppression and unknown reporting
        // policies likewise cannot establish an already-used import.
        var options = model.Compilation.Options;
        var provider = options.SyntaxTreeOptionsProvider;
        if (root.SyntaxTree.Options.DocumentationMode == DocumentationMode.None ||
            provider != null &&
            (provider.IsGenerated(root.SyntaxTree, CancellationToken.None) != GeneratedKind.Unknown ||
             provider.TryGetDiagnosticValue(root.SyntaxTree, "CS8019", CancellationToken.None, out _) ||
             provider.TryGetGlobalDiagnosticValue("CS8019", CancellationToken.None, out _)) ||
            options.GeneralDiagnosticOption == ReportDiagnostic.Suppress ||
            options.SpecificDiagnosticOptions.TryGetValue("CS8019", out var reporting) && reporting == ReportDiagnostic.Suppress)
        {
            _usedImports = [];
            return;
        }
        // Global aliases/imports can affect other documents. Do not treat a local
        // namespace import as authoritative for these environments yet.
        if (model.Compilation.SyntaxTrees.Any(t => t.GetRoot().DescendantNodes().Any(n =>
            n is ExternAliasDirectiveSyntax || n is UsingDirectiveSyntax u &&
            (u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) || u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)))))
        {
            _usedImports = [];
            return;
        }
        var unused = model.GetDiagnostics().Where(d => d.Id == "CS8019" && d.Location.SourceTree == root.SyntaxTree).ToArray();
        var imports = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Where(u => u.Alias == null && u.Name != null).ToArray();
        _usedImports = imports.Where(u => !unused.Any(d => d.Location.SourceSpan.IntersectsWith(u.Span))).ToArray();
        // Activation has a narrower environment than established import use. An
        // otherwise-unused alias must not become an accidental permission witness.
        if (!model.Compilation.SyntaxTrees.Any(t => t.GetRoot().DescendantNodes()
            .OfType<UsingDirectiveSyntax>().Any(u => u.Alias != null)))
        {
            _activatableImports = imports.Where(u =>
            {
                var diagnostics = unused.Where(d => d.Location.SourceSpan.IntersectsWith(u.Span)).ToArray();
                return diagnostics.Length > 0 && diagnostics.All(d =>
                    d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed);
            }).ToArray();
        }
    }

    internal bool HasUsedImport(SyntaxNode occurrence, INamespaceSymbol targetNamespace) =>
        HasImport(_usedImports, occurrence, targetNamespace);

    internal bool HasActivatableImport(SyntaxNode occurrence, INamespaceSymbol targetNamespace) =>
        HasImport(_activatableImports, occurrence, targetNamespace);

    private bool HasImport(UsingDirectiveSyntax[] imports, SyntaxNode occurrence, INamespaceSymbol targetNamespace)
    {
        var scopes = new HashSet<SyntaxNode>(occurrence.Ancestors().Where(n => n is BaseNamespaceDeclarationSyntax or CompilationUnitSyntax));
        return imports.Any(u => u.Parent != null && scopes.Contains(u.Parent) &&
            SymbolEqualityComparer.Default.Equals(_model.GetSymbolInfo(u.Name!).Symbol,
                _model.Compilation.GetCompilationNamespace(targetNamespace)));
    }
}
