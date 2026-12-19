// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Tests.Providers
{
    public class ParameterProviderTests
    {
        [TestCase("public", "sourceHttp")]
        [TestCase("internal", "sourceHTTP")]
        [TestCase("private", "sourceHTTP")]
        [TestCase("private protected", "sourceHTTP")]
        public void WhitelistParameterDefaultsRespectDeclaredAccess(string access, string expected)
        {
            MockHelpers.LoadMockGenerator();
            var input = new InputMethodParameter("sourceHTTP", null, null, InputPrimitiveType.String,
                true, false, access, "wire", false, null, InputParameterScope.Method, InputRequestLocation.Query);
            var parameter = new ParameterProvider(input);
            Assert.AreEqual(expected, parameter.Name);
            Assert.AreEqual("wire", parameter.WireInfo.SerializedName);
            Assert.AreEqual("sourceHTTP", input.Name);
        }

        [Test]
        public void Equals_SameInstance_ReturnsTrue()
        {
            // Arrange
            var parameter = new ParameterProvider("name", $"Description", new CSharpType(typeof(string)));

            // Act
            var result = parameter.Equals(parameter);

            // Assert
            Assert.True(result);
        }

        [TestCaseSource(nameof(NotEqualsTestCases))]
        public void Equals(ParameterProvider p1, ParameterProvider? p2, bool areEqual)
        {
            var result = p1.Equals(p2);
            Assert.AreEqual(areEqual, result);
        }

        [Test]
        public void NotSameInstance()
        {
            MockHelpers.LoadMockGenerator();

            var param = InputFactory.BodyParameter("name", InputPrimitiveType.String, scope: InputParameterScope.Spread);
            var paramProvider1 = CodeModelGenerator.Instance.TypeFactory.CreateParameter(param);
            var paramProvider2 = CodeModelGenerator.Instance.TypeFactory.CreateParameter(param);
            Assert.IsFalse(ReferenceEquals(paramProvider1, paramProvider2));
        }

        [TestCaseSource(nameof(ValueInputTypes))]
        public void ValueTypeHasNoValidation(InputType paramType)
        {
            MockHelpers.LoadMockGenerator();
            var inputType = InputFactory.BodyParameter("testParam", paramType, isRequired: true);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(inputType);
            Assert.IsNotNull(parameter);
            Assert.AreEqual(ParameterValidationType.None, parameter!.Validation);
        }

        [Test]
        public void ValidateArrayHandling()
        {
            MockHelpers.LoadMockGenerator();
            var inputType = InputFactory.BodyParameter("testParam", InputFactory.Array(InputPrimitiveType.String), isRequired: true);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(inputType);
            Assert.IsNotNull(parameter);
            Assert.IsTrue(parameter!.Type.Equals(typeof(IList<string>)));
            Assert.IsTrue(parameter.ToPublicInputParameter().Type.Equals(typeof(IEnumerable<string>)));
        }

        [TestCaseSource(nameof(DateTimeParameterNameTestCases))]
        public void MethodParameterNameNormalizesDateTimeSuffix(
            string inputName,
            InputType inputType,
            bool isExactName,
            string expectedName)
        {
            MockHelpers.LoadMockGenerator();
            var inputParameter = InputFactory.MethodParameter(
                inputName,
                inputType,
                isRequired: true,
                isExactName: isExactName);

            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(inputParameter);

            Assert.IsNotNull(parameter);
            Assert.AreEqual(expectedName, parameter!.Name);
            Assert.AreEqual(inputName, parameter.WireInfo.SerializedName);
        }

        [TestCase("IPv4Routes", "ipv4Routes")]
        [TestCase("iPv4Routes", "iPv4Routes")]
        [TestCase("regularName", "regularName")]
        public void VariableNamePreservesExistingCamelCase(string name, string expected)
        {
            var parameter = new ParameterProvider(name, $"Description", typeof(string));

            Assert.AreEqual(expected, parameter.AsVariable().Declaration.RequestedName);
        }

        [TestCase("sourceIpAddress", "sourceIPAddress")]
        [TestCase("HTTPClient", "httpClient")]
        [TestCase("sourceHTTPVM", "sourceHttpVm")]
        [TestCase("ecdsaKey", "ecdsaKey")]
        [TestCase("sourceAESKey", "sourceAESKey")]
        [TestCase("IoTHub", "ioTHub")]
        [TestCase("targetDbName", "targetDBName")]
        [TestCase("guestOsType", "guestOSType")]
        [TestCase("ipV4Address", "ipv4Address")]
        [TestCase("ipV6Address", "ipv6Address")]
        [TestCase("iPv4Address", "ipv4Address")]
        [TestCase("iPv6Address", "ipv6Address")]
        [TestCase("sourceIpv4Address", "sourceIPv4Address")]
        [TestCase("sourceIpV6Address", "sourceIPv6Address")]
        [TestCase("sourceIpIpDbOs", "sourceIPIPDBOS")] // cspell:ignore IPIPDBOS
        public void MethodParameterNameNormalizesAcronyms(string name, string expected)
            => AssertNormalizedMethodParameter(name, expected);

        [TestCase("ipAddress")]
        [TestCase("dbName")]
        [TestCase("osType")]
        [TestCase("ipv4Address")]
        [TestCase("ipv6Address")]
        [TestCase("sourceIPv4Address")]
        [TestCase("sourceIPAddress")]
        [TestCase("targetDBName")]
        [TestCase("guestOSType")]
        public void MethodParameterNamePreservesCanonicalAcronyms(string name)
            => AssertNormalizedMethodParameter(name, name);

        [TestCase("sourceIpad")]
        [TestCase("targetDbase")] // cspell:ignore Dbase
        [TestCase("guestOstrich")]
        [TestCase("sourceIpv4address")]
        [TestCase("sourceIp2Address")]
        public void MethodParameterNamePreservesNonAcronymSubstrings(string name)
            => AssertNormalizedMethodParameter(name, name);

        private static void AssertNormalizedMethodParameter(string name, string expected)
        {
            MockHelpers.LoadMockGenerator();
            var input = InputFactory.MethodParameter(name, InputPrimitiveType.String, isRequired: true);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(input)!;

            Assert.AreEqual(expected, parameter.Name);
            Assert.AreEqual(expected, parameter.AsVariable().Declaration.RequestedName);
            Assert.AreEqual(expected, parameter.ToPublicInputParameter().Name);
            Assert.AreEqual(name, parameter.WireInfo.SerializedName);
            Assert.AreEqual(name, input.Name);
        }

        [TestCase("sourceIpAddress")]
        [TestCase("targetDbName")]
        [TestCase("guestOsType")]
        [TestCase("iPv4Address")]
        [TestCase("iPv6Address")]
        public void ExactMethodParameterNameDoesNotNormalizeAcronyms(string name)
        {
            MockHelpers.LoadMockGenerator();
            var input = InputFactory.MethodParameter(name, InputPrimitiveType.String, isExactName: true);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(input)!;

            Assert.AreEqual(name, parameter.Name);
            Assert.AreEqual(name, parameter.AsVariable().Declaration.RequestedName);
            Assert.AreEqual(name, parameter.ToPublicInputParameter().Name);
        }

        [Test]
        public void ClientParameterNamePreservesAcronyms(
            [Values("sourceIpAddress", "targetDbName", "guestOsType", "iPv4Address")] string name,
            [Values(false, true)] bool isExactName)
        {
            MockHelpers.LoadMockGenerator();
            var input = InputFactory.MethodParameter(
                name, InputPrimitiveType.String, isRequired: true, scope: InputParameterScope.Client, isExactName: isExactName);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(input)!;

            Assert.AreEqual(name, parameter.Name);
            Assert.AreEqual(name, parameter.AsVariable().Declaration.RequestedName);
            Assert.AreEqual(name, parameter.ToPublicInputParameter().Name);
            Assert.AreEqual(name, parameter.WireInfo.SerializedName);
        }

        [TestCase("startTime", "startsOn")]
        [TestCase("sourceIpCreationTime", "sourceIpCreatedOn")]
        public void ClientParameterNameRetainsDateTimeNormalization(string name, string expected)
        {
            MockHelpers.LoadMockGenerator();
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339, "utcDateTime", "TypeSpec.utcDateTime", InputPrimitiveType.String);
            var input = InputFactory.MethodParameter(name, dateTime, isRequired: true, scope: InputParameterScope.Client);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(input)!;

            Assert.AreEqual(expected, parameter.Name);
            Assert.AreEqual(expected, parameter.AsVariable().Declaration.RequestedName);
            Assert.AreEqual(name, parameter.WireInfo.SerializedName);
        }

        [Test]
        public void IndependentlyCreatedParametersPreserveMetadata()
        {
            MockHelpers.LoadMockGenerator();
            var input = InputFactory.MethodParameter("iPv4Address", InputPrimitiveType.String, isExactName: true);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(input)!;
            var variable = parameter.AsVariable();
            var independentParameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(input)!;

            Assert.AreEqual(parameter, independentParameter);
            Assert.AreSame(input, independentParameter.InputParameter);
            Assert.AreEqual(parameter.WireInfo.SerializedName, independentParameter.WireInfo.SerializedName);
            Assert.AreEqual(parameter.IsExactName, independentParameter.IsExactName);
            Assert.AreEqual(parameter.DefaultValue, independentParameter.DefaultValue);
            Assert.AreEqual(parameter.Validation, independentParameter.Validation);
            Assert.AreNotSame(variable, independentParameter.AsVariable());

            independentParameter.Update(name: "publishedIPv4Address");
            Assert.AreEqual("publishedIPv4Address", independentParameter.AsVariable().Declaration.RequestedName);
            Assert.AreEqual("iPv4Address", parameter.Name);
            Assert.AreEqual("iPv4Address", variable.Declaration.RequestedName);
        }

        [Test]
        public void PublicInputVariantPreservesMetadataWithIndependentVariable()
        {
            MockHelpers.LoadMockGenerator();
            var input = InputFactory.MethodParameter(
                "iPv4Addresses", InputFactory.Array(InputPrimitiveType.String), isExactName: true);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(input)!;
            var variable = parameter.AsVariable();
            var inputVariant = parameter.ToPublicInputParameter();

            Assert.AreEqual(parameter.Name, inputVariant.Name);
            Assert.IsTrue(inputVariant.Type.Equals(typeof(IEnumerable<string>)));
            Assert.AreNotSame(variable, inputVariant.AsVariable());
            Assert.AreEqual(inputVariant.Type, inputVariant.AsVariable().Type);
            Assert.AreEqual(variable.Declaration.RequestedName, inputVariant.AsVariable().Declaration.RequestedName);
            Assert.AreSame(input, inputVariant.InputParameter);
            Assert.AreSame(parameter.WireInfo, inputVariant.WireInfo);
            Assert.AreEqual(parameter.IsExactName, inputVariant.IsExactName);
            Assert.AreEqual(parameter.DefaultValue, inputVariant.DefaultValue);
            Assert.AreEqual(parameter.Validation, inputVariant.Validation);
            Assert.AreSame(inputVariant, parameter.ToPublicInputParameter());

            inputVariant.Update(name: "publishedIPv4Addresses");
            Assert.AreEqual("publishedIPv4Addresses", inputVariant.AsVariable().Declaration.RequestedName);
            Assert.AreEqual("iPv4Addresses", parameter.Name);
            Assert.AreEqual("iPv4Addresses", variable.Declaration.RequestedName);
        }

        private static IEnumerable<InputType> ValueInputTypes()
        {
            yield return InputPrimitiveType.Int32;
            yield return InputPrimitiveType.Float32;
            yield return InputFactory.Int32Enum("inputEnum", [("foo", 1)], isExtensible: true);
        }

        private static IEnumerable<TestCaseData> DateTimeParameterNameTestCases()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);

            var testCases = new (string Name, InputType Type, string NormalizedName)[]
            {
                ("startTime", dateTime, "startsOn"),
                ("sourceIpCreationTime", dateTime, "sourceIPCreatedOn"),
                ("ipStartTime", dateTime, "ipStartsOn"),
                ("endTime", dateTime, "endsOn"),
                ("startOn", dateTime, "startsOn"),
                ("endOn", dateTime, "endsOn"),
                ("firstTimestamp", dateTime, "firstTimestamp"),
                ("lastTimestamp", dateTime, "lastTimestamp"),
                ("createdAt", dateTime, "createdOn"),
                ("timestamp", dateTime, "timestamp"),
                ("date", InputPrimitiveType.PlainDate, "date"),
                ("modifiedAt", dateTime.WithNullable(true), "modifiedOn"),
                ("expirationDate", dateTime, "expiresOn"),
                ("creationDate", dateTime, "createdOn"),
                ("creationTime", dateTime, "createdOn"),
                ("expirationDateTime", dateTime.WithNullable(true), "expiresOn"),
                ("deletionDateTime", dateTime, "deletedOn"),
                ("modificationTime", dateTime, "modifiedOn"),
                ("modelExpirationDate", dateTime, "modelExpiresOn"),
                ("accountExpirationDate", dateTime, "accountExpiresOn"),
                ("accessTierChangeTime", dateTime, "accessTierChangedOn"),
                ("statusTimestamp", dateTime.WithNullable(true), "statusTimestamp"),
                ("lastSyncTimestamp", dateTime, "lastSyncOn"),
                ("totalTime", dateTime, "totalTime"),
                ("topicTimestamp", dateTime.WithNullable(true), "topicTimestamp"),
                ("tokenExpirationDate", dateTime, "tokenExpirationDate"),
                ("fromTime", dateTime, "fromTime"),
                ("toDate", dateTime, "toDate"),
                ("pointInTime", dateTime, "pointInTime"),
                ("recoveryPointInTime", dateTime, "recoveryPointInTime"),
                ("startTime", InputPrimitiveType.String, "startTime"),
                ("creationTimestamp", InputPrimitiveType.String, "creationTimestamp")
            };

            foreach (var testCase in testCases)
            {
                yield return new TestCaseData(testCase.Name, testCase.Type, false, testCase.NormalizedName);
                yield return new TestCaseData(testCase.Name, testCase.Type, true, testCase.Name);
            }
        }

        private static IEnumerable<TestCaseData> NotEqualsTestCases()
        {
            yield return new TestCaseData(
                new ParameterProvider("name", $"Description", new CSharpType(typeof(string))),
                null,
                false);
            yield return new TestCaseData(
                new ParameterProvider("name", $"Description", new CSharpType(typeof(string))),
                new ParameterProvider("name", $"Description", new CSharpType(typeof(int))),
                false);
            yield return new TestCaseData(
               new ParameterProvider("name", $"Description", new CSharpType(typeof(string))),
               new ParameterProvider("name", $"Description", new CSharpType(typeof(string))),
               true);
            yield return new TestCaseData(
               new ParameterProvider("name", $"Description", new CSharpType(typeof(string))),
               new ParameterProvider("name1", $"Description", new CSharpType(typeof(string))),
               false);
            yield return new TestCaseData(
               new ParameterProvider("name", $"Description", new CSharpType(typeof(string)), attributes: [new(new CSharpType(typeof(int)))]),
               new ParameterProvider("name1", $"Description", new CSharpType(typeof(string)), attributes: [new(new CSharpType(typeof(string)))]),
               false);
        }

        [Test]
        public void ToPublicInputParameterCopiesProperties()
        {
            MockHelpers.LoadMockGenerator();
            var inputType = InputFactory.BodyParameter("testParam", InputPrimitiveType.Int32, isRequired: true);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(inputType);
            Assert.IsNotNull(parameter);
            var publicParameter = parameter!.ToPublicInputParameter();

            Assert.AreEqual(parameter, publicParameter);
            Assert.AreEqual(parameter.Attributes, publicParameter.Attributes);
            Assert.AreEqual(parameter.DefaultValue, publicParameter.DefaultValue);
            Assert.AreEqual(parameter.Description, publicParameter.Description);
            Assert.AreEqual(parameter.Field, publicParameter.Field);
            Assert.AreEqual(parameter.InitializationValue, publicParameter.InitializationValue);
            Assert.AreEqual(parameter.IsOut, publicParameter.IsOut);
            Assert.AreEqual(parameter.IsRef, publicParameter.IsRef);
            Assert.AreEqual(parameter.IsParams, publicParameter.IsParams);
            Assert.AreEqual(parameter.Location, publicParameter.Location);
            Assert.AreEqual(parameter.Name, publicParameter.Name);
            Assert.AreEqual(parameter.Property, publicParameter.Property);
            Assert.AreEqual(parameter.Validation, publicParameter.Validation);
            Assert.AreEqual(parameter.WireInfo, publicParameter.WireInfo);

            Assert.AreEqual(parameter.Type.InputType, publicParameter.Type);
        }

        [Test]
        public void ToPublicInputParameterDoesNotShareVariable()
        {
            var parameter = new ParameterProvider("isEnabled", $"Description", typeof(bool));
            var variable = parameter.AsVariable();
            var publicParameter = parameter.ToPublicInputParameter();
            var publicVariable = publicParameter.AsVariable();

            publicParameter.Update(name: "enabled");

            Assert.AreEqual("isEnabled", parameter.Name);
            Assert.AreEqual("isEnabled", variable.Declaration.RequestedName);
            Assert.AreEqual("enabled", publicVariable.Declaration.RequestedName);
            Assert.AreSame(variable, parameter.AsVariable());
            Assert.AreSame(publicVariable, publicParameter.AsVariable());
        }

        [Test]
        public void WithRefCopiesProperties()
        {
            MockHelpers.LoadMockGenerator();
            var inputType = InputFactory.BodyParameter("testParam", InputPrimitiveType.Int32, isRequired: true);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(inputType);
            Assert.IsNotNull(parameter);
            var refParemeter = parameter!.WithRef();

            Assert.AreEqual(parameter, refParemeter);
            Assert.AreEqual(parameter.Attributes, refParemeter.Attributes);
            Assert.AreEqual(parameter.DefaultValue, refParemeter.DefaultValue);
            Assert.AreEqual(parameter.Description, refParemeter.Description);
            Assert.AreEqual(parameter.Field, refParemeter.Field);
            Assert.AreEqual(parameter.InitializationValue, refParemeter.InitializationValue);
            Assert.AreEqual(parameter.Location, refParemeter.Location);
            Assert.AreEqual(parameter.Name, refParemeter.Name);
            Assert.AreEqual(parameter.Property, refParemeter.Property);
            Assert.AreEqual(parameter.Type.InputType, refParemeter.Type);
            Assert.AreEqual(parameter.Validation, refParemeter.Validation);
            Assert.AreEqual(parameter.WireInfo, refParemeter.WireInfo);

            Assert.AreEqual(false, refParemeter.IsOut);
            Assert.AreEqual(true, refParemeter.IsRef);
        }

        [Test]
        public void CanCallInvokeWithTypeArgs()
        {
            var expression = new ParameterProvider("someParam", $"", typeof(object));
            var invokeExpression = expression.Invoke("SomeMethod", [Int(1)], [typeof(string)]);

            Assert.IsNotNull(invokeExpression.TypeArguments);
            Assert.IsTrue(invokeExpression.TypeArguments![0].Equals(typeof(string)));
        }

        [TestCase(InputPrimitiveTypeKind.String, true, ParameterValidationType.AssertNotNullOrEmpty)]
        [TestCase(InputPrimitiveTypeKind.String, false, ParameterValidationType.None)]
        [TestCase(InputPrimitiveTypeKind.Int32, true, ParameterValidationType.None)]
        [TestCase(InputPrimitiveTypeKind.Int32, false, ParameterValidationType.None)]
        [TestCase(InputPrimitiveTypeKind.Url, true, ParameterValidationType.AssertNotNull)]
        [TestCase(InputPrimitiveTypeKind.Url, false, ParameterValidationType.None)]
        public void CorrectValidationIsAppliedToParameter(
            InputPrimitiveTypeKind primitiveType,
            bool isRequired,
            ParameterValidationType expectedValidation)
        {
            MockHelpers.LoadMockGenerator();
            var inputTypeInstance = InputFactory.BodyParameter("testParam", new InputPrimitiveType(primitiveType, "foo", "bar"), isRequired: isRequired);
            var parameter = CodeModelGenerator.Instance.TypeFactory.CreateParameter(inputTypeInstance);

            Assert.IsNotNull(parameter);
            Assert.AreEqual(expectedValidation, parameter!.Validation);
        }
    }
}
