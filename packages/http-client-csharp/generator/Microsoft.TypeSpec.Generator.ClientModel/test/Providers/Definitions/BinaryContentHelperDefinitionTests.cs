// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.Definitions
{
    public class BinaryContentHelperDefinitionTests
    {
        [TestCase("FromEnumerable", "enumerable", 1, "item")]
        [TestCase("FromEnumerable", "span", 1, "span[i]")]
        [TestCase("FromDictionary", "dictionary", 1, "item.Value")]
        [TestCase("FromEnumerable", "enumerable", 3, "item")]
        public void GenericHelperCallsInferWriteObjectValueType(string name, string parameter, int parameterCount, string value)
        {
            var xmlModel = InputFactory.Model(
                "XmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                serializationOptions: InputFactory.Serialization.Options(xml: InputFactory.Serialization.Xml("XmlModel")));
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var method = new BinaryContentHelperDefinition().Methods.Single(m =>
                m.Signature.Name == name && m.Signature.Parameters.Count == parameterCount &&
                m.Signature.Parameters[0].Name == parameter && m.Signature.GenericArguments?.Count == 1);
            StringAssert.Contains($"WriteObjectValue({value},", method.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void InferredHelperCallsBindTheSameGenericOverload()
        {
            var xmlModel = InputFactory.Model(
                "XmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                serializationOptions: InputFactory.Serialization.Options(xml: InputFactory.Serialization.Xml("XmlModel")));
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);
            var providers = generator.Object.OutputLibrary.TypeProviders.Where(p => p.Name is
                "BinaryContentHelper" or "Utf8JsonBinaryContent" or "ModelSerializationExtensions" or "TypeFormatters" or "SerializationFormat");
            // Raw typed-default casts in unrelated cancellation-token defaults require post-reduction
            // to compile; normalize only those defaults so the binding test can compile the helpers.
            var trees = providers.Select(p => CSharpSyntaxTree.ParseText(new TypeProviderWriter(p).Write().Content
                .Replace("((global::System.Threading.CancellationToken)default)", "default"), path: p.Name + ".cs")).ToArray();
            Assert.AreEqual(5, trees.Length);
            var contextStub = CSharpSyntaxTree.ParseText("namespace Sample { internal static class SampleContext { internal static System.ClientModel.Primitives.ModelReaderWriterContext Default => null; } }");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Append(typeof(ModelReaderWriterOptions).Assembly.Location)
                .Append(typeof(BinaryData).Assembly.Location)
                .Distinct().Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("HelperBindings", trees.Append(contextStub), references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors.Select(e => e.ToString())));

            var tree = trees.Single(t => t.FilePath == "BinaryContentHelper.cs");
            var model = compilation.GetSemanticModel(tree);
            var calls = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "WriteObjectValue" } &&
                    i.Ancestors().OfType<MethodDeclarationSyntax>().First().TypeParameterList != null).ToArray();
            Assert.AreEqual(4, calls.Length);
            foreach (var call in calls)
            {
                var member = (MemberAccessExpressionSyntax)call.Expression;
                Assert.IsInstanceOf<IdentifierNameSyntax>(member.Name);
                var typeParameter = call.Ancestors().OfType<MethodDeclarationSyntax>().First().TypeParameterList!.Parameters.Single().Identifier.ValueText;
                var explicitName = SyntaxFactory.GenericName(SyntaxFactory.Identifier("WriteObjectValue"))
                    .WithTypeArgumentList(SyntaxFactory.TypeArgumentList(SyntaxFactory.SingletonSeparatedList<TypeSyntax>(SyntaxFactory.IdentifierName(typeParameter))));
                var explicitCall = call.WithExpression(member.WithName(explicitName));
                var inferred = (IMethodSymbol?)model.GetSymbolInfo(call).Symbol;
                var explicitSymbol = (IMethodSymbol?)model.GetSpeculativeSymbolInfo(call.SpanStart, explicitCall, SpeculativeBindingOption.BindAsExpression).Symbol;
                Assert.IsNotNull(inferred);
                Assert.IsNotNull(explicitSymbol);
                Assert.IsTrue(inferred!.IsGenericMethod);
                Assert.AreEqual("ModelSerializationExtensions", inferred.ContainingType.Name);
                Assert.IsTrue(SymbolEqualityComparer.Default.Equals((inferred.ReducedFrom ?? inferred).OriginalDefinition,
                    (explicitSymbol!.ReducedFrom ?? explicitSymbol).OriginalDefinition));
                Assert.IsTrue(SymbolEqualityComparer.Default.Equals(inferred.TypeArguments.Single(), explicitSymbol.TypeArguments.Single()));
            }

            var extensions = trees.Single(t => t.FilePath == "ModelSerializationExtensions.cs");
            var extensionsModel = compilation.GetSemanticModel(extensions);
            var forwarder = extensions.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "WriteObjectValue" && m.TypeParameterList is null);
            var forwardCall = forwarder.DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
            var forwardMember = (MemberAccessExpressionSyntax)forwardCall.Expression;
            Assert.IsInstanceOf<GenericNameSyntax>(forwardMember.Name);
            var target = (IMethodSymbol?)extensionsModel.GetSymbolInfo(forwardCall).Symbol;
            Assert.IsTrue(target?.IsGenericMethod);
            Assert.AreEqual(SpecialType.System_Object, target!.TypeArguments.Single().SpecialType);
            var inferredForward = forwardCall.WithExpression(forwardMember.WithName(SyntaxFactory.IdentifierName("WriteObjectValue")));
            var recursiveTarget = (IMethodSymbol?)extensionsModel.GetSpeculativeSymbolInfo(
                forwardCall.SpanStart, inferredForward, SpeculativeBindingOption.BindAsExpression).Symbol;
            Assert.IsNotNull(recursiveTarget);
            Assert.IsFalse(recursiveTarget!.IsGenericMethod, "Removing <object> from the forwarder would select itself.");
            Assert.IsTrue(SymbolEqualityComparer.Default.Equals((recursiveTarget.ReducedFrom ?? recursiveTarget).OriginalDefinition,
                extensionsModel.GetDeclaredSymbol(forwarder)));
        }

        [Test]
        public void FromObjectMethodIsCorrectlyDefined()
        {
            MockHelpers.LoadMockGenerator();

            var binaryContentHelper = new BinaryContentHelperDefinition();
            Assert.IsNotNull(binaryContentHelper.Methods);
            var fromObjectMethod = binaryContentHelper.Methods.Single(m => m.Signature.Name == "FromObject"
                && m.Signature.Parameters[0].Type.Equals(typeof(object)));
            Assert.IsNotNull(fromObjectMethod);
            Assert.IsNotNull(fromObjectMethod.BodyStatements);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), fromObjectMethod.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void FromObjectBinaryDataMethodIsCorrectlyDefined()
        {
            MockHelpers.LoadMockGenerator();

            var binaryContentHelper = new BinaryContentHelperDefinition();
            Assert.IsNotNull(binaryContentHelper.Methods);
            var fromObjectMethod = binaryContentHelper.Methods.Single(m => m.Signature.Name == "FromObject"
                                                                           && m.Signature.Parameters[0].Type.Equals(typeof(BinaryData)));
            Assert.IsNotNull(fromObjectMethod);
            Assert.IsNotNull(fromObjectMethod.BodyStatements);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), fromObjectMethod.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void FromEnumerableXmlMethodIsCorrectlyDefined()
        {
            var xmlModel = InputFactory.Model(
                "XmlModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                serializationOptions: InputFactory.Serialization.Options(
                    xml: InputFactory.Serialization.Xml("XmlModel")));
            MockHelpers.LoadMockGenerator(inputModels: () => [xmlModel]);

            var binaryContentHelper = new BinaryContentHelperDefinition();
            Assert.IsNotNull(binaryContentHelper.Methods);
            var method = binaryContentHelper.Methods.Single(m => m.Signature.Name == "FromEnumerable"
                && m.Signature.Parameters.Count == 3
                && m.Signature.Parameters[1].Name == "rootNameHint");
            Assert.IsNotNull(method);

            // Validate signature
            var signature = method.Signature;
            Assert.AreEqual("FromEnumerable", signature.Name);
            Assert.AreEqual(MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, signature.Modifiers);
            Assert.IsNotNull(signature.ReturnType);
            Assert.AreEqual(3, signature.Parameters.Count);
            Assert.AreEqual("enumerable", signature.Parameters[0].Name);
            Assert.AreEqual("rootNameHint", signature.Parameters[1].Name);
            Assert.AreEqual("childNameHint", signature.Parameters[2].Name);
            Assert.IsNotNull(signature.GenericArguments);
            Assert.AreEqual(1, signature.GenericArguments!.Count);
            Assert.IsNotNull(signature.GenericParameterConstraints);
            Assert.AreEqual(1, signature.GenericParameterConstraints!.Count);

            // Validate body
            Assert.IsNotNull(method.BodyStatements);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), method.BodyStatements!.ToDisplayString());
        }
    }
}
