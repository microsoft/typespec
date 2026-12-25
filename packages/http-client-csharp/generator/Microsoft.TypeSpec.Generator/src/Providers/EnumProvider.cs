// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Utilities;

namespace Microsoft.TypeSpec.Generator.Providers
{
    public abstract class EnumProvider : TypeProvider
    {
        private readonly InputEnumType? _inputType;
        private InputEnumType InputEnum => _inputType ?? throw new InvalidOperationException("Enum input is required for name allocation and emission.");

        public static EnumProvider Create(InputEnumType input, TypeProvider? declaringType = null)
        {
            bool isApiVersionEnum = input.Usage.HasFlag(InputModelTypeUsage.ApiVersionEnum);
            var fixedEnumProvider = isApiVersionEnum
                ? new ApiVersionEnumProvider(input, declaringType)
                : new FixedEnumProvider(input, declaringType);
            var extensibleEnumProvider = new ExtensibleEnumProvider(input, declaringType);
            fixedEnumProvider.ExtensibleEnumView = extensibleEnumProvider;
            extensibleEnumProvider.FixedEnumView = fixedEnumProvider;

            return input.IsExtensible ? extensibleEnumProvider : fixedEnumProvider;
        }

        protected EnumProvider(InputEnumType? input) : base(input)
        {
            _inputType = input;
            _deprecated = input?.Deprecation;
            IsExtensible = input?.IsExtensible ?? false;
            InputNamespace = input?.Namespace;
        }

        internal EnumProvider? FixedEnumView { get; set; }
        internal EnumProvider? ExtensibleEnumView { get; set; }

        public string? InputNamespace { get; }

        public bool IsExtensible { get; }
        private bool HasBackingFields => this is ExtensibleEnumProvider;
        private bool? _isIntValue;
        internal bool IsIntValueType => _isIntValue ??= EnumUnderlyingType.Equals(typeof(int)) || EnumUnderlyingType.Equals(typeof(long));
        private bool? _isFloatValue;
        internal bool IsFloatValueType => _isFloatValue ??= EnumUnderlyingType.Equals(typeof(float)) || EnumUnderlyingType.Equals(typeof(double));
        private bool? _isStringValue;
        internal bool IsStringValueType => _isStringValue ??= EnumUnderlyingType.Equals(typeof(string));
        internal bool IsNumericValueType => IsIntValueType || IsFloatValueType;

        protected override string BuildRelativeFilePath() => Path.Combine("src", "Generated", "Models", $"{Name}.cs");

        protected override string BuildName()
            => CodeModelGenerator.Instance.TypeFactory.EnumNames.TryGetValue(InputEnum, out var name)
                ? name
                : BuildNameWithoutCollisionCheck();

        private string BuildNameWithoutCollisionCheck()
        {
            if (InputEnum.IsExactName)
            {
                return InputEnum.Name;
            }

            return NormalizeTypeNameForNewContract(InputEnum.Name.ToIdentifierName());
        }

        private protected override string NormalizeTypeName(string name)
        {
            var normalizedName = base.NormalizeTypeName(name);
            return normalizedName != name && InputEnum.Values.Any(value =>
            {
                var memberName = GetGeneratedValueName(value, []);
                return memberName == normalizedName || HasBackingFields && memberName + "Value" == normalizedName;
            }) ? name : normalizedName;
        }

        internal TypeNameCandidate GetNameForCollisionCheck()
        {
            var name = BuildNameWithoutCollisionCheck();
            var originalName = InputEnum.IsExactName ? InputEnum.Name : InputEnum.Name.ToIdentifierName();
            var typeNamespace = BuildNamespace();
            var customType = base.BuildCustomCodeView(name, typeNamespace);
            var canRename = !InputEnum.IsExactName && name != originalName && name == NormalizeTypeName(originalName);
            return new(name, customType?.Name ?? name, originalName, originalName, typeNamespace,
                customType?.Type.Namespace ?? typeNamespace, canRename,
                CodeModelGenerator.Instance.SourceInputModel.HasTypeMapping(typeNamespace, name, DeclaringTypeName))
            {
                DirectName = InputEnum.IsExactName ? originalName : NormalizeTypeName(originalName),
                HasLastContract = name == NormalizeLegacyTypeName(originalName) &&
                    CodeModelGenerator.Instance.SourceInputModel.FindForTypeInLastContract(
                        customType?.Type.Namespace ?? typeNamespace, customType?.Name ?? name, DeclaringTypeName) is not null
            };
        }
        protected override FormattableString BuildDescription() => DocHelpers.GetFormattableDescription(InputEnum.Summary, InputEnum.Doc) ?? FormattableStringHelpers.Empty;

