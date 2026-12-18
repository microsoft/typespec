// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Snippets;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Providers
{
    internal static partial class PropertyFlattening
    {
        private static HashSet<string> GetReservedLazyFieldNames(ModelProvider model, PropertyProvider[] properties,
            HashSet<string> names, HashSet<string> descendantMemberNames)
        {
            var fieldNames = new HashSet<string>(names, StringComparer.Ordinal);
            fieldNames.UnionWith(properties.Where(property => property.BackingField != null).Select(property => property.BackingField!.Name));
            fieldNames.UnionWith(model.CustomCodeView?.Fields.Select(field => field.Name) ?? []);
            fieldNames.UnionWith(model.CustomCodeView?.Properties.Select(property => property.Name) ?? []);
            fieldNames.UnionWith(descendantMemberNames);
            for (var ancestor = model.BaseModelProvider; ancestor != null; ancestor = ancestor.BaseModelProvider)
            {
                fieldNames.UnionWith(ancestor.CanonicalView.Fields.Select(field => field.Name));
            }
            return fieldNames;
        }

        private static void AddLazyCollectionState(ModelProvider model, PropertyProvider wrapper, HashSet<string> fieldNames)
        {
            // Derived dynamic serializers directly write base wire properties and
            // need access to the corresponding lazy-presence state.
            var modifiers = model.InputModel.DerivedModels.Count > 0
                ? FieldModifiers.Private | FieldModifiers.Protected : FieldModifiers.Private;
            wrapper.FlattenedCollectionIsLazy = new FieldProvider(modifiers, typeof(bool),
                GetFieldName($"_{wrapper.Name.ToVariableName()}IsLazy"), model);
            wrapper.FlattenedCollectionLazyInstance = new FieldProvider(modifiers, wrapper.Type.WithNullable(true),
                GetFieldName($"_{wrapper.Name.ToVariableName()}LazyInstance"), model);

            string GetFieldName(string preferredName)
            {
                var fieldName = preferredName;
                for (var suffix = 1; !fieldNames.Add(fieldName); suffix++)
                {
                    fieldName = $"{preferredName}{suffix}";
                }
                return fieldName;
            }
        }

        private static FlattenedPropertyProvider[] CommitProjection(ModelProvider model, PropertyProvider wrapper, InputModelProperty request, ModelProvider inner,
            PropertyProvider[] leaves, string[] projectedNames, PropertyProvider?[] historical, bool readOnlyProjections, bool collections, bool inputOnly,
            PropertyProvider? customWrapper = null)
        {
            var flattened = leaves.Select((leaf, index) => new FlattenedPropertyProvider(wrapper, leaf, model, projectedNames[index], historical[index], !request.Flatten,
                request.Flatten && leaves.Length > 1, preserveReferenceNullAssignments: readOnlyProjections, customWrapper: customWrapper)).ToArray();
            wrapper.FlattenedProperties = flattened;
            if (readOnlyProjections)
            {
                LegacyFactoryWrappers.GetValue(wrapper, _ => new object());
            }
            wrapper.Modifiers = MethodSignatureModifiers.Internal;
            if ((flattened.Any(property => property.Body.HasSetter) || wrapper.FlattenedCollectionIsLazy != null ||
                readOnlyProjections && collections && !request.Flatten && request.IsReadOnly &&
                inner.InputModel.Usage.HasFlag(InputModelTypeUsage.Input) &&
                model.InputModel.Usage.HasFlag(InputModelTypeUsage.Input)) &&
                wrapper.Body is AutoPropertyBody { HasSetter: false } readOnlyBody)
            {
                // This setter is internal storage, not a new public API.
                wrapper.Update(body: new AutoPropertyBody(true, InitializationExpression: readOnlyBody.InitializationExpression));
            }
            if (collections && request.IsRequired && !wrapper.Type.IsNullable && wrapper.Body is AutoPropertyBody body &&
                (!readOnlyProjections || !body.HasSetter && inputOnly))
            {
                var initializedByOwnerConstructor = readOnlyProjections &&
                    (model.CustomCodeView?.Constructors.Count is not > 0 &&
                        flattened.Any(property => property.IsRequiredInConstructor && property.Path[^1].WireInfo?.IsReadOnly != true) ||
                    ModelProvider.HasCustomConstructorParameterForWrapper(wrapper));
                if (!initializedByOwnerConstructor)
                {
                    var parameterless = inner.Constructors.FirstOrDefault(constructor =>
                        constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && constructor.Signature.Parameters.Count == 0);
                    wrapper.Update(body: new AutoPropertyBody(body.HasSetter, body.SetterModifiers,
                        parameterless is null ? BuildValue(wrapper, flattened, [], constructMissing: true) : New.Instance(inner.Type)));
                }
            }
            return flattened;
        }
    }
}
