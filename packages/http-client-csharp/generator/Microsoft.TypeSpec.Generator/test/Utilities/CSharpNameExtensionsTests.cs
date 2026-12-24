// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore IPDB IOIPDB IPHTTP HTTPDB IPDBI

using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Utilities;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.Utilities
{
    public class CSharpNameExtensionsTests
    {
        [TestCase("IoStream", "IOStream")]
        [TestCase("HTTPXMLClient", "HttpXmlClient")]
        [TestCase("HTTPSQLClient", "HttpSqlClient")]
        [TestCase("HTTPSASKey", "HttpSasKey")]
        [TestCase("HTTPSClient", "HttpsClient")]
        [TestCase("HTTPSSQLClient", "HttpsSqlClient")]
        [TestCase("HTTPIPv4Address", "HttpIPv4Address")]
        [TestCase("DNSIPv6Record", "DnsIPv6Record")]
        [TestCase("VMIPv4Address", "VmIPv4Address")]
        [TestCase("HTTPIpv4Address", "HttpIPv4Address")]
        [TestCase("HTTPIpV4Address", "HttpIPv4Address")]
        [TestCase("DNSIpv6Record", "DnsIPv6Record")]
        [TestCase("DNSIpV6Record", "DnsIPv6Record")]
        [TestCase("HTTPIPV4Address", "HTTPIPV4Address")]
        [TestCase("HTTPIPv42", "HTTPIPv42")]
        [TestCase("SQLDatabase", "SqlDatabase")]
        [TestCase("URIValue", "UriValue")]
        [TestCase("JSONTLSOptions", "JsonTlsOptions")]
        [TestCase("ResourceID", "ResourceId")]
        [TestCase("VMName", "VmName")]
        [TestCase("AESKey", "AESKey")]
        [TestCase("ECDSAKey", "ECDSAKey")]
        [TestCase("ECDHKey", "ECDHKey")]
        [TestCase("DSAKey", "DSAKey")]
        [TestCase("EcKey", "EcKey")]
        [TestCase("EcdsaKey", "EcdsaKey")]
        [TestCase("ECDiffieHellmanKey", "ECDiffieHellmanKey")]
        [TestCase("HttpIpAddress", "HttpIPAddress")]
        [TestCase("IoT", "IoT")]
        [TestCase("IoTHub", "IoTHub")]
        [TestCase("IoTHTTP", "IoTHTTP")]
        [TestCase("IoXYZClient", "IoXYZClient")]
        [TestCase("XIoDevice", "XIoDevice")]
        [TestCase("IOTHub", "IOTHub")]
        [TestCase("IdentityPosition", "IdentityPosition")]
        [TestCase("UnknownXYZHTTPValue", "UnknownXYZHTTPValue")]
        [TestCase("CallbackUrl", "CallbackUrl")]
        [TestCase("VersionV2026", "VersionV2026")]
        [TestCase("ip", "ip")]
        [TestCase("ipAddress", "ipAddress")]
        [TestCase("ipv4Address", "ipv4Address")]
        [TestCase("httpClient", "httpClient")]
        [TestCase("", "")]
        public void AcronymTokensAreCanonicalAndIdempotent(string name, string expected)
        {
            Assert.AreEqual(expected, name.NormalizeCSharpAcronyms());
            Assert.AreEqual(expected, expected.NormalizeCSharpAcronyms());
        }

        [TestCase("IOStream", "ioStream")]
        [TestCase("IPAddress", "ipAddress")]
        [TestCase("ipAddress", "ipAddress")]
        [TestCase("ipv4Address", "ipv4Address")]
        [TestCase("HTTPClient", "httpClient")]
        [TestCase("IPDBAccount", "ipDBAccount")]
        [TestCase("IOIPDB", "ioIPDB")]
        [TestCase("IPHTTPAddress", "ipHttpAddress")]
        [TestCase("HTTPDBName", "httpDBName")]
        [TestCase("HTTPIPv4Address", "httpIPv4Address")]
        [TestCase("DBIPv4Address", "dbIPv4Address")]
        [TestCase("IPDBIPv4", "ipDBIPv4")]
        [TestCase("HTTPIPV4Address", "HTTPIPV4Address")]
        [TestCase("HTTPIPv42", "HTTPIPv42")]
        [TestCase("HTTPSQLClient", "httpSqlClient")]
        [TestCase("HTTPSASKey", "httpSasKey")]
        [TestCase("HTTPSClient", "httpsClient")]
        [TestCase("sourceIpAddress", "sourceIPAddress")]
        [TestCase("cosmosDbAccount", "cosmosDBAccount")]
        [TestCase("resourceID", "resourceId")]
        [TestCase("ecdsaKey", "ecdsaKey")]
        [TestCase("sourceAESKey", "sourceAESKey")]
        [TestCase("IoT", "ioT")]
        [TestCase("IoTHub", "ioTHub")]
        [TestCase("x-custom-header", "x-custom-header")]
        [TestCase("X-Custom-Header", "X-Custom-Header")]
        public void AcronymParametersOnlyLowercaseTheInitialToken(string name, string expected)
        {
            Assert.AreEqual(expected, name.NormalizeCSharpAcronyms(useCamelCase: true));
            Assert.AreEqual(expected, expected.NormalizeCSharpAcronyms(useCamelCase: true));
        }

        [TestCase("CallbackUrl", "CallbackUri")]
        [TestCase("Url", "Uri")]
        [TestCase("CallbackUrlValue", "CallbackUrlValue")]
        [TestCase("CallbackUrls", "CallbackUrls")]
        [TestCase("CallbackURL", "CallbackURL")]
        [TestCase(null, null)]
        [TestCase("", "")]
        public void TestNormalizeCSharpUrlSuffix(string name, string expected)
        {
            Assert.AreEqual(expected, name.NormalizeCSharpUrlSuffix());
        }

        [TestCaseSource(nameof(DateTimeNameTestCases))]
        public void TestNormalizeDateTimeSuffix(string name, InputType type, string expected)
        {
            Assert.AreEqual(expected, type.IsDateTimeInputType() ? name.NormalizeDateTimeSuffix() : name);
        }

        [Test]
        public void NormalizeCSharpAcronymsNormalizesDateTimeSuffixInSinglePass()
        {
            Assert.AreEqual("IPStartsOn", "IpStartTime".NormalizeCSharpAcronyms(normalizeDateTimeSuffix: true));
        }

        private static IEnumerable<TestCaseData> DateTimeNameTestCases()
        {
            var dateTime = new InputDateTimeType(
                DateTimeKnownEncoding.Rfc3339,
                "utcDateTime",
                "TypeSpec.utcDateTime",
                InputPrimitiveType.String);

            yield return new TestCaseData("startTime", dateTime, "startsOn");
            yield return new TestCaseData("StartDate", dateTime, "StartsOn");
            yield return new TestCaseData("startOn", dateTime, "startsOn");
            yield return new TestCaseData("EndOn", dateTime, "EndsOn");
            yield return new TestCaseData("startsOn", dateTime, "startsOn");
            yield return new TestCaseData("endsOn", dateTime, "endsOn");
            yield return new TestCaseData("endTimestamp", dateTime, "endsOn");
            yield return new TestCaseData("EndAt", dateTime, "EndsOn");
            yield return new TestCaseData("leaseStartDateTime", dateTime, "leaseStartsOn");
            yield return new TestCaseData("MaintenanceEndTime", dateTime, "MaintenanceEndsOn");
            yield return new TestCaseData("createdOn", dateTime, "createdOn");
            yield return new TestCaseData("turnOn", dateTime, "turnOn");
            yield return new TestCaseData("firstOn", dateTime, "firstOn");
            yield return new TestCaseData("lastOn", dateTime, "lastOn");
            yield return new TestCaseData("firstTimestamp", dateTime, "firstTimestamp");
            yield return new TestCaseData("FirstTime", dateTime, "FirstTime");
            yield return new TestCaseData("lastDateTime", dateTime, "lastDateTime");
            yield return new TestCaseData("LastAt", dateTime, "LastAt");
            yield return new TestCaseData("Date", InputPrimitiveType.PlainDate, "Date");
            yield return new TestCaseData("date", InputPrimitiveType.PlainDate, "date");
            yield return new TestCaseData("Timestamp", dateTime, "Timestamp");
            yield return new TestCaseData("timestamp", dateTime, "timestamp");
            yield return new TestCaseData("fromTime", dateTime, "fromTime");
            yield return new TestCaseData("toDate", dateTime, "toDate");
            yield return new TestCaseData("pointInTime", dateTime, "pointInTime");
            yield return new TestCaseData("recoveryPointInTime", dateTime, "recoveryPointInTime");
            yield return new TestCaseData("startTime", InputPrimitiveType.String, "startTime");
            yield return new TestCaseData("startOn", InputPrimitiveType.String, "startOn");
            yield return new TestCaseData("createdAt", dateTime, "createdOn");
            yield return new TestCaseData("expiresAt", dateTime, "expiresOn");
            yield return new TestCaseData("deletedTime", dateTime, "deletedOn");
            yield return new TestCaseData("finishedTime", dateTime, "finishedOn");
            yield return new TestCaseData("CreationTime", dateTime, "CreatedOn");
            yield return new TestCaseData("creationTime", dateTime, "createdOn");
            yield return new TestCaseData("ExpirationDate", dateTime, "ExpiresOn");
            yield return new TestCaseData("expirationDate", dateTime, "expiresOn");
            yield return new TestCaseData("ExpireOn", dateTime, "ExpiresOn");
            yield return new TestCaseData("expireOn", dateTime, "expiresOn");
            yield return new TestCaseData("ExpirationDateTime", dateTime, "ExpiresOn");
            yield return new TestCaseData("expirationDateTime", dateTime, "expiresOn");
            yield return new TestCaseData("modelExpirationDate", dateTime, "modelExpiresOn");
            yield return new TestCaseData("AccountExpirationDate", dateTime, "AccountExpiresOn");
            yield return new TestCaseData("accountExpirationDate", dateTime, "accountExpiresOn");
            yield return new TestCaseData("AccountCreationDate", dateTime, "AccountCreatedOn");
            yield return new TestCaseData("AccessTierChangeTime", dateTime, "AccessTierChangedOn");
            yield return new TestCaseData("accessTierChangeTime", dateTime, "accessTierChangedOn");
            yield return new TestCaseData("RecreationTime", dateTime, "RecreationOn");
            yield return new TestCaseData("recreationTime", dateTime, "recreationOn");
            yield return new TestCaseData("TotalTime", dateTime, "TotalTime");
            yield return new TestCaseData("totalTime", dateTime, "totalTime");
            yield return new TestCaseData("TopicTimestamp", dateTime, "TopicTimestamp");
            yield return new TestCaseData("topicTimestamp", dateTime, "topicTimestamp");
            yield return new TestCaseData("TokenExpirationDate", dateTime, "TokenExpirationDate");
            yield return new TestCaseData("tokenExpirationDate", dateTime, "tokenExpirationDate");
            yield return new TestCaseData("FromageTime", dateTime, "FromageTime");
            yield return new TestCaseData("fromageTime", dateTime, "fromageTime");
            yield return new TestCaseData("StatusTimestamp", dateTime, "StatusTimestamp");
            yield return new TestCaseData("statusTimestamp", dateTime, "statusTimestamp");
            yield return new TestCaseData("StatusTimeStamp", dateTime, "StatusTimeStamp");
            yield return new TestCaseData("statusTimeStamp", dateTime, "statusTimeStamp");
            yield return new TestCaseData("LastSyncTimestamp", dateTime, "LastSyncOn");
            yield return new TestCaseData("lastSyncTimestamp", dateTime, "lastSyncOn");
            yield return new TestCaseData("stateTransitionTime", dateTime, "stateTransitionOn");
            yield return new TestCaseData("notBefore", dateTime, "notBefore");
        }
    }
}
