// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.TypeSpec.Generator.ClientModel.Primitives;
using Microsoft.TypeSpec.Generator.ClientModel.Snippets;
using Microsoft.TypeSpec.Generator.ClientModel.Utilities;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.SourceInput;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

#pragma warning disable SCME0004 // FileBinaryContent is evaluation-only.
namespace Microsoft.TypeSpec.Generator.ClientModel.Providers
{
    /// <summary>
    /// This class provides the set of serialization models, methods, and interfaces for a given model.
    /// </summary>
    public partial class MrwSerializationTypeDefinition : TypeProvider
    {
        private const string JsonModelWriteCoreMethodName = "JsonModelWriteCore";
        private const string JsonModelCreateCoreMethodName = "JsonModelCreateCore";
        private const string PersistableModelWriteCoreMethodName = "PersistableModelWriteCore";
        private const string PersistableModelCreateCoreMethodName = "PersistableModelCreateCore";
        private const string DeserializationMethodNamePrefix = "Deserialize";
        private const string WriteAction = "writing";
        private const string ReadAction = "reading";
        private static readonly IReadOnlySet<string> s_createCoreMethodNames = new HashSet<string>
        {
            JsonModelCreateCoreMethodName,
            PersistableModelCreateCoreMethodName
        };
        private readonly ParameterProvider _utf8JsonWriterParameter = new("writer", $"The JSON writer.", typeof(Utf8JsonWriter));
        private readonly ParameterProvider _utf8JsonReaderParameter = new("reader", $"The JSON reader.", typeof(Utf8JsonReader), isRef: true);
        private readonly ParameterProvider _serializationOptionsParameter =
            new("options", $"The client options for reading and writing models.", typeof(ModelReaderWriterOptions));
        private readonly ParameterProvider _jsonElementDeserializationParam =
            new("element", $"The JSON element to deserialize", typeof(JsonElement));
        private readonly ParameterProvider _dataParameter = new("data", $"The data to parse.", typeof(BinaryData));
        private readonly ScopedApi<Utf8JsonWriter> _utf8JsonWriterSnippet;
        private readonly ScopedApi<ModelReaderWriterOptions> _mrwOptionsParameterSnippet;
        private readonly ScopedApi<JsonElement> _jsonElementParameterSnippet;
        private readonly ScopedApi<bool> _isNotEqualToWireConditionSnippet;
        // These interface types depend on _model.Type. Build them lazily so we do not cache a
        // CSharpType before delayed base model resolution has updated the model's inheritance.
        private CSharpType? _jsonModelTInterfaceValue;
        private CSharpType _jsonModelTInterface => _jsonModelTInterfaceValue ??= new CSharpType(typeof(IJsonModel<>), SerializationInterfaceType.Type);
        private CSharpType? _jsonModelObjectInterface;
        private CSharpType? JsonModelObjectInterface => _isStruct ? _jsonModelObjectInterface ??= (CSharpType)typeof(IJsonModel<object>) : null;
        private CSharpType? _persistableModelTInterfaceValue;
        private CSharpType _persistableModelTInterface => _persistableModelTInterfaceValue ??= new CSharpType(typeof(IPersistableModel<>), SerializationInterfaceType.Type);
        private CSharpType? _persistableModelObjectInterface;
        private CSharpType? PersistableModelObjectInterface => _isStruct ? _persistableModelObjectInterface ??= (CSharpType)typeof(IPersistableModel<object>) : null;
        private readonly ModelProvider _model;
        private readonly InputModelType _inputModel;
        private readonly FieldProvider? _rawDataField;
        private readonly Lazy<PropertyProvider?> _additionalBinaryDataProperty;
        private readonly PropertyProvider? _jsonPatchProperty;
        private readonly bool _isStruct;
        private readonly bool _supportsJson;
        private readonly bool _supportsXml;
        private ConstructorProvider? _serializationConstructor;
        // Flag to determine if the model should override the serialization methods
        private bool? _shouldOverrideMethods;
        private bool ShouldOverrideMethods => _shouldOverrideMethods ??= !_isStruct &&
            (_model.BaseModelProvider != null || HasCustomBaseJsonModelWriteCoreMethod());
        private bool ShouldOverrideJsonModelWriteCore => ShouldOverrideMethods &&
            (GetSystemCoreMethodModifiers(JsonModelWriteCoreMethodName, null, typeof(Utf8JsonWriter), typeof(ModelReaderWriterOptions)) is { } systemModifiers
                ? systemModifiers.HasFlag(MethodSignatureModifiers.Override)
                : _model.BaseModelProvider is not SystemObjectModelProvider systemBase ||
                    ModelReaderWriterHelpers.ImplementsModelReaderWriter(systemBase) ||
                    HasCustomBaseJsonModelWriteCoreMethod());
        private bool? _shouldSkipSerializationMethodOverrides;
        private bool ShouldSkipSerializationMethodOverrides => _shouldSkipSerializationMethodOverrides ??= ShouldSkipDerivedSerializationMethodOverrides(_model);
        private readonly Lazy<PropertyProvider[]> _additionalProperties;

        // Unknown discriminator models use their base model as the serialization interface type.
        // This can also touch model.Type, so defer it until serialization method/interface emission.
        private TypeProvider SerializationInterfaceType => _serializationInterfaceType ??= _inputModel.IsUnknownDiscriminatorModel
            ? ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(_inputModel.BaseModel!)!
            : _model;
        private TypeProvider? _serializationInterfaceType;

        private CSharpType RootType => _rootType ??= GetRootModelType();
        private CSharpType? _rootType;

        public MrwSerializationTypeDefinition(InputModelType inputModel, ModelProvider modelProvider)
        {
            _model = modelProvider;
            _jsonPatchProperty = _jsonPatchProperty = modelProvider is ScmModelProvider scmModel
                ? scmModel.BaseJsonPatchProperty.Value
                : null;
            _inputModel = inputModel;
            _isStruct = _model.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Struct);
            _supportsXml = inputModel.Usage.HasFlag(InputModelTypeUsage.Xml);
            _supportsJson = inputModel.Usage.HasFlag(InputModelTypeUsage.Json) || !_supportsXml;
            _rawDataField = _model.Fields.FirstOrDefault(f => f.Name == AdditionalPropertiesHelper.AdditionalBinaryDataPropsFieldName);
            _additionalBinaryDataProperty = new(GetAdditionalBinaryDataPropertiesProp);
            _additionalProperties = new(() => [.. _model.Properties.Where(p => p.IsAdditionalProperties)]);
            _utf8JsonWriterSnippet = _utf8JsonWriterParameter.As<Utf8JsonWriter>();
            _mrwOptionsParameterSnippet = _serializationOptionsParameter.As<ModelReaderWriterOptions>();
            _jsonElementParameterSnippet = _jsonElementDeserializationParam.As<JsonElement>();
            _xmlElementParameterSnippet = _xElementDeserializationParam.As<XElement>();
            _isNotEqualToWireConditionSnippet = _mrwOptionsParameterSnippet.Format().NotEqual(ModelReaderWriterOptionsSnippets.WireFormat);
            _xmlWriterSnippet = _xmlWriterParameter.As<XmlWriter>();
        }

        protected override FormattableString BuildDescription() => _model.Description;

        protected override string BuildNamespace() => _model.Type.Namespace;

        protected override TypeSignatureModifiers BuildDeclarationModifiers() => _model.DeclarationModifiers;

        protected override IReadOnlyList<MethodProvider> BuildMethodsForBackCompatibility(IEnumerable<MethodProvider> originalMethods)
            => [.. originalMethods];

        protected override IReadOnlyList<ConstructorProvider> BuildConstructorsForBackCompatibility(IEnumerable<ConstructorProvider> originalConstructors)
            => [.. originalConstructors];

        private ConstructorProvider SerializationConstructor => _serializationConstructor ??= _model.FullConstructor;
        private PropertyProvider[] AdditionalProperties => _additionalProperties.Value;

        protected override string BuildRelativeFilePath() => Path.Combine("src", "Generated", "Models", $"{Name}.Serialization.cs");

        protected override string BuildName() => _model.Name;

        protected override bool IsSiblingPartial => true;

        protected override CSharpType? BuildBaseType() => _model.BaseType;

        protected override IReadOnlyList<CSharpType> BuildHelperDependencyTypes() => _rawDataField != null || _additionalProperties.Value.Length > 0
            ? [ScmCodeModelGenerator.Instance.TypeFactory.DictionaryInitializationType]
            : [];

        protected override IReadOnlyList<CSharpType> BuildBodyDependencyTypes() =>
            [ScmCodeModelGenerator.Instance.SystemOptionalDefinition.Type, ScmCodeModelGenerator.Instance.ModelSerializationExtensionsDefinition.Type];

        protected override SuppressionStatement[] BuildDisabledFileWarnings()
        {
            if (_model.CanonicalView.Properties.Any(p => ScmModelProvider.IsFileBinaryContentType(p.Type)))
            {
                return [new SuppressionStatement(null, Literal(ScmModelProvider.FileBinaryContentDiagnosticId), ScmModelProvider.ScmEvaluationTypeSuppressionJustification)];
            }
            return [];
        }

