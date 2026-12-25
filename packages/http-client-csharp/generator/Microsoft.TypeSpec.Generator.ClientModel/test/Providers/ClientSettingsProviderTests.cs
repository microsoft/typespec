// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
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
    public class ClientSettingsProviderTests
    {
        [TestCase(false, "Settings")]
        [TestCase(true, "Options")]
        public async Task InitializationPropertiesReserveCustomMethods(bool options, string fixture)
        {
            var parameter = InputFactory.MethodParameter("sourceIoStream", InputPrimitiveType.String, isRequired: !options,
                defaultValue: options ? InputFactory.Constant.String("default") : null, scope: InputParameterScope.Client);
            var input = InputFactory.Client("TestClient", parameters: [parameter]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync(fixture));
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            TypeProvider provider = options ? client.ClientOptions! : client.ClientSettings!;

            Assert.IsTrue(provider.Properties.Any(property => property.Name == "SourceIoStream"));
            Assert.IsFalse(provider.Properties.Any(property => property.Name == "SourceIOStream"));
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public void FallbackClientNamesReserveInitializationProperties([Values(false, true)] bool options)
        {
            var parameter = InputFactory.MethodParameter(options ? "HTTPClient1Options" : "HTTPClient1Settings",
                InputPrimitiveType.String, isRequired: !options, isExactName: true,
                defaultValue: options ? InputFactory.Constant.String("default") : null, scope: InputParameterScope.Client);
            var first = InputFactory.Client("HTTPClient", parameters: [parameter]);
            var second = InputFactory.Client("HttpClient");
            MockHelpers.LoadMockGenerator(clients: () => [first, second]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(first)!;
            TypeProvider provider = options ? client.ClientOptions! : client.ClientSettings!;

            Assert.AreEqual("HTTPClient2", client.Name);
            Assert.IsFalse(provider.Properties.Any(property => property.Name == provider.Name));
            Assert.IsTrue(provider.Properties.Any(property => property.Name == parameter.Name));
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public void FactoryInitializationNamesReserveEnclosingTypes([Values(false, true)] bool options,
            [Values(false, true)] bool modelType)
        {
            var model = InputFactory.Model("Payload");
            InputType type = modelType ? model : InputPrimitiveType.String;
            var parameter = InputFactory.MethodParameter("tenant", type, isRequired: !options,
                defaultValue: options ? new InputConstant(null, type) : null, scope: InputParameterScope.Client);
            var input = InputFactory.Client("HTTPClient", parameters: [parameter]);
            MockHelpers.LoadMockGenerator(clients: () => [input], inputModels: () => modelType ? [model] : [],
                createParameterCore: value => ReferenceEquals(value, parameter)
                    ? new ParameterProvider(options ? "httpClientOptions" : "httpClientSettings", $"Custom value.",
                        ScmCodeModelGenerator.Instance.TypeFactory.CreateCSharpType(value.Type)!, inputParameter: value)
                    : new ParameterProvider(value));
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            TypeProvider provider = options ? client.ClientOptions! : client.ClientSettings!;

            Assert.IsFalse(provider.Properties.Any(property => property.Name == provider.Name));
            Assert.IsTrue(client.Name.StartsWith("HTTPClient", StringComparison.Ordinal));
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public void ClientCorrectionReservesUnchangedInitializationProperties([Values(false, true)] bool options)
        {
            var parameter = InputFactory.MethodParameter(options ? "httpClientOptions" : "httpClientSettings",
                InputPrimitiveType.String, isRequired: !options,
                defaultValue: options ? InputFactory.Constant.String("default") : null, scope: InputParameterScope.Client);
            var input = InputFactory.Client("HTTPClient", parameters: [parameter]);
            MockHelpers.LoadMockGenerator(clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            TypeProvider provider = options ? client.ClientOptions! : client.ClientSettings!;

            Assert.IsFalse(provider.Properties.Any(property => property.Name == provider.Name));
            Assert.IsTrue(client.Name.StartsWith("HTTPClient", StringComparison.Ordinal));
            Assert.IsNotEmpty(new TypeProviderWriter(provider).Write().Content);
        }

        [Test]
        public void InitializationPropertyCorrectionsReserveEnclosingType([Values(false, true)] bool options)
        {
            var inputName = options ? "sourceECDHClientOptions" : "sourceECDHClientSettings";
            var parameter = InputFactory.MethodParameter(inputName, InputPrimitiveType.String,
                isRequired: !options, defaultValue: options ? InputFactory.Constant.String("default") : null,
                scope: InputParameterScope.Client);
            var endpoint = InputFactory.EndpointParameter("endpoint", InputPrimitiveType.Url, isRequired: true);
            var input = InputFactory.Client("SourceECDiffieHellmanClient", parameters: [endpoint, parameter]);
            MockHelpers.LoadMockGenerator(clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            TypeProvider provider = options ? client.ClientOptions! : client.ClientSettings!;
            var expectedName = options ? "SourceECDHClientOptions" : "SourceECDHClientSettings";

            Assert.IsTrue(provider.Properties.Any(property => property.Name == expectedName));
            Assert.IsFalse(provider.Properties.Any(property => property.Name == provider.Name));
            var output = new TypeProviderWriter(provider).Write().Content;
            StringAssert.Contains(expectedName, output);
            if (!options)
            {
                StringAssert.Contains(expectedName, new TypeProviderWriter(client).Write().Content);
            }
        }

        [Test]
        public async Task AlreadyProjectedSettingsPreserveOriginalOwnership()
        {
            var first = InputFactory.MethodParameter("sourceIoStream", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client);
            var second = InputFactory.MethodParameter("tenant", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client);
            var endpoint = InputFactory.EndpointParameter("endpoint", InputPrimitiveType.Url, isRequired: true);
            var input = InputFactory.Client("TestClient", parameters: [endpoint, first, second]);
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [input],
                compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            var settings = client.ClientSettings!;
            var names = settings.CanonicalView.Properties.Select(property => property.Name).ToArray();

            CollectionAssert.IsSubsetOf(new[] { "SourceIoStream", "SourceIOStream" }, names);
            Assert.AreEqual(names.Length, names.Distinct().Count());
            var syntax = CSharpSyntaxTree.ParseText(new TypeProviderWriter(settings).Write().Content).GetRoot();
            var binding = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "BindCore");
            var targets = binding.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Select(assignment => assignment.Left).OfType<MemberAccessExpressionSyntax>()
                .Select(member => member.Name.Identifier.ValueText).ToArray();
            CollectionAssert.IsSubsetOf(new[] { "SourceIoStream", "SourceIOStream" }, targets);
            var clientSyntax = CSharpSyntaxTree.ParseText(new TypeProviderWriter(client).Write().Content).GetRoot();
            var constructor = clientSyntax.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .Single(declaration => declaration.ParameterList.Parameters.Any(parameter => parameter.Identifier.ValueText == "settings"));
            StringAssert.EndsWith("SourceIoStream", constructor.Initializer!.ArgumentList.Arguments[2].Expression.ToString());
            StringAssert.EndsWith("SourceIOStream", constructor.Initializer.ArgumentList.Arguments[3].Expression.ToString());
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task OptionsCorrectionsPreserveCustomFieldOwnership(bool reverseOrder)
        {
            var source = InputFactory.MethodParameter("sourceIoStream", InputPrimitiveType.String,
                defaultValue: InputFactory.Constant.String("source-default"), scope: InputParameterScope.Client);
            var tenant = InputFactory.MethodParameter("tenant", InputPrimitiveType.String,
                defaultValue: InputFactory.Constant.String("tenant-default"), scope: InputParameterScope.Client);
            var input = InputFactory.Client("TestClient", parameters: reverseOrder ? [tenant, source] : [source, tenant]);
            Compilation? customCompilation = null;
            await MockHelpers.LoadMockGeneratorAsync(clients: () => [input],
                compilation: async () => customCompilation = await Helpers.GetCompilationFromDirectoryAsync());
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            var options = client.ClientOptions!;

            CollectionAssert.AreEqual(new[] { "SourceIoStream" }, options.Properties.Select(property => property.Name));
            Assert.AreEqual("Tenant", options.CustomCodeView!.Fields.Single().OriginalName);
            Assert.AreEqual("sourceIoStream", source.Name);
            Assert.AreEqual("tenant", tenant.Name);
            var files = new TypeProvider[] { options, new ArgumentDefinition() }
                .Select(provider => new TypeProviderWriter(provider).Write()).ToArray();
            var sourceTrees = customCompilation!.SyntaxTrees.Where(tree =>
                Path.GetFileName(tree.FilePath).StartsWith("CodeGen", StringComparison.Ordinal) ||
                tree.FilePath.EndsWith("TestClientOptions.cs", StringComparison.Ordinal));
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(Microsoft.Extensions.Configuration.IConfigurationSection).Assembly.Location));
            var compilation = customCompilation.RemoveAllSyntaxTrees().WithReferences(references).AddSyntaxTrees(sourceTrees)
                .AddSyntaxTrees(files.Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name)));
            using var stream = new MemoryStream();
            var emitted = compilation.Emit(stream);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var type = Assembly.Load(stream.ToArray()).GetType("Sample.TestClientOptions")!;
            var instance = Activator.CreateInstance(type)!;
            var property = type.GetProperty("SourceIoStream")!;
            var field = type.GetField("SourceIOStream")!;
            property.SetValue(instance, "source-value");
            field.SetValue(instance, "tenant-value");
            Assert.AreEqual("source-value", property.GetValue(instance));
            Assert.AreEqual("tenant-value", field.GetValue(instance));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ProjectedSettingsPropertiesPreserveDistinctNames(bool factoryRename)
        {
            var first = InputFactory.MethodParameter("ipAddress", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client);
            var second = InputFactory.MethodParameter("tenant", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client);
            var input = InputFactory.Client("TestClient", parameters: [first, second]);
            if (factoryRename)
            {
                MockHelpers.LoadMockGenerator(clients: () => [input], createParameterCore: p =>
                {
                    var parameter = new ParameterProvider(p);
                    if (ReferenceEquals(p, second))
                    {
                        parameter.Update(name: "iPAddress");
                    }
                    return parameter;
                });
            }
            else
            {
                await MockHelpers.LoadMockGeneratorAsync(clients: () => [input],
                    compilation: () => Helpers.GetCompilationFromDirectoryAsync());
            }
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            var settings = client.ClientSettings!;
            var names = settings.CanonicalView.Properties.Select(property => property.Name).ToArray();

            CollectionAssert.IsSubsetOf(new[] { "IpAddress", "IPAddress" }, names);
            Assert.AreEqual(names.Length, names.Distinct().Count());
            var syntax = CSharpSyntaxTree.ParseText(new TypeProviderWriter(settings).Write().Content).GetRoot();
            var binding = syntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "BindCore");
            var targets = binding.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Select(assignment => assignment.Left).OfType<MemberAccessExpressionSyntax>()
                .Select(member => member.Name.Identifier.ValueText).ToArray();
            CollectionAssert.IsSubsetOf(new[] { "IpAddress", "IPAddress" }, targets);
        }

        [TestCase("sourceIpAddress", "sourceIPAddress", "SourceIPAddress", false)]
        [TestCase("targetDbName", "targetDBName", "TargetDBName", false)]
        [TestCase("guestOsType", "guestOSType", "GuestOSType", false)]
        [TestCase("ioStream", "ioStream", "IOStream", false)]
        [TestCase("HTTPClient", "httpClient", "HttpClient", false)]
        [TestCase("AESKey", "aesKey", "AesKey", false)]
        [TestCase("ECDSAKey", "ecDsaKey", "ECDsaKey", false)]
        [TestCase("ECDHKey", "ecDiffieHellmanKey", "ECDiffieHellmanKey", false)]
        [TestCase("sourceECDHKey", "sourceECDiffieHellmanKey", "SourceECDiffieHellmanKey", false)]
        [TestCase("ECDHKey", "ECDHKey", "ECDHKey", true)]
        [TestCase("resourceID", "resourceId", "ResourceId", false)]
        [TestCase("sourceIpAddress", "sourceIpAddress", "SourceIpAddress", true)]
        [TestCase("ioStream", "ioStream", "IoStream", true)]
        [TestCase("HTTPClient", "HTTPClient", "HTTPClient", true)]
        public void ClientScopedAcronymsUsePublicConstructorAndSettingsNames(
            string name, string expectedName, string propertyName, bool isExactName)
        {
            var parameter = InputFactory.MethodParameter(
                name, InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Client, isExactName: isExactName);
            var inputClient = InputFactory.Client("TestClient", parameters: [parameter]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;
            var constructors = client.Constructors.Where(constructor =>
                constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)
                && constructor.Signature.Parameters.Any(candidate => ReferenceEquals(candidate.InputParameter, parameter))).ToArray();

            Assert.IsNotEmpty(constructors);
            foreach (var constructor in constructors)
            {
                var generated = constructor.Signature.Parameters.Single(candidate =>
                    ReferenceEquals(candidate.InputParameter, parameter));
                Assert.AreEqual(isExactName ? name : expectedName, generated.Name);
                Assert.AreEqual(isExactName ? name : expectedName, generated.AsVariable().Declaration.RequestedName);
                Assert.AreEqual("_" + name.ToVariableName(), generated.Field!.Name);
                Assert.AreEqual(name, generated.WireInfo.SerializedName);
            }
            var settings = client.ClientSettings!;
            Assert.AreEqual(isExactName ? name : expectedName, settings.OtherRequiredParams.Single().Name);
            Assert.IsTrue(settings.Properties.Any(property =>
                property.Name == (isExactName ? name.ToIdentifierName() : propertyName)));
            Assert.AreEqual(name, parameter.Name);

            var syntax = CSharpSyntaxTree.ParseText(new TypeProviderWriter(client).Write().Content).GetRoot();
            var declarations = syntax.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Where(constructor =>
                constructor.Modifiers.Any(modifier => modifier.ValueText == "public") &&
                constructor.ParameterList.Parameters.Any(p => p.Identifier.ValueText == (isExactName ? name : expectedName)));
            Assert.AreEqual(constructors.Length, declarations.Count());
            var assignments = syntax.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(assignment =>
                assignment.Left.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                    .Any(identifier => identifier.Identifier.ValueText == "_" + name.ToVariableName())).ToArray();
            Assert.IsNotEmpty(assignments);
            foreach (var assignment in assignments)
            {
                Assert.AreEqual(isExactName ? name : expectedName, ((IdentifierNameSyntax)assignment.Right).Identifier.ValueText);
            }

            var settingsSyntax = CSharpSyntaxTree.ParseText(new TypeProviderWriter(settings).Write().Content).GetRoot();
            var bindingAssignments = settingsSyntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == "BindCore")
                .DescendantNodes().OfType<AssignmentExpressionSyntax>();
            Assert.IsTrue(bindingAssignments.Any(assignment =>
                assignment.Left is MemberAccessExpressionSyntax member &&
                member.Name.Identifier.ValueText == (isExactName ? name.ToIdentifierName() : propertyName)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClientScopedAcronymsNormalizeOptionsProperties(bool isExactName)
        {
            var parameter = InputFactory.MethodParameter(
                "ioStream", InputPrimitiveType.String, scope: InputParameterScope.Client,
                defaultValue: InputFactory.Constant.String("default"), isExactName: isExactName);
            var input = InputFactory.Client("TestClient", parameters: [parameter]);
            MockHelpers.LoadMockGenerator(clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;

            Assert.IsTrue(client.ClientOptions!.Properties.Any(property =>
                property.Name == (isExactName ? "IoStream" : "IOStream")));
            Assert.AreEqual("ioStream", parameter.Name);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClientScopedAcronymsKeepDistinctParametersAndSettingsProperties(bool hoistedFromOperation)
        {
            var parameters = new[]
            {
                InputFactory.MethodParameter("sourceIoStream", InputPrimitiveType.String,
                    isRequired: true, scope: InputParameterScope.Client),
                InputFactory.MethodParameter("sourceIOStream", InputPrimitiveType.String,
                    isRequired: true, scope: InputParameterScope.Client)
            };
            var operation = InputFactory.Operation("Send", parameters: parameters);
            var input = InputFactory.Client("TestClient", parameters: hoistedFromOperation ? [] : parameters,
                methods: hoistedFromOperation ? [InputFactory.BasicServiceMethod("Send", operation)] : []);
            MockHelpers.LoadMockGenerator(clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;

            foreach (var constructor in client.Constructors.Where(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) &&
                c.Signature.Parameters.Any(p => p.InputParameter != null)))
            {
                CollectionAssert.AreEqual(parameters.Select(p => p.Name),
                    constructor.Signature.Parameters.Where(p => p.InputParameter != null).Select(p => p.Name));
            }
            CollectionAssert.IsSubsetOf(new[] { "SourceIoStream", "SourceIOStream" },
                client.ClientSettings!.Properties.Select(property => property.Name));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task ClientScopedAcronymsPreservePublishedOrCustomizedNames(bool customCode, bool isExactName)
        {
            var required = InputFactory.MethodParameter(
                isExactName ? "sourceIOStream" : "sourceIoStream", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client, isExactName: isExactName);
            var optional = InputFactory.MethodParameter(
                "defaultIoStream", InputPrimitiveType.String, scope: InputParameterScope.Client,
                defaultValue: InputFactory.Constant.String("default"));
            var endpoint = InputFactory.EndpointParameter("endpoint", InputPrimitiveType.Url, isRequired: true);
            var input = InputFactory.Client("TestClient", parameters: [endpoint, required, optional]);
            await MockHelpers.LoadMockGeneratorAsync(
                clients: () => [input],
                compilation: customCode ? () => Helpers.GetCompilationFromDirectoryAsync("Custom") : null,
                lastContractCompilation: customCode ? null : () => Helpers.GetCompilationFromDirectoryAsync());
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            client.ProcessTypeForBackCompatibility();

            var constructors = client.Constructors.Concat(client.CustomCodeView?.Constructors ?? [])
                .Where(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) &&
                    c.Signature.Parameters.Any(p => p.Type.Equals(typeof(string)))).ToArray();
            Assert.IsNotEmpty(constructors);
            foreach (var constructor in constructors)
            {
                Assert.AreEqual(isExactName ? "sourceIOStream" : "sourceIoStream", constructor.Signature.Parameters.Single(p =>
                    p.Type.Equals(typeof(string))).Name);
            }
            var settingsPropertyName = customCode ? "CustomIoStream" : isExactName ? "SourceIOStream" : "SourceIoStream";
            CollectionAssert.Contains(client.ClientSettings!.CanonicalView.Properties.Select(p => p.Name), settingsPropertyName);
            CollectionAssert.Contains(client.ClientOptions!.CanonicalView.Properties.Select(p => p.Name),
                customCode ? "CustomDefaultIoStream" : "DefaultIoStream");

            var settingsSyntax = CSharpSyntaxTree.ParseText(new TypeProviderWriter(client.ClientSettings).Write().Content).GetRoot();
            Assert.IsTrue(settingsSyntax.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assignment =>
                assignment.Left is MemberAccessExpressionSyntax member &&
                member.Name.Identifier.ValueText == settingsPropertyName));
        }

        [Test]
        public void ClientScopedAcronymsRespectFactoryCustomization()
        {
            var input = InputFactory.MethodParameter("sourceIoStream", InputPrimitiveType.String,
                isRequired: true, scope: InputParameterScope.Client);
            var inputClient = InputFactory.Client("TestClient", parameters: [input]);
            MockHelpers.LoadMockGenerator(clients: () => [inputClient], createParameterCore: parameter =>
            {
                var result = new ParameterProvider(parameter);
                if (ReferenceEquals(parameter, input))
                {
                    result.Update(name: "customIoStream");
                }
                return result;
            });
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(inputClient)!;

            var constructors = client.Constructors.Where(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) &&
                c.Signature.Parameters.Any(p => ReferenceEquals(p.InputParameter, input))).ToArray();
            Assert.IsNotEmpty(constructors);
            foreach (var constructor in constructors)
            {
                var parameter = constructor.Signature.Parameters.Single(p => ReferenceEquals(p.InputParameter, input));
                Assert.AreEqual("customIoStream", parameter.Name);
                Assert.AreEqual("_sourceIoStream", parameter.Field!.Name);
            }
            CollectionAssert.Contains(client.ClientSettings!.Properties.Select(p => p.Name), "CustomIoStream");
        }

        [Test]
        public void ClientScopedAcronymsNormalizeTemplatedEndpoint()
        {
            var endpoint = InputFactory.EndpointParameter("sourceIpAddress", InputPrimitiveType.String,
                isRequired: true, serverUrlTemplate: "https://{sourceIpAddress}.test");
            var input = InputFactory.Client("TestClient", parameters: [endpoint]);
            MockHelpers.LoadMockGenerator(clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            var constructors = client.Constructors.Where(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) &&
                c.Signature.Parameters.Any(p => ReferenceEquals(p.InputParameter, endpoint))).ToArray();

            Assert.IsNotEmpty(constructors);
            foreach (var constructor in constructors)
            {
                Assert.AreEqual("sourceIPAddress", constructor.Signature.Parameters.Single(p =>
                    ReferenceEquals(p.InputParameter, endpoint)).Name);
            }
            Assert.AreEqual("SourceIPAddress", client.ClientSettings!.EndpointProperty!.Name);
            Assert.AreEqual("sourceIpAddress", endpoint.Name);
            Assert.AreEqual("https://{sourceIpAddress}.test", endpoint.ServerUrlTemplate);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ExperimentalCustomConfigurationBindingsUseContainingExperimentalContext(bool generatedModel)
        {
            var inputModel = InputFactory.Model("BindingValue", @namespace: "Sample", properties: []);
            var inputClient = InputFactory.Client("TestClient");
            Compilation? customCompilation = null;
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => generatedModel ? [inputModel] : [],
                clients: () => [inputClient],
                compilation: async () => customCompilation = await Helpers.GetCompilationFromDirectoryAsync());
            var generator = ScmCodeModelGenerator.Instance;
            if (generatedModel)
            {
                generator.TypeFactory.CreateModel(inputModel);
            }
            var client = generator.TypeFactory.CreateClient(inputClient)!;
            var settings = client.ClientSettings!;
            var options = client.ClientOptions!;
            var files = new TypeProvider[] { settings, options, new ArgumentDefinition() }
                .Select(provider => new TypeProviderWriter(provider).Write()).ToArray();
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(Microsoft.Extensions.Configuration.IConfigurationSection).Assembly.Location));
            var compilation = CSharpCompilation.Create(
                "ExperimentalCustomConfigurationBindings",
                files.Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name))
                    .Concat(customCompilation!.SyntaxTrees.Where(tree => tree.FilePath.EndsWith("CustomTypes.cs", StringComparison.Ordinal))),
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error));
            Assert.IsEmpty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString()));

            foreach (var provider in new TypeProvider[] { settings, options })
            {
                Assert.AreEqual(0, provider.DisabledFileWarnings.Count);
                var tree = compilation.SyntaxTrees.Single(tree => tree.FilePath == provider.RelativeFilePath);
                var root = tree.GetRoot();
                var creation = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Single(expression => expression.Type.ToString() == "global::Sample.BindingValue");
                MemberDeclarationSyntax bindingMethod = provider == settings
                    ? creation.Ancestors().OfType<MethodDeclarationSyntax>().Single()
                    : creation.Ancestors().OfType<ConstructorDeclarationSyntax>().Single();
                StringAssert.DoesNotContain("#pragma warning disable CUSTOM001", bindingMethod.ToFullString());
                var containingDeclaration = provider == settings
                    ? (MemberDeclarationSyntax)creation.Ancestors().OfType<ClassDeclarationSyntax>().Single()
                    : bindingMethod;
                var contextSymbol = compilation.GetSemanticModel(tree).GetDeclaredSymbol(containingDeclaration)!;
                Assert.AreEqual("SCME0002", contextSymbol.GetAttributes().Single(attribute =>
                    attribute.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.ExperimentalAttribute").ConstructorArguments[0].Value);

                // Removing the existing experimental context must expose the custom type's diagnostic.
                var withoutContext = containingDeclaration.WithAttributeLists(default);
                var unannotatedTree = tree.WithRootAndOptions(root.ReplaceNode(containingDeclaration, withoutContext), tree.Options);
                var bindingErrors = compilation.ReplaceSyntaxTree(tree, unannotatedTree).GetDiagnostics()
                    .Where(diagnostic => diagnostic.Id == "CUSTOM001" && diagnostic.Location.SourceTree == unannotatedTree).ToArray();
                var unannotatedCreation = unannotatedTree.GetRoot().DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Single(expression => expression.Type.ToString() == "global::Sample.BindingValue");
                Assert.IsTrue(bindingErrors.Any(diagnostic => unannotatedCreation.Span.Contains(diagnostic.Location.SourceSpan)));
                Assert.IsFalse(provider.Methods.SelectMany(member => member.Signature.Attributes)
                    .Concat(provider.Constructors.SelectMany(member => member.Signature.Attributes))
                    .Any(attribute => attribute.Arguments.Any(argument => argument.ToDisplayString() == Snippet.Literal("CUSTOM001").ToDisplayString())));
            }
            var settingsProperty = settings.Properties.Single(property => property.Name == "Value");
            Assert.AreEqual(0, settingsProperty.Attributes.Count);
            var consumer = CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile("Consumer"));
            var consumerErrors = compilation.AddSyntaxTrees(consumer).GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsNotEmpty(consumerErrors);
            Assert.IsTrue(consumerErrors.All(diagnostic => diagnostic.Id == "CUSTOM001" && diagnostic.Location.SourceTree == consumer));
        }

        [TestCase("required", false, true)]
        [TestCase("required", true, true)]
        [TestCase("optional", false, true)]
        [TestCase("optional", true, true)]
        [TestCase("child", false, true)]
        [TestCase("child", true, true)]
        [TestCase("required", false, false)]
        [TestCase("optional", false, false)]
        public void ExperimentalExternalClientParametersCompileWithScopedSuppressions(string shape, bool nullable, bool annotated)
        {
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(Microsoft.Extensions.Configuration.IConfigurationSection).Assembly.Location))
                .ToArray();
            var dependency = CSharpCompilation.Create(
                $"ExperimentalExternalParameter{Guid.NewGuid():N}",
                [CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile())],
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error));
            using var stream = new MemoryStream();
            var emitted = dependency.Emit(stream);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var image = stream.ToArray();
            var externalType = Assembly.Load(image).GetType("External.ParameterValue")!;
            var inputType = InputFactory.Model("ParameterValue", properties: [],
                external: new InputExternalTypeMetadata("External.ParameterValue", null, null));
            if (annotated)
            {
                InputFactory.Experimental(inputType, "EXTERNAL001", "UNRELATED001");
            }
            InputType parameterType = nullable ? new InputNullableType(inputType) : inputType;
            var required = shape != "optional";
            var endpoint = InputFactory.EndpointParameter("endpoint", InputPrimitiveType.Url, isEndpoint: true,
                isRequired: true, scope: InputParameterScope.Client);
            var parameter = InputFactory.MethodParameter("value", parameterType, isRequired: required,
                defaultValue: required ? null : new InputConstant(null, parameterType), scope: InputParameterScope.Client);
            var stable = InputFactory.MethodParameter("stable", InputPrimitiveType.String, isRequired: required,
                defaultValue: required ? null : InputFactory.Constant.String("stable"), scope: InputParameterScope.Client);
            var parent = shape == "child" ? InputFactory.Client("ParentClient", parameters: [endpoint]) : null;
            var input = InputFactory.Client("TestClient", parameters: [endpoint, parameter, stable], parent: parent,
                initializedBy: parent is null ? InputClientInitializedBy.Individually : InputClientInitializedBy.Parent | InputClientInitializedBy.Individually);
            var mock = MockHelpers.LoadMockGenerator(clients: () => parent is null ? [input] : [parent, input]);
            Moq.Mock.Get(mock.Object.TypeFactory).Setup(factory => factory.CreateFrameworkType("External.ParameterValue"))
                .Returns(externalType);
            var generator = ScmCodeModelGenerator.Instance;
            var client = generator.TypeFactory.CreateClient(input)!;
            var configuration = required ? (TypeProvider)client.ClientSettings! : client.ClientOptions!;
            var files = generator.OutputLibrary.TypeProviders
                .Where(provider => provider is not Utf8JsonBinaryContentDefinition and not BinaryContentHelperDefinition)
                .Select(provider => new TypeProviderWriter(provider).Write()).ToArray();
            var compilation = CSharpCompilation.Create(
                "ExternalClientParameterReferences",
                files.Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name)),
                references.Append(MetadataReference.CreateFromImage(image)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error)
                    // This no-operation fixture intentionally leaves optional client fields unused.
                    .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { ["CS0169"] = ReportDiagnostic.Suppress }));
            var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            if (!annotated)
            {
                Assert.IsNotEmpty(errors);
                Assert.IsTrue(errors.All(diagnostic => diagnostic.Id == "EXTERNAL001"),
                    string.Join(Environment.NewLine, errors.Select(diagnostic => diagnostic.ToString())));
                return;
            }
            Assert.IsEmpty(errors.Select(diagnostic => diagnostic.ToString()));
            Assert.AreEqual(0, configuration.DisabledFileWarnings.Count);
            Assert.AreEqual(0, client.DisabledFileWarnings.Count);
            var property = configuration.Properties.Single(property => property.Name == "Value");
            Assert.AreEqual(0, property.Attributes.Count);
            CollectionAssert.AreEqual(new[] { Snippet.Literal("EXTERNAL001").ToDisplayString() },
                property.Suppressions.Select(suppression => suppression.Code.ToDisplayString()));
            var code = new TypeProviderWriter(configuration).Write().Content;
            var propertyIndex = code.IndexOf(" Value ", StringComparison.Ordinal);
            var disable = code.LastIndexOf("#pragma warning disable EXTERNAL001", propertyIndex, StringComparison.Ordinal);
            var restore = code.IndexOf("#pragma warning restore EXTERNAL001", propertyIndex, StringComparison.Ordinal);
            Assert.Greater(disable, code.IndexOf($"partial class {configuration.Name}", StringComparison.Ordinal));
            Assert.Greater(restore, propertyIndex);
            Assert.Less(restore, code.IndexOf(" Stable ", StringComparison.Ordinal));
            var binding = code.IndexOf("new global::External.ParameterValue(", StringComparison.Ordinal);
            Assert.Greater(binding, 0);
            var bindingRestore = code.IndexOf("#pragma warning restore EXTERNAL001", binding, StringComparison.Ordinal);
            Assert.Greater(bindingRestore, binding);
            Assert.Less(bindingRestore, code.IndexOf("section[\"Stable\"]", binding, StringComparison.Ordinal));
            foreach (var file in files)
            {
                StringAssert.DoesNotContain("#pragma warning disable UNRELATED001", file.Content);
            }
            var consumer = CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile("Consumer"));
            var consumerErrors = compilation.AddSyntaxTrees(consumer).GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsNotEmpty(consumerErrors);
            Assert.IsTrue(consumerErrors.All(diagnostic => diagnostic.Id == "EXTERNAL001" && diagnostic.Location.SourceTree == consumer));
        }

        [Test]
        public void ExperimentalClientParametersCompileInOptionsAndSettings()
        {
            var mode = InputFactory.Experimental(InputFactory.StringEnum("Mode", [("One", "one")], isExtensible: true), "MODE001");
            var input = InputFactory.Client("TestClient", parameters:
            [
                InputFactory.MethodParameter("requiredMode", mode, isRequired: true, scope: InputParameterScope.Client),
                InputFactory.MethodParameter("optionalMode", mode, defaultValue: new InputConstant("one", mode), scope: InputParameterScope.Client)
            ]);
            MockHelpers.LoadMockGenerator(inputEnums: () => [mode], clients: () => [input]);
            var client = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(input)!;
            var enumProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateEnum(mode)!;
            var options = client.ClientOptions!;
            var settings = client.ClientSettings!;
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
                .Select(a => MetadataReference.CreateFromFile(a.Location))
                .Append(MetadataReference.CreateFromFile(typeof(Microsoft.Extensions.Configuration.IConfigurationSection).Assembly.Location));
            var compilation = CSharpCompilation.Create(
                "ExperimentalClientParameters",
                new TypeProvider[] { enumProvider, options, settings, new ArgumentDefinition() }
                    .Select(p => CSharpSyntaxTree.ParseText(new TypeProviderWriter(p).Write().Content)),
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error));
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsEmpty(errors.Select(d => d.ToString()));
            foreach (var provider in new TypeProvider[] { options, settings })
            {
                Assert.AreEqual(0, provider.DisabledFileWarnings.Count);
                StringAssert.Contains("#pragma warning disable MODE001", new TypeProviderWriter(provider).Write().Content);
            }
        }

        [SetUp]
        public void SetUp()
        {
            MockHelpers.LoadMockGenerator();
        }

        [Test]
        public void TestName()
        {
            var client = InputFactory.Client("TestClient");
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);
            Assert.AreEqual("TestClientSettings", settingsProvider!.Name);
        }

        [Test]
        public void TestBaseType()
        {
            var client = InputFactory.Client("TestClient");
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);
            Assert.AreEqual(ClientSettingsProvider.ClientSettingsType, settingsProvider!.Type.BaseType);
        }

        [Test]
        public void TestGeneratedSettings_WithStringEndpoint()
        {
            var inputParameters = new[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            // Validate Endpoint property is string? (not Uri?)
            var properties = settingsProvider!.Properties;
            var endpointProp = properties.FirstOrDefault(p => p.Name == "Endpoint" && p.Type.Equals(new CSharpType(typeof(string), isNullable: true)));
            Assert.IsNotNull(endpointProp, "Settings should have an Endpoint property of type string?");

            var optionsProp = properties.FirstOrDefault(p => p.Name == "Options");
            Assert.IsNotNull(optionsProp, "Settings should have an Options property");

            // Validate BindCore method
            var bindCoreMethod = settingsProvider.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod, "Settings should have a BindCore method");
            Assert.AreEqual(
                MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override,
                bindCoreMethod!.Signature.Modifiers);
            Assert.AreEqual(1, bindCoreMethod.Signature.Parameters.Count);
            Assert.AreEqual("section", bindCoreMethod.Signature.Parameters[0].Name);
            var bodyString = bindCoreMethod.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("IsNullOrEmpty"), "BindCore should use string.IsNullOrEmpty for string endpoint binding");

            // Validate full generated output
            var writer = new TypeProviderWriter(settingsProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestProperties_NoEndpoint()
        {
            var client = InputFactory.Client("TestClient");
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            // Settings provider should exist but without endpoint-related properties
            Assert.IsNotNull(settingsProvider);

            var endpointProp = settingsProvider!.Properties.FirstOrDefault(p => p.Name == "Endpoint" && p.Type.Equals(new CSharpType(typeof(Uri), isNullable: true)));
            Assert.IsNull(endpointProp, "Settings should not have an Endpoint property when no endpoint parameter exists");
        }

        [Test]
        public void TestGeneratedSettings_WithUrlEndpoint()
        {
            var inputParameters = new[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.Url,
                    scope: InputParameterScope.Client,
                    isEndpoint: true)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            // Validate Endpoint property is Uri?
            var properties = settingsProvider!.Properties;
            var endpointProp = properties.FirstOrDefault(p => p.Name == "Endpoint" && p.Type.Equals(new CSharpType(typeof(Uri), isNullable: true)));
            Assert.IsNotNull(endpointProp, "Settings should have an Endpoint property of type Uri?");

            // Validate BindCore uses Uri.TryCreate
            var bindCoreMethod = settingsProvider.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);
            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("TryCreate"), "BindCore should use Uri.TryCreate for Uri endpoint binding");

            // Validate full generated output
            var writer = new TypeProviderWriter(settingsProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestBindCoreMethod_WithOptionsSection()
        {
            var inputParameters = new[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var methods = settingsProvider!.Methods;
            var bindCoreMethod = methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            // Should get the options section and create options from it
            Assert.IsTrue(bodyString.Contains("GetSection") && bodyString.Contains("Options"),
                "BindCore should get the Options section from configuration");
        }

        [Test]
        public void TestBindCoreMethod_WithBoolParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "enableRetry",
                    InputPrimitiveType.Boolean,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("bool.TryParse"), "BindCore should use bool.TryParse for bool parameter binding");
            Assert.IsTrue(bodyString.Contains("EnableRetry"), "BindCore should assign to EnableRetry property");
        }

        [Test]
        public void TestBindCoreMethod_WithIntParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "maxRetries",
                    InputPrimitiveType.Int32,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("int.TryParse"), "BindCore should use int.TryParse for int parameter binding");
            Assert.IsTrue(bodyString.Contains("MaxRetries"), "BindCore should assign to MaxRetries property");
        }

        [Test]
        public void TestBindCoreMethod_WithStringParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "tenantId",
                    InputPrimitiveType.String,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("IsNullOrEmpty"), "BindCore should use string.IsNullOrEmpty for string parameter binding");
            Assert.IsTrue(bodyString.Contains("TenantId"), "BindCore should assign to TenantId property");
        }

        [Test]
        public void TestProperties_WithMultipleParamTypes()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "enableRetry",
                    InputPrimitiveType.Boolean,
                    isRequired: true,
                    scope: InputParameterScope.Client),
                InputFactory.MethodParameter(
                    "maxRetries",
                    InputPrimitiveType.Int32,
                    isRequired: true,
                    scope: InputParameterScope.Client),
                InputFactory.MethodParameter(
                    "tenantId",
                    InputPrimitiveType.String,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var properties = settingsProvider!.Properties;
            Assert.IsNotNull(properties.FirstOrDefault(p => p.Name == "Endpoint"), "Settings should have Endpoint property");
            Assert.IsNotNull(properties.FirstOrDefault(p => p.Name == "EnableRetry"), "Settings should have EnableRetry property");
            Assert.IsNotNull(properties.FirstOrDefault(p => p.Name == "MaxRetries"), "Settings should have MaxRetries property");
            Assert.IsNotNull(properties.FirstOrDefault(p => p.Name == "TenantId"), "Settings should have TenantId property");
            Assert.IsNotNull(properties.FirstOrDefault(p => p.Name == "Options"), "Settings should have Options property");
        }

        [Test]
        public void TestBindCoreMethod_WithUriParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "redirectUri",
                    InputPrimitiveType.Url,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("Uri.TryCreate"), "BindCore should use Uri.TryCreate for Uri parameter binding");
            Assert.IsTrue(bodyString.Contains("UriKind.Absolute"), "BindCore should use UriKind.Absolute");
            Assert.IsTrue(bodyString.Contains("RedirectUri"), "BindCore should assign to RedirectUri property");
        }

        [Test]
        public void TestBindCoreMethod_WithStringListParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "allowedTenants",
                    InputFactory.Array(InputPrimitiveType.String),
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("GetSection"), "BindCore should use GetSection for list parameter binding");
            Assert.IsTrue(bodyString.Contains("GetChildren"), "BindCore should use GetChildren for list parameter binding");
            Assert.IsTrue(bodyString.Contains("Where"), "BindCore should use Where to filter null values");
            Assert.IsTrue(bodyString.Contains("is not null"), "BindCore should use 'is not null' pattern in Where filter");
            Assert.IsTrue(bodyString.Contains("Select"), "BindCore should use Select to extract values");
            Assert.IsTrue(bodyString.Contains("ToList"), "BindCore should use ToList to materialize the list");
        }

        [Test]
        public void TestBindCoreMethod_WithEnumParam()
        {
            var enumType = InputFactory.StringEnum(
                "AppAudience",
                [("Public", "public"), ("Private", "private")],
                isExtensible: true);

            MockHelpers.LoadMockGenerator(inputEnums: () => [enumType]);

            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "audience",
                    enumType,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("is string"), "BindCore should use 'is string' pattern for enum parameter binding");
            Assert.IsTrue(bodyString.Contains("new"), "BindCore should create new enum instance");
            Assert.IsTrue(bodyString.Contains("Audience"), "BindCore should assign to Audience property");
        }

        [Test]
        public void TestBindCoreMethod_WithFixedEnumParam()
        {
            var enumType = InputFactory.StringEnum(
                "ClientMode",
                [("Default", "default"), ("MultiClient", "multi-client")],
                isExtensible: false);

            MockHelpers.LoadMockGenerator(inputEnums: () => [enumType]);

            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "mode",
                    enumType,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("Enum.TryParse"), "BindCore should use Enum.TryParse for fixed enum parameter binding");
            Assert.IsTrue(bodyString.Contains("Mode"), "BindCore should assign to Mode property");
            Assert.IsFalse(bodyString.Contains("new ClientMode"), "BindCore should NOT use new for fixed enum binding");
        }

        [Test]
        public void TestBindCoreMethod_WithTimeSpanParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "networkTimeout",
                    InputPrimitiveType.PlainTime,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("TimeSpan.TryParse"), "BindCore should use TimeSpan.TryParse for TimeSpan parameter binding");
            Assert.IsTrue(bodyString.Contains("NetworkTimeout"), "BindCore should assign to NetworkTimeout property");
        }

        [Test]
        public void TestBindCoreMethod_WithComplexObjectParam()
        {
            var complexModel = InputFactory.Model(
                "CustomOptions",
                properties: new[]
                {
                    InputFactory.Property("setting1", InputPrimitiveType.String, isRequired: true, wireName: "setting1"),
                    InputFactory.Property("setting2", InputPrimitiveType.Int32, isRequired: false, wireName: "setting2")
                });

            MockHelpers.LoadMockGenerator(inputModels: () => [complexModel]);

            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "customOptions",
                    complexModel,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("GetSection"), "BindCore should use GetSection for complex object binding");
            Assert.IsTrue(bodyString.Contains("Exists"), "BindCore should check Exists for complex object binding");
            Assert.IsTrue(bodyString.Contains("CustomOptions") && bodyString.Contains("new"), "BindCore should create new CustomOptions instance for complex object binding");
        }

        [Test]
        public void TestBindCoreMethod_WithLongParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "maxSize",
                    InputPrimitiveType.Int64,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("long.TryParse"), "BindCore should use long.TryParse for long parameter binding");
            Assert.IsTrue(bodyString.Contains("MaxSize"), "BindCore should assign to MaxSize property");
        }

        [Test]
        public void TestBindCoreMethod_WithFloatParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "temperature",
                    InputPrimitiveType.Float32,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("float.TryParse"), "BindCore should use float.TryParse for float parameter binding");
            Assert.IsTrue(bodyString.Contains("Temperature"), "BindCore should assign to Temperature property");
        }

        [Test]
        public void TestBindCoreMethod_WithDoubleParam()
        {
            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "precision",
                    InputPrimitiveType.Float64,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("double.TryParse"), "BindCore should use double.TryParse for double parameter binding");
            Assert.IsTrue(bodyString.Contains("Precision"), "BindCore should assign to Precision property");
        }

        [Test]
        public void TestExperimentalAttribute()
        {
            var client = InputFactory.Client("TestClient");
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            var attributes = settingsProvider!.Attributes;
            Assert.IsNotNull(attributes);
            Assert.IsTrue(attributes.Any(), "Settings should have an Experimental attribute");
        }

        [Test]
        public void TestNamespace()
        {
            var client = InputFactory.Client("TestClient");
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);
            Assert.AreEqual(clientProvider.Type.Namespace, settingsProvider!.Type.Namespace);
        }

        // Sub-client settings tests

        [Test]
        public void TestSubClient_IndividuallyInitialized_HasSettings()
        {
            var endpointParam = InputFactory.EndpointParameter(
                "endpoint",
                InputPrimitiveType.String,
                defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                scope: InputParameterScope.Client,
                isEndpoint: true);
            var parentClient = InputFactory.Client("ParentClient", parameters: [endpointParam]);
            var subClient = InputFactory.Client(
                "SubClient",
                parent: parentClient,
                parameters: [endpointParam],
                initializedBy: InputClientInitializedBy.Individually);

            MockHelpers.LoadMockGenerator(
                auth: () => new(new InputApiKeyAuth("mock", null), null),
                clients: () => [parentClient]);

            var clientProvider = new ClientProvider(subClient);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider, "Individually-initialized sub-client should have ClientSettings");
            Assert.AreEqual("SubClientSettings", settingsProvider!.Name);
        }

        [Test]
        public void TestSubClient_ParentOnly_NoSettings()
        {
            var parentClient = InputFactory.Client("ParentClient");
            var subClient = InputFactory.Client(
                "SubClient",
                parent: parentClient,
                initializedBy: InputClientInitializedBy.Parent);

            MockHelpers.LoadMockGenerator(
                auth: () => new(new InputApiKeyAuth("mock", null), null),
                clients: () => [parentClient]);

            var clientProvider = new ClientProvider(subClient);

            Assert.IsNull(clientProvider.ClientSettings, "Parent-only sub-client should not have ClientSettings");
        }

        [Test]
        public void TestSubClient_IndividuallyInitialized_HasEndpointProperty()
        {
            var endpointParam = InputFactory.EndpointParameter(
                "endpoint",
                InputPrimitiveType.String,
                defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                scope: InputParameterScope.Client,
                isEndpoint: true);
            var parentClient = InputFactory.Client("ParentClient", parameters: [endpointParam]);
            var subClient = InputFactory.Client(
                "SubClient",
                parent: parentClient,
                parameters: [endpointParam],
                initializedBy: InputClientInitializedBy.Individually);

            MockHelpers.LoadMockGenerator(
                auth: () => new(new InputApiKeyAuth("mock", null), null),
                clients: () => [parentClient]);

            var clientProvider = new ClientProvider(subClient);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);
            var endpointProp = settingsProvider!.Properties.FirstOrDefault(
                p => p.Name == "Endpoint" && p.Type.Equals(new CSharpType(typeof(string), isNullable: true)));
            Assert.IsNotNull(endpointProp, "Sub-client settings should have an Endpoint property");
        }

        [Test]
        public void TestSubClient_IndividuallyInitialized_HasOptionsFromRootClient()
        {
            var endpointParam = InputFactory.EndpointParameter(
                "endpoint",
                InputPrimitiveType.String,
                defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                scope: InputParameterScope.Client,
                isEndpoint: true);
            var parentClient = InputFactory.Client("ParentClient", parameters: [endpointParam]);
            var subClient = InputFactory.Client(
                "SubClient",
                parent: parentClient,
                parameters: [endpointParam],
                initializedBy: InputClientInitializedBy.Individually);

            MockHelpers.LoadMockGenerator(
                auth: () => new(new InputApiKeyAuth("mock", null), null),
                clients: () => [parentClient]);

            var clientProvider = new ClientProvider(subClient);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);
            var optionsProp = settingsProvider!.Properties.FirstOrDefault(p => p.Name == "Options");
            Assert.IsNotNull(optionsProp, "Sub-client settings should have Options property from root client");

            // The Options type should be the parent's ClientOptions type
            var parentProvider = new ClientProvider(parentClient);
            Assert.IsNotNull(parentProvider.ClientOptions);
            Assert.AreEqual(
                parentProvider.ClientOptions!.Type.WithNullable(true),
                optionsProp!.Type,
                "Sub-client settings Options type should match root client's ClientOptions type");
        }

        [Test]
        public void TestSubClient_IndividuallyInitialized_BindCoreHasEndpointAndOptions()
        {
            var endpointParam = InputFactory.EndpointParameter(
                "endpoint",
                InputPrimitiveType.String,
                defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                scope: InputParameterScope.Client,
                isEndpoint: true);
            var parentClient = InputFactory.Client("ParentClient", parameters: [endpointParam]);
            var subClient = InputFactory.Client(
                "SubClient",
                parent: parentClient,
                parameters: [endpointParam],
                initializedBy: InputClientInitializedBy.Individually);

            MockHelpers.LoadMockGenerator(
                auth: () => new(new InputApiKeyAuth("mock", null), null),
                clients: () => [parentClient]);

            var clientProvider = new ClientProvider(subClient);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);
            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod, "Sub-client settings should have BindCore method");

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("IsNullOrEmpty"), "BindCore should bind the Endpoint via string.IsNullOrEmpty for string endpoint");
            Assert.IsTrue(bodyString.Contains("GetSection") && bodyString.Contains("Options"),
                "BindCore should bind the Options section");
        }

        [Test]
        public void TestSubClient_IndividuallyInitialized_SettingsBaseType()
        {
            var endpointParam = InputFactory.EndpointParameter(
                "endpoint",
                InputPrimitiveType.String,
                defaultValue: InputFactory.Constant.String("https://default.endpoint.io"),
                scope: InputParameterScope.Client,
                isEndpoint: true);
            var parentClient = InputFactory.Client("ParentClient", parameters: [endpointParam]);
            var subClient = InputFactory.Client(
                "SubClient",
                parent: parentClient,
                parameters: [endpointParam],
                initializedBy: InputClientInitializedBy.Individually);

            MockHelpers.LoadMockGenerator(
                auth: () => new(new InputApiKeyAuth("mock", null), null),
                clients: () => [parentClient]);

            var clientProvider = new ClientProvider(subClient);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);
            Assert.AreEqual(ClientSettingsProvider.ClientSettingsType, settingsProvider!.Type.BaseType,
                "Sub-client settings should inherit from ClientSettings");
        }

        [Test]
        public void TestGeneratedSettings_WithNamedStringEndpoint()
        {
            var inputParameters = new[]
            {
                InputFactory.EndpointParameter(
                    "fullyQualifiedNamespace",
                    InputPrimitiveType.String,
                    scope: InputParameterScope.Client,
                    isEndpoint: true,
                    serverUrlTemplate: "https://{fullyQualifiedNamespace}")
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);
            var settingsProvider = clientProvider.ClientSettings;

            Assert.IsNotNull(settingsProvider);

            // Validate FullyQualifiedNamespace property is string? (not Uri?)
            var properties = settingsProvider!.Properties;
            var endpointProp = properties.FirstOrDefault(p => p.Name == "FullyQualifiedNamespace" && p.Type.Equals(new CSharpType(typeof(string), isNullable: true)));
            Assert.IsNotNull(endpointProp, "Settings should have a FullyQualifiedNamespace property of type string?");

            // Validate full generated output
            var writer = new TypeProviderWriter(settingsProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestSettingsConstructor_WithStringEndpoint()
        {
            var inputParameters = new[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.String,
                    scope: InputParameterScope.Client,
                    isEndpoint: true,
                    serverUrlTemplate: "https://{endpoint}")
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);

            var settingsConstructor = clientProvider.Constructors.FirstOrDefault(IsSettingsConstructor);
            Assert.IsNotNull(settingsConstructor, "Expected a settings constructor for string endpoint");

            // Validate the initializer references the settings endpoint property
            var initializer = settingsConstructor!.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsFalse(initializer!.IsBase, "Settings constructor should use this() initializer");

            // The initializer should have arguments for auth policy, endpoint, and options
            Assert.IsTrue(initializer.Arguments.Count >= 3,
                "Settings constructor initializer should have at least 3 arguments (auth, endpoint, options)");

            // Validate the endpoint argument references settings?.Endpoint
            var endpointArg = initializer.Arguments[1].ToDisplayString();
            Assert.IsTrue(endpointArg.Contains("Endpoint"),
                $"Endpoint argument should reference Endpoint property, got: {endpointArg}");

            // Validate full generated client output
            var writer = new TypeProviderWriter(clientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestSettingsConstructor_WithUrlEndpoint()
        {
            var inputParameters = new[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.Url,
                    scope: InputParameterScope.Client,
                    isEndpoint: true)
            };
            var client = InputFactory.Client("TestClient", parameters: inputParameters);
            var clientProvider = new ClientProvider(client);

            var settingsConstructor = clientProvider.Constructors.FirstOrDefault(IsSettingsConstructor);
            Assert.IsNotNull(settingsConstructor, "Expected a settings constructor for URL endpoint");

            // Validate the initializer references the settings endpoint property
            var initializer = settingsConstructor!.Signature.Initializer;
            Assert.IsNotNull(initializer);
            Assert.IsFalse(initializer!.IsBase, "Settings constructor should use this() initializer");

            // The initializer should have arguments for auth policy, endpoint, and options
            Assert.IsTrue(initializer.Arguments.Count >= 3,
                "Settings constructor initializer should have at least 3 arguments (auth, endpoint, options)");

            // Validate the endpoint argument references settings?.Endpoint
            var endpointArg = initializer.Arguments[1].ToDisplayString();
            Assert.IsTrue(endpointArg.Contains("Endpoint"),
                $"Endpoint argument should reference Endpoint property, got: {endpointArg}");

            // Validate full generated client output
            var writer = new TypeProviderWriter(clientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestBindCoreMethod_WithCustomStructParam()
        {
            // A custom struct with a string constructor should use string binding
            var singletonField = typeof(ClientOptionsProvider).GetField("_singletonInstance",
                BindingFlags.Static | BindingFlags.NonPublic);
            singletonField?.SetValue(null, null);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var typeProvider = CodeModelGenerator.Instance.SourceInputModel
                .FindForTypeInCurrentCompilation("SampleNamespace", "CustomAudience");
            Assert.IsNotNull(typeProvider, "CustomAudience should be found in custom code");

            var body = new List<MethodBodyStatement>();
            var sectionParam = new ParameterProvider(
                "section",
                $"The configuration section.",
                ClientSettingsProvider.IConfigurationSectionType);

            ClientSettingsProvider.AppendBindingForProperty(body, sectionParam, "Audience", "audience", typeProvider!.Type);

            var bodyString = string.Join("\n", body.Select(s => s.ToDisplayString()));
            Assert.IsTrue(bodyString.Contains("is string"),
                "Should use 'is string' pattern for custom struct with string constructor");
            Assert.IsFalse(bodyString.Contains("GetSection"),
                "Should NOT use GetSection for custom struct with string constructor");
        }

        [Test]
        public async Task TestBindCoreMethod_WithCustomIntStructParam()
        {
            // A custom struct with an int constructor should use int.TryParse binding
            var singletonField = typeof(ClientOptionsProvider).GetField("_singletonInstance",
                BindingFlags.Static | BindingFlags.NonPublic);
            singletonField?.SetValue(null, null);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var typeProvider = CodeModelGenerator.Instance.SourceInputModel
                .FindForTypeInCurrentCompilation("SampleNamespace", "CustomPriority");
            Assert.IsNotNull(typeProvider, "CustomPriority should be found in custom code");

            var body = new List<MethodBodyStatement>();
            var sectionParam = new ParameterProvider(
                "section",
                $"The configuration section.",
                ClientSettingsProvider.IConfigurationSectionType);

            ClientSettingsProvider.AppendBindingForProperty(body, sectionParam, "Priority", "priority", typeProvider!.Type);

            var bodyString = string.Join("\n", body.Select(s => s.ToDisplayString()));
            Assert.IsTrue(bodyString.Contains("int.TryParse"),
                "Should use int.TryParse for custom struct with int constructor");
            Assert.IsFalse(bodyString.Contains("GetSection"),
                "Should NOT use GetSection for custom struct with int constructor");
        }

        [Test]
        public async Task TestBindCoreMethod_WithCustomStructParam_FallsBackToComplexObject()
        {
            // A custom struct with no single-parameter framework-type constructor
            // should fall back to complex object binding
            var singletonField = typeof(ClientOptionsProvider).GetField("_singletonInstance",
                BindingFlags.Static | BindingFlags.NonPublic);
            singletonField?.SetValue(null, null);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var typeProvider = CodeModelGenerator.Instance.SourceInputModel
                .FindForTypeInCurrentCompilation("SampleNamespace", "CustomComplex");
            Assert.IsNotNull(typeProvider, "CustomComplex should be found in custom code");

            var body = new List<MethodBodyStatement>();
            var sectionParam = new ParameterProvider(
                "section",
                $"The configuration section.",
                ClientSettingsProvider.IConfigurationSectionType);

            ClientSettingsProvider.AppendBindingForProperty(body, sectionParam, "Complex", "complex", typeProvider!.Type);

            var bodyString = string.Join("\n", body.Select(s => s.ToDisplayString()));
            Assert.IsTrue(bodyString.Contains("GetSection"),
                "Should fall back to GetSection for struct with no single-parameter framework-type constructor");
        }

        private static bool IsSettingsConstructor(ConstructorProvider c) =>
            c.Signature?.Initializer != null &&
            c.Signature?.Modifiers == MethodSignatureModifiers.Public &&
            c.Signature.Parameters.Any(p => p.Name == "settings");

        [Test]
        public async Task TestProperties_IncludesCustomConstructorParameters()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace");
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.CustomCodeView,
                "CustomCodeView should be available from the compilation");

            var settings = clientProvider.ClientSettings;
            Assert.IsNotNull(settings);

            var connectionStringProp = settings!.Properties
                .FirstOrDefault(p => p.Name == "ConnectionString");
            Assert.IsNotNull(connectionStringProp,
                "Settings should include 'ConnectionString' property from custom constructor parameter");
        }

        [Test]
        public async Task TestBindCoreMethod_BindsCustomConstructorParameters()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace");
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settings = clientProvider!.ClientSettings;
            Assert.IsNotNull(settings);

            var bindCoreMethod = settings!.Methods
                .FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsTrue(bodyString.Contains("ConnectionString"),
                "BindCore should bind the custom constructor parameter 'ConnectionString' from configuration");
        }

        [Test]
        public async Task TestSettings_ExcludesUnsupportedFrameworkConstructorParameters()
        {
            using var diagnosticStream = new MemoryStream();
            using var emitter = new Emitter(diagnosticStream);
            var generator = await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            generator.SetupGet(g => g.Emitter).Returns(emitter);

            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace");
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settings = clientProvider!.ClientSettings;
            Assert.IsNotNull(settings);
            Assert.IsNull(settings!.Properties.FirstOrDefault(p => p.Name == "ClientCertificate"),
                "Settings should not include custom constructor parameters that cannot be bound from configuration");
            Assert.IsNotNull(settings.Properties.FirstOrDefault(p => p.Name == "TenantId"),
                "Settings should continue to include bindable parameters from the same custom constructor");

            var bindCoreMethod = settings.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);
            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsFalse(bodyString.Contains("ClientCertificate"),
                "BindCore should not bind custom constructor parameters that cannot be constructed from IConfigurationSection");
            Assert.IsTrue(bodyString.Contains("TenantId"),
                "BindCore should continue to bind supported parameters from the same custom constructor");

            diagnosticStream.Position = 0;
            using var reader = new StreamReader(diagnosticStream, leaveOpen: true);
            var diagnostics = reader.ReadToEnd();
            Assert.That(diagnostics, Does.Contain("\"code\":\"unsupported-client-settings-parameter\""));
            Assert.That(diagnostics, Does.Contain("omitted custom constructor parameter"));
            Assert.That(diagnostics, Does.Contain("clientCertificate"));
            Assert.That(diagnostics, Does.Contain("X509Certificate2"));
            Assert.That(diagnostics, Does.Contain("\"severity\":\"warning\""));
            Assert.AreEqual(1, diagnostics.Split("unsupported-client-settings-parameter").Length - 1,
                "The warning should only be emitted once when both properties and methods are built");
        }

        [Test]
        public async Task TestSettingsType_DoesNotContainSelfReferentialSettingsProperty()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace");
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settingsProvider = clientProvider!.ClientSettings;
            Assert.IsNotNull(settingsProvider);

            var settingsProperty = settingsProvider!.Properties.FirstOrDefault(p => p.Name == "Settings");
            Assert.IsNull(settingsProperty,
                "Settings type should not contain a self-referential 'Settings' property");
        }

        [Test]
        public async Task TestBindCoreMethod_DoesNotBindSettingsParameter()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace");
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settingsProvider = clientProvider!.ClientSettings;
            Assert.IsNotNull(settingsProvider);

            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsFalse(bodyString.Contains("GetSection(\"Settings\")"),
                "BindCore should not bind a self-referential Settings section");
        }

        [Test]
        public async Task TestProperties_ExcludesDerivedCredentialParameter()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace");
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);
            Assert.IsNotNull(clientProvider!.CustomCodeView,
                "CustomCodeView should be available from the compilation");

            var settings = clientProvider.ClientSettings;
            Assert.IsNotNull(settings);

            // The custom constructor has a MyCustomCredential parameter (derives from AuthenticationTokenProvider).
            // It should be excluded from settings properties because it is a credential type.
            var credentialProp = settings!.Properties
                .FirstOrDefault(p => p.Name == "Credential" || p.Name == "MyCredential");
            Assert.IsNull(credentialProp,
                "Settings should NOT include a property for a parameter whose type derives from TokenCredentialType");

            // Verify that a normal parameter from the same constructor IS included
            var tenantIdProp = settings.Properties
                .FirstOrDefault(p => p.Name == "TenantId");
            Assert.IsNotNull(tenantIdProp,
                "Settings should include the non-credential parameter 'TenantId' from the custom constructor");
        }

        [Test]
        public async Task TestBindCoreMethod_ExcludesDerivedCredentialParameter()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace");
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settings = clientProvider!.ClientSettings;
            Assert.IsNotNull(settings);

            var bindCoreMethod = settings!.Methods
                .FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            var bodyString = bindCoreMethod!.BodyStatements!.ToDisplayString();
            Assert.IsFalse(bodyString.Contains("MyCredential"),
                "BindCore should NOT bind a credential-derived parameter");
            Assert.IsTrue(bodyString.Contains("TenantId"),
                "BindCore should bind the non-credential parameter 'TenantId'");
        }

        [Test]
        public async Task TestBindCoreMethod_HonorsCustomPropertyRename()
        {
            // Custom code renames the generated 'Endpoint' settings property to 'ServiceUri'
            // via [CodeGenMember("Endpoint")]. BindCore should assign to the renamed property
            // and read from the renamed configuration key, falling back to the original key.
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var inputParameters = new[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.Url,
                    scope: InputParameterScope.Client,
                    isEndpoint: true)
            };
            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace", parameters: inputParameters);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settingsProvider = clientProvider!.ClientSettings;
            Assert.IsNotNull(settingsProvider);
            Assert.IsNotNull(settingsProvider!.CustomCodeView,
                "CustomCodeView should be available from the compilation");

            // The generated 'Endpoint' property should be replaced by the custom 'ServiceUri' property.
            Assert.IsNull(settingsProvider.Properties.FirstOrDefault(p => p.Name == "Endpoint"),
                "Generated 'Endpoint' property should be replaced by the custom code rename");

            var bindCoreMethod = settingsProvider.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNotNull(bindCoreMethod);

            // Validate full generated output: BindCore should assign to the renamed 'ServiceUri'
            // property and read the 'ServiceUri' configuration key, falling back to 'Endpoint'.
            var writer = new TypeProviderWriter(settingsProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestBindCoreMethod_HonorsCustomRenameOfNonEndpointProperties()
        {
            // Custom code renames a required client parameter property, a custom constructor
            // parameter property, and the Options property. BindCore should assign to and read
            // from the renamed properties, falling back to the original configuration keys.
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.Url,
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "enableRetry",
                    InputPrimitiveType.Boolean,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace", parameters: inputParameters);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settingsProvider = clientProvider!.ClientSettings;
            Assert.IsNotNull(settingsProvider);
            Assert.IsNotNull(settingsProvider!.CustomCodeView,
                "CustomCodeView should be available from the compilation");

            var writer = new TypeProviderWriter(settingsProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestSettingsConstructor_HonorsCustomPropertyRename()
        {
            // Custom code renames the generated settings properties. The client's settings
            // constructor should reference the renamed properties.
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var inputParameters = new InputParameter[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.Url,
                    scope: InputParameterScope.Client,
                    isEndpoint: true),
                InputFactory.MethodParameter(
                    "enableRetry",
                    InputPrimitiveType.Boolean,
                    isRequired: true,
                    scope: InputParameterScope.Client)
            };
            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace", parameters: inputParameters);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settingsConstructor = clientProvider!.Constructors.FirstOrDefault(IsSettingsConstructor);
            Assert.IsNotNull(settingsConstructor, "Expected a settings constructor");

            var writer = new TypeProviderWriter(clientProvider);
            var file = writer.Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestGeneratedSettings_WithCustomizedBindCore()
        {
            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                configuration: "{\"disable-xml-docs\": false, \"package-name\": \"Sample.Namespace\"}");

            var inputParameters = new[]
            {
                InputFactory.EndpointParameter(
                    "endpoint",
                    InputPrimitiveType.Url,
                    scope: InputParameterScope.Client,
                    isEndpoint: true)
            };
            var client = InputFactory.Client("TestClient", clientNamespace: "SampleNamespace", parameters: inputParameters);
            var clientProvider = ScmCodeModelGenerator.Instance.TypeFactory.CreateClient(client);
            Assert.IsNotNull(clientProvider);

            var settingsProvider = clientProvider!.ClientSettings;
            Assert.IsNotNull(settingsProvider);

            // BindCore is overridden in custom code, so it should not be generated.
            var bindCoreMethod = settingsProvider!.Methods.FirstOrDefault(m => m.Signature.Name == "BindCore");
            Assert.IsNull(bindCoreMethod, "BindCore should not be generated when it is overridden in custom code");

            var writer = new TypeProviderWriter(settingsProvider);
            var file = writer.Write();

            // Validate the full generated output. Even though BindCore (the only other
            // reference to IConfigurationSection) is removed via custom code, the type
            // description still references IConfigurationSection, so the
            // Microsoft.Extensions.Configuration using must still be emitted.
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
            StringAssert.Contains("using Microsoft.Extensions.Configuration;", file.Content);
        }
    }
}