        protected override TypeProvider[] BuildSerializationProviders()
        {
            return [.. CodeModelGenerator.Instance.TypeFactory.CreateSerializations(InputEnum, this)];
        }
        protected override string BuildNamespace() => string.IsNullOrEmpty(_inputType?.Namespace) ?
            // TODO - this should not be necessary as every enum should have a namespace https://github.com/Azure/typespec-azure/issues/2210
            CodeModelGenerator.Instance.TypeFactory.PrimaryNamespace : // we default to this model namespace when the namespace is empty
            CodeModelGenerator.Instance.TypeFactory.GetCleanNameSpace(_inputType.Namespace);

        protected static string RemoveUnderscores(string name) => name.Replace("_", string.Empty);

        private HashSet<string>? _customMemberNames;
        private protected HashSet<string> CustomMemberNames => _customMemberNames ??= new HashSet<string>(
            GetCustomMemberNames(),
            StringComparer.OrdinalIgnoreCase);

        private IEnumerable<string> GetCustomMemberNames()
        {
            if (CustomCodeView is null)
            {
                return [];
            }

            var members = HasBackingFields
                ? CustomCodeView.Properties.Select(p => p.Name)
                : CustomCodeView.Fields.Select(f => f.Name);
            return members.Concat(CustomCodeView.Methods.Where(method => method.Signature.ExplicitInterface is null)
                .Select(method => method.Signature.Name));
        }

