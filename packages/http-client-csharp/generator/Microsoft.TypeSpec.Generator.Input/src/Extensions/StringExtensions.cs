// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace Microsoft.TypeSpec.Generator.Input.Extensions
{
    public static class StringExtensions
    {
        private static readonly string[] _preservedUppercaseWords = ["DB", "IO", "IP", "OS", "HTTP", "IPV"];

        /// <summary>
        /// Converts uppercase words to PascalCase while keeping the existing word boundaries of the name.
        /// Separators, digits, and the transition from an uppercase run to lowercase text delimit words,
        /// and a lone trailing 's' after an uppercase word is treated as a plural suffix.
        /// Only words in the preserved list remain fully uppercase; lowercase and mixed-case words are unchanged.
        /// </summary>
        public static string ToPascalCaseIdentifierName(this string name)
        {
            var result = new StringBuilder(name.Length);
            int position = 0;
            while (position < name.Length)
            {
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

                if (IsPluralSuffix(name, start, position))
                {
                    // A lone trailing 's' pluralizes the uppercase word (e.g. APIs -> Apis, IPs -> IPs).
                    AppendUppercaseRun(result, name, start, position);
                    result.Append(name[position++]);
                    continue;
                }

                if (position < name.Length && char.IsLower(name[position]) && position - start > 1 && char.IsUpper(name[position - 1]))
                {
                    // The last uppercase character starts the following Pascal-cased word (e.g. ETag, IOStream).
                    position--;
                }

                AppendUppercaseRun(result, name, start, position);

                if (position < name.Length && char.IsLower(name[position]) && char.IsNumber(name[position - 1]))
                {
                    // Digits end the previous word, so the following lowercase text starts a new word (e.g. HTTP2foo).
                    result.Append(char.ToUpperInvariant(name[position++]));
                }
            }

            return result.ToString().ToIdentifierName();
        }

        private static bool IsPluralSuffix(string name, int start, int end) =>
            end - start > 1 && char.IsUpper(name[end - 1]) &&
            end < name.Length && name[end] == 's' &&
            (end + 1 == name.Length || !char.IsLower(name[end + 1]));

        // Digits split an uppercase run into words (e.g. UTF16LE -> UTF, 16, LE).
        private static void AppendUppercaseRun(StringBuilder result, string name, int start, int end)
        {
            while (start < end)
            {
                bool isNumber = char.IsNumber(name[start]);
                int wordEnd = start + 1;
                while (wordEnd < end && char.IsNumber(name[wordEnd]) == isNumber)
                {
                    wordEnd++;
                }

                var word = name[start..wordEnd];
                if (isNumber || Array.IndexOf(_preservedUppercaseWords, word) >= 0)
                {
                    result.Append(word);
                }
                else
                {
                    result.Append(word[0]);
                    result.Append(word[1..].ToLowerInvariant());
                }

                start = wordEnd;
            }
        }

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
