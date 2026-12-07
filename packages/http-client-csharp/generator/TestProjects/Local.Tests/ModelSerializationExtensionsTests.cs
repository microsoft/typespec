// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Buffers;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using NUnit.Framework;
using SampleTypeSpec;

namespace TestProjects.Local.Tests
{
    public class ModelSerializationExtensionsTests
    {
        [Test]
        public void GeneratedFlattenConstructorsAndFactoriesHavePublicNullableTypes()
        {
            int? integer = 42;
            FlattenFixedState? fixedState = FlattenFixedState.Ready;
            FlattenExtensibleState? extensibleState = new FlattenExtensibleState("future");
            Assert.AreEqual(integer, new OptionalIntegerFlattenModel { Value = integer }.Value);
            Assert.AreEqual(fixedState, new OptionalFixedEnumFlattenModel { Value = fixedState }.Value);
            Assert.AreEqual(extensibleState, new OptionalExtensibleEnumFlattenModel { Value = extensibleState }.Value);
            Assert.AreEqual(integer, new NullableIntegerFlattenModel(integer).Value);
            Assert.AreEqual(fixedState, new NullableFixedEnumFlattenModel(fixedState).Value);
            Assert.AreEqual(extensibleState, new NullableExtensibleEnumFlattenModel(extensibleState).Value);
            Assert.IsNull(new NullableIntegerFlattenModel(null).Value);
            Assert.IsNull(new NullableFixedEnumFlattenModel(null).Value);
            Assert.IsNull(new NullableExtensibleEnumFlattenModel(null).Value);
            Assert.AreEqual(integer, new MixedIntegerFlattenModel { Value = integer }.Value);
            Assert.AreEqual(fixedState, new MixedFixedEnumFlattenModel { Value = fixedState }.Value);
            Assert.AreEqual(extensibleState, new MixedExtensibleEnumFlattenModel { Value = extensibleState }.Value);
            Assert.AreEqual(integer, SampleTypeSpecModelFactory.OptionalIntegerFlattenModel(value: integer).Value);
            Assert.AreEqual(fixedState, SampleTypeSpecModelFactory.OptionalFixedEnumFlattenModel(value: fixedState).Value);
            Assert.AreEqual(extensibleState, SampleTypeSpecModelFactory.OptionalExtensibleEnumFlattenModel(value: extensibleState).Value);
            Assert.AreEqual(integer, SampleTypeSpecModelFactory.NullableIntegerFlattenModel(value: integer).Value);
            Assert.AreEqual(fixedState, SampleTypeSpecModelFactory.NullableFixedEnumFlattenModel(value: fixedState).Value);
            Assert.AreEqual(extensibleState, SampleTypeSpecModelFactory.NullableExtensibleEnumFlattenModel(value: extensibleState).Value);
            Assert.AreEqual(integer, SampleTypeSpecModelFactory.MixedIntegerFlattenModel(value: integer).Value);
            Assert.AreEqual(fixedState, SampleTypeSpecModelFactory.MixedFixedEnumFlattenModel(value: fixedState).Value);
            Assert.AreEqual(extensibleState, SampleTypeSpecModelFactory.MixedExtensibleEnumFlattenModel(value: extensibleState).Value);
            Assert.AreEqual(42, new SafeFlattenSample.AutomaticIntegerFlattenModel(detailsValue: 42).DetailsValue);
            Assert.AreEqual(42, SafeFlattenSample.SafeFlattenSampleModelFactory.AutomaticIntegerFlattenModel(detailsValue: 42).DetailsValue);
        }

        [TestCase("OptionalIntegerFlattenModel", "optional", "integer")]
        [TestCase("OptionalFixedEnumFlattenModel", "optional", "fixed")]
        [TestCase("OptionalExtensibleEnumFlattenModel", "optional", "extensible")]
        [TestCase("NullableIntegerFlattenModel", "nullable", "integer")]
        [TestCase("NullableFixedEnumFlattenModel", "nullable", "fixed")]
        [TestCase("NullableExtensibleEnumFlattenModel", "nullable", "extensible")]
        [TestCase("MixedIntegerFlattenModel", "mixed", "integer")]
        [TestCase("MixedFixedEnumFlattenModel", "mixed", "fixed")]
        [TestCase("MixedExtensibleEnumFlattenModel", "mixed", "extensible")]
        public void GeneratedExplicitFlattenMatrixPreservesWireState(string name, string shape, string kind)
        {
            var type = typeof(ExplicitFlattenModel).Assembly.GetType("SampleTypeSpec." + name);
            Assert.IsNotNull(type, "The TypeSpec example must be generated into the local SDK.");
            var valueProperty = type!.GetProperty("Value")!;
            var scalarType = Nullable.GetUnderlyingType(valueProperty.PropertyType);
            Assert.IsNotNull(scalarType, "Public scalar and enum leaves must be lifted to nullable.");
            Assert.IsNull(type.GetProperty("Details"));
            if (kind == "integer")
            {
                Assert.AreEqual(typeof(int), scalarType);
            }
            var value = kind == "integer" ? (object)42 : EnumValue(scalarType!, kind, "Ready", "ready");
            var response = kind == "integer" ? (object)(-7) : EnumValue(scalarType!, kind, "Busy", kind == "extensible" ? "future" : "busy");
            var wire = kind == "integer" ? "42" : "\"ready\"";
            var responseWire = kind == "integer" ? "-7" : kind == "extensible" ? "\"future\"" : "\"busy\"";
            var constructor = type.GetConstructors().Single();
            Assert.AreEqual(shape == "nullable" ? 1 : 0, constructor.GetParameters().Length);
            if (shape == "nullable")
            {
                Assert.AreEqual(valueProperty.PropertyType, constructor.GetParameters()[0].ParameterType);
                Assert.AreEqual("value", constructor.GetParameters()[0].Name);
            }
            var constructed = constructor.Invoke(shape == "nullable" ? new[] { value } : Array.Empty<object>());
            if (shape != "nullable")
            {
                Assert.IsNull(valueProperty.GetValue(constructed));
                valueProperty.SetValue(constructed, value);
            }
            var factory = typeof(SampleTypeSpecModelFactory).GetMethod(name)!;
            Assert.AreEqual("value", factory.GetParameters()[0].Name);
            Assert.AreEqual(valueProperty.PropertyType, factory.GetParameters()[0].ParameterType);
            var created = factory.Invoke(null, new[] { value, "keep" })!;
            var defaults = factory.Invoke(null, factory.GetParameters().Select(p => p.DefaultValue).ToArray())!;
            var absent = shape == "nullable" ? "{\"details\":null}" : shape == "mixed" ? "{\"details\":{}}" : "{}";
            Assert.IsNull(valueProperty.GetValue(defaults));
            AssertGeneratedJson(absent, defaults);
            foreach (var model in new[] { constructed, created })
            {
                Assert.AreEqual(value, valueProperty.GetValue(model));
                type.GetProperty("Sibling")!.SetValue(model, "keep");
                AssertGeneratedJson(FlattenPayload(shape, wire, true), model);
                var read = ReadGenerated(type, FlattenPayload(shape, wire, true));
                Assert.AreEqual(value, valueProperty.GetValue(read));
                valueProperty.SetValue(read, null);
                Assert.IsNull(valueProperty.GetValue(read));
                Assert.AreEqual("keep", type.GetProperty("Sibling")!.GetValue(read));
                AssertGeneratedJson(absent[..^1] + (absent == "{}" ? "" : ",") + "\"sibling\":\"keep\"}", read);
                valueProperty.SetValue(read, response);
                AssertGeneratedJson(FlattenPayload(shape, responseWire, true), read);
                Assert.AreEqual(response, valueProperty.GetValue(ReadGenerated(type, FlattenPayload(shape, responseWire, true))));
            }
            var validEmptyStates = shape == "mixed"
                ? new[] { absent, "{\"details\":{\"settings\":{\"payload\":null}}}" }
                : new[] { absent };
            foreach (var json in validEmptyStates)
            {
                var read = ReadGenerated(type, json);
                Assert.IsNull(valueProperty.GetValue(read));
                AssertGeneratedJson(json, read);
                valueProperty.SetValue(read, null);
                // Clearing intentionally removes the first clearable subtree. A present
                // optional settings object containing a nullable payload is not retained.
                AssertGeneratedJson(absent, read);
                valueProperty.SetValue(read, value);
                AssertGeneratedJson(FlattenPayload(shape, wire, false), read);
            }
        }

