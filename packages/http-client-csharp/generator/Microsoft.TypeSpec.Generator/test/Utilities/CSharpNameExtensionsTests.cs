// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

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

        [TestCase("DownloadUrl", false, "DownloadUri")]
        [TestCase("SourceUrlOverride", false, "SourceUriOverride")]
        [TestCase("UrlOverride", false, "UriOverride")]
        [TestCase("CallbackUrls", false, "CallbackUris")]
        [TestCase("CallbackURL", false, "CallbackUri")]
        [TestCase("CallbackURLs", false, "CallbackUris")]
        [TestCase("URLValue", false, "UriValue")]
        [TestCase("URLsValue", false, "UrisValue")]
        [TestCase("URL", false, "Uri")]
        [TestCase("URLs", false, "Uris")]
        [TestCase("Url", false, "Uri")]
        [TestCase("Urls", false, "Uris")]
        [TestCase("UrlsSegment", false, "UrisSegment")]
        [TestCase("DownloadUrl2", false, "DownloadUri2")]
        [TestCase("Url2Override", false, "Uri2Override")]
        [TestCase("URL2", false, "Uri2")]
        [TestCase("UrlUrl", false, "UriUri")]
        [TestCase("GetUrlForUrl", false, "GetUriForUri")]
        [TestCase("IPUrl", false, "IPUri")]
        [TestCase("HTTPUrl", false, "HTTPUri")]
        [TestCase("HttpUrl", false, "HttpUri")]
        [TestCase("Ipv4Url", false, "Ipv4Uri")]
        [TestCase("UrlV2", false, "UriV2")]
        [TestCase("CurlCommand", false, "CurlCommand")]
        [TestCase("HourlyRate", false, "HourlyRate")]
        [TestCase("Unfurl", false, "Unfurl")]
        [TestCase("Base64url", false, "Base64url")]
        [TestCase("Urlsearch", false, "Urlsearch")]
        [TestCase("CURL", false, "CURL")]
        [TestCase("CURLCommand", false, "CURLCommand")]
        // cspell:ignore URLIFY URLA IPURL
        [TestCase("URLIFY", false, "URLIFY")]
        [TestCase("URLA", false, "URLA")]
        [TestCase("IPURL", false, "IPURL")]
        [TestCase("url", false, "url")]
        [TestCase("downloadUrl", true, "downloadUri")]
        [TestCase("urlOverride", true, "uriOverride")]
        [TestCase("redirectUrls", true, "redirectUris")]
        [TestCase("url", true, "uri")]
        [TestCase("urls", true, "uris")]
        [TestCase("url2", true, "uri2")]
        [TestCase("Url", true, "uri")]
        [TestCase("Urls", true, "uris")]
        [TestCase("URL", true, "uri")]
        [TestCase("URLs", true, "uris")]
        [TestCase("URLValue", true, "uriValue")]
        [TestCase("callbackURL", true, "callbackUri")]
        [TestCase("curlCommand", true, "curlCommand")]
        [TestCase("hourlyRate", true, "hourlyRate")]
        [TestCase("unfurl", true, "unfurl")]
        [TestCase("base64url", true, "base64url")]
        [TestCase(null, false, null)]
        [TestCase("", false, "")]
        [TestCase("Ur", false, "Ur")]
        public void TestNormalizeCSharpUrl(string? name, bool useCamelCase, string? expected)
        {
            Assert.AreEqual(expected, name.NormalizeCSharpUrl(useCamelCase: useCamelCase));
        }

        [TestCase("IpUrl", false, false, "IPUri")]
        [TestCase("IpURL", false, false, "IPUri")]
        [TestCase("URLIp", false, false, "UriIP")]
        [TestCase("URLsIp", false, false, "UrisIP")]
        [TestCase("Ipv4Url", false, false, "IPv4Uri")]
        [TestCase("HttpUrl", false, false, "HttpUri")]
        [TestCase("IpUrlStartTime", true, false, "IPUriStartsOn")]
        [TestCase("UrlStartTime", true, false, "UriStartsOn")]
        [TestCase("sourceIpUrl", false, true, "sourceIPUri")]
        [TestCase("ipUrl", false, true, "ipUri")]
        [TestCase("IpUrl", false, true, "ipUri")]
        [TestCase("URLIp", false, true, "uriIP")]
        [TestCase("urlStartTime", true, true, "uriStartsOn")]
        [TestCase("sourceIpUrlStartTime", true, true, "sourceIPUriStartsOn")]
        public void TestNormalizeCSharpName(string name, bool normalizeDateTimeSuffix, bool useCamelCase, string expected)
        {
            Assert.AreEqual(expected, name.NormalizeCSharpName(normalizeDateTimeSuffix: normalizeDateTimeSuffix, useCamelCase: useCamelCase));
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
