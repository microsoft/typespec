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
                !(customWrapper.Name == wrapper.Name && HasPublicAutoSetter(customWrapper) && customWrapper.Modifiers == MethodSignatureModifiers.Public))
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
            if (leaf.OriginalName != null && !HasPublicAutoSetter(leaf))
            {
                return false;
            }
            if ((!leaf.Body.HasSetter && !IsMutableCollection(leaf) && !getterOnlyProjection && !readOnlyProjections &&
                !(explicitFlatten && leaf.WireInfo?.IsReadOnly == true)) || leaf.Type.IsLiteral)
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
            if (!hasPublishedProperties || contract.Properties.Any(property =>
                MethodSignatureHelper.IsPublicApi(property.Modifiers, property.Attributes) && property.Name == wrapper.Name))
            {
                return false;
            }
            for (int index = 0; index < leaves.Length; index++)
            {
                historical[index] = FindHistoricalLeaf(contract, wrapper, leaves[index], projectedNames[index], readOnlyProjections ? customNames : null);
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
