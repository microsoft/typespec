// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Utilities;

namespace Microsoft.TypeSpec.Generator.Providers
{
    internal static partial class PropertyFlattening
    {
        private static Dictionary<string, int> GetReservedParameterNames(ModelProvider model, PropertyProvider[] properties)
        {
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            var customNames = new Dictionary<InputModelProperty, (string Name, bool IsField)>();
            if (model.CustomCodeView is { } custom && model.CanonicalView is CanonicalTypeProvider canonical)
            {
                // Resolve ownership from metadata without building the unfinished owner's
                // canonical properties or caching unresolved custom parameter types.
                canonical.RegisterGeneratedPropertyNames(properties);
                foreach (var property in custom.Properties)
                {
                    if (canonical.TryGetSpecProperty(property, out var input))
                    {
                        customNames[input] = (property.Name.ToVariableName(), false);
                    }
                }
                foreach (var field in custom.Fields)
                {
                    if (canonical.TryGetSpecProperty(field, out var input))
                    {
                        customNames.TryAdd(input, (field.Name.ToVariableName(), true));
                    }
                }
            }
            AddProperties(properties, mapCustomNames: true);
            for (var ancestor = model.BaseModelProvider; ancestor != null; ancestor = ancestor.BaseModelProvider)
            {
                AddProperties(ancestor.CanonicalView.Properties);
                foreach (var field in ancestor.CanonicalView.Fields.Where(field => field.WireInfo != null))
                {
                    Add(field.AsParameter.Name);
                }
            }
            return names;

            void AddProperties(IEnumerable<PropertyProvider> candidates, bool mapCustomNames = false)
            {
                foreach (var property in candidates)
                {
                    if (property.FlattenedProperties.Count > 0)
                    {
                        foreach (var leaf in property.FlattenedProperties)
                        {
                            Add(leaf.AsParameter.Name);
                        }
                        foreach (var retained in GetRetainedStorageParameters(property))
                        {
                            Add(retained.Name);
                        }
                        if (KeepsWrapperInitializationParameter(property))
                        {
                            Add(property.AsParameter.Name);
                        }
                    }
                    else if (property.WireInfo != null)
                    {
                        // Factories include optional wire slots too, not only the slots
                        // required by the public initialization constructor.
                        var mapped = mapCustomNames && property.InputProperty is InputModelProperty input && customNames.ContainsKey(input)
                            ? customNames[input] : (Name: property.Name.ToVariableName(), IsField: false);
                        var omittedLiteral = !mapped.IsField && property.InputProperty is
                            { IsRequired: true, Type: InputLiteralType or InputEnumTypeValue } &&
                            (property.WireInfo.IsReadOnly || property.Type.IsLiteral);
                        if (!omittedLiteral)
                        {
                            Add(mapped.Name);
                        }
                    }
                }
            }

            void Add(string name) => names[name] = names.GetValueOrDefault(name) + 1;
        }

        private static bool KeepsWrapperInitializationParameter(PropertyProvider wrapper) =>
            ModelProvider.HasCustomConstructorParameterForWrapper(wrapper) ||
            UsesLegacyFactory(wrapper) && wrapper.EnclosingType is ModelProvider owner &&
                !owner.InputModel.Usage.HasFlag(InputModelTypeUsage.Input);

