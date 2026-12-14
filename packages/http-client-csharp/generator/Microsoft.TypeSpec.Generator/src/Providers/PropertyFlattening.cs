// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Providers
{
    // Deliberately bounded slice: scalar wrappers and required mutable collection paths.
    // Unsupported graphs retain their original shape rather than producing a lossy projection.
    internal static class PropertyFlattening
    {
        // The management projection's factory rewrite had a distinct emitted contract.
        // Keep this policy on the wire wrapper, not on model/property public APIs.
        private static readonly ConditionalWeakTable<PropertyProvider, object> LegacyFactoryWrappers = new();

        internal static bool UsesLegacyFactory(PropertyProvider wrapper) => LegacyFactoryWrappers.TryGetValue(wrapper, out _);

        internal static PropertyProvider[] Apply(ModelProvider model, PropertyProvider[] properties, Func<InputModelType, bool> isSafeFlattenEnabled,
            bool readOnlyProjections = false)
        {
            model.IsBuildingFlattenedProperties = true;
            try
            {
                return ApplyCore(model, properties, isSafeFlattenEnabled, readOnlyProjections);
            }
            finally
            {
                model.IsBuildingFlattenedProperties = false;
            }
        }

        private static PropertyProvider[] ApplyCore(ModelProvider model, PropertyProvider[] properties, Func<InputModelType, bool> isSafeFlattenEnabled,
            bool readOnlyProjections)
        {
            // Alias bodies bind generated owner storage names. A renamed custom
            // wrapper must stay nested until those bindings can be rewritten.
            var customOwnerSupported = model.CustomCodeView is not { } customOwner || HasOnlyStaticPropertyHelpers(customOwner) ||
                HasOnlyMappedAutoProperties(model, customOwner) && customOwner.Properties.All(p => properties.Any(generated =>
                generated.Name == p.Name && generated.InputProperty is { } source &&
                (source.Name == p.OriginalName || source.Name.ToIdentifierName() == p.OriginalName))) ||
                readOnlyProjections ||
                customOwner is NamedTypeSymbolProvider { HasOnlyStorageFreeDelegatingConstructor: true } ||
                model.InputModel.Properties.Any(p => p.Flatten) &&
                    customOwner is NamedTypeSymbolProvider { HasOnlyNonWireForwardingMethods: true };
            // A getter-only alias can coexist with handwritten wire constructors: it
            // neither rewrites their bodies nor adds new client initialization state.
            var constructorOnlyOwner = readOnlyProjections && model.CustomCodeView is { Constructors.Count: > 0, Properties.Count: 0, Fields.Count: 0, Methods.Count: 0 };
            if (!IsSupportedOwner(model, readOnlyProjections) || !customOwnerSupported && !constructorOnlyOwner)
            {
                return properties;
            }

            var hasPublishedProperties = model.LastContractView?.Properties.Any(p => MethodSignatureHelper.IsPublicApi(p.Modifiers, p.Attributes)) == true;
            var result = new List<PropertyProvider>(properties);
            var names = properties.Select(p => p.Name).Append(model.Name).ToHashSet();
            names.UnionWith(GetCustomMethodNames(model.CustomCodeView));
            HashSet<string>? customNames = null;
            if (readOnlyProjections && model.CustomCodeView is { } customView)
            {
                customNames = customView.Properties.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
                foreach (var customProperty in customView.Properties)
                {
                    if (customProperty.OriginalName != null)
                    {
                        customNames.Add(customProperty.OriginalName);
                    }
                }
                names.UnionWith(customNames);
            }
            HashSet<string>? lazyFieldNames = null;
            for (var ancestor = model.BaseModelProvider; ancestor != null; ancestor = ancestor.BaseModelProvider)
            {
                names.UnionWith(ancestor.CanonicalView.Properties.Select(p => p.Name));
            }
            // Descendant constructors forward this model's public parameters. Introducing
            // a base alias with a descendant's name can duplicate those parameters. Only
            // inspect input/custom metadata here: descendant canonical properties may be
            // waiting for this model's properties and would recursively re-enter Apply.
            var (descendantNames, descendantMemberNames) = GetDescendantNames(model.InputModel);
            foreach (var wrapper in properties)
            {
                if (wrapper.InputProperty is not InputModelProperty request || request.IsReadOnly && !readOnlyProjections ||
                    GetModel(request.Type) is not { } input ||
                    (!readOnlyProjections && !request.IsRequired && request.Type is InputNullableType) ||
                    (!request.Flatten && !isSafeFlattenEnabled(input)) ||
                    wrapper.Modifiers != MethodSignatureModifiers.Public ||
                    (readOnlyProjections && model.CustomCodeView?.Properties.FirstOrDefault(p =>
                        p.Name == wrapper.Name || p.OriginalName == wrapper.Name ||
                        p.OriginalName == request.Name || p.OriginalName == request.Name.ToIdentifierName()) is { } customWrapper &&
                        !(customWrapper.Name == wrapper.Name && HasPublicAutoSetter(customWrapper) && customWrapper.Modifiers == MethodSignatureModifiers.Public)) ||
                    request.Flatten && !HasFiniteExplicitPaths(input, [model.InputModel]) ||
                    !IsSupportedGraph(input, [model.InputModel], isSafeFlattenEnabled, hasPublishedProperties, request.Flatten, readOnlyProjections))
                {
                    continue;
                }

                var inner = CodeModelGenerator.Instance.TypeFactory.CreateModel(input);
                var cycleBoundary = input.Properties is [var boundary] && !boundary.Flatten &&
                    GetModel(boundary.Type) == model.InputModel;
                // Keep the model-valued wire leaf at a recursive boundary. Its owner
                // can still project this leaf after the child finishes; recursing into
                // the ancestor's canonical properties would flatten forever.
                if (inner is null || (inner.IsBuildingProperties || inner.IsBuildingFlattenedProperties) && !cycleBoundary ||
                    (!readOnlyProjections && inner.LastContractView != null) ||
                    !readOnlyProjections && request.Flatten && inner.CustomCodeView is { } customInner && !HasOnlyObsoleteProperties(customInner) &&
                        !HasOnlyMappedAutoProperties(inner, customInner))
                {
                    continue;
                }
                // A single-property wrapper returning to this owner is the historical
                // cycle boundary, regardless of which model's properties were built first.
                // Project the original wire leaf, not the recursively transformed owner.
                var innerProperties = cycleBoundary
                    ? new[] { CodeModelGenerator.Instance.TypeFactory.CreateProperty(input.Properties[0], inner)! }
                    : request.Flatten || readOnlyProjections ? GetExplicitProperties(inner) : inner.CanonicalView.Properties;
                // Canonical properties include customized replacements and independent custom
                // members, including internal/private members without wire information. Count
                // those too; visibility is an eligibility check, not a counting filter.
                // Retained wire wrappers are represented by their successful projections.
                var flattenedWrappers = innerProperties.OfType<FlattenedPropertyProvider>()
                    .Select(p => p.Path[0]).ToHashSet();
                var leaves = innerProperties.Where(p => !flattenedWrappers.Contains(p) && IsEffectiveProperty(p) &&
                    !(readOnlyProjections && request.Flatten && p.IsDiscriminator) &&
                    !(readOnlyProjections && request.Flatten && p is not FlattenedPropertyProvider && p.WireInfo == null)).ToArray();
                var getterOnlyProjection = readOnlyProjections && leaves.Length == 1 && !leaves[0].Body.HasSetter;
                if (!customOwnerSupported && !(constructorOnlyOwner && (getterOnlyProjection || request.Flatten)))
                {
                    continue;
                }
                // Unlike the downstream visitor, this bounded constructor reconstruction must
                // not discard required wire state hidden by an obsolete/infrastructure member.
                if (innerProperties.Any(p => !flattenedWrappers.Contains(p) && !IsEffectiveProperty(p) && p.WireInfo != null &&
                    !IsObsolete(p) && !CanRetainStaticWireStorage(p) && !p.IsRetainedFlatteningStorage))
                {
                    continue;
                }
                if (leaves.Length == 0 || (!request.Flatten && leaves.Length != 1) ||
                    !readOnlyProjections && leaves.Length == 1 && leaves[0].WireInfo?.IsReadOnly == true ||
                    leaves.Any(p => (readOnlyProjections
                        ? !MethodSignatureHelper.IsPublicApi(p.Modifiers, p.Attributes) || p.Modifiers.HasFlag(MethodSignatureModifiers.Static)
                        : p.Modifiers != MethodSignatureModifiers.Public) ||
                    p.OriginalName != null && !HasPublicAutoSetter(p) ||
                    (!p.Body.HasSetter && !IsMutableCollection(p) && !getterOnlyProjection && !readOnlyProjections && !(request.Flatten && p.WireInfo?.IsReadOnly == true)) || p.Type.IsLiteral ||
                    p is not FlattenedPropertyProvider && p.WireInfo == null ||
                    p is not FlattenedPropertyProvider && p.InputProperty is { } source && GetModel(source.Type) is not null &&
                        !request.Flatten && !readOnlyProjections) ||
                    leaves.Select(p => p.Name).Distinct().Count() != leaves.Length)
                {
                    continue;
                }

                // Collection access cannot reconstruct an absent optional wrapper without
                // changing its wire presence. Only wholly required wrapper paths are supported.
                // Required getter-only storage is initialized for public construction, never
                // resurrected by a getter after a wire constructor explicitly supplied null.
                var collections = leaves.Any(p => p.Type.IsCollection);
                var inputOnly = model.InputModel.Usage.HasFlag(InputModelTypeUsage.Input) && !model.InputModel.Usage.HasFlag(InputModelTypeUsage.Output);
                var outputOnly = !model.InputModel.Usage.HasFlag(InputModelTypeUsage.Input) && model.InputModel.Usage.HasFlag(InputModelTypeUsage.Output);
                // Undefined collections do not imply that a dynamic wrapper has no patch
                // edits. JsonPatch offers no general mutation-state probe, so retain these
                // wire wrappers instead of suppressing their independently edited state.
                if (collections && !readOnlyProjections && inputOnly && wrapper.Type.IsNullable &&
                    (HasDynamicPatch(request.Type) || leaves.OfType<FlattenedPropertyProvider>().Any(projection =>
                        projection.Path.Take(projection.Path.Count - 1).Any(part => HasDynamicPatch(part.InputProperty?.Type)))))
                {
                    continue;
                }
                if ((!wrapper.Body.HasSetter && !collections && !getterOnlyProjection && !readOnlyProjections) || collections && !readOnlyProjections &&
                    (leaves.Any(p => !IsMutableCollection(p)) ||
                    !hasPublishedProperties && !inputOnly && !outputOnly && leaves.Any(p => p.Type.IsNullable) ||
                    (!inputOnly && !outputOnly && !hasPublishedProperties &&
                        leaves.Any(p => (p is FlattenedPropertyProvider projection ? projection.Path[^1] : p).WireInfo?.IsRequired != true) &&
                        (wrapper.Type.IsNullable || !request.IsRequired || leaves.Any(p => p.Type.IsNullable) ||
                        leaves.OfType<FlattenedPropertyProvider>().Any(p => p.Path.Take(p.Path.Count - 1).Any(w => w.Type.IsNullable || w.WireInfo?.IsRequired != true))))))
                {
                    continue;
                }

                // Null can clear a single-leaf wrapper without silently erasing sibling values.
                // Multi-leaf nullable paths need an explicit presence/clear API, not defaulting.
                if (!readOnlyProjections && !hasPublishedProperties && leaves.Length > 1 &&
                    leaves.All(p => (p is FlattenedPropertyProvider projection ? projection.Path[^1] : p).WireInfo is { IsRequired: true, IsReadOnly: false }) &&
                    leaves.Any(p => !(p is FlattenedPropertyProvider projection ? projection.Path[^1] : p).Type.IsNullable) &&
                    (wrapper.Type.IsNullable || leaves.OfType<FlattenedPropertyProvider>().Any(p => p.Path.Take(p.Path.Count - 1).Any(w => w.Type.IsNullable))))
                {
                    continue;
                }

                var projectedNames = leaves.Select(p => request.Flatten ? p.Name : GetSafeFlattenedName(wrapper, p)).ToArray();
                var historical = new PropertyProvider?[leaves.Length];
                if (model.LastContractView is { } contract && (hasPublishedProperties || collections))
                {
                    // A shipped wrapper is an API in its own right. Never internalize it
                    // merely because the current graph could be flattened.
                    if (!hasPublishedProperties || contract.Properties.Any(p => MethodSignatureHelper.IsPublicApi(p.Modifiers, p.Attributes) && p.Name == wrapper.Name))
                    {
                        continue;
                    }
                    for (int index = 0; index < leaves.Length; index++)
                    {
                        historical[index] = FindHistoricalLeaf(contract, wrapper, leaves[index], projectedNames[index], readOnlyProjections ? customNames : null);
                        if (historical[index] is { } previous)
                        {
                            projectedNames[index] = previous.Name;
                        }
                    }
                    // All projected leaves need an unambiguous shipped public contract.
                    // Missing/incompatible mappings leave the whole wrapper unchanged,
                    // except read-only projection consumers (management) which allow
                    // newly added leaves on already-flattened historical models.
                    if (historical.Where(p => p != null).Distinct().Count() != historical.Count(p => p != null) ||
                        (!readOnlyProjections && historical.Select((p, index) => p == null && (!wrapper.Type.IsNullable ||
                            !HasUnambiguousCurrentLeaf(contract, wrapper, leaves[index], projectedNames[index]))).Any(p => p)))
                    {
                        continue;
                    }
                    // When a custom alias on the owner already owns a historical name (e.g.
                    // deprecated backward-compat alias forwarding to the generated leaf),
                    // do not let historical matching rename the generated leaf into that collision.
                    if (readOnlyProjections && customNames is { Count: > 0 })
                    {
                        for (int index = 0; index < leaves.Length; index++)
                        {
                            if (historical[index] != null && customNames.Contains(projectedNames[index]))
                            {
                                historical[index] = null;
                                projectedNames[index] = request.Flatten ? leaves[index].Name : GetSafeFlattenedName(wrapper, leaves[index]);
                            }
                        }
                    }
                }
                if (projectedNames.Any(name => (customNames == null || !customNames.Contains(name)) && names.Contains(name) ||
                    descendantNames.Contains(name.ToVariableName())) || projectedNames.Distinct().Count() != projectedNames.Length)
                {
                    continue;
                }
                var retained = innerProperties.Where(CanRetainStaticWireStorage).ToArray();
                var retainedParameters = retained.Select(p => p.AsParameter).Concat(
                    leaves.OfType<FlattenedPropertyProvider>().SelectMany(p => GetRetainedStorageParameters(p.Path[0]))).ToArray();
                if (model.CustomCodeView is NamedTypeSymbolProvider { HasOnlyStorageFreeDelegatingConstructor: true } delegatingOwner &&
                    (leaves.Length != 1 || !IsRequiredInProjectedConstructor(wrapper, leaves[0]) ||
                    retainedParameters.Any(parameter => parameter.Property?.WireInfo?.IsRequiredInConstructor == true) ||
                    !delegatingOwner.CanDelegateToFlattenedParameter(
                        leaves[0].Type.WithNullable(historical[0]?.Type.IsNullable ?? (wrapper.Type.IsNullable || leaves[0].Type.IsNullable)))))
                {
                    continue;
                }
                if (retainedParameters.Any(p => !p.Type.IsPublic) ||
                    retainedParameters.Select(p => p.Name).Concat(projectedNames.Select(n => n.ToVariableName())).Distinct().Count() !=
                        retainedParameters.Length + projectedNames.Length)
                {
                    continue;
                }
                foreach (var storage in retained)
                {
                    storage.IsRetainedFlatteningStorage = true;
                    storage.Update(modifiers: MethodSignatureModifiers.Internal);
                }
                if (readOnlyProjections)
                {
                    // The legacy management projection initialized the child collection
                    // itself, not its containing wrapper. Preserve undefined tracking
                    // storage even for output-only models and shared child instances.
                    foreach (var leaf in leaves.Where(p => p is not FlattenedPropertyProvider && p.Type.IsCollection))
                    {
                        leaf.Update(body: new AutoPropertyBody(false, InitializationExpression: New.Instance(leaf.Type.PropertyInitializationType)));
                    }
                }
                if (collections && !readOnlyProjections && inputOnly && wrapper.Type.IsNullable)
                {
                    // A dynamic derived serializer writes its non-dynamic base's wire
                    // properties directly, including their lazy-presence guards.
                    var modifiers = model.InputModel.DerivedModels.Count > 0
                        ? FieldModifiers.Private | FieldModifiers.Protected : FieldModifiers.Private;
                    if (lazyFieldNames == null)
                    {
                        lazyFieldNames = new HashSet<string>(names, StringComparer.Ordinal);
                        lazyFieldNames.UnionWith(properties.Where(p => p.BackingField != null).Select(p => p.BackingField!.Name));
                        lazyFieldNames.UnionWith(model.CustomCodeView?.Fields.Select(f => f.Name) ?? []);
                        lazyFieldNames.UnionWith(model.CustomCodeView?.Properties.Select(p => p.Name) ?? []);
                        lazyFieldNames.UnionWith(descendantMemberNames);
                        for (var ancestor = model.BaseModelProvider; ancestor != null; ancestor = ancestor.BaseModelProvider)
                        {
                            lazyFieldNames.UnionWith(ancestor.CanonicalView.Fields.Select(f => f.Name));
                        }
                    }
                    string GetFieldName(string preferredName)
                    {
                        var fieldName = preferredName;
                        for (var suffix = 1; !lazyFieldNames.Add(fieldName); suffix++)
                        {
                            fieldName = $"{preferredName}{suffix}";
                        }
                        return fieldName;
                    }
                    wrapper.FlattenedCollectionIsLazy = new FieldProvider(modifiers, typeof(bool),
                        GetFieldName($"_{wrapper.Name.ToVariableName()}IsLazy"), model);
                    wrapper.FlattenedCollectionLazyInstance = new FieldProvider(modifiers, wrapper.Type.WithNullable(true),
                        GetFieldName($"_{wrapper.Name.ToVariableName()}LazyInstance"), model);
                }
                var flattened = leaves.Select((p, index) => new FlattenedPropertyProvider(wrapper, p, model, projectedNames[index], historical[index], !request.Flatten,
                    request.Flatten && leaves.Length > 1,
                    preserveReferenceNullAssignments: readOnlyProjections)).ToArray();
                wrapper.FlattenedProperties = flattened;
                if (readOnlyProjections)
                {
                    LegacyFactoryWrappers.GetValue(wrapper, _ => new object());
                }
                wrapper.Modifiers = MethodSignatureModifiers.Internal;
                if ((flattened.Any(p => p.Body.HasSetter) || wrapper.FlattenedCollectionIsLazy != null ||
                    readOnlyProjections && collections && !request.Flatten && request.IsReadOnly &&
                    inner.InputModel.Usage.HasFlag(InputModelTypeUsage.Input) &&
                    model.InputModel.Usage.HasFlag(InputModelTypeUsage.Input)) &&
                    wrapper.Body is AutoPropertyBody { HasSetter: false } readOnlyBody)
                {
                    // Mutable aliases and lazy collection getters may rebuild a missing wrapper.
                    // Keep this setter internal; it is storage, not a new public API.
                    wrapper.Update(body: new AutoPropertyBody(true, InitializationExpression: readOnlyBody.InitializationExpression));
                }
                if (collections && request.IsRequired && !wrapper.Type.IsNullable && wrapper.Body is AutoPropertyBody body &&
                    (!readOnlyProjections || !body.HasSetter && inputOnly))
                {
                    var initializedByOwnerConstructor = readOnlyProjections && model.CustomCodeView?.Constructors.Count is not > 0 &&
                        flattened.Any(property => property.IsRequiredInConstructor && property.Path[^1].WireInfo?.IsReadOnly != true);
                    if (!initializedByOwnerConstructor)
                    {
                        var parameterless = inner.Constructors.FirstOrDefault(constructor =>
                            constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && constructor.Signature.Parameters.Count == 0);
                        wrapper.Update(body: new AutoPropertyBody(body.HasSetter, body.SetterModifiers,
                            parameterless is null ? BuildValue(wrapper, flattened, [], constructMissing: true) : New.Instance(inner.Type)));
                    }
                }
                var emittedFlattened = customNames is { Count: > 0 }
                    ? flattened.Where(p => !customNames.Contains(p.Name)).ToArray()
                    : flattened;
                result.AddRange(emittedFlattened);
                names.UnionWith(emittedFlattened.Select(p => p.Name));
            }
            return [.. result];
        }

        private static bool HasDynamicPatch(InputType? type) =>
            type is not null && GetModel(type) is { } model && model.GetSelfAndBaseModels().Any(current => current.IsDynamicModel);

        private static IEnumerable<string> GetCustomMethodNames(TypeProvider? custom) =>
            custom?.Methods.Where(method => method.Signature.ExplicitInterface is null &&
                !method.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Operator)).Select(method => method.Signature.Name) ?? [];

        private static (HashSet<string> ProjectionNames, HashSet<string> MemberNames) GetDescendantNames(InputModelType model)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var memberNames = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<InputModelType> { model };
            var pending = new Stack<InputModelType>(model.DerivedModels);
            while (pending.TryPop(out var descendant))
            {
                if (!visited.Add(descendant))
                {
                    continue;
                }
                foreach (var child in descendant.DerivedModels)
                {
                    pending.Push(child);
                }
                // Use the same metadata-only model probe as TypeFactory's name collection.
                // CreateModel runs downstream pre-visitors, which may eagerly build/reset
                // descendant properties and re-enter this base's unfinished projection.
                var provider = new ModelProvider(descendant);
                foreach (var property in descendant.Properties)
                {
                    var identifier = property.IsExactName ? property.Name : property.Name.ToIdentifierName();
                    Reserve(identifier);
                    if (!property.IsExactName)
                    {
                        Reserve(identifier.NormalizeCSharpAcronyms(property.Type.IsDateTimeInputType()));
                    }
                }
                if (provider.CustomCodeView is { } custom)
                {
                    memberNames.UnionWith(GetCustomMethodNames(custom));
                    foreach (var name in custom.Properties.Where(p => p.EnclosingType == custom).Select(p => p.Name).Concat(custom.Fields.Select(f => f.Name)))
                    {
                        Reserve(name);
                    }
                }
                if (provider.LastContractView is { } contract)
                {
                    // Inherited aliases are the base contract being preserved, not
                    // declarations on the descendant that could shadow a new alias.
                    foreach (var property in contract.Properties.Where(p => p.EnclosingType == contract))
                    {
                        Reserve(property.Name);
                    }
                }
                void Reserve(string name)
                {
                    var memberName = name == provider.Name ? name + "Property" : name;
                    names.Add(memberName.ToVariableName());
                    memberNames.Add(memberName);
                }
            }
            return (names, memberNames);
        }

        private static IReadOnlyList<PropertyProvider> GetExplicitProperties(ModelProvider model, bool inheritedFirst = true)
        {
            var hierarchy = new Stack<PropertyProvider[]>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<ModelProvider>();
            for (var current = model; current != null && visited.Add(current); current = current.BaseModelProvider)
            {
                var declared = current.CanonicalView.Properties.Where(p => !names.Contains(p.Name)).ToArray();
                hierarchy.Push(declared);
                names.UnionWith(declared.Select(p => p.Name));
            }
            // Derived declarations win shadowing, but their parameters follow the
            // inherited wire leaves, as in the original model factory contract.
            return (inheritedFirst ? hierarchy : hierarchy.Reverse()).SelectMany(properties => properties).ToArray();
        }

        private static bool IsRequiredInProjectedConstructor(PropertyProvider wrapper, PropertyProvider leaf)
            => wrapper.WireInfo?.IsRequiredInConstructor == true &&
                (leaf is FlattenedPropertyProvider flattened
                    ? flattened.Path.All(property => property.WireInfo?.IsRequiredInConstructor == true)
                    : leaf.WireInfo?.IsRequiredInConstructor == true);

        internal static IEnumerable<FlattenedPropertyProvider> GetInitializationLeaves(PropertyProvider wrapper,
            IReadOnlyList<FlattenedPropertyProvider> leaves)
        {
            if (wrapper.InputProperty is not InputModelProperty { Flatten: true } request ||
                GetModel(request.Type) is not { } input ||
                CodeModelGenerator.Instance.TypeFactory.CreateModel(input) is not { BaseModelProvider: not null } model)
            {
                return leaves;
            }
            // Explicit multilevel flattening follows the legacy visitor's
            // GetAllProperties traversal: base-most, intermediate, then own.
            // The projections already carry that order. Reversing the hierarchy
            // here changes both argument positions and CLR constructor types.
            if (model.BaseModelProvider!.BaseModelProvider != null)
            {
                return leaves;
            }
            // Public initialization historically expands the wrapper's own declarations
            // before inherited leaves for simple inheritance. Preserve that existing
            // constructor contract; factory order is independently base-first.
            var declarations = GetExplicitProperties(model, inheritedFirst: false).ToArray();
            return leaves.OrderBy(leaf => Array.IndexOf(declarations, leaf.Path[1]));
        }

        private static PropertyProvider? FindHistoricalLeaf(TypeProvider contract, PropertyProvider wrapper, PropertyProvider leaf, string currentName,
            HashSet<string>? customNames = null)
        {
            var pathProperties = leaf is FlattenedPropertyProvider flattened
                ? new[] { wrapper }.Concat(flattened.Path).ToArray()
                : [wrapper, leaf];
            var path = string.Join('.', pathProperties.Select(p => p.WireInfo?.SerializedName));
            var candidates = contract.Properties.Where(p => MethodSignatureHelper.IsPublicApi(p.Modifiers, p.Attributes) &&
                !p.Modifiers.HasFlag(MethodSignatureModifiers.Static) && (p.Body.HasSetter || !leaf.Body.HasSetter) &&
                HasSameHistoricalLeafType(p.Type, leaf.Type) &&
                (customNames == null || !customNames.Contains(p.Name))).ToArray();
            var mapped = candidates.Where(p => GetHistoricalWirePath(p) == path).ToArray();
            if (mapped.Length != 0)
            {
                return mapped.Length == 1 ? mapped[0] : null;
            }
            // MPG recorded a flattened path as the outer wrapper plus the terminal
            // wire leaf, omitting any intermediate wrappers marked for flattening.
            if (pathProperties.Length > 2)
            {
                var legacyPath = string.Join('.', new[] { pathProperties[0], pathProperties[^1] }
                    .Select(p => p.WireInfo?.SerializedName));
                var legacyMapped = candidates.Where(p => GetHistoricalWirePath(p) == legacyPath).ToArray();
                if (legacyMapped.Length != 0)
                {
                    return legacyMapped.Length == 1 ? legacyMapped[0] : null;
                }
            }
            // Metadata, when present, is authoritative. Only metadata-free contracts
            // may fall back to the exact explicit/safe projected name.
            var named = candidates.Where(p => p.Name == currentName && GetHistoricalWirePath(p) == null).ToArray();
            // Reuse the ordinary property's bounded datetime naming convention. Only a
            // unique metadata-free <stem>On contract is eligible; wire metadata remains
            // authoritative and unrelated removed Date/Time members cannot match.
            var source = (leaf is FlattenedPropertyProvider projection ? projection.Path[^1] : leaf).InputProperty;
            if (source is { IsExactName: false } && source.Type.IsDateTimeInputType())
            {
                var identifier = source.Name.ToIdentifierName();
                var stem = identifier.NormalizeCSharpAcronyms().GetDateTimeStem()
                    ?? leaf.Name.GetDateTimeStem();
                if (stem != null)
                {
                    var dates = candidates.Where(p => GetHistoricalWirePath(p) == null &&
                        PropertyProvider.HasDateTimeStem(p.Name, stem, contract.Name)).ToArray();
                    if (dates.Length == 0 && leaf.Name.GetDateTimeStem() is { } leafStem && leafStem != stem)
                    {
                        dates = candidates.Where(p => GetHistoricalWirePath(p) == null &&
                            PropertyProvider.HasDateTimeStem(p.Name, leafStem, contract.Name)).ToArray();
                    }
                    if (dates.Length != 0)
                    {
                        return dates.Length == 1 ? dates[0] : null;
                    }
                }
            }
            return named.Length == 1 ? named[0] : null;
        }

        private static bool HasSameHistoricalLeafType(CSharpType previous, CSharpType current) =>
            previous.Equals(current, ignoreNullable: true) ||
            // Roslyn's shipped struct view has no generated extensible-enum metadata.
            // Preserve the generated type for conversions, while retaining its public
            // nullability. A fixed enum-to-struct change is not the same contract.
            current.IsEnum && current.IsStruct && previous.IsStruct &&
            current.FullyQualifiedName == previous.FullyQualifiedName &&
            current.Arguments.Count == 0 && previous.Arguments.Count == 0;

        // Optional current leaves remain generatable after an incompatible published type
        // change. This identifies the current API only; it does not authorize a conversion
        // or restoring an incompatible constructor. Metadata and ambiguity still veto it.
        private static bool HasUnambiguousCurrentLeaf(TypeProvider contract, PropertyProvider wrapper, PropertyProvider leaf, string name)
        {
            // Same-type ambiguity is not permission to invent a new current API.
            if (contract.Properties.Any(p => MethodSignatureHelper.IsPublicApi(p.Modifiers, p.Attributes) &&
                HasSameHistoricalLeafType(p.Type, leaf.Type)))
            {
                return false;
            }
            var path = string.Join('.', (leaf is FlattenedPropertyProvider flattened ? new[] { wrapper }.Concat(flattened.Path) : [wrapper, leaf])
                .Select(p => p.WireInfo?.SerializedName));
            var candidates = contract.Properties.Where(p => MethodSignatureHelper.IsPublicApi(p.Modifiers, p.Attributes) &&
                !p.Modifiers.HasFlag(MethodSignatureModifiers.Static) && p.Body.HasSetter &&
                (GetHistoricalWirePath(p) == path || p.Name == name && GetHistoricalWirePath(p) == null)).ToArray();
            return candidates.Length == 1;
        }

        private static bool IsObsolete(PropertyProvider property) => property.Attributes.Any(a => a.Type.Equals(typeof(ObsoleteAttribute)));

        private static bool HasOnlyObsoleteProperties(TypeProvider view) => view.Properties.Count > 0 &&
            view.Properties.All(IsObsolete) && view.Fields.Count == 0 && view.Constructors.Count == 0 && view.Methods.Count == 0;

        // A CodeGenMember auto-property changes the canonical storage slot, not its
        // construction semantics. Bind through that slot; never permit arbitrary custom
        // accessors, independent state, or user constructors through this exception.
        private static bool HasOnlyMappedAutoProperties(ModelProvider model, TypeProvider view) =>
            view.Properties.Count > 0 && view.Fields.Count == 0 && view.Constructors.Count == 0 && view.Methods.Count == 0 &&
            view.Properties.All(p => p.OriginalName != null && HasPublicAutoSetter(p) &&
                p.Modifiers == MethodSignatureModifiers.Public && model.InputModel.Properties.Count(input =>
                    input.Name == p.OriginalName || input.Name.ToIdentifierName() == p.OriginalName) == 1);

        private static bool HasPublicAutoSetter(PropertyProvider property) =>
            !property.IsInitOnly && !property.HasUnsupportedBaseContract &&
            property.Body is AutoPropertyBody { HasSetter: true, SetterModifiers: MethodSignatureModifiers.None or MethodSignatureModifiers.Public };

        private static string? GetHistoricalWirePath(PropertyProvider property)
        {
            var attributes = property.Attributes.Where(a => a.Type.Name is "WirePathAttribute" or "WirePath").ToArray();
            if (attributes.Length == 0)
            {
                return null;
            }
            // Invalid or duplicate metadata is not permission to guess a name mapping.
            if (attributes.Length != 1 || attributes[0].Arguments is not [var argument])
            {
                return string.Empty;
            }
            while (argument is ScopedApi scoped)
            {
                argument = scoped.Original;
            }
            return argument is LiteralExpression { Literal: string path } ? path : string.Empty;
        }

        // An unrelated static helper does not customize instance storage or construction.
        // Permit this narrow owner shape so its generated wrapper can participate in a
        // safe chain; arbitrary custom owners and historical contracts remain excluded.
        private static bool HasOnlyStaticPropertyHelpers(TypeProvider customOwner) =>
            customOwner.Properties.Count > 0 &&
            customOwner.Properties.All(p => p.Modifiers.HasFlag(MethodSignatureModifiers.Static) && p.WireInfo == null || IsPatchInfrastructure(p)) &&
            customOwner.Fields.All(f => f.Name == "_patch" && IsPatchType(f.Type)) &&
            customOwner.Constructors.Count == 0 && customOwner.Methods.Count == 0;

        // Recognize only the non-wire patch marker helper, never a modeled JsonPatch leaf.
        // Keep the generic provider layer independent of System.ClientModel assemblies.
        private static bool IsPatchType(CSharpType type) =>
            type is { Namespace: "System.ClientModel.Primitives", Name: "JsonPatch" };

        private static bool IsPatchInfrastructure(PropertyProvider property) =>
            property.InputProperty == null && property.WireInfo == null && IsPatchType(property.Type);

        private static bool IsEffectiveProperty(PropertyProvider property) =>
            !property.IsRetainedFlatteningStorage &&
            !property.Modifiers.HasFlag(MethodSignatureModifiers.Static) &&
            !property.Attributes.Any(attribute => attribute.Type.Equals(typeof(ObsoleteAttribute))) &&
            !IsPatchInfrastructure(property);

        private static bool CanRetainStaticWireStorage(PropertyProvider property) =>
            property.Modifiers.HasFlag(MethodSignatureModifiers.Static) && property.InputProperty != null && property.WireInfo != null &&
            property.Body is AutoPropertyBody && property.EnclosingType.CustomCodeView?.Properties.Any(p =>
                p.Name == property.Name || p.OriginalName == property.InputProperty.Name) != true;

        internal static IReadOnlyList<ParameterProvider> GetRetainedStorageParameters(PropertyProvider wrapper)
        {
            var inner = CodeModelGenerator.Instance.TypeFactory.CreateModel(GetModel(wrapper.InputProperty!.Type)!)!;
            return [.. inner.CanonicalView.Properties.Where(p => p.IsRetainedFlatteningStorage).Select(p => p.AsParameter),
                .. inner.Properties.Where(p => p.FlattenedProperties.Count > 0).SelectMany(GetRetainedStorageParameters)];
        }

        private static bool IsMutableCollection(PropertyProvider property) =>
            (property.Type.IsList || property.Type.IsDictionary) &&
            property.WireInfo?.IsReadOnly != true;

        private static bool IsPlainShape(InputModelType model) =>
            model.DiscriminatorProperty == null && !model.ModelAsStruct && model.External == null &&
            model.AdditionalProperties == null;

        private static bool IsPlainModel(InputModelType model) =>
            model.BaseModel == null && model.DerivedModels.Count == 0 && IsPlainShape(model);

        // Inheritance of the projection owner is distinct from inheritance inside the
        // wire wrapper. Existing constructor plumbing forwards projected base parameters;
        // only plain, uncustomized, non-historical owner hierarchies may use that path.
        private static bool IsSupportedOwner(ModelProvider model, bool readOnlyProjections)
        {
            var visiting = new HashSet<ModelProvider>();
            for (var owner = model; owner != null; owner = owner.BaseModelProvider)
            {
                var explicitOwner = model.InputModel.Properties.Any(p => p.Flatten);
                if (!visiting.Add(owner) || (!IsPlainShape(owner.InputModel) &&
                    !((explicitOwner || readOnlyProjections) && !owner.InputModel.ModelAsStruct && owner.InputModel.External == null && owner.InputModel.AdditionalProperties == null)) ||
                    owner != model && owner.InputModel.IsDynamicModel &&
                        !model.InputModel.Properties.Any(p => p.Flatten) ||
                    !readOnlyProjections && owner != model && owner is not SystemObjectModelProvider && (owner.CustomCodeView != null || owner.LastContractView != null))
                {
                    return false;
                }
            }
            return true;
        }

        internal static InputModelType? GetModel(InputType type) => type switch
        {
            InputModelType model => model,
            InputNullableType { Type: InputModelType model } => model,
            _ => null
        };

        private static bool HasFiniteExplicitPaths(InputModelType model, HashSet<InputModelType> visiting)
        {
            if (!visiting.Add(model))
            {
                return false;
            }
            // Only marked edges request further projection. An unmarked model-valued
            // leaf is a finite boundary, even when its wire graph is recursive.
            var finite = model.Properties.All(p => !p.Flatten || GetModel(p.Type) is not { } nested ||
                HasFiniteExplicitPaths(nested, visiting)) &&
                (model.BaseModel is not { } parent || HasFiniteExplicitPaths(parent, visiting));
            visiting.Remove(model);
            return finite;
        }

        private static bool IsSupportedGraph(InputModelType model, HashSet<InputModelType> visiting, Func<InputModelType, bool> isSafeFlattenEnabled,
            bool historical = false, bool explicitRoot = false, bool readOnlyProjections = false)
        {
            if (!(explicitRoot || readOnlyProjections ? IsPlainShape(model) : IsPlainModel(model)) &&
                !(readOnlyProjections && explicitRoot && !model.ModelAsStruct && model.External == null && model.AdditionalProperties == null) ||
                !model.Usage.HasFlag(InputModelTypeUsage.Json) ||
                model.Usage.HasFlag(InputModelTypeUsage.Xml) || model.Usage.HasFlag(InputModelTypeUsage.MultipartFormData) ||
                model.Properties.Count == 0 && !((explicitRoot || readOnlyProjections) && model.BaseModel != null))
            {
                return false;
            }
            if (!visiting.Add(model))
            {
                // Explicit flatten may forward a recursive model-valued leaf, but
                // automatic flatten without that contract remains conservative.
                return explicitRoot;
            }
            foreach (var property in model.Properties)
            {
                var nested = GetModel(property.Type);
                if (readOnlyProjections && explicitRoot && property.IsDiscriminator)
                {
                    continue;
                }
                if (!explicitRoot && property.IsReadOnly && !readOnlyProjections ||
                    (!(readOnlyProjections && explicitRoot) && property.IsDiscriminator) ||
                    (!(readOnlyProjections && explicitRoot) && property.IsHttpMetadata) ||
                    property.Access is not (null or "public") ||
                    property.DefaultValue != null ||
                    (nested is null && property.Type is not (InputArrayType or InputDictionaryType or InputNullableType { Type: InputArrayType or InputDictionaryType }) &&
                        property.Type is not (InputPrimitiveType or InputEnumType or InputDateTimeType or InputDurationType) &&
                        !(readOnlyProjections && property.Type is InputNullableType { Type: InputPrimitiveType or InputEnumType or InputDateTimeType or InputDurationType })) ||
                    (!readOnlyProjections && nested is not null && !property.IsRequired && property.Type is InputNullableType))
                {
                    return false;
                }
                // Read-only projection consumers also retain model-valued leaves. Only
                // the wrapper being removed needs a plain shape: unrelated recursive,
                // polymorphic or external child storage is forwarded, not flattened.
                if (nested is not null && !readOnlyProjections &&
                    ((!readOnlyProjections && !historical && !property.Flatten && !isSafeFlattenEnabled(nested)) ||
                        !IsSupportedGraph(nested, visiting, isSafeFlattenEnabled, historical, explicitRoot, readOnlyProjections)))
                {
                    return false;
                }
            }
            if ((explicitRoot || readOnlyProjections) && model.BaseModel is { } parent &&
                !IsSupportedGraph(parent, visiting, isSafeFlattenEnabled, historical, explicitRoot, readOnlyProjections))
            {
                return false;
            }
            visiting.Remove(model);
            return true;
        }

        internal static string GetSafeFlattenedName(PropertyProvider wrapper, PropertyProvider leaf)
        {
            var parent = wrapper.Name;
            if (parent == "Properties")
            {
                parent = wrapper.Type.Name;
                if (parent.EndsWith("Properties", StringComparison.Ordinal))
                {
                    parent = parent[..^"Properties".Length];
                }
            }
            var name = leaf.Name;
            if (leaf.Type.Equals(typeof(bool)) || leaf.Type.Equals(typeof(bool?)))
            {
                return name == "Enabled" ? parent + name : name;
            }
            if (name == "Id")
            {
                return parent + name;
            }
            if (parent.EndsWith(name, StringComparison.Ordinal))
            {
                return parent;
            }
            var parentWords = SplitWords(parent);
            var suffixStripped = false;
            if (parentWords.LastOrDefault() is "Profile" or "Policy" or "Configuration" or "Properties" or "Settings")
            {
                parentWords = parentWords[..^1];
                suffixStripped = true;
            }
            var nameWords = SplitWords(name);
            for (var index = 0; index < nameWords.Length; index++)
            {
                if (parentWords.Contains(nameWords[index]))
                {
                    if (index == nameWords.Length - 2 && parentWords.Length >= 2 && nameWords[index] == parentWords[^2])
                    {
                        parentWords = parentWords[..^2];
                        break;
                    }
                    return name;
                }
                if (index == nameWords.Length - 1 && (parentWords.Contains(PluralizeWord(nameWords[index])) ||
                    suffixStripped && parentWords.Any(word => PluralizeWord(word) == nameWords[index])))
                {
                    return name;
                }
            }
            return string.Concat(parentWords) + name;
        }

        // Keep this dependency-free and bounded to regular English identifier plurals.
        // Naming is not a wire-identity heuristic; unsupported/irregular words stay combined.
        private static string PluralizeWord(string word)
        {
            if (word.EndsWith("y", StringComparison.OrdinalIgnoreCase) && word.Length > 1 &&
                !"aeiou".Contains(char.ToLowerInvariant(word[^2])))
            {
                return word[..^1] + "ies";
            }
            return word + (word.EndsWith("s", StringComparison.OrdinalIgnoreCase) ||
                word.EndsWith("x", StringComparison.OrdinalIgnoreCase) || word.EndsWith("z", StringComparison.OrdinalIgnoreCase) ||
                word.EndsWith("ch", StringComparison.OrdinalIgnoreCase) || word.EndsWith("sh", StringComparison.OrdinalIgnoreCase) ? "es" : "s");
        }

        private static string[] SplitWords(string name)
        {
            var words = new List<string>();
            var start = 0;
            for (var index = 1; index < name.Length; index++)
            {
                if (char.IsUpper(name[index]) && (!char.IsUpper(name[index - 1]) ||
                    index + 1 < name.Length && char.IsLower(name[index + 1])))
                {
                    words.Add(name[start..index]);
                    start = index;
                }
            }
            words.Add(name[start..]);
            return [.. words];
        }

        internal static ValueExpression BuildValue(PropertyProvider wrapper, IReadOnlyList<FlattenedPropertyProvider> leaves,
            IReadOnlyList<ParameterProvider> parameters, int depth = 1, bool constructMissing = false, bool factory = false,
            bool publicInitialization = false)
        {
            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(GetModel(wrapper.InputProperty!.Type)!)!;
            // Derived generators finalize the wire signature (including dynamic patch
            // infrastructure) while building constructors. Bind reconstruction only after
            // that finalization, rather than caching the pre-finalization raw-data slot.
            _ = model.Constructors;
            var args = new List<ValueExpression>();
            var constructor = publicInitialization
                ? model.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                    ?? model.CustomCodeView?.Constructors.FirstOrDefault(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                    ?? model.FullConstructor
                : model.FullConstructor;
            foreach (var parameter in constructor.Signature.Parameters)
            {
                var matching = leaves.Where(p => p.Path.Count > depth &&
                    (p.Path[depth] == parameter.Property || publicInitialization && parameter.Property is FlattenedPropertyProvider projected &&
                        p.Path.Skip(depth).SequenceEqual(projected.Path) ||
                    publicInitialization && parameter.Property == null &&
                        string.Equals(p.AsParameter.Name, parameter.Name, StringComparison.OrdinalIgnoreCase))).ToArray();
                if (matching.Length == 0)
                {
                    var retainedValue = parameters.FirstOrDefault(p => parameter.Property?.IsRetainedFlatteningStorage == true &&
                        ReferenceEquals(p.Property, parameter.Property));
                    // Typed defaults select the wire constructor even when the flattened
                    // public constructor has the same arity.
                    args.Add(retainedValue != null ? retainedValue :
                        constructMissing && parameter.Type.IsCollection ? New.Instance(parameter.Type.PropertyInitializationType) :
                        constructMissing && parameter.Property is { FlattenedProperties.Count: > 0, InputProperty: { } nested } && GetModel(nested.Type) != null
                            ? BuildValue(parameter.Property, [], [], constructMissing: true)
                            // The non-wire patch marker has no competing source/contract
                            // constructor (those graphs are excluded). An inferred default
                            // avoids exposing an experimental type in ordinary parent code.
                            : parameter.DefaultValue ?? (parameter.Property is { } helper && IsPatchInfrastructure(helper)
                                ? Default : Default.CastTo(parameter.Type)));
                }
                else if (matching[0].Path.Count > depth + 1 && !(publicInitialization && (parameter.Property is FlattenedPropertyProvider || parameter.Property == null)))
                {
                    args.Add(BuildValue(parameter.Property!, matching, parameters, depth + 1, constructMissing, factory, publicInitialization));
                }
                else
                {
                    var value = parameters.FirstOrDefault(parameter => MatchesFlattenedParameter(parameter, matching[0]));
                    if (publicInitialization && value != null)
                    {
                        args.Add(value.Type.IsNullable && !parameter.Type.IsNullable && parameter.Type.IsValueType
                            ? value.Invoke("GetValueOrDefault") : value);
                        continue;
                    }
                    if (parameter.Type.IsCollection)
                    {
                        // Omitted collections must be undefined change-tracking collections,
                        // not concrete empty collections (which serialize as a present value).
                        ValueExpression collection = value is null ? New.Instance(parameter.Type.PropertyInitializationType) : value;
                        if (value is not null && CSharpType.RequiresToList(value.Type, parameter.Type))
                        {
                            collection = value.NullConditional().ToList().CastTo(parameter.Type);
                        }
                        args.Add(value is null ? collection : collection.NullCoalesce(New.Instance(parameter.Type.PropertyInitializationType)));
                        continue;
                    }
                    args.Add(value is null ? Default.CastTo(parameter.Type) :
                        value.Type.IsNullable && !parameter.Type.IsNullable && parameter.Type.IsValueType
                            ? matching[0].BaselineProperty != null || !matching[0].IsRequired
                                ? value.Invoke("GetValueOrDefault") : value.Property("Value")
                            : value);
                }
            }
            ValueExpression result = New.Instance(model.Type, args);
            // Shipped nullable safe projections can clear even a currently required wrapper.
            // Match their setter semantics rather than dereferencing a null constructor value.
            var historicalSafeClear = leaves.Count == 1 && leaves[0].BaselineProperty != null &&
                wrapper.InputProperty is InputModelProperty { Flatten: false } && leaves[0].Type.IsNullable && !leaves[0].Path[^1].Type.IsNullable;
            if ((wrapper.Type.IsNullable || historicalSafeClear) && !constructMissing)
            {
                var values = leaves.Select(leaf => parameters.FirstOrDefault(parameter => MatchesFlattenedParameter(parameter, leaf)))
                    .Concat(parameters.Where(p => GetRetainedStorageParameters(wrapper).Any(s => ReferenceEquals(s.Property, p.Property))))
                    .Where(p => p != null).Cast<ParameterProvider>().ToArray();
                if (values.Length == 0)
                {
                    result = Null;
                }
                else if (values.All(value => !value.Type.IsValueType || value.Type.IsNullable))
                {
                    // Optional scalar siblings can share storage: omit it only when all
                    // supplied leaves are absent. Setters clear just their own wire leaf.
                    var missing = values.Select(value => value.Is(Null)).Aggregate((left, right) => left.And(right));
                    result = new TernaryConditionalExpression(missing, factory ? Default : Null, result);
                }
            }
            return result;
        }

        internal static bool MatchesFlattenedParameter(ParameterProvider parameter, FlattenedPropertyProvider leaf)
        {
            if (ReferenceEquals(parameter.Property, leaf))
            {
                return true;
            }

            var matches = leaf.EnclosingType.Properties.OfType<FlattenedPropertyProvider>().Where(candidate =>
                parameter.Property is { } property
                    ? SameSourceProperty(candidate.BaselineProperty, property) ||
                        candidate.Path.Any(path => SameSourceProperty(path, property))
                    : parameter.Name == candidate.AsParameter.Name).Take(2).ToArray();
            return matches is [var match] && ReferenceEquals(match, leaf);

            static bool SameSourceProperty(PropertyProvider? candidate, PropertyProvider property) =>
                ReferenceEquals(candidate, property) || candidate?.InputProperty is not null &&
                    ReferenceEquals(candidate.InputProperty, property.InputProperty);
        }
    }
}
