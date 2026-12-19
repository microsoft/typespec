// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests
{
    internal static class CompilationHelpers
    {
        internal static Assembly CompileGeneratedCode(ScmCodeModelGenerator generator, params SyntaxTree[] customSources)
        {
            var providers = new HashSet<TypeProvider>();
            foreach (var provider in generator.OutputLibrary.TypeProviders)
            {
                if (provider is Utf8JsonBinaryContentDefinition or BinaryContentHelperDefinition)
                {
                    continue;
                }
                providers.Add(provider);
                providers.UnionWith(provider.SerializationProviders);
            }
            var trees = providers.Select(provider => new TypeProviderWriter(provider).Write())
                .Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name)).Concat(customSources)
                .Append(CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile(method: "AssemblyInfo")));
            var locations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string assemblies)
            {
                locations.UnionWith(assemblies.Split(Path.PathSeparator));
            }
            locations.UnionWith(AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && assembly.Location.Length > 0).Select(assembly => assembly.Location));
            var compilation = CSharpCompilation.Create("GeneratedNaming_" + Guid.NewGuid().ToString("N"), trees,
                locations.Select(path => MetadataReference.CreateFromFile(path)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Disable));
            var generators = Assembly.Load("System.ClientModel.SourceGeneration").GetTypes()
                .Where(type => type.IsDefined(typeof(GeneratorAttribute))).Select(type => Activator.CreateInstance(type) switch
                {
                    ISourceGenerator source => source,
                    IIncrementalGenerator incremental => incremental.AsSourceGenerator(),
                    _ => throw new AssertionException($"Unsupported source generator {type.FullName}.")
                });
            CSharpGeneratorDriver.Create(generators).RunGeneratorsAndUpdateCompilation(compilation,
                out var generated, out var diagnostics);
            Assert.IsEmpty(diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
            using var stream = new MemoryStream();
            var result = generated.Emit(stream);
            Assert.IsTrue(result.Success, string.Join(Environment.NewLine,
                result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
            return Assembly.Load(stream.ToArray());
        }
    }
}
