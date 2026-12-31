// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Tests.Statements
{
    public class AttributeStatementTests
    {
        public AttributeStatementTests()
        {
            MockHelpers.LoadMockGenerator();
        }

        [Test]
        public void AttributeStatementWithNoArgument()
        {
            var attributeStatement = new AttributeStatement(typeof(ObsoleteAttribute));

            using var writer = new CodeWriter();
            attributeStatement.Write(writer);

            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [Test]
        public void AttributeStatementWithOneArgument()
        {
            var attributeStatement = new AttributeStatement(typeof(ObsoleteAttribute), Literal("This is obsolete"));

            using var writer = new CodeWriter();
            attributeStatement.Write(writer);

            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [Test]
        public void AttributeStatementWithMultipleArguments()
        {
            var attributeStatement = new AttributeStatement(typeof(ObsoleteAttribute), Literal("This is obsolete"), Literal(true));

            using var writer = new CodeWriter();
            attributeStatement.Write(writer);

            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [Test]
        public void AttributeStatementWithOneNamedArgument()
        {
            var attributeStatement = new AttributeStatement(typeof(ObsoleteAttribute),
                [
                    new KeyValuePair<string, ValueExpression>("DiagnosticId", Literal("TypeSpecGenerator001"))
                ]);

            using var writer = new CodeWriter();
            attributeStatement.Write(writer);

            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [Test]
        public void AttributeStatementWithNamedArguments()
        {
            var attributeStatement = new AttributeStatement(typeof(ObsoleteAttribute),
                [
                    new KeyValuePair<string, ValueExpression>("DiagnosticId", Literal("TypeSpecGenerator001")),
                    new KeyValuePair<string, ValueExpression>("UrlFormat", Literal("my-format"))
                ]);

            using var writer = new CodeWriter();
            attributeStatement.Write(writer);

            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [Test]
        public void AttributeStatementWithArgumentsAndNamedArguments()
        {
            var attributeStatement = new AttributeStatement(typeof(ObsoleteAttribute), [Literal("This is obsolete"), Literal(true)],
                [
                    new KeyValuePair<string, ValueExpression>("DiagnosticId", Literal("TypeSpecGenerator001")),
                    new KeyValuePair<string, ValueExpression>("UrlFormat", Literal("my-format"))
                ]);

            using var writer = new CodeWriter();
            attributeStatement.Write(writer);

            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [TestCase(EditorBrowsableState.Never)]
        [TestCase(EditorBrowsableState.Advanced)]
        public void SymbolBackedEditorBrowsableArgumentCompilesAsEnum(EditorBrowsableState state)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
            var original = CSharpCompilation.Create("LastContract",
            [
                CSharpSyntaxTree.ParseText($$"""
                public static class Factory
                {
                    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.{{state}})]
                    public static object Create() => null;
                }
                """)
            ], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var attribute = original.GetTypeByMetadataName("Factory")!.GetMembers("Create")
                .OfType<IMethodSymbol>().Single().GetAttributes().Single();
            var statement = new AttributeStatement(attribute);
            using var writer = new CodeWriter();
            statement.Write(writer);
            var compilation = original.RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText($$"""
                public static class Factory
                {
                    {{writer.ToString(false)}}
                    public static object Create() => null;
                }
                """));
            using var assembly = new MemoryStream();
            var result = compilation.Emit(assembly);
            Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
            var emitted = compilation.GetTypeByMetadataName("Factory")!.GetMembers("Create")
                .OfType<IMethodSymbol>().Single().GetAttributes().Single().ConstructorArguments.Single();
            Assert.Multiple(() =>
            {
                Assert.That(emitted.Kind, Is.EqualTo(TypedConstantKind.Enum));
                Assert.That(emitted.Value, Is.EqualTo((int)state));
            });
        }
    }
}
