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

                int start = position;
                while (position < name.Length && IsWordCharacter(name[position]))
                {
                    position++;
                }

                var word = name[start..position];
                int uppercaseLength = 0;
                while (uppercaseLength < word.Length && char.IsUpper(word[uppercaseLength]))
                {
                    uppercaseLength++;
                }

                int wordEnd = uppercaseLength;
                while (wordEnd < word.Length && (char.IsUpper(word[wordEnd]) || char.IsNumber(word[wordEnd])))
                {
                    wordEnd++;
                }

                if (uppercaseLength >= 1 && wordEnd == word.Length &&
                    Array.IndexOf(_preservedUppercaseWords, word) < 0)
                {
                    result.Append(word[0]);
                    result.Append(word[1..].ToLowerInvariant());
                }
                else
                {
                    result.Append(word);
                }
            }

            return result.ToString().ToIdentifierName();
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
