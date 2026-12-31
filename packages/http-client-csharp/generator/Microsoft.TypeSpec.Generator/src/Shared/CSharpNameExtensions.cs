// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;

namespace Microsoft.TypeSpec.Generator.Utilities
{
    internal static class CSharpNameExtensions
    {
        private static readonly string[] _ipVersionSpellings = ["Ipv4", "Ipv6", "IpV4", "IpV6", "IPv4", "IPv6"];

        private static readonly (string Source, string Replacement)[] _acronymRenamingRules =
        [
            ("Ipv4", "IPv4"),
            ("Ipv6", "IPv6"),
            ("IpV4", "IPv4"),
            ("IpV6", "IPv6"),
            ("HTTPS", "Https"),
            ("HTTP", "Http"),
            ("JSON", "Json"),
            ("XML", "Xml"),
            ("SQL", "Sql"),
            ("URI", "Uri"),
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
            ("IO", "IO"),
            ("IP", "IP"),
            ("DB", "DB"),
            ("OS", "OS"),
            ("ID", "Id"),
            ("VM", "Vm")
        ];

        private static readonly (string Source, string Replacement)[] _legacyAcronymRenamingRules =
        [
            ("Ipv4", "IPv4"), ("Ipv6", "IPv6"), ("IpV4", "IPv4"), ("IpV6", "IPv6"),
            ("Ip", "IP"), ("Db", "DB"), ("Os", "OS")
        ];

        public static string NormalizeCSharpAcronyms(this string name, bool normalizeDateTimeSuffix = false, bool useCamelCase = false)
        {
            name = normalizeDateTimeSuffix ? name.NormalizeDateTimeSuffix() : name;
            var normalizedName = new StringBuilder(name.Length);
            bool previousUnknownInitial = false;
            for (int index = 0; index < name.Length;)
            {
                int end = GetTokenEnd(name, index);
                var token = name[index..end];
                var nextEnd = end < name.Length ? GetTokenEnd(name, end) : end;
                var normalizedToken = token;
                var knownToken = (index != 0 || useCamelCase || !char.IsLower(token[0])) &&
                    TryNormalizeAcronymToken(token, out normalizedToken, useCamelCase && index == 0);
                // IP versions have explicit boundaries; Io alone remains ambiguous before unknown abbreviations.
                bool ambiguousInitial = !TryGetIpVersionSpellingLength(name, index, useCamelCase && index == 0, out _) &&
                    (previousUnknownInitial || (token.Equals("Io", StringComparison.OrdinalIgnoreCase) &&
                        IsAmbiguousIoFollowup(name, end, nextEnd)));
                previousUnknownInitial = token.Length == 1 && char.IsUpper(token[0]) && !knownToken;
                // Ambiguity prevents an acronym rewrite, not the existing initial camel casing.
                if (ambiguousInitial)
                {
                    normalizedToken = useCamelCase && index == 0 && knownToken ? token.ToVariableName() : token;
                }
                normalizedName.Append(normalizedToken);
                index = end;
            }
            return normalizedName.ToString();
        }

        private static bool IsAmbiguousIoFollowup(string name, int end, int nextEnd)
        {
            if (nextEnd <= end)
            {
                return false;
            }
            if (name[end] == 'T' && (end + 1 == name.Length || !char.IsLower(name[end + 1])))
            {
                return true;
            }
            return char.IsUpper(name[nextEnd - 1]) && !TryNormalizeAcronymToken(name[end..nextEnd], out _);
        }

        private static int GetTokenEnd(string name, int start)
        {
            if (TryGetIpVersionSpellingLength(name, start, start == 0 && char.IsLower(name[0]), out var length))
            {
                return start + length;
            }

            int end = start + 1;
            while (end < name.Length)
            {
                if (TryGetIpVersionSpellingLength(name, end, allowCaseInsensitive: false, out _) ||
                    (char.IsUpper(name[end]) &&
                    (!char.IsUpper(name[end - 1]) ||
                    (end + 1 < name.Length && char.IsLower(name[end + 1])))))
                {
                    break;
                }
                end++;
            }
            return end;
        }

        private static bool TryGetIpVersionSpellingLength(string name, int start, bool allowCaseInsensitive, out int length)
        {
            var comparison = allowCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (var spelling in _ipVersionSpellings)
            {
                if (name.AsSpan(start).StartsWith(spelling, comparison) &&
                    (start + spelling.Length == name.Length || char.IsUpper(name[start + spelling.Length])))
                {
                    length = spelling.Length;
                    return true;
                }
            }
            length = 0;
            return false;
        }

        private static bool TryNormalizeAcronymToken(string token, out string normalizedToken, bool useCamelCase = false)
        {
            normalizedToken = token;
            foreach (var (source, replacement) in _acronymRenamingRules)
            {
                if (token.Equals(source, StringComparison.OrdinalIgnoreCase))
                {
                    // IPV4 is not the documented IPv4 spelling.
                    if (source.StartsWith("Ip", StringComparison.Ordinal) && token.StartsWith("IPV", StringComparison.Ordinal))
                    {
                        return false;
                    }
                    normalizedToken = useCamelCase ? replacement.ToVariableName() : replacement;
                    return true;
                }
            }

            var matches = new int[token.Length + 1];
            Array.Fill(matches, -1);
            matches[token.Length] = 0;
            for (int index = token.Length - 1; index >= 0; index--)
            {
                for (int ruleIndex = 0; ruleIndex < _acronymRenamingRules.Length; ruleIndex++)
                {
                    var source = _acronymRenamingRules[ruleIndex].Source;
                    if (token.AsSpan(index).StartsWith(source, StringComparison.Ordinal) &&
                        matches[index + source.Length] >= 0)
                    {
                        matches[index] = ruleIndex;
                        break;
                    }
                }
            }
            if (matches[0] < 0)
            {
                return false;
            }

            var result = new StringBuilder(token.Length);
            for (int index = 0; index < token.Length;)
            {
                var rule = _acronymRenamingRules[matches[index]];
                result.Append(useCamelCase && index == 0 ? rule.Replacement.ToVariableName() : rule.Replacement);
                index += rule.Source.Length;
            }
            normalizedToken = result.ToString();
            return true;
        }

        // Historical lookup alias only: preserve the generator's pre-whitelist spelling.
        public static string NormalizeLegacyCSharpAcronyms(this string name, bool normalizeDateTimeSuffix = false)
        {
            name = normalizeDateTimeSuffix ? name.NormalizeDateTimeSuffix() : name;
            StringBuilder? result = null;
            int segmentStart = 0;
            for (int index = 0; index < name.Length - 1; index++)
            {
                foreach (var (source, replacement) in _legacyAcronymRenamingRules)
                {
                    if (!name.AsSpan(index).StartsWith(source, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    var end = index + source.Length;
                    if (end < name.Length && !char.IsUpper(name[end]))
                    {
                        continue;
                    }
                    result ??= new StringBuilder(name.Length);
                    result.Append(name, segmentStart, index - segmentStart).Append(replacement);
                    segmentStart = end;
                    index = end - 1;
                    break;
                }
            }
            return result is null ? name : result.Append(name, segmentStart, name.Length - segmentStart).ToString();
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
