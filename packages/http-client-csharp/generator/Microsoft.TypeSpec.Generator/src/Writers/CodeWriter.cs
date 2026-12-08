// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator
{
    internal sealed partial class CodeWriter : IDisposable
    {
        private const char _newLine = '\n';
        private const char _space = ' ';

        private readonly HashSet<string> _usingNamespaces = new HashSet<string>();

        private readonly Stack<CodeScope> _scopes;
        private readonly HashSet<string>? _collectedDeclarations;
        private readonly Dictionary<(CodeWriterDeclaration Declaration, CodeScope Scope), string>? _dryRunActualNames;
        private string? _currentNamespace;
        private TypeScopeBlockedNames? _blockedTypeNames;
        private HashSet<string>? _enclosingTypeMetadataNames;
        private List<(string Name, int Arity, string Namespace)>? _optimisticShortenedTypes;
        private UnsafeBufferSequence? _builder;
        private bool _atBeginningOfLine;
        private bool _writingXmlDocumentation;
        private bool _writingSimpleTypeCref;
        private bool _writingNewInstance;
        private bool _writingTypeOnlyPosition;
        private bool _writingAttributeType;
        private bool _writingStaticReceiver;
        private int _suppressShorteningDepth;

        internal bool AllowMultiNamespaceShortening { get; set; }
        internal HashSet<string> UsingNamespaces => _usingNamespaces;
        internal CodeWriter()
        {
            _builder = new UnsafeBufferSequence(1024);

            _scopes = new Stack<CodeScope>();
            _scopes.Push(new CodeScope(this, "", false, 0));
            _atBeginningOfLine = true;
        }

        internal CodeWriter(HashSet<string> collectedDeclarations)
        {
            _collectedDeclarations = collectedDeclarations;
            _dryRunActualNames = new();
            _scopes = new Stack<CodeScope>();
            _scopes.Push(new CodeScope(this, "", false, 0));
            _atBeginningOfLine = true;
        }

        public CodeScope Scope(FormattableString line, string start = "{", string end = "}", bool newLine = true)
        {
            CodeScope codeWriterScope = new CodeScope(this, end, newLine, _scopes.Peek().Depth + 1);
            WriteLine(line);
            WriteRawLine(start);
            _scopes.Push(codeWriterScope);
            return codeWriterScope;
        }

        public CodeScope Scope()
        {
            return ScopeRaw();
        }

        internal CodeScope ScopeRaw(string start = "{", string end = "}", bool newLine = true)
        {
            WriteRawLine(start);
            CodeScope codeWriterScope = new CodeScope(this, end, newLine, _scopes.Peek().Depth + 1);
            _scopes.Push(codeWriterScope);
            return codeWriterScope;
        }

        public CodeScope SetNamespace(string @namespace)
        {
            _currentNamespace = @namespace;
            WriteLine($"namespace {@namespace}");
            return Scope();
        }

        internal void SetTypeProvider(TypeProvider provider, bool allowMultiNamespaceShortening = true)
        {
            _blockedTypeNames = PreWriteNamespaceShortener.Current?.CollectBlockedNames(provider);
            AllowMultiNamespaceShortening = allowMultiNamespaceShortening;
            _enclosingTypeMetadataNames = new HashSet<string>(StringComparer.Ordinal);
            var owner = provider.SerializationProviderOwner ?? provider;
            _enclosingTypeMetadataNames.Add(CompilationTypeNameIndex.GetFullMetadataName(owner.Type));
            for (var declaring = owner.DeclaringTypeProvider; declaring is not null; declaring = declaring.DeclaringTypeProvider)
            {
                _enclosingTypeMetadataNames.Add(CompilationTypeNameIndex.GetFullMetadataName(declaring.Type));
            }
        }

        internal bool IsEnclosingType(string metadataName) =>
            _enclosingTypeMetadataNames is not null && _enclosingTypeMetadataNames.Contains(metadataName);

        internal void RecordOptimisticShortenedType(string name, int arity, string @namespace)
        {
            _optimisticShortenedTypes ??= new List<(string, int, string)>();
            _optimisticShortenedTypes.Add((name, arity, @namespace));
        }

        internal bool HasOptimisticNamespaceConflict() =>
            _optimisticShortenedTypes is { Count: > 0 } &&
            PreWriteNamespaceShortener.Current?.HasOptimisticConflict(_optimisticShortenedTypes, _currentNamespace, _usingNamespaces) == true;

        internal IDisposable SuppressNamespaceShortening()
        {
            _suppressShorteningDepth++;
            return Disposable.Create(() => _suppressShorteningDepth--);
        }

        internal void WriteAttributeType(CSharpType type)
        {
            var previous = _writingAttributeType;
            _writingAttributeType = true;
            try
            {
                AppendType(type, false, false);
            }
            finally
            {
                _writingAttributeType = previous;
            }
        }

        internal void AppendSimpleTypeCref(CSharpType type)
        {
            var previousCref = _writingSimpleTypeCref;
            _writingSimpleTypeCref = true;
            try
            {
                AppendType(type, false, false);
            }
            finally
            {
                _writingSimpleTypeCref = previousCref;
            }
        }

        internal void AppendStaticReceiverType(CSharpType type)
        {
            var previous = _writingStaticReceiver;
            _writingStaticReceiver = true;
            try
            {
                AppendType(type, false, false);
            }
            finally
            {
                _writingStaticReceiver = previous;
            }
        }

        internal void AppendTypeOnly(CSharpType type)
        {
            var previous = _writingTypeOnlyPosition;
            _writingTypeOnlyPosition = true;
            try
            {
                AppendType(type, false, false);
            }
            finally
            {
                _writingTypeOnlyPosition = previous;
            }
        }

        internal bool IsIdentifierInScope(string identifier)
        {
            if (_scopes.TryPeek(out var currentScope) && currentScope.AllDefinedIdentifiers.Contains(identifier))
            {
                return true;
            }

            foreach (CodeScope codeWriterScope in _scopes)
            {
                if (codeWriterScope.Identifiers.Contains(identifier))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsFollowedByQuestionMark(string format, ReadOnlySpan<char> placeholderSpan)
        {
            // placeholderSpan is a slice of format (between '{' and '}'); check the char right after '}'.
            var start = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(format.AsSpan()), format.Length);
            var offset = (int)System.Runtime.CompilerServices.Unsafe.ByteOffset(
                ref System.Runtime.InteropServices.MemoryMarshal.GetReference(start),
                ref System.Runtime.InteropServices.MemoryMarshal.GetReference(placeholderSpan)) / sizeof(char);
            var afterCloseBrace = offset + placeholderSpan.Length + 1;
            return (uint)afterCloseBrace < (uint)format.Length && format[afterCloseBrace] == '?';
        }

        public CodeWriter Append(FormattableString formattableString)
        {
            if (formattableString.ArgumentCount == 0)
            {
                return AppendRaw(formattableString.ToString());
            }

            const string literalFormatString = ":L";
            const string declarationFormatString = ":D"; // :D :)
            const string identifierFormatString = ":I";
            const string crefFormatString = ":C"; // wraps content into "see cref" tag, available only in xmlDoc
            var format = formattableString.Format;
            foreach ((var span, bool isLiteral, int index) in StringExtensions.GetFormattableStringFormatParts(format))
            {
                if (isLiteral)
                {
                    AppendRaw(span);
                    continue;
                }

                var argument = formattableString.GetArgument(index);
                var isDeclaration = span.EndsWith(declarationFormatString);
                var isIdentifier = span.EndsWith(identifierFormatString);
                var isLiteralFormat = span.EndsWith(literalFormatString);
                var isCref = span.EndsWith(crefFormatString);

                if (isCref)
                {
                    if (!_writingXmlDocumentation)
                    {
                        throw new InvalidOperationException($"':C' formatter can be used only inside XmlDoc");
                    }

                    switch (argument)
                    {
                        case Type t:
                            AppendTypeForCRef(new CSharpType(t));
                            break;
                        case CSharpType t:
                            AppendTypeForCRef(t);
                            break;
                        default:
                            Append($"<see cref=\"{argument}\"/>");
                            break;
                    }

                    continue;
                }

                switch (argument)
                {
                    case IEnumerable<FormattableString> fss:
                        foreach (var fs in fss)
                        {
                            Append(fs);
                        }
                        break;
                    case FormattableString fs:
                        Append(fs);
                        break;
                    case Type t:
                        if (_writingXmlDocumentation)
                        {
                            AppendSimpleTypeCref(new CSharpType(t));
                        }
                        else
                        {
                            AppendType(new CSharpType(t), false, false);
                        }
                        break;
                    case CSharpType t:
                        if (_writingXmlDocumentation && !isDeclaration)
                        {
                            AppendSimpleTypeCref(t);
                        }
                        else
                        {
                            AppendType(t, isDeclaration, false);
                        }
                        break;
                    case CodeWriterDeclaration declaration when isDeclaration:
                        WriteDeclaration(declaration);
                        break;
                    case CodeWriterDeclaration declaration:
                        Append(declaration);
                        break;
                    case ValueExpression expression:
                        expression.Write(this);
                        break;
                    case var _ when isLiteralFormat:
                        Literal(argument).Write(this);
                        break;
                    case DateTimeOffset dto:
                        //windows and linux us different default dto ToString so we need to be explicit here
                        //using 02/03/0001 04:05:06 +00:00
                        AppendRaw(dto.ToString("MM/dd/yyyy HH:mm:ss zzz"));
                        break;
                    default:
                        string? s = argument?.ToString();
                        if (s == null)
                        {
                            throw new ArgumentNullException(index.ToString());
                        }

                        if (isDeclaration)
                        {
                            WriteDeclaration(s);
                        }
                        else if (isIdentifier)
                        {
                            WriteIdentifier(s);
                        }
                        else
                        {
                            AppendRaw(s);
                        }
                        break;
                }
            }

            return this;
        }

        public void WriteMethod(MethodProvider method)
        {
            ArgumentNullException.ThrowIfNull(method, nameof(method));

            using (WriteXmlDocs(method.XmlDocs))
            {
                using var containment = SuppressWarnings(ExperimentalApiHelpers.GetAttributeSuppressions(method.Signature.Attributes), emitDirectives: false);
                using var warnings = SuppressWarnings(ExperimentalApiHelpers.MergeSuppressions(method.Suppressions, GetSignatureSuppressions(method.Signature)));
                if (method.BodyStatements is { } body)
                {
                    using (WriteMethodDeclaration(method.Signature))
                    {
                        body.Write(this);
                    }
                }
                else if (method.BodyExpression is { } expression)
                {
                    using (WriteMethodDeclarationNoScope(method.Signature))
                    {
                        AppendRaw(" => ");
                        expression.Write(this);
                        WriteRawLine(";");
                    }
                }
                else if (method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Partial)
                    || method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Abstract))
                {
                    using (WriteMethodDeclarationNoScope(method.Signature))
                    {
                        WriteRawLine(";");
                    }
                }
            }
        }

        public void WriteConstructor(ConstructorProvider ctor)
        {
            ArgumentNullException.ThrowIfNull(ctor, nameof(ctor));

            using (WriteXmlDocs(ctor.XmlDocs))
            {
                using var containment = SuppressWarnings(ExperimentalApiHelpers.GetAttributeSuppressions(ctor.Signature.Attributes), emitDirectives: false);
                using var warnings = SuppressWarnings(ExperimentalApiHelpers.MergeSuppressions(ctor.Suppressions, GetSignatureSuppressions(ctor.Signature)));
                if (ctor.BodyStatements is { } body)
                {
                    using (WriteMethodDeclaration(ctor.Signature))
                    {
                        body.Write(this);
                    }
                }
                else if (ctor.BodyExpression is { } expression)
                {
                    using (WriteMethodDeclarationNoScope(ctor.Signature))
                    {
                        AppendRaw(" => ");
                        expression.Write(this);
                        WriteRawLine(";");
                    }
                }
            }
        }

        internal IDisposable WriteXmlDocs(XmlDocProvider? docs)
        {
            var scope = AmbientScope();
            if (CodeModelGenerator.Instance.Configuration.DisableXmlDocs || docs is null)
            {
                return scope;
            }

            WriteXmlDocsNoScope(docs);
            return scope;
        }

        internal void WriteXmlDocsNoScope(XmlDocProvider? docs)
        {
            if (CodeModelGenerator.Instance.Configuration.DisableXmlDocs || docs is null)
            {
                return;
            }

            if (docs.Inherit is not null)
            {
                docs.Inherit.Write(this);
                return; //skip all other docs
            }

            if (docs.Summary is not null)
            {
                docs.Summary.Write(this);
            }

            foreach (var param in docs.Parameters)
            {
                param.Write(this);
            }

            foreach (var exception in docs.Exceptions)
            {
                exception.Write(this);
            }

            if (docs.Returns is not null)
            {
                docs.Returns.Write(this);
            }
        }

        public void WriteProperty(PropertyProvider property)
        {
            using var containment = SuppressWarnings(ExperimentalApiHelpers.GetAttributeSuppressions(property.Attributes), emitDirectives: false);
            using var warnings = SuppressWarnings(ExperimentalApiHelpers.MergeSuppressions(
                property.Suppressions, ExperimentalApiHelpers.GetReferenceSuppressions(property.Type),
                ExperimentalApiHelpers.GetReferenceSuppressions(property.InputProperty?.Type)));
            WriteXmlDocsNoScope(property.XmlDocs);

            if (property.Attributes.Count > 0)
            {
                foreach (var attr in property.Attributes)
                {
                    attr.Write(this);
                    WriteLine();
                }
            }

            CodeScope? indexerScope = null;

            var modifiers = property.Modifiers;
            AppendRawIf("public ", modifiers.HasFlag(MethodSignatureModifiers.Public))
                .AppendRawIf("private ", modifiers.HasFlag(MethodSignatureModifiers.Private))
                .AppendRawIf("protected ", modifiers.HasFlag(MethodSignatureModifiers.Protected))
                .AppendRawIf("internal ", modifiers.HasFlag(MethodSignatureModifiers.Internal))
                .AppendRawIf("new ", modifiers.HasFlag(MethodSignatureModifiers.New))
                .AppendRawIf("sealed ", modifiers.HasFlag(MethodSignatureModifiers.Sealed))
                .AppendRawIf("override ", modifiers.HasFlag(MethodSignatureModifiers.Override))
                .AppendRawIf("static ", modifiers.HasFlag(MethodSignatureModifiers.Static))
                .AppendRawIf("virtual ", modifiers.HasFlag(MethodSignatureModifiers.Virtual));

            AppendRawIf("ref ", property.IsRef);

            AppendTypeOnly(property.Type);
            AppendRaw(" ");

            if (property.ExplicitInterface is not null)
            {
                Append($"{property.ExplicitInterface}.");
            }
            if (property is IndexPropertyProvider indexer)
            {
                indexerScope = AmbientScope();
                Append($"{indexer.Name}[{indexer.IndexerParameter.Type} {indexer.IndexerParameter.AsVariable().Declaration}]");
            }
            else
            {
                Append($"{property.Name:I}");
            }

            switch (property.Body)
            {
                case ExpressionPropertyBody(var getter, var setter):
                    if (setter is null)
                    {
                        getter.Write(AppendRaw(" => "));
                        AppendRaw(";");
                    }
                    else
                    {
                        WriteLine();
                        using (var scope = ScopeRaw(newLine: false))
                        {
                            getter.Write(AppendRaw("get => "));
                            WriteRawLine(";");
                            _collectedDeclarations?.Add("value");
                            setter.Write(AppendRaw("set => "));
                            WriteRawLine(";");
                        }
                    }
                    break;
                case AutoPropertyBody(var hasSetter, var setterModifiers, var initialization):
                    AppendRaw(" { get;");
                    if (hasSetter)
                    {
                        AppendRaw(" ");
                        WritePropertyAccessorModifiers(setterModifiers);
                        AppendRaw("set;");
                    }
                    AppendRaw(" }");
                    if (initialization is not null)
                    {
                        initialization.Write(AppendRaw(" = "));
                        AppendRaw(";");
                    }
                    break;
                case MethodPropertyBody(var getter, var setter, var setterModifiers):
                    WriteLine();
                    using (ScopeRaw(newLine: false))
                    {
                        // write getter
                        WriteMethodPropertyAccessor("get", getter);
                        // write setter
                        if (setter is not null)
                        {
                            _collectedDeclarations?.Add("value");
                            WriteMethodPropertyAccessor("set", setter, setterModifiers);
                        }
                    }
                    break;
                default:
                    throw new InvalidOperationException($"Unhandled property body type {property.Body}");
            }

            indexerScope?.Dispose();
            WriteLine();

            void WriteMethodPropertyAccessor(string name, MethodBodyStatement body, MethodSignatureModifiers modifiers = MethodSignatureModifiers.None)
            {
                WritePropertyAccessorModifiers(modifiers);
                WriteLine($"{name}");
                using (Scope())
                {
                    body.Write(this);
                }
            }

            void WritePropertyAccessorModifiers(MethodSignatureModifiers modifiers)
            {
                AppendRawIf("protected ", modifiers.HasFlag(MethodSignatureModifiers.Protected))
                    .AppendRawIf("internal ", modifiers.HasFlag(MethodSignatureModifiers.Internal))
                    .AppendRawIf("private ", modifiers.HasFlag(MethodSignatureModifiers.Private));
            }
        }

        public void UseNamespace(string @namespace)
        {
            if (_collectedDeclarations is not null || _currentNamespace == @namespace)
            {
                return;
            }

            _usingNamespaces.Add(@namespace);
        }

        public CodeWriter AppendIf(FormattableString formattableString, bool condition)
        {
            if (condition)
            {
                Append(formattableString);
            }

            return this;
        }

        public CodeWriter AppendRawIf(string str, bool condition)
        {
            if (condition)
            {
                AppendRaw(str);
            }

            return this;
        }

        public void WriteParameter(ParameterProvider parameter)
        {
            for (int i = 0; i < parameter.Attributes.Count; i++)
            {
                if (i > 0)
                {
                    AppendRaw(" ");
                }
                parameter.Attributes[i].Write(this);
            }
            if (parameter.Attributes.Count > 0)
            {
                AppendRaw(" ");
            }

            AppendRawIf("out ", parameter.IsOut);
            AppendRawIf("in ", parameter.IsIn);
            AppendRawIf("ref ", parameter.IsRef);
            AppendRawIf("params ", parameter.IsParams);

            AppendTypeOnly(parameter.Type);
            Append($" {parameter.AsVariable().Declaration}");
            if (parameter.DefaultValue != null)
            {
                AppendRaw(" = ");
                var defaultValue = parameter.DefaultValue;
                if (defaultValue is CastExpression cast && cast.Type.Equals(parameter.Type))
                {
                    var isDefault = cast.Inner is KeywordExpression { Keyword: "default", Expression: null };
                    var isNull = cast.Inner is KeywordExpression { Keyword: "null", Expression: null } or LiteralExpression { Literal: null };
                    var acceptsNull = (parameter.Type.IsNullable || !parameter.Type.IsValueType) &&
                        !(parameter.Type.IsFrameworkType && parameter.Type.FrameworkType.IsGenericParameter);
                    if (isDefault || (isNull && acceptsNull))
                    {
                        defaultValue = cast.Inner;
                    }
                }
                defaultValue.Write(this);
            }
        }

        public CodeWriter WriteField(FieldProvider field)
        {
            using var containment = SuppressWarnings(ExperimentalApiHelpers.GetAttributeSuppressions(field.Attributes), emitDirectives: false);
            using var warnings = SuppressWarnings(ExperimentalApiHelpers.MergeSuppressions(
                field.Suppressions, ExperimentalApiHelpers.GetReferenceSuppressions(field.Type, includeFrameworkTypes: true)));
            WriteXmlDocsNoScope(field.XmlDocs);

            if (field.Attributes.Count > 0)
            {
                foreach (var attr in field.Attributes)
                {
                    attr.Write(this);
                    WriteLine();
                }
            }

            var modifiers = field.Modifiers;

            AppendRaw(modifiers.HasFlag(FieldModifiers.Public) ? "public " : (modifiers.HasFlag(FieldModifiers.Internal) ? "internal " : "private "))
                .AppendRawIf("protected ", modifiers.HasFlag(FieldModifiers.Protected))
                .AppendRawIf("const ", modifiers.HasFlag(FieldModifiers.Const))
                .AppendRawIf("static ", modifiers.HasFlag(FieldModifiers.Static))
                .AppendRawIf("readonly ", modifiers.HasFlag(FieldModifiers.ReadOnly));

            if (field.Declaration.HasBeenDeclared(_scopes))
            {
                AppendTypeOnly(field.Type);
                Append($" {field.Declaration:I}");
            }
            else
            {
                AppendTypeOnly(field.Type);
                Append($" {field.Declaration:D}");
            }

            if (field.InitializationValue != null)
            {
                AppendRaw(" = ");
                field.InitializationValue.Write(this);
            }

            return WriteLine($";");
        }

        internal string GetTemporaryVariable(string s)
        {
            if (IsAvailable(s))
            {
                return s;
            }

            for (int i = 0; i < 100; i++)
            {
                var name = s + i;
                if (IsAvailable(name))
                {
                    return name;
                }
            }
            throw new InvalidOperationException("Can't find suitable variable name.");
        }

        private bool IsAvailable(string s)
        {
            if (_scopes.TryPeek(out var currentScope))
            {
                if (currentScope.AllDefinedIdentifiers.Contains(s))
                {
                    return false;
                }
            }

            foreach (CodeScope codeWriterScope in _scopes)
            {
                if (codeWriterScope.Identifiers.Contains(s))
                {
                    return false;
                }
            }

            return true;
        }

        private void AppendTypeForCRef(CSharpType type)
        {
            if (ProviderReferenceMapAnalyzer.IsRemovedTypeReference(type))
            {
                AppendRaw("<c>");
                AppendType(type, false, false);
                AppendRaw("</c>");
                return;
            }

            // Because of the limitations of type cref in XmlDoc
            // we add "?" nullability operator after `cref` block
            var isNullable = type is { IsNullable: true, IsValueType: true };
            var arguments = type.IsGenericType ? type.Arguments : null;

            type = type.WithNullable(false);
            if (type.IsGenericType)
            {
                type = type.GetGenericTypeDefinition();
            }

            AppendRaw($"<see cref=\"");
            AppendSimpleTypeCref(type);
            AppendRaw($"\"/>");

            if (isNullable)
            {
                AppendRaw("?");
            }

            if (arguments is not null)
            {
                for (int i = 0; i < arguments.Count; i++)
                {
                    var argument = arguments[i];
                    if (argument is { IsFrameworkType: true, FrameworkType.IsGenericParameter: true })
                    {
                        continue;
                    }

                    AppendRaw(" where <c>");
                    AppendType(type.Arguments[i], false, false);
                    AppendRaw("</c> is");
                    if (argument.IsArray)
                    {
                        AppendRaw(" an array of type ");
                        argument = argument.ElementType;
                    }
                    else
                    {
                        AppendRaw(" of type ");
                    }

                    // If argument type is non-generic, we can provide "see cref" for it
                    // Otherwise, just write its name
                    if (argument.IsGenericType)
                    {
                        AppendRaw("<c>");
                        AppendType(argument, false, true);
                        AppendRaw("</c>");
                    }
                    else
                    {
                        AppendTypeForCRef(argument);
                    }

                    if (i < arguments.Count - 1)
                    {
                        AppendRaw(",");
                    }
                }
            }
        }

        private void AppendType(CSharpType type, bool isDeclaration, bool writeTypeNameOnly, int genericDepth = 0)
        {
            if (_collectedDeclarations is not null)
            {
                return;
            }
            if (type.IsArray)
            {
                var elementType = type.ElementType;
                while (elementType.IsArray)
                {
                    elementType = elementType.ElementType;
                }
                AppendType(elementType, isDeclaration, writeTypeNameOnly, genericDepth + 1);
                for (var arrayType = type; arrayType.IsArray; arrayType = arrayType.ElementType)
                {
                    AppendRaw("[" + new string(',', arrayType.ArrayRank - 1) + "]");
                }
                return;
            }

            if (type.TryGetCSharpFriendlyName(out var keywordName))
            {
                AppendRaw(keywordName);
                if (type.FrameworkType.IsGenericParameter && type.IsNullable)
                {
                    AppendRaw("?");
                }
            }
            else if (isDeclaration && !type.IsFrameworkType)
            {
                AppendRaw(type.Name);
            }
            else if (writeTypeNameOnly)
            {
                AppendRaw(type.Name);
            }
            else
            {
                UseNamespace(type.Namespace);

                var allowInXml = !_writingXmlDocumentation || _writingSimpleTypeCref;
                var isTypeOnlyPosition = !_writingXmlDocumentation &&
                    (genericDepth > 0 || _writingNewInstance || _writingTypeOnlyPosition);
                var isAttributeType = _writingAttributeType && genericDepth == 0;
                var isStaticReceiver = _writingStaticReceiver && genericDepth == 0 && !_writingXmlDocumentation;
                if (allowInXml &&
                    _suppressShorteningDepth == 0 &&
                    PreWriteNamespaceShortener.Current?.TryGetShortenedName(type, _currentNamespace, _blockedTypeNames, this, isTypeOnlyPosition, isAttributeType, isStaticReceiver, out var shortenedName) == true)
                {
                    AppendRaw(shortenedName);
                }
                else
                {
                    AppendRaw("global::");
                    AppendRaw(type.Namespace);
                    AppendRaw(".");
                    if (type.DeclaringType is not null)
                    {
                        AppendRaw($"{type.DeclaringType.Name}.");
                    }

                    AppendRaw(type.Name);
                }
            }

            if (type.Arguments.Any())
            {
                AppendRaw(_writingXmlDocumentation ? "{" : "<");
                for (int i = 0; i < type.Arguments.Count; i++)
                {
                    AppendType(type.Arguments[i], false, writeTypeNameOnly, genericDepth + 1);
                    if (i != type.Arguments.Count - 1)
                    {
                        AppendRaw(_writingXmlDocumentation ? "," : ", ");
                    }
                }
                AppendRaw(_writingXmlDocumentation ? "}" : ">");
            }

            // Add '?' for nullable value types, but skip if we're writing new instance UNLESS we're inside generic type arguments
            if ((!_writingNewInstance || genericDepth > 0) && !isDeclaration && type is { IsNullable: true, IsValueType: true })
            {
                AppendRaw("?");
            }
        }

        public CodeWriter WriteLine(FormattableString formattableString)
        {
            Append(formattableString);
            return WriteLine();
        }

        public CodeWriter WriteLine() => AppendRawChar(_newLine);

        public CodeWriter WriteRawLine(string str)
        {
            AppendRaw(str);
            return WriteLine();
        }

        public CodeWriter AppendRaw(string str) => AppendRaw(str.AsSpan());

        private CodeWriter AppendRawChar(char c)
        {
            if (_collectedDeclarations is not null)
            {
                return this;
            }

            var destination = _builder!.GetSpan(1);
            destination[0] = c;
            _builder.Advance(1);
            _atBeginningOfLine = true;
            return this;
        }

        private CodeWriter AppendRaw(ReadOnlySpan<char> span)
        {
            if (_collectedDeclarations is not null || span.Length == 0)
            {
                return this;
            }

            AddSpaces(span);

            var destination = _builder!.GetSpan(span.Length);
            span.CopyTo(destination);
            _builder.Advance(span.Length);

            _atBeginningOfLine = span[span.Length - 1] == _newLine;
            return this;
        }

        private void AddSpaces(ReadOnlySpan<char> span)
        {
            // pre-processor directives do not need indentation
            if (span[0] == '#')
            {
                return;
            }

            int spaces = _atBeginningOfLine ? (_scopes.Peek().Depth) * 4 : 0;
            if (spaces == 0)
            {
                return;
            }

            var destination = _builder!.GetSpan(spaces);
            destination.Slice(0, spaces).Fill(_space);
            _builder.Advance(spaces);
        }

        internal CodeWriter WriteIdentifier(string identifier)
        {
            if (_writingXmlDocumentation)
            {
                return AppendRaw(identifier.ToXmlDocIdentifierName());
            }
            if (StringExtensions.IsCSharpKeyword(identifier))
            {
                AppendRaw("@");
            }
            return AppendRaw(identifier);
        }

        internal CodeWriter WriteDeclaration(string declaration)
        {
            foreach (var scope in _scopes)
            {
                scope.AllDefinedIdentifiers.Add(declaration);
            }

            _scopes.Peek().Identifiers.Add(declaration);

            if (_collectedDeclarations is not null)
            {
                _collectedDeclarations.Add(declaration.Length > 0 && declaration[0] == '@' ? declaration[1..] : declaration);
                return this;
            }

            return WriteIdentifier(declaration);
        }

        public CodeWriter WriteDeclaration(CodeWriterDeclaration declaration)
        {
            var currentScope = _scopes.Peek();

            if (_dryRunActualNames is not null)
            {
                if (!TryGetDryRunActualName(declaration, out var actualName))
                {
                    actualName = GetTemporaryVariable(declaration.RequestedName);
                    _dryRunActualNames[(declaration, currentScope)] = actualName;
                }

                return WriteDeclaration(actualName);
            }

            if (!declaration.HasBeenDeclared(_scopes))
            {
                declaration.SetActualName(GetTemporaryVariable(declaration.RequestedName), currentScope);
            }

            return WriteDeclaration(declaration.GetActualName(currentScope));
        }

        private bool TryGetDryRunActualName(CodeWriterDeclaration declaration, out string actualName)
        {
            foreach (var scope in _scopes)
            {
                if (_dryRunActualNames!.TryGetValue((declaration, scope), out actualName!))
                {
                    return true;
                }
            }

            actualName = null!;
            return false;
        }

        public IDisposable WriteMethodDeclaration(MethodSignatureBase methodBase, params string[] disabledWarnings)
        {
            var outerScope = WriteMethodDeclarationNoScope(methodBase, disabledWarnings);
            WriteLine();
            var innerScope = Scope();
            return Disposable.Create(() =>
            {
                innerScope.Dispose();
                outerScope.Dispose();
            });
        }

        public IDisposable WriteMethodDeclarationNoScope(MethodSignatureBase methodBase, params string[] disabledWarnings)
        {
            if (methodBase.NonDocumentComment is { } comment)
            {
                WriteLine($"// {comment}");
            }

            foreach (var attribute in methodBase.Attributes)
            {
                attribute.Write(this);
                WriteLine();
            }

            foreach (var disabledWarning in disabledWarnings)
            {
                WriteLine($"#pragma warning disable {disabledWarning}");
            }

            AppendRawIf("public ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                .AppendRawIf("private ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Private))
                .AppendRawIf("protected ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Protected))
                .AppendRawIf("internal ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Internal))
                .AppendRawIf("static ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Static))
                .AppendRawIf("partial ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Partial));

            if (methodBase is MethodSignature method)
            {
                AppendRawIf("virtual ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Virtual))
                    .AppendRawIf("abstract ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Abstract))
                    .AppendRawIf("sealed ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Sealed))
                    .AppendRawIf("override ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Override))
                    .AppendRawIf("new ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.New))
                    .AppendRawIf("async ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Async));

                var isImplicit = methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Implicit);
                var isImplicitOrExplicit = isImplicit || methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Explicit);
                if (!isImplicitOrExplicit)
                {
                    if (method.ReturnType != null)
                    {
                        AppendTypeOnly(method.ReturnType);
                        AppendRaw(" ");
                    }
                    else
                    {
                        AppendRaw("void ");
                    }
                }

                AppendRawIf("implicit ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Implicit))
                    .AppendRawIf("explicit ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Explicit))
                    .AppendRawIf("operator ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Operator));

                if (method.ExplicitInterface is not null)
                {
                    Append($"{method.ExplicitInterface}.");
                }

                if (isImplicit)
                {
                    // Implicit operator method name is just the return type.
                    // But we need to include the actual CSharpType so that the correct namespace using gets written.
                    if (method.ReturnType is not null)
                    {
                        AppendTypeOnly(method.ReturnType);
                    }
                }
                else
                {
                    Append($"{methodBase.Name}");
                }

                if (method?.GenericArguments != null)
                {
                    AppendRaw("<");
                    for (int i = 0; i < method.GenericArguments.Count; i++)
                    {
                        Append($"{method.GenericArguments[i]}");
                        if (i != method.GenericArguments.Count - 1)
                        {
                            AppendRaw(", ");
                        }
                    }
                    AppendRaw(">");
                }
            }
            else
            {
                Append($"{methodBase.Name}");
            }

            AppendRaw("(")
                .AppendRawIf("this ", methodBase.Modifiers.HasFlag(MethodSignatureModifiers.Extension));

            var outerScope = AmbientScope();

            for (int i = 0; i < methodBase.Parameters.Count; i++)
            {
                WriteParameter(methodBase.Parameters[i]);
                if (i != methodBase.Parameters.Count - 1)
                {
                    AppendRaw(", ");
                }
            }
            Append($")");

            if (methodBase is MethodSignature { GenericParameterConstraints: { } constraints })
            {
                using (ScopeRaw(string.Empty, string.Empty, false))
                {
                    for (int i = 0; i < constraints.Count; i++)
                    {
                        var constraint = constraints[i];
                        constraint.Write(this);
                        if (i < constraints.Count - 1)
                        {
                            AppendRaw(" ");
                        }
                    }
                }
            }

            if (methodBase is ConstructorSignature { Initializer: { } } constructor)
            {
                var (isBase, arguments) = constructor.Initializer;

                if (!isBase || arguments.Any())
                {
                    AppendRaw(isBase ? " : base(" : " : this(");
                    var iterator = arguments.GetEnumerator();
                    if (iterator.MoveNext())
                    {
                        iterator.Current.Write(this);
                        while (iterator.MoveNext())
                        {
                            AppendRaw(", ");
                            iterator.Current.Write(this);
                        }
                    }
                    AppendRaw(")");
                }
            }

            foreach (var disabledWarning in disabledWarnings)
            {
                WriteLine();
                Append($"#pragma warning restore {disabledWarning}");
            }

            return outerScope;
        }

        public override string ToString()
        {
            return ToString(true);
        }

        public string ToString(bool header)
        {
            if (_builder is null)
            {
                return string.Empty;
            }

            var reader = _builder.ExtractReader();
            var totalLength = reader.Length;
            if (totalLength == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder((int)totalLength);
            IEnumerable<string> namespaces = _usingNamespaces
                .OrderByDescending(ns => ns.StartsWith("System"))
                .ThenBy(ns => ns, StringComparer.Ordinal);
            if (header)
            {
                string licenseString = CodeModelGenerator.Instance.LicenseHeader;
                if (!string.IsNullOrEmpty(licenseString))
                {
                    // split license string into lines on new line
                    var lines = licenseString.Split(["\n", "\r\n"], StringSplitOptions.RemoveEmptyEntries);
                    foreach (var line in lines)
                    {
                        builder.Append("// ");
                        builder.Append(line);
                        builder.Append(_newLine);
                    }
                    builder.Append(_newLine);
                }
                builder.Append("// <auto-generated/>");
                builder.Append(_newLine);
                builder.Append(_newLine);
                builder.Append("#nullable disable");
                builder.Append(_newLine);
                builder.Append(_newLine);

                foreach (string ns in namespaces)
                {
                    builder.Append("using ").Append(ns).Append(";").Append(_newLine);
                }

                if (namespaces.Any())
                {
                    builder.Append(_newLine);
                }
            }

            reader.CopyTo(builder, default);
            return builder.ToString();
        }

        private void PopScope(CodeScope expected)
        {
            var actual = _scopes.Pop();
            Debug.Assert(actual == expected);
        }

        public CodeScope AmbientScope()
        {
            var codeWriterScope = new CodeScope(this, null, false, _scopes.Peek().Depth);
            _scopes.Push(codeWriterScope);
            return codeWriterScope;
        }

        internal void Append(CodeWriterDeclaration declaration, bool referenceOnly = false)
        {
            if (_dryRunActualNames is not null)
            {
                if (!referenceOnly && !TryGetDryRunActualName(declaration, out _))
                {
                    WriteDeclaration(declaration);
                }
                return;
            }

            if (declaration.HasBeenDeclared(_scopes))
            {
                WriteIdentifier(declaration.GetActualName(_scopes.Peek()));
            }
            else if (referenceOnly)
            {
                WriteIdentifier(declaration.RequestedName);
            }
            else
            {
                WriteDeclaration(declaration);
            }
        }

        internal void WriteTypeModifiers(TypeSignatureModifiers modifiers)
        {
            AppendRawIf("public ", modifiers.HasFlag(TypeSignatureModifiers.Public))
                .AppendRawIf("internal ", modifiers.HasFlag(TypeSignatureModifiers.Internal))
                .AppendRawIf("private ", modifiers.HasFlag(TypeSignatureModifiers.Private))
                .AppendRawIf("readonly ", modifiers.HasFlag(TypeSignatureModifiers.ReadOnly))
                .AppendRawIf("static ", modifiers.HasFlag(TypeSignatureModifiers.Static))
                .AppendRawIf("sealed ", modifiers.HasFlag(TypeSignatureModifiers.Sealed))
                .AppendRawIf("abstract ", modifiers.HasFlag(TypeSignatureModifiers.Abstract))
                .AppendRawIf("partial ", modifiers.HasFlag(TypeSignatureModifiers.Partial)); // partial must be the last to write otherwise compiler will complain

            AppendRawIf("class ", modifiers.HasFlag(TypeSignatureModifiers.Class))
                .AppendRawIf("struct ", modifiers.HasFlag(TypeSignatureModifiers.Struct))
                .AppendRawIf("enum ", modifiers.HasFlag(TypeSignatureModifiers.Enum))
                .AppendRawIf("interface ", modifiers.HasFlag(TypeSignatureModifiers.Interface));
        }

        public void WriteTypeArguments(IEnumerable<CSharpType>? typeArguments)
        {
            if (typeArguments is null || !typeArguments.Any())
            {
                return;
            }

            AppendRaw("<");
            var iterator = typeArguments.GetEnumerator();
            if (iterator.MoveNext())
            {
                AppendTypeOnly(iterator.Current);
                while (iterator.MoveNext())
                {
                    AppendRaw(", ");
                    AppendTypeOnly(iterator.Current);
                }
            }
            AppendRaw(">");
        }

        public void WriteArguments(IEnumerable<ValueExpression> arguments, bool useSingleLine = true)
        {
            if (useSingleLine)
            {
                AppendRaw("(");
                var iterator = arguments.GetEnumerator();
                if (iterator.MoveNext())
                {
                    iterator.Current.Write(this);
                    while (iterator.MoveNext())
                    {
                        AppendRaw(", ");
                        iterator.Current.Write(this);
                    }
                }
                AppendRaw(")");
            }
            else
            {
                AppendRaw("(");
                var iterator = arguments.GetEnumerator();
                if (iterator.MoveNext())
                {
                    using (ScopeRaw(string.Empty, string.Empty, false))
                    {
                        iterator.Current.Write(this);
                        while (iterator.MoveNext())
                        {
                            WriteRawLine(",");
                            iterator.Current.Write(this);
                        }
                    }
                }
                AppendRaw(")");
            }
        }

        public void Dispose()
        {
            _builder?.Dispose();
        }
    }
}
