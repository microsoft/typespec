// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore Ecdiffie IPDBOSIP IOIP XHTTP XECDH ECDX

using System.Collections.Generic;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Utilities;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Tests.Utilities
{
    public class CSharpNameExtensionsTests
    {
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

        [TestCase("IoStream", "IOStream")]
        [TestCase("ResourceID", "ResourceId")]
        [TestCase("VMName", "VmName")]
        [TestCase("HTTPClient", "HttpClient")]
        [TestCase("HTTPSConnection", "HttpsConnection")]
        [TestCase("XMLDocument", "XmlDocument")]
        [TestCase("SQLDatabase", "SqlDatabase")]
        [TestCase("URIValue", "UriValue")]
        [TestCase("JSONValue", "JsonValue")]
        [TestCase("TLSConnection", "TlsConnection")]
        [TestCase("SSLConnection", "SslConnection")]
        [TestCase("CPUCount", "CpuCount")]
        [TestCase("GPUCount", "GpuCount")]
        [TestCase("DNSName", "DnsName")]
        [TestCase("TCPConnection", "TcpConnection")]
        [TestCase("UDPEndpoint", "UdpEndpoint")]
        [TestCase("SASToken", "SasToken")]
        [TestCase("AKSCluster", "AksCluster")]
        [TestCase("ACLRule", "AclRule")]
        [TestCase("APIKey", "ApiKey")]
        [TestCase("AESKey", "AesKey")]
        [TestCase("ECDSAKey", "ECDsaKey")]
        [TestCase("ECDHKey", "ECDiffieHellmanKey")]
        [TestCase("EcdsaKey", "ECDsaKey")]
        [TestCase("EcdhKey", "ECDiffieHellmanKey")]
        [TestCase("EcdiffieHellmanKey", "ECDiffieHellmanKey")]
        [TestCase("EcDsaKey", "ECDsaKey")]
        [TestCase("EcDiffieHellmanKey", "ECDiffieHellmanKey")]
        [TestCase("SourceAESKey", "SourceAesKey")]
        [TestCase("SourceECDSAKey", "SourceECDsaKey")]
        [TestCase("SourceECDHKey", "SourceECDiffieHellmanKey")]
        [TestCase("AESKeyECDHKey", "AesKeyECDiffieHellmanKey")]
        [TestCase("CallbackURL", "CallbackUrl")]
        [TestCase("HttpIpAddress", "HttpIPAddress")]
        [TestCase("XmlHTTPClient", "XmlHttpClient")]
        [TestCase("IpDbOsIpAddressDb", "IPDBOSIPAddressDB")]
        public void NormalizeCSharpAcronymsUsesKnownTokens(string name, string expected)
        {
            var actual = name.NormalizeCSharpAcronyms();

            Assert.AreEqual(expected, actual);
            Assert.AreEqual(actual, actual.NormalizeCSharpAcronyms());
        }

        [TestCase("IOStream", "ioStream")]
        [TestCase("IPAddress", "ipAddress")]
        [TestCase("HTTPClient", "httpClient")]
        [TestCase("HttpClient", "httpClient")]
        [TestCase("ID", "id")]
        [TestCase("VMName", "vmName")]
        [TestCase("sourceIpAddress", "sourceIPAddress")]
        [TestCase("cosmosDbAccount", "cosmosDBAccount")]
        [TestCase("resourceID", "resourceId")]
        [TestCase("AESKey", "aesKey")]
        [TestCase("ECDSAKey", "ecDsaKey")]
        [TestCase("ECDHKey", "ecDiffieHellmanKey")]
        [TestCase("ECDsaKey", "ecDsaKey")]
        [TestCase("ECDiffieHellmanKey", "ecDiffieHellmanKey")]
        [TestCase("sourceAESKey", "sourceAesKey")]
        [TestCase("sourceECDSAKey", "sourceECDsaKey")]
        [TestCase("sourceECDHKey", "sourceECDiffieHellmanKey")]
        public void NormalizeCSharpAcronymsUsesParameterPosition(string name, string expected)
        {
            var actual = name.NormalizeCSharpAcronyms(useCamelCase: true);

            Assert.AreEqual(expected, actual);
            Assert.AreEqual(actual, actual.NormalizeCSharpAcronyms(useCamelCase: true));
        }

        [TestCase("AzureIoTConnectionString", "AzureIoTConnectionString", false)]
        [TestCase("IoT", "IoT", false)]
        [TestCase("ioTConnectionString", "ioTConnectionString", true)]
        [TestCase("sourceIoTConnectionString", "sourceIoTConnectionString", true)]
        [TestCase("IoXConnection", "IoXConnection", false)]
        [TestCase("IoXYZConnection", "IoXYZConnection", false)]
        [TestCase("IoStream", "IOStream", false)]
        [TestCase("IOStream", "IOStream", false)]
        [TestCase("IoStream", "ioStream", true)]
        [TestCase("IOStream", "ioStream", true)]
        [TestCase("IoHttpClient", "IOHttpClient", false)]
        [TestCase("IoHTTPClient", "IOHttpClient", false)]
        [TestCase("IoIP", "IOIP", false)]
        [TestCase("IoIPv4Address", "IOIPv4Address", false)]
        [TestCase("sourceIoIP", "sourceIOIP", true)]
        [TestCase("IpV42IpV62Client", "IPV42IPV62Client", false)]
        public void AcronymCorrectionsRequireSeparateFollowingTokens(string name, string expected, bool parameter)
        {
            var actual = name.NormalizeCSharpAcronyms(useCamelCase: parameter);
            Assert.AreEqual(expected, actual);
            Assert.AreEqual(expected, actual.NormalizeCSharpAcronyms(useCamelCase: parameter));
        }

        [TestCase("Identity")]
        [TestCase("Position")]
        [TestCase("Ionic")]
        [TestCase("Ipaddress")]
        [TestCase("Vms")]
        [TestCase("HTTPXMLClient")]
        [TestCase("IOIP")]
        [TestCase("XHTTPClient")]
        [TestCase("UnknownXYZ")]
        [TestCase("VNET")]
        [TestCase("CallbackUrl")]
        [TestCase("Tls12")]
        [TestCase("TLS12")]
        [TestCase("Ip2Address")]
        [TestCase("ECDsaKey")]
        [TestCase("ECDiffieHellmanKey")]
        [TestCase("AesKey")]
        [TestCase("AESon")]
        [TestCase("ECDHXYZKey")]
        [TestCase("ECDSAECDHKey")]
        [TestCase("XECDHKey")]
        [TestCase("ECDH256Key")]
        [TestCase("Ecdh2Key")]
        [TestCase("UnknownECDXKey")]
        public void NormalizeCSharpAcronymsPreservesUnrecognizedOrAmbiguousTokens(string name)
        {
            Assert.AreEqual(name, name.NormalizeCSharpAcronyms());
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
