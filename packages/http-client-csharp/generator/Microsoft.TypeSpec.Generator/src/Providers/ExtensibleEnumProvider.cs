// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Utilities;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Providers
{
    public class ExtensibleEnumProvider : EnumProvider
    {
        private readonly IReadOnlyList<InputEnumTypeValue> _allowedValues;
        private readonly TypeSignatureModifiers _modifiers;
        private readonly InputEnumType _inputType;
        internal ExtensibleEnumProvider(InputEnumType input, TypeProvider? declaringType) : base(input)
        {
            _inputType = input;
            _allowedValues = input.Values;
            // extensible enums are implemented as readonly structs
            _modifiers = TypeSignatureModifiers.Partial | TypeSignatureModifiers.ReadOnly | TypeSignatureModifiers.Struct;

            if (input.Access == "internal")
            {
                _modifiers |= TypeSignatureModifiers.Internal;
            }

            _valueField = new FieldProvider(FieldModifiers.Private | FieldModifiers.ReadOnly, EnumUnderlyingType, "_value", this);
            _declaringType = declaringType;
            ExtensibleEnumView = this;
        }

        private readonly FieldProvider _valueField;

        private protected override bool IsCustomizedValueName(string name)
        {
            var fieldName = name + "Value";
            return base.IsCustomizedValueName(name) || base.IsCustomizedValueName(fieldName) ||
                CustomCodeView?.Properties.Any(p => p.Name == name || p.OriginalName == name) == true ||
                CustomCodeView?.Fields.Any(f => f.Name == fieldName || f.OriginalName == fieldName) == true;
        }

        protected override TypeProvider? BuildDeclaringTypeProvider() => _declaringType;
        private readonly TypeProvider? _declaringType;

        protected override TypeSignatureModifiers BuildDeclarationModifiers() => _modifiers;

        protected override IReadOnlyList<EnumTypeMember> BuildEnumValues()
        {
            var lastContract = LastContractView;
            // A plugin can project extensible input as a fixed enum; the contract's shape owns the published names.
            var lastContractNames = lastContract?.IsEnum == true
                ? lastContract.Fields.Where(field => field.Modifiers.HasFlag(FieldModifiers.Public | FieldModifiers.Static | FieldModifiers.Const))
                    .Select(field => field.Name).ToArray()
                : lastContract?.Properties.Select(property => property.Name).ToArray() ?? [];
            var generatedNames = GetGeneratedValueNames(_allowedValues, lastContractNames);
            var values = new EnumTypeMember[_allowedValues.Count];
            var reservedNames = GetReservedBackingFieldNames(generatedNames, lastContractNames);

            for (int i = 0; i < _allowedValues.Count; i++)
            {
                var inputValue = _allowedValues[i];
                // build the field
                var modifiers = FieldModifiers.Private | FieldModifiers.Const;
                // the fields for extensible enums are private and const, storing the underlying values, therefore we need to append the word `Value` to the name
                var valueName = GetBackCompatibleName(generatedNames[i], generatedNames, lastContractNames, inputValue.IsExactName);
                var name = $"{valueName}Value";
                if (name == Name)
                {
                    var originalName = name;
                    int suffix = 1;
                    do
                    {
                        name = $"{originalName}{suffix++}";
                    } while (reservedNames.Contains(name));
                }
                reservedNames.Add(name);
                // for initializationValue, if the enum is extensible, we always need it
                var initializationValue = Literal(inputValue.Value);
                var field = new FieldProvider(
                    modifiers,
                    EnumUnderlyingType,
                    name,
                    this,
                    DocHelpers.GetFormattableDescription(inputValue.Summary, inputValue.Doc),
                    initializationValue);

                values[i] = new EnumTypeMember(valueName, field, inputValue.Value) { Experimental = inputValue.Experimental };
            }

            return values;
        }

        private HashSet<string> GetReservedBackingFieldNames(IReadOnlyList<string> generatedNames, IReadOnlyList<string> lastContractNames)
        {
            var names = new HashSet<string>(generatedNames, StringComparer.Ordinal) { Name };
            names.UnionWith(lastContractNames);
            foreach (var name in generatedNames)
            {
                names.Add(name + "Value");
            }
            if (CustomCodeView is { } custom)
            {
                names.UnionWith(custom.Properties.Select(property => property.Name));
                names.UnionWith(custom.Fields.Select(field => field.Name));
                names.UnionWith(custom.Methods.Where(method => method.Signature.ExplicitInterface is null)
                    .Select(method => method.Signature.Name));
            }
            return names;
        }

        protected internal override CSharpType[] BuildImplements()
            => [new CSharpType(typeof(IEquatable<>), Type)]; // extensible enums implement IEquatable<Self>

        protected internal override FieldProvider[] BuildFields()
            => [_valueField, .. EnumValues.Select(v => v.Field)];

        protected internal override PropertyProvider[] BuildProperties()
        {
            var properties = new PropertyProvider[EnumValues.Count];

            var index = 0;
            foreach (var enumValue in EnumValues)
            {
                var name = enumValue.Name;
                var field = enumValue.Field;
                properties[index++] = new PropertyProvider(
                    description: field.Description,
                    modifiers: MethodSignatureModifiers.Public | MethodSignatureModifiers.Static,
                    type: Type,
                    name: name,
                    body: new AutoPropertyBody(false, InitializationExpression: New.Instance(Type, field)),
                    this,
                    attributes: ExperimentalApiHelpers.BuildAttributes(enumValue.Experimental),
                    suppressions: ExperimentalApiHelpers.GetDependencySuppressions(enumValue.Experimental));
            }

            return properties;
        }

        protected internal override ConstructorProvider[] BuildConstructors()
        {
            var valueParameter = new ParameterProvider("value", $"The value.", EnumUnderlyingType)
            {
                Validation = EnumUnderlyingType.IsValueType ? ParameterValidationType.None : ParameterValidationType.AssertNotNull
            };
            var signature = new ConstructorSignature(
                type: Type,
                description: $"Initializes a new instance of {Type:C}.",
                modifiers: MethodSignatureModifiers.Public,
                parameters: [valueParameter]);

            var valueField = (ValueExpression)_valueField;
            var body = new MethodBodyStatement[]
            {
                valueField.Assign(valueParameter).Terminate()
            };

            return [new ConstructorProvider(signature, body, this)];
        }

        protected internal override MethodProvider[] BuildMethods()
        {
            var methods = new List<MethodProvider>();

            var leftParameter = new ParameterProvider("left", $"The left value to compare.", Type);
            var rightParameter = new ParameterProvider("right", $"The right value to compare.", Type);
            var left = (ValueExpression)leftParameter;
            var right = (ValueExpression)rightParameter;
            var equalitySignature = new MethodSignature(
                Name: "==",
                Description: $"Determines if two {Type:C} values are the same.",
                Modifiers: MethodSignatureModifiers.Public | MethodSignatureModifiers.Static | MethodSignatureModifiers.Operator,
                ReturnType: typeof(bool),
                ReturnDescription: null,
                Parameters: [leftParameter, rightParameter]);

            methods.Add(new(equalitySignature, left.InvokeEquals(right), this));

            var inequalitySignature = new MethodSignature(
                Name: "!=",
                Description: $"Determines if two {Type:C} values are not the same.",
                Modifiers: MethodSignatureModifiers.Public | MethodSignatureModifiers.Static | MethodSignatureModifiers.Operator,
                ReturnType: typeof(bool),
                ReturnDescription: null,
                Parameters: [leftParameter, rightParameter]);

            methods.Add(new(inequalitySignature, Not(left.InvokeEquals(right)), this));

            var valueParameter = new ParameterProvider("value", $"The value.", EnumUnderlyingType);
            var castSignature = new MethodSignature(
                Name: string.Empty,
                Description: $"Converts a string to a {Type:C}",
                Modifiers: MethodSignatureModifiers.Public | MethodSignatureModifiers.Static | MethodSignatureModifiers.Implicit | MethodSignatureModifiers.Operator,
                ReturnType: Type,
                ReturnDescription: null,
                Parameters: [valueParameter]);

            methods.Add(new(castSignature, New.Instance(Type, valueParameter), this));

            // Add nullable implicit operator for string extensible enums
            if (IsStringValueType)
            {
                var nullableValueParameter = new ParameterProvider("value", $"The value.", EnumUnderlyingType);
                var nullableCastSignature = new MethodSignature(
                    Name: string.Empty,
                    Description: $"Converts a string to a {Type:C}",
                    Modifiers: MethodSignatureModifiers.Public | MethodSignatureModifiers.Static | MethodSignatureModifiers.Implicit | MethodSignatureModifiers.Operator,
                    ReturnType: Type.WithNullable(true),
                    ReturnDescription: null,
                    Parameters: [nullableValueParameter]);

                // Create method body: if (value == null) return null; return new MyEnum(value);
                var nullCheck = new TernaryConditionalExpression(
                    nullableValueParameter.As<bool>().Equal(Null),
                    Null.CastTo(Type.WithNullable(true)),
                    New.Instance(Type, nullableValueParameter));

                methods.Add(new(nullableCastSignature, nullCheck, this));
            }

            var objParameter = new ParameterProvider("obj", $"The object to compare.", typeof(object));
            var equalsSignature = new MethodSignature(
                Name: nameof(object.Equals),
                Description: FormattableStringHelpers.Empty,
                Modifiers: MethodSignatureModifiers.Public | MethodSignatureModifiers.Override,
                ReturnType: typeof(bool),
                ReturnDescription: null,
                Parameters: [objParameter],
                Attributes: [new AttributeStatement(typeof(EditorBrowsableAttribute), FrameworkEnumValue(EditorBrowsableState.Never))]);

            // writes the method:
            // public override bool Equals(object obj) => obj is EnumType other && Equals(other);
            methods.Add(new(
                equalsSignature,
                objParameter
                    .Is(new DeclarationExpression(Type, "other", out var other))
                    .And(This.Invoke(nameof(Equals), [other])),
                this,
                XmlDocProvider.InheritDocs));

            var otherParameter = new ParameterProvider("other", $"The instance to compare.", Type);
            equalsSignature = new MethodSignature(
                Name: nameof(object.Equals),
                Description: FormattableStringHelpers.Empty,
                ReturnType: typeof(bool),
                ReturnDescription: null,
                Modifiers: MethodSignatureModifiers.Public,
                Parameters: [otherParameter],
                Attributes: Array.Empty<AttributeStatement>());

            // writes the method:
            // public bool Equals(EnumType other) => string.Equals(_value, other._value, StringComparison.InvariantCultureIgnoreCase);
            // or
            // public bool Equals(EnumType other) => int/float.Equals(_value, other._value);
            var valueField = new VariableExpression(EnumUnderlyingType.WithNullable(!EnumUnderlyingType.IsValueType), _valueField.Declaration);
            var otherValue = ((ValueExpression)otherParameter).Property(_valueField.Name);
            var equalsExpressionBody = IsStringValueType
                            ? Static(EnumUnderlyingType).Invoke(nameof(object.Equals), [valueField, otherValue, FrameworkEnumValue(StringComparison.InvariantCultureIgnoreCase)])
                            : Static(EnumUnderlyingType).Invoke(nameof(object.Equals), [valueField, otherValue]);
            methods.Add(new(equalsSignature, equalsExpressionBody, this, XmlDocProvider.InheritDocs));

            var getHashCodeSignature = new MethodSignature(
                Name: nameof(object.GetHashCode),
                Description: FormattableStringHelpers.Empty,
                Modifiers: MethodSignatureModifiers.Public | MethodSignatureModifiers.Override,
                ReturnType: typeof(int),
                ReturnDescription: null,
                Parameters: Array.Empty<ParameterProvider>(),
                Attributes: [new AttributeStatement(typeof(EditorBrowsableAttribute), FrameworkEnumValue(EditorBrowsableState.Never))]);

            // writes the method:
            // for string
            // public override int GetHashCode() => StringComparer.InvariantCultureIgnoreCase.GetHashCode(_value);
            // for others
            // public override int GetHashCode() => _value.GetHashCode();
            var getHashCodeExpressionBody = IsStringValueType
                            ? new TernaryConditionalExpression(
                                valueField.As<bool>().NotEqual(Null),
                                Static<StringComparer>().Property(nameof(StringComparer.InvariantCultureIgnoreCase)).Invoke(nameof(StringComparer.GetHashCode), valueField),
                                Int(0))
                            : valueField.InvokeGetHashCode();
            methods.Add(new(getHashCodeSignature, getHashCodeExpressionBody, this, XmlDocProvider.InheritDocs));

            var toStringSignature = new MethodSignature(
                Name: nameof(object.ToString),
                Description: FormattableStringHelpers.Empty,
                Modifiers: MethodSignatureModifiers.Public | MethodSignatureModifiers.Override,
                ReturnType: typeof(string),
                ReturnDescription: null,
                Parameters: Array.Empty<ParameterProvider>());

            // writes the method:
            // for string
            // public override string ToString() => _value;
            // for others
            // public override string ToString() => _value.ToString(CultureInfo.InvariantCulture);
            ValueExpression toStringExpressionBody = IsStringValueType
                            ? valueField
                            : valueField.Invoke(nameof(object.ToString), new MemberExpression(typeof(CultureInfo), nameof(CultureInfo.InvariantCulture)));
            methods.Add(new(toStringSignature, toStringExpressionBody, this, XmlDocProvider.InheritDocs));

            return methods.ToArray();
        }
        protected override TypeProvider[] BuildSerializationProviders()
        {
            return CodeModelGenerator.Instance.TypeFactory.CreateSerializations(_inputType, this).ToArray();
        }
        protected override bool GetIsEnum() => true;

        protected internal override IReadOnlyList<EnumTypeMember>? BuildEnumValuesForBackCompatibility(IReadOnlyList<EnumTypeMember> currentValues)
        {
            var lastContractProperties = LastContractView?.Properties
                .Where(p => MethodSignatureHelper.IsPublicApi(p.Modifiers, p.Attributes));

            if (lastContractProperties == null || !lastContractProperties.Any())
            {
                return null;
            }

            var currentNames = new HashSet<string>(currentValues.Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
            var lastContractValueFields = new Dictionary<string, FieldProvider>(StringComparer.Ordinal);
            foreach (var field in LastContractView!.Fields)
            {
                lastContractValueFields.TryAdd(field.Name, field);
            }

            List<EnumTypeMember>? restoredMembers = null;
            foreach (var property in lastContractProperties)
            {
                // Members that still exist in the current spec or are provided by custom code are left untouched.
                if (currentNames.Contains(property.Name) || CustomMemberNames.Contains(property.Name))
                {
                    continue;
                }

                // Honor an intentional removal recorded in the ApiCompat baseline.
                if (CodeModelGenerator.Instance.SourceInputModel?.ApiCompatBaseline.IsMemberSuppressed(Type.FullyQualifiedName, property.Name, 0) == true)
                {
                    CodeModelGenerator.Instance.Emitter.Debug(
                        $"Skipping re-add of enum member '{Name}.{property.Name}'; the removal is accepted in the ApiCompat baseline.",
                        BackCompatibilityChangeCategory.BaselineAcceptedRemovalSkipped);
                    continue;
                }

                if (TryResurrectRemovedMember(property, lastContractValueFields, out var resurrectedMember))
                {
                    (restoredMembers ??= []).Add(resurrectedMember);
                    CodeModelGenerator.Instance.Emitter.Debug(
                        $"Re-added enum member '{property.Name}' to enum '{Name}' to preserve a member from the last contract.",
                        BackCompatibilityChangeCategory.EnumMemberAddedFromLastContract);
                }
            }

            if (restoredMembers == null)
            {
                return null;
            }

            // Preserve the current spec order and append the restored members at the end.
            return [.. currentValues, .. restoredMembers];
        }

        private bool TryResurrectRemovedMember(
            PropertyProvider lastContractProperty,
            IReadOnlyDictionary<string, FieldProvider> lastContractValueFields,
            [NotNullWhen(true)] out EnumTypeMember? member)
        {
            member = null;

            // The wire value lives in the private const `<Member>Value` field.
            var valueFieldName = $"{lastContractProperty.Name}Value";
            if (!lastContractValueFields.TryGetValue(valueFieldName, out var valueField)
                || valueField.InitializationValue is not LiteralExpression { Literal: { } literalValue })
            {
                return false;
            }

            var field = new FieldProvider(
                FieldModifiers.Private | FieldModifiers.Const,
                EnumUnderlyingType,
                valueFieldName,
                this,
                initializationValue: Literal(literalValue));
            member = new EnumTypeMember(lastContractProperty.Name, field, literalValue);
            return true;
        }
    }
}
