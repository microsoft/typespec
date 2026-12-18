// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Reflection;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using Moq;
using Moq.Protected;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests
{
    public class InputLibraryVisitorTests
    {
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
        private Mock<ScmCodeModelGenerator> _mockGenerator;
        private Mock<ScmLibraryVisitor> _mockVisitor;
        private Mock<InputLibrary> _mockInputLibrary;
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.

        [SetUp]
        public void Setup()
        {
            _mockInputLibrary = new Mock<InputLibrary>();
            _mockInputLibrary.Setup(l => l.InputNamespace).Returns(InputFactory.Namespace("Sample"));
            _mockGenerator = MockHelpers.LoadMockGenerator(
                createInputLibrary: () => _mockInputLibrary.Object,
                createClientCore: inputClient => new ClientProvider(inputClient));
            _mockVisitor = new Mock<ScmLibraryVisitor> { CallBase = true };
        }

        [Test]
        public void SafeFlattenHookIsProtectedVirtualAndDefaultsToFalse()
        {
            var hook = typeof(ScmCodeModelGenerator).GetMethod("EnableSafeFlatten", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(hook, "Safe flattening must have a generator extension hook, not an emitter option.");
            Assert.IsTrue(hook!.IsFamily);
            Assert.IsTrue(hook.IsVirtual);
            Assert.AreEqual(typeof(bool), hook.ReturnType);
            Assert.IsEmpty(hook.GetParameters());
            Assert.IsFalse((bool)hook.Invoke(_mockGenerator.Object, null)!);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SafeFlattenPolicyUsesOnlyGeneratorHook(bool enabled)
        {
            _mockGenerator.Protected().Setup<bool>("EnableSafeFlatten").Returns(enabled);
            Assert.AreEqual(enabled, _mockGenerator.Object.IsSafeFlattenEnabled);
        }

        [Test]
        public void PreVisitsMethods()
        {
            _mockGenerator.Object.AddVisitor(_mockVisitor.Object);
            var inputModelProperty = InputFactory.Property("prop1", InputPrimitiveType.Any, isRequired: true, isReadOnly: true);
            var inputModel = InputFactory.Model("foo", access: "internal", usage: InputModelTypeUsage.Input, properties: [inputModelProperty]);

            var param = InputFactory.HeaderParameter("param", InputFactory.Literal.String("bar"), isRequired: true);
            var inputOperation = InputFactory.Operation("testOperation", parameters: [param], responses: [InputFactory.OperationResponse(bodytype: InputPrimitiveType.Any)]);
            var inputServiceMethod = InputFactory.BasicServiceMethod("test", inputOperation);
            var inputClient = InputFactory.Client("fooClient", methods: [inputServiceMethod], parameters: [param]);
            _mockInputLibrary.Setup(l => l.InputNamespace).Returns(InputFactory.Namespace(
                "Sample",
                models: [inputModel],
                clients: [inputClient]));

            var mockClientProvider = new Mock<ClientProvider>(inputClient) { CallBase = true };
            _ = mockClientProvider.Object.Methods;

            _mockVisitor.Protected().Verify<ScmMethodProviderCollection>("Visit", Times.Once(), inputServiceMethod, ItExpr.IsAny<ClientProvider>(), ItExpr.IsAny<ScmMethodProviderCollection>());
        }

        [Test]
        public void PreVisitsClients()
        {
            _mockGenerator.Object.AddVisitor(_mockVisitor.Object);

            var inputClient = InputFactory.Client("fooClient");
            _mockInputLibrary.Setup(l => l.InputNamespace).Returns(InputFactory.Namespace(
                "Sample",
                clients: [inputClient]));

            var mockOutputLibrary = new Mock<ScmOutputLibrary> { CallBase = true };
            _ = mockOutputLibrary.Object.TypeProviders;

            _mockVisitor.Protected().Verify<ClientProvider?>("Visit", Times.Once(), inputClient, ItExpr.IsAny<ClientProvider?>());
        }

        [Test]
        public void PreVisitsCreateRequestMethods()
        {
            _mockGenerator.Object.AddVisitor(_mockVisitor.Object);

            var inputOperation = InputFactory.Operation("testOperation", responses: [InputFactory.OperationResponse(bodytype: InputPrimitiveType.Any)]);
            var inputServiceMethod = InputFactory.BasicServiceMethod("test", inputOperation);
            var inputClient = InputFactory.Client("fooClient", methods: [inputServiceMethod]);
            _mockInputLibrary.Setup(l => l.InputNamespace).Returns(InputFactory.Namespace(
                "Sample",
                clients: [inputClient]));

            var clientProvider = new ClientProvider(inputClient);
            var restClient = clientProvider.RestClient;
            _ = restClient.Methods;

            _mockVisitor.Protected().Verify<ScmMethodProvider?>("VisitCreateRequestMethod", Times.Once(), inputServiceMethod, ItExpr.IsAny<RestClientProvider>(), ItExpr.IsAny<ScmMethodProvider?>());
        }

        [Test]
        public void PreVisitsCreateNextRequestMethods()
        {
            _mockGenerator.Object.AddVisitor(_mockVisitor.Object);

            var inputOperation = InputFactory.Operation("testOperation", responses: [InputFactory.OperationResponse(bodytype: InputPrimitiveType.Any)]);
            var pagingMetadata = InputFactory.NextLinkPagingMetadata(["items"], ["nextLink"], InputResponseLocation.Body);
            var inputServiceMethod = InputFactory.PagingServiceMethod("test", inputOperation, pagingMetadata: pagingMetadata);
            var inputClient = InputFactory.Client("fooClient", methods: [inputServiceMethod]);
            _mockInputLibrary.Setup(l => l.InputNamespace).Returns(InputFactory.Namespace(
                "Sample",
                clients: [inputClient]));

            var clientProvider = new ClientProvider(inputClient);
            var restClient = clientProvider.RestClient;
            _ = restClient.Methods;

            // Verified twice because it is called for CreateRequest and CreateNextRequest
            _mockVisitor.Protected().Verify<ScmMethodProvider?>("VisitCreateRequestMethod", Times.Exactly(2), inputServiceMethod, ItExpr.IsAny<RestClientProvider>(), ItExpr.IsAny<ScmMethodProvider?>());
        }
    }
}
