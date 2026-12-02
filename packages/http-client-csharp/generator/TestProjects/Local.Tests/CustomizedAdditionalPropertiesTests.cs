// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using SampleTypeSpec;

namespace TestProjects.Local.Tests
{
    public class CustomizedAdditionalPropertiesTests
    {
        [Test]
        public void RoundTrip([Values("J", "W")] string format)
        {
            Check<CustomBag>(format, false, m => m.AdditionalProperties);
            Check<CustomBagLeaf>(format, true, m => m.AdditionalProperties);
            Check<RenamedBag>(format, false, m => m.CustomProperties);
            Check<RenamedBagLeaf>(format, true, m => m.CustomProperties);
            Check<OutputCustomBag>(format, false, m => m.AdditionalProperties);
            Check<OutputCustomBagLeaf>(format, true, m => m.AdditionalProperties);
            Check<OutputRenamedBag>(format, false, m => m.CustomProperties);
            Check<OutputRenamedBagLeaf>(format, true, m => m.CustomProperties);
        }

        private static void Check<T>(string format, bool inherited, Func<T, IDictionary<string, BinaryData>> getBag)
            where T : IJsonModel<T>
        {
            var json = inherited
                ? """{"name":"model","leaf":"child","extra":{"value":42}}"""
                : """{"name":"model","extra":{"value":42}}""";
            var options = new ModelReaderWriterOptions(format);
            var model = ModelReaderWriter.Read<T>(BinaryData.FromString(json), options)!;
            using var bagJson = JsonDocument.Parse(getBag(model)["extra"].ToString());
            Assert.That(bagJson.RootElement.GetProperty("value").GetInt32(), Is.EqualTo(42));
            using var output = JsonDocument.Parse(ModelReaderWriter.Write(model, options));
            Assert.That(output.RootElement.EnumerateObject().Count(p => p.Name == "extra"), Is.EqualTo(1));
            Assert.That(output.RootElement.GetProperty("extra").GetProperty("value").GetInt32(), Is.EqualTo(42));
        }

