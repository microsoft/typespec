// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// cspell:ignore Ecdiffie

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;

namespace Microsoft.TypeSpec.Generator.Utilities
{
    internal static class CSharpNameExtensions
    {
        private static readonly (string Source, string Replacement)[] _legacyAcronymRenamingRules =
        [
            ("Ipv4", "IPv4"),
            ("Ipv6", "IPv6"),
            ("IpV4", "IPv4"),
            ("IpV6", "IPv6"),
            ("Ip", "IP"),
            ("Db", "DB"),
            ("Os", "OS")
        ];

        private static readonly (string Source, string Replacement)[] _acronymRenamingRules =
        [
            .. _legacyAcronymRenamingRules,
            ("Io", "IO"),
            ("ID", "Id"),
            ("VM", "Vm"),
            ("HTTPS", "Https"),
            ("HTTP", "Http"),
            ("XML", "Xml"),
            ("JSON", "Json"),
            ("SQL", "Sql"),
            ("URI", "Uri"),
            ("URL", "Url"),
            ("TLS", "Tls"),
            ("SSL", "Ssl"),
            ("CPU", "Cpu"),
            ("GPU", "Gpu"),
            ("DNS", "Dns"),
            ("TCP", "Tcp"),
            ("UDP", "Udp"),
            ("SAS", "Sas"),
            ("AKS", "Aks"),
            ("ACL", "Acl"),
            ("API", "Api"),
            ("AES", "Aes"),
            ("ECDSA", "ECDsa"),
            ("Ecdsa", "ECDsa"),
            ("EcDsa", "ECDsa"),
            ("ECDH", "ECDiffieHellman"),
            ("Ecdh", "ECDiffieHellman"),
            ("EcdiffieHellman", "ECDiffieHellman"),
            ("EcDiffieHellman", "ECDiffieHellman")
        ];

        public static string NormalizeCSharpAcronyms(this string name, bool normalizeDateTimeSuffix = false, bool useCamelCase = false)
            => NormalizeAcronyms(name, normalizeDateTimeSuffix, useCamelCase, useLegacyRules: false);

        // Historical spellings are lookup aliases, never the default projection for a new API.
        internal static string NormalizeLegacyCSharpAcronyms(this string name, bool normalizeDateTimeSuffix = false, bool useCamelCase = false)
            => NormalizeAcronyms(name, normalizeDateTimeSuffix, useCamelCase, useLegacyRules: true);

