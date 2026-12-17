// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.ServerSentEvents;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.ClientModel.Primitives;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers
{
    internal class ScmMethodProviderCollectionTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void HeadResponseAsBoolReturnsTypedResults(bool responseAsBool)
        {
            var operation = InputFactory.Operation("Exists", httpMethod: "HEAD");
            operation.Update(responseAsBool: responseAsBool);
            var serviceMethod = InputFactory.BasicServiceMethod("Exists", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);

            Assert.AreEqual(4, methods.Count);
            foreach (var method in methods)
            {
                var isAsync = method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Async);
                CSharpType resultType = responseAsBool ? typeof(ClientResult<bool>) : typeof(ClientResult);
                var expectedType = isAsync ? new CSharpType(typeof(Task<>), resultType) : resultType;
                Assert.AreEqual(expectedType, method.Signature.ReturnType);
            }
        }

        [Test]
        public void ExperimentalApiHelpersAreSharedInternally()
        {
            var assembly = typeof(ScmCodeModelGenerator).Assembly;
            var helper = assembly.GetType("Microsoft.TypeSpec.Generator.Utilities.ExperimentalApiHelpers");

            Assert.IsNotNull(helper);
            Assert.IsTrue(helper!.IsNotPublic);
        }

        private static readonly InputModelType _spreadModel = InputFactory.Model(
            "spreadModel",
            usage: InputModelTypeUsage.Spread,
            properties:
            [
                InputFactory.Property("p2", InputPrimitiveType.String, isRequired: true),
            ]);

        [TestCase("C", new[] { "A", "B" })]
        [TestCase("C", new string[0])]
        [TestCase(null, new[] { "A", "B" })]
        [TestCase(null, new string[0])]
        [TestCase(null, null)]
        [TestCase("C", new[] { "A", "A", "B" })]
        public void ExperimentalOperationGeneratesScopedDiagnostics(string? diagnosticId, string[]? dependencies)
        {
            var operation = InputFactory.Operation("Bar");
            operation.Update(experimental: dependencies is null ? null : new InputExperimentalDetails(diagnosticId, dependencies));
            var serviceMethod = InputFactory.BasicServiceMethod("Bar", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);

            Assert.AreEqual(4, methods.Count);
            var expectedDependencies = dependencies?.Distinct().ToArray() ?? [];
            foreach (var method in methods.Append(client.RestClient.GetCreateRequestMethod(operation)))
            {
                var attribute = method.Signature.Attributes.SingleOrDefault(a => a.Type.Equals(typeof(ExperimentalAttribute)));
                if (method is ScmMethodProvider { Kind: ScmMethodKind.CreateRequest } || diagnosticId is null)
                {
                    Assert.IsNull(attribute);
                }
                else
                {
                    Assert.IsNotNull(attribute);
                    Assert.AreEqual(diagnosticId, ((LiteralExpression)((ScopedApi<string>)attribute!.Arguments.Single()).Original).Literal);
                }

                using var writer = new CodeWriter();
                writer.WriteMethod(method);
                var code = writer.ToString(false);
                var directives = CSharpSyntaxTree.ParseText(code).GetRoot()
                    .DescendantTrivia(descendIntoTrivia: true)
                    .Select(t => t.GetStructure())
                    .OfType<PragmaWarningDirectiveTriviaSyntax>()
                    .ToArray();
                var disables = directives.Where(d => d.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword)).ToArray();
                var restores = directives.Where(d => d.DisableOrRestoreKeyword.IsKind(SyntaxKind.RestoreKeyword)).ToArray();
                CollectionAssert.AreEqual(expectedDependencies, disables.Select(d => d.ErrorCodes.Single().ToString()));
                CollectionAssert.AreEqual(expectedDependencies, restores.Select(d => d.ErrorCodes.Single().ToString()));
                var declarationStart = code.IndexOf(
                    method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) ? "public " : "internal ",
                    StringComparison.Ordinal);
                Assert.IsTrue(disables.All(d => d.SpanStart < declarationStart));
                Assert.IsTrue(restores.All(d => d.SpanStart > code.LastIndexOf('}')));
            }
        }

        [TestCase("")]
        [TestCase(" \t")]
        [TestCase("A B")]
        [TestCase("A,B")]
        [TestCase("A-B")]
        [TestCase("A.B")]
        [TestCase("1A")]
        [TestCase("@A")]
        [TestCase("A\n")]
        [TestCase("A\r")]
        [TestCase("A//B")]
        [TestCase("A/*B*/")]
        [TestCase("A\n#pragma warning disable")]
        public void ExperimentalOperationRejectsInvalidDependencyDiagnostic(string diagnosticId)
        {
            var operation = InputFactory.Operation("Bar");
            operation.Update(experimental: new InputExperimentalDetails("C", [diagnosticId]));
            var serviceMethod = InputFactory.BasicServiceMethod("Bar", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;

            Assert.Throws<ArgumentException>(() => new ScmMethodProviderCollection(serviceMethod, client));
        }

        [TestCase("A")]
        [TestCase("DEP001")]
        [TestCase("_DEP001")]
        [TestCase("CS0618")]
        [TestCase("0618")]
        [TestCase("class")]
        public void ExperimentalDiagnosticIdProducesOnePragmaToken(string diagnosticId)
        {
            var operation = InputFactory.Operation("Read");
            operation.Update(experimental: new InputExperimentalDetails("API001", [diagnosticId]));
            var method = InputFactory.BasicServiceMethod("Read", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [method]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var generatedMethod = new ScmMethodProviderCollection(method, client)[0];
            var tree = CSharpSyntaxTree.ParseText(generatedMethod.Suppressions.Single().DisableStatement.ToDisplayString());

            Assert.AreEqual(0, tree.GetDiagnostics().Count());
            var pragma = tree.GetRoot().DescendantTrivia(descendIntoTrivia: true).Select(t => t.GetStructure())
                .OfType<PragmaWarningDirectiveTriviaSyntax>().Single();
            Assert.AreEqual(diagnosticId, pragma.ErrorCodes.Single().ToString());
        }

        [Test]
        public void ExperimentalDependenciesAlreadySuppressedForClientAreNotRestoredByMethods()
        {
            var model = InputFactory.Experimental(InputFactory.Model("Payload"), "MODEL001");
            var operation = InputFactory.Operation("Read", responses: [InputFactory.OperationResponse(bodytype: model)]);
            operation.Update(experimental: new InputExperimentalDetails("API001", ["MODEL001"]));
            var method = InputFactory.BasicServiceMethod("Read", operation);
            var inputClient = InputFactory.Experimental(InputFactory.Client("TestClient", methods: [method]), null, "MODEL001");
            MockHelpers.LoadMockGenerator(inputModels: () => [model], clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;

            foreach (var provider in new ScmMethodProviderCollection(method, client).Append(client.RestClient.GetCreateRequestMethod(operation)))
            {
                Assert.IsTrue(provider.EnclosingType.DisabledFileWarnings.Any(s => s.Code.ToDisplayString() == Snippet.Literal("MODEL001").ToDisplayString()));
                Assert.IsTrue(provider.Suppressions.Any(s => s.Code.ToDisplayString() == Snippet.Literal("MODEL001").ToDisplayString()));
            }
            var code = new TypeProviderWriter(client).Write().Content;
            Assert.AreEqual(1, code.Split("#pragma warning disable MODEL001").Length - 1);
            Assert.AreEqual(1, code.Split("#pragma warning restore MODEL001").Length - 1);
        }

        [TestCase(null)]
        [TestCase("C")]
        public void ExperimentalMultipartOperationHasOnePublicDiagnostic(string? diagnosticId)
        {
            var body = InputFactory.Model("UploadBody", usage: InputModelTypeUsage.Input | InputModelTypeUsage.MultipartFormData);
            var operation = InputFactory.Operation("Upload",
                parameters: [InputFactory.BodyParameter("body", body, isRequired: true)],
                requestMediaTypes: ["multipart/form-data"]);
            if (diagnosticId is not null)
            {
                operation.Update(experimental: new InputExperimentalDetails(diagnosticId, [ClientModel.Providers.ScmModelProvider.FileBinaryContentDiagnosticId]));
            }
            var serviceMethod = InputFactory.BasicServiceMethod("Upload", operation,
                parameters: [InputFactory.MethodParameter("body", body, location: InputRequestLocation.Body, isRequired: true)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(inputModels: () => [body], clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);

            Assert.AreEqual(2, methods.Count(m => m.Kind == ScmMethodKind.Convenience));
            foreach (var method in methods.Where(m => m.Kind == ScmMethodKind.Convenience))
            {
                var attribute = method.Signature.Attributes.Single(a => a.Type.Equals(typeof(ExperimentalAttribute)));
                Assert.AreEqual(diagnosticId ?? ClientModel.Providers.ScmModelProvider.FileBinaryContentDiagnosticId,
                    ((LiteralExpression)((ScopedApi<string>)attribute.Arguments.Single()).Original).Literal);
            }
        }

        [Test]
        public async Task ExperimentalOperationSupportsPartialMethods()
        {
            var operation = InputFactory.Operation("Bar");
            operation.Update(experimental: new InputExperimentalDetails("C", ["A", "B"]));
            var serviceMethod = InputFactory.BasicServiceMethod("Bar", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);

            Assert.AreEqual(4, methods.Count);
            foreach (var method in methods)
            {
                Assert.IsTrue(method.IsPartialMethod);
                var attribute = method.Signature.Attributes.Single(a => a.Type.Equals(typeof(ExperimentalAttribute)));
                Assert.AreEqual("C", ((LiteralExpression)((ScopedApi<string>)attribute.Arguments.Single()).Original).Literal);
                Assert.AreEqual(2, method.Suppressions.Count);
            }
        }

        [TestCase(null)]
        [TestCase("GENERATED001")]
        public async Task ExperimentalCustomizedPartialMethodsKeepExistingAttributes(string? diagnosticId)
        {
            var operation = InputFactory.Operation("Bar");
            operation.Update(experimental: new InputExperimentalDetails(diagnosticId, []));
            var serviceMethod = InputFactory.BasicServiceMethod("Bar", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator();
            var customCompilation = await Helpers.GetCompilationFromDirectoryAsync();
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], compilation: () => Task.FromResult(customCompilation));
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);
            var implementations = new List<MemberDeclarationSyntax>();

            Assert.AreEqual(4, methods.Count);
            foreach (var method in methods)
            {
                Assert.IsTrue(method.IsPartialMethod);
                using var writer = new CodeWriter();
                writer.WriteMethod(method);
                var declaration = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(writer.ToString(false))!;
                implementations.Add(declaration
                    .WithModifiers(SyntaxFactory.TokenList(declaration.Modifiers.Where(m => !m.IsKind(SyntaxKind.AsyncKeyword))))
                    .WithBody(SyntaxFactory.Block(SyntaxFactory.ThrowStatement(SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression)))));
            }

            var customTree = customCompilation.SyntaxTrees.Single(t => t.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Any(c => c.Identifier.ValueText == "TestClient"));
            var root = customTree.GetRoot();
            var customClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "TestClient");
            var implementationRoot = root.ReplaceNode(customClass, customClass.WithMembers(SyntaxFactory.List(implementations)));
            var compilation = customCompilation.RemoveAllSyntaxTrees().AddSyntaxTrees(customTree, CSharpSyntaxTree.Create((CSharpSyntaxNode)implementationRoot));
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsEmpty(errors.Select(d => d.ToString()), "Customized attributes must occur only on the defining partial declaration.");
            var symbol = compilation.GetTypeByMetadataName("Sample.TestClient")!;
            foreach (var method in symbol.GetMembers().OfType<IMethodSymbol>().Where(m => m.Name is "Bar" or "BarAsync"))
            {
                Assert.AreEqual("CUSTOM001", method.GetAttributes().Single().ConstructorArguments[0].Value);
            }
        }

        [TestCase("plain", true)]
        [TestCase("array", true)]
        [TestCase("nested", true)]
        [TestCase("plain", false)]
        public async Task ExperimentalProductionMethodsCompile(string shape, bool suppressType)
        {
            var choice = InputFactory.StringEnum("Choice", [("One", "one")], isExtensible: true);
            var payload = InputFactory.Model("Payload", usage: InputModelTypeUsage.Output | InputModelTypeUsage.Json);
            InputType type = shape switch
            {
                "plain" => payload,
                "array" => InputFactory.Array(payload),
                "nested" => InputFactory.Array(InputFactory.Array(payload)),
                _ => throw new ArgumentOutOfRangeException(nameof(shape))
            };
            var query = InputFactory.QueryParameter("value", choice, isRequired: true);
            var operation = InputFactory.Operation("Read", parameters: [query], responses: [InputFactory.OperationResponse(bodytype: type)]);
            operation.Update(experimental: new InputExperimentalDetails(null, suppressType ? ["A", "B"] : ["B"]));
            var serviceMethod = InputFactory.BasicServiceMethod("Read", operation, parameters:
                [InputFactory.MethodParameter("value", choice, isRequired: true, location: InputRequestLocation.Query)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator();
            var customCompilation = await Helpers.GetCompilationFromDirectoryAsync();
            await MockHelpers.LoadMockGeneratorAsync(
                inputEnums: () => [choice], inputModels: () => [payload], clients: () => [inputClient],
                compilation: () => Task.FromResult(customCompilation));
            var generator = ScmCodeModelGenerator.Instance;
            var client = generator.TypeFactory.CreateClient(inputClient)!;
            Assert.AreEqual(4, client.Methods.OfType<ScmMethodProvider>().Count());
            foreach (var method in client.Methods.OfType<ScmMethodProvider>().Append((ScmMethodProvider)client.RestClient.GetCreateRequestMethod(operation)))
            {
                CollectionAssert.AreEqual(
                    (suppressType ? new[] { "A", "B" } : ["B"]).Select(id => Snippet.Literal(id).ToDisplayString()),
                    method.Suppressions.Select(s => s.Code.ToDisplayString()));
            }

            var customTree = customCompilation.SyntaxTrees.Single(t => t.GetRoot().DescendantNodes().OfType<StructDeclarationSyntax>()
                .Any(s => s.Identifier.ValueText == "Choice"));
            // Isolate the client and serialization paths; this GET does not use request-content or model-factory APIs.
            var providers = generator.OutputLibrary.TypeProviders
                .Where(p => p is not Utf8JsonBinaryContentDefinition and not BinaryContentHelperDefinition and not ModelFactoryProvider).ToArray();
            var generatedTrees = providers.Concat(providers.SelectMany(p => p.SerializationProviders))
                .Select(p => new TypeProviderWriter(p).Write())
                .Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name));
            var compilation = customCompilation.RemoveAllSyntaxTrees()
                .AddSyntaxTrees(customTree)
                .AddSyntaxTrees(generatedTrees);
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsEmpty(errors.Select(d => d.ToString()), "Known custom type attributes are suppressed at their generated reference sites.");
        }

        [Test]
        public void JsonLinesRequestGeneratesAsyncStreamingConvenienceMethod()
        {
            var itemType = InputFactory.Model(
                "Info",
                properties: [InputFactory.Property("desc", InputPrimitiveType.String, isRequired: true)]);
            var streamType = new InputStreamingType(
                "JsonlStream",
                "Streaming.Jsonl.JsonlStream",
                itemType,
                ["application/jsonl"]);
            var operation = InputFactory.Operation(
                "Send",
                parameters: [InputFactory.BodyParameter("stream", streamType, isRequired: true)],
                responses: [InputFactory.OperationResponse([204])],
                requestMediaTypes: ["application/jsonl"],
                httpMethod: "POST");
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter(
                        "stream",
                        streamType,
                        location: InputRequestLocation.Body,
                        isRequired: true)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(inputModels: () => [itemType], clients: () => [inputClient]);
            var jsonLinesContent = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<JsonLinesBinaryContentDefinition>()
                .Single();
            Assert.IsFalse(jsonLinesContent.Methods.Any(
                method => method.Signature.Name is "DeserializeModel" or "DeserializeValue"));
            var writeToAsyncMethod = jsonLinesContent.Methods.Single(
                method => method.Signature.Name == "WriteToAsync");
            using var writer = new CodeWriter();
            writer.WriteMethod(writeToAsyncMethod);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile("WriteToAsyncStj"),
                writer.ToString(false));
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.AreEqual(3, methodCollection.Count);
            Assert.IsFalse(methodCollection.Any(method =>
                method.Signature.Name == "Send" &&
                method.Signature.Parameters.All(parameter => parameter.Name != "content")));

            var convenienceMethod = methodCollection.Single(method =>
                method.Signature.Name == "SendAsync" &&
                method.Signature.Parameters.All(parameter => parameter.Name != "content"));
            Assert.IsTrue(convenienceMethod.Signature.Parameters[0].Type.IsIAsyncEnumerableOfT);
            StringAssert.Contains(
                "using global::System.ClientModel.BinaryContent content = new global::Sample.JsonLinesBinaryContent<global::Sample.Models.Info>(stream, _modelReaderWriterOptions);",
                convenienceMethod.BodyStatements?.ToDisplayString());
            StringAssert.Contains(
                "return await this.SendAsync(content, cancellationToken.ToRequestOptions()).ConfigureAwait(false);",
                convenienceMethod.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void JsonLinesResponseGeneratesUnbufferedAsyncStreamingResult()
        {
            var itemType = InputFactory.Model(
                "Info",
                properties: [InputFactory.Property("desc", InputPrimitiveType.String, isRequired: true)]);
            var streamType = new InputStreamingType(
                "JsonlStream",
                "Streaming.Jsonl.JsonlStream",
                itemType,
                ["application/jsonl"]);
            var operation = InputFactory.Operation(
                "Receive",
                responses: [InputFactory.OperationResponse([200], streamType)],
                bufferResponse: false);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Receive",
                operation,
                response: InputFactory.ServiceMethodResponse(streamType, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(inputModels: () => [itemType], clients: () => [inputClient]);
            Assert.IsFalse(ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders.Any(
                type => type is JsonLinesBinaryContentDefinition));
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            Assert.IsEmpty(client!.DisabledFileWarnings);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client);
            Assert.AreEqual(2, methodCollection.Count);
            Assert.IsFalse(methodCollection.Any(method =>
                method.Signature.Name == "Receive" &&
                method.Signature.Parameters.Any(parameter => parameter.Name == "options")));

            var rawProtocolMethod = methodCollection.Single(method =>
                method.Signature.Name == "ReceiveAsync" &&
                method.Signature.Parameters.Any(parameter => parameter.Name == "options"));
            var expectedProtocolReturnType = new CSharpType(
                typeof(Task<>),
                new CSharpType(typeof(AsyncStreamingResult<>), typeof(BinaryData)));
            Assert.IsTrue(rawProtocolMethod.Signature.ReturnType!.Equals(expectedProtocolReturnType));
            StringAssert.Contains(
                "return global::System.ClientModel.AsyncStreamingResult.CreateJsonLines",
                rawProtocolMethod.BodyStatements!.ToDisplayString());

            var convenienceMethod = methodCollection.Single(method =>
                method.Signature.Name == "ReceiveAsync" &&
                method.Signature.Parameters.All(parameter => parameter.Name != "options"));
            var expectedReturnType = new CSharpType(
                typeof(Task<>),
                new CSharpType(
                    typeof(AsyncStreamingResult<>),
                    ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(itemType)!));
            Assert.IsTrue(convenienceMethod.Signature.ReturnType!.Equals(expectedReturnType));
            StringAssert.Contains(
                "return global::System.ClientModel.AsyncStreamingResult.CreateJsonLines",
                convenienceMethod.BodyStatements!.ToDisplayString());
            StringAssert.Contains(
                "global::Sample.SampleContext.Default",
                convenienceMethod.BodyStatements!.ToDisplayString());
            StringAssert.DoesNotContain(
                "JsonLinesBinaryContent",
                convenienceMethod.BodyStatements!.ToDisplayString());
            using var writer = new CodeWriter();
            writer.WriteMethod(convenienceMethod);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile(),
                writer.ToString(false));

            foreach (var protocolMethod in methodCollection.Where(method =>
                method.Signature.Parameters.Any(parameter => parameter.Name == "options")))
            {
                StringAssert.Contains(
                    "message.BufferResponse = false;",
                    protocolMethod.BodyStatements!.ToDisplayString());
            }
        }

        [Test]
        public void SseResponseGeneratesUnbufferedAsyncStreamingResult()
        {
            var eventType = InputFactory.Model(
                "Info",
                properties: [InputFactory.Property("desc", InputPrimitiveType.String, isRequired: true)]);
            var eventUnion = InputFactory.Union([eventType], "SseEvents");
            var streamType = new InputStreamingType(
                "SseStream",
                "Streaming.Sse.SseStream",
                eventUnion,
                ["text/event-stream"],
                streamKind: "sse",
                terminalEventValue: "[DONE]");
            var operation = InputFactory.Operation(
                "Receive",
                responses: [InputFactory.OperationResponse([200], streamType)],
                bufferResponse: false);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Receive",
                operation,
                response: InputFactory.ServiceMethodResponse(streamType, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(inputModels: () => [eventType], clients: () => [inputClient]);
            Assert.IsFalse(ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders.Any(
                type => type is JsonLinesBinaryContentDefinition));
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.AreEqual(2, methodCollection.Count);
            Assert.IsFalse(methodCollection.Any(method => method.Signature.Name == "Receive"));

            var rawProtocolMethod = methodCollection.Single(method =>
                method.Signature.Name == "ReceiveAsync" &&
                method.Signature.Parameters.Any(parameter => parameter.Name == "options"));
            var expectedProtocolReturnType = new CSharpType(
                typeof(Task<>),
                new CSharpType(
                    typeof(AsyncStreamingResult<>),
                    new CSharpType(typeof(SseItem<>), typeof(BinaryData))));
            Assert.IsTrue(rawProtocolMethod.Signature.ReturnType!.Equals(expectedProtocolReturnType));
            StringAssert.Contains(
                "return global::System.ClientModel.AsyncStreamingResult.CreateSse",
                rawProtocolMethod.BodyStatements!.ToDisplayString());

            var convenienceMethod = methodCollection.Single(method =>
                method.Signature.Name == "ReceiveAsync" &&
                method.Signature.Parameters.All(parameter => parameter.Name != "options"));
            var expectedReturnType = new CSharpType(
                typeof(Task<>),
                new CSharpType(
                    typeof(AsyncStreamingResult<>),
                    new CSharpType(
                        typeof(SseItem<>),
                        ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(eventType)!)));
            Assert.IsTrue(convenienceMethod.Signature.ReturnType!.Equals(expectedReturnType));
            var body = convenienceMethod.BodyStatements!.ToDisplayString();
            StringAssert.Contains(
                "return global::System.ClientModel.AsyncStreamingResult.CreateSse",
                body);
            StringAssert.Contains(
                "global::Sample.SampleContext.Default",
                body);
            StringAssert.DoesNotContain("JsonLinesBinaryContent", body);
            StringAssert.Contains(
                "item.Data.ToString() == \"[DONE]\"",
                body);

            foreach (var protocolMethod in methodCollection.Where(method =>
                method.Signature.Parameters.Any(parameter => parameter.Name == "options")))
            {
                StringAssert.Contains(
                    "message.BufferResponse = false;",
                    protocolMethod.BodyStatements!.ToDisplayString());
            }
        }

        [Test]
        public void SseEventsUnionExtendingModelUsesBaseAndParsesByEventType()
        {
            var baseEvent = InputFactory.Model(
                "ResponseEvent",
                properties: [InputFactory.Property("sequence", InputPrimitiveType.Int32, isRequired: true)]);
            var created = InputFactory.Model(
                "ResponseCreated",
                baseModel: baseEvent,
                properties: [InputFactory.Property("id", InputPrimitiveType.String, isRequired: true)]);
            var delta = InputFactory.Model(
                "ResponseDelta",
                baseModel: baseEvent,
                properties: [InputFactory.Property("text", InputPrimitiveType.String, isRequired: true)]);
            var eventUnion = InputFactory.Union(
                [created, delta],
                "ResponseEvents",
                baseModel: baseEvent,
                discriminatedSubtypes: new Dictionary<string, InputModelType>
                {
                    ["response.created"] = created,
                    ["message"] = delta,
                });
            var (convenienceMethod, protocolMethod) = CreateSseMethods(eventUnion, [baseEvent, created, delta]);

            Assert.IsTrue(convenienceMethod.Signature.ReturnType!.Equals(CreateSseReturnType(
                ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(baseEvent)!)));
            Assert.IsTrue(protocolMethod.Signature.ReturnType!.Equals(CreateSseReturnType(typeof(BinaryData))));
            using var writer = new CodeWriter();
            writer.WriteMethod(convenienceMethod);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile(),
                writer.ToString(false));
        }

        [Test]
        public void SseEventsUnionWithIncompatibleBaseUsesBinaryData()
        {
            var baseEvent = InputFactory.Model(
                "ResponseEvent",
                properties: [InputFactory.Property("sequence", InputPrimitiveType.Int32, isRequired: true)]);
            var created = InputFactory.Model(
                "ResponseCreated",
                properties: [InputFactory.Property("id", InputPrimitiveType.String, isRequired: true)]);
            var delta = InputFactory.Model(
                "ResponseDelta",
                baseModel: baseEvent,
                properties: [InputFactory.Property("text", InputPrimitiveType.String, isRequired: true)]);
            var eventUnion = InputFactory.Union(
                [created, delta],
                "ResponseEvents",
                baseModel: baseEvent,
                discriminatedSubtypes: new Dictionary<string, InputModelType>
                {
                    ["response.created"] = created,
                    ["message"] = delta,
                });
            var (convenienceMethod, _) = CreateSseMethods(eventUnion, [baseEvent, created, delta]);

            Assert.IsTrue(convenienceMethod.Signature.ReturnType!.Equals(CreateSseReturnType(typeof(BinaryData))));
            StringAssert.DoesNotContain("switch", convenienceMethod.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void SseEventsUnionKeepsExistingRepresentationOutsideSse()
        {
            var baseEvent = InputFactory.Model(
                "ResponseEvent",
                properties: [InputFactory.Property("sequence", InputPrimitiveType.Int32, isRequired: true)]);
            var created = InputFactory.Model(
                "ResponseCreated",
                baseModel: baseEvent,
                properties: [InputFactory.Property("id", InputPrimitiveType.String, isRequired: true)]);
            var eventUnion = InputFactory.Union(
                [created],
                "ResponseEvents",
                baseModel: baseEvent,
                discriminatedSubtypes: new Dictionary<string, InputModelType> { ["response.created"] = created });
            var (convenienceMethod, _) = CreateSseMethods(eventUnion, [baseEvent, created], "jsonl");

            // Only SSE carries the event type needed to pick a variant, so other uses must not collapse to the base.
            var baseType = ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(baseEvent)!;
            Assert.IsFalse(baseType.Equals(ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(eventUnion)!));
            Assert.IsFalse(baseType.Equals(convenienceMethod.Signature.ReturnType!.Arguments[0].Arguments[0]));
        }

        private static CSharpType CreateSseReturnType(CSharpType payloadType)
            => new(
                typeof(Task<>),
                new CSharpType(typeof(AsyncStreamingResult<>), new CSharpType(typeof(SseItem<>), payloadType)));

        private static (MethodProvider Convenience, MethodProvider Protocol) CreateSseMethods(
            InputType eventUnion,
            InputModelType[] models,
            string streamKind = "sse")
        {
            var streamType = streamKind == "sse"
                ? new InputStreamingType(
                    "SseStream",
                    "Streaming.Sse.SseStream",
                    eventUnion,
                    ["text/event-stream"],
                    streamKind: "sse")
                : new InputStreamingType(
                    "JsonlStream",
                    "Streaming.Jsonl.JsonlStream",
                    eventUnion,
                    ["application/jsonl"]);
            var operation = InputFactory.Operation(
                "Receive",
                responses: [InputFactory.OperationResponse([200], streamType)],
                bufferResponse: false);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Receive",
                operation,
                response: InputFactory.ServiceMethodResponse(streamType, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(inputModels: () => models, clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            return (
                methodCollection.Single(method =>
                    method.Signature.Name == "ReceiveAsync" &&
                    method.Signature.Parameters.All(parameter => parameter.Name != "options")),
                methodCollection.Single(method =>
                    method.Signature.Name == "ReceiveAsync" &&
                    method.Signature.Parameters.Any(parameter => parameter.Name == "options")));
        }

        [Test]
        public void JsonLinesPrimitiveResponseUsesValueDeserializer()
        {
            var streamType = new InputStreamingType(
                "JsonlStream",
                "Streaming.Jsonl.JsonlStream",
                InputPrimitiveType.String,
                ["application/jsonl"]);
            var operation = InputFactory.Operation(
                "Receive",
                responses: [InputFactory.OperationResponse([200], streamType)],
                bufferResponse: false);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Receive",
                operation,
                response: InputFactory.ServiceMethodResponse(streamType, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var convenienceMethod = methodCollection.Single(method =>
                method.Signature.Name == "ReceiveAsync" &&
                method.Signature.Parameters.All(parameter => parameter.Name != "options"));
            StringAssert.Contains(
                "global::Sample.SampleContext.Default",
                convenienceMethod.BodyStatements!.ToDisplayString());
            StringAssert.DoesNotContain(
                "ToObjectFromJson",
                convenienceMethod.BodyStatements!.ToDisplayString());
        }

        [TestCase("jsonl", "application/jsonl", true)]
        [TestCase("jsonl", "application/jsonl", false)]
        [TestCase("sse", "text/event-stream", true)]
        [TestCase("sse", "text/event-stream", false)]
        public void StreamingResponsesUseAsyncStreamingResult(
            string streamKind,
            string contentType,
            bool generateConvenienceMethod)
        {
            var streamType = new InputStreamingType(
                "Stream",
                "Sample.Stream",
                InputPrimitiveType.String,
                [contentType],
                streamKind: streamKind);
            var operation = InputFactory.Operation(
                "Receive",
                responses: [InputFactory.OperationResponse([200], streamType)],
                bufferResponse: false,
                generateConvenienceMethod: generateConvenienceMethod);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Receive",
                operation,
                response: InputFactory.ServiceMethodResponse(streamType, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methods = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.AreEqual(generateConvenienceMethod ? 2 : 1, methods.Count);
            foreach (var method in methods)
            {
                Assert.AreEqual("AsyncStreamingResult", method.Signature.ReturnType!.Arguments[0].Name);
                Assert.IsEmpty(method.Suppressions);
                using var writer = new CodeWriter();
                writer.WriteMethod(method);
                StringAssert.DoesNotContain("SCME0005", writer.ToString(false));
                StringAssert.DoesNotContain("AsyncStreamingClientResult", writer.ToString(false));
            }
        }

        [Test]
        public void OptionalJsonLinesRequestPreservesNullBody()
        {
            var streamType = new InputStreamingType(
                "JsonlStream",
                "Streaming.Jsonl.JsonlStream",
                InputPrimitiveType.String,
                ["application/jsonl"]);
            var operation = InputFactory.Operation(
                "Send",
                parameters: [InputFactory.BodyParameter("stream", streamType, isRequired: false)],
                responses: [InputFactory.OperationResponse([204])],
                requestMediaTypes: ["application/jsonl"],
                httpMethod: "POST");
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter(
                        "stream",
                        streamType,
                        location: InputRequestLocation.Body,
                        isRequired: false)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var convenienceMethod = methodCollection.Single(method =>
                method.Signature.Name == "SendAsync" &&
                method.Signature.Parameters.All(parameter => parameter.Name != "content"));
            StringAssert.Contains(
                "(stream == null) ? null : new global::Sample.JsonLinesBinaryContent<string>(stream, _modelReaderWriterOptions)",
                convenienceMethod.BodyStatements?.ToDisplayString());
        }

        // Validate that the default method collection consists of the expected method kind(s)
        [TestCaseSource(nameof(DefaultCSharpMethodCollectionTestCases))]
        public void TestDefaultCSharpMethodCollection(InputServiceMethod serviceMethod)
        {
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(
                createCSharpTypeCore: (inputType) => new CSharpType(typeof(bool)));

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);
            Assert.AreEqual(4, methodCollection.Count);

            var method = methodCollection![0];
            var signature = method.Signature;
            Assert.IsNotNull(signature);
            var operation = serviceMethod.Operation;
            Assert.AreEqual(operation.Name.ToIdentifierName(), signature.Name);

            var parameters = signature.Parameters;
            Assert.IsNotNull(parameters);
            Assert.AreEqual(operation.Parameters.Count + 1, parameters.Count);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => !m.Signature.Parameters.Any(p => p.Name == "content")
                    && m.Signature.Name == $"{operation.Name.ToIdentifierName()}");
            Assert.IsNotNull(convenienceMethod);
            Assert.AreEqual(serviceMethod, convenienceMethod!.ServiceMethod);

            var convenienceMethodParams = convenienceMethod!.Signature.Parameters;
            Assert.IsNotNull(convenienceMethodParams);

            var spreadInputParameter = operation.Parameters.FirstOrDefault(p => p.Scope == InputParameterScope.Spread);
            if (spreadInputParameter != null)
            {
                var spreadModelProperties = _spreadModel.Properties;
                // model properties + 2 (parameter and cancellation token)
                Assert.AreEqual(spreadModelProperties.Count + 2, convenienceMethodParams.Count);
                Assert.AreEqual("p1", convenienceMethodParams[0].Name);
                Assert.AreEqual(spreadModelProperties[0].Name, convenienceMethodParams[1].Name);
            }
        }

        [TestCaseSource(nameof(DefaultCSharpMethodCollectionTestCases))]
        public void ConvenienceMethodsHaveOptionalCancellationToken(InputServiceMethod serviceMethod)
        {
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(
                createCSharpTypeCore: (inputType) => new CSharpType(typeof(bool)));

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);
            Assert.AreEqual(4, methodCollection.Count);

            var operation = serviceMethod.Operation;
            var asyncConvenienceMethod = methodCollection.FirstOrDefault(m
                => !m.Signature.Parameters.Any(p => p.Name == "content")
                    && m.Signature.Name == $"{operation.Name.ToIdentifierName()}Async");
            Assert.IsNotNull(asyncConvenienceMethod);

            var asyncConvenienceMethodParameters = asyncConvenienceMethod!.Signature.Parameters;
            Assert.IsNotNull(asyncConvenienceMethodParameters);

            var lastParameter = asyncConvenienceMethodParameters.Last();
            Assert.IsTrue(lastParameter.Type.Equals(typeof(CancellationToken)));
            Assert.IsFalse(lastParameter.Type.IsNullable);
            Assert.AreEqual(Snippet.Default, lastParameter.DefaultValue);

            var syncConvenienceMethod = methodCollection.FirstOrDefault(m
                => !m.Signature.Parameters.Any(p => p.Name == "content")
                   && m.Signature.Name == operation.Name.ToIdentifierName());
            Assert.IsNotNull(syncConvenienceMethod);

            var syncConvenienceMethodParameters = syncConvenienceMethod!.Signature.Parameters;
            Assert.IsNotNull(syncConvenienceMethodParameters);

            lastParameter = syncConvenienceMethodParameters.Last();
            Assert.IsTrue(lastParameter.Type.Equals(typeof(CancellationToken)));
            Assert.IsFalse(lastParameter.Type.IsNullable);
            Assert.AreEqual(Snippet.Default, lastParameter.DefaultValue);
        }

        [Test]
        public void ProtocolMethodIsInternalWhenGenerateProtocolMethodIsFalse()
        {
            var operation = InputFactory.Operation(
                "CreateMessage",
                generateProtocolMethod: false,
                parameters:
                [
                    InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
                ]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "CreateMessage",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter("message", InputPrimitiveType.Boolean, isRequired: true)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(
                createCSharpTypeCore: (inputType) => new CSharpType(typeof(bool)));

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            // Protocol methods (the RequestContent-based overloads) should be generated as internal, not omitted.
            var protocolMethods = methodCollection.Where(m
                => m.Signature.Parameters.Any(p => p.Name == "content")).ToList();
            Assert.AreEqual(2, protocolMethods.Count);
            foreach (var protocolMethod in protocolMethods)
            {
                Assert.IsTrue(protocolMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal),
                    $"Protocol method '{protocolMethod.Signature.Name}' should be internal when generateProtocolMethod is false.");
                Assert.IsFalse(protocolMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public),
                    $"Protocol method '{protocolMethod.Signature.Name}' should not be public when generateProtocolMethod is false.");
            }

            // Convenience methods should remain public.
            var convenienceMethods = methodCollection.Where(m
                => !m.Signature.Parameters.Any(p => p.Name == "content")).ToList();
            Assert.AreEqual(2, convenienceMethods.Count);
            foreach (var convenienceMethod in convenienceMethods)
            {
                Assert.IsTrue(convenienceMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public),
                    $"Convenience method '{convenienceMethod.Signature.Name}' should remain public.");
            }
        }

        [Test]
        public async Task SpreadModelCanonicalViewIsUsedToFindConstructor()
        {
            var serviceMethod = InputFactory.BasicServiceMethod(
                "CreateMessage",
                InputFactory.Operation(
                    "CreateMessage",
                    parameters:
                    [
                        InputFactory.BodyParameter(
                            "spread",
                            _spreadModel,
                            isRequired: true,
                            scope: InputParameterScope.Spread),
                        InputFactory.PathParameter(
                            "p1",
                            InputPrimitiveType.Boolean,
                            isRequired: true,
                            scope: InputParameterScope.Method)
                    ]),
                parameters:
                [
                    InputFactory.MethodParameter("p2", InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Spread),
                    InputFactory.MethodParameter(
                        "p1",
                        InputPrimitiveType.Boolean,
                        location: InputRequestLocation.Path,
                        isRequired: true,
                        scope: InputParameterScope.Method)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethods = methodCollection.Where(m => m.Signature.Parameters.All(p => p.Name != "content")).ToList();
            Assert.AreEqual(2, convenienceMethods.Count);
            foreach (var method in convenienceMethods)
            {
                StringAssert.Contains(
                    "global::Sample.Models.SpreadModel spreadModel = new global::Sample.Models.SpreadModel(p2, default);",
                    method.BodyStatements!.ToDisplayString());
            }

        }

        [Test]
        public async Task SpreadListUsesCanonicalPropertyWhenCustomConstructorParameterHasNoProperty()
        {
            var spreadModel = InputFactory.Model(
                "listSpreadModel",
                usage: InputModelTypeUsage.Spread,
                properties:
                [
                    InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String), isRequired: true),
                ]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "CreateMessage",
                InputFactory.Operation(
                    "CreateMessage",
                    parameters:
                    [
                        InputFactory.BodyParameter(
                            "spread",
                            spreadModel,
                            isRequired: true,
                            scope: InputParameterScope.Spread),
                    ]),
                parameters:
                [
                    InputFactory.MethodParameter(
                        "items",
                        InputFactory.Array(InputPrimitiveType.String),
                        isRequired: true,
                        scope: InputParameterScope.Spread),
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethods = methodCollection.Where(m => m.Signature.Parameters.All(p => p.Name != "content")).ToList();
            Assert.AreEqual(2, convenienceMethods.Count);
            foreach (var method in convenienceMethods)
            {
                StringAssert.Contains(
                    "global::Sample.Models.ListSpreadModel spreadModel = new global::Sample.Models.ListSpreadModel((items?.ToList() as global::System.Collections.Generic.IList<string> ?? new global::Sample.ChangeTrackingList<string>()), default);",
                    method.BodyStatements!.ToDisplayString());
            }
        }

        // Validate that spread model correctly instantiates optional dictionary properties
        [Test]
        public async Task SpreadModelWithOptionalDictionaryIsNotNull()
        {
            var spreadModelWithDict = InputFactory.Model(
                "spreadModelWithDict",
                usage: InputModelTypeUsage.Spread,
                properties:
                [
                    InputFactory.Property("query", InputFactory.Dictionary(InputPrimitiveType.String), isRequired: false),
                    InputFactory.Property("filter", InputFactory.Dictionary(InputPrimitiveType.String), isRequired: false),
                    InputFactory.Property("requiredParam", InputPrimitiveType.String, isRequired: true),
                ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "CreateMessage",
                InputFactory.Operation(
                    "CreateMessage",
                    parameters:
                    [
                        InputFactory.BodyParameter(
                            "spread",
                            spreadModelWithDict,
                            isRequired: true,
                            scope: InputParameterScope.Spread),
                    ]),
                parameters:
                [
                    InputFactory.MethodParameter("query", InputFactory.Dictionary(InputPrimitiveType.String), isRequired: false, scope: InputParameterScope.Spread),
                    InputFactory.MethodParameter("filter", InputFactory.Dictionary(InputPrimitiveType.String), isRequired: false, scope: InputParameterScope.Spread),
                    InputFactory.MethodParameter("requiredParam", InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Spread)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethods = methodCollection.Where(m => m.Signature.Parameters.All(p => p.Name != "content")).ToList();
            Assert.AreEqual(2, convenienceMethods.Count);

            var asyncConvenienceMethod = convenienceMethods.FirstOrDefault(m => m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(asyncConvenienceMethod);

            var methodBody = asyncConvenienceMethod!.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), methodBody);
        }

        [Test]
        public async Task ConvenienceMethodForwardsNormalizedDateParameter()
        {
            var dateType = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc7231,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var operation = InputFactory.Operation(
                "GetThing",
                parameters: [InputFactory.HeaderParameter("requestDate", dateType, isRequired: true)],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetThing",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter(
                        "requestDate",
                        dateType,
                        isRequired: true,
                        location: InputRequestLocation.Header)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            // Both the protocol and convenience methods use the normalized name so that the
            // convenience method still forwards the value to the protocol method.
            foreach (var method in methodCollection)
            {
                Assert.IsTrue(method.Signature.Parameters.Any(p => p.Name == "requestOn"));
            }

            var asyncConvenienceMethod = methodCollection.Single(m =>
                m.Signature.Name.EndsWith("Async")
                && m.Signature.Parameters.Any(p => p.Type.Equals(typeof(CancellationToken))));
            using var writer = new CodeWriter();
            writer.WriteMethod(asyncConvenienceMethod);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile(),
                writer.ToString(false));
        }

        [Test]
        public void BuildingProtocolSignaturesDoesNotMutateFactoryParameters()
        {
            var createdParameters = new List<ParameterProvider>();
            bool captureParameters = false;
            var operation = InputFactory.Operation(
                "Send",
                parameters: [InputFactory.QueryParameter("sourceIpAddress", InputPrimitiveType.Int32)],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send", operation,
                parameters: [InputFactory.MethodParameter("sourceIpAddress", InputPrimitiveType.Int32, location: InputRequestLocation.Query)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(
                clients: () => [inputClient],
                createParameterCore: input =>
                {
                    var parameter = new ParameterProvider(input);
                    if (captureParameters && input.Name == "sourceIpAddress")
                    {
                        createdParameters.Add(parameter.ToPublicInputParameter());
                    }
                    return parameter;
                });
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            _ = client.RestClient.Methods;
            captureParameters = true;
            var methods = client.Methods.OfType<ScmMethodProvider>().ToArray();

            Assert.AreEqual(4, methods.Length);
            Assert.IsNotEmpty(createdParameters);
            foreach (var parameter in createdParameters)
            {
                Assert.AreEqual("sourceIPAddress", parameter.Name);
                Assert.IsNotNull(parameter.DefaultValue);
                Assert.IsTrue(parameter.Type.IsNullable);
            }
            foreach (var method in methods.Where(method => method.Kind == ScmMethodKind.Protocol))
            {
                Assert.IsNull(method.Signature.Parameters[0].DefaultValue);
                Assert.IsTrue(method.Signature.Parameters[0].Type.IsNullable);
            }
        }

        [Test]
        public void KnownSignatureParametersRemainStable()
        {
            MockHelpers.LoadMockGenerator();
            Assert.AreSame(ScmKnownParameters.RequestOptions, ScmKnownParameters.RequestOptions);
            Assert.AreSame(ScmKnownParameters.OptionalRequestOptions, ScmKnownParameters.OptionalRequestOptions);
            Assert.AreSame(ScmKnownParameters.CancellationToken, ScmKnownParameters.CancellationToken);
            Assert.AreSame(ScmKnownParameters.ContentType, ScmKnownParameters.ContentType);
            Assert.AreSame(ScmKnownParameters.OptionalContentType, ScmKnownParameters.OptionalContentType);
        }

        [Test]
        public async Task PublishedCancellationTokenNamesDoNotAffectOtherMethods()
        {
            var serviceMethods = new[] { "Send", "Receive", "New" }.Select(name => InputFactory.BasicServiceMethod(
                name, InputFactory.Operation(name, responses: [InputFactory.OperationResponse([204])]))).ToArray();
            var inputClient = InputFactory.Client("TestClient", methods: serviceMethods);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            client.ProcessTypeForBackCompatibility();
            var methods = client.Methods.OfType<ScmMethodProvider>().Where(method => method.Kind == ScmMethodKind.Convenience).ToArray();
            Assert.AreEqual(6, methods.Length);

            foreach (var method in methods)
            {
                var expectedToken = method.Signature.Name switch
                {
                    "Send" => "sendToken",
                    "SendAsync" => "sendAsyncToken",
                    "Receive" => "receiveToken",
                    "ReceiveAsync" => "receiveAsyncToken",
                    _ => "cancellationToken"
                };
                var token = method.Signature.Parameters.Single();
                Assert.AreEqual(expectedToken, token.Name);
                Assert.AreEqual(expectedToken, token.AsVariable().Declaration.RequestedName);
                Assert.IsNotNull(token.DefaultValue);
                StringAssert.Contains(
                    $"this.{method.Signature.Name}({expectedToken}.ToRequestOptions())",
                    method.BodyStatements!.ToDisplayString());
            }
            Assert.AreEqual("cancellationToken", ScmKnownParameters.CancellationToken.Name);
        }

        [Test]
        public async Task MultipartContentTypeUsesWireNameAfterParameterRename(
            [Values("Custom", "LastContract")] string signatureSource,
            [Values(false, true)] bool bodyIsRequired)
        {
            var model = InputFactory.Model(
                "UploadBody",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.MultipartFormData,
                properties: [InputFactory.Property("message", InputPrimitiveType.String, isRequired: true,
                    serializationOptions: InputFactory.Serialization.Options(
                        multipart: InputFactory.Serialization.Multipart("message", isFilePart: false, defaultContentTypes: ["text/plain"])))]);
            var operation = InputFactory.Operation(
                "Send",
                parameters:
                [
                    InputFactory.ContentTypeParameter("multipart/form-data"),
                    InputFactory.BodyParameter("body", model, isRequired: bodyIsRequired,
                        contentTypes: ["multipart/form-data"], defaultContentType: "multipart/form-data")
                ],
                requestMediaTypes: ["multipart/form-data"],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send", operation,
                parameters: [InputFactory.MethodParameter("body", model, isRequired: bodyIsRequired)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient], inputModels: () => [model],
                compilation: signatureSource == "Custom" ? async () => await Helpers.GetCompilationFromDirectoryAsync(bodyIsRequired ? "Custom" : "CustomOptional") : null,
                lastContractCompilation: signatureSource == "LastContract" ? async () => await Helpers.GetCompilationFromDirectoryAsync(bodyIsRequired ? "LastContract" : "LastContractOptional") : null);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            client.ProcessTypeForBackCompatibility();
            var methods = client.Methods.OfType<ScmMethodProvider>().Where(method => method.Kind == ScmMethodKind.Convenience).ToArray();
            Assert.AreEqual(2, methods.Length);

            foreach (var method in methods)
            {
                var protocol = client.Methods.OfType<ScmMethodProvider>().Single(candidate =>
                    candidate.Kind == ScmMethodKind.Protocol && candidate.Signature.Name == method.Signature.Name);
                var expectedMediaTypeName = method.Signature.Name.EndsWith("Async", StringComparison.Ordinal) ? "asyncMediaType" : "mediaType";
                bool contentTypeFirst = !bodyIsRequired && method.Signature.Name.EndsWith("Async", StringComparison.Ordinal);
                var contentTypeParameter = protocol.Signature.Parameters[contentTypeFirst ? 0 : 1];
                Assert.AreEqual(expectedMediaTypeName, contentTypeParameter.Name);
                Assert.AreEqual("Content-Type", contentTypeParameter.WireInfo.SerializedName);
                var syntax = CSharpSyntaxTree.ParseText(method.BodyStatements!.ToDisplayString()).GetRoot();
                var invocation = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(candidate =>
                    candidate.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == protocol.Signature.Name);
                CollectionAssert.AreEqual(
                    contentTypeFirst
                        ? new[] { "content?.MediaType", "content", "cancellationToken.ToRequestOptions()" }
                        : new[] { "content", bodyIsRequired ? "content.MediaType" : "content?.MediaType", "cancellationToken.ToRequestOptions()" },
                    invocation.ArgumentList.Arguments.Select(argument => argument.Expression.ToString()));
            }
        }

        [Test]
        public void OperationParameterOrderPreservesPreNormalizationSignatures(
            [Values("OptionalPath", "OptionalBody", "Multipart")] string shape,
            [Values(false, true)] bool acronymNames)
        {
            var sourceName = acronymNames ? "sourceIpAddress" : "sourceAddress";
            var targetName = acronymNames ? "targetDbName" : "targetName";
            var emittedSourceName = acronymNames ? "sourceIPAddress" : sourceName;
            var emittedTargetName = acronymNames ? "targetDBName" : targetName;
            bool hasBody = shape != "OptionalPath";
            bool isMultipart = shape == "Multipart";
            var model = InputFactory.Model(
                "UploadBody",
                usage: InputModelTypeUsage.Input | (isMultipart ? InputModelTypeUsage.MultipartFormData : InputModelTypeUsage.Json),
                properties: [InputFactory.Property("message", InputPrimitiveType.String, isRequired: true,
                    serializationOptions: InputFactory.Serialization.Options(
                        multipart: InputFactory.Serialization.Multipart("message", isFilePart: false, defaultContentTypes: ["text/plain"])))]);
            var operationParameters = new List<InputParameter>
            {
                InputFactory.PathParameter(sourceName, InputPrimitiveType.String, serializedName: "source"),
                InputFactory.QueryParameter(targetName, InputPrimitiveType.String, isRequired: true, serializedName: "target")
            };
            var methodParameters = new List<InputMethodParameter>
            {
                InputFactory.MethodParameter(sourceName, InputPrimitiveType.String, location: InputRequestLocation.Path, serializedName: "source"),
                InputFactory.MethodParameter(targetName, InputPrimitiveType.String, location: InputRequestLocation.Query, serializedName: "target")
            };
            if (hasBody)
            {
                InputType bodyType = isMultipart ? model : InputPrimitiveType.String;
                operationParameters.Add(InputFactory.BodyParameter("body", bodyType));
                methodParameters.Add(InputFactory.MethodParameter("body", bodyType));
            }
            if (isMultipart)
            {
                operationParameters.Add(InputFactory.ContentTypeParameter("multipart/form-data"));
            }
            var operation = InputFactory.Operation(
                "Send", parameters: operationParameters, uri: "/items/{source}",
                requestMediaTypes: [isMultipart ? "multipart/form-data" : "text/plain"],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod("Send", operation, parameters: methodParameters);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var generator = MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => isMultipart ? [model] : []);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = client.Methods.OfType<ScmMethodProvider>().Where(method => method.Kind == ScmMethodKind.Protocol).ToArray();
            Assert.AreEqual(2, methods.Length);
            foreach (var method in methods)
            {
                bool isAsync = method.Signature.Name.EndsWith("Async", StringComparison.Ordinal);
                string[] expectedOrder = (shape, isAsync) switch
                {
                    ("OptionalPath", false) => [emittedSourceName, emittedTargetName, "options"],
                    ("OptionalPath", true) => [emittedTargetName, emittedSourceName, "options"],
                    ("OptionalBody", false) => [emittedSourceName, emittedTargetName, "content", "options"],
                    ("OptionalBody", true) => [emittedTargetName, emittedSourceName, "content", "options"],
                    ("Multipart", false) => [emittedSourceName, emittedTargetName, "content", "contentType", "options"],
                    _ => [emittedTargetName, "contentType", emittedSourceName, "content", "options"]
                };
                CollectionAssert.AreEqual(expectedOrder, method.Signature.Parameters.Select(parameter => parameter.Name));
                Assert.IsNull(method.Signature.Parameters.Single(parameter => parameter.Name == emittedSourceName).DefaultValue);
                Assert.AreEqual(hasBody, method.Signature.Parameters[^1].DefaultValue != null);
                var request = client.RestClient.GetCreateRequestMethod(operation);
                var protocolSyntax = CSharpSyntaxTree.ParseText(method.BodyStatements!.ToDisplayString()).GetRoot();
                var requestCall = protocolSyntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(invocation =>
                    invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == request.Signature.Name);
                CollectionAssert.AreEqual(
                    request.Signature.Parameters.Select(parameter => parameter.Name),
                    requestCall.ArgumentList.Arguments.Select(argument => argument.Expression.ToString()));
                var convenience = client.Methods.OfType<ScmMethodProvider>().Single(candidate =>
                    candidate.Kind == ScmMethodKind.Convenience && candidate.Signature.Name == method.Signature.Name);
                var convenienceSyntax = CSharpSyntaxTree.ParseText(convenience.BodyStatements!.ToDisplayString()).GetRoot();
                var protocolCall = convenienceSyntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(invocation =>
                    invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == method.Signature.Name);
                CollectionAssert.AreEqual(
                    expectedOrder.Select(name => name switch
                    {
                        "contentType" => "content?.MediaType",
                        "options" => "cancellationToken.ToRequestOptions()",
                        _ => name
                    }),
                    protocolCall.ArgumentList.Arguments.Select(argument => argument.Expression.ToString()));
            }

            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(System.Net.Http.HttpContent).Assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(Microsoft.Extensions.Configuration.IConfigurationSection).Assembly.Location));
            var trees = generator.Object.OutputLibrary.TypeProviders
                .Concat(isMultipart ? ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(model)!.SerializationProviders : [])
                .Where(provider => provider is not Utf8JsonBinaryContentDefinition and not BinaryContentHelperDefinition and not MultiPartFormDataBinaryContentDefinition)
                .Select(provider => new TypeProviderWriter(provider).Write())
                .Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name));
            var compilation = CSharpCompilation.Create(
                "OperationParameterOrdering", trees, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error));
            Assert.IsEmpty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString()));
        }

        [Test]
        public async Task OptionalMultipartLegacyParameterOrderIsPreserved(
            [Values("Custom", "LastContract")] string signatureSource)
        {
            var model = InputFactory.Model(
                "UploadBody",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.MultipartFormData,
                properties: [InputFactory.Property("message", InputPrimitiveType.String, isRequired: true,
                    serializationOptions: InputFactory.Serialization.Options(
                        multipart: InputFactory.Serialization.Multipart("message", isFilePart: false, defaultContentTypes: ["text/plain"])))]);
            var operation = InputFactory.Operation(
                "Send",
                parameters:
                [
                    InputFactory.ContentTypeParameter("multipart/form-data"),
                    InputFactory.BodyParameter("body", model,
                        contentTypes: ["multipart/form-data"], defaultContentType: "multipart/form-data")
                ],
                requestMediaTypes: ["multipart/form-data"],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send", operation, parameters: [InputFactory.MethodParameter("body", model)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient], inputModels: () => [model],
                compilation: signatureSource == "Custom" ? async () => await Helpers.GetCompilationFromDirectoryAsync("Custom") : null,
                lastContractCompilation: signatureSource == "LastContract" ? async () => await Helpers.GetCompilationFromDirectoryAsync("LastContract") : null);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            client.ProcessTypeForBackCompatibility();
            var methods = client.Methods.OfType<ScmMethodProvider>().Where(method => method.Kind == ScmMethodKind.Protocol).ToArray();
            Assert.AreEqual(2, methods.Length);

            foreach (var method in methods)
            {
                var isAsync = method.Signature.Name.EndsWith("Async", StringComparison.Ordinal);
                Assert.AreEqual(signatureSource == "Custom", method.IsPartialMethod);
                Assert.IsTrue(method.Signature.Parameters[0].Type.Equals(isAsync ? typeof(string) : typeof(BinaryContent)));
                Assert.IsTrue(method.Signature.Parameters[1].Type.Equals(isAsync ? typeof(BinaryContent) : typeof(string)));
                var protocolSyntax = CSharpSyntaxTree.ParseText(method.BodyStatements!.ToDisplayString()).GetRoot();
                var requestInvocation = protocolSyntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(candidate =>
                    candidate.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "CreateSendRequest");
                CollectionAssert.AreEqual(
                    new[] { method.Signature.Parameters[isAsync ? 1 : 0].Name, method.Signature.Parameters[isAsync ? 0 : 1].Name, method.Signature.Parameters[^1].Name },
                    requestInvocation.ArgumentList.Arguments.Select(argument => argument.Expression.ToString()));
                var convenience = client.Methods.OfType<ScmMethodProvider>().Single(candidate =>
                    candidate.Kind == ScmMethodKind.Convenience && candidate.Signature.Name == method.Signature.Name);
                var syntax = CSharpSyntaxTree.ParseText(convenience.BodyStatements!.ToDisplayString()).GetRoot();
                var invocation = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(candidate =>
                    candidate.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == method.Signature.Name);
                CollectionAssert.AreEqual(
                    isAsync
                        ? new[] { "content?.MediaType", "content", "cancellationToken.ToRequestOptions()" }
                        : new[] { "content", "content?.MediaType", "cancellationToken.ToRequestOptions()" },
                    invocation.ArgumentList.Arguments.Select(argument => argument.Expression.ToString()));
            }
        }

        [Test]
        public void MethodSignatureParametersAreIndependent()
        {
            var operations = new[] { "Send", "Receive" }.Select(name => InputFactory.Operation(
                name,
                parameters: [InputFactory.QueryParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true)],
                responses: [InputFactory.OperationResponse([204])])).ToArray();
            var serviceMethods = operations.Select(operation => InputFactory.BasicServiceMethod(
                operation.Name,
                operation,
                parameters: [InputFactory.MethodParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query)])).ToArray();
            var inputClient = InputFactory.Client("TestClient", methods: serviceMethods);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = client.Methods.OfType<ScmMethodProvider>()
                .Concat(client.RestClient.Methods.OfType<ScmMethodProvider>()).ToArray();
            Assert.AreEqual(10, methods.Length);

            for (int i = 0; i < methods.Length; i++)
            {
                for (int j = i + 1; j < methods.Length; j++)
                {
                    Assert.AreNotSame(methods[i].Signature.Parameters[0], methods[j].Signature.Parameters[0]);
                    Assert.AreNotSame(methods[i].Signature.Parameters[^1], methods[j].Signature.Parameters[^1]);
                }
            }

            var protocol = methods.Single(method => method.Kind == ScmMethodKind.Protocol && method.Signature.Name == "Send");
            protocol.Signature.Parameters[0].Update(name: "publishedIpAddress");
            protocol.Signature.Parameters[^1].Update(name: "publishedOptions");
            foreach (var method in methods.Where(method => !ReferenceEquals(method, protocol)))
            {
                Assert.AreEqual("sourceIPAddress", method.Signature.Parameters[0].Name);
                Assert.AreEqual(
                    method.Kind == ScmMethodKind.Convenience ? "cancellationToken" : "options",
                    method.Signature.Parameters[^1].Name);
            }
        }

        [Test]
        public async Task AcronymOperationParameterNames(
            [Values("sourceIpAddress", "targetDbName", "guestOsType", "IPv4Address", "IPv6Address")] string inputName,
            [Values(InputRequestLocation.Query, InputRequestLocation.Path, InputRequestLocation.Header, InputRequestLocation.Body)] InputRequestLocation location,
            [Values(false, true)] bool isExactName)
        {
            var expectedName = isExactName ? inputName : inputName switch
            {
                "sourceIpAddress" => "sourceIPAddress",
                "targetDbName" => "targetDBName",
                "guestOsType" => "guestOSType",
                "IPv4Address" => "ipv4Address",
                "IPv6Address" => "ipv6Address",
                _ => throw new InvalidOperationException()
            };
            const string wireName = "wire-name";
            InputParameter parameter = location switch
            {
                InputRequestLocation.Query => InputFactory.QueryParameter(inputName, InputPrimitiveType.String, isRequired: true, serializedName: wireName),
                InputRequestLocation.Path => InputFactory.PathParameter(inputName, InputPrimitiveType.String, isRequired: true, serializedName: wireName),
                InputRequestLocation.Header => InputFactory.HeaderParameter(inputName, InputPrimitiveType.String, isRequired: true, serializedName: wireName),
                InputRequestLocation.Body => InputFactory.BodyParameter(inputName, InputPrimitiveType.String, isRequired: true),
                _ => throw new InvalidOperationException()
            };
            typeof(InputProperty).GetProperty(nameof(InputProperty.IsExactName))!.SetValue(parameter, isExactName);
            var operation = InputFactory.Operation(
                "Send",
                parameters: [parameter],
                uri: location == InputRequestLocation.Path ? "/things/{wire-name}" : "",
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send",
                operation,
                parameters: [InputFactory.MethodParameter(inputName, InputPrimitiveType.String, isRequired: true, location: location, isExactName: isExactName)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                configuration: """{"disable-xml-docs": false, "package-name": "Sample"}""");
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);
            Assert.AreEqual(4, methods.Count);

            foreach (var method in methods)
            {
                var isProtocol = method.Kind == ScmMethodKind.Protocol;
                var emittedName = isProtocol && location == InputRequestLocation.Body ? "content" : expectedName;
                Assert.AreEqual(emittedName, method.Signature.Parameters[0].Name);
                using var writer = new CodeWriter();
                writer.WriteMethod(method);
                var text = writer.ToString(false);
                StringAssert.Contains($"<param name=\"{emittedName}\">", text);
                StringAssert.Contains($"<paramref name=\"{emittedName}\"/>", text);
                StringAssert.Contains($"nameof({emittedName})", text);
                if (isProtocol)
                {
                    StringAssert.Contains($"CreateSendRequest({emittedName}, options)", text);
                }
                else if (location == InputRequestLocation.Body)
                {
                    StringAssert.Contains($"FromString({expectedName})", text);
                }
                else
                {
                    StringAssert.Contains($"this.{method.Signature.Name}({expectedName}, cancellationToken.ToRequestOptions())", text);
                }
            }

            var request = client.RestClient.Methods.Single();
            Assert.AreEqual(location == InputRequestLocation.Body ? "content" : expectedName, request.Signature.Parameters[0].Name);
            using var requestWriter = new CodeWriter();
            requestWriter.WriteMethod(request);
            var requestText = requestWriter.ToString(false);
            var expectedSerialization = location switch
            {
                InputRequestLocation.Query => $"uri.AppendQuery(\"{wireName}\", {expectedName},",
                InputRequestLocation.Path => $"uri.AppendPath({expectedName},",
                InputRequestLocation.Header => $"request.Headers.Set(\"{wireName}\", {expectedName})",
                InputRequestLocation.Body => "request.Content = content;",
                _ => throw new InvalidOperationException()
            };
            StringAssert.Contains(expectedSerialization, requestText);
        }

        [Test]
        public async Task AcronymSpreadParameterReferences()
        {
            var model = InputFactory.Model(
                "Network",
                usage: InputModelTypeUsage.Spread,
                properties:
                [
                    InputFactory.Property("sourceIpAddress", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("targetDbName", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("guestOsType", InputPrimitiveType.String, isRequired: true)
                ]);
            var operation = InputFactory.Operation(
                "Send",
                parameters: [InputFactory.BodyParameter("network", model, isRequired: true, scope: InputParameterScope.Spread)],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Spread),
                    InputFactory.MethodParameter("targetDbName", InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Spread),
                    InputFactory.MethodParameter("guestOsType", InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Spread)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [model]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);
            var convenienceMethods = methods.Where(method => method.Kind == ScmMethodKind.Convenience).ToArray();
            Assert.AreEqual(2, convenienceMethods.Length);
            foreach (var method in convenienceMethods)
            {
                CollectionAssert.AreEqual(
                    new[] { "sourceIPAddress", "targetDBName", "guestOSType" },
                    method.Signature.Parameters.Take(3).Select(parameter => parameter.Name));
                StringAssert.Contains(
                    "new global::Sample.Models.Network(sourceIPAddress, targetDBName, guestOSType, default)",
                    method.BodyStatements!.ToDisplayString());
            }
        }

        [Test]
        public async Task AcronymSpreadParametersPreserveSignatures(
            [Values("Normalized", "Exact", "Custom", "LastContract")] string signatureSource)
        {
            string[] inputNames = ["targetDbName", "sourceIpAddress", "guestOsType"];
            string[] wireNames = ["target-db", "source-ip", "guest-os"];
            var model = InputFactory.Model(
                "Network",
                usage: InputModelTypeUsage.Spread,
                properties:
                [
                    InputFactory.Property("sourceIpAddress", InputPrimitiveType.String, isRequired: true, wireName: wireNames[1]),
                    InputFactory.Property("targetDbName", InputPrimitiveType.String, isRequired: true, wireName: wireNames[0]),
                    InputFactory.Property("guestOsType", InputPrimitiveType.String, wireName: wireNames[2])
                ]);
            var operation = InputFactory.Operation(
                "Send",
                parameters: [InputFactory.BodyParameter("network", model, isRequired: true, scope: InputParameterScope.Spread)],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send",
                operation,
                parameters: inputNames.Select((name, index) => InputFactory.MethodParameter(
                    name, InputPrimitiveType.String, isRequired: index < 2, scope: InputParameterScope.Spread,
                    serializedName: wireNames[index], isExactName: signatureSource == "Exact")).ToArray());
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                inputModels: () => [model],
                compilation: signatureSource == "Custom" ? async () => await Helpers.GetCompilationFromDirectoryAsync("Custom") : null,
                lastContractCompilation: signatureSource == "LastContract" ? async () => await Helpers.GetCompilationFromDirectoryAsync("LastContract") : null);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            client.ProcessTypeForBackCompatibility();
            var methods = client.Methods.OfType<ScmMethodProvider>().ToArray();
            Assert.AreEqual(4, methods.Length);

            foreach (var method in methods)
            {
                var body = method.BodyStatements!.ToDisplayString();
                if (method.Kind == ScmMethodKind.Protocol)
                {
                    CollectionAssert.AreEqual(new[] { "content", "options" }, method.Signature.Parameters.Select(parameter => parameter.Name));
                    StringAssert.Contains("this.CreateSendRequest(content, options)", body);
                    continue;
                }

                var suffix = method.Signature.Name.EndsWith("Async", StringComparison.Ordinal) ? "Async" : "Sync";
                string[] expectedNames = signatureSource switch
                {
                    "Exact" => inputNames,
                    "Custom" => [$"customDbName{suffix}", $"customIpAddress{suffix}", $"customOsType{suffix}"],
                    "LastContract" => [$"publishedDbName{suffix}", $"publishedIpAddress{suffix}", $"publishedOsType{suffix}"],
                    _ => ["targetDBName", "sourceIPAddress", "guestOSType"]
                };
                var expectedToken = signatureSource switch
                {
                    "Custom" => $"customToken{suffix}",
                    "LastContract" => $"publishedToken{suffix}",
                    _ => "cancellationToken"
                };
                CollectionAssert.AreEqual(expectedNames, method.Signature.Parameters.Take(3).Select(parameter => parameter.Name));
                CollectionAssert.AreEqual(wireNames, method.Signature.Parameters.Take(3).Select(parameter => parameter.WireInfo.SerializedName));
                Assert.IsTrue(method.Signature.Parameters.Take(3).All(parameter => parameter.SpreadSource != null));
                Assert.AreEqual(signatureSource == "Custom", method.IsPartialMethod);
                Assert.AreEqual(signatureSource != "Custom", method.Signature.Parameters[2].DefaultValue != null);

                var syntax = CSharpSyntaxTree.ParseText(body).GetRoot();
                var construction = syntax.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Single(expression =>
                    expression.Type.ToString().EndsWith(".Network", StringComparison.Ordinal));
                CollectionAssert.AreEqual(
                    new[] { expectedNames[1], expectedNames[0], expectedNames[2], "default" },
                    construction.ArgumentList!.Arguments.Select(argument => argument.Expression.ToString()));
                StringAssert.Contains($"this.{method.Signature.Name}(spreadModel, {expectedToken}.ToRequestOptions())", body);
            }

            CollectionAssert.AreEqual(inputNames, serviceMethod.Parameters.Select(parameter => parameter.Name));
            CollectionAssert.AreEqual(new[] { "content", "options" }, client.RestClient.Methods.Single().Signature.Parameters.Select(parameter => parameter.Name));
        }

        [Test]
        public void PagingAndStreamingArgumentsFollowCreateRequestSignature(
            [Values(false, true)] bool isStreaming,
            [Values(false, true)] bool omitPathParameter)
        {
            var item = InputFactory.Model("Item", properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var page = InputFactory.Model("Page", properties: [InputFactory.Property("items", InputFactory.Array(item))]);
            InputType responseType = isStreaming
                ? new InputStreamingType("JsonlStream", "Streaming.Jsonl.JsonlStream", item, ["application/jsonl"])
                : page;
            var operation = InputFactory.Operation(
                "Receive",
                parameters:
                [
                    InputFactory.PathParameter("targetDbName", InputPrimitiveType.String, serializedName: "db-name"),
                    InputFactory.QueryParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true, serializedName: "ip-address")
                ],
                uri: "/networks/{db-name}",
                responses: [InputFactory.OperationResponse([200], responseType)],
                bufferResponse: !isStreaming);
            var methodParameters = new List<InputMethodParameter>();
            if (!omitPathParameter)
            {
                methodParameters.Add(InputFactory.MethodParameter(
                    "targetDbName", InputPrimitiveType.String, location: InputRequestLocation.Path, serializedName: "db-name"));
            }
            methodParameters.Add(InputFactory.MethodParameter(
                "sourceIpAddress", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query, serializedName: "ip-address"));
            InputServiceMethod serviceMethod = isStreaming
                ? InputFactory.BasicServiceMethod(
                    "Receive", operation, parameters: methodParameters, response: InputFactory.ServiceMethodResponse(responseType, null))
                : InputFactory.PagingServiceMethod(
                    "Receive", operation, parameters: methodParameters, response: InputFactory.ServiceMethodResponse(responseType, null),
                    pagingMetadata: InputFactory.PagingMetadata(["items"], null, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [item, page]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = client.Methods.OfType<ScmMethodProvider>().Where(method => method.Kind == ScmMethodKind.Convenience).ToArray();
            Assert.AreEqual(isStreaming ? 1 : 2, methods.Length);

            var request = client.RestClient.GetCreateRequestMethod(operation);
            CollectionAssert.AreEqual(
                new[] { "targetDBName", "sourceIPAddress", "options" },
                request.Signature.Parameters.Select(parameter => parameter.Name));
            Assert.IsTrue(request.Signature.Parameters.All(parameter => parameter.DefaultValue is null));

            foreach (var method in methods)
            {
                var syntax = CSharpSyntaxTree.ParseText(method.BodyStatements!.ToDisplayString()).GetRoot();
                var arguments = isStreaming
                    ? syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(invocation =>
                        invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == request.Signature.Name).ArgumentList.Arguments
                    : syntax.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Single(construction =>
                        construction.Type.ToString().Contains("CollectionResult", StringComparison.Ordinal)).ArgumentList!.Arguments;
                IEnumerable<ArgumentSyntax> requestArguments = isStreaming ? arguments : arguments.Skip(1).Take(3);
                CollectionAssert.AreEqual(
                    new[] { omitPathParameter ? "null" : "targetDBName", "sourceIPAddress", "cancellationToken.ToRequestOptions()" },
                    requestArguments.Select(argument => argument.Expression.ToString()));
                CollectionAssert.AreEqual(
                    omitPathParameter ? new[] { "targetDBName", "sourceIPAddress", "options" } : new string?[] { null, null, null },
                    requestArguments.Select(argument => argument.NameColon?.Name.Identifier.ValueText));
                if (!isStreaming)
                {
                    CollectionAssert.AreEqual(
                        new[] { "this", "_modelReaderWriterOptions" },
                        new[] { arguments.First(), arguments.Last() }.Select(argument => argument.Expression.ToString()));
                }
            }
        }

        [Test]
        public async Task AcronymGroupedParameterReferences()
        {
            var optionsModel = InputFactory.Model(
                "NetworkOptions",
                properties: [InputFactory.Property("sourceIpAddress", InputPrimitiveType.String, isRequired: true, isHttpMetadata: true, wireName: "source-ip")]);
            var query = InputFactory.QueryParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true, serializedName: "source-ip");
            query.Update(methodParameterSegments:
            [
                InputFactory.MethodParameter("targetDbOptions", optionsModel, isRequired: true, location: InputRequestLocation.Query),
                InputFactory.MethodParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true)
            ]);
            var operation = InputFactory.Operation("Send", parameters: [query], responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send",
                operation,
                parameters: [InputFactory.MethodParameter("targetDbOptions", optionsModel, isRequired: true, location: InputRequestLocation.Query)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);
            Assert.AreEqual(4, methods.Count);
            foreach (var method in methods)
            {
                Assert.AreEqual("targetDBOptions", method.Signature.Parameters[0].Name);
                var body = method.BodyStatements!.ToDisplayString();
                StringAssert.Contains("nameof(targetDBOptions)", body);
                StringAssert.Contains(
                    method.Kind == ScmMethodKind.Protocol
                        ? "this.CreateSendRequest(targetDBOptions.SourceIPAddress,"
                        : $"this.{method.Signature.Name}(targetDBOptions,",
                    body);
            }
            var request = client.RestClient.Methods.Single();
            using var writer = new CodeWriter();
            writer.WriteMethod(request);
            StringAssert.Contains("uri.AppendQuery(\"source-ip\", sourceIPAddress,", writer.ToString(false));
        }

        [Test]
        public void ListMethodWithNoPaging()
        {
            MockHelpers.LoadMockGenerator();
            var inputModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
            ]);
            var modelType = ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(inputModel);
            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Array(inputModel));
            var operation = InputFactory.Operation("getCats", responses: [response]);
            var inputServiceMethod = InputFactory.BasicServiceMethod("Test", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            // there should be no CollectionResultDefinition
            Assert.IsFalse(ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders.SelectMany(t => t.NestedTypes).Any(t => t is CollectionResultDefinition));

            var methodCollection = new ScmMethodProviderCollection(inputClient.Methods.First(), client!);
            Assert.IsNotNull(methodCollection);
            Assert.AreEqual(4, methodCollection.Count);
            var listMethod = methodCollection.FirstOrDefault(
                m => !m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "GetCats");
            Assert.IsNotNull(listMethod);
            var signature = listMethod!.Signature;

            var expectedReturnType = new CSharpType(typeof(ClientResult<>), new CSharpType(typeof(IReadOnlyList<>), modelType!));
            Assert.IsTrue(signature.ReturnType!.Equals(expectedReturnType));
        }

        [Test]
        public void ListMethodWithImplicitPaging()
        {
            var pagingMetadata = InputFactory.PagingMetadata(
                ["items"],
                null,
                null);
            var inputModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
            ]);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "page",
                    properties: [InputFactory.Property("cats", InputFactory.Array(inputModel))]));
            var operation = InputFactory.Operation("getCats", responses: [response]);
            var inputServiceMethod = InputFactory.PagingServiceMethod("Test", operation, pagingMetadata: pagingMetadata);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel], clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            // there should be a CollectionResultDefinition
            var collectionResultDefinition = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders.SelectMany(t => t.NestedTypes).FirstOrDefault(
               t => t is CollectionResultDefinition);
            Assert.IsNotNull(collectionResultDefinition);

            var methodCollection = new ScmMethodProviderCollection(inputClient.Methods.First(), client!);
            Assert.IsNotNull(methodCollection);
            Assert.AreEqual(4, methodCollection.Count);

            var listMethod = methodCollection.FirstOrDefault(
                m => !m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "GetCats");
            Assert.IsNotNull(listMethod);

            var signature = listMethod!.Signature;
            var expectedReturnType = new CSharpType(typeof(CollectionResult));
            Assert.IsTrue(signature.ReturnType!.Equals(expectedReturnType));
        }

        [Test]
        public void NextLinkPagingOmitsOnlyContinuationToken(
            [Values] bool supportsPageResumption,
            [Values] bool hasNextLink,
            [Values] bool isHeader,
            [Values] bool isContinuationToken,
            [Values] bool emptyTokenSegments)
        {
            InputParameter token = isHeader
                ? InputFactory.HeaderParameter("token", InputPrimitiveType.String)
                : InputFactory.QueryParameter("token", InputPrimitiveType.String);
            var methodToken = InputFactory.MethodParameter("token", InputPrimitiveType.String,
                location: isHeader ? InputRequestLocation.Header : InputRequestLocation.Query);
            token.Update(isContinuationToken: isContinuationToken,
                methodParameterSegments: emptyTokenSegments ? [] : [methodToken]);
            if (emptyTokenSegments)
            {
                methodToken.Update(isContinuationToken: isContinuationToken);
            }
            var filter = InputFactory.QueryParameter("filter", InputPrimitiveType.String);
            var item = InputFactory.Model("Item");
            var page = InputFactory.Model("Page", properties:
            [
                InputFactory.Property("items", InputFactory.Array(item)),
                InputFactory.Property("nextLink", InputPrimitiveType.Url),
                InputFactory.Property("nextToken", InputPrimitiveType.String)
            ]);
            var operation = InputFactory.Operation("GetItems", parameters: [token, filter],
                responses: [InputFactory.OperationResponse([200], page)]);
            var method = InputFactory.PagingServiceMethod("GetItems", operation, parameters:
            [
                methodToken,
                InputFactory.MethodParameter("filter", InputPrimitiveType.String, location: InputRequestLocation.Query)
            ], pagingMetadata: new InputPagingServiceMetadata(
                ["items"],
                hasNextLink ? new InputNextLink(null, ["nextLink"], InputResponseLocation.Body, null) : null,
                hasNextLink ? null : new InputContinuationToken(token, ["nextToken"], InputResponseLocation.Body)));
            var inputClient = InputFactory.Client("TestClient", methods: [method]);
            MockHelpers.LoadMockGenerator(inputModels: () => [item, page], clients: () => [inputClient],
                clientResponseApi: supportsPageResumption ? new ResumableClientResultProvider() : null);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(method, client);
            var omitToken = supportsPageResumption && hasNextLink && isContinuationToken;

            using var writer = new CodeWriter();
            foreach (var generated in methods)
            {
                writer.WriteMethod(generated);
            }
            Assert.AreEqual(Helpers.GetExpectedFromFile(omitToken.ToString()), writer.ToString(false));
        }

        [TestCase(false)]
        [TestCase(true)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(true, false, true)]
        public async Task NextLinkPagingPreservesContinuationTokenOptionsBag(
            bool supportsPageResumption, bool standaloneToken = false, bool customizeMethods = false)
        {
            var optionsModel = InputFactory.Model("GetItemsOptions", properties:
            [
                InputFactory.Property("token", InputPrimitiveType.String, isHttpMetadata: true),
                InputFactory.Property("filter", InputPrimitiveType.String, isHttpMetadata: true)
            ]);
            var options = InputFactory.MethodParameter("options", optionsModel, isRequired: true, location: InputRequestLocation.Query);
            var token = InputFactory.QueryParameter("token", InputPrimitiveType.String);
            var methodToken = InputFactory.MethodParameter("token", InputPrimitiveType.String, location: InputRequestLocation.Query);
            token.Update(isContinuationToken: true, methodParameterSegments: standaloneToken
                ? [methodToken]
                : [options, methodToken]);
            var filter = InputFactory.QueryParameter("filter", InputPrimitiveType.String);
            filter.Update(methodParameterSegments:
            [
                options, InputFactory.MethodParameter("filter", InputPrimitiveType.String)
            ]);
            var item = InputFactory.Model("Item");
            var page = InputFactory.Model("Page", properties:
            [
                InputFactory.Property("items", InputFactory.Array(item)),
                InputFactory.Property("nextLink", InputPrimitiveType.Url)
            ]);
            var operation = InputFactory.Operation("GetItems", parameters: [token, filter],
                responses: [InputFactory.OperationResponse([200], page)]);
            var method = InputFactory.PagingServiceMethod("GetItems", operation, parameters: standaloneToken ? [options, methodToken] : [options],
                pagingMetadata: new InputPagingServiceMetadata(["items"],
                    new InputNextLink(null, ["nextLink"], InputResponseLocation.Body, null), null));
            var inputClient = InputFactory.Client("TestClient", methods: [method]);
            await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [optionsModel, item, page], clients: () => [inputClient],
                compilation: customizeMethods ? () => Helpers.GetCompilationFromDirectoryAsync("CustomMethods") : null,
                clientResponseApi: supportsPageResumption ? new ResumableClientResultProvider() : null);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(method, client);

            using var writer = new CodeWriter();
            foreach (var generated in methods)
            {
                writer.WriteMethod(generated);
            }
            var baseline = customizeMethods ? "CustomMethods" : standaloneToken ? supportsPageResumption.ToString() : null;
            Assert.AreEqual(Helpers.GetExpectedFromFile(baseline), writer.ToString(false));
        }

        [Test]
        public void ListMethodWithInheritedPageItems()
        {
            var pagingMetadata = InputFactory.PagingMetadata(
                ["value"],
                null,
                null);
            var itemModel = InputFactory.Model("cat");
            var basePageModel = InputFactory.Model(
                "basePage",
                properties: [InputFactory.Property("value", InputFactory.Array(itemModel))]);
            var responseModel = InputFactory.Model(
                "page",
                properties: [InputFactory.Property("summary", InputPrimitiveType.String)],
                baseModel: basePageModel);
            var response = InputFactory.OperationResponse([200], responseModel);
            var operation = InputFactory.Operation("getCats", responses: [response]);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "Test",
                operation,
                response: InputFactory.ServiceMethodResponse(responseModel, null),
                pagingMetadata: pagingMetadata);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator(
                inputModels: () => [itemModel, basePageModel, responseModel],
                clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var itemModelType = ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(itemModel);

            var methodCollection = new ScmMethodProviderCollection(inputClient.Methods.First(), client!);
            var listMethod = methodCollection.FirstOrDefault(
                m => !m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "GetCats");
            Assert.IsNotNull(listMethod);

            var expectedReturnType = new CSharpType(typeof(CollectionResult<>), itemModelType!);
            Assert.IsTrue(listMethod!.Signature.ReturnType!.Equals(expectedReturnType));
        }

        [Test]
        public void ListMethodWithRedeclaredPageItemsUsesDerivedProperty()
        {
            var pagingMetadata = InputFactory.PagingMetadata(
                ["value"],
                null,
                null);
            var baseItemModel = InputFactory.Model("baseCat");
            var derivedItemModel = InputFactory.Model("derivedCat");
            var basePageModel = InputFactory.Model(
                "basePage",
                properties: [InputFactory.Property("value", InputFactory.Array(baseItemModel))]);
            var responseModel = InputFactory.Model(
                "page",
                properties: [InputFactory.Property("value", InputFactory.Array(derivedItemModel))],
                baseModel: basePageModel);
            var response = InputFactory.OperationResponse([200], responseModel);
            var operation = InputFactory.Operation("getCats", responses: [response]);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "Test",
                operation,
                response: InputFactory.ServiceMethodResponse(responseModel, null),
                pagingMetadata: pagingMetadata);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator(
                inputModels: () => [baseItemModel, derivedItemModel, basePageModel, responseModel],
                clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);
            var derivedItemModelType = ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(derivedItemModel);

            var methodCollection = new ScmMethodProviderCollection(inputClient.Methods.First(), client!);
            var listMethod = methodCollection.FirstOrDefault(
                m => !m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "GetCats");
            Assert.IsNotNull(listMethod);

            var expectedReturnType = new CSharpType(typeof(CollectionResult<>), derivedItemModelType!);
            Assert.IsTrue(listMethod!.Signature.ReturnType!.Equals(expectedReturnType));
        }

        [TestCase(true, InputRequestLocation.Header)]
        [TestCase(true, InputRequestLocation.Body)]
        [TestCase(false, InputRequestLocation.Header)]
        [TestCase(false, InputRequestLocation.Body)]
        public void ListMethodWithEnumParameter(bool isExtensible, InputRequestLocation location)
        {
            var enumType = InputFactory.StringEnum("color", [("red", "red")], isExtensible: isExtensible);
            InputParameter parameter = InputFactory.BodyParameter("color", enumType, isRequired: true);
            switch (location)
            {
                case InputRequestLocation.Header:
                    parameter = InputFactory.HeaderParameter("color", enumType, isRequired: true);
                    break;
                case InputRequestLocation.Body:
                    parameter = InputFactory.BodyParameter("color", enumType, isRequired: true);
                    break;
            }
            IReadOnlyList<InputParameter> parameters = [parameter];
            IReadOnlyList<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter(
                "color",
                enumType,
                location: location,
                isRequired: true)
            ];
            var pagingMetadata = InputFactory.PagingMetadata(
                ["items"],
                null,
                null);
            var inputModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
            ]);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "page",
                    properties: [InputFactory.Property("cats", InputFactory.Array(inputModel))]));
            var operation = InputFactory.Operation("getCats", responses: [response], parameters: parameters);
            var inputServiceMethod = InputFactory.PagingServiceMethod("Test", operation, pagingMetadata: pagingMetadata, parameters: methodParameters);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel], clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            // there should be a CollectionResultDefinition
            var collectionResultDefinition = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders.SelectMany(t => t.NestedTypes).FirstOrDefault(
               t => t is CollectionResultDefinition);
            Assert.IsNotNull(collectionResultDefinition);

            var methodCollection = new ScmMethodProviderCollection(inputClient.Methods.First(), client!);
            Assert.IsNotNull(methodCollection);
            Assert.AreEqual(4, methodCollection.Count);

            var convenienceMethod = methodCollection.FirstOrDefault(
                m => !m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "GetCats");
            Assert.IsNotNull(convenienceMethod);

            var signature = convenienceMethod!.Signature;
            var expectedReturnType = new CSharpType(typeof(CollectionResult));
            Assert.IsTrue(signature.ReturnType!.Equals(expectedReturnType));

            var colorParameter = signature.Parameters.FirstOrDefault(p => p.Name == "color");
            Assert.IsNotNull(colorParameter);
            var expectedType = ScmCodeModelGenerator.Instance.TypeFactory.CreateEnum(enumType);
            Assert.IsTrue(expectedType!.Type.Equals(colorParameter!.Type));

            if (location == InputRequestLocation.Header)
            {
                if (isExtensible)
                {
                    StringAssert.Contains("color.ToString()", convenienceMethod.BodyStatements!.ToDisplayString());
                }
                else
                {
                    StringAssert.Contains("color.ToSerialString()",
                        convenienceMethod.BodyStatements!.ToDisplayString());
                }
            }
            else
            {
                if (isExtensible)
                {
                    StringAssert.Contains("content.JsonWriter.WriteStringValue(color.ToString())", convenienceMethod.BodyStatements!.ToDisplayString());
                }
                else
                {
                    StringAssert.Contains("content.JsonWriter.WriteStringValue(color.ToSerialString())",
                        convenienceMethod.BodyStatements!.ToDisplayString());
                }
            }
        }

        // Enum bodies must be serialized via Utf8JsonWriter (not BinaryData.FromObjectAsJson<T>) to stay AOT/trim safe (IL2026/IL3050).
        [TestCase(false, false, "content.JsonWriter.WriteStringValue(color.ToSerialString())")]
        [TestCase(true, false, "content.JsonWriter.WriteStringValue(color.ToString())")]
        [TestCase(false, true, "content.JsonWriter.WriteNumberValue(((int)color))")]
        [TestCase(true, true, "content.JsonWriter.WriteNumberValue(color.ToSerialInt32())")]
        public void EnumBodySerializedWithUtf8JsonWriter(bool isExtensible, bool useInt, string expectedWriteExpression)
        {
            InputType enumType = useInt
                ? InputFactory.Int32Enum("color", [("red", 1), ("green", 2)], isExtensible: isExtensible)
                : InputFactory.StringEnum("color", [("red", "red"), ("green", "green")], isExtensible: isExtensible);

            var inputOperation = InputFactory.Operation(
                "PutColor",
                parameters: [InputFactory.BodyParameter("color", enumType, isRequired: true)],
                responses: [InputFactory.OperationResponse([200])]);
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "PutColor",
                inputOperation,
                parameters: [InputFactory.MethodParameter("color", enumType, location: InputRequestLocation.Body, isRequired: true)]);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => !m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "PutColor");
            Assert.IsNotNull(convenienceMethod);

            var statements = convenienceMethod!.BodyStatements!.ToDisplayString();
            StringAssert.Contains("new global::Sample.Utf8JsonBinaryContent()", statements);
            StringAssert.Contains(expectedWriteExpression, statements);
            StringAssert.DoesNotContain("FromObjectAsJson", statements);
        }

        // String bodies with a JSON media type must be serialized via Utf8JsonWriter (not BinaryData.FromObjectAsJson<T>) to stay AOT/trim safe (IL2026/IL3050).
        [Test]
        public void JsonStringBodySerializedWithUtf8JsonWriter()
        {
            var inputOperation = InputFactory.Operation(
                "PutString",
                parameters: [InputFactory.BodyParameter("value", InputPrimitiveType.String, isRequired: true)],
                responses: [InputFactory.OperationResponse([200])],
                requestMediaTypes: ["application/json"]);
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "PutString",
                inputOperation,
                parameters: [InputFactory.MethodParameter("value", InputPrimitiveType.String, location: InputRequestLocation.Body, isRequired: true)]);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => !m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "PutString");
            Assert.IsNotNull(convenienceMethod);

            var statements = convenienceMethod!.BodyStatements!.ToDisplayString();
            StringAssert.Contains("new global::Sample.Utf8JsonBinaryContent()", statements);
            StringAssert.Contains("content.JsonWriter.WriteStringValue(value)", statements);
            StringAssert.DoesNotContain("FromObjectAsJson", statements);
        }

        [TestCase(true, false, true)]
        [TestCase(true, true, true)]
        [TestCase(false, false, false)]
        [TestCase(false, true, false)]
        public void RequestOptionsOptionality(bool inBody, bool hasOptionalParameter, bool shouldBeOptional)
        {
            MockHelpers.LoadMockGenerator();
            InputParameter parameter = inBody
                ? InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: !hasOptionalParameter)
                : InputFactory.QueryParameter("message", InputPrimitiveType.Boolean, isRequired: !hasOptionalParameter);
            IReadOnlyList<InputParameter> parameters = [parameter];
            IReadOnlyList<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter(
                "message",
                InputPrimitiveType.Boolean,
                location: inBody ? InputRequestLocation.Body : InputRequestLocation.Query,
                isRequired: !hasOptionalParameter)
            ];
            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: parameters);
            var inputServiceMethod = InputFactory.BasicServiceMethod("Test", inputOperation, parameters: methodParameters);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "TestOperation");
            Assert.IsNotNull(protocolMethod);
            Assert.AreEqual(inputServiceMethod, protocolMethod!.ServiceMethod);

            var optionsParameter = protocolMethod!.Signature.Parameters.Single(p => p.Name == "options");
            Assert.AreEqual(shouldBeOptional, optionsParameter.DefaultValue != null);

            if (!shouldBeOptional)
            {
                Assert.IsTrue(protocolMethod.Signature.Parameters.All(p => p.DefaultValue == null));
            }
        }

        [Test]
        public void RequestOptionsIsOptionalWhenNoConvenience()
        {
            MockHelpers.LoadMockGenerator();
            var inputOperation = InputFactory.Operation(
                "TestOperation",
                generateConvenienceMethod: false);
            var inputServiceMethod = InputFactory.BasicServiceMethod("Test", inputOperation);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "TestOperation");
            Assert.IsNotNull(protocolMethod);
            Assert.AreEqual(inputServiceMethod, protocolMethod!.ServiceMethod);

            var optionsParameter = protocolMethod!.Signature.Parameters.Single(p => p.Name == "options");
            Assert.IsNotNull(optionsParameter.DefaultValue);
        }

        [Test]
        public void ProtocolMethodWithMultipleOptionalParameters()
        {
            MockHelpers.LoadMockGenerator();
            List<InputQueryParameter> parameters =
            [
                InputFactory.QueryParameter(
                    "required1",
                    InputPrimitiveType.String,
                    isRequired: true),
                InputFactory.QueryParameter(
                    "optional1",
                    InputPrimitiveType.String,
                    isRequired: false),
                InputFactory.QueryParameter(
                    "optional2",
                    InputPrimitiveType.Int32,
                    isRequired: false),
                InputFactory.QueryParameter(
                    "optional3",
                    InputPrimitiveType.Boolean,
                    isRequired: false)
            ];
            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter(
                    "required1",
                    InputPrimitiveType.String,
                    isRequired: true,
                    location: InputRequestLocation.Query),
                InputFactory.MethodParameter(
                    "optional1",
                    InputPrimitiveType.String,
                    isRequired: false,
                    location: InputRequestLocation.Query),
                InputFactory.MethodParameter(
                    "optional2",
                    InputPrimitiveType.Int32,
                    isRequired: false,
                    location: InputRequestLocation.Query),
                InputFactory.MethodParameter(
                    "optional3",
                    InputPrimitiveType.Boolean,
                    isRequired: false,
                    location: InputRequestLocation.Query)
            ];
            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: parameters);
            var inputServiceMethod = InputFactory.BasicServiceMethod("Test", inputOperation, parameters: methodParameters);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var protocolMethods = methodCollection.Where(m =>
                m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name.StartsWith("TestOperation")).ToList();
            Assert.AreEqual(2, protocolMethods.Count);

            foreach (var protocolMethod in protocolMethods)
            {
                Assert.AreEqual(inputServiceMethod, protocolMethod.ServiceMethod);

                var protocolMethodParameters = protocolMethod.Signature.Parameters;

                // First required parameter should remain required
                var required1Param = protocolMethodParameters.Single(p => p.Name == "required1");
                Assert.IsNull(required1Param.DefaultValue, "Required parameter should remain required");
                Assert.IsFalse(required1Param.Type.IsNullable, "Required parameter should not be nullable");

                // First optional parameter should become required nullable
                var optional1Param = protocolMethodParameters.Single(p => p.Name == "optional1");
                Assert.IsNull(optional1Param.DefaultValue, "First optional parameter should become required");
                Assert.IsTrue(optional1Param.Type.IsNullable, "First optional parameter should be nullable");

                // Subsequent optional parameters still need to be made required
                var optional2Param = protocolMethodParameters.Single(p => p.Name == "optional2");
                Assert.IsNull(optional2Param.DefaultValue, "Second optional parameter should be required");
                Assert.IsTrue(optional2Param.Type.IsNullable, "Second optional parameter should be nullable");

                var optional3Param = protocolMethodParameters.Single(p => p.Name == "optional3");
                Assert.IsNull(optional3Param.DefaultValue, "Third optional parameter should be required");
                Assert.IsTrue(optional3Param.Type.IsNullable, "Third optional parameter should be nullable");

                // RequestOptions should be required
                var optionsParameter = protocolMethodParameters.Single(p => p.Name == "options");
                Assert.IsNull(optionsParameter.DefaultValue, "RequestOptions should be required");
            }
        }

        [Test]
        public void ProtocolMethodWithOptionalBodyParameter()
        {
            MockHelpers.LoadMockGenerator();
            List<InputParameter> parameters =
           [
               InputFactory.QueryParameter(
                    "required1",
                    InputPrimitiveType.String,
                    isRequired: true),
                InputFactory.BodyParameter(
                    "optional1",
                    InputPrimitiveType.String,
                    isRequired: false),
                InputFactory.QueryParameter(
                    "optional2",
                    InputPrimitiveType.Int32,
                    isRequired: false),
            ];
            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter(
                    "required1",
                    InputPrimitiveType.String,
                    isRequired: true,
                    location: InputRequestLocation.Query),
                InputFactory.MethodParameter(
                    "optional1",
                    InputPrimitiveType.String,
                    isRequired: false,
                    location: InputRequestLocation.Body),
                InputFactory.MethodParameter(
                    "optional2",
                    InputPrimitiveType.Int32,
                    isRequired: false,
                    location: InputRequestLocation.Query),
            ];
            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: parameters);
            var inputServiceMethod = InputFactory.BasicServiceMethod("Test", inputOperation, parameters: methodParameters);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var protocolMethods = methodCollection.Where(m =>
                m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name.StartsWith("TestOperation")).ToList();
            Assert.AreEqual(2, protocolMethods.Count);

            foreach (var protocolMethod in protocolMethods)
            {
                Assert.AreEqual(inputServiceMethod, protocolMethod.ServiceMethod);

                var protocolMethodParameters = protocolMethod.Signature.Parameters;

                // First required parameter should remain required
                var required1Param = protocolMethodParameters.Single(p => p.Name == "required1");
                Assert.IsNull(required1Param.DefaultValue, "Required parameter should remain required");
                Assert.IsFalse(required1Param.Type.IsNullable, "Required parameter should not be nullable");

                // Body parameter should become required nullable
                var bodyParam = protocolMethodParameters.Single(p => p.Name == "content");
                Assert.IsNull(bodyParam.DefaultValue, "Body parameter should become required");
                Assert.AreEqual(ParameterValidationType.None, bodyParam.Validation, "Body parameter should not have any validation");

                // Subsequent optional parameters should remain optional
                var optional2Param = protocolMethodParameters.Single(p => p.Name == "optional2");
                Assert.IsNotNull(optional2Param.DefaultValue, "Second optional parameter should remain optional");
                Assert.IsTrue(optional2Param.Type.IsNullable, "Second optional parameter should not be nullable");

                // RequestOptions should be optional
                var optionsParameter = protocolMethodParameters.Single(p => p.Name == "options");
                Assert.IsNotNull(optionsParameter.DefaultValue, "RequestOptions should be optional");
            }
        }

        // Regression test for https://github.com/Azure/azure-sdk-for-net/issues/60160.
        // When an optional parameter appears before a required body parameter in the operation
        // (e.g. an optional path version followed by the required body), the protocol method
        // reorders its parameters required-first, which differs from the CreateRequest method's
        // declaration order. The call site must still pass the arguments in the CreateRequest
        // method's parameter order, not the protocol method's order.
        [Test]
        public void ProtocolMethodCallsCreateRequestWithArgumentsInBuilderOrder()
        {
            MockHelpers.LoadMockGenerator();
            List<InputParameter> parameters =
            [
                InputFactory.PathParameter(
                    "name",
                    InputPrimitiveType.String,
                    isRequired: true),
                InputFactory.PathParameter(
                    "version",
                    InputPrimitiveType.String,
                    isRequired: false),
                InputFactory.BodyParameter(
                    "body",
                    InputPrimitiveType.String,
                    isRequired: true),
            ];
            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter(
                    "name",
                    InputPrimitiveType.String,
                    isRequired: true,
                    location: InputRequestLocation.Path),
                InputFactory.MethodParameter(
                    "version",
                    InputPrimitiveType.String,
                    isRequired: false,
                    location: InputRequestLocation.Path),
                InputFactory.MethodParameter(
                    "body",
                    InputPrimitiveType.String,
                    isRequired: true,
                    location: InputRequestLocation.Body),
            ];
            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: parameters);
            var inputServiceMethod = InputFactory.BasicServiceMethod("Test", inputOperation, parameters: methodParameters);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);

            var protocolMethod = methodCollection.Single(m =>
                m.Signature.Parameters.Any(p => p.Name == "options")
                && m.Signature.Name == "TestOperation");

            // The protocol method orders parameters required-first: (name, content, version, options).
            var protocolParameterOrder = string.Join(", ", protocolMethod.Signature.Parameters.Select(p => p.Name));
            Assert.AreEqual("name, content, version, options", protocolParameterOrder);

            // The CreateRequest builder keeps declaration order: (name, version, content, options).
            var createRequestMethod = client!.RestClient.GetCreateRequestMethod(inputOperation);
            var expectedArguments = string.Join(", ", createRequestMethod.Signature.Parameters.Select(p => p.Name));
            Assert.AreEqual("name, version, content, options", expectedArguments);

            // The call site must use the CreateRequest builder's order, not the protocol method's order.
            var body = protocolMethod.BodyStatements!.ToDisplayString();
            StringAssert.Contains($"{createRequestMethod.Signature.Name}({expectedArguments})", body);
            StringAssert.DoesNotContain($"{createRequestMethod.Signature.Name}(name, content, version, options)", body);
        }

        [Test]
        public void OperationWithOptionalEnum()
        {
            MockHelpers.LoadMockGenerator();
            ScmMethodProvider? convenienceMethod = SetupOptionalEnumTest(false);

            var statements = convenienceMethod!.BodyStatements!.ToDisplayString();
            StringAssert.Contains("choice?.ToSerialString()", statements);
        }

        [Test]
        public void OperationWithOptionalExtensibleEnum()
        {
            MockHelpers.LoadMockGenerator();
            ScmMethodProvider? convenienceMethod = SetupOptionalEnumTest(true);

            var statements = convenienceMethod!.BodyStatements!.ToDisplayString();
            StringAssert.Contains("choice?.ToString()", statements);
        }

        [Test]
        public void OperationWithOptionalIntEnum()
        {
            MockHelpers.LoadMockGenerator();
            ScmMethodProvider? convenienceMethod = SetupOptionalEnumTest(false, true);

            var statements = convenienceMethod!.BodyStatements!.ToDisplayString();
            StringAssert.Contains("(int)choice", statements);
        }

        [Test]
        public void OperationWithOptionalExtensibleIntEnum()
        {
            MockHelpers.LoadMockGenerator();
            ScmMethodProvider? convenienceMethod = SetupOptionalEnumTest(true, true);

            var statements = convenienceMethod!.BodyStatements!.ToDisplayString();
            StringAssert.Contains("choice?.ToSerialInt32()", statements);
        }

        private static ScmMethodProvider? SetupOptionalEnumTest(bool isExtensible, bool useInt = false)
        {
            List<InputParameter> parameters =
            [
                InputFactory.QueryParameter(
                    "choice",
                    useInt
                        ? InputFactory.Int32Enum("TestEnum", [("Value1", 1), ("Value2", 2)], isExtensible: isExtensible)
                        : InputFactory.StringEnum("TestEnum", [("Value1", "value1"), ("Value2", "value2")], isExtensible: isExtensible),
                    isRequired: false)
            ];
            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter(
                    "choice",
                    useInt
                        ? InputFactory.Int32Enum("TestEnum", [("Value1", 1), ("Value2", 2)], isExtensible: isExtensible)
                        : InputFactory.StringEnum("TestEnum", [("Value1", "value1"), ("Value2", "value2")], isExtensible: isExtensible),
                    isRequired: false,
                    location: InputRequestLocation.Query)
            ];
            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: parameters);
            var inputServiceMethod = InputFactory.BasicServiceMethod("Test", inputOperation, parameters: methodParameters);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(inputClient.Methods.First(), client!);
            Assert.IsNotNull(methodCollection);
            Assert.AreEqual(4, methodCollection.Count);

            var convenienceMethod = methodCollection.FirstOrDefault(
                m => !m.Signature.Parameters.Any(p => p.Name == "options") && m.Signature.Name == "TestOperation");
            return convenienceMethod;
        }

        private static IEnumerable<TestCaseData> RequestBodyTypesSource()
        {
            yield return new TestCaseData(
                InputFactory.Array(
                    InputFactory.Model("cat", properties:
                    [
                        InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
                    ])));

            yield return new TestCaseData(
                InputFactory.Dictionary(
                    InputFactory.Model("cat", properties:
                    [
                        InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
                    ])));

            yield return new TestCaseData(
                    InputFactory.Model("cat", properties:
                    [
                        InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
                    ]));
        }

        [TestCaseSource(nameof(RequestBodyTypesSource))]
        public void RequestBodyConstructedUsingBinaryContentHelpers(InputType inputType)
        {
            MockHelpers.LoadMockGenerator();
            var parameter = InputFactory.BodyParameter("message", inputType, isRequired: true);
            var methodParameter = InputFactory.MethodParameter(
                "message",
                inputType,
                location: InputRequestLocation.Body,
                isRequired: true);

            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: [parameter]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("TestOperation", inputOperation,
                parameters: [methodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Signature.Parameters.Any(p => p.Name == "message") && m.Signature.Name == "TestOperation");
            Assert.IsNotNull(convenienceMethod);

            if (inputType is InputArrayType)
            {
                Assert.IsTrue(convenienceMethod!.BodyStatements!.ToDisplayString()
                    .Contains("using global::System.ClientModel.BinaryContent content = global::Sample.BinaryContentHelper.FromEnumerable(message, _modelReaderWriterOptions);"));
            }
            else if (inputType is InputDictionaryType)
            {
                Assert.IsTrue(convenienceMethod!.BodyStatements!.ToDisplayString()
                    .Contains("using global::System.ClientModel.BinaryContent content = global::Sample.BinaryContentHelper.FromDictionary(message, _modelReaderWriterOptions);"));
            }
            else
            {
                Assert.IsFalse(convenienceMethod!.BodyStatements!.ToDisplayString().Contains("BinaryContentHelper"));
            }
        }

        [Test]
        public void RequestBodyConstructedUsingReadOnlyMemoryBinaryContentHelpers()
        {
            MockHelpers.LoadMockGenerator(createCSharpTypeCore: _ => new CSharpType(typeof(ReadOnlyMemory<int>)));
            var inputType = InputFactory.Array(InputPrimitiveType.Int32);

            var parameter = InputFactory.BodyParameter("data", inputType, isRequired: true);
            var methodParameter = InputFactory.MethodParameter(
                "data",
                inputType,
                location: InputRequestLocation.Body,
                isRequired: true);

            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: [parameter]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("TestOperation", inputOperation,
                parameters: [methodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Signature.Parameters.Any(p => p.Name == "data") && m.Signature.Name == "TestOperation");
            Assert.IsNotNull(convenienceMethod);

            Assert.IsTrue(convenienceMethod!.BodyStatements!.ToDisplayString()
                .Contains("using global::System.ClientModel.BinaryContent content = global::Sample.BinaryContentHelper.FromEnumerable(data.Span, _modelReaderWriterOptions);"));
        }

        [Test]
        public void CanRemoveParameterFromMethods()
        {
            var parameter1 = InputFactory.HeaderParameter("toRemove", InputPrimitiveType.String, isRequired: true);
            var parameter2 = InputFactory.HeaderParameter("data", InputPrimitiveType.String, isRequired: true);
            var methodParameter1 = InputFactory.MethodParameter("toRemove", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Header);
            var methodParameter2 = InputFactory.MethodParameter("data", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Header);

            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: [parameter1, parameter2]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("TestOperation", inputOperation,
                parameters: [methodParameter1, methodParameter2]);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            MockHelpers.LoadMockGenerator(createParameterCore: parameter =>
            {
                if (parameter.Name == "toRemove")
                {
                    return null;
                }
                return new ParameterProvider(parameter);
            });
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            foreach (var method in methodCollection)
            {
                // Ensure that the parameter "toRemove" is not present in the method signature
                Assert.IsFalse(method.Signature.Parameters.Any(p => p.Name == "toRemove"));
            }

            var restClient = client!.RestClient;
            foreach (var method in restClient.Methods)
            {
                // Ensure that the parameter "toRemove" is not present in the rest client method signature
                Assert.IsFalse(method.Signature.Parameters.Any(p => p.Name == "toRemove"));
            }
        }

        [TestCaseSource(nameof(RequestBodyTypesSource))]
        public void RequestBodyConstructedRespectingRequestContentApi(InputType inputType)
        {
            MockHelpers.LoadMockGenerator(requestContentApi: TestRequestContentApi.Instance);
            var parameter = InputFactory.BodyParameter("message", inputType, isRequired: true);
            var methodParameter = InputFactory.MethodParameter("message", inputType, isRequired: true);

            var inputOperation = InputFactory.Operation(
                "TestOperation",
                parameters: [parameter]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("TestOperation", inputOperation,
                parameters: [methodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Signature.Parameters.Any(p => p.Name == "message") && m.Signature.Name == "TestOperation");
            Assert.IsNotNull(convenienceMethod);

            if (inputType is InputArrayType)
            {
                Assert.IsTrue(convenienceMethod!.BodyStatements!.ToDisplayString()
                    .Contains("using global::Microsoft.TypeSpec.Generator.ClientModel.Tests.TestRequestContent content = global::Sample.BinaryContentHelper.FromEnumerable(message, _modelReaderWriterOptions);"));
            }
            else if (inputType is InputDictionaryType)
            {
                Assert.IsTrue(convenienceMethod!.BodyStatements!.ToDisplayString()
                    .Contains("using global::Microsoft.TypeSpec.Generator.ClientModel.Tests.TestRequestContent content = global::Sample.BinaryContentHelper.FromDictionary(message, _modelReaderWriterOptions);"));
            }
            else
            {
                Assert.IsFalse(convenienceMethod!.BodyStatements!.ToDisplayString().Contains("BinaryContentHelper"));
            }
        }

        [Test]
        public void ListMethodIsRenamedToGet()
        {
            MockHelpers.LoadMockGenerator(requestContentApi: TestRequestContentApi.Instance);

            var inputOperation = InputFactory.Operation(
                "ListCats");

            var inputServiceMethod = InputFactory.BasicServiceMethod("ListCats", inputOperation);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);
            foreach (var method in methodCollection)
            {
                if (method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Async))
                {
                    Assert.AreEqual("GetCatsAsync", method.Signature.Name);
                }
                else
                {
                    Assert.AreEqual("GetCats", method.Signature.Name);
                }
            }
        }

        [TestCase(InputPrimitiveTypeKind.Int16)]
        [TestCase(InputPrimitiveTypeKind.UInt16)]
        [TestCase(InputPrimitiveTypeKind.UInt32)]
        [TestCase(InputPrimitiveTypeKind.UInt64)]
        public void NestedIntegerCollectionRequestsUseBinaryContentHelpers(InputPrimitiveTypeKind kind)
        {
            MockHelpers.LoadMockGenerator();
            using var writer = new CodeWriter();
            foreach (var isDictionary in new[] { false, true })
            {
                var elementType = new InputPrimitiveType(kind, kind.ToString(), $"TypeSpec.{kind.ToString().ToLowerInvariant()}");
                var arrayType = InputFactory.Array(elementType);
                var bodyType = isDictionary ? (InputType)InputFactory.Dictionary(arrayType) : InputFactory.Array(arrayType);
                var name = isDictionary ? "SendRecord" : "SendNested";
                var operation = InputFactory.Operation(name, parameters: [InputFactory.BodyParameter("body", bodyType, isRequired: true)]);
                var serviceMethod = InputFactory.BasicServiceMethod(name, operation,
                    parameters: [InputFactory.MethodParameter("body", bodyType, location: InputRequestLocation.Body, isRequired: true)]);
                var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
                var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
                var methods = new ScmMethodProviderCollection(serviceMethod, client);
                foreach (var method in methods.Where(m => m.Kind == ScmMethodKind.Convenience))
                {
                    writer.WriteMethod(method);
                }
            }

            Assert.AreEqual(Helpers.GetExpectedFromFile(kind.ToString()), writer.ToString(false));
        }

        [TestCase(InputPrimitiveTypeKind.Int16)]
        [TestCase(InputPrimitiveTypeKind.UInt16)]
        [TestCase(InputPrimitiveTypeKind.UInt32)]
        [TestCase(InputPrimitiveTypeKind.UInt64)]
        public void IntegerCollectionResponsesUseUtf8JsonReader(InputPrimitiveTypeKind kind)
        {
            MockHelpers.LoadMockGenerator();
            using var writer = new CodeWriter();
            foreach (var isDictionary in new[] { false, true })
            {
                foreach (var isNullable in new[] { false, true })
                {
                    InputType elementType = new InputPrimitiveType(kind, kind.ToString(), $"TypeSpec.{kind.ToString().ToLowerInvariant()}");
                    if (isNullable)
                    {
                        elementType = new InputNullableType(elementType);
                    }
                    var responseType = isDictionary ? (InputType)InputFactory.Dictionary(elementType) : InputFactory.Array(elementType);
                    var name = $"Get{(isNullable ? "Nullable" : "")}{(isDictionary ? "Dictionary" : "List")}";
                    var operation = InputFactory.Operation(name, responses: [InputFactory.OperationResponse([200], responseType)]);
                    var serviceMethod = InputFactory.BasicServiceMethod(name, operation);
                    var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
                    var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
                    var methods = new ScmMethodProviderCollection(serviceMethod, client);
                    foreach (var method in methods.Where(m => m.Kind == ScmMethodKind.Convenience))
                    {
                        writer.WriteMethod(method);
                    }
                }
            }

            Assert.AreEqual(Helpers.GetExpectedFromFile(kind.ToString()), writer.ToString(false));
        }

        [TestCase(typeof(int))]
        [TestCase(typeof(int), true)]
        [TestCase(typeof(int?))]
        [TestCase(typeof(int?), true)]
        [TestCase(typeof(long))]
        [TestCase(typeof(float))]
        [TestCase(typeof(double))]
        [TestCase(typeof(decimal))]
        [TestCase(typeof(bool))]
        [TestCase(typeof(bool?))]
        [TestCase(typeof(string))]
        [TestCase(typeof(Uri))]
        [TestCase(typeof(byte))]
        [TestCase(typeof(sbyte))]
        [TestCase(typeof(BinaryData))]
        [TestCase(typeof(DateTimeOffset))]
        [TestCase(typeof(TimeSpan))]
        [TestCase(typeof(TimeSpan?))]
        public void ScalarReturnTypeMethods(Type type, bool isAsync = false)
        {
            var underlyingType = Nullable.GetUnderlyingType(type);
            InputType? inputType = (underlyingType ?? type) switch
            {
                { } t when t == typeof(float) => InputPrimitiveType.Float32,
                { } t when t == typeof(double) => InputPrimitiveType.Float64,
                { } t when t == typeof(decimal) => new InputPrimitiveType(InputPrimitiveTypeKind.Decimal128, "decimal128", "TypeSpec.decimal128"),
                { } t when t == typeof(bool) => InputPrimitiveType.Boolean,
                { } t when t == typeof(string) => InputPrimitiveType.String,
                { } t when t == typeof(DateTimeOffset) => InputPrimitiveType.PlainDate,
                { } t when t == typeof(TimeSpan) => InputPrimitiveType.PlainTime,
                { } t when t == typeof(int) => InputPrimitiveType.Int32,
                { } t when t == typeof(long) => InputPrimitiveType.Int64,
                { } t when t == typeof(Uri) => InputPrimitiveType.Url,
                { } t when t == typeof(byte) => new InputPrimitiveType(InputPrimitiveTypeKind.UInt8, "uint8", "TypeSpec.uint8"),
                { } t when t == typeof(sbyte) => new InputPrimitiveType(InputPrimitiveTypeKind.Int8, "int8", "TypeSpec.int8"),
                { } t when t == typeof(BinaryData) => InputPrimitiveType.Base64,
                _ => null
            };

            if (underlyingType != null)
            {
                inputType = new InputNullableType(inputType!);
            }

            var inputOperation = InputFactory.Operation(
                "GetScalar",
                responses: [InputFactory.OperationResponse([200], inputType!)]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("GetScalar", inputOperation);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);
            var convenienceMethod = methodCollection.FirstOrDefault(m
                => m.Signature.Parameters.All(p => p.Name != "options")
                   && m.Signature.Name == $"{inputOperation.Name.ToIdentifierName()}{(isAsync ? "Async" : "")}");

            var baselineName = underlyingType != null ? $"{underlyingType.Name}Nullable" : type.Name;
            using var writer = new CodeWriter();
            writer.WriteMethod(convenienceMethod!);
            Assert.AreEqual(Helpers.GetExpectedFromFile($"{baselineName}{(isAsync ? "Async" : "")}"), writer.ToString(false));
        }

        [TestCase(true, true, false)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, false)]
        [TestCase(true, true, true)]
        [TestCase(true, false, true)]
        [TestCase(false, true, true)]
        [TestCase(false, false, true)]
        public void EnumReturnTypeMethods(bool isString, bool isExtensible, bool isNullable)
        {
            InputType inputType = isString
                ? InputFactory.StringEnum("TestEnum", [("Value", "value")], isExtensible: isExtensible)
                : InputFactory.Int32Enum("TestEnum", [("Value", 1)], isExtensible: isExtensible);
            if (isNullable)
            {
                inputType = new InputNullableType(inputType);
            }

            var operation = InputFactory.Operation("GetEnum", responses: [InputFactory.OperationResponse([200], inputType)]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetEnum", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetEnum");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(Helpers.GetExpectedFromFile($"{isString},{isExtensible},{isNullable}"), writer.ToString(false));
        }

        [Test]
        public void PlainTextReturnTypeMethods()
        {
            var operation = InputFactory.Operation("GetText", responses:
                [InputFactory.OperationResponse([200], InputPrimitiveType.String, contentTypes: ["text/plain"])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetText", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetText");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [TestCase(typeof(int))]
        [TestCase(typeof(int?))]
        [TestCase(typeof(bool))]
        [TestCase(typeof(bool?))]
        [TestCase(typeof(TimeSpan))]
        [TestCase(typeof(TimeSpan?))]
        [TestCase(typeof(DateTimeOffset))]
        [TestCase(typeof(Uri))]
        [TestCase(typeof(byte))]
        [TestCase(typeof(sbyte))]
        public void PlainTextScalarReturnTypeMethods(Type type)
        {
            var underlyingType = Nullable.GetUnderlyingType(type);
            InputType inputType = (underlyingType ?? type) switch
            {
                { } t when t == typeof(int) => InputPrimitiveType.Int32,
                { } t when t == typeof(bool) => InputPrimitiveType.Boolean,
                { } t when t == typeof(TimeSpan) => InputPrimitiveType.PlainTime,
                { } t when t == typeof(DateTimeOffset) => InputPrimitiveType.PlainDate,
                { } t when t == typeof(Uri) => InputPrimitiveType.Url,
                { } t when t == typeof(byte) => new InputPrimitiveType(InputPrimitiveTypeKind.UInt8, "uint8", "TypeSpec.uint8"),
                { } t when t == typeof(sbyte) => new InputPrimitiveType(InputPrimitiveTypeKind.Int8, "int8", "TypeSpec.int8"),
                _ => throw new NotSupportedException()
            };
            if (underlyingType != null)
            {
                inputType = new InputNullableType(inputType);
            }

            var operation = InputFactory.Operation("GetPlainTextScalar", responses:
                [InputFactory.OperationResponse([200], inputType, contentTypes: ["text/plain"])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetPlainTextScalar", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetPlainTextScalar");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            var baselineName = underlyingType != null ? $"{underlyingType.Name}Nullable" : type.Name;
            Assert.AreEqual(Helpers.GetExpectedFromFile(baselineName), writer.ToString(false));
        }

        [TestCase("Text/Plain")]
        [TestCase("text/plain; charset=utf-8")]
        public void PlainTextScalarReturnTypeMethodsHandlesTextPlainMediaTypeVariants(string contentType)
        {
            var operation = InputFactory.Operation("GetPlainTextScalar", responses:
                [InputFactory.OperationResponse([200], InputPrimitiveType.Int32, contentTypes: [contentType])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetPlainTextScalar", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetPlainTextScalar");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(Helpers.GetExpectedFromFile("Int32", nameof(PlainTextScalarReturnTypeMethods)), writer.ToString(false));
        }

        [Test]
        public void JsonScalarReturnTypeMethodsDoNotMatchTextPlainMediaTypeParameter()
        {
            var operation = InputFactory.Operation("GetScalar", responses:
                [InputFactory.OperationResponse([200], InputPrimitiveType.Int32, contentTypes: ["application/json; profile=\"text/plain\""])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetScalar", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetScalar");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(Helpers.GetExpectedFromFile("Int32", nameof(ScalarReturnTypeMethods)), writer.ToString(false));
        }

        [TestCase("Iso8601", null, false)]
        [TestCase("Constant", null, false)]
        [TestCase("Seconds", InputPrimitiveTypeKind.Int32, false)]
        [TestCase("Seconds", InputPrimitiveTypeKind.Int64, false)]
        [TestCase("Seconds", InputPrimitiveTypeKind.Float32, false)]
        [TestCase("Seconds", InputPrimitiveTypeKind.Float64, false)]
        [TestCase("Milliseconds", InputPrimitiveTypeKind.Int32, false)]
        [TestCase("Milliseconds", InputPrimitiveTypeKind.Int64, false)]
        [TestCase("Milliseconds", InputPrimitiveTypeKind.Float32, false)]
        [TestCase("Milliseconds", InputPrimitiveTypeKind.Float64, false)]
        [TestCase("Iso8601", null, true)]
        [TestCase("Constant", null, true)]
        [TestCase("Seconds", InputPrimitiveTypeKind.Int32, true)]
        [TestCase("Seconds", InputPrimitiveTypeKind.Int64, true)]
        [TestCase("Seconds", InputPrimitiveTypeKind.Float32, true)]
        [TestCase("Seconds", InputPrimitiveTypeKind.Float64, true)]
        [TestCase("Milliseconds", InputPrimitiveTypeKind.Int32, true)]
        [TestCase("Milliseconds", InputPrimitiveTypeKind.Int64, true)]
        [TestCase("Milliseconds", InputPrimitiveTypeKind.Float32, true)]
        [TestCase("Milliseconds", InputPrimitiveTypeKind.Float64, true)]
        public void PlainTextDurationReturnTypeMethods(string encoding, InputPrimitiveTypeKind? wireKind, bool isNullable)
        {
            DurationKnownEncoding durationEncoding = encoding switch
            {
                "Iso8601" => DurationKnownEncoding.Iso8601,
                "Constant" => DurationKnownEncoding.Constant,
                "Seconds" => DurationKnownEncoding.Seconds,
                "Milliseconds" => DurationKnownEncoding.Milliseconds,
                _ => throw new NotSupportedException()
            };
            var wireType = wireKind is { } kind
                ? new InputPrimitiveType(kind, kind.ToString().ToLowerInvariant(), $"TypeSpec.{kind.ToString().ToLowerInvariant()}")
                : InputPrimitiveType.Int32;
            InputType inputType = new InputDurationType(durationEncoding, "duration", "TypeSpec.duration", wireType, null);
            if (isNullable)
            {
                inputType = new InputNullableType(inputType);
            }

            var operation = InputFactory.Operation("GetPlainTextDuration", responses:
                [InputFactory.OperationResponse([200], inputType, contentTypes: ["text/plain"])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetPlainTextDuration", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            using var output = new MemoryStream();
            using var emitter = new Emitter(output);
            var mockGenerator = MockHelpers.LoadMockGenerator();
            mockGenerator.SetupGet(p => p.Emitter).Returns(emitter);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetPlainTextDuration");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            var baselineName = (wireKind is { } k ? $"{encoding}{k}" : encoding) + (isNullable ? "Nullable" : string.Empty);
            Assert.AreEqual(Helpers.GetExpectedFromFile(baselineName), writer.ToString(false));

            output.Position = 0;
            using var reader = new StreamReader(output, Encoding.UTF8);
            Assert.AreEqual(string.Empty, reader.ReadToEnd());
        }

        [Test]
        public void PlainTextDurationReturnTypeMethodsReportsUnsupportedEncoding()
        {
            InputType inputType = new InputDurationType(new DurationKnownEncoding("Custom"), "duration", "TypeSpec.duration", InputPrimitiveType.Int32, null);

            var operation = InputFactory.Operation("GetPlainTextDuration", responses:
                [InputFactory.OperationResponse([200], inputType, contentTypes: ["text/plain"])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetPlainTextDuration", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            using var output = new MemoryStream();
            using var emitter = new Emitter(output);
            var mockGenerator = MockHelpers.LoadMockGenerator();
            mockGenerator.SetupGet(p => p.Emitter).Returns(emitter);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methods = new ScmMethodProviderCollection(serviceMethod, client!);
            var method = methods.Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetPlainTextDuration");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(Helpers.GetExpectedFromFile("Custom"), writer.ToString(false));

            output.Position = 0;
            using var reader = new StreamReader(output, Encoding.UTF8);
            StringAssert.Contains(@"""code"":""unsupported-serialization""", reader.ReadToEnd());
        }

        [TestCase(true, true, false)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, false)]
        [TestCase(true, true, true)]
        [TestCase(true, false, true)]
        [TestCase(false, true, true)]
        [TestCase(false, false, true)]
        public void PlainTextEnumReturnTypeMethods(bool isString, bool isExtensible, bool isNullable)
        {
            InputType inputType = isString
                ? InputFactory.StringEnum("TestEnum", [("Value", "value")], isExtensible: isExtensible)
                : InputFactory.Int32Enum("TestEnum", [("Value", 1)], isExtensible: isExtensible);
            if (isNullable)
            {
                inputType = new InputNullableType(inputType);
            }

            var operation = InputFactory.Operation("GetPlainTextEnum", responses:
                [InputFactory.OperationResponse([200], inputType, contentTypes: ["text/plain"])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetPlainTextEnum", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetPlainTextEnum");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(Helpers.GetExpectedFromFile($"{isString},{isExtensible},{isNullable}"), writer.ToString(false));
        }

        [TestCase("BinaryData")]
        [TestCase("Model")]
        [TestCase("List")]
        [TestCase("Dictionary")]
        public void PlainTextSpecialCaseResponsesPreserveExistingConversion(string kind)
        {
            // Raw binary, generated model and collection responses are not parsed from raw text even when text/plain
            // is their only content type, they keep their existing conversion.
            InputType inputType = kind switch
            {
                "BinaryData" => InputPrimitiveType.Any,
                "Model" => InputFactory.Model("TestModel", properties:
                    [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]),
                "List" => InputFactory.Array(InputPrimitiveType.Int32),
                "Dictionary" => InputFactory.Dictionary(InputPrimitiveType.Int32),
                _ => throw new NotSupportedException()
            };

            var operation = InputFactory.Operation("GetSpecialCase", responses:
                [InputFactory.OperationResponse([200], inputType, contentTypes: ["text/plain"])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetSpecialCase", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetSpecialCase");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(Helpers.GetExpectedFromFile(kind), writer.ToString(false));
        }

        [Test]
        public void MixedContentTypeScalarResponseUsesJsonConversion()
        {
            // When a response declares text/plain alongside another content type (e.g. application/json), the
            // wire format cannot be assumed to be raw text, so the JSON conversion path must be used instead.
            var operation = InputFactory.Operation("GetScalar", responses:
                [InputFactory.OperationResponse([200], InputPrimitiveType.Int32, contentTypes: ["application/json", "text/plain"])]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetScalar", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var method = new ScmMethodProviderCollection(serviceMethod, client!)
                .Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "GetScalar");

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(Helpers.GetExpectedFromFile(), writer.ToString(false));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ResponseReplacementUsesMethodResponse(bool isAsync, bool useBytes)
        {
            var model = InputFactory.Model("Widget", properties:
            [
                InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
            ]);
            var response = InputFactory.OperationResponse([200], model, contentTypes: ["application/json"]);
            var operation = InputFactory.Operation("GetWidget", responses: [response]);
            var methodResponse = useBytes ? InputPrimitiveType.Base64 : null;
            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetWidget", operation, response: InputFactory.ServiceMethodResponse(methodResponse, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(inputModels: () => [model], clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = new ScmMethodProviderCollection(serviceMethod, client);
            var methodName = isAsync ? "GetWidgetAsync" : "GetWidget";
            var convenience = methods.Single(m => m.Kind == ScmMethodKind.Convenience && m.Signature.Name == methodName);
            var protocol = methods.Single(m => m.Kind == ScmMethodKind.Protocol && m.Signature.Name == methodName);
            CSharpType expectedType = useBytes ? typeof(ClientResult<BinaryData>) : typeof(ClientResult);
            if (isAsync)
            {
                expectedType = new CSharpType(typeof(Task<>), expectedType);
            }

            Assert.AreEqual(expectedType, convenience.Signature.ReturnType);
            Assert.AreEqual(new CSharpType(isAsync ? typeof(Task<ClientResult>) : typeof(ClientResult)), protocol.Signature.ReturnType);
            Assert.AreSame(model, response.BodyType);
            CollectionAssert.AreEqual(new[] { 200 }, response.StatusCodes);
            CollectionAssert.AreEqual(new[] { "application/json" }, response.ContentTypes);
            using var writer = new CodeWriter();
            writer.WriteMethod(convenience);
            Assert.AreEqual(Helpers.GetExpectedFromFile($"{isAsync},{useBytes}"), writer.ToString(false));
        }

        [Test]
        public void TestUnionResponseType()
        {
            var inputUnionFooType = InputFactory.Union([InputFactory.Model("Foo", properties:
            [
                InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
            ])], "foo");
            var inputType = InputFactory.Union([inputUnionFooType], "bar");
            var inputOperation = InputFactory.Operation(
                "GetUnion",
                responses: [InputFactory.OperationResponse([200], inputType!)]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("GetScalar", inputOperation);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);
            var convenienceMethod = methodCollection.FirstOrDefault(m
                => m.Signature.Parameters.All(p => p.Name != "options")
                   && m.Signature.Name == $"{inputOperation.Name.ToIdentifierName()}");

            var responseType = convenienceMethod!.Signature.ReturnType;
            Assert.IsNotNull(responseType);
            Assert.AreEqual(new CSharpType(typeof(ClientResult<BinaryData>)), responseType);
        }

        [Test]
        public void RequiredLiteralParametersAreFilteredFromParameters()
        {
            var inputUnionFooType = InputFactory.Union([InputFactory.Model("Foo", properties:
            [
                InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
            ])], "foo");
            var inputType = InputFactory.Union([inputUnionFooType], "bar");
            var inputOperation = InputFactory.Operation(
                "GetOperation",
                parameters:
                [
                    InputFactory.QueryParameter("queryParam", InputFactory.Literal.String("value"), isRequired: true),
                    InputFactory.HeaderParameter("headerParam", InputFactory.Literal.String("value"), isRequired: true),
                    InputFactory.BodyParameter("bodyParam", InputFactory.Literal.String("value"), isRequired: true)
                ],
                responses: [InputFactory.OperationResponse([200], inputType!)]);

            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "GetOperation",
                inputOperation,
                parameters:
                [
                    InputFactory.MethodParameter("queryParam", InputFactory.Literal.String("value"), isRequired: true, location: InputRequestLocation.Query),
                    InputFactory.MethodParameter("headerParam", InputFactory.Literal.String("value"), isRequired: true, location: InputRequestLocation.Header),
                    InputFactory.MethodParameter("bodyParam", InputFactory.Literal.String("value"), isRequired: true, location: InputRequestLocation.Body)
                ]);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => m.Signature.Parameters.All(p => p.Name != "options")
                   && m.Signature.Name == $"{inputOperation.Name.ToIdentifierName()}");

            Assert.IsNotNull(convenienceMethod);
            Assert.AreEqual(1, convenienceMethod!.Signature.Parameters.Count);

            var protocolMethod = methodCollection.FirstOrDefault(m
                => m.Signature.Parameters.Any(p => p.Name == "options")
                   && m.Signature.Name == $"{inputOperation.Name.ToIdentifierName()}");
            Assert.IsNotNull(protocolMethod);
            Assert.AreEqual(1, protocolMethod!.Signature.Parameters.Count);
        }

        [TestCase(typeof(int))]
        [TestCase(typeof(long))]
        [TestCase(typeof(float))]
        [TestCase(typeof(double))]
        [TestCase(typeof(bool))]
        [TestCase(typeof(string))]
        [TestCase(typeof(Uri))]
        [TestCase(typeof(BinaryData))]
        [TestCase(typeof(DateTimeOffset))]
        [TestCase(typeof(TimeSpan))]
        public void ScalarInputTypeMethods(Type type)
        {
            InputType? inputType = type switch
            {
                { } t when t == typeof(float) => InputPrimitiveType.Float32,
                { } t when t == typeof(double) => InputPrimitiveType.Float64,
                { } t when t == typeof(bool) => InputPrimitiveType.Boolean,
                { } t when t == typeof(string) => InputPrimitiveType.String,
                { } t when t == typeof(DateTimeOffset) => InputPrimitiveType.PlainDate,
                { } t when t == typeof(TimeSpan) => InputPrimitiveType.PlainTime,
                { } t when t == typeof(int) => InputPrimitiveType.Int32,
                { } t when t == typeof(long) => InputPrimitiveType.Int64,
                { } t when t == typeof(Uri) => InputPrimitiveType.Url,
                { } t when t == typeof(BinaryData) => InputPrimitiveType.Base64,
                _ => null
            };

            var inputOperation = InputFactory.Operation(
                "PutScalar",
                parameters: [InputFactory.BodyParameter("value", inputType!, isRequired: true)],
                responses: [InputFactory.OperationResponse([200])]);

            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "PutScalar",
                inputOperation,
                parameters: [InputFactory.MethodParameter("value", inputType!, isRequired: true)]);

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);
            var convenienceMethod = methodCollection.FirstOrDefault(m
                => m.Signature.Parameters.All(p => p.Name != "options")
                   && m.Signature.Name == $"{inputOperation.Name.ToIdentifierName()}");

            Assert.AreEqual(Helpers.GetExpectedFromFile(type.Name), convenienceMethod!.BodyStatements!.ToDisplayString());
        }

        public static IEnumerable<TestCaseData> DefaultCSharpMethodCollectionTestCases
        {
            get
            {
                yield return new TestCaseData(InputFactory.BasicServiceMethod(
                    "CreateMessage",
                    InputFactory.Operation(
                        "CreateMessage",
                        parameters:
                        [
                            InputFactory.BodyParameter(
                                "message",
                                InputPrimitiveType.Boolean,
                                isRequired: true)
                        ]),
                    parameters:
                    [
                        InputFactory.MethodParameter(
                            "message",
                            InputPrimitiveType.Boolean,
                            isRequired: true)
                    ]));

                // method with spread parameter
                yield return new TestCaseData(InputFactory.BasicServiceMethod(
                    "CreateMessage",
                    InputFactory.Operation(
                        "CreateMessage",
                        parameters:
                        [
                            InputFactory.BodyParameter(
                                "spread",
                                _spreadModel,
                                isRequired: true,
                                scope: InputParameterScope.Spread),
                            InputFactory.PathParameter(
                                "p1",
                                InputPrimitiveType.Boolean,
                                isRequired: true,
                                scope: InputParameterScope.Method)
                        ]),
                    parameters:
                    [
                        InputFactory.MethodParameter("p2", InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Spread),
                        InputFactory.MethodParameter(
                                "p1",
                                InputPrimitiveType.Boolean,
                                location: InputRequestLocation.Path,
                                isRequired: true,
                                scope: InputParameterScope.Method)
                    ]));
            }
        }

        [Test]
        public void TestMethodTypeIdentification()
        {
            MockHelpers.LoadMockGenerator();

            var inputOperation = InputFactory.Operation("TestOperation");
            var inputServiceMethod = InputFactory.BasicServiceMethod("Test", inputOperation);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);

            // Verify protocol methods
            var protocolMethods = methodCollection.Where(m => ((ScmMethodProvider)m).Kind == ScmMethodKind.Protocol).ToList();
            Assert.AreEqual(2, protocolMethods.Count); // sync + async

            // Verify convenience methods
            var convenienceMethods = methodCollection.Where(m => ((ScmMethodProvider)m).Kind == ScmMethodKind.Convenience).ToList();
            Assert.AreEqual(2, convenienceMethods.Count); // sync + async

            // Verify CreateRequest method
            var createRequestMethod = (ScmMethodProvider)client!.RestClient.GetCreateRequestMethod(inputOperation);
            Assert.AreEqual(ScmMethodKind.CreateRequest, createRequestMethod.Kind);
        }

        [Test]
        public async Task CollectionResultDefinitionAddedEvenWhenPagingMethodsCustomized()
        {
            var pagingMetadata = InputFactory.PagingMetadata(
                ["items"],
                null,
                null);
            var inputModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
            ]);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "page",
                    properties: [InputFactory.Property("cats", InputFactory.Array(inputModel))]));
            var operation = InputFactory.Operation("getCats", responses: [response]);
            var inputServiceMethod = InputFactory.PagingServiceMethod("Test", operation, pagingMetadata: pagingMetadata);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel],
                clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            // Verify CollectionResultDefinition is still added even though methods are customized
            var collectionResultDefinition = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders.SelectMany(t => t.NestedTypes).FirstOrDefault(
                t => t is CollectionResultDefinition);
            Assert.IsNotNull(collectionResultDefinition, "CollectionResultDefinition should be added even when paging methods are customized");
        }

        [TestCase(typeof(int))]
        [TestCase(typeof(long))]
        [TestCase(typeof(float))]
        [TestCase(typeof(double))]
        [TestCase(typeof(bool))]
        [TestCase(typeof(string))]
        [TestCase(typeof(DateTimeOffset))]
        public void ListOfPrimitivesUsesUtf8JsonReader(Type elementType)
        {
            InputType inputElementType = elementType switch
            {
                { } t when t == typeof(int) => InputPrimitiveType.Int32,
                { } t when t == typeof(long) => InputPrimitiveType.Int64,
                { } t when t == typeof(float) => InputPrimitiveType.Float32,
                { } t when t == typeof(double) => InputPrimitiveType.Float64,
                { } t when t == typeof(bool) => InputPrimitiveType.Boolean,
                { } t when t == typeof(string) => InputPrimitiveType.String,
                { } t when t == typeof(DateTimeOffset) => InputPrimitiveType.PlainDate,
                _ => throw new ArgumentException("Unsupported type")
            };

            var inputOperation = InputFactory.Operation(
                "GetList",
                responses: [InputFactory.OperationResponse([200], InputFactory.Array(inputElementType))]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("GetList", inputOperation);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => !m.Signature.Parameters.Any(p => p.Name == "options")
                   && m.Signature.Name == "GetList");
            Assert.IsNotNull(convenienceMethod);

            var generatedCode = convenienceMethod!.BodyStatements!.ToDisplayString();

            Assert.AreEqual(Helpers.GetExpectedFromFile(elementType.Name), generatedCode);
        }

        [TestCase(typeof(TimeSpan))]
        [TestCase(typeof(BinaryData))]
        public void ListOfValueTypeUsesJsonDoc(Type elementType)
        {
            InputType inputElementType = elementType switch
            {
                { } t when t == typeof(TimeSpan) => InputPrimitiveType.PlainTime,
                { } t when t == typeof(BinaryData) => InputPrimitiveType.Base64,
                _ => throw new ArgumentException("Unsupported type")
            };

            var inputOperation = InputFactory.Operation(
                "GetList",
                responses: [InputFactory.OperationResponse([200], InputFactory.Array(inputElementType))]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("GetList", inputOperation);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => !m.Signature.Parameters.Any(p => p.Name == "options")
                   && m.Signature.Name == "GetList");
            Assert.IsNotNull(convenienceMethod);

            var generatedCode = convenienceMethod!.BodyStatements!.ToDisplayString();

            Assert.AreEqual(Helpers.GetExpectedFromFile(elementType.Name), generatedCode);
        }

        [Test]
        public void TestDeserializeReadOnlyMemResponse()
        {
            var inputOperation = InputFactory.Operation(
                "GetList",
                responses: [InputFactory.OperationResponse([200], InputFactory.Array(InputPrimitiveType.Int32))]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("GetList", inputOperation);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator(
                clients: () => [inputClient],
                createCSharpTypeCore: input =>
                {
                    if (input is InputArrayType inputArrayType)
                    {
                        // Simulate a ReadOnlyMemory type
                        return new CSharpType(typeof(ReadOnlyMemory<int>));
                    }
                    return ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(input)!;
                },
                createCSharpTypeCoreFallback: input => input is InputArrayType);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => !m.Signature.Parameters.Any(p => p.Name == "options")
                   && m.Signature.Name == "GetList");
            Assert.IsNotNull(convenienceMethod);

            var generatedCode = convenienceMethod!.BodyStatements!.ToDisplayString();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), generatedCode);
        }

        [TestCase(typeof(int))]
        [TestCase(typeof(long))]
        [TestCase(typeof(float))]
        [TestCase(typeof(double))]
        [TestCase(typeof(bool))]
        [TestCase(typeof(string))]
        [TestCase(typeof(DateTimeOffset))]
        public void DictionaryOfPrimitivesUsesUtf8JsonReader(Type valueType)
        {
            InputType inputValueType = valueType switch
            {
                { } t when t == typeof(int) => InputPrimitiveType.Int32,
                { } t when t == typeof(long) => InputPrimitiveType.Int64,
                { } t when t == typeof(float) => InputPrimitiveType.Float32,
                { } t when t == typeof(double) => InputPrimitiveType.Float64,
                { } t when t == typeof(bool) => InputPrimitiveType.Boolean,
                { } t when t == typeof(string) => InputPrimitiveType.String,
                { } t when t == typeof(DateTimeOffset) => InputPrimitiveType.PlainDate,
                _ => throw new ArgumentException("Unsupported type")
            };

            var inputOperation = InputFactory.Operation(
                "GetDict",
                responses: [InputFactory.OperationResponse([200], InputFactory.Dictionary(inputValueType))]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("GetDict", inputOperation);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => !m.Signature.Parameters.Any(p => p.Name == "options")
                   && m.Signature.Name == "GetDict");
            Assert.IsNotNull(convenienceMethod);

            var actualCode = convenienceMethod!.BodyStatements!.ToDisplayString();

            Assert.AreEqual(Helpers.GetExpectedFromFile(valueType.Name), actualCode);
        }

        [TestCase(typeof(TimeSpan))]
        [TestCase(typeof(BinaryData))]
        public void DictionaryOfValueTypeUsesJsonDoc(Type valueType)
        {
            InputType inputValueType = valueType switch
            {
                { } t when t == typeof(DateTimeOffset) => InputPrimitiveType.PlainDate,
                { } t when t == typeof(TimeSpan) => InputPrimitiveType.PlainTime,
                { } t when t == typeof(BinaryData) => InputPrimitiveType.Base64,
                _ => throw new ArgumentException("Unsupported type")
            };

            var inputOperation = InputFactory.Operation(
                "GetDict",
                responses: [InputFactory.OperationResponse([200], InputFactory.Dictionary(inputValueType))]);

            var inputServiceMethod = InputFactory.BasicServiceMethod("GetDict", inputOperation);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            MockHelpers.LoadMockGenerator();
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var methodCollection = new ScmMethodProviderCollection(inputServiceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => !m.Signature.Parameters.Any(p => p.Name == "options")
                   && m.Signature.Name == "GetDict");
            Assert.IsNotNull(convenienceMethod);

            var actualCode = convenienceMethod!.BodyStatements!.ToDisplayString();

            Assert.AreEqual(Helpers.GetExpectedFromFile(valueType.Name), actualCode);
        }

        [Test]
        public async Task MethodParameterSegments_ExtractsPropertyValues()
        {
            // Test scenario: Verify MethodParameterSegments correctly maps convenience params to protocol params
            var wrapperModel = InputFactory.Model(
                "Wrapper",
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("p2", InputPrimitiveType.String, isRequired: true),
                ]);

            var p1Param = InputFactory.PathParameter("p1", InputPrimitiveType.String, isRequired: true);
            p1Param.Update(methodParameterSegments: [
                InputFactory.MethodParameter("wrapper", wrapperModel, isRequired: true),
                InputFactory.MethodParameter("p1", InputPrimitiveType.String, isRequired: true)
            ]);

            var p2Param = InputFactory.PathParameter("p2", InputPrimitiveType.String, isRequired: true);
            p2Param.Update(methodParameterSegments: [
                InputFactory.MethodParameter("wrapper", wrapperModel, isRequired: true),
                InputFactory.MethodParameter("p2", InputPrimitiveType.String, isRequired: true)
            ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "testOp",
                InputFactory.Operation(
                    "testOp",
                    parameters: [p1Param, p2Param]),
                parameters: [InputFactory.MethodParameter("wrapper", wrapperModel, isRequired: true)]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            // Verify that MethodParameterSegments are correctly set on the input parameters
            Assert.AreEqual(2, p1Param.MethodParameterSegments!.Count, "p1 should have 2 segments");
            Assert.AreEqual("wrapper", p1Param.MethodParameterSegments[0].Name);
            Assert.AreEqual("p1", p1Param.MethodParameterSegments[1].Name);

            Assert.AreEqual(2, p2Param.MethodParameterSegments!.Count, "p2 should have 2 segments");
            Assert.AreEqual("wrapper", p2Param.MethodParameterSegments[0].Name);
            Assert.AreEqual("p2", p2Param.MethodParameterSegments[1].Name);
        }

        [Test]
        public async Task MethodParameterSegments_RenamedGroupedQueryParam_MapsByClientName()
        {
            // Options-bag override where a grouped query property has a client name ("bandIndex")
            // that differs from its wire name ("band_index"), e.g. @query("band_index") bandIndex.
            // The convenience body must still resolve the property; otherwise the emitter throws
            // "Property with name 'bandIndex' not found in model 'GetPointOptions'".
            var optionsModel = InputFactory.Model(
                "GetPointOptions",
                properties:
                [
                    InputFactory.Property(
                        "bandIndex",
                        InputPrimitiveType.String,
                        isRequired: false,
                        isHttpMetadata: true,
                        wireName: "band_index"),
                ]);

            var collectionIdParam = InputFactory.PathParameter("collectionId", InputPrimitiveType.String, isRequired: true);
            var bandIndexParam = InputFactory.QueryParameter("bandIndex", InputPrimitiveType.String, isRequired: false, serializedName: "band_index");
            bandIndexParam.Update(methodParameterSegments:
            [
                InputFactory.MethodParameter("options", optionsModel, isRequired: true, location: InputRequestLocation.Query),
                // Segments carry the client name ("bandIndex"); the property's wire name is "band_index".
                InputFactory.MethodParameter("bandIndex", InputPrimitiveType.String, isRequired: false),
            ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetPoint",
                InputFactory.Operation(
                    "GetPoint",
                    parameters: [collectionIdParam, bandIndexParam],
                    responses: [InputFactory.OperationResponse([200])]),
                parameters:
                [
                    InputFactory.MethodParameter("collectionId", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path),
                    InputFactory.MethodParameter("options", optionsModel, isRequired: true, location: InputRequestLocation.Query),
                ]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Name == "GetPoint" &&
                m.Signature.Parameters.Any(p => p.Type.Name == "CancellationToken"));
            Assert.IsNotNull(convenienceMethod);

            // Before the fix, building the body threw because the grouped query property was
            // looked up only by wire name ("band_index") while the segment carried the client
            // name ("bandIndex").
            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), methodBody);

            // The protocol method takes the same options bag, so the client-name lookup now happens
            // when it expands the bag for the CreateRequest call.
            var protocolMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Name == "GetPoint" &&
                m.Signature.Parameters.All(p => p.Type.Name != "CancellationToken"));
            Assert.IsNotNull(protocolMethod);
            Assert.That(protocolMethod!.BodyStatements!.ToDisplayString(), Does.Contain("options.BandIndex"));
        }

        [Test]
        public async Task MethodParameterSegments_EnumGroupedQueryParam_SerializesToProtocol()
        {
            // Options-bag override where a grouped query property is an (extensible) enum, while the
            // protocol method flattens that parameter to string. The convenience body must serialize
            // the enum (options.Resampling?.ToString(), null-conditional because the property is optional)
            // before passing it to the protocol method; otherwise the generated code passes the enum
            // where a string is expected and won't compile.
            var resamplingEnum = InputFactory.StringEnum(
                "Resampling",
                [("Nearest", "nearest"), ("Bilinear", "bilinear")],
                isExtensible: true);

            var optionsModel = InputFactory.Model(
                "GetPointOptions",
                properties:
                [
                    InputFactory.Property(
                        "resampling",
                        resamplingEnum,
                        isRequired: false,
                        isHttpMetadata: true,
                        wireName: "resampling"),
                ]);

            var collectionIdParam = InputFactory.PathParameter("collectionId", InputPrimitiveType.String, isRequired: true);
            // Protocol flattens the enum query parameter to string.
            var resamplingParam = InputFactory.QueryParameter("resampling", InputPrimitiveType.String, isRequired: false, serializedName: "resampling");
            resamplingParam.Update(methodParameterSegments:
            [
                InputFactory.MethodParameter("options", optionsModel, isRequired: true, location: InputRequestLocation.Query),
                InputFactory.MethodParameter("resampling", resamplingEnum, isRequired: false),
            ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetPoint",
                InputFactory.Operation(
                    "GetPoint",
                    parameters: [collectionIdParam, resamplingParam],
                    responses: [InputFactory.OperationResponse([200])]),
                parameters:
                [
                    InputFactory.MethodParameter("collectionId", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path),
                    InputFactory.MethodParameter("options", optionsModel, isRequired: true, location: InputRequestLocation.Query),
                ]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Name == "GetPoint" &&
                m.Signature.Parameters.Any(p => p.Type.Name == "CancellationToken"));
            Assert.IsNotNull(convenienceMethod);

            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), methodBody);

            // The protocol method takes the same options bag, so the enum serialization now happens
            // when it expands the bag for the CreateRequest call, which still takes a string.
            var protocolMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Name == "GetPoint" &&
                m.Signature.Parameters.All(p => p.Type.Name != "CancellationToken"));
            Assert.IsNotNull(protocolMethod);
            Assert.That(protocolMethod!.BodyStatements!.ToDisplayString(), Does.Contain("options.Resampling?.ToString()"));
        }

        [Test]
        public async Task OptionsBagOverride_AppliesToProtocolMethod()
        {
            // https://github.com/microsoft/typespec/issues/11214
            // When @@override groups an operation's parameters into an options bag, the protocol
            // method should adopt the same grouped shape instead of listing every parameter.
            var optionsModel = InputFactory.Model(
                "GetWidgetOptions",
                properties:
                [
                    InputFactory.Property("id", InputPrimitiveType.String, isRequired: true, isHttpMetadata: true, wireName: "id"),
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                    InputFactory.Property("top", InputPrimitiveType.Int32, isRequired: false, isHttpMetadata: true, wireName: "top"),
                ]);

            var optionsMethodParameter = InputFactory.MethodParameter(
                "options",
                optionsModel,
                isRequired: true,
                location: InputRequestLocation.Query);

            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            idParam.Update(methodParameterSegments:
            [
                optionsMethodParameter,
                InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true),
            ]);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments:
            [
                optionsMethodParameter,
                InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false),
            ]);
            var topParam = InputFactory.QueryParameter("top", InputPrimitiveType.Int32, isRequired: false, serializedName: "top");
            topParam.Update(methodParameterSegments:
            [
                optionsMethodParameter,
                InputFactory.MethodParameter("top", InputPrimitiveType.Int32, isRequired: false),
            ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetWidget",
                InputFactory.Operation(
                    "GetWidget",
                    parameters: [idParam, filterParam, topParam],
                    responses: [InputFactory.OperationResponse([200])]),
                parameters: [optionsMethodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);

            var parameters = protocolMethod!.Signature.Parameters;
            var actual = string.Join(", ", parameters.Select(p => $"{p.Type.Name} {p.Name}"));

            // Expected shape: (GetWidgetOptions options, RequestOptions <requestOptions>)
            Assert.AreEqual(2, parameters.Count, $"protocol method should take the options bag, but was: ({actual})");
            Assert.AreEqual("GetWidgetOptions", parameters[0].Type.Name, $"actual: ({actual})");

            // The trailing request options parameter must not collide with the options bag name.
            Assert.AreNotEqual(parameters[0].Name, parameters[1].Name, $"actual: ({actual})");

            // The protocol method expands the bag when calling CreateRequest, which still takes the
            // individual wire parameters.
            var protocolBody = protocolMethod.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile("Protocol"), protocolBody);

            // The convenience method forwards the bag straight through rather than unpacking it.
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Convenience && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(convenienceMethod);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile("Convenience"),
                convenienceMethod!.BodyStatements!.ToDisplayString());

            // The bag now carries parameters that used to be required method parameters, so its public
            // constructor must still force callers to supply the required ones.
            var optionsProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(optionsModel);
            Assert.IsNotNull(optionsProvider);
            var publicCtor = optionsProvider!.Constructors.FirstOrDefault(
                c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.IsNotNull(publicCtor, "options bag should expose a public constructor");
            var ctorParams = publicCtor!.Signature.Parameters.Select(p => p.Name).ToList();
            Assert.That(ctorParams, Does.Contain("id"), $"required property must be a required ctor arg, but ctor was: ({string.Join(", ", ctorParams)})");
            Assert.That(ctorParams, Does.Not.Contain("filter"), $"optional property must not be a ctor arg, but ctor was: ({string.Join(", ", ctorParams)})");
            Assert.That(ctorParams, Does.Not.Contain("top"), $"optional property must not be a ctor arg, but ctor was: ({string.Join(", ", ctorParams)})");
        }

        [Test]
        public async Task OptionsBagOverride_PagingMethodExpandsBagForCollectionResult()
        {
            var optionsModel = InputFactory.Model(
                "GetWidgetsOptions",
                properties:
                [
                    InputFactory.Property("id", InputPrimitiveType.String, isRequired: true, isHttpMetadata: true, wireName: "id"),
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                ]);
            var itemModel = InputFactory.Model(
                "Widget",
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var optionsMethodParameter = InputFactory.MethodParameter(
                "options",
                optionsModel,
                isRequired: true,
                location: InputRequestLocation.Query);

            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            idParam.Update(methodParameterSegments:
            [
                optionsMethodParameter,
                InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true),
            ]);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments:
            [
                optionsMethodParameter,
                InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false),
            ]);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "Page",
                    properties: [InputFactory.Property("items", InputFactory.Array(itemModel))]));
            var serviceMethod = InputFactory.PagingServiceMethod(
                "GetWidgets",
                InputFactory.Operation("GetWidgets", parameters: [idParam, filterParam], responses: [response]),
                parameters: [optionsMethodParameter],
                pagingMetadata: InputFactory.PagingMetadata(["items"], null, null));

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                inputModels: () => [optionsModel, itemModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Convenience && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);
            Assert.IsNotNull(convenienceMethod);
            Assert.IsTrue(protocolMethod!.Signature.Parameters.Any(p => p.Type.Name == "GetWidgetsOptions"));

            Assert.AreEqual(
                Helpers.GetExpectedFromFile("Protocol"),
                protocolMethod.BodyStatements!.ToDisplayString());
            Assert.AreEqual(
                Helpers.GetExpectedFromFile("Convenience"),
                convenienceMethod!.BodyStatements!.ToDisplayString());
        }

        [Test]
        public async Task OptionsBagOverride_CustomProtocolParameterNamesPreserveGroupedMapping()
        {
            var optionsModel = InputFactory.Model(
                "GetWidgetOptions",
                properties:
                [
                    InputFactory.Property("id", InputPrimitiveType.String, isRequired: true, isHttpMetadata: true, wireName: "id"),
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                ]);
            var optionsMethodParameter = InputFactory.MethodParameter(
                "options",
                optionsModel,
                isRequired: true,
                location: InputRequestLocation.Query);

            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            idParam.Update(methodParameterSegments:
            [
                optionsMethodParameter,
                InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true),
            ]);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments:
            [
                optionsMethodParameter,
                InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false),
            ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetWidget",
                InputFactory.Operation(
                    "GetWidget",
                    parameters: [idParam, filterParam],
                    responses: [InputFactory.OperationResponse([200])]),
                parameters: [optionsMethodParameter]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                inputModels: () => [optionsModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol
                    && m.IsPartialMethod
                    && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);
            Assert.AreEqual("renamedOptions", protocolMethod!.Signature.Parameters[0].Name);
            Assert.AreEqual("renamedRequestOptions", protocolMethod.Signature.Parameters[1].Name);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile(),
                protocolMethod.BodyStatements!.ToDisplayString());
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task OptionsBagOverride_RequiredParamOptionalInBag_ProtocolStaysFlattened(bool bagIsRequired)
        {
            // https://github.com/microsoft/typespec/issues/11214
            // TCGC does not validate that a required wire parameter maps to a required bag property, so
            // the bag's constructor would not force callers to supply it. Grouping the protocol method
            // would drop the compile-time guarantee the flattened signature provides, so it stays flat.
            // An optional bag carrying the required wire parameter is generated as required, so both cases
            // produce the same methods.
            var optionsModel = InputFactory.Model(
                "GetWidgetOptions",
                properties:
                [
                    InputFactory.Property("id", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "id"),
                ]);

            var optionsMethodParameter = InputFactory.MethodParameter("options", optionsModel, isRequired: bagIsRequired, location: InputRequestLocation.Query);

            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            idParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: false)]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetWidget",
                InputFactory.Operation("GetWidget", parameters: [idParam], responses: [InputFactory.OperationResponse([200])]),
                parameters: [optionsMethodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);

            // The bag's constructor cannot force `id`, so the protocol method must keep requiring it directly.
            var publicCtor = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(optionsModel)!.Constructors
                .FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(publicCtor!.Signature.Parameters.Select(p => p.Name), Does.Not.Contain("id"));

            // The protocol method stays flattened, and the convenience method requires the bag and expands it with
            // direct access.
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Convenience && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(convenienceMethod);
            Assert.AreEqual(Helpers.GetExpectedFromFile("Protocol"), WriteMethod(protocolMethod!));
            Assert.AreEqual(Helpers.GetExpectedFromFile("Convenience"), WriteMethod(convenienceMethod!));
        }

        [Test]
        public async Task OptionsBagOverride_BodyOutsideBag_ProtocolKeepsRequestContent()
        {
            // https://github.com/microsoft/typespec/issues/11214
            // The bag only groups non-body parameters, so the protocol method can adopt it while still
            // taking the raw request content.
            var bodyModel = InputFactory.Model("Widget", properties: [InputFactory.Property("data", InputPrimitiveType.String, isRequired: true)]);
            var optionsModel = InputFactory.Model(
                "CreateWidgetOptions",
                properties:
                [
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                    InputFactory.Property("top", InputPrimitiveType.Int32, isRequired: false, isHttpMetadata: true, wireName: "top"),
                ]);

            var optionsMethodParameter = InputFactory.MethodParameter("options", optionsModel, isRequired: true, location: InputRequestLocation.Query);

            var bodyParam = InputFactory.BodyParameter("body", bodyModel, isRequired: true);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false)]);
            var topParam = InputFactory.QueryParameter("top", InputPrimitiveType.Int32, isRequired: false, serializedName: "top");
            topParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("top", InputPrimitiveType.Int32, isRequired: false)]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "CreateWidget",
                InputFactory.Operation("CreateWidget", parameters: [bodyParam, filterParam, topParam], responses: [InputFactory.OperationResponse([200])]),
                parameters:
                [
                    InputFactory.MethodParameter("body", bodyModel, isRequired: true, location: InputRequestLocation.Body),
                    optionsMethodParameter,
                ]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [bodyModel, optionsModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);

            var parameters = protocolMethod!.Signature.Parameters;
            var actual = string.Join(", ", parameters.Select(p => $"{p.Type.Name} {p.Name}"));

            Assert.AreEqual(3, parameters.Count, $"actual: ({actual})");
            Assert.IsTrue(parameters.Any(p => p.IsContentParameter), $"raw body must be preserved, but was: ({actual})");
            Assert.IsTrue(parameters.Any(p => p.Type.Name == "CreateWidgetOptions"), $"actual: ({actual})");
            Assert.AreEqual(
                Helpers.GetExpectedFromFile(),
                protocolMethod.BodyStatements!.ToDisplayString());
        }

        [Test]
        public async Task OptionsBagOverride_BodyInsideBag_ProtocolStaysFlattened()
        {
            // https://github.com/microsoft/typespec/issues/11214
            // When the request body itself was folded into the bag, grouping the protocol method would
            // remove its only way to send a raw payload, so it stays flattened.
            var requestModel = InputFactory.Model(
                "RequestModel",
                properties:
                [
                    InputFactory.Property("data", InputPrimitiveType.String, isRequired: true, isHttpMetadata: false),
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                ]);

            var requestMethodParameter = InputFactory.MethodParameter("request", requestModel, isRequired: true, location: InputRequestLocation.Body);

            var bodyParam = InputFactory.BodyParameter("body", requestModel, isRequired: true);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments: [requestMethodParameter, InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false)]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "CreateWidget",
                InputFactory.Operation("CreateWidget", parameters: [bodyParam, filterParam], responses: [InputFactory.OperationResponse([200])]),
                parameters: [requestMethodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [requestModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);

            var parameters = protocolMethod!.Signature.Parameters;
            var actual = string.Join(", ", parameters.Select(p => $"{p.Type.Name} {p.Name}"));

            Assert.IsTrue(parameters.Any(p => p.IsContentParameter), $"raw body must be preserved, but was: ({actual})");
            Assert.IsFalse(parameters.Any(p => p.Type.Name == "RequestModel"), $"protocol must stay flattened, but was: ({actual})");
            Assert.AreEqual(
                Helpers.GetExpectedFromFile(),
                protocolMethod.BodyStatements!.ToDisplayString());
        }

        [Test]
        public async Task OptionsBagOverride_OptionalBag_ProtocolExpandsBagNullSafe()
        {
            // An optional bag defaults to null, so expanding it for CreateRequest must not dereference it directly.
            var resamplingEnum = InputFactory.StringEnum(
                "Resampling",
                [("Nearest", "nearest"), ("Bilinear", "bilinear")],
                isExtensible: true);
            var optionsModel = InputFactory.Model(
                "GetWidgetOptions",
                properties:
                [
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                    InputFactory.Property("top", InputPrimitiveType.Int32, isRequired: false, isHttpMetadata: true, wireName: "top"),
                    // Required in the bag but optional on the wire, so the enum leaf itself is not nullable.
                    InputFactory.Property("resampling", resamplingEnum, isRequired: true, isHttpMetadata: true, wireName: "resampling"),
                ]);

            var optionsMethodParameter = InputFactory.MethodParameter("options", optionsModel, isRequired: false, location: InputRequestLocation.Query);

            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false)]);
            var topParam = InputFactory.QueryParameter("top", InputPrimitiveType.Int32, isRequired: false, serializedName: "top");
            topParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("top", InputPrimitiveType.Int32, isRequired: false)]);
            var resamplingParam = InputFactory.QueryParameter("resampling", InputPrimitiveType.String, isRequired: false, serializedName: "resampling");
            resamplingParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("resampling", resamplingEnum, isRequired: true)]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetWidget",
                InputFactory.Operation("GetWidget", parameters: [idParam, filterParam, topParam, resamplingParam], responses: [InputFactory.OperationResponse([200])]),
                parameters:
                [
                    InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path),
                    optionsMethodParameter,
                ]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Convenience && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);
            Assert.IsNotNull(convenienceMethod);

            Assert.AreEqual(Helpers.GetExpectedFromFile("Protocol"), WriteMethod(protocolMethod!));
            // The convenience method forwards the (possibly null) bag as-is, without asserting it.
            Assert.AreEqual(Helpers.GetExpectedFromFile("Convenience"), WriteMethod(convenienceMethod!));
            Assert.AreEqual(
                Helpers.GetExpectedFromFile("CreateRequest"),
                WriteMethod(client!.RestClient.GetCreateRequestMethod(serviceMethod.Operation)));
        }

        [Test]
        public async Task OptionsBagOverride_OptionalBag_PagingExpandsBagNullSafe()
        {
            // Both paging methods expand the bag for the collection result, so a null bag must not be dereferenced.
            var optionsModel = InputFactory.Model(
                "GetWidgetsOptions",
                properties:
                [
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                ]);
            var itemModel = InputFactory.Model(
                "Widget",
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var optionsMethodParameter = InputFactory.MethodParameter("options", optionsModel, isRequired: false, location: InputRequestLocation.Query);

            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false)]);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model("Page", properties: [InputFactory.Property("items", InputFactory.Array(itemModel))]));
            var serviceMethod = InputFactory.PagingServiceMethod(
                "GetWidgets",
                InputFactory.Operation("GetWidgets", parameters: [filterParam], responses: [response]),
                parameters: [optionsMethodParameter],
                pagingMetadata: InputFactory.PagingMetadata(["items"], null, null));

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel, itemModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Convenience && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);
            Assert.IsNotNull(convenienceMethod);

            Assert.AreEqual(Helpers.GetExpectedFromFile("Protocol"), WriteMethod(protocolMethod!));
            Assert.AreEqual(Helpers.GetExpectedFromFile("Convenience"), WriteMethod(convenienceMethod!));
            Assert.AreEqual(
                Helpers.GetExpectedFromFile("CreateRequest"),
                WriteMethod(client!.RestClient.GetCreateRequestMethod(serviceMethod.Operation)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OptionsBagOverride_OptionalBagWithRequiredParam_TreatedAsRequired(bool modelAsStruct)
        {
            // The spec marks the bag optional, but required wire parameters can only be supplied through it, so it is
            // generated as required on both the convenience and protocol methods, and a warning is reported.
            var optionsModel = InputFactory.Model(
                "GetWidgetOptions",
                modelAsStruct: modelAsStruct,
                properties:
                [
                    InputFactory.Property("id", InputPrimitiveType.String, isRequired: true, isHttpMetadata: true, wireName: "id"),
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true, isHttpMetadata: true, wireName: "count"),
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                ]);

            var optionsMethodParameter = InputFactory.MethodParameter("options", optionsModel, isRequired: false, location: InputRequestLocation.Query);

            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            idParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true)]);
            var countParam = InputFactory.QueryParameter("count", InputPrimitiveType.Int32, isRequired: true, serializedName: "count");
            countParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("count", InputPrimitiveType.Int32, isRequired: true)]);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false)]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetWidget",
                InputFactory.Operation("GetWidget", parameters: [idParam, countParam, filterParam], responses: [InputFactory.OperationResponse([200])]),
                parameters: [optionsMethodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            using var diagnostics = new MemoryStream();
            using var emitter = new Emitter(diagnostics);
            var generator = await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);
            generator.SetupGet(g => g.Emitter).Returns(emitter);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Convenience && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);
            Assert.IsNotNull(convenienceMethod);

            var baselineSuffix = modelAsStruct ? ",Struct" : string.Empty;
            Assert.AreEqual(Helpers.GetExpectedFromFile($"Protocol{baselineSuffix}"), WriteMethod(protocolMethod!));
            Assert.AreEqual(Helpers.GetExpectedFromFile($"Convenience{baselineSuffix}"), WriteMethod(convenienceMethod!));
            Assert.AreEqual(
                Helpers.GetExpectedFromFile("CreateRequest"),
                WriteMethod(client!.RestClient.GetCreateRequestMethod(serviceMethod.Operation)));

            // Client methods can be rebuilt (for example during back-compat processing); the warning is reported once.
            _ = new ScmMethodProviderCollection(serviceMethod, client!).Count;
            var diagnostic = GetDiagnostics(diagnostics).Single();
            Assert.AreEqual("optional-parameter-with-required-parameters", diagnostic.GetProperty("code").GetString());
            Assert.AreEqual("warning", diagnostic.GetProperty("severity").GetString());
            Assert.AreEqual(
                "Parameter 'options' of operation 'GetWidget' is optional but contains required parameters, so it is generated as a required parameter. Mark 'options' as required to remove this warning.",
                diagnostic.GetProperty("message").GetString());
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OptionsBagOverride_LocationlessRequiredBag_PrecedesOptionalParameters(bool bagIsRequired)
        {
            // The emitter gives an options bag no request location, so it sorts with the optional parameters. When the
            // bag is required (as declared, or because it carries a required wire parameter) and follows an optional
            // parameter, it must move ahead of it; otherwise the convenience method fails to compile (CS1737).
            var optionsModel = InputFactory.Model(
                "GetWidgetOptions",
                properties:
                [
                    InputFactory.Property("id", InputPrimitiveType.String, isRequired: true, isHttpMetadata: true, wireName: "id"),
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true, isHttpMetadata: true, wireName: "count"),
                ]);

            var filterMethodParameter = InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false, location: InputRequestLocation.Query);
            var optionsMethodParameter = InputFactory.MethodParameter("options", optionsModel, isRequired: bagIsRequired, location: InputRequestLocation.None);

            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            idParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true)]);
            var countParam = InputFactory.QueryParameter("count", InputPrimitiveType.Int32, isRequired: true, serializedName: "count");
            countParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("count", InputPrimitiveType.Int32, isRequired: true)]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetWidget",
                InputFactory.Operation("GetWidget", parameters: [filterParam, idParam, countParam], responses: [InputFactory.OperationResponse([200])]),
                parameters: [filterMethodParameter, optionsMethodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Convenience && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);
            Assert.IsNotNull(convenienceMethod);

            // Whether the bag is required as declared or promoted, the generated methods are the same.
            Assert.AreEqual(Helpers.GetExpectedFromFile("Protocol"), WriteMethod(protocolMethod!));
            Assert.AreEqual(Helpers.GetExpectedFromFile("Convenience"), WriteMethod(convenienceMethod!));
        }

        [TestCase("Constant")]
        [TestCase("Repeatability")]
        public async Task OptionsBagOverride_OptionalBagWithRequestSuppliedHeader_StaysOptional(string headerKind)
        {
            // A required header that CreateRequest writes itself (a constant, or a special header such as
            // Repeatability-Request-ID) is not supplied by the caller, so it neither forces the protocol method to
            // stay flattened nor requires the optional bag to be passed.
            var (headerName, headerType, headerScope) = headerKind == "Constant"
                ? ("x-kind", (InputType)InputFactory.Literal.String("fixed"), InputParameterScope.Constant)
                : ("Repeatability-Request-ID", InputPrimitiveType.String, InputParameterScope.Method);
            var optionsModel = InputFactory.Model(
                "GetWidgetOptions",
                properties:
                [
                    InputFactory.Property("header", headerType, isRequired: true, isHttpMetadata: true, wireName: headerName),
                    InputFactory.Property("filter", InputPrimitiveType.String, isRequired: false, isHttpMetadata: true, wireName: "filter"),
                ]);

            var optionsMethodParameter = InputFactory.MethodParameter("options", optionsModel, isRequired: false, location: InputRequestLocation.Query);

            var headerParam = InputFactory.HeaderParameter("header", headerType, isRequired: true, serializedName: headerName, scope: headerScope);
            headerParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("header", headerType, isRequired: true)]);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false, serializedName: "filter");
            filterParam.Update(methodParameterSegments: [optionsMethodParameter, InputFactory.MethodParameter("filter", InputPrimitiveType.String, isRequired: false)]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetWidget",
                InputFactory.Operation("GetWidget", parameters: [headerParam, filterParam], responses: [InputFactory.OperationResponse([200])]),
                parameters: [optionsMethodParameter]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            using var diagnostics = new MemoryStream();
            using var emitter = new Emitter(diagnostics);
            var generator = await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [optionsModel]);
            generator.SetupGet(g => g.Emitter).Returns(emitter);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            var protocolMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Protocol && !m.Signature.Name.EndsWith("Async"));
            var convenienceMethod = methodCollection.FirstOrDefault(
                m => m.Kind == ScmMethodKind.Convenience && !m.Signature.Name.EndsWith("Async"));
            Assert.IsNotNull(protocolMethod);
            Assert.IsNotNull(convenienceMethod);

            Assert.AreEqual(Helpers.GetExpectedFromFile("Protocol"), WriteMethod(protocolMethod!));
            Assert.AreEqual(Helpers.GetExpectedFromFile("Convenience"), WriteMethod(convenienceMethod!));
            Assert.AreEqual(
                Helpers.GetExpectedFromFile($"CreateRequest,{headerKind}"),
                WriteMethod(client!.RestClient.GetCreateRequestMethod(serviceMethod.Operation)));

            // The caller never supplies the header, so the bag is not treated as required and no warning is reported.
            Assert.IsEmpty(GetDiagnostics(diagnostics));
        }

        private static List<JsonElement> GetDiagnostics(MemoryStream notifications)
        {
            return Encoding.UTF8.GetString(notifications.ToArray())
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => JsonDocument.Parse(line).RootElement)
                .Where(notification => notification.GetProperty("method").GetString() == "diagnostic")
                .Select(notification => notification.GetProperty("params"))
                .ToList();
        }

        private static string WriteMethod(MethodProvider method)
        {
            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            return writer.ToString(false);
        }

        [Test]
        public async Task MethodParameterSegments_BodyParameterSerialization()
        {
            // Test scenario: Body parameter with MethodParameterSegments should be serialized
            var wrapperModel = InputFactory.Model(
                "Wrapper",
                properties:
                [
                    InputFactory.Property("action", InputPrimitiveType.String, isRequired: true),
                ]);

            var bodyParam = InputFactory.BodyParameter("action", InputPrimitiveType.String, isRequired: true);
            bodyParam.Update(methodParameterSegments: [
                InputFactory.MethodParameter("wrapper", wrapperModel, isRequired: true),
                InputFactory.MethodParameter("action", InputPrimitiveType.String, isRequired: true)
            ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "testOp",
                InputFactory.Operation(
                    "testOp",
                    parameters: [bodyParam]),
                parameters: [InputFactory.MethodParameter("wrapper", wrapperModel, isRequired: true)]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            // Verify MethodParameterSegments are set correctly
            Assert.IsNotNull(bodyParam.MethodParameterSegments);
            Assert.AreEqual(2, bodyParam.MethodParameterSegments!.Count);
            Assert.AreEqual("wrapper", bodyParam.MethodParameterSegments[0].Name);
            Assert.AreEqual("action", bodyParam.MethodParameterSegments[1].Name);
        }

        [Test]
        public async Task MethodParameterSegments_MultipleSegments()
        {
            // Test scenario: Nested property access with 3+ segments
            var innerModel = InputFactory.Model(
                "Inner",
                properties:
                [
                    InputFactory.Property("data", InputPrimitiveType.String, isRequired: true),
                ]);

            var wrapperModel = InputFactory.Model(
                "Wrapper",
                properties:
                [
                    InputFactory.Property("inner", innerModel, isRequired: true),
                ]);

            var bodyParam = InputFactory.BodyParameter("data", InputPrimitiveType.String, isRequired: true);
            bodyParam.Update(methodParameterSegments: [
                InputFactory.MethodParameter("wrapper", wrapperModel, isRequired: true),
                InputFactory.MethodParameter("inner", innerModel, isRequired: true),
                InputFactory.MethodParameter("data", InputPrimitiveType.String, isRequired: true)
            ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "testOp",
                InputFactory.Operation(
                    "testOp",
                    parameters: [bodyParam]),
                parameters: [InputFactory.MethodParameter("wrapper", wrapperModel, isRequired: true)]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            // Verify 3-level nesting in MethodParameterSegments
            Assert.IsNotNull(bodyParam.MethodParameterSegments);
            Assert.AreEqual(3, bodyParam.MethodParameterSegments!.Count, "Should have 3 segments for nested property");
            Assert.AreEqual("wrapper", bodyParam.MethodParameterSegments[0].Name);
            Assert.AreEqual("inner", bodyParam.MethodParameterSegments[1].Name);
            Assert.AreEqual("data", bodyParam.MethodParameterSegments[2].Name);
        }

        [Test]
        public async Task MethodParameterSegments_MixedParameterLocations()
        {
            // Test scenario: Mix of path, query, header, and body parameters
            var paramsModel = InputFactory.Model(
                "Params",
                properties:
                [
                    InputFactory.Property("pathParam", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("queryParam", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("headerParam", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("bodyParam", InputPrimitiveType.String, isRequired: true),
                ]);

            var pathParam = InputFactory.PathParameter("pathParam", InputPrimitiveType.String, isRequired: true);
            pathParam.Update(methodParameterSegments: [
                InputFactory.MethodParameter("params", paramsModel, isRequired: true),
                InputFactory.MethodParameter("pathParam", InputPrimitiveType.String, isRequired: true)
            ]);

            var queryParam = InputFactory.QueryParameter("queryParam", InputPrimitiveType.String, isRequired: true);
            queryParam.Update(methodParameterSegments: [
                InputFactory.MethodParameter("params", paramsModel, isRequired: true),
                InputFactory.MethodParameter("queryParam", InputPrimitiveType.String, isRequired: true)
            ]);

            var headerParam = InputFactory.HeaderParameter("headerParam", InputPrimitiveType.String, isRequired: true);
            headerParam.Update(methodParameterSegments: [
                InputFactory.MethodParameter("params", paramsModel, isRequired: true),
                InputFactory.MethodParameter("headerParam", InputPrimitiveType.String, isRequired: true)
            ]);

            var bodyParam = InputFactory.BodyParameter("bodyParam", InputPrimitiveType.String, isRequired: true);
            bodyParam.Update(methodParameterSegments: [
                InputFactory.MethodParameter("params", paramsModel, isRequired: true),
                InputFactory.MethodParameter("bodyParam", InputPrimitiveType.String, isRequired: true)
            ]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "testOp",
                InputFactory.Operation(
                    "testOp",
                    parameters: [pathParam, queryParam, headerParam, bodyParam]),
                parameters: [InputFactory.MethodParameter("params", paramsModel, isRequired: true)]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            // Verify all parameter types have MethodParameterSegments
            Assert.IsNotNull(pathParam.MethodParameterSegments);
            Assert.AreEqual(2, pathParam.MethodParameterSegments!.Count);

            Assert.IsNotNull(queryParam.MethodParameterSegments);
            Assert.AreEqual(2, queryParam.MethodParameterSegments!.Count);

            Assert.IsNotNull(headerParam.MethodParameterSegments);
            Assert.AreEqual(2, headerParam.MethodParameterSegments!.Count);

            Assert.IsNotNull(bodyParam.MethodParameterSegments);
            Assert.AreEqual(2, bodyParam.MethodParameterSegments!.Count);
        }

        [Test]
        public async Task MethodParameterSegments_UpdateMethod_SetsSegments()
        {
            // Test the InputParameter.Update method correctly sets MethodParameterSegments
            var model = InputFactory.Model("TestModel");
            var param = InputFactory.PathParameter("test", InputPrimitiveType.String, isRequired: true);

            // Initially should be null or empty
            Assert.IsTrue(param.MethodParameterSegments == null || param.MethodParameterSegments.Count == 0);

            // Update with segments
            var segments = new List<InputMethodParameter>
            {
                InputFactory.MethodParameter("param1", model, isRequired: true),
                InputFactory.MethodParameter("param2", InputPrimitiveType.String, isRequired: true)
            };
            param.Update(methodParameterSegments: segments);

            // Verify segments are set
            Assert.IsNotNull(param.MethodParameterSegments);
            Assert.AreEqual(2, param.MethodParameterSegments!.Count);
            Assert.AreEqual("param1", param.MethodParameterSegments[0].Name);
            Assert.AreEqual("param2", param.MethodParameterSegments[1].Name);
        }

        [Test]
        public async Task MissingOperationParamsResultInNamedArgsForSubsequent()
        {
            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            var takeParam = InputFactory.QueryParameter("take", InputPrimitiveType.Int32, isRequired: true);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false);
            var orderParam = InputFactory.HeaderParameter("order", InputPrimitiveType.String, isRequired: false);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "TestOp",
                InputFactory.Operation(
                    "TestOp",
                    parameters: [idParam, filterParam, orderParam, takeParam],
                    responses: [InputFactory.OperationResponse([200])]),
                parameters:
                [
                    InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path),
                    InputFactory.MethodParameter("take", InputPrimitiveType.Int32, isRequired: true, location: InputRequestLocation.Query),
                    InputFactory.MethodParameter("order", InputPrimitiveType.Int32, isRequired: true, location: InputRequestLocation.Header),
                ]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => m.Signature.Parameters.All(p => p.Name != "options")
                   && m.Signature.Name == "TestOp");
            Assert.IsNotNull(convenienceMethod);

            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), methodBody);
        }

        [Test]
        public async Task MissingRequiredOperationParamsResultInPassingNull()
        {
            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            // This will be made required in the protocol method due to method overload ambiguity
            var takeParam = InputFactory.QueryParameter("take", InputPrimitiveType.Int32, isRequired: false);
            var filterParam = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false);
            var orderParam = InputFactory.HeaderParameter("order", InputPrimitiveType.String, isRequired: false);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "TestOp",
                InputFactory.Operation(
                    "TestOp",
                    parameters: [idParam, filterParam, orderParam, takeParam],
                    responses: [InputFactory.OperationResponse([200])]),
                parameters:
                [
                    InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path),
                    InputFactory.MethodParameter("take", InputPrimitiveType.Int32, isRequired: false, location: InputRequestLocation.Query),
                    InputFactory.MethodParameter("order", InputPrimitiveType.Int32, isRequired: false, location: InputRequestLocation.Header),
                ]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => m.Signature.Parameters.All(p => p.Name != "options")
                   && m.Signature.Name == "TestOp");
            Assert.IsNotNull(convenienceMethod);

            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), methodBody);
        }

        [Test]
        public async Task CombinedMissingOperationParamsAndNonBodyModelParams()
        {
            // Create a body model with HTTP metadata properties (header/query params)
            var requestModel = InputFactory.Model(
                "RequestModel",
                properties:
                [
                    InputFactory.Property("data", InputPrimitiveType.String, isRequired: true, isHttpMetadata: false),
                    InputFactory.Property("x-custom-header", InputPrimitiveType.String, isRequired: true, isHttpMetadata: true, wireName: "x-custom-header"),
                    InputFactory.Property("queryParam", InputPrimitiveType.Int32, isRequired: false, isHttpMetadata: true, wireName: "queryParam"),
                ]);

            // Protocol operation parameters
            var idParam = InputFactory.PathParameter("id", InputPrimitiveType.String, isRequired: true);
            var headerParam = InputFactory.HeaderParameter("x-custom-header", InputPrimitiveType.String, isRequired: true);
            headerParam.Update(methodParameterSegments:
            [
                InputFactory.MethodParameter("request", requestModel, isRequired: true, location: InputRequestLocation.Body),
                InputFactory.MethodParameter("x-custom-header", InputPrimitiveType.String, isRequired: true)
            ]);
            var optionalQueryParam = InputFactory.QueryParameter("queryParam", InputPrimitiveType.Int32, isRequired: false);
            optionalQueryParam.Update(methodParameterSegments:
            [
                InputFactory.MethodParameter("request", requestModel, isRequired: true, location: InputRequestLocation.Body),
                InputFactory.MethodParameter("queryParam", InputPrimitiveType.Int32, isRequired: false)
            ]);
            var optionalFilter = InputFactory.QueryParameter("filter", InputPrimitiveType.String, isRequired: false);
            var bodyParam = InputFactory.BodyParameter("body", requestModel, isRequired: true);
            var optionalTake = InputFactory.QueryParameter("take", InputPrimitiveType.Int32, isRequired: false);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "TestOp",
                InputFactory.Operation(
                    "TestOp",
                    parameters: [idParam, headerParam, optionalQueryParam, optionalFilter, bodyParam, optionalTake],
                    responses: [InputFactory.OperationResponse([200])]),
                parameters:
                [
                    InputFactory.MethodParameter("id", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path),
                    InputFactory.MethodParameter("request", requestModel, isRequired: true, location: InputRequestLocation.Body),
                ]);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [inputClient], inputModels: () => [requestModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(client);

            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);
            Assert.IsNotNull(methodCollection);

            var convenienceMethod = methodCollection.FirstOrDefault(m
                => m.Signature.Parameters.All(p => p.Name != "options")
                   && m.Signature.Name == "TestOp");
            Assert.IsNotNull(convenienceMethod);

            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), methodBody);
        }

        [Test]
        public void ConvenienceMethod_DualFormatModel_XmlContentType_CallsToBinaryContentWithX()
        {
            // Create a dual-format model
            var dualFormatModel = InputFactory.Model("DualFormatModel", usage: InputModelTypeUsage.Json | InputModelTypeUsage.Xml);
            var bodyParam = InputFactory.BodyParameter("body", dualFormatModel, isRequired: true);
            var methodBodyParam = InputFactory.MethodParameter("body", dualFormatModel, isRequired: true, location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "UpdateModel",
                parameters: [bodyParam],
                requestMediaTypes: ["application/xml"],
                responses: [InputFactory.OperationResponse([200])]);

            var serviceMethod = InputFactory.BasicServiceMethod("UpdateModel", operation, parameters: [methodBodyParam]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [dualFormatModel], clientPipelineApi: ClientPipelineWithoutModelProxies.Instance);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Parameters.All(p => p.Name != "options") &&
                m.Signature.Name == "UpdateModel");

            Assert.IsNotNull(convenienceMethod);
            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            var expectedMethodBody = Helpers.GetExpectedFromFile();

            Assert.AreEqual(expectedMethodBody, methodBody);
        }

        [Test]
        public void ConvenienceMethod_DualFormatModel_JsonContentType_CallsToBinaryContentWithJ()
        {
            // Create a dual-format model
            var dualFormatModel = InputFactory.Model("DualFormatModel", usage: InputModelTypeUsage.Json | InputModelTypeUsage.Xml);
            var bodyParam = InputFactory.BodyParameter("body", dualFormatModel, isRequired: true);
            var methodBodyParam = InputFactory.MethodParameter("body", dualFormatModel, isRequired: true, location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "UpdateModel",
                parameters: [bodyParam],
                requestMediaTypes: ["application/json"],
                responses: [InputFactory.OperationResponse([200])]);

            var serviceMethod = InputFactory.BasicServiceMethod("UpdateModel", operation, parameters: [methodBodyParam]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [dualFormatModel], clientPipelineApi: ClientPipelineWithoutModelProxies.Instance);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Parameters.All(p => p.Name != "options") &&
                m.Signature.Name == "UpdateModel");

            Assert.IsNotNull(convenienceMethod);
            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            var expectedMethodBody = Helpers.GetExpectedFromFile();

            Assert.AreEqual(expectedMethodBody, methodBody);
        }

        [Test]
        public void ConvenienceMethod_SingleFormatModel_UsesImplicitOperator()
        {
            // Create a JSON-only model
            var jsonOnlyModel = InputFactory.Model("JsonOnlyModel", usage: InputModelTypeUsage.Json);
            var bodyParam = InputFactory.BodyParameter("body", jsonOnlyModel, isRequired: true);
            var methodBodyParam = InputFactory.MethodParameter("body", jsonOnlyModel, isRequired: true, location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "UpdateModel",
                parameters: [bodyParam],
                requestMediaTypes: ["application/json"],
                responses: [InputFactory.OperationResponse([200])]);

            var serviceMethod = InputFactory.BasicServiceMethod("UpdateModel", operation, parameters: [methodBodyParam]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [jsonOnlyModel], clientPipelineApi: ClientPipelineWithoutModelProxies.Instance);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Parameters.All(p => p.Name != "options") &&
                m.Signature.Name == "UpdateModel");

            Assert.IsNotNull(convenienceMethod);
            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            var expectedMethodBody = Helpers.GetExpectedFromFile();

            Assert.AreEqual(expectedMethodBody, methodBody);
        }

        // With model proxies on the client options, convenience methods convert request bodies and responses with the
        // client's options because the cast operators can't take them.
        [TestCase(InputModelTypeUsage.Json, "application/json")]
        [TestCase(InputModelTypeUsage.Json | InputModelTypeUsage.Xml, "application/json")]
        [TestCase(InputModelTypeUsage.Json | InputModelTypeUsage.Xml, "application/xml")]
        [TestCase(InputModelTypeUsage.Xml, "application/xml")]
        public void ConvenienceMethod_ModelProxies_ConvertsWithClientOptions(InputModelTypeUsage format, string contentType)
        {
            var model = InputFactory.Model("TestModel", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | format);
            var bodyParam = InputFactory.BodyParameter("body", model, isRequired: true);
            var methodBodyParam = InputFactory.MethodParameter("body", model, isRequired: true, location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "UpdateModel",
                parameters: [bodyParam],
                requestMediaTypes: [contentType],
                responses: [InputFactory.OperationResponse([200], bodytype: model, contentTypes: [contentType])]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "UpdateModel",
                operation,
                parameters: [methodBodyParam],
                response: InputFactory.ServiceMethodResponse(model, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [model]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)
                ?? throw new AssertionException("Expected the test client to be created.");
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Parameters.All(p => p.Name != "options") &&
                m.Signature.Name == "UpdateModel");

            Assert.IsNotNull(convenienceMethod);
            var methodBody = convenienceMethod?.BodyStatements?.ToDisplayString();
            var parameters = $"{format.ToString().Replace(", ", ",")},{contentType.Substring("application/".Length)}";
            Assert.AreEqual(Helpers.GetExpectedFromFile(parameters), methodBody);
        }

        // An optional body of a model that supports both JSON and XML converts to null content when it's null, as the
        // implicit operator does, with or without model proxies.
        [TestCase(true)]
        [TestCase(false)]
        public void ConvenienceMethod_DualFormatOptionalBodyConvertsNullSafe(bool supportsModelProxies)
        {
            var model = InputFactory.Model("TestModel", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json | InputModelTypeUsage.Xml);
            var operation = InputFactory.Operation(
                "Update",
                parameters: [InputFactory.BodyParameter("body", model, isRequired: false)],
                requestMediaTypes: ["application/xml"]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Update",
                operation,
                parameters: [InputFactory.MethodParameter("body", model, isRequired: false, location: InputRequestLocation.Body)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(
                clients: () => [inputClient],
                inputModels: () => [model],
                clientPipelineApi: supportsModelProxies ? null : ClientPipelineWithoutModelProxies.Instance);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)
                ?? throw new AssertionException("Expected the test client to be created.");
            var convenienceMethod = new ScmMethodProviderCollection(serviceMethod, client).Single(m =>
                m.Kind == ScmMethodKind.Convenience && m.Signature.Name == "Update");
            using var writer = new CodeWriter();
            writer.WriteMethod(convenienceMethod);

            Assert.AreEqual(Helpers.GetExpectedFromFile(supportsModelProxies.ToString()), writer.ToString(false));
        }

        // Collection bodies written by BinaryContentHelper pass the client's options so its proxies apply to model items.
        // BinaryData items are written by their own overloads, which don't take options.
        [TestCase("ModelList")]
        [TestCase("ModelDictionary")]
        [TestCase("BinaryDataList")]
        public void ConvenienceMethod_ModelProxies_PassClientOptionsToBinaryContentHelper(string bodyKind)
        {
            var item = InputFactory.Model("Item", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            InputType bodyType = bodyKind switch
            {
                "ModelList" => InputFactory.Array(item),
                "ModelDictionary" => InputFactory.Dictionary(item),
                _ => InputFactory.Array(InputPrimitiveType.Any)
            };
            var operation = InputFactory.Operation(
                "Upload",
                parameters: [InputFactory.BodyParameter("body", bodyType, isRequired: true)],
                requestMediaTypes: ["application/json"],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Upload",
                operation,
                parameters: [InputFactory.MethodParameter("body", bodyType, isRequired: true, location: InputRequestLocation.Body)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [item]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)
                ?? throw new AssertionException("Expected the test client to be created.");
            var convenienceMethod = new ScmMethodProviderCollection(serviceMethod, client).Single(m =>
                m.Signature.Parameters.All(p => p.Name != "options") && m.Signature.Name == "Upload");

            Assert.AreEqual(Helpers.GetExpectedFromFile(bodyKind), convenienceMethod.BodyStatements?.ToDisplayString());
        }

        // List and dictionary responses read each model item through the client's proxies from the item's own bytes,
        // not from the whole response.
        [TestCase("List")]
        [TestCase("Dictionary")]
        public void ConvenienceMethod_ModelProxies_ReadCollectionResponseItems(string responseKind)
        {
            var item = InputFactory.Model("Item", usage: InputModelTypeUsage.Output | InputModelTypeUsage.Json);
            InputType responseType = responseKind == "List" ? InputFactory.Array(item) : InputFactory.Dictionary(item);
            var operation = InputFactory.Operation(
                "GetItems",
                responses: [InputFactory.OperationResponse([200], responseType)]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetItems", operation);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [item]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)
                ?? throw new AssertionException("Expected the test client to be created.");
            var convenienceMethod = new ScmMethodProviderCollection(serviceMethod, client).Single(m =>
                m.Signature.Parameters.All(p => p.Name != "options") && m.Signature.Name == "GetItems");

            Assert.AreEqual(Helpers.GetExpectedFromFile(responseKind), convenienceMethod.BodyStatements?.ToDisplayString());
        }

        [Test]
        public void ConvenienceMethod_XmlListBody_UsesXmlFromEnumerable()
        {
            // Create a model with XML serialization options
            var elementModel = InputFactory.Model(
                "SignedIdentifier",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Id", InputPrimitiveType.String)],
                serializationOptions: InputFactory.Serialization.Options(
                    xml: InputFactory.Serialization.Xml("SignedIdentifier")));

            var arrayType = InputFactory.Array(elementModel);

            var bodyParam = InputFactory.BodyParameter(
                "body",
                arrayType,
                isRequired: true,
                serializedName: "SignedIdentifiers",
                contentTypes: ["application/xml"],
                defaultContentType: "application/xml");
            var methodBodyParam = InputFactory.MethodParameter(
                "body",
                arrayType,
                isRequired: true,
                location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "Foo",
                httpMethod: "POST",
                parameters: [bodyParam],
                requestMediaTypes: ["application/xml"],
                responses: [InputFactory.OperationResponse([200])]);

            var serviceMethod = InputFactory.BasicServiceMethod("Foo", operation, parameters: [methodBodyParam]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [elementModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Parameters.All(p => p.Name != "options") &&
                m.Signature.Name == "Foo");

            Assert.IsNotNull(convenienceMethod);
            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            var expectedMethodBody = Helpers.GetExpectedFromFile();

            Assert.AreEqual(expectedMethodBody, methodBody);
        }

        [Test]
        public void ConvenienceMethod_XmlListResponse_UsesXDocumentDeserialization()
        {
            // Create a model with XML serialization options
            var elementModel = InputFactory.Model(
                "SignedIdentifier",
                usage: InputModelTypeUsage.Output | InputModelTypeUsage.Xml,
                properties: [InputFactory.Property("Id", InputPrimitiveType.String)],
                serializationOptions: InputFactory.Serialization.Options(
                    xml: InputFactory.Serialization.Xml("SignedIdentifier")));

            var arrayType = InputFactory.Array(elementModel);

            var operation = InputFactory.Operation(
                "GetFoo",
                httpMethod: "GET",
                responses: [InputFactory.OperationResponse(
                    [200],
                    bodytype: arrayType,
                    contentTypes: ["application/xml"],
                    serializationOptions: InputFactory.Serialization.Options(
                        xml: InputFactory.Serialization.Xml("SignedIdentifier")))]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetFoo",
                operation,
                response: InputFactory.ServiceMethodResponse(arrayType, null));
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [elementModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Parameters.All(p => p.Name != "options") &&
                m.Signature.Name == "GetFoo");

            Assert.IsNotNull(convenienceMethod);
            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();
            var expectedMethodBody = Helpers.GetExpectedFromFile();

            Assert.AreEqual(expectedMethodBody, methodBody);
        }

        [Test]
        public void ConvenienceMethod_JsonListBody_DoesNotUseXmlFromEnumerable()
        {
            // Ensure that JSON list body parameters continue to use the standard JSON FromEnumerable
            var elementModel = InputFactory.Model(
                "Item",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);

            var arrayType = InputFactory.Array(elementModel);

            var bodyParam = InputFactory.BodyParameter(
                "body",
                arrayType,
                isRequired: true);
            var methodBodyParam = InputFactory.MethodParameter(
                "body",
                arrayType,
                isRequired: true,
                location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "Foo",
                httpMethod: "POST",
                parameters: [bodyParam],
                requestMediaTypes: ["application/json"],
                responses: [InputFactory.OperationResponse([200])]);

            var serviceMethod = InputFactory.BasicServiceMethod("Foo", operation, parameters: [methodBodyParam]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [elementModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            var methodCollection = new ScmMethodProviderCollection(serviceMethod, client!);

            var convenienceMethod = methodCollection.FirstOrDefault(m =>
                m.Signature.Parameters.All(p => p.Name != "options") &&
                m.Signature.Name == "Foo");

            Assert.IsNotNull(convenienceMethod);
            var methodBody = convenienceMethod!.BodyStatements!.ToDisplayString();

            // Ensure the method body uses the standard JSON FromEnumerable (no rootNameHint/childNameHint)
            Assert.IsTrue(methodBody.Contains("BinaryContentHelper.FromEnumerable(body, _modelReaderWriterOptions)"));
            Assert.IsFalse(methodBody.Contains("rootNameHint"));
            Assert.IsFalse(methodBody.Contains("childNameHint"));
        }

        [Test]
        public void ConvenienceMethod_WithInternalParameterType_IsInternal()
        {
            // A model that is customized to be internal via client.tsp (an access override) results in a
            // convenience method parameter whose type is internal. The convenience method must be
            // generated as internal to avoid an inconsistent accessibility compilation error.
            var internalModel = InputFactory.Model(
                "InternalModel",
                access: "internal",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);

            var bodyParam = InputFactory.BodyParameter("body", internalModel, isRequired: true);
            var methodBodyParam = InputFactory.MethodParameter(
                "body",
                internalModel,
                isRequired: true,
                location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "Foo",
                httpMethod: "POST",
                parameters: [bodyParam],
                responses: [InputFactory.OperationResponse([200])]);

            var serviceMethod = InputFactory.BasicServiceMethod("Foo", operation, parameters: [methodBodyParam]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [internalModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var convenienceMethods = client!.Methods.Where(m =>
                m.Signature.Parameters.All(p => p.Name != "content") &&
                m.Signature.Name.StartsWith("Foo")).ToList();
            Assert.AreEqual(2, convenienceMethods.Count);

            foreach (var convenienceMethod in convenienceMethods)
            {
                // The parameter type is internal.
                Assert.IsTrue(convenienceMethod.Signature.Parameters.Any(p => !p.Type.IsPublic));
                // The convenience method should therefore be internal, not public.
                Assert.IsTrue(convenienceMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
                Assert.IsFalse(convenienceMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            }
        }

        [Test]
        public async Task ConvenienceMethod_WithCustomCodeInternalParameterType_IsInternal()
        {
            // A model that is customized to be internal via custom code (an internal partial class)
            // results in a convenience method parameter whose type is internal. The convenience method
            // must be generated as internal to avoid an inconsistent accessibility compilation error.
            var customInternalModel = InputFactory.Model(
                "CustomInternalModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);

            var bodyParam = InputFactory.BodyParameter("body", customInternalModel, isRequired: true);
            var methodBodyParam = InputFactory.MethodParameter(
                "body",
                customInternalModel,
                isRequired: true,
                location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "Foo",
                httpMethod: "POST",
                parameters: [bodyParam],
                responses: [InputFactory.OperationResponse([200])]);

            var serviceMethod = InputFactory.BasicServiceMethod("Foo", operation, parameters: [methodBodyParam]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                clients: () => [inputClient],
                inputModels: () => [customInternalModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var convenienceMethods = client!.Methods.Where(m =>
                m.Signature.Parameters.All(p => p.Name != "content") &&
                m.Signature.Name.StartsWith("Foo")).ToList();
            Assert.AreEqual(2, convenienceMethods.Count);

            foreach (var convenienceMethod in convenienceMethods)
            {
                // The parameter type is internal because it was customized via custom code.
                Assert.IsTrue(convenienceMethod.Signature.Parameters.Any(p => !p.Type.IsPublic));
                // The convenience method should therefore be internal, not public.
                Assert.IsTrue(convenienceMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
                Assert.IsFalse(convenienceMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            }
        }

        [Test]
        public void ConvenienceMethod_WithPublicParameterType_IsPublic()
        {
            // When all convenience method parameter types are public, the method should remain public.
            var publicModel = InputFactory.Model(
                "PublicModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("Name", InputPrimitiveType.String)]);

            var bodyParam = InputFactory.BodyParameter("body", publicModel, isRequired: true);
            var methodBodyParam = InputFactory.MethodParameter(
                "body",
                publicModel,
                isRequired: true,
                location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "Foo",
                httpMethod: "POST",
                parameters: [bodyParam],
                responses: [InputFactory.OperationResponse([200])]);

            var serviceMethod = InputFactory.BasicServiceMethod("Foo", operation, parameters: [methodBodyParam]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);

            MockHelpers.LoadMockGenerator(clients: () => [inputClient], inputModels: () => [publicModel]);

            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);

            var convenienceMethods = client!.Methods.Where(m =>
                m.Signature.Parameters.All(p => p.Name != "content") &&
                m.Signature.Name.StartsWith("Foo")).ToList();
            Assert.AreEqual(2, convenienceMethods.Count);

            foreach (var convenienceMethod in convenienceMethods)
            {
                Assert.IsTrue(convenienceMethod.Signature.Parameters.All(p => p.Type.IsPublic));
                Assert.IsTrue(convenienceMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
                Assert.IsFalse(convenienceMethod.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            }
        }
    }
}
