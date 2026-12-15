// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Utilities;

namespace Microsoft.TypeSpec.Generator.Providers
{
    internal sealed class SymbolXmlDocumentation
    {
        // Symbols belong to immutable compilation snapshots. Weak keys let both
        // symbols and documentation go when their compilation is no longer used.
        private static readonly ConditionalWeakTable<ISymbol, SymbolXmlDocumentation> _cache = new();
        private readonly ISymbol _symbol;
        private readonly bool _empty;
        private readonly bool _whitespace;
        private string? _xml;
        private Dictionary<string, Entry>? _entries;

        private SymbolXmlDocumentation(ISymbol symbol)
        {
            _symbol = symbol;
            _xml = symbol.GetDocumentationCommentXml();
            _empty = string.IsNullOrEmpty(_xml);
            _whitespace = string.IsNullOrWhiteSpace(_xml);
        }

        public static SymbolXmlDocumentation ForSymbol(ISymbol symbol) =>
            _cache.GetValue(symbol, static key => new SymbolXmlDocumentation(key));

        public static Scope BeginScope(ISymbol symbol) => new(symbol);

        public readonly struct Scope(ISymbol symbol) : IDisposable
        {
            public void Dispose()
            {
                if (_cache.TryGetValue(symbol, out var cached) &&
                    cached.HasUnprocessedEntries())
                {
                    // Unused elements retain their entire XML tree. Remove only
                    // incomplete entries; fully rendered results can remain cached.
                    _cache.Remove(symbol);
                }
            }
        }

        private bool HasUnprocessedEntries()
        {
            if (_entries is null)
            {
                return false;
            }
            foreach (var entry in _entries.Values)
            {
                if (entry.Element is not null)
                {
                    return true;
                }
            }
            return false;
        }

        public string? GetTag(string tag) => _empty ? null : Get("tag:" + tag);

        public string? GetParameter(string name) => _whitespace ? null : Get("param:" + name);

        private string? Get(string key)
        {
            if (_entries is null)
            {
                _entries = _xml is not null ? Parse(_symbol, _xml) : [];
                _xml = null;
            }
            return _entries.TryGetValue(key, out var entry) ? entry.GetValue() : null;
        }

        private static Dictionary<string, Entry> Parse(ISymbol symbol, string xml)
        {
            XDocument document;
            try
            {
                document = XDocument.Parse(xml);
            }
            catch (XmlException ex)
            {
                var files = new List<string>();
                foreach (var reference in symbol.DeclaringSyntaxReferences)
                {
                    files.Add(reference.SyntaxTree.FilePath);
                }
                CodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                    DiagnosticCodes.MalformedXmlDocumentation,
                    $"Failed to parse XML documentation for {symbol.Name}. " +
                    $"The malformed XML documentation is located in one or more of the following files: {string.Join(',', files)}. {ex.Message}",
                    severity: EmitterDiagnosticSeverity.Error);
                return [];
            }

            var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var element in document.Descendants())
            {
                if (element.Name.NamespaceName.Length != 0)
                {
                    continue;
                }
                string key;
                if (element.Name.LocalName == "param" && element.Attribute("name") is { } name)
                {
                    key = "param:" + name.Value;
                }
                else if (element.Name.LocalName is "summary" or "returns")
                {
                    key = "tag:" + element.Name.LocalName;
                }
                else
                {
                    continue;
                }
                if (entries.ContainsKey(key))
                {
                    continue;
                }

                // Keep the parsed element until requested so unused documentation is not rendered.
                entries.Add(key, new Entry(element));
            }
            return entries;
        }

        internal static string ProcessElement(XElement element)
        {
            var builder = new StringBuilder(128);
            Append(element, builder);
            return builder.ToString();
        }

        private static void Append(XElement element, StringBuilder builder)
        {
            var start = builder.Length;
            foreach (var node in element.Nodes())
            {
                switch (node)
                {
                    case XText text:
                        var value = text.Value;
                        if (builder.Length == start)
                        {
                            var first = 0;
                            while (first < value.Length && char.IsWhiteSpace(value[first]))
                            {
                                first++;
                            }
                            if (first < value.Length)
                            {
                                builder.Append(value.AsSpan(first));
                            }
                        }
                        else
                        {
                            builder.Append(value);
                        }
                        break;
                    case XElement child when child.Name.LocalName == "see":
                        var cref = child.Attribute("cref")?.Value;
                        if (string.IsNullOrEmpty(cref))
                        {
                            builder.Append(child.ToString());
                        }
                        else
                        {
                            var colon = cref.IndexOf(':');
                            builder.Append("<see cref=\"").Append(cref.AsSpan(colon + 1)).Append("\"/>");
                        }
                        break;
                    case XElement child:
                        Append(child, builder);
                        break;
                }
            }

            // Trim trailing whitespace in place without shifting or allocating another builder.
            var end = builder.Length;
            while (end > start && char.IsWhiteSpace(builder[end - 1]))
            {
                end--;
            }
            builder.Length = end;
        }

        private sealed class Entry(XElement element)
        {
            private string? _value;

            public XElement? Element { get; private set; } = element;

            public string GetValue()
            {
                if (Element is { } element)
                {
                    _value = ProcessElement(element);
                    Element = null;
                }
                return _value ?? string.Empty;
            }
        }
    }
}
