// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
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
        private readonly Lazy<Dictionary<string, (string? Text, ExceptionDispatchInfo? Error)>> _entries;

        private SymbolXmlDocumentation(ISymbol symbol)
        {
            var xml = symbol.GetDocumentationCommentXml();
            _empty = string.IsNullOrEmpty(xml);
            _whitespace = string.IsNullOrWhiteSpace(xml);
            _entries = new Lazy<Dictionary<string, (string?, ExceptionDispatchInfo?)>>(() => Parse(symbol, xml!));
        }

        public static SymbolXmlDocumentation ForSymbol(ISymbol symbol) =>
            _cache.GetValue(symbol, static key => new Lazy<SymbolXmlDocumentation>(() => new SymbolXmlDocumentation(key))).Value;

        public string? GetTag(string tag) => _empty ? null : Get("tag:" + tag);

        public string? GetParameter(string name) => _whitespace ? null : Get("param:" + name);

        private string? Get(string key)
        {
            if (_entries.Value.TryGetValue(key, out var entry))
            {
                entry.Error?.Throw();
                return entry.Text;
            }
            return null;
        }

        private static Dictionary<string, (string? Text, ExceptionDispatchInfo? Error)> Parse(ISymbol symbol, string xml)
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

            var entries = new Dictionary<string, (string?, ExceptionDispatchInfo?)>(StringComparer.Ordinal);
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

                string? text = null;
                ExceptionDispatchInfo? error = null;
                try
                {
                    text = ProcessElement(element);
                }
                catch (Exception ex)
                {
                    if (parameter)
                    {
                        // Preserve the old behavior: parameter errors are observed
                        // only when that parameter's documentation is requested.
                        error = ExceptionDispatchInfo.Capture(ex);
                    }
                    else
                    {
                        text = element.Value.Trim();
                    }
                }
                entries.Add(key, (text, error));
            }
            // Retain only processed results, not the parsed DOM or raw XML.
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
