// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests;

[TestFixture]
public class ObjectCreationTypeReductionTests
{
    [TestCase("namespace Example { public class D {} public class C { public object M() => new global::Example.D(); } }", "global::Example.D", "D")]
    [TestCase("using System.Collections.Generic; namespace Example { public class C { public object M() => new global::System.Collections.Generic.List<int>(); } }", "global::System.Collections.Generic.List", "List")]
    [TestCase("using System.Collections.Generic; namespace Example { public class C { public object M() => new global::System.Collections.Generic.Dictionary<string, object>(); } }", "global::System.Collections.Generic.Dictionary", "Dictionary")]
    [TestCase("#pragma warning disable SAMPLE0001\nnamespace Example { public class D {} public class C { public object M() => new global::Example.D(); } }\n#pragma warning restore SAMPLE0001", "global::Example.D", "D")]
    public void ObjectCreationShortensScalarAndGenericOuterNames(string source, string qualified, string shortened)
    {
        var allowHidden = source.Contains("using System.Collections.Generic;");
        AssertRewrite(source, source.Replace(qualified, shortened), allowHiddenUnusedRemoval: allowHidden);
    }

    [TestCase("#pragma warning disable CS8019\nusing System.Collections.Generic; namespace Example { public class C { public object M() => new global::System.Collections.Generic.List<int>(); } }\n#pragma warning restore CS8019")]
    [TestCase("#pragma warning disable\nnamespace Example { public class D {} public class C { public object M() => new global::Example.D(); } }")]
    [TestCase("#define X\nnamespace Example { public class D {} public class C { public object M() => new global::Example.D(); } }")]
    [TestCase("using D = Other.D; namespace Other { public class D {} } namespace Example { public class D {} public class C { public object M() => new global::Example.D(); } }")]
    [TestCase("namespace Example { public class D {} public class C { public class D {} public object M() => new global::Example.D(); } }")]
    [TestCase("namespace Example { public class D {} public class C { public object M() => new global::Example./* keep */D(); } }")]
    [TestCase("namespace Example { public class Box<T> {} public class C { public object M() => new global::Example.Box</* keep */int>(); } }")]
    public void UnsafePragmasAliasesShadowsAndTriviaRetainCreationSource(string source)
    {
        AssertRewrite(source, source);
    }

    [Test]
    public void CallerArgumentExpressionCaptureRetainsCreationType()
    {
        const string source = "using System.Runtime.CompilerServices; namespace Example { public class D {} public class C { private static string Capture(object value, [CallerArgumentExpression(\"value\")] string text = null) => text; public static string Entry() => Capture(new global::Example.D()); } }";
        AssertRewrite(source, source, runtimeType: "Example.C", expectedRuntime: "new global::Example.D()");
    }

    private static void AssertRewrite(string source, string expected, bool allowHiddenUnusedRemoval = false,
        string? runtimeType = null, object? expectedRuntime = null)
    {
        CSharpCompilation Compile(SyntaxTree tree)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
            return CSharpCompilation.Create("ObjectCreationFixture", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        }
        var tree = CSharpSyntaxTree.ParseText(source); var before = Compile(tree); var model = before.GetSemanticModel(tree);
        var creations = tree.GetRoot().DescendantNodes().OfType<ObjectCreationExpressionSyntax>().ToArray();
        Assert.That(creations, Is.Not.Empty);
        foreach (var creation in creations)
        {
            Assert.That(model.GetOperation(creation), Is.InstanceOf<IObjectCreationOperation>());
            Assert.That(((IObjectCreationOperation)model.GetOperation(creation)!).Constructor, Is.Not.Null);
        }
        static string[] Operations(CSharpCompilation compilation)
        {
            var tree = compilation.SyntaxTrees.Single(); var model = compilation.GetSemanticModel(tree);
            return tree.GetRoot().DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Select(c =>
            {
                var op = (IObjectCreationOperation)model.GetOperation(c)!;
                return $"{op.Constructor!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}|{op.Type!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}";
            }).ToArray();
        }
        using var a = new MemoryStream(); var aEmit = before.Emit(a);
        Assert.That(aEmit.Success, Is.True, string.Join(Environment.NewLine, aEmit.Diagnostics));
        var result = BoundedPostReducer.Reduce(tree.GetRoot(), model, allowUnusedNormalImports: true);
        var after = Compile(CSharpSyntaxTree.ParseText(result.ToFullString()));
        Assert.That(Operations(after), Is.EqualTo(Operations(before)));
        static bool HiddenUnused(Diagnostic d) => d.Id == "CS8019" && d.Severity == DiagnosticSeverity.Hidden && !d.IsSuppressed;
        string[] Diagnostics(System.Collections.Generic.IEnumerable<Diagnostic> diagnostics) => diagnostics
            .Where(d => !allowHiddenUnusedRemoval || !HiddenUnused(d))
            .Select(d => $"{d.Id}:{d.Severity}:{d.IsSuppressed}:{d.GetMessage()}").OrderBy(x => x).ToArray();
        Assert.That(after.GetDiagnostics().Count(HiddenUnused), Is.LessThanOrEqualTo(before.GetDiagnostics().Count(HiddenUnused)));
        Assert.That(Diagnostics(after.GetDiagnostics()), Is.EqualTo(Diagnostics(before.GetDiagnostics())));
        using var b = new MemoryStream(); var bEmit = after.Emit(b);
        Assert.That(bEmit.Success, Is.True, string.Join(Environment.NewLine, bEmit.Diagnostics));
        if (runtimeType is not null)
        {
            object? Execute(byte[] bytes) => Assembly.Load(bytes).GetType(runtimeType)!.GetMethod("Entry")!.Invoke(null, null);
            Assert.That(Execute(a.ToArray()), Is.EqualTo(expectedRuntime));
            Assert.That(Execute(b.ToArray()), Is.EqualTo(expectedRuntime));
        }
        Assert.That(result.ToFullString(), Is.EqualTo(expected));
    }
}