        private static string NormalizeAcronyms(string name, bool normalizeDateTimeSuffix, bool useCamelCase, bool useLegacyRules)
        {
            name = normalizeDateTimeSuffix ? name.NormalizeDateTimeSuffix() : name;
            StringBuilder? normalizedName = null;
            int segmentStart = 0;
            for (int index = 0; index < name.Length - 1; index++)
            {
                // Do not split an unfamiliar run of capitals into guessed acronym words.
                if (!useLegacyRules && index > 0 && char.IsUpper(name[index - 1]) && !char.IsLower(name[index + 1]))
                {
                    continue;
                }

                foreach (var rule in useLegacyRules ? _legacyAcronymRenamingRules : _acronymRenamingRules)
                {
                    var isLeadingParameterAcronym = useCamelCase && index == 0;
                    if (!name.AsSpan(index).StartsWith(rule.Source,
                        isLeadingParameterAcronym ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int boundaryIndex = index + rule.Source.Length;
                    if (boundaryIndex < name.Length &&
                        (!char.IsUpper(name[boundaryIndex]) ||
                         (!useLegacyRules && char.IsUpper(name[boundaryIndex - 1]) &&
                          (boundaryIndex + 1 == name.Length || !char.IsLower(name[boundaryIndex + 1]))) ||
                         (!useLegacyRules && char.IsLower(name[boundaryIndex - 1]) &&
                          Array.IndexOf(_legacyAcronymRenamingRules, rule) < 0 &&
                          !StartsSeparateToken(name, boundaryIndex))))
                    {
                        continue;
                    }

                    var replacement = isLeadingParameterAcronym ? rule.Replacement.ToVariableName() : rule.Replacement;
                    if (!name.AsSpan(index, rule.Source.Length).SequenceEqual(replacement))
                    {
                        normalizedName ??= new StringBuilder(name.Length);
                        normalizedName.Append(name, segmentStart, index - segmentStart);
                        normalizedName.Append(replacement);
                        segmentStart = boundaryIndex;
                    }
                    index = boundaryIndex - 1;
                    break;
                }
            }

            if (normalizedName is null)
            {
                return name;
            }

            normalizedName.Append(name, segmentStart, name.Length - segmentStart);
            return normalizedName.ToString();
        }

        private static bool StartsSeparateToken(string name, int start)
        {
            if (start + 1 < name.Length && char.IsLower(name[start + 1]))
            {
                return true;
            }
            // A trailing capital can belong to a mixed-case token, not a separate word (for example IoT).
            foreach (var rule in _acronymRenamingRules)
            {
                if (MatchesToken(rule.Source) || MatchesToken(rule.Replacement))
                {
                    return true;
                }
            }
            return false;

            bool MatchesToken(string token)
            {
                int end = start + token.Length;
                return name.AsSpan(start).StartsWith(token, StringComparison.Ordinal) &&
                    (end == name.Length || end + 1 < name.Length && char.IsUpper(name[end]) && char.IsLower(name[end + 1]));
            }
        }

        internal static string NormalizeModelNameSuffix(this string name, bool isError)
        {
            const string requestSuffix = "Request";
            const string responseSuffix = "Response";
            if (name.EndsWith(requestSuffix, StringComparison.Ordinal))
            {
                return $"{name[..^requestSuffix.Length]}Content";
            }
            return !isError && name.EndsWith(responseSuffix, StringComparison.Ordinal) ? $"{name[..^responseSuffix.Length]}Result" : name;
        }

        public static string NormalizeDateTimeSuffix(this string name)
        {
            var suffixLength = DateTimeNameRules.GetSuffixLength(name);
            if (suffixLength == 0 ||
                suffixLength == name.Length ||
                DateTimeNameRules.HasExcludedComponent(name, suffixLength))
            {
                return name;
            }

            var prefix = DateTimeNameRules.ToVerbForm(name[..^suffixLength]);
            var onSuffix = prefix.Length == 0 && char.IsLower(name[0])
                ? DateTimeNameRules.LowercaseOnSuffix
                : DateTimeNameRules.OnSuffix;
            return prefix + onSuffix;
        }

        /// <summary>
        /// Gets the normalized semantic stem of a date-time name by removing its recognized suffix.
        /// </summary>
        public static string? GetDateTimeStem(this string name)
        {
            var suffixLength = DateTimeNameRules.GetSuffixLength(name);
            return suffixLength == 0 || suffixLength == name.Length
                ? null
                : DateTimeNameRules.ToVerbForm(name[..^suffixLength]);
        }

        private static class DateTimeNameRules
        {
            private const string AtSuffix = "At";
            private const string DateSuffix = "Date";
            private const string DateTimeSuffix = "DateTime";
            private const string FirstName = "First";
            private const string FromName = "From";
            private const string LastName = "Last";
            internal const string LowercaseOnSuffix = "on";
            internal const string OnSuffix = "On";
            private const string PointInTimeName = "PointInTime";
            private const string StatusTimeStampName = "StatusTimeStamp";
            private const string StatusTimestampName = "StatusTimestamp";
            private const string TimeStampSuffix = "TimeStamp";
            private const string TimeSuffix = "Time";
            private const string TimestampSuffix = "Timestamp";
            private const string ToName = "To";

            // Complete prefixes that read better as verbs when combined with the "On" suffix. Keep the
            // collection ordered so adding overlapping suffixes in the future cannot make compound matching
            // depend on dictionary enumeration order.
            private static readonly (string Noun, string Verb)[] _nounToVerbRules =
            [
                ("Change", "Changed"),
                ("Creation", "Created"),
                ("Deletion", "Deleted"),
                ("End", "Ends"),
                ("Expiration", "Expires"),
                ("Expire", "Expires"),
                ("Modification", "Modified"),
                ("Start", "Starts")
            ];

            internal static string ToVerbForm(string prefix)
            {
                // Resolve all exact rules before considering compound suffixes so an overlapping rule added
                // later cannot be preempted by an earlier compound match.
                foreach (var (noun, verb) in _nounToVerbRules)
                {
                    if (prefix.Equals(noun, StringComparison.OrdinalIgnoreCase))
                    {
                        return char.IsLower(prefix[0])
                            ? char.ToLowerInvariant(verb[0]) + verb[1..]
                            : verb;
                    }
                }

                foreach (var (noun, compoundVerb) in _nounToVerbRules)
                {
                    if (prefix.Length > noun.Length &&
                        prefix.EndsWith(noun, StringComparison.OrdinalIgnoreCase) &&
                        char.IsUpper(prefix[^noun.Length]))
                    {
                        return prefix[..^noun.Length] + compoundVerb;
                    }
                }

                return prefix;
            }

            internal static bool HasExcludedComponent(string name, int suffixLength)
            {
                // StatusTimestamp is a semantic compound. Keep the exclusion exact so names such as
                // LastSyncTimestamp continue to normalize.
                var prefix = name.AsSpan(0, name.Length - suffixLength);
                return prefix.Equals(FirstName, StringComparison.OrdinalIgnoreCase) ||
                    prefix.Equals(LastName, StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith(FromName, StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith(ToName, StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(PointInTimeName, StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(StatusTimestampName, StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(StatusTimeStampName, StringComparison.OrdinalIgnoreCase);
            }

            internal static int GetSuffixLength(string name)
            {
                if (name.EndsWith(TimestampSuffix, StringComparison.Ordinal) ||
                    name.EndsWith(TimeStampSuffix, StringComparison.Ordinal) ||
                    name.Equals(TimestampSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    return TimestampSuffix.Length;
                }

                if (name.Length > DateTimeSuffix.Length && name.EndsWith(DateTimeSuffix, StringComparison.Ordinal))
                {
                    return DateTimeSuffix.Length;
                }

                if (name.Length > TimeSuffix.Length && name.EndsWith(TimeSuffix, StringComparison.Ordinal))
                {
                    return TimeSuffix.Length;
                }

                if (name.Equals(DateSuffix, StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(DateSuffix, StringComparison.Ordinal))
                {
                    return DateSuffix.Length;
                }

                if (name.Length > OnSuffix.Length && name.EndsWith(OnSuffix, StringComparison.Ordinal))
                {
                    return OnSuffix.Length;
                }

                return name.Length > AtSuffix.Length && name.EndsWith(AtSuffix, StringComparison.Ordinal)
                    ? AtSuffix.Length
                    : 0;
            }
        }

        public static bool IsDateTimeInputType(this InputType inputType) => inputType switch
        {
            InputDateTimeType => true,
            InputPrimitiveType { Kind: InputPrimitiveTypeKind.PlainDate } => true,
            InputNullableType nullableType => IsDateTimeInputType(nullableType.Type),
            _ => false
        };
        [return: NotNullIfNotNull(nameof(name))]
        public static string? NormalizeCSharpUrlSuffix(this string? name)
            => !string.IsNullOrEmpty(name) && name.EndsWith("Url", StringComparison.Ordinal)
                ? $"{name.Substring(0, name.Length - 3)}Uri"
                : name;
    }
}
