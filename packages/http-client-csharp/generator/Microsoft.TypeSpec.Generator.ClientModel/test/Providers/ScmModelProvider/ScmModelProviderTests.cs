// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.TypeSpec.Generator.ClientModel.Providers;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using Moq.Protected;
using NUnit.Framework;
using ScmModel = Microsoft.TypeSpec.Generator.ClientModel.Providers.ScmModelProvider;

namespace Microsoft.TypeSpec.Generator.ClientModel.Tests.Providers.ScmModelProvider
{
    public class ScmModelProviderTests
    {
        [Test]
        public async Task ReviewInheritedExplicitFlattenDoesNotBuildDescendants([Values("lazy", "factory", "visitor")] string eagerPhase, [Values] bool childFirst)
        {
            var nested = InputFactory.Model("IssueTestNestedConfig", properties:
                [InputFactory.Property("innerValue", InputPrimitiveType.String), InputFactory.Property("innerFlag", InputPrimitiveType.Boolean)]);
            var nestedConfig = InputFactory.Property("nestedConfig", nested);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nestedConfig, true);
            var parent = InputFactory.Model("IssueTestBaseProperties", properties:
                [InputFactory.Property("displayName", InputPrimitiveType.String), nestedConfig,
                InputFactory.Property("status", InputPrimitiveType.String, isReadOnly: true)]);
            var child = InputFactory.Model("IssueTestUpdateProperties", baseModel: parent, properties:
                [InputFactory.Property("updateOnlyValue", InputPrimitiveType.String)]);
            var properties = InputFactory.Property("properties", child);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(properties, true);
            var patch = InputFactory.Model("IssueTestResourcePatch", properties: [properties]);
            var childCreations = 0;
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [parent, child, nested, patch], createModelCore: input =>
            {
                var provider = new RecursiveReadOnlyModelProvider(input);
                if (input == child)
                {
                    childCreations++;
                    if (eagerPhase == "factory")
                    {
                        _ = provider.Constructors;
                    }
                }
                return provider;
            });
            if (eagerPhase == "visitor")
            {
                generator.Object.AddVisitor(new EagerDescendantInheritanceVisitor(child));
            }
            if (childFirst)
            {
                _ = generator.Object.TypeFactory.CreateModel(child)!.Constructors;
            }
            var model = generator.Object.TypeFactory.CreateModel(parent)!;
            CollectionAssert.AreEquivalent(new[] { "InnerValue", "InnerFlag" }, model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name));
            Assert.That(childCreations, Is.EqualTo(childFirst ? 1 : 0), "A descendant collision probe must not invoke an overridable model factory.");
            var patchModel = generator.Object.TypeFactory.CreateModel(patch)!;
            CollectionAssert.AreEquivalent(new[] { "DisplayName", "InnerValue", "InnerFlag", "Status", "UpdateOnlyValue" },
                patchModel.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name));
            var factory = generator.Object.TypeFactory.CreateModelFactory([patch]);
            CollectionAssert.AreEqual(new[] { "displayName", "status", "innerValue", "innerFlag", "updateOnlyValue" },
                factory.Methods.Single().Signature.Parameters.Select(p => p.Name));
            await CompileFlattenRuntimeAsync(null, "Sample.ReviewInheritedExplicitRuntime", []);
        }

        private sealed class EagerDescendantInheritanceVisitor(InputModelType descendant) : ScmLibraryVisitor
        {
            protected internal override ModelProvider? PreVisitModel(InputModelType input, ModelProvider? type)
            {
                if (input == descendant && type?.BaseModelProvider is { } parent)
                {
                    // Match an inheritance pre-visitor: read the base/child
                    // surface, reset the child, then retain only its own properties.
                    var baseNames = parent.CanonicalView.Properties.Select(p => p.Name).ToHashSet();
                    var removed = type.Properties.Where(p => baseNames.Contains(p.Name)).Select(p => p.Name).ToHashSet();
                    type.Update(name: type.Name, reset: true);
                    type.Update(properties: type.Properties.Where(p => !removed.Contains(p.Name)).ToArray());
                }
                return type;
            }
        }

        [Test]
        public async Task ReviewInheritedFlattenDescendantViews([Values] bool historical, [Values] bool declaredCollision)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var parent = InputFactory.Model("Parent", properties: [wrapper]);
            var child = InputFactory.Model(declaredCollision ? "ConflictingChild" : "InheritedChild", baseModel: parent,
                properties: [InputFactory.Property("other", InputPrimitiveType.String, isRequired: true)]);
            var compilation = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [parent, child, inner],
                createModelCore: input => new RecursiveReadOnlyModelProvider(input));
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(historical ? null : compilation, historical ? compilation : null));
            var model = generator.Object.TypeFactory.CreateModel(parent)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(declaredCollision ? 0 : 1));
            var descendant = generator.Object.TypeFactory.CreateModel(child)!;
            var view = historical ? descendant.LastContractView : descendant.CustomCodeView;
            Assert.That(view, Is.Not.Null);
            Assert.That(view!.Properties.Any(p => p.Name == "Name"), Is.EqualTo(declaredCollision), "Only a declared alias is a descendant collision; inherited aliases are legitimate.");
        }

        [Test]
        public async Task ReviewDelegatingTypedDefaultBinding([Values] bool explicitFlatten,
            [Values("wrapper", "scalar", "literal")] string shape)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("details", new InputNullableType(inner), isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var directory = Path.Combine(Helpers.GetAssetFileOrDirectoryPath(false), shape);
            var customization = await Helpers.GetCompilationFromDirectoriesAsync([directory], Path.Combine(directory, "Generated"));
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner], compilation: () => Task.FromResult(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.CustomCodeView, Is.Not.Null);
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(shape == "wrapper" ? 0 : 1));
            await CompileFlattenRuntimeAsync(customization, "Sample.ReviewDelegatingRuntime", [shape == "wrapper"]);
        }

        [Test]
        public async Task ReviewLazyFlagNames([Values] bool explicitFlatten, [Values] bool siblingFirst,
            [Values("ordinary", "custom", "exact", "independent")] string collision,
            [Values("IsLazy", "LazyInstance")] string stateSuffix)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties: [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var wrapper = InputFactory.Property("details", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var sibling = InputFactory.Property(collision == "independent" ? "other" : "details" + stateSuffix, new InputNullableType(InputPrimitiveType.String));
            var properties = siblingFirst ? new List<InputModelProperty> { sibling, wrapper } : [wrapper, sibling];
            if (collision == "exact")
            {
                properties.Add(InputFactory.Property("_details" + stateSuffix, InputPrimitiveType.String, isExactName: true));
                properties.Add(InputFactory.Property("_details" + stateSuffix + "1", InputPrimitiveType.String, isExactName: true));
            }
            var input = InputFactory.Model("Payload", usage: usage, properties: properties);
            Compilation? customization = null;
            if (collision == "custom")
            {
                customization = await Helpers.GetCompilationFromDirectoryAsync();
            }
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            if (customization != null)
            {
                generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            }
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var lazy = projection.Path[0].FlattenedCollectionIsLazy!;
            Assert.That(lazy, Is.Not.Null);
            Assert.That(model.Fields.Select(f => f.Name).Distinct().Count(), Is.EqualTo(model.Fields.Count));
            var siblingName = collision == "independent" ? "Other" : "Details" + stateSuffix;
            foreach (var field in new[] { lazy, projection.Path[0].FlattenedCollectionLazyInstance! })
            {
                Assert.That(model.CanonicalView.Properties.Any(p => p.Name == field.Name), Is.False);
                Assert.That(model.Properties.Single(p => p.Name == siblingName).BackingField!.Name, Is.Not.EqualTo(field.Name));
            }
            await CompileFlattenRuntimeAsync(customization, "Sample.ReviewLazyFlagRuntime", [projection.Name, siblingName,
                model.Properties.Single(property => property.Name == siblingName).WireInfo!.SerializedName]);
        }

        [Test]
        public async Task MappedOptionalCollectionRetainsLazyField([Values] bool dynamicWrapper)
        {
            const InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, isDynamicModel: dynamicWrapper, properties:
                [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var input = InputFactory.Model("Payload", usage: usage, properties:
                [InputFactory.Property("details", inner)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [input, inner],
                compilation: () => Task.FromResult(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (dynamicWrapper)
            {
                Assert.That(model.Properties.OfType<FlattenedPropertyProvider>(), Is.Empty,
                    "An undefined collection cannot prove that a dynamic wrapper has no nested patch edits.");
                Assert.That(model.CanonicalView.Properties.Single(property => property.Name == "Details").Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
                await CompileFlattenRuntimeAsync(customization, "Sample.MappedOptionalDynamicCollectionRuntime", [], runtimeFixture: "MappedOptionalDynamicCollectionRetainsPatch");
                return;
            }
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var lazy = projection.Path[0].FlattenedCollectionIsLazy!;
            var lazyInstance = projection.Path[0].FlattenedCollectionLazyInstance!;

            Assert.IsNotNull(model.CustomCodeView);
            Assert.AreEqual("DetailsItems", projection.Name);
            Assert.That(model.Fields, Has.Some.Matches<FieldProvider>(field => field.Name == lazy.Name));
            Assert.That(model.Fields, Has.Some.Matches<FieldProvider>(field => field.Name == lazyInstance.Name));
            var canonicalWrapper = model.CanonicalView.Properties.Single(property => property.Name == "Details");
            Assert.That(canonicalWrapper.FlattenedCollectionIsLazy, Is.SameAs(lazy));
            Assert.That(canonicalWrapper.FlattenedCollectionLazyInstance, Is.SameAs(lazyInstance));
            Assert.That(canonicalWrapper.FlattenedProperties, Is.EqualTo(projection.Path[0].FlattenedProperties));
            var getter = ((MethodPropertyBody)projection.Body).Getter!.ToDisplayString();
            Assert.That(getter, Does.Contain($"{lazy.Name} = true"));
            Assert.That(getter, Does.Contain($"{lazyInstance.Name} = this.Details"));
            await CompileFlattenRuntimeAsync(customization, "Sample.MappedOptionalCollectionRuntime", [projection.Name, lazy.Name]);
        }

        [Test]
        public void OptionalCollectionFlattenRetainsNestedDynamicPatchStorage([Values] bool inherited, [Values] bool explicitFlatten)
        {
            const InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var parent = inherited ? InputFactory.Model("DynamicBase", usage: usage, isDynamicModel: true) : null;
            var inner = InputFactory.Model("Details", usage: usage, isDynamicModel: !inherited, baseModel: parent,
                properties: [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var middleWrapper = InputFactory.Property("details", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(middleWrapper, explicitFlatten);
            var middle = InputFactory.Model("Middle", usage: usage, properties: [middleWrapper]);
            var wrapper = InputFactory.Property("middle", middle);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => parent == null ? [input, middle, inner] : [input, middle, inner, parent]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var middleModel = generator.Object.TypeFactory.CreateModel(middle)!;
            Assert.That(middleModel.Properties.OfType<FlattenedPropertyProvider>(), Is.Empty,
                "A lazy collection path must not suppress a dynamic or inherited dynamic wire wrapper.");
            Assert.That(middleModel.Properties.Single(property => property.Name == "Details").Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
        }

        [Test]
        public async Task OptionalCollectionFlattenRetainsDynamicIntermediate([Values] bool inherited, [Values] bool requiredOuter,
            [Values] bool flattenEnabled)
        {
            const InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var items = InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String));
            var parent = inherited ? InputFactory.Model("DynamicBase", usage: usage, isDynamicModel: true, properties: [items]) : null;
            var inner = InputFactory.Model("Details", usage: usage, isDynamicModel: !inherited, baseModel: parent,
                properties: inherited ? [] : [items]);
            var nested = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, flattenEnabled);
            var middle = InputFactory.Model("Middle", usage: usage, properties: [nested]);
            var wrapper = InputFactory.Property("middle", middle, isRequired: requiredOuter);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, flattenEnabled);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => parent == null ? [input, middle, inner] : [input, middle, inner, parent]);
            var middleModel = generator.Object.TypeFactory.CreateModel(middle)!;
            Assert.That(middleModel.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(flattenEnabled ? 1 : 0));
            if (flattenEnabled)
            {
                Assert.That(middleModel.Properties.OfType<FlattenedPropertyProvider>().Single().Path.Select(property => property.Name),
                    Is.EqualTo(new[] { "Details", "Items" }), "The required dynamic intermediate remains a supported projection.");
            }
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(flattenEnabled && requiredOuter ? 1 : 0));
            Assert.That(model.Properties.Single(property => property.Name == "Middle").Modifiers,
                Is.EqualTo(flattenEnabled && requiredOuter ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public));
            Assert.That(model.Fields.Any(field => field.Name.Contains("IsLazy") || field.Name.Contains("LazyInstance")), Is.False);
            await CompileFlattenRuntimeAsync(null, "Sample.DynamicIntermediateRuntime", [inherited]);
        }

        [Test]
        public async Task ReviewExactRenamedCanonicalMembers([Values] bool exact)
        {
            var first = InputFactory.Property("foo", InputPrimitiveType.String, isExactName: exact);
            var properties = exact ? new[] { first, InputFactory.Property("Foo", InputPrimitiveType.String, serializedName: "Foo", isExactName: true) } : [first];
            var input = InputFactory.Model("Payload", properties: properties);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input], compilation: () => Task.FromResult(customization));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var canonical = model.CanonicalView.Properties;
            Assert.That(canonical.Single(p => p.Name == "Renamed").WireInfo!.SerializedName, Is.EqualTo("foo"));
            var upper = canonical.SingleOrDefault(p => p.Name == "Foo");
            Assert.That(upper != null, Is.EqualTo(exact));
            if (exact)
            {
                Assert.That(upper!.WireInfo!.SerializedName, Is.EqualTo("Foo"));
                Assert.That(upper.InputProperty, Is.SameAs(properties[1]));
                await CompileFlattenRuntimeAsync(customization, "Sample.ReviewExactRuntime", []);
            }
        }

        [Test]
        public async Task ReviewExplicitCanonicalAliasOwnsAllSpecNames([Values] bool collisionName)
        {
            var propertyName = collisionName ? "collisionPayload" : "foo";
            var independentName = collisionName ? "CollisionPayloadProperty" : "foo";
            var models = new[]
            {
                InputFactory.Model("Payload", properties: [InputFactory.Property("foo", InputPrimitiveType.String)]),
                InputFactory.Model("CollisionPayload", properties: [InputFactory.Property("collisionPayload", InputPrimitiveType.String)])
            };
            var input = models[collisionName ? 1 : 0];
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => models, compilation: () => Task.FromResult(customization));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var canonical = model.CanonicalView.Properties;
            Assert.That(canonical.Single(property => property.WireInfo?.SerializedName == propertyName).Name, Is.EqualTo("Renamed"));
            Assert.That(model.CustomCodeView!.Properties.Single(property => property.Name == independentName).WireInfo, Is.Null);
            await CompileFlattenRuntimeAsync(customization, "Sample.ExplicitCanonicalAliasRuntime", [collisionName]);
        }

        [Test]
        public async Task ReviewMappedWrapperWithIncompatibleTypeRetainsNestedStorage(
            [Values] bool explicitFlatten, [Values] bool legacy, [Values("object", "string", "compatible")] string shape)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model(shape == "object" ? "ObjectOwner" : shape == "string" ? "StringOwner" : "CompatibleOwner", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(shape == "compatible" ? 1 : 0));
            Assert.That(model.CanonicalView.Properties.Single(property => property.Name == "Details").Modifiers,
                Is.EqualTo(MethodSignatureModifiers.Public));
            await CompileFlattenRuntimeAsync(customization, "Sample.IncompatibleMappedWrapperRuntime", [input.Name, shape]);
        }

        [Test]
        public async Task ReviewLazyCollectionRetainsObsoleteWireState([Values] bool explicitFlatten, [Values] bool nested)
        {
            const InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String)),
                 InputFactory.Property("legacy", InputPrimitiveType.String)]);
            InputModelProperty Wrapper(string name, InputModelType type, bool required = false)
            {
                var property = InputFactory.Property(name, type, isRequired: required);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(property, explicitFlatten);
                return property;
            }
            var middle = InputFactory.Model("Middle", usage: usage, properties: [Wrapper("details", inner, required: true)]);
            var direct = InputFactory.Model("Payload", usage: usage, properties: [Wrapper("details", inner)]);
            var chained = InputFactory.Model("NestedPayload", usage: usage, properties: [Wrapper("middle", middle)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [direct, chained, middle, inner],
                compilation: () => Task.FromResult(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(nested ? chained : direct)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().SingleOrDefault();

            await CompileFlattenRuntimeAsync(customization, "Sample.ObsoleteLazyCollectionRuntime", [nested, projection?.Name ?? string.Empty]);

            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>(), Is.Empty,
                "A lazy collection cannot prove that an independently retained obsolete wire sibling is absent.");
            Assert.That(model.Fields.Any(field => field.Name.Contains("IsLazy") || field.Name.Contains("LazyInstance")), Is.False);
            Assert.That(model.CanonicalView.Properties.Single(property => property.Name == (nested ? "Middle" : "Details")).Modifiers,
                Is.EqualTo(MethodSignatureModifiers.Public));
            Assert.That(generator.Object.TypeFactory.CreateModel(middle)!.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(1),
                "Required non-nullable wrapper projections do not introduce lazy suppression and remain supported.");
        }

        [Test]
        public async Task ReviewRenamedMappedOwnerRetainsNestedStorage([Values] bool explicitFlatten, [Values] bool legacy,
            [Values] bool renamed)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model(renamed ? "RenamedOwner" : "Payload", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.CustomCodeView, Is.Not.Null);
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(renamed ? 0 : 1));
            await CompileFlattenRuntimeAsync(customization, "Sample.ReviewRenamedOwnerRuntime", [input.Name, renamed]);
        }

        [Test]
        public async Task ReviewFlattenDescendantNames([Values] bool explicitFlatten, [Values] bool legacy,
            [Values("collision", "grandchild", "independent")] string shape, [Values] bool childFirst)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var parent = InputFactory.Model("Parent", properties: [wrapper]);
            var alias = explicitFlatten ? "name" : "detailsName";
            var child = InputFactory.Model("Child", baseModel: parent, properties: shape == "grandchild" ? [] :
                [InputFactory.Property(shape == "independent" ? "other" : alias, InputPrimitiveType.String, isRequired: true)]);
            var grandchild = InputFactory.Model("Grandchild", baseModel: child, properties: shape == "grandchild" ?
                [InputFactory.Property(alias, InputPrimitiveType.String, isRequired: true)] : []);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [parent, child, grandchild, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            if (childFirst)
            {
                _ = generator.Object.TypeFactory.CreateModel(grandchild)!.Constructors;
            }
            var model = generator.Object.TypeFactory.CreateModel(parent)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(shape == "independent" ? 1 : 0));
            foreach (var input in new[] { parent, child, grandchild })
            {
                var constructor = generator.Object.TypeFactory.CreateModel(input)!.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
                Assert.That(constructor.Signature.Parameters.Select(p => p.Name).Distinct().Count(), Is.EqualTo(constructor.Signature.Parameters.Count));
            }
            await CompileFlattenRuntimeAsync(null, "Sample.ReviewDescendantRuntime", [explicitFlatten, shape]);
        }

        [Test]
        public async Task ReviewFlattenCustomizedDescendantName([Values] bool explicitFlatten, [Values] bool legacy)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var parent = InputFactory.Model("Parent", properties: [wrapper]);
            var child = InputFactory.Model(explicitFlatten ? "ExplicitChild" : "SafeChild", baseModel: parent,
                properties: [InputFactory.Property("other", InputPrimitiveType.String, isRequired: true)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [parent, child, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            Assert.That(generator.Object.TypeFactory.CreateModel(child)!.CustomCodeView, Is.Not.Null);
            Assert.That(generator.Object.TypeFactory.CreateModel(parent)!.Properties.OfType<FlattenedPropertyProvider>(), Is.Empty);
            Assert.DoesNotThrow(() => _ = generator.Object.TypeFactory.CreateModel(child)!.Constructors);
        }

        [Test]
        public async Task ReviewFlattenMappedAccessor([Values] bool explicitFlatten, [Values] bool legacy,
            [Values("Public", "Private", "Init")] string accessor, [Values] bool customOwner)
        {
            var inner = InputFactory.Model(customOwner ? "Details" : accessor + "Details", properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model(customOwner ? accessor + "Owner" : "Payload", properties: [wrapper]);
            var directory = Path.Combine(Helpers.GetAssetFileOrDirectoryPath(false), customOwner ? "Owner" : "Leaf");
            var customization = await Helpers.GetCompilationFromDirectoriesAsync([directory], Path.Combine(directory, "Generated"));
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var customized = generator.Object.TypeFactory.CreateModel(customOwner ? input : inner)!;
            Assert.That(customized.CustomCodeView, Is.Not.Null);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(accessor == "Public" ? 1 : 0));
            Assert.DoesNotThrow(() => _ = model.Constructors);
            await CompileFlattenRuntimeAsync(customization, "Sample.ReviewMappedAccessorRuntime", [customOwner ? accessor + "Owner" : "Payload"]);
        }

        [Test]
        public async Task ReviewFlattenRequiredNullableLegacyWrapper([Values] bool explicitFlatten, [Values] bool collection)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value",
                collection ? InputFactory.Array(InputPrimitiveType.String) : InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("details", new InputNullableType(inner), isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projection.Type.IsCollection, Is.EqualTo(collection));
            await CompileFlattenRuntimeAsync(null, "Sample.ReviewNullableRuntime", [projection.Name, collection]);
        }

        [Test]
        public async Task ReviewFlattenRequiredNullableHistoricalCollection([Values] bool explicitFlatten)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputFactory.Array(InputPrimitiveType.String))]);
            var wrapper = InputFactory.Property("details", new InputNullableType(inner), isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public,
                new CSharpType(typeof(IList<>), typeof(string)), explicitFlatten ? "Value" : "DetailsValue", new AutoPropertyBody(true), previous)]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projection.Body.HasSetter, Is.True);
            Assert.That(((MethodPropertyBody)projection.Body).Setter!.ToDisplayString(), Does.Contain("Details.Value = value"));
            Assert.DoesNotThrow(() => _ = model.Constructors);
            await CompileFlattenRuntimeAsync(null, "Sample.ReviewNullableRuntime", [projection.Name, true],
                method: nameof(ReviewFlattenRequiredNullableLegacyWrapper));
        }

        [Test]
        public async Task ReviewFlattenConstructorRequiredness([Values] bool explicitFlatten, [Values] bool legacy,
            [Values("outer", "middle", "leaf", "unchanged")] string position, [Values] bool promoted)
        {
            var leaf = InputFactory.Property("value", InputPrimitiveType.String, isRequired: position != "leaf" || !promoted);
            var inner = InputFactory.Model("Details", properties: [leaf]);
            var middleWrapper = InputFactory.Property("settings", inner, isRequired: position != "middle" || !promoted);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(middleWrapper, explicitFlatten);
            var middle = InputFactory.Model("Middle", properties: [middleWrapper]);
            var wrapper = InputFactory.Property("details", middle, isRequired: position != "outer" || !promoted);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            if (position != "unchanged")
            {
                (position == "outer" ? wrapper : position == "middle" ? middleWrapper : leaf).Update(isRequiredInConstructor: promoted);
            }
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, middle, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var required = position == "unchanged" || promoted;
            var constructor = model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(constructor.Signature.Parameters.Count, Is.EqualTo(required ? 1 : 0));
            Assert.That(projection.Path[^1].WireInfo!.IsRequired, Is.EqualTo(position != "leaf" || !promoted), "Constructor policy must not rewrite wire requiredness.");
            await CompileFlattenRuntimeAsync(null, "Sample.ReviewConstructorRuntime", [projection.Name, required]);
        }

        [TestCase("Azure.ResourceManager.@flattenProperty")]
        [TestCase("Azure.ClientGenerator.Core.Legacy.@flattenProperty")]
        public void DecoratorMetadataDoesNotOverrideFlattenFlag(string decoratorName)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Decorators))!
                .SetValue(wrapper, new[] { new InputDecoratorInfo(decoratorName, null) });
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(false);

            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.IsFalse(wrapper.Flatten);
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            Assert.That(model.Properties.Single(p => p.Name == "Properties").Modifiers,
                Is.EqualTo(MethodSignatureModifiers.Public));
        }

        [Test]
        public void LegacyOutputSafeFlattenRetainsRequiredReadOnlyWireConstructor([Values] bool requiredWrapper)
        {
            var usage = InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("CertificateProperties", usage: usage,
                properties: [InputFactory.Property("thumbprint", InputPrimitiveType.String, isReadOnly: true)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: requiredWrapper);
            var input = InputFactory.Model("CertificateData", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var wire = model.Properties.Single(p => p.Name == "Properties");
            Assert.That(model.Constructors.Any(c => c.Signature.Parameters.Count == (requiredWrapper ? 1 : 0) &&
                (!requiredWrapper || c.Signature.Parameters[0].Property == wire)), Is.True);
            var getter = ((MethodPropertyBody)model.Properties.OfType<FlattenedPropertyProvider>().Single().Body).Getter!.ToDisplayString();
            Assert.That(getter.Contains(" is null"), Is.EqualTo(!requiredWrapper));
            Assert.That(model.SerializationProviders.SelectMany(p => p.Constructors)
                .Any(c => c.Signature.Parameters.Count == 0), Is.EqualTo(requiredWrapper));
        }

        [Test]
        public void LegacyOutputFlattenRetainsWireInitializationConstructor([Values] bool requiredWrapper)
        {
            var usage = InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage,
                properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: requiredWrapper);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var wire = model.Properties.Single(p => p.Name == "Properties");
            Assert.That(model.Constructors.Any(c => c.Signature.Parameters.Count == (requiredWrapper ? 1 : 0) &&
                (!requiredWrapper || c.Signature.Parameters[0].Property == wire)), Is.True);
            Assert.That(wire.Body.HasSetter, Is.False);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var getter = ((MethodPropertyBody)projection.Body).Getter!.ToDisplayString();
            Assert.That(getter.Contains(" is null"), Is.EqualTo(!requiredWrapper));
            if (requiredWrapper)
            {
                Assert.That(model.SerializationProviders.SelectMany(p => p.Constructors)
                    .Any(c => c.Signature.Parameters.Count == 0), Is.True);
            }
        }

        [Test]
        public void LegacyExplicitFlattenGuardsNullableOrSettableScalarGetter([Values] bool requiredWrapper,
            [Values] bool outputOnly, [Values] bool valueType)
        {
            var usage = outputOnly ? InputModelTypeUsage.Output | InputModelTypeUsage.Json :
                InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("value", valueType ? InputPrimitiveType.Int32 : InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: requiredWrapper);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var getter = ((MethodPropertyBody)projection.Body).Getter!.ToDisplayString();
            if (requiredWrapper && outputOnly)
            {
                Assert.That(getter, Does.Not.Contain("Properties is null"));
                Assert.That(getter, Does.Contain("return Properties.Value;"));
            }
            else
            {
                Assert.That(getter, Does.Contain("Properties is null"));
                Assert.That(getter, Does.Contain(": Properties.Value"));
            }
        }

        [Test]
        public void LegacyFlattenFactoryRetainsExactLegacyBody([Values] bool nonNullableWireWrapper)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("tags", InputFactory.Dictionary(InputPrimitiveType.String)), wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var wireWrapper = model.Properties.Single(p => p.Name == "Properties");
            if (nonNullableWireWrapper)
            {
                // A legacy model can expose a non-nullable CLR wrapper whose wire presence
                // remains optional. The factory still omits it when every leaf is null.
                wireWrapper.Update(type: wireWrapper.Type.WithNullable(false));
            }
            var factory = generator.Object.TypeFactory.CreateModelFactory([input]);
            var code = new TypeProviderWriter(factory).Write().Content;
            var method = CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes()
                .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().Single();
            var body = System.Text.RegularExpressions.Regex.Replace(method.Body!.ToString(),
                @"global::(?:\w+\.)*(\w+)", "$1");
            Assert.That(SyntaxFactory.ParseStatement(body).NormalizeWhitespace().ToFullString(),
                Is.EqualTo(SyntaxFactory.ParseStatement(Helpers.GetExpectedFromFile()).NormalizeWhitespace().ToFullString()));
            Assert.That(factory.Methods.Single().XmlDocs.Summary, Is.Null);
        }

        [Test]
        public void LegacyFlattenFactoryChecksRequiredReferenceLeafForOptionalWrapper()
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var method = generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single();
            Assert.That(method.BodyStatements!.ToDisplayString(), Does.Contain("value is null ? default"));
        }

        [Test]
        public async Task LegacyFlattenFactoryRebuildsBodyAfterHistoricalNullabilityRestore()
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String),
                 InputFactory.Property("id", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapperProperty = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapperProperty, true);
            var input = InputFactory.Model("Payload", properties: [wrapperProperty]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var lastContract = await Helpers.GetCompilationFromDirectoryAsync();
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(null, lastContract));
            var factory = generator.Object.TypeFactory.CreateModelFactory([input]);
            Assert.That(factory.LastContractView, Is.Not.Null,
                $"Expected last contract for {factory.Type.Namespace}.{factory.Name}.");
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            model.ProcessTypeForBackCompatibility();
            factory.ProcessTypeForBackCompatibility();
            var method = factory.Methods.Single(m => m.Signature.Name == "Payload");

            Assert.That(method.Signature.Parameters.Single(p => p.Name == "id").Type, Is.EqualTo((CSharpType)typeof(int)));
            Assert.That(method.BodyStatements!.ToDisplayString(), Does.Not.Contain("? default :"));
        }

        [Test]
        public async Task LegacyFlattenFactoryKeepsCurrentOrderAlongsideHistoricalOverload([Values] bool normalizedName)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String),
                 InputFactory.Property("hostnames", InputFactory.Array(InputPrimitiveType.String))]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper, InputFactory.Property("eTag", InputPrimitiveType.String)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var primary = factory.Methods.Single(method => method.Signature.Name == model.Name);
            var primaryBody = primary.BodyStatements!.ToDisplayString();
            Assert.That(primary.Signature.Parameters.Select(parameter => parameter.Name), Is.EqualTo(new[] { "name", "hostnames", "eTag" }));
            var historicalName = normalizedName ? "etag" : "eTag";
            SetHistoricalFactory(factory, model,
                [new ParameterProvider(historicalName, $"The ETag.", typeof(string), Snippet.Default),
                 new ParameterProvider("name", $"The name.", typeof(string), Snippet.Default),
                 new ParameterProvider("hostnames", $"The hostnames.", typeof(IEnumerable<string>), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            var methods = factory.Methods.Where(method => method.Signature.Name == model.Name).ToArray();
            Assert.That(methods, Has.Length.EqualTo(2), "A GA-only baseline must not replace the current flattened factory signature.");
            Assert.That(methods, Does.Contain(primary));
            Assert.That(primary.Signature.Parameters.All(parameter => parameter.DefaultValue != null), Is.True);
            Assert.That(primary.Signature.Attributes, Is.Empty);
            Assert.That(primary.BodyStatements!.ToDisplayString(), Is.EqualTo(primaryBody));
            var historical = methods.Single(method => !ReferenceEquals(method, primary));
            Assert.That(historical.Signature.Parameters.Select(parameter => parameter.Name), Is.EqualTo(new[] { historicalName, "name", "hostnames" }));
            Assert.That(historical.Signature.Parameters.All(parameter => parameter.DefaultValue == null), Is.True);
            Assert.That(historical.Signature.Attributes.Single().ToDisplayString(), Does.Contain("EditorBrowsableState.Never"));
            var historicalBody = historical.BodyStatements!.ToDisplayString();
            Assert.That(historicalBody, Does.Contain("return new global::Sample.Models.Payload("),
                "Restore the historical constructor body without unnecessary delegation churn.");
            Assert.That(historicalBody, Does.Contain("name is null && hostnames is null ? default"));
            Assert.That(historicalBody, Does.Contain(historicalName));
            Assert.That(historicalBody, Does.Not.Contain("hostnames ??="));
            await CompileFlattenRuntimeAsync(null, "Sample.ReorderedFactoryRuntime", []);
        }

        [Test]
        public async Task LegacyHistoricalFactoryPreservesOptionalCollectionPresence([Values] bool dictionary)
        {
            var collection = dictionary ? InputFactory.Dictionary(InputPrimitiveType.String) : InputFactory.Array(InputPrimitiveType.String);
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String), InputFactory.Property("values", collection)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("legacy", $"Unused historical value.", typeof(string), Snippet.Default),
                 new ParameterProvider("name", $"Historical name.", typeof(string), Snippet.Default),
                 new ParameterProvider("values", $"Historical values.", dictionary ? typeof(IDictionary<string, string>) : typeof(IEnumerable<string>), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            Assert.That(factory.Methods.Count(method => method.Signature.Name == "Payload"), Is.EqualTo(2));
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalCollectionFactoryRuntime", [dictionary]);
        }

        [Test]
        public async Task LegacyHistoricalFactoryPreservesNormalizedDirectParameter()
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper, InputFactory.Property("eTag", InputPrimitiveType.String)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("etag", $"Historical ETag.", typeof(string), Snippet.Default),
                 new ParameterProvider("name", $"Historical name.", typeof(string), Snippet.Default),
                 new ParameterProvider("legacy", $"Unused historical value.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalDirectParameterRuntime", []);
        }

        [Test]
        public async Task LegacyHistoricalFactoryPreservesNullableDirectValue()
        {
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("eTag", InputPrimitiveType.Int32, isRequired: true), InputFactory.Property("name", InputPrimitiveType.String)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("etag", $"Historical value.", typeof(int?), Snippet.Default),
                 new ParameterProvider("name", $"Historical name.", typeof(string), Snippet.Default),
                 new ParameterProvider("legacy", $"Unused historical value.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalNullableDirectRuntime", []);
        }

        [Test]
        public async Task LegacyHistoricalNullableFactoryKeepsOmittedCalls([Values] bool historicalOptional)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("value", $"Historical value.", typeof(int?), historicalOptional ? Snippet.Default : null)]);

            factory.ProcessTypeForBackCompatibility();

            var primary = factory.Methods.Single(method => method.Signature.Name == "Payload" &&
                !method.Signature.Parameters.Single().Type.IsNullable);
            Assert.That(primary.Signature.Parameters.Single().DefaultValue is not null, Is.EqualTo(!historicalOptional),
                "A required historical overload cannot compete for omitted arguments to the new primary.");
            Assert.That(primary.BodyStatements!.ToDisplayString(), Does.Not.Contain("value is null"),
                "A historical nullable signature cannot install a null check on the current required value parameter.");
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalNullableFactoryRuntime", [historicalOptional]);
        }

        [Test]
        public void LegacyHistoricalAbstractFactoryUsesDeclaredModelDocumentation()
        {
            var details = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true, doc: "Current leaf documentation.")]);
            var wrapper = InputFactory.Property("properties", details);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var kind = InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true);
            var input = InputFactory.Model("Base", properties: [kind, wrapper], discriminatorProperty: kind);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, details],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.TypeFactory.CreateModelFactory([input]);
            var primary = factory.Methods.Single();
            Assert.That(model.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract), Is.True);
            Assert.That(model.DerivedModels.Single().IsUnknownDiscriminatorModel, Is.True);
            ParameterProvider[] PreviousParameters(CSharpType valueType) =>
            [
                new("kind", $"Stale kind documentation.", typeof(string), Snippet.Default),
                new("value", $"Stale leaf documentation.", valueType, Snippet.Default)
            ];
            SetHistoricalFactory(factory, model, PreviousParameters(typeof(int)));
            var view = factory.LastContractView!;
            view.Update(methods:
            [
                view.Methods.Single(),
                new MethodProvider(new MethodSignature(model.Name, null,
                    MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, model.Type, null,
                    PreviousParameters(typeof(int?))), MethodBodyStatement.Empty, view)
            ]);

            factory.ProcessTypeForBackCompatibility();

            Assert.That(factory.Methods, Has.Count.EqualTo(2));
            Assert.That(factory.Methods, Does.Contain(primary));
            Assert.That(primary.XmlDocs.Summary, Is.Null);
            var restored = factory.Methods.Single(method =>
                !method.Signature.Parameters.Single(parameter => parameter.Name == "value").Type.IsNullable);
            Assert.That(restored.Signature.Parameters.Single(parameter => parameter.Name == "value").Property,
                Is.InstanceOf<FlattenedPropertyProvider>());
            Assert.That(restored.BodyStatements!.ToDisplayString(), Does.Contain("new global::Sample.Models.UnknownBase("));
            Assert.That(restored.XmlDocs.Summary!.Lines.Single().ToString(), Is.EqualTo("Base description"));
            Assert.That(restored.XmlDocs.Parameters.Single(parameter => parameter.Parameter.Name == "value").Lines.Single().ToString(),
                Is.EqualTo("Current leaf documentation."));
        }

        [Test]
        public async Task LegacyHistoricalFactoryUsesSelectedConstructorDefaults([Values] bool optionalConstructor)
        {
            InputModelType Create(string name) => InputFactory.Model(name, properties:
                [InputFactory.Property("name", InputPrimitiveType.String), InputFactory.Property("description", InputPrimitiveType.String)]);
            var models = new[] { Create("Payload"), Create("OptionalPayload") };
            var input = models[optionalConstructor ? 1 : 0];
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => models,
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model, [new ParameterProvider("name", $"Historical name.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(customization, "Sample.HistoricalConstructorRuntime", [optionalConstructor]);
        }

        [Test]
        public async Task LegacyFactoryHistoricalNamesStayWithinWireBranch(
            [Values] bool nested, [Values] bool reverse, [Values] bool publishedNames)
        {
            var first = InputFactory.Model("FirstBranch", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var config = InputFactory.Model("ConfigBranch", properties: [InputFactory.Property("text", InputPrimitiveType.String)]);
            var firstProperty = InputFactory.Property("first", nested ? first : InputPrimitiveType.String);
            var configProperty = InputFactory.Property("config", nested ? config : InputPrimitiveType.String);
            var wrapper = InputFactory.Property("properties", InputFactory.Model("Details", properties:
                reverse ? [configProperty, firstProperty] : [firstProperty, configProperty]));
            foreach (var property in new[] { wrapper, firstProperty, configProperty })
            {
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(property, true);
            }
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var inner = (InputModelType)wrapper.Type;
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => nested ? [input, inner, first, config] : [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (publishedNames)
            {
                var previous = SetHistoricalFlattenContract(model);
                previous.Update(properties:
                    [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(string), "Config", new AutoPropertyBody(true), previous,
                        attributes: [new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression(nested ? "properties.first.value" : "properties.first"))]),
                     new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(string), "Other", new AutoPropertyBody(true), previous,
                        attributes: [new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression(nested ? "properties.config.text" : "properties.config"))])]);
            }
            var leaves = model.Properties.OfType<FlattenedPropertyProvider>().ToArray();
            Assert.That(leaves.Length, Is.EqualTo(2));
            var firstName = leaves.Single(leaf => leaf.Path[1].InputProperty == firstProperty).AsParameter.Name;
            var configName = leaves.Single(leaf => leaf.Path[1].InputProperty == configProperty).AsParameter.Name;
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalBranchRuntime", [nested, firstName, configName]);
        }

        [Test]
        public async Task FlattenReservesSerializerMembers(
            [Values("DeserializePayload", "JsonModelWriteCore", "JsonModelCreateCore", "PersistableModelWriteCore", "PersistableModelCreateCore",
                "Write", "Create", "GetFormatFromOptions", "WriteXml", "XmlModelWriteCore", "ToMultipartFormContent")] string memberName,
            [Values] bool legacy, [Values] bool chained)
        {
            // Core method names would already collide on an unflattened Details type.
            // Restore those names only on the owner's historical projection so this
            // tests collisions introduced by flattening, not invalid source models.
            var historicalAlias = memberName.EndsWith("Core", StringComparison.Ordinal) && memberName != "XmlModelWriteCore";
            var leaf = InputFactory.Property(historicalAlias ? "value" : memberName, InputPrimitiveType.String, isRequired: true, isExactName: !historicalAlias);
            var inner = InputFactory.Model("Details", properties: [leaf]);
            var nested = InputFactory.Property("inner", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, true);
            var middle = InputFactory.Model("Middle", properties: [nested]);
            var wrapper = InputFactory.Property("details", chained ? middle : inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => chained ? [input, middle, inner] : [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            var rejected = memberName.EndsWith("Core", StringComparison.Ordinal) && memberName != "XmlModelWriteCore" || memberName == "DeserializePayload";
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (historicalAlias)
            {
                var previous = SetHistoricalFlattenContract(model);
                previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(string), memberName,
                    new AutoPropertyBody(true), previous, attributes: [new AttributeStatement(typeof(WirePathAttribute),
                        new LiteralExpression(chained ? "details.inner.value" : "details.value"))])]);
            }
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Any(), Is.EqualTo(!rejected));
            var storage = model.Properties.Single(property => property.Name == "Details");
            Assert.That(storage.Modifiers, Is.EqualTo(rejected ? MethodSignatureModifiers.Public : MethodSignatureModifiers.Internal));
            await CompileFlattenRuntimeAsync(null, "Sample.SerializerReservationRuntime", [memberName, chained]);
        }

        [Test]
        public async Task FlattenReservesDynamicSerializerMembers(
            [Values("PropagateGet", "PropagateSet", "TryResolveItemsArray", "ActiveItems")] string memberName,
            [Values] bool dynamicOwner, [Values] bool dynamicChild, [Values] bool legacy)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property(memberName, InputPrimitiveType.String, isRequired: true, isExactName: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var child = InputFactory.Model("Item", isDynamicModel: dynamicChild,
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var input = InputFactory.Model("Payload", isDynamicModel: dynamicOwner,
                properties: [wrapper, InputFactory.Property("items", InputFactory.Array(child))]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, child],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var rejected = dynamicOwner && dynamicChild;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Any(), Is.EqualTo(!rejected));
            await CompileFlattenRuntimeAsync(null, "Sample.SerializerReservationRuntime", [memberName, false],
                runtimeFixture: nameof(FlattenReservesSerializerMembers));
        }

        [Test]
        public async Task SerializerReservationsFollowCanonicalCustomMembers(
            [Values("custom-only", "field", "duplicate", "alias", "last-slot")] string shape)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property(shape == "last-slot" ? "lastItems" : "PropagateGet", InputPrimitiveType.String, isRequired: true, isExactName: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var child = InputFactory.Model("Item", isDynamicModel: true,
                properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var input = InputFactory.Model("Payload", isDynamicModel: true,
                properties: shape == "custom-only" ? [wrapper] : [wrapper, InputFactory.Property("items",
                    shape is "alias" or "last-slot" ? InputPrimitiveType.String : InputFactory.Array(child), isRequired: shape == "last-slot")]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync(shape);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, child],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            // Custom-only type references are resolved from the registered library,
            // just as when the real output library materializes its model providers.
            _ = generator.Object.TypeFactory.CreateModel(child)!.Type;
            var model = (ScmModel)generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Any(), Is.EqualTo(shape is not ("custom-only" or "last-slot")));
            Assert.That(model.HasDynamicProperties, Is.EqualTo(shape == "custom-only"));
            foreach (var constructor in model.Constructors)
            {
                Assert.That(constructor.Signature.Parameters.Select(parameter => parameter.Name).Distinct().Count(),
                    Is.EqualTo(constructor.Signature.Parameters.Count));
            }
            var methodNames = model.SerializationProviders.SelectMany(provider => provider.Methods).Select(method => method.Signature.Name);
            Assert.That(methodNames.Contains("PropagateGet"), Is.EqualTo(shape == "custom-only"));
        }

        [Test]
        public async Task FlattenRetainsMappedWireFields([Values] bool legacy)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("label", InputPrimitiveType.String, isRequired: true), InputFactory.Property("tag", InputPrimitiveType.String)]);
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("details", inner, isRequired: true)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>(), Is.Empty);
            Assert.That(model.Properties.Single().Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
        }

        [Test]
        public async Task FlattenReservesAllCustomMembers([Values("static", "nested")] string shape, [Values] bool legacy)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("details", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync(shape);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>(), Is.Empty);
            Assert.That(model.Properties.Single().Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
        }

        [Test]
        public async Task FlattenAbsentConstructorArgumentsDoNotCreateRequiredWrapper([Values] bool legacy)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            wrapper.Update(isRequiredInConstructor: false);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters, Is.Empty);
            await CompileFlattenRuntimeAsync(null, "Sample.AbsentRequiredWrapperRuntime", []);
        }

        [Test]
        public async Task ExplicitFlattenPreservesDefaultedChildren([Values] bool legacy, [Values] bool explicitFlatten)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("enabled", InputPrimitiveType.Boolean, defaultValue: new InputConstant(false, InputPrimitiveType.Boolean)),
                 InputFactory.Property("count", InputPrimitiveType.Int32, defaultValue: new InputConstant(7, InputPrimitiveType.Int32))]);
            var wrapper = InputFactory.Property("details", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(explicitFlatten ? 2 : 0));
            if (explicitFlatten)
            {
                await CompileFlattenRuntimeAsync(null, "Sample.DefaultedChildrenRuntime", []);
            }
        }

        [Test]
        public void HistoricalGetterOnlyProjectionPreservesExactType([Values] bool explicitFlatten)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", usage: InputModelTypeUsage.Output | InputModelTypeUsage.Json, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner], createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(int),
                explicitFlatten ? "Count" : "DetailsCount", new AutoPropertyBody(false), previous)]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projection.BaselineProperty, Is.SameAs(previous.Properties.Single()));
            Assert.That(projection.Type.IsNullable, Is.False);
            Assert.That(projection.Body.HasSetter, Is.False);
        }

        [Test]
        public void HistoricalGetterOnlyNullableCollectionKeepsPublishedName()
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("items", new InputNullableType(InputFactory.Array(InputPrimitiveType.String)))]);
            var wrapper = InputFactory.Property("details", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(IList<string>), "PublishedItems",
                new AutoPropertyBody(false), previous, attributes: [new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression("details.items"))])]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projection.Name, Is.EqualTo("PublishedItems"));
            Assert.That(projection.BaselineProperty, Is.SameAs(previous.Properties.Single()));
            Assert.That(projection.Body.HasSetter, Is.False);
        }

        [Test]
        public async Task LegacyHistoricalWireAliasUsesExistingConstructorPath([Values] bool chained)
        {
            var inner = InputFactory.Model("Settings", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var leafModel = inner;
            if (chained)
            {
                var middle = InputFactory.Property("middle", inner);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(middle, true);
                inner = InputFactory.Model("Middle", properties: [middle]);
            }
            var wrapper = InputFactory.Property("settings", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => new[] { input, inner, leafModel }.Distinct().ToArray(),
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var constructorCount = model.Constructors.Count;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("legacyValue", $"Legacy value.", typeof(string), Snippet.Default),
                 new ParameterProvider("retired", $"Unrelated historical value.", typeof(int?), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            Assert.That(model.Constructors.Count, Is.EqualTo(constructorCount),
                "A same-type authoritative wire alias should bind the existing path, not add a bridge constructor.");
            await CompileFlattenRuntimeAsync(customization, "Sample.HistoricalWireAliasRuntime", [chained]);
        }

        [Test]
        public async Task LegacyHistoricalAliasRejectsInvalidWirePath([Values("null", "empty", "duplicate")] string shape)
        {
            var (_, model, historical, constructorCount) = await CreateRejectedHistoricalAliasFactoryAsync(shape);
            var alias = model.CustomCodeView!.Properties.Single(property => property.Name == "LegacyValue");
            Assert.That(alias.Attributes.Count(attribute => attribute.Type.Name is "WirePath" or "WirePathAttribute"),
                Is.EqualTo(shape == "duplicate" ? 2 : 1));
            Assert.That(PropertyFlattening.GetHistoricalWirePath(alias), Is.EqualTo(string.Empty));
            Assert.Multiple(() =>
            {
                Assert.That(model.Constructors.Count, Is.EqualTo(constructorCount),
                    "Invalid or duplicate WirePath metadata must not authorize a compatibility bridge.");
                Assert.That(historical.BodyStatements!.ToDisplayString(), Does.Not.Contain("legacyValue"),
                    "A rejected alias must leave its historical input unused.");
                Assert.That(historical.BodyStatements!.ToDisplayString(), Does.Not.Contain("retired"));
            });
        }

        [Test]
        public async Task LegacyHistoricalAliasWithInvalidWirePathDoesNotInvokeSetter([Values("null", "empty", "duplicate")] string shape)
        {
            var (customization, _, _, _) = await CreateRejectedHistoricalAliasFactoryAsync(shape);
            await CompileFlattenRuntimeAsync(customization, "Sample.RejectedHistoricalAliasRuntime", [false],
                method: nameof(LegacyHistoricalAliasRejectsInvalidWirePath));
        }

        [Test]
        public async Task LegacyHistoricalAliasesRejectSharedWireDestination([Values] bool reverse)
        {
            var (_, model, historical, constructorCount) = await CreateRejectedHistoricalAliasFactoryAsync("shared", reverse);
            Assert.That(model.CustomCodeView!.Properties.Where(property => property.Name is "FirstValue" or "SecondValue")
                .Select(PropertyFlattening.GetHistoricalWirePath), Is.EqualTo(new[] { "settings.value", "settings.value" }));
            Assert.Multiple(() =>
            {
                Assert.That(model.Constructors.Count, Is.EqualTo(constructorCount),
                    "Two aliases claiming settings.value must not bypass ambiguous-source rejection through a bridge.");
                var body = historical.BodyStatements!.ToDisplayString();
                Assert.That(body, Does.Not.Contain("firstValue"));
                Assert.That(body, Does.Not.Contain("secondValue"));
                Assert.That(body, Does.Not.Contain("retired"));
            });
        }

        [Test]
        public async Task LegacyHistoricalAliasesSharingWireDestinationDoNotInvokeSetters([Values] bool reverse)
        {
            var (customization, _, _, _) = await CreateRejectedHistoricalAliasFactoryAsync("shared", reverse);
            await CompileFlattenRuntimeAsync(customization, "Sample.RejectedHistoricalAliasRuntime", [true],
                method: nameof(LegacyHistoricalAliasesRejectSharedWireDestination),
                runtimeFixture: nameof(LegacyHistoricalAliasRejectsInvalidWirePath));
        }

        private static async Task<(Compilation Customization, ModelProvider Model, MethodProvider Historical, int ConstructorCount)>
            CreateRejectedHistoricalAliasFactoryAsync(string shape, bool reverse = false)
        {
            var inner = InputFactory.Model("Settings", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("settings", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var fixture = shape == "shared" ? nameof(LegacyHistoricalAliasesRejectSharedWireDestination) : nameof(LegacyHistoricalAliasRejectsInvalidWirePath);
            var customization = await Helpers.GetCompilationFromDirectoryAsync(shape == "shared" ? null : shape, method: fixture);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.CustomCodeView, Is.Not.Null);
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Single().Path.Select(property => property.WireInfo!.SerializedName),
                Is.EqualTo(new[] { "settings", "value" }));
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            _ = factory.Methods;
            var constructorCount = model.Constructors.Count;
            var parameters = shape == "shared"
                ? new ParameterProvider[]
                {
                    new("firstValue", $"First ambiguous historical value.", typeof(string), Snippet.Default),
                    new("secondValue", $"Second ambiguous historical value.", typeof(string), Snippet.Default),
                    new("retired", $"Unused historical value.", typeof(int?), Snippet.Default)
                }
                : [new ParameterProvider("legacyValue", $"Rejected historical URI.", typeof(Uri), Snippet.Default),
                   new ParameterProvider("retired", $"Unused historical value.", typeof(int?), Snippet.Default)];
            SetHistoricalFactory(factory, model, reverse ? parameters.Reverse().ToArray() : parameters);

            factory.ProcessTypeForBackCompatibility();

            var historical = factory.Methods.Single(method => method.Signature.Name == "Payload" &&
                method.Signature.Parameters.Any(parameter => parameter.Name == "retired"));
            return (customization, model, historical, constructorCount);
        }

        [Test]
        public async Task LegacyHistoricalAliasesRejectEquivalentWireDestinations([Values] bool reverse)
        {
            var leaf = InputFactory.Model("Settings", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var middle = InputFactory.Property("middle", leaf);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(middle, true);
            var inner = InputFactory.Model("Middle", properties: [middle]);
            var wrapper = InputFactory.Property("settings", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, leaf],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            _ = factory.Methods;
            var constructorCount = model.Constructors.Count;
            var parameters = new ParameterProvider[]
            {
                new("firstValue", $"Full-path historical value.", typeof(Uri), Snippet.Default),
                new("secondValue", $"Compressed-path historical value.", typeof(Uri), Snippet.Default),
                new("retired", $"Unused historical value.", typeof(int?), Snippet.Default)
            };
            SetHistoricalFactory(factory, model, reverse ? parameters.Reverse().ToArray() : parameters);

            factory.ProcessTypeForBackCompatibility();

            Assert.That(model.Constructors.Count, Is.EqualTo(constructorCount),
                "Full and compressed metadata identify the same destination; neither may win by order.");
            await CompileFlattenRuntimeAsync(customization, "Sample.EquivalentAliasRuntime", [reverse]);
        }

        [Test]
        public async Task LegacyHistoricalReadonlyModelAliasPreservesStorage()
        {
            var error = InputFactory.Model("ErrorContent", properties: [InputFactory.Property("code", InputPrimitiveType.String)]);
            var details = InputFactory.Model("Details", properties: [InputFactory.Property("error", error)]);
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("properties", details)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, details, error],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("legacyError", $"Historically stored readonly value.", typeof(Uri), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(customization, "Sample.ReadonlyCustomConstructorRuntime", []);
        }

        [Test]
        public async Task LegacyHistoricalCanonicalPropertyKeepsValueDespiteOldWirePath()
        {
            var input = InputFactory.Model("Payload", usage: InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("properties", InputFactory.Dictionary(InputPrimitiveType.String), isReadOnly: true)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("retired", $"Retired historical value.", typeof(string), Snippet.Default),
                 new ParameterProvider("properties", $"Existing canonical dictionary.", typeof(IReadOnlyDictionary<string, string>), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            var historical = factory.Methods.Single(method => method.Signature.Parameters.Any(parameter => parameter.Name == "retired"));
            Assert.That(historical.BodyStatements!.ToDisplayString(), Does.Contain("properties"),
                "An obsolete nested WirePath must not suppress the current canonical property's constructor binding.");
            await CompileFlattenRuntimeAsync(customization, "Sample.CanonicalPropertyRuntime", []);
        }

        [Test]
        public async Task LegacyHistoricalAliasDoesNotMutateWholeObject()
        {
            var inner = InputFactory.Model("Settings", properties:
                [InputFactory.Property("value", InputPrimitiveType.String), InputFactory.Property("sibling", InputPrimitiveType.String)]);
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("settings", inner)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            _ = factory.Methods;
            var constructorCount = model.Constructors.Count;
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("settings", $"Caller-owned settings.", generator.Object.TypeFactory.CreateModel(inner)!.Type, Snippet.Default),
                 new ParameterProvider("legacyValue", $"Conflicting historical alias.", typeof(Uri), Snippet.Default),
                 new ParameterProvider("retired", $"Unused historical value.", typeof(int?), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            Assert.That(model.Constructors.Count, Is.EqualTo(constructorCount),
                "A compatibility setter must not overwrite state of a supplied whole-object argument.");
            await CompileFlattenRuntimeAsync(customization, "Sample.WholeObjectAliasRuntime", []);
        }

        [Test]
        public async Task LegacyHistoricalCollectionAliasUsesExistingConstructorPath()
        {
            var (_, model, historical, constructorCount) = await CreateHistoricalCollectionAliasFactoryAsync();
            var alias = model.CustomCodeView!.Properties.Single(property => property.Name == "LegacyValues");
            Assert.That(alias.Type, Is.EqualTo((CSharpType)typeof(IList<string>)));
            Assert.That(PropertyFlattening.GetHistoricalWirePath(alias), Is.EqualTo("settings.items"));
            Assert.That(historical.Signature.Parameters[0].Type, Is.EqualTo((CSharpType)typeof(IEnumerable<string>)));
            Assert.Multiple(() =>
            {
                Assert.That(model.Constructors.Count, Is.EqualTo(constructorCount),
                    "The authoritative collection alias must use the existing wire constructor, not a setter bridge.");
                Assert.That(historical.BodyStatements!.ToDisplayString(), Does.Contain("legacyValues"),
                    "IList<string> metadata must bind the emitted IEnumerable<string> factory input despite its different name.");
                Assert.That(historical.BodyStatements!.ToDisplayString(), Does.Not.Contain("retired"));
            });
        }

        [Test]
        public async Task LegacyHistoricalCollectionAliasPreservesCallerValues()
        {
            var (customization, _, _, _) = await CreateHistoricalCollectionAliasFactoryAsync();
            await CompileFlattenRuntimeAsync(customization, "Sample.HistoricalCollectionAliasRuntime", [],
                method: nameof(LegacyHistoricalCollectionAliasUsesExistingConstructorPath));
        }

        private static async Task<(Compilation Customization, ModelProvider Model, MethodProvider Historical, int ConstructorCount)>
            CreateHistoricalCollectionAliasFactoryAsync()
        {
            var inner = InputFactory.Model("Settings", properties:
                [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var wrapper = InputFactory.Property("settings", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync(method: nameof(LegacyHistoricalCollectionAliasUsesExistingConstructorPath));
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Single().Path.Select(property => property.WireInfo!.SerializedName),
                Is.EqualTo(new[] { "settings", "items" }));
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            _ = factory.Methods;
            var constructorCount = model.Constructors.Count;
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("legacyValues", $"Historical collection.", typeof(IEnumerable<string>), Snippet.Default),
                 new ParameterProvider("retired", $"Unused historical value.", typeof(int?), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            var historical = factory.Methods.Single(method => method.Signature.Name == "Payload" &&
                method.Signature.Parameters.Any(parameter => parameter.Name == "retired"));
            return (customization, model, historical, constructorCount);
        }

        [Test]
        public async Task LegacyHistoricalAliasBridgeSharesSignatureAcrossOverloads([Values] bool nullableValue)
        {
            var inner = InputFactory.Model("Settings", properties:
                [InputFactory.Property("first", InputPrimitiveType.String), InputFactory.Property("second", InputPrimitiveType.String)]);
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("settings", inner), InputFactory.Property("version", InputPrimitiveType.Int32)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync(nullableValue ? "value" : "reference");
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var type = nullableValue ? (CSharpType)typeof(int?) : typeof(Uri);
            SetHistoricalFactory(factory, model, [new ParameterProvider("first", $"First historical value.", type, Snippet.Default)]);
            var previous = factory.LastContractView!;
            previous.Update(methods: [.. previous.Methods, new MethodProvider(new MethodSignature(model.Name, null,
                MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, model.Type, null,
                [new ParameterProvider("version", $"Version.", typeof(int?), Snippet.Default),
                 new ParameterProvider("second", $"Second historical value.", type, Snippet.Default)]), MethodBodyStatement.Empty, previous)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(customization, "Sample.SharedAliasBridgeRuntime", [nullableValue]);
        }

        [Test]
        public async Task LegacyHistoricalFactoryUsesExplicitCustomAlias([Values("uri", "bytes", "readonly")] string shape,
            [Values] bool internalStorage)
        {
            var inner = InputFactory.Model("Settings", access: internalStorage ? "internal" : "public", properties:
                [InputFactory.Property("value", shape == "bytes" ? InputPrimitiveType.Base64 : InputPrimitiveType.String)]);
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("settings", inner)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync(shape);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (internalStorage)
            {
                model.Properties.Single(property => property.Name == "Settings").Update(modifiers: MethodSignatureModifiers.Internal);
            }
            var factory = generator.Object.TypeFactory.CreateModelFactory([input]);
            generator.Object.OutputLibrary.TypeProviders = [.. generator.Object.OutputLibrary.TypeProviders.Where(provider => provider is not ModelFactoryProvider), factory];
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("legacyValue", $"Historical value.", shape == "bytes" ? typeof(byte[]) : typeof(Uri), Snippet.Default)]);
            factory.ProcessTypeForBackCompatibility();
            await CompileFlattenRuntimeAsync(customization, "Sample.HistoricalCustomAliasRuntime", [shape]);
        }

        [Test]
        public async Task LegacyHistoricalFactoryReconstructsUnflattenedModels(
            [Values] bool chained, [Values] bool flattenedOwner)
        {
            var state = InputFactory.StringEnum("RestoreState", [("Locked", "Locked"), ("Enabled", "Enabled")], isExtensible: true);
            var configuration = InputFactory.Model("Configuration", properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var settings = InputFactory.Model("ImmutabilitySettings", properties:
                [InputFactory.Property("state", state), InputFactory.Property("configuration", configuration)]);
            var models = new List<InputModelType> { settings, configuration };
            var nested = settings;
            var wrapperName = "immutabilitySettings";
            var parameterName = "immutabilityState";
            if (chained)
            {
                settings = InputFactory.Model("CrossSubscriptionRestoreSettings", properties: [InputFactory.Property("state", state)]);
                var restore = InputFactory.Property("crossSubscriptionRestoreSettings", settings);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(restore, true);
                nested = InputFactory.Model("FeatureSettings", properties:
                    [restore, InputFactory.Property("otherSetting", InputPrimitiveType.String)]);
                models = [settings, nested];
                wrapperName = "featureSettings";
                parameterName = "crossSubscriptionRestoreState";
            }
            var details = InputFactory.Model("Details", properties:
                [InputFactory.Property(wrapperName, nested), InputFactory.Property("sibling", InputPrimitiveType.String)]);
            var outer = InputFactory.Property("properties", details);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(outer, flattenedOwner);
            var input = InputFactory.Model("Payload", properties: flattenedOwner ? [outer] : details.Properties);
            models.Add(input);
            if (flattenedOwner)
            {
                models.Add(details);
            }
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => models, inputEnums: () => [state],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(false);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.Single(property => property.Name == (chained ? "FeatureSettings" : "ImmutabilitySettings"))
                is FlattenedPropertyProvider, Is.EqualTo(flattenedOwner));
            var enumType = generator.Object.TypeFactory.CreateEnum(state)!.Type.WithNullable(true);
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider(parameterName, $"Historical state.", enumType, Snippet.Default),
                 new ParameterProvider("sibling", $"Historical sibling.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalUnflattenedFactoryRuntime", [chained, flattenedOwner]);
        }

        [Test]
        public void LegacyHistoricalNestedBindingsRejectAmbiguousSources([Values] bool reverse, [Values] bool linked)
        {
            var inner = InputFactory.Model("ImmutabilitySettings", properties: [InputFactory.Property("state", InputPrimitiveType.String)]);
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("immutabilitySettings", inner)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var property = generator.Object.TypeFactory.CreateModel(inner)!.Properties.Single();
            var parameters = new ParameterProvider[]
            {
                new("state", $"Name-only historical value.", typeof(string), Snippet.Default),
                new("immutabilityState", $"Historical value.", typeof(string), Snippet.Default, property: linked ? property : null)
            };
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model, reverse ? parameters.Reverse().ToArray() : parameters);

            factory.ProcessTypeForBackCompatibility();

            var body = factory.Methods.Single(method => method.Signature.Parameters.Count == 2).BodyStatements!.ToDisplayString();
            Assert.That(body, Does.Not.Contain("(state,"));
            Assert.That(body.Contains("immutabilityState", StringComparison.Ordinal), Is.EqualTo(linked));
        }

        [Test]
        public async Task LegacyHistoricalNestedBindingsKeepIndependentWholeObjects()
        {
            var configuration = InputFactory.Model("Configuration", properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var settings = InputFactory.Model("Settings", properties: [InputFactory.Property("configuration", configuration)]);
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("configuration", configuration), InputFactory.Property("settings", settings)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, configuration, settings],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("configuration", $"Direct configuration.", generator.Object.TypeFactory.CreateModel(configuration)!.Type, Snippet.Default),
                 new ParameterProvider("configurationName", $"Nested configuration name.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            var body = factory.Methods.Single(method => method.Signature.Parameters.Count == 2 &&
                method.Signature.Parameters[1].Name == "configurationName").BodyStatements!.ToDisplayString();
            Assert.That(body, Does.Contain("configurationName"));
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalIndependentObjectRuntime", []);
        }

        [Test]
        public async Task LegacyHistoricalNestedCollectionsPreservePresence([Values] bool dictionary, [Values] bool nonNullable)
        {
            var valueType = dictionary ? (InputType)InputFactory.Dictionary(InputPrimitiveType.String) : InputFactory.Array(InputPrimitiveType.String);
            var settings = InputFactory.Model("ArchiveSettings", properties:
                [InputFactory.Property("values", valueType), InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: nonNullable)]);
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("archiveSettings", settings)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, settings],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("archiveValues", $"Historical values.", dictionary ? typeof(IDictionary<string, string>) : typeof(IEnumerable<string>), Snippet.Default),
                 new ParameterProvider("archiveCount", $"Historical count.", nonNullable ? typeof(int) : typeof(int?), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalNestedCollectionRuntime", [dictionary, nonNullable]);
        }

        [Test]
        public void LegacyHistoricalNestedBindingsDoNotGuessDestinations(
            [Values("duplicate", "direct", "incompatible", "whole-object", "cycle")] string shape)
        {
            var settings = InputFactory.Model("ImmutabilitySettings", properties:
                [InputFactory.Property("state", shape == "incompatible" ? InputPrimitiveType.Int32 : InputPrimitiveType.String)]);
            if (shape == "cycle")
            {
                settings.Update(properties: [InputFactory.Property("next", settings)]);
            }
            var properties = new List<InputModelProperty> { InputFactory.Property("immutabilitySettings", settings) };
            if (shape == "duplicate")
            {
                properties.Add(InputFactory.Property("backupSettings", settings));
            }
            if (shape == "direct")
            {
                properties.Add(InputFactory.Property("state", InputPrimitiveType.String));
            }
            var input = InputFactory.Model("Payload", properties: properties);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, settings],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var parameters = new List<ParameterProvider>
            {
                new(shape is "incompatible" or "whole-object" ? "immutabilityState" : "state", $"Historical state.", typeof(string), Snippet.Default)
            };
            if (shape == "whole-object")
            {
                parameters.Add(new("immutabilitySettings", $"Whole object.", generator.Object.TypeFactory.CreateModel(settings)!.Type, Snippet.Default));
            }
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model, parameters);

            factory.ProcessTypeForBackCompatibility();

            var method = factory.Methods.Single(method => method.Signature.Name == model.Name &&
                method.Signature.Parameters.Count == parameters.Count && method.Signature.Parameters.Any(parameter =>
                parameter.Name == parameters[0].Name && parameter.Type.Equals(typeof(string))));
            var body = method.BodyStatements!.ToDisplayString();
            Assert.That(body, Does.Not.Contain("new global::Sample.Models.ImmutabilitySettings("));
            if (shape == "direct")
            {
                Assert.That(body, Does.Contain("state"));
            }
        }

        [Test]
        public async Task LegacyHistoricalFactoryPreservesNestedLeafAlias()
        {
            var subnet = InputFactory.Model("BackendSubnetConfiguration", properties:
                [InputFactory.Property("subnetId", InputPrimitiveType.String, serializedName: "id", doc: "Current subnet identifier.")]);
            var backend = InputFactory.Model("BackendConfiguration", properties: [InputFactory.Property("subnet", subnet)]);
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("backend", backend), InputFactory.Property("description", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, backend, subnet],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Select(property => property.Name),
                Does.Contain("BackendSubnetId"));
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("subnetId", $"Historical wrapper description.", typeof(string), Snippet.Default),
                 new ParameterProvider("description", $"Historical description.", typeof(string), Snippet.Default),
                 new ParameterProvider("legacy", $"Unused historical value.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalLeafAliasRuntime", []);
        }

        [Test]
        public async Task LegacyHistoricalFactoryPreservesMissingCollectionState(
            [Values("flattened", "direct", "inherited", "read-only")] string shape)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String),
                 InputFactory.Property("values", InputFactory.Array(InputPrimitiveType.String), isReadOnly: shape == "read-only")]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = shape == "flattened" ? InputFactory.Model("Payload", properties: [wrapper])
                : shape == "inherited" ? InputFactory.Model("Payload", baseModel: inner, properties: [])
                : InputFactory.Model("Payload", properties: inner.Properties);
            // Product's collection storage is also projected by a containing resource.
            // That existing projection installs its undefined tracking initializer.
            var resourceProperties = InputFactory.Property("properties", input);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(resourceProperties, true);
            var resource = InputFactory.Model("Resource", properties: [resourceProperties]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => shape == "flattened" ? [input, inner]
                : shape == "inherited" ? [input, inner, resource] : shape == "direct" ? [input, resource] : [input],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            if (shape is "direct" or "inherited")
            {
                _ = generator.Object.TypeFactory.CreateModel(resource)!.Properties;
            }
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model, [new ParameterProvider("name", $"Historical name.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalMissingCollectionRuntime", [shape]);
        }

        [Test]
        public void LegacyHistoricalFactoryUsesCurrentDestinationDocumentation([Values] bool flattened, [Values] bool extraParameters)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String, doc: "Current leaf documentation."),
                 InputFactory.Property("newValue", InputPrimitiveType.Int32)]);
            var wrapper = InputFactory.Property("properties", inner, doc: "Wrapper documentation must not replace the leaf.");
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: flattened ? [wrapper] : inner.Properties);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => flattened ? [input, inner] : [input],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var historicalParameters = new List<ParameterProvider> { new("name", $"Stale historical documentation.", typeof(string), Snippet.Default) };
            if (extraParameters)
            {
                historicalParameters.Add(new ParameterProvider("legacy", $"Stale unused input.", typeof(string), Snippet.Default));
                historicalParameters.Add(new ParameterProvider("otherLegacy", $"Stale unused input.", typeof(string), Snippet.Default));
            }
            SetHistoricalFactory(factory, model, historicalParameters);
            var previous = factory.LastContractView!.Methods.Single();
            previous.Update(xmlDocProvider: new XmlDocProvider(new XmlDocSummaryStatement([$"Stale historical summary."]),
                historicalParameters.Select(parameter => new XmlDocParamStatement(parameter)).ToArray()));

            factory.ProcessTypeForBackCompatibility();

            var historical = factory.Methods.Single(method => method.Signature.Name == "Payload" && method.Signature.Parameters.Count == historicalParameters.Count);
            Assert.That(historical.XmlDocs.Summary!.Lines.Single().ToString(), Is.EqualTo("Payload description"));
            Assert.That(historical.XmlDocs.Parameters.Single(parameter => parameter.Parameter.Name == "name").Lines.Single().ToString(),
                Is.EqualTo("Current leaf documentation."));
            Assert.That(historical.XmlDocs.Parameters.Where(parameter => parameter.Parameter.Name != "name")
                .All(parameter => parameter.Lines.All(line => string.IsNullOrEmpty(line.ToString()))), Is.True);
            Assert.That(previous.XmlDocs.Summary!.Lines.Single().ToString(), Is.EqualTo("Stale historical summary."));
            Assert.That(historicalParameters[0].Description.ToString(), Is.EqualTo("Stale historical documentation."));
        }

        [Test]
        public void LegacyHistoricalFactoryDoesNotGuessNestedLeafAlias([Values("duplicate", "direct", "type")] string shape)
        {
            var subnet = InputFactory.Model("BackendSubnetConfiguration", properties: [InputFactory.Property("subnetId", InputPrimitiveType.String)]);
            var backend = InputFactory.Model("BackendConfiguration", properties: [InputFactory.Property("subnet", subnet)]);
            var inner = InputFactory.Model("Details", properties: shape == "duplicate"
                ? [InputFactory.Property("primary", backend), InputFactory.Property("secondary", backend)]
                : [InputFactory.Property("backend", backend)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: shape == "direct"
                ? [InputFactory.Property("subnetId", InputPrimitiveType.String), wrapper] : [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, backend, subnet],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("subnetId", $"Historical value.", shape == "type" ? typeof(Uri) : typeof(string), Snippet.Default),
                 new ParameterProvider("legacy", $"Unused historical value.", typeof(string), Snippet.Default),
                 new ParameterProvider("otherLegacy", $"Unused historical value.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            var historical = factory.Methods.Single(method => method.Signature.Name == "Payload" && method.Signature.Parameters.Count == 3);
            Assert.That(historical.BodyStatements!.ToDisplayString(), Does.Not.Contain("new global::Sample.Models.BackendConfiguration("));
            if (shape == "direct")
            {
                Assert.That(historical.BodyStatements!.ToDisplayString(), Does.Contain("subnetId"));
            }
        }

        [Test]
        public void LegacyFactoryWithoutFlatteningKeepsExistingOutput()
        {
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("tags", InputFactory.Dictionary(InputPrimitiveType.String))]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var method = generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single();
            Assert.That(method.XmlDocs.Summary, Is.Not.Null);
            // Unflattened factories still initialize collections before returning the model.
            Assert.That(method.BodyStatements!.Count(), Is.GreaterThan(1));
        }

        [Test]
        public async Task LegacyFactoryWithoutFlatteningPreservesLegacyArguments([Values] bool legacy)
        {
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("values", InputFactory.Array(InputPrimitiveType.String)),
                 InputFactory.Property("tags", InputFactory.Dictionary(InputPrimitiveType.String))]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var method = factory.Methods.Single();
            Assert.That(method.Signature.Parameters.All(parameter => parameter.Property is not FlattenedPropertyProvider), Is.True);
            Assert.That(method.XmlDocs.Summary, Is.Not.Null);
            var body = method.BodyStatements!.ToDisplayString();
            Assert.That(body, Does.Contain("values ??= new global::Sample.ChangeTrackingList<string>();"));
            Assert.That(body, Does.Contain("tags ??= new global::Sample.ChangeTrackingDictionary<string, string>();"));
            Assert.That(body, legacy
                ? Does.Contain("(values ?? new global::Sample.ChangeTrackingList<string>()).ToList()")
                : Does.Contain("values.ToList()"));
            Assert.That(body, legacy
                ? Does.Contain("tags ?? new global::Sample.ChangeTrackingDictionary<string, string>()")
                : Does.Not.Contain("tags ?? new"));
            Assert.That(body, legacy
                ? Does.Contain("(global::System.Collections.Generic.IDictionary<string, global::System.BinaryData>)default")
                : Does.Contain("additionalBinaryDataProperties: null"));
            await CompileFlattenRuntimeAsync(null, "Sample.UnflattenedFactoryRuntime", []);
        }

        [Test]
        public async Task LegacyFactoryPreservesDefaultEnumDiscriminator([Values] bool isExtensible, [Values] bool isNullable)
        {
            var kind = InputFactory.StringEnum("DiscriminatorKind", [("First", "First"), ("Known", "Known")], access: "internal", isExtensible: isExtensible);
            var input = InputFactory.Model("DiscriminatorModel", properties:
                [InputFactory.Property("kind", isNullable ? new InputNullableType(kind) : kind, isRequired: true, isDiscriminator: true)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input], inputEnums: () => [kind],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var method = factory.Methods.Single(candidate => candidate.Signature.Name == "DiscriminatorModel");
            Assert.That(method.Signature.Parameters.Single().DefaultValue, Is.Not.Null);
            Assert.That(method.BodyStatements!.ToDisplayString(), Does.Contain("kind is null ?"));
            await CompileFlattenRuntimeAsync(null, "Sample.DefaultDiscriminatorRuntime", []);
        }

        [Test]
        public void LegacyFlattenFactoryPreservesNestedPredicateOrder()
        {
            var nested = InputFactory.Model("Nested", properties: [InputFactory.Property("innerValue", InputPrimitiveType.String)]);
            var nestedWrapper = InputFactory.Property("nested", nested);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nestedWrapper, true);
            var details = InputFactory.Model("Details", properties:
                [InputFactory.Property("displayName", InputPrimitiveType.String), nestedWrapper,
                 InputFactory.Property("status", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", details);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, details, nested],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var method = generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single();
            Assert.That(method.BodyStatements!.ToDisplayString(),
                Does.Contain("displayName is null && innerValue is null && status is null ? default"));
        }

        [Test]
        public void LegacyFlattenFactoryRetainsTypedDefaultsAndImports()
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var factory = generator.Object.TypeFactory.CreateModelFactory([input]);
            var code = new TypeProviderWriter(factory).Write().Content;
            Assert.That(code, Does.Contain("using System;"), "The legacy typed binary-data default registers System before simplification.");
            Assert.That(factory.Methods.Single().BodyStatements!.ToDisplayString(), Does.Contain("BinaryData"));
        }

        [Test]
        public void LegacyFlattenFactoryUsesOriginalWrapperPresence()
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var wire = generator.Object.TypeFactory.CreateModel(input)!.Properties.Single(p => p.Name == "Properties");
            wire.Update(type: wire.Type.WithNullable(false), wireInfo: new PropertyWireInformation(
                wire.WireInfo!.SerializationFormat, true, false, false, false, "properties", false, false));
            var method = generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single();
            Assert.That(method.BodyStatements!.ToDisplayString(), Does.Contain("value is null ? default"));
        }

        [Test]
        public void LegacyFlattenFactoryGuardsRequiredTopLevelReferenceWrapper([Values] bool requiredValue)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value",
                requiredValue ? InputPrimitiveType.Int32 : InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var method = generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single();
            Assert.That(method.BodyStatements!.ToDisplayString().Contains("value is null ? default"), Is.EqualTo(!requiredValue));
        }

        [Test]
        public void LegacyFlattenFactoryGuardsOptionalLeavesOfRequiredWrapper([Values] bool nested)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var middle = InputFactory.Model("Middle", properties: [wrapper]);
            var outer = InputFactory.Property("properties", middle, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(outer, true);
            var input = InputFactory.Model("Payload", properties: [outer]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, middle, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var factory = generator.Object.TypeFactory.CreateModelFactory(nested ? [input] : [middle]);
            var code = factory.Methods.Single().BodyStatements!.ToDisplayString();
            Assert.That(code, Does.Contain("value is null ? default : new global::Sample.Models."));
            Assert.That(System.Text.RegularExpressions.Regex.Matches(code, "value is null").Count, Is.EqualTo(1),
                "Only the outer factory wrapper is guarded; legacy recursive construction is unconditional.");
        }

        [Test]
        public async Task LegacyFlattenFactoryPreservesNestedNameResolution([Values] bool contextualNameMatches)
        {
            var leafName = contextualNameMatches ? "vmGalleryApplications" : "galleryApplications";
            var applications = InputFactory.Model("Applications", properties:
                [InputFactory.Property(leafName, InputFactory.Array(InputPrimitiveType.String))]);
            var profile = InputFactory.Model("Profile", properties: [InputFactory.Property("applicationProfile", applications)]);
            var details = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String), InputFactory.Property("vmProfile", profile)]);
            var wrapper = InputFactory.Property("properties", details);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, details, profile, applications],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var method = generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single();
            var code = method.BodyStatements!.ToDisplayString();
            Assert.That(code.Contains("new global::Sample.Models.Profile("), Is.EqualTo(contextualNameMatches));
            Assert.That(code.Contains("vmGalleryApplications is null"), Is.EqualTo(contextualNameMatches));
            Assert.That(method.Signature.Parameters.Any(p => p.Name == "vmGalleryApplications"), Is.True,
                "The historically unused factory parameter is retained, not removed to obtain parity.");
            await CompileFlattenRuntimeAsync(null, "Sample.LegacyFactoryNameResolutionRuntime", [contextualNameMatches]);
        }

        [TestCase("GroupQuotaLimit", false)]
        [TestCase("GroupQuotaLimitProperties", false)]
        [TestCase("JooProperties", true)]
        public void LegacyFlattenFactoryResolvesRealCollectionWireNames(string modelName, bool prediction)
        {
            var usage = prediction ? InputModelTypeUsage.Output | InputModelTypeUsage.Json
                : InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var item = InputFactory.Model("AllocatedToSubscription", properties:
                [InputFactory.Property("subscriptionId", InputPrimitiveType.String)]);
            var leaf = InputFactory.Model(prediction ? "PredictionInput" : "AllocatedQuotaToSubscriptionList", usage: usage,
                properties: [InputFactory.Property(prediction ? "historicalData" : "value",
                    InputFactory.Array(prediction ? InputPrimitiveType.Int64 : item), isReadOnly: true)]);
            var middle = InputFactory.Model("Prediction", usage: usage,
                properties: [InputFactory.Property("input", leaf)]);
            var details = InputFactory.Model(modelName + "Details", usage: usage,
                properties: [InputFactory.Property("name", InputPrimitiveType.String),
                    InputFactory.Property(prediction ? "prediction" : "allocatedToSubscriptions", prediction ? middle : leaf)]);
            var wrapper = InputFactory.Property("properties", details);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model(modelName, usage: usage,
                properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, details, middle, leaf, item],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var method = generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single();
            var name = prediction ? "predictionInputHistoricalData" : "allocatedToSubscriptionsValue";
            Assert.That(method.Signature.Parameters.Any(p => p.Name == name), Is.True,
                string.Join(", ", method.Signature.Parameters.Select(p => p.Name)));
            var code = method.BodyStatements!.ToDisplayString();
            Assert.That(code, Does.Contain(name + " is null ? default : new global::Sample.Models."));
            Assert.That(code, Does.Contain("new global::Sample.Models." + leaf.Name + "((" + name + " ??"));
        }

        [Test]
        public void LegacyFlattenFactoryRetainsLegacyDocumentation([Values] bool legacy)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            var factory = generator.Object.TypeFactory.CreateModelFactory([input]);
            var method = factory.Methods.Single();
            Assert.That(method.XmlDocs.Summary is null, Is.EqualTo(legacy));
            Assert.That(method.XmlDocs.Parameters.Count, Is.EqualTo(method.Signature.Parameters.Count));
        }

        [Test]
        public void LegacyFlattenFactoryRetainsCollectionConstruction([Values] bool dictionary)
        {
            var collection = dictionary ? (InputType)InputFactory.Dictionary(InputPrimitiveType.String) : InputFactory.Array(InputPrimitiveType.String);
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("values", collection)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var method = generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single();
            var parameter = method.Signature.Parameters.Single();
            var returned = method.BodyStatements!.OfType<ExpressionStatement>().Select(p => p.Expression)
                .OfType<KeywordExpression>().Select(p => p.Expression).OfType<NewInstanceExpression>().Single();
            var conditional = (TernaryConditionalExpression)returned.Parameters[0];
            var constructed = (NewInstanceExpression)conditional.Alternative;
            ValueExpression expected = dictionary
                ? new BinaryOperatorExpression("??", parameter,
                    Snippet.New.Instance(parameter.Type.PropertyInitializationType), AddParentheses: false)
                : parameter.NullCoalesce(Snippet.New.Instance(parameter.Type.PropertyInitializationType)).ToList();
            Assert.That(constructed.Parameters[0].ToDisplayString(), Is.EqualTo(expected.ToDisplayString()));
        }

        [Test]
        public void LegacyFlattenRetainsReadOnlyWireAccessor([Values] bool collection, [Values] bool outputOnly)
        {
            var usage = outputOnly ? InputModelTypeUsage.Output | InputModelTypeUsage.Json : InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("value", collection ? InputFactory.Array(InputPrimitiveType.String) : InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner, isReadOnly: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            _ = model.Constructors;
            _ = model.SerializationProviders.SelectMany(p => p.Methods).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(projection.Path[0].Body.HasSetter, Is.False);
                Assert.That(projection.Body.HasSetter, Is.False);
            });
        }

        [Test]
        public void LegacyFlattenCollectionRetainsLegacyGetter([Values] bool requiredWrapper, [Values] bool outputOnly, [Values] bool requiredSibling)
        {
            var usage = outputOnly ? InputModelTypeUsage.Output | InputModelTypeUsage.Json : InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                requiredSibling
                    ? [InputFactory.Property("values", InputFactory.Array(InputPrimitiveType.String), isReadOnly: outputOnly),
                       InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]
                    : [InputFactory.Property("values", InputFactory.Array(InputPrimitiveType.String), isReadOnly: outputOnly)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: requiredWrapper, isReadOnly: outputOnly);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var projection = generator.Object.TypeFactory.CreateModel(input)!.Properties.OfType<FlattenedPropertyProvider>().Single(p => p.Type.IsCollection);
            var writer = new CodeWriter();
            ((MethodPropertyBody)projection.Body).Getter!.Write(writer);
            Assert.Multiple(() =>
            {
                Assert.That(projection.Path[0].FlattenedCollectionIsLazy, Is.Null);
                Assert.That(((AutoPropertyBody)projection.Path[0].Body).InitializationExpression, Is.Null);
                Assert.That(((AutoPropertyBody)projection.Path[^1].Body).InitializationExpression, Is.Not.Null);
                Assert.That(writer.ToString(false), Is.EqualTo(Helpers.GetExpectedFromFile(outputOnly ? "output" : "mutable").Replace("\r\n", "\n")));
            });
        }

        [Test]
        public void LegacyInputFlattenInitializesOptionalCollectionWrapperWithParameterlessConstructor()
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("values", InputFactory.Array(InputPrimitiveType.String))]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var storage = generator.Object.TypeFactory.CreateModel(input)!.Properties.Single(p => p.Name == "Properties");

            Assert.That(((AutoPropertyBody)storage.Body).InitializationExpression!.ToDisplayString(),
                Is.EqualTo("new global::Sample.Models.Details()"));
        }

        [Test]
        public void LegacyInputFlattenRequiredLeafDefersWrapperInitializationToConstructor()
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("values", InputFactory.Array(InputPrimitiveType.String), isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var storage = model.Properties.Single(p => p.Name == "Properties");

            Assert.That(((AutoPropertyBody)storage.Body).InitializationExpression, Is.Null);
            CollectionAssert.AreEqual(new[] { "values" }, model.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Select(p => p.Name));
        }

        [Test]
        public void LegacyFlattenInitializationUsesPublicConstructor([Values] bool chained)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property("other", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var middle = InputFactory.Model("Middle", properties: [wrapper]);
            if (chained)
            {
                wrapper = InputFactory.Property("properties", middle, isRequired: true);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            }
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => chained ? [input, middle, inner] : [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var writer = new CodeWriter();
            model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).BodyStatements!.Write(writer);
            Assert.That(writer.ToString(false), Is.EqualTo(Helpers.GetExpectedFromFile(chained ? "chained" : null).Replace("\r\n", "\n")));
        }

        [Test]
        public void LegacySafeFlattenCountsInheritedProperties()
        {
            var baseModel = InputFactory.Model("BaseDetails", properties:
                [InputFactory.Property("first", InputPrimitiveType.String),
                 InputFactory.Property("second", InputPrimitiveType.String)]);
            var derivedModel = InputFactory.Model("DerivedDetails", baseModel: baseModel, properties:
                [InputFactory.Property("last", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("details", derivedModel);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, baseModel, derivedModel],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>(), Is.Empty);
            Assert.That(model.Properties.Single(p => p.Name == "Details").Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
        }

        [Test]
        public void LegacyExplicitFlattenSupportsEmptyDerivedWrapperAndDurationLeaf()
        {
            var baseModel = InputFactory.Model("BaseDetails", properties:
                [InputFactory.Property("interval", new InputDurationType(DurationKnownEncoding.Iso8601, "duration", "TypeSpec.duration", InputPrimitiveType.String, null))]);
            var derivedModel = InputFactory.Model("DerivedDetails", baseModel: baseModel, properties: []);
            var wrapper = InputFactory.Property("properties", derivedModel);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, baseModel, derivedModel],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var flattened = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(flattened.Name, Is.EqualTo("Interval"));
            Assert.That(flattened.Type, Is.EqualTo(new CSharpType(typeof(TimeSpan?))));
        }

        [Test]
        public async Task LegacySafeFlattenKeepsCustomizedReferenceLeaf([Values] bool customized, [Values] bool derivedReference)
        {
            var reference = InputFactory.Model("Reference", properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var derived = derivedReference ? InputFactory.Model("DerivedReference", baseModel: reference,
                properties: [InputFactory.Property("extra", InputPrimitiveType.String)]) : null;
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("availabilitySet", reference)]);
            var customization = customized ? await Helpers.GetCompilationFromDirectoryAsync() : null;
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => derived is not null ? [input, reference, derived] : [input, reference],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            if (customization is not null)
            {
                generator.SetupProperty(property => property.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            }
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(generator.Object.TypeFactory.CreateModel(reference)!.CustomCodeView is not null, Is.EqualTo(customized));
            var projected = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projected.Name, Is.EqualTo("AvailabilitySetId"));
            Assert.That(projected.Modifiers.HasFlag(MethodSignatureModifiers.Virtual), Is.EqualTo(customized));
        }

        [Test]
        public void LegacyFlattenSupportsOwnerWithAdditionalProperties([Values] bool explicitFlatten, [Values] bool inheritedAdditionalProperties)
        {
            var leaf = InputFactory.Property("id", InputPrimitiveType.String);
            var inner = InputFactory.Model("SubResource", properties: [leaf]);
            var wrapper = InputFactory.Property("proximityPlacementGroup", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var baseModel = inheritedAdditionalProperties
                ? InputFactory.Model("BasePayload", additionalProperties: InputPrimitiveType.Any)
                : null;
            var input = InputFactory.Model("Payload", baseModel: baseModel,
                additionalProperties: inheritedAdditionalProperties ? null : InputPrimitiveType.Any,
                properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => baseModel is not null ? [input, baseModel, inner] : [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            var projected = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projected.Name, Is.EqualTo(explicitFlatten ? "Id" : "ProximityPlacementGroupId"));
        }

        [Test]
        public void LegacyFactoryPreservesSharedSubResourceLeafWhenDerivedFromSameSubResource()
        {
            var subResource = InputFactory.Model("SubResource", properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var inner = InputFactory.Model("NetworkConfigProperties", properties:
                [InputFactory.Property("networkSecurityGroup", subResource),
                 InputFactory.Property("primary", InputPrimitiveType.Boolean)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var config = InputFactory.Model("NetworkConfig", baseModel: subResource,
                properties: [InputFactory.Property("name", InputPrimitiveType.String), wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [config, inner, subResource],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(config)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var method = factory.Methods.Single(m => m.Signature.Name == "NetworkConfig");
            var body = method.BodyStatements!.ToDisplayString();

            Assert.That(body, Does.Contain("networkSecurityGroupId is null ? default : new global::Sample.Models.SubResource(networkSecurityGroupId"));
        }

        [Test]
        public void LegacyExplicitFlattenSupportsUnionLeafAndSafeFlattenSupportsLiteralLeaf()
        {
            var unionType = new InputUnionType("ValueOrExpression", [InputPrimitiveType.String, InputPrimitiveType.Int32]);
            var explicitInner = InputFactory.Model("TypeProperties", properties:
                [InputFactory.Property("endpoint", unionType, isRequired: true)]);
            var explicitWrapper = InputFactory.Property("typeProperties", explicitInner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(explicitWrapper, true);
            var explicitOwner = InputFactory.Model("LinkedService", properties: [explicitWrapper]);

            var literalType = InputFactory.Literal.String("ServiceIdentity");
            var literalInner = InputFactory.Model("AuthData", properties:
                [InputFactory.Property("authType", literalType, isRequired: true)]);
            var literalOwner = InputFactory.Model("KeyConfig", properties:
                [InputFactory.Property("keyAuth", literalInner, isRequired: true)]);

            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [explicitOwner, explicitInner, literalOwner, literalInner],
                inputLiterals: () => [literalType],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);

            var explicitModel = generator.Object.TypeFactory.CreateModel(explicitOwner)!;
            Assert.That(explicitModel.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name),
                Is.EqualTo(new[] { "Endpoint" }));

            var literalModel = generator.Object.TypeFactory.CreateModel(literalOwner)!;
            Assert.That(literalModel.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name),
                Is.EqualTo(new[] { "AuthType" }));
        }

        [Test]
        public void LegacyHistoricalFactoryConvertsDictionaryInterfacesAndMatchesWireName()
        {
            var inner = InputFactory.Model("StreamProperties", properties:
                [InputFactory.Property("value", InputFactory.Dictionary(InputPrimitiveType.String)),
                 InputFactory.Property("ContainerGroupOSType", InputPrimitiveType.String, serializedName: "osType")]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("StreamPayload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("value", $"Values.", typeof(IReadOnlyDictionary<string, string>), Snippet.Default),
                 new ParameterProvider("osType", $"OS type.", typeof(string), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            var historical = factory.Methods.Single(m => m.Signature.Name == "StreamPayload" &&
                m.Signature.Parameters.Any(p => p.Name == "osType"));
            var body = historical.BodyStatements!.ToDisplayString();
            Assert.That(body, Does.Contain("new global::Sample.ChangeTrackingDictionary<string, string>(value ??"));
            Assert.That(body, Does.Contain("osType"));
        }

        [Test]
        public void LegacyHistoricalDateTimePreservesTimestampContractName()
        {
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var inner = InputFactory.Model("EncryptionSetProperties", properties:
                [InputFactory.Property("lastKeyRotationTimestamp", timestamp, isReadOnly: true)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("DiskEncryptionSetData", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            previous.Update(properties:
                [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(DateTimeOffset?), "LastKeyRotationTimestamp",
                    new AutoPropertyBody(false), previous)]);

            var projected = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projected.Name, Is.EqualTo("LastKeyRotationTimestamp"));
        }

        [Test]
        public void LegacyHistoricalFactoryResolvesNestedFieldWhenSiblingObjectIsBound()
        {
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var vmProfile = InputFactory.Model("VmProfile", properties:
                [InputFactory.Property("timeCreated", timestamp, isReadOnly: true)]);
            var props = InputFactory.Model("ScaleSetProperties", properties:
                [InputFactory.Property("virtualMachineProfile", vmProfile),
                 InputFactory.Property("timeCreated", timestamp, isReadOnly: true)]);
            var input = InputFactory.Model("ScaleSetData", properties:
                [InputFactory.Property("properties", props)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, props, vmProfile],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("virtualMachineProfile", $"Profile.", generator.Object.TypeFactory.CreateModel(vmProfile)!.Type, Snippet.Default),
                 new ParameterProvider("timeCreated", $"Time created.", typeof(DateTimeOffset?), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            var historical = factory.Methods.Single(m => m.Signature.Name == "ScaleSetData" && m.Signature.Parameters.Count == 2);
            var body = historical.BodyStatements!.ToDisplayString();
            Assert.That(body, Does.Contain("new global::Sample.Models.ScaleSetProperties(virtualMachineProfile, timeCreated"));
        }

        [Test]
        public void LegacySafeFlattenSupportsEnumValueLeafAndExternalUnionLeaf()
        {
            var enumType = InputFactory.StringEnum("SourceType", [("None", "None")], isExtensible: true);
            var enumValue = InputFactory.EnumMember.String("None", "None", enumType);
            var enumInner = InputFactory.Model("UpdateProperties", properties:
                [InputFactory.Property("source", enumValue)]);
            var unionType = new InputUnionType("ExternalExpr", [InputPrimitiveType.String, InputPrimitiveType.Int32]);
            typeof(InputType).GetProperty(nameof(InputType.External))!.SetValue(unionType,
                new InputExternalTypeMetadata("System.String", null, null));
            var unionInner = InputFactory.Model("PartitionSettings", properties:
                [InputFactory.Property("columnName", unionType)]);
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("update", enumInner), InputFactory.Property("partition", unionInner)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, enumInner, unionInner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            var names = model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name).ToArray();
            Assert.That(names, Does.Contain("UpdateSource"));
            Assert.That(names, Does.Contain("PartitionColumnName"));
        }

        [Test]
        public async Task LegacyExplicitFlattenHonorsCodeGenSuppressAndRetainsUnflattenedCustomWrapperMetadata()
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("displayName", InputPrimitiveType.String, isReadOnly: true),
                 InputFactory.Property("resourceType", InputPrimitiveType.String, isReadOnly: true)]);
            var wrapper = InputFactory.Property("properties", inner, isReadOnly: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("AssociableResource", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            var flattened = model.Properties.OfType<FlattenedPropertyProvider>().ToArray();
            Assert.That(flattened.Select(p => p.Name), Is.EqualTo(new[] { "DisplayName" }));
            var canonicalWrapper = model.CanonicalView.Properties.Single(p => p.Name == "Properties");
            Assert.That(canonicalWrapper.FlattenedProperties.Select(p => p.Name), Is.EqualTo(new[] { "DisplayName", "ResourceType" }));
            Assert.That(PropertyFlattening.UsesLegacyFactory(canonicalWrapper), Is.True);
        }

        [Test]
        public void LegacyBackCompatRestoresConstructorForFlattenedPropertyWithoutBaseline()
        {
            var inner = InputFactory.Model("ServiceProperties", properties:
                [InputFactory.Property("connectionString", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("typeProperties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("LinkedService", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            var previousCtor = new ConstructorProvider(
                new ConstructorSignature(
                    previous.Type,
                    null,
                    MethodSignatureModifiers.Public,
                    [new ParameterProvider("connectionString", FormattableStringHelpers.Empty, typeof(string))]),
                MethodBodyStatement.Empty,
                previous);
            previous.Update(constructors: [previousCtor]);

            model.ProcessTypeForBackCompatibility();

            Assert.That(model.Constructors.Any(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) &&
                c.Signature.Parameters.Select(p => p.Name).SequenceEqual(["connectionString"])), Is.True);
        }

        [Test]
        public void LegacyExplicitFlattenSupportsPublicVirtualLeaf([Values] bool isStatic)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("state", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var innerModel = generator.Object.TypeFactory.CreateModel(inner)!;
            var leaf = innerModel.Properties.Single();
            leaf.Update(modifiers: MethodSignatureModifiers.Public |
                (isStatic ? MethodSignatureModifiers.Static : MethodSignatureModifiers.Virtual));
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Any(), Is.EqualTo(!isStatic));
        }

        [Test]
        public void LegacyFlattenSupportsHttpMetadataOnlyWhenExplicit([Values] bool explicitFlatten)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isReadOnly: true, isHttpMetadata: true)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Any(), Is.EqualTo(explicitFlatten));
        }

        [Test]
        public void LegacyFlattenSupportsOnlyExplicitDiscriminatedWrapper([Values] bool explicitFlatten, [Values] bool literal)
        {
            InputType kindType = literal ? InputFactory.Literal.String("derived") : InputPrimitiveType.String;
            var kind = InputFactory.Property("kind", kindType, isRequired: true, isDiscriminator: true);
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var inner = InputFactory.Model("InsightProperties", properties:
                [kind, InputFactory.Property("createdOn", timestamp)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Insight", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name),
                explicitFlatten ? Is.EqualTo(new[] { "CreatedOn" }) : Is.Empty);
            Assert.That(model.Properties.Single(p => p.Name == "Properties").Modifiers,
                Is.EqualTo(explicitFlatten ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public));
        }

        [Test]
        public async Task LegacyExplicitFlattenSupportsIndependentCustomProperties()
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("name", InputPrimitiveType.String),
                 InputFactory.Property("description", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var flattened = model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name).ToArray();
            Assert.That(flattened, Is.EquivalentTo(new[] { "Name", "Description" }));
        }

        [Test]
        public async Task LegacySafeFlattenCustomConstructorRetainsWrapperSignature()
        {
            var sku = InputFactory.Model("Sku", properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("sku", sku, isRequired: true)]);
            var overloaded = InputFactory.Model("OverloadPayload", properties:
                [InputFactory.Property("sku", sku, isRequired: true)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [input, overloaded, sku],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Single().Name, Is.EqualTo("SkuName"));
            Assert.That(model.Constructors.Where(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)), Is.Empty);
            var overloadedModel = generator.Object.TypeFactory.CreateModel(overloaded)!;
            var constructor = overloadedModel.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(constructor.Signature.Parameters.Single().Property, Is.SameAs(overloadedModel.Properties.Single(p => p.Name == "Sku")));
            Assert.That(constructor.BodyStatements!.ToDisplayString(), Does.Contain("Sku = sku;"));
            await CompileFlattenRuntimeAsync(customization, "Sample.CustomConstructorRuntime", []);
        }

        [Test]
        public async Task LegacyFlattenUnrelatedCustomConstructorKeepsLeafSignature()
        {
            var properties = InputFactory.Model("SnapshotProperties", properties:
                [InputFactory.Property("filters", InputFactory.Array(InputPrimitiveType.String), isRequired: true)]);
            var wrapper = InputFactory.Property("properties", properties, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Snapshot", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = MockHelpers.LoadMockGenerator(
                inputModels: () => [input, properties],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(customization, null));
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Single().Name, Is.EqualTo("Filters"));
            var constructor = model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            CollectionAssert.AreEqual(new[] { "filters" }, constructor.Signature.Parameters.Select(p => p.Name));
        }

        [Test]
        public void LegacyFlattenWithoutRequiredLeavesRetainsAbsentStorage([Values] bool requiredWrapper, [Values] bool collection)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", collection ? InputFactory.Array(InputPrimitiveType.String) : InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: requiredWrapper);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var writer = new CodeWriter();
            model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).BodyStatements!.Write(writer);
            Assert.That(writer.ToString(false).Trim(), Is.Empty);
            Assert.That(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                .BodyStatements!.Count(s => ReferenceEquals(s, MethodBodyStatement.EmptyLine)), Is.EqualTo(requiredWrapper ? 1 : 0),
                "Keep the legacy separator left after removing required wrapper validation.");
        }

        [TestCase("optional-reference", false, false)]
        [TestCase("required-reference", true, false)]
        [TestCase("required-value", true, true)]
        public void LegacySafeFlattenSetterRetainsLegacyImplementation(string shape, bool required, bool valueType)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", valueType ? InputPrimitiveType.Int32 : InputPrimitiveType.String, isRequired: required)]);
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("properties", inner)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var projection = generator.Object.TypeFactory.CreateModel(input)!.Properties.OfType<FlattenedPropertyProvider>().Single();
            var writer = new CodeWriter();
            ((MethodPropertyBody)projection.Body).Setter!.Write(writer);
            Assert.That(writer.ToString(false), Is.EqualTo(Helpers.GetExpectedFromFile(shape).Replace("\r\n", "\n")));
        }

        [Test]
        public void ExplicitFlattenSetterRetainsLegacyImplementation([Values] bool valueType)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", valueType ? InputPrimitiveType.Int32 : InputPrimitiveType.String, isRequired: valueType)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var writer = new CodeWriter();
            ((MethodPropertyBody)projection.Body).Setter!.Write(writer);
            Assert.That(writer.ToString(false), Is.EqualTo(Helpers.GetExpectedFromFile(valueType ? "value" : "reference").Replace("\r\n", "\n")));
        }

        [Test]
        public async Task ExplicitFlattenReferenceNullRetainsLegacyLeafAssignment([Values] bool requiredLeaf, [Values] bool historical)
        {
            var inner = InputFactory.Model("ZooProperties", properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isRequired: requiredLeaf),
                 InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("ZooData", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (historical)
            {
                var previous = SetHistoricalFlattenContract(model);
                previous.Update(properties:
                    [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(string), "Name", new AutoPropertyBody(true), previous),
                     new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(int?), "Count", new AutoPropertyBody(true), previous)]);
            }
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(2));
            await CompileFlattenRuntimeAsync(null, "Sample.LegacyReferenceNullRuntime", []);
        }

        [Test]
        public void OptionalFlattenWithoutInitializationValuesDoesNotAssignNullWrapper([Values] bool explicitFlatten)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(!explicitFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(1));
            var constructor = model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            var writer = new CodeWriter();
            constructor.BodyStatements!.Write(writer);
            Assert.That(writer.ToString(), Does.Not.Contain("Properties = null"));
            Assert.That(writer.ToString(), Does.Not.Contain("Properties = default"));
        }

        [Test]
        public void OutputOnlyFlattenedScalarRetainsGetterOnlyContract([Values] bool explicitFlatten, [Values] bool chained,
            [Values] bool eagerSerialization)
        {
            var inner = InputFactory.Model("WireProperties", properties:
                [InputFactory.Property("value", InputPrimitiveType.String)]);
            var middle = InputFactory.Model("WireMiddle", properties:
                [InputFactory.Property("details", inner)]);
            var wrapper = InputFactory.Property("properties", chained ? middle : inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("WireData", usage: InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, middle, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            if (eagerSerialization)
            {
                generator.Object.AddVisitor(new EagerRecursiveSerializationVisitor(input, inner));
            }
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.Multiple(() =>
            {
                Assert.That(projection.Body.HasSetter, Is.False,
                    "Output-only wrappers cannot export setters merely because their shared inner model supports input.");
                Assert.That(projection.Path[0].WireInfo!.IsReadOnly, Is.False,
                    "Output-only accessor policy is independent of the wire read-only flag.");
                Assert.That(projection.Path[^1].Body.HasSetter, Is.True);
                Assert.That(model.FullConstructor.Signature.Parameters.Any(p => p.Property == projection.Path[0]), Is.True);
            });
        }

        [Test]
        public void FlattenedAccessorsRespectOuterReadOnlyContract(
            [Values] bool readOnlyWrapper, [Values] bool explicitFlatten,
            [Values("scalar", "list", "dictionary")] string shape, [Values] bool chained)
        {
            InputType leafType = shape switch
            {
                "list" => InputFactory.Array(InputPrimitiveType.String),
                "dictionary" => InputFactory.Dictionary(InputPrimitiveType.String),
                _ => InputPrimitiveType.String
            };
            var inner = InputFactory.Model("WireProperties", properties:
                [InputFactory.Property("value", leafType)]);
            var middle = InputFactory.Model("WireMiddle", properties:
                [InputFactory.Property("details", inner)]);
            var wrapper = InputFactory.Property("properties", chained ? middle : inner, isReadOnly: readOnlyWrapper);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("WireData", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, middle, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.Multiple(() =>
            {
                Assert.That(projection.Body.HasSetter, Is.EqualTo(!readOnlyWrapper && shape == "scalar"),
                    "A mutable leaf cannot grant a setter through a read-only wrapper; collections retain their mutable getter.");
                Assert.That(projection.Type.IsCollection, Is.EqualTo(shape != "scalar"));
                Assert.That(projection.Path.Count, Is.EqualTo(chained ? 3 : 2));
                Assert.That(projection.Path[0].WireInfo!.IsReadOnly, Is.EqualTo(readOnlyWrapper));
                Assert.That(projection.Path[^1].WireInfo!.IsReadOnly, Is.False);
                Assert.That(model.FullConstructor.Signature.Parameters.Any(p => p.Property == projection.Path[0]), Is.True,
                    "Read-only API projections must retain the original deserialization storage.");
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RecursiveFlattenWithEagerSerializationRetainsModelValuedBoundary(bool nestedFirst)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var properties = InputFactory.Model("FooProperties", usage: usage);
            var nested = InputFactory.Model("NestedFooModel", usage: usage,
                properties: [InputFactory.Property("properties", properties, isRequired: true)]);
            properties.Update(properties: [InputFactory.Property("name", InputPrimitiveType.String),
                InputFactory.Property("nestedProperty", nested, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", properties);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var parent = InputFactory.Model("Resource", usage: usage,
                properties: [InputFactory.Property("id", InputPrimitiveType.String)]);
            var input = InputFactory.Model("FooData", usage: usage, baseModel: parent, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, parent, properties, nested],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            generator.Object.AddVisitor(new EagerRecursiveSerializationVisitor(properties, nested));
            generator.Object.TypeFactory.CreateModel(nestedFirst ? nested : input);
            var owner = generator.Object.TypeFactory.CreateModel(input)!;
            var inner = generator.Object.TypeFactory.CreateModel(properties)!;
            Assert.That(inner.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name),
                Does.Contain("NestedPropertyProperties"));
            var projection = owner.Properties.OfType<FlattenedPropertyProvider>().Single(p => p.Name == "NestedPropertyProperties");
            Assert.That(projection.Path.Select(p => p.WireInfo!.SerializedName),
                Is.EqualTo(new[] { "properties", "nestedProperty", "properties" }));
            Assert.That(projection.Type.Equals(inner.Type, ignoreNullable: true), Is.True);
            Assert.That(owner.Properties.Single(p => p.Name == "Properties").Modifiers, Is.EqualTo(MethodSignatureModifiers.Internal));
            Assert.That(inner.Properties.Single(p => p.Name == "NestedProperty").Modifiers, Is.EqualTo(MethodSignatureModifiers.Internal));
            Assert.That(generator.Object.TypeFactory.CreateModel(nested)!.Properties.Single(p => p.Name == "Properties").WireInfo, Is.Not.Null);
            Assert.DoesNotThrow(() => _ = owner.FullConstructor);
            await CompileFlattenRuntimeAsync(null, "Sample.RecursiveEagerRuntime", []);
        }

        private sealed class RecursiveReadOnlyModelProvider(InputModelType model) : ScmModel(model)
        {
            protected override bool SupportsReadOnlyPropertyFlattening => true;
        }

        private sealed class ResourceDataReadOnlyModelProvider(InputModelType model) : ScmModel(model)
        {
            protected override bool SupportsReadOnlyPropertyFlattening => true;

            protected override string BuildName() => $"{base.BuildName()}Data";
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ExplicitMarkedCyclesRetainWireStorage(bool readOnlyProjections, bool mutual)
        {
            var inner = InputFactory.Model("CycleProperties");
            var other = mutual ? InputFactory.Model("OtherProperties") : inner;
            var next = InputFactory.Property("next", other, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(next, true);
            inner.Update(properties: [next]);
            if (mutual)
            {
                var back = InputFactory.Property("back", inner, isRequired: true);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(back, true);
                other.Update(properties: [back]);
            }
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CyclePayload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => mutual ? [input, inner, other] : [input, inner],
                createModelCore: model => readOnlyProjections ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            var storage = model.Properties.Single();
            Assert.AreEqual(MethodSignatureModifiers.Public, storage.Modifiers);
            Assert.AreEqual("properties", storage.WireInfo!.SerializedName);
            Assert.That(model.FullConstructor.Signature.Parameters.Any(p => p.Property == storage), Is.True);
        }

        [Test]
        public void EagerRecursiveDynamicModelsRetainPatchPropagators([Values] bool nestedFirst)
        {
            var properties = InputFactory.Model("FooProperties", isDynamicModel: true);
            var nested = InputFactory.Model("NestedFooModel", isDynamicModel: true,
                properties: [InputFactory.Property("properties", properties, isRequired: true)]);
            properties.Update(properties: [InputFactory.Property("name", InputPrimitiveType.String),
                InputFactory.Property("nested", nested, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", properties);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, properties, nested],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            generator.Object.AddVisitor(new EagerRecursiveSerializationVisitor(properties, nested));
            generator.Object.TypeFactory.CreateModel(nestedFirst ? nested : input);
            var model = (ScmModel)generator.Object.TypeFactory.CreateModel(nested)!;
            Assert.That(model.HasDynamicProperties, Is.True);
            var serialization = model.SerializationProviders.SelectMany(p => p.Methods).Select(p => p.Signature.Name).ToArray();
            Assert.That(serialization, Does.Contain("PropagateGet"));
            Assert.That(serialization, Does.Contain("PropagateSet"));
            foreach (var constructor in model.Constructors)
            {
                var writer = new CodeWriter();
                constructor.BodyStatements!.Write(writer);
                Assert.That(writer.ToString(false), Does.Contain("SetPropagators"));
            }
        }

        private sealed class EagerRecursiveSerializationVisitor(InputModelType properties, InputModelType nested) : ScmLibraryVisitor
        {
            protected internal override ModelProvider? PreVisitModel(InputModelType model, ModelProvider? type)
            {
                if (type != null && (model == properties || model == nested))
                {
                    // A JSON converter visitor builds serialization during model
                    // creation, before the enclosing resource's properties have completed.
                    _ = type.SerializationProviders;
                }
                return type;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExplicitRequiredResponseLeafIsNotAnInitializationArgument(bool requiredWrapper)
        {
            var inner = InputFactory.Model("ResponseProperties", properties:
                [InputFactory.Property("status", InputPrimitiveType.String, isRequired: true, isReadOnly: true),
                 InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: requiredWrapper);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("ResponsePayload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name), Is.EquivalentTo(new[] { "Status", "Name" }));
            Assert.That(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                .Signature.Parameters.Select(p => p.Name), Is.EqualTo(requiredWrapper ? new[] { "name" } : Array.Empty<string>()));
            Assert.That(model.FullConstructor.Signature.Parameters.Any(p => p.Name == "properties"), Is.True);
            Assert.That(inner.Properties.Single(p => p.Name == "status").IsRequired, Is.True);
        }

        [Test]
        public async Task ExplicitFlattenInheritedPatchPropertiesCompilesAndPreservesWireState()
        {
            var nested = InputFactory.Model("NestedConfig", properties:
                [InputFactory.Property("innerValue", InputPrimitiveType.String), InputFactory.Property("innerFlag", InputPrimitiveType.Boolean)]);
            var nestedWrapper = InputFactory.Property("nestedConfig", nested);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nestedWrapper, true);
            var parent = InputFactory.Model("BaseProperties", properties:
                [InputFactory.Property("displayName", InputPrimitiveType.String), nestedWrapper, InputFactory.Property("status", InputPrimitiveType.String, isReadOnly: true)]);
            var inner = InputFactory.Model("UpdateProperties", baseModel: parent, properties:
                [InputFactory.Property("updateOnlyValue", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("ResourcePatch", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, parent, nested]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name), Does.Contain("DisplayName"));
            Assert.That(generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single().Signature.Parameters.Select(p => p.Name),
                Is.EqualTo(new[] { "displayName", "status", "innerValue", "innerFlag", "updateOnlyValue" }),
                "Flattened factory parameters retain base-before-derived wire declaration order.");
            await CompileFlattenRuntimeAsync(null, "Sample.InheritedPatchRuntime", []);
        }

        [Test]
        public void ExplicitInheritedLeavesPreserveIndependentConstructorAndFactoryOrder()
        {
            var parent = InputFactory.Model("QuotaBase", properties:
                [InputFactory.Property("label", InputPrimitiveType.String, isRequired: true)]);
            var inner = InputFactory.Model("QuotaDetails", baseModel: parent, properties:
                [InputFactory.Property("items", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("Quota", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, parent]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                .Signature.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "items", "label" }));
            Assert.That(generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single().Signature.Parameters.Select(p => p.Name),
                Is.EqualTo(new[] { "label", "items" }));
        }

        [Test]
        public void ExplicitThreeLevelInheritancePreservesConstructorAndFactoryOrder()
        {
            // The BarSettings TypeSpec graph has a required explicit wrapper over
            // three inheritance levels, with scalar, list, and dictionary leaves.
            var deepest = InputFactory.Model("DeepQuotaProperties", properties:
                [InputFactory.Property("innerProp1", InputPrimitiveType.Int32),
                 InputFactory.Property("innerProp2", InputPrimitiveType.String, isRequired: true)]);
            var middle = InputFactory.Model("MiddleQuotaProperties", baseModel: deepest, properties:
                [InputFactory.Property("middleProp1", InputPrimitiveType.Int32, isRequired: true),
                 InputFactory.Property("middleProp2", new InputDictionaryType("dictionary", InputPrimitiveType.String, InputPrimitiveType.String), isRequired: true)]);
            var inner = InputFactory.Model("NestedQuotaProperties", baseModel: middle, properties:
                [InputFactory.Property("prop1", InputFactory.Array(InputPrimitiveType.String), isRequired: true),
                 InputFactory.Property("prop2", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("flattenedNestedProperty", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("ThreeLevelQuota", properties:
                [InputFactory.Property("propertyLeft", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property("anotherPropertyLeft", InputPrimitiveType.String, isRequired: true), wrapper,
                 InputFactory.Property("discriminatorProperty", InputPrimitiveType.String, isRequired: true)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, middle, deepest],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(6));
            var parameters = model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters;
            Assert.That(parameters.Select(p => p.Name), Is.EqualTo(new[]
                { "propertyLeft", "anotherPropertyLeft", "innerProp2", "middleProp1", "middleProp2", "prop1", "prop2", "discriminatorProperty" }));
            Assert.That(parameters.Select(p => p.Type), Is.EqualTo(new CSharpType[]
                { typeof(string), typeof(string), typeof(string), typeof(int), typeof(IDictionary<string, string>), typeof(IEnumerable<string>), typeof(int), typeof(string) }));
            Assert.That(generator.Object.TypeFactory.CreateModelFactory([input]).Methods.Single().Signature.Parameters.Select(p => p.Name),
                Is.EqualTo(new[] { "propertyLeft", "anotherPropertyLeft", "innerProp1", "innerProp2", "middleProp1", "middleProp2", "prop1", "prop2", "discriminatorProperty" }));
        }

        [Test]
        public async Task ExplicitFlattenAllowsNonWireForwardingMethodOnly([Values] bool safeFlatten,
            [Values("independent", "collision", "case-distinct")] string shape)
        {
            var inner = InputFactory.Model("ForwardingProperties", properties:
                [InputFactory.Property(shape == "independent" ? "displayName" : "name", InputPrimitiveType.String, isExactName: shape == "case-distinct")]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("ForwardingPatch", properties: [wrapper, InputFactory.Property("id", InputPrimitiveType.String),
                .. shape == "independent" ? Array.Empty<InputModelProperty>() : [InputFactory.Property("displayName", InputPrimitiveType.String)]]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner], compilation: () => Task.FromResult(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (safeFlatten || shape == "collision")
            {
                Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            }
            else
            {
                Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name), Does.Contain(shape == "case-distinct" ? "name" : "DisplayName"));
            }
            if (!safeFlatten)
            {
                await CompileFlattenRuntimeAsync(customization, "Sample.ForwardingPatchRuntime", []);
            }
        }

        [TestCase("Forwarding", true)]
        [TestCase("BlockBody", false)]
        [TestCase("StaticMethod", false)]
        [TestCase("NonVoidMethod", false)]
        [TestCase("MemberArgument", false)]
        [TestCase("OtherTarget", false)]
        public async Task ExplicitFlattenChecksCustomForwardingSource(string shape, bool supported)
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("details", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model(shape, properties: [wrapper, InputFactory.Property("id", InputPrimitiveType.String)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner], compilation: () => Task.FromResult(customization));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(supported ? 1 : 0));
            Assert.That(model.Properties.Single(property => property.Name == "Details").Modifiers,
                Is.EqualTo(supported ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public));
        }

        [Test]
        public void ExplicitFlattenCommitsNameReservationsSequentially([Values] bool reverse)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var first = InputFactory.Model("FirstDetails", usage: usage,
                properties: [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var second = InputFactory.Model("SecondDetails", usage: usage,
                properties: [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var firstWrapper = InputFactory.Property("first", first);
            var secondWrapper = InputFactory.Property("second", second);
            foreach (var wrapper in new[] { firstWrapper, secondWrapper })
            {
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            }
            var input = InputFactory.Model("Payload", usage: usage,
                properties: reverse ? [secondWrapper, firstWrapper] : [firstWrapper, secondWrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, first, second]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var accepted = model.Properties.Single(property => property.Name == (reverse ? "Second" : "First"));
            var rejected = model.Properties.Single(property => property.Name == (reverse ? "First" : "Second"));

            Assert.AreSame(accepted, projection.Path[0]);
            Assert.That(accepted.Modifiers, Is.EqualTo(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(accepted.FlattenedCollectionIsLazy);
            Assert.That(rejected.Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
            Assert.IsEmpty(rejected.FlattenedProperties);
            Assert.IsNull(rejected.FlattenedCollectionIsLazy);
            Assert.IsNull(rejected.FlattenedCollectionLazyInstance);
            CollectionAssert.AreEqual(reverse ? new[] { "Second", "First", "Items" } : new[] { "First", "Second", "Items" },
                model.Properties.Select(property => property.Name));
        }

        [Test]
        public async Task ExplicitFlattenReservesLazyFieldsAndLaterProjectionNames([Values] bool aliasFirst,
            [Values] bool targetsFirstWrapper, [Values("IsLazy", "LazyInstance")] string stateSuffix)
        {
            const InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var alias = "_" + (targetsFirstWrapper ? "first" : "third") + stateSuffix;
            var first = InputFactory.Model("FirstDetails", usage: usage,
                properties: [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String))]);
            var second = InputFactory.Model("SecondDetails", usage: usage,
                properties: [InputFactory.Property(alias, InputPrimitiveType.String, serializedName: "value", isExactName: true)]);
            var third = InputFactory.Model("ThirdDetails", usage: usage,
                properties: [InputFactory.Property("otherItems", InputFactory.Array(InputPrimitiveType.String))]);
            var firstWrapper = InputFactory.Property("first", first);
            var secondWrapper = InputFactory.Property("second", second);
            var thirdWrapper = InputFactory.Property("third", third);
            foreach (var wrapper in new[] { firstWrapper, secondWrapper, thirdWrapper })
            {
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            }
            var input = InputFactory.Model("Payload", usage: usage,
                properties: aliasFirst ? [secondWrapper, firstWrapper, thirdWrapper] : [firstWrapper, secondWrapper, thirdWrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, first, second, third]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projections = model.Properties.OfType<FlattenedPropertyProvider>().ToArray();
            var secondProjected = aliasFirst || !targetsFirstWrapper;

            Assert.That(projections.Length, Is.EqualTo(secondProjected ? 3 : 2));
            Assert.That(model.Fields.Select(field => field.Name).Intersect(model.CanonicalView.Properties.Select(property => property.Name)), Is.Empty,
                "A lazy-state field and a public projection must never emit the same member name.");
            Assert.That(model.Fields.Select(field => field.Name).Distinct().Count(), Is.EqualTo(model.Fields.Count));
            var target = model.Properties.Single(property => property.Name == (targetsFirstWrapper ? "First" : "Third"));
            var state = stateSuffix == "IsLazy" ? target.FlattenedCollectionIsLazy : target.FlattenedCollectionLazyInstance;
            Assert.That(state!.Name, Is.EqualTo(alias + (secondProjected ? "1" : "")));
            var secondStorage = model.Properties.Single(property => property.Name == "Second");
            Assert.That(secondStorage.Modifiers, Is.EqualTo(secondProjected ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public));
            if (!secondProjected)
            {
                Assert.That(secondStorage.FlattenedProperties, Is.Empty);
                Assert.That(secondStorage.FlattenedCollectionIsLazy, Is.Null);
                Assert.That(secondStorage.FlattenedCollectionLazyInstance, Is.Null);
            }
            await CompileFlattenRuntimeAsync(null, "Sample.SequentialLazyNamesRuntime", [alias, secondProjected]);
        }

        [Test]
        public void FlattenRestoresBuildStateAfterPolicyFailure()
        {
            var inner = InputFactory.Model("Details", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var source = InputFactory.Property("details", inner);
            var input = InputFactory.Model("Payload", properties: [source]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var wrapper = generator.Object.TypeFactory.CreateProperty(source, model)!;
            Assert.Throws<InvalidOperationException>(() => PropertyFlattening.Apply(model, [wrapper], _ =>
            {
                Assert.IsTrue(model.IsBuildingFlattenedProperties);
                throw new InvalidOperationException("Policy failure");
            }));
            Assert.IsFalse(model.IsBuildingFlattenedProperties);
            Assert.That(wrapper.Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
            Assert.IsEmpty(wrapper.FlattenedProperties);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ExplicitMultiFlattenInheritedOptionalWrapperPreservesSiblings(bool dynamicWrapper)
        {
            var inner = InputFactory.Model("MultiDetails", isDynamicModel: dynamicWrapper, properties:
                [InputFactory.Property("channel", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true),
                 InputFactory.Property("disabled", InputPrimitiveType.Boolean)]);
            var parent = InputFactory.Model("ResourceBase", properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("MultiPayload", baseModel: parent, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, parent, inner]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.AreEqual(MethodSignatureModifiers.Internal, model.Properties.Single(p => p.Name == "Properties").Modifiers);
            CollectionAssert.AreEquivalent(new[] { "Channel", "Count", "Disabled" },
                model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name));
            await CompileFlattenRuntimeAsync(null, "Sample.MultiFlattenRuntime", []);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task DynamicScalarFlattenPreservesPatchGraph(bool dynamicOwner, bool inherited)
        {
            var inner = InputFactory.Model("DynamicDetails", isDynamicModel: true, properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var baseModel = inherited ? InputFactory.Model("DynamicBase", isDynamicModel: true, properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]) : null;
            var input = InputFactory.Model("DynamicPayload", isDynamicModel: dynamicOwner, baseModel: baseModel, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => baseModel == null ? [input, inner] : [input, inner, baseModel]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            CollectionAssert.AreEqual(new[] { "Details", "Value" }, projection.Path.Select(p => p.Name));
            Assert.IsNull(projection.WireInfo);
            Assert.AreEqual(dynamicOwner && !inherited ? 1 : 0, model.Properties.Count(p => p.Name == "Patch"));
            await CompileFlattenRuntimeAsync(null, "Sample.DynamicFlattenRuntime", [dynamicOwner, inherited]);
        }

        [Test]
        public async Task HistoricalBidirectionalCollectionSetterPreservesWireState()
        {
            var inner = InputFactory.Model("CollectionProperties", properties:
                [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String), isRequired: true)]);
            var middle = InputFactory.Model("CollectionMiddle", properties: [InputFactory.Property("details", inner)]);
            var wrapper = InputFactory.Property("collectionProperties", middle);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CollectionContent", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, middle, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(IList<string>),
                "DetailsItems", new AutoPropertyBody(true), previous)]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual("DetailsItems", projection.Name);
            Assert.IsTrue(projection.Body.HasSetter);
            var middleModel = generator.Object.TypeFactory.CreateModel(middle)!;
            Assert.AreEqual(0, middleModel.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Count);
            Assert.That(new TypeProviderWriter(model).Write().Content, Does.Contain("CollectionProperties = new global::Sample.Models.CollectionMiddle()"));
            var storage = generator.Object.TypeFactory.CreateModel(inner)!.Properties.Single();
            Assert.IsFalse(storage.WireInfo!.IsReadOnly);
            Assert.AreEqual(MethodSignatureModifiers.Internal, ((AutoPropertyBody)storage.Body).SetterModifiers);
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalBidirectionalRuntime", []);
        }

        [Test]
        public async Task ObsoleteModeledStorageRemainsInWireConstructor([Values] bool multipleLeaves)
        {
            var inner = InputFactory.Model("Step", properties:
                [InputFactory.Property("oldPropertyName", InputPrimitiveType.Int64, isRequired: true),
                 InputFactory.Property("size", InputPrimitiveType.Int64),
                 .. multipleLeaves ? new[] { InputFactory.Property("other", InputPrimitiveType.String) } : []]);
            var wrapper = InputFactory.Property("progress", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("ProgressModel", properties: [wrapper]);
            var directory = Path.Combine(Helpers.GetAssetFileOrDirectoryPath(false), "Custom");
            var customization = await Helpers.GetCompilationFromDirectoriesAsync([directory], Path.Combine(directory, "Generated"));
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner], compilation: () => Task.FromResult(customization));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projections = model.Properties.OfType<FlattenedPropertyProvider>().ToArray();
            Assert.AreEqual(multipleLeaves ? 2 : 1, projections.Length);
            Assert.IsFalse(projections.Any(p => p.Name == "OldPropertyName"));
            var wire = generator.Object.TypeFactory.CreateModel(inner)!;
            Assert.IsTrue(wire.FullConstructor.Signature.Parameters.Any(p => p.Property?.Name == "OldPropertyName"));
            await CompileFlattenRuntimeAsync(customization, "Sample.ObsoleteWireRuntime", [multipleLeaves]);
        }

        [Test]
        public async Task OptionalCollectionPathsPreserveWireStates([Values] bool safeFlatten, [Values] bool dictionary,
            [Values] bool requiredOuter, [Values] bool chained)
        {
            const InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            InputType items = dictionary ? new InputDictionaryType("dictionary", InputPrimitiveType.String, InputPrimitiveType.String)
                : InputFactory.Array(InputPrimitiveType.String);
            var inner = InputFactory.Model("CollectionProperties", usage: usage, properties: [InputFactory.Property("items", items)]);
            var models = new List<InputModelType> { inner };
            if (chained)
            {
                var nested = InputFactory.Property("details", inner);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, !safeFlatten);
                inner = InputFactory.Model("CollectionMiddle", usage: usage, properties: [nested]);
                models.Add(inner);
            }
            var wrapper = InputFactory.Property("collectionProperties", inner, isRequired: requiredOuter);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CollectionContent", usage: usage, properties: [wrapper]);
            models.Add(input);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => models);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.IsFalse(projection.Body.HasSetter);
            Assert.IsNull(projection.WireInfo);
            Assert.AreEqual(requiredOuter, ((AutoPropertyBody)projection.Path[0].Body).InitializationExpression != null);
            foreach (var field in projection.Path.SelectMany(property =>
                new[] { property.FlattenedCollectionIsLazy, property.FlattenedCollectionLazyInstance })
                .Where(field => field != null).Cast<FieldProvider>())
            {
                Assert.That(field.EnclosingType.Fields, Has.Some.SameAs(field));
                if (!ReferenceEquals(field.EnclosingType, model))
                {
                    Assert.That(model.Fields, Has.None.SameAs(field));
                }
            }
            await CompileFlattenRuntimeAsync(null, "Sample.OptionalCollectionRuntime", [dictionary, requiredOuter, chained]);
        }

        [Test]
        public async Task DynamicDerivedSerializationPreservesInheritedLazyCollection([Values] bool safeFlatten,
            [Values] bool dictionary, [Values] bool customized, [Values] bool descendantShadow)
        {
            const InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("LazyDetails", usage: usage, properties:
                [InputFactory.Property("items", dictionary ? InputFactory.Dictionary(InputPrimitiveType.String) : InputFactory.Array(InputPrimitiveType.String))]);
            var wrapper = InputFactory.Property("collectionProperties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var parent = InputFactory.Model("LazyBase", usage: usage, properties: [wrapper]);
            var input = InputFactory.Model("LazyDerived", usage: usage, isDynamicModel: true, baseModel: parent,
                properties: [InputFactory.Property("name", InputPrimitiveType.String),
                    .. descendantShadow ? new[] {
                        InputFactory.Property("_collectionPropertiesIsLazy", InputPrimitiveType.String, serializedName: "_collectionPropertiesIsLazy", isExactName: true),
                        InputFactory.Property("_collectionPropertiesLazyInstance", InputPrimitiveType.String, serializedName: "_collectionPropertiesLazyInstance", isExactName: true) } : []]);
            var customization = customized ? await Helpers.GetCompilationFromDirectoryAsync() : null;
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [parent, input, inner],
                compilation: customization == null ? null : () => Task.FromResult<Compilation>(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var baseModel = generator.Object.TypeFactory.CreateModel(parent)!;
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = baseModel.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projection.Path[0].FlattenedCollectionIsLazy, Is.Not.Null);
            var suffix = customized ? "4" : descendantShadow ? "1" : "";
            Assert.That(projection.Path[0].FlattenedCollectionIsLazy!.Name, Is.EqualTo("_collectionPropertiesIsLazy" + suffix));
            Assert.That(projection.Path[0].FlattenedCollectionLazyInstance!.Name, Is.EqualTo("_collectionPropertiesLazyInstance" + suffix));
            Assert.That(baseModel.CanonicalView.Properties.Single(p => p.WireInfo?.SerializedName == "collectionProperties"),
                Is.SameAs(projection.Path[0]));
            Assert.That(model.Properties.All(p => p.Name != projection.Path[0].Name), Is.True,
                "The wire wrapper belongs to the non-dynamic base, not the serializing derived model.");
            if (customized)
            {
                Assert.That(baseModel.CustomCodeView, Is.Not.Null);
                Assert.That(baseModel.CanonicalView.Properties.Single(p => p.Name == "Helper").WireInfo, Is.Null);
            }
            await CompileFlattenRuntimeAsync(customization, "Sample.InheritedLazyCollectionRuntime", [projection.Name, dictionary]);
        }

        [Test]
        public async Task HistoricalCollectionSetterPreservesCallerValues([Values] bool safeFlatten, [Values] bool dictionary,
            [Values] bool chained, [Values] bool nullableLeaf)
        {
            const InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            InputType items = dictionary ? new InputDictionaryType("dictionary", InputPrimitiveType.String, InputPrimitiveType.String)
                : InputFactory.Array(InputPrimitiveType.String);
            var inner = InputFactory.Model("CollectionProperties", usage: usage, properties:
                [InputFactory.Property("items", nullableLeaf ? new InputNullableType(items) : items, isRequired: !nullableLeaf)]);
            var models = new List<InputModelType> { inner };
            if (chained)
            {
                var nested = InputFactory.Property("details", inner);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, !safeFlatten);
                inner = InputFactory.Model("CollectionMiddle", usage: usage, properties: [nested]);
                models.Add(inner);
            }
            var wrapper = InputFactory.Property("collectionProperties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CollectionContent", usage: usage, properties: [wrapper]);
            models.Add(input);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => models);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            var type = dictionary ? (CSharpType)typeof(IDictionary<string, string>) : typeof(IList<string>);
            var path = chained ? "collectionProperties.details.items" : "collectionProperties.items";
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, type.WithNullable(true), "ShippedItems",
                new AutoPropertyBody(true), previous, attributes: [new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression(path))])]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual("ShippedItems", projection.Name);
            Assert.IsTrue(projection.Body.HasSetter);
            Assert.IsNull(projection.WireInfo);
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalCollectionRuntime", [dictionary, chained, nullableLeaf]);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task HistoricalBidirectionalCollectionGetterRetainsAbsentStorage(bool nullableContract)
        {
            var inner = InputFactory.Model("CollectionProperties", properties:
                [InputFactory.Property("items", InputFactory.Array(InputPrimitiveType.String), isRequired: true)]);
            var wrapper = InputFactory.Property("collectionProperties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CollectionContent", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            // A metadata-free exact name is the shipped delegation contract.
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public,
                new CSharpType(typeof(IList<string>)).WithNullable(nullableContract), "Items", new AutoPropertyBody(true), previous)]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreSame(previous.Properties.Single(), projection.BaselineProperty);
            Assert.IsTrue(projection.Body.HasSetter);
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalCollectionNullRuntime", []);
        }

        [Test]
        public async Task HistoricalOptionalIncompatibleLeafUsesCurrentValues([Values] bool safeFlatten, [Values] bool enumChange)
        {
            var state = InputFactory.StringEnum("CapacityState", [("Ready", "ready")], isExtensible: true);
            var inner = InputFactory.Model("CapacityProperties", properties:
                [InputFactory.Property("size", enumChange ? state : InputPrimitiveType.Int64)]);
            var wrapper = InputFactory.Property("capacity", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner], inputEnums: () => enumChange ? [state] : []);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            var current = generator.Object.TypeFactory.CreateModel(inner)!.Properties.Single().Type;
            var old = enumChange ? new CSharpType(current.Name, current.Namespace, isValueType: true, isNullable: true,
                declaringType: null, args: [], isPublic: true, isStruct: false, underlyingEnumType: typeof(int)) : (CSharpType)typeof(Uri);
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, old,
                safeFlatten ? "CapacitySize" : "Size", new AutoPropertyBody(true), previous)]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.IsNull(projection.BaselineProperty, "Incompatible types must not be treated as a preserved historical mapping.");
            Assert.AreEqual(current, projection.Type);
            await CompileFlattenRuntimeAsync(null, "Sample.IncompatibleCurrentRuntime", [safeFlatten, enumChange]);
        }

        [Test]
        public async Task HistoricalFactoryPreservesRenamedUriValues()
        {
            var inner = InputFactory.Model("ClusterProperties", properties:
                [InputFactory.Property("clusterUri", InputPrimitiveType.Url, serializedName: "uri")]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("ClusterPatch", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model, [new ParameterProvider("uri", $"The URI.", typeof(Uri), Snippet.Default)]);
            factory.ProcessTypeForBackCompatibility();
            var method = factory.Methods.Single(m => m.Signature.Name == model.Name);
            Assert.AreEqual("uri", method.Signature.Parameters.Single().Name);
            Assert.IsNotNull(method.Signature.Parameters.Single().DefaultValue);
            Assert.IsInstanceOf<FlattenedPropertyProvider>(method.Signature.Parameters.Single().Property);
            await CompileFlattenRuntimeAsync(null, "Sample.RenamedUriFactoryRuntime", []);
        }

        [Test]
        public async Task HistoricalFactoryPreservesNestedCallerValues()
        {
            var managed = InputFactory.Model("ManagedByInfo", properties: [InputFactory.Property("resourceId", InputPrimitiveType.String)]);
            var inner = InputFactory.Model("VolumeProperties", properties:
                [InputFactory.Property("sizeGiB", InputPrimitiveType.Int64), InputFactory.Property("managedBy", managed)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("VolumePatch", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, managed]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("sizeGiB", $"The size.", typeof(long?), Snippet.Default),
                 new ParameterProvider("managedByResourceId", $"The ID.", typeof(string), Snippet.Default)]);
            factory.ProcessTypeForBackCompatibility();
            var method = factory.Methods.Single(m => m.Signature.Name == model.Name);
            CollectionAssert.AreEqual(new[] { "sizeGiB", "managedByResourceId" }, method.Signature.Parameters.Select(p => p.Name));
            Assert.IsTrue(method.Signature.Parameters.All(p => p.DefaultValue != null));
            CollectionAssert.AreEqual(new[] { "properties", "managedBy", "resourceId" },
                ((FlattenedPropertyProvider)method.Signature.Parameters[1].Property!).Path.Select(p => p.WireInfo!.SerializedName));
            await CompileFlattenRuntimeAsync(null, "Sample.NestedFactoryRuntime", []);
        }

        [Test]
        public void HistoricalFactoryUsesLinkedFlattenedLeafWhenNameChanged([Values] bool competingUnlinkedName, [Values] bool legacy)
        {
            var inner = InputFactory.Model("VolumeProperties", properties:
                [InputFactory.Property("sizeGiB", InputPrimitiveType.Int64)]);
            var wrapper = InputFactory.Property("properties", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("VolumePatch", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var innerProvider = generator.Object.TypeFactory.CreateModel(inner)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var parameters = new List<ParameterProvider>
            {
                new ParameterProvider("legacySize", $"The size.", typeof(long?), Snippet.Default,
                    property: innerProvider.Properties.Single(property => property.Name == "SizeGiB"))
            };
            if (competingUnlinkedName)
            {
                parameters.Add(new ParameterProvider("sizeGiB", $"Unlinked competing value.", typeof(long?), Snippet.Default));
            }
            SetHistoricalFactory(factory, model, parameters);

            factory.ProcessTypeForBackCompatibility();

            Assert.That(projection.Path, Does.Contain(innerProvider.Properties.Single(property => property.Name == "SizeGiB")));
            var body = factory.Methods.Single(method => method.Signature.Parameters.Any(parameter => parameter.Name == "legacySize"))
                .BodyStatements!.ToDisplayString();
            Assert.That(body, Does.Contain("legacySize"));
        }

        [Test]
        public void HistoricalFactoryDoesNotGuessDuplicateFlattenedNames()
        {
            var primary = InputFactory.Model("PrimaryProperties", properties:
                [InputFactory.Property("clusterUri", InputPrimitiveType.Url, serializedName: "uri")]);
            var secondary = InputFactory.Model("SecondaryProperties", properties:
                [InputFactory.Property("backupUri", InputPrimitiveType.Url, serializedName: "uri")]);
            var primaryWrapper = InputFactory.Property("primary", primary);
            var secondaryWrapper = InputFactory.Property("secondary", secondary);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(primaryWrapper, true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(secondaryWrapper, true);
            var input = InputFactory.Model("ClusterPatch", properties: [primaryWrapper, secondaryWrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, primary, secondary]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>(), Has.Exactly(2).Items);
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            SetHistoricalFactory(factory, model,
                [new ParameterProvider("uri", $"The URI.", typeof(Uri), Snippet.Default)]);

            factory.ProcessTypeForBackCompatibility();

            var method = factory.Methods.Single(candidate => candidate.Signature.Parameters.Any(parameter => parameter.Name == "uri"));
            Assert.That(method.BodyStatements!.ToDisplayString(), Does.Not.Contain("uri"));
        }

        private static void SetHistoricalFactory(ModelFactoryProvider factory, ModelProvider model, IReadOnlyList<ParameterProvider> parameters)
        {
            var view = new Moq.Mock<TypeProvider> { CallBase = true };
            view.Protected().Setup<string>("BuildName").Returns(factory.Name);
            view.Object.Update(methods: [new MethodProvider(new MethodSignature(model.Name, null,
                MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, model.Type, null, parameters), MethodBodyStatement.Empty, view.Object)]);
            typeof(TypeProvider).GetField("_lastContractView", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(factory, new Lazy<TypeProvider>(() => view.Object));
        }

        [Test]
        public async Task FlattenAllowsOnlyStorageFreeDelegatingConstructor(
            [Values("default", "typed-default", "body", "base", "parameter", "expression")] string shape)
        {
            var inner = InputFactory.Model("CapacityProperties", properties:
                [InputFactory.Property("size", InputPrimitiveType.Int64, isRequired: true)]);
            var wrapper = InputFactory.Property("capacity", new InputNullableType(inner), isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var directory = Path.Combine(Helpers.GetAssetFileOrDirectoryPath(false), shape);
            var customization = await Helpers.GetCompilationFromDirectoriesAsync([directory], Path.Combine(directory, "Generated"));
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner], compilation: () => Task.FromResult(customization));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (shape is "default" or "typed-default")
            {
                var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
                Assert.AreEqual((CSharpType)typeof(long?), projection.Type);
                await CompileFlattenRuntimeAsync(customization, "Sample.DelegatingConstructorRuntime", [], method: nameof(FlattenAllowsOnlyStorageFreeDelegatingConstructor));
            }
            else
            {
                Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
                Assert.AreEqual(MethodSignatureModifiers.Public, model.Properties.Single().Modifiers);
            }
        }

        [Test]
        public async Task FlattenRetainsWrapperRequiredByDelegatingConstructor()
        {
            var inner = InputFactory.Model("CapacityProperties", properties:
                [InputFactory.Property("size", InputPrimitiveType.Int64)]);
            var wrapper = InputFactory.Property("capacity", new InputNullableType(inner), isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var directory = Path.Combine(
                Helpers.GetAssetFileOrDirectoryPath(false, method: nameof(FlattenAllowsOnlyStorageFreeDelegatingConstructor)),
                "default");
            var customization = await Helpers.GetCompilationFromDirectoriesAsync([directory], Path.Combine(directory, "Generated"));
            var generator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [input, inner],
                compilation: () => Task.FromResult(customization));
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            Assert.That(model.Properties.Single().Name, Is.EqualTo("Capacity"));
            Assert.That(model.Constructors, Has.Some.Matches<ConstructorProvider>(constructor =>
                constructor.Signature.Parameters is [var parameter] && parameter.Type.AreNamesEqual(model.Properties.Single().Type)));
        }

        [Test]
        public async Task FlattenRetainsWrapperWhenDelegatingConstructorNeedsRetainedStorage()
        {
            var inner = InputFactory.Model("CapacityProperties", properties:
                [InputFactory.Property("size", InputPrimitiveType.Int64, isRequired: true),
                 InputFactory.Property("helper", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("capacity", new InputNullableType(inner), isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [input, inner],
                compilation: () => Task.FromResult(customization));
            var helper = generator.Object.TypeFactory.CreateModel(inner)!.Properties.Single(property => property.Name == "Helper");
            helper.Update(modifiers: helper.Modifiers | MethodSignatureModifiers.Static);
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            Assert.That(model.Properties.Single().Name, Is.EqualTo("Capacity"));
            await CompileFlattenRuntimeAsync(customization, "Sample.RetainedStorageDelegatingRuntime", []);
        }

        [Test]
        public void HistoricalFlattenWithoutPublishedPropertiesUsesCurrentSurface([Values] bool internalProperty, [Values] bool safeFlatten)
        {
            var inner = InputFactory.Model("CapacityProperties", properties: [InputFactory.Property("size", InputPrimitiveType.Int64)]);
            var wrapper = InputFactory.Property("capacity", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            previous.Update(properties: internalProperty ? [new PropertyProvider(null, MethodSignatureModifiers.Internal,
                typeof(Uri), safeFlatten ? "CapacitySize" : "Size", new AutoPropertyBody(true), previous)] : []);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual((CSharpType)typeof(long?), projection.Type);
            Assert.IsNull(projection.BaselineProperty);
            Assert.IsNull(projection.WireInfo);
            CollectionAssert.AreEqual(new[] { "capacity", "size" }, projection.Path.Select(p => p.WireInfo!.SerializedName));
        }

        [Test]
        public async Task OptionalScalarSiblingsPreserveSharedAncestorState([Values] bool chained)
        {
            var details = InputFactory.Model("CapacityProperties", properties:
                [InputFactory.Property("size", InputPrimitiveType.Int64), InputFactory.Property("clusterUri", InputPrimitiveType.Url, serializedName: "uri")]);
            var models = new List<InputModelType> { details };
            var inner = details;
            if (chained)
            {
                var nested = InputFactory.Property("details", details);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, true);
                inner = InputFactory.Model("CapacityMiddle", properties: [nested]);
                models.Add(inner);
            }
            var wrapper = InputFactory.Property("capacity", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            models.Add(input);
            MockHelpers.LoadMockGenerator(inputModels: () => models);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;
            Assert.AreEqual(2, model.Properties.OfType<FlattenedPropertyProvider>().Count());
            Assert.IsEmpty(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters);
            await CompileFlattenRuntimeAsync(null, "Sample.OptionalSiblingRuntime", [chained]);
        }

        [Test]
        public async Task FlattenedFactoryPreservesPublishedClrSignature([Values("metadata", "lifted", "both")] string shape)
        {
            var state = InputFactory.StringEnum("CapacityState", [("Ready", "ready")], isExtensible: true);
            var inner = InputFactory.Model("CapacityProperties", properties: [InputFactory.Property("state", state, isRequired: true)]);
            var wrapper = InputFactory.Property("capacity", inner, isRequired: shape == "metadata");
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner], inputEnums: () => [state]);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var current = generator.Object.TypeFactory.CreateEnum(state)!.Type;
            var historical = new CSharpType(current.Name, current.Namespace, isValueType: true, isNullable: false,
                declaringType: null, args: [], isStruct: shape != "metadata", isPublic: true);
            var view = new Moq.Mock<TypeProvider> { CallBase = true };
            view.Protected().Setup<string>("BuildName").Returns(factory.Name);
            MethodProvider Previous(CSharpType type) => new(new MethodSignature(model.Name, null,
                MethodSignatureModifiers.Public | MethodSignatureModifiers.Static, model.Type, null,
                [new ParameterProvider("state", $"The state.", type, Snippet.Default)]), MethodBodyStatement.Empty, view.Object);
            view.Object.Update(methods: shape == "both" ? [Previous(historical), Previous(historical.WithNullable(true))] : [Previous(historical)]);
            typeof(TypeProvider).GetField("_lastContractView", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(factory, new Lazy<TypeProvider>(() => view.Object));
            factory.ProcessTypeForBackCompatibility();
            var methods = factory.Methods.Where(m => m.Signature.Name == model.Name).ToArray();
            Assert.AreEqual(shape == "both" ? 2 : 1, methods.Length);
            Assert.IsTrue(methods.All(m => m.Signature.Parameters.Single().Type.IsEnum), "Keep current conversion metadata, not historical enum/struct classification.");
            var primary = methods.Single(m => !m.Signature.Parameters.Single().Type.IsNullable);
            Assert.IsNotNull(primary.Signature.Parameters.Single().DefaultValue);
            await CompileFlattenRuntimeAsync(null, "Sample.PublishedFactoryRuntime", [shape]);
        }

        [Test]
        public void HistoricalOptionalDateTimeUsesOnlyUnambiguousContractNames(
            [Values("stem", "removed-date", "ambiguous", "wrong-path", "exact-name", "claimed-by-sibling")] string shape)
        {
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var leaf = InputFactory.Property("startTime", timestamp);
            if (shape == "exact-name")
            {
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.IsExactName))!.SetValue(leaf, true);
            }
            var inner = InputFactory.Model("CapacityProperties", properties: shape == "claimed-by-sibling"
                ? [leaf, InputFactory.Property("startsOn", timestamp)] : [leaf]);
            var wrapper = InputFactory.Property("capacity", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            var properties = new List<PropertyProvider> { new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(DateTimeOffset?),
                shape == "removed-date" ? "StartDate" : "StartOn", new AutoPropertyBody(true), previous,
                attributes: shape == "wrong-path" ? [new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression("other.startTime"))] : []) };
            if (shape == "ambiguous")
            {
                properties.Add(new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(DateTimeOffset?), "StartsOn", new AutoPropertyBody(true), previous));
            }
            previous.Update(properties: properties);
            if (shape == "stem")
            {
                Assert.AreEqual("StartOn", model.Properties.OfType<FlattenedPropertyProvider>().Single().Name);
            }
            else
            {
                Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
                Assert.AreEqual(MethodSignatureModifiers.Public, model.Properties.Single().Modifiers);
            }
        }

        [Test]
        public async Task OptionalScalarFlattenPreservesLeafAndAncestorPresence([Values] bool safeFlatten, [Values] bool chained, [Values] bool historical)
        {
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var leaf = InputFactory.Model("CapacityProperties", properties: [InputFactory.Property("startTime", timestamp)]);
            var models = new List<InputModelType> { leaf };
            var inner = leaf;
            if (chained)
            {
                var middle = InputFactory.Property("details", leaf);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(middle, !safeFlatten);
                inner = InputFactory.Model("CapacityMiddle", properties: [middle]);
                models.Add(inner);
            }
            var wrapper = InputFactory.Property("capacity", inner);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            models.Add(input);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => models);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (historical)
            {
                var previous = SetHistoricalFlattenContract(model);
                previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(DateTimeOffset?), "ShippedWhen", new AutoPropertyBody(true), previous,
                    attributes: [new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression(chained ? "capacity.details.startTime" : "capacity.startTime"))])]);
            }
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual((CSharpType)typeof(DateTimeOffset?), projection.Type);
            Assert.AreEqual(chained ? 3 : 2, projection.Path.Count);
            Assert.IsNull(projection.WireInfo);
            Assert.IsEmpty(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters);
            await CompileFlattenRuntimeAsync(null, "Sample.OptionalScalarRuntime", [chained]);
        }

        [Test]
        public async Task OptionalScalarFlattenSelectsRequiredConstructorLeaves([Values] bool requiredLeaf)
        {
            var inner = InputFactory.Model("CapacityProperties", properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isRequired: requiredLeaf), InputFactory.Property("description", InputPrimitiveType.String)]);
            var wrapper = InputFactory.Property("capacity", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;
            Assert.AreEqual(2, model.Properties.OfType<FlattenedPropertyProvider>().Count());
            CollectionAssert.AreEqual(requiredLeaf ? new[] { "name" } : Array.Empty<string>(),
                model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Select(p => p.Name));
            await CompileFlattenRuntimeAsync(null, "Sample.OptionalConstructorRuntime", [requiredLeaf]);
        }

        [Test]
        public async Task HistoricalFlattenRetainsCurrentEnumMetadata([Values] bool safeFlatten, [Values] bool previouslyNullable)
        {
            var state = InputFactory.StringEnum("CapacityState", [("Ready", "ready")], isExtensible: true);
            var inner = InputFactory.Model("CapacityProperties", properties: [InputFactory.Property("state", state, isRequired: true)]);
            var wrapper = InputFactory.Property("capacity", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner], inputEnums: () => [state]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var current = generator.Object.TypeFactory.CreateEnum(state)!.Type;
            var previous = SetHistoricalFlattenContract(model);
            var historicalType = new CSharpType(current.Name, current.Namespace, isValueType: true, isNullable: previouslyNullable,
                declaringType: null, args: [], isStruct: true, isPublic: true);
            Assert.IsFalse(current.Equals(historicalType), "The previous struct does not carry generated enum conversion metadata.");
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, historicalType, "ShippedState", new AutoPropertyBody(true), previous,
                attributes: [new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression("capacity.state"))])]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual(current.WithNullable(previouslyNullable), projection.Type);
            Assert.IsTrue(projection.Type.IsEnum);
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalEnumRuntime", [previouslyNullable]);
        }

        [Test]
        public async Task HistoricalFlattenSupportsDateTimeWireValues([Values] bool safeFlatten, [Values] bool leafRequired)
        {
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var inner = InputFactory.Model("CapacityProperties", properties: [InputFactory.Property("when", timestamp, isRequired: leafRequired)]);
            var wrapper = InputFactory.Property("capacity", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(DateTimeOffset?), "ShippedWhen", new AutoPropertyBody(true), previous,
                attributes: [new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression("capacity.when"))])]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual((CSharpType)typeof(DateTimeOffset?), projection.Type);
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalDateTimeRuntime", [safeFlatten, leafRequired]);
        }

        [Test]
        public void HistoricalFlattenMatchesOnlyEquivalentPreviousDateTimeName([Values] bool safeFlatten, [Values] bool equivalent)
        {
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var inner = InputFactory.Model("CertificateProperties", properties:
                [InputFactory.Property("expiresOn", timestamp, isReadOnly: true, serializedName: "expirationTime")]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CertificateData", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(DateTimeOffset?), equivalent ? "ExpireOn" : "DeletedOn",
                new AutoPropertyBody(false), previous)]);

            Assert.AreEqual(equivalent ? "ExpireOn" : safeFlatten ? "CertificateExpiresOn" : "ExpiresOn",
                model.Properties.OfType<FlattenedPropertyProvider>().Single().Name);
        }

        [Test]
        public async Task HistoricalFlattenRetainsDateTimeNamesAcrossOptionalChainedPath()
        {
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var expiration = InputFactory.Model("Expiration", properties:
                [InputFactory.Property("endDateTime", timestamp)]);
            var expirationWrapper = InputFactory.Property("expiration", expiration);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(expirationWrapper, true);
            var schedule = InputFactory.Model("ScheduleInfo", properties:
                [InputFactory.Property("startDateTime", timestamp), expirationWrapper]);
            var scheduleWrapper = InputFactory.Property("scheduleInfo", schedule);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(scheduleWrapper, true);
            var properties = InputFactory.Model("RequestProperties", properties: [scheduleWrapper]);
            var propertiesWrapper = InputFactory.Property("properties", properties);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(propertiesWrapper, true);
            var input = InputFactory.Model("Request", properties: [propertiesWrapper], isExactName: true);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, properties, schedule, expiration],
                createModelCore: model => ReferenceEquals(model, input)
                    ? new ResourceDataReadOnlyModelProvider(model)
                    : new RecursiveReadOnlyModelProvider(model));
            var lastContract = await Helpers.GetCompilationFromDirectoryAsync();
            generator.SetupProperty(p => p.SourceInputModel, new SourceInput.SourceInputModel(null, lastContract));
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            Assert.That(model.LastContractView, Is.Not.Null);
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name),
                Is.EquivalentTo(new[] { "StartOn", "EndOn" }));
            model.Update(name: model.Name, reset: true);
            model.Update(properties: model.Properties.ToArray());

            Assert.That(model.LastContractView, Is.Not.Null);
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name),
                Is.EquivalentTo(new[] { "StartOn", "EndOn" }));
        }

        [Test]
        public void HistoricalFlattenDoesNotGuessAmbiguousLegacyPath()
        {
            var timestamp = new InputDateTimeType(DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var schedule = InputFactory.Model("ScheduleInfo", properties:
                [InputFactory.Property("startDateTime", timestamp)]);
            var scheduleWrapper = InputFactory.Property("scheduleInfo", schedule);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(scheduleWrapper, true);
            var properties = InputFactory.Model("RequestProperties", properties: [scheduleWrapper]);
            var propertiesWrapper = InputFactory.Property("properties", properties);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(propertiesWrapper, true);
            var input = InputFactory.Model("RequestData", properties: [propertiesWrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, properties, schedule],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            var legacyPath = new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression("properties.startDateTime"));
            previous.Update(properties:
                [new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(DateTimeOffset?), "StartOn", new AutoPropertyBody(true), previous,
                    attributes: [legacyPath]),
                 new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(DateTimeOffset?), "OtherStartOn", new AutoPropertyBody(true), previous,
                    attributes: [legacyPath])]);

            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projection.Name, Is.EqualTo("StartsOn"));
            Assert.That(projection.BaselineProperty, Is.Null);
        }

        [Test]
        public async Task HistoricalFlattenUsesWirePathBeforePublicNames([Values] bool safeFlatten, [Values] bool chained, [Values] bool scopedMetadata)
        {
            var inner = InputFactory.Model("CapacityProperties", properties: [InputFactory.Property("renamedSize", InputPrimitiveType.Int64, isRequired: true, serializedName: "size")]);
            var models = new List<InputModelType> { inner };
            if (chained)
            {
                var nested = InputFactory.Property("value", inner, isRequired: true);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, !safeFlatten);
                inner = InputFactory.Model("CapacityMiddle", properties: [nested]);
                models.Add(inner);
            }
            var wrapper = InputFactory.Property("capacity", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            models.Add(input);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => models);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            ValueExpression path = new LiteralExpression(chained ? "capacity.value.size" : "capacity.size");
            if (scopedMetadata)
            {
                path = new ScopedApi(typeof(string), path);
            }
            var baseline = new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(long), "ShippedSize", new AutoPropertyBody(true), previous,
                attributes: [new AttributeStatement(typeof(WirePathAttribute), path)]);
            previous.Update(properties: [baseline]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreSame(baseline, projection.BaselineProperty);
            Assert.AreEqual("ShippedSize", projection.Name);
            CollectionAssert.AreEqual(chained ? new[] { "capacity", "value", "size" } : new[] { "capacity", "size" },
                projection.Path.Select(p => p.WireInfo!.SerializedName));
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalMappedRuntime", [chained]);
        }

        [Test]
        public void HistoricalFlattenRetainsUnmappedContract(
            [Values("public-wrapper", "unmatched", "incompatible", "readonly", "static", "wrong-path", "ambiguous-path", "malformed-path")] string shape,
            [Values] bool safeFlatten)
        {
            var inner = InputFactory.Model("CapacityProperties", properties: [InputFactory.Property("size", InputPrimitiveType.Int64, isRequired: true)]);
            var wrapper = InputFactory.Property("capacity", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            var name = shape == "unmatched" ? "Unrelated" : safeFlatten ? "CapacitySize" : "Size";
            var attributes = shape.EndsWith("path", StringComparison.Ordinal) ? new[] {
                new AttributeStatement(typeof(WirePathAttribute), new LiteralExpression(shape == "wrong-path" ? "other.size" : "capacity.size")) } : [];
            if (shape == "malformed-path")
            {
                attributes = [.. attributes, .. attributes];
            }
            var property = new PropertyProvider(null, shape == "static" ? MethodSignatureModifiers.Public | MethodSignatureModifiers.Static : MethodSignatureModifiers.Public,
                shape == "incompatible" ? typeof(string) : typeof(long), name, new AutoPropertyBody(shape != "readonly"), previous, attributes: attributes);
            var oldProperties = new List<PropertyProvider> { property };
            if (shape == "public-wrapper")
            {
                oldProperties.Add(new PropertyProvider(null, MethodSignatureModifiers.Public, generator.Object.TypeFactory.CreateModel(inner)!.Type,
                    "Capacity", new AutoPropertyBody(true), previous));
            }
            if (shape == "ambiguous-path")
            {
                oldProperties.Add(new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(long), "OtherSize", new AutoPropertyBody(true), previous, attributes: attributes));
            }
            previous.Update(properties: oldProperties);
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            Assert.AreEqual(MethodSignatureModifiers.Public, model.Properties.Single().Modifiers);
        }

        [Test]
        public async Task HistoricalFlattenPreservesLeafContract([Values] bool safeFlatten, [Values] bool previouslyNullable,
            [Values] bool wrapperRequired, [Values] bool leafRequired)
        {
            var inner = InputFactory.Model("CapacityProperties", properties: [InputFactory.Property("size", InputPrimitiveType.Int64, isRequired: leafRequired)]);
            var wrapper = InputFactory.Property("capacity", inner, isRequired: wrapperRequired);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            var name = safeFlatten ? "CapacitySize" : "Size";
            previous.Update(properties: [new PropertyProvider(null, MethodSignatureModifiers.Public,
                new CSharpType(typeof(long), isNullable: previouslyNullable), name, new AutoPropertyBody(true), previous)]);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual(name, projection.Name);
            Assert.AreEqual(new CSharpType(typeof(long), isNullable: previouslyNullable), projection.Type);
            Assert.AreEqual(!leafRequired, projection.Path[^1].Type.IsNullable);
            Assert.IsNull(projection.WireInfo);
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalFlattenRuntime", [safeFlatten, previouslyNullable, wrapperRequired, leafRequired]);
        }

        [Test]
        public async Task HistoricalFlattenRestoresConstructorValues([Values] bool safeFlatten, [Values] bool previouslyNullable, [Values] bool wrapperRequired)
        {
            var sku = InputFactory.Model("CapacitySku", properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true), InputFactory.Property("tier", InputPrimitiveType.String)]);
            var inner = InputFactory.Model("CapacityProperties", properties: safeFlatten
                ? [InputFactory.Property("size", InputPrimitiveType.Int64)]
                : [InputFactory.Property("sku", sku, isRequired: true), InputFactory.Property("baseSizeTiB", InputPrimitiveType.Int64),
                    InputFactory.Property("extendedCapacitySizeTiB", InputPrimitiveType.Int64)]);
            var wrapper = InputFactory.Property("capacity", inner, isRequired: wrapperRequired);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CapacityModel", properties: [InputFactory.Property("location", InputPrimitiveType.String, isRequired: true), wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => safeFlatten ? [input, inner] : [input, inner, sku]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var previous = SetHistoricalFlattenContract(model);
            var oldType = new CSharpType(typeof(long), isNullable: previouslyNullable);
            var oldProperties = safeFlatten
                ? new[] { new PropertyProvider(null, MethodSignatureModifiers.Public, oldType, "CapacitySize", new AutoPropertyBody(true), previous) }
                : new[] { new PropertyProvider(null, MethodSignatureModifiers.Public, generator.Object.TypeFactory.CreateModel(sku)!.Type, "Sku", new AutoPropertyBody(true), previous),
                    new PropertyProvider(null, MethodSignatureModifiers.Public, oldType, "BaseSizeTiB", new AutoPropertyBody(true), previous),
                    new PropertyProvider(null, MethodSignatureModifiers.Public, oldType, "ExtendedCapacitySizeTiB", new AutoPropertyBody(true), previous) };
            previous.Update(properties: oldProperties, constructors: [new ConstructorProvider(new ConstructorSignature(model.Type, $"Historical constructor.",
                MethodSignatureModifiers.Public, [new ParameterProvider("location", $"The location.", typeof(string)), .. oldProperties.Select(p => p.AsParameter)]),
                MethodBodyStatement.Empty, previous)]);
            model.ProcessTypeForBackCompatibility();
            var restored = model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public) && c.Signature.Parameters.Count == oldProperties.Length + 1);
            CollectionAssert.AreEqual(new[] { (CSharpType)typeof(string) }.Concat(oldProperties.Select(p => p.Type)), restored.Signature.Parameters.Select(p => p.Type));
            await CompileFlattenRuntimeAsync(null, "Sample.HistoricalConstructorRuntime", [safeFlatten, previouslyNullable, wrapperRequired]);
        }

        private sealed class WirePathAttribute : Attribute { }

        private static TypeProvider SetHistoricalFlattenContract(ModelProvider model)
        {
            var view = new Moq.Mock<TypeProvider> { CallBase = true };
            view.Protected().Setup<string>("BuildName").Returns(model.Name);
            typeof(TypeProvider).GetField("_lastContractView", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(model, new Lazy<TypeProvider>(() => view.Object));
            return view.Object;
        }

        [Test]
        public async Task RequiredCollectionWrapperSupportsDirectFlattening([Values] bool safeFlatten, [Values] bool dictionary, [Values] bool requiredLeaf)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            InputType collection = dictionary ? new InputDictionaryType("dictionary", InputPrimitiveType.String, InputPrimitiveType.String)
                : InputFactory.Array(InputPrimitiveType.String);
            var inner = InputFactory.Model("CollectionProperties", usage: usage,
                properties: [InputFactory.Property("items", collection, isRequired: requiredLeaf)]);
            var wrapper = InputFactory.Property("collectionProperties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CollectionContent", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.IsFalse(projection.Body.HasSetter);
            Assert.IsNull(projection.WireInfo);
            Assert.AreEqual(requiredLeaf, projection.Path[^1].WireInfo!.IsRequired);
            Assert.IsFalse(projection.Path[0].Body.HasSetter);
            Assert.IsNotNull(((AutoPropertyBody)projection.Path[0].Body).InitializationExpression);
            Assert.AreEqual(requiredLeaf ? 1 : 0, model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Count);
            await CompileFlattenRuntimeAsync(null, "Sample.RequiredCollectionRuntime", [safeFlatten, dictionary, requiredLeaf]);
        }

        [TestCase("optional-wrapper")]
        [TestCase("optional-nullable-wrapper")]
        [TestCase("nullable-wrapper")]
        [TestCase("nullable-leaf")]
        [TestCase("readonly-leaf")]
        [TestCase("default-leaf")]
        [TestCase("struct-wrapper")]
        [TestCase("additional-properties")]
        [TestCase("mixed-leaves")]
        [TestCase("historical-owner")]
        public void CollectionFlattenRejectsUnsafeState(string shape)
        {
            var collection = InputFactory.Array(InputPrimitiveType.String);
            var leaf = InputFactory.Property("items", shape == "nullable-leaf" ? new InputNullableType(collection) : collection,
                isReadOnly: shape == "readonly-leaf");
            var inner = InputFactory.Model("CollectionProperties", properties: shape == "mixed-leaves"
                ? [leaf, InputFactory.Property("other", InputPrimitiveType.String, isRequired: true)] : [leaf], modelAsStruct: shape == "struct-wrapper",
                additionalProperties: shape == "additional-properties" ? InputPrimitiveType.String : null);
            var wrapper = InputFactory.Property("collectionProperties", shape.Contains("nullable-wrapper", StringComparison.Ordinal) ? new InputNullableType(inner) : inner,
                isRequired: !shape.StartsWith("optional", StringComparison.Ordinal));
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            if (shape == "default-leaf")
            {
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.DefaultValue))!.SetValue(leaf, new InputConstant("unused", InputPrimitiveType.String));
            }
            var input = InputFactory.Model("CollectionContent", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (shape == "historical-owner")
            {
                var view = new Moq.Mock<TypeProvider> { CallBase = true };
                view.Protected().Setup<string>("BuildName").Returns(model.Name);
                typeof(TypeProvider).GetField("_lastContractView", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(model, new Lazy<TypeProvider>(() => view.Object));
            }
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            Assert.AreEqual(MethodSignatureModifiers.Public, model.Properties.Single().Modifiers);
        }

        [Test]
        public async Task RequiredCollectionChainPreservesConstructionAndWireState([Values] bool safeFlatten, [Values] bool dictionary)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Json;
            InputType collection = dictionary ? new InputDictionaryType("dictionary", InputPrimitiveType.String, InputPrimitiveType.String)
                : InputFactory.Array(InputPrimitiveType.String);
            var inner = InputFactory.Model("CollectionProperties", usage: usage, properties: [InputFactory.Property("items", collection)]);
            var nested = InputFactory.Property("collectionProperties", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, !safeFlatten);
            var middle = InputFactory.Model("CollectionMiddle", usage: usage, properties: [nested]);
            var wrapper = InputFactory.Property("container", middle, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var input = InputFactory.Model("CollectionContent", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, middle, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            CollectionAssert.AreEqual(new[] { "Container", "CollectionProperties", "Items" }, projection.Path.Select(p => p.Name));
            Assert.IsNull(projection.WireInfo);
            Assert.IsFalse(projection.Body.HasSetter);
            await CompileFlattenRuntimeAsync(null, "Sample.RequiredCollectionChainRuntime", [safeFlatten, dictionary]);
        }

        [TestCase("collision")]
        [TestCase("dynamic")]
        [TestCase("discriminator")]
        [TestCase("custom-base")]
        [TestCase("historical-base")]
        public async Task AutomaticSafeFlattenRejectsUnsafeInheritedOwner(string shape)
        {
            var common = InputFactory.Model("Common", properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var parent = InputFactory.Model("Parent", properties: shape == "collision"
                ? [InputFactory.Property("logsValue", InputPrimitiveType.String, isRequired: true)]
                : [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)],
                isDynamicModel: shape == "dynamic",
                discriminatorProperty: shape == "discriminator" ? InputFactory.Property("kind", InputPrimitiveType.String, isDiscriminator: true) : null);
            var input = InputFactory.Model("Child", baseModel: parent,
                properties: [InputFactory.Property("logs", common, isRequired: true)]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, parent, common]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var baseModel = generator.Object.TypeFactory.CreateModel(parent)!;
            if (shape is "custom-base" or "historical-base")
            {
                var view = new Moq.Mock<TypeProvider> { CallBase = true };
                view.Protected().Setup<string>("BuildName").Returns("Parent");
                var field = typeof(TypeProvider).GetField(shape == "custom-base" ? "_customCodeView" : "_lastContractView",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                field.SetValue(baseModel, new Lazy<TypeProvider>(() => view.Object));
            }
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            Assert.AreEqual(MethodSignatureModifiers.Public, model.Properties.Single(p => p.Name == "Logs").Modifiers);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task AutomaticSafeFlattenProjectsOwnPropertyAlongsideInheritedConstructor(bool optionalOwnWrapper)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var common = InputFactory.Model("Common", usage: usage,
                properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var parent = InputFactory.Model("Parent", usage: usage,
                properties: [InputFactory.Property("alerts", common, isRequired: true)]);
            var input = InputFactory.Model("Child", usage: usage, baseModel: parent,
                properties: [InputFactory.Property("logs", common, isRequired: !optionalOwnWrapper)]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, parent, common]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var baseModel = generator.Object.TypeFactory.CreateModel(parent)!;
            Assert.AreEqual("AlertsValue", baseModel.Properties.OfType<FlattenedPropertyProvider>().Single().Name);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            CollectionAssert.AreEqual(new[] { "Logs", "Value" }, projection.Path.Select(p => p.Name));
            var constructor = model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            CollectionAssert.AreEqual(optionalOwnWrapper ? new[] { "alertsValue" } : new[] { "alertsValue", "logsValue" },
                constructor.Signature.Parameters.Select(p => p.Name));
            Assert.IsTrue(constructor.Signature.Initializer!.IsBase);
            await CompileFlattenRuntimeAsync(null, "Sample.InheritedFlattenRuntime", [optionalOwnWrapper]);
        }

        [Test]
        public async Task FlattenReservesGeneratedPatchMember([Values] bool explicitFlatten, [Values] bool chained,
            [Values] bool legacy, [Values] bool dynamicOwner)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("PatchProperties", usage: usage,
                properties: [InputFactory.Property("patch", InputPrimitiveType.String, isRequired: true)]);
            var nested = InputFactory.Property("inner", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, explicitFlatten);
            var middle = InputFactory.Model("MiddleDetails", usage: usage, properties: [nested]);
            var wrapper = InputFactory.Property("properties", chained ? middle : inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", usage: usage, isDynamicModel: dynamicOwner, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => chained ? [input, middle, inner] : [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var collision = dynamicOwner && (explicitFlatten || !chained);
            Assert.That(model.Properties.Count(property => property.Name == "Patch"), Is.EqualTo(dynamicOwner || explicitFlatten || !chained ? 1 : 0));
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Any(), Is.EqualTo(!collision));
            Assert.That(model.Properties.Single(property => property.Name == "Properties").Modifiers,
                Is.EqualTo(collision ? MethodSignatureModifiers.Public : MethodSignatureModifiers.Internal));
            await CompileFlattenRuntimeAsync(null, "Sample.PatchReservationRuntime", [chained]);
        }

        [Test]
        public async Task FlattenRetainedNamesRespectOwnerParameters(
            [Values("owner", "optional-owner", "base", "wrapper", "shared", "chained", "distinct")] string shape,
            [Values] bool explicitFlatten, [Values] bool legacy, [Values] bool reverse)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property("helper", InputPrimitiveType.String, isRequired: true)]);
            var other = shape == "shared" ? inner : InputFactory.Model("OtherDetails", usage: usage, properties:
                [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property(shape == "distinct" ? "otherHelper" : "helper", InputPrimitiveType.String, isRequired: true)]);
            var nested = InputFactory.Property("inner", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, explicitFlatten);
            var middle = InputFactory.Model("MiddleDetails", usage: usage, properties: [nested]);
            var wrapper = InputFactory.Property("details", shape == "chained" ? middle : inner, isRequired: true);
            var second = InputFactory.Property("other", other, isRequired: true);
            foreach (var candidate in new[] { wrapper, second })
            {
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(candidate, explicitFlatten);
            }
            var helper = InputFactory.Property("helper", InputPrimitiveType.String, isRequired: shape != "optional-owner");
            var parent = shape == "base" ? InputFactory.Model("Parent", usage: usage, properties: [helper]) : null;
            var twoWrappers = shape is "wrapper" or "shared" or "distinct";
            var input = InputFactory.Model("Payload", usage: usage, baseModel: parent, properties:
                twoWrappers ? reverse ? [second, wrapper] : [wrapper, second] : parent is null ? [wrapper, helper] : [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => (parent is null
                ? new[] { input, inner, other, middle } : [input, parent, inner, other, middle]).Distinct().ToArray(),
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            foreach (var candidate in new[] { inner, other }.Distinct())
            {
                var storage = generator.Object.TypeFactory.CreateModel(candidate)!.Properties.Single(property => property.Name ==
                    (shape == "distinct" && candidate == other ? "OtherHelper" : "Helper"));
                storage.Update(modifiers: storage.Modifiers | MethodSignatureModifiers.Static);
            }
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            if (shape != "distinct")
            {
                var rejected = model.Properties.Single(property => property.Name == (twoWrappers && !reverse ? "Other" : "Details"));
                Assert.That(rejected.Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
                Assert.That(rejected.FlattenedProperties, Is.Empty);
                Assert.That(rejected.FlattenedCollectionIsLazy, Is.Null);
            }
            else
            {
                Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(2));
            }
            foreach (var constructor in model.Constructors)
            {
                Assert.That(constructor.Signature.Parameters.Select(parameter => parameter.Name).Distinct().Count(),
                    Is.EqualTo(constructor.Signature.Parameters.Count));
            }
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var method = factory.Methods.Single(candidate => candidate.Signature.Name == "Payload");
            Assert.That(method.Signature.Parameters.Select(parameter => parameter.Name).Distinct().Count(),
                Is.EqualTo(method.Signature.Parameters.Count));
            await CompileFlattenRuntimeAsync(null, "Sample.RetainedNameRuntime", [shape]);
        }

        [Test]
        public async Task LegacyFlattenRetainedNamesRespectCustomSlots([Values("mapped", "constructor", "exact-property", "exact-field")] string shape)
        {
            var exact = shape.StartsWith("exact", StringComparison.Ordinal);
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property(exact ? "foo" : shape == "mapped" ? "helper" : "sku", InputPrimitiveType.String, isRequired: true)]);
            var sku = InputFactory.Model("Sku", properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            var input = InputFactory.Model("Payload", properties: exact
                ? [wrapper, InputFactory.Property("foo", InputPrimitiveType.String, isRequired: true, isExactName: true, serializedName: "foo"),
                    InputFactory.Property("Foo", InputPrimitiveType.String, isRequired: true, isExactName: true, serializedName: "Foo")]
                : shape == "mapped"
                ? [wrapper, InputFactory.Property("outerHelper", InputPrimitiveType.String, isRequired: true)]
                : [InputFactory.Property("sku", sku, isRequired: true), wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync(shape);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner, sku],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.SetupProperty(candidate => candidate.SourceInputModel, new Microsoft.TypeSpec.Generator.SourceInput.SourceInputModel(customization, null));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var storage = generator.Object.TypeFactory.CreateModel(inner)!.Properties.Single(property => property.Name == (exact ? "Foo" : shape == "mapped" ? "Helper" : "Sku"));
            storage.Update(modifiers: storage.Modifiers | MethodSignatureModifiers.Static);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.Single(property => property.Name == "Details").FlattenedProperties, Is.Empty);
            foreach (var constructor in model.Constructors)
            {
                Assert.That(constructor.Signature.Parameters.Select(parameter => parameter.Name).Distinct().Count(),
                    Is.EqualTo(constructor.Signature.Parameters.Count));
            }
            await CompileFlattenRuntimeAsync(customization, "Sample.CustomRetainedNameRuntime", [shape]);
        }

        [Test]
        public void FlattenRetainedNamesDoNotReserveRequiredLiterals([Values] bool legacy)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property("helper", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            var literal = InputFactory.Literal.String("constant");
            var input = InputFactory.Model("Payload", properties:
                [wrapper, InputFactory.Property("helper", literal, isRequired: true)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner], inputLiterals: () => [literal],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var storage = generator.Object.TypeFactory.CreateModel(inner)!.Properties.Single(property => property.Name == "Helper");
            storage.Update(modifiers: storage.Modifiers | MethodSignatureModifiers.Static);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(1));
            var constructor = model.Constructors.Single(candidate => candidate.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            Assert.That(constructor.Signature.Parameters.Count(parameter => parameter.Name == "helper"), Is.EqualTo(1));
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var method = factory.Methods.Single(candidate => candidate.Signature.Name == "Payload");
            Assert.That(method.Signature.Parameters.Count(parameter => parameter.Name == "helper"), Is.EqualTo(1));
        }

        [Test]
        public async Task FlattenRetainedCollectionsUseWireConstructorTypes(
            [Values] bool explicitFlatten, [Values] bool legacy, [Values] bool chained, [Values] bool requiredHelper)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property("helper", InputFactory.Array(InputPrimitiveType.String), isRequired: requiredHelper)]);
            var nested = InputFactory.Property("inner", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, explicitFlatten);
            var middle = InputFactory.Model("MiddleDetails", usage: usage, properties: [nested]);
            var wrapper = InputFactory.Property("details", chained ? middle : inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => chained ? [input, middle, inner] : [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var storage = generator.Object.TypeFactory.CreateModel(inner)!.Properties.Single(property => property.Name == "Helper");
            storage.Update(modifiers: storage.Modifiers | MethodSignatureModifiers.Static);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(storage.IsRetainedFlatteningStorage, Is.True);
            Assert.That(model.Constructors.Single(constructor => constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                .Signature.Parameters.Any(parameter => parameter.Property == storage), Is.EqualTo(requiredHelper));
            await CompileFlattenRuntimeAsync(null, "Sample.RetainedCollectionRuntime", [projection.Name, chained, requiredHelper, legacy]);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public async Task AutomaticFlattenRetainsIndependentStaticWireState(bool explicitFlatten, bool legacy)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property("helper", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var innerModel = generator.Object.TypeFactory.CreateModel(inner)!;
            var helper = innerModel.Properties.Single(p => p.Name == "Helper");
            Assert.IsNotNull(helper.WireInfo);
            helper.Update(modifiers: helper.Modifiers | MethodSignatureModifiers.Static);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual(explicitFlatten ? "Value" : "DetailsValue", projection.Name);
            Assert.AreEqual(MethodSignatureModifiers.Internal, model.Properties.Single(p => p.Name == "Details").Modifiers);
            Assert.AreSame(helper, innerModel.CanonicalView.Properties.Single(p => p.Name == "Helper"));
            Assert.AreEqual(MethodSignatureModifiers.Internal, helper.Modifiers);
            CollectionAssert.AreEqual(new[] { explicitFlatten ? "value" : "detailsValue", "helper" }, model.Constructors.Single(c =>
                c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Select(p => p.Name));
            Assert.IsTrue(innerModel.FullConstructor.Signature.Parameters.Any(p => p.Property == helper),
                "Projection must retain the identical independent required instance wire constructor slot.");
            await CompileFlattenRuntimeAsync(null, "Sample.StaticWireRuntime", [explicitFlatten, legacy]);
        }

        [Test]
        public async Task FlattenInitializationRetainsRequiredStorageWithoutLeaf(
            [Values] bool explicitFlatten, [Values] bool legacy, [Values] bool chained)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties:
                [InputFactory.Property("value", InputPrimitiveType.String),
                 InputFactory.Property("helper", InputPrimitiveType.String, isRequired: true)]);
            var nested = InputFactory.Property("inner", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, explicitFlatten);
            var middle = InputFactory.Model("MiddleDetails", usage: usage, properties: [nested]);
            var wrapper = InputFactory.Property("details", chained ? middle : inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", usage: usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => chained ? [input, middle, inner] : [input, inner],
                createModelCore: model => legacy ? new RecursiveReadOnlyModelProvider(model) : new ScmModel(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var innerModel = generator.Object.TypeFactory.CreateModel(inner)!;
            var helper = innerModel.Properties.Single(property => property.Name == "Helper");
            helper.Update(modifiers: helper.Modifiers | MethodSignatureModifiers.Static);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.That(projection.IsRequiredInConstructor, Is.False);
            Assert.That(helper.IsRetainedFlatteningStorage, Is.True);
            var constructor = model.Constructors.Single(candidate => candidate.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            CollectionAssert.AreEqual(new[] { "helper" }, constructor.Signature.Parameters.Select(parameter => parameter.Name));
            Assert.That(constructor.Signature.Parameters.Single().Property, Is.SameAs(helper));
            await CompileFlattenRuntimeAsync(null, "Sample.RetainedStorageInitializationRuntime", [projection.Name, chained]);
        }

        [Test]
        public async Task LegacyFlattenFactoryRetainsIndependentWireArguments(
            [Values("value", "dictionary", "name-collision")] string shape, [Values] bool retainedFirst)
        {
            var helper = InputFactory.Property(shape == "name-collision" ? "SkuID" : "helper",
                shape == "value" ? InputPrimitiveType.Int32 : shape == "dictionary" ? InputFactory.Dictionary(InputPrimitiveType.String) : InputPrimitiveType.String,
                isRequired: true, isExactName: shape == "name-collision");
            var leaf = InputFactory.Property(shape == "name-collision" ? "id" : "value", InputPrimitiveType.String, isRequired: true);
            var inner = InputFactory.Model("Details", properties: retainedFirst ? [helper, leaf] : [leaf, helper]);
            var wrapper = InputFactory.Property("sku", inner);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner],
                createModelCore: model => new RecursiveReadOnlyModelProvider(model));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var innerModel = generator.Object.TypeFactory.CreateModel(inner)!;
            var storage = innerModel.Properties.Single(property => property.InputProperty == helper);
            storage.Update(modifiers: storage.Modifiers | MethodSignatureModifiers.Static);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            var factory = generator.Object.OutputLibrary.TypeProviders.OfType<ModelFactoryProvider>().Single();
            var factoryMethod = factory.Methods.Single(method => method.Signature.Name == "Payload");
            var retained = factoryMethod.Signature.Parameters.Single(parameter => parameter.Property == storage);
            if (shape == "value")
            {
                Assert.That(retained.Type.IsNullable, Is.True, "Omitted and explicit zero retained arguments must have distinct presence.");
            }
            if (shape == "dictionary")
            {
                Assert.That(factoryMethod.BodyStatements!.ToDisplayString(), Does.Not.Contain("helper ??="),
                    "Collection normalization must not turn a missing retained argument into evidence of wrapper presence.");
            }
            await CompileFlattenRuntimeAsync(null, "Sample.RetainedFactoryArgumentsRuntime", [projection.Name, storage.Name, retained.Name, shape]);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task SafeDynamicScalarFlattenPreservesPatchGraph(bool sourcePatchHelper)
        {
            var inner = InputFactory.Model("DynamicDetails", isDynamicModel: true, properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]);
            var input = InputFactory.Model("DynamicPayload", properties:
                [InputFactory.Property("details", inner, isRequired: true)]);
            var customization = sourcePatchHelper ? await Helpers.GetCompilationFromDirectoryAsync() : null;
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner],
                compilation: customization is null ? null : () => Task.FromResult<Compilation>(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.AreEqual(sourcePatchHelper, model.CustomCodeView != null);
            var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual("DetailsValue", projection.Name);
            Assert.AreEqual(MethodSignatureModifiers.Internal, projection.Path[0].Modifiers);
            Assert.AreEqual(1, generator.Object.TypeFactory.CreateModel(inner)!.Properties.Count(p => p.Name == "Patch"));
            Assert.IsTrue(((ClientModel.Providers.ScmModelProvider)generator.Object.TypeFactory.CreateModel(inner)!).IsDynamicModel);
            await CompileFlattenRuntimeAsync(customization, "Sample.SafeDynamicRuntime", [], simplify: false);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task StaticHelperWithPrivateWireStoragePreservesIndependentValues(bool explicitFlatten)
        {
            var inner = InputFactory.Model("Details", properties:
                [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true),
                 InputFactory.Property("helper", InputPrimitiveType.String, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, explicitFlatten);
            var input = InputFactory.Model("Payload", properties: [wrapper]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner], compilation: () => Task.FromResult(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>(), "An independent private wire slot cannot be discarded during projection.");
            var wire = generator.Object.TypeFactory.CreateModel(inner)!;
            Assert.IsTrue(wire.CanonicalView.Properties.Single(p => p.Name == "WireHelper").Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            Assert.IsNotNull(wire.CanonicalView.Properties.Single(p => p.Name == "WireHelper").WireInfo);
            Assert.IsNull(wire.CanonicalView.Properties.Single(p => p.Name == "Helper").WireInfo);
            await CompileFlattenRuntimeAsync(customization, "Sample.StaticIndependentRuntime", []);
        }

        [TestCase("PublicStatic", true)]
        [TestCase("InternalStatic", true)]
        [TestCase("PrivateStatic", true)]
        [TestCase("StaticInterface", true)]
        [TestCase("InstanceProperty", false)]
        [TestCase("Constructor", false)]
        [TestCase("Field", false)]
        [TestCase("Method", false)]
        public async Task AutomaticSafeFlattenAllowsOnlyStaticPropertyCustomizedOwner(string shape, bool expected)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("LeafModel", usage: usage,
                properties: [InputFactory.Property("leaf", InputPrimitiveType.String, isRequired: true)]);
            var middle = InputFactory.Model(shape + "Middle", usage: usage,
                properties: [InputFactory.Property("value", inner, isRequired: true)]);
            var input = InputFactory.Model("ParentModel", usage: usage,
                properties: [InputFactory.Property("wrapper", middle, isRequired: true)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, middle, inner],
                compilation: () => Task.FromResult<Compilation>(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var middleModel = generator.Object.TypeFactory.CreateModel(middle)!;
            Assert.IsNotNull(middleModel.CustomCodeView, "The customized owner must actually be loaded.");
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var projections = model.Properties.OfType<FlattenedPropertyProvider>().ToArray();
            Assert.AreEqual(expected ? 1 : 0, projections.Length);
            Assert.AreEqual(expected ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public,
                model.Properties.Single(p => p.Name == "Wrapper").Modifiers);
            if (expected)
            {
                var projected = projections.Single();
                Assert.AreEqual("WrapperValueLeaf", projected.Name);
                CollectionAssert.AreEqual(new[] { "Wrapper", "Value", "Leaf" }, projected.Path.Select(p => p.Name));
                Assert.IsFalse(projected.Path[^1].Modifiers.HasFlag(MethodSignatureModifiers.Static));
                Assert.AreEqual("leaf", projected.Path[^1].WireInfo!.SerializedName);
                Assert.IsNull(projected.WireInfo);
                CollectionAssert.AreEqual(new[] { "wrapperValueLeaf" }, model.Constructors.Single(c =>
                    c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Select(p => p.Name));
                Assert.IsTrue(model.FullConstructor.Signature.Parameters.Any(p => p.Property == projected.Path[0]));
                await CompileFlattenRuntimeAsync(customization, "Sample.StaticOwnerFlattenRuntime", []);
            }
            Assert.DoesNotThrow(() => _ = model.Constructors);
        }

        [TestCase("PublicSibling", false)]
        [TestCase("InternalSibling", false)]
        [TestCase("PrivateSibling", false)]
        [TestCase("StaticHelper", true)]
        [TestCase("InternalStaticHelper", true)]
        [TestCase("PrivateStaticHelper", true)]
        [TestCase("ObsoleteHelper", true)]
        [TestCase("PatchHelper", true)]
        [TestCase("InternalCandidate", false)]
        [TestCase("PrivateCandidate", false)]
        [TestCase("NonWireCandidate", false)]
        [TestCase("WireCandidate", true)]
        public async Task AutomaticSafeFlattenCountsIndependentProperties(string shape, bool expected)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model(shape + "Details", usage: usage,
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var input = InputFactory.Model("Payload", usage: usage,
                properties: [InputFactory.Property("details", inner, isRequired: true)]);
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var innerModel = generator.Object.TypeFactory.CreateModel(inner)!;
            Assert.IsNotNull(innerModel.CustomCodeView, "The customization must actually be loaded.");
            var effective = innerModel.CanonicalView.Properties;
            var helper = effective.Single(p => p.Name == (shape.EndsWith("Sibling", StringComparison.Ordinal) ? "Sibling" :
                shape.EndsWith("Helper", StringComparison.Ordinal) ? "Helper" : shape == "NonWireCandidate" ? "Value" : "Name"));
            Assert.AreEqual(shape.EndsWith("StaticHelper", StringComparison.Ordinal), helper.Modifiers.HasFlag(MethodSignatureModifiers.Static));
            if (shape is "InternalSibling" or "InternalCandidate")
            {
                Assert.IsTrue(helper.Modifiers.HasFlag(MethodSignatureModifiers.Internal));
            }
            if (shape is "PrivateSibling" or "PrivateCandidate")
            {
                Assert.IsTrue(helper.Modifiers.HasFlag(MethodSignatureModifiers.Private));
            }
            if (shape == "NonWireCandidate")
            {
                Assert.IsNull(helper.WireInfo);
                Assert.AreEqual(1, effective.Count);
            }
            if (shape is "WireCandidate" or "InternalCandidate" or "PrivateCandidate")
            {
                Assert.IsNotNull(helper.WireInfo);
                Assert.AreEqual(1, effective.Count, "A customized replacement must count exactly once.");
            }

            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.AreEqual(expected ? 1 : 0, model.Properties.OfType<FlattenedPropertyProvider>().Count());
            var wrapper = model.Properties.Single(p => p.Name == "Details");
            Assert.AreEqual(expected ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public, wrapper.Modifiers);
            Assert.IsNotNull(wrapper.WireInfo);
            Assert.DoesNotThrow(() => _ = model.Constructors);
        }

        [Test]
        public async Task AutomaticSafeFlattenSampleControlsPreserveRuntime(
            [Values("Plain", "StaticHelper", "InternalSibling", "PrivateSibling", "Multiple")] string shape,
            [Values] bool enabled)
        {
            var inner = InputFactory.Model(shape + "Details", properties: shape == "Multiple"
                ? [InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true),
                   InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]
                : [InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true)]);
            var input = InputFactory.Model("Payload", properties:
                [InputFactory.Property("details", inner, isRequired: true)]);
            var customization = await Helpers.GetCompilationFromDirectoryAsync();
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner],
                compilation: () => Task.FromResult(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(enabled);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var flattened = enabled && shape is "Plain" or "StaticHelper";
            Assert.That(model.Properties.OfType<FlattenedPropertyProvider>().Count(), Is.EqualTo(flattened ? 1 : 0));
            var wire = model.Properties.Single(p => p.Name == "Details");
            Assert.That(wire.Modifiers, Is.EqualTo(flattened ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public));
            Assert.That(wire.WireInfo!.SerializedName, Is.EqualTo("details"));
            Assert.That(model.FullConstructor.Signature.Parameters.Any(p => p.Property == wire), Is.True);
            await CompileFlattenRuntimeAsync(customization, "Sample.SafeFlattenPolicyRuntime", [shape, enabled]);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public async Task AutomaticSafeFlattenCompilesAndRoundTripsChainedWireShape(bool enumLeaf, bool customInner)
        {
            var state = InputFactory.StringEnum("State", [("Ready", "ready"), ("Busy", "busy")]);
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("ValueDetails", usage: usage,
                properties: [InputFactory.Property("value", enumLeaf ? state : InputPrimitiveType.Int32, isRequired: true)]);
            var middle = InputFactory.Model("Middle", usage: usage,
                properties: [InputFactory.Property("settings", inner, isRequired: true)]);
            var input = InputFactory.Model("Payload", usage: usage,
                properties: [InputFactory.Property("details", middle, isRequired: true)]);
            var customization = customInner ? await Helpers.GetCompilationFromDirectoryAsync() : null;
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, middle, inner],
                inputEnums: () => enumLeaf ? [state] : [],
                compilation: customization is null ? null : () => Task.FromResult<Compilation>(customization));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            if (customInner)
            {
                Assert.IsNotNull(generator.Object.TypeFactory.CreateModel(inner)!.CustomCodeView);
            }
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var leaf = model.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual("DetailsValue", leaf.Name);
            Assert.AreEqual(3, leaf.Path.Count);
            var factory = generator.Object.TypeFactory.CreateModelFactory([input]);
            Assert.AreEqual("detailsValue", factory.Methods.Single().Signature.Parameters.Single().Name);

            await CompileFlattenRuntimeAsync(customization, "Sample.SafeFlattenRuntime", [enumLeaf]);
        }

        [TestCase(false, false, false, false, false)]
        [TestCase(false, true, false, false, false)]
        [TestCase(false, false, true, false, false)]
        [TestCase(false, false, false, true, false)]
        [TestCase(false, false, true, false, true)]
        [TestCase(false, true, true, false, false)]
        [TestCase(true, false, false, false, false)]
        [TestCase(true, true, false, false, false)]
        [TestCase(true, false, true, false, false)]
        [TestCase(true, false, false, true, false)]
        [TestCase(true, false, true, false, true)]
        [TestCase(true, true, true, false, false)]
        public async Task OptionalFlattenCompilesAndPreservesWireState(bool safe, bool nullableWrapper, bool optionalInner, bool nullableInner, bool optionalOuter)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var state = InputFactory.StringEnum("State", [("Ready", "ready"), ("Busy", "busy")]);
            var extensible = InputFactory.StringEnum("ExtensibleState", [("Ready", "ready"), ("Busy", "busy")], isExtensible: true);
            var models = new List<InputModelType>();
            foreach (var (name, type) in new (string, InputType)[] { ("Scalar", InputPrimitiveType.Int32), ("Fixed", state), ("Extensible", extensible) })
            {
                var inner = InputFactory.Model(name + "Details", usage: usage,
                    properties: [InputFactory.Property("value", type, isRequired: true)]);
                var nested = InputFactory.Property("settings", nullableInner ? new InputNullableType(inner) : inner, isRequired: !optionalInner);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, !safe);
                var middle = InputFactory.Model(name + "Middle", usage: usage, properties: [nested]);
                var wrapper = InputFactory.Property("details", nullableWrapper ? new InputNullableType(middle) : middle,
                    isRequired: nullableWrapper || (optionalInner || nullableInner) && !optionalOuter);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safe);
                var input = InputFactory.Model(name + "Payload", usage: usage, properties: [wrapper,
                    InputFactory.Property("sibling", InputPrimitiveType.String)]);
                models.AddRange([input, middle, inner]);
            }
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => models, inputEnums: () => [state, extensible]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safe);
            foreach (var input in models.Where(m => m.Name.EndsWith("Payload", StringComparison.Ordinal)))
            {
                var model = generator.Object.TypeFactory.CreateModel(input)!;
                var leaf = model.Properties.OfType<FlattenedPropertyProvider>().Single();
                Assert.IsTrue(leaf.Type.IsNullable);
                Assert.IsFalse(leaf.Path[^1].Type.IsNullable, "The required wire scalar must not be lifted.");
                Assert.IsNull(leaf.WireInfo);
                Assert.AreEqual(!optionalInner && (nullableWrapper || nullableInner) ? 1 : 0, model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Count);
            }
            await CompileFlattenRuntimeAsync(null, "Sample.OptionalFlattenRuntime", [safe, nullableWrapper, optionalInner, nullableInner, optionalOuter]);
        }

        [Test]
        public void OptionalFlattenRejectsAmbiguousState(
            [Values("optional-nullable", "optional-multiple", "nested-optional-multiple")] string shape,
            [Values] bool safeFlatten)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("Details", usage: usage, properties: shape == "optional-multiple"
                ? [InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true), InputFactory.Property("other", InputPrimitiveType.String, isRequired: true)]
                : [InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true)]);
            if (shape == "nested-optional-multiple")
            {
                var nested = InputFactory.Property("settings", inner);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(nested, !safeFlatten);
                inner = InputFactory.Model("Middle", usage: usage, properties: [nested,
                    InputFactory.Property("other", InputPrimitiveType.String, isRequired: true)]);
            }
            var wrapper = InputFactory.Property("details", shape == "optional-nullable" ? new InputNullableType(inner) : inner,
                isRequired: shape == "nested-optional-multiple");
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, !safeFlatten);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [inner, InputFactory.Model("Payload", usage: usage, properties: [wrapper])]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(safeFlatten);
            var model = generator.Object.TypeFactory.CreateModel(wrapper.EnclosingType!)!;
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            var storage = model.Properties.Single();
            Assert.That(storage.Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
            Assert.That(storage.WireInfo!.SerializedName, Is.EqualTo("details"));
            Assert.That(model.FullConstructor.Signature.Parameters.Any(p => p.Property == storage), Is.True);
        }

        private static async Task CompileFlattenRuntimeAsync(Compilation? customization, string runtimeType, object[] arguments,
            [System.Runtime.CompilerServices.CallerMemberName] string method = "", bool simplify = true, string? runtimeFixture = null)
        {
            var generator = ScmCodeModelGenerator.Instance;
            var providers = generator.OutputLibrary.TypeProviders
                .Where(provider => provider is not Utf8JsonBinaryContentDefinition and not BinaryContentHelperDefinition).ToArray();
            var trees = providers.Concat(providers.SelectMany(provider => provider.SerializationProviders))
                .Select(provider => new TypeProviderWriter(provider).Write())
                .Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name));
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location)).ToArray();
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
            using var workspace = new AdhocWorkspace();
            var project = workspace.AddProject("SafeFlattenRuntime", LanguageNames.CSharp)
                .WithCompilationOptions(options).AddMetadataReferences(references);
            // The source-view helper also loads generated CodeGen attributes and HTTP helpers.
            // Only append our handwritten customization; those generated helpers already exist.
            var customDirectory = Helpers.GetAssetFileOrDirectoryPath(false, method: method);
            var customTrees = customization?.SyntaxTrees.Where(tree => tree.FilePath.StartsWith(customDirectory, StringComparison.OrdinalIgnoreCase)) ?? [];
            foreach (var tree in trees.Concat(customTrees).Append(CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile(method: runtimeFixture ?? method))))
            {
                project = project.AddDocument(tree.FilePath, tree.GetRoot().WithAdditionalAnnotations(Simplifier.Annotation)).Project;
            }
            var simplifiedTrees = new List<SyntaxTree>();
            foreach (var document in project.Documents)
            {
                var simplified = simplify ? await Simplifier.ReduceAsync(document) : document;
                simplifiedTrees.Add((await simplified.GetSyntaxTreeAsync())!);
            }
            var compilation = CSharpCompilation.Create($"SafeFlattenRuntime{Guid.NewGuid():N}", simplifiedTrees, references, options);
            using var stream = new MemoryStream();
            var emitted = compilation.Emit(stream);
            Assert.IsTrue(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var assembly = Assembly.Load(stream.ToArray());
            Assert.DoesNotThrow(() => assembly.GetType(runtimeType)!.GetMethod("Run")!.Invoke(null, arguments));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public async Task AutomaticSafeFlattenRejectsCustomAndHistoricalViews(bool innerView, bool historical)
        {
            var inner = InputFactory.Model("Details", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var input = InputFactory.Model("Payload", usage: inner.Usage,
                properties: [InputFactory.Property("details", inner, isRequired: true)]);
            Func<Task<Compilation>> source = async () => await Helpers.GetCompilationFromDirectoryAsync(innerView ? "Inner" : "Outer");
            var generator = await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner],
                compilation: historical ? null : source, lastContractCompilation: historical ? source : null);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var customized = generator.Object.TypeFactory.CreateModel(innerView ? inner : input)!;
            Assert.IsNotNull(historical ? customized.LastContractView : customized.CustomCodeView);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AutomaticSafeFlattenUsesGeneratorHook(bool enabled)
        {
            var inner = InputFactory.Model("Details", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)]);
            var input = InputFactory.Model("Payload", usage: inner.Usage,
                properties: [InputFactory.Property("details", inner, isRequired: true)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(enabled);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            var wrapper = model.Properties.Single(p => p.Name == "Details");
            Assert.AreEqual(enabled ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public, wrapper.Modifiers);
            CollectionAssert.AreEqual(enabled ? new[] { "detailsName" } : new[] { "details" },
                model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters.Select(p => p.Name));
            Assert.AreEqual(enabled ? 1 : 0, wrapper.FlattenedProperties.Count);
            Assert.IsTrue(model.FullConstructor.Signature.Parameters.Any(p => p.Property == wrapper));
        }

        [Test]
        public void AutomaticSafeFlattenKeepsPerWrapperPolicy([Values] bool explicitDisabledWrapper)
        {
            var first = InputFactory.Model("FirstDetails", properties: [InputFactory.Property("value", InputPrimitiveType.String)]);
            var second = InputFactory.Model("SecondDetails", properties: [InputFactory.Property("name", InputPrimitiveType.String)]);
            var disabled = InputFactory.Property("second", second);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(disabled, explicitDisabledWrapper);
            var input = InputFactory.Model("Payload", properties: [InputFactory.Property("first", first), disabled]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, first, second],
                createModelCore: model => new SelectiveFlattenModelProvider(model, first));
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;

            CollectionAssert.AreEqual(explicitDisabledWrapper ? new[] { "FirstValue", "Name" } : new[] { "FirstValue" },
                model.Properties.OfType<FlattenedPropertyProvider>().Select(property => property.Name));
            Assert.That(model.Properties.Single(property => property.Name == "Second").Modifiers,
                Is.EqualTo(explicitDisabledWrapper ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public));
        }

        private sealed class SelectiveFlattenModelProvider(InputModelType model, InputModelType enabledModel) : ScmModel(model)
        {
            protected override bool SupportsSafePropertyFlattening(InputModelType inner) =>
                base.SupportsSafePropertyFlattening(inner) && ReferenceEquals(inner, enabledModel);
        }

        [TestCase("name", false, "DetailsName")]
        [TestCase("id", false, "DetailsId")]
        [TestCase("enabled", true, "DetailsEnabled")]
        [TestCase("active", true, "Active")]
        [TestCase("name", false, "WidgetName", "properties", "WidgetProperties")]
        [TestCase("value", false, "NetworkValue", "networkProfile")]
        [TestCase("address", false, "Address", "allowedAddresses")]
        [TestCase("networks", false, "Networks", "networkPolicy")]
        [TestCase("endpointValue", false, "EndpointValue", "serviceEndpoint")]
        [TestCase("policy", false, "Policy", "allowedPolicies")]
        [TestCase("child", false, "Child", "childrenSettings")]
        [TestCase("person", false, "Person", "peopleSettings")]
        [TestCase("mouse", false, "Mouse", "miceSettings")]
        [TestCase("indexes", false, "Indexes", "indexSettings")]
        public void AutomaticSafeFlattenCombinesNames(string leafName, bool boolean, string expectedName, string wrapperName = "details", string innerName = "Details")
        {
            var inner = InputFactory.Model(innerName, usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property(leafName, boolean ? InputPrimitiveType.Boolean : InputPrimitiveType.String, isRequired: true)]);
            var input = InputFactory.Model("Payload", usage: inner.Usage,
                properties: [InputFactory.Property(wrapperName, inner, isRequired: true)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var property = generator.Object.TypeFactory.CreateModel(input)!.Properties.OfType<FlattenedPropertyProvider>().Single();
            Assert.AreEqual(expectedName, property.Name);
            Assert.AreEqual(2, property.Path.Count);
            Assert.IsNull(property.WireInfo);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void AutomaticSafeFlattenCountsRetainedWrappersOnlyOnce(bool explicitInner, bool independentSibling)
        {
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json;
            var inner = InputFactory.Model("ValueDetails", usage: usage,
                properties: [InputFactory.Property("value", InputPrimitiveType.Int32, isRequired: true)]);
            var settings = InputFactory.Property("settings", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(settings, explicitInner);
            var middle = InputFactory.Model("Middle", usage: usage,
                properties: independentSibling ? [settings, InputFactory.Property("other", InputPrimitiveType.String, isRequired: true)] : [settings]);
            var input = InputFactory.Model("Payload", usage: usage,
                properties: [InputFactory.Property("details", middle, isRequired: true)]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, middle, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.AreEqual(independentSibling ? 0 : 1, model.Properties.OfType<FlattenedPropertyProvider>().Count());
            var middleModel = generator.Object.TypeFactory.CreateModel(middle)!;
            var projection = middleModel.Properties.OfType<FlattenedPropertyProvider>().Single();
            var retained = middleModel.Properties.Single(p => p.Name == "Settings");
            Assert.AreEqual(MethodSignatureModifiers.Internal, retained.Modifiers);
            Assert.AreSame(retained, projection.Path[0]);
            Assert.IsNotNull(retained.WireInfo);
            Assert.IsNull(projection.WireInfo);
            if (!independentSibling)
            {
                Assert.AreEqual(3, model.Properties.OfType<FlattenedPropertyProvider>().Single().Path.Count);
            }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void MultipleLeavesRequireExplicitFlatten(bool requested, bool enabled)
        {
            var inner = InputFactory.Model("Details", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("details", inner, isRequired: true);
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, requested);
            var input = InputFactory.Model("Payload", usage: inner.Usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(enabled);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            CollectionAssert.AreEqual(requested ? new[] { "Name", "Count" } : Array.Empty<string>(),
                model.Properties.OfType<FlattenedPropertyProvider>().Select(p => p.Name));
        }

        [TestCase("recursive")]
        [TestCase("collision")]
        [TestCase("collection")]
        [TestCase("nullable")]
        [TestCase("readonly")]
        [TestCase("internal")]
        [TestCase("additional")]
        [TestCase("struct")]
        [TestCase("dynamic")]
        [TestCase("xml")]
        [TestCase("struct-outer")]
        [TestCase("additional-outer")]
        [TestCase("readonly-wrapper")]
        [TestCase("inheritance")]
        [TestCase("nested-xml")]
        [TestCase("nested-custom")]
        [TestCase("multipart")]
        [TestCase("default-leaf")]
        [TestCase("multiple-leaves")]
        [TestCase("empty")]
        public async Task UnsupportedAutomaticSafeFlattenGraphsRetainWrapper(string shape)
        {
            var leaf = InputFactory.Property("name", shape switch
            {
                // Required mutable collections now have compiled positive coverage; nullable
                // collections still need an explicit null/presence API and remain unsafe.
                "collection" => new InputNullableType(InputFactory.Array(InputPrimitiveType.String)),
                "nullable" => new InputNullableType(InputPrimitiveType.String),
                _ => InputPrimitiveType.String
            }, isRequired: true, isReadOnly: shape == "readonly",
                defaultValue: shape == "default-leaf" ? InputFactory.Constant.String("default") : null);
            if (shape == "internal")
            {
                leaf.Update(access: "internal");
            }
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | (shape switch
            {
                "xml" => InputModelTypeUsage.Xml,
                "multipart" => InputModelTypeUsage.Json | InputModelTypeUsage.MultipartFormData,
                _ => InputModelTypeUsage.Json
            });
            var inner = InputFactory.Model("Details", usage: shape == "nested-xml" ? usage | InputModelTypeUsage.Xml : usage, properties: [leaf],
                additionalProperties: shape == "additional" ? InputPrimitiveType.String : null,
                modelAsStruct: shape == "struct", isDynamicModel: shape == "dynamic",
                baseModel: shape == "inheritance" ? InputFactory.Model("BaseDetails", usage: usage) : null);
            // Single-leaf dynamic wrappers now have compiled positive coverage. Patch
            // infrastructure is not a second leaf; two independent typed values still
            // make a dynamic wrapper unsafe for automatic single-leaf flattening.
            if (shape is "multiple-leaves" or "dynamic")
            {
                inner.Update(properties: [leaf, InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true)]);
            }
            else if (shape == "empty")
            {
                inner.Update(properties: []);
            }
            if (shape == "recursive")
            {
                leaf.Update(type: inner);
            }
            var wrapper = InputFactory.Property("details", inner, isRequired: shape != "optional", isReadOnly: shape == "readonly-wrapper");
            var input = InputFactory.Model("Payload", usage: usage, modelAsStruct: shape == "struct-outer",
                additionalProperties: shape == "additional-outer" ? InputPrimitiveType.String : null, properties: shape == "collision"
                ? [wrapper, InputFactory.Property("detailsName", InputPrimitiveType.String, isRequired: true)] : [wrapper]);
            var generator = shape == "nested-custom"
                ? await MockHelpers.LoadMockGeneratorAsync(inputModels: () => [input, inner],
                    compilation: async () => await Helpers.GetCompilationFromDirectoryAsync("Inner", method: nameof(AutomaticSafeFlattenRejectsCustomAndHistoricalViews)))
                : MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(true);
            var model = generator.Object.TypeFactory.CreateModel(input)!;
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            Assert.AreEqual(MethodSignatureModifiers.Public, model.Properties.Single(p => p.Name == "Details").Modifiers);
            Assert.DoesNotThrow(() => _ = model.Constructors);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ExplicitFlatteningDoesNotDependOnSafeFlattenPolicy(bool requested, bool enabled)
        {
            var inner = InputFactory.Model("Details", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("name", InputPrimitiveType.String, isRequired: true),
                    InputFactory.Property("count", InputPrimitiveType.Int32, isRequired: true)]);
            var wrapper = InputFactory.Property("properties", inner, isRequired: true);
            if (requested)
            {
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            }
            var input = InputFactory.Model("Payload", usage: inner.Usage, properties: [wrapper]);
            var generator = MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            generator.Protected().Setup<bool>("EnableSafeFlatten").Returns(enabled);
            Assert.AreEqual(enabled, ScmCodeModelGenerator.Instance.IsSafeFlattenEnabled);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;
            var property = model.Properties.Single(p => p.Name == "Properties");
            var constructor = model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public));
            var factory = ScmCodeModelGenerator.Instance.TypeFactory.CreateModelFactory([input]);

            Assert.AreEqual(requested ? MethodSignatureModifiers.Internal : MethodSignatureModifiers.Public, property.Modifiers);
            CollectionAssert.AreEqual(requested ? new[] { "name", "count" } : new[] { "properties" }, constructor.Signature.Parameters.Select(p => p.Name));
            CollectionAssert.AreEqual(constructor.Signature.Parameters.Select(p => p.Name), factory.Methods.Single().Signature.Parameters.Select(p => p.Name));
            Assert.AreEqual(requested ? 2 : 0, property.FlattenedProperties.Count);
            Assert.IsTrue(model.FullConstructor.Signature.Parameters.Any(p => p.Property == property));
            foreach (var leaf in property.FlattenedProperties)
            {
                Assert.IsNull(leaf.WireInfo, "Only the internal wrapper participates in serialization.");
                Assert.AreSame(property, leaf.Path[0]);
                Assert.AreEqual(2, leaf.Path.Count);
            }
        }

        [TestCase("recursive")]
        [TestCase("collision")]
        [TestCase("collection")]
        [TestCase("nullable-leaf")]
        [TestCase("optional-leaf")]
        [TestCase("readonly-leaf")]
        [TestCase("struct-wrapper")]
        [TestCase("struct-outer")]
        [TestCase("internal-leaf")]
        [TestCase("unmarked-nested")]
        public void UnsupportedExplicitFlattenGraphsRetainWireProperty(string shape)
        {
            var inner = InputFactory.Model("Details", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Output | InputModelTypeUsage.Json,
                modelAsStruct: shape == "struct-wrapper",
                properties: [InputFactory.Property("name", shape switch
                {
                    "collection" => new InputNullableType(InputFactory.Array(InputPrimitiveType.String)),
                    "nullable-leaf" => new InputNullableType(InputPrimitiveType.String),
                    "unmarked-nested" => InputFactory.Model("Nested", properties: [InputFactory.Property("value", InputPrimitiveType.String, isRequired: true)]),
                    _ => InputPrimitiveType.String
                }, isRequired: shape != "optional-leaf", isReadOnly: shape == "readonly-leaf")]);
            if (shape == "internal-leaf")
            {
                var secret = InputFactory.Property("secret", InputPrimitiveType.String, isRequired: true);
                secret.Update(access: "internal");
                inner.Update(properties: [.. inner.Properties, secret]);
            }
            var wrapper = InputFactory.Property("properties", shape == "nullable-wrapper" ? new InputNullableType(inner) : inner, isRequired: shape != "optional");
            typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(wrapper, true);
            if (shape == "recursive")
            {
                inner.Properties[0].Update(type: inner);
                typeof(InputModelProperty).GetProperty(nameof(InputModelProperty.Flatten))!.SetValue(inner.Properties[0], true);
            }
            var input = InputFactory.Model("Payload", usage: inner.Usage, modelAsStruct: shape == "struct-outer", properties: shape == "collision"
                ? [wrapper, InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)] : [wrapper]);
            MockHelpers.LoadMockGenerator(inputModels: () => [input, inner]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;
            if (shape == "optional-leaf")
            {
                // Retain the original case and wire/constructor assertions. A nonnullable
                // optional scalar is now supported; null denotes undefined, not JSON null.
                var projection = model.Properties.OfType<FlattenedPropertyProvider>().Single();
                Assert.AreSame(model.Properties.Single(p => p.Name == "Properties"), projection.Path[0]);
                Assert.AreEqual("name", projection.Path[^1].WireInfo!.SerializedName);
                Assert.IsNull(projection.WireInfo);
                Assert.IsTrue(projection.Type.IsNullable);
                Assert.IsEmpty(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)).Signature.Parameters);
                return;
            }
            Assert.IsEmpty(model.Properties.OfType<FlattenedPropertyProvider>());
            Assert.AreEqual(MethodSignatureModifiers.Public, model.Properties.Single(p => p.Name == "Properties").Modifiers);
            Assert.DoesNotThrow(() => _ = model.Constructors);
        }

        [TestCase(InputModelTypeUsage.Input, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Output, "WidgetContent")]
        [TestCase(InputModelTypeUsage.Input | InputModelTypeUsage.Output, "WidgetContent")]
        public void RequestSuffixUsageIsReflectedInGeneratedCode(InputModelTypeUsage usage, string expectedName)
        {
            var input = InputFactory.Model("WidgetRequest",
                usage: usage | InputModelTypeUsage.Json,
                properties: [InputFactory.Property("serviceRequest", InputPrimitiveType.String)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [input]);
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(input)!;
            var code = new TypeProviderWriter(model).Write().Content;

            Assert.AreEqual(Helpers.GetExpectedFromFile(usage.ToString()).ReplaceLineEndings("\n"), code);
            Assert.AreEqual($"{expectedName}.cs", System.IO.Path.GetFileName(model.RelativeFilePath));
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
        }

        [TestCase("WidgetContent", "Sample.Models", true, "WidgetRequest", false)]
        [TestCase("WidgetContent", "Sample.Models", true, "WidgetRequest", true)]
        [TestCase("WidgetContent", "Other.Models", true, "WidgetContent", false)]
        [TestCase("WidgetContent", "Other.Models", true, "WidgetContent", true)]
        [TestCase("IpContent", "Sample.Models", false, "IPRequest", false)]
        [TestCase("IpContent", "Sample.Models", true, "IPContent", true)]
        public void ModelSuffixDoesNotCollideWithClient(
            string clientName, string clientNamespace, bool exactName, string expectedName, bool clientFirst)
        {
            var input = InputFactory.Model(clientName.StartsWith("Ip", StringComparison.Ordinal) ? "IpRequest" : "WidgetRequest",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputClient = InputFactory.Client(clientName, clientNamespace: clientNamespace, isExactName: exactName);
            MockHelpers.LoadMockGenerator(inputModels: () => [input], clients: () => [inputClient]);
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            ClientProvider? client = clientFirst ? factory.CreateClient(inputClient) : null;
            var model = factory.CreateModel(input)!;
            client ??= factory.CreateClient(inputClient)!;

            Assert.AreEqual(expectedName, model.Name);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(client, factory.CSharpTypeMap[client.Type]);
            Assert.AreNotEqual(model.Type, client.Type);
        }

        [TestCase("GadgetClient", "WidgetResponse", "WidgetResponse", "WidgetResult")]
        [TestCase("WidgetContent", "WidgetRequest", "WidgetRequest", "CustomizedContent")]
        public async Task ModelSuffixDoesNotCollideWithCustomizedClient(
            string clientName, string modelName, string expectedName, string expectedClientName)
        {
            var input = InputFactory.Model(modelName, usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            var inputClient = InputFactory.Client(clientName, clientNamespace: "Sample.Models", isExactName: true);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [input],
                clients: () => [inputClient],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var factory = ScmCodeModelGenerator.Instance.TypeFactory;
            var model = factory.CreateModel(input)!;
            var client = factory.CreateClient(inputClient)!;

            Assert.AreEqual(expectedName, model.Name);
            Assert.AreEqual(expectedClientName, client.Name);
            Assert.IsNull(model.CustomCodeView);
            Assert.AreSame(model, factory.CSharpTypeMap[model.Type]);
            Assert.AreSame(client, factory.CSharpTypeMap[client.Type]);
        }

        [Test]
        public void ModelSuffixFallbackDoesNotCollideWithClient()
        {
            var input = InputFactory.Model("WidgetRequest", usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);
            MockHelpers.LoadMockGenerator(inputModels: () => [input], clients: () =>
            [
                InputFactory.Client("WidgetContent", clientNamespace: "Sample.Models", isExactName: true),
                InputFactory.Client("WidgetRequest", clientNamespace: "Sample.Models", isExactName: true)
            ]);

            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(input)!;

            Assert.AreEqual("WidgetRequest1", model.Name);
        }

        [TestCase(false, "json")]
        [TestCase(true, "json")]
        [TestCase(false, "xml")]
        [TestCase(true, "xml")]
        [TestCase(false, "multipart")]
        [TestCase(true, "multipart")]
        [TestCase(false, "dynamic")]
        [TestCase(true, "dynamic")]
        [TestCase(true, "dynamic-array")]
        [TestCase(true, "additional")]
        [TestCase(false, "json", true)]
        [TestCase(true, "json", true)]
        [TestCase(false, "xml", true)]
        [TestCase(true, "xml", true)]
        [TestCase(false, "dynamic", true)]
        [TestCase(true, "dynamic", true)]
        [TestCase(false, "dynamic-derived")]
        [TestCase(true, "dynamic-derived")]
        [TestCase(false, "dynamic-derived", true)]
        [TestCase(true, "dynamic-derived", true)]
        public async Task ExperimentalPropertySuppressionsAreScoped(bool experimentalValueType, string format, bool isNullable = false)
        {
            var formatUsage = format switch
            {
                "xml" => InputModelTypeUsage.Xml,
                "multipart" => InputModelTypeUsage.MultipartFormData,
                _ => InputModelTypeUsage.Json
            };
            var usage = InputModelTypeUsage.Input | InputModelTypeUsage.Output | formatUsage;
            var value = InputFactory.Experimental(InputFactory.Model("PreviewValue",
                usage: format == "multipart" ? InputModelTypeUsage.Json : usage,
                isDynamicModel: format.StartsWith("dynamic", StringComparison.Ordinal)), "TYPE001");
            InputType propertyType = format == "dynamic-array"
                ? InputFactory.Array(value)
                : experimentalValueType && format != "additional" ? value : InputPrimitiveType.String;
            if (isNullable)
            {
                propertyType = new InputNullableType(propertyType);
            }
            var property = InputFactory.Experimental(
                InputFactory.Property("preview", propertyType,
                    serializationOptions: InputFactory.Serialization.Options(
                        xml: InputFactory.Serialization.Xml("preview"),
                        multipart: InputFactory.Serialization.Multipart("preview", isFilePart: false, defaultContentTypes: ["application/json"]))),
                "PROPERTY001");
            var stableProperty = InputFactory.Property("stable", InputPrimitiveType.String,
                serializationOptions: InputFactory.Serialization.Options(xml: InputFactory.Serialization.Xml("stable")));
            var baseModel = format == "dynamic-derived"
                ? InputFactory.Model("BasePayload", properties: [property], usage: usage)
                : null;
            var input = InputFactory.Model("Payload",
                properties: baseModel is null ? [property, stableProperty] : [stableProperty],
                usage: usage,
                isDynamicModel: format.StartsWith("dynamic", StringComparison.Ordinal),
                additionalProperties: format == "additional" ? value : null,
                baseModel: baseModel);
            var inputModels = new List<InputModelType> { input };
            if (experimentalValueType)
            {
                inputModels.Add(value);
            }
            if (baseModel is not null)
            {
                inputModels.Add(baseModel);
            }
            MockHelpers.LoadMockGenerator(inputModels: () => inputModels);
            var generator = ScmCodeModelGenerator.Instance;
            var model = generator.TypeFactory.CreateModel(input)!;
            var serialization = model.SerializationProviders.Single(provider => format == "multipart"
                ? provider is MultipartFormDataSerializationDefinition : provider is MrwSerializationTypeDefinition);
            foreach (var provider in new[] { model, serialization })
            {
                Assert.IsFalse(provider.DisabledFileWarnings.Any(suppression =>
                    suppression.Code.ToDisplayString() == Snippet.Literal("PROPERTY001").ToDisplayString() ||
                    suppression.Code.ToDisplayString() == Snippet.Literal("TYPE001").ToDisplayString()));
            }
            var code = new TypeProviderWriter(serialization).Write().Content;
            var disable = code.IndexOf("#pragma warning disable PROPERTY001", StringComparison.Ordinal);
            var restore = code.IndexOf("#pragma warning restore PROPERTY001", StringComparison.Ordinal);
            var writeMethod = format switch { "xml" => "void XmlModelWriteCore(", "multipart" => "ToMultipartFormContent(", _ => "void JsonModelWriteCore(" };
            Assert.Greater(disable, code.IndexOf(writeMethod, StringComparison.Ordinal));
            Assert.Greater(restore, code.IndexOf("Preview", disable, StringComparison.Ordinal));
            Assert.Less(restore, code.IndexOf("Optional.IsDefined(Stable)", StringComparison.Ordinal));

            if (isNullable && format != "xml")
            {
                var propertyModel = baseModel is null ? model : generator.TypeFactory.CreateModel(baseModel)!;
                var presence = ScmModel.GetNullablePropertyPresence(propertyModel.Properties.Single(p => p.Name == "Preview"));
                Assert.That(presence, Is.Not.Null);
                StringAssert.Contains(presence!.Name, code[disable..restore]);
            }

            var providers = generator.OutputLibrary.TypeProviders
                .Where(provider => provider is not Utf8JsonBinaryContentDefinition and not BinaryContentHelperDefinition)
                .ToArray();
            var trees = providers.Concat(providers.SelectMany(provider => provider.SerializationProviders))
                .Select(provider => new TypeProviderWriter(provider).Write())
                .Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.Name));
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location)).ToArray();
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error);
            using var workspace = new AdhocWorkspace();
            var project = workspace.AddProject("ScopedExperimentalProperties", LanguageNames.CSharp)
                .WithCompilationOptions(options).AddMetadataReferences(references);
            foreach (var tree in trees.Append(CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile("Context"))))
            {
                project = project.AddDocument(tree.FilePath, tree.GetRoot().WithAdditionalAnnotations(Simplifier.Annotation)).Project;
            }
            var simplifiedTrees = new List<SyntaxTree>();
            foreach (var document in project.Documents)
            {
                var simplified = await Simplifier.ReduceAsync(document);
                simplifiedTrees.Add((await simplified.GetSyntaxTreeAsync())!);
            }
            var compilation = CSharpCompilation.Create("ScopedExperimentalProperties", simplifiedTrees, references, options);
            Assert.IsEmpty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => $"{diagnostic} [{diagnostic.Location.SourceTree?.GetText().ToString(diagnostic.Location.SourceSpan)}]"));

            var consumer = CSharpSyntaxTree.ParseText(Helpers.GetExpectedFromFile());
            var errors = compilation.AddSyntaxTrees(consumer).GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.IsTrue(errors.Any(diagnostic => diagnostic.Id == "PROPERTY001"));
            Assert.IsTrue(errors.All(diagnostic => diagnostic.Location.SourceTree == consumer));
        }

        [Test]
        public void ExperimentalModelAttributeIsNotRepeatedOnSerializationPartials()
        {
            var property = InputFactory.Experimental(InputFactory.Property("value", InputPrimitiveType.String), "PROPERTY001");
            var inputModel = InputFactory.Experimental(InputFactory.Model("Payload", properties: [property]), "MODEL001", "DEP001");
            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            Assert.AreEqual(1, model.Attributes.Count(a => a.Type.Equals(typeof(ExperimentalAttribute))));
            Assert.IsNotEmpty(model.SerializationProviders);
            foreach (var serialization in model.SerializationProviders)
            {
                Assert.IsFalse(serialization.Attributes.Any(a => a.Type.Equals(typeof(ExperimentalAttribute))));
                CollectionAssert.AreEqual(
                    new[] { "DEP001" }.Select(id => Snippet.Literal(id).ToDisplayString()),
                    serialization.DisabledFileWarnings.Select(s => s.Code.ToDisplayString()));
                StringAssert.DoesNotContain("#pragma warning disable MODEL001", new TypeProviderWriter(serialization).Write().Content);
            }
        }

        private sealed class DerivedScmModelProvider : ScmModel
        {
            public DerivedScmModelProvider(InputModelType inputModel) : base(inputModel)
            {
            }
        }

        [SetUp]
        public void SetUp()
        {
            MockHelpers.LoadMockGenerator();
        }

        [Test]
        public void CanBeInherited()
        {
            var provider = new DerivedScmModelProvider(InputFactory.Model("model"));

            Assert.IsInstanceOf<ScmModel>(provider);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalNullablePropertiesTrackPresenceWithoutChangingConstructorSignatures(bool isDynamic)
        {
            var inputModel = InputFactory.Model("model", isDynamicModel: isDynamic, properties:
            [
                InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String)),
                InputFactory.Property("number", new InputNullableType(InputPrimitiveType.Int32)),
                InputFactory.Property("child", new InputNullableType(InputFactory.Model("child"))),
                InputFactory.Property("optionalText", InputPrimitiveType.String),
                InputFactory.Property("requiredText", new InputNullableType(InputPrimitiveType.String), isRequired: true)
            ]);
            var model = new ScmModel(inputModel);

            foreach (var name in new[] { "Text", "Number", "Child" })
            {
                var property = model.Properties.Single(p => p.Name == name);
                Assert.That(property.Body, Is.InstanceOf<MethodPropertyBody>());
                Assert.That(property.BackingField, Is.Not.Null);
                Assert.That(property.BackingField!.Type, Is.EqualTo(property.Type));
                Assert.That(property.BackingField.WireInfo, Is.Null);
                Assert.That(property.Body.HasSetter, Is.True);
                Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Modifiers, Is.EqualTo(FieldModifiers.Private));
            }
            Assert.That(model.Properties.Single(p => p.Name == "OptionalText").Body, Is.InstanceOf<AutoPropertyBody>());
            Assert.That(model.Properties.Single(p => p.Name == "RequiredText").Body, Is.InstanceOf<AutoPropertyBody>());
            Assert.That(model.FullConstructor.Signature.Parameters.Count, Is.EqualTo(6));
            Assert.That(model.FullConstructor.Signature.Parameters.Take(5).Select(p => p.Type),
                Is.EqualTo(model.Properties.Where(p => p.WireInfo != null).Select(p => p.Type)));
            Assert.That(model.Constructors.Single(c => c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public))
                .Signature.Parameters.Select(p => p.Name), Is.EqualTo(new[] { "requiredText" }));
        }

        [Test]
        public void OptionalNullableOutputPropertyTracksPresenceWithoutAddingSetter()
        {
            var inputModel = InputFactory.Model("model", usage: InputModelTypeUsage.Output | InputModelTypeUsage.Json, properties:
            [
                InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String), isReadOnly: true)
            ]);
            var model = new ScmModel(inputModel);
            var property = model.Properties.Single();

            Assert.That(property.BackingField, Is.Not.Null);
            Assert.That(property.Body.HasSetter, Is.False);
            Assert.That(model.FullConstructor.Signature.Parameters.Count, Is.EqualTo(2));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Modifiers, Is.EqualTo(FieldModifiers.Private));
        }

        [Test]
        public void OptionalNullableInheritedPresenceIsPrivateProtected(
            [Values(false, true)] bool isDynamic,
            [Values(false, true)] bool overridesProperty,
            [Values(0, 1, 3)] int intermediateModelCount)
        {
            var baseModel = InputFactory.Model("baseModel", isDynamicModel: isDynamic, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var inputs = new List<InputModelType> { baseModel };
            var ancestor = baseModel;
            for (var index = 0; index < intermediateModelCount; index++)
            {
                ancestor = InputFactory.Model($"middleModel{index}", baseModel: ancestor, properties:
                    [InputFactory.Property($"middleText{index}", new InputNullableType(InputPrimitiveType.String))],
                    isDynamicModel: isDynamic);
                inputs.Add(ancestor);
            }
            var leafProperties = new List<InputModelProperty>
            {
                InputFactory.Property("leafText", new InputNullableType(InputPrimitiveType.String))
            };
            if (overridesProperty)
            {
                leafProperties.Add(InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String)));
            }
            var leafModel = InputFactory.Model("leafModel", baseModel: ancestor,
                properties: leafProperties, isDynamicModel: isDynamic);
            inputs.Add(leafModel);
            MockHelpers.LoadMockGenerator(inputModels: () => inputs);
            var generator = ScmCodeModelGenerator.Instance;
            var leaf = (ScmModel)generator.TypeFactory.CreateModel(leafModel)!;
            var models = inputs.Select(input => (ScmModel)generator.TypeFactory.CreateModel(input)!).ToArray();
            var inheritedPresence = models[..^1]
                .SelectMany(model => model.Fields.Where(field => field.Type.Equals(typeof(bool)))).ToArray();

            Assert.That(inheritedPresence, Has.Length.EqualTo(intermediateModelCount + 1));
            Assert.That(inheritedPresence.Select(field => field.Modifiers),
                Is.All.EqualTo(FieldModifiers.Private | FieldModifiers.Protected));
            var leafPresence = ScmModel.GetNullablePropertyPresence(leaf.Properties.Single(property => property.Name == "LeafText"))!;
            Assert.That(leafPresence.Modifiers, Is.EqualTo(FieldModifiers.Private));
            var serialization = (MrwSerializationTypeDefinition)leaf.SerializationProviders.Single();
            var returnStatement = (ExpressionStatement)serialization.BuildDeserializationMethod().BodyStatements!.Last();
            var newInstance = (NewInstanceExpression)((KeywordExpression)returnStatement.Expression).Expression!;
            Assert.That(newInstance.InitExpression!.Values.Keys,
                Is.EquivalentTo(inheritedPresence.Append(leafPresence).Select(field => field.AsValueExpression)));
        }

        [Test]
        public void OptionalNullablePresenceIsPrivateProtectedForUnknownDiscriminatorVariant()
        {
            var input = InputFactory.Model("model", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))
            ]);
            MockHelpers.LoadMockGenerator(inputModels: () => [input]);
            var generator = ScmCodeModelGenerator.Instance;
            var model = (ScmModel)generator.TypeFactory.CreateModel(input)!;
            var presence = ScmModel.GetNullablePropertyPresence(model.Properties.Single(property => property.Name == "Text"))!;

            Assert.That(input.DerivedModels, Is.Empty);
            Assert.That(presence.Modifiers, Is.EqualTo(FieldModifiers.Private | FieldModifiers.Protected));
            var unknown = generator.TypeFactory.CreateModel(input.DiscriminatedSubtypes["unknown"])!;
            var serialization = (MrwSerializationTypeDefinition)unknown.SerializationProviders.Single();
            var returnStatement = (ExpressionStatement)serialization.BuildDeserializationMethod().BodyStatements!.Last();
            var newInstance = (NewInstanceExpression)((KeywordExpression)returnStatement.Expression).Expression!;
            Assert.That(newInstance.InitExpression!.Values.Keys, Does.Contain(presence.AsValueExpression));
        }

        [Test]
        public void OptionalNullableExtensibleEnumDiscriminatorPreservesInternalSetter()
        {
            var reasonEnum = InputFactory.StringEnum(
                "warningReason",
                [("quotaExceeded", "quotaExceeded")],
                isExtensible: true);
            var nullableReason = new InputNullableType(reasonEnum);
            var derivedModel = InputFactory.Model(
                "quotaWarning",
                discriminatedKind: "quotaExceeded",
                properties: [InputFactory.Property("reason", nullableReason, isRequired: false, isDiscriminator: true)]);
            var baseModelInput = InputFactory.Model(
                "discoveryWarning",
                properties: [InputFactory.Property("reason", nullableReason, isRequired: false, isDiscriminator: true)],
                discriminatedModels: new Dictionary<string, InputModelType> { { "quotaExceeded", derivedModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModelInput, derivedModel], inputEnums: () => [reasonEnum]);
            var baseModel = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(baseModelInput)!;

            var discriminator = baseModel.Properties.Single(p => p.Name == "Reason");
            Assert.That(discriminator.Modifiers, Is.EqualTo(MethodSignatureModifiers.Public));
            Assert.That(discriminator.Body, Is.InstanceOf<MethodPropertyBody>());
            var body = (MethodPropertyBody)discriminator.Body;
            Assert.That(body.HasSetter, Is.True);
            Assert.That(body.SetterModifiers, Is.EqualTo(MethodSignatureModifiers.Internal));

            var content = new TypeProviderWriter(baseModel).Write().Content;
            StringAssert.Contains("internal set", content);
        }

        [Test]
        public void OptionalNullablePresenceFieldsDoNotCollideWithOtherBackingFields()
        {
            var model = new ScmModel(InputFactory.Model("model", properties:
            [
                InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String)),
                InputFactory.Property("textIsDefined", new InputNullableType(InputPrimitiveType.String))
            ]));

            Assert.That(model.Fields.Select(f => f.Name), Is.Unique);
            Assert.That(model.Properties.Select(p => p.BackingField!.Type), Is.All.EqualTo(model.Properties[0].Type));
            Assert.That(ScmModel.GetNullablePropertyPresence(model.Properties[0])!.Name, Is.EqualTo("_textIsDefined1"));
        }

        [Test]
        public void OptionalNullableFieldsPreserveDeclarationOrder(
            [Values(false, true)] bool isDynamic,
            [Values(0, 1, 128)] int propertyCount)
        {
            var model = new ScmModel(InputFactory.Model("model", isDynamicModel: isDynamic,
                additionalProperties: InputPrimitiveType.String,
                properties: Enumerable.Range(0, propertyCount)
                    .Select(i => InputFactory.Property($"text{i}", new InputNullableType(InputPrimitiveType.String))).ToArray()));
            var nullableProperties = model.Properties.Where(p => ScmModel.GetNullablePropertyPresence(p) is not null).ToArray();
            var expectedFields = nullableProperties
                .SelectMany(p => new[] { p.BackingField!, ScmModel.GetNullablePropertyPresence(p)! }).ToArray();
            var presenceFieldSet = expectedFields.ToHashSet();

            Assert.That(nullableProperties, Has.Length.EqualTo(propertyCount));
            Assert.That(model.Fields.Select(f => f.Name), Is.Unique);
            Assert.That(model.Fields.Where(presenceFieldSet.Contains), Is.EqualTo(expectedFields));
            Assert.That(model.Fields, Does.Contain(model.Properties.Single(p => p.IsAdditionalProperties).BackingField));
            Assert.That(model.Fields.Count(f => f.Name.EndsWith("IsDefined", StringComparison.Ordinal)), Is.EqualTo(propertyCount));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalNullableBackingFieldsDoNotCollideWithAdditionalProperties(bool isDynamic)
        {
            var model = new ScmModel(InputFactory.Model("model", isDynamicModel: isDynamic,
                additionalProperties: InputPrimitiveType.String, properties:
                [
                    InputFactory.Property("additionalStringProperties", new InputNullableType(InputPrimitiveType.String)),
                    InputFactory.Property("additionalStringPropertiesIsDefined", new InputNullableType(InputPrimitiveType.String))
                ]));

            var property = model.Properties.Single(p => p.Name == "AdditionalStringProperties");
            Assert.That(property.BackingField!.Name, Is.EqualTo("_additionalStringProperties1"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo("_additionalStringPropertiesIsDefined1"));
            Assert.That(model.Fields.Select(f => f.Name), Is.Unique);
            Assert.That(model.Fields, Does.Contain(property.BackingField));
            Assert.That(model.Properties.Single(p => p.IsAdditionalProperties).BackingField!.Type.IsDictionary, Is.True);
        }

        [Test]
        public async Task OptionalNullableFieldsDoNotHideInheritedCustomFields()
        {
            var baseModel = InputFactory.Model("baseModel");
            var middleModel = InputFactory.Model("middleModel", baseModel: baseModel);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: middleModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [baseModel, middleModel, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var customFields = model.BaseModelProvider!.BaseModelProvider!.CustomCodeView!.Fields;

            Assert.That(customFields.Select(f => f.Name), Is.EquivalentTo(new[]
            {
                "_text", "_text1", "_text2", "_text4",
                "_textIsDefined", "_textIsDefined1", "_textIsDefined2", "_textIsDefined4"
            }));
            Assert.That(model.Fields.Select(f => f.Name).Intersect(customFields.Select(f => f.Name)), Is.Empty);
            var property = model.Properties.Single();
            Assert.That(property.BackingField!.Name, Is.EqualTo("_text3"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo("_textIsDefined3"));
        }

        [Test]
        public async Task OptionalNullableFieldsDoNotCollideWithCustomProperties()
        {
            var baseModel = InputFactory.Model("baseModel");
            var middleModel = InputFactory.Model("middleModel", baseModel: baseModel);
            var derivedModel = InputFactory.Model("model", baseModel: middleModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var customCompilation = await Helpers.GetCompilationFromDirectoryAsync();
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [baseModel, middleModel, derivedModel],
                compilation: () => Task.FromResult(customCompilation));
            var generator = ScmCodeModelGenerator.Instance;
            var model = (ScmModel)generator.TypeFactory.CreateModel(derivedModel)!;
            var generatedTrees = new[] { baseModel, middleModel, derivedModel }
                .Select(input => generator.TypeFactory.CreateModel(input)!)
                .Select(provider => CSharpSyntaxTree.ParseText(new TypeProviderWriter(provider).Write().Content))
                .ToArray();
            var compilation = customCompilation.AddSyntaxTrees(generatedTrees);

            Assert.That(compilation.GetDiagnostics().Where(diagnostic =>
                diagnostic.Severity == DiagnosticSeverity.Error &&
                generatedTrees.Contains(diagnostic.Location.SourceTree)), Is.Empty);
            var property = model.Properties.Single();
            Assert.That(property.BackingField!.Name, Is.EqualTo("_text2"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo("_textIsDefined2"));
        }

        [TestCase("URL", "_url", "_urlIsDefined")]
        [TestCase("IPAddress", "_ipAddress", "_ipAddressIsDefined")]
        [TestCase("class", "_class", "_classIsDefined")]
        public void OptionalNullableFieldsUseVariableNames(string name, string backingName, string presenceName)
        {
            var model = new ScmModel(InputFactory.Model("model", properties:
                [InputFactory.Property(name, new InputNullableType(InputPrimitiveType.String))]));
            var property = model.Properties.Single();

            Assert.That(property.BackingField!.Name, Is.EqualTo(backingName));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo(presenceName));
        }

        [Test]
        public void OptionalNullableFieldsDoNotHideInheritedGeneratedProperties(
            [Values(0, 1, 3)] int intermediateModelCount,
            [Values(0, 1, 3)] int collisionCount)
        {
            var ancestorProperties = Enumerable.Range(0, collisionCount)
                .SelectMany(index =>
                {
                    var suffix = index == 0 ? "" : index.ToString();
                    return new[]
                    {
                        InputFactory.Property($"_text{suffix}", InputPrimitiveType.String, isExactName: true),
                        InputFactory.Property($"_textIsDefined{suffix}", InputPrimitiveType.String, isExactName: true)
                    };
                }).ToArray();
            var baseModel = InputFactory.Model("baseModel", properties: ancestorProperties);
            var inputs = new List<InputModelType> { baseModel };
            var ancestor = baseModel;
            for (var index = 0; index < intermediateModelCount; index++)
            {
                ancestor = InputFactory.Model($"middleModel{index}", baseModel: ancestor, properties: []);
                inputs.Add(ancestor);
            }
            var derivedModel = InputFactory.Model("derivedModel", baseModel: ancestor, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            inputs.Add(derivedModel);
            MockHelpers.LoadMockGenerator(inputModels: () => inputs);
            var generator = ScmCodeModelGenerator.Instance;
            var models = inputs.Select(input => generator.TypeFactory.CreateModel(input)!).ToArray();
            var trees = models.Select(provider =>
                CSharpSyntaxTree.ParseText(new TypeProviderWriter(provider).Write().Content)).ToArray();
            var references = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
            // Serialization partials, which read presence flags, are not included in this compilation.
            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, generalDiagnosticOption: ReportDiagnostic.Error)
                .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { ["CS0414"] = ReportDiagnostic.Suppress });
            var compilation = CSharpCompilation.Create("InheritedGeneratedPropertyCollisions", trees, references,
                options);

            Assert.That(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error), Is.Empty);
            Assert.That(models[0].CanonicalView.Properties.Select(property => property.Name),
                Is.EquivalentTo(ancestorProperties.Select(property => property.Name)));
            var property = models[^1].Properties.Single();
            var expectedSuffix = collisionCount == 0 ? "" : collisionCount.ToString();
            Assert.That(property.BackingField!.Name, Is.EqualTo($"_text{expectedSuffix}"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Name, Is.EqualTo($"_textIsDefined{expectedSuffix}"));
        }

        [Test]
        public void OptionalNullableReadonlyStructDoesNotAddMutableFields()
        {
            var model = new ScmModel(InputFactory.Model("model", modelAsStruct: true, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]));
            var property = model.Properties.Single();

            Assert.That(model.DeclarationModifiers.HasFlag(TypeSignatureModifiers.ReadOnly), Is.True);
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.Null);
            Assert.That(property.BackingField, Is.Null);
            Assert.That(property.Body.HasSetter, Is.False);
            Assert.That(model.Fields.All(f => f.Modifiers.HasFlag(FieldModifiers.ReadOnly)), Is.True);
        }

        [Test]
        public void OptionalNullableBackingFieldDoesNotHideInheritedPresence()
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var middleModel = InputFactory.Model("middleModel", baseModel: baseModel);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: middleModel, properties:
                [InputFactory.Property("textIsDefined", new InputNullableType(InputPrimitiveType.String))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, middleModel, derivedModel]);
            var provider = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var baseProperty = provider.BaseModelProvider!.BaseModelProvider!.Properties.Single();
            var property = provider.Properties.Single();

            Assert.That(property.BackingField!.Name, Is.Not.EqualTo(ScmModel.GetNullablePropertyPresence(baseProperty)!.Name));
            Assert.That(provider.Fields.Select(f => f.Name), Is.Unique);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalNullableOverrideSharesBasePresence(bool narrowed)
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: baseModel, properties:
                [InputFactory.Property("text", new InputNullableType(narrowed ? InputFactory.Literal.String("value") : InputPrimitiveType.String))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, derivedModel]);
            var provider = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var baseProperty = provider.BaseModelProvider!.Properties.Single();
            var property = provider.Properties.Single();

            Assert.That(ScmModel.GetNullablePropertyPresence(property),
                Is.SameAs(ScmModel.GetNullablePropertyPresence(baseProperty)));
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.Not.Null);
            Assert.That(ScmModel.GetNullablePropertyPresence(property)!.Modifiers,
                Is.EqualTo(FieldModifiers.Private | FieldModifiers.Protected));
            Assert.That(provider.Fields, Is.Empty);
            Assert.That(property.Body, Is.InstanceOf<MethodPropertyBody>());
        }

        [Test]
        public void OptionalNullableOverrideThroughIntermediateModelSharesBasePresence()
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var middleModel = InputFactory.Model("middleModel", baseModel: baseModel);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: middleModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, middleModel, derivedModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var baseProperty = model.BaseModelProvider!.BaseModelProvider!.CanonicalView.Properties.Single();
            var property = model.Properties.Single();

            Assert.That(property.Modifiers.HasFlag(MethodSignatureModifiers.Override), Is.True);
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.Not.Null);
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.SameAs(ScmModel.GetNullablePropertyPresence(baseProperty)));
            Assert.That(model.Fields, Is.Empty);
        }

        [Test]
        public void OptionalNullableBasePreservesStorageUsedByRequiredDerivedProperty()
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: baseModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String), isRequired: true)]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, derivedModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var baseProperty = model.BaseModelProvider!.Properties.Single();
            var property = model.Properties.Single();

            Assert.That(property.Modifiers.HasFlag(MethodSignatureModifiers.New), Is.True);
            Assert.That(property.BackingField, Is.Not.Null);
            Assert.That(baseProperty.BackingField!.Name, Is.EqualTo(property.BackingField!.Name));
            Assert.That(baseProperty.BackingField.Modifiers, Is.EqualTo(FieldModifiers.Private | FieldModifiers.Protected));
            Assert.That(model.BaseModelProvider.Fields.Select(f => f.Name), Is.Unique);
            Assert.That(model.BaseModelProvider.Fields.Count(f => f.Name == baseProperty.BackingField.Name), Is.EqualTo(1));
            Assert.That(model.BaseModelProvider.Fields, Does.Contain(ScmModel.GetNullablePropertyPresence(baseProperty)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalNullableNewPropertyHasOwnPresenceAndStorage(bool baseIsNullable)
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", baseIsNullable ? new InputNullableType(InputPrimitiveType.String) : InputPrimitiveType.String, isRequired: true)]);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: baseModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, derivedModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;
            var property = model.Properties.Single();
            var presence = ScmModel.GetNullablePropertyPresence(property);

            Assert.That(property.Modifiers.HasFlag(MethodSignatureModifiers.New), Is.True);
            Assert.That(presence, Is.Not.Null);
            Assert.That(presence!.EnclosingType, Is.SameAs(model));
            Assert.That(presence.Modifiers, Is.EqualTo(FieldModifiers.Private));
            Assert.That(property.BackingField!.EnclosingType, Is.SameAs(model));
            Assert.That(model.Fields, Does.Contain(property.BackingField));
            Assert.That(model.Fields, Does.Contain(presence));
            var setter = (MethodPropertyBody)property.Body;
            Assert.That(setter.Setter!.OfType<ExpressionStatement>()
                .Select(s => s.Expression).OfType<AssignmentExpression>().Select(a => a.Variable),
                Is.EquivalentTo(new ValueExpression[] { property.BackingField, presence }));
            Assert.That(model.Constructors, Does.Contain(model.FullConstructor));
            Assert.That(model.FullConstructor.BodyStatements!.OfType<ExpressionStatement>()
                .Select(s => s.Expression).OfType<AssignmentExpression>().Select(a => a.Variable),
                Does.Contain(property.BackingField.AsValueExpression));
        }

        [Test]
        public async Task OptionalNullableOverrideOfCustomBaseRetainsHandwrittenBehavior()
        {
            var baseModel = InputFactory.Model("baseModel", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            var derivedModel = InputFactory.Model("derivedModel", baseModel: baseModel, properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [baseModel, derivedModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(derivedModel)!;

            Assert.That(model.BaseModelProvider!.CanonicalView.Properties.Single().EnclosingType,
                Is.SameAs(model.BaseModelProvider.CustomCodeView));
            Assert.That(model.Properties, Is.Empty);
            Assert.That(model.Fields, Is.Empty);
        }

        [Test]
        public async Task OptionalNullableCustomPropertyRetainsHandwrittenBehavior()
        {
            var inputModel = InputFactory.Model("model", properties:
                [InputFactory.Property("text", new InputNullableType(InputPrimitiveType.String))]);
            await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync());
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var property = model.CanonicalView.Properties.Single();

            Assert.That(property.Name, Is.EqualTo("RenamedText"));
            Assert.That(ScmModel.GetNullablePropertyPresence(property), Is.Null);
            Assert.That(model.Fields.Select(f => f.Name), Is.EqualTo(new[] { "_additionalBinaryDataProperties" }));
            Assert.That(model.FullConstructor.Signature.Parameters.First().Name, Is.EqualTo("renamedText"));
        }

        [Test]
        public void TestSimpleDynamicModel()
        {
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true)
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestSingleDiscriminatorDynamicModel(bool validateBase)
        {
            InputModelType catModel = InputFactory.Model("cat", discriminatedKind: "cat", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
            ],
                isDynamicModel: true);
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, catModel]);
            var outputLibrary = ScmCodeModelGenerator.Instance.OutputLibrary;

            var baseModelProvider = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Pet");
            Assert.IsNotNull(baseModelProvider);

            var catModelProvider = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Cat");
            Assert.IsNotNull(catModelProvider);
            var model = validateBase
                ? baseModelProvider
                : catModelProvider;

            Assert.IsNotNull(model);

            Assert.IsTrue(model!.IsDynamicModel);

            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            var caseName = TestContext.CurrentContext.Test.Properties.Get("caseName");
            Assert.AreEqual(Helpers.GetExpectedFromFile($"{caseName}{validateBase}"), file.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestNestedDiscriminatorDynamicModel(bool discriminatedTypeIsDynamicModel)
        {
            InputModelType tigerModel = InputFactory.Model(
                "tiger",
                discriminatedKind: "tiger",
                isDynamicModel: discriminatedTypeIsDynamicModel,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ]);
            InputModelType catModel = InputFactory.Model(
                "cat",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "tiger", tigerModel } });
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, catModel, tigerModel]);
            var outputLibrary = ScmCodeModelGenerator.Instance.OutputLibrary;

            var model = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Tiger");
            Assert.IsNotNull(model);
            Assert.AreEqual(discriminatedTypeIsDynamicModel, model!.IsDynamicModel);

            if (discriminatedTypeIsDynamicModel)
            {
                AssertJsonIgnoreAttributeOnPatchProperty(model);
            }

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            var caseName = TestContext.CurrentContext.Test.Properties.Get("caseName");
            Assert.AreEqual(Helpers.GetExpectedFromFile($"{caseName}{discriminatedTypeIsDynamicModel}"), file.Content);
        }

        [Test]
        public void TestDynamicModelWithBinaryDataAdditionalProps()
        {
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                additionalProperties: InputPrimitiveType.Any,
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true)
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            // Dynamic models with Record<unknown> (BinaryData additional properties) should generate
            // JsonPatch instead of AdditionalProperties.
            Assert.IsNotNull(model.JsonPatchProperty, "Dynamic models with Record<unknown> should generate JsonPatch");
            Assert.IsFalse(model.Properties.Any(p => p.IsAdditionalProperties),
                "Dynamic models with Record<unknown> should not generate AdditionalProperties");
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestDynamicModelWithBinaryDataAdditionalPropsBackCompat()
        {
            // Scenario: A model was previously shipped with AdditionalProperties (IDictionary<string, BinaryData>)
            // but the model has now been updated to use @dynamicModel. Both JsonPatch and AdditionalProperties
            // should be generated to maintain backward compatibility.
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                additionalProperties: InputPrimitiveType.Any,
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            // Backcompat: both JsonPatch and AdditionalProperties should be generated
            Assert.IsNotNull(model.JsonPatchProperty, "Dynamic model should generate JsonPatch");
            Assert.IsTrue(model.Properties.Any(p => p.IsAdditionalProperties),
                "Dynamic model should still generate AdditionalProperties for backcompat");
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task BackCompat_ParameterlessConstructorRestoredRemovesMockingConstructor()
        {
            // The last contract published a parameterless `protected BaseModel()`. The current generation
            // makes the discriminator required, so the abstract base's initialization constructor now takes a
            // parameter and the parameterless constructor is dropped. It is restored, and the generated
            // parameterless mocking constructor on the serialization partial is removed to avoid a duplicate.
            var derivedInputModel = InputFactory.Model(
                "derivedModel",
                discriminatedKind: "one",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)
                ]);
            var inputModel = InputFactory.Model(
                "baseModel",
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true)
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "one", derivedInputModel } });

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel]);

            var model = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ScmModel>().Single(t => t.Name == "BaseModel");

            model.ProcessTypeForBackCompatibility();

            // The model gains the restored standalone parameterless constructor.
            var modelContent = new TypeProviderWriter(model).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile("Model"), modelContent);

            // The serialization partial no longer carries the parameterless mocking constructor (avoids CS0111).
            var serializationContent = new TypeProviderWriter(model.SerializationProviders.Single()).Write().Content;
            Assert.AreEqual(Helpers.GetExpectedFromFile("Serialization"), serializationContent);
        }

        [Test]
        public async Task BackCompat_AccessibleParameterlessSerializationConstructorIsPreserved()
        {
            var inputModel = InputFactory.Model(
                "mockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel]);

            var model = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ScmModel>().Single(t => t.Name == "MockInputModel");
            var serializationProvider = model.SerializationProviders.Single();
            var serializationConstructor = serializationProvider.Constructors
                .Single(c => c.Signature.Parameters.Count == 0);
            var originalSignature = serializationConstructor.Signature;
            ValueExpression[] fullConstructorArguments =
                [.. model.FullConstructor.Signature.Parameters.Select(_ => Snippet.Default)];
            var fullConstructorInitializer = new ConstructorInitializer(
                IsBase: false,
                fullConstructorArguments);

            // Simulate a visitor making the serialization constructor public and routing it through
            // the full constructor.
            serializationConstructor.Update(
                signature: new ConstructorSignature(
                    originalSignature.Type,
                    originalSignature.Description,
                    MethodSignatureModifiers.Public,
                    originalSignature.Parameters,
                    originalSignature.Attributes,
                    fullConstructorInitializer));

            model.ProcessTypeForBackCompatibility();

            Assert.IsFalse(model.Constructors.Any(c => c.Signature.Parameters.Count == 0),
                "An accessible parameterless constructor already exists on the serialization partial.");
            var preservedConstructor = serializationProvider.Constructors
                .Single(c => c.Signature.Parameters.Count == 0);
            Assert.AreSame(serializationConstructor, preservedConstructor);
            Assert.AreSame(fullConstructorInitializer, preservedConstructor.Signature.Initializer);
        }

        [Test]
        public async Task BackCompat_InaccessibleParameterlessSerializationConstructorIsReplaced()
        {
            var inputModel = InputFactory.Model(
                "mockInputModel",
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json,
                properties:
                [
                    InputFactory.Property("name", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(
                    method: nameof(BackCompat_AccessibleParameterlessSerializationConstructorIsPreserved)),
                inputModels: () => [inputModel]);

            var model = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ScmModel>().Single(t => t.Name == "MockInputModel");
            var serializationProvider = model.SerializationProviders.Single();
            Assert.IsTrue(serializationProvider.Constructors.Any(c =>
                c.Signature.Parameters.Count == 0
                && c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal)));

            model.ProcessTypeForBackCompatibility();

            Assert.IsFalse(serializationProvider.Constructors.Any(c => c.Signature.Parameters.Count == 0));
            Assert.IsTrue(model.Constructors.Any(c =>
                c.Signature.Parameters.Count == 0
                && c.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Public)));
        }

        [Test]
        public async Task BackCompat_StructParameterlessConstructorNotMovedFromSerialization()
        {
            // A struct always exposes a public parameterless constructor via its serialization (mocking)
            // constructor, so the last contract's parameterless constructor is already present. It must not
            // be moved onto the model partial, which would be pointless churn with no public API change.
            var inputModel = InputFactory.Model(
                "structModel",
                modelAsStruct: true,
                properties:
                [
                    InputFactory.Property("prop", InputPrimitiveType.String, isRequired: true)
                ]);

            await MockHelpers.LoadMockGeneratorAsync(
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [inputModel]);

            var model = ScmCodeModelGenerator.Instance.OutputLibrary.TypeProviders
                .OfType<ScmModel>().Single(t => t.Name == "StructModel");

            model.ProcessTypeForBackCompatibility();

            Assert.IsFalse(model.Constructors.Any(c => c.Signature.Parameters.Count == 0),
                "Struct model must not gain a parameterless constructor on the model partial.");
            Assert.IsTrue(model.SerializationProviders.Single().Constructors.Any(c => c.Signature.Parameters.Count == 0),
                "Struct serialization partial must retain its parameterless constructor.");
        }

        [Test]
        public void TestDynamicModelWithUnionAdditionalProps()
        {
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                additionalProperties: new InputUnionType("union", [InputPrimitiveType.String, InputPrimitiveType.Float64]),
                properties:
                [
                    InputFactory.Property("p1", InputPrimitiveType.String, isRequired: true)
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestDynamicModelWithPropagators()
        {
            var inputModel = InputFactory.Model(
                "dynamicModel",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("p1",
                        InputFactory.Model(
                            "anotherDynamic",
                            isDynamicModel: true,
                            properties:
                            [
                                InputFactory.Property("a1", InputPrimitiveType.String, isRequired: true)
                            ]))
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestDiscriminatedDynamicBaseModel()
        {
            var catModel = InputFactory.Model("cat", discriminatedKind: "cat", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);
            var dogModel = InputFactory.Model("dog", discriminatedKind: "dog", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("barks", InputPrimitiveType.Boolean, isRequired: true)
            ]);
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel }, { "dog", dogModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, dogModel, catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(baseModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestDiscriminatedDynamicDerivedModel()
        {
            var catModel = InputFactory.Model("cat", discriminatedKind: "cat", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);
            var dogModel = InputFactory.Model("dog", discriminatedKind: "dog", properties:
            [
                InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                InputFactory.Property("barks", InputPrimitiveType.Boolean, isRequired: true)
            ]);
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                properties:
                [
                    InputFactory.Property("kind", InputPrimitiveType.String, isRequired: true, isDiscriminator: true),
                ],
                discriminatedModels: new Dictionary<string, InputModelType>() { { "cat", catModel }, { "dog", dogModel } });

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, dogModel, catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestDynamicDerivedModel()
        {
            var catModel = InputFactory.Model("cat", properties:
            [
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ], isDynamicModel: true);
            var baseModel = InputFactory.Model(
                "pet",
                isDynamicModel: true,
                derivedModels: [catModel]);

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestStructDynamicModel()
        {
            var catModel = InputFactory.Model("cat", isDynamicModel: true, modelAsStruct: true, properties:
            [
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestCustomStructDynamicModel()
        {
            var catModel = InputFactory.Model("cat", isDynamicModel: true, properties:
            [
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var writer = new TypeProviderWriter(model);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public async Task TestDynamicModelWithCustomFullConstructor()
        {
            var catModel = InputFactory.Model("cat", isDynamicModel: true, properties:
            [
                InputFactory.Property("meows", InputPrimitiveType.Boolean, isRequired: true)
            ]);

            await MockHelpers.LoadMockGeneratorAsync(
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(),
                inputModels: () => [catModel]);
            var model = ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(catModel) as ScmModel;

            Assert.IsNotNull(model);
            Assert.IsTrue(model!.IsDynamicModel);
            AssertJsonIgnoreAttributeOnPatchProperty(model);

            var customCtor = model.CustomCodeView?.Constructors.FirstOrDefault(c => c.Signature.Parameters.Count > 0);
            Assert.IsNotNull(customCtor);

            var patchParam = customCtor!.Signature.Parameters.FirstOrDefault(p => p.Name == "patch");
            Assert.IsNotNull(patchParam);
            Assert.IsTrue(patchParam!.IsIn);
        }

        [Test]
        public void TestDynamicModelInheritsFromNonDiscriminatedBase()
        {
            var baseModel = InputFactory.Model(
                "animal",
                isDynamicModel: false,
                properties:
                [
                    InputFactory.Property("species", InputPrimitiveType.String, isRequired: true)
                ]);

            var dynamicDerivedModel = InputFactory.Model(
                "dog",
                isDynamicModel: true,
                baseModel: baseModel,
                properties:
                [
                    InputFactory.Property("barks", InputPrimitiveType.Boolean, isRequired: true)
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [baseModel, dynamicDerivedModel]);
            var outputLibrary = ScmCodeModelGenerator.Instance.OutputLibrary;

            // Verify that the base model is NOT marked as dynamic
            var baseModelProvider = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Animal");
            Assert.IsNotNull(baseModelProvider);
            Assert.IsFalse(baseModelProvider!.IsDynamicModel, "Non-discriminated base model should NOT be marked as dynamic");

            // Verify that the derived model IS marked as dynamic
            var derivedModelProvider = outputLibrary.TypeProviders.OfType<ScmModel>()
                .FirstOrDefault(t => t.Name == "Dog");
            Assert.IsNotNull(derivedModelProvider);
            Assert.IsTrue(derivedModelProvider!.IsDynamicModel, "Derived model should be marked as dynamic");

            AssertJsonIgnoreAttributeOnPatchProperty(derivedModelProvider);

            var writer = new TypeProviderWriter(derivedModelProvider);
            var file = writer.Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        private void AssertJsonIgnoreAttributeOnPatchProperty(ScmModel model)
        {
            var patchProperty = model.JsonPatchProperty;

            // JsonPatch property may be null if:
            // 1. The model only has additional properties without full dynamic model support
            // 2. The model inherits the property from a base class
            if (patchProperty == null)
            {
                return;
            }

            var jsonIgnoreAttribute = patchProperty.Attributes.FirstOrDefault(a => a.Type.Equals(typeof(JsonIgnoreAttribute)));
            Assert.IsNotNull(jsonIgnoreAttribute, "JsonPatch property should have JsonIgnore attribute");
        }

        [Test]
        public void TestMultipartFormDataModel_SingleRequiredFile()
        {
            var inputModel = MultipartModel(
                "MultiPartRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_MultiFileOnly()
        {
            var inputModel = MultipartModel(
                "BinaryArrayPartsRequest",
                [MultiFilePartProperty("pictures")]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_OptionalFile()
        {
            var inputModel = MultipartModel(
                "OptionalFileRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("optionalFile", isRequired: false),
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_MultipleFiles()
        {
            var inputModel = MultipartModel(
                "DualFileRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("primaryFile"),
                    FilePartProperty("secondaryFile", isRequired: false),
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_WithRequiredFilename_EmitsAugmentedOverloads()
        {
            // Required filename triggers the string/Stream/BinaryData augmented overloads.
            var filename = InputFactory.Property("filename", InputPrimitiveType.String, isRequired: true);
            var inputModel = MultipartModel(
                "FileNamedRequest",
                [FilePartProperty("file", filename: filename)]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestMultipartFormDataModel_MixedJsonAndMultipartUsage()
        {
            var inputModel = MultipartModel(
                "MixedUsageRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json | InputModelTypeUsage.MultipartFormData);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;
            var file = new TypeProviderWriter(model).Write();

            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestModelWithOptionalFile_DoesNotGenerateDuplicateConstructors()
        {
            var inputModel = MultipartModel(
                "MixedOptionalFileRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage", isRequired: false),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json | InputModelTypeUsage.MultipartFormData);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            AssertNoDuplicateConstructors(model);
        }

        [Test]
        public void TestMultipartFormDataModel_OptionalFile_DoesNotGenerateDuplicateConstructors()
        {
            var inputModel = MultipartModel(
                "OptionalFileOnlyRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("optionalFile", isRequired: false),
                ]);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            AssertNoDuplicateConstructors(model);
        }

        [TestCase("Stream")]
        [TestCase("BinaryData")]
        public async Task TestMultipartFormDataModel_CustomizedFileType_DoesNotGenerateFileConstructors(string customType)
        {
            var inputModel = MultipartModel(
                "CustomizedFileRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel],
                compilation: async () => await Helpers.GetCompilationFromDirectoryAsync(customType));

            var model = mockGenerator.Object.OutputLibrary.TypeProviders.OfType<ScmModel>().Single(t => t.Name == "CustomizedFileRequest");
            var file = new TypeProviderWriter(model).Write();

            Assert.IsFalse(
                file.Content.Contains("FileBinaryContent"),
                $"Customized file property should not produce FileBinaryContent constructors.\n{file.Content}");
        }

        [Test]
        public async Task TestMultipartFormDataModel_LastContractFileType_KeepsFileBinaryContentFrameworkType()
        {
            // The last contract already ships `public FileBinaryContent ProfileImage { get; }`. The
            // back-compat property type preservation must recognize the symbol-backed
            // `System.ClientModel.FileBinaryContent` as the same type as the generated framework type,
            // otherwise the model loses its convenience constructors and [Experimental] attributes.
            var inputModel = MultipartModel(
                "MultiPartRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ]);

            var mockGenerator = await MockHelpers.LoadMockGeneratorAsync(
                inputModels: () => [inputModel],
                lastContractCompilation: async () => await Helpers.GetCompilationFromDirectoryAsync());

            var model = mockGenerator.Object.OutputLibrary.TypeProviders.OfType<ScmModel>().Single(t => t.Name == "MultiPartRequest");

            var profileImage = model.Properties.Single(p => p.Name == "ProfileImage");
            Assert.IsTrue(profileImage.Type.IsFrameworkType, "The file property must remain the FileBinaryContent framework type.");
            Assert.IsTrue(ScmModel.IsFileBinaryContentType(profileImage.Type));

            var file = new TypeProviderWriter(model).Write();
            Assert.AreEqual(Helpers.GetExpectedFromFile(), file.Content);
        }

        [Test]
        public void TestFileBinaryContentConstructor_WithoutMultipartUsage_HasExperimentalAttribute()
        {
            var inputModel = MultipartModel(
                "PluginMultipartRequest",
                [
                    NonFilePartProperty("id", InputPrimitiveType.String),
                    FilePartProperty("profileImage"),
                ],
                usage: InputModelTypeUsage.Input | InputModelTypeUsage.Json);

            MockHelpers.LoadMockGenerator(inputModels: () => [inputModel]);
            var model = (ScmModel)ScmCodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel)!;

            var fileConstructors = model.Constructors
                .Where(c => c.Signature.Parameters.Any(p => ScmModel.IsFileBinaryContentType(p.Type)))
                .ToList();
            Assert.IsNotEmpty(fileConstructors, "Expected a constructor taking a FileBinaryContent parameter.");

            foreach (var constructor in fileConstructors)
            {
                if (constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal))
                {
                    Assert.IsNotEmpty(
                        constructor.Suppressions,
                        "Internal constructor with FileBinaryContent parameter should suppress the experimental diagnostic.");
                }
                else
                {
                    Assert.IsTrue(
                        constructor.Signature.Attributes.Any(a => a.Type.Equals(typeof(ExperimentalAttribute))),
                        "Public constructor with FileBinaryContent parameter should have the experimental attribute.");
                }
            }
        }

        private static void AssertNoDuplicateConstructors(ScmModel model)
        {
            var signatures = model.Constructors
                .Select(c => $"{c.Signature.Modifiers}({string.Join(",", c.Signature.Parameters.Select(p => p.Type.ToString()))})")
                .ToList();
            var duplicates = signatures
                .GroupBy(s => s)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            Assert.IsEmpty(
                duplicates,
                $"Model '{model.Name}' has duplicate constructor signatures: {string.Join(", ", duplicates)}.\nAll signatures: {string.Join("; ", signatures)}");
        }

        private static InputModelProperty FilePartProperty(string name, bool isRequired = true, InputModelProperty? filename = null)
            => InputFactory.Property(
                name,
                InputFactory.FileType(),
                isRequired: isRequired,
                serializationOptions: InputFactory.Serialization.Options(
                    multipart: InputFactory.Serialization.Multipart(name, isFilePart: true, filename: filename)));

        private static InputModelProperty MultiFilePartProperty(string name)
            => InputFactory.Property(
                name,
                InputFactory.Array(InputFactory.FileType()),
                isRequired: true,
                serializationOptions: InputFactory.Serialization.Options(
                    multipart: InputFactory.Serialization.Multipart(name, isFilePart: true, isMulti: true)));

        private static InputModelProperty NonFilePartProperty(string name, InputType type)
            => InputFactory.Property(
                name,
                type,
                isRequired: true,
                serializationOptions: InputFactory.Serialization.Options(
                    multipart: InputFactory.Serialization.Multipart(name, isFilePart: false, defaultContentTypes: ["text/plain"])));

        private static InputModelType MultipartModel(
            string name,
            IEnumerable<InputModelProperty> properties,
            InputModelTypeUsage usage = InputModelTypeUsage.Input | InputModelTypeUsage.MultipartFormData)
            => InputFactory.Model(name, usage: usage, properties: properties);

    }
}