        protected override IReadOnlyList<AttributeStatement> BuildAttributes()
        {
            if (_model.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract))
            {
                var unknownVariant = _model.DerivedModels.FirstOrDefault(m => m.IsUnknownDiscriminatorModel);
                if (unknownVariant != null)
                {
                    return [new AttributeStatement(typeof(PersistableModelProxyAttribute), TypeOf(unknownVariant.Type))];
                }
            }
            return [];
        }

        private CSharpType GetRootModelType()
        {
            // Preserve the shipped create-core return type when back compatibility restores a mapped
            // base. The prior contract may have used a covariant model return rather than the mapped
            // framework root type.
            if (_model.BaseModelProvider is SystemObjectModelProvider &&
                GetLastContractCreateCoreReturnType() is { } lastContractReturnType)
            {
                return lastContractReturnType;
            }

            // We need to explicitly use the BaseModelProvider when looking up the root type
            // to account for any customizations that may have changed the base model.
            var returnType = _model.BaseModelProvider?.Type ??
                GetCustomMrwBaseRootType() ??
                Type;
            while (returnType.BaseType != null
                   && IsModelType(returnType.BaseType))
            {
                returnType = returnType.BaseType;
            }

            return returnType;
        }

        private CSharpType? GetLastContractCreateCoreReturnType()
        {
            var returnTypes = new List<CSharpType>();
            var seenMethods = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var provider = _model.LastContractView;
            while (provider is not null && visited.Add(provider.Type.FullyQualifiedName))
            {
                foreach (var method in provider.Methods.Where(method => IsCreateCoreMethod(method.Signature)))
                {
                    // An override on a nearer type supersedes the inherited create-core method.
                    if (!seenMethods.Add(method.Signature.Name))
                    {
                        continue;
                    }
                    if (method.Signature.ReturnType is not { } returnType ||
                        !IsLastContractModelType(returnType))
                    {
                        // A partial match cannot supply a common historical model return type.
                        return null;
                    }
                    returnTypes.Add(returnType);
                }

                if (seenMethods.Count == s_createCoreMethodNames.Count)
                {
                    break;
                }

                var baseType = provider.BaseType;
                if (baseType is null || baseType.IsGenericType)
                {
                    break;
                }

                provider = CodeModelGenerator.Instance.SourceInputModel.FindForTypeInLastContract(
                    baseType.Namespace, baseType.Name, baseType.DeclaringType?.Name);
            }

            var distinctReturnTypes = returnTypes.Distinct(CSharpType.IgnoreNullableComparer).ToArray();
            return distinctReturnTypes.Length == 1 ? distinctReturnTypes[0] : null;
        }

        private bool IsLastContractModelType(CSharpType candidate)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            for (var type = _model.LastContractView?.Type;
                type is not null && visited.Add(type.FullyQualifiedName);
                type = type.BaseType)
            {
                if (type.AreNamesEqual(candidate))
                {
                    return IsAvailableInCurrentContract(candidate);
                }
            }
            return false;
        }

        private bool IsAvailableInCurrentContract(CSharpType candidate)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            for (CSharpType? type = _model.Type;
                type is not null && visited.Add(type.FullyQualifiedName);
                type = type.BaseType)
            {
                if (type.AreNamesEqual(candidate))
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool IsCreateCoreMethod(MethodSignature signature)
        {
            var expectedModifiers = signature.Modifiers.HasFlag(MethodSignatureModifiers.Override)
                ? MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override
                : MethodSignatureModifiers.Protected | MethodSignatureModifiers.Virtual;
            if (HasUnsupportedSignature(signature) ||
                signature.Parameters.Count != 2 ||
                signature.GenericArguments is { Count: > 0 } ||
                signature.ExplicitInterface is not null ||
                signature.Modifiers != expectedModifiers ||
                !IsParameter(signature.Parameters[1], typeof(ModelReaderWriterOptions)))
            {
                return false;
            }

            return signature.Name switch
            {
                JsonModelCreateCoreMethodName =>
                    IsParameter(signature.Parameters[0], typeof(Utf8JsonReader), isRef: true),
                PersistableModelCreateCoreMethodName =>
                    IsParameter(signature.Parameters[0], typeof(BinaryData)),
                _ => false
            };
        }

        private static bool IsParameter(ParameterProvider parameter, Type type, bool isRef = false)
            => parameter.Type.Equals(type) &&
                parameter.IsRef == isRef &&
                !parameter.IsOut &&
                !parameter.IsIn &&
                !parameter.IsParams;

        private static bool IsModelType(CSharpType type)
            => ScmCodeModelGenerator.Instance.TypeFactory.CSharpTypeMap.TryGetValue(type, out var baseProvider) &&
               baseProvider is ModelProvider;

        /// <summary>
        /// Gets the hand-authored base type this model derives from, or <c>null</c> when the base is generated.
        /// </summary>
        private CSharpType? GetCustomSerializationBaseType()
            => _model.BaseModelProvider is null && _model.CustomCodeView?.BaseType is not null
                ? _model.BaseType
                : null;

        /// <summary>
        /// Gets the return type the generated <c>*Core</c> creation methods must use when this model derives
        /// from a hand-authored base, or <c>null</c> when the custom base does not declare those methods.
        /// </summary>
        /// <remarks>
        /// A hand-authored base only dictates the <c>*Core</c> return type when it declares the methods being
        /// overridden, in which case the signatures have to match. A plain base class that merely groups models
        /// together must be ignored, otherwise the generated base declares a wider return type than its derived
        /// overrides and the result only compiles on runtimes that support covariant returns.
        /// </remarks>
        private CSharpType? GetCustomMrwBaseRootType()
            => GetCustomSerializationBaseType() is { } baseType
                ? ModelReaderWriterHelpers.FindMethodInHierarchy(
                    baseType,
                    method => s_createCoreMethodNames.Contains(method.Signature.Name),
                    baseTypesFirst: true)?.Signature.ReturnType
                : null;

        /// <summary>
        /// Determines whether the hand-authored or external base declares a <c>JsonModelWriteCore</c> method that the
        /// generated one can legally override.
        /// </summary>
        /// <remarks>
        /// Matching on the name alone is not enough: a base method that is non-virtual, sealed, declared with a
        /// different signature, or not accessible as <c>protected</c> cannot be overridden, and emitting
        /// <c>override</c> against it produces CS0506/CS0115/CS0507.
        /// </remarks>
        private bool HasCustomBaseJsonModelWriteCoreMethod()
            => (_model.BaseModelProvider is SystemObjectModelProvider ? _model.BaseType : GetCustomSerializationBaseType()) is { } baseType &&
                ModelReaderWriterHelpers.FindMethodInHierarchy(
                    baseType,
                    IsJsonModelWriteCoreSignature,
                    baseTypesFirst: false) is { } method &&
                IsJsonModelWriteCoreMethod(method);

        private static bool IsJsonModelWriteCoreMethod(MethodProvider method)
            => IsJsonModelWriteCoreSignature(method) &&
                (method.Signature.Modifiers &
                    (MethodSignatureModifiers.Public |
                        MethodSignatureModifiers.Internal |
                        MethodSignatureModifiers.Protected |
                        MethodSignatureModifiers.Private)) == MethodSignatureModifiers.Protected &&
                ModelReaderWriterHelpers.IsOverridable(method.Signature.Modifiers);

        private static bool IsJsonModelWriteCoreSignature(MethodProvider method)
            => method.Signature.Name == JsonModelWriteCoreMethodName &&
                !method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Static) &&
                (method.Signature.ReturnType is null || method.Signature.ReturnType.Equals(typeof(void))) &&
                method.Signature.Parameters.Count == 2 &&
                method.Signature.Parameters[0].Type.Equals(typeof(Utf8JsonWriter)) &&
                method.Signature.Parameters[1].Type.Equals(typeof(ModelReaderWriterOptions));

        /// <summary>
        /// Selects the modifier for a core method on a mapped external CLR base. Implementing MRW
        /// interfaces alone does not guarantee that any of the protected core methods exist.
        /// </summary>
        private MethodSignatureModifiers? GetSystemCoreMethodModifiers(string name, CSharpType? returnType, params Type[] parameterTypes)
        {
            if (_isStruct || _model.BaseModelProvider is not SystemObjectModelProvider systemBase || !systemBase.SystemType.IsFrameworkType)
            {
                return null;
            }

            return ResolveSystemCoreMethodModifiers(systemBase, name, returnType, parameterTypes);
        }

        private MethodSignatureModifiers ResolveSystemCoreMethodModifiers(SystemObjectModelProvider systemBase, string name, CSharpType? returnType, Type[] parameterTypes)
        {
            var method = FindSystemCoreMethod(systemBase, name, parameterTypes);
            if (method is null)
            {
                return MethodSignatureModifiers.Protected | MethodSignatureModifiers.Virtual;
            }

            var accessibility = method.IsPublic ? MethodSignatureModifiers.Public : MethodSignatureModifiers.Protected;
            var hasContract = name == JsonModelWriteCoreMethodName
                ? CanUseMappedWriteContract(systemBase, method)
                : ModelReaderWriterHelpers.ImplementsModelReaderWriter(systemBase);
            if (hasContract && !method.IsStatic && method.IsVirtual && !method.IsFinal)
            {
                if (IsCompatibleCoreReturnType(systemBase, method.ReturnType, returnType))
                {
                    return accessibility | MethodSignatureModifiers.Override;
                }
                ReportIncompatibleCreateCore(systemBase, name, returnType, method);
            }

            // An accessible non-overridable method with the same signature would otherwise be hidden
            // implicitly, producing CS0114 when generated code is compiled with warnings as errors.
            return accessibility | MethodSignatureModifiers.New | MethodSignatureModifiers.Virtual;
        }

        private void ReportIncompatibleCreateCore(SystemObjectModelProvider systemBase, string name, CSharpType? returnType, MethodInfo method)
        {
            if (name is not (JsonModelCreateCoreMethodName or PersistableModelCreateCoreMethodName) ||
                (!method.IsAbstract && !method.ReturnType.IsInterface && method.DeclaringType?.IsAssignableFrom(method.ReturnType) != true))
            {
                return;
            }
            var parameters = name == JsonModelCreateCoreMethodName ? _utf8JsonReaderParameter : _dataParameter;
            var signature = new MethodSignature(name, null, MethodSignatureModifiers.None,
                returnType, null, [parameters, _serializationOptionsParameter]);
            if (WillGenerateMethod(signature))
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(DiagnosticCodes.UnsupportedSerialization,
                    $"The mapped base '{systemBase.Type}' declares '{name}' with incompatible return type '{method.ReturnType}'. The generated '{_model.Type}' cannot override that create core with return type '{returnType}'.",
                    _inputModel.CrossLanguageDefinitionId, EmitterDiagnosticSeverity.Error);
            }
        }

        private static MethodInfo? FindSystemCoreMethod(SystemObjectModelProvider systemBase, string name, Type[] parameterTypes)
        {
            // Generated type arguments do not have a runtime Type yet. The definition still
            // exposes slots whose signatures are independent of those arguments.
            for (var type = GetClosedFrameworkType(systemBase.SystemType) ?? systemBase.SystemType.FrameworkType;
                type is not null; type = type.BaseType)
            {
                // GetMethod can choose an unrelated generic overload on a nearer type. Inspect each
                // declaration level and match the actual nongeneric parameter signature instead.
                var method = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(candidate => candidate.Name == name && !candidate.IsGenericMethod &&
                        (candidate.IsPublic || candidate.IsFamily || candidate.IsFamilyOrAssembly) &&
                        candidate.GetParameters() is { } parameters && parameters.Length == parameterTypes.Length &&
                        parameters.Select(parameter => parameter.ParameterType).SequenceEqual(parameterTypes) &&
                        parameters.All(parameter => !parameter.IsOut && !parameter.IsIn));
                if (method is not null)
                {
                    return method;
                }
            }
            return null;
        }

        private static Type? GetClosedFrameworkType(CSharpType type)
        {
            if (!type.IsFrameworkType)
            {
                return null;
            }

            var frameworkType = type.FrameworkType;
            if (frameworkType.IsGenericTypeDefinition)
            {
                if (frameworkType.GetGenericArguments().Length != type.Arguments.Count)
                {
                    return null;
                }
                var arguments = new Type[type.Arguments.Count];
                for (int i = 0; i < arguments.Length; i++)
                {
                    if (GetClosedFrameworkType(type.Arguments[i]) is not { } argument)
                    {
                        return null;
                    }
                    arguments[i] = argument;
                }
                try
                {
                    frameworkType = frameworkType.MakeGenericType(arguments);
                }
                catch (ArgumentException)
                {
                    return null;
                }
            }

            if (frameworkType.ContainsGenericParameters)
            {
                return null;
            }
            // CSharpType represents nullable value types as the underlying type plus a flag.
            return type.IsNullable && frameworkType.IsValueType && Nullable.GetUnderlyingType(frameworkType) is null
                ? typeof(Nullable<>).MakeGenericType(frameworkType)
                : frameworkType;
        }

        private bool CanCallBaseJsonModelWriteCore
        {
            get
            {
                var (inherited, systemBase) = FindInheritedCore(JsonModelWriteCoreMethodName, [_utf8JsonWriterParameter, _serializationOptionsParameter]);
                if (inherited is not null)
                {
                    var modifiers = inherited.Signature.Modifiers;
                    return (modifiers & (MethodSignatureModifiers.Abstract | MethodSignatureModifiers.Static)) == 0 &&
                        (inherited.Signature.ReturnType is null || inherited.Signature.ReturnType.Equals(typeof(void)));
                }
                return systemBase is { SystemType.IsFrameworkType: true }
                    ? FindSystemCoreMethod(systemBase, JsonModelWriteCoreMethodName, [typeof(Utf8JsonWriter), typeof(ModelReaderWriterOptions)]) is
                        { IsStatic: false, IsAbstract: false, IsVirtual: true, ReturnType: var returnType } method && returnType == typeof(void) &&
                        CanUseMappedWriteContract(systemBase, method)
                    : ShouldOverrideJsonModelWriteCore;
            }
        }

        private bool CanUseMappedWriteContract(SystemObjectModelProvider systemBase, MethodInfo method)
            // Reflection can confirm a CLR slot, but cannot establish serialization intent.
            // Preserve non-MRW helpers only when the existing custom-base path recognizes them.
            => ModelReaderWriterHelpers.ImplementsModelReaderWriter(systemBase) ||
                method.IsFamily && method.IsVirtual && !method.IsFinal && HasCustomBaseJsonModelWriteCoreMethod();

        private MethodSignatureModifiers? GetGeneratedBaseCoreMethodModifiers(string name)
        {
            if (_isStruct || _model.BaseModelProvider is null or SystemObjectModelProvider)
            {
                return null;
            }

            // A generated parent may itself override a public system member. Its descendants must
            // retain that accessibility instead of narrowing the next override to protected.
            var parameters = name switch
            {
                JsonModelWriteCoreMethodName => new[] { _utf8JsonWriterParameter, _serializationOptionsParameter },
                JsonModelCreateCoreMethodName => [_utf8JsonReaderParameter, _serializationOptionsParameter],
                PersistableModelCreateCoreMethodName => [_dataParameter, _serializationOptionsParameter],
                _ => [_serializationOptionsParameter],
            };
            var (inherited, systemBase) = FindInheritedCore(name, parameters);
            if (inherited is not null)
            {
                var modifiers = inherited.Signature.Modifiers;
                var accessibility = modifiers & (MethodSignatureModifiers.Public | MethodSignatureModifiers.Protected |
                    MethodSignatureModifiers.Internal | MethodSignatureModifiers.Private);
                return accessibility | (!modifiers.HasFlag(MethodSignatureModifiers.Static) && ModelReaderWriterHelpers.IsOverridable(modifiers)
                    ? MethodSignatureModifiers.Override : MethodSignatureModifiers.New | MethodSignatureModifiers.Virtual);
            }
            if (systemBase is not { SystemType.IsFrameworkType: true })
            {
                return null;
            }
            var parameterTypes = parameters.Select(parameter => parameter.IsRef
                ? parameter.Type.FrameworkType.MakeByRefType() : parameter.Type.FrameworkType).ToArray();
            var returnType = name switch
            {
                JsonModelWriteCoreMethodName => null,
                PersistableModelWriteCoreMethodName => new CSharpType(typeof(BinaryData)),
                _ => RootType,
            };
            return ResolveSystemCoreMethodModifiers(systemBase, name, returnType, parameterTypes);
        }

        private (MethodProvider? Method, SystemObjectModelProvider? SystemBase) FindInheritedCore(string name, ParameterProvider[] parameters)
        {
            var signature = new MethodSignature(name, null, MethodSignatureModifiers.None, null, null, parameters);
            var visited = new HashSet<ModelProvider> { _model };
            for (var parent = _model.BaseModelProvider; parent is not null && visited.Add(parent); parent = parent.BaseModelProvider)
            {
                if (parent is SystemObjectModelProvider systemBase)
                {
                    return (null, systemBase);
                }
                var inherited = (parent.CustomCodeView?.Methods ?? []).FirstOrDefault(method => MatchesCoreSignature(method, signature)) ??
                    parent.SerializationProviders.OfType<MrwSerializationTypeDefinition>().SelectMany(provider => provider.Methods)
                        .FirstOrDefault(method => MatchesCoreSignature(method, signature, includePartial: true));
                if (inherited is null || inherited.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Private) &&
                    !inherited.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Protected))
                {
                    continue;
                }
                return (inherited, null);
            }
            return (null, null);
        }

        // A handwritten partial declaration alone does not establish a slot. The filtered
        // generated Methods collection also contains implementations of matching partial declarations.
        private static bool MatchesCoreSignature(MethodProvider method, MethodSignature signature, bool includePartial = false) =>
            (includePartial || !method.IsPartialMethod) && method.Signature.GenericArguments is not { Count: > 0 } &&
            MethodSignature.MethodSignatureComparer.Equals(method.Signature, signature) &&
            method.Signature.Parameters.Zip(signature.Parameters).All(pair => pair.First.IsRef == pair.Second.IsRef &&
                pair.First.IsIn == pair.Second.IsIn && pair.First.IsOut == pair.Second.IsOut);

        private static bool IsCompatibleCoreReturnType(SystemObjectModelProvider systemBase, Type baseReturnType, CSharpType? returnType)
        {
            if (returnType is null)
            {
                return baseReturnType == typeof(void);
            }

            var expected = new CSharpType(baseReturnType);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            for (var current = returnType; current is not null && visited.Add(current.FullyQualifiedName); current = current.BaseType)
            {
                if (current.AreNamesEqual(expected) ||
                    (baseReturnType.IsGenericTypeDefinition && baseReturnType == systemBase.SystemType.FrameworkType &&
                     current.AreNamesEqual(systemBase.Type)))
                {
                    // On the open definition, a self-returning method denotes the same
                    // constructed mapped base, even if its arguments have no CLR Type yet.
                    return true;
                }

                // Provider-backed CSharpTypes for the mapped base are not reflected types;
                // recover the wrapped CLR identity before checking covariant assignability.
                var runtimeType = GetClosedFrameworkType(current.AreNamesEqual(systemBase.Type) ? systemBase.SystemType : current);
                if (runtimeType is { IsValueType: false } && baseReturnType.IsAssignableFrom(runtimeType))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Determines whether a derived model should skip overriding the generated serialization
        /// <c>*Core</c> methods of its base.
        /// </summary>
        /// <remarks>
        /// External/system base models are represented by a <see cref="SystemObjectModelProvider"/>.
        /// Resolved CLR framework bases are handled per method by <see cref="GetSystemCoreMethodModifiers"/>:
        /// implementing an MRW interface does not itself imply that any core method is overridable.
        /// This fallback preserves the existing behavior for symbol-backed system types and generated
        /// or hand-authored bases where CLR reflection is not available.
        /// </remarks>
        private static bool ShouldSkipDerivedSerializationMethodOverrides(ModelProvider model)
        {
            if (model.BaseModelProvider is null)
            {
                if (model.CustomCodeView?.BaseType is null || model.BaseType is not { } baseType)
                {
                    return true;
                }

                return ModelReaderWriterHelpers.FindMethodInHierarchy(
                        baseType,
                        method => method.Signature.Name == JsonModelCreateCoreMethodName,
                        baseTypesFirst: true) is null &&
                    ModelReaderWriterHelpers.FindMethodInHierarchy(
                        baseType,
                        method => method.Signature.Name == PersistableModelCreateCoreMethodName,
                        baseTypesFirst: true) is null;
            }

            if (model.BaseModelProvider is SystemObjectModelProvider systemBase)
            {
                return !ModelReaderWriterHelpers.ImplementsModelReaderWriter(systemBase);
            }

            return model.BaseModelProvider.ShouldSkipDerivedSerializationMethodOverrides;
        }

        protected override ConstructorProvider[] BuildConstructors()
        {
            List<ConstructorProvider> constructors = new();
            bool ctorWithNoParamsExist = false;

            foreach (var ctor in _model.Constructors)
            {
                var initializationCtorParams = ctor.Signature.Parameters;

                // Check if the model constructor has no parameters
                if (!ctorWithNoParamsExist && !initializationCtorParams.Any())
                {
                    ctorWithNoParamsExist = true;
                }
            }

            // Add an empty constructor if the model doesn't have one
            if (!ctorWithNoParamsExist)
            {
                constructors.Add(BuildEmptyConstructor());
            }

            return [.. constructors];
        }

        /// <summary>
        /// Builds the serialization methods for the model.
        /// </summary>
        /// <returns>A list of serialization and deserialization methods for the model.</returns>
        protected override MethodProvider[] BuildMethods()
        {
            var methods = new List<MethodProvider>();

            if (_supportsJson || _supportsXml)
            {
                // Add PersistableModel serialization methods
                methods.AddRange(
                    BuildPersistableModelCreateCoreMethod(),
                    BuildPersistableModelWriteCoreMethod(),
                    BuildPersistableModelWriteMethod(),
                    BuildPersistableModelCreateMethod(),
                    BuildPersistableModelGetFormatFromOptionsMethod());

                if (!_inputModel.IsUnknownDiscriminatorModel)
                {
                    // cast operators
                    if (ScmCodeModelGenerator.Instance.TypeFactory.RootInputModels.Contains(_inputModel))
                    {
                        methods.Add(BuildImplicitToBinaryContent());
                        // Add internal ToBinaryContent helper for format-specific serialization
                        if (_supportsJson && _supportsXml)
                        {
                            methods.Add(BuildToBinaryContentMethod());
                        }
                    }

                    if (ScmCodeModelGenerator.Instance.TypeFactory.RootOutputModels.Contains(_inputModel))
                    {
                        methods.Add(GetExplicitFromClientResultMethod(_supportsJson, _supportsXml));
                    }
                }

                if (_isStruct)
                {
                    methods.AddRange(
                        BuildPersistableModelWriteMethodObjectDeclaration(),
                        BuildPersistableModelGetFormatFromOptionsObjectDeclaration(),
                        BuildPersistableModelCreateMethodObjectDeclaration());
                }
            }

            // Add JsonModel serialization methods only if the model supports JSON
            if (_supportsJson)
            {
                var jsonModelWriteCoreMethod = BuildJsonModelWriteCoreMethod();
                methods.Add(BuildJsonModelWriteMethod(jsonModelWriteCoreMethod));
                methods.Add(jsonModelWriteCoreMethod);
                // Add JsonModel deserialization methods
                methods.Add(BuildJsonModelCreateMethod());
                methods.Add(BuildJsonModelCreateCoreMethod());
                methods.Add(BuildDeserializationMethod());
                foreach (var union in ScmCodeModelGenerator.Instance.InputLibrary.InputNamespace.Unions
                    .Where(union => union.BaseModel == _inputModel && DiscriminatedUnionSerialization.RequiresEnvelope(union)))
                {
                    methods.AddRange(DiscriminatedUnionSerialization.BuildMethods(union, this));
                }

                if (_isStruct)
                {
                    methods.Add(BuildJsonModelWriteMethodObjectDeclaration());
                    methods.Add(BuildJsonModelCreateMethodObjectDeclaration());
                }
            }

            if (_supportsXml)
            {
                methods.AddRange(
                    BuildXmlWriteMethod(),
                    BuildXmlModelWriteCoreMethod(),
                    BuildXmlDeserializationMethod());
            }

            if (_model is ScmModelProvider { IsDynamicModel: true, HasDynamicProperties: true })
            {
                methods.AddRange(BuildPropagateGetMethod(), BuildPropagateSetMethod());

                // Add helper methods for every qualifying list/array property
                foreach (var prop in GetQualifyingDynamicListProperties())
                {
                    methods.AddRange(BuildTryResolveArrayMethod(prop), BuildActiveItemsMethod(prop));
                }
            }

            foreach (var method in methods.Where(method => method.Signature.Name.StartsWith(DeserializationMethodNamePrefix, StringComparison.Ordinal)))
            {
                method.Update(suppressions: ExperimentalApiHelpers.MergeSuppressions(
                    method.Suppressions,
                    SerializationConstructor.Signature.Parameters.SelectMany(parameter => ExperimentalApiHelpers.GetReferenceSuppressions(parameter.Type)),
                    _inputModel.Properties.SelectMany(property => ExperimentalApiHelpers.GetReferenceSuppressions(property.Type)),
                    ExperimentalApiHelpers.GetReferenceSuppressions(_inputModel.AdditionalProperties),
                    _inputModel.DiscriminatedSubtypes.Values.SelectMany(type => ExperimentalApiHelpers.GetReferenceSuppressions(type))));
            }
            return [.. methods];
        }

        private MethodProvider GetExplicitFromClientResultMethod(bool supportsJson, bool supportsXml)
        {
            if (supportsJson && supportsXml)
            {
                return BuildJsonAndXmlExplicitFromClientResult();
            }

            if (supportsXml)
            {
                return BuildXmlExplicitFromClientResult();
            }

            return BuildExplicitFromClientResult();
        }

        private MethodProvider BuildExplicitFromClientResult()
        {
            var result = new ParameterProvider(
                ScmCodeModelGenerator.Instance.TypeFactory.ClientResponseApi.ResponseParameterName,
                $"The {ScmCodeModelGenerator.Instance.TypeFactory.ClientResponseApi.ClientResponseType:C} to deserialize the {Type:C} from.",
                ScmCodeModelGenerator.Instance.TypeFactory.ClientResponseApi.ClientResponseType);
            var modifiers = MethodSignatureModifiers.Public | MethodSignatureModifiers.Static |
                            MethodSignatureModifiers.Explicit | MethodSignatureModifiers.Operator;
            // using PipelineResponse response = result.GetRawResponse();
            var response = result.ToApi<ClientResponseApi>();
            MethodBodyStatement responseDeclaration;

            // if the GetRawResponse is a no-op we don't need to declare a new variable
            if (response.Original == response.GetRawResponse().Original)
            {
                responseDeclaration = MethodBodyStatement.Empty;
            }
            else
            {
                responseDeclaration = Declare("response", ScmCodeModelGenerator.Instance.TypeFactory.HttpResponseApi.HttpResponseType, result.ToApi<ClientResponseApi>().GetRawResponse(), out var responseVar);
                response = responseVar.ToApi<ClientResponseApi>();
            }

            MethodBodyStatement[] methodBody;

            if (_model is ScmModelProvider { IsDynamicModel: true })
            {
                methodBody =
                [
                    responseDeclaration,
                    Declare("data", typeof(BinaryData), response.Property(nameof(HttpResponseApi.Content)), out var dataVariable),
                    UsingDeclare("document", typeof(JsonDocument), dataVariable.As<BinaryData>().Parse(ModelSerializationExtensionsSnippets.JsonDocumentOptions), out var docVariable),
                    Return(GetDeserializationMethodInvocationForType(_model, docVariable.As<JsonDocument>().RootElement(), dataVariable))
                ];
            }
            else
            {
                methodBody =
                [
                    responseDeclaration,
                    UsingDeclare("document", typeof(JsonDocument), response.Property(nameof(HttpResponseApi.Content)).As<BinaryData>().Parse(ModelSerializationExtensionsSnippets.JsonDocumentOptions), out var docVariable),
                    Return(GetDeserializationMethodInvocationForType(_model, docVariable.As<JsonDocument>().RootElement()))
                ];
            }

            return new MethodProvider(
                new MethodSignature(Type.Name, null, modifiers, Type, null, [result]),
                methodBody,
                this);
        }

        private MethodProvider BuildImplicitToBinaryContent()
        {
            var requestContentType = ScmCodeModelGenerator.Instance.TypeFactory.RequestContentApi.RequestContentType;
            var model = new ParameterProvider(Type.Name.ToVariableName(), $"The {Type:C} to serialize into {requestContentType:C}", Type);
            var modifiers = MethodSignatureModifiers.Public | MethodSignatureModifiers.Static | MethodSignatureModifiers.Implicit | MethodSignatureModifiers.Operator;
            // return BinaryContent.Create(model, ModelSerializationExtensions.WireOptions);
            return new MethodProvider(
                new MethodSignature(ScmCodeModelGenerator.Instance.TypeFactory.RequestContentApi.RequestContentType.FrameworkType.Name, null, modifiers, requestContentType, null, [model]),
                new MethodBodyStatement[]
                {
                    !_isStruct ? new IfStatement(model.Equal(Null)) { Return(Null) } : MethodBodyStatement.Empty,
                    ScmCodeModelGenerator.Instance.TypeFactory.RequestContentApi.ToExpression().Create(model)
                },
                this);
        }

        private MethodProvider BuildToBinaryContentMethod()
        {
            var formatParameter = new ParameterProvider("format", $"The format to use for serialization", typeof(string));

            // ModelReaderWriterOptions options = new ModelReaderWriterOptions(format);
            // return BinaryContent.Create(this, options);
            var requestContentType = ScmCodeModelGenerator.Instance.TypeFactory.RequestContentApi.RequestContentType;
            return new MethodProvider(
                new MethodSignature($"To{requestContentType.Name}", FormattableStringHelpers.FromString($"Converts the model to {requestContentType.Name} using the specified format"), MethodSignatureModifiers.Internal, requestContentType, null, [formatParameter]),
                new MethodBodyStatement[]
                {
                    Declare("options", typeof(ModelReaderWriterOptions), New.Instance(typeof(ModelReaderWriterOptions), formatParameter), out var options),
                    Return(RequestContentApiSnippets.Create(This, options.As<ModelReaderWriterOptions>()))
                },
                this);
        }

        /// <summary>
        /// Builds the types that the model type serialization implements.
        /// </summary>
        /// <returns>An array of <see cref="CSharpType"/> types that the model implements.</returns>
        protected override CSharpType[] BuildImplements()
        {
            var interfaces = new List<CSharpType>();

            if (_supportsJson)
            {
                interfaces.Add(_jsonModelTInterface);
                var jsonModelObjectInterface = JsonModelObjectInterface;
                if (jsonModelObjectInterface != null)
                {
                    interfaces.Add(jsonModelObjectInterface);
                }
            }
            else if (_supportsXml)
            {
                interfaces.Add(_persistableModelTInterface);
                var persistableModelObjectInterface = PersistableModelObjectInterface;
                if (persistableModelObjectInterface != null)
                {
                    interfaces.Add(persistableModelObjectInterface);
                }
            }

            return [.. interfaces];
        }

        /// <summary>
        /// Builds the <see cref="IJsonModel{T}"/> write method for the model.
        /// </summary>
        internal MethodProvider BuildJsonModelWriteMethod(MethodProvider jsonModelWriteCoreMethod)
        {
            // void IJsonModel<T>.Write(Utf8JsonWriter writer, ModelReaderWriterOptions options)
            return new MethodProvider
            (
              new MethodSignature(nameof(IJsonModel<object>.Write), null, MethodSignatureModifiers.None, null, null, [_utf8JsonWriterParameter, _serializationOptionsParameter], ExplicitInterface: _jsonModelTInterface),
              BuildJsonModelWriteMethodBody(jsonModelWriteCoreMethod),
              this
            );
        }

        /// <summary>
        /// Builds the <see cref="IJsonModel{T}"/> write method for the model object.
        /// </summary>
        internal MethodProvider BuildJsonModelWriteMethodObjectDeclaration()
        {
            // void IJsonModel<object>.Write(Utf8JsonWriter writer, ModelReaderWriterOptions options) => ((IJsonModel<T>)this).Write(writer, options);
            var castToT = This.CastTo(_jsonModelTInterface);
            return new MethodProvider
            (
              new MethodSignature(nameof(IJsonModel<object>.Write), null, MethodSignatureModifiers.None, null, null, [_utf8JsonWriterParameter, _serializationOptionsParameter], ExplicitInterface: JsonModelObjectInterface),
              castToT.Invoke(nameof(IJsonModel<object>.Write), [_utf8JsonWriterParameter, _serializationOptionsParameter]),
              this
            );
        }

        /// <summary>
        /// Builds the <see cref="IJsonModel{T}"/> create method for the model object.
        /// </summary>
        internal MethodProvider BuildJsonModelCreateMethodObjectDeclaration()
        {
            // object IJsonModel<object>.Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options) => ((IJsonModel<T>)this).Create(ref reader, options);
            var castToT = This.CastTo(_jsonModelTInterface);
            return new MethodProvider
            (
              new MethodSignature(nameof(IJsonModel<object>.Create), null, MethodSignatureModifiers.None, typeof(object), null, [_utf8JsonReaderParameter, _serializationOptionsParameter], ExplicitInterface: JsonModelObjectInterface),
              castToT.Invoke(nameof(IJsonModel<object>.Create), [_utf8JsonReaderParameter.AsArgument(), _serializationOptionsParameter]),
              this
            );
        }

        /// <summary>
        /// Builds the <see cref="IPersistableModel{T}"/> write method for the model object.
        /// </summary>
        internal MethodProvider BuildPersistableModelWriteMethodObjectDeclaration()
        {
            // BinaryData IPersistableModel<object>.Write(ModelReaderWriterOptions options) => ((IPersistableModel<T>)this).Write(options);
            var castToT = This.CastTo(_persistableModelTInterface);
            var returnType = typeof(BinaryData);
            return new MethodProvider
            (
              new MethodSignature(nameof(IPersistableModel<object>.Write), null, MethodSignatureModifiers.None, returnType, null, [_serializationOptionsParameter], ExplicitInterface: PersistableModelObjectInterface),
              castToT.Invoke(nameof(IPersistableModel<object>.Write), [_serializationOptionsParameter]),
              this
            );
        }

        /// <summary>
        /// Builds the <see cref="IPersistableModel{T}"/> create method for the model object.
        /// </summary>
        internal MethodProvider BuildPersistableModelCreateMethodObjectDeclaration()
        {
            // object IPersistableModel<object>.Create(BinaryData data, ModelReaderWriterOptions options) => ((IPersistableModel<T>)this).Create(data, options);
            var castToT = This.CastTo(_persistableModelTInterface);
            var returnType = typeof(object);
            return new MethodProvider
            (
              new MethodSignature(nameof(IPersistableModel<object>.Create), null, MethodSignatureModifiers.None, returnType, null, [_dataParameter, _serializationOptionsParameter], ExplicitInterface: PersistableModelObjectInterface),
              castToT.Invoke(nameof(IPersistableModel<object>.Create), [_dataParameter, _serializationOptionsParameter]),
              this
            );
        }

        /// <summary>
        /// Builds the <see cref="IJsonModel{T}"/> write core method for the model.
        /// </summary>
        internal MethodProvider BuildJsonModelWriteCoreMethod()
        {
            MethodSignatureModifiers modifiers = _isStruct
                ? MethodSignatureModifiers.Private
                : MethodSignatureModifiers.Protected | MethodSignatureModifiers.Virtual;
            if (GetSystemCoreMethodModifiers(JsonModelWriteCoreMethodName, null, typeof(Utf8JsonWriter), typeof(ModelReaderWriterOptions)) is { } systemModifiers)
            {
                modifiers = systemModifiers;
            }
            else if (GetGeneratedBaseCoreMethodModifiers(JsonModelWriteCoreMethodName) is { } inheritedModifiers)
            {
                modifiers = inheritedModifiers;
            }
            else if (ShouldOverrideJsonModelWriteCore)
            {
                modifiers = MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override;
            }
            var signature = new MethodSignature(JsonModelWriteCoreMethodName, null, modifiers, null, null, [_utf8JsonWriterParameter, _serializationOptionsParameter]);
            // A replaced or suppressed core does not emit this body. Its customization
            // owns the serialization contract instead.
            return new MethodProvider(signature, BuildJsonModelWriteCoreMethodBody(validateBaseWriter: WillGenerateMethod(signature)), this);
        }

        /// <summary>
        /// Builds the <see cref="IPersistableModel{T}"/> write core method for the model.
        /// </summary>
        internal MethodProvider BuildPersistableModelWriteCoreMethod()
        {
            MethodSignatureModifiers modifiers = _isStruct
                ? MethodSignatureModifiers.Private
                : MethodSignatureModifiers.Protected | MethodSignatureModifiers.Virtual;

            if (GetSystemCoreMethodModifiers(PersistableModelWriteCoreMethodName, typeof(BinaryData), typeof(ModelReaderWriterOptions)) is { } systemModifiers)
            {
                modifiers = systemModifiers;
            }
            else if (GetGeneratedBaseCoreMethodModifiers(PersistableModelWriteCoreMethodName) is { } inheritedModifiers)
            {
                modifiers = inheritedModifiers;
            }
            else if (ShouldOverrideMethods && !ShouldSkipSerializationMethodOverrides)
            {
                modifiers = MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override;
            }

            var returnType = typeof(BinaryData);
            // BinaryData PersistableModelWriteCore(ModelReaderWriterOptions options)
            return new MethodProvider
            (
              new MethodSignature(PersistableModelWriteCoreMethodName, null, modifiers, returnType, null, [_serializationOptionsParameter]),
              BuildPersistableModelWriteCoreMethodBody(),
              this
            );
        }

        /// <summary>
        /// Builds the <see cref="IPersistableModel{T}"/> create core method for the model.
        /// </summary>
        internal MethodProvider BuildPersistableModelCreateCoreMethod()
        {
            MethodSignatureModifiers modifiers = _isStruct
                ? MethodSignatureModifiers.Private
                : MethodSignatureModifiers.Protected | MethodSignatureModifiers.Virtual;

            if (GetSystemCoreMethodModifiers(PersistableModelCreateCoreMethodName, RootType, typeof(BinaryData), typeof(ModelReaderWriterOptions)) is { } systemModifiers)
            {
                modifiers = systemModifiers;
            }
            else if (GetGeneratedBaseCoreMethodModifiers(PersistableModelCreateCoreMethodName) is { } inheritedModifiers)
            {
                modifiers = inheritedModifiers;
            }
            else if (ShouldOverrideMethods && !ShouldSkipSerializationMethodOverrides)
            {
                modifiers = MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override;
            }

            // T PersistableModelCreateCore(BinaryData data, ModelReaderWriterOptions options)
            return new MethodProvider
            (
                new MethodSignature(PersistableModelCreateCoreMethodName, null, modifiers, RootType, null, [_dataParameter, _serializationOptionsParameter]),
                BuildPersistableModelCreateCoreMethodBody(),
                this
            );
        }

        /// <summary>
        /// Builds the <see cref="IJsonModel{T}"/> create method for the model.
        /// </summary>
        internal MethodProvider BuildJsonModelCreateMethod()
        {
            ValueExpression createCoreInvocation = This.Invoke(JsonModelCreateCoreMethodName, [_utf8JsonReaderParameter.AsArgument(), _serializationOptionsParameter]);
            var createCoreReturnType = RootType;

            // If the return type of the create core method is not the same as the interface type, cast it to the interface type since
            // the Core methods will always return the root type of the model. The interface type will be the model type unless the model
            // is an unknown discriminated model.
            if (!createCoreReturnType.Equals(_jsonModelTInterface.Arguments[0]))
            {
                createCoreInvocation = createCoreInvocation.CastTo(_jsonModelTInterface.Arguments[0]);
            }

            // T IJsonModel<T>.Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options) => JsonModelCreateCore(ref reader, options);
            return new MethodProvider
            (
                new MethodSignature(nameof(IJsonModel<object>.Create), null, MethodSignatureModifiers.None, _jsonModelTInterface.Arguments[0], null, [_utf8JsonReaderParameter, _serializationOptionsParameter], ExplicitInterface: _jsonModelTInterface),
                createCoreInvocation,
                this
            );
        }

        /// <summary>
        /// Builds the <see cref="IJsonModel{T}"/> create core method for the model.
        /// </summary>
        internal MethodProvider BuildJsonModelCreateCoreMethod()
        {
            MethodSignatureModifiers modifiers = _isStruct
                ? MethodSignatureModifiers.Private
                : MethodSignatureModifiers.Protected | MethodSignatureModifiers.Virtual;

            if (GetSystemCoreMethodModifiers(JsonModelCreateCoreMethodName, RootType, typeof(Utf8JsonReader).MakeByRefType(), typeof(ModelReaderWriterOptions)) is { } systemModifiers)
            {
                modifiers = systemModifiers;
            }
            else if (GetGeneratedBaseCoreMethodModifiers(JsonModelCreateCoreMethodName) is { } inheritedModifiers)
            {
                modifiers = inheritedModifiers;
            }
            else if (ShouldOverrideMethods && !ShouldSkipSerializationMethodOverrides)
            {
                modifiers = MethodSignatureModifiers.Protected | MethodSignatureModifiers.Override;
            }

            var typeForDeserialize = _model.IsUnknownDiscriminatorModel ? _model.Type.BaseType! : _model.Type;

            var methodBody = new MethodBodyStatement[]
            {
                CreateValidateFormat(_persistableModelTInterface, ReadAction, ModelReaderWriterOptionsSnippets.JsonFormat),
                // using var document = JsonDocument.ParseValue(ref reader);
                UsingDeclare("document", typeof(JsonDocument), JsonDocumentSnippets.ParseValue(_utf8JsonReaderParameter.AsArgument()), out var docVariable),
                // return DeserializeT(doc.RootElement, options);
                Return(GetDeserializationMethodInvocationForType(typeForDeserialize, docVariable.As<JsonDocument>().RootElement(), Null, _mrwOptionsParameterSnippet))
            };

            // T JsonModelCreateCore(ref reader, ModelReaderWriterOptions options)
            return new MethodProvider
            (
              new MethodSignature(JsonModelCreateCoreMethodName, null, modifiers, RootType, null, [_utf8JsonReaderParameter, _serializationOptionsParameter]),
              methodBody,
              this
            );
        }

        /// <summary>
        /// Builds the deserialization method for the model.
        /// </summary>
        internal MethodProvider BuildDeserializationMethod()
        {
            var methodName = $"{DeserializationMethodNamePrefix}{_model.Name}";
            var signatureModifiers = MethodSignatureModifiers.Internal | MethodSignatureModifiers.Static;
            List<ParameterProvider> parameters = _model is ScmModelProvider { IsDynamicModel: true }
                ? [_jsonElementDeserializationParam, _dataParameter, _serializationOptionsParameter]
                : [_jsonElementDeserializationParam, _serializationOptionsParameter];

            // internal static T DeserializeT(JsonElement element, ModelReaderWriterOptions options)
            return new MethodProvider
            (
              new MethodSignature(methodName, null, signatureModifiers, _model.Type, null, parameters),
              _inputModel.DiscriminatedSubtypes.Count > 0 ? BuildDiscriminatedModelDeserializationMethodBody() : BuildDeserializationMethodBody(),
              this
            );
        }

        private MethodBodyStatement[] BuildDiscriminatedModelDeserializationMethodBody()
        {
            var unknownVariant = _model.DerivedModels.First(m => m.IsUnknownDiscriminatorModel);
            bool onlyContainsUnknownDerivedModel = _model.DerivedModels.Count == 1;
            var discriminator = _model.CanonicalView.Properties.Where(p => p.IsDiscriminator).FirstOrDefault();
            if (discriminator == null && _model.BaseModelProvider != null)
            {
                // Look for discriminator property in the base model
                discriminator = _model.BaseModelProvider.CanonicalView.Properties.Where(p => p.IsDiscriminator).FirstOrDefault();
            }

            var deserializeDiscriminatedModelsConditions = BuildDiscriminatedModelsCondition(
                discriminator,
                GetDiscriminatorSwitchCases(unknownVariant),
                onlyContainsUnknownDerivedModel,
                _jsonElementParameterSnippet);

            return
            [
                new IfStatement(_jsonElementParameterSnippet.ValueKindEqualsNull()) { Return(Null) },
                deserializeDiscriminatedModelsConditions,
                Return(GetDeserializationMethodInvocationForType(unknownVariant, _jsonElementParameterSnippet, _dataParameter, _serializationOptionsParameter))
            ];
        }

        private static MethodBodyStatement BuildDiscriminatedModelsCondition(
            PropertyProvider? discriminatorProperty,
            SwitchCaseStatement[] abstractSwitchCases,
            bool onlyContainsUnknownDerivedModel,
            ScopedApi<JsonElement> jsonElementParameterSnippet)
        {
            if (!onlyContainsUnknownDerivedModel && discriminatorProperty?.WireInfo != null)
            {
                return new IfStatement(jsonElementParameterSnippet.TryGetProperty(
                    GetJsonSerializedName(discriminatorProperty.WireInfo),
                    out var discriminator))
                {
                    new SwitchStatement(discriminator.GetString(), abstractSwitchCases)
                };
            }

            return MethodBodyStatement.Empty;
        }

        private SwitchCaseStatement[] GetDiscriminatorSwitchCases(ModelProvider unknownVariant)
        {
            // Enumerate every derived model rather than the first (Count - 1) entries. The unknown
            // variant is not guaranteed to be last - rebasing a hierarchy (for example via
            // hierarchyBuilding) can append derived models after it - which would otherwise leave
            // unassigned entries in the array.
            List<SwitchCaseStatement> cases = new(_model.DerivedModels.Count);
            foreach (var model in _model.DerivedModels)
            {
                if (ReferenceEquals(model, unknownVariant) || model.DiscriminatorValue is null)
                {
                    continue;
                }
                cases.Add(new SwitchCaseStatement(
                    Literal(model.DiscriminatorValue),
                    Return(GetDeserializationMethodInvocationForType(model, _jsonElementParameterSnippet, _dataParameter, _serializationOptionsParameter))));
            }
            return [.. cases];
        }

        /// <summary>
        /// Builds the <see cref="IPersistableModel{T}"/> write method.
        /// </summary>
        internal MethodProvider BuildPersistableModelWriteMethod()
        {
            // BinaryData IPersistableModel<T>.Write(ModelReaderWriterOptions options) => PersistableModelWriteCore(options);
            var returnType = typeof(BinaryData);
            return new MethodProvider
            (
                new MethodSignature(nameof(IPersistableModel<object>.Write), null, MethodSignatureModifiers.None, returnType, null, [_serializationOptionsParameter], ExplicitInterface: _persistableModelTInterface),
                This.Invoke(PersistableModelWriteCoreMethodName, _serializationOptionsParameter),
                this
            );
        }

        /// <summary>
        /// Builds the <see cref="IPersistableModel{T}"/> create method.
        /// </summary>
        internal MethodProvider BuildPersistableModelCreateMethod()
        {
            ParameterProvider dataParameter = new("data", $"The data to parse.", typeof(BinaryData));
            ValueExpression createCoreInvocation = This.Invoke(PersistableModelCreateCoreMethodName, [dataParameter, _serializationOptionsParameter]);
            var createCoreReturnType = RootType;

            // If the return type of the create core method is not the same as the interface type, cast it to the interface type since
            // the Core methods will always return the root type of the model. The interface type will be the model type unless the model
            // is an unknown discriminated model.
            if (!createCoreReturnType.Equals(_persistableModelTInterface.Arguments[0]))
            {
                createCoreInvocation = createCoreInvocation.CastTo(_persistableModelTInterface.Arguments[0]);
            }
            // IPersistableModel<T>.Create(BinaryData data, ModelReaderWriterOptions options) => PersistableModelCreateCore(data, options);
            return new MethodProvider
            (
                new MethodSignature(nameof(IPersistableModel<object>.Create), null, MethodSignatureModifiers.None, _persistableModelTInterface.Arguments[0], null, [dataParameter, _serializationOptionsParameter], ExplicitInterface: _persistableModelTInterface),
                createCoreInvocation,
                this
            );
        }

        /// <summary>
        /// Builds the <see cref="IPersistableModel{T}"/> GetFormatFromOptions method.
        /// </summary>
        internal MethodProvider BuildPersistableModelGetFormatFromOptionsMethod()
        {
            ValueExpression wireFormat = _supportsJson ? SystemSnippet.JsonFormatSerialization : SystemSnippet.XmlFormatSerialization;
            // string IPersistableModel<T>.GetFormatFromOptions(ModelReaderWriterOptions options)
            return new MethodProvider
            (
                new MethodSignature(nameof(IPersistableModel<object>.GetFormatFromOptions), null, MethodSignatureModifiers.None, typeof(string), null, [_serializationOptionsParameter], ExplicitInterface: _persistableModelTInterface),
                wireFormat,
                this
            );
        }

        /// <summary>
        /// Builds the <see cref="IPersistableModel{object}"/> GetFormatFromOptions method for the model object.
        /// </summary>
        internal MethodProvider BuildPersistableModelGetFormatFromOptionsObjectDeclaration()
        {
            var castToT = This.CastTo(_persistableModelTInterface);

            // string IPersistableModel<object>.GetFormatFromOptions(ModelReaderWriterOptions options) => ((IPersistableModel<T>)this).GetFormatFromOptions(options);
            return new MethodProvider
            (
                new MethodSignature(nameof(IPersistableModel<object>.GetFormatFromOptions), null, MethodSignatureModifiers.None, typeof(string), null, [_serializationOptionsParameter], ExplicitInterface: PersistableModelObjectInterface),
                castToT.Invoke(nameof(IPersistableModel<object>.GetFormatFromOptions), [_serializationOptionsParameter]),
                this
            );
        }

        private MethodBodyStatement[] BuildJsonModelWriteMethodBody(MethodProvider jsonModelWriteCoreMethod)
        {
            var coreMethodSignature = jsonModelWriteCoreMethod.Signature;
            List<MethodBodyStatement>? rootJsonPatchStatements = null;

            if (_jsonPatchProperty != null)
            {
#pragma warning disable SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.
                IfStatement condition = new(_jsonPatchProperty.As<JsonPatch>().Contains(LiteralU8("$")))
                {
                    _utf8JsonWriterSnippet.WriteRawValue(_jsonPatchProperty.As<JsonPatch>().GetJson(LiteralU8("$"))),
                    Return()
                };
#pragma warning restore SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.

                rootJsonPatchStatements =
                [
                    new SuppressionStatement(
                        condition,
                        Literal(ScmModelProvider.ScmEvaluationTypeDiagnosticId),
                        ScmModelProvider.ScmEvaluationTypeSuppressionJustification),
                    MethodBodyStatement.EmptyLine
                ];
            }

            return
            [
                rootJsonPatchStatements ?? MethodBodyStatement.Empty,
                _utf8JsonWriterSnippet.WriteStartObject(),
                This.Invoke(coreMethodSignature.Name, [.. coreMethodSignature.Parameters]).Terminate(),
                _utf8JsonWriterSnippet.WriteEndObject(),
            ];
        }

        private MethodBodyStatement[] BuildJsonModelWriteCoreMethodBody(bool validateBaseWriter)
        {
            bool isDynamicModelWithNonDynamicBase = _model is ScmModelProvider { IsDynamicModel: true } && _model.BaseModelProvider is ScmModelProvider { IsDynamicModel: false };
            var propertiesStatements = CreateWritePropertiesStatements(isDynamicModelWithNonDynamicBase);
            var additionalPropertiesStatements = CreateWriteAdditionalPropertiesStatement();
            List<MethodBodyStatement> writePropertiesStatements =
            [
                propertiesStatements,
                additionalPropertiesStatements,
            ];

            if (_jsonPatchProperty != null)
            {
                bool addedWriteToJsonPatch = false;
#pragma warning disable SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.
                if (_inputModel.DiscriminatedSubtypes.Count == 0)
                {
                    writePropertiesStatements.AddRange(
                        MethodBodyStatement.EmptyLine,
                        _jsonPatchProperty.As<JsonPatch>().WriteTo(_utf8JsonWriterSnippet).Terminate());
                    addedWriteToJsonPatch = true;
                }
#pragma warning restore SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.

                if (addedWriteToJsonPatch || (propertiesStatements.Length > 0 || additionalPropertiesStatements != MethodBodyStatement.Empty))
                {
                    writePropertiesStatements =
                    [
                        new SuppressionStatement(
                            writePropertiesStatements,
                            Literal(ScmModelProvider.ScmEvaluationTypeDiagnosticId),
                            ScmModelProvider.ScmEvaluationTypeSuppressionJustification)
                    ];
                }
            }

            return
            [
                CreateValidateFormat(_persistableModelTInterface, WriteAction, ModelReaderWriterOptionsSnippets.JsonFormat),
                CallBaseJsonModelWriteCore(isDynamicModelWithNonDynamicBase, validateBaseWriter),
                writePropertiesStatements,
                CreateWriteAdditionalRawDataStatement()
            ];
        }

        private MethodBodyStatement[] BuildDeserializationMethodBody()
        {
            if (_model.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract))
            {
                return
                [
                    new IfStatement(_jsonElementParameterSnippet.ValueKindEqualsNull()) { Return(Null) },
                    Throw(New.Instance<JsonException>(Literal($"Cannot deserialize abstract model '{_model.Name}' without a discriminator.")))
                ];
            }

            // Build the deserialization statements for each property
            ForEachStatement deserializePropertiesForEachStatement = new("prop", _jsonElementParameterSnippet.EnumerateObject(), out var prop)
            {
                BuildDeserializePropertiesStatements(prop.As<JsonProperty>())
            };

            var valueKindEqualsNullReturn = _isStruct ? Return(Default) : Return(Null);

            return
            [
                new IfStatement(_jsonElementParameterSnippet.ValueKindEqualsNull()) { valueKindEqualsNullReturn },
                GetPropertyVariableDeclarations(),
                deserializePropertiesForEachStatement,
                Return(New.Instance(SerializationConstructor.Signature, GetSerializationCtorParameterValues(), GetNullablePresenceInitializer()))
            ];
        }

        private IReadOnlyDictionary<ValueExpression, ValueExpression>? GetNullablePresenceInitializer()
        {
            Dictionary<ValueExpression, ValueExpression>? values = null;
            foreach (var parameter in SerializationConstructor.Signature.Parameters)
            {
                if (parameter.Property is { } property &&
                    ScmModelProvider.GetNullablePropertyPresence(property) is { } presence)
                {
                    values ??= [];
                    values[presence] = presence.AsVariableExpression;
                }
            }
            return values;
        }

        private MethodBodyStatement GetPropertyVariableDeclarations(bool preserveJsonPresence = true)
        {
            var parameters = SerializationConstructor.Signature.Parameters;
            var propertyDeclarationStatements = new List<MethodBodyStatement>(parameters.Count);

            for (var i = 0; i < parameters.Count; i++)
            {
                var parameter = parameters[i];
                if (parameter.Property is { } property)
                {
                    var variableRef = property.AsVariableExpression;
                    if (property.IsAdditionalProperties)
                    {
                        if (variableRef.Type.IsReadOnlyDictionary)
                        {
                            variableRef.Update(type: variableRef.Type.PropertyInitializationType);
                        }
                        // IDictionary<string, T> additionalTProperties = new Dictionary<string, T>();
                        propertyDeclarationStatements.Add(Declare(variableRef, new DictionaryExpression(property.Type, New.Instance(property.Type.PropertyInitializationType))));
                    }
                    else if (property.Name.Equals(ScmModelProvider.JsonPatchPropertyName) &&
                        _model is ScmModelProvider { IsDynamicModel: true })
                    {
#pragma warning disable SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.
                        var patchAssignment = New.Instance<JsonPatch>(
                            new TernaryConditionalExpression(
                                _dataParameter.Is(Null),
                                ReadOnlyMemorySnippets.Empty(),
                                _dataParameter.As<BinaryData>().ToMemory()));
#pragma warning restore SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.
                        var jsonPatchDeclaration = new SuppressionStatement(
                            Declare(variableRef, patchAssignment),
                            Literal(ScmModelProvider.ScmEvaluationTypeDiagnosticId),
                            ScmModelProvider.ScmEvaluationTypeSuppressionJustification);
                        propertyDeclarationStatements.Add(jsonPatchDeclaration);
                    }
                    else
                    {
                        if (preserveJsonPresence && ScmModelProvider.GetNullablePropertyPresence(property) is { } presence)
                        {
                            propertyDeclarationStatements.Add(Declare(presence.AsVariableExpression, False));
                        }
                        ValueExpression defaultValue;
                        if (property.IsDiscriminator && _model.DiscriminatorValue != null && property.Type.IsFrameworkType)
                        {
                            defaultValue = Literal(_model.DiscriminatorValue);
                        }
                        else if (IsXmlUnwrappedRequiredCollection(property))
                        {
                            defaultValue = New.List(property.Type.ElementType);
                        }
                        else if (preserveJsonPresence &&
                            IsOptionalNullableCollection(property) &&
                            !OptionalSnippets.IsConcreteCollection(property.Type))
                        {
                            defaultValue = New.Instance(property.Type.PropertyInitializationType);
                        }
                        else
                        {
                            defaultValue = Default;
                        }
                        propertyDeclarationStatements.Add(Declare(variableRef, defaultValue));
                    }
                }
                else
                {
                    // the fact that we get here means we have a field
                    Debug.Assert(parameter.Field != null);
                    var field = parameter.Field;
                    var fieldRef = field.AsVariableExpression;
                    if (field.Name == AdditionalPropertiesHelper.AdditionalBinaryDataPropsFieldName)
                    {
                        // the raw data is kind of different because we assign it with an instance, not like others properties/fields
                        // IDictionary<string, BinaryData> additionalBinaryDataProperties = new Dictionary<string, BinaryData>();
                        propertyDeclarationStatements.Add(Declare(fieldRef, new DictionaryExpression(field.Type, New.Instance(field.Type.PropertyInitializationType))));
                    }
                    else
                    {
                        propertyDeclarationStatements.Add(Declare(fieldRef, Default));
                    }
                }
            }
            return propertyDeclarationStatements;
        }

        private static bool IsXmlUnwrappedRequiredCollection(PropertyProvider property)
        {
            var wireInfo = property.WireInfo;
            if (wireInfo == null || !wireInfo.IsRequired || wireInfo.IsNullable || !property.Type.IsCollection)
            {
                return false;
            }

            var xmlWireInfo = (wireInfo.SerializationOptions as ScmSerializationOptions)?.Xml;
            return xmlWireInfo?.Unwrapped == true;
        }

        private MethodBodyStatement[] BuildPersistableModelWriteCoreMethodBody()
        {
            var switchCases = new List<SwitchCaseStatement>();

            if (_supportsJson)
            {
                switchCases.Add(new SwitchCaseStatement(
                    ModelReaderWriterOptionsSnippets.JsonFormat,
                    Return(ModelReaderWriterSnippets.Write(This, _mrwOptionsParameterSnippet))));
            }

            if (_supportsXml)
            {
                switchCases.Add(CreatePersistableModelWriteCoreXmlSwitchCase());
            }

            var typeOfT = _persistableModelTInterface.Arguments[0];
            var defaultCase = SwitchCaseStatement.Default(
                ThrowValidationFailException(_mrwOptionsParameterSnippet.Format(), typeOfT, WriteAction));

            return
            [
                GetConcreteFormat(_mrwOptionsParameterSnippet, _persistableModelTInterface, out VariableExpression format),
                new SwitchStatement(format, [.. switchCases, defaultCase])
            ];
        }

        private MethodBodyStatement[] BuildPersistableModelCreateCoreMethodBody()
        {
            var typeForDeserialize = _model.IsUnknownDiscriminatorModel ? _model.Type.BaseType! : _model.Type;
            var switchCases = new List<SwitchCaseStatement>();

            if (_supportsJson)
            {
                switchCases.Add(new SwitchCaseStatement(
                    ModelReaderWriterOptionsSnippets.JsonFormat,
                    new MethodBodyStatement[]
                    {
                        new UsingScopeStatement(typeof(JsonDocument), "document", JsonDocumentSnippets.Parse(_dataParameter, ModelSerializationExtensionsSnippets.JsonDocumentOptions), out var jsonDocumentVar)
                        {
                            Return(GetDeserializationMethodInvocationForType(
                                typeForDeserialize,
                                jsonDocumentVar.As<JsonDocument>().RootElement(),
                                _dataParameter,
                                _serializationOptionsParameter))
                        },
                    }));
            }

            if (_supportsXml)
            {
                switchCases.Add(CreatePersistableModelCreateCoreXmlSwitchCase(typeForDeserialize));
            }

            var typeOfT = _persistableModelTInterface.Arguments[0];
            var defaultCase = SwitchCaseStatement.Default(
                ThrowValidationFailException(_mrwOptionsParameterSnippet.Format(), typeOfT, ReadAction));

            return
            [
                GetConcreteFormat(_mrwOptionsParameterSnippet, _persistableModelTInterface, out VariableExpression format),
                new SwitchStatement(format, [.. switchCases, defaultCase])
            ];
        }

        private MethodBodyStatement CallBaseJsonModelWriteCore(bool isDynamicModelWithNonDynamicBase, bool validateBaseWriter)
        {
            // base.<JsonModelWriteCore>()
            bool callBaseWriteMethod = CanCallBaseJsonModelWriteCore
                && (_jsonPatchProperty is null || !isDynamicModelWithNonDynamicBase);
            if (validateBaseWriter)
            {
                if (!callBaseWriteMethod && !isDynamicModelWithNonDynamicBase)
                {
                    ReportOpaqueMappedBaseWriter();
                }
                ReportBlockedGeneratedWriter(isDynamicModelWithNonDynamicBase);
            }
            return callBaseWriteMethod ?
                Base.Invoke(JsonModelWriteCoreMethodName, [_utf8JsonWriterParameter, _serializationOptionsParameter]).Terminate()
                : MethodBodyStatement.Empty;
        }

        private void ReportBlockedGeneratedWriter(bool writesAncestorPropertiesDirectly)
        {
            if (_model.BaseModelProvider is null or SystemObjectModelProvider ||
                FindInheritedCore(JsonModelWriteCoreMethodName, [_utf8JsonWriterParameter, _serializationOptionsParameter]).Method is not { } inherited)
            {
                return;
            }
            static bool HasPayload(ModelProvider model) => model.CanonicalView.Properties.Any(property =>
                property.IsAdditionalProperties || property.WireInfo is { IsHttpMetadata: false }) ||
                model.CanonicalView.Fields.Any(field => field.WireInfo is { IsHttpMetadata: false });

            var modifiers = inherited.Signature.Modifiers;
            string? detail = null;
            if (!writesAncestorPropertiesDirectly && modifiers.HasFlag(MethodSignatureModifiers.Abstract) &&
                EnumerateBaseModelProviders().Any(model => HasPayload(model) || model.SerializationProviders
                    .OfType<MrwSerializationTypeDefinition>().Any(provider => provider._supportsJson && provider._rawDataField is not null)))
            {
                detail = "cannot call the abstract writer for its inherited JSON payload";
            }
            else if ((_jsonPatchProperty is not null || HasPayload(_model)) && HasSealedGeneratedInterfaceWriter())
            {
                detail = "cannot override the sealed writer used by an inherited generated JSON interface; writing through that interface would omit its local payload";
            }
            if (detail is not null)
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(DiagnosticCodes.UnsupportedSerialization,
                    $"The generated model '{_model.Type}' {detail}. Provide an explicit serialization implementation for this hierarchy.",
                    _inputModel.CrossLanguageDefinitionId, EmitterDiagnosticSeverity.Error);
            }
        }

        private bool HasSealedGeneratedInterfaceWriter()
        {
            var signature = new MethodSignature(JsonModelWriteCoreMethodName, null, MethodSignatureModifiers.None,
                null, null, [_utf8JsonWriterParameter, _serializationOptionsParameter]);
            bool sealedOverride = false;
            foreach (var ancestor in EnumerateBaseModelProviders())
            {
                var serializations = ancestor.SerializationProviders.OfType<MrwSerializationTypeDefinition>();
                if (sealedOverride && serializations.Any(provider => provider.Methods.Any(method =>
                    method.Signature.Name == nameof(IJsonModel<object>.Write) &&
                    method.Signature.ExplicitInterface?.AreNamesEqual(provider._jsonModelTInterface) == true)))
                {
                    return true;
                }
                // A generated descendant can hide the sealed writer in a new slot, but the
                // original generated interface still calls the sealed override.
                sealedOverride |= ancestor.CustomCodeView?.Methods.Any(method => MatchesCoreSignature(method, signature) &&
                    method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Sealed | MethodSignatureModifiers.Override)) == true;
            }
            return false;
        }

        private void ReportOpaqueMappedBaseWriter()
        {
            if (_model.BaseModelProvider is not SystemObjectModelProvider systemBase || !systemBase.SystemType.IsFrameworkType ||
                !ModelReaderWriterHelpers.ImplementsModelReaderWriter(systemBase))
            {
                return;
            }

            // An explicit interface writer owns a complete JSON value, not just the base
            // properties. An abstract core likewise has no callable writer body. We cannot infer
            // how either contract writes the base payload from its CLR members.
            var framework = GetClosedFrameworkType(systemBase.SystemType) ?? systemBase.SystemType.FrameworkType;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var mappedProperties = framework.GetProperties(flags);
            var mappedFields = framework.GetFields(flags);
            // The input mapping declares the wire payload even when the CLR implementation
            // stores it privately under a different member name or the plugin supplies the mapping.
            var declaresExternalPayload = _inputModel.BaseModel is { } inputBase &&
                ReferenceEquals(ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputBase), systemBase) &&
                HasDeclaredJsonPayload(inputBase);
            if (declaresExternalPayload || systemBase.Properties.Any(property => property.WireInfo is { IsHttpMetadata: false } &&
                (mappedProperties.Any(candidate => candidate.Name == property.Name && candidate.GetIndexParameters().Length == 0) ||
                 mappedFields.Any(candidate => candidate.Name == property.Name))))
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                    DiagnosticCodes.UnsupportedSerialization,
                    $"The mapped base '{systemBase.Type}' has no accessible JSON write core to serialize its inherited properties in '{_model.Type}'.",
                    _inputModel.CrossLanguageDefinitionId,
                    EmitterDiagnosticSeverity.Error);
            }
        }

        private static bool HasDeclaredJsonPayload(InputModelType model)
        {
            var visited = new HashSet<InputModelType>();
            for (InputModelType? current = model; current is not null && visited.Add(current); current = current.BaseModel)
            {
                if (current.AdditionalProperties is not null || current.Properties.Any(property => !property.IsHttpMetadata))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Builds the values for the serialization constructor parameters.
        /// </summary>
        private ValueExpression[] GetSerializationCtorParameterValues(bool preserveJsonPresence = true)
        {
            var parameters = SerializationConstructor.Signature.Parameters;
            ValueExpression[] serializationCtorParameters = new ValueExpression[parameters.Count];

            // Map property variable names to their corresponding parameter values
            for (int i = 0; i < parameters.Count; i++)
            {
                var parameter = parameters[i];
                if (parameter.Property is { } property)
                {
                    serializationCtorParameters[i] = GetValueForSerializationConstructor(property, preserveJsonPresence);
                    continue;
                }
                else
                {
                    var field = parameter.Field;
                    Debug.Assert(field != null);
                    serializationCtorParameters[i] = field.AsVariableExpression;
                }
            }

            return serializationCtorParameters;
        }

        private static ValueExpression GetValueForSerializationConstructor(PropertyProvider propertyProvider, bool preserveJsonPresence)
        {
            var isRequired = propertyProvider.WireInfo?.IsRequired ?? false;
            var isNullable = propertyProvider.WireInfo?.IsNullable ?? propertyProvider.Type.IsNullable;
            var shouldFallBack = OptionalSnippets.IsConcreteCollection(propertyProvider.Type)
                ? isRequired && !isNullable
                : !isRequired || !isNullable;

            if (preserveJsonPresence && IsOptionalNullableCollection(propertyProvider))
            {
                return propertyProvider.AsVariableExpression;
            }

            if (!propertyProvider.Type.IsFrameworkType || propertyProvider.IsAdditionalProperties)
            {
                return propertyProvider.Type.IsReadOnlyDictionary
                    ? New.ReadOnlyDictionary(propertyProvider.Type.Arguments[0], propertyProvider.Type.ElementType, propertyProvider.AsVariableExpression)
                    : propertyProvider.AsVariableExpression;
            }
            else if (shouldFallBack)
            {
                return OptionalSnippets.FallBackToChangeTrackingCollection(propertyProvider.AsVariableExpression, propertyProvider.Type);
            }

            return propertyProvider.AsVariableExpression;
        }

        private static bool IsOptionalNullableCollection(PropertyProvider property)
            => property.WireInfo is { IsRequired: false, IsNullable: true } &&
                property.Type is { IsCollection: true, IsReadOnlyMemory: false };

        private List<MethodBodyStatement> BuildDeserializePropertiesStatements(ScopedApi<JsonProperty> jsonProperty)
        {
            List<MethodBodyStatement> propertyDeserializationStatements = [];
            Dictionary<JsonValueKind, List<MethodBodyStatement>> additionalPropsValueKindBodyStatements = [];
            var parameters = SerializationConstructor.Signature.Parameters;
            var typedAdditionalProperties = new List<PropertyProvider>();
            foreach (var parameter in parameters)
            {
                if (parameter.Property is { IsAdditionalProperties: true } property &&
                    property != _additionalBinaryDataProperty.Value)
                {
                    typedAdditionalProperties.Add(property);
                }
            }

            // Get the custom serialization attributes
            var serializationAttributes = GetSerializationAttributes();

            // Create each property's deserialization statement
            for (int i = 0; i < parameters.Count; i++)
            {
                var parameter = parameters[i];
                if (parameter.Property != null || parameter.Field != null)
                {
                    // handle additional properties
                    if (parameter.Property != null && parameter.Property != _additionalBinaryDataProperty.Value && parameter.Property.IsAdditionalProperties)
                    {
                        AddAdditionalPropertiesValueKindStatements(
                            additionalPropsValueKindBodyStatements,
                            parameter.Property,
                            typedAdditionalProperties,
                            jsonProperty);
                        continue;
                    }

                    var wireInfo = parameter.Property?.WireInfo ?? parameter.Field?.WireInfo;

                    // By default, we should only deserialize properties with wire info that are payload properties.
                    // Those properties without wire info indicate they are not spec properties.
                    if (wireInfo == null || wireInfo.IsHttpMetadata)
                    {
                        continue;
                    }
                    var propertySerializationName = GetJsonSerializedName(wireInfo);
                    var propertyName = parameter.Property?.Name ?? parameter.Field?.Name;
                    var propertyType = parameter.Property?.Type ?? parameter.Field?.Type;
                    var propertyExpression = parameter.Property?.AsVariableExpression ?? parameter.Field?.AsVariableExpression;
                    var checkIfJsonPropEqualsName = new IfStatement(jsonProperty.NameEquals(propertySerializationName));
                    if (parameter.Property is { } property &&
                        ScmModelProvider.GetNullablePropertyPresence(property) is { } presence)
                    {
                        checkIfJsonPropEqualsName.Add(presence.AsVariableExpression.Assign(True).Terminate());
                    }
                    checkIfJsonPropEqualsName.Add(
                        DeserializeProperty(propertyName!, propertyType!, wireInfo, propertyExpression!, jsonProperty, serializationAttributes, wireInfo.SerializationFormat));
                    propertyDeserializationStatements.Add(checkIfJsonPropEqualsName);
                }
                else
                {
                    Debug.Assert(parameter.Field != null);
                }
            }

            // Add the additional properties deserialization switch statement
            if (additionalPropsValueKindBodyStatements.Count > 0)
            {
                propertyDeserializationStatements.Add(
                    CreateDeserializeAdditionalPropsValueKindCheck(jsonProperty, additionalPropsValueKindBodyStatements));
            }

            // deserialize the raw binary data for the model by searching for the raw binary data field in the model and any base models.
            var rawBinaryData = _rawDataField;
            if (rawBinaryData == null)
            {
                foreach (var baseModelProvider in EnumerateBaseModelProviders())
                {
                    var field = baseModelProvider.Fields.FirstOrDefault(f => f.Name == AdditionalPropertiesHelper.AdditionalBinaryDataPropsFieldName);
                    if (field != null)
                    {
                        rawBinaryData = field;
                        break;
                    }
                }
            }

            if (_additionalBinaryDataProperty.Value != null)
            {
                var binaryDataDeserializationValue = ScmCodeModelGenerator.Instance.TypeFactory.DeserializeJsonValue(
                    _additionalBinaryDataProperty.Value.Type.ElementType, jsonProperty.Value(), _dataParameter.As<BinaryData>(), _mrwOptionsParameterSnippet, SerializationFormat.Default);
                propertyDeserializationStatements.Add(
                    _additionalBinaryDataProperty.Value.AsVariableExpression.AsDictionary(_additionalBinaryDataProperty.Value.Type).Add(jsonProperty.Name(), binaryDataDeserializationValue));
            }
            else if (_jsonPatchProperty != null)
            {
                // If we have a JsonPatch property, we want to add any unknown properties to the patch.
#pragma warning disable SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.
                propertyDeserializationStatements.Add(_jsonPatchProperty.AsVariableExpression.As<JsonPatch>().Set(jsonProperty.GetJsonPatchPath(), jsonProperty.Value().GetUtf8Bytes()));
#pragma warning restore SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.
            }
            else if (rawBinaryData != null)
            {
                var elementType = rawBinaryData.Type.Arguments[1].FrameworkType;
                var rawDataDeserializationValue = ScmCodeModelGenerator.Instance.TypeFactory.DeserializeJsonValue(elementType, jsonProperty.Value(), _dataParameter.As<BinaryData>(), _mrwOptionsParameterSnippet, SerializationFormat.Default);
                propertyDeserializationStatements.Add(new IfStatement(_isNotEqualToWireConditionSnippet)
                {
                    rawBinaryData.AsVariableExpression.AsDictionary(rawBinaryData.Type).Add(jsonProperty.Name(), rawDataDeserializationValue)
                });
            }

            return propertyDeserializationStatements;
        }

        private void AddAdditionalPropertiesValueKindStatements(
            Dictionary<JsonValueKind, List<MethodBodyStatement>> additionalPropsValueKindBodyStatements,
            PropertyProvider additionalPropertiesProperty,
            IReadOnlyList<PropertyProvider> typedAdditionalProperties,
            ScopedApi<JsonProperty> jsonProperty)
        {
            DictionaryExpression additionalPropsDict = additionalPropertiesProperty.AsVariableExpression.AsDictionary(additionalPropertiesProperty.Type);
            var valueType = additionalPropertiesProperty.Type.ElementType;

            // A union may expose several nullable dictionaries; store each null entry in only the first one.
            if (valueType.IsNullable && !additionalPropsValueKindBodyStatements.ContainsKey(JsonValueKind.Null))
            {
                AddStatements(JsonValueKind.Null,
                [
                    AssignValue(Null),
                    Continue
                ]);
            }

            // Handle the known verifiable additional property value types
            if (valueType.IsFrameworkType && AdditionalPropertiesHelper.VerifiableAdditionalPropertyTypes.Contains(valueType.FrameworkType))
            {
                switch (valueType.FrameworkType)
                {
                    case Type t when t == typeof(string):
                        AddStatements(JsonValueKind.String,
                        [
                            DeserializeValue(valueType, jsonProperty.Value(), SerializationFormat.Default, out ValueExpression stringValue),
                            AssignValue(stringValue),
                            Continue
                        ]);
                        break;
                    case Type t when t == typeof(bool):
                        AddStatements(JsonValueKind.True,
                        [
                            DeserializeValue(valueType, jsonProperty.Value(), SerializationFormat.Default, out ValueExpression boolValue),
                            AssignValue(boolValue),
                            Continue
                        ]);
                        break;
                    case Type t when t == typeof(float):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetSingle(out ScopedApi<float> floatValue))
                            {
                                AssignValue(floatValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(byte):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetByte(out ScopedApi<byte> byteValue))
                            {
                                AssignValue(byteValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(byte[]):
                        AddStatements(JsonValueKind.String,
                        [
                            new IfStatement(jsonProperty.Value().TryGetBytesFromBase64(out ScopedApi<byte[]> byteArray))
                            {
                                AssignValue(byteArray),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(sbyte):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetSByte(out ScopedApi<sbyte> sbyteValue))
                            {
                                AssignValue(sbyteValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(DateTime):
                        AddStatements(JsonValueKind.String,
                        [
                            new IfStatement(jsonProperty.Value().TryGetDateTime(out ScopedApi<DateTime> dateTimeValue))
                            {
                                AssignValue(dateTimeValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(DateTimeOffset):
                        AddStatements(JsonValueKind.String,
                        [
                            new IfStatement(jsonProperty.Value().TryGetDateTimeOffset(out ScopedApi<DateTimeOffset> dateTimeOffsetValue))
                            {
                                AssignValue(dateTimeOffsetValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(Guid):
                        AddStatements(JsonValueKind.String,
                        [
                            new IfStatement(jsonProperty.Value().TryGetGuid(out ScopedApi<Guid> guidValue))
                            {
                                AssignValue(guidValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(decimal):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetDecimal(out ScopedApi<decimal> decimalValue))
                            {
                                AssignValue(decimalValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(double):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetDouble( out ScopedApi<double> doubleValue))
                            {
                                AssignValue(doubleValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(short):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetInt16(out ScopedApi<short> shortValue))
                            {
                                AssignValue(shortValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(int):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetInt32(out ScopedApi<int> intValue))
                            {
                                AssignValue(intValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(long):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetInt64(out ScopedApi<long> longValue))
                            {
                                AssignValue(longValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(ushort):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetUInt16(out ScopedApi<ushort> ushortValue))
                            {
                                AssignValue(ushortValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(uint):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetUInt32(out ScopedApi<uint> uintValue))
                            {
                                AssignValue(uintValue),
                                Continue
                            },
                        ]);
                        break;
                    case Type t when t == typeof(ulong):
                        AddStatements(JsonValueKind.Number,
                        [
                            new IfStatement(jsonProperty.Value().TryGetUInt64(out ScopedApi<ulong> ulongValue))
                            {
                                AssignValue(ulongValue),
                                Continue
                            },
                        ]);
                        break;
                    default:
                        throw new InvalidOperationException($"Unable to generate additional properties value type validation for type {valueType.FrameworkType}.");
                }

                return;
            }

            if (valueType.IsList || valueType.IsDictionary)
            {
                var valueKind = valueType.IsList ? JsonValueKind.Array : JsonValueKind.Object;
                AddStatements(valueKind,
                [
                    DeserializeValue(valueType, jsonProperty.Value(), SerializationFormat.Default, out ValueExpression value),
                    AssignValue(value),
                    Continue
                ]);

                return;
            }

            // Local function to add statements to the value kind checks dictionary
            void AddStatements(JsonValueKind valueKind, MethodBodyStatement[] statements)
            {
                if (!additionalPropsValueKindBodyStatements.TryGetValue(valueKind, out var checks))
                {
                    checks = [];
                    additionalPropsValueKindBodyStatements[valueKind] = checks;
                }
                checks.AddRange(statements);
            }

            MethodBodyStatement AssignValue(ValueExpression value)
            {
                var statements = new List<MethodBodyStatement>(typedAdditionalProperties.Count);
                foreach (var property in typedAdditionalProperties)
                {
                    if (!ReferenceEquals(property, additionalPropertiesProperty))
                    {
                        statements.Add(property.AsVariableExpression
                            .AsDictionary(property.Type)
                            .Invoke(nameof(Dictionary<object, object>.Remove), jsonProperty.Name())
                            .Terminate());
                    }
                }
                statements.Add(additionalPropsDict[jsonProperty.Name()].Assign(value).Terminate());
                return statements;
            }
        }

        private static SwitchStatement CreateDeserializeAdditionalPropsValueKindCheck(
            ScopedApi<JsonProperty> jsonProperty,
            Dictionary<JsonValueKind, List<MethodBodyStatement>> additionalPropsValueKindBodyStatements)
        {
            var switchCases = new List<SwitchCaseStatement>(additionalPropsValueKindBodyStatements.Count);
            // Create the switch cases for each value kind, using the supplied built body statements
            foreach (var (valueKind, statements) in additionalPropsValueKindBodyStatements)
            {
                switch (valueKind)
                {
                    case JsonValueKind.Null:
                        switchCases.Add(new SwitchCaseStatement(JsonValueKindSnippets.Null, statements));
                        break;
                    case JsonValueKind.String:
                        switchCases.Add(new(JsonValueKindSnippets.String, statements));
                        break;
                    case JsonValueKind.True:
                        switchCases.Add(new SwitchCaseStatement(
                            JsonValueKindSnippets.True.As<bool>().OrPattern(JsonValueKindSnippets.False), statements));
                        break;
                    case JsonValueKind.Number:
                        statements.Add(Break);
                        switchCases.Add(new SwitchCaseStatement(JsonValueKindSnippets.Number, statements));
                        break;
                    case JsonValueKind.Array:
                        switchCases.Add(new SwitchCaseStatement(JsonValueKindSnippets.Array, statements));
                        break;
                    case JsonValueKind.Object:
                        switchCases.Add(new SwitchCaseStatement(JsonValueKindSnippets.Object, statements));
                        break;
                    default:
                        throw new InvalidOperationException($"Unable to generate additional properties value kind switch case for {valueKind}.");
                }
            }

            return new SwitchStatement(jsonProperty.ValueKind(), switchCases);
        }

        private MethodBodyStatement[] DeserializeProperty(
            string propertyName,
            CSharpType propertyType,
            PropertyWireInformation wireInfo,
            VariableExpression variableExpression,
            ScopedApi<JsonProperty> jsonProperty,
            IEnumerable<AttributeStatement> serializationAttributes,
            SerializationFormat? serializationFormat = null)
        {
            // Check for custom deserialization
            foreach (var attribute in serializationAttributes)
            {
                if (CodeGenAttributes.TryGetCodeGenSerializationAttributeValue(
                        attribute,
                        out var name,
                        out _,
                        out _,
                        out var deserializationHook,
                        out _) && name == propertyName && deserializationHook != null)
                {
                    var knownArgs = new (string TypeName, ValueExpression Argument)[]
                    {
                        (nameof(JsonProperty), jsonProperty),
                        (nameof(ModelReaderWriterOptions), _serializationOptionsParameter)
                    };
                    var hookArgs = GetDeserializationHookArguments(deserializationHook, variableExpression, knownArgs);
                    return
                    [
                        MethodBodyStatement.Empty,
                        Static().Invoke(deserializationHook, hookArgs).Terminate(),
                        Continue
                    ];
                }
            }

            MethodBodyStatement[] deserializationStatements;
            if (DiscriminatedUnionSerialization.RequiresEnvelope(wireInfo.InputType, propertyType))
            {
                deserializationStatements =
                [
                    DiscriminatedUnionSerialization.DeserializeValue(
                        wireInfo.InputType!, propertyType, jsonProperty.Value(), _mrwOptionsParameterSnippet, out var value),
                    variableExpression.Assign(value).Terminate()
                ];
            }
            else if (serializationFormat.HasValue && (propertyType.IsList || propertyType.IsArray))
            {
                if (ArrayKnownEncodingExtensions.TryGetDelimiter(serializationFormat.Value, out var delimiter))
                {
                    var elementType = propertyType.ElementType;
                    if (IsSupportedEncodedArrayElementType(elementType))
                    {
                        deserializationStatements = CreateEncodedArrayDeserializationStatements(
                            propertyType, variableExpression, jsonProperty, serializationFormat.Value);
                    }
                    else
                    {
                        // Fall back to default deserialization for unsupported element types
                        deserializationStatements =
                        [
                            DeserializeValue(propertyType, jsonProperty.Value(), wireInfo.SerializationFormat, out ValueExpression value),
                            variableExpression.Assign(value).Terminate()
                        ];
                    }
                }
                else
                {
                    // Fall back to default deserialization for non-array encoding formats
                    deserializationStatements =
                    [
                        DeserializeValue(propertyType, jsonProperty.Value(), wireInfo.SerializationFormat, out ValueExpression value),
                        variableExpression.Assign(value).Terminate()
                    ];
                }
            }
            else
            {
                // Default deserialization for non-encoded arrays and other types
                deserializationStatements =
                [
                    DeserializeValue(propertyType, jsonProperty.Value(), wireInfo.SerializationFormat, out ValueExpression value),
                    variableExpression.Assign(value).Terminate()
                ];
            }

            return
            [
                DeserializationPropertyNullCheckStatement(propertyType, wireInfo, jsonProperty, variableExpression),
                deserializationStatements,
                Continue
            ];
        }

        private static MethodBodyStatement DeserializationPropertyNullCheckStatement(
            CSharpType propertyType,
            PropertyWireInformation wireInfo,
            ScopedApi<JsonProperty> jsonProperty,
            VariableExpression propertyVarRef)
        {
            // Produces: if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.Null)
            var checkEmptyProperty = jsonProperty.Value().ValueKindEqualsNull();
            CSharpType serializedType = propertyType;
            var propertyIsRequired = wireInfo.IsRequired;

            if ((serializedType.IsNullable || !serializedType.IsValueType) && wireInfo.IsNullable)
            {
                if (!serializedType.IsCollection || !propertyIsRequired)
                {
                    return new IfStatement(checkEmptyProperty)
                    {
                        propertyVarRef.Assign(Null).Terminate(),
                        Continue
                    };
                }

                if (propertyIsRequired && !serializedType.IsValueType)
                {
                    ValueExpression fallbackValue = OptionalSnippets.IsConcreteCollection(serializedType)
                        ? Null
                        : New.Instance(serializedType.PropertyInitializationType);
                    return new IfStatement(checkEmptyProperty)
                    {
                        propertyVarRef.Assign(fallbackValue).Terminate(),
                        Continue
                    };
                }

                return new IfStatement(checkEmptyProperty) { Continue };
            }

            if ((propertyIsRequired && !serializedType.IsReadOnlyMemory)
                || serializedType.Equals(typeof(JsonElement))
                || serializedType.Equals(typeof(string)))
            {
                return MethodBodyStatement.Empty;
            }

            return new IfStatement(checkEmptyProperty) { Continue };
        }

        private MethodBodyStatement DeserializeValue(
            CSharpType valueType,
            ScopedApi<JsonElement> jsonElement,
            SerializationFormat serializationFormat,
            out ValueExpression value)
        {
            // byte[] is a special case - it represents a base64-encoded bytes value, not a JSON array
            if (valueType.IsFrameworkType && valueType.FrameworkType == typeof(byte[]))
            {
                value = CreateDeserializeValueExpression(valueType, serializationFormat, jsonElement);
                return MethodBodyStatement.Empty;
            }

            if (valueType.IsList || valueType.IsArray)
            {
                if (valueType.IsReadOnlyMemory)
                {
                    var arrayVar = new VariableExpression(new CSharpType(valueType.ElementType.FrameworkType.MakeArrayType()), "array");
                    var index = new VariableExpression(typeof(int), "index");
                    var deserializeReadOnlyMemory = new MethodBodyStatement[]
                    {
                        Declare(index, Int(0)),
                        Declare(arrayVar, New.Array(valueType.ElementType, jsonElement.GetArrayLength())),
                        ForEachStatement.Create("item", jsonElement.EnumerateArray(), out ScopedApi<JsonElement> item).Add(new MethodBodyStatement[]
                        {
                             NullCheckCollectionItemIfRequired(valueType.ElementType, item, item.Assign(Null).Terminate(),
                                new MethodBodyStatement[]
                                {
                                    DeserializeValue(valueType.ElementType, item, serializationFormat, out ValueExpression deserializedArrayElement),
                                    new IndexableExpression(arrayVar)[index].Assign(deserializedArrayElement).Terminate(),
                                }),
                            index.Increment().Terminate()
                        })
                    };
                    value = New.Instance(new CSharpType(typeof(ReadOnlyMemory<>), valueType.ElementType), arrayVar);
                    return deserializeReadOnlyMemory;
                }

                var deserializeArrayStatement = new MethodBodyStatement[]
                {
                    Declare("array", New.List(valueType.ElementType), out var listVariable),
                    ForEachStatement.Create("item", jsonElement.EnumerateArray(), out ScopedApi<JsonElement> arrayItem).Add(new MethodBodyStatement[]
                    {
                       NullCheckCollectionItemIfRequired(valueType.ElementType, arrayItem, listVariable.Add(Null), new MethodBodyStatement[]
                        {
                            DeserializeValue(valueType.ElementType, arrayItem, serializationFormat, out ValueExpression deserializedListElement),
                            listVariable.Add(deserializedListElement),
                        })
                    })
                };
                value = listVariable;
                return deserializeArrayStatement;
            }
            else if (valueType.IsDictionary)
            {
                var deserializeDictionaryStatement = new MethodBodyStatement[]
                {
                    Declare("dictionary", New.Dictionary(valueType.Arguments[0], valueType.Arguments[1]), out var dictionary),
                    ForEachStatement.Create("prop", jsonElement.EnumerateObject(), out ScopedApi<JsonProperty> prop).Add(new MethodBodyStatement[]
                    {
                        CreateDeserializeDictionaryValueStatement(valueType.ElementType, dictionary, prop, serializationFormat)
                    })
                };
                value = dictionary;
                return deserializeDictionaryStatement;
            }
            else
            {
                value = CreateDeserializeValueExpression(valueType, serializationFormat, jsonElement);
                return MethodBodyStatement.Empty;
            }
        }

        private ValueExpression CreateDeserializeValueExpression(
            CSharpType valueType,
            SerializationFormat serializationFormat,
            ScopedApi<JsonElement> jsonElement)
        {
            var data = jsonElement.GetUtf8Bytes();
            var result = valueType switch
            {
                { IsFrameworkType: true } when valueType.FrameworkType == typeof(Nullable<>) =>
                    ScmCodeModelGenerator.Instance.TypeFactory.DeserializeJsonValue(
                        valueType.Arguments[0], jsonElement, data,
                        _mrwOptionsParameterSnippet, serializationFormat),
                { IsFrameworkType: true } =>
                    ScmCodeModelGenerator.Instance.TypeFactory.DeserializeJsonValue(valueType,
                        jsonElement, data, _mrwOptionsParameterSnippet,
                        serializationFormat),
                { IsEnum: true } =>
                    valueType.ToEnum(ScmCodeModelGenerator.Instance.TypeFactory.DeserializeJsonValue(
                        valueType.UnderlyingEnumType!, jsonElement, data,
                        _mrwOptionsParameterSnippet, serializationFormat)),
                _ => GetDeserializationMethodInvocationForType(valueType, jsonElement, data,
                    _mrwOptionsParameterSnippet)
            };

            if (valueType.IsFrameworkType && valueType.FrameworkType == typeof(Uri))
            {
                return new TernaryConditionalExpression(
                       Static<string>().Invoke(nameof(string.IsNullOrEmpty), jsonElement.GetString()),
                       Null,
                       result);
            }

            return result;
        }

        private MethodBodyStatement CreateDeserializeDictionaryValueStatement(
            CSharpType dictionaryItemType,
            DictionaryExpression dictionary,
            ScopedApi<JsonProperty> property,
            SerializationFormat serializationFormat)
        {
            var deserializeValueBlock = new MethodBodyStatement[]
            {
                DeserializeValue(dictionaryItemType, property.Value(), serializationFormat, out var value),
                dictionary.Add(property.Name(), value)
            };

            if (TypeRequiresNullCheckInSerialization(dictionaryItemType))
            {
                return new IfElseStatement
                (
                    property.Value().ValueKindEqualsNull(),
                    dictionary.Add(property.Name(), Null),
                    deserializeValueBlock
                );
            }

            return deserializeValueBlock;
        }

        private static MethodBodyStatement NullCheckCollectionItemIfRequired(
            CSharpType collectionItemType,
            ScopedApi<JsonElement> arrayItemVar,
            MethodBodyStatement assignNull,
            MethodBodyStatement deserializeValue)
            => TypeRequiresNullCheckInSerialization(collectionItemType)
                ? new IfElseStatement(arrayItemVar.ValueKindEqualsNull(), assignNull, deserializeValue)
                : deserializeValue;

        private ConstructorProvider BuildEmptyConstructor()
        {
            var accessibility = _isStruct ? MethodSignatureModifiers.Public : MethodSignatureModifiers.Internal;
            return new ConstructorProvider(
                signature: new ConstructorSignature(Type, $"Initializes a new instance of {Type:C} for deserialization.", accessibility, Array.Empty<ParameterProvider>()),
                bodyStatements: MethodBodyStatement.Empty,
                this);
        }

        /// <summary>
        /// Produces the validation body statements for the serialization format.
        /// </summary>
        private MethodBodyStatement CreateValidateFormat(CSharpType modelInterface, string action, ValueExpression expectedFormat)
        {
            /*
                var format = options.Format == "W" ? GetFormatFromOptions(options) : options.Format;
                if (format != <formatValue>)
                {
                    throw new FormatException($"The model {nameof(ThisModel)} does not support '{format}' format.");
                }
            */
            MethodBodyStatement[] statements =
            [
                GetConcreteFormat(_mrwOptionsParameterSnippet, modelInterface, out VariableExpression format),
                new IfStatement(format.NotEqual(expectedFormat))
                {
                    ThrowValidationFailException(format, modelInterface.Arguments[0], action)
                },
            ];

            return statements;
        }

        private MethodBodyStatement GetConcreteFormat(ScopedApi<ModelReaderWriterOptions> options, CSharpType iModelTInterface, out VariableExpression format)
        {
            var cast = This.CastTo(iModelTInterface);
            var invokeGetFormatFromOptions = cast.Invoke(nameof(IPersistableModel<object>.GetFormatFromOptions), options);
            var condition = new TernaryConditionalExpression(
                options.Format().Equal(ModelReaderWriterOptionsSnippets.WireFormat),
                invokeGetFormatFromOptions,
                options.Format());
            var reference = new VariableExpression(typeof(string), "format");
            format = reference;
            return Declare(reference, condition);
        }

        private static MethodBodyStatement ThrowValidationFailException(ValueExpression format, CSharpType modelType, string action)
            => Throw(New.Instance(
                typeof(FormatException),
                new FormattableStringExpression($"The model {{{0}}} does not support {action} '{{{1}}}' format.",
                [
                    Nameof(modelType),
                    format
                ])));

        /// <summary>
        /// Constructs the body statements for the JsonModelWriteCore method containing the serialization for the model properties.
        /// </summary>
        private MethodBodyStatement[] CreateWritePropertiesStatements(bool isDynamicModelWithNonDynamicBase)
        {
            List<MethodBodyStatement> propertyStatements = new();

            if (isDynamicModelWithNonDynamicBase)
            {
                foreach (var baseModelProvider in EnumerateBaseModelProviders())
                {
                    foreach (var property in baseModelProvider.CanonicalView.Properties)
                    {
                        if (property.WireInfo == null || property.WireInfo.IsHttpMetadata)
                        {
                            continue;
                        }

                        propertyStatements.Add(ExperimentalApiHelpers.Suppress(
                            CreateWritePropertyStatement(property.WireInfo, property.Type, property.Name, property, property.WireInfo?.SerializationFormat,
                                ScmModelProvider.GetNullablePropertyPresence(property)),
                            ExperimentalApiHelpers.GetMemberSuppressions(property)));
                    }

                    foreach (var field in baseModelProvider.CanonicalView.Fields)
                    {
                        if (field.WireInfo == null || field.WireInfo.IsHttpMetadata)
                        {
                            continue;
                        }

                        propertyStatements.Add(ExperimentalApiHelpers.Suppress(
                            CreateWritePropertyStatement(field.WireInfo, field.Type, field.Name, field, field.WireInfo?.SerializationFormat),
                            ExperimentalApiHelpers.GetMemberSuppressions(field)));
                    }
                }
            }

            // we should only write those properties with wire info and are payload properties.
            // Those properties without wireinfo indicate they are not spec properties.
            foreach (var property in _model.CanonicalView.Properties)
            {
                if (property.WireInfo == null || property.WireInfo.IsHttpMetadata)
                {
                    continue;
                }

                propertyStatements.Add(ExperimentalApiHelpers.Suppress(
                    CreateWritePropertyStatement(property.WireInfo, property.Type, property.Name, property, property.WireInfo.SerializationFormat,
                        ScmModelProvider.GetNullablePropertyPresence(property)),
                    ExperimentalApiHelpers.GetMemberSuppressions(property)));
            }

            foreach (var field in _model.CanonicalView.Fields)
            {
                if (field.WireInfo == null || field.WireInfo.IsHttpMetadata)
                {
                    continue;
                }

                propertyStatements.Add(ExperimentalApiHelpers.Suppress(
                    CreateWritePropertyStatement(field.WireInfo, field.Type, field.Name, field, field.WireInfo?.SerializationFormat),
                    ExperimentalApiHelpers.GetMemberSuppressions(field)));
            }

            return [.. propertyStatements];
        }

        private MethodBodyStatement CreateWritePropertyStatement(
            PropertyWireInformation wireInfo,
            CSharpType propertyType,
            string propertyName,
            MemberExpression propertyExpression,
            SerializationFormat? serializationFormat,
            FieldProvider? presence = null)
        {
            var propertySerializationName = GetJsonSerializedName(wireInfo);
            var propertySerializationFormat = wireInfo.SerializationFormat;
            var propertyIsReadOnly = wireInfo.IsReadOnly;
            var propertyIsRequired = wireInfo.IsRequired;
            var propertyIsNullable = wireInfo.IsNullable;

            // Generate the serialization statements for the property
            var serializationStatement = DiscriminatedUnionSerialization.RequiresEnvelope(wireInfo.InputType, propertyType)
                ? CreateEnvelopeSerializationStatement(
                    wireInfo.InputType!, propertyType, propertyExpression, propertySerializationName)
                : CreateSerializationStatement(propertyType, propertyExpression, propertySerializationFormat, propertySerializationName);

            // Check for encoded arrays and override the serialization statement
            if (serializationFormat.HasValue && (propertyType.IsList || propertyType.IsArray))
            {
                if (ArrayKnownEncodingExtensions.TryGetDelimiter(serializationFormat.Value, out var delimiter))
                {
                    var elementType = propertyType.ElementType;
                    if (IsSupportedEncodedArrayElementType(elementType))
                    {
                        serializationStatement = CreateEncodedArraySerializationStatement(
                            propertyType,
                            propertyExpression,
                            serializationFormat.Value);
                    }
                }
            }

            // Check for custom serialization hooks
            foreach (var attribute in _model.CustomCodeView?.Attributes
                         .Where(a => a.Type.Name == CodeGenAttributes.CodeGenSerializationAttributeName) ?? [])
            {
                if (CodeGenAttributes.TryGetCodeGenSerializationAttributeValue(
                        attribute,
                        out var name,
                        out _,
                        out var serializationHook,
                        out _,
                        out _) && name == propertyName && serializationHook != null)
                {
                    serializationStatement = This.Invoke(
                            serializationHook,
                            _utf8JsonWriterSnippet,
                            _serializationOptionsParameter)
                        .Terminate();
                }
            }

            var writePropertySerializationStatements = new MethodBodyStatement[]
            {
                _utf8JsonWriterSnippet.WritePropertyName(propertySerializationName),
                serializationStatement
            };

            // Wrap the serialization statement in a check for whether the property is defined
            var wrapInIsDefinedStatement = WrapInIsDefined(
                propertyExpression,
                propertyType,
                propertySerializationName,
                propertyIsRequired,
                propertyIsReadOnly,
                propertyIsNullable,
                writePropertySerializationStatements,
                presence);

            return wrapInIsDefinedStatement;
        }

        private MethodBodyStatement WrapInIsDefined(
            MemberExpression propertyExpression,
            CSharpType propertyType,
            string jsonSerializedName,
            bool propertyIsRequired,
            bool propertyIsReadOnly,
            bool propertyIsNullable,
            MethodBodyStatement writePropertySerializationStatement,
            FieldProvider? presence)
        {
#pragma warning disable SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.
            ScopedApi<bool>? patchCheck = _jsonPatchProperty != null
                ? Not(_jsonPatchProperty.As<JsonPatch>().Contains(LiteralU8($"$.{jsonSerializedName}")))
                : null;
#pragma warning restore SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.

            // Non-nullable value types or required non-nullable properties that aren't read-only
            // can be serialized directly with just patch checking
            if (!propertyIsReadOnly &&
                (IsNonNullableValueType(propertyType) || (propertyIsRequired && !propertyIsNullable)))
            {
                if (patchCheck == null)
                {
                    return writePropertySerializationStatement;
                }

                return (propertyType.IsList || propertyType.IsArray)
                    ? CreateConditionalPatchSerializationStatement(jsonSerializedName, null, writePropertySerializationStatement, writePropertySerializationStatement)
                    : new IfStatement(patchCheck) { writePropertySerializationStatement };
            }

            // Everything else goes through conditional serialization
            return CreateConditionalSerializationStatement(
                propertyType,
                propertyExpression,
                propertyIsReadOnly,
                propertyIsNullable,
                propertyIsRequired,
                jsonSerializedName,
                patchCheck,
                writePropertySerializationStatement,
                presence);
        }

        /// <summary>
        /// Creates a serialization statement for the specified type.
        /// </summary>
        /// <param name="serializationType">The type being serialized.</param>
        /// <param name="value">The value to be serialized.</param>
        /// <param name="serializationFormat">The serialization format.</param>
        /// <returns>The serialization statement.</returns>
        private MethodBodyStatement CreateSerializationStatement(
            CSharpType serializationType,
            ValueExpression value,
            SerializationFormat serializationFormat,
            string serializedName)
        {
            MethodBodyStatement? statement = serializationType switch
            {
                { IsDictionary: true } =>
                    CreateDictionarySerializationStatement(
                        value.AsDictionary(serializationType),
                        serializationFormat,
                        serializedName),
                { IsList: true } or { IsArray: true } =>
                    CreateListSerializationStatement(GetEnumerableExpression(value, serializationType),
                        serializationFormat,
                        serializedName),
                { IsCollection: false } =>
                    CreateValueSerializationStatement(serializationType, serializationFormat, value),
                _ => null,
            };

            if (statement == null)
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                   DiagnosticCodes.UnsupportedSerialization,
                   $"Serialization of type {serializationType.Name} is not supported.",
                   severity: EmitterDiagnosticSeverity.Warning);
                return CreateValueSerializationStatement(serializationType, serializationFormat, value);
            }

            return statement;
        }

#pragma warning disable SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.

        private MethodBodyStatement CreateDictionarySerializationStatement(
           DictionaryExpression dictionary,
           SerializationFormat serializationFormat,
           string serializedName)
        {
            return _jsonPatchProperty != null
                ? CreateDictionarySerializationWithPatch(
                    dictionary,
                    serializationFormat,
                    _jsonPatchProperty.As<JsonPatch>(),
                    serializedName)
                : CreateDictionarySerialization(dictionary, serializationFormat, serializedName);
        }

        private MethodBodyStatement CreateListSerializationStatement(
            ScopedApi array,
            SerializationFormat serializationFormat,
            string serializedName)
        {
            // Handle ReadOnlyMemory<T> serialization
            bool isReadOnlySpan = array.Type.ElementType.IsFrameworkType && array.Type.ElementType.FrameworkType == typeof(ReadOnlySpan<>);
            CSharpType itemType = isReadOnlySpan ? array.Type.ElementType.Arguments[0] : array.Type.Arguments[0];
            var collection = isReadOnlySpan
                ? array.NullableStructValue(array.Type.ElementType).Property(nameof(ReadOnlyMemory<byte>.Span))
                : array;

            return _jsonPatchProperty != null
                ? CreateListSerializationWithPatch(
                    collection,
                    itemType,
                    isReadOnlySpan,
                    _jsonPatchProperty.As<JsonPatch>(),
                    serializationFormat,
                    serializedName)
                : CreateListSerialization(collection, itemType, serializationFormat);
        }
#pragma warning restore SCME0001 // Type is for evaluation purposes only and is subject to change or removal in future updates.

        private MethodBodyStatement CreateListSerialization(
            ValueExpression collection,
            CSharpType itemType,
            SerializationFormat serializationFormat)
        {
            return new[]
            {
                _utf8JsonWriterSnippet.WriteStartArray(),
                new ForEachStatement(itemType, "item", collection, false, out VariableExpression item)
                {
                    CreateNullCheckAndSerializationStatement(itemType, item, serializationFormat, string.Empty)
                },
                _utf8JsonWriterSnippet.WriteEndArray()
            };
        }

        private static bool IsSupportedEncodedArrayElementType(CSharpType elementType)
        {
            // Support string arrays
            if (elementType.IsFrameworkType && elementType.FrameworkType == typeof(string))
            {
                return true;
            }

            // Support string enum arrays
            if (elementType.IsEnum && elementType.UnderlyingEnumType?.Equals(typeof(string)) == true)
            {
                return true;
            }
            return false;
        }

        private MethodBodyStatement CreateEncodedArraySerializationStatement(
            CSharpType propertyType,
            ValueExpression propertyExpression,
            SerializationFormat serializationFormat)
        {
            if (!ArrayKnownEncodingExtensions.TryGetDelimiter(serializationFormat, out var delimiter))
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                    DiagnosticCodes.UnsupportedSerialization,
                    $"Unsupported array serialization format: {serializationFormat}");
                return MethodBodyStatement.Empty;
            }

            var elementType = propertyType.ElementType;

            ValueExpression stringJoinExpression;
            if (elementType.IsFrameworkType && elementType.FrameworkType == typeof(string))
            {
                stringJoinExpression = StringSnippets.Join(Literal(delimiter), propertyExpression);
            }
            else if (elementType.IsEnum && elementType.UnderlyingEnumType?.Equals(typeof(string)) == true)
            {
                var x = new VariableExpression(elementType, "x");
                var body = elementType.ToSerial(x);
                var selectExpression = propertyExpression.Invoke(nameof(Enumerable.Select),
                    [new FuncExpression([x.Declaration], body)],
                    [],
                    false,
                    extensionType: typeof(Enumerable));
                stringJoinExpression = StringSnippets.Join(Literal(delimiter), selectExpression);
            }
            else
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                   DiagnosticCodes.UnsupportedSerialization,
                   $"Encoded array serialization is only supported for string and string enum arrays. Element type: {elementType.Name}.",
                   severity: EmitterDiagnosticSeverity.Warning);
                stringJoinExpression = propertyExpression.InvokeToString();
            }

            return _utf8JsonWriterSnippet.WriteStringValue(stringJoinExpression);
        }

        private MethodBodyStatement[] CreateEncodedArrayDeserializationStatements(
            CSharpType propertyType,
            VariableExpression variableExpression,
            ScopedApi<JsonProperty> jsonProperty,
            SerializationFormat serializationFormat)
        {
            if (!ArrayKnownEncodingExtensions.TryGetDelimiter(serializationFormat, out var delimiter))
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                    DiagnosticCodes.UnsupportedSerialization,
                    $"Unsupported array serialization format: {serializationFormat}");
                return [];
            }
            var elementType = propertyType.ElementType;
            var delimiterChar = Literal(delimiter!.ToCharArray()[0]);
            var isStringElement = elementType.IsFrameworkType && elementType.FrameworkType == typeof(string);

            var getStringStatement = Declare("stringValue", typeof(string), jsonProperty.Value().GetString(), out var stringValueVar);
            var isNullOrEmptyCheck = StringSnippets.IsNullOrEmpty(stringValueVar.As<string>());

            MethodBodyStatement createArrayStatement;

            if (isStringElement)
            {
                var splitResult = stringValueVar.As<string>().Split(delimiterChar);
                if (propertyType.IsArray)
                {
                    var emptyExpression = New.Array(elementType);
                    var conditionalExpression = new TernaryConditionalExpression(
                        isNullOrEmptyCheck, emptyExpression, splitResult);
                    createArrayStatement = variableExpression.Assign(conditionalExpression).Terminate();
                }
                else if (propertyType.IsList)
                {
                    var listType = New.List(elementType);
                    var populatedExpression = New.Instance(typeof(List<>).MakeGenericType(elementType.FrameworkType), splitResult);
                    var conditionalExpression = new TernaryConditionalExpression(
                        isNullOrEmptyCheck, listType, populatedExpression);
                    createArrayStatement = variableExpression.Assign(conditionalExpression).Terminate();
                }
                else
                {
                    var initType = propertyType.PropertyInitializationType;
                    var listExpression = New.Instance(initType, splitResult);
                    var conditionalExpression = new TernaryConditionalExpression(
                        isNullOrEmptyCheck, New.Instance(initType), listExpression);
                    createArrayStatement = variableExpression.Assign(conditionalExpression).Terminate();
                }
            }
            else if (elementType.IsEnum && elementType.UnderlyingEnumType?.Equals(typeof(string)) == true)
            {
                var s = new VariableExpression(typeof(string), "s");
                var trimmedS = s.Invoke(nameof(string.Trim));
                var parseExpression = elementType.ToEnum(trimmedS);

                var splitAndParse = stringValueVar.As<string>().Split(delimiterChar)
                    .Invoke(nameof(Enumerable.Select), new FuncExpression([s.Declaration], parseExpression));

                if (propertyType.IsArray)
                {
                    var conditionalExpression = new TernaryConditionalExpression(
                        isNullOrEmptyCheck,
                        New.Array(elementType),
                        splitAndParse.Invoke(nameof(Enumerable.ToArray)));
                    createArrayStatement = variableExpression.Assign(conditionalExpression).Terminate();
                }
                else
                {
                    var initType = propertyType.PropertyInitializationType;
                    var conditionalExpression = new TernaryConditionalExpression(
                        isNullOrEmptyCheck,
                        New.Instance(initType),
                        New.Instance(initType, splitAndParse.Invoke(nameof(Enumerable.ToList)).CastTo(new CSharpType(typeof(IList<>), elementType))));
                    createArrayStatement = variableExpression.Assign(conditionalExpression).Terminate();
                }
            }
            else
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                   DiagnosticCodes.UnsupportedSerialization,
                   $"Encoded array deserialization is only supported for string and string enum arrays. Element type: {elementType.Name}.",
                   severity: EmitterDiagnosticSeverity.Warning);
                createArrayStatement = variableExpression.Assign(propertyType.IsList ? New.Instance(propertyType) : New.Array(elementType)).Terminate();
            }
            return
            [
                getStringStatement,
                createArrayStatement
            ];
        }

        private MethodBodyStatement CreateDictionarySerialization(
            DictionaryExpression dictionary,
            SerializationFormat serializationFormat,
            string serializedName)
        {
            return new[]
            {
                _utf8JsonWriterSnippet.WriteStartObject(),
                new ForEachStatement("item", dictionary, out KeyValuePairExpression keyValuePair)
                {
                    _utf8JsonWriterSnippet.WritePropertyName(keyValuePair.Key),
                    TypeRequiresNullCheckInSerialization(keyValuePair.ValueType) ?
                    new IfStatement(keyValuePair.Value.Equal(Null)) { _utf8JsonWriterSnippet.WriteNullValue(), Continue }: MethodBodyStatement.Empty,
                    CreateSerializationStatement(keyValuePair.ValueType, keyValuePair.Value, serializationFormat, serializedName)
                },
                _utf8JsonWriterSnippet.WriteEndObject()
            };
        }

        private MethodBodyStatement CreateNullCheckAndSerializationStatement(
            CSharpType itemType,
            ValueExpression element,
            SerializationFormat serializationFormat,
            string serializedName)
        {
            if (!TypeRequiresNullCheckInSerialization(itemType))
            {
                return CreateSerializationStatement(itemType, element, serializationFormat, serializedName);
            }

            return new[]
            {
                new IfStatement(element.Equal(Null)) { _utf8JsonWriterSnippet.WriteNullValue(), Continue },
                CreateSerializationStatement(itemType, element, serializationFormat, serializedName)
            };
        }

        private MethodBodyStatement CreateValueSerializationStatement(
            CSharpType type,
            SerializationFormat serializationFormat,
            ValueExpression value)
        {
            return ScmCodeModelGenerator.Instance.TypeFactory.SerializeJsonValue(type, value, _utf8JsonWriterSnippet, _mrwOptionsParameterSnippet, serializationFormat);
        }

        internal static MethodBodyStatement SerializeJsonValueCore(
            CSharpType valueType,
            ValueExpression value,
            ScopedApi<Utf8JsonWriter> utf8JsonWriter,
            ScopedApi<ModelReaderWriterOptions> mrwOptionsParameter,
            SerializationFormat serializationFormat)
        {
            // append the `.Value` if needed (when the type is nullable and a value type)
            value = value.NullableStructValue(valueType);

            // Handle enums
            if (valueType.IsEnum)
            {
                if (valueType.IsStruct) // extensible enum
                {
                    if (valueType.UnderlyingEnumType.Equals(typeof(string)))
                    {
                        return utf8JsonWriter.WriteStringValue(value.Invoke(nameof(ToString)));
                    }

                    return utf8JsonWriter.WriteNumberValue(value.Invoke($"ToSerial{valueType.UnderlyingEnumType.Name}"));
                }
                else // fixed enum
                {
                    if (valueType.UnderlyingEnumType.Equals(typeof(int))
                        || (valueType.IsFrameworkType && valueType.FrameworkType.IsEnum))
                    {
                        // when the fixed enum is implemented as int, or is an external C# enum without
                        // generated ToSerial methods, we cast to the underlying value
                        return utf8JsonWriter.WriteNumberValue(value.CastTo(valueType.UnderlyingEnumType));
                    }

                    if (valueType.UnderlyingEnumType.Equals(typeof(string)))
                    {
                        return utf8JsonWriter.WriteStringValue(value.Invoke($"ToSerial{valueType.UnderlyingEnumType.Name}"));
                    }

                    return utf8JsonWriter.WriteNumberValue(value.Invoke($"ToSerial{valueType.UnderlyingEnumType.Name}"));
                }
            }

            // Handle non-enum types
            if (!valueType.IsFrameworkType)
            {
                return utf8JsonWriter.WriteObjectValue(value.As(valueType), options: mrwOptionsParameter);
            }

            // Handle framework types
            var frameworkType = valueType.FrameworkType;
            MethodBodyStatement? statement = frameworkType switch
            {
                var t when t == typeof(JsonElement) =>
                    value.As<JsonElement>().WriteTo(utf8JsonWriter),
                var t when ValueTypeIsInt(t) && serializationFormat == SerializationFormat.Int_String =>
                    utf8JsonWriter.WriteStringValue(value.InvokeToString()),
                var t when ValueTypeIsNumber(t) =>
                    utf8JsonWriter.WriteNumberValue(value),
                var t when t == typeof(object) =>
                    utf8JsonWriter.WriteObjectValue(value.As(frameworkType), mrwOptionsParameter),
                var t when t == typeof(string) || t == typeof(char) || t == typeof(Guid) =>
                    utf8JsonWriter.WriteStringValue(value),
                var t when t == typeof(bool) =>
                    serializationFormat == SerializationFormat.Boolean_String
                        ? utf8JsonWriter.WriteStringValue(new TernaryConditionalExpression(value, Literal("true"), Literal("false")))
                        : utf8JsonWriter.WriteBooleanValue(value),
                var t when t == typeof(byte[]) =>
                    utf8JsonWriter.WriteBase64StringValue(value, serializationFormat.ToFormatSpecifier()),
                var t when t == typeof(DateTimeOffset) || t == typeof(DateTime) || t == typeof(TimeSpan) =>
                    SerializeDateTimeRelatedTypes(frameworkType, serializationFormat, value, utf8JsonWriter, mrwOptionsParameter),
                var t when t == typeof(IPAddress) =>
                    utf8JsonWriter.WriteStringValue(value.InvokeToString()),
                var t when t == typeof(Uri) =>
                    utf8JsonWriter.WriteStringValue(new MemberExpression(value, nameof(Uri.AbsoluteUri))),
                var t when t == typeof(BinaryData) =>
                    SerializeBinaryData(frameworkType, serializationFormat, value, utf8JsonWriter),
                var t when t == typeof(Stream) =>
                    utf8JsonWriter.WriteBinaryData(BinaryDataSnippets.FromStream(value, false)),
                var t when t == typeof(FileBinaryContent) =>
                    utf8JsonWriter.WriteObjectValue(value.As<FileBinaryContent>(), mrwOptionsParameter),
                _ => null
            };

            if (statement is null)
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                    DiagnosticCodes.UnsupportedSerialization,
                    $"Serialization of type {valueType.Name} is not supported.",
                    severity: EmitterDiagnosticSeverity.Warning);
                return utf8JsonWriter.WriteObjectValue(value.As(valueType), mrwOptionsParameter);
            }

            return statement;
        }

        internal static ValueExpression DeserializeJsonValueCore(
            CSharpType valueType,
            ScopedApi<JsonElement> element,
            ScopedApi<BinaryData> data,
            ScopedApi<ModelReaderWriterOptions> mrwOptions,
            SerializationFormat format)
        {
            // Handle enums
            if (valueType.IsEnum)
            {
                var underlyingValue = DeserializeJsonValueCore(
                    new CSharpType(valueType.UnderlyingEnumType!),
                    element,
                    data,
                    mrwOptions,
                    format);
                return valueType.ToEnum(underlyingValue);
            }

            // Handle nullable types
            if (valueType.IsFrameworkType && valueType.FrameworkType == typeof(Nullable<>))
            {
                return DeserializeJsonValueCore(valueType.Arguments[0], element, data, mrwOptions, format);
            }

            // Handle non-framework types
            if (!valueType.IsFrameworkType)
            {
                return GetDeserializationMethodInvocationForType(valueType, element, data, mrwOptions);
            }

            // Handle framework types
            var frameworkType = valueType.FrameworkType;
            ValueExpression? exp = frameworkType switch
            {
                Type t when t == typeof(Uri) =>
                    New.Instance<Uri>(element.GetString(), FrameworkEnumValue(UriKind.RelativeOrAbsolute)),
                Type t when t == typeof(IPAddress) =>
                    Static<IPAddress>().Invoke(nameof(IPAddress.Parse), element.GetString()),
                Type t when t == typeof(BinaryData) =>
                    format is SerializationFormat.Bytes_Base64 or SerializationFormat.Bytes_Base64Url
                        ? BinaryDataSnippets.FromBytes(element.GetBytesFromBase64(format.ToFormatSpecifier()))
                        : element.GetUtf8Bytes(),
                Type t when t == typeof(byte[]) =>
                    format is SerializationFormat.Bytes_Base64 or SerializationFormat.Bytes_Base64Url
                        ? element.GetBytesFromBase64(format.ToFormatSpecifier())
                        : element.GetUtf8Bytes().ToArray(),
                Type t when t == typeof(Stream) =>
                    element.GetUtf8Bytes().ToStream(),
                Type t when t == typeof(FileBinaryContent) =>
                    New.Instance<FileBinaryContent>(New.Instance<MemoryStream>(element.GetBytesFromBase64(), Literal(false))),
                Type t when t == typeof(JsonElement) =>
                    element.InvokeClone(),
                Type t when t == typeof(object) =>
                    element.GetObject(),
                Type t when t == typeof(bool) =>
                    format == SerializationFormat.Boolean_String
                        ? Static<bool>().Invoke(nameof(bool.Parse), element.GetString())
                        : element.GetBoolean(),
                Type t when t == typeof(char) =>
                    element.GetChar(),
                Type t when ValueTypeIsInt(t) =>
                    GetIntTypeDeserializationExpress(element, t, format),
                Type t when t == typeof(float) =>
                    element.GetSingle(),
                Type t when t == typeof(double) =>
                    element.GetDouble(),
                Type t when t == typeof(decimal) =>
                    element.GetDecimal(),
                Type t when t == typeof(string) =>
                    element.GetString(),
                Type t when t == typeof(Guid) =>
                    element.GetGuid(),
                Type t when t == typeof(DateTimeOffset) =>
                    format == SerializationFormat.DateTime_Unix
                        ? DateTimeOffsetSnippets.FromUnixTimeSeconds(element.GetInt64())
                        : element.GetDateTimeOffset(format.ToFormatSpecifier()),
                Type t when t == typeof(DateTime) =>
                    element.GetDateTime(),
                Type t when t == typeof(TimeSpan) => format switch
                {
                    SerializationFormat.Duration_Seconds => TimeSpanSnippets.FromSeconds(element.GetInt32()),
                    SerializationFormat.Duration_Seconds_Int64 => TimeSpanSnippets.FromSeconds(element.GetInt64()),
                    SerializationFormat.Duration_Seconds_Float or SerializationFormat.Duration_Seconds_Double => TimeSpanSnippets.FromSeconds(element.GetDouble()),
                    SerializationFormat.Duration_Milliseconds => TimeSpanSnippets.FromMilliseconds(element.GetInt32()),
                    SerializationFormat.Duration_Milliseconds_Int64 => TimeSpanSnippets.FromMilliseconds(element.GetInt64()),
                    SerializationFormat.Duration_Milliseconds_Float or SerializationFormat.Duration_Milliseconds_Double => TimeSpanSnippets.FromMilliseconds(element.GetDouble()),
                    _ => element.GetTimeSpan(format.ToFormatSpecifier())
                },
                _ => null,
            };

            if (exp is null)
            {
                ScmCodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                    DiagnosticCodes.UnsupportedSerialization,
                    $"Deserialization of type {valueType.Name} may not be supported using MRW serialization.",
                    severity: EmitterDiagnosticSeverity.Warning);
                // Fall back to MRW deserialization for framework type
                return ModelReaderWriterSnippets.Read(
                    valueType,
                    data,
                    mrwOptions);
            }

            return exp;
        }

        private static bool ValueTypeIsInt(Type valueType) =>
            valueType == typeof(long) ||
            valueType == typeof(ulong) ||
            valueType == typeof(int) ||
            valueType == typeof(uint) ||
            valueType == typeof(short) ||
            valueType == typeof(ushort) ||
            valueType == typeof(sbyte) ||
            valueType == typeof(byte);

        private static bool ValueTypeIsNumber(Type valueType) =>
            valueType == typeof(decimal) ||
            valueType == typeof(double) ||
            valueType == typeof(float) ||
            ValueTypeIsInt(valueType);

        private static ValueExpression GetIntTypeDeserializationExpress(ScopedApi<JsonElement> element, Type type, SerializationFormat format) => format switch
        {
            // when `@encode(string)`, the type is serialized as string, so we need to deserialize it from string
            // sbyte.Parse(element.GetString())
            SerializationFormat.Int_String => Static(type).Invoke(nameof(int.Parse), [element.GetString()]),
            _ => type switch
            {
                Type t when t == typeof(long) => element.GetInt64(),
                Type t when t == typeof(ulong) => element.GetUInt64(),
                Type t when t == typeof(int) => element.GetInt32(),
                Type t when t == typeof(uint) => element.GetUInt32(),
                Type t when t == typeof(short) => element.GetInt16(),
                Type t when t == typeof(ushort) => element.GetUInt16(),
                Type t when t == typeof(sbyte) => element.GetSByte(),
                Type t when t == typeof(byte) => element.GetByte(),
                _ => throw new NotSupportedException($"Framework type {type} is not int.")
            }
        };

        private static MethodBodyStatement SerializeDateTimeRelatedTypes(Type valueType, SerializationFormat serializationFormat, ValueExpression value, ScopedApi<Utf8JsonWriter> utf8JsonWriter, ScopedApi<ModelReaderWriterOptions> mrwOptionsParameter)
        {
            var format = serializationFormat.ToFormatSpecifier();
            return serializationFormat switch
            {
                SerializationFormat.Duration_Seconds => utf8JsonWriter.WriteNumberValue(ConvertSnippets.InvokeToInt32(MathSnippets.InvokeRound(value.As<TimeSpan>().TotalSeconds()))),
                SerializationFormat.Duration_Seconds_Int64 => utf8JsonWriter.WriteNumberValue(ConvertSnippets.InvokeToInt64(MathSnippets.InvokeRound(value.As<TimeSpan>().TotalSeconds()))),
                SerializationFormat.Duration_Seconds_Float or SerializationFormat.Duration_Seconds_Double => utf8JsonWriter.WriteNumberValue(value.As<TimeSpan>().TotalSeconds()),
                SerializationFormat.Duration_Milliseconds => utf8JsonWriter.WriteNumberValue(ConvertSnippets.InvokeToInt32(MathSnippets.InvokeRound(value.As<TimeSpan>().TotalMilliseconds()))),
                SerializationFormat.Duration_Milliseconds_Int64 => utf8JsonWriter.WriteNumberValue(ConvertSnippets.InvokeToInt64(MathSnippets.InvokeRound(value.As<TimeSpan>().TotalMilliseconds()))),
                SerializationFormat.Duration_Milliseconds_Float or SerializationFormat.Duration_Milliseconds_Double => utf8JsonWriter.WriteNumberValue(value.As<TimeSpan>().TotalMilliseconds()),
                SerializationFormat.DateTime_Unix => utf8JsonWriter.WriteNumberValue(value, format),
                _ => format is not null ? utf8JsonWriter.WriteStringValue(value, format) : utf8JsonWriter.WriteStringValue(value)
            };
        }

        private static MethodBodyStatement SerializeBinaryData(Type valueType, SerializationFormat serializationFormat, ValueExpression value, ScopedApi<Utf8JsonWriter> utf8JsonWriter)
        {
            if (serializationFormat is SerializationFormat.Bytes_Base64 or SerializationFormat.Bytes_Base64Url)
            {
                return utf8JsonWriter.WriteBase64StringValue(value.As<BinaryData>(), serializationFormat.ToFormatSpecifier());
            }
            return utf8JsonWriter.WriteBinaryData(value);
        }

        private static ScopedApi GetEnumerableExpression(ValueExpression expression, CSharpType enumerableType)
        {
            CSharpType itemType = enumerableType.IsReadOnlyMemory
                ? new CSharpType(typeof(ReadOnlySpan<>), enumerableType.IsNullable, enumerableType.Arguments[0])
                : enumerableType.ElementType;

            return expression.As(new CSharpType(typeof(IEnumerable<>), itemType));
        }

        private static bool IsNonNullableValueType(CSharpType propertyType)
            => propertyType is { IsNullable: false, IsValueType: true } && !propertyType.Equals(typeof(JsonElement));

        private MethodBodyStatement CreateConditionalSerializationStatement(
            CSharpType propertyType,
            MemberExpression propertyMemberExpression,
            bool isReadOnly,
            bool isNullable,
            bool isRequired,
            string serializedName,
            ValueExpression? patchCheck,
            MethodBodyStatement writePropertySerializationStatement,
            FieldProvider? presence)
        {
            ScopedApi<bool> condition;
            bool shouldCheckJsonPath = patchCheck != null && (propertyType.IsList || propertyType.IsArray);

            if (isRequired && isReadOnly)
            {
                condition = patchCheck != null
                    ? _isNotEqualToWireConditionSnippet.And(patchCheck)
                    : _isNotEqualToWireConditionSnippet;

                // add an if / else if statement to first check if the patch property contains the json collection
                if (shouldCheckJsonPath)
                {
                    return CreateConditionalPatchSerializationStatement(
                        serializedName,
                        condition,
                        writePropertySerializationStatement,
                        null);
                }

                return new IfStatement(condition)
                {
                    writePropertySerializationStatement
                };
            }

            var isDefinedCondition = propertyType is { IsCollection: true, IsReadOnlyMemory: false }
                ? OptionalSnippets.IsCollectionDefined(propertyMemberExpression, propertyType)
                : OptionalSnippets.IsDefined(propertyMemberExpression);

            if (!isRequired && isNullable)
            {
                if (presence != null || propertyType is { IsCollection: true, IsReadOnlyMemory: false })
                {
                    if (presence != null)
                    {
                        isDefinedCondition = OptionalSnippets.IsDefined(propertyMemberExpression, presence);
                    }
                    var writeNullableProperty = new IfElseStatement(
                        new IfStatement(propertyMemberExpression.NotEqual(Null)) { writePropertySerializationStatement },
                        _utf8JsonWriterSnippet.WriteNull(serializedName));
                    condition = isReadOnly ? _isNotEqualToWireConditionSnippet.And(isDefinedCondition) : isDefinedCondition;
                    if (shouldCheckJsonPath)
                    {
                        return CreateConditionalPatchSerializationStatement(
                            serializedName, condition, writeNullableProperty, null);
                    }
                    if (patchCheck != null)
                    {
                        condition = condition.And(patchCheck);
                    }
                    return new IfStatement(condition) { writeNullableProperty };
                }
            }

            if (patchCheck != null && !shouldCheckJsonPath)
            {
                isDefinedCondition = isDefinedCondition.And(patchCheck);
            }

            condition = isReadOnly ? _isNotEqualToWireConditionSnippet.And(isDefinedCondition) : isDefinedCondition;
            if (isRequired && isNullable)
            {
                if (shouldCheckJsonPath)
                {
                    return CreateConditionalPatchSerializationStatement(
                        serializedName,
                        condition,
                        writePropertySerializationStatement,
                        _utf8JsonWriterSnippet.WriteNull(serializedName));
                }

                var ifStatement = new IfStatement(condition) { writePropertySerializationStatement };
                var writeNull = _utf8JsonWriterSnippet.WriteNull(serializedName);
                return patchCheck != null
                    ? new IfElseStatement(ifStatement, [new IfStatement(patchCheck) { writeNull }], null)
                    : new IfElseStatement(ifStatement, writeNull);
            }

            if (shouldCheckJsonPath)
            {
                return CreateConditionalPatchSerializationStatement(
                    serializedName,
                    condition,
                    writePropertySerializationStatement,
                    null);
            }

            return new IfStatement(condition) { writePropertySerializationStatement };
        }

        /// <summary>
        /// Builds the JSON write core body statement for the additional binary data.
        /// </summary>
        /// <returns>The method body statement that writes the additional binary data.</returns>
        private MethodBodyStatement CreateWriteAdditionalRawDataStatement()
        {
            if (_rawDataField == null || _additionalBinaryDataProperty.Value != null)
            {
                return MethodBodyStatement.Empty;
            }

            var rawDataMemberExp = new MemberExpression(null, _rawDataField.Name);
            var rawDataDictionaryExp = rawDataMemberExp.AsDictionary(_rawDataField.Type);
            var forEachStatement = new ForEachStatement("item", rawDataDictionaryExp, out KeyValuePairExpression item)
            {
                CreateExternalPropertyReplacementKeyFilters(item),
                _utf8JsonWriterSnippet.WritePropertyName(item.Key),
                CreateSerializationStatement(_rawDataField.Type.Arguments[1], item.Value, SerializationFormat.Default, _rawDataField.WireInfo?.SerializedName ?? _rawDataField.Name),
            };

            return new IfStatement(_isNotEqualToWireConditionSnippet.And(rawDataDictionaryExp.NotEqual(Null)))
            {
                forEachStatement,
            };
        }

        private MethodBodyStatement CreateWriteAdditionalPropertiesStatement()
        {
            if (_inputModel.AdditionalProperties == null || AdditionalProperties.Length == 0)
            {
                return MethodBodyStatement.Empty;
            }

            var statements = new MethodBodyStatement[AdditionalProperties.Length];
            for (int i = 0; i < AdditionalProperties.Length; i++)
            {
                var additionalPropertiesProperty = AdditionalProperties[i];
                var tKey = additionalPropertiesProperty.Type.Arguments[0];
                var tValue = additionalPropertiesProperty.Type.Arguments[1];
                var serializedName = additionalPropertiesProperty.WireInfo?.SerializedName ?? additionalPropertiesProperty.Name;
                // generate serialization statements for each key-value pair in the additional properties dictionary
                var forEachStatement = new ForEachStatement("item", additionalPropertiesProperty.AsDictionary(tKey, tValue), out KeyValuePairExpression item)
                {
                    CreateExternalPropertyReplacementKeyFilters(item),
                    _utf8JsonWriterSnippet.WritePropertyName(item.Key),
                    tValue.IsNullable
                        ? CreateNullCheckAndSerializationStatement(tValue, item.Value, SerializationFormat.Default, serializedName)
                        : CreateSerializationStatement(tValue, item.Value, SerializationFormat.Default, serializedName),
                };
                statements[i] = ExperimentalApiHelpers.Suppress(forEachStatement,
                    ExperimentalApiHelpers.GetMemberSuppressions(additionalPropertiesProperty));
            }

            return statements;
        }

        /// <summary>
        /// Creates conditional continue statements for the generated additional-properties loop.
        /// The collection initializer passes the returned statements to ForEachStatement.Add;
        /// this does not mutate the additional-properties dictionary during generation.
        /// </summary>
        private MethodBodyStatement[] CreateExternalPropertyReplacementKeyFilters(KeyValuePairExpression item)
            => [.. EnumerateModelAndBaseModelProviders().SelectMany(model => model.ExternalPropertyReplacements)
                .Where(property => property.WireInfo is { IsHttpMetadata: false })
                .Select(property => GetJsonSerializedName(property.WireInfo!))
                .Distinct(StringComparer.Ordinal)
                .Select(name => new IfStatement(item.Key.Equal(Literal(name)))
                {
                    Continue
                })];

        private PropertyProvider? GetAdditionalBinaryDataPropertiesProp()
        {
            PropertyProvider? property = _model.Properties.FirstOrDefault(
                p => p.BackingField?.Name == AdditionalPropertiesHelper.AdditionalBinaryDataPropsFieldName);
            // search in the base model if the property is not found in the current model
            return property ?? EnumerateBaseModelProviders()
                .SelectMany(m => m.Properties)
                .FirstOrDefault(p => p.BackingField?.Name == AdditionalPropertiesHelper.AdditionalBinaryDataPropsFieldName);
        }

        private MethodProvider? FindCustomHookMethod(string hookName)
        {
            foreach (var model in EnumerateModelAndBaseModelProviders())
            {
                var method = model.CanonicalView.Methods.FirstOrDefault(m => m.Signature.Name == hookName);
                if (method != null)
                {
                    return method;
                }
            }
            return null;
        }

        /// <summary>
        /// Builds the argument list for a deserialization hook invocation by matching the hook's parameters
        /// to the known available arguments. Parameters are matched as follows:
        /// <list type="bullet">
        ///   <item><c>ref</c> parameters are matched to the designated ref variable argument.</item>
        ///   <item>Other parameters are matched by type name.</item>
        ///   <item>Unmatched parameters receive the <c>default</c> value for their type.</item>
        /// </list>
        /// </summary>
        private IReadOnlyList<ValueExpression> GetDeserializationHookArguments(
            string hookName,
            ValueExpression refVariable,
            IReadOnlyList<(string TypeName, ValueExpression Argument)> knownArguments)
        {
            var hookMethod = FindCustomHookMethod(hookName);
            if (hookMethod == null)
            {
                // Fall back: no method found, use previous behavior (first known arg, ref variable, no options)
                return [knownArguments[0].Argument, ByRef(refVariable)];
            }

            var args = new List<ValueExpression>();
            foreach (var param in hookMethod.Signature.Parameters)
            {
                if (param.IsRef)
                {
                    args.Add(ByRef(refVariable));
                }
                else
                {
                    var matched = knownArguments.FirstOrDefault(a => a.TypeName == param.Type.Name);
                    args.Add(matched.Argument ?? DefaultOf(param.Type));
                }
            }
            return args;
        }

        private List<AttributeStatement> GetSerializationAttributes()
        {
            List<AttributeStatement> serializationAttributes = _model.CustomCodeView?.Attributes
                .Where(a => a.Type.Name == CodeGenAttributes.CodeGenSerializationAttributeName)
                .ToList() ?? [];

            foreach (var baseModelProvider in EnumerateBaseModelProviders())
            {
                var customCodeView = baseModelProvider.CustomCodeView;
                if (customCodeView != null)
                {
                    serializationAttributes
                        .AddRange(customCodeView.Attributes
                        .Where(a => a.Type.Name == CodeGenAttributes.CodeGenSerializationAttributeName));
                }
            }

            return serializationAttributes;
        }

        private IEnumerable<ModelProvider> EnumerateModelAndBaseModelProviders()
        {
            // Custom code can create base-model cycles; stop at the first repeated provider.
            var visited = new HashSet<ModelProvider>();
            var model = _model;
            while (model != null && visited.Add(model))
            {
                yield return model;
                model = model.BaseModelProvider;
            }
        }

        private IEnumerable<ModelProvider> EnumerateBaseModelProviders()
        {
            // Custom code can create base-model cycles; include the current model in the visited set so
            // a cycle back to it is not yielded as one of its own bases.
            var visited = new HashSet<ModelProvider> { _model };
            var model = _model.BaseModelProvider;
            while (model != null && visited.Add(model))
            {
                yield return model;
                model = model.BaseModelProvider;
            }
        }

        private static bool TypeRequiresNullCheckInSerialization(CSharpType type)
        {
            if (type.IsCollection)
            {
                return true;
            }
            else if (type.IsNullable && type.IsValueType) // nullable value type
            {
                return true;
            }
            else if (!type.IsValueType && type.IsFrameworkType
                && (type.FrameworkType != typeof(string) || type.FrameworkType != typeof(byte[])))
            {
                // reference type, excluding string or byte[]
                return true;
            }

            return false;
        }

        private static string GetJsonSerializedName(PropertyWireInformation wireInfo)
        {
            return (wireInfo.SerializationOptions as ScmSerializationOptions)?.Json?.Name ?? wireInfo.SerializedName;
        }

        internal static ValueExpression GetDeserializationMethodInvocationForType(
            CSharpType modelType,
            ScopedApi element,
            ValueExpression? dataVariable,
            ValueExpression? optionsVariable = null)
        {
            return ScmCodeModelGenerator.Instance.TypeFactory.CSharpTypeMap.TryGetValue(modelType, out var provider) &&
                   provider is ModelProvider modelProvider
                ? GetDeserializationMethodInvocationForType(modelProvider, element, dataVariable, optionsVariable)
                : modelType.Deserialize(element, null, optionsVariable);
        }
    }
}
#pragma warning restore SCME0004
