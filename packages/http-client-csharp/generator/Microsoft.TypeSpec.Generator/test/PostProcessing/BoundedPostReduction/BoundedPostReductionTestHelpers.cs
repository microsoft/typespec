// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Simplification;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.PostProcessing.BoundedPostReduction;

internal static class BoundedPostReductionTestHelpers
{
    private static readonly Lazy<MetadataReference[]> s_trustedReferences = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    internal static CSharpCompilation CreateCompilation(
        string source,
        out SyntaxTree primaryTree,
        NullableContextOptions nullableContext = NullableContextOptions.Disable,
        DocumentationMode documentationMode = DocumentationMode.Parse,
        ReportDiagnostic? cs8019Reporting = null,
        SyntaxTreeOptionsProvider? optionsProvider = null,
        OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary,
        SourceCodeKind sourceCodeKind = SourceCodeKind.Regular,
        string? additionalSource = null)
    {
        var parseOptions = new CSharpParseOptions(
            languageVersion: LanguageVersion.Latest,
            documentationMode: documentationMode,
            kind: sourceCodeKind);
        primaryTree = CSharpSyntaxTree.ParseText(source, parseOptions);
        var trees = additionalSource is null
            ? new[] { primaryTree }
            : new[] { primaryTree, CSharpSyntaxTree.ParseText(additionalSource, parseOptions) };

        var specificOptions = cs8019Reporting.HasValue
            ? new Dictionary<string, ReportDiagnostic> { ["CS8019"] = cs8019Reporting.Value }
            : new Dictionary<string, ReportDiagnostic>();

        var compilationOptions = new CSharpCompilationOptions(
            outputKind,
            nullableContextOptions: nullableContext,
            specificDiagnosticOptions: specificOptions);
        if (optionsProvider is not null)
        {
            compilationOptions = compilationOptions.WithSyntaxTreeOptionsProvider(optionsProvider);
        }

        return CSharpCompilation.Create("BoundedPostReductionTest", trees, s_trustedReferences.Value, compilationOptions);
    }

    internal static string Reduce(
        string source,
        bool allowUnusedNormalImports = false,
        NullableContextOptions nullableContext = NullableContextOptions.Disable,
        DocumentationMode documentationMode = DocumentationMode.Parse,
        ReportDiagnostic? cs8019Reporting = null,
        SyntaxTreeOptionsProvider? optionsProvider = null,
        OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary,
        SourceCodeKind sourceCodeKind = SourceCodeKind.Regular,
        string? additionalSource = null)
    {
        var compilation = CreateCompilation(
            source,
            out var tree,
            nullableContext,
            documentationMode,
            cs8019Reporting,
            optionsProvider,
            outputKind,
            sourceCodeKind,
            additionalSource);
        var model = compilation.GetSemanticModel(tree);
        var reduced = BoundedPostReducer.Reduce(tree.GetRoot(), model, allowUnusedNormalImports);
        return reduced.ToFullString();
    }

    internal static void AssertRewrite(
        string source,
        string expected,
        bool allowUnusedNormalImports = false,
        NullableContextOptions nullableContext = NullableContextOptions.Disable,
        DocumentationMode documentationMode = DocumentationMode.Parse,
        ReportDiagnostic? cs8019Reporting = null,
        SyntaxTreeOptionsProvider? optionsProvider = null,
        string? additionalSource = null,
        bool verifyCleanRecompile = true)
    {
        var actual = Reduce(
            source,
            allowUnusedNormalImports,
            nullableContext,
            documentationMode,
            cs8019Reporting,
            optionsProvider,
            additionalSource: additionalSource);
        Assert.That(actual, Is.EqualTo(expected));

        if (verifyCleanRecompile)
        {
            var recompiled = CreateCompilation(
                actual,
                out _,
                nullableContext,
                documentationMode,
                cs8019Reporting,
                optionsProvider,
                additionalSource: additionalSource);
            var errors = recompiled.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.That(errors, Is.Empty, () => "Rewritten source failed to compile:\n" + string.Join("\n", errors.Select(e => e.ToString())));
        }
    }


}
