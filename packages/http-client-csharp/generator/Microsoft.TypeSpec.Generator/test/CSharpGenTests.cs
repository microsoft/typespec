// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using Moq;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests
{
    public class CSharpGenTests
    {
        // Validates that a valid generator implementation is accepted
        [Test]
        public void TestCSharpGen_ValidGenerator()
        {
            MockHelpers.LoadMockGenerator();
            var csharpGen = new CSharpGen();

            Assert.DoesNotThrowAsync(async () => await csharpGen.ExecuteAsync());
        }

        [Test]
        public void VisitorsAreVisited()
        {
            var mockVisitor = new Mock<LibraryVisitor>();

            var mockGenerator = MockHelpers.LoadMockGenerator();
            mockGenerator.Object.AddVisitor(mockVisitor.Object);

            var csharpGen = new CSharpGen();

            Assert.DoesNotThrowAsync(async () => await csharpGen.ExecuteAsync());
            mockVisitor.Verify(m => m.VisitLibrary(mockGenerator.Object.OutputLibrary), Times.Once);
        }

        [TestCase("keepAll", "public", 1)]
        [TestCase("internalize", "internal", 0)]
        [TestCase("removeOrInternalize", null, 0)]
        public async Task ExecuteAsync_ValidatesDefinitionSuffixOnEmittedPublicModels(
            string handling, string? expectedAccessibility, int expectedDiagnostics)
        {
            var outputPath = Path.Combine(Path.GetTempPath(), $"typespec-definition-entrypoint-{Guid.NewGuid():N}");
            Directory.CreateDirectory(outputPath);
            try
            {
                var input = InputFactory.Model("WidgetOptionsDefinition", access: null!);
                var generator = MockHelpers.LoadMockGenerator(
                    inputModelTypes: [input],
                    outputPath: outputPath,
                    configuration: $"{{ \"unreferenced-types-handling\": \"{handling}\" }}");
                using var stream = new MemoryStream();
                using var emitter = new Emitter(stream);
                generator.Setup(g => g.Emitter).Returns(emitter);

                await new CSharpGen().ExecuteAsync();

                var output = Encoding.UTF8.GetString(stream.ToArray());
                using var notifications = JsonDocument.Parse(
                    $"[{string.Join(",", output.Split('\n', StringSplitOptions.RemoveEmptyEntries))}]");
                var diagnostics = notifications.RootElement.EnumerateArray()
                    .Where(notification => notification.GetProperty("method").GetString() == "diagnostic")
                    .Select(notification => notification.GetProperty("params")).ToArray();
                Assert.That(diagnostics, Has.Length.EqualTo(expectedDiagnostics));
                if (expectedDiagnostics > 0)
                {
                    Assert.That(diagnostics[0].GetProperty("code").GetString(), Is.EqualTo("unnecessary-definition-suffix"));
                    Assert.That(diagnostics[0].GetProperty("severity").GetString(), Is.EqualTo("warning"));
                    Assert.That(diagnostics[0].GetProperty("crossLanguageDefinitionId").GetString(), Is.EqualTo(input.CrossLanguageDefinitionId));
                }

                var modelFile = Path.Combine(outputPath, "src", "Generated", "Models", "WidgetOptionsDefinition.cs");
                Assert.That(File.Exists(modelFile), Is.EqualTo(expectedAccessibility is not null));
                if (expectedAccessibility is not null)
                {
                    Assert.That(await File.ReadAllTextAsync(modelFile),
                        Does.Contain($"{expectedAccessibility} partial class WidgetOptionsDefinition"));
                }
                generator.Verify(g => g.GetWriter(It.Is<TypeProvider>(provider => provider is ModelProvider)),
                    expectedAccessibility is null ? Times.Never() : Times.Once());
            }
            finally
            {
                Directory.Delete(outputPath, recursive: true);
            }
        }

        [Test]
        public void ExecuteAsync_ResetsPreWriteNamespaceShortenerWhenWriterThrows()
        {
            bool shortenerWasActiveDuringWrite = false;
            var provider = new SimpleTestTypeProvider();
            var mockGenerator = MockHelpers.LoadMockGenerator(
                configuration: """{ "unreferenced-types-handling": "keepAll" }""",
                createOutputLibrary: () => new SimpleTestOutputLibrary(provider));
            mockGenerator
                .Setup(g => g.GetWriter(It.IsAny<TypeProvider>()))
                .Returns(() =>
                {
                    shortenerWasActiveDuringWrite = PreWriteNamespaceShortener.Current is not null;
                    throw new InvalidOperationException("Simulated write failure");
                });

            var csharpGen = new CSharpGen();

            Assert.ThrowsAsync<InvalidOperationException>(async () => await csharpGen.ExecuteAsync());
            Assert.That(shortenerWasActiveDuringWrite, Is.True);
            Assert.That(PreWriteNamespaceShortener.Current, Is.Null);
        }

        private sealed class SimpleTestOutputLibrary(TypeProvider provider) : OutputLibrary
        {
            protected override TypeProvider[] BuildTypeProviders() => [provider];
        }

        private sealed class SimpleTestTypeProvider : TypeProvider
        {
            protected override string BuildRelativeFilePath() => "SimpleTestType.cs";
            protected override string BuildName() => "SimpleTestType";
            protected override TypeSignatureModifiers BuildDeclarationModifiers() =>
                TypeSignatureModifiers.Public | TypeSignatureModifiers.Class;
        }
    }
}