        private static bool IsSupportedWrapper(ModelProvider model, PropertyProvider wrapper, InputModelProperty request, InputModelType input,
            Func<InputModelType, bool> isSafeFlattenEnabled, bool hasPublishedProperties, bool readOnlyProjections)
        {
            if (!readOnlyProjections && !request.IsRequired && request.Type is InputNullableType)
            {
                return false;
            }
            if (!request.Flatten && !isSafeFlattenEnabled(input))
            {
                return false;
            }
            if (wrapper.Modifiers != MethodSignatureModifiers.Public)
            {
                return false;
            }
            if (readOnlyProjections && model.CustomCodeView?.Properties.FirstOrDefault(property =>
                property.Name == wrapper.Name || property.OriginalName == wrapper.Name ||
                property.OriginalName == request.Name || property.OriginalName == request.Name.ToIdentifierName()) is { } customWrapper &&
                !(customWrapper.Name == wrapper.Name &&
                    (HasPublicAutoSetter(customWrapper) && customWrapper.Modifiers == MethodSignatureModifiers.Public ||
                        !customWrapper.IsInitOnly && !customWrapper.HasUnsupportedBaseContract &&
                        customWrapper.Body is AutoPropertyBody customWrapperBody &&
                        (customWrapper.Modifiers is MethodSignatureModifiers.Internal or MethodSignatureModifiers.Private ||
                            request.Flatten && customWrapper.Modifiers == MethodSignatureModifiers.Public && !customWrapperBody.HasSetter))))
            {
                return false;
            }
            return (!request.Flatten || HasFiniteExplicitPaths(input, [model.InputModel])) &&
                IsSupportedGraph(input, [model.InputModel], isSafeFlattenEnabled, hasPublishedProperties, request.Flatten, readOnlyProjections);
        }

        private static bool IsSupportedLeaf(PropertyProvider leaf, bool explicitFlatten, bool getterOnlyProjection, bool readOnlyProjections)
        {
            if (readOnlyProjections
                ? !MethodSignatureHelper.IsPublicApi(leaf.Modifiers, leaf.Attributes) || leaf.Modifiers.HasFlag(MethodSignatureModifiers.Static)
                : leaf.Modifiers != MethodSignatureModifiers.Public)
            {
                return false;
            }
            if (leaf.OriginalName != null && !HasPublicAutoSetter(leaf) &&
                !(readOnlyProjections && !leaf.IsInitOnly && !leaf.HasUnsupportedBaseContract &&
                    leaf.Body is AutoPropertyBody { HasSetter: false }))
            {
                return false;
            }
            if ((!leaf.Body.HasSetter && !IsMutableCollection(leaf) && !getterOnlyProjection && !readOnlyProjections &&
                !(explicitFlatten && leaf.WireInfo?.IsReadOnly == true)) ||
                leaf.Type.IsLiteral && !(readOnlyProjections && !explicitFlatten))
            {
                return false;
            }
            if (leaf is not FlattenedPropertyProvider && leaf.WireInfo == null)
            {
                return false;
            }
            return !(leaf is not FlattenedPropertyProvider && leaf.InputProperty is { } source && GetModel(source.Type) is not null &&
                !explicitFlatten && !readOnlyProjections);
        }

        private static bool WouldSuppressIndependentWireState(InputModelProperty request, IReadOnlyList<PropertyProvider> innerProperties,
            IReadOnlyList<PropertyProvider> leaves) =>
            // Undefined collections do not prove that the wrapper has no independent
            // patch edits or retained values. Such wrappers cannot use lazy suppression.
            HasDynamicPatch(request.Type) || HasUnprojectedWireState(innerProperties) ||
            leaves.OfType<FlattenedPropertyProvider>().Any(projection =>
                projection.Path.Take(projection.Path.Count - 1).Any(part =>
                    HasDynamicPatch(part.InputProperty?.Type) || HasUnprojectedWireState(part)));

        private static bool CanReconstructCollectionPath(PropertyProvider wrapper, InputModelProperty request, IReadOnlyList<PropertyProvider> leaves,
            bool hasPublishedProperties, bool inputOnly, bool outputOnly)
        {
            if (leaves.Any(property => !IsMutableCollection(property)))
            {
                return false;
            }
            if (!hasPublishedProperties && !inputOnly && !outputOnly && leaves.Any(property => property.Type.IsNullable))
            {
                return false;
            }
            return !(!inputOnly && !outputOnly && !hasPublishedProperties &&
                leaves.Any(property => (property is FlattenedPropertyProvider projection ? projection.Path[^1] : property).WireInfo?.IsRequired != true) &&
                (wrapper.Type.IsNullable || !request.IsRequired || leaves.Any(property => property.Type.IsNullable) ||
                leaves.OfType<FlattenedPropertyProvider>().Any(projection => projection.Path.Take(projection.Path.Count - 1)
                    .Any(part => part.Type.IsNullable || part.WireInfo?.IsRequired != true))));
        }