        private protected string GetBackCompatibleName(
            string generatedName,
            IReadOnlyList<string> generatedNames,
            IReadOnlyList<string> lastContractNames,
            bool isExactName)
        {
            if (isExactName)
            {
                return generatedName;
            }

            if (lastContractNames.Count == 0)
            {
                return generatedName;
            }

            if (lastContractNames.Contains(generatedName, StringComparer.Ordinal) ||
                (lastContractNames.Contains(generatedName, StringComparer.OrdinalIgnoreCase) &&
                 IsCustomizedValueName(generatedName)))
            {
                return generatedName;
            }

            var normalizedName = RemoveUnderscores(generatedName);
            // A normalized match ignores underscores and casing. Preserve the last-contract name only
            // when exactly one current member and one last-contract member have the same normalized name;
            // multiple matches are ambiguous. Only two matches are needed to distinguish those cases.
            var matchingCurrentNames = generatedNames
                .Where(n => RemoveUnderscores(n).Equals(normalizedName, StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToArray();
            var matchingLastContractNames = lastContractNames
                .Where(n => RemoveUnderscores(n).Equals(normalizedName, StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToArray();

            var backCompatName = matchingCurrentNames.Length == 1 && matchingLastContractNames.Length == 1
                ? matchingLastContractNames[0]
                : generatedName;

            // If restoring the underscore-preserved name would collide with a member that already
            // exists in custom code, keep the generated name so the custom member is preserved
            // rather than duplicated or removed.
            if (!backCompatName.Equals(generatedName, StringComparison.Ordinal)
                && (CustomMemberNames.Contains(backCompatName) ||
                    HasBackingFields && CustomMemberNames.Contains(backCompatName + "Value")))
            {
                return generatedName;
            }

            return backCompatName;
        }

        private protected string[] GetGeneratedValueNames(
            IReadOnlyList<InputEnumTypeValue> inputValues,
            IReadOnlyList<string> lastContractNames)
        {
            var previousNames = inputValues.Select(v => GetGeneratedValueName(v, lastContractNames)).ToArray();
            var normalizedNames = new string[previousNames.Length];
            for (int i = 0; i < previousNames.Length; i++)
            {
                var name = previousNames[i];
                if (inputValues[i].IsExactName || IsCustomizedValueName(name))
                {
                    normalizedNames[i] = name;
                    continue;
                }

                var normalizedName = MethodSignatureHelper.IsPublicApi(DeclarationModifiers)
                    ? name.NormalizeCSharpAcronyms()
                    : name.NormalizeLegacyCSharpAcronyms();
                var legacyName = name.NormalizeLegacyCSharpAcronyms();
                if (IsCustomizedValueName(legacyName))
                {
                    normalizedNames[i] = legacyName;
                    continue;
                }
                normalizedNames[i] = lastContractNames.Contains(name, StringComparer.Ordinal) && !IsCustomizedValueName(normalizedName)
                    ? name
                    : lastContractNames.Contains(legacyName, StringComparer.Ordinal) && !IsCustomizedValueName(normalizedName)
                    ? legacyName
                    : normalizedName;
            }
            var projectedNames = normalizedNames.ToArray();
            var nameComparer = this is FixedEnumProvider && lastContractNames.Count > 0
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal;
            for (int i = 0; i < normalizedNames.Length; i++)
            {
                if (projectedNames[i] == previousNames[i])
                {
                    continue;
                }
                if (!HasConflict(projectedNames[i]))
                {
                    continue;
                }
                var candidate = previousNames[i].NormalizeLegacyCSharpAcronyms();
                if (HasConflict(candidate))
                {
                    candidate = previousNames[i];
                }
                for (int suffix = 1; HasConflict(candidate); suffix++)
                {
                    candidate = $"{previousNames[i]}{suffix}";
                }
                normalizedNames[i] = candidate;

                bool HasConflict(string name)
                {
                    if (name == Name || HasBackingFields && name + "Value" == Name ||
                        IsClaimedByCustomMember(name, previousNames[i], previousNames))
                    {
                        return true;
                    }
                    for (int j = 0; j < projectedNames.Length; j++)
                    {
                        if (i != j && (Matches(previousNames[j]) || Matches(projectedNames[j]) || Matches(normalizedNames[j])))
                        {
                            return true;
                        }
                    }
                    return false;

                    bool Matches(string otherName) => nameComparer.Equals(name, otherName) ||
                        HasBackingFields && (nameComparer.Equals(name + "Value", otherName) || nameComparer.Equals(name, otherName + "Value"));
                }
            }
            return normalizedNames;
        }

        private bool IsClaimedByCustomMember(string projectedName, string originalName, IReadOnlyList<string> memberNames)
        {
            return CustomCodeView?.Methods.Any(method => method.Signature.ExplicitInterface is null &&
                (method.Signature.Name == projectedName || HasBackingFields && method.Signature.Name == projectedName + "Value")) == true ||
                CustomCodeView?.Properties.Any(property => IsClaimed(property.Name, property.OriginalName) ||
                    HasBackingFields && property.ExplicitInterface is null && property.Name == projectedName + "Value") == true ||
                CustomCodeView?.Fields.Any(field => IsClaimed(field.Name, field.OriginalName)) == true;

            bool IsClaimed(string name, string? target)
            {
                if (target is null)
                {
                    return false;
                }
                if (name == projectedName)
                {
                    return target != originalName && target != projectedName && TargetsOtherMember(target);
                }
                return HasBackingFields && name == projectedName + "Value" &&
                    target != originalName + "Value" && target != projectedName + "Value" && TargetsOtherMember(target);
            }

            bool TargetsOtherMember(string target) => memberNames.Any(member => member != originalName &&
                (target == member || target == member.NormalizeCSharpAcronyms() || target == member.NormalizeLegacyCSharpAcronyms() ||
                    HasBackingFields && (target == member + "Value" || target == member.NormalizeCSharpAcronyms() + "Value" ||
                        target == member.NormalizeLegacyCSharpAcronyms() + "Value")));
        }

        private protected virtual bool IsCustomizedValueName(string name) =>
            GetMemberSuppressionAttributes().Any(a => a.ConstructorArguments.Length > 0 &&
                a.ConstructorArguments[0].Value is string suppressedName && suppressedName == name);

        private static string GetGeneratedValueName(
            InputEnumTypeValue inputValue,
            IReadOnlyList<string> lastContractNames)
        {
            var generatedName = inputValue.IsExactName ? inputValue.Name : inputValue.Name.ToIdentifierName();
            if (inputValue.IsExactName)
            {
                return generatedName;
            }

            var normalizedName = generatedName.NormalizeCSharpUrlSuffix();
            return normalizedName == generatedName ||
                lastContractNames.Contains(generatedName, StringComparer.Ordinal)
                    ? generatedName
                    : normalizedName;
        }

        protected override bool GetIsEnum() => true;
        protected override CSharpType BuildEnumUnderlyingType() => CodeModelGenerator.Instance.TypeFactory.CreateCSharpType(InputEnum.ValueType) ?? throw new InvalidOperationException($"Failed to create CSharpType for {InputEnum.ValueType}");
    }
}
