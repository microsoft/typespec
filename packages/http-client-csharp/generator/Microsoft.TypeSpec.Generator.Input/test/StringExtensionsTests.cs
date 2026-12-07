// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.TypeSpec.Generator.Input.Extensions;
using NUnit.Framework;

namespace Microsoft.TypeSpec.Generator.Input.Tests
{
    public class StringExtensionsTests
    {
        [TestCase("AND", "And")]
        [TestCase("NOT_FOUND", "NotFound")]
        [TestCase("Foo_OR", "FooOr")]
        [TestCase("FooOR", "FooOr")]
        [TestCase("ORFoo", "OrFoo")]
        [TestCase("FooORBar", "FooOrBar")]
        [TestCase("HTTPStatus", "HTTPStatus")]
        [TestCase("FooHTTP", "FooHTTP")]
        [TestCase("IOStream", "IOStream")]
        [TestCase("CallbackURL", "CallbackUrl")]
        [TestCase("HTTP2", "HTTP2")]
        [TestCase("HTTP20", "HTTP20")]
        [TestCase("FooHTTP2", "FooHTTP2")]
        [TestCase("HTTP2API", "HTTP2Api")]
        [TestCase("UTF16LE", "Utf16Le")]
        [TestCase("UTF16BE", "Utf16Be")]
        [TestCase("UTF16LE32BE", "Utf16Le32Be")]
        [TestCase("S3API", "S3Api")]
        [TestCase("M3U8", "M3U8")]
        [TestCase("UTF16Le", "Utf16Le")]
        [TestCase("VM2", "Vm2")]
        [TestCase("IO", "IO")]
        [TestCase("IP", "IP")]
        [TestCase("DB", "DB")]
        [TestCase("OS", "OS")]
        [TestCase("HTTP", "HTTP")]
        [TestCase("IPV", "IPV")]
        [TestCase("IO_STATUS", "IOStatus")]
        [TestCase("HTTP_2", "HTTP2")]
        [TestCase("IPV_ADDRESS", "IPVAddress")]
        [TestCase("OR", "Or")]
        [TestCase("IO2", "IO2")]
        [TestCase("HTTPAPI", "Httpapi")]
        [TestCase("IPV4", "IPV4")]
        [TestCase("IPV6_ADDRESS", "IPV6Address")]
        [TestCase("IPv4Address", "IPv4Address")]
        [TestCase("IPv6", "IPv6")]
        [TestCase("IPV40", "IPV40")]
        [TestCase("HTTP2foo", "HTTP2Foo")]
        [TestCase("ÉTÉ_FIN", "ÉtéFin")]
        [TestCase("A\u0301ND", "A\u0301Nd")]
        [TestCase("", "")]
        [TestCase("ETag", "ETag")]
        [TestCase("XPath", "XPath")]
        [TestCase("IDs", "Ids")]
        [TestCase("VMs", "Vms")]
        [TestCase("APIs", "Apis")]
        [TestCase("URLs", "Urls")]
        [TestCase("IPs", "IPs")]
        [TestCase("VMs_count", "VmsCount")]
        [TestCase("ETags", "ETags")]
        [TestCase("UInt32", "UInt32")]
        [TestCase("IPv4_address", "IPv4Address")]
        [TestCase("http_status", "HttpStatus")]
        public void TestToPascalCaseIdentifierName(string name, string expected)
        {
            Assert.AreEqual(expected, name.ToPascalCaseIdentifierName());
        }

        // Existing behavior without preserveUnderscores (default)
        [TestCase("Tls_1_0", false, "Tls10")]
        [TestCase("hello_world", false, "HelloWorld")]
        [TestCase("_leading", false, "Leading")]
        [TestCase("trailing_", false, "Trailing")]
        [TestCase("UPPER_CASE", false, "UPPERCASE")]
        [TestCase("simple", false, "Simple")]
        [TestCase("", false, "")]
        [TestCase(null, false, null)]
        // New behavior with preserveUnderscores = true
        [TestCase("Tls_1_0", true, "Tls_1_0")]
        [TestCase("hello_world", true, "Hello_world")]
        [TestCase("_leading", true, "_leading")]
        [TestCase("trailing_", true, "Trailing_")]
        [TestCase("UPPER_CASE", true, "UPPER_CASE")]
        [TestCase("simple", true, "Simple")]
        [TestCase("", true, "")]
        [TestCase(null, true, null)]
        [TestCase("TLS_1_0", true, "TLS_1_0")]
        [TestCase("foo__bar", true, "Foo__bar")]
        public void TestToIdentifierNamePreserveUnderscores(string name, bool preserveUnderscores, string expected)
        {
            var result = name.ToIdentifierName(preserveUnderscores: preserveUnderscores);
            Assert.AreEqual(expected, result);
        }

        // Existing behavior of ToVariableName without preserveUnderscores
        [TestCase("HelloWorld", false, "helloWorld")]
        [TestCase("Tls_1_0", false, "tls10")]
        [TestCase("UPPER_CASE", false, "upperCASE")]
        // New behavior with preserveUnderscores = true
        [TestCase("HelloWorld", true, "helloWorld")]
        [TestCase("Tls_1_0", true, "tls_1_0")]
        [TestCase("UPPER_CASE", true, "uppeR_CASE")]
        public void TestToVariableNamePreserveUnderscores(string name, bool preserveUnderscores, string expected)
        {
            var result = name.ToVariableName(preserveUnderscores: preserveUnderscores);
            Assert.AreEqual(expected, result);
        }

        [TestCase("IPv4", "ipv4")]
        [TestCase("IPv6Address", "ipv6Address")]
        [TestCase("IPAddress", "ipAddress")]
        [TestCase("MiniPv4", "miniPv4")]
        [TestCase("IPv4address", "iPv4address")]
        [TestCase(null, null)]
        public void TestToVariableNameIPvCasing(string name, string expected)
        {
            Assert.AreEqual(expected, name.ToVariableName());
        }

        [TestCase("IPv4", "iPv4")]
        [TestCase("IPv6Address", "iPv6Address")]
        [TestCase("IPAddress", "ipAddress")]
        public void TestToVariableNameWithoutAcronymNormalization(string name, string expected)
        {
            Assert.AreEqual(expected, name.ToVariableName(preserveUnderscores: false, normalizeAcronyms: false));
        }
    }
}