        private static bool WouldClearSiblingValues(PropertyProvider wrapper, IReadOnlyList<PropertyProvider> leaves) =>
            // Clearing a nullable multi-leaf path cannot silently erase required
            // siblings. That shape needs a separate presence/clear API.
            leaves.Count > 1 &&
            leaves.All(property => (property is FlattenedPropertyProvider projection ? projection.Path[^1] : property).WireInfo is { IsRequired: true, IsReadOnly: false }) &&
            leaves.Any(property => !(property is FlattenedPropertyProvider projection ? projection.Path[^1] : property).Type.IsNullable) &&
            (wrapper.Type.IsNullable || leaves.OfType<FlattenedPropertyProvider>()
                .Any(projection => projection.Path.Take(projection.Path.Count - 1).Any(part => part.Type.IsNullable)));

        private static bool TryResolveHistoricalProperties(ModelProvider model, PropertyProvider wrapper, InputModelProperty request, PropertyProvider[] leaves,
            bool hasPublishedProperties, bool collections, bool readOnlyProjections, HashSet<string>? customNames,
            out string[] projectedNames, out PropertyProvider?[] historical)
        {
            var explicitFlatten = request.Flatten;
            projectedNames = leaves.Select(leaf => explicitFlatten ? leaf.Name : GetSafeFlattenedName(wrapper, leaf)).ToArray();
            historical = new PropertyProvider?[leaves.Length];
            if (model.LastContractView is not { } contract || !(hasPublishedProperties || collections))
            {
                return true;
            }
            // A shipped wrapper is an API in its own right, not storage we can hide.
            // Explicit legacy flatten annotations still flatten when the wrapper is kept via customization.
            if (!hasPublishedProperties || (!(readOnlyProjections && explicitFlatten) && contract.Properties.Any(property =>
                MethodSignatureHelper.IsPublicApi(property.Modifiers, property.Attributes) && property.Name == wrapper.Name)))
            {
                return false;
            }
            for (int index = 0; index < leaves.Length; index++)
            {
                var projectedSetter = leaves[index].Body.HasSetter && !(readOnlyProjections && leaves[index].Type.IsCollection) && wrapper.Body.HasSetter &&
                    (!readOnlyProjections || model.InputModel.Usage.HasFlag(InputModelTypeUsage.Input) && wrapper.WireInfo?.IsReadOnly != true);
                historical[index] = FindHistoricalLeaf(contract, wrapper, leaves[index], projectedNames[index],
                    readOnlyProjections ? customNames : null, projectedSetter);
                if (historical[index] is { } previous)
                {
                    projectedNames[index] = previous.Name;
                }
            }
            if (historical.Where(property => property != null).Distinct().Count() != historical.Count(property => property != null))
            {
                return false;
            }
            // Legacy read-only projections can add leaves to an already-flattened
            // model. Other consumers need an unambiguous current or shipped mapping.
            if (!readOnlyProjections)
            {
                for (int index = 0; index < leaves.Length; index++)
                {
                    if (historical[index] == null && (!wrapper.Type.IsNullable ||
                        !HasUnambiguousCurrentLeaf(contract, wrapper, leaves[index], projectedNames[index])))
                    {
                        return false;
                    }
                }
            }
            // Custom compatibility aliases already own their historical names.
            if (readOnlyProjections && customNames is { Count: > 0 })
            {
                for (int index = 0; index < leaves.Length; index++)
                {
                    if (historical[index] != null && customNames.Contains(projectedNames[index]))
                    {
                        historical[index] = null;
                        projectedNames[index] = explicitFlatten ? leaves[index].Name : GetSafeFlattenedName(wrapper, leaves[index]);
                    }
                }
            }
            return true;
        }
    }
}
