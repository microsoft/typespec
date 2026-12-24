// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using Microsoft.TypeSpec.Generator.Utilities;
using Moq;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.Providers.NamedTypeSymbolProviders
{
    public class SymbolXmlDocumentationTests
    {
        private static IEnumerable<TestCaseData> RenderingCases => new[] {
            new TestCaseData("<summary>  hello world  </summary>", "hello world").SetName("RenderingCase1"),
            new TestCaseData("<summary> before <para> inner </para> after </summary>", "before inner after").SetName("RenderingCase2"),
            new TestCaseData("<summary>one<para> two <b> three </b> four </para>five</summary>", "onetwo three fourfive").SetName("RenderingCase3"),
            new TestCaseData("<summary>line1\n   line2\n</summary>", "line1\n   line2").SetName("RenderingCase4"),
            new TestCaseData("<summary><para> one </para> <para> two </para></summary>", "onetwo").SetName("RenderingCase5"),
            new TestCaseData("<summary><![CDATA[ <raw> & text ]]></summary>", "<raw> & text").SetName("RenderingCase6"),
            new TestCaseData("<summary>A &amp; B &#xA0; &#x85; &#x2003;</summary>", "A & B").SetName("RenderingCase7"),
            new TestCaseData("<summary>Works with <see cref=\"T:System.String\"/>.</summary>", "Works with <see cref=\"System.String\"/>.").SetName("RenderingCase8"),
            new TestCaseData("<summary><see cref=\"M:A.B(System.Int32)\">ignored</see></summary>", "<see cref=\"A.B(System.Int32)\"/>").SetName("RenderingCase9"),
            new TestCaseData("<summary><see cref=\"NoPrefix\"/> <see cref=\":Leading\"/></summary>", "<see cref=\"NoPrefix\"/><see cref=\"Leading\"/>").SetName("RenderingCase10"),
            new TestCaseData("<summary><see cref=\"T:A&lt;T&gt;&amp;B\"/></summary>", "<see cref=\"A<T>&B\"/>").SetName("RenderingCase11"),
            new TestCaseData("<summary><see langword=\"null\"/></summary>", "<see langword=\"null\" />").SetName("RenderingCase12"),
            new TestCaseData("<summary><see cref=\"\" langword=\"null\"/></summary>", "<see cref=\"\" langword=\"null\" />").SetName("RenderingCase13"),
            new TestCaseData("<summary><see langword=\"null\"><b>child</b></see></summary>", $"<see langword=\"null\">{Environment.NewLine}  <b>child</b>{Environment.NewLine}</see>").SetName("RenderingCase14"),
            new TestCaseData("<summary><see langword=\"null\"><b>one</b><b>two</b></see></summary>", $"<see langword=\"null\">{Environment.NewLine}  <b>one</b>{Environment.NewLine}  <b>two</b>{Environment.NewLine}</see>").SetName("RenderingCase15"),
            new TestCaseData("<summary><see xmlns=\"urn:test\" cref=\"T:A\"/></summary>", "<see cref=\"A\"/>").SetName("RenderingCase16"),
            new TestCaseData("<summary><x:see xmlns:x=\"urn:test\" x:cref=\"T:A\"/></summary>", "<x:see xmlns:x=\"urn:test\" x:cref=\"T:A\" />").SetName("RenderingCase17"),
            new TestCaseData("<summary>one<!-- ignored -->two<?pi ignored?>three</summary>", "onetwothree").SetName("RenderingCase18"),
            new TestCaseData("<summary xml:space=\"preserve\"> <para>  inner  </para> </summary>", "inner").SetName("RenderingCase19"),
            new TestCaseData("<summary><paramref name=\"value\"/><c> code </c></summary>", "code").SetName("RenderingCase20"),
            new TestCaseData("<summary> </summary>", "").SetName("RenderingCase21"),
            new TestCaseData("<summary/>", "").SetName("RenderingCase22"),
        };

        [TestCaseSource(nameof(RenderingCases))]
        public void RenderingPreservesOriginalOutput(string xml, string expected)
        {
            Assert.AreEqual(expected, SymbolXmlDocumentation.ProcessElement(XElement.Parse(xml)));
        }

        [Test]
        public void RetrievesXmlOnceAndPreservesFirstMatchSelection()
        {
            var symbol = Symbol("<member><summary>first</summary><summary>second</summary><returns>result</returns><param name='x'>parameter</param><param name='x'>other</param></member>");
            var documentation = SymbolXmlDocumentation.ForSymbol(symbol.Object);
            Assert.AreSame(documentation, SymbolXmlDocumentation.ForSymbol(symbol.Object));
            Assert.AreEqual("first", documentation.GetTag("summary"));
            Assert.AreEqual("result", documentation.GetTag("returns"));
            Assert.AreEqual("parameter", documentation.GetParameter("x"));
            Assert.IsNull(documentation.GetParameter("missing"));
            Assert.AreSame(documentation.GetTag("summary"), documentation.GetTag("summary"));
            VerifySingleRetrieval(symbol);
        }

        [Test]
        public void UnusedDeepParameterDoesNotPreventSummaryRetrieval()
        {
            const int depth = 30000;
            var xml = "<member><summary>safe</summary><remarks><param name='unused'>" +
                string.Concat(Enumerable.Repeat("<nested>", depth)) + "content" +
                string.Concat(Enumerable.Repeat("</nested>", depth)) + "</param></remarks></member>";

            // The original helper selects and renders only the requested summary.
            Assert.AreEqual("safe", XDocument.Parse(xml).Descendants("summary").First().Value.Trim());
            Assert.AreEqual("safe", SymbolXmlDocumentation.ForSymbol(Symbol(xml).Object).GetTag("summary"));
        }

        [Test]
        public void DistinctSymbolsDoNotShareResults()
        {
            var first = Symbol("<member><summary>first</summary></member>");
            var second = Symbol("<member><summary>second</summary></member>");
            Assert.AreEqual("first", SymbolXmlDocumentation.ForSymbol(first.Object).GetTag("summary"));
            Assert.AreEqual("second", SymbolXmlDocumentation.ForSymbol(second.Object).GetTag("summary"));
        }

        [Test]
        public void NamespaceAndParameterMatchingRemainOrdinal()
        {
            var symbol = Symbol("<member><summary xmlns='urn:x'>ignored</summary><summary>kept</summary><param name='Value'>upper</param><param name='value'>lower</param><param xmlns='urn:x' name='missing'>ignored</param></member>");
            var documentation = SymbolXmlDocumentation.ForSymbol(symbol.Object);
            Assert.AreEqual("kept", documentation.GetTag("summary"));
            Assert.AreEqual("upper", documentation.GetParameter("Value"));
            Assert.AreEqual("lower", documentation.GetParameter("value"));
            Assert.IsNull(documentation.GetParameter("missing"));
        }

        [Test]
        public void EmptyAndWhitespacePoliciesRemainDifferentForTagsAndParameters()
        {
            using var diagnosticStream = new MemoryStream();
            using var emitter = new Emitter(diagnosticStream);
            var generator = MockHelpers.LoadMockGenerator();
            generator.SetupGet(g => g.Emitter).Returns(emitter);

            Assert.IsNull(SymbolXmlDocumentation.ForSymbol(Symbol(null).Object).GetTag("summary"));
            Assert.IsNull(SymbolXmlDocumentation.ForSymbol(Symbol("").Object).GetParameter("x"));
            var whitespace = SymbolXmlDocumentation.ForSymbol(Symbol(" ").Object);
            Assert.IsNull(whitespace.GetParameter("x"));
            Assert.IsEmpty(diagnosticStream.ToArray());

            Assert.IsNull(whitespace.GetTag("summary"));
            AssertMalformedDiagnostic(diagnosticStream);
        }

        [TestCase("<member>")]
        [TestCase("<member><summary>A&#x1;B</summary></member>")]
        [TestCase("<member><summary>A]]>B</summary></member>")]
        [TestCase("<member><?xml version='1.0'?><summary>ok</summary></member>")]
        [TestCase("<?xml?><member><summary>ok</summary></member>")]
        public void MalformedXmlReportsErrorDiagnosticOnce(string xml)
        {
            using var diagnosticStream = new MemoryStream();
            using var emitter = new Emitter(diagnosticStream);
            var generator = MockHelpers.LoadMockGenerator();
            generator.SetupGet(g => g.Emitter).Returns(emitter);

            var documentation = SymbolXmlDocumentation.ForSymbol(Symbol(xml).Object);
            Assert.IsNull(documentation.GetTag("summary"));
            Assert.IsNull(documentation.GetParameter("x"));

            AssertMalformedDiagnostic(diagnosticStream);
        }

        [Test]
        public void InvalidUtf16IsNotConvertedToReplacementText()
        {
            using var diagnosticStream = new MemoryStream();
            using var emitter = new Emitter(diagnosticStream);
            var generator = MockHelpers.LoadMockGenerator();
            generator.SetupGet(g => g.Emitter).Returns(emitter);

            var xml = "<member><summary>" + (char)0xd800 + "</summary></member>";
            Assert.IsNull(SymbolXmlDocumentation.ForSymbol(Symbol(xml).Object).GetTag("summary"));
            AssertMalformedDiagnostic(diagnosticStream);
        }

        private static void AssertMalformedDiagnostic(MemoryStream diagnosticStream)
        {
            var lines = Encoding.UTF8.GetString(diagnosticStream.ToArray())
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(1, lines.Length);
            using var doc = JsonDocument.Parse(lines[0]);
            var parameters = doc.RootElement.GetProperty("params");
            Assert.AreEqual(DiagnosticCodes.MalformedXmlDocumentation, parameters.GetProperty("code").GetString());
            Assert.AreEqual("error", parameters.GetProperty("severity").GetString());
            StringAssert.Contains("Failed to parse XML documentation for Example", parameters.GetProperty("message").GetString());
        }

        [Test]
        public void CapturedAppServiceQueriesPreserveOriginalResults()
        {
            var path = Environment.GetEnvironmentVariable("TYPESPEC_XML_CORPUS");
            if (path == null)
            {
                Assert.Ignore("Set TYPESPEC_XML_CORPUS to the local original-helper expectation JSONL.");
            }
            var symbols = new Dictionary<int, ISymbol>();
            foreach (var line in File.ReadLines(path!))
            {
                using var row = JsonDocument.Parse(line);
                var root = row.RootElement;
                var id = root.GetProperty("symbolId").GetInt32();
                if (!symbols.TryGetValue(id, out var symbol))
                {
                    symbol = Symbol(root.GetProperty("xml").GetString()).Object;
                    symbols.Add(id, symbol);
                }
                var selector = root.GetProperty("selector").GetString()!;
                var documentation = SymbolXmlDocumentation.ForSymbol(symbol);
                var actual = root.GetProperty("parameter").GetBoolean() ? documentation.GetParameter(selector) : documentation.GetTag(selector);
                Assert.AreEqual(root.GetProperty("expected").GetString(), actual, $"symbol {id}, selector {selector}");
            }
        }

        private static void VerifySingleRetrieval(Mock<ISymbol> symbol) =>
            symbol.Verify(s => s.GetDocumentationCommentXml(It.IsAny<CultureInfo>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);

        private static Mock<ISymbol> Symbol(string? xml)
        {
            var symbol = new Mock<ISymbol>();
            symbol.Setup(s => s.GetDocumentationCommentXml(It.IsAny<CultureInfo>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(xml);
            symbol.SetupGet(s => s.Name).Returns("Example");
            symbol.SetupGet(s => s.DeclaringSyntaxReferences).Returns(ImmutableArray<SyntaxReference>.Empty);
            return symbol;
        }
    }
}
