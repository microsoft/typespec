// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace Microsoft.TypeSpec.Generator.Input.Extensions
{
    public static class StringExtensions
    {
        private static readonly string[] _preservedUppercaseWords = ["DB", "IO", "IP", "OS", "HTTP", "IPV", "IPV4", "IPV6"];

        public static string ToPascalCaseIdentifierName(this string name)
        {
            var result = new StringBuilder(name.Length);
            int position = 0;
            while (position < name.Length)
            {
                if (!IsWordCharacter(name[position]))
                {
                    result.Append(name[position++]);
                    continue;
                }

                if (!char.IsUpper(name[position]))
                {
                    result.Append(name[position++]);
                    continue;
                }

                int start = position++;
                while (position < name.Length && (char.IsUpper(name[position]) || char.IsNumber(name[position])))
                {
                    position++;
                }

                bool followedByLowercase = position < name.Length && char.IsLower(name[position]);
                if (followedByLowercase && position - start > 2 && char.IsUpper(name[position - 1]))
                {
                    // The last uppercase character starts the following Pascal-cased word.
                    position--;
                }

                var word = name[start..position];
                if (Array.IndexOf(_preservedUppercaseWords, word) < 0 && !IsHttpWithNumericSuffix(word))
                {
                    result.Append(word[0]);
                    result.Append(word[1..].ToLowerInvariant());
                }
                else
                {
                    result.Append(word);
                }

                bool isIpVersion = word == "IP" && position + 1 < name.Length && name[position] == 'v' &&
                    (name[position + 1] == '4' || name[position + 1] == '6') &&
                    (position + 2 == name.Length || char.IsUpper(name[position + 2]));
                if (followedByLowercase && position < name.Length && char.IsLower(name[position]) && word.Length > 1 && !isIpVersion)
                {
                    result.Append(char.ToUpperInvariant(name[position++]));
                }
            }

            return result.ToString().ToIdentifierName();
        }

        private static bool IsHttpWithNumericSuffix(string word)
        {
            if (word.Length <= 4 || !word.StartsWith("HTTP", StringComparison.Ordinal))
            {
                return false;
            }

            for (int i = 4; i < word.Length; i++)
            {
                if (!char.IsNumber(word[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsWordCharacter(char c) =>
            char.IsLetter(c) || char.IsNumber(c) ||
            char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

        private static bool IsWordSeparator(char c, bool preserveUnderscores = false)
            => !SyntaxFacts.IsIdentifierPartCharacter(c) || (!preserveUnderscores && c == '_');

        [return: NotNullIfNotNull("name")]
        public static string ToIdentifierName(this string name, bool useCamelCase = false, bool preserveUnderscores = false)
        {
            if (string.IsNullOrEmpty(name))
            {
                return name;
            }
            StringBuilder nameBuilder = new StringBuilder();

            int i = 0;

            if (char.IsDigit(name[0]))
            {
                nameBuilder.Append("_");
            }
            else
            {
                while (!SyntaxFacts.IsIdentifierStartCharacter(name[i]))
                {
                    i++;
                }
            }

            bool upperCase = false;
            int firstWordLength = 1;
            for (; i < name.Length; i++)
            {
                var c = name[i];
                if (IsWordSeparator(c, preserveUnderscores))
                {
                    upperCase = true;
                    continue;
                }

                if (nameBuilder.Length == 0 && !useCamelCase)
                {
                    c = char.ToUpper(c);
                    upperCase = false;
                }
                else if (nameBuilder.Length < firstWordLength && useCamelCase)
                {
                    c = char.ToLower(c);
                    upperCase = false;
                    // grow the first word length when this letter follows by two other upper case letters
                    // this happens in OSProfile, where OS is the first word
                    if (i + 2 < name.Length && char.IsUpper(name[i + 1]) && (char.IsUpper(name[i + 2]) || IsWordSeparator(name[i + 2], preserveUnderscores)))
                    {
                        firstWordLength++;
                    }
                    // grow the first word length when this letter follows by another upper case letter and an end of the string
                    // this happens when the string only has one word, like OS, DNS
                    if (i + 2 == name.Length && char.IsUpper(name[i + 1]))
                    {
                        firstWordLength++;
                    }
                }

                if (upperCase)
                {
                    c = char.ToUpper(c);
                    upperCase = false;
                }

                nameBuilder.Append(c);
            }

            return nameBuilder.ToString();
        }

        [return: NotNullIfNotNull(nameof(name))]
        public static string ToVariableName(
            this string name,
            bool preserveUnderscores = false,
            bool normalizeAcronyms = true)
        {
            var variableName = name.ToIdentifierName(useCamelCase: true, preserveUnderscores: preserveUnderscores);
            if (normalizeAcronyms &&
                variableName is { Length: >= 4 } &&
                variableName[0] == 'i' &&
                variableName[1] == 'P' &&
                variableName[2] == 'v' &&
                (variableName[3] == '4' || variableName[3] == '6') &&
                (variableName.Length == 4 || char.IsUpper(variableName[4])))
            {
                return $"ip{variableName.Substring(2)}";
            }

            return variableName;
        }
    }
}
