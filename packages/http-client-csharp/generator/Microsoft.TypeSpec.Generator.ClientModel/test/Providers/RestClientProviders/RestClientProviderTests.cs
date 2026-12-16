// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.RestClientProviders
{
    public class RestClientProviderTests
    {
        private static readonly InputModelType _spreadModel = InputFactory.Model(
            "spreadModel",
            usage: InputModelTypeUsage.Spread,
            properties:
            [
                InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true),
                InputFactory.Property("optionalProp1", InputPrimitiveType.String, isRequired: false),
                InputFactory.Property("optionalProp2", InputFactory.Array(InputPrimitiveType.String), isRequired: false)
            ]);

        [SetUp]
        public void Setup()
        {
            MockHelpers.LoadMockGenerator();
        }

        [Test]
        public void ClientWireAliasesDoNotShadowInputNames()
        {
            var first = InputFactory.QueryParameter("account", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client, serializedName: "tenant");
            var second = InputFactory.QueryParameter("tenant", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client, serializedName: "tenant_id");
            var operation = InputFactory.Operation("Send", parameters: [first, second],
                responses: [InputFactory.OperationResponse([204])]);
            var input = InputFactory.Client("TestClient", parameters: [first, second],
                methods: [InputFactory.BasicServiceMethod("Send", operation)]);
            MockHelpers.LoadMockGenerator(clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            var syntax = CSharpSyntaxTree.ParseText(client.RestClient.GetCreateRequestMethod(operation)
                .BodyStatements!.ToDisplayString()).GetRoot();
            var queries = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(invocation =>
                invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "AppendQuery").ToArray();
            Assert.AreEqual(2, queries.Length);
            CollectionAssert.Contains(queries[0].ArgumentList.Arguments[1].Expression.DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>().Select(identifier => identifier.Identifier.ValueText), "_account");
            CollectionAssert.Contains(queries[1].ArgumentList.Arguments[1].Expression.DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>().Select(identifier => identifier.Identifier.ValueText), "_tenant");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OperationPathIdentityPrecedesClientWireAlias(bool separatePath)
        {
            var clientParameter = InputFactory.EndpointParameter("account", InputPrimitiveType.String,
                isRequired: true, isEndpoint: false, serializedName: "tenant");
            var pathParameter = InputFactory.PathParameter("resourceId", InputPrimitiveType.String,
                isRequired: true, serializedName: "tenant");
            var clientOperation = InputFactory.Operation("ByAccount", parameters: [clientParameter],
                uri: "https://example.test/{tenant}", responses: [InputFactory.OperationResponse([204])]);
            var methodOperation = InputFactory.Operation("ByResource", parameters: [pathParameter],
                uri: separatePath ? "https://example.test" : "https://example.test/{tenant}",
                path: separatePath ? "/{tenant}" : "",
                responses: [InputFactory.OperationResponse([204])]);
            var input = InputFactory.Client("TestClient", parameters: [clientParameter], methods:
            [
                InputFactory.BasicServiceMethod("ByAccount", clientOperation),
                InputFactory.BasicServiceMethod("ByResource", methodOperation)
            ]);
            MockHelpers.LoadMockGenerator(clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            foreach (var (operation, expected) in new[] { (clientOperation, "_account"), (methodOperation, "resourceId") })
            {
                var syntax = CSharpSyntaxTree.ParseText(client.RestClient.GetCreateRequestMethod(operation)
                    .BodyStatements!.ToDisplayString()).GetRoot();
                var paths = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(invocation =>
                    invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "AppendPath");
                var values = paths.SelectMany(invocation => invocation.ArgumentList.Arguments)
                    .SelectMany(argument => argument.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                    .Select(identifier => identifier.Identifier.ValueText).ToArray();
                CollectionAssert.Contains(values, expected);
                CollectionAssert.DoesNotContain(values, expected == "_account" ? "resourceId" : "_account");
            }
        }

        [Test]
        public void QueryAndHeaderWireNamesDoNotShadowClientUri([Values(false, true)] bool header,
            [Values(false, true)] bool inputNameShadow)
        {
            var clientParameter = InputFactory.EndpointParameter("account", InputPrimitiveType.String,
                isRequired: true, isEndpoint: false, serializedName: "tenant");
            var methodName = inputNameShadow ? "tenant" : "filter";
            var wireName = inputNameShadow ? "filter" : "tenant";
            InputParameter operationParameter = header
                ? InputFactory.HeaderParameter(methodName, InputPrimitiveType.String, isRequired: true, serializedName: wireName)
                : InputFactory.QueryParameter(methodName, InputPrimitiveType.String, isRequired: true, serializedName: wireName);
            var operation = InputFactory.Operation("Send", parameters: [operationParameter],
                uri: "https://example.test/{tenant}", responses: [InputFactory.OperationResponse([204])]);
            var input = InputFactory.Client("TestClient", parameters: [clientParameter],
                methods: [InputFactory.BasicServiceMethod("Send", operation)]);
            MockHelpers.LoadMockGenerator(clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            var syntax = CSharpSyntaxTree.ParseText(client.RestClient.GetCreateRequestMethod(operation)
                .BodyStatements!.ToDisplayString()).GetRoot();
            var paths = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(invocation =>
                invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "AppendPath");
            CollectionAssert.Contains(paths.SelectMany(invocation => invocation.ArgumentList.Arguments)
                .SelectMany(argument => argument.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                .Select(identifier => identifier.Identifier.ValueText), "_account");
            var wire = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(invocation =>
                invocation.Expression is MemberAccessExpressionSyntax member &&
                member.Name.Identifier.ValueText == (header ? "Set" : "AppendQuery"));
            Assert.AreEqual(wireName, ((LiteralExpressionSyntax)wire.ArgumentList.Arguments[0].Expression).Token.ValueText);
            CollectionAssert.Contains(wire.ArgumentList.Arguments[1].Expression.DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>().Select(identifier => identifier.Identifier.ValueText), methodName);
        }

        [TestCase("tenant", "tenant", true, false)]
        [TestCase("sourceIoStream", "sourceIoStream", false, false)]
        [TestCase("tenant", "tenant_wire", true, false)]
        [TestCase("tenant", "tenant_wire", true, true)]
        public void ProjectedClientUriParametersUseInputIdentity(string name, string wireName, bool customizeName, bool omitFactoryMetadata)
        {
            var parameter = InputFactory.EndpointParameter(name, InputPrimitiveType.String, isRequired: true,
                isEndpoint: false, serializedName: wireName);
            var operation = InputFactory.Operation("Send", uri: $"https://example.test/{{{wireName}}}",
                responses: [InputFactory.OperationResponse([204])]);
            var input = InputFactory.Client("TestClient", parameters: [parameter],
                methods: [InputFactory.BasicServiceMethod("Send", operation)]);
            MockHelpers.LoadMockGenerator(clients: () => [input], createParameterCore: p =>
            {
                if (omitFactoryMetadata && ReferenceEquals(p, parameter))
                {
                    return new ParameterProvider("customTenant", $"The tenant.", typeof(string));
                }
                var result = new ParameterProvider(p);
                if (customizeName && ReferenceEquals(p, parameter))
                {
                    result.Update(name: "customTenant");
                }
                return result;
            });
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            var method = client.RestClient.GetCreateRequestMethod(operation);
            var syntax = CSharpSyntaxTree.ParseText(method.BodyStatements!.ToDisplayString()).GetRoot();
            var fieldReferences = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(invocation => invocation.Expression is MemberAccessExpressionSyntax member &&
                    member.Name.Identifier.ValueText == "AppendPath")
                .SelectMany(invocation => invocation.ArgumentList.Arguments)
                .SelectMany(argument => argument.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>());

            CollectionAssert.Contains(fieldReferences.Select(identifier => identifier.Identifier.ValueText),
                "_" + name.ToVariableName());
            Assert.AreEqual(name, parameter.Name);
            Assert.AreEqual(wireName, parameter.SerializedName);
        }

        [Test]
        public async Task ProjectedClientParameterKeepsCustomizedBackingField()
        {
            var parameter = InputFactory.QueryParameter("sourceIoStream", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client, serializedName: "stream_token");
            var operation = InputFactory.Operation("Send", parameters: [parameter],
                responses: [InputFactory.OperationResponse([204])]);
            var input = InputFactory.Client("TestClient", parameters: [parameter],
                methods: [InputFactory.BasicServiceMethod("Send", operation)]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            Assert.IsFalse(client.Fields.Any(field => field.Name == "_sourceIoStream"));
            var method = client.RestClient.GetCreateRequestMethod(operation);
            var syntax = CSharpSyntaxTree.ParseText(method.BodyStatements!.ToDisplayString()).GetRoot();
            var query = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(invocation =>
                invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "AppendQuery");

            CollectionAssert.Contains(query.ArgumentList.Arguments[1].Expression.DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>().Select(identifier => identifier.Identifier.ValueText), "_sourceIoStream");
            Assert.AreEqual("stream_token", ((LiteralExpressionSyntax)query.ArgumentList.Arguments[0].Expression).Token.ValueText);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HeadResponseAsBoolUsesProvidedSuccessStatusCodes(bool responseAsBool)
        {
            var operation = InputFactory.Operation("Exists", httpMethod: "HEAD",
                responses:
                [
                    InputFactory.OperationResponse([204, 404]),
                    new InputOperationResponse([500], null, [], true, [])
                ]);
            operation.Update(responseAsBool: responseAsBool);
            var client = InputFactory.Client("TestClient",
                methods: [InputFactory.BasicServiceMethod("Exists", operation)]);
            var restClient = new ClientProvider(client).RestClient;
            var classifiers = restClient.Properties.Where(p => p.Name.StartsWith("PipelineMessageClassifier")).ToArray();

            Assert.AreEqual(1, classifiers.Length);
            Assert.AreEqual("PipelineMessageClassifier204404", classifiers[0].Name);

            var code = new TypeProviderWriter(restClient).Write().Content;
            var classifier = CSharpSyntaxTree.ParseText(code).GetRoot()
                .DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == classifiers[0].Name);
            var statusCodes = classifier.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(literal => literal.IsKind(SyntaxKind.NumericLiteralExpression))
                .Select(literal => literal.Token.Value);
            CollectionAssert.AreEqual(new[] { 204, 404 }, statusCodes);
        }

        [TestCaseSource(nameof(DefaultCSharpMethodCollectionTestCases))]
        public void TestRestClientMethods(InputServiceMethod inputServiceMethod)
        {
            var restClientProvider = new ClientProvider(SingleServiceMethodInputClient).RestClient;

            var methods = restClientProvider.Methods;
            var inputOperation = inputServiceMethod.Operation;
            Assert.IsNotNull(methods, "Methods should not be null.");
            Assert.AreEqual(1, methods.Count);

            var method = restClientProvider.Methods![0];
            var signature = method.Signature;
            Assert.IsNotNull(signature);
            Assert.AreEqual($"Create{inputOperation.Name.ToIdentifierName()}Request", signature.Name);

            var parameters = signature.Parameters;
            Assert.IsNotNull(parameters);
            var specialHeaderParamCount = inputOperation.Parameters.Count(p => p is InputHeaderParameter);
            Assert.AreEqual(inputOperation.Parameters.Count - specialHeaderParamCount + 1, parameters.Count);

            if (specialHeaderParamCount > 0)
            {
                Assert.IsFalse(parameters.Any(p =>
                    p.Name.Equals("repeatabilityFirstSent", StringComparison.OrdinalIgnoreCase) &&
                    p.Name.Equals("repeatabilityRequestId", StringComparison.OrdinalIgnoreCase)));
            }
        }

        [TestCase(InputRequestLocation.Header, "request.Headers.Set(\"ocp-date\"")]
        [TestCase(
            InputRequestLocation.Query,
            "uri.AppendQuery(\"request-date\", global::Sample.TypeFormatters.ConvertToString(requestOn")]
        [TestCase(InputRequestLocation.Path, "uri.AppendPath(requestOn")]
        public void NormalizedDateTimeOperationParameterIsSerialized(
            InputRequestLocation location,
            string expectedSerialization)
        {
            var dateType = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc7231,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            InputParameter parameter = location switch
            {
                InputRequestLocation.Header => InputFactory.HeaderParameter(
                    "requestDate",
                    dateType,
                    isRequired: false,
                    serializedName: "ocp-date"),
                InputRequestLocation.Query => InputFactory.QueryParameter(
                    "requestDate",
                    dateType,
                    isRequired: false,
                    serializedName: "request-date"),
                InputRequestLocation.Path => InputFactory.PathParameter(
                    "requestDate",
                    dateType,
                    isRequired: true,
                    serializedName: "request-date"),
                _ => throw new InvalidOperationException($"Unsupported test location: {location}")
            };
            var operation = InputFactory.Operation(
                "GetThing",
                parameters: [parameter],
                uri: location == InputRequestLocation.Path ? "/things/{request-date}" : "",
                responses: [InputFactory.OperationResponse([204])]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("GetThing", operation)]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);

            var method = new ClientProvider(inputClient).RestClient.Methods.Single();
            Assert.IsTrue(method.Signature.Parameters.Any(parameter => parameter.Name == "requestOn"));

            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            var methodText = writer.ToString(false);
            StringAssert.Contains(expectedSerialization, methodText);
        }

        [Test]
        public async Task AcronymNamedArgumentsFollowReorderedProtocolSignature(
            [Values("New", "Published", "Custom")] string signatureSource)
        {
            var operation = InputFactory.Operation(
                "Send",
                parameters:
                [
                    InputFactory.PathParameter("version", InputPrimitiveType.String, isRequired: false),
                    InputFactory.QueryParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true)
                ],
                uri: "/things/{version}",
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send", operation,
                parameters: [InputFactory.MethodParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query)]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [inputClient],
                compilation: signatureSource == "Custom" ? async () => await Helpers.GetCompilationFromDirectoryAsync("Custom") : null,
                lastContractCompilation: signatureSource == "Published" ? async () => await Helpers.GetCompilationFromDirectoryAsync("Published") : null);
            var client = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().Single();
            client.ProcessTypeForBackCompatibility();

            var createRequest = client.RestClient.GetCreateRequestMethod(operation);
            CollectionAssert.AreEqual(
                new[] { "version", "sourceIPAddress", "options" },
                createRequest.Signature.Parameters.Select(parameter => parameter.Name));
            Assert.IsTrue(createRequest.Signature.Parameters.All(parameter => parameter.DefaultValue is null));

            var requestSyntax = CSharpSyntaxTree.ParseText(createRequest.BodyStatements!.ToDisplayString()).GetRoot();
            var query = requestSyntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(invocation =>
                invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "AppendQuery");
            Assert.AreEqual("sourceIpAddress", ((LiteralExpressionSyntax)query.ArgumentList.Arguments[0].Expression).Token.ValueText);
            Assert.AreEqual("sourceIPAddress", query.ArgumentList.Arguments[1].Expression.ToString());

            var expectedName = signatureSource switch
            {
                "Published" => "sourceIpAddress",
                "Custom" => "customIpAddress",
                _ => "sourceIPAddress"
            };
            var methods = client.Methods.OfType<ScmMethodProvider>().Where(m => m.Kind == ScmMethodKind.Convenience).ToArray();
            Assert.AreEqual(2, methods.Length);
            foreach (var method in methods)
            {
                var protocolMethod = client.Methods.OfType<ScmMethodProvider>().Single(
                    protocol => protocol.Kind == ScmMethodKind.Protocol && protocol.Signature.Name == method.Signature.Name);
                var protocolSyntax = CSharpSyntaxTree.ParseText(protocolMethod.BodyStatements!.ToDisplayString()).GetRoot();
                var requestInvocation = protocolSyntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(invocation =>
                    invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "CreateSendRequest");
                CollectionAssert.AreEqual(
                    new[] { "version", expectedName, "options" },
                    requestInvocation.ArgumentList.Arguments.Select(argument => argument.Expression.ToString()));

                StringAssert.Contains(
                    $"this.{method.Signature.Name}({expectedName}, {(signatureSource == "Custom" ? "version: null, " : "")}options: cancellationToken.ToRequestOptions())",
                    method.BodyStatements!.ToDisplayString());
                if (signatureSource == "New")
                {
                    CollectionAssert.AreEqual(
                        new[] { "sourceIPAddress", "version", "options" },
                        protocolMethod.Signature.Parameters.Select(parameter => parameter.Name));
                    Assert.AreEqual(
                        Helpers.GetExpectedFromFile(method.Signature.Name.EndsWith("Async") ? "Async" : "Sync"),
                        method.BodyStatements!.ToDisplayString());
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClientScopedAcronymsPreserveWireNamesAndFieldReferences(bool isExactName)
        {
            var input = InputFactory.QueryParameter("sourceIoStream", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client,
                serializedName: "stream_token", isExactName: isExactName);
            var operation = InputFactory.Operation("Send", parameters: [input],
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod("Send", operation);
            var inputClient = InputFactory.Client("TestClient", parameters: [input], methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var request = client.RestClient.GetCreateRequestMethod(operation);
            var syntax = CSharpSyntaxTree.ParseText(request.BodyStatements!.ToDisplayString()).GetRoot();
            var query = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(invocation =>
                invocation.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "AppendQuery");

            Assert.AreEqual("stream_token", ((LiteralExpressionSyntax)query.ArgumentList.Arguments[0].Expression).Token.ValueText);
            CollectionAssert.Contains(query.ArgumentList.Arguments[1].Expression.DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>().Select(identifier => identifier.Identifier.ValueText), "_sourceIoStream");
            Assert.IsFalse(request.Signature.Parameters.Any(p => ReferenceEquals(p.InputParameter, input)));
            Assert.AreEqual(isExactName ? "sourceIoStream" : "sourceIOStream",
                client.ClientSettings!.OtherRequiredParams.Single().Name);
            Assert.AreEqual("sourceIoStream", input.Name);
        }

        [Test]
        public void AcronymArgumentsFollowExistingProjectionOrder()
        {
            var operation = InputFactory.Operation(
                "Send",
                parameters:
                [
                    InputFactory.PathParameter("version", InputPrimitiveType.String, isRequired: false),
                    InputFactory.QueryParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true)
                ],
                uri: "/things/{version}",
                responses: [InputFactory.OperationResponse([204])]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Send",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter("version", InputPrimitiveType.String, location: InputRequestLocation.Path),
                    InputFactory.MethodParameter("sourceIpAddress", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var methods = client.Methods.OfType<ScmMethodProvider>().ToArray();
            Assert.AreEqual(4, methods.Length);

            foreach (var method in methods)
            {
                var syntax = CSharpSyntaxTree.ParseText(method.BodyStatements!.ToDisplayString()).GetRoot();
                var targetName = method.Kind == ScmMethodKind.Protocol ? "CreateSendRequest" : method.Signature.Name;
                var invocation = syntax.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(candidate =>
                    candidate.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == targetName);
                Assert.AreEqual(3, invocation.ArgumentList.Arguments.Count);
                CollectionAssert.AreEqual(
                    method.Kind == ScmMethodKind.Protocol || !method.Signature.Name.EndsWith("Async", StringComparison.Ordinal)
                        ? new[] { "version", "sourceIPAddress" }
                        : new[] { "sourceIPAddress", "version" },
                    invocation.ArgumentList.Arguments.Take(2).Select(argument => argument.Expression.ToString()));
                if (method.Kind == ScmMethodKind.Protocol)
                {
                    CollectionAssert.AreEqual(
                        method.Signature.Name.EndsWith("Async", StringComparison.Ordinal)
                            ? new[] { "sourceIPAddress", "version", "options" }
                            : new[] { "version", "sourceIPAddress", "options" },
                        method.Signature.Parameters.Select(parameter => parameter.Name));
                }
            }
        }

        [Test]
        public void CollidingNormalizedDateTimeOperationParametersAreSerialized()
        {
            var dateType = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc7231,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var operation = InputFactory.Operation(
                "GetThing",
                parameters:
                [
                    InputFactory.QueryParameter(
                        "startTime",
                        dateType,
                        isRequired: true,
                        serializedName: "start-time"),
                    InputFactory.QueryParameter(
                        "startsOn",
                        InputPrimitiveType.String,
                        isRequired: true,
                        serializedName: "starts-on")
                ],
                responses: [InputFactory.OperationResponse([204])]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("GetThing", operation)]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);

            var method = new ClientProvider(inputClient).RestClient.Methods.Single();
            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile().ReplaceLineEndings("\n"),
                writer.ToString(false));
        }

        [Test]
        public void ReversedCollidingNormalizedDateTimeOperationParametersAreSerialized()
        {
            var dateType = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc7231,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var operation = InputFactory.Operation(
                "GetThing",
                parameters:
                [
                    // The raw name of this parameter matches the normalized name of the date-time
                    // parameter that follows it, so registration order must not decide the mapping.
                    InputFactory.QueryParameter(
                        "startsOn",
                        InputPrimitiveType.String,
                        isRequired: true,
                        serializedName: "starts-on"),
                    InputFactory.QueryParameter(
                        "startTime",
                        dateType,
                        isRequired: true,
                        serializedName: "start-time")
                ],
                responses: [InputFactory.OperationResponse([204])]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("GetThing", operation)]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);

            var method = new ClientProvider(inputClient).RestClient.Methods.Single();
            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile().ReplaceLineEndings("\n"),
                writer.ToString(false));
        }

        [Test]
        public void CaseCollidingDateTimeOperationParametersAreSerialized()
        {
            var dateType = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc7231,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var operation = InputFactory.Operation(
                "GetThing",
                parameters:
                [
                    InputFactory.QueryParameter(
                        "startTime",
                        dateType,
                        isRequired: true,
                        serializedName: "start-time"),
                    InputFactory.QueryParameter(
                        "StartTime",
                        dateType,
                        isRequired: true,
                        serializedName: "Start-Time")
                ],
                responses: [InputFactory.OperationResponse([204])]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("GetThing", operation)]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);

            var method = new ClientProvider(inputClient).RestClient.Methods.Single();
            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile().ReplaceLineEndings("\n"),
                writer.ToString(false));
        }

        [Test]
        public void ValidateFields()
        {
            var restClient = new ClientProvider(SingleServiceMethodInputClient).RestClient;
            Dictionary<string, FieldProvider> fieldHash = restClient.Fields.ToDictionary(f => f.Name);

            //validate _pipelineMessageClassifier200
            Assert.IsTrue(fieldHash.ContainsKey("_pipelineMessageClassifier200"));
            var pipelineMessageClassifier200 = fieldHash["_pipelineMessageClassifier200"];
            Assert.AreEqual("PipelineMessageClassifier", pipelineMessageClassifier200.Type.Name);
            Assert.AreEqual("_pipelineMessageClassifier200", pipelineMessageClassifier200.Name);
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Static, pipelineMessageClassifier200.Modifiers);

            //validate _pipelineMessageClassifier201 isn't present
            Assert.IsFalse(fieldHash.ContainsKey("_pipelineMessageClassifier201"));
            //validate _pipelineMessageClassifier204 isn't present
            Assert.IsFalse(fieldHash.ContainsKey("_pipelineMessageClassifier204"));
        }

        [Test]
        public void ValidateProperties()
        {
            var restClient = new ClientProvider(SingleServiceMethodInputClient).RestClient;
            Dictionary<string, PropertyProvider> propertyHash = restClient.Properties.ToDictionary(p => p.Name);

            //validate _pipelineMessageClassifier200
            Assert.IsTrue(propertyHash.ContainsKey("PipelineMessageClassifier200"));
            var pipelineMessageClassifier200 = propertyHash["PipelineMessageClassifier200"];
            Assert.AreEqual("PipelineMessageClassifier", pipelineMessageClassifier200.Type.Name);
            Assert.AreEqual("PipelineMessageClassifier200", pipelineMessageClassifier200.Name);
            Assert.AreEqual(MethodSignatureModifiers.Private | MethodSignatureModifiers.Static, pipelineMessageClassifier200.Modifiers);
            Assert.IsFalse(pipelineMessageClassifier200.Body.HasSetter);

            //validate _pipelineMessageClassifier201 isn't present
            Assert.IsFalse(propertyHash.ContainsKey("PipelineMessageClassifier201"));
            //validate _pipelineMessageClassifier204 isn't present
            Assert.IsFalse(propertyHash.ContainsKey("PipelineMessageClassifier204"));
        }

        [Test]
        public void BodyDependencyTypesDoNotRootRequestBodyModels()
        {
            var requestBody = InputFactory.Model("CreateWidgetRequest");
            var operation = InputFactory.Operation(
                "CreateWidget",
                parameters: [InputFactory.BodyParameter("body", requestBody, isRequired: true)]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("CreateWidget", operation)]);
            var restClient = new ClientProvider(inputClient).RestClient;

            Assert.IsFalse(restClient.BodyDependencyTypes.Any(t => t.Name == requestBody.Name));
        }

        [Test]
        public void Validate3xxRedirectStatusCode()
        {
            // Test that 3xx status codes (like 302 redirect) are handled correctly
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "TestRedirect",
                InputFactory.Operation(
                    "Redirect302",
                    responses:
                    [
                        InputFactory.OperationResponse(
                            statusCodes: [302],
                            headers:
                            [
                                new InputOperationResponseHeader(
                                    "location",
                                    "location",
                                    "Location header for redirect",
                                    null,
                                    InputPrimitiveType.String)
                            ])
                    ]));

            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = new ClientProvider(inputClient);
            var restClient = clientProvider.RestClient;

            Assert.IsNotNull(restClient);

            // Validate that the classifier for 302 status code exists
            Dictionary<string, PropertyProvider> propertyHash = restClient.Properties.ToDictionary(p => p.Name);
            Assert.IsTrue(propertyHash.ContainsKey("PipelineMessageClassifier302"),
                "PipelineMessageClassifier302 should be present for 302 redirect");

            var pipelineMessageClassifier302 = propertyHash["PipelineMessageClassifier302"];
            Assert.AreEqual("PipelineMessageClassifier", pipelineMessageClassifier302.Type.Name);
            Assert.AreEqual("PipelineMessageClassifier302", pipelineMessageClassifier302.Name);
            Assert.AreEqual(MethodSignatureModifiers.Private | MethodSignatureModifiers.Static, pipelineMessageClassifier302.Modifiers);

            // Validate that fields are created correctly
            Dictionary<string, FieldProvider> fieldHash = restClient.Fields.ToDictionary(f => f.Name);
            Assert.IsTrue(fieldHash.ContainsKey("_pipelineMessageClassifier302"),
                "_pipelineMessageClassifier302 field should be present for 302 redirect");

            var pipelineMessageClassifier302Field = fieldHash["_pipelineMessageClassifier302"];
            Assert.AreEqual("PipelineMessageClassifier", pipelineMessageClassifier302Field.Type.Name);
            Assert.AreEqual("_pipelineMessageClassifier302", pipelineMessageClassifier302Field.Name);
            Assert.AreEqual(FieldModifiers.Private | FieldModifiers.Static, pipelineMessageClassifier302Field.Modifiers);

            // Validate that the CreateRequest method uses the classifier
            var createRequestMethod = restClient.Methods.FirstOrDefault(m => m.Signature.Name == "CreateRedirect302Request");
            Assert.IsNotNull(createRequestMethod, "CreateRedirect302Request method should exist");

            var bodyStatements = createRequestMethod?.BodyStatements as MethodBodyStatements;
            Assert.IsNotNull(bodyStatements, "Method body statements should not be null");

            // Verify that the classifier property is referenced in the CreateRequest method body
            ValidateResponseClassifier(bodyStatements!, "302");
        }

        [TestCaseSource(nameof(GetMethodParametersTestCases))]
        public void TestGetMethodParameters(InputServiceMethod inputServiceMethod)
        {
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(clientProvider);

            var methodParameters = RestClientProvider.GetMethodParameters(inputServiceMethod, ScmMethodKind.Convenience, clientProvider!);

            Assert.IsTrue(methodParameters.Count > 0);

            if (inputServiceMethod.Parameters.Any(p => p.Location == InputRequestLocation.Header))
            {
                // validate no special header parameters are in the method parameters
                Assert.IsFalse(methodParameters.Any(p =>
                    p.Name.Equals("repeatabilityFirstSent", StringComparison.OrdinalIgnoreCase) &&
                    p.Name.Equals("repeatabilityRequestId", StringComparison.OrdinalIgnoreCase)));
            }

            var spreadInputParameter = inputServiceMethod.Parameters.FirstOrDefault(p => p.Scope == InputParameterScope.Spread);
            if (spreadInputParameter != null)
            {
                Assert.AreEqual(_spreadModel.Properties.Count + 1, methodParameters.Count);
                // validate path parameter
                Assert.AreEqual(inputServiceMethod.Parameters[1].Name, methodParameters[0].Name);
                // validate spread parameters
                Assert.AreEqual(_spreadModel.Properties[0].Name, methodParameters[1].Name);
                Assert.IsNull(methodParameters[1].DefaultValue);
                // validate optional parameters
                Assert.AreEqual(_spreadModel.Properties[1].Name, methodParameters[2].Name);
                Assert.AreEqual(Snippet.Default, methodParameters[2].DefaultValue);
                // validate optional parameters
                Assert.AreEqual(_spreadModel.Properties[2].Name, methodParameters[3].Name);
                Assert.AreEqual(Snippet.Default, methodParameters[3].DefaultValue);
                // the collection parameter should be using the correct input type
                Assert.IsTrue(methodParameters[3].Type.Equals(typeof(IEnumerable<string>)));
            }
        }

        [TestCase]
        public void TestGetMethodParameters_ProperOrdering()
        {
            var inputClient = InputFactory.Client("TestClient", methods: [ServiceMethodWithMixedParamOrdering]);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(clientProvider);

            var methodParameters = RestClientProvider.GetMethodParameters(ServiceMethodWithMixedParamOrdering, ScmMethodKind.Convenience, clientProvider!);

            Assert.AreEqual(ServiceMethodWithMixedParamOrdering.Parameters.Count, methodParameters.Count);

            // validate ordering
            Assert.AreEqual("requiredPath", methodParameters[0].Name);
            Assert.AreEqual("requiredQuery", methodParameters[1].Name);
            Assert.AreEqual("requiredHeader", methodParameters[2].Name);
            Assert.AreEqual("body", methodParameters[3].Name);
            Assert.AreEqual("optionalQuery", methodParameters[4].Name);
            Assert.AreEqual("optionalHeader", methodParameters[5].Name);
            Assert.AreEqual("optionalContentType", methodParameters[6].Name);

            inputClient = InputFactory.Client("TestClient", methods: [ServiceMethodWithOnlyPathParams]);
            clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(clientProvider);

            var orderedPathParams = RestClientProvider.GetMethodParameters(ServiceMethodWithOnlyPathParams, ScmMethodKind.Convenience, clientProvider!);
            Assert.AreEqual(ServiceMethodWithOnlyPathParams.Parameters.Count, orderedPathParams.Count);
            Assert.AreEqual("c", orderedPathParams[0].Name);
            Assert.AreEqual("a", orderedPathParams[1].Name);
            Assert.AreEqual("b", orderedPathParams[2].Name);
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void TestGetMethodParameters_ContentTypeAfterBody(bool isRequired, bool isExtensibleEnum)
        {
            InputType contentTypeType = isExtensibleEnum
                ? InputFactory.StringEnum("ContentTypeEnum",
                    [("application/json", "application/json"), ("application/xml", "application/xml")],
                    isExtensible: true)
                : InputPrimitiveType.String;
            var contentTypeHeader = InputFactory.HeaderParameter(
                "contentType",
                contentTypeType,
                isRequired: isRequired,
                isContentType: true,
                serializedName: "Content-Type",
                defaultValue: isRequired ? null : InputFactory.Constant.String("application/json"));
            var bodyParam = InputFactory.BodyParameter("body", InputPrimitiveType.String, isRequired: true);
            var pathParam = InputFactory.PathParameter("skillId", InputPrimitiveType.String, isRequired: true);

            var operation = InputFactory.Operation(
                "UpdateSkillDefaultVersion",
                parameters: [pathParam, contentTypeHeader, bodyParam]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "UpdateSkillDefaultVersion",
                operation);

            var inputClient = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(clientProvider);

            var methodParameters = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Protocol, clientProvider!);

            Assert.AreEqual(3, methodParameters.Count);
            Assert.AreEqual("skillId", methodParameters[0].Name);
            Assert.AreEqual("content", methodParameters[1].Name);
            Assert.AreEqual("contentType", methodParameters[2].Name);
            Assert.AreEqual(typeof(string), methodParameters[2].Type.FrameworkType);
            Assert.AreEqual(!isRequired, methodParameters[2].Type.IsNullable);
            Assert.AreEqual(
                isRequired ? ParameterValidationType.AssertNotNullOrEmpty : ParameterValidationType.None,
                methodParameters[2].Validation);
        }

        [Test]
        public void ProtocolContentTypeParameterUsesTypeFactory()
        {
            var contentTypeEnum = InputFactory.StringEnum(
                "ContentTypeEnum",
                [("application/json", "application/json")],
                isExtensible: true);
            var contentTypeParameter = InputFactory.MethodParameter(
                "contentType",
                InputFactory.Union([contentTypeEnum], "contentType"),
                isRequired: true,
                location: InputRequestLocation.Header,
                serializedName: "Content-Type");
            var operation = InputFactory.Operation(
                "Upload",
                parameters: [contentTypeParameter]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Upload",
                operation,
                parameters: [contentTypeParameter]);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var factoryCalled = false;

            MockHelpers.LoadMockGenerator(
                clients: () => [client],
                createParameterCore: parameter =>
                {
                    factoryCalled = true;
                    return new ParameterProvider(parameter);
                });

            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);
            factoryCalled = false;

            var methodParameters = RestClientProvider.GetMethodParameters(
                serviceMethod,
                ScmMethodKind.Protocol,
                clientProvider!);

            Assert.IsTrue(factoryCalled);
            Assert.AreEqual(1, methodParameters.Count);
            Assert.AreEqual(typeof(string), methodParameters[0].Type.FrameworkType);
            Assert.AreEqual(ParameterValidationType.AssertNotNullOrEmpty, methodParameters[0].Validation);
        }

        [Test]
        public async Task ContentTypeOrderPreservedFromLastContractView()
        {
            // Create an operation with a content-type header (union) and body
            var contentTypeEnum = InputFactory.StringEnum("ContentTypeEnum",
                [("application/json", "application/json"), ("application/xml", "application/xml")],
                isExtensible: true);
            var contentTypeHeader = InputFactory.HeaderParameter(
                "contentType",
                contentTypeEnum,
                isRequired: true,
                isContentType: true,
                serializedName: "Content-Type");
            var bodyParam = InputFactory.BodyParameter("body", InputPrimitiveType.String, isRequired: true);
            var pathParam = InputFactory.PathParameter("skillId", InputPrimitiveType.String, isRequired: true);

            var operation = InputFactory.Operation(
                "UpdateSkillDefaultVersion",
                parameters: [pathParam, contentTypeHeader, bodyParam]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "UpdateSkillDefaultVersion",
                operation);

            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);

            // Load with a last contract that has contentType before body
            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().FirstOrDefault();
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.LastContractView);

            var methodParameters = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Protocol, clientProvider!);

            // When the last contract had contentType before body, the ordering should be preserved
            Assert.AreEqual(3, methodParameters.Count);
            Assert.AreEqual("skillId", methodParameters[0].Name);
            Assert.AreEqual("contentType", methodParameters[1].Name); // contentType stays before body for back-compat
            Assert.AreEqual("content", methodParameters[2].Name);
        }

        [Test]
        public async Task ContentTypeAfterBodyInLastContractView()
        {
            // Create an operation with a content-type header (union) and body
            var contentTypeEnum = InputFactory.StringEnum("ContentTypeEnum",
                [("application/json", "application/json"), ("application/xml", "application/xml")],
                isExtensible: true);
            var contentTypeHeader = InputFactory.HeaderParameter(
                "contentType",
                contentTypeEnum,
                isRequired: true,
                isContentType: true,
                serializedName: "Content-Type");
            var bodyParam = InputFactory.BodyParameter("body", InputPrimitiveType.String, isRequired: true);
            var pathParam = InputFactory.PathParameter("skillId", InputPrimitiveType.String, isRequired: true);

            var operation = InputFactory.Operation(
                "UpdateSkillDefaultVersion",
                parameters: [pathParam, contentTypeHeader, bodyParam]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "UpdateSkillDefaultVersion",
                operation);

            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);

            // Load with a last contract that already has contentType after body
            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().FirstOrDefault();
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.LastContractView);

            var methodParameters = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Protocol, clientProvider!);

            // When the last contract already had contentType after body, the new ordering is used
            Assert.AreEqual(3, methodParameters.Count);
            Assert.AreEqual("skillId", methodParameters[0].Name);
            Assert.AreEqual("content", methodParameters[1].Name);
            Assert.AreEqual("contentType", methodParameters[2].Name); // contentType after body
        }

        [Test]
        public async Task ContentTypeOrderPreservedFromLastContractViewWithNamedBody()
        {
            var contentTypeEnum = InputFactory.StringEnum("ContentTypeEnum",
                [("application/json", "application/json"), ("application/xml", "application/xml")],
                isExtensible: true);
            var contentTypeHeader = InputFactory.HeaderParameter(
                "contentType",
                contentTypeEnum,
                isRequired: true,
                isContentType: true,
                serializedName: "Content-Type");
            var bodyParam = InputFactory.BodyParameter("schemaContent", InputPrimitiveType.String, isRequired: true);
            var groupNameParam = InputFactory.PathParameter("groupName", InputPrimitiveType.String, isRequired: true);
            var pathParam = InputFactory.PathParameter("schemaName", InputPrimitiveType.String, isRequired: true);
            var methodGroupNameParam = InputFactory.MethodParameter(
                "groupName",
                InputPrimitiveType.String,
                isRequired: true,
                location: InputRequestLocation.Path);
            var methodSchemaNameParam = InputFactory.MethodParameter(
                "schemaName",
                InputPrimitiveType.String,
                isRequired: true,
                location: InputRequestLocation.Path);
            var methodContentTypeParam = InputFactory.MethodParameter(
                "contentType",
                contentTypeEnum,
                isRequired: true,
                serializedName: "Content-Type",
                location: InputRequestLocation.Header);
            var methodBodyParam = InputFactory.MethodParameter(
                "schemaContent",
                InputPrimitiveType.String,
                isRequired: true,
                location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "RegisterSchema",
                parameters: [groupNameParam, pathParam, contentTypeHeader, bodyParam]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "RegisterSchema",
                operation,
                parameters: [methodGroupNameParam, methodSchemaNameParam, methodContentTypeParam, methodBodyParam]);

            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);

            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().FirstOrDefault();
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.LastContractView);

            var methodParameters = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Protocol, clientProvider!);

            Assert.AreEqual(4, methodParameters.Count);
            Assert.AreEqual("groupName", methodParameters[0].Name);
            Assert.AreEqual("schemaName", methodParameters[1].Name);
            Assert.AreEqual("contentType", methodParameters[2].Name);
            Assert.AreEqual("content", methodParameters[3].Name);

            var convenienceMethodParameters = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Convenience, clientProvider!);

            Assert.AreEqual(4, convenienceMethodParameters.Count);
            Assert.AreEqual("groupName", convenienceMethodParameters[0].Name);
            Assert.AreEqual("schemaName", convenienceMethodParameters[1].Name);
            Assert.AreEqual("contentType", convenienceMethodParameters[2].Name);
            Assert.AreEqual("schemaContent", convenienceMethodParameters[3].Name);
        }

        [Test]
        public async Task ContentTypeAfterBodyInLastContractViewWithNamedBody()
        {
            var contentTypeEnum = InputFactory.StringEnum("ContentTypeEnum",
                [("application/json", "application/json"), ("application/xml", "application/xml")],
                isExtensible: true);
            var contentTypeHeader = InputFactory.HeaderParameter(
                "contentType",
                contentTypeEnum,
                isRequired: true,
                isContentType: true,
                serializedName: "Content-Type");
            var bodyParam = InputFactory.BodyParameter("schemaContent", InputPrimitiveType.String, isRequired: true);
            var groupNameParam = InputFactory.PathParameter("groupName", InputPrimitiveType.String, isRequired: true);
            var pathParam = InputFactory.PathParameter("schemaName", InputPrimitiveType.String, isRequired: true);
            var methodGroupNameParam = InputFactory.MethodParameter(
                "groupName",
                InputPrimitiveType.String,
                isRequired: true,
                location: InputRequestLocation.Path);
            var methodSchemaNameParam = InputFactory.MethodParameter(
                "schemaName",
                InputPrimitiveType.String,
                isRequired: true,
                location: InputRequestLocation.Path);
            var methodContentTypeParam = InputFactory.MethodParameter(
                "contentType",
                contentTypeEnum,
                isRequired: true,
                serializedName: "Content-Type",
                location: InputRequestLocation.Header);
            var methodBodyParam = InputFactory.MethodParameter(
                "schemaContent",
                InputPrimitiveType.String,
                isRequired: true,
                location: InputRequestLocation.Body);

            var operation = InputFactory.Operation(
                "RegisterSchema",
                parameters: [groupNameParam, pathParam, contentTypeHeader, bodyParam]);

            var serviceMethod = InputFactory.BasicServiceMethod(
                "RegisterSchema",
                operation,
                parameters: [methodGroupNameParam, methodSchemaNameParam, methodContentTypeParam, methodBodyParam]);

            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);

            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().FirstOrDefault();
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.LastContractView);

            var convenienceMethodParameters = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Convenience, clientProvider!);

            Assert.AreEqual(4, convenienceMethodParameters.Count);
            Assert.AreEqual("groupName", convenienceMethodParameters[0].Name);
            Assert.AreEqual("schemaName", convenienceMethodParameters[1].Name);
            Assert.AreEqual("schemaContent", convenienceMethodParameters[2].Name);
            Assert.AreEqual("contentType", convenienceMethodParameters[3].Name);
        }

        [TestCase("content")]
        [TestCase("schemaContent")]
        public void ContentTypeOrderWithoutLastContractDoesNotDependOnBodyName(string bodyName)
        {
            var contentTypeEnum = InputFactory.StringEnum("ContentTypeEnum",
                [("application/json", "application/json"), ("application/xml", "application/xml")],
                isExtensible: true);
            var contentTypeHeader = InputFactory.HeaderParameter(
                "contentType",
                contentTypeEnum,
                isRequired: true,
                isContentType: true,
                serializedName: "Content-Type");
            var bodyParam = InputFactory.BodyParameter(bodyName, InputPrimitiveType.String, isRequired: true);
            var methodContentTypeParam = InputFactory.MethodParameter(
                "contentType",
                contentTypeEnum,
                isRequired: true,
                serializedName: "Content-Type",
                location: InputRequestLocation.Header);
            var methodBodyParam = InputFactory.MethodParameter(
                bodyName,
                InputPrimitiveType.String,
                isRequired: true,
                location: InputRequestLocation.Body);
            var operation = InputFactory.Operation("Upload", parameters: [contentTypeHeader, bodyParam]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Upload",
                operation,
                parameters: [methodContentTypeParam, methodBodyParam]);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var generator = MockHelpers.LoadMockGenerator(clients: () => [client]);
            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().Single();

            var methodParameters = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Convenience, clientProvider);

            Assert.AreEqual(bodyName, methodParameters[0].Name);
            Assert.AreEqual("contentType", methodParameters[1].Name);
        }

        [Test]
        public void ContentTypeOrderUsesBodyMetadataWhenLastContractHasMultipleBinaryDataParameters()
        {
            var checksumParam = InputFactory.MethodParameter(
                "checksum",
                InputPrimitiveType.Base64,
                isRequired: true,
                location: InputRequestLocation.Query);
            var contentTypeParam = InputFactory.MethodParameter(
                "contentType",
                InputPrimitiveType.String,
                isRequired: true,
                serializedName: "Content-Type",
                location: InputRequestLocation.Header);
            var payloadParam = InputFactory.MethodParameter(
                "payload",
                InputPrimitiveType.Base64,
                isRequired: true,
                location: InputRequestLocation.Body);
            var operation = InputFactory.Operation(
                "Upload",
                parameters: [
                    InputFactory.QueryParameter("checksum", InputPrimitiveType.Base64, isRequired: true),
                    InputFactory.HeaderParameter("Content-Type", InputPrimitiveType.String, isRequired: true, isContentType: true),
                    InputFactory.BodyParameter("payload", InputPrimitiveType.Base64, isRequired: true)
                ]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "Upload",
                operation,
                parameters: [checksumParam, contentTypeParam, payloadParam]);
            var lastContractView = new LastContractTestTypeProvider();
            lastContractView.Update(methods:
            [
                new MethodProvider(
                    new MethodSignature(
                        "Upload",
                        null,
                        MethodSignatureModifiers.Public,
                        null,
                        null,
                        [
                            new ParameterProvider("checksum", $"", typeof(BinaryData)),
                            new ParameterProvider("contentType", $"", typeof(string)),
                            new ParameterProvider("payload", $"", typeof(BinaryData))
                        ]),
                    MethodBodyStatement.Empty,
                    lastContractView)
            ]);
            var provider = new LastContractTestTypeProvider(lastContractView);
            var method = typeof(RestClientProvider).GetMethod("HasContentTypeBeforeBodyInLastContract", BindingFlags.NonPublic | BindingFlags.Static)!;

            var shouldPreserveOrder = (bool)method.Invoke(null, [serviceMethod, provider])!;

            Assert.IsTrue(shouldPreserveOrder);
        }

        [Test]
        public async Task ParameterNamePreservedFromLastContractView()
        {
            // A non-paging, non-special parameter that the generator renames from "oldParam" to
            // "newParam". The previously-published contract (TestData/.../TestClient.cs) declares
            // the parameter as "oldParam", so backcompat should restore that name.
            var queryParam = InputFactory.QueryParameter("oldParam", InputPrimitiveType.String, isRequired: true);
            queryParam.Update(name: "newParam");
            Assert.AreEqual("newParam", queryParam.Name);
            Assert.AreEqual("oldParam", queryParam.OriginalName);

            var operation = InputFactory.Operation("GetSomething", parameters: [queryParam]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetSomething", operation);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);

            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().FirstOrDefault();
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.LastContractView);

            var protocolParams = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Protocol, clientProvider!);

            Assert.IsNotNull(
                protocolParams.FirstOrDefault(p => string.Equals(p.Name, "oldParam", StringComparison.Ordinal)),
                "Protocol parameter should be restored to the previously-published 'oldParam' name.");
            Assert.IsNull(
                protocolParams.FirstOrDefault(p => string.Equals(p.Name, "newParam", StringComparison.Ordinal)),
                "When 'oldParam' is preserved, the renamed 'newParam' must not appear.");
        }

        [Test]
        public async Task ExactParameterNameTakesPrecedenceOverLastContractView()
        {
            var queryParam = InputFactory.QueryParameter(
                "oldParam",
                InputPrimitiveType.String,
                isRequired: true,
                isExactName: true);
            queryParam.Update(name: "exact_param");

            var operation = InputFactory.Operation("GetSomething", parameters: [queryParam]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetSomething", operation);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);

            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    parameters: "Last"));

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().First();
            var restClientProvider = new MockClientProvider(client, clientProvider);
            var actual = new TypeProviderWriter(restClientProvider).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), actual);
        }

        [Test]
        public async Task ParameterNamePreservedFromInternalLastContractMethod()
        {
            var queryParam = InputFactory.QueryParameter("oldParam", InputPrimitiveType.String, isRequired: true);
            queryParam.Update(name: "newParam");

            var operation = InputFactory.Operation("GetSomething", parameters: [queryParam]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetSomething", operation);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);

            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().FirstOrDefault();
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.LastContractView);

            var protocolParams = RestClientProvider.GetMethodParameters(serviceMethod, ScmMethodKind.Protocol, clientProvider!);

            // Preserving a previously-published parameter name only renames an existing parameter (it never
            // adds members), so the last contract is respected regardless of the owning method's accessibility.
            Assert.IsNotNull(
                protocolParams.FirstOrDefault(p => string.Equals(p.Name, "oldParam", StringComparison.Ordinal)),
                "Parameter name should be restored from the previously-published name even on internal last-contract methods.");
            Assert.IsNull(
                protocolParams.FirstOrDefault(p => string.Equals(p.Name, "newParam", StringComparison.Ordinal)),
                "When 'oldParam' is preserved, the renamed 'newParam' must not appear.");

            var restClientProvider = new MockClientProvider(client, clientProvider!);
            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(parameters: "Generated"), file.Content);
        }

        [Test]
        public void ExactNameMethodParameterPreservedInRestClient()
        {
            var queryParam = InputFactory.QueryParameter(
                "api_key",
                InputPrimitiveType.String,
                isRequired: true,
                serializedName: "api_key",
                isExactName: true);
            var operation = InputFactory.Operation("GetSomething", parameters: [queryParam]);
            var serviceMethod = InputFactory.BasicServiceMethod("GetSomething", operation, parameters:
            [
                InputFactory.MethodParameter(
                    "api_key",
                    InputPrimitiveType.String,
                    isRequired: true,
                    location: InputRequestLocation.Query,
                    serializedName: "api_key",
                    isExactName: true)
            ]);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void HeaderParameterOptionality(bool isRequired, bool isValueType)
        {
            var testServiceMethod = InputFactory.BasicServiceMethod(
                "TestServiceMethod",
                InputFactory.Operation("TestOperation"),
                parameters:
                [
                    InputFactory.MethodParameter(
                        "header",
                        isValueType ? InputFactory.StringEnum("header", [("value", "value")]) : InputPrimitiveType.String,
                        location: InputRequestLocation.Header,
                        isRequired: isRequired),
                    InputFactory.MethodParameter(
                        "requiredParam",
                        InputPrimitiveType.String,
                        location: InputRequestLocation.Header,
                        isRequired: true)
                ]);
            var client = InputFactory.Client(
                "TestClient",
                methods: [testServiceMethod]);
            var clientProvider = new ClientProvider(client);
            Assert.IsNotNull(clientProvider);

            var parameters = RestClientProvider.GetMethodParameters(testServiceMethod, ScmMethodKind.Convenience, clientProvider!);
            Assert.IsNotNull(parameters);

            if (isRequired)
            {
                Assert.AreEqual("header", parameters[0].Name);
            }
            else
            {
                Assert.AreEqual("header", parameters[1].Name);
            }
        }

        [TestCaseSource(nameof(GetSpreadParameterModelTestCases))]
        public void TestGetSpreadParameterModel(InputParameter inputParameter)
        {
            if (inputParameter.Scope == InputParameterScope.Spread)
            {
                var model = RestClientProvider.GetSpreadParameterModel(inputParameter);
                Assert.AreEqual(_spreadModel, model);
            }
            else
            {
                // assert throws
                Assert.Throws<InvalidOperationException>(() => RestClientProvider.GetSpreadParameterModel(inputParameter));
            }
        }

        [Test]
        public void ValidateClientWithSpecialHeaders()
        {
            var clientProvider = new ClientProvider(SingleServiceMethodInputClient);
            var restClientProvider = new MockClientProvider(SingleServiceMethodInputClient, clientProvider);
            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateClientWithAcceptHeader_NoValuesDefined()
        {
            var inputServiceMethod = InputFactory.BasicServiceMethod("SingleServiceMethodInputClient",
                InputFactory.Operation("SingleServiceMethodInputClientOperation",
                    parameters:
                    [
                        InputFactory.HeaderParameter("accept", InputPrimitiveType.String, isRequired: true)
                    ],
                    responses:
                    [
                        InputFactory.OperationResponse([200])
                    ]));
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = new ClientProvider(inputClient);
            var restClientProvider = new MockClientProvider(inputClient, clientProvider);
            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateClientWithAcceptHeader_ValuesDefinedInResponse()
        {
            var inputServiceMethod = InputFactory.BasicServiceMethod("SingleServiceMethodInputClient",
                InputFactory.Operation("SingleServiceMethodInputClientOperation",
                    parameters:
                    [
                        InputFactory.HeaderParameter("accept", InputPrimitiveType.String, isRequired: true)
                    ],
                    responses:
                    [
                        InputFactory.OperationResponse([200], contentTypes: ["image/png", "image/jpeg", "image/jpeg"])
                    ]));
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = new ClientProvider(inputClient);
            var restClientProvider = new MockClientProvider(inputClient, clientProvider);
            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateClientWithAcceptHeader_ValuesDefinedAsEnum()
        {
            var acceptParameter = InputFactory.HeaderParameter(
                "accept",
                InputFactory.StringEnum("acceptEnum", [("image/png", "image/png"), ("image/jpeg", "image/jpeg")]),
                isRequired: true);
            var inputServiceMethod = InputFactory.BasicServiceMethod("SingleServiceMethodInputClient",
                InputFactory.Operation("SingleServiceMethodInputClientOperation",
                    parameters:
                    [
                        acceptParameter
                    ],
                    responses:
                    [
                        InputFactory.OperationResponse([200])
                    ]));
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = new ClientProvider(inputClient);
            var restClientProvider = new MockClientProvider(inputClient, clientProvider);
            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateClientWithAcceptHeader_ValueDefinedAsConstant()
        {
            var acceptParameter = InputFactory.HeaderParameter(
                "accept",
                InputFactory.Literal.String("image/png"),
                isRequired: true,
                scope: InputParameterScope.Constant);
            var inputServiceMethod = InputFactory.BasicServiceMethod("SingleServiceMethodInputClient",
                InputFactory.Operation("SingleServiceMethodInputClientOperation",
                    parameters:
                    [
                        acceptParameter
                    ],
                    responses:
                    [
                        InputFactory.OperationResponse([200])
                    ]));
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = new ClientProvider(inputClient);
            var restClientProvider = new MockClientProvider(inputClient, clientProvider);
            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ValidateClientWithApiVersion()
        {
            var client = InputFactory.Client(
                "TestClient",
                methods: [
                    InputFactory.BasicServiceMethod(
                    "TestServiceMethod",
                    InputFactory.Operation(
                        "OperationWithApiVersion",
                        parameters: [InputFactory.QueryParameter("apiVersion", InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Client)]
                ))]);
            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);
            var method = restClientProvider.Methods.FirstOrDefault(m => m.Signature.Name == "CreateOperationWithApiVersionRequest");
            Assert.IsNotNull(method);
            /* verify that there is no apiVersion parameter in method signature. */
            Assert.IsNull(method?.Signature.Parameters.FirstOrDefault(p => p.Name.Equals("apiVersion")));
            var bodyStatements = method?.BodyStatements as MethodBodyStatements;
            Assert.IsNotNull(bodyStatements);
            /* verify that it will use client _apiVersion field to append query parameter. */
            Assert.IsTrue(bodyStatements!.Any(s => s.ToDisplayString() == "uri.AppendQuery(\"apiVersion\", _apiVersion, true);\n"));
        }

        [TestCaseSource(nameof(ValidateApiVersionPathParameterTestCases))]
        public void ValidateClientWithApiVersionPathParameter(InputClient inputClient)
        {
            var clientProvider = new ClientProvider(inputClient);
            var restClientProvider = new MockClientProvider(inputClient, clientProvider);
            var method = restClientProvider.Methods.FirstOrDefault(m => m.Signature.Name == "CreateTestOperationRequest");
            Assert.IsNotNull(method);
            /* verify that there is no apiVersion parameter in method signature. */
            Assert.IsNull(method?.Signature.Parameters.FirstOrDefault(p => p.Name.Equals("apiVersion")));
            var bodyStatements = method?.BodyStatements as MethodBodyStatements;
            Assert.IsNotNull(bodyStatements);
            /* verify that it will use client _apiVersion field to append query parameter. */
            Assert.IsTrue(bodyStatements!.Any(s => s.ToDisplayString() == "uri.AppendPath(_apiVersion, true);\n"));
        }

        [TestCaseSource(nameof(ValidateClientResponseClassifiersTestCases))]
        public void ValidateClientResponseClassifiers(InputClient inputClient)
        {
            var restClientProvider = new ClientProvider(inputClient).RestClient;
            Dictionary<string, FieldProvider> fieldHash = restClientProvider.Fields.ToDictionary(f => f.Name);
            Dictionary<string, PropertyProvider> propertyHash = restClientProvider.Properties.ToDictionary(p => p.Name);

            foreach (var inputMethod in inputClient.Methods)
            {
                InputOperation inputOperation = inputMethod.Operation;
                List<int> expectedStatusCodes = [];
                foreach (var response in inputOperation.Responses)
                {
                    if (response.IsErrorResponse)
                    {
                        continue;
                    }

                    expectedStatusCodes.AddRange(response.StatusCodes);
                }

                Assert.IsTrue(expectedStatusCodes.Count > 0);

                var classifierNameSuffix = string.Join(string.Empty, expectedStatusCodes.OrderBy(s => s));
                Assert.IsNotEmpty(classifierNameSuffix);

                // validate fields
                Assert.IsTrue(fieldHash.ContainsKey($"_pipelineMessageClassifier{classifierNameSuffix}"));
                // validate properties
                Assert.IsTrue(propertyHash.ContainsKey($"PipelineMessageClassifier{classifierNameSuffix}"));

                // verify that the expected classifier is present in the CreateRequest method body
                var method = restClientProvider.Methods.FirstOrDefault(m => m.Signature.Name == $"CreateTestOperation{classifierNameSuffix}Request");
                Assert.IsNotNull(method);

                var bodyStatements = method?.BodyStatements as MethodBodyStatements;
                Assert.IsNotNull(bodyStatements);

                ValidateResponseClassifier(bodyStatements!, classifierNameSuffix);
            }
        }

        // This test validates that all the success status codes have their respective classifiers generated.
        [Test]
        public void ValidateAllClientResponseClassifiers()
        {
            var inputClient = InputFactory.Client(
                "TestClient",
                methods:
                [
                    InputFactory.BasicServiceMethod("204Test", OperationWith204Resp),
                    InputFactory.BasicServiceMethod("205Test", OperationWith205Resp),
                    InputFactory.BasicServiceMethod("206Test", OperationWith206Resp),
                    InputFactory.BasicServiceMethod("200Test", OperationWith200Resp),
                    InputFactory.BasicServiceMethod("202Test", OperationWith202Resp),
                    InputFactory.BasicServiceMethod("201Test", OperationWith201Resp),
                    InputFactory.BasicServiceMethod("203Test", OperationWith203Resp),
                    InputFactory.BasicServiceMethod("2000201202Test", OperationWith200201202Resp),
                    InputFactory.BasicServiceMethod("200201202DupTest", OperationWith200201202Resp_Duplicate)
                ]);
            var restClientProvider = new ClientProvider(inputClient).RestClient;
            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        // validates no duplicate properties or fields are generated for the same status codes.
        [TestCaseSource(nameof(TestResponseClassifiersDuplicationTestCases))]
        public void TestResponseClassifierDuplication(InputClient inputClient)
        {
            var restClientProvider = new ClientProvider(inputClient).RestClient;
            var classifierFields = restClientProvider.Fields.Where(f => f.Name.StartsWith("_pipelineMessageClassifier")).ToList();
            var classifierProperties = restClientProvider.Properties.Where(p => p.Name.StartsWith("PipelineMessageClassifier")).ToList();

            Assert.AreEqual(4, classifierFields.Count);
            Assert.AreEqual(4, classifierProperties.Count);

            Assert.IsTrue(classifierFields.Any(f => f.Name == "_pipelineMessageClassifier200"));
            Assert.IsTrue(classifierFields.Any(f => f.Name == "_pipelineMessageClassifier201202"));
            Assert.IsTrue(classifierFields.Any(f => f.Name == "_pipelineMessageClassifier201204"));
            Assert.IsTrue(classifierFields.Any(f => f.Name == "_pipelineMessageClassifier200201204"));

            Assert.IsTrue(classifierProperties.Any(p => p.Name == "PipelineMessageClassifier200"));
            Assert.IsTrue(classifierProperties.Any(p => p.Name == "PipelineMessageClassifier201202"));
            Assert.IsTrue(classifierProperties.Any(p => p.Name == "PipelineMessageClassifier201204"));
            Assert.IsTrue(classifierProperties.Any(p => p.Name == "PipelineMessageClassifier200201204"));
        }

        [Test]
        public void ValidateGetResponseClassifiersThrowsWhenNoSuccess()
        {
            var inputOp = InputFactory.Operation(
                "TestOperation",
                responses: [new InputOperationResponse([500], null, [], true, [])]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", inputOp)]);
            Assert.IsNotNull(inputClient);

            var restClientProvider = new ClientProvider(inputClient).RestClient;
            Assert.IsNotNull(restClientProvider);

            try
            {
                var methods = restClientProvider.Methods;
            }
            catch (InvalidOperationException e)
            {
                Assert.AreEqual($"Unexpected status codes for operation {inputOp.Name}", e.Message);
                return;
            }

            Assert.Fail("Expected Exception to be thrown.");
        }

        [Test]
        public void TestBuildCreateRequestMethodWithQueryParameters()
        {
            List<string> stringEnum = ["bar"];
            List<int> intEnum = [1, 2, 3];
            List<float> floatEnum = [1.1f, 2.2f, 3.3f];
            List<double> doubleEnum = [1.1, 2.2, 3.3];
            var stringEnumValues = stringEnum.Select(a => (a, a));
            var intEnumValues = intEnum.Select(a => (a.ToString(), a));
            var floatEnumValues = floatEnum.Select(a => (a.ToString(), a));
            var doubleEnumValues = doubleEnum.Select(a => (a.ToString(), a));
            var inputStringEnum = InputFactory.StringEnum(
                "foo",
                stringEnumValues);
            var inputExtensibleStringEnum = InputFactory.StringEnum(
                "extensibleFoo",
                stringEnumValues,
                isExtensible: true);
            var inputIntEnum = InputFactory.Int32Enum(
                "intFoo",
                intEnumValues);
            var inputFloatEnum = InputFactory.Float32Enum(
                "floatFoo",
                floatEnumValues);
            var inputDoubleEnum = InputFactory.Float64Enum(
                "doubleFoo",
                doubleEnumValues);
            List<InputParameter> parameters =
            [
                InputFactory.QueryParameter("p1Explode", InputFactory.Array(InputPrimitiveType.String), isRequired: true, explode: true),
                InputFactory.QueryParameter("p1", InputFactory.Array(InputPrimitiveType.String), isRequired: true, delimiter: "|"),
                InputFactory.QueryParameter("p2Explode", InputFactory.Array(InputPrimitiveType.Int32), isRequired: true, explode: true),
                InputFactory.QueryParameter("p2", InputFactory.Array(InputPrimitiveType.Int32), isRequired: true, delimiter: " "),
                InputFactory.QueryParameter("optionalParam", new InputNullableType(InputPrimitiveType.String), isRequired: false, explode: false),
                InputFactory.QueryParameter("p3Explode", InputFactory.Dictionary(InputPrimitiveType.Int32), isRequired: true, explode: true),
                InputFactory.QueryParameter("p3", InputFactory.Dictionary(InputPrimitiveType.Int32), isRequired: true),
                InputFactory.QueryParameter("p4Explode", InputFactory.Array(inputStringEnum), isRequired: true, explode: true),
                InputFactory.QueryParameter("p5Explode", InputFactory.Array(inputIntEnum), isRequired: true, explode: true),
                InputFactory.QueryParameter("p6Explode", InputFactory.Dictionary(inputStringEnum), isRequired: true, explode: true),
                InputFactory.QueryParameter("p7Explode", InputFactory.Dictionary(inputIntEnum), isRequired: true, explode: true),
                InputFactory.QueryParameter("p8Explode", InputFactory.Array(inputFloatEnum), isRequired: true, explode: true),
                InputFactory.QueryParameter("p9Explode", InputFactory.Array(inputDoubleEnum), isRequired: true, explode: true),
                InputFactory.QueryParameter("p10Explode", InputFactory.Array(inputExtensibleStringEnum), isRequired: true, explode: true),
                InputFactory.QueryParameter("p11Explode", InputFactory.Dictionary(inputExtensibleStringEnum), isRequired: true, explode: true),
                InputFactory.QueryParameter("p12", inputExtensibleStringEnum, isRequired: true),
                InputFactory.QueryParameter("p13", new InputNullableType(inputExtensibleStringEnum), isRequired: false),
            ];
            var operation = InputFactory.Operation(
                "sampleOp",
                parameters: parameters);

            var client = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestBuildCreateRequestMethodWithPathParameters()
        {
            List<InputParameter> parameters =
            [
                InputFactory.PathParameter("p1", InputPrimitiveType.String, isRequired: true, serializedName: "someOtherName"),
                InputFactory.PathParameter("p2", InputFactory.Array(InputPrimitiveType.Int32), isRequired: true),
                InputFactory.PathParameter("p3", InputFactory.Dictionary(InputPrimitiveType.Int32), isRequired: true),
            ];
            var operation = InputFactory.Operation(
                "sampleOp",
                parameters: parameters,
                uri: "/{someOtherName}/{p2}/{p3}");

            var client = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        // An optional trailing path parameter must not emit a dangling separator when null.
        // e.g. "/certificates/{certificateName}/{certificateVersion}" with a null version
        // should produce "/certificates/{name}", not "/certificates/{name}/".
        [Test]
        public void TestBuildCreateRequestMethodWithOptionalPathParameter()
        {
            List<InputParameter> parameters =
            [
                InputFactory.PathParameter("certificateName", InputPrimitiveType.String, isRequired: true),
                InputFactory.PathParameter("certificateVersion", InputPrimitiveType.String, isRequired: false),
            ];
            var operation = InputFactory.Operation(
                "getCertificate",
                parameters: parameters,
                uri: "/certificates/{certificateName}/{certificateVersion}");

            var client = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestBuildCreateRequestMethodWithQueryInPath()
        {
            List<InputParameter> parameters =
            [
                InputFactory.QueryParameter("copyid", InputPrimitiveType.String, isRequired: true),
            ];
            var operation = InputFactory.Operation(
                "abortCopyFromUrl",
                parameters: parameters,
                path: "?comp=copy",
                httpMethod: "PUT");

            var client = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestBuildCreateRequestMethodWithSlashQueryInPath()
        {
            List<InputParameter> parameters =
            [
                InputFactory.QueryParameter("copyid", InputPrimitiveType.String, isRequired: true),
            ];
            var operation = InputFactory.Operation(
                "abortCopyFromUrl",
                parameters: parameters,
                path: "/?comp=copy",
                httpMethod: "PUT");

            var client = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestBuildCreateRequestMethodWithMixedPathAndQueryInPath()
        {
            List<InputParameter> parameters =
            [
                InputFactory.PathParameter("p1", InputPrimitiveType.String, isRequired: true),
                InputFactory.QueryParameter("optionalParam", new InputNullableType(InputPrimitiveType.String), isRequired: false),
            ];
            var operation = InputFactory.Operation(
                "sampleOp",
                parameters: parameters,
                path: "/items/{p1}?comp=copy&restype=container",
                httpMethod: "PUT");

            var client = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void UrlNextLinkRequestDefaultsToGetForPostPagingOperation()
        {
            var operation = InputFactory.Operation("PostActionPaging", httpMethod: "POST");
            var pagingMetadata = InputFactory.NextLinkPagingMetadata(
                ["items"],
                ["nextLink"],
                InputResponseLocation.Body);
            var serviceMethod = InputFactory.PagingServiceMethod(
                "PostActionPaging",
                operation,
                pagingMetadata: pagingMetadata);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var restClient = new ClientProvider(client).RestClient;

            var createRequest = restClient.Methods.Single(m =>
                m.Signature.Name == "CreatePostActionPagingRequest");
            var createNextRequest = restClient.Methods.Single(m =>
                m.Signature.Name == "CreateNextPostActionPagingRequest");

            StringAssert.Contains(
                "Pipeline.CreateMessage(uri.ToUri(), \"POST\"",
                createRequest.BodyStatements!.ToDisplayString());
            StringAssert.Contains(
                "Pipeline.CreateMessage(uri.ToUri(), \"GET\"",
                createNextRequest.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void UrlNextLinkRequestUsesDecoratedPostVerb()
        {
            var operation = InputFactory.Operation("PostActionPaging", httpMethod: "POST");
            var pagingMetadata = InputFactory.PagingMetadata(
                ["items"],
                new InputNextLink(null, ["nextLink"], InputResponseLocation.Body, null, verb: "POST"),
                null);
            var serviceMethod = InputFactory.PagingServiceMethod(
                "PostActionPaging",
                operation,
                pagingMetadata: pagingMetadata);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var restClient = new ClientProvider(client).RestClient;

            var createNextRequest = restClient.Methods.Single(m =>
                m.Signature.Name == "CreateNextPostActionPagingRequest");

            StringAssert.Contains(
                "Pipeline.CreateMessage(uri.ToUri(), \"POST\"",
                createNextRequest.BodyStatements!.ToDisplayString());
        }

        [Test]
        public void NextLinkRequestUsesExplicitOperationMethod()
        {
            var operation = InputFactory.Operation("GetItems");
            var nextLinkOperation = InputFactory.Operation("UpdateNextPage", httpMethod: "PATCH");
            var pagingMetadata = InputFactory.PagingMetadata(
                ["items"],
                new InputNextLink(
                    nextLinkOperation,
                    ["nextLink"],
                    InputResponseLocation.Body,
                    [],
                    verb: "POST"),
                null);
            var serviceMethod = InputFactory.PagingServiceMethod(
                "GetItems",
                operation,
                pagingMetadata: pagingMetadata);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var restClient = new ClientProvider(client).RestClient;

            var createNextRequest = restClient.Methods.Single(m =>
                m.Signature.Name == "CreateNextGetItemsRequest");

            StringAssert.Contains(
                "Pipeline.CreateMessage(uri.ToUri(), \"PATCH\"",
                createNextRequest.BodyStatements!.ToDisplayString());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestBuildCreateRequestMethodWithPaging(bool acceptIsConstant)
        {
            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter("p1", InputPrimitiveType.String, isRequired: true, serializedName: "someOtherName", location: InputRequestLocation.Query),
                InputFactory.MethodParameter("p2", InputFactory.Array(InputPrimitiveType.Int32), isRequired: true, location: InputRequestLocation.Query),
                InputFactory.MethodParameter("p3", InputFactory.Dictionary(InputPrimitiveType.Int32), isRequired: true, location: InputRequestLocation.Header),
                // Accept header should be included for next link requests
                InputFactory.MethodParameter("accept", acceptIsConstant ? new InputLiteralType("Accept", "ns", InputPrimitiveType.String, "application/json") : InputPrimitiveType.String, scope: acceptIsConstant ? InputParameterScope.Constant : InputParameterScope.Method, isRequired: true, location: InputRequestLocation.Header, serializedName: "Accept", defaultValue: new InputConstant("application/json", InputPrimitiveType.String)),
            ];
            List<InputParameter> parameters =
            [
                InputFactory.QueryParameter("p1", InputPrimitiveType.String, isRequired: true, serializedName: "someOtherName"),
                InputFactory.QueryParameter("p2", InputFactory.Array(InputPrimitiveType.Int32), isRequired: true, delimiter: " "),
                InputFactory.HeaderParameter("p3", InputFactory.Dictionary(InputPrimitiveType.Int32), isRequired: true),
                // Accept header should be included for next link requests
                InputFactory.HeaderParameter("accept", acceptIsConstant ? new InputLiteralType("Accept", "ns", InputPrimitiveType.String, "application/json") : InputPrimitiveType.String, scope: acceptIsConstant ? InputParameterScope.Constant : InputParameterScope.Method, isRequired: true, serializedName: "Accept", defaultValue: new InputConstant("application/json", InputPrimitiveType.String)),
            ];
            var inputModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
            ]);
            var pagingMetadata = InputFactory.NextLinkPagingMetadata(["cats"], ["nextCat"], InputResponseLocation.Header);
            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "page",
                    properties: [InputFactory.Property("cats", InputFactory.Array(inputModel)), InputFactory.Property("nextCat", InputPrimitiveType.Url)]));
            var operation = InputFactory.Operation("getCats", responses: [response], parameters: parameters);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "getCats",
                operation,
                pagingMetadata: pagingMetadata,
                parameters: methodParameters);
            var client = InputFactory.Client(
                "TestClient",
                methods: [inputServiceMethod]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(parameters: acceptIsConstant.ToString()), file.Content);
        }

        [Test]
        public void TestNextLinkReinjectedParametersInCreateRequestMethod()
        {
            var p1 = InputFactory.QueryParameter("p1", InputPrimitiveType.String, isRequired: true, serializedName: "someOtherName");
            var p2 = InputFactory.QueryParameter("p2", InputPrimitiveType.String, isRequired: true, delimiter: " ");
            var p3 = InputFactory.HeaderParameter("p3", InputPrimitiveType.String, isRequired: true);
            List<InputParameter> parameters =
            [
                p1,
                p2,
                p3,
                // Accept header should be included for next link requests
                InputFactory.HeaderParameter("accept", new InputLiteralType("Accept", "ns", InputPrimitiveType.String, "application/json"), scope: InputParameterScope.Constant, isRequired: true, serializedName: "Accept", defaultValue: new InputConstant("application/json", InputPrimitiveType.String)),
            ];
            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter("p1", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query, serializedName: "someOtherName"),
                InputFactory.MethodParameter("p2", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query),
                InputFactory.MethodParameter("p3", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Header),
                // Accept header should be included for next link requests
                InputFactory.MethodParameter("accept", new InputLiteralType("Accept", "ns", InputPrimitiveType.String, "application/json"), scope: InputParameterScope.Constant, isRequired: true, location: InputRequestLocation.Header, serializedName: "Accept", defaultValue: new InputConstant("application/json", InputPrimitiveType.String)),
            ];
            var inputModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
            ]);
            var pagingMetadata = InputFactory.NextLinkPagingMetadata(["cats"], ["nextCat"], InputResponseLocation.Header, [p1, p2, p3]);
            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "page",
                    properties: [InputFactory.Property("cats", InputFactory.Array(inputModel)), InputFactory.Property("nextCat", InputPrimitiveType.Url)]));
            var operation = InputFactory.Operation("getCats", responses: [response], parameters: parameters);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "getCats",
                operation,
                pagingMetadata: pagingMetadata,
                parameters: methodParameters);
            var client = InputFactory.Client(
                "TestClient",
                methods: [inputServiceMethod]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NormalizedDateTimeNextLinkReinjectedParametersAreSerialized(bool includeCollision)
        {
            var dateType = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc7231,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var startTime = InputFactory.QueryParameter(
                "startTime",
                dateType,
                isRequired: true,
                serializedName: "start-time");
            var startsOn = InputFactory.QueryParameter(
                "startsOn",
                InputPrimitiveType.String,
                isRequired: true,
                serializedName: "starts-on");
            var pagingMetadata = InputFactory.NextLinkPagingMetadata(
                ["cats"],
                ["nextCat"],
                InputResponseLocation.Header,
                includeCollision ? [startTime, startsOn] : [startTime]);
            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "page",
                    properties:
                    [
                        InputFactory.Property(
                            "cats",
                            InputFactory.Array(InputPrimitiveType.String)),
                        InputFactory.Property("nextCat", InputPrimitiveType.Url)
                    ]));
            var operation = InputFactory.Operation(
                "getCats",
                responses: [response],
                parameters: [startTime, startsOn]);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "getCats",
                operation,
                pagingMetadata: pagingMetadata,
                parameters:
                [
                    InputFactory.MethodParameter(
                        "startTime",
                        dateType,
                        isRequired: true,
                        location: InputRequestLocation.Query),
                    InputFactory.MethodParameter(
                        "startsOn",
                        InputPrimitiveType.String,
                        isRequired: true,
                        location: InputRequestLocation.Query)
                ]);
            var client = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            var method = new ClientProvider(client).RestClient.Methods.Single(
                method => method.Signature.Name == "CreateNextGetCatsRequest");
            Assert.AreEqual(includeCollision ? 4 : 3, method.Signature.Parameters.Count);
            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile(parameters: includeCollision.ToString()).ReplaceLineEndings("\n"),
                writer.ToString(false));
        }

        [Test]
        public void CaseCollidingNextLinkReinjectedParametersAreSerialized()
        {
            var dateType = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc7231,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);
            var startTime = InputFactory.QueryParameter(
                "startTime",
                dateType,
                isRequired: true,
                serializedName: "start-time");
            var pascalStartTime = InputFactory.QueryParameter(
                "StartTime",
                InputPrimitiveType.String,
                isRequired: true,
                serializedName: "Start-Time");
            // Only the camel-cased parameter is reinjected into the next link request.
            var pagingMetadata = InputFactory.NextLinkPagingMetadata(
                ["cats"],
                ["nextCat"],
                InputResponseLocation.Header,
                [startTime]);
            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "page",
                    properties:
                    [
                        InputFactory.Property(
                            "cats",
                            InputFactory.Array(InputPrimitiveType.String)),
                        InputFactory.Property("nextCat", InputPrimitiveType.Url)
                    ]));
            var operation = InputFactory.Operation(
                "getCats",
                responses: [response],
                parameters: [startTime, pascalStartTime]);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "getCats",
                operation,
                pagingMetadata: pagingMetadata,
                parameters:
                [
                    InputFactory.MethodParameter(
                        "startTime",
                        dateType,
                        isRequired: true,
                        location: InputRequestLocation.Query),
                    InputFactory.MethodParameter(
                        "StartTime",
                        InputPrimitiveType.String,
                        isRequired: true,
                        location: InputRequestLocation.Query)
                ]);
            var client = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            var method = new ClientProvider(client).RestClient.Methods.Single(
                method => method.Signature.Name == "CreateNextGetCatsRequest");
            // nextPage, the reinjected startTime parameter and options.
            Assert.AreEqual(3, method.Signature.Parameters.Count);
            using var writer = new CodeWriter();
            writer.WriteMethod(method);
            Assert.AreEqual(
                Helpers.GetExpectedFromFile().ReplaceLineEndings("\n"),
                writer.ToString(false));
        }

        [Test]
        public void TestPageSizeParameterReinjectedInCreateNextRequestMethod()
        {
            var p1 = InputFactory.QueryParameter("p1", InputPrimitiveType.String, isRequired: true);
            var p2 = InputFactory.QueryParameter("p2", InputPrimitiveType.String, isRequired: true);
            var h1 = InputFactory.HeaderParameter("h1", InputPrimitiveType.String, isRequired: true);
            var maxPageSize = InputFactory.QueryParameter("maxpagesize", InputPrimitiveType.Int32, isRequired: false);
            List<InputParameter> parameters =
            [
                p1,
                p2,
                h1,
                maxPageSize,
                // Accept header should be included for next link requests
                InputFactory.HeaderParameter("accept", new InputLiteralType("Accept", "ns", InputPrimitiveType.String, "application/json"), scope: InputParameterScope.Constant, isRequired: true, serializedName: "Accept", defaultValue: new InputConstant("application/json", InputPrimitiveType.String)),
            ];
            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter("p1", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query),
                InputFactory.MethodParameter("p2", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query),
                InputFactory.MethodParameter("h1", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Header),
                InputFactory.MethodParameter("maxPageSize", InputPrimitiveType.Int32, isRequired: false, location: InputRequestLocation.Query),
                // Accept header should be included for next link requests
                InputFactory.MethodParameter("accept", new InputLiteralType("Accept", "ns", InputPrimitiveType.String, "application/json"), scope: InputParameterScope.Constant, isRequired: true, location: InputRequestLocation.Header, serializedName: "Accept", defaultValue: new InputConstant("application/json", InputPrimitiveType.String)),
            ];
            var inputModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("color", InputPrimitiveType.String, isRequired: true),
            ]);
            var pagingMetadata = new InputPagingServiceMetadata(
                ["cats"],
                new InputNextLink(null, ["nextCat"], InputResponseLocation.Header, [p1]),
                null,
                ["maxpagesize"]);
            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "page",
                    properties: [InputFactory.Property("cats", InputFactory.Array(inputModel)), InputFactory.Property("nextCat", InputPrimitiveType.Url)]));
            var operation = InputFactory.Operation("getCats", responses: [response], parameters: parameters);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "getCats",
                operation,
                pagingMetadata: pagingMetadata,
                parameters: methodParameters);
            var client = InputFactory.Client(
                "TestClient",
                methods: [inputServiceMethod]);

            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestReadOnlyParameters_FilteredFromCreateRequest()
        {
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "TestServiceMethod",
                InputFactory.Operation(
                    "TestOperation",
                    parameters:
                    [
                        // Read-only parameters are already filtered out from operation parameters
                        InputFactory.QueryParameter("normalParam", InputPrimitiveType.String, isRequired: true),
                        InputFactory.HeaderParameter("normalHeader", InputPrimitiveType.Int32, isRequired: true)
                    ]),
                parameters:
                [
                    InputFactory.MethodParameter("readOnlyParam", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query, isReadOnly: true),
                    InputFactory.MethodParameter("normalParam", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query),
                    InputFactory.MethodParameter("readOnlyHeader", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Header, isReadOnly: true),
                    InputFactory.MethodParameter("normalHeader", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Header)
                ]);

            var client = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var restClientProvider = new ClientProvider(client).RestClient;
            var method = restClientProvider.Methods.FirstOrDefault(m => m.Signature.Name.Contains("CreateTestOperationRequest"));

            Assert.IsNotNull(method);
            var parameters = method!.Signature.Parameters;

            // Verify read-only parameters are filtered out
            Assert.IsFalse(parameters.Any(p => p.Name == "readOnlyParam"));
            Assert.IsFalse(parameters.Any(p => p.Name == "readOnlyHeader"));

            // Verify normal parameters are included
            Assert.IsTrue(parameters.Any(p => p.Name == "normalParam"));
            Assert.IsTrue(parameters.Any(p => p.Name == "normalHeader"));
        }

        [Test]
        public void TestReadOnlyParameters_FilteredFromProtocolMethod()
        {
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "TestServiceMethod",
                InputFactory.Operation(
                    "TestOperation",
                    parameters:
                    [
                        // Read-only parameters are already filtered out from operation parameters
                        InputFactory.PathParameter("normalPath", InputPrimitiveType.String, isRequired: true),
                        InputFactory.BodyParameter("normalBody", InputPrimitiveType.String, isRequired: true)
                    ]),
                parameters:
                [
                    InputFactory.MethodParameter("readOnlyPath", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path, isReadOnly: true),
                    InputFactory.MethodParameter("normalPath", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path),
                    InputFactory.MethodParameter("readOnlyBody", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Body, isReadOnly: true),
                    InputFactory.MethodParameter("normalBody", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Body)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(clientProvider);

            var methodParameters = RestClientProvider.GetMethodParameters(inputServiceMethod, ScmMethodKind.Protocol, clientProvider!);

            // Verify read-only parameters are filtered out
            Assert.IsFalse(methodParameters.Any(p => p.Name == "readOnlyPath"));
            Assert.IsFalse(methodParameters.Any(p => p.Name == "readOnlyBody"));

            // Verify normal parameters are included
            Assert.IsTrue(methodParameters.Any(p => p.Name == "normalPath"));
            Assert.IsTrue(methodParameters.Any(p => p.Name == "content"));
        }

        [Test]
        public void TestReadOnlyParameters_FilteredFromConvenienceMethod()
        {
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "TestServiceMethod",
                InputFactory.Operation(
                    "TestOperation",
                    parameters:
                    [
                        // Read-only parameters are already filtered out from operation parameters
                        InputFactory.QueryParameter("normalQuery", InputPrimitiveType.String, isRequired: true),
                        InputFactory.HeaderParameter("normalHeader", InputPrimitiveType.Boolean, isRequired: false)
                    ]),
                parameters:
                [
                    InputFactory.MethodParameter("readOnlyQuery", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query, isReadOnly: true),
                    InputFactory.MethodParameter("normalQuery", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query),
                    InputFactory.MethodParameter("readOnlyHeader", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Header, isReadOnly: true),
                    InputFactory.MethodParameter("normalHeader", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Header)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(clientProvider);

            var methodParameters = RestClientProvider.GetMethodParameters(inputServiceMethod, ScmMethodKind.Convenience, clientProvider!);

            // Verify read-only parameters are filtered out
            Assert.IsFalse(methodParameters.Any(p => p.Name == "readOnlyQuery"));
            Assert.IsFalse(methodParameters.Any(p => p.Name == "readOnlyHeader"));

            // Verify normal parameters are included
            Assert.IsTrue(methodParameters.Any(p => p.Name == "normalQuery"));
            Assert.IsTrue(methodParameters.Any(p => p.Name == "normalHeader"));
        }

        [Test]
        public void TestReadOnlyParameters_WithMixedParameterTypes()
        {
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "TestServiceMethod",

                InputFactory.Operation(
                    "TestOperation",
                    parameters:
                    [
                        InputFactory.PathParameter("normalPath", InputPrimitiveType.String, isRequired: true),
                        InputFactory.QueryParameter("normalQuery", InputPrimitiveType.String, isRequired: true),
                        InputFactory.HeaderParameter("normalHeader", InputPrimitiveType.String, isRequired: false),
                        InputFactory.BodyParameter("normalBody", InputPrimitiveType.String, isRequired: true)
                    ]),
                parameters:
                [
                    InputFactory.MethodParameter("normalPath", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Path),
                    InputFactory.MethodParameter("readOnlyQuery", InputPrimitiveType.String, isRequired: true, location: InputRequestLocation.Query, isReadOnly: true),
                    InputFactory.MethodParameter("normalQuery", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Query),
                    InputFactory.MethodParameter("readOnlyHeader", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Header, isReadOnly: true),
                    InputFactory.MethodParameter("normalHeader", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Header),
                    InputFactory.MethodParameter("normalBody", InputPrimitiveType.Boolean, isRequired: false, location: InputRequestLocation.Body)
                ]);
            var inputClient = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient);
            Assert.IsNotNull(clientProvider);

            var methodParameters = RestClientProvider.GetMethodParameters(inputServiceMethod, ScmMethodKind.Convenience, clientProvider!);

            Assert.AreEqual(4, methodParameters.Count); // Only non-readonly parameters
            Assert.IsTrue(methodParameters.Any(p => p.Name == "normalPath"));
            Assert.IsTrue(methodParameters.Any(p => p.Name == "normalQuery"));
            Assert.IsTrue(methodParameters.Any(p => p.Name == "normalHeader"));
            Assert.IsTrue(methodParameters.Any(p => p.Name == "normalBody"));
            Assert.IsFalse(methodParameters.Any(p => p.Name == "readOnlyQuery"));
            Assert.IsFalse(methodParameters.Any(p => p.Name == "readOnlyHeader"));
        }

        [Test]
        public void MultiServiceCombinedClient_GeneratesExpectedRestClient()
        {
            // Setup multiservice client with multiple API version enums and operations
            List<string> serviceAVersions = ["1.0", "2.0"];
            List<string> serviceBVersions = ["3.0", "4.0"];

            var serviceAEnumValues = serviceAVersions.Select(a => (a, a));
            var serviceBEnumValues = serviceBVersions.Select(a => (a, a));

            var serviceAEnum = InputFactory.StringEnum(
                "ServiceVersionA",
                serviceAEnumValues,
                usage: InputModelTypeUsage.ApiVersionEnum,
                clientNamespace: "Sample.ServiceA");
            var serviceBEnum = InputFactory.StringEnum(
                "ServiceVersionB",
                serviceBEnumValues,
                usage: InputModelTypeUsage.ApiVersionEnum,
                clientNamespace: "Sample.ServiceB");

            InputParameter apiVersionParameter = InputFactory.QueryParameter(
                "apiVersion",
                InputPrimitiveType.String,
                isRequired: true,
                scope: InputParameterScope.Client,
                isApiVersion: true);

            // Create operations with namespace set to each service
            var serviceAOperation = InputFactory.Operation(
                "ServiceAOperation",
                parameters: [apiVersionParameter],
                ns: "Sample.ServiceA");

            var serviceBOperation = InputFactory.Operation(
                "ServiceBOperation",
                parameters: [apiVersionParameter],
                ns: "Sample.ServiceB");

            var client = InputFactory.Client(
                "TestClient",
                methods:
                [
                    InputFactory.BasicServiceMethod("ServiceAMethod", serviceAOperation),
                    InputFactory.BasicServiceMethod("ServiceBMethod", serviceBOperation)
                ],
                parameters: [apiVersionParameter],
                isMultiServiceClient: true);

            MockHelpers.LoadMockGenerator(
                apiVersions: () => [.. serviceAVersions, .. serviceBVersions],
                clients: () => [client],
                inputEnums: () => [serviceAEnum, serviceBEnum]);

            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var restClient = clientProvider!.RestClient;
            Assert.IsNotNull(restClient);

            var writer = new TypeProviderWriter(restClient);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void MultiServiceCombinedClient_WithThreeServices_GeneratesExpectedRestClient()
        {
            // Setup multiservice combined client with three different services (KeyVault, Storage, Compute)
            List<string> keyVaultVersions = ["7.4", "7.5"];
            List<string> storageVersions = ["2023-01-01", "2024-01-01"];
            List<string> computeVersions = ["2023-07-01", "2024-03-01", "2024-07-01"];

            var keyVaultEnumValues = keyVaultVersions.Select(a => (a, a));
            var storageEnumValues = storageVersions.Select(a => (a, a));
            var computeEnumValues = computeVersions.Select(a => (a, a));

            var keyVaultEnum = InputFactory.StringEnum(
                "KeyVaultVersion",
                keyVaultEnumValues,
                usage: InputModelTypeUsage.ApiVersionEnum,
                clientNamespace: "Sample.KeyVault");
            var storageEnum = InputFactory.StringEnum(
                "StorageVersion",
                storageEnumValues,
                usage: InputModelTypeUsage.ApiVersionEnum,
                clientNamespace: "Sample.Storage");
            var computeEnum = InputFactory.StringEnum(
                "ComputeVersion",
                computeEnumValues,
                usage: InputModelTypeUsage.ApiVersionEnum,
                clientNamespace: "Sample.Compute");

            InputParameter apiVersionParameter = InputFactory.QueryParameter(
                "apiVersion",
                InputPrimitiveType.String,
                isRequired: true,
                scope: InputParameterScope.Client,
                isApiVersion: true);

            // Create operations with namespace set to each service
            var keyVaultOperation = InputFactory.Operation(
                "KeyVaultOperation",
                parameters: [apiVersionParameter],
                ns: "Sample.KeyVault");

            var storageOperation = InputFactory.Operation(
                "StorageOperation",
                parameters: [apiVersionParameter],
                ns: "Sample.Storage");

            var computeOperation = InputFactory.Operation(
                "ComputeOperation",
                parameters: [apiVersionParameter],
                ns: "Sample.Compute");

            var client = InputFactory.Client(
                "TestClient",
                methods:
                [
                    InputFactory.BasicServiceMethod("KeyVaultMethod", keyVaultOperation),
                    InputFactory.BasicServiceMethod("StorageMethod", storageOperation),
                    InputFactory.BasicServiceMethod("ComputeMethod", computeOperation)
                ],
                parameters: [apiVersionParameter],
                isMultiServiceClient: true);

            MockHelpers.LoadMockGenerator(
                apiVersions: () => [.. keyVaultVersions, .. storageVersions, .. computeVersions],
                clients: () => [client],
                inputEnums: () => [keyVaultEnum, storageEnum, computeEnum]);

            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var restClient = clientProvider!.RestClient;
            Assert.IsNotNull(restClient);

            var writer = new TypeProviderWriter(restClient);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestCollectionHeaderPrefix_UsesAddWithPrefixCall(bool hasPrefix)
        {
            var metadataHeaderParam = hasPrefix
                ? InputFactory.HeaderParameter(
                    "metadata",
                    InputFactory.Dictionary(InputPrimitiveType.String),
                    isRequired: true,
                    serializedName: "x-ms-meta",
                    collectionHeaderPrefix: "x-ms-meta-")
                : InputFactory.HeaderParameter(
                    "metadata",
                    InputFactory.Dictionary(InputPrimitiveType.String),
                    isRequired: true,
                    serializedName: "x-ms-meta");
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "TestServiceMethod",
                InputFactory.Operation(
                    "TestOperation",
                    parameters: [metadataHeaderParam]),
                parameters:
                [
                    InputFactory.MethodParameter("metadata", InputFactory.Dictionary(InputPrimitiveType.String), isRequired: true, location: InputRequestLocation.Header)
                ]);

            var client = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(parameters: hasPrefix.ToString()), file.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestCollectionHeaderPrefix_AddsHelperRequiredByRequestApi(bool useDefaultRequestApi)
        {
            if (!useDefaultRequestApi)
            {
                MockHelpers.LoadMockGenerator(httpRequestApi: TestHttpRequestApi.Instance);
            }

            var metadataHeaderParam = InputFactory.HeaderParameter(
                "metadata",
                InputFactory.Dictionary(InputPrimitiveType.String),
                isRequired: true,
                serializedName: "x-ms-meta",
                collectionHeaderPrefix: "x-ms-meta-");
            var inputServiceMethod = InputFactory.BasicServiceMethod(
                "TestServiceMethod",
                InputFactory.Operation(
                    "TestOperation",
                    parameters: [metadataHeaderParam]),
                parameters:
                [
                    InputFactory.MethodParameter(
                        "metadata",
                        InputFactory.Dictionary(InputPrimitiveType.String),
                        isRequired: true,
                        location: InputRequestLocation.Header)
                ]);
            var restClient = new ClientProvider(
                InputFactory.Client("TestClient", methods: [inputServiceMethod])).RestClient;

            Assert.AreEqual(
                useDefaultRequestApi,
                restClient.HelperDependencyTypes.Contains(
                    ScmCodeModelGenerator.Instance.PipelineRequestHeadersExtensionsDefinition.Type));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NormalizedDateParameterIsSerializedInCreateRequestMethod(bool isRequired)
        {
            var dateType = CreateRfc7231DateType();
            var operation = InputFactory.Operation(
                "GetThing",
                parameters:
                [
                    InputFactory.HeaderParameter(
                        "requestDate",
                        dateType,
                        isRequired: isRequired,
                        serializedName: "ocp-date")
                ]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetThing",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter(
                        "requestDate",
                        dateType,
                        isRequired: isRequired,
                        serializedName: "ocp-date",
                        location: InputRequestLocation.Header)
                ]);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var restClient = new ClientProvider(client).RestClient;

            var file = new TypeProviderWriter(restClient).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(parameters: isRequired.ToString()), file.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NormalizedDateQueryParameterIsSerializedInCreateRequestMethod(bool isRequired)
        {
            var dateType = CreateRfc7231DateType();
            var operation = InputFactory.Operation(
                "GetThing",
                parameters:
                [
                    InputFactory.QueryParameter(
                        "requestDate",
                        dateType,
                        isRequired: isRequired,
                        serializedName: "request-date")
                ]);
            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetThing",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter(
                        "requestDate",
                        dateType,
                        isRequired: isRequired,
                        serializedName: "request-date",
                        location: InputRequestLocation.Query)
                ]);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var restClient = new ClientProvider(client).RestClient;

            var file = new TypeProviderWriter(restClient).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(parameters: isRequired.ToString()), file.Content);
        }

        [Test]
        public void NormalizedDatePathParameterIsSerializedInCreateRequestMethod()
        {
            var dateType = CreateRfc7231DateType();
            var operation = InputFactory.Operation(
                "GetThing",
                parameters:
                [
                    InputFactory.PathParameter(
                        "requestDate",
                        dateType,
                        isRequired: true)
                ],
                path: "/things/{requestDate}");
            var serviceMethod = InputFactory.BasicServiceMethod(
                "GetThing",
                operation,
                parameters:
                [
                    InputFactory.MethodParameter(
                        "requestDate",
                        dateType,
                        isRequired: true,
                        location: InputRequestLocation.Path)
                ]);
            var client = InputFactory.Client("TestClient", methods: [serviceMethod]);
            var restClient = new ClientProvider(client).RestClient;

            var file = new TypeProviderWriter(restClient).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NormalizedDateClientParameterIsSerializedInCreateRequestMethod(bool isRequired)
        {
            var dateType = CreateRfc7231DateType();
            var operationParameter = InputFactory.QueryParameter(
                "requestDate",
                dateType,
                isRequired: isRequired,
                serializedName: "request-date",
                scope: InputParameterScope.Client);
            var clientParameter = InputFactory.MethodParameter(
                "clientDate",
                dateType,
                isRequired: isRequired,
                serializedName: "request-date",
                location: InputRequestLocation.Query,
                scope: InputParameterScope.Client,
                paramAlias: "requestDate");
            var operation = InputFactory.Operation(
                "GetThing",
                parameters: [operationParameter]);
            var client = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("GetThing", operation)],
                parameters: [clientParameter]);
            var restClient = new ClientProvider(client).RestClient;

            var file = new TypeProviderWriter(restClient).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(parameters: isRequired.ToString()), file.Content);
        }

        [TestCase("{project_endpoint}")]
        [TestCase("https://{project_endpoint}")]
        [TestCase("http://{project_endpoint}")]
        public void RenamedEndpointUsesTemplateName(string template)
        {
            InputEndpointParameter endpoint = InputFactory.EndpointParameter(
                "endpoint",
                InputPrimitiveType.Url,
                isRequired: true,
                serializedName: "project_endpoint",
                serverUrlTemplate: template,
                isEndpoint: true);

            InputOperation operation = InputFactory.Operation(
                "Ping", uri: template, path: "/ping");
            InputClient client = InputFactory.Client(
                "TestClient",
                parameters: [endpoint],
                methods: [InputFactory.BasicServiceMethod("Ping", operation)]);

            ClientProvider provider = new(client);

            Assert.AreEqual("{project_endpoint}", provider.EndpointParameterName);
            string actual = new TypeProviderWriter(provider.RestClient).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile(), actual);
        }

        private static InputDateTimeType CreateRfc7231DateType() => new(
            DateTimeKnownEncoding.Rfc7231,
            "utcDateTime",
            "TypeSpec.utcDateTime",
            InputPrimitiveType.String);

        private static void ValidateResponseClassifier(MethodBodyStatements bodyStatements, string parsedStatusCodes)
        {
            var classifier = $"PipelineMessageClassifier{parsedStatusCodes}";

            Assert.IsTrue(bodyStatements.Statements.Any(s => s.ToDisplayString().Contains(classifier)));
        }

        private readonly static InputServiceMethod BasicServiceMethod = InputFactory.BasicServiceMethod(
            "CreateMessage",
            InputFactory.Operation(
                "CreateMessage",
                parameters:
                [
                    InputFactory.HeaderParameter(
                        "repeatabilityFirstSent",
                        new InputDateTimeType(DateTimeKnownEncoding.Rfc7231, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String),
                        serializedName: "repeatability-first-sent",
                        isRequired: false),
                    InputFactory.HeaderParameter(
                        "repeatabilityRequestId",
                        InputPrimitiveType.String,
                        serializedName: "repeatability-request-ID",
                        isRequired: false),
                    InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
                ]),
            parameters:
            [
                InputFactory.MethodParameter(
                    "repeatabilityFirstSent",
                    new InputDateTimeType(DateTimeKnownEncoding.Rfc7231, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String),
                    serializedName: "repeatability-first-sent",
                    location: InputRequestLocation.Header,
                    isRequired: false),
                InputFactory.MethodParameter(
                    "repeatabilityRequestId",
                    InputPrimitiveType.String,
                    serializedName: "repeatability-request-ID",
                    location: InputRequestLocation.Header,
                    isRequired: false),
                InputFactory.MethodParameter("message", InputPrimitiveType.Boolean, isRequired: true, location: InputRequestLocation.Body)
            ]);

        private static readonly InputOperation OperationWith200Resp = InputFactory.Operation(
            "TestOperation200",
            parameters:
            [
                InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
            ],
            responses: [InputFactory.OperationResponse([200])]);
        private static readonly InputOperation OperationWith200201202Resp = InputFactory.Operation(
           "TestOperation200201202",
           parameters:
           [
               InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
           ],
           responses: [InputFactory.OperationResponse([201, 200, 202])]);
        private static readonly InputOperation OperationWith200201202Resp_Duplicate = InputFactory.Operation(
          "DuplicateTestOperation200201202",
          parameters:
          [
              InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
          ],
          responses: [InputFactory.OperationResponse([201, 200, 202])]);

        private static readonly InputOperation OperationWith201Resp = InputFactory.Operation(
            "TestOperation201",
            parameters:
            [
                InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
            ],
            responses: [InputFactory.OperationResponse([201])]);

        private static readonly InputOperation OperationWith202Resp = InputFactory.Operation(
            "TestOperation202",
            parameters:
            [
                InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
            ],
            responses: [InputFactory.OperationResponse([202])]);

        private static readonly InputOperation OperationWith203Resp = InputFactory.Operation(
            "TestOperation203",
            parameters:
            [
                InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
            ],
            responses: [InputFactory.OperationResponse([203])]);

        private static readonly InputOperation OperationWith204Resp = InputFactory.Operation(
            "TestOperation204",
            parameters:
            [
                InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
            ],
            responses: [InputFactory.OperationResponse([204])]);

        private static readonly InputOperation OperationWith205Resp = InputFactory.Operation(
            "TestOperation205",
            parameters:
            [
                InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
            ],
            responses: [InputFactory.OperationResponse([205])]);

        private static readonly InputOperation OperationWith206Resp = InputFactory.Operation(
            "TestOperation206",
            parameters:
            [
                InputFactory.BodyParameter("message", InputPrimitiveType.Boolean, isRequired: true)
            ],
            responses: [InputFactory.OperationResponse([206])]);

        private readonly static InputServiceMethod ServiceMethodWithSpreadParam = InputFactory.BasicServiceMethod(
            "CreateMessageWithSpread",
            InputFactory.Operation(
                "CreateMessageWithSpread",
                parameters:
                [
                    InputFactory.BodyParameter(
                        "spread",
                        _spreadModel,
                        isRequired: true,
                        scope: InputParameterScope.Spread),
                    InputFactory.PathParameter(
                        "p2",
                        InputPrimitiveType.Boolean,
                        isRequired: true,
                        scope: InputParameterScope.Method)
                ]),
            parameters:
            [
                InputFactory.MethodParameter("p1", InputPrimitiveType.String, isRequired: true),
                InputFactory.MethodParameter("optionalProp1", InputPrimitiveType.String, isRequired: false),
                InputFactory.MethodParameter("optionalProp2", InputFactory.Array(InputPrimitiveType.String), isRequired: false)
            ]);

        private static readonly InputServiceMethod ServiceMethodWithMixedParamOrdering = InputFactory.BasicServiceMethod(
            "TestServiceMethod",
            InputFactory.Operation("TestOperation"),
            parameters:
            [
                // require query param
                InputFactory.MethodParameter(
                    "requiredQuery",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Query,
                    isRequired: true,
                    scope: InputParameterScope.Method),
                // optional query param
                InputFactory.MethodParameter(
                    "optionalQuery",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Query,
                    isRequired: false,
                    scope: InputParameterScope.Method),
                // required path param
                InputFactory.MethodParameter(
                    "requiredPath",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Path,
                    isRequired: true,
                    scope: InputParameterScope.Method),
                // required header param
                InputFactory.MethodParameter(
                    "requiredHeader",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Header,
                    isRequired: true,
                    scope: InputParameterScope.Method),
                // optional header param
                InputFactory.MethodParameter(
                    "optionalHeader",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Header,
                    isRequired: false,
                    scope: InputParameterScope.Method),
                // content type param
                InputFactory.MethodParameter(
                    "optionalContentType",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Header,
                    scope: InputParameterScope.Method),
                // body param
                InputFactory.MethodParameter(
                    "body",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Body,
                    isRequired: true,
                    scope: InputParameterScope.Method)
            ]);

        private static readonly InputServiceMethod ServiceMethodWithOnlyPathParams = InputFactory.BasicServiceMethod(
            "TestServiceMethod",
            InputFactory.Operation("TestOperation"),
            parameters:
            [
                InputFactory.MethodParameter(
                    "c",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Path,
                    isRequired: true,
                    scope: InputParameterScope.Method),
                InputFactory.MethodParameter(
                    "a",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Path,
                    isRequired: true,
                    scope: InputParameterScope.Method),
                InputFactory.MethodParameter(
                    "b",
                    InputPrimitiveType.String,
                    location: InputRequestLocation.Path,
                    isRequired: true,
                    scope: InputParameterScope.Method)
            ]);

        private readonly static InputClient SingleServiceMethodInputClient = InputFactory.Client("TestClient", methods: [BasicServiceMethod]);

        private static IEnumerable<TestCaseData> DefaultCSharpMethodCollectionTestCases =>
        [
            new TestCaseData(BasicServiceMethod)
        ];

        private static IEnumerable<TestCaseData> GetMethodParametersTestCases =>
        [
            new TestCaseData(ServiceMethodWithSpreadParam),
            new TestCaseData(BasicServiceMethod),
            new TestCaseData(ServiceMethodWithMixedParamOrdering)
        ];

        private static IEnumerable<TestCaseData> ValidateClientResponseClassifiersTestCases =>
        [
            new TestCaseData(InputFactory.Client("TestClient", methods :[InputFactory.BasicServiceMethod("Test", OperationWith200Resp)])),
            new TestCaseData(InputFactory.Client("TestClient", methods :[InputFactory.BasicServiceMethod("Test", OperationWith200201202Resp)])),
            new TestCaseData(InputFactory.Client("TestClient", methods :[InputFactory.BasicServiceMethod("Test", OperationWith201Resp)])),
            new TestCaseData(InputFactory.Client("TestClient", methods :[InputFactory.BasicServiceMethod("Test", OperationWith202Resp)])),
            new TestCaseData(InputFactory.Client("TestClient", methods :[InputFactory.BasicServiceMethod("Test", OperationWith203Resp)])),
            new TestCaseData(InputFactory.Client("TestClient", methods :[InputFactory.BasicServiceMethod("Test", OperationWith204Resp)])),
            new TestCaseData(InputFactory.Client("TestClient", methods :[InputFactory.BasicServiceMethod("Test", OperationWith205Resp)])),
            new TestCaseData(InputFactory.Client("TestClient", methods :[InputFactory.BasicServiceMethod("Test", OperationWith206Resp)])),
            new TestCaseData(InputFactory.Client(
                "TestClient",
                methods:
                [
                    InputFactory.BasicServiceMethod("Test203", OperationWith203Resp),
                    InputFactory.BasicServiceMethod("Test200", OperationWith200Resp),
                    InputFactory.BasicServiceMethod("Test202", OperationWith202Resp)
                ]))
        ];

        private static IEnumerable<TestCaseData> TestResponseClassifiersDuplicationTestCases =>
        [
            new TestCaseData(InputFactory.Client("TestClient", methods:
            [
                // _pipelineMessageClassifier200
                InputFactory.BasicServiceMethod("Test200", InputFactory.Operation("TestOperation200",
                    responses: [InputFactory.OperationResponse([200])])),
                InputFactory.BasicServiceMethod("Test200_1", InputFactory.Operation("TestOperation200_1",
                    responses: [InputFactory.OperationResponse([200])])),
                // _pipelineMessageClassifier201202
                InputFactory.BasicServiceMethod("Test202201",  InputFactory.Operation("TestOperation202201",
                    responses: [InputFactory.OperationResponse([201, 202])])),
                InputFactory.BasicServiceMethod("Test202201_1", InputFactory.Operation("TestOperation202201_1",
                    responses: [InputFactory.OperationResponse([201, 202])])),
                InputFactory.BasicServiceMethod("Test202_201", InputFactory.Operation("TestOperation202_201",
                    responses: [InputFactory.OperationResponse([202]), InputFactory.OperationResponse([201])])),
                InputFactory.BasicServiceMethod("Test202_201_1", InputFactory.Operation("TestOperation202_201_1",
                    responses: [InputFactory.OperationResponse([202]), InputFactory.OperationResponse([201])])),
                // _pipelineMessageClassifier201204
                InputFactory.BasicServiceMethod("Test204_201", InputFactory.Operation("TestOperation204_201",
                    responses: [InputFactory.OperationResponse([204]), InputFactory.OperationResponse([201])])),
                InputFactory.BasicServiceMethod("Test204_201_1", InputFactory.Operation("TestOperation204_201_1",
                    responses: [InputFactory.OperationResponse([201]), InputFactory.OperationResponse([204])])),
                // _pipelineMessageClassifier200202204
                InputFactory.BasicServiceMethod("Test200_201_204", InputFactory.Operation("TestOperation200_201_204",
                    responses: [InputFactory.OperationResponse([204]), InputFactory.OperationResponse([201]), InputFactory.OperationResponse([200])])),
            ]))
        ];

        private static IEnumerable<TestCaseData> GetSpreadParameterModelTestCases =>
        [
            // spread param
            new TestCaseData(InputFactory.BodyParameter("spread", _spreadModel, scope: InputParameterScope.Spread, isRequired: true)),
            // non spread param
            new TestCaseData(InputFactory.BodyParameter("p1", InputPrimitiveType.Boolean, isRequired : true, scope : InputParameterScope.Method))

        ];

        private class MockClientProvider : RestClientProvider
        {
            public MockClientProvider(InputClient inputClient, ClientProvider clientProvider) : base(inputClient, clientProvider) { }

            protected override ScmMethodProvider[] BuildMethods()
            {
                return [.. base.BuildMethods()];
            }

            protected override FieldProvider[] BuildFields() => [];
            protected internal override ConstructorProvider[] BuildConstructors() => [];
            protected override PropertyProvider[] BuildProperties() => [];

            protected override TypeProvider[] BuildNestedTypes() => [];
        }

        private class LastContractTestTypeProvider : TypeProvider
        {
            private readonly MethodProvider[] _methods;
            private readonly TypeProvider? _lastContractView;

            public LastContractTestTypeProvider(params MethodProvider[] methods)
            {
                _methods = methods;
            }

            public LastContractTestTypeProvider(TypeProvider lastContractView)
            {
                _methods = [];
                _lastContractView = lastContractView;
            }

            protected override string BuildName() => "TestClient";
            protected override string BuildNamespace() => "Sample";
            protected override string BuildRelativeFilePath() => "TestClient.cs";
            protected internal override MethodProvider[] BuildMethods() => _methods;
            private protected override TypeProvider? BuildLastContractView(string? generatedTypeName = default, string? generatedTypeNamespace = default) => _lastContractView;
        }

        private static IEnumerable<TestCaseData> ValidateApiVersionPathParameterTestCases()
        {
            InputMethodParameter endpointParameter = InputFactory.MethodParameter(
                "endpoint",
                InputPrimitiveType.String,
                location: InputRequestLocation.Uri,
                isRequired: true,
                scope: InputParameterScope.Client,
                isApiVersion: false);

            InputMethodParameter stringApiVersionParameter = InputFactory.MethodParameter(
                "apiVersion",
                InputPrimitiveType.String,
                location: InputRequestLocation.Uri,
                isRequired: true,
                scope: InputParameterScope.Client,
                isApiVersion: true);

            InputMethodParameter pascalCaseApiVersionParameter = InputFactory.MethodParameter(
                "ApiVersion",
                InputPrimitiveType.String,
                location: InputRequestLocation.Uri,
                isRequired: true,
                scope: InputParameterScope.Client,
                isApiVersion: true);

            InputMethodParameter enumApiVersionParameter = InputFactory.MethodParameter(
                "apiVersion",
                InputFactory.StringEnum(
                    "InputEnum",
                    [
                        ("value1", "value1"),
                        ("value2", "value2")
                    ],
                    usage: InputModelTypeUsage.Input,
                    isExtensible: true),
                location: InputRequestLocation.Uri,
                isRequired: true,
                scope: InputParameterScope.Client,
                isApiVersion: true);

            yield return new TestCaseData(
                InputFactory.Client(
                    "TestClient",
                    methods:
                    [
                        InputFactory.BasicServiceMethod(
                            "TestServiceMethod",
                            InputFactory.Operation(
                                "TestOperation",
                                uri: "{endpoint}/{apiVersion}"))
                    ],
                    parameters: [endpointParameter, stringApiVersionParameter]));

            yield return new TestCaseData(
                InputFactory.Client(
                    "TestClient",
                    methods:
                    [
                        InputFactory.BasicServiceMethod(
                            "TestServiceMethod",
                             InputFactory.Operation(
                                "TestOperation",
                                uri: "{endpoint}/{apiVersion}"))
                    ],
                    parameters: [endpointParameter, enumApiVersionParameter]));

            yield return new TestCaseData(
                InputFactory.Client(
                    "TestClient",
                    methods:
                    [
                        InputFactory.BasicServiceMethod(
                            "TestServiceMethod",
                             InputFactory.Operation(
                                "TestOperation",
                                uri: "{endpoint}/{ApiVersion}"))
                    ],
                    parameters: [endpointParameter, stringApiVersionParameter]));

            yield return new TestCaseData(
                InputFactory.Client(
                    "TestClient",
                    methods:
                    [
                        InputFactory.BasicServiceMethod(
                            "TestServiceMethod",
                             InputFactory.Operation(
                                "TestOperation",
                                uri: "{endpoint}/{apiVersion}"))
                    ],
                    parameters: [endpointParameter, pascalCaseApiVersionParameter]));

            yield return new TestCaseData(
                InputFactory.Client(
                    "TestClient",
                    methods:
                    [
                        InputFactory.BasicServiceMethod(
                            "TestServiceMethod",
                             InputFactory.Operation(
                                "TestOperation",
                                uri: "{endpoint}/{ApiVersion}"))
                    ],
                    parameters: [endpointParameter, pascalCaseApiVersionParameter]));
        }

        [Test]
        public void TestApiVersionParameterReinjectedInCreateNextRequestMethod()
        {
            // Create API version parameter marked with IsApiVersion = true
            var apiVersionParam = InputFactory.QueryParameter("apiVersion", InputPrimitiveType.String,
                isRequired: true, serializedName: "api-version", isApiVersion: true);
            var pageSizeParam = InputFactory.QueryParameter("maxpagesize", InputPrimitiveType.Int32,
                isRequired: false, serializedName: "maxpagesize");

            List<InputParameter> parameters =
            [
                apiVersionParam,
                pageSizeParam,
            ];

            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter("apiVersion", InputPrimitiveType.String, isRequired: true,
                    location: InputRequestLocation.Query, serializedName: "api-version"),
                InputFactory.MethodParameter("maxpagesize", InputPrimitiveType.Int32, isRequired: false,
                    location: InputRequestLocation.Query, serializedName: "maxpagesize"),
            ];

            var inputModel = InputFactory.Model("Item", properties:
            [
                InputFactory.Property("id", InputPrimitiveType.String, isRequired: true),
            ]);

            var pagingMetadata = InputFactory.NextLinkPagingMetadata(["value"], ["nextLink"],
                InputResponseLocation.Body, reinjectedParameters: []);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "PagedItems",
                    properties: [
                        InputFactory.Property("value", InputFactory.Array(inputModel)),
                        InputFactory.Property("nextLink", InputPrimitiveType.Url)
                    ]));

            var operation = InputFactory.Operation("listItems", responses: [response], parameters: parameters);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "listItems",
                operation,
                pagingMetadata: pagingMetadata,
                parameters: methodParameters);

            var client = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = new ClientProvider(client);
            var restClientProvider = new MockClientProvider(client, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();

            Assert.That(file.Content, Contains.Substring("api-version"));
            Assert.That(file.Content, Contains.Substring("maxpagesize"));
        }

        [Test]
        public void ContentTypeHeaderWrappedInNullCheckWhenContentIsOptional()
        {
            var contentTypeParam = InputFactory.HeaderParameter(
                "Content-Type",
                InputFactory.Literal.String("application/json"),
                isRequired: true,
                isContentType: true,
                scope: InputParameterScope.Constant);
            var bodyParam = InputFactory.BodyParameter(
                "body",
                InputPrimitiveType.String,
                isRequired: false);
            var operation = InputFactory.Operation(
                "TestOperation",
                requestMediaTypes: ["application/json"],
                parameters: [contentTypeParam, bodyParam]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(inputClient);
            var restClientProvider = new MockClientProvider(inputClient, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ContentTypeHeaderNotWrappedInNullCheckWhenContentIsRequired()
        {
            var contentTypeParam = InputFactory.HeaderParameter(
                "Content-Type",
                InputFactory.Literal.String("application/json"),
                isRequired: true,
                isContentType: true,
                scope: InputParameterScope.Constant);
            var bodyParam = InputFactory.BodyParameter(
                "body",
                InputPrimitiveType.String,
                isRequired: true);
            var operation = InputFactory.Operation(
                "TestOperation",
                requestMediaTypes: ["application/json"],
                parameters: [contentTypeParam, bodyParam]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(inputClient);
            var restClientProvider = new MockClientProvider(inputClient, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void ContentTypeHeaderWrappedInNullCheckWhenContentTypeIsOptional()
        {
            var contentTypeParam = InputFactory.HeaderParameter(
                "Content-Type",
                InputFactory.Literal.String("application/xml"),
                isRequired: false,
                isContentType: true,
                scope: InputParameterScope.Constant);
            var bodyParam = InputFactory.BodyParameter(
                "body",
                InputPrimitiveType.String,
                isRequired: false);
            var operation = InputFactory.Operation(
                "TestOperation",
                requestMediaTypes: ["application/xml"],
                parameters: [contentTypeParam, bodyParam]);
            var inputClient = InputFactory.Client(
                "TestClient",
                methods: [InputFactory.BasicServiceMethod("Test", operation)]);

            var clientProvider = new ClientProvider(inputClient);
            var restClientProvider = new MockClientProvider(inputClient, clientProvider);

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task PageSizeParameterCasingPreservedFromLastContractView()
        {
            var pageSizeParam = InputFactory.QueryParameter("maxSizepaging", InputPrimitiveType.Int32,
                isRequired: false, serializedName: "maxSizepaging");

            List<InputParameter> parameters =
            [
                pageSizeParam,
            ];

            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter("maxSizepaging", InputPrimitiveType.Int32, isRequired: false,
                    location: InputRequestLocation.Query, serializedName: "maxSizepaging"),
            ];

            var inputModel = InputFactory.Model("Item", properties:
            [
                InputFactory.Property("id", InputPrimitiveType.String, isRequired: true),
            ]);

            var pagingMetadata = new InputPagingServiceMetadata(
                ["value"],
                new InputNextLink(null, ["nextLink"], InputResponseLocation.Body, []),
                null,
                ["maxSizepaging"]);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "PagedItems",
                    properties: [
                        InputFactory.Property("value", InputFactory.Array(inputModel)),
                        InputFactory.Property("nextLink", InputPrimitiveType.Url)
                    ]));

            var operation = InputFactory.Operation("GetItems", responses: [response], parameters: parameters);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "GetItems",
                operation,
                pagingMetadata: pagingMetadata,
                parameters: methodParameters);

            var client = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().FirstOrDefault();
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.LastContractView);

            var methodParams = RestClientProvider.GetMethodParameters(inputServiceMethod, ScmMethodKind.Convenience, clientProvider!);

            var pageSizeParameter = methodParams.FirstOrDefault(p =>
                string.Equals(p.Name, "maxsizepaging", StringComparison.Ordinal) ||
                string.Equals(p.Name, "maxSizepaging", StringComparison.Ordinal));

            Assert.IsNotNull(pageSizeParameter, "Page size parameter should be present in method parameters");
            Assert.AreEqual("maxsizepaging", pageSizeParameter!.Name,
                "Parameter name should be 'maxsizepaging' (from LastContractView), not 'maxSizepaging' (from input)");
        }

        [Test]
        public async Task PageSizeParameterUsesConstantWhenNotInLastContractView()
        {
            var pageSizeParam = InputFactory.QueryParameter("maxpagesize", InputPrimitiveType.Int32,
                isRequired: false, serializedName: "maxpagesize");

            List<InputParameter> parameters =
            [
                pageSizeParam,
            ];

            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter("maxpagesize", InputPrimitiveType.Int32, isRequired: false,
                    location: InputRequestLocation.Query, serializedName: "maxpagesize"),
            ];

            var inputModel = InputFactory.Model("Item", properties:
            [
                InputFactory.Property("id", InputPrimitiveType.String, isRequired: true),
            ]);

            var pagingMetadata = new InputPagingServiceMetadata(
                ["value"],
                new InputNextLink(null, ["nextLink"], InputResponseLocation.Body, []),
                null,
                ["maxpagesize"]);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "PagedItems",
                    properties: [
                        InputFactory.Property("value", InputFactory.Array(inputModel)),
                        InputFactory.Property("nextLink", InputPrimitiveType.Url)
                    ]));

            var operation = InputFactory.Operation("GetItems", responses: [response], parameters: parameters);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "GetItems",
                operation,
                pagingMetadata: pagingMetadata,
                parameters: methodParameters);

            var client = InputFactory.Client("TestClient", methods: [inputServiceMethod]);

            var generator = await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [client],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var clientProvider = generator.Object.OutputLibrary.TypeProviders.OfType<ClientProvider>().FirstOrDefault();
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.LastContractView);

            var methodParams = RestClientProvider.GetMethodParameters(inputServiceMethod, ScmMethodKind.Convenience, clientProvider!);

            var pageSizeParameter = methodParams.FirstOrDefault(p =>
                string.Equals(p.Name, "maxPageSize", StringComparison.Ordinal) ||
                string.Equals(p.Name, "maxpagesize", StringComparison.Ordinal));

            Assert.IsNotNull(pageSizeParameter, "Page size parameter should be present in method parameters");
            Assert.AreEqual("maxPageSize", pageSizeParameter!.Name,
                "Parameter name should be 'maxPageSize' (from constant), not 'maxpagesize' (from input)");
        }

        [Test]
        public void PageSizeParameterSerializedNameUsedInCreateRequestMethod()
        {
            var pageSizeParam = InputFactory.QueryParameter("maxpagesize", InputPrimitiveType.Int32,
                isRequired: false, serializedName: "maxpagesize");

            List<InputParameter> parameters = [pageSizeParam];

            List<InputMethodParameter> methodParameters =
            [
                InputFactory.MethodParameter("maxpagesize", InputPrimitiveType.Int32, isRequired: false,
                    location: InputRequestLocation.Query, serializedName: "maxpagesize"),
            ];

            var inputModel = InputFactory.Model("Item", properties:
            [
                InputFactory.Property("id", InputPrimitiveType.String, isRequired: true),
            ]);

            var pagingMetadata = new InputPagingServiceMetadata(
                ["value"],
                new InputNextLink(null, ["nextLink"], InputResponseLocation.Body, []),
                null,
                ["maxpagesize"]);

            var response = InputFactory.OperationResponse(
                [200],
                InputFactory.Model(
                    "PagedItems",
                    properties: [
                        InputFactory.Property("value", InputFactory.Array(inputModel)),
                        InputFactory.Property("nextLink", InputPrimitiveType.Url)
                    ]));

            var operation = InputFactory.Operation("GetItems", responses: [response], parameters: parameters);
            var inputServiceMethod = InputFactory.PagingServiceMethod(
                "GetItems",
                operation,
                pagingMetadata: pagingMetadata,
                parameters: methodParameters);

            var client = InputFactory.Client("TestClient", methods: [inputServiceMethod]);
            var clientProvider = new ClientProvider(client);
            var restClientProvider = clientProvider.RestClient;

            // Get the CreateRequest method
            var createRequestMethod = restClientProvider.Methods.FirstOrDefault(m =>
                m.Signature.Name == "CreateGetItemsRequest");

            Assert.IsNotNull(createRequestMethod, "CreateGetItemsRequest method should exist");

            // Verify the method parameter uses the corrected name
            var methodParam = createRequestMethod!.Signature.Parameters.FirstOrDefault(p =>
                string.Equals(p.Name, "maxPageSize", StringComparison.Ordinal));

            Assert.IsNotNull(methodParam, "Method parameter should use corrected name 'maxPageSize'");
            Assert.AreEqual("maxPageSize", methodParam!.Name,
                "Method signature should use 'maxPageSize' (corrected from 'maxpagesize')");

            var writer = new TypeProviderWriter(restClientProvider);
            var file = writer.Write();

            // The generated code should use the parameter name "maxPageSize" and append it to the query string
            // The serialized name "maxpagesize" should be used in uri.AppendQuery("maxpagesize", maxPageSize, true)
            Assert.IsTrue(file.Content.Contains("maxPageSize"),
                "Generated code should use corrected parameter name 'maxPageSize'");
            Assert.IsTrue(file.Content.Contains("uri.AppendQuery(\"maxpagesize\""),
                "Generated code should use the serialized name 'maxpagesize' in the query string");
        }

        private sealed record TestHttpRequestApi : HttpRequestApi
        {
            public static TestHttpRequestApi Instance { get; } = new(Empty);

            public TestHttpRequestApi(ValueExpression original)
                : base(typeof(object), original)
            {
            }

            public override Type UriBuilderType => typeof(UriBuilder);

            public override MethodBodyStatement SetHeaders(IReadOnlyList<ValueExpression> arguments)
                => Original.Invoke("SetHeaders", arguments).Terminate();

            public override MethodBodyStatement AddCollectionHeaders(ValueExpression prefix, ValueExpression headers)
                => Original.Invoke("AddCollectionHeaders", [prefix, headers]).Terminate();

            public override ValueExpression Content() => Original;

            public override ValueExpression ClientRequestId() => Original;

            public override HttpRequestApi FromExpression(ValueExpression original)
                => new TestHttpRequestApi(original);

            public override HttpRequestApi ToExpression() => this;
        }
    }
}
