// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Microsoft.TypeSpec.Generator.Providers
{
    internal sealed class SymbolXmlDocumentation
    {
        // Symbols belong to immutable compilation snapshots. Weak keys let both
        // symbols and documentation go when their compilation is no longer used.
        private static readonly ConditionalWeakTable<ISymbol, Lazy<SymbolXmlDocumentation>> _cache = new();
        private readonly bool _empty;
        private readonly bool _whitespace;
        private readonly Lazy<Dictionary<string, Lazy<string?>>> _entries;

        private SymbolXmlDocumentation(ISymbol symbol)
        {
            var xml = symbol.GetDocumentationCommentXml();
            _empty = string.IsNullOrEmpty(xml);
            _whitespace = string.IsNullOrWhiteSpace(xml);
            _entries = new Lazy<Dictionary<string, Lazy<string?>>>(() => Parse(symbol, xml!));
        }

        public static SymbolXmlDocumentation ForSymbol(ISymbol symbol) =>
            _cache.GetValue(symbol, static key => new Lazy<SymbolXmlDocumentation>(() => new SymbolXmlDocumentation(key))).Value;

        public static Scope BeginScope(ISymbol symbol) => new(symbol);

        public readonly struct Scope(ISymbol symbol) : IDisposable
        {
            public void Dispose()
            {
                if (_cache.TryGetValue(symbol, out var cached) && cached.IsValueCreated &&
                    cached.Value.HasUnprocessedEntries())
                {
                    // Unrequested elements retain their entire XML tree. Remove only
                    // incomplete entries; fully rendered results can remain cached.
                    _cache.Remove(symbol);
                }
            }
        }

        private bool HasUnprocessedEntries()
        {
            if (!_entries.IsValueCreated)
            {
                return false;
            }
            foreach (var entry in _entries.Value.Values)
            {
                if (!entry.IsValueCreated)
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
            return _entries.Value.TryGetValue(key, out var entry) ? entry.Value : null;
        }

        private static Dictionary<string, Lazy<string?>> Parse(ISymbol symbol, string xml)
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
                throw new InvalidOperationException($"Failed to parse XML documentation for {symbol.Name}. " +
                    $"The malformed XML documentation is located in one or more of the following files: {string.Join(',', files)}", ex);
            }

            var entries = new Dictionary<string, Lazy<string?>>(StringComparer.Ordinal);
            foreach (var element in document.Descendants())
            {
                if (element.Name.NamespaceName.Length != 0)
                {
                    continue;
                }
                string key;
                var parameter = element.Name.LocalName == "param";
                if (parameter && element.Attribute("name") is { } name)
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

                // Keep the parsed element until requested. Lazy releases its factory
                // after evaluation, and avoids rendering unrelated documentation.
                entries.Add(key, new Lazy<string?>(() => ProcessEntry(element, parameter)));
            }
            return entries;
        }

        private static string ProcessEntry(XElement element, bool parameter)
        {
            if (parameter)
            {
                return ProcessElement(element);
            }

            try
            {
                return ProcessElement(element);
            }
            catch (Exception)
            {
                return element.Value.Trim();
            }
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
                        builder.Append(text.Value);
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

            // Each nested element used to return its own trimmed string. Trim
            // that same segment in place instead of allocating another builder.
            var end = builder.Length;
            while (end > start && char.IsWhiteSpace(builder[end - 1]))
            {
                end--;
            }
            var first = start;
            while (first < end && char.IsWhiteSpace(builder[first]))
            {
                first++;
            }
            builder.Length = end;
            if (first > start)
            {
                builder.Remove(start, first - start);
            }
        }
    }
}