        [TestCase("AutomaticIntegerFlattenModel", true)]
        [TestCase("StaticHelperFlattenModel", true)]
        [TestCase("InternalSiblingFlattenModel", false)]
        [TestCase("PrivateSiblingFlattenModel", false)]
        public void GeneratedAutomaticFlattenPolicyCountsIndependentCustomMembers(string name, bool eligible)
        {
            foreach (var enabled in new[] { false, true })
            {
                var ns = enabled ? "SafeFlattenSample" : "SampleTypeSpec";
                var assembly = enabled ? typeof(SafeFlattenSample.AutomaticIntegerFlattenModel).Assembly : typeof(ExplicitFlattenModel).Assembly;
                var type = assembly.GetType(ns + "." + name);
                Assert.IsNotNull(type, "Both default-off and independently opted-in SDKs must be generated.");
                var flattened = enabled && eligible;
                var constructor = type!.GetConstructors().Single();
                var parameter = constructor.GetParameters().Single();
                Assert.AreEqual(flattened ? "detailsValue" : "details", parameter.Name);
                object argument;
                if (flattened)
                {
                    Assert.IsNull(type.GetProperty("Details"));
                    Assert.AreEqual(typeof(int), type.GetProperty("DetailsValue")!.PropertyType);
                    argument = 42;
                }
                else
                {
                    Assert.IsNull(type.GetProperty("DetailsValue"));
                    argument = Activator.CreateInstance(parameter.ParameterType, 42)!;
                }
                var model = constructor.Invoke(new[] { argument });
                var factoryType = type.Assembly.GetType(ns + "." + ns + "ModelFactory")!;
                var factory = factoryType.GetMethod(name)!;
                Assert.AreEqual(parameter.Name, factory.GetParameters()[0].Name);
                // Do not share a mutable nested wrapper with the constructor sample.
                var factoryArgument = flattened ? (object)42 : Activator.CreateInstance(parameter.ParameterType, 42)!;
                var created = factory.Invoke(null, new[] { factoryArgument })!;
                foreach (var instance in new[] { model, created, ReadGenerated(type, "{\"details\":{\"value\":42}}") })
                {
                    var owner = flattened ? instance : type.GetProperty("Details")!.GetValue(instance)!;
                    var property = owner.GetType().GetProperty(flattened ? "DetailsValue" : "Value")!;
                    var siblingProperty = owner.GetType().GetProperty("Sibling", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    siblingProperty?.SetValue(owner, 99);
                    Assert.AreEqual(42, property.GetValue(owner));
                    property.SetValue(owner, -7);
                    if (siblingProperty != null)
                    {
                        Assert.AreEqual(99, siblingProperty.GetValue(owner), "Updating the wire leaf must retain independent custom state.");
                    }
                    AssertGeneratedJson("{\"details\":{\"value\":-7}}", instance);
                }
                var inner = type.Assembly.GetType(ns + "." + name.Replace("Model", "Details"))!;
                if (name.Contains("Sibling", StringComparison.Ordinal))
                {
                    var sibling = inner.GetProperty("Sibling", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    Assert.IsNotNull(sibling, "The independent non-wire customization must actually exist.");
                    Assert.AreEqual(name.StartsWith("Private", StringComparison.Ordinal), sibling!.GetMethod!.IsPrivate);
                }
                if (name.StartsWith("Static", StringComparison.Ordinal))
                {
                    Assert.IsNotNull(inner.GetProperty("Helper", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public));
                }
            }
        }

        [TestCase("OptionalNullableFlattenControl")]
        [TestCase("ClearableMultipleLeavesFlattenControl")]
        [TestCase("OptionalLeafFlattenControl")]
        public void GeneratedUnsupportedFlattenControlsRemainNested(string name)
        {
            var type = typeof(ExplicitFlattenModel).Assembly.GetType("SampleTypeSpec." + name);
            Assert.IsNotNull(type);
            Assert.IsNotNull(type!.GetProperty("Details"));
            Assert.IsNull(type.GetProperty("Value"));
            var json = name == "ClearableMultipleLeavesFlattenControl"
                ? "{\"details\":{\"name\":\"keep\",\"count\":42}}" : "{\"details\":{\"value\":42}}";
            AssertGeneratedJson(json, ReadGenerated(type, json));
        }

        [Test]
        public void GeneratedAutomaticChainedFlattenPreservesOptionalWrapperState()
        {
            var nested = new AutomaticChainedIntegerFlattenModel
            {
                Details = new AutomaticChainedIntegerFlattenDetails(new IntegerFlattenLeaf(42))
            };
            Assert.IsNull(typeof(AutomaticChainedIntegerFlattenModel).GetProperty("DetailsValue"));
            AssertGeneratedJson("{\"details\":{\"settings\":{\"value\":42}}}", nested);
            AssertGeneratedJson("{}", SampleTypeSpecModelFactory.AutomaticChainedIntegerFlattenModel());

            var constructed = new SafeFlattenSample.AutomaticChainedIntegerFlattenModel();
            var factoryCreated = SafeFlattenSample.SafeFlattenSampleModelFactory.AutomaticChainedIntegerFlattenModel(detailsValue: 42);
            Assert.IsNull(typeof(SafeFlattenSample.AutomaticChainedIntegerFlattenModel).GetProperty("Details"));
            Assert.AreEqual(typeof(int?), typeof(SafeFlattenSample.AutomaticChainedIntegerFlattenModel).GetProperty("DetailsValue")!.PropertyType);
            Assert.IsNull(constructed.DetailsValue);
            AssertGeneratedJson("{}", constructed);
            AssertGeneratedJson("{}", SafeFlattenSample.SafeFlattenSampleModelFactory.AutomaticChainedIntegerFlattenModel());
            constructed.DetailsValue = 42;
            foreach (var model in new[] { constructed, factoryCreated })
            {
                AssertGeneratedJson("{\"details\":{\"settings\":{\"value\":42}}}", model);
                var read = ModelReaderWriter.Read<SafeFlattenSample.AutomaticChainedIntegerFlattenModel>(
                    BinaryData.FromString("{\"details\":{\"settings\":{\"value\":-7}}}"), new ModelReaderWriterOptions("W"))!;
                Assert.AreEqual(-7, read.DetailsValue);
                read.DetailsValue = null;
                AssertGeneratedJson("{}", read);
                read.DetailsValue = 91;
                AssertGeneratedJson("{\"details\":{\"settings\":{\"value\":91}}}", read);
                model.DetailsValue = null;
                AssertGeneratedJson("{}", model);
            }
        }

        private static object EnumValue(Type type, string kind, string member, string wire)
            => kind == "fixed" ? Enum.Parse(type, member) : Activator.CreateInstance(type, wire)!;

        private static string FlattenPayload(string shape, string value, bool sibling)
            => (shape == "mixed" ? "{\"details\":{\"settings\":{\"payload\":{\"value\":" + value + "}}}" : "{\"details\":{\"value\":" + value + "}")
                + (sibling ? ",\"sibling\":\"keep\"}" : "}");

        private static object ReadGenerated(Type type, string json)
            => ModelReaderWriter.Read(BinaryData.FromString(json), type, new ModelReaderWriterOptions("W"))!;

        private static void AssertGeneratedJson(string expected, object model)
        {
            using var expectedDocument = JsonDocument.Parse(expected);
            using var actualDocument = JsonDocument.Parse(ModelReaderWriter.Write(model, new ModelReaderWriterOptions("W")));
            Assert.AreEqual(expectedDocument.RootElement.GetRawText(), actualDocument.RootElement.GetRawText());
        }

        [Test]
        public void ExplicitFlattenModelExposesLeavesAndPreservesNestedWireShape()
        {
            var constructed = new ExplicitFlattenModel("constructed", 7);
            var factoryCreated = SampleTypeSpecModelFactory.ExplicitFlattenModel(
                count: 42, name: "factory");
            var options = new ModelReaderWriterOptions("W");

            Assert.IsNull(typeof(ExplicitFlattenModel).GetProperty("Properties"));
            constructed.Name = "updated";
            constructed.Count = 9;

            foreach (var (model, name, count) in new[] { (constructed, "updated", 9), (factoryCreated, "factory", 42) })
            {
                Assert.AreEqual(name, model.Name);
                Assert.AreEqual(count, model.Count);

                var json = ModelReaderWriter.Write(model, options);
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;
                Assert.IsFalse(root.TryGetProperty("name", out _));
                Assert.IsFalse(root.TryGetProperty("count", out _));
                Assert.AreEqual(1, root.EnumerateObject().Count());
                var properties = root.GetProperty("properties");
                Assert.AreEqual(2, properties.EnumerateObject().Count());
                Assert.AreEqual(name, properties.GetProperty("name").GetString());
                Assert.AreEqual(count, properties.GetProperty("count").GetInt32());

                var roundTrip = ModelReaderWriter.Read<ExplicitFlattenModel>(json, options)!;
                Assert.AreEqual(name, roundTrip.Name);
                Assert.AreEqual(count, roundTrip.Count);
                Assert.AreEqual(json.ToString(), ModelReaderWriter.Write(roundTrip, options).ToString());
            }

            var response = ModelReaderWriter.Read<ExplicitFlattenModel>(
                BinaryData.FromString("""{"properties":{"name":"response","count":-1}}"""), options)!;
            Assert.AreEqual("response", response.Name);
            Assert.AreEqual(-1, response.Count);
            Assert.Throws<ArgumentNullException>(() => new ExplicitFlattenModel(null!, 0));
            Assert.Throws<ArgumentNullException>(() => new ExplicitFlattenProperties(null!, 0));
        }

        [TestCase("{}")]
        [TestCase("{\"details\":null}")]
        [TestCase("{\"details\":{}}")]
        [TestCase("{\"details\":{\"properties\":null}}")]
        public void ChainedExplicitFlattenPreservesValuesAndNestedWire(string missingPayload)
        {
            var constructed = new ChainedExplicitFlattenModel("constructed", 12);
            var factoryCreated = SampleTypeSpecModelFactory.ChainedExplicitFlattenModel(name: "factory", count: 34);
            var options = new ModelReaderWriterOptions("W");
            Assert.IsNull(typeof(ChainedExplicitFlattenModel).GetProperty("Details"));
            foreach (var model in new[] { constructed, factoryCreated })
            {
                var name = model.Name;
                var count = model.Count;
                model.Name = name + "-updated";
                model.Count = count + 1;
                var json = ModelReaderWriter.Write(model, options);
                using var document = JsonDocument.Parse(json);
                var leaf = document.RootElement.GetProperty("details").GetProperty("properties");
                Assert.AreEqual(name + "-updated", leaf.GetProperty("name").GetString());
                Assert.AreEqual(count + 1, leaf.GetProperty("count").GetInt32());
                Assert.IsFalse(document.RootElement.TryGetProperty("name", out _));
                var roundTrip = ModelReaderWriter.Read<ChainedExplicitFlattenModel>(json, options)!;
                Assert.AreEqual(model.Name, roundTrip.Name);
                Assert.AreEqual(model.Count, roundTrip.Count);
            }
            Assert.Throws<ArgumentNullException>(() => new ChainedExplicitFlattenModel(null!, 0));
            var response = ModelReaderWriter.Read<ChainedExplicitFlattenModel>(
                BinaryData.FromString("""{"details":{"properties":{"name":"response","count":-2}}}"""), options)!;
            Assert.AreEqual("response", response.Name);
            Assert.AreEqual(-2, response.Count);

            // A missing response wrapper must not make delegated accessors throw. Setters
            // reconstruct the chain and retain sibling values on subsequent assignments.
            var missing = ModelReaderWriter.Read<ChainedExplicitFlattenModel>(BinaryData.FromString(missingPayload), options)!;
            Assert.IsNull(missing.Name);
            Assert.AreEqual(0, missing.Count);
            missing.Count = 78;
            missing.Name = "created";
            Assert.AreEqual(78, missing.Count);
            var recovered = ModelReaderWriter.Read<ChainedExplicitFlattenModel>(ModelReaderWriter.Write(missing, options), options)!;
            Assert.AreEqual("created", recovered.Name);
            Assert.AreEqual(78, recovered.Count);

            var defaults = SampleTypeSpecModelFactory.ChainedExplicitFlattenModel();
            Assert.IsNull(defaults.Name);
            Assert.AreEqual(0, defaults.Count);
            defaults.Name = "factory-default";
            defaults.Count = 91;
            var defaultRoundTrip = ModelReaderWriter.Read<ChainedExplicitFlattenModel>(ModelReaderWriter.Write(defaults, options), options)!;
            Assert.AreEqual("factory-default", defaultRoundTrip.Name);
            Assert.AreEqual(91, defaultRoundTrip.Count);

            var unmarked = new UnflattenedModel(new ExplicitFlattenProperties("nested", 56));
            Assert.AreEqual("nested", unmarked.Properties.Name);
            Assert.AreEqual(56, SampleTypeSpecModelFactory.UnflattenedModel(
                properties: SampleTypeSpecModelFactory.ExplicitFlattenProperties(count: 56)).Properties.Count);
            Assert.IsNull(typeof(UnflattenedModel).GetProperty("Name"));

            // Automatic safe flattening requires one independent property; this
            // unmarked two-leaf wrapper must stay public even with the hook enabled.
            Assert.IsNotNull(typeof(SafeFlattenSample.UnflattenedModel).GetProperty("Properties"));
            Assert.IsNull(typeof(SafeFlattenSample.UnflattenedModel).GetProperty("Name"));
            Assert.IsNull(typeof(SafeFlattenSample.UnflattenedModel).GetProperty("Count"));
            var safeUnmarked = new SafeFlattenSample.UnflattenedModel(
                new SafeFlattenSample.ExplicitFlattenProperties("nested", 56));
            var safeFactoryCreated = SafeFlattenSample.SafeFlattenSampleModelFactory.UnflattenedModel(
                properties: SafeFlattenSample.SafeFlattenSampleModelFactory.ExplicitFlattenProperties(name: "nested", count: 56));
            foreach (var model in new[] { safeUnmarked, safeFactoryCreated })
            {
                Assert.AreEqual("nested", model.Properties.Name);
                Assert.AreEqual(56, model.Properties.Count);
                model.Properties.Name = "updated";
                model.Properties.Count = -7;
                const string json = "{\"properties\":{\"name\":\"updated\",\"count\":-7}}";
                AssertGeneratedJson(json, model);
                var roundTrip = ModelReaderWriter.Read<SafeFlattenSample.UnflattenedModel>(
                    ModelReaderWriter.Write(model, options), options)!;
                Assert.AreEqual("updated", roundTrip.Properties.Name);
                Assert.AreEqual(-7, roundTrip.Properties.Count);
                AssertGeneratedJson(json, roundTrip);
            }
            var safeResponse = ModelReaderWriter.Read<SafeFlattenSample.UnflattenedModel>(
                BinaryData.FromString("{\"properties\":{\"name\":\"response\",\"count\":91}}"), options)!;
            Assert.AreEqual("response", safeResponse.Properties.Name);
            Assert.AreEqual(91, safeResponse.Properties.Count);
            AssertGeneratedJson("{\"properties\":{\"name\":\"response\",\"count\":91}}", safeResponse);
        }

        [TestCase("[0].description", 0, 3, ".description")]
        [TestCase("[12].description", 12, 4, ".description")]
        [TestCase("[0]", 0, 3, "")]
        [TestCase("[12][3].description", 12, 4, "[3].description")]
        [TestCase("[2147483647].description", int.MaxValue, 12, ".description")]
        public void TryGetIndexConsumesCompleteIndexSegment(string path, int expectedIndex, int expectedBytesConsumed, string expectedRemainder)
        {
            ReadOnlySpan<byte> slice = Encoding.UTF8.GetBytes(path);

            Assert.That(slice.TryGetIndex(out int index, out int bytesConsumed), Is.True);
            Assert.That(index, Is.EqualTo(expectedIndex));
            Assert.That(bytesConsumed, Is.EqualTo(expectedBytesConsumed));
            Assert.That(Encoding.UTF8.GetString(slice.Slice(bytesConsumed)), Is.EqualTo(expectedRemainder));
        }

        [TestCase("")]
        [TestCase("0]")]
        [TestCase("[")]
        [TestCase("[]")]
        [TestCase("[-1]")]
        [TestCase("[0")]
        [TestCase("[abc]")]
        [TestCase("[2147483648]")]
        public void TryGetIndexRejectsInvalidIndex(string path)
        {
            ReadOnlySpan<byte> slice = Encoding.UTF8.GetBytes(path);

            Assert.That(slice.TryGetIndex(out _, out int bytesConsumed), Is.False);
            Assert.That(bytesConsumed, Is.Zero);
        }

        [TestCase("a", "$['a']")]
        [TestCase("a.b", "$['a.b']")]
        [TestCase("$.a", "$['$.a']")]
        [TestCase("a'.b", "$['a'.b']")]
        public void GetJsonPatchPathQuotesPropertyName(string name, string expectedPath)
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, int> { [name] = 1 }));
            var property = document.RootElement.EnumerateObject().Single();