        [Test]
        public void CompatibleGetterIsHonored([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var json = BinaryData.FromString("""{"name":"model","extra":42,"hidden":7}""");
            var model = ModelReaderWriter.Read<FilteredBag>(json, options)!;
            var wrapped = ModelReaderWriter.Read<WrappedBag>(json, options)!;
            var array = ModelReaderWriter.Read<ArrayBag>(json, options)!;
            var refStruct = ModelReaderWriter.Read<RefStructBag>(json, options)!;
            var patternOnly = ModelReaderWriter.Read<PatternOnlyBag>(json, options)!;
            using var output = JsonDocument.Parse(ModelReaderWriter.Write(model, options));
            using var wrappedOutput = JsonDocument.Parse(ModelReaderWriter.Write(wrapped, options));
            using var arrayOutput = JsonDocument.Parse(ModelReaderWriter.Write(array, options));
            using var refStructOutput = JsonDocument.Parse(ModelReaderWriter.Write(refStruct, options));
            using var patternOutput = JsonDocument.Parse(ModelReaderWriter.Write(patternOnly, options));
            Assert.That(output.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(output.RootElement.TryGetProperty("hidden", out _), Is.False);
            Assert.That(wrappedOutput.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(wrappedOutput.RootElement.TryGetProperty("hidden", out _), Is.False);
            Assert.That(arrayOutput.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(arrayOutput.RootElement.TryGetProperty("hidden", out _), Is.False);
            Assert.That(refStructOutput.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(refStructOutput.RootElement.TryGetProperty("hidden", out _), Is.False);
            Assert.That(patternOutput.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(patternOutput.RootElement.TryGetProperty("hidden", out _), Is.False);
        }

        [Test]
        public void PatternOnlyStructAndNullableClassGettersAreHonored([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var json = BinaryData.FromString("""{"name":"model","extra":42,"hidden":7}""");
            var value = ModelReaderWriter.Read<PlainPatternBag>(json, options)!;
            var nullable = ModelReaderWriter.Read<NullablePatternBag>(json, options)!;
            using var valueOutput = JsonDocument.Parse(ModelReaderWriter.Write(value, options));
            using var nullableOutput = JsonDocument.Parse(ModelReaderWriter.Write(nullable, options));
            Assert.Multiple(() =>
            {
                Assert.That(valueOutput.RootElement.TryGetProperty("hidden", out _), Is.False);
                Assert.That(nullableOutput.RootElement.TryGetProperty("hidden", out _), Is.False);
                Assert.That(nullable.GetterCalls, Is.EqualTo(1));
            });

            var fallback = ModelReaderWriter.Read<NullablePatternBag>(
                BinaryData.FromString("""{"name":"model","extra":42,"hidden":7,"fallback":true}"""), options)!;
            using var fallbackOutput = JsonDocument.Parse(ModelReaderWriter.Write(fallback, options));
            Assert.That(fallbackOutput.RootElement.GetProperty("hidden").GetInt32(), Is.EqualTo(7));
            Assert.That(fallback.GetterCalls, Is.EqualTo(1));
        }

        [Test]
        public void NullableStructAndInheritedEnumeratorGettersAreHonored([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var json = BinaryData.FromString("""{"name":"model","extra":42,"hidden":7}""");
            var nullable = ModelReaderWriter.Read<NullableStructBag>(json, options)!;
            var inherited = ModelReaderWriter.Read<InheritedEnumeratorBag>(json, options)!;
            using var nullableOutput = JsonDocument.Parse(ModelReaderWriter.Write(nullable, options));
            using var inheritedOutput = JsonDocument.Parse(ModelReaderWriter.Write(inherited, options));
            Assert.Multiple(() =>
            {
                Assert.That(nullableOutput.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
                Assert.That(nullableOutput.RootElement.TryGetProperty("hidden", out _), Is.False);
                Assert.That(inheritedOutput.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
                Assert.That(inheritedOutput.RootElement.TryGetProperty("hidden", out _), Is.False);
            });

            var fallback = ModelReaderWriter.Read<NullableStructBag>(
                BinaryData.FromString("""{"name":"model","extra":42,"hidden":7,"fallback":true}"""), options)!;
            using var fallbackOutput = JsonDocument.Parse(ModelReaderWriter.Write(fallback, options));
            Assert.That(fallbackOutput.RootElement.GetProperty("hidden").GetInt32(), Is.EqualTo(7));
        }

        [Test]
        public void NullObliviousGetterUsesBackingData([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var json = BinaryData.FromString("""{"name":"model","extra":42}""");
            var model = ModelReaderWriter.Read<ObliviousBag>(json, options)!;
            using var output = JsonDocument.Parse(ModelReaderWriter.Write(model, options));
            Assert.That(output.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
        }

        [Test]
        public void InterfaceDerivedEnumeratorIsHonored([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var json = BinaryData.FromString("""{"name":"model","extra":42,"hidden":7}""");
            var model = ModelReaderWriter.Read<InterfaceEnumeratorBag>(json, options)!;
            using var output = JsonDocument.Parse(ModelReaderWriter.Write(model, options));
            Assert.That(output.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(output.RootElement.TryGetProperty("hidden", out _), Is.False);
        }

        [Test]
        public void IncompatibleGetterUsesBackingData([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var json = BinaryData.FromString("""{"name":"model","extra":42}""");
            var scalar = ModelReaderWriter.Read<ScalarBag>(json, options)!;
            var wrongValue = ModelReaderWriter.Read<WrongValueBag>(json, options)!;
            var nullable = ModelReaderWriter.Read<NullableBag>(json, options)!;
            using var scalarJson = JsonDocument.Parse(ModelReaderWriter.Write(scalar, options));
            using var wrongValueJson = JsonDocument.Parse(ModelReaderWriter.Write(wrongValue, options));
            using var nullableJson = JsonDocument.Parse(ModelReaderWriter.Write(nullable, options));
            Assert.That(scalarJson.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(wrongValueJson.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(nullableJson.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
        }

        [Test]
        public void OtherPropertyNamedAdditionalPropertiesDoesNotHideTheBag([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var model = ModelReaderWriter.Read<MappedElsewhereBag>(
                BinaryData.FromString("""{"other":"mapped","extra":42}"""), options)!;
            Assert.That(model.AdditionalProperties, Is.EqualTo("mapped"));
            using var output = JsonDocument.Parse(ModelReaderWriter.Write(model, options));
            Assert.That(output.RootElement.GetProperty("other").GetString(), Is.EqualTo("mapped"));
            Assert.That(output.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
        }

        [Test]
        public void NullGetterAndBackingDictionarySerializeWithoutAdditionalProperties([Values("J", "W")] string format)
        {
            var model = NullBackingBag.CreateWithNullBag();
            var options = new ModelReaderWriterOptions(format);
            using var output = JsonDocument.Parse(ModelReaderWriter.Write(model, options));
            Assert.That(output.RootElement.GetProperty("name").GetString(), Is.EqualTo("model"));
            Assert.That(output.RootElement.EnumerateObject().Count(), Is.EqualTo(1));
            Assert.That(model.GetterCalls, Is.EqualTo(1));
        }

        [Test]
        public void NullBackingDictionaryIsSafeAcrossGetterPaths([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var pattern = NullablePatternBag.CreateWithNullBag();
            var nullableValue = NullableStructBag.CreateWithNullBag();
            var scalar = ScalarBag.CreateWithNullBag();
            var mappedElsewhere = MappedElsewhereBag.CreateWithNullBag();
            using var patternOutput = JsonDocument.Parse(ModelReaderWriter.Write(pattern, options));
            using var nullableOutput = JsonDocument.Parse(ModelReaderWriter.Write(nullableValue, options));
            using var scalarOutput = JsonDocument.Parse(ModelReaderWriter.Write(scalar, options));
            using var mappedOutput = JsonDocument.Parse(ModelReaderWriter.Write(mappedElsewhere, options));
            Assert.That(patternOutput.RootElement.GetProperty("name").GetString(), Is.EqualTo("model"));
            Assert.That(nullableOutput.RootElement.GetProperty("name").GetString(), Is.EqualTo("model"));
            Assert.That(scalarOutput.RootElement.GetProperty("name").GetString(), Is.EqualTo("model"));
            Assert.That(mappedOutput.RootElement.GetProperty("other").GetString(), Is.EqualTo("model"));
            Assert.That(pattern.GetterCalls, Is.EqualTo(1));
        }

        [Test]
        public void ExperimentalGetterRoundTrips([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var model = ModelReaderWriter.Read<ExperimentalBag>(
                BinaryData.FromString("""{"name":"model","extra":42}"""), options)!;
            using var output = JsonDocument.Parse(ModelReaderWriter.Write(model, options));
            Assert.That(output.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
        }

        [Test]
        public void GetterNamesCanMatchSerializerLocalsOrKeywords([Values("J", "W")] string format)
        {
            var options = new ModelReaderWriterOptions(format);
            var json = BinaryData.FromString("""{"name":"model","extra":42}""");
            var conflict = ModelReaderWriter.Read<ConflictBag>(json, options)!;
            var keyword = ModelReaderWriter.Read<KeywordBag>(json, options)!;
            using var conflictJson = JsonDocument.Parse(ModelReaderWriter.Write(conflict, options));
            using var keywordJson = JsonDocument.Parse(ModelReaderWriter.Write(keyword, options));
            Assert.That(conflict.options.ContainsKey("extra"), Is.True);
            Assert.That(keyword.@class.ContainsKey("extra"), Is.True);
            Assert.That(conflictJson.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
            Assert.That(keywordJson.RootElement.GetProperty("extra").GetInt32(), Is.EqualTo(42));
        }
    }
}
