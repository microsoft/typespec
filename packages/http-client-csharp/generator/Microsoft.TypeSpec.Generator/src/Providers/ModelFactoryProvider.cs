// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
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
    public partial class ModelFactoryProvider : TypeProvider
    {
        private const string ModelFactorySuffix = "ModelFactory";
        private const string AdditionalBinaryDataParameterName = "additionalBinaryDataProperties";
        private const string JsonPatchParameterName = "patch";

        private readonly IEnumerable<InputModelType> _models;

        protected internal ModelFactoryProvider(IEnumerable<InputModelType> models)
        {
            _models = models;
        }

        internal bool PreserveLeadingMethodSeparator { get; set; }

        protected override string BuildName() => string.Concat(CodeModelGenerator.Instance.TypeFactory.ServiceName, ModelFactorySuffix);

        protected override string BuildRelativeFilePath() => Path.Combine("src", "Generated", $"{Name}.cs");

        protected override TypeSignatureModifiers BuildDeclarationModifiers()
            => TypeSignatureModifiers.Static | TypeSignatureModifiers.Partial | TypeSignatureModifiers.Class;

        protected override string BuildNamespace() => CodeModelGenerator.Instance.TypeFactory.GetCleanNameSpace(CodeModelGenerator.Instance.InputLibrary.InputNamespace.Name);

        protected override XmlDocProvider BuildXmlDocs()
        {
            var docs = new XmlDocProvider(new XmlDocSummaryStatement(
                [$"A factory class for creating instances of the models for mocking."]));

            return docs;
        }

        protected internal override MethodProvider[] BuildMethods()
        {
            var methods = new List<MethodProvider>(_models.Count());
            foreach (var model in _models)
            {
                var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(model);

                if (modelProvider is null)
                {
                    continue;
                }

                var typeToInstantiate = GetModelToInstantiateForFactoryMethod(modelProvider);
                if (typeToInstantiate is null)
                {
                    continue;
                }

                var (_, fullConstructor) = GetBinaryDataParamAndFullCtorForFactoryMethod(modelProvider);
                var signature = new MethodSignature(
                    modelProvider.Name,
                    null,
                    MethodSignatureModifiers.Static | MethodSignatureModifiers.Public,
                    modelProvider.Type,
                    $"A new {modelProvider.Type:C} instance for mocking.",
                    GetParameters(modelProvider, fullConstructor),
                    Attributes: ExperimentalApiHelpers.BuildAttributes(model.Experimental));

                var parameters = new List<XmlDocParamStatement>(signature.Parameters.Count);
                foreach (var param in signature.Parameters)
                {
                    parameters.Add(new XmlDocParamStatement(param));
                }

                var docs = new XmlDocProvider(
                    UsesLegacyFlattenFactory(fullConstructor) ? null : modelProvider.XmlDocs.Summary,
                    parameters,
                    returns: new XmlDocReturnsStatement($"A new {modelProvider.Type:C} instance for mocking."));

                MethodBodyStatement statements = ConstructMethodBody(signature, typeToInstantiate,
                    UsesLegacyFlattenFactory(fullConstructor) ? GetHistoricalFactoryParameterTypes(signature) : null);

                methods.Add(new MethodProvider(signature, statements, this, docs,
                    suppressions: ExperimentalApiHelpers.MergeSuppressions(
                        ExperimentalApiHelpers.GetReferenceSuppressions(model),
                        ExperimentalApiHelpers.GetReferenceSuppressions(model.AdditionalProperties),
                        model.Properties.SelectMany(property => ExperimentalApiHelpers.GetReferenceSuppressions(property.Type)))));
            }

            return [.. methods];
        }

        protected internal sealed override IReadOnlyList<MethodProvider> BuildMethodsForBackCompatibility(IEnumerable<MethodProvider> originalMethods)
        {
            if (LastContractView?.Methods == null || LastContractView.Methods.Count == 0)
            {
                return [.. originalMethods];
            }

            IReadOnlyList<MethodProvider> customFactoryMethods = CustomCodeView?.Methods ?? [];
            List<MethodProvider> factoryMethods = [.. originalMethods];

            // Preserve the original parameter names on current factory methods when the only
            // change between the previous and current contract is a parameter rename. This
            // avoids source-breaking changes for callers using named arguments (e.g. when a
            // property is renamed via @@clientName, spec rename, or naming-rule change).
            BackCompatHelper.RestorePreviousParameterNames(this, factoryMethods);

            var allFactoryMethods = factoryMethods
               .Concat(customFactoryMethods)
               .ToList();

            var previousPublicSignatures = LastContractView.Methods
                .Where(method => MethodSignatureHelper.IsPublicApi(method.Signature))
                .Select(method => method.Signature)
                .ToList();
            RestorePublishedParameterDefaults(factoryMethods, customFactoryMethods, previousPublicSignatures);

            var flattenedContracts = RestoreFlattenedFactoryContracts(factoryMethods, customFactoryMethods);
            allFactoryMethods = factoryMethods.Concat(customFactoryMethods).ToList();

            // Classify published methods after restoring their defaults.
            var compatiblePreviousMethods = new List<MethodProvider>();
            List<MethodSignature> preservedPreviousSignatures = [];

            foreach (var previousMethod in LastContractView.Methods)
            {
                if (flattenedContracts.Contains(previousMethod))
                {
                    preservedPreviousSignatures.Add(previousMethod.Signature);
                    continue;
                }
                if (!MethodSignatureHelper.IsPublicApi(previousMethod.Signature))
                {
                    continue;
                }

                var matchingCurrentMethod = allFactoryMethods.FirstOrDefault(m =>
                    MethodSignature.MethodSignatureComparer.Equals(m.Signature, previousMethod.Signature));
                if (matchingCurrentMethod is not null)
                {
                    bool isGeneratedMethod = factoryMethods.Any(method => ReferenceEquals(method, matchingCurrentMethod));
                    // Required hidden shims preserve binary signatures, not omitted-argument calls.
                    if (isGeneratedMethod && IsRequiredHiddenCompatibilityMethod(matchingCurrentMethod.Signature))
                    {
                        continue;
                    }

                    if (GetMinimumArgumentCount(matchingCurrentMethod.Signature) == GetMinimumArgumentCount(previousMethod.Signature))
                    {
                        preservedPreviousSignatures.Add(previousMethod.Signature);
                    }

                    continue;
                }

                // If the removal of this factory method has already been accepted in the ApiCompat
                // baseline, honor that decision and do not resurrect a compatibility shim for it.
                if (BackCompatHelper.IsMethodRemovalAcceptedInBaseline(this, previousMethod.Signature))
                {
                    continue;
                }

                var unavailableTypes = GetUnavailableSignatureTypes(previousMethod.Signature);
                if (unavailableTypes.Count > 0)
                {
                    CodeModelGenerator.Instance.Emitter.ReportDiagnostic(
                        DiagnosticCodes.UnavailableBackcompatType,
                        $"Skipped backward compatible model factory method '{previousMethod.Signature.FullMethodName}' because its signature references unavailable type(s): {string.Join(", ", unavailableTypes)}.");
                    continue;
                }

                compatiblePreviousMethods.Add(previousMethod);
                preservedPreviousSignatures.Add(previousMethod.Signature);
            }

            // Required custom methods do not need omitted arguments to be disambiguated. A custom
            // method that increased its published minimum must also leave those calls to the factory.
            var constrainingCustomSignatures = customFactoryMethods
                .Select(method => method.Signature)
                .Where(HasOptionalParameters)
                .Where(current => !previousPublicSignatures.Any(previous =>
                    MethodSignature.MethodSignatureComparer.Equals(previous, current)
                    && GetMinimumArgumentCount(current) > GetMinimumArgumentCount(previous)))
                .ToList();

            // Constrain only new factories. Published custom signatures remain in the preserved
            // set for visible reorder replacements, but use the current custom defaults here.
            foreach (var currentMethod in factoryMethods)
            {
                if (previousPublicSignatures.Any(previous =>
                    MethodSignature.MethodSignatureComparer.Equals(previous, currentMethod.Signature)))
                {
                    continue;
                }

                // Exclude signatures served by this factory or restored below as compatibility
                // methods: hidden shims require all arguments; reorder replacements take its place.
                var competingSignatures = preservedPreviousSignatures
                    .Where(signature => !compatiblePreviousMethods.Any(method =>
                        ReferenceEquals(method.Signature, signature)))
                    .Where(signature => !MethodSignatureHelper.HaveSameParametersInSameOrder(
                        currentMethod.Signature,
                        signature) || IsLegacyFlattenedFactoryMethod(currentMethod.Signature) &&
                            currentMethod.Signature.Parameters.Zip(signature.Parameters).Any(pair =>
                                !HaveSameEmittedFactoryType(pair.First.Type, pair.Second.Type)) &&
                            MethodSignatureHelper.AreAmbiguous(currentMethod.Signature, signature))
                    .Where(signature => !customFactoryMethods.Any(method =>
                        MethodSignature.MethodSignatureComparer.Equals(signature, method.Signature)))
                    .Concat(constrainingCustomSignatures)
                    .Where(signature =>
                        signature.Name == currentMethod.Signature.Name
                        && !MethodSignature.MethodSignatureComparer.Equals(signature, currentMethod.Signature))
                    .ToList();
                MethodSignatureHelper.RequireMinimumParameterPrefix(
                    currentMethod.Signature,
                    competingSignatures,
                    preservePublishedMinimumArgumentCount: false);
            }

            foreach (var previousMethod in compatiblePreviousMethods)
            {
                List<MethodSignature> currentOverloads = [];
                bool foundCompatibleOverload = false;
                var currentOverloadSignatures = GetCurrentOverloadSignatures(
                    allFactoryMethods,
                    previousMethod.Signature.Name);

                // Attempt to find an updated method in the current contract to call
                foreach (var currentMethodSignature in currentOverloadSignatures)
                {
                    if (MethodSignatureHelper.HaveSameParametersInSameOrder(currentMethodSignature, previousMethod.Signature) &&
                        currentMethodSignature.Parameters.Zip(previousMethod.Signature.Parameters).All(pair =>
                            HaveSameEmittedFactoryType(pair.First.Type, pair.Second.Type, ignoreRootNullable: true) &&
                            pair.First.IsRef == pair.Second.IsRef && pair.First.IsOut == pair.Second.IsOut && pair.First.IsIn == pair.Second.IsIn))
                    {
                        foundCompatibleOverload = true;
                        break;
                    }

                    if (HasMatchingExactParameterNames(currentMethodSignature, previousMethod.Signature))
                    {
                        CodeModelGenerator.Instance.Emitter.Info(
                            $"Model factory method '{Name}.{previousMethod.Signature.Name}' keeps its exact parameter name(s) instead of the last contract's.",
                            BackCompatibilityChangeCategory.ModelFactoryMethodSkipped);
                        foundCompatibleOverload = true;
                        break;
                    }

                    currentOverloads.Add(currentMethodSignature);
                }

                if (foundCompatibleOverload)
                {
                    continue;
                }

                // Generated overloads were constrained above, so only immutable custom overloads can
                // still force a compatibility signature to change its published optionality. A custom
                // overload that reproduces a preserved published signature is excluded as well: it
                // already coexisted with this signature in the published contract, so the calls that
                // reach both of them were valid before and must keep compiling.
                var compatibilityOverloadSignatures = customFactoryMethods
                    .Select(method => method.Signature)
                    .Where(signature =>
                        signature.Name == previousMethod.Signature.Name
                        && !preservedPreviousSignatures.Any(previous =>
                            MethodSignature.MethodSignatureComparer.Equals(previous, signature)))
                    .ToList();

                foreach (var currentOverload in currentOverloads)
                {
                    // Legacy flattened factories already exposed the current order alongside the
                    // historical order. Retain their primary instead of replacing its signature.
                    if (MethodSignatureHelper.ContainsSameParameters(previousMethod.Signature, currentOverload)
                        && !IsLegacyFlattenedFactoryMethod(currentOverload)
                        && !UsesLegacyFactoryForReturnType(currentOverload)
                        && !previousPublicSignatures.Any(previous =>
                            MethodSignature.MethodSignatureComparer.Equals(previous, currentOverload)))
                    {
                        var factoryMethodToRemove = factoryMethods
                            .FirstOrDefault(m => MethodSignature.MethodSignatureComparer.Equals(m.Signature, currentOverload));
                        if (TryBuildCompatibleMethodForPreviousContract(
                            previousMethod,
                            currentOverload,
                            false,
                            compatibilityOverloadSignatures,
                            out MethodProvider? replacedMethod))
                        {
                            factoryMethods.Add(replacedMethod);

                            if (factoryMethodToRemove != null)
                            {
                                factoryMethods.Remove(factoryMethodToRemove);
                            }

                            CodeModelGenerator.Instance.Emitter.Debug(
                                $"Replaced model factory method '{Name}.{currentOverload.Name}' with previous parameter order from last contract.",
                                BackCompatibilityChangeCategory.ModelFactoryMethodReplaced);
                            foundCompatibleOverload = true;
                            break;
                        }
                    }

                    if (TryBuildCompatibleMethodForPreviousContract(
                        previousMethod,
                        currentOverload,
                        true,
                        compatibilityOverloadSignatures,
                        out var hiddenMethod))
                    {
                        factoryMethods.Add(hiddenMethod);
                        CodeModelGenerator.Instance.Emitter.Debug(
                            $"Added back-compat overload for model factory method '{Name}.{previousMethod.Signature.Name}' delegating to '{currentOverload.Name}'.",
                            BackCompatibilityChangeCategory.ModelFactoryMethodAdded);
                        foundCompatibleOverload = true;
                        break;
                    }
                }

                if (foundCompatibleOverload)
                {
                    continue;
                }

                // If no compatible overload found, try to add the previous method by instantiating the model directly.
                if (TryBuildCompatibleMethodForPreviousContract(
                    previousMethod,
                    null,
                    true,
                    compatibilityOverloadSignatures,
                    out var builtMethod))
                {
                    factoryMethods.Add(builtMethod);
                    CodeModelGenerator.Instance.Emitter.Debug(
                        $"Added back-compat model factory method '{Name}.{previousMethod.Signature.Name}' from last contract.",
                        BackCompatibilityChangeCategory.ModelFactoryMethodAdded);
                }
                else
                {
                    CodeModelGenerator.Instance.Emitter.Info(
                        $"Unable to create a backward compatible model factory method for '{previousMethod.Signature.FullMethodName}'.",
                        BackCompatibilityChangeCategory.ModelFactoryMethodSkipped);
                }
            }
            return [.. factoryMethods];
        }

        private IReadOnlyDictionary<string, CSharpType>? GetHistoricalFactoryParameterTypes(MethodSignature current)
        {
            var matches = LastContractView?.Methods.Where(method => MethodSignatureHelper.IsPublicApi(method.Signature))
                .Select(method => method.Signature)
                .Where(previous => HasSameFactorySignatureIgnoringNullability(previous, current))
                .ToArray();
            return matches is [var match]
                ? match.Parameters.ToDictionary(parameter => parameter.Name, parameter => parameter.Type, StringComparer.Ordinal)
                : null;
        }

        private static bool HasSameFactorySignatureIgnoringNullability(MethodSignature previous, MethodSignature current)
        {
            if (previous.Name != current.Name || previous.Parameters.Count != current.Parameters.Count ||
                previous.ReturnType?.FullyQualifiedName != current.ReturnType?.FullyQualifiedName)
            {
                return false;
            }
            for (var index = 0; index < previous.Parameters.Count; index++)
            {
                var previousParameter = previous.Parameters[index];
                var currentParameter = current.Parameters[index];
                if (previousParameter.Name != currentParameter.Name || previousParameter.IsRef != currentParameter.IsRef ||
                    previousParameter.IsOut != currentParameter.IsOut || previousParameter.IsIn != currentParameter.IsIn ||
                    !previousParameter.Type.WithNullable(false).AreNamesEqual(currentParameter.Type.WithNullable(false)))
                {
                    return false;
                }
            }
            return true;
        }

        private HashSet<MethodProvider> RestoreFlattenedFactoryContracts(List<MethodProvider> methods, IReadOnlyList<MethodProvider> customMethods)
        {
            var handled = new HashSet<MethodProvider>();
            foreach (var group in LastContractView!.Methods.Where(m => MethodSignatureHelper.IsPublicApi(m.Signature)).GroupBy(m => m.Signature.Name))
            {
                // Arbitrary custom overloads and accepted removals remain with the general
                // compatibility policy. This path only rebuilds known upstream wire paths.
                if (customMethods.Any(m => m.Signature.Name == group.Key))
                {
                    continue;
                }
                var candidates = methods.Where(m => m.Signature.Name == group.Key &&
                    m.Signature.Parameters.Any(p => p.Property is FlattenedPropertyProvider)).ToArray();
                if (candidates.Length != 1)
                {
                    continue;
                }
                var primary = candidates[0];
                var previousMethods = group.Where(previous =>
                    !BackCompatHelper.IsMethodRemovalAcceptedInBaseline(this, previous.Signature) &&
                    previous.Signature.Parameters.Count == primary.Signature.Parameters.Count &&
                    previous.Signature.ReturnType?.FullyQualifiedName == primary.Signature.ReturnType?.FullyQualifiedName &&
                    previous.Signature.Parameters.Zip(primary.Signature.Parameters).All(pair =>
                        pair.First.Name == pair.Second.Name && pair.First.IsRef == pair.Second.IsRef &&
                        pair.First.IsOut == pair.Second.IsOut && pair.First.IsIn == pair.Second.IsIn &&
                        HaveSameEmittedFactoryType(pair.First.Type, pair.Second.Type, ignoreRootNullable: true))).ToArray();
                if (previousMethods.Length == 0)
                {
                    continue;
                }
                foreach (var previous in previousMethods)
                {
                    var matching = methods.FirstOrDefault(m => m.Signature.Name == group.Key &&
                        m.Signature.Parameters.Count == previous.Signature.Parameters.Count &&
                        m.Signature.Parameters.Zip(previous.Signature.Parameters).All(pair =>
                            HaveSameEmittedFactoryType(pair.First.Type, pair.Second.Type)));
                    if (matching != null)
                    {
                        handled.Add(previous);
                        continue;
                    }
                    var parameters = primary.Signature.Parameters.Zip(previous.Signature.Parameters).Select(pair =>
                        new ParameterProvider(pair.First.Name, pair.First.Description, pair.First.Type.WithNullable(pair.Second.Type.IsNullable),
                            pair.Second.DefaultValue, pair.First.IsRef, pair.First.IsOut, pair.First.IsIn, pair.First.IsParams,
                            pair.First.Attributes, pair.First.Property, pair.First.Field, pair.First.InitializationValue)).ToArray();
                    var signature = new MethodSignature(primary.Signature.Name, primary.Signature.Description, primary.Signature.Modifiers,
                        primary.Signature.ReturnType, primary.Signature.ReturnDescription, parameters, Attributes: previous.Signature.Attributes);
                    var declaredModel = _models.Select(input => CodeModelGenerator.Instance.TypeFactory.CreateModel(input))
                        .FirstOrDefault(model => model != null && GetModelToInstantiateForPreviousReturnType(model, signature.ReturnType!) != null);
                    var model = declaredModel is null ? null : GetModelToInstantiateForPreviousReturnType(declaredModel, signature.ReturnType!);
                    if (model == null)
                    {
                        continue;
                    }
                    bool primaryWasPublished = previousMethods.Any(p => p.Signature.Parameters.Zip(primary.Signature.Parameters)
                        .All(pair => HaveSameEmittedFactoryType(pair.First.Type, pair.Second.Type)));
                    bool replacesPrimary = !primaryWasPublished && previousMethods.Length == 1 &&
                        primary.Signature.Parameters.Zip(previous.Signature.Parameters).Any(pair =>
                            pair.First.Type.IsValueType && pair.First.Type.IsNullable && !pair.Second.Type.IsNullable);
                    var descriptions = new Dictionary<ParameterProvider, FormattableString>(ReferenceEqualityComparer.Instance);
                    var body = ConstructMethodBody(signature, model, parameterDescriptions: descriptions);
                    var docs = model.UsesLegacyModelFactoryArguments
                        ? BuildHistoricalFactoryDocumentation(signature, declaredModel!, descriptions, omitSummary: replacesPrimary)
                        : previous.XmlDocs;
                    var restored = new MethodProvider(signature, body, this, docs);
                    if (replacesPrimary)
                    {
                        methods[methods.IndexOf(primary)] = restored;
                    }
                    else
                    {
                        methods.Add(restored);
                    }
                    handled.Add(previous);
                }
            }
            return handled;
        }

        // Metadata (framework/generated, enum/struct) cannot create a C# overload.
        // Nullable<T> and nullable value-type generic arguments can; reference
        // annotations cannot. Root lifting is considered only for known paths.
        private static bool HaveSameEmittedFactoryType(CSharpType first, CSharpType second, bool ignoreRootNullable = false) =>
            first.FullyQualifiedName == second.FullyQualifiedName &&
            (ignoreRootNullable || first.IsNullable == second.IsNullable || !first.IsValueType && !second.IsValueType) &&
            first.Arguments.Count == second.Arguments.Count &&
            first.Arguments.Zip(second.Arguments).All(pair => HaveSameEmittedFactoryType(pair.First, pair.Second));

        private static void RestorePublishedParameterDefaults(
            IReadOnlyList<MethodProvider> factoryMethods,
            IReadOnlyList<MethodProvider> customMethods,
            IReadOnlyList<MethodSignature> previousSignatures)
        {
            var matches = new List<(MethodProvider Current, MethodSignature Previous)>();
            var optionalMethods = factoryMethods.Concat(customMethods)
                .Where(method => HasOptionalParameters(method.Signature))
                .ToHashSet();

            foreach (var method in factoryMethods)
            {
                if (IsRequiredHiddenCompatibilityMethod(method.Signature))
                {
                    continue;
                }

                var previous = previousSignatures.FirstOrDefault(signature =>
                    MethodSignature.MethodSignatureComparer.Equals(signature, method.Signature));
                if (previous is null)
                {
                    continue;
                }

                matches.Add((method, previous));
                if (HasOptionalParameters(previous))
                {
                    optionalMethods.Add(method);
                }
            }

            // Visitors can share parameter objects with the previous contract. Plan every change
            // before applying any, so neither shared objects nor declaration order affect decisions.
            var defaults = new List<(ParameterProvider Parameter, ValueExpression? Value)>();
            foreach (var (current, previous) in matches)
            {
                bool hasOptionalCompetitor = optionalMethods.Any(method =>
                    !ReferenceEquals(method, current) && method.Signature.Name == current.Signature.Name);
                for (int i = 0; i < previous.Parameters.Count; i++)
                {
                    var parameter = current.Signature.Parameters[i];
                    var value = parameter.DefaultValue;
                    if (previous.Parameters[i].DefaultValue is not null)
                    {
                        value ??= Default;
                    }
                    else if (hasOptionalCompetitor)
                    {
                        value = null;
                    }
                    defaults.Add((parameter, value));
                }
            }

            foreach (var (parameter, value) in defaults)
            {
                parameter.DefaultValue = value;
            }
        }

        private static int GetMinimumArgumentCount(MethodSignature signature)
            => signature.Parameters.TakeWhile(parameter => parameter.DefaultValue is null && !parameter.IsParams).Count();

        private static bool HasOptionalParameters(MethodSignature signature)
            => signature.Parameters.Any(parameter => parameter.DefaultValue is not null || parameter.IsParams);

        private static bool IsRequiredHiddenCompatibilityMethod(MethodSignature signature)
        {
            if (HasOptionalParameters(signature))
            {
                return false;
            }

            return signature.Attributes.Any(IsEditorBrowsableNeverAttribute);
        }

        private static bool IsEditorBrowsableNeverAttribute(AttributeStatement attribute)
        {
            if (!attribute.Type.Equals(typeof(EditorBrowsableAttribute)) || attribute.Arguments.Count != 1)
            {
                return false;
            }

            return IsEditorBrowsableNeverState(attribute.Arguments[0]);
        }

        private static bool IsEditorBrowsableNeverState(ValueExpression expression)
        {
            if (expression is ScopedApi scoped)
            {
                expression = scoped.Original;
            }

            return expression switch
            {
                MemberExpression { Inner: TypeReferenceExpression { Type: { } type }, MemberName: nameof(EditorBrowsableState.Never) }
                    => type.Equals(typeof(EditorBrowsableState)),
                LiteralExpression { Literal: int state } => state == (int)EditorBrowsableState.Never,
                LiteralExpression { Literal: EditorBrowsableState state } => state == EditorBrowsableState.Never,
                _ => false,
            };
        }

        private IReadOnlyList<MethodSignature> GetCurrentOverloadSignatures(
            IEnumerable<MethodProvider> methods,
            string methodName)
        {
            return methods
                .Where(m => m.Signature.Name == methodName)
                .Select(m => m.Signature)
                .ToList();
        }

        private static bool HasMatchingExactParameterNames(MethodSignature current, MethodSignature previous)
        {
            if (!MethodSignature.MethodSignatureComparer.Equals(current, previous))
            {
                return false;
            }

            for (int i = 0; i < current.Parameters.Count; i++)
            {
                if (!current.Parameters[i].IsExactName &&
                    current.Parameters[i].Name != previous.Parameters[i].Name)
                {
                    return false;
                }
            }

            return true;
        }

        internal static IReadOnlyList<string> GetUnavailableSignatureTypes(MethodSignature signature)
        {
            if (signature.ReturnType is null && signature.Parameters.Count == 0)
            {
                return [];
            }

            var types = signature.Parameters.Select(parameter => parameter.Type);
            return BackCompatHelper.GetUnavailableTypes(
                signature.ReturnType != null ? types.Prepend(signature.ReturnType) : types);
        }

        private bool TryBuildCompatibleMethodForPreviousContract(
            MethodProvider previousMethod,
            MethodSignature? currentMethodSignature,
            bool hideMethod,
            IReadOnlyList<MethodSignature> currentOverloadSignatures,
            [NotNullWhen(true)] out MethodProvider? builtMethod)
        {
            builtMethod = null;
            var previousMethodReturnType = previousMethod.Signature.ReturnType;
            if (previousMethodReturnType is null)
            {
                return false;
            }

            ModelProvider? modelToInstantiate = null;
            ModelProvider? declaredModel = null;
            foreach (var inputModel in _models)
            {
                var modelProvider = CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);
                if (modelProvider is null)
                {
                    continue;
                }

                var model = GetModelToInstantiateForPreviousReturnType(modelProvider, previousMethodReturnType);
                if (model != null)
                {
                    modelToInstantiate = model;
                    declaredModel = previousMethodReturnType.AreNamesEqual(modelProvider.Type) ? modelProvider : model;
                    break;
                }
            }

            if (modelToInstantiate is null)
            {
                return false;
            }

            // BuildBackCompatMethodSignature strips defaults from previousMethod.Signature in place and
            // the signature it returns shares those parameter instances, so capture the published
            // defaults first and restore them if this candidate is rejected below. Without that, a
            // rejected candidate would leave the previous signature partially required for every later
            // attempt, which would over-constrain the fallback shapes.
            bool legacyFactory = modelToInstantiate.UsesLegacyModelFactoryArguments;
            // Historical signatures are shared with the source view. A restored legacy
            // method owns its mutable parameters, including defaults and documentation.
            var previousSignature = legacyFactory
                ? new MethodSignature(previousMethod.Signature.Name, previousMethod.Signature.Description,
                    previousMethod.Signature.Modifiers, previousMethod.Signature.ReturnType, previousMethod.Signature.ReturnDescription,
                    previousMethod.Signature.Parameters.Select(CloneFactoryParameter).ToArray(), previousMethod.Signature.Attributes,
                    previousMethod.Signature.GenericArguments, previousMethod.Signature.GenericParameterConstraints,
                    previousMethod.Signature.ExplicitInterface, previousMethod.Signature.NonDocumentComment)
                : previousMethod.Signature;
            var publishedDefaultValues = previousSignature.Parameters
                .Select(parameter => parameter.DefaultValue)
                .ToArray();

            var signature = MethodSignatureHelper.BuildBackCompatMethodSignature(
                previousSignature,
                hideMethod,
                currentMethodSignatures: currentOverloadSignatures);

            // Best effort: never emit a compatibility overload that a call could not resolve against
            // a custom overload. Returning false rejects only this candidate; the caller can still
            // try the hidden all-required fallback for a rejected visible replacement and will keep
            // processing other previous signatures.
            if (currentOverloadSignatures.Any(overload => MethodSignatureHelper.AreAmbiguous(signature, overload)))
            {
                for (int i = 0; i < publishedDefaultValues.Length; i++)
                {
                    previousSignature.Parameters[i].DefaultValue = publishedDefaultValues[i];
                }

                CodeModelGenerator.Instance.Emitter.Debug(
                    $"Skipped model factory method '{Name}.{previousMethod.Signature.Name}' from last contract because it would be ambiguous with a custom overload.",
                    BackCompatibilityChangeCategory.ModelFactoryMethodSkipped);
                return false;
            }

            MethodBodyStatements? body = null;
            var docs = previousMethod.XmlDocs;
            if (legacyFactory)
            {
                var descriptions = new Dictionary<ParameterProvider, FormattableString>(ReferenceEqualityComparer.Instance);
                body = ConstructMethodBody(signature, modelToInstantiate, historical: true, parameterDescriptions: descriptions);
                docs = BuildHistoricalFactoryDocumentation(signature, declaredModel!, descriptions);
            }

            // Legacy overloads keep their constructor body and original collection presence.
            // Delegating to a wider primary can normalize omitted collections, and even
            // equal-arity delegation needlessly changes the established generated output.
            if (currentMethodSignature != null && !legacyFactory
                && TryBuildMethodArgumentsForOverload(signature, currentMethodSignature, out var arguments))
            {
                var callToOverload = Return(new InvokeMethodExpression(null, currentMethodSignature, arguments));
                builtMethod = new MethodProvider(
                    signature,
                    callToOverload,
                    this,
                    docs);

                return true;
            }

            body ??= ConstructMethodBody(signature, modelToInstantiate);

            builtMethod = new MethodProvider(
                signature,
                body,
                this,
                docs);

            return true;
        }

        private static ParameterProvider CloneFactoryParameter(ParameterProvider parameter) => new(
            parameter.Name, parameter.Description, parameter.Type, parameter.DefaultValue,
            parameter.IsRef, parameter.IsOut, parameter.IsIn, parameter.IsParams,
            parameter.Attributes, parameter.Property, parameter.Field, parameter.InitializationValue,
            parameter.Location, parameter.WireInfo, parameter.Validation, parameter.InputParameter)
        {
            SpreadSource = parameter.SpreadSource
        };

        private static XmlDocProvider BuildHistoricalFactoryDocumentation(MethodSignature signature, ModelProvider model,
            IReadOnlyDictionary<ParameterProvider, FormattableString> descriptions, bool omitSummary = false) => new(
                omitSummary ? null : model.XmlDocs.Summary,
                signature.Parameters.Select(parameter => new XmlDocParamStatement(parameter,
                    [descriptions.GetValueOrDefault(parameter) ?? FormattableStringHelpers.Empty])).ToArray(),
                returns: new XmlDocReturnsStatement($"A new {signature.ReturnType:C} instance for mocking."));

        private MethodBodyStatements ConstructMethodBody(MethodSignature signature, ModelProvider modelToInstantiate,
            IReadOnlyDictionary<string, CSharpType>? historicalParameterTypes = null, bool historical = false,
            IDictionary<ParameterProvider, FormattableString>? parameterDescriptions = null)
        {
            var (binaryDataParam, fullCtor) = GetBinaryDataParamAndFullCtorForFactoryMethod(modelToInstantiate);
            bool legacyFactory = modelToInstantiate.UsesLegacyModelFactoryArguments || UsesLegacyFlattenFactory(fullCtor);
            var bindings = new FactoryParameterBindings(signature.Parameters, fullCtor, historical && legacyFactory, parameterDescriptions);
            var arguments = GetCtorArgs(modelToInstantiate, signature, fullCtor, binaryDataParam, bindings, historicalParameterTypes);
            // Legacy constructor arguments coalesce collections inline. In historical
            // signatures those parameters have no property metadata; initializing them
            // here would defeat the reconstructed wrapper's original all-null guard.
            IReadOnlyList<MethodBodyStatement> collectionInitialization = historical && legacyFactory
                ? [] : GetCollectionInitialization(signature, fullCtor);
            var construction = historical && legacyFactory
                ? BuildHistoricalAliasConstruction(modelToInstantiate, fullCtor, arguments, bindings)
                : New.Instance(modelToInstantiate.Type, arguments);
            var body = new MethodBodyStatements(
            [
                .. collectionInitialization,
                collectionInitialization.Count > 0 ? MethodBodyStatement.EmptyLine : MethodBodyStatement.Empty,
                Return(construction)
            ]);
            return body;
        }

        private static bool TryBuildMethodArgumentsForOverload(
            MethodSignature previousMethod,
            MethodSignature currentMethod,
            [NotNullWhen(true)] out IReadOnlyList<ValueExpression>? overloadArguments)
        {
            overloadArguments = null;
            var currentMethodParameterCount = currentMethod.Parameters.Count;
            var previousParameterCount = previousMethod.Parameters.Count;

            if (currentMethodParameterCount <= previousParameterCount || !Equals(previousMethod.ReturnType, currentMethod.ReturnType))
            {
                return false;
            }

            var currentParameters = currentMethod.Parameters.ToHashSet();
            foreach (var parameter in previousMethod.Parameters)
            {
                if (!currentParameters.Contains(parameter))
                {
                    return false;
                }
            }

            // Build the arguments for the overload
            var previousParameters = previousMethod.Parameters.ToHashSet();
            List<ValueExpression> arguments = new(currentMethodParameterCount);

            foreach (var parameter in currentMethod.Parameters)
            {
                if (!previousParameters.TryGetValue(parameter, out var previousParameter))
                {
                    // Parameter not in previous method, use default value
                    arguments.Add(Snippet.PositionalReference(parameter, parameter.DefaultValue ?? Default));
                }
                else
                {
                    arguments.Add(parameter.PositionalReference(previousParameter));
                }
            }

            overloadArguments = arguments;
            return true;
        }

        private static IReadOnlyList<ValueExpression> GetCtorArgs(
            ModelProvider modelProvider,
            MethodSignature factoryMethodSignature,
            ConstructorProvider fullConstructor,
            ParameterProvider? binaryDataParameter,
            FactoryParameterBindings bindings,
            IReadOnlyDictionary<string, CSharpType>? historicalParameterTypes = null)
        {
            var modelCtorFullSignature = fullConstructor.Signature;
            var expressions = new List<ValueExpression>(modelCtorFullSignature.Parameters.Count);
            var legacyFactoryArguments = modelProvider.UsesLegacyModelFactoryArguments || UsesLegacyFlattenFactory(fullConstructor);

            for (int i = 0; i < modelCtorFullSignature.Parameters.Count; i++)
            {
                var ctorParam = modelCtorFullSignature.Parameters[i];
                if (ctorParam.Property?.FlattenedProperties is { Count: > 0 } leaves)
                {
                    expressions.Add(PropertyFlattening.UsesLegacyFactory(ctorParam.Property)
                        ? BuildLegacyFlattenFactoryValue(ctorParam.Property, leaves, bindings,
                            historicalParameterTypes: historicalParameterTypes)
                        : PropertyFlattening.BuildValue(ctorParam.Property, leaves, factoryMethodSignature.Parameters, factory: true));
                    continue;
                }
                if (ReferenceEquals(ctorParam, binaryDataParameter) && !modelProvider.SupportsBinaryDataAdditionalProperties)
                {
                    expressions.Add(legacyFactoryArguments ? Default.CastTo(ctorParam.Type) : binaryDataParameter.PositionalReference(Null));
                    continue;
                }

                var factoryParam = legacyFactoryArguments ? bindings.Find(ctorParam)
                    : factoryMethodSignature.Parameters.FirstOrDefault(p => p.Name.Equals(ctorParam.Name));
                var defaultExpression = ctorParam.DefaultValue ?? Default;
                if (bindings.IsHistorical && defaultExpression is KeywordExpression { Keyword: "default" or "null", Expression: null }
                    or LiteralExpression { Literal: null })
                {
                    // Even an explicitly optional custom parameter needs its selected
                    // constructor type when another overload accepts a different reference.
                    defaultExpression = defaultExpression.CastTo(ctorParam.Type.ApplyInputSpecProperty(ctorParam.Property?.InputProperty));
                }
                if (factoryParam == null)
                {
                    if (bindings.TryBuildModelValue(ctorParam, [], out var historicalValue, out _))
                    {
                        expressions.Add(historicalValue);
                        continue;
                    }
                    // Check if the param's property has an auto-property initializer.
                    var initExpression = ctorParam.Property?.Body is AutoPropertyBody autoPropertyBody
                        ? autoPropertyBody.InitializationExpression
                        : null;

                    if (initExpression != null)
                    {
                        expressions.Add(initExpression);
                    }
                    else if (ctorParam.Property?.IsDiscriminator == true)
                    {
                        expressions.Add(GetDiscriminatorExpression(ctorParam.Property, modelProvider) ?? defaultExpression);
                    }
                    else
                    {
                        expressions.Add(defaultExpression);
                    }
                }
                else
                {
                    bindings.Record(factoryParam, ctorParam);
                    if (IsNonReadOnlyMemoryList(factoryParam))
                    {
                        expressions.Add(legacyFactoryArguments
                            ? factoryParam.NullCoalesce(New.Instance(factoryParam.Type.PropertyInitializationType)).ToList()
                            : factoryParam.ToList());
                    }
                    else if (legacyFactoryArguments && factoryParam.Type.IsDictionary)
                    {
                        expressions.Add(BuildLegacyDictionaryArgument(factoryParam, ctorParam.Type));
                    }
                    else if (IsEnumDiscriminator(ctorParam))
                    {
                        expressions.Add(modelProvider.UsesLegacyModelFactoryArguments && (!factoryParam.Type.IsValueType || factoryParam.Type.IsNullable)
                            ? new TernaryConditionalExpression(new BinaryOperatorExpression("is", factoryParam, Null, AddParentheses: false),
                                Default.CastTo(ctorParam.Type), ctorParam.Type.ToEnum(factoryParam))
                            : ctorParam.Type.ToEnum(factoryParam, ctorParam.Property?.WireInfo?.IsReadOnly == true));
                    }
                    else if (legacyFactoryArguments && factoryParam.Type.IsValueType && factoryParam.Type.IsNullable && !ctorParam.Type.IsNullable)
                    {
                        expressions.Add(factoryParam.Invoke("GetValueOrDefault"));
                    }
                    else
                    {
                        expressions.Add(factoryParam);
                    }
                }
            }

            return [.. expressions];
        }

        private static ValueExpression BuildLegacyDictionaryArgument(ParameterProvider source, CSharpType targetType)
        {
            var dictionaryType = targetType.PropertyInitializationType;
            var coalesced = new BinaryOperatorExpression("??", source, New.Instance(dictionaryType), AddParentheses: false);
            return HaveSameEmittedFactoryType(source.Type.InputType, targetType.InputType, ignoreRootNullable: true)
                ? coalesced
                : New.Instance(dictionaryType, coalesced);
        }

        private bool UsesLegacyFactoryForReturnType(MethodSignature signature) =>
            signature.ReturnType is { } returnType &&
            _models.Select(input => CodeModelGenerator.Instance.TypeFactory.CreateModel(input))
                .FirstOrDefault(model => model is not null && returnType.AreNamesEqual(model.Type))
                is { UsesLegacyModelFactoryArguments: true };

        private static bool UsesLegacyFlattenFactory(ConstructorProvider constructor) =>
            constructor.Signature.Parameters.Any(p => p.Property is { FlattenedProperties.Count: > 0 } wrapper &&
                PropertyFlattening.UsesLegacyFactory(wrapper));

        private static bool IsLegacyFlattenedFactoryMethod(MethodSignature signature) =>
            signature.Parameters.Any(parameter => parameter.Property is FlattenedPropertyProvider leaf &&
                PropertyFlattening.UsesLegacyFactory(leaf.Path[0]));

        private static ValueExpression BuildLegacyFlattenFactoryValue(PropertyProvider wrapper,
            IReadOnlyList<FlattenedPropertyProvider> leaves, FactoryParameterBindings bindings, int depth = 1,
            List<ParameterProvider>? consumedParameters = null,
            IReadOnlyDictionary<string, CSharpType>? historicalParameterTypes = null,
            IReadOnlyList<PropertyProvider>? wirePath = null)
        {
            wirePath ??= [wrapper];
            var consumed = new List<ParameterProvider>();
            var parameterConsumed = new Dictionary<ParameterProvider, List<ParameterProvider>>();
            var model = CodeModelGenerator.Instance.TypeFactory.CreateModel(PropertyFlattening.GetModel(wrapper.InputProperty!.Type)!)!;
            _ = model.Constructors;
            var arguments = new List<ValueExpression>();
            var used = new HashSet<FlattenedPropertyProvider>();
            foreach (var parameter in model.FullConstructor.Signature.Parameters)
            {
                // Retained wire slots have their own identity. Resolve them before
                // case-insensitive legacy leaf naming can consume a different input.
                if (parameter.Property?.IsRetainedFlatteningStorage == true)
                {
                    var retained = bindings.Find(parameter);
                    if (retained is not null)
                    {
                        consumed.Add(retained);
                        (parameterConsumed[parameter] = []).Add(retained);
                        bindings.Record(retained, parameter);
                    }
                    arguments.Add(retained is null ? Default.CastTo(parameter.Type) :
                        retained.Type.IsValueType && retained.Type.IsNullable && !parameter.Type.IsNullable
                            ? retained.Invoke("GetValueOrDefault") :
                        IsNonReadOnlyMemoryList(retained)
                            ? retained.NullCoalesce(New.Instance(retained.Type.PropertyInitializationType)).ToList() :
                        retained.Type.IsDictionary
                            ? BuildLegacyDictionaryArgument(retained, parameter.Type) : retained);
                    continue;
                }
                var matching = leaves.Where(leaf => leaf.Path.Count > depth && leaf.Path[depth] == parameter.Property).ToArray();
                var terminal = matching.Where(leaf => !used.Contains(leaf) && leaf.Path.Count == depth + 1 &&
                    IsCompatibleFactoryParameter(leaf.Type, parameter)).ToArray();
                // Legacy factories resolve nested leaves by name, never by collection
                // element type. A uniquely contextual name preserves combined public
                // names without reviving historically unused inputs from another path.
                var directNames = terminal.Where(leaf =>
                    string.Equals(parameter.Name, leaf.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                var direct = directNames.Length == 1 ? directNames[0] : null;
                if (direct is null && parameter.Property is not null)
                {
                    var combinedName = PropertyFlattening.GetSafeFlattenedName(wrapper, parameter.Property);
                    var combined = terminal.Where(leaf => string.Equals(leaf.Name, combinedName, StringComparison.OrdinalIgnoreCase)).ToArray();
                    direct = combined.Length == 1 ? combined[0] : null;
                }
                if (direct is null)
                {
                    var contextual = terminal.Where(leaf =>
                        leaf.Name.Contains(wrapper.Name, StringComparison.OrdinalIgnoreCase) &&
                        leaf.Name.EndsWith(parameter.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                    direct = contextual.Length == 1 ? contextual[0] : null;
                }
                if (direct is null)
                {
                    var exactPath = terminal.Where(leaf => !parameter.Type.IsCollection).ToArray();
                    direct = exactPath.Length == 1 ? exactPath[0] : null;
                }
                if (direct is not null)
                {
                    used.Add(direct);
                    var value = bindings.Find(direct);
                    if (value is not null && !IsCompatibleFactoryParameter(value.Type, parameter))
                    {
                        value = null;
                    }
                    if (value is not null)
                    {
                        consumed.Add(value);
                        (parameterConsumed[parameter] = []).Add(value);
                        bindings.Record(value, parameter);
                    }
                    else if (bindings.TryBuildModelValue(parameter, wirePath, out var historicalValue, out var recovered))
                    {
                        consumed.AddRange(recovered);
                        parameterConsumed[parameter] = [.. recovered];
                        arguments.Add(historicalValue);
                        continue;
                    }
                    arguments.Add(value is null ? bindings.IsHistorical
                        ? Default.CastTo(parameter.Type.ApplyInputSpecProperty(parameter.Property?.InputProperty)) : Default :
                        value.Type.IsValueType && value.Type.IsNullable && !parameter.Type.IsNullable
                            ? value.Invoke("GetValueOrDefault") :
                        IsNonReadOnlyMemoryList(value)
                            ? value.NullCoalesce(New.Instance(value.Type.PropertyInitializationType)).ToList() :
                        value.Type.IsDictionary
                            ? BuildLegacyDictionaryArgument(value, parameter.Type) : value);
                }
                else if (matching.Length == 0)
                {
                    if (bindings.TryBuildModelValue(parameter, wirePath, out var historicalValue, out var recovered))
                    {
                        consumed.AddRange(recovered);
                        parameterConsumed[parameter] = [.. recovered];
                        arguments.Add(historicalValue);
                    }
                    else
                    {
                        arguments.Add(Default.CastTo(parameter.Type));
                    }
                }
                else if (matching[0].Path.Count > depth + 1)
                {
                    var nestedConsumed = new List<ParameterProvider>();
                    arguments.Add(BuildLegacyFlattenFactoryValue(parameter.Property!, matching, bindings, depth + 1, nestedConsumed,
                        historicalParameterTypes, [.. wirePath, parameter.Property!]));
                    consumed.AddRange(nestedConsumed);
                    parameterConsumed[parameter] = nestedConsumed;
                }
                else
                {
                    arguments.Add(Default.CastTo(parameter.Type));
                }
            }
            consumedParameters?.AddRange(consumed);
            if (consumed.Count == 0)
            {
                return Default.CastTo(wrapper.Type);
            }
            ValueExpression result = New.Instance(model.Type, arguments);
            if (depth == 1 || wrapper.Type.IsNullable || wrapper.InputProperty?.IsRequired == false)
            {
                var orderedConsumed = new List<ParameterProvider>();
                foreach (var parameter in model.FullConstructor.Signature.Parameters)
                {
                    if (parameter.Property is null)
                    {
                        continue;
                    }
                    foreach (var leaf in leaves.Where(leaf => leaf.Path.Count > depth && leaf.Path[depth] == parameter.Property))
                    {
                        if (bindings.Find(leaf) is { } found && consumed.Contains(found))
                        {
                            orderedConsumed.Add(found);
                        }
                    }
                    if (parameterConsumed.TryGetValue(parameter, out var matchedForParam))
                    {
                        orderedConsumed.AddRange(matchedForParam);
                    }
                }
                var values = orderedConsumed
                    .Concat(consumed)
                    .Distinct().ToArray();
                if (values.Length > 0 && values.All(value =>
                    (value.Type.IsNullable || !value.Type.IsValueType) &&
                    (historicalParameterTypes?.GetValueOrDefault(value.Name) ?? value.Type) is { } type &&
                    (type.IsNullable || !type.IsValueType)))
                {
                    var missing = values.Select(value => (ValueExpression)new BinaryOperatorExpression("is", value, Null, AddParentheses: false))
                        .Aggregate((left, right) => ((BinaryOperatorExpression)left.As<bool>().And(right).Original) with { AddParentheses = false });
                    result = new TernaryConditionalExpression(missing, Default, result);
                }
            }
            return result;
        }

        // Bind historical inputs to existing constructor destinations, not to an
        // independently reconstructed model graph. Weaker aliases are allowed only
        // for metadata-free history and must be unique across the whole owner.
        private sealed class FactoryParameterBindings
        {
            private readonly IReadOnlyList<ParameterProvider> _parameters;
            private readonly ParameterProvider[] _slots;
            private readonly FlattenedPropertyProvider[] _leaves;
            private readonly bool _historical;
            private readonly IDictionary<ParameterProvider, FormattableString>? _descriptions;
            private readonly ConstructorProvider _constructor;
            private readonly HashSet<ParameterProvider> _used = [];
            private HistoricalFactoryArguments? _historicalArguments;

            internal bool IsHistorical => _historical;

            internal FactoryParameterBindings(IReadOnlyList<ParameterProvider> parameters, ConstructorProvider constructor,
                bool historical, IDictionary<ParameterProvider, FormattableString>? descriptions)
            {
                _parameters = parameters;
                _historical = historical;
                _descriptions = descriptions;
                _constructor = constructor;
                _leaves = constructor.Signature.Parameters.SelectMany(parameter => parameter.Property?.FlattenedProperties ?? []).ToArray();
                _slots = constructor.Signature.Parameters.Where(parameter => parameter.Property?.FlattenedProperties.Count is not > 0)
                    .Concat(constructor.Signature.Parameters.Where(parameter => parameter.Property?.FlattenedProperties.Count > 0)
                        .SelectMany(parameter => PropertyFlattening.GetRetainedStorageParameters(parameter.Property!))).ToArray();
            }

            internal ParameterProvider? Find(ParameterProvider slot)
            {
                var linked = _parameters.Where(parameter => parameter.Property is { } property && slot.Property is { } destination &&
                    (ReferenceEquals(property, destination) || property.InputProperty is not null &&
                        ReferenceEquals(property.InputProperty, destination.InputProperty)) && Compatible(parameter.Type, slot)).Take(2).ToArray();
                if (linked.Length > 0)
                {
                    return linked is [var match] ? match : null;
                }
                if (_historical && slot.Property?.InputProperty is { } inputProperty &&
                    _constructor.EnclosingType.CustomCodeView is { } custom)
                {
                    // Current canonical ownership is stronger than a stale historical
                    // WirePath on that same handwritten replacement. This is not a
                    // name-only fallback for unrelated aliases or changed wire shapes.
                    var canonical = _constructor.EnclosingType.CanonicalView.Properties.Where(property =>
                        ReferenceEquals(property.InputProperty, inputProperty) && custom.Properties.Contains(property) &&
                        !property.Modifiers.HasFlag(MethodSignatureModifiers.Static)).ToArray();
                    var currentSources = _parameters.Where(parameter => Compatible(parameter.Type, slot) &&
                        canonical.Any(property => property.Name.ToVariableName() == parameter.Name)).Take(2).ToArray();
                    if (currentSources.Length > 0) { return currentSources is [var source] ? source : null; }
                }
                if (_historical && _slots.Contains(slot) && slot.Property?.WireInfo is { } wire)
                {
                    var mapped = _parameters.Where(parameter => GetCustomWirePath(parameter) == wire.SerializedName &&
                        Compatible(parameter.Type, slot)).Take(2).ToArray();
                    if (mapped.Length > 0) { return mapped is [var match] ? match : null; }
                }
                var exact = _parameters.Where(parameter => parameter.Name == slot.Name && Compatible(parameter.Type, slot) &&
                    (parameter.Property is null || slot.Property is null) && GetCustomWirePath(parameter) is null).Take(2).ToArray();
                if (exact.Length > 0)
                {
                    return exact is [var match] ? match : null;
                }
                var aliases = _historical ? _parameters.Where(parameter => parameter.Property is null &&
                    GetCustomWirePath(parameter) is null && MatchesSlot(parameter, slot) && CountDestinations(parameter) == 1).Take(2).ToArray() : [];
                return aliases is [var alias] ? alias : null;
            }

            internal ParameterProvider? Find(FlattenedPropertyProvider leaf)
            {
                var linked = _parameters.Where(parameter => parameter.Property is not null &&
                    PropertyFlattening.MatchesFlattenedParameter(parameter, leaf) &&
                    (!_historical || Compatible(parameter.Type, leaf.Path[^1].AsParameter))).Take(2).ToArray();
                if (linked.Length > 0)
                {
                    return linked is [var match] ? match : null;
                }
                if (_historical)
                {
                    var mapped = _parameters.Where(parameter => GetCustomWirePath(parameter) is { } path &&
                        PropertyFlattening.MatchesHistoricalWirePath(path, leaf.Path) &&
                        Compatible(parameter.Type, leaf.Path[^1].AsParameter) &&
                        _leaves.Count(candidate => PropertyFlattening.MatchesHistoricalWirePath(path, candidate.Path) &&
                            Compatible(parameter.Type, candidate.Path[^1].AsParameter)) == 1).Take(2).ToArray();
                    if (mapped.Length > 0) { return mapped is [var match] ? match : null; }
                }
                var exact = _parameters.Where(parameter => parameter.Property is null &&
                    GetCustomWirePath(parameter) is null &&
                    PropertyFlattening.MatchesFlattenedParameter(parameter, leaf) &&
                    (!_historical || Compatible(parameter.Type, leaf.Path[^1].AsParameter))).Take(2).ToArray();
                if (exact.Length > 0)
                {
                    return exact is [var match] ? match : null;
                }
                var aliases = _historical ? _parameters.Where(parameter => parameter.Property is null &&
                    GetCustomWirePath(parameter) is null && MatchesLeaf(parameter, leaf) && CountDestinations(parameter) == 1).Take(2).ToArray() : [];
                return aliases is [var alias] ? alias : null;
            }

            internal string? GetCustomWirePath(ParameterProvider parameter)
            {
                if (!_historical) { return null; }
                var properties = _constructor.EnclosingType.CustomCodeView?.Properties.Where(property =>
                    !property.Modifiers.HasFlag(MethodSignatureModifiers.Static) && property.Name.ToVariableName() == parameter.Name &&
                    HaveSameEmittedFactoryType(property.Type.InputType, parameter.Type.InputType, ignoreRootNullable: true) &&
                    PropertyFlattening.GetHistoricalWirePath(property) is not null).Take(2).ToArray() ?? [];
                return properties.Length == 0 ? null : properties is [var property]
                    ? PropertyFlattening.GetHistoricalWirePath(property) : string.Empty;
            }

            internal bool IsUniqueCustomWireSource(ParameterProvider parameter, string path) =>
                GetCustomWirePath(parameter) == path && HistoricalArguments.CanBindCustomAlias(parameter, path);

            private HistoricalFactoryArguments HistoricalArguments => _historicalArguments ??= new HistoricalFactoryArguments(
                _parameters, _constructor, _slots.Select(Find).Concat(_leaves.Select(Find)).OfType<ParameterProvider>().ToHashSet(), this);

            internal void Record(ParameterProvider parameter, ParameterProvider destination)
            {
                _used.Add(parameter);
                _descriptions?.TryAdd(parameter, destination.Description);
            }

            internal IEnumerable<ParameterProvider> UnusedParameters => _parameters.Where(parameter => !_used.Contains(parameter));

            internal ParameterProvider? FindExistingValue(ParameterProvider slot, IReadOnlyList<PropertyProvider> path)
            {
                if (path.Count == 1 && _slots.Contains(slot))
                {
                    return Find(slot);
                }
                var leaf = _leaves.SingleOrDefault(leaf => leaf.Path.SequenceEqual(path));
                return leaf is null ? null : Find(leaf);
            }

            internal bool TryBuildModelValue(ParameterProvider slot, IReadOnlyList<PropertyProvider> parents,
                [NotNullWhen(true)] out ValueExpression? value, out IReadOnlyList<ParameterProvider> consumed)
            {
                value = null;
                consumed = [];
                if (!_historical || slot.Property?.InputProperty is not { } input || PropertyFlattening.GetModel(input.Type) is null)
                {
                    return false;
                }
                return HistoricalArguments.TryBuild(slot, parents, out value, out consumed);
            }

            private int CountDestinations(ParameterProvider parameter) =>
                _slots.Count(slot => MatchesSlot(parameter, slot)) + _leaves.Count(leaf => MatchesLeaf(parameter, leaf));

            private static bool MatchesSlot(ParameterProvider parameter, ParameterProvider slot) => Compatible(parameter.Type, slot) &&
                (SameName(parameter.Name, slot.Name) ||
                    slot.Property?.WireInfo?.SerializedName is { } wireName && SameName(parameter.Name, wireName) ||
                    slot.Property?.InputProperty is { } input && SameName(parameter.Name, input.Name));

            private static bool MatchesLeaf(ParameterProvider parameter, FlattenedPropertyProvider leaf) =>
                Compatible(parameter.Type, leaf.Path[^1].AsParameter) &&
                (SameName(parameter.Name, leaf.Name) || SameName(parameter.Name, leaf.Path[^1].Name) ||
                    leaf.Path[^1].WireInfo?.SerializedName is { } wireName && SameName(parameter.Name, wireName) ||
                    leaf.Path[^1].InputProperty is { } input && SameName(parameter.Name, input.Name));

            private static bool Compatible(CSharpType type, ParameterProvider slot) => IsCompatibleFactoryParameter(type, slot);

            private static bool SameName(string first, string second) => string.Equals(
                first.NormalizeCSharpAcronyms(useCamelCase: true).ToVariableName(),
                second.NormalizeCSharpAcronyms(useCamelCase: true).ToVariableName(), StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsCompatibleFactoryParameter(CSharpType type, ParameterProvider slot)
        {
            var expected = IsEnumDiscriminator(slot)
                ? slot.Type.UnderlyingEnumType
                : slot.Type.ApplyInputSpecProperty(slot.Property?.InputProperty).InputType;
            return HaveSameEmittedFactoryType(type.InputType, expected, ignoreRootNullable: true) ||
                type.IsDictionary && expected.IsDictionary &&
                type.Arguments.Count == expected.Arguments.Count &&
                type.Arguments.Zip(expected.Arguments).All(pair =>
                    HaveSameEmittedFactoryType(pair.First, pair.Second, ignoreRootNullable: true));
        }

        private static ValueExpression? GetDiscriminatorExpression(PropertyProvider property, ModelProvider? model)
        {
            if (model == null)
            {
                return null;
            }

            // Make sure we are getting the expression for the correct discriminator property as models may have multiple discriminator
            // from different levels in the hierarchy.
            // The DiscriminatorValueExpression is based on the direct parent model provider discriminator.
            if (model.BaseModelProvider?.DiscriminatorProperty == property)
            {
                return model.DiscriminatorValueExpression;
            }

            return GetDiscriminatorExpression(property, model.BaseModelProvider);
        }

        private static ModelProvider? GetModelToInstantiateForFactoryMethod(ModelProvider modelProvider)
        {
            // Externally-linked models are reused from another shipped package (e.g. the OpenAI .NET
            // SDK), so this library does not own or emit their constructors. Their real constructor
            // surface (accessibility and parameter set) is unknown here; emitting a
            // `new ExternalType(...)` mocking factory produces calls that may be inaccessible
            // (protected/internal) or have a non-matching arity. Skip factory generation for them.
            if (modelProvider.IsExternal)
            {
                return null;
            }

            var fullConstructor = modelProvider.FullConstructor;
            if (modelProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Internal)
                || fullConstructor.Signature.Parameters.Any(p => !p.Type.IsPublic && !IsEnumDiscriminator(p)))
            {
                return null;
            }

            return modelProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract)
                ? modelProvider.DerivedModels.FirstOrDefault(m => m.IsUnknownDiscriminatorModel
                    && !m.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract))
                : modelProvider;
        }

        private static ModelProvider? GetModelToInstantiateForPreviousReturnType(ModelProvider modelProvider, CSharpType returnType)
        {
            // A historical signature already supplies a public parameter surface.
            // Internal wire constructor slots prevent exposing a new primary, not
            // rebuilding an existing public overload with typed internal defaults.
            if (modelProvider.IsExternal || modelProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Internal))
            {
                return null;
            }
            var model = modelProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract)
                ? modelProvider.DerivedModels.FirstOrDefault(candidate => candidate.IsUnknownDiscriminatorModel &&
                    !candidate.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract)) : modelProvider;
            if (model is null) { return null; }

            if (modelProvider.DeclarationModifiers.HasFlag(TypeSignatureModifiers.Abstract))
            {
                return returnType.AreNamesEqual(modelProvider.Type) || returnType.AreNamesEqual(model.Type)
                    ? model
                    : null;
            }

            return returnType.AreNamesEqual(model.Type)
                ? model
                : null;
        }

        /// <summary>
        /// Selects the serialization constructor and its additional-data parameter for the model factory.
        /// Handwritten constructor parameters lack generated property metadata, so matching discriminator
        /// parameters recover that link by name, type, and passing modifiers. This lets known variants
        /// keep their fixed discriminator while unknown variants expose the caller's value.
        /// </summary>
        private static (ParameterProvider? BinaryDataParam, ConstructorProvider FullCtor) GetBinaryDataParamAndFullCtorForFactoryMethod(
            ModelProvider modelProvider)
        {
            var fullConstructor = modelProvider.FullConstructor;
            var binaryDataParam = fullConstructor.Signature.Parameters.FirstOrDefault(p => p.Name.Equals(AdditionalBinaryDataParameterName));

            // Use a custom constructor if the generated full constructor was suppressed or customized
            if (!modelProvider.Constructors.Contains(fullConstructor))
            {
                ConstructorProvider? selected = null;
                foreach (var constructor in modelProvider.CanonicalView.Constructors)
                {
                    var customCtorParamCount = constructor.Signature.Parameters.Count;
                    var fullCtorParamCount = fullConstructor.Signature.Parameters.Count;

                    if (constructor.Signature.Modifiers.HasFlag(MethodSignatureModifiers.Internal)
                        && customCtorParamCount >= fullCtorParamCount)
                    {
                        if (selected is null ||
                            CountMatchingFullConstructorParameters(constructor, fullConstructor) >
                            CountMatchingFullConstructorParameters(selected, fullConstructor))
                        {
                            selected = constructor;
                        }
                    }
                }

                if (selected is not null)
                {
                    foreach (var parameter in selected.Signature.Parameters)
                    {
                        if (parameter.Property is null && parameter.Field is null)
                        {
                            var generatedParameter = fullConstructor.Signature.Parameters.FirstOrDefault(candidate =>
                                candidate.Name == parameter.Name &&
                                candidate.IsRef == parameter.IsRef &&
                                candidate.IsOut == parameter.IsOut &&
                                candidate.IsIn == parameter.IsIn &&
                                candidate.IsParams == parameter.IsParams &&
                                (candidate.Type.AreNamesEqual(parameter.Type) ||
                                    string.IsNullOrEmpty(parameter.Type.Namespace) && candidate.Type.Name == parameter.Type.Name));
                            if (generatedParameter?.Property is { IsDiscriminator: true } or { FlattenedProperties.Count: > 0 })
                            {
                                parameter.Update(property: generatedParameter.Property);
                            }
                            else if (generatedParameter?.Property?.InputProperty is { } specProp &&
                                modelProvider.Properties.FirstOrDefault(p => p.InputProperty == specProp && p.FlattenedProperties.Count > 0) is { } flattenedProp)
                            {
                                parameter.Update(property: flattenedProp);
                            }
                            else if (generatedParameter?.Property is { } matchedProp &&
                                modelProvider.UsesLegacyModelFactoryArguments)
                            {
                                parameter.Update(property: matchedProp);
                            }
                        }
                    }

                    binaryDataParam = selected.Signature.Parameters
                        .FirstOrDefault(p => p?.Type.Equals(typeof(IDictionary<string, BinaryData>)) == true, binaryDataParam);

                    fullConstructor = selected;
                }
            }

            return (binaryDataParam, fullConstructor);
        }

        private static int CountMatchingFullConstructorParameters(ConstructorProvider candidate, ConstructorProvider generated)
        {
            var count = 0;
            foreach (var parameter in candidate.Signature.Parameters)
            {
                if (generated.Signature.Parameters.Any(expected =>
                    expected.Name == parameter.Name &&
                    expected.IsRef == parameter.IsRef &&
                    expected.IsOut == parameter.IsOut &&
                    expected.IsIn == parameter.IsIn &&
                    expected.IsParams == parameter.IsParams &&
                    (expected.Type.AreNamesEqual(parameter.Type) ||
                        string.IsNullOrEmpty(parameter.Type.Namespace) && expected.Type.Name == parameter.Type.Name)))
                {
                    count++;
                }
            }
            return count;
        }

        private IReadOnlyList<MethodBodyStatement> GetCollectionInitialization(MethodSignature signature, ConstructorProvider constructor)
        {
            var statements = new List<MethodBodyStatement>();
            foreach (var param in signature.Parameters)
            {
                if (param.Type.IsCollection && (param.Property is FlattenedPropertyProvider ||
                    param.Property?.IsRetainedFlatteningStorage == true && constructor.Signature.Parameters.Any(parameter =>
                        parameter.Property is { FlattenedProperties.Count: > 0 } wrapper &&
                        PropertyFlattening.GetRetainedStorageParameters(wrapper).Any(retained => ReferenceEquals(retained.Property, param.Property)))))
                {
                    // Path construction handles null before materializing IEnumerable values.
                    // Pre-initializing then ToList-ing an undefined tracking list marks it empty.
                    continue;
                }
                if (IsNonReadOnlyMemoryList(param) || param.Type.IsDictionary)
                {
                    statements.Add(param.Assign(New.Instance(param.Type.PropertyInitializationType), nullCoalesce: true).Terminate());
                }
            }
            return [.. statements];
        }

        private static IReadOnlyList<ParameterProvider> GetParameters(
            ModelProvider modelProvider,
            ConstructorProvider fullConstructor)
        {
            var modelCtorParams = fullConstructor.Signature.Parameters;
            var parameters = new List<ParameterProvider>(modelCtorParams.Count);
            bool isCustomConstructor = fullConstructor != modelProvider.FullConstructor;

            foreach (var param in modelCtorParams)
            {
                if (param.Property?.FlattenedProperties is { Count: > 0 } leaves)
                {
                    foreach (var leaf in leaves)
                    {
                        var parameter = GetModelFactoryParam(leaf.AsParameter);
                        if (PropertyFlattening.UsesLegacyFactory(param.Property) &&
                            (param.Property.Type.IsNullable || param.Property.WireInfo?.IsRequired == false))
                        {
                            parameter.Update(type: parameter.Type.WithNullable(true));
                        }
                        parameters.Add(parameter);
                    }
                    foreach (var retained in PropertyFlattening.GetRetainedStorageParameters(param.Property))
                    {
                        var parameter = GetModelFactoryParam(retained);
                        if (PropertyFlattening.UsesLegacyFactory(param.Property) &&
                            (param.Property.Type.IsNullable || param.Property.WireInfo?.IsRequired == false))
                        {
                            parameter.Update(type: parameter.Type.WithNullable(true));
                        }
                        parameters.Add(parameter);
                    }
                    continue;
                }
                bool isBinaryDataParam = param.Name.Equals(AdditionalBinaryDataParameterName)
                    || (isCustomConstructor && param.Type.Equals(typeof(IDictionary<string, BinaryData>)));

                if ((isBinaryDataParam && !modelProvider.SupportsBinaryDataAdditionalProperties) ||
                    param.Name.Equals(JsonPatchParameterName) && param.IsIn)
                {
                    continue;
                }

                // skip discriminator parameters if the model has a discriminator value as those shouldn't be exposed in the factory methods
                if (param.Property?.IsDiscriminator == true &&
                    modelProvider.DiscriminatorValue != null &&
                    !modelProvider.IsUnknownDiscriminatorModel)
                {
                    continue;
                }

                // Skip required literal and enum parameters as they will have default values assigned in the model constructors
                if (param.Property?.InputProperty is { IsRequired: true, Type: InputLiteralType or InputEnumTypeValue })
                {
                    continue;
                }

                parameters.Add(GetModelFactoryParam(param));
            }
            return [.. parameters];
        }

        private static ParameterProvider GetModelFactoryParam(ParameterProvider parameter)
        {
            return new ParameterProvider(
                parameter.Name,
                parameter.Description,
                // in order to avoid exposing discriminator enums as public, we will use the underlying types in the model factory methods
                // Resolve generated types referenced by custom constructors before converting to the input collection shape.
                IsEnumDiscriminator(parameter)
                    ? parameter.Type.UnderlyingEnumType
                    : parameter.Type.ApplyInputSpecProperty(null).InputType,
                Default,
                parameter.IsRef,
                parameter.IsOut,
                parameter.IsIn,
                parameter.IsParams,
                parameter.Attributes,
                parameter.Property,
                parameter.Field,
                parameter.InitializationValue)
            {
                Validation = ParameterValidationType.None,
            };
        }

        private static bool IsEnumDiscriminator(ParameterProvider parameter) =>
            parameter.Property?.IsDiscriminator == true && parameter.Type.IsEnum;

        private static bool IsNonReadOnlyMemoryList(ParameterProvider parameter) =>
            parameter.Type is { IsList: true, IsReadOnlyMemory: false };
    }
}
