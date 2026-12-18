// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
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
