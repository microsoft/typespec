// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Providers
{
    /// <summary>
    /// A public projection of a nested property. Only the original wrapper has wire metadata;
    /// constructors and factories use the path to rebuild that wrapper without guessing names.
    /// </summary>
    public sealed class FlattenedPropertyProvider : PropertyProvider
    {
        public IReadOnlyList<PropertyProvider> Path { get; }
        private PropertyProvider DirectLeaf { get; }

        /// <summary>The shipped public leaf matched by wire path or an exact projection name, when restoring a contract.</summary>
        public PropertyProvider? BaselineProperty { get; }

        internal bool IsRequired => Path.All(p => p.WireInfo?.IsRequired == true);

        internal bool IsRequiredInConstructor => Path.All(p => p.WireInfo?.IsRequiredInConstructor == true);

        internal FlattenedPropertyProvider(PropertyProvider wrapper, PropertyProvider leaf, TypeProvider enclosingType, string? name = null,
            PropertyProvider? baselineProperty = null, bool safeFlatten = false, bool preserveSiblingStorage = false,
            bool preserveReferenceNullAssignments = false, PropertyProvider? customWrapper = null)
            : base(leaf.Description,
                preserveReferenceNullAssignments && leaf.Modifiers.HasFlag(MethodSignatureModifiers.Virtual) &&
                (leaf is FlattenedPropertyProvider || leaf.EnclosingType is not ModelProvider)
                    ? MethodSignatureModifiers.Public | MethodSignatureModifiers.Virtual
                    : MethodSignatureModifiers.Public,
                leaf.Type.WithNullable(baselineProperty?.Type.IsNullable ?? (wrapper.Type.IsNullable || leaf.Type.IsNullable)), name ?? leaf.Name,
                BuildBody(wrapper, leaf, baselineProperty?.Type, safeFlatten, baselineProperty?.Body.HasSetter == true, preserveSiblingStorage, enclosingType,
                    preserveReferenceNullAssignments, customWrapper), enclosingType, attributes: leaf.Attributes, suppressions: leaf.Suppressions)
        {
            DirectLeaf = leaf;
            Path = leaf is FlattenedPropertyProvider flattened ? [wrapper, .. flattened.Path] : [wrapper, leaf];
            BaselineProperty = baselineProperty;
            // This projection is not a new wire/spec property on the enclosing model.
            // Keep its source identity in Path instead of canonicalizing it as a local input property.
            AsParameter.Validation = Type.IsNullable ? ParameterValidationType.None : leaf.AsParameter.Validation;
        }

        private static PropertyBody BuildBody(PropertyProvider wrapper, PropertyProvider leaf, CSharpType? historicalType, bool safeFlatten, bool historicalSetter,
            bool preserveSiblingStorage = false, TypeProvider? enclosingType = null, bool preserveReferenceNullAssignments = false,
            PropertyProvider? customWrapper = null)
        {
            var effectiveWrapperHasSetter = wrapper.Body.HasSetter || customWrapper?.Body.HasSetter == true;
            ValueExpression value = This.Property(wrapper.Name).Property(leaf.Name);
            var type = historicalType ?? leaf.Type.WithNullable(wrapper.Type.IsNullable || leaf.Type.IsNullable);
            if (type is { IsValueType: true, IsNullable: false } && leaf.Type.IsNullable)
            {
                value = value.Invoke("GetValueOrDefault");
            }
            if (leaf.Type.IsCollection)
            {
                if (preserveReferenceNullAssignments && !historicalSetter)
                {
                    // Management's collection accessor creates storage through the
                    // public empty constructor. It does not add presence flags or
                    // preinitialize wrappers during construction/serialization.
                    var innerModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(PropertyFlattening.GetModel(wrapper.InputProperty!.Type)!)!;
                    if (effectiveWrapperHasSetter || safeFlatten && wrapper.WireInfo?.IsReadOnly == true &&
                        wrapper.EnclosingType is ModelProvider collectionOwner && collectionOwner.InputModel.Usage.HasFlag(InputModelTypeUsage.Input) &&
                        innerModel.InputModel.Usage.HasFlag(InputModelTypeUsage.Input))
                    {
                        var innerHasParameterless = innerModel.Constructors.Any(c =>
                            c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 0);
                        MethodBodyStatement? legacyCollectionSetter = null;
                        if (safeFlatten && effectiveWrapperHasSetter && !innerHasParameterless &&
                            leaf.EnclosingType is ModelProvider &&
                            enclosingType is ModelProvider ownerModel &&
                            IsFlattenedIntoParentWithLastContractSetter(ownerModel, wrapper, leaf))
                        {
                            legacyCollectionSetter = This.Property(wrapper.Name).Assign(New.Instance(innerModel.Type, Value)).Terminate();
                        }
                        return new MethodPropertyBody(new MethodBodyStatements([
                            new IfStatement(This.Property(wrapper.Name).Is(Null))
                            {
                                wrapper.Assign(New.Instance(innerModel.Type)).Terminate()
                            },
                            Return(new MemberExpression(wrapper, leaf.Name))]), legacyCollectionSetter);
                    }
                    return new MethodPropertyBody(Return(new TernaryConditionalExpression(This.Property(wrapper.Name).Is(Null), Default,
                        new MemberExpression(wrapper, leaf.Name))));
                }
                if (preserveReferenceNullAssignments && historicalSetter)
                {
                    var innerModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(PropertyFlattening.GetModel(wrapper.InputProperty!.Type)!)!;
                    var innerHasParameterless = innerModel.Constructors.Any(c =>
                        c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 0);
                    if (safeFlatten && !innerHasParameterless && effectiveWrapperHasSetter)
                    {
                        return new MethodPropertyBody(
                            new MethodBodyStatements([
                                new IfStatement(This.Property(wrapper.Name).Is(Null))
                                {
                                    wrapper.Assign(New.Instance(innerModel.Type)).Terminate()
                                },
                                Return(new MemberExpression(wrapper, leaf.Name))]),
                            This.Property(wrapper.Name).Assign(New.Instance(innerModel.Type, Value)).Terminate());
                    }
                    if (!safeFlatten && effectiveWrapperHasSetter && !innerHasParameterless && leaf is FlattenedPropertyProvider && leaf.Body.HasSetter)
                    {
                        return new MethodPropertyBody(
                            new MethodBodyStatements([
                                new IfStatement(This.Property(wrapper.Name).Is(Null))
                                {
                                    wrapper.Assign(New.Instance(innerModel.Type)).Terminate()
                                },
                                Return(new MemberExpression(wrapper, leaf.Name))]),
                            new MethodBodyStatements([
                                new IfStatement(This.Property(wrapper.Name).Is(Null))
                                {
                                    wrapper.Assign(New.Instance(innerModel.Type)).Terminate()
                                },
                                This.Property(wrapper.Name).Property(leaf.Name).Assign(Value).Terminate()]));
                    }
                }
                var getter = new List<MethodBodyStatement>();
                // Input-only collection access retains its lazy undefined storage contract,
                // including a published setter. Bidirectional historical delegation keeps
                // absent storage null; historical nullability alone cannot choose semantics.
                var inputOnly = wrapper.EnclosingType is ModelProvider owner &&
                    owner.InputModel.Usage.HasFlag(InputModelTypeUsage.Input) && !owner.InputModel.Usage.HasFlag(InputModelTypeUsage.Output);
                if ((historicalType == null || inputOnly) && wrapper.FlattenedCollectionIsLazy is { } lazy)
                {
                    getter.Add(new IfStatement(This.Property(wrapper.Name).Is(Null))
                    {
                        This.Property(wrapper.Name).Assign(PropertyFlattening.BuildValue(wrapper, [], [], constructMissing: true)).Terminate(),
                        lazy.Assign(True).Terminate(),
                        wrapper.FlattenedCollectionLazyInstance!.Assign(This.Property(wrapper.Name)).Terminate()
                    });
                }
                getter.Add(Return(new TernaryConditionalExpression(This.Property(wrapper.Name).Is(Null), Default.CastTo(type), value)));
                MethodBodyStatement? collectionSetter = null;
                if (historicalSetter)
                {
                    var wire = leaf is FlattenedPropertyProvider projected ? projected.Path[^1] : leaf;
                    if (leaf is FlattenedPropertyProvider delegated && !leaf.Body.HasSetter)
                    {
                        leaf.Update(body: BuildBody(delegated.Path[0], delegated.DirectLeaf, leaf.Type, safeFlatten, true));
                    }
                    else if (leaf is FlattenedPropertyProvider delegatedWithSetter &&
                        delegatedWithSetter.DirectLeaf is not FlattenedPropertyProvider &&
                        !delegatedWithSetter.DirectLeaf.Body.HasSetter)
                    {
                        delegatedWithSetter.Update(body: BuildBody(delegatedWithSetter.Path[0], delegatedWithSetter.DirectLeaf, leaf.Type, safeFlatten, true));
                    }
                    var needsWireSetter = !leaf.Body.HasSetter && leaf is not FlattenedPropertyProvider;
                    if (needsWireSetter)
                    {
                        // Keep wire storage in the child model. The public historical setter
                        // may replace it, while the current leaf remains getter-only.
                        wire.Update(body: new AutoPropertyBody(true, MethodSignatureModifiers.Internal));
                    }
                    var statements = new List<MethodBodyStatement>();
                    if (wrapper.FlattenedCollectionIsLazy is { } setterLazy)
                    {
                        statements.Add(setterLazy.Assign(False).Terminate());
                        statements.Add(wrapper.FlattenedCollectionLazyInstance!.Assign(Null).Terminate());
                    }
                    ValueExpression creation;
                    var inner = PropertyFlattening.GetModel(wrapper.InputProperty!.Type)!;
                    if (needsWireSetter && wire.WireInfo?.IsRequired == true &&
                        CodeModelGenerator.Instance.TypeFactory.CreateModel(inner) is { } innerModel && innerModel.Properties.Count(p => p.WireInfo != null) == 1)
                    {
                        creation = New.Instance(innerModel.Type, Value);
                    }
                    else
                    {
                        var optionalModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(inner)!;
                        // A parameterless public constructor is safe only when no required
                        // wire slot would be omitted. Optional delegated collections keep
                        // their historical setter-driven initialization rather than eagerly
                        // inventing a nested required collection.
                        var parameterless = optionalModel.Constructors.Any(c =>
                            c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 0);
                        creation = parameterless && optionalModel.FullConstructor.Signature.Parameters.All(p => p.Property?.WireInfo?.IsRequired != true)
                            ? New.Instance(optionalModel.Type)
                            : PropertyFlattening.BuildValue(wrapper, [], [], constructMissing: true);
                    }
                    statements.Add(new IfStatement(This.Property(wrapper.Name).Is(Null))
                    {
                        This.Property(wrapper.Name).Assign(creation).Terminate()
                    });
                    statements.Add(This.Property(wrapper.Name).Property(leaf.Name).Assign(Value).Terminate());
                    collectionSetter = new MethodBodyStatements(statements);
                }
                return new MethodPropertyBody(new MethodBodyStatements(getter), collectionSetter);
            }
            var setter = new List<MethodBodyStatement>();
            // A nested projection may be lifted only by an optional ancestor. Inspect
            // the actual wire leaf before choosing leaf-undefined versus wrapper-clear.
            var wireLeaf = leaf is FlattenedPropertyProvider flattened ? flattened.Path[^1] : leaf;
            if (preserveReferenceNullAssignments && safeFlatten)
            {
                var innerModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(PropertyFlattening.GetModel(wrapper.InputProperty!.Type)!)!;
                var parameterless = innerModel.Constructors.Any(c =>
                    c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == 0);
                var customSingleLeafConstructor = leaf is not FlattenedPropertyProvider &&
                    leaf.EnclosingType is not ModelProvider &&
                    innerModel.CustomCodeView?.Constructors.Any(c =>
                        c.Signature.Parameters.Count == 1 &&
                        c.Signature.Parameters[0].Type.AreNamesEqual(leaf.Type)) == true;
                var needsUnwrap = type.IsNullable && leaf.Type.IsValueType && !leaf.Type.IsNullable;
                MethodBodyStatement assignment;
                var retainedStorage = PropertyFlattening.GetRetainedStorageParameters(wrapper).Count > 0;
                if ((parameterless && !customSingleLeafConstructor) || leaf is FlattenedPropertyProvider || retainedStorage)
                {
                    // Replacement would discard independent wire slots retained beside
                    // the projected leaf. Mutate their existing wrapper instead.
                    assignment = new MethodBodyStatements([
                        new IfStatement(This.Property(wrapper.Name).Is(Null))
                        {
                            This.Property(wrapper.Name).Assign(retainedStorage
                                ? PropertyFlattening.BuildValue(wrapper, [], [], constructMissing: true)
                                : New.Instance(innerModel.Type)).Terminate()
                        },
                        This.Property(wrapper.Name).Property(leaf.Name).Assign(needsUnwrap ? Value.Property("Value") : Value).Terminate()]);
                    if (needsUnwrap)
                    {
                        assignment = new IfStatement(Value.Property("HasValue")) { assignment };
                    }
                }
                else
                {
                    // A required single leaf owns the wrapper's entire initialization
                    // contract. Keep replacement construction, including the lifted
                    // value-type HasValue/default shape, rather than inventing a wire
                    // constructor call followed by mutation.
                    var publicConstructor = innerModel.Constructors.FirstOrDefault(c =>
                        c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
                    ValueExpression replacement = publicConstructor?.Signature.Parameters.Count > 1
                        ? New.Instance(innerModel.Type, publicConstructor.Signature.Parameters.Select(p =>
                            p.Property == leaf ? needsUnwrap ? Value.Property("Value") : Value : p.DefaultValue ?? Default.CastTo(p.Type)).ToArray())
                        : New.Instance(innerModel.Type, needsUnwrap ? Value.Property("Value") : Value);
                    if (needsUnwrap)
                    {
                        replacement = new TernaryConditionalExpression(Value.Property("HasValue"), replacement, Default);
                    }
                    assignment = innerModel.InputModel.IsDynamicModel && leaf.Body.HasSetter && !needsUnwrap &&
                        enclosingType is ModelProvider { InputModel.IsDynamicModel: false }
                        ? new MethodBodyStatements([
                            new IfStatement(This.Property(wrapper.Name).Is(Null))
                            {
                                This.Property(wrapper.Name).Assign(replacement).Terminate()
                            },
                            This.Property(wrapper.Name).Property(leaf.Name).Assign(needsUnwrap ? Value.Property("Value") : Value).Terminate()])
                        : This.Property(wrapper.Name).Assign(replacement).Terminate();
                }
                var supportsInput = (enclosingType ?? wrapper.EnclosingType) is not ModelProvider owner ||
                    owner.InputModel.Usage.HasFlag(InputModelTypeUsage.Input);
                var hasSetter = (leaf.Body.HasSetter || !parameterless) && (historicalType != null ? historicalSetter :
                    supportsInput && wrapper.Body.HasSetter && wrapper.WireInfo?.IsReadOnly != true);
                return new MethodPropertyBody(
                    Return(wrapper.Body.HasSetter || wrapper.Type.IsNullable || wrapper.WireInfo?.IsRequired != true
                        ? new TernaryConditionalExpression(This.Property(wrapper.Name).Is(Null),
                            needsUnwrap ? Default.CastTo(type) : Default, value) : value), hasSetter ? assignment : null);
            }
            if (preserveReferenceNullAssignments && !safeFlatten)
            {
                // Management explicit projections retain the shipped source shape:
                // construct through the parameterless wrapper, then delegate to the
                // leaf setter. The wire constructor can bypass its initialization.
                var innerModel = CodeModelGenerator.Instance.TypeFactory.CreateModel(PropertyFlattening.GetModel(wrapper.InputProperty!.Type)!)!;
                var needsUnwrap = type.IsNullable && leaf.Type.IsValueType && !leaf.Type.IsNullable;
                var assignment = new MethodBodyStatements([
                    new IfStatement(This.Property(wrapper.Name).Is(Null))
                    {
                        wrapper.Assign(New.Instance(innerModel.Type)).Terminate()
                    },
                    This.Property(wrapper.Name).Property(leaf.Name).Assign(needsUnwrap ? Value.Property("Value") : Value).Terminate()]);
                var supportsInput = (enclosingType ?? wrapper.EnclosingType) is not ModelProvider owner ||
                    owner.InputModel.Usage.HasFlag(InputModelTypeUsage.Input) ||
                    customWrapper?.Body.HasSetter == true;
                var hasSetter = leaf.Body.HasSetter && (historicalType != null ? historicalSetter :
                    supportsInput && effectiveWrapperHasSetter && (wrapper.WireInfo?.IsReadOnly != true || customWrapper?.Body.HasSetter == true));
                ValueExpression getterValue = type is { IsValueType: true, IsNullable: false } && leaf.Type.IsNullable
                    ? new MemberExpression(wrapper, leaf.Name).Invoke("GetValueOrDefault")
                    : new MemberExpression(wrapper, leaf.Name);
                var shouldNullGuard = effectiveWrapperHasSetter || wrapper.Type.IsNullable || wrapper.WireInfo?.IsRequired != true;
                return new MethodPropertyBody(
                    Return(shouldNullGuard
                        ? new TernaryConditionalExpression(This.Property(wrapper.Name).Is(Null),
                            type.IsNullable && leaf.Type.IsValueType && !leaf.Type.IsNullable ? Default.CastTo(type) : Default,
                            getterValue)
                        : getterValue),
                    hasSetter ? needsUnwrap ? new IfStatement(Value.Property("HasValue")) { assignment } : assignment : null);
            }
            // Legacy management explicit flattening always lazily creates storage and
            // assigns reference values, including null. Only lifted value types guard null.
            var assignReferenceNull = preserveReferenceNullAssignments && !wireLeaf.Type.IsValueType;
            if (!assignReferenceNull && type.IsNullable && !wireLeaf.Type.IsNullable && !safeFlatten && (historicalType != null || preserveSiblingStorage))
            {
                // Explicit projection clears only the leaf; null cannot erase a required
                // wire value or its siblings, so retain the shipped no-op semantics.
                setter.Add(new IfStatement(Value.Is(Null)) { Return() });
            }
            else if (!assignReferenceNull && (historicalType != null && type.IsNullable && !leaf.Type.IsNullable && safeFlatten || historicalType == null && wrapper.Type.IsNullable && !wireLeaf.Type.IsNullable))
            {
                setter.Add(new IfStatement(Value.Is(Null))
                {
                    This.Property(wrapper.Name).Assign(Null).Terminate(),
                    Return()
                });
            }
            else if (!assignReferenceNull && type.IsNullable && leaf.Type.IsNullable)
            {
                // An optional nonnullable leaf uses null for undefined, not ancestor clear.
                // Keep existing empty ancestors and do not invent missing ones. Explicitly
                // nullable input leaves remain ineligible: they need a separate presence API.
                setter.Add(new IfStatement(Value.Is(Null).And(This.Property(wrapper.Name).Is(Null))) { Return() });
            }
            setter.Add(new IfStatement(This.Property(wrapper.Name).Is(Null))
            {
                This.Property(wrapper.Name).Assign(PropertyFlattening.BuildValue(wrapper, [], [], constructMissing: true)).Terminate()
            });
            setter.Add(This.Property(wrapper.Name).Property(leaf.Name).Assign(type.IsNullable && !leaf.Type.IsNullable && leaf.Type.IsValueType ? Value.Property("Value") : Value).Terminate());
            var ownerSupportsInput = (enclosingType ?? wrapper.EnclosingType) is not ModelProvider projectionOwner ||
                projectionOwner.InputModel.Usage.HasFlag(InputModelTypeUsage.Input);
            return new MethodPropertyBody(
                Return(new TernaryConditionalExpression(This.Property(wrapper.Name).Is(Null), Default.CastTo(type), value)),
                // Storage may already have gained an internal setter during eager
                // serialization or canonical construction. Only the projection owner's
                // input usage grants a new public setter, not its shared leaf's usage
                // or the wrapper's current implementation accessor.
                // An explicitly restored historical accessor remains authoritative.
                leaf.Body.HasSetter && (historicalType != null ? historicalSetter :
                    ownerSupportsInput && wrapper.Body.HasSetter && wrapper.WireInfo?.IsReadOnly != true)
                    ? new MethodBodyStatements(setter) : null);
        }

        private static bool IsFlattenedIntoParentWithLastContractSetter(ModelProvider innerModel, PropertyProvider wrapper, PropertyProvider leaf)
        {
            var projectedName = PropertyFlattening.GetSafeFlattenedName(wrapper, leaf);
            foreach (var inputModel in CodeModelGenerator.Instance.InputLibrary.InputNamespace.Models)
            {
                if (!inputModel.Properties.Any(p => p.Flatten && PropertyFlattening.GetModel(p.Type) == innerModel.InputModel))
                {
                    continue;
                }
                if (CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) is { LastContractView: { } lastContract } parent &&
                    lastContract.Properties.Any(p => p.Name == projectedName &&
                        MethodSignatureHelper.IsPublicApi(p.Modifiers, p.Attributes) && p.Body.HasSetter) &&
                    parent.CustomCodeView?.Properties.Any(p => p.Name == projectedName && p.Body.HasSetter) != true)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