            Assert.That(Encoding.UTF8.GetString(property.GetJsonPatchPath()), Is.EqualTo(expectedPath));
        }

        [TestCase("")]
        [TestCase("a[0]")]
        [TestCase("a[foo]")]
        [TestCase("a]")]
        [TestCase("[0]")]
        [TestCase("$")]
        [TestCase("$schema")]
        public void GetJsonPatchPathUsesPreviousPathForUnsupportedPropertyName(string name)
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, int> { [name] = 1 }));
            var property = document.RootElement.EnumerateObject().Single();

            Assert.That(Encoding.UTF8.GetString(property.GetJsonPatchPath()), Is.EqualTo("$." + name));
        }

        [TestCase(short.MinValue, "-32768")]
        [TestCase(short.MaxValue, "32767")]
        [TestCase(ushort.MinValue, "0")]
        [TestCase(ushort.MaxValue, "65535")]
        [TestCase(uint.MinValue, "0")]
        [TestCase(uint.MaxValue, "4294967295")]
        [TestCase(ulong.MinValue, "0")]
        [TestCase(ulong.MaxValue, "18446744073709551615")]
        public void WriteObjectValuePreservesIntegerRange(object value, string expected)
        {
            var buffer = new ArrayBufferWriter<byte>();
            using var writer = new Utf8JsonWriter(buffer);

            writer.WriteObjectValue(value);
            writer.Flush();

            Assert.AreEqual(expected, Encoding.UTF8.GetString(buffer.WrittenSpan));
        }

        private static IEnumerable<TestCaseData> NestedIntegerCollections()
            => IntegerCollections<short>(short.MinValue, short.MaxValue, "-32768,32767")
                .Concat(IntegerCollections<ushort>(ushort.MinValue, ushort.MaxValue, "0,65535"))
                .Concat(IntegerCollections<uint>(uint.MinValue, uint.MaxValue, "0,4294967295"))
                .Concat(IntegerCollections<ulong>(ulong.MinValue, ulong.MaxValue, "0,18446744073709551615"));

        private static IEnumerable<TestCaseData> IntegerCollections<T>(T min, T max, string numbers) where T : struct
        {
            (object Collection, string Expected)[] collections =
            [
                (new T[] { min, max }, $"[{numbers}]"),
                (new List<T> { min, max }, $"[{numbers}]"),
                (new T?[] { min, null, max }, $"[{numbers.Replace(",", ",null,")}]"),
                (Array.Empty<T>(), "[]")
            ];
            foreach (var (collection, expected) in collections)
            {
                foreach (var isDictionary in new[] { false, true })
                {
                    foreach (var isAsync in new[] { false, true })
                    {
                        yield return new TestCaseData(collection, expected, isDictionary, isAsync);
                    }
                }
            }
        }

        [TestCaseSource(nameof(NestedIntegerCollections))]
        public async Task NestedIntegerRequestBodiesSerialize(
            object collection,
            string expected,
            bool isDictionary,
            bool isAsync)
        {
            using var content = isDictionary
                ? BinaryContentHelper.FromDictionary(new Dictionary<string, object> { ["numbers"] = collection })
                : BinaryContentHelper.FromEnumerable<object>(new[] { collection });
            using var stream = new MemoryStream();
            if (isAsync)
            {
                await content.WriteToAsync(stream, default);
            }
            else
            {
                content.WriteTo(stream, default);
            }

            Assert.AreEqual(isDictionary ? $"{{\"numbers\":{expected}}}" : $"[{expected}]", Encoding.UTF8.GetString(stream.ToArray()));
        }

        [Test]
        public void WriteObjectValuePreservesDictionaryAndByteArrayHandling()
        {
            var buffer = new ArrayBufferWriter<byte>();
            using var writer = new Utf8JsonWriter(buffer);

            writer.WriteObjectValue(new Dictionary<string, object>
            {
                ["bytes"] = new byte[] { 0, 1, 255 },
                ["nested"] = new Dictionary<string, object> { ["count"] = 1 }
            });
            writer.Flush();

            Assert.AreEqual("""{"bytes":"AAH/","nested":{"count":1}}""", Encoding.UTF8.GetString(buffer.WrittenSpan));
        }

        [Test]
        public void WriteObjectValueRejectsUnsupportedCollectionElements()
        {
            var buffer = new ArrayBufferWriter<byte>();
            using var writer = new Utf8JsonWriter(buffer);

            Assert.Throws<NotSupportedException>(() => writer.WriteObjectValue(new[] { new object() }));
        }

        [TestCase("{ \"text\": \"こんにちは 🌍\", \"escaped\": \"\\u0061\" }")]
        [TestCase("[1, true, null, {\"nested\": []}]")]
        [TestCase("\"hello\"")]
        [TestCase("1.2300e+10")]
        [TestCase("null")]
        public void GetUtf8BytesPreservesRawJsonAfterDocumentIsDisposed(string json)
        {
            BinaryData data;
            using (var document = JsonDocument.Parse($"{{\"value\":{json}}}"))
            {
                data = document.RootElement.GetProperty("value").GetUtf8Bytes();
            }

            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(json), data.ToArray());
        }

        [Test]
        public void GetUtf8BytesRejectsUndefinedElement()
        {
            Assert.Throws<InvalidOperationException>(() => default(JsonElement).GetUtf8Bytes());
        }

        [Test]
        public void GetUtf8BytesRejectsDisposedDocument()
        {
            var document = JsonDocument.Parse("{}");
            var element = document.RootElement;
            document.Dispose();

            Assert.Throws<ObjectDisposedException>(() => element.GetUtf8Bytes());
        }

        [TestCase(0, "D")]
        [TestCase(1, "D")]
        [TestCase(2, "D")]
        [TestCase(3, "D")]
        [TestCase(4096, "D")]
        [TestCase(0, "U")]
        [TestCase(1, "U")]
        [TestCase(2, "U")]
        [TestCase(3, "U")]
        [TestCase(4096, "U")]
        public void WriteBase64StringValueMatchesExistingFormat(int payloadSize, string format)
        {
            byte[] payload = Enumerable.Range(0, payloadSize).Select(i => (byte)(i * 37)).ToArray();

            AssertBase64Value(payload, format);
        }

        // payloads below encode to base64 values containing the url unsafe characters '+' and '/'
        // as well as the various padding combinations
        [TestCase(new byte[] { 0xFB, 0xFF }, "U", "+/8=")]
        [TestCase(new byte[] { 0xFB, 0xFF, 0xBF }, "U", "+/+/")]
        [TestCase(new byte[] { 0xFF }, "U", "/w==")]
        [TestCase(new byte[] { 0x03, 0xEF, 0xFF }, "U", "A+//")]
        [TestCase(new byte[] { 0xFB, 0xFF }, "D", "+/8=")]
        [TestCase(new byte[] { 0xFB, 0xFF, 0xBF }, "D", "+/+/")]
        [TestCase(new byte[] { 0xFF }, "D", "/w==")]
        [TestCase(new byte[] { 0x03, 0xEF, 0xFF }, "D", "A+//")]
        public void WriteBase64StringValueHandlesUrlUnsafeCharacters(byte[] payload, string format, string base64)
        {
            Assert.AreEqual(base64, Convert.ToBase64String(payload));

            AssertBase64Value(payload, format);
        }

        private static readonly Dictionary<string, (string Json, Action<OptionalNullableProperties, bool> SetValue, Func<OptionalNullableProperties, object?> GetValue)> OptionalNullableScalarCases = new()
        {
            ["inheritedNullable"] = ("\"inherited\"", (model, isNull) => model.InheritedNullable = isNull ? null : "inherited", model => model.InheritedNullable),
            ["nullableModel"] = ("""{"value":"child"}""", (model, isNull) => model.NullableModel = isNull ? null : new OptionalNullableChild("child"), model => model.NullableModel),
            ["nullableString"] = ("\"text\"", (model, isNull) => model.NullableString = isNull ? null : "text", model => model.NullableString),
            ["nullableInt"] = ("42", (model, isNull) => model.NullableInt = isNull ? null : 42, model => model.NullableInt),
            ["nullableBoolean"] = ("false", (model, isNull) => model.NullableBoolean = isNull ? null : false, model => model.NullableBoolean),
            ["nullableEnum"] = ("\"2\"", (model, isNull) => model.NullableEnum = isNull ? null : StringFixedEnum.Two, model => model.NullableEnum),
            ["nullableDateTime"] = ("\"2026-01-02T03:04:05.0000000Z\"", (model, isNull) => model.NullableOn = isNull ? null : new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), model => model.NullableOn),
            ["nullableBytes"] = ("\"AAH/\"", (model, isNull) => model.NullableBytes = isNull ? null : BinaryData.FromBytes(new byte[] { 0, 1, 255 }), model => model.NullableBytes),
        };

        private static IEnumerable<string> OptionalNullableScalarNames => OptionalNullableScalarCases.Keys;

        [Test]
        public void OptionalNullableFieldNames_PreserveAdditionalProperties([Values("W", "J")] string format)
        {
            var model = new OptionalNullableFieldNames();
            model.AdditionalProperties["extra"] = "additional";
            AssertModelJson(model, """{"extra":"additional"}""", format);

            model.AdditionalStringProperties = null;
            model.AdditionalStringPropertiesIsDefined = "defined";
            AssertModelJson(model, """{"additionalStringProperties":null,"additionalStringPropertiesIsDefined":"defined","extra":"additional"}""", format);

            model.AdditionalStringProperties = "value";
            model.AdditionalStringPropertiesIsDefined = null;
            AssertModelJson(model, """{"additionalStringProperties":"value","additionalStringPropertiesIsDefined":null,"extra":"additional"}""", format);
        }

        [Test]
        public void OptionalNullableFieldNames_RoundTrip(
            [Values(
                "{}",
                """{"additionalStringProperties":null}""",
                """{"extra":null}""",
                """{"extra":""}""",
                """{"extra":"additional","second":null}""",
                """{"additionalStringProperties":null,"additionalStringPropertiesIsDefined":null,"extra":null}""",
                """{"additionalStringProperties":"value","additionalStringPropertiesIsDefined":null,"extra":"additional"}""")] string json,
            [Values("W", "J")] string readFormat,
            [Values("W", "J")] string writeFormat,
            [Values(null, JsonTokenType.None, JsonTokenType.StartObject)] JsonTokenType? readerToken)
        {
            var model = ReadOptionalNullableFieldNames(json, readFormat, readerToken);

            using var expected = JsonDocument.Parse(json);
            var additionalProperties = expected.RootElement.EnumerateObject()
                .Where(p => p.Name is not "additionalStringProperties" and not "additionalStringPropertiesIsDefined").ToArray();
            Assert.That(model.AdditionalProperties.Keys, Is.EquivalentTo(additionalProperties.Select(p => p.Name)));
            foreach (var property in additionalProperties)
            {
                Assert.That(model.AdditionalProperties[property.Name], Is.EqualTo(property.Value.GetString()));
            }

            AssertModelJson(model, json, writeFormat);
        }

        [TestCaseSource(nameof(DuplicateAdditionalPropertiesTestCases))]
        public void OptionalNullableFieldNames_DuplicateAdditionalPropertiesUseLastValue(
            string json,
            string? expectedValue,
            string expectedJson,
            string readFormat,
            string writeFormat,
            JsonTokenType? readerToken)
        {
            var model = ReadOptionalNullableFieldNames(json, readFormat, readerToken);

            Assert.That(model.AdditionalProperties, Has.Count.EqualTo(1));
            Assert.That(model.AdditionalProperties["extra"], Is.EqualTo(expectedValue));
            AssertModelJson(model, expectedJson, writeFormat);
        }

        private static IEnumerable<TestCaseData> DuplicateAdditionalPropertiesTestCases
        {
            get
            {
                (string Json, string? ExpectedValue, string ExpectedJson)[] duplicateCases =
                [
                    ("""{"extra":null,"extra":"last"}""", "last", """{"extra":"last"}"""),
                    ("""{"extra":"first","extra":null}""", null, """{"extra":null}""")
                ];
                foreach (var (json, expectedValue, expectedJson) in duplicateCases)
                {
                    foreach (var readFormat in new[] { "W", "J" })
                    {
                        foreach (var writeFormat in new[] { "W", "J" })
                        {
                            foreach (var readerToken in new JsonTokenType?[] { null, JsonTokenType.None, JsonTokenType.StartObject })
                            {
                                yield return new TestCaseData(json, expectedValue, expectedJson, readFormat, writeFormat, readerToken);
                            }
                        }
                    }
                }
            }
        }

        [TestCaseSource(nameof(DuplicateUnionAdditionalPropertiesTestCases))]
        public void UnionAdditionalProperties_DuplicatePropertiesUseLastValue(
            string json,
            string expectedJson,
            JsonValueKind expectedKind,
            string readFormat,
            string writeFormat,
            JsonTokenType? readerToken)
        {
            var model = ReadJsonModel(json, readFormat, readerToken, new UnionAdditionalProperties());

            Assert.That(
                model.AdditionalProperties.Count +
                model.AdditionalInt32Properties.Count +
                model.AdditionalBooleanProperties.Count,
                Is.EqualTo(1));
            Assert.That(model.AdditionalProperties.ContainsKey("extra"), Is.EqualTo(expectedKind is JsonValueKind.String or JsonValueKind.Null));
            Assert.That(model.AdditionalInt32Properties.ContainsKey("extra"), Is.EqualTo(expectedKind == JsonValueKind.Number));
            Assert.That(model.AdditionalBooleanProperties.ContainsKey("extra"), Is.EqualTo(expectedKind is JsonValueKind.True or JsonValueKind.False));
            AssertModelJson(model, expectedJson, writeFormat);
        }

        private static IEnumerable<TestCaseData> DuplicateUnionAdditionalPropertiesTestCases
        {
            get
            {
                (string Json, string ExpectedJson, JsonValueKind ExpectedKind)[] duplicateCases =
                [
                    ("""{"extra":"first","extra":1}""", """{"extra":1}""", JsonValueKind.Number),
                    ("""{"extra":1,"extra":"last"}""", """{"extra":"last"}""", JsonValueKind.String),
                    ("""{"extra":"first","extra":true}""", """{"extra":true}""", JsonValueKind.True),
                    ("""{"extra":true,"extra":"last"}""", """{"extra":"last"}""", JsonValueKind.String),
                    ("""{"extra":1,"extra":false}""", """{"extra":false}""", JsonValueKind.False),
                    ("""{"extra":false,"extra":1}""", """{"extra":1}""", JsonValueKind.Number),
                    ("""{"extra":"first","extra":null}""", """{"extra":null}""", JsonValueKind.Null),
                    ("""{"extra":null,"extra":"last"}""", """{"extra":"last"}""", JsonValueKind.String),
                    ("""{"extra":1,"extra":null}""", """{"extra":null}""", JsonValueKind.Null),
                    ("""{"extra":null,"extra":1}""", """{"extra":1}""", JsonValueKind.Number),
                    ("""{"extra":true,"extra":null}""", """{"extra":null}""", JsonValueKind.Null),
                    ("""{"extra":null,"extra":false}""", """{"extra":false}""", JsonValueKind.False)
                ];
                foreach (var (json, expectedJson, expectedKind) in duplicateCases)
                {
                    foreach (var readFormat in new[] { "W", "J" })
                    {
                        foreach (var writeFormat in new[] { "W", "J" })
                        {
                            foreach (var readerToken in new JsonTokenType?[] { null, JsonTokenType.None, JsonTokenType.StartObject })
                            {
                                yield return new TestCaseData(json, expectedJson, expectedKind, readFormat, writeFormat, readerToken);
                            }
                        }
                    }
                }
            }
        }

        [Test]
        public void OptionalNullableProperties_PublicPropertyTypesAreUnchanged()
        {
            var propertyTypes = new Dictionary<string, Type>
            {
                [nameof(OptionalNullableProperties.InheritedNullable)] = typeof(string),
                [nameof(OptionalNullableProperties.NullableModel)] = typeof(OptionalNullableChild),
                [nameof(OptionalNullableProperties.NullableString)] = typeof(string),
                [nameof(OptionalNullableProperties.NullableInt)] = typeof(int?),
                [nameof(OptionalNullableProperties.NullableBoolean)] = typeof(bool?),
                [nameof(OptionalNullableProperties.NullableEnum)] = typeof(StringFixedEnum?),
                [nameof(OptionalNullableProperties.NullableOn)] = typeof(DateTimeOffset?),
                [nameof(OptionalNullableProperties.NullableBytes)] = typeof(BinaryData),
                [nameof(OptionalNullableProperties.NullableList)] = typeof(IList<string>),
                [nameof(OptionalNullableProperties.NullableDictionary)] = typeof(IDictionary<string, int?>),
                [nameof(OptionalNullableProperties.ReadOnlyNullable)] = typeof(string),
                [nameof(OptionalNullableProperties.RequiredNullable)] = typeof(string),
                [nameof(OptionalNullableProperties.OptionalNonNullable)] = typeof(string),
                [nameof(OptionalNullableProperties.OptionalNonNullableInt)] = typeof(int?)
            };

            foreach (var property in propertyTypes)
            {
                Assert.That(typeof(OptionalNullableProperties).GetProperty(property.Key)!.PropertyType, Is.EqualTo(property.Value), property.Key);
            }
        }

        [Test]
        public void OptionalNullableProperties_UntouchedPropertiesAreOmitted([Values("W", "J")] string format)
        {
            var model = new OptionalNullableProperties(requiredNullable: null);

            foreach (var scalarCase in OptionalNullableScalarCases.Values)
            {
                Assert.That(scalarCase.GetValue(model), Is.Null);
            }
            Assert.That(model.NullableList, Is.Empty);
            Assert.That(model.NullableDictionary, Is.Empty);
            AssertModelJson(model, """{"requiredNullable":null}""", format);
        }

        [Test]
        public void OptionalNullableProperties_ExplicitNullSetterWritesNull(
            [ValueSource(nameof(OptionalNullableScalarNames))] string propertyName,
            [Values("W", "J")] string format,
            [Values(false, true)] bool deserialize)
        {
            var model = deserialize
                ? ReadOptionalNullableProperties("""{"requiredNullable":null}""", format)
                : new OptionalNullableProperties(requiredNullable: null);
            var scalarCase = OptionalNullableScalarCases[propertyName];

            scalarCase.SetValue(model, true);
            Assert.That(scalarCase.GetValue(model), Is.Null);
            AssertModelJson(model, OptionalNullableJson(propertyName, "null"), format);

            scalarCase.SetValue(model, true);
            AssertModelJson(model, OptionalNullableJson(propertyName, "null"), format);
        }

        [Test]
        public void OptionalNullableProperties_ValueNullValueTransitions(
            [ValueSource(nameof(OptionalNullableScalarNames))] string propertyName,
            [Values("W", "J")] string format,
            [Values(false, true)] bool deserialize)
        {
            var model = deserialize
                ? ReadOptionalNullableProperties(OptionalNullableJson(propertyName, "null"), format)
                : new OptionalNullableProperties(requiredNullable: null);
            var scalarCase = OptionalNullableScalarCases[propertyName];

            scalarCase.SetValue(model, false);
            Assert.That(scalarCase.GetValue(model), Is.Not.Null);
            AssertModelJson(model, OptionalNullableJson(propertyName, scalarCase.Json), format);

            scalarCase.SetValue(model, true);
            Assert.That(scalarCase.GetValue(model), Is.Null);
            AssertModelJson(model, OptionalNullableJson(propertyName, "null"), format);

            scalarCase.SetValue(model, false);
            Assert.That(scalarCase.GetValue(model), Is.Not.Null);
            AssertModelJson(model, OptionalNullableJson(propertyName, scalarCase.Json), format);
        }

        [Test]
        public void OptionalNullableProperties_DeserializePreservesPresence(
            [ValueSource(nameof(OptionalNullableScalarNames))] string propertyName,
            [Values("absent", "null", "value")] string state,
            [Values("W", "J")] string readFormat,
            [Values("W", "J")] string writeFormat,
            [Values(false, true)] bool useJsonModel)
        {
            var scalarCase = OptionalNullableScalarCases[propertyName];
            string json = state == "absent"
                ? """{"requiredNullable":null}"""
                : OptionalNullableJson(propertyName, state == "null" ? "null" : scalarCase.Json);
            var model = ReadOptionalNullableProperties(json, readFormat, useJsonModel);

            Assert.That(scalarCase.GetValue(model), state == "value" ? Is.Not.Null : Is.Null);
            AssertModelJson(model, json, writeFormat);
        }

        [Test]
        public void OptionalNullableProperties_DuplicatePropertyLastValueWins(
            [ValueSource(nameof(OptionalNullableScalarNames))] string propertyName,
            [Values(false, true)] bool nullLast,
            [Values("W", "J")] string format)
        {
            var scalarCase = OptionalNullableScalarCases[propertyName];
            string first = nullLast ? scalarCase.Json : "null";
            string last = nullLast ? "null" : scalarCase.Json;
            string json = $"{{\"requiredNullable\":null,\"{propertyName}\":{first},\"{propertyName}\":{last}}}";
            var model = ReadOptionalNullableProperties(json, format);

            Assert.That(scalarCase.GetValue(model), nullLast ? Is.Null : Is.Not.Null);
            AssertModelJson(model, OptionalNullableJson(propertyName, last), format);
        }

        [Test]
        public void OptionalNullableProperties_RequiredAndNonNullableControls([Values("W", "J")] string format)
        {
            var model = new OptionalNullableProperties(requiredNullable: null)
            {
                OptionalNonNullable = null,
                OptionalNonNullableInt = null,
                NullableInt = 0,
                NullableBoolean = false,
                NullableString = string.Empty
            };
            AssertModelJson(model, """{"requiredNullable":null,"nullableInt":0,"nullableBoolean":false,"nullableString":""}""", format);

            model.RequiredNullable = "required";
            model.OptionalNonNullable = "optional";
            model.OptionalNonNullableInt = 0;
            AssertModelJson(model, """{"requiredNullable":"required","optionalNonNullable":"optional","optionalNonNullableInt":0,"nullableInt":0,"nullableBoolean":false,"nullableString":""}""", format);

            model.RequiredNullable = null;
            model.OptionalNonNullable = null;
            model.OptionalNonNullableInt = null;
            AssertModelJson(model, """{"requiredNullable":null,"nullableInt":0,"nullableBoolean":false,"nullableString":""}""", format);
        }

        [Test]
        public void OptionalNullableProperties_FactoryDefaultsRemainOmitted([Values("W", "J")] string format)
        {
            var model = SampleTypeSpecModelFactory.OptionalNullableProperties();
            AssertModelJson(model, """{"requiredNullable":null,"nullableList":[]}""", format);

            // Factories retain their existing collection materialization and scalar default semantics.
            model = SampleTypeSpecModelFactory.OptionalNullableProperties(
                inheritedNullable: null,
                nullableModel: null,
                nullableString: null,
                nullableInt: null,
                nullableBoolean: null,
                nullableEnum: null,
                nullableOn: null,
                nullableBytes: null,
                nullableList: null,
                nullableDictionary: null,
                readOnlyNullable: null);
            AssertModelJson(model, """{"requiredNullable":null,"nullableList":[]}""", format);

            model.NullableString = null;
            AssertModelJson(model, """{"requiredNullable":null,"nullableList":[],"nullableString":null}""", format);
        }

        [Test]
        public void OptionalNullableProperties_FactoryValuesCanBeCleared([Values("W", "J")] string format)
        {
            var model = SampleTypeSpecModelFactory.OptionalNullableProperties(
                inheritedNullable: "inherited",
                nullableModel: new OptionalNullableChild("child"),
                nullableString: "text",
                nullableInt: 42,
                nullableBoolean: false,
                nullableEnum: StringFixedEnum.Two,
                nullableOn: new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
                nullableBytes: BinaryData.FromBytes(new byte[] { 0, 1, 255 }));
            string values = string.Join(",", OptionalNullableScalarCases.Select(item => $"\"{item.Key}\":{item.Value.Json}"));
            AssertModelJson(model, $"{{\"requiredNullable\":null,\"nullableList\":[],{values}}}", format);

            foreach (var scalarCase in OptionalNullableScalarCases.Values)
            {
                scalarCase.SetValue(model, true);
            }
            string nulls = string.Join(",", OptionalNullableScalarNames.Select(name => $"\"{name}\":null"));
            AssertModelJson(model, $"{{\"requiredNullable\":null,\"nullableList\":[],{nulls}}}", format);
        }

        [Test]
        public void OptionalNullableCollections_ReadingEmptyCollectionsDoesNotDefineThem(
            [Values("W", "J")] string format,
            [Values(false, true)] bool deserialize)
        {
            var model = deserialize
                ? ReadOptionalNullableProperties("""{"requiredNullable":null}""", format)
                : new OptionalNullableProperties(requiredNullable: null);

            Assert.That(model.NullableList.Count, Is.Zero);
            Assert.That(model.NullableList.Any(), Is.False);
            Assert.That(model.NullableDictionary.Count, Is.Zero);
            Assert.That(model.NullableDictionary.Keys, Is.Empty);
            Assert.That(model.NullableDictionary.Values, Is.Empty);
            AssertModelJson(model, """{"requiredNullable":null}""", format);
        }

        [Test]
        public void OptionalNullableCollections_AddAndClearDefineCollections(
            [Values("W", "J")] string format,
            [Values(false, true)] bool clearWithoutAdding)
        {
            var model = new OptionalNullableProperties(requiredNullable: null);

            if (!clearWithoutAdding)
            {
                model.NullableList.Add(null);
                model.NullableList.Add("item");
                model.NullableDictionary.Add("null", null);
                model.NullableDictionary.Add("value", 42);
                AssertModelJson(model, """{"requiredNullable":null,"nullableList":[null,"item"],"nullableDictionary":{"null":null,"value":42}}""", format);
            }

            model.NullableList.Clear();
            model.NullableDictionary.Clear();
            AssertModelJson(model, """{"requiredNullable":null,"nullableList":[],"nullableDictionary":{}}""", format);
        }

        [Test]
        public void OptionalNullableCollections_ExplicitNullAndReplacementPreservePresence(
            [Values("W", "J")] string format,
            [Values(false, true)] bool deserialize)
        {
            var model = deserialize
                ? ReadOptionalNullableProperties("""{"requiredNullable":null}""", format)
                : new OptionalNullableProperties(requiredNullable: null);
            model.NullableList = null;
            model.NullableDictionary = null;
            AssertModelJson(model, """{"requiredNullable":null,"nullableList":null,"nullableDictionary":null}""", format);

            model.NullableList = new List<string> { null!, "item" };
            model.NullableDictionary = new Dictionary<string, int?> { ["null"] = null, ["value"] = 42 };
            AssertModelJson(model, """{"requiredNullable":null,"nullableList":[null,"item"],"nullableDictionary":{"null":null,"value":42}}""", format);

            model.NullableList = null;
            model.NullableDictionary = null;
            AssertModelJson(model, """{"requiredNullable":null,"nullableList":null,"nullableDictionary":null}""", format);

            model.NullableList = new List<string>();
            model.NullableDictionary = new Dictionary<string, int?>();
            AssertModelJson(model, """{"requiredNullable":null,"nullableList":[],"nullableDictionary":{}}""", format);
        }

        [Test]
        public void OptionalNullableCollections_DeserializePreservesPresence(
            [Values("absent", "null", "empty", "populated")] string state,
            [Values("W", "J")] string readFormat,
            [Values("W", "J")] string writeFormat,
            [Values(false, true)] bool useJsonModel)
        {
            string json = state switch
            {
                "absent" => """{"requiredNullable":null}""",
                "null" => """{"requiredNullable":null,"nullableList":null,"nullableDictionary":null}""",
                "empty" => """{"requiredNullable":null,"nullableList":[],"nullableDictionary":{}}""",
                _ => """{"requiredNullable":null,"nullableList":[null,"item"],"nullableDictionary":{"null":null,"value":42}}"""
            };
            var model = ReadOptionalNullableProperties(json, readFormat, useJsonModel);

            if (state == "populated")
            {
                Assert.That(model.NullableList, Is.EqualTo(new string?[] { null, "item" }));
                Assert.That(model.NullableDictionary["null"], Is.Null);
                Assert.That(model.NullableDictionary["value"], Is.EqualTo(42));
            }
            AssertModelJson(model, json, writeFormat);
        }

        [Test]
        public void OptionalNullableCollections_DuplicatePropertyLastValueWins(
            [Values(false, true)] bool nullLast,
            [Values("W", "J")] string format)
        {
            string firstList = nullLast ? "[null,\"item\"]" : "null";
            string lastList = nullLast ? "null" : "[null,\"item\"]";
            string firstDictionary = nullLast ? "{\"key\":null}" : "null";
            string lastDictionary = nullLast ? "null" : "{\"key\":null}";
            string json = $"{{\"requiredNullable\":null,\"nullableList\":{firstList},\"nullableList\":{lastList},\"nullableDictionary\":{firstDictionary},\"nullableDictionary\":{lastDictionary}}}";
            var model = ReadOptionalNullableProperties(json, format);

            AssertModelJson(model, $"{{\"requiredNullable\":null,\"nullableList\":{lastList},\"nullableDictionary\":{lastDictionary}}}", format);
        }

        [Test]
        public void OptionalNullableProperties_ReadOnlyNullPersistsOnlyInJson(
            [Values("absent", "null", "value")] string state,
            [Values("W", "J")] string format)
        {
            string json = state == "absent"
                ? """{"requiredNullable":null}"""
                : OptionalNullableJson("readOnlyNullable", state == "null" ? "null" : "\"output\"");
            var model = ReadOptionalNullableProperties(json, "J");

            Assert.That(model.ReadOnlyNullable, Is.EqualTo(state == "value" ? "output" : null));
            AssertModelJson(model, format == "J" ? json : """{"requiredNullable":null}""", format);
        }

        [Test]
        public void OptionalNullableProperties_NestedWireSerializationPreservesPresence()
        {
            var child = new OptionalNullableProperties(requiredNullable: null);
            var model = new OptionalNullableContainer(child);
            AssertModelJson(model, """{"child":{"requiredNullable":null}}""", "W");

            child.InheritedNullable = null;
            child.NullableModel = null;
            child.NullableString = null;
            child.NullableList = null;
            child.NullableDictionary = null;
            AssertModelJson(model, """{"child":{"requiredNullable":null,"inheritedNullable":null,"nullableModel":null,"nullableString":null,"nullableList":null,"nullableDictionary":null}}""", "W");

            child = ReadOptionalNullableProperties("""{"requiredNullable":null,"inheritedNullable":null,"nullableModel":null,"readOnlyNullable":null}""", "J");
            model = new OptionalNullableContainer(child);
            AssertModelJson(model, """{"child":{"requiredNullable":null,"inheritedNullable":null,"nullableModel":null}}""", "W");
        }

        [Test]
        public void NullableDynamicModel_PropertySetterNullPreservesPresence([Values("W", "J")] string format)
        {
            var model = new NullableDynamicModel();
            AssertModelJson(model, "{}", format);

            model.ModelValue = null;
            AssertModelJson(model, """{"modelValue":null}""", format);

            model.ModelValue = new AnotherDynamicModel("value");
            AssertModelJson(model, """{"modelValue":{"bar":"value"}}""", format);

            model.ModelValue = null;
            AssertModelJson(model, """{"modelValue":null}""", format);
        }

        [Test]
        public void OptionalNullableDynamicProperties_PreserveInheritedPresence([Values("W", "J")] string format)
        {
            var model = new OptionalNullableDynamicProperties();
            AssertModelJson(model, "{}", format);
            model.InheritedNullable = null;
            AssertModelJson(model, """{"inheritedNullable":null}""", format);
            model.InheritedNullable = "typed";
            AssertModelJson(model, """{"inheritedNullable":"typed"}""", format);

            model = ModelReaderWriter.Read<OptionalNullableDynamicProperties>(
                BinaryData.FromString("""{"inheritedNullable":null}"""),
                new ModelReaderWriterOptions(format), SampleTypeSpecContext.Default)!;
            AssertModelJson(model, """{"inheritedNullable":null}""", format);

#pragma warning disable SCME0001
            model.Patch.Set("$.inheritedNullable"u8, "patched");
            AssertModelJson(model, """{"inheritedNullable":"patched"}""", format);
            model.Patch.Remove("$.inheritedNullable"u8);
            AssertModelJson(model, "{}", format);
#pragma warning restore SCME0001
        }

        [Test]
        public void NullableDynamicModel_PatchOverridesExplicitPropertyNull([Values("W", "J")] string format)
        {
            var model = new NullableDynamicModel { ModelValue = null };

#pragma warning disable SCME0001
            model.Patch.Set("$.modelValue"u8, """{"bar":"patched"}"""u8);
            AssertModelJson(model, """{"modelValue":{"bar":"patched"}}""", format);

            model.Patch.SetNull("$.modelValue"u8);
            AssertModelJson(model, """{"modelValue":null}""", format);

            model.ModelValue = new AnotherDynamicModel("typed");
            AssertModelJson(model, """{"modelValue":null}""", format);

            model.ModelValue = null;
            model.Patch.Remove("$.modelValue"u8);
            AssertModelJson(model, "{}", format);
#pragma warning restore SCME0001
        }

        [TestCase("""{"bar":"value","a.b":1}""")]
        [TestCase("""{"bar":"value","$.a":1}""")]
        [TestCase("""{"bar":"value","a.":{"b.c":[1,2]}}""")]
        [TestCase("""{"bar":"value","bar.baz":true}""")]
        [TestCase("""{"bar":"value","a":{"b":1},"a.b":2}""")]
        [TestCase("""{"bar":"value","unknown":"text"}""")]
        public void DynamicModel_RoundTripsLiteralUnknownPropertyNames(string json)
        {
            var model = ModelReaderWriter.Read<AnotherDynamicModel>(
                BinaryData.FromString(json), ModelReaderWriterOptions.Json, SampleTypeSpecContext.Default)!;

            AssertModelJson(model, json, "J");
            AssertModelJson(model, json, "W");
        }

        [Test]
        public void DynamicModel_UnknownPropertyNameWithPeriodIsNotTreatedAsPath()
        {
            var model = ModelReaderWriter.Read<AnotherDynamicModel>(
                BinaryData.FromString("""{"bar":"value","a.b":1}"""), ModelReaderWriterOptions.Json, SampleTypeSpecContext.Default)!;

#pragma warning disable SCME0001
            Assert.That(model.Patch.GetJson("$['a.b']"u8).ToString(), Is.EqualTo("1"));
            Assert.That(model.Patch.Contains("$.a"u8), Is.False);
#pragma warning restore SCME0001
        }

        [Test]
        public void DynamicModel_UnknownPropertyCanBeOverriddenWithDotPath()
        {
            var model = ModelReaderWriter.Read<AnotherDynamicModel>(
                BinaryData.FromString("""{"bar":"value","unknown":"text"}"""), ModelReaderWriterOptions.Json, SampleTypeSpecContext.Default)!;

#pragma warning disable SCME0001
            Assert.That(model.Patch.Contains("$.unknown"u8), Is.True);
            model.Patch.Set("$.unknown"u8, "other");
#pragma warning restore SCME0001

            AssertModelJson(model, """{"bar":"value","unknown":"other"}""", "J");
            AssertModelJson(model, """{"bar":"value","unknown":"other"}""", "W");
        }

        [TestCase("foo.bar")]
        [TestCase("listFoo.0")]
        [TestCase("dictionaryFoo.key")]
        public void DynamicModel_UnknownDottedNameIsNotPropagatedToDynamicProperty(string unknownName)
        {
            var json = $$"""{"name":"n","requiredNullableList":[],"requiredNullableDictionary":{},"primitiveDictionary":{},"foo":{"bar":"x"},"listFoo":[],"listOfListFoo":[],"dictionaryFoo":{},"dictionaryOfDictionaryFoo":{},"dictionaryListFoo":{},"listOfDictionaryFoo":[],"{{unknownName}}":1}""";
            var model = ModelReaderWriter.Read<DynamicModel>(
                BinaryData.FromString(json), ModelReaderWriterOptions.Json, SampleTypeSpecContext.Default)!;

            AssertModelJson(model, json, "J");
            AssertModelJson(model, json, "W");
            AssertModelJson(model.Foo, """{"bar":"x"}""", "J");
#pragma warning disable SCME0001
            Assert.That(model.Patch.GetJson(Encoding.UTF8.GetBytes($"$['{unknownName}']")).ToString(), Is.EqualTo("1"));
#pragma warning restore SCME0001
        }

        [TestCase("""{"bar":"value","a[0]":1}""", """{"bar":"value","a":[1]}""")]
        [TestCase("""{"bar":"value","a.b":1,"a[0]":2}""", """{"bar":"value","a.b":1,"a":[2]}""")]
        [TestCase("""{"bar":"value","$schema":1}""", """{"bar":"value","schema":1}""")]
        public void DynamicModel_UsesPreviousPathHandlingForUnsupportedNames(string json, string expectedJson)
        {
            var model = ModelReaderWriter.Read<AnotherDynamicModel>(
                BinaryData.FromString(json), ModelReaderWriterOptions.Json, SampleTypeSpecContext.Default)!;

            AssertModelJson(model, expectedJson, "J");
            AssertModelJson(model, expectedJson, "W");
        }

        [Test]
        public void DynamicModel_InvalidIndexStillThrowsOnRead()
        {
            Assert.Throws<FormatException>(() => ModelReaderWriter.Read<AnotherDynamicModel>(
                BinaryData.FromString("""{"bar":"value","a[foo]":1}"""), ModelReaderWriterOptions.Json, SampleTypeSpecContext.Default));
        }

        [Test]
        public void DynamicModel_EmptyPropertyNameStillThrowsOnWrite()
        {
            var model = ModelReaderWriter.Read<AnotherDynamicModel>(
                BinaryData.FromString("""{"bar":"value","":1}"""), ModelReaderWriterOptions.Json, SampleTypeSpecContext.Default)!;

            Assert.Throws<InvalidOperationException>(() => ModelReaderWriter.Write(model, ModelReaderWriterOptions.Json, SampleTypeSpecContext.Default));
        }

        private static string OptionalNullableJson(string propertyName, string value) =>
            $"{{\"requiredNullable\":null,\"{propertyName}\":{value}}}";

        private static OptionalNullableFieldNames ReadOptionalNullableFieldNames(
            string json,
            string format,
            JsonTokenType? readerToken)
            => ReadJsonModel(json, format, readerToken, new OptionalNullableFieldNames());

        private static T ReadJsonModel<T>(
            string json,
            string format,
            JsonTokenType? readerToken,
            T model)
            where T : IJsonModel<T>
        {
            var data = BinaryData.FromString(json);
            var options = new ModelReaderWriterOptions(format);
            if (readerToken is not { } token)
            {
                return ModelReaderWriter.Read<T>(data, options, SampleTypeSpecContext.Default)!;
            }

            var reader = new Utf8JsonReader(data.ToMemory().Span);
            if (token == JsonTokenType.StartObject)
            {
                Assert.That(reader.Read(), Is.True);
            }
            Assert.That(reader.TokenType, Is.EqualTo(token));
            model = model.Create(ref reader, options)!;
            Assert.That(reader.TokenType, Is.EqualTo(JsonTokenType.EndObject));
            Assert.That(reader.BytesConsumed, Is.EqualTo(data.ToMemory().Length));
            Assert.That(reader.Read(), Is.False);
            return model;
        }

        private static OptionalNullableProperties ReadOptionalNullableProperties(string json, string format, bool useJsonModel = false)
        {
            var options = new ModelReaderWriterOptions(format);
            var data = BinaryData.FromString(json);
            if (useJsonModel)
            {
                var reader = new Utf8JsonReader(data.ToMemory().Span);
                return ((IJsonModel<OptionalNullableProperties>)new OptionalNullableProperties(requiredNullable: null)).Create(ref reader, options)!;
            }
            return ModelReaderWriter.Read<OptionalNullableProperties>(data, options, SampleTypeSpecContext.Default)!;
        }

        private static void AssertModelJson<T>(T model, string expectedJson, string format) where T : IJsonModel<T>
        {
            var options = new ModelReaderWriterOptions(format);
            using var expected = JsonDocument.Parse(expectedJson);
            using var actual = JsonDocument.Parse(ModelReaderWriter.Write(model, options, SampleTypeSpecContext.Default));
            AssertJsonShape(expected.RootElement, actual.RootElement);

            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                model.Write(writer, options);
            }
            using var direct = JsonDocument.Parse(buffer.WrittenMemory);
            AssertJsonShape(expected.RootElement, direct.RootElement);
        }

        private static void AssertJsonShape(JsonElement expected, JsonElement actual)
        {
            Assert.That(actual.ValueKind, Is.EqualTo(expected.ValueKind));
            switch (expected.ValueKind)
            {
                case JsonValueKind.Object:
                    Assert.That(
                        actual.EnumerateObject().Select(property => property.Name),
                        Is.EquivalentTo(expected.EnumerateObject().Select(property => property.Name)));
                    foreach (var property in expected.EnumerateObject())
                    {
                        AssertJsonShape(property.Value, actual.GetProperty(property.Name));
                    }
                    break;
                case JsonValueKind.Array:
                    Assert.That(actual.GetArrayLength(), Is.EqualTo(expected.GetArrayLength()));
                    for (int i = 0; i < expected.GetArrayLength(); i++)
                    {
                        AssertJsonShape(expected[i], actual[i]);
                    }
                    break;
                case JsonValueKind.String:
                    Assert.That(actual.GetString(), Is.EqualTo(expected.GetString()));
                    break;
                case JsonValueKind.Number:
                    Assert.That(actual.GetDecimal(), Is.EqualTo(expected.GetDecimal()));
                    break;
                case JsonValueKind.True:
                case JsonValueKind.False:
                case JsonValueKind.Null:
                    // ValueKind alone fully captures the value for these kinds; the check above already covers them.
                    break;
                default:
                    Assert.That(actual.GetRawText(), Is.EqualTo(expected.GetRawText()));
                    break;
            }
        }

        [TestCase("true", "false")]
        [TestCase("false", "true")]
        [TestCase("""{"value":true}""", """{"value":false}""")]
        [TestCase("""{"value":false}""", """{"value":true}""")]
        public void AssertJsonShapeRejectsDifferentBooleanValues(string expectedJson, string actualJson)
        {
            using var expected = JsonDocument.Parse(expectedJson);
            using var actual = JsonDocument.Parse(actualJson);

            Assert.Throws<AssertionException>(() => AssertJsonShape(expected.RootElement, actual.RootElement));
        }

        private static void AssertBase64Value(byte[] payload, string format)
        {
            string expected = Convert.ToBase64String(payload);
            if (format == "U")
            {
                expected = expected.Replace('+', '-').Replace('/', '_').TrimEnd('=');
            }
            expected = $"\"{expected}\"";

            var binaryDataOutput = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(binaryDataOutput))
            {
                writer.WriteBase64StringValue(BinaryData.FromBytes(payload), format);
            }
            Assert.AreEqual(expected, Encoding.UTF8.GetString(binaryDataOutput.WrittenSpan));

            var byteArrayOutput = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(byteArrayOutput))
            {
                writer.WriteBase64StringValue(payload, format);
            }
            Assert.AreEqual(expected, Encoding.UTF8.GetString(byteArrayOutput.WrittenSpan));
        }
    }
}
