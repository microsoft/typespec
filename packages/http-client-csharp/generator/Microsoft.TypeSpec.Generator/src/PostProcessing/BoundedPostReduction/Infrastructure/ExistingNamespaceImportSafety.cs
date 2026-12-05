// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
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
    internal const string UnusedImportDiagnosticId = "CS8019";

    private static readonly ConditionalWeakTable<Compilation, Lazy<CompilationImportEnvironment>> s_environments = new();

    private readonly SyntaxNode _root;
    private readonly SemanticModel _model;
    private CompilationImportEnvironment? _environment;
    private bool _localAliasChecked;
    private bool _hasLocalUsingAlias;
    private bool _initialized;
    private bool _fastPathChecked;
    private (SyntaxNode Scope, INamespaceSymbol Namespace)[]? _fastPathImports;
    private (SyntaxNode Scope, INamespaceSymbol Namespace)[] _usedImports = [];
    private (SyntaxNode Scope, INamespaceSymbol Namespace)[] _activatableImports = [];
    private HashSet<string>? _aliases;

    internal ExistingNamespaceImportSafety(SyntaxNode root, SemanticModel model)
    {
        _root = root;
        _model = model;
    }

    internal bool HasNoAliasesOrExternsInCompilation
    {
        get
        {
            var env = GetEnvironment();
            return !env.HasExternAliases && !env.HasUnsupportedDirectives && !HasLocalUsingAlias();
        }
    }

    internal bool HasUnsupportedImportDirectives => GetEnvironment().HasUnsupportedDirectives;

    internal bool HasAliasConflict(SyntaxNode occurrence, string typeName)
    {
        if (HasNoAliasesOrExternsInCompilation)
        {
            return false;
        }

        _aliases ??= _root.DescendantNodes()
            .OfType<UsingDirectiveSyntax>()
            .Where(u => u.Alias != null)
            .Select(u => u.Alias!.Name.Identifier.ValueText)
            .ToHashSet();

        return _aliases.Contains(typeName) ||
            _model.LookupNamespacesAndTypes(occurrence.SpanStart, name: typeName).Any(s => s is IAliasSymbol);
    }

    internal static bool HasApplicableUsingAlias(SyntaxNode root, Compilation compilation) =>
        HasLocalUsingAlias(root) || GetEnvironment(compilation).HasGlobalUsingAlias;

    private static bool HasLocalUsingAlias(SyntaxNode root)
    {
        var ignored = false;
        var hasAlias = false;
        var ignoredGlobalAlias = false;
        var ignoredExtern = false;
        CompilationImportEnvironment.ScanContainer(root, ref ignored, ref hasAlias, ref ignoredGlobalAlias, ref ignoredExtern);
        return hasAlias;
    }

    private bool HasLocalUsingAlias()
    {
        if (!_localAliasChecked)
        {
            _localAliasChecked = true;
            _hasLocalUsingAlias = HasLocalUsingAlias(_root);
        }
        return _hasLocalUsingAlias;
    }

    internal bool HasUsedImport(SyntaxNode occurrence, INamespaceSymbol targetNamespace)
    {
        EnsureInitialized();
        return HasImport(_usedImports, occurrence, targetNamespace);
    }

    internal bool HasActivatableImport(SyntaxNode occurrence, INamespaceSymbol targetNamespace)
    {
        EnsureInitialized();
        return HasImport(_activatableImports, occurrence, targetNamespace);
    }

    internal bool HasUsedOrActivatableImport(SyntaxNode occurrence, INamespaceSymbol targetNamespace)
    {
        if (TryGetFastPathImports() is { } fastImports)
        {
            return HasImport(fastImports, occurrence, targetNamespace);
        }

        EnsureInitialized();
        return HasImport(_usedImports, occurrence, targetNamespace) ||
            HasImport(_activatableImports, occurrence, targetNamespace);
    }

    private CompilationImportEnvironment GetEnvironment() => _environment ??= GetEnvironment(_model.Compilation);

    private static CompilationImportEnvironment GetEnvironment(Compilation compilation) =>
        s_environments.GetValue(
            compilation,
            static c => new Lazy<CompilationImportEnvironment>(() => CompilationImportEnvironment.Analyze(c))).Value;

    private (SyntaxNode Scope, INamespaceSymbol Namespace)[]? TryGetFastPathImports()
    {
        if (_fastPathChecked)
        {
            return _fastPathImports;
        }
        _fastPathChecked = true;

        // When CS8019 is at its default Hidden severity with no overrides, no
        // global/static/extern directives, and no aliases anywhere in the compilation,
        // every lexical normal import is either already used or Hidden-CS8019-activatable.
        // This avoids computing full SemanticModel.GetDiagnostics() per document.
        var options = _model.Compilation.Options;
        var provider = options.SyntaxTreeOptionsProvider;
        if (_root.SyntaxTree.Options.DocumentationMode == DocumentationMode.None ||
            provider != null &&
            (provider.IsGenerated(_root.SyntaxTree, CancellationToken.None) != GeneratedKind.Unknown ||
             provider.TryGetDiagnosticValue(_root.SyntaxTree, UnusedImportDiagnosticId, CancellationToken.None, out _) ||
             provider.TryGetGlobalDiagnosticValue(UnusedImportDiagnosticId, CancellationToken.None, out _)) ||
            options.GeneralDiagnosticOption == ReportDiagnostic.Suppress ||
            options.SpecificDiagnosticOptions.TryGetValue(UnusedImportDiagnosticId, out var reporting) &&
            reporting is not (ReportDiagnostic.Default or ReportDiagnostic.Hidden))
        {
            return null;
        }

        var environment = GetEnvironment();
        if (environment.HasUnsupportedDirectives || HasLocalUsingAlias())
        {
            return null;
        }

        _fastPathImports = BindImports(CollectNormalImports(_root));
        return _fastPathImports;
    }

    private void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }
        _initialized = true;

        // Absence of CS8019 proves use only when the compiler reports it.
        // DocumentationMode.None omits it; suppression and unknown reporting
        // policies likewise cannot establish an already-used import.
        var options = _model.Compilation.Options;
        var provider = options.SyntaxTreeOptionsProvider;
        if (_root.SyntaxTree.Options.DocumentationMode == DocumentationMode.None ||
            provider != null &&
            (provider.IsGenerated(_root.SyntaxTree, CancellationToken.None) != GeneratedKind.Unknown ||
             provider.TryGetDiagnosticValue(_root.SyntaxTree, UnusedImportDiagnosticId, CancellationToken.None, out _) ||
             provider.TryGetGlobalDiagnosticValue(UnusedImportDiagnosticId, CancellationToken.None, out _)) ||
            options.GeneralDiagnosticOption == ReportDiagnostic.Suppress ||
            options.SpecificDiagnosticOptions.TryGetValue(UnusedImportDiagnosticId, out var reporting) && reporting == ReportDiagnostic.Suppress)
        {
            return;
        }

        var environment = GetEnvironment();
        if (environment.HasUnsupportedDirectives)
        {
            return;
        }

        var unused = _model.GetDiagnostics().Where(d => d.Id == UnusedImportDiagnosticId && d.Location.SourceTree == _root.SyntaxTree).ToArray();
        var imports = CollectNormalImports(_root);
        _usedImports = BindImports(imports.Where(u => !unused.Any(d => d.Location.SourceSpan.IntersectsWith(u.Span))));
        // Activation has a narrower environment than established import use. An
        // otherwise-unused alias must not become an accidental permission witness.
        if (!environment.HasAnyUsingAlias)
        {
            _activatableImports = BindImports(imports.Where(u =>
            {
                var diagnostics = unused.Where(d => d.Location.SourceSpan.IntersectsWith(u.Span)).ToArray();
                return diagnostics.Length > 0 && diagnostics.All(d =>
                    d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed);
            }));
        }
    }

    private (SyntaxNode Scope, INamespaceSymbol Namespace)[] BindImports(IEnumerable<UsingDirectiveSyntax> directives)
    {
        var bound = new List<(SyntaxNode Scope, INamespaceSymbol Namespace)>();
        foreach (var u in directives)
        {
            if (u.Parent != null && _model.GetSymbolInfo(u.Name!).Symbol is INamespaceSymbol ns &&
                _model.Compilation.GetCompilationNamespace(ns) is { } normalized)
            {
                bound.Add((u.Parent, normalized));
            }
        }
        return bound.ToArray();
    }

    private bool HasImport((SyntaxNode Scope, INamespaceSymbol Namespace)[] imports, SyntaxNode occurrence, INamespaceSymbol targetNamespace)
    {
        if (imports.Length == 0)
        {
            return false;
        }
        var normalizedTarget = _model.Compilation.GetCompilationNamespace(targetNamespace);
        foreach (var (scope, ns) in imports)
        {
            if (SymbolEqualityComparer.Default.Equals(ns, normalizedTarget) && IsWithinScope(occurrence, scope))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsWithinScope(SyntaxNode occurrence, SyntaxNode scope)
    {
        for (var current = occurrence.Parent; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, scope))
            {
                return true;
            }
        }
        return false;
    }

    private static UsingDirectiveSyntax[] CollectNormalImports(SyntaxNode root)
    {
        var result = new List<UsingDirectiveSyntax>();
        CollectFromContainer(root, result);
        return result.ToArray();

        static void CollectFromContainer(SyntaxNode node, List<UsingDirectiveSyntax> target)
        {
            switch (node)
            {
                case CompilationUnitSyntax unit:
                    foreach (var u in unit.Usings)
                    {
                        if (u.Alias == null && u.Name != null)
                        {
                            target.Add(u);
                        }
                    }
                    foreach (var member in unit.Members)
                    {
                        if (member is BaseNamespaceDeclarationSyntax ns)
                        {
                            CollectFromContainer(ns, target);
                        }
                    }
                    break;
                case BaseNamespaceDeclarationSyntax ns:
                    foreach (var u in ns.Usings)
                    {
                        if (u.Alias == null && u.Name != null)
                        {
                            target.Add(u);
                        }
                    }
                    foreach (var member in ns.Members)
                    {
                        if (member is BaseNamespaceDeclarationSyntax nested)
                        {
                            CollectFromContainer(nested, target);
                        }
                    }
                    break;
            }
        }
    }

    private sealed class CompilationImportEnvironment
    {
        internal bool HasUnsupportedDirectives { get; }
        internal bool HasAnyUsingAlias { get; }
        internal bool HasGlobalUsingAlias { get; }
        internal bool HasExternAliases { get; }

        private CompilationImportEnvironment(bool hasUnsupportedDirectives, bool hasAnyUsingAlias, bool hasGlobalUsingAlias, bool hasExternAliases)
        {
            HasUnsupportedDirectives = hasUnsupportedDirectives;
            HasAnyUsingAlias = hasAnyUsingAlias;
            HasGlobalUsingAlias = hasGlobalUsingAlias;
            HasExternAliases = hasExternAliases;
        }

        internal static CompilationImportEnvironment Analyze(Compilation compilation)
        {
            var hasUnsupported = false;
            var hasAlias = false;
            var hasGlobalAlias = false;
            var hasExtern = false;
            foreach (var tree in compilation.SyntaxTrees)
            {
                ScanContainer(tree.GetRoot(), ref hasUnsupported, ref hasAlias, ref hasGlobalAlias, ref hasExtern);
                if (hasUnsupported && hasAlias && hasGlobalAlias && hasExtern)
                {
                    break;
                }
            }
            return new CompilationImportEnvironment(hasUnsupported, hasAlias, hasGlobalAlias, hasExtern);
        }

        internal static void ScanContainer(SyntaxNode node, ref bool hasUnsupported, ref bool hasAlias, ref bool hasGlobalAlias, ref bool hasExtern)
        {
            switch (node)
            {
                case CompilationUnitSyntax unit:
                    if (unit.Externs.Count > 0)
                    {
                        hasUnsupported = true;
                        hasExtern = true;
                    }
                    ScanUsings(unit.Usings, ref hasUnsupported, ref hasAlias, ref hasGlobalAlias);
                    foreach (var member in unit.Members)
                    {
                        if (member is BaseNamespaceDeclarationSyntax ns)
                        {
                            ScanContainer(ns, ref hasUnsupported, ref hasAlias, ref hasGlobalAlias, ref hasExtern);
                        }
                    }
                    break;
                case BaseNamespaceDeclarationSyntax ns:
                    if (ns.Externs.Count > 0)
                    {
                        hasUnsupported = true;
                        hasExtern = true;
                    }
                    ScanUsings(ns.Usings, ref hasUnsupported, ref hasAlias, ref hasGlobalAlias);
                    foreach (var member in ns.Members)
                    {
                        if (member is BaseNamespaceDeclarationSyntax nested)
                        {
                            ScanContainer(nested, ref hasUnsupported, ref hasAlias, ref hasGlobalAlias, ref hasExtern);
                        }
                    }
                    break;
            }
        }

        private static void ScanUsings(SyntaxList<UsingDirectiveSyntax> usings, ref bool hasUnsupported, ref bool hasAlias, ref bool hasGlobalAlias)
        {
            foreach (var u in usings)
            {
                var isGlobal = u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword);
                if (isGlobal || u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                {
                    hasUnsupported = true;
                }
                if (u.Alias != null)
                {
                    hasAlias = true;
                    if (isGlobal)
                    {
                        hasGlobalAlias = true;
                    }
                }
            }
        }
    }
}
