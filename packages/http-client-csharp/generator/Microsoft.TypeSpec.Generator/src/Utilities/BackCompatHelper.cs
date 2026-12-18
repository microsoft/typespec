// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.TypeSpec.Generator.EmitterRpc;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Input.Extensions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Utilities
{
    /// <summary>
    /// Shared helpers for applying backward compatibility to generated methods by comparing the
    /// current generation against a type's last contract.
    /// </summary>
    internal static class BackCompatHelper
    {
        /// <summary>
        /// Returns true when the removal of a previously-published method — identified by the enclosing
        /// type's fully-qualified name, the method name, and the exact parameter types — has been
        /// accepted in the ApiCompat baseline, in which case back compatibility must not resurrect or
        /// restore it. Emits an informational log entry when a suppression is honored.
        /// </summary>
        public static bool IsMethodRemovalAcceptedInBaseline(TypeProvider enclosingType, MethodSignature previousSignature)
        {
            var parameterTypes = new CSharpType[previousSignature.Parameters.Count];
            for (int i = 0; i < parameterTypes.Length; i++)
            {
                parameterTypes[i] = previousSignature.Parameters[i].Type;
            }

            if (CodeModelGenerator.Instance.SourceInputModel?.ApiCompatBaseline.IsMethodRemovalSuppressed(
                    enclosingType.Type.FullyQualifiedName,
                    previousSignature.Name,
                    parameterTypes) != true)
            {
                return false;
            }

            CodeModelGenerator.Instance.Emitter.Info(
                $"Skipping back-compat for '{enclosingType.Type.FullyQualifiedName}.{previousSignature.Name}'; removal is accepted in the ApiCompat baseline.",
                BackCompatibilityChangeCategory.BaselineAcceptedRemovalSkipped);
            return true;
        }

        /// <summary>
        /// Returns true when the removal of a previously-published constructor — identified by the
        /// enclosing type's fully-qualified name and the exact parameter types — has been accepted in the
        /// ApiCompat baseline, in which case back compatibility must not restore it. Constructors are
        /// recorded in the baseline as the <c>.ctor</c> member of their declaring type. Emits an
        /// informational log entry when a suppression is honored.
        /// </summary>
        public static bool IsConstructorRemovalAcceptedInBaseline(TypeProvider enclosingType, ConstructorSignature previousSignature)
        {
            var parameterTypes = new CSharpType[previousSignature.Parameters.Count];
            for (int i = 0; i < parameterTypes.Length; i++)
            {
                parameterTypes[i] = previousSignature.Parameters[i].Type;
            }

            if (CodeModelGenerator.Instance.SourceInputModel?.ApiCompatBaseline.IsMethodRemovalSuppressed(
                    enclosingType.Type.FullyQualifiedName,
                    ".ctor",
                    parameterTypes) != true)
            {
                return false;
            }

            CodeModelGenerator.Instance.Emitter.Info(
                $"Skipping back-compat for '{enclosingType.Type.FullyQualifiedName}..ctor'; removal is accepted in the ApiCompat baseline.",
                BackCompatibilityChangeCategory.BaselineAcceptedRemovalSkipped);
            return true;
        }

        /// <summary>
        /// Returns the fully-qualified names, in ordinal order, of the types referenced by <paramref name="types"/>
        /// (including generic arguments) that are no longer available: they are not generated and are not
        /// defined in custom code or a referenced assembly. Back compatibility must not preserve a member
        /// whose signature needs one of these types, because the generated code would not compile.
        /// </summary>
        public static IReadOnlyList<string> GetUnavailableTypes(IEnumerable<CSharpType> types)
        {
            var unavailableTypes = CollectUnavailableTypes(types);
            if (unavailableTypes.Count > 0)
            {
                // Models and enums are created lazily, so make sure all of them have been created before
                // reporting that a type is no longer generated.
                var inputNamespace = CodeModelGenerator.Instance.InputLibrary.InputNamespace;
                foreach (var inputEnum in inputNamespace.Enums)
                {
                    if (!inputEnum.Usage.HasFlag(InputModelTypeUsage.ApiVersionEnum))
                    {
                        CodeModelGenerator.Instance.TypeFactory.CreateEnum(inputEnum);
                    }
                }
                foreach (var inputModel in inputNamespace.Models)
                {
                    CodeModelGenerator.Instance.TypeFactory.CreateModel(inputModel);
                }

                unavailableTypes = CollectUnavailableTypes(unavailableTypes);
            }

            if (unavailableTypes.Count == 0)
            {
                return [];
            }

            return [.. unavailableTypes.Select(type => type.FullyQualifiedName)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)];
        }

        private static List<CSharpType> CollectUnavailableTypes(IEnumerable<CSharpType> types)
        {
            var unavailableTypes = new List<CSharpType>();
            foreach (var type in types)
            {
                CollectUnavailableTypes(type, unavailableTypes);
            }

            return unavailableTypes;
        }

        private static void CollectUnavailableTypes(CSharpType type, ICollection<CSharpType> unavailableTypes)
        {
            if (type.IsArray)
            {
                CollectUnavailableTypes(type.ElementType, unavailableTypes);
                return;
            }

            for (var declaringType = type.DeclaringType; declaringType is not null; declaringType = declaringType.DeclaringType)
            {
                foreach (var argument in declaringType.Arguments)
                {
                    CollectUnavailableTypes(argument, unavailableTypes);
                }
            }

            foreach (var argument in type.Arguments)
            {
                CollectUnavailableTypes(argument, unavailableTypes);
            }

            if (type.IsFrameworkType)
            {
                return;
            }

            var typeFactory = CodeModelGenerator.Instance.TypeFactory;
            if (typeFactory.CSharpTypeMap.Keys.Any(type.AreNamesEqual))
            {
                return;
            }

            // A model is added to CSharpTypeMap only after its Type is built, and building it can restore a
            // last-contract base whose properties reference that same model. Match created models by identity
            // without building their Type so an in-progress model is not reported as unavailable.
            if (type.DeclaringType is null &&
                typeFactory.CreatedModelProviders.ToArray().Any(model => model.HasTypeIdentity(type)))
            {
                return;
            }

            // Resolve by the CLR metadata name: generic types (including those defined in referenced
            // assemblies, e.g. DataFactoryElement<T>) are only found with their arity suffix (`N), and
            // nested types are found through their declaring type's metadata name chain.
            var name = type.IsGenericType ? $"{type.Name}`{type.Arguments.Count}" : type.Name;
            if (CodeModelGenerator.Instance.SourceInputModel.FindForTypeInCurrentCompilation(
                type.Namespace,
                name,
                type.DeclaringType?.ClrMetadataName,
                includeReferencedAssemblies: true) != null)
            {
                return;
            }

            unavailableTypes.Add(type);
        }

        /// <summary>
        /// Finds the current method that has the same parameter set as <paramref name="previousSignature"/>
        /// (matched by name and return type) but in a different order, or null when there is none.
        /// </summary>
        public static MethodProvider? FindMethodWithSameParametersDifferentOrder(
            MethodSignature previousSignature,
            Dictionary<MethodSignature, MethodProvider> currentMethodSignatures)
        {
            foreach (var kvp in currentMethodSignatures)
            {
                var currentSignature = kvp.Key;
                if (!kvp.Value.IsPartialMethod && currentSignature.Name.Equals(previousSignature.Name)
                    && currentSignature.ReturnType?.AreNamesEqual(previousSignature.ReturnType) == true
                    && MethodSignatureHelper.ContainsSameParameters(previousSignature, currentSignature))
                {
                    return kvp.Value;
                }
            }

            return null;
        }

        /// <summary>
        /// Returns true when two parameter lists match positionally by type name and parameter name
        /// (and have the same count). Used to align a current member with its last-contract counterpart.
        /// </summary>
        public static bool ParametersMatch(IReadOnlyList<ParameterProvider> params1, IReadOnlyList<ParameterProvider> params2)
        {
            if (params1.Count != params2.Count)
            {
                return false;
            }

            for (int i = 0; i < params1.Count; i++)
            {
                if (!params1[i].Type.AreNamesEqual(params2[i].Type) || params1[i].Name != params2[i].Name)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Returns the previously-published name of a parameter whose original (spec) name is
        /// <paramref name="originalName"/>, looked up in <paramref name="lastContractView"/>. When
        /// <paramref name="methodName"/> is supplied, the search is scoped to last-contract methods
        /// whose name matches it (allowing for a sync/async pair) so a parameter name shared across
        /// methods cannot cross-match. Returns null when no match exists.
        /// </summary>
        public static string? FindPreviousParameterName(
            TypeProvider? lastContractView,
            string originalName,
            string? methodName = null)
        {
            var lastContractMethods = lastContractView?.Methods;
            if (lastContractMethods is null || lastContractMethods.Count == 0)
            {
                return null;
            }

            IEnumerable<MethodProvider> scopedMethods = lastContractMethods
                .Where(m => MethodSignatureHelper.IsPublicApi(m.Signature));
            if (methodName != null)
            {
                scopedMethods = scopedMethods.Where(m =>
                    string.Equals(m.Signature.Name, methodName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(m.Signature.Name, methodName + "Async", StringComparison.OrdinalIgnoreCase));
            }

            return scopedMethods
                .SelectMany(method => method.Signature.Parameters)
                .FirstOrDefault(p => string.Equals(p.Name, originalName, StringComparison.OrdinalIgnoreCase))
                ?.Name;
        }

        internal static void RestorePreviousConstructorParameterNames(
            TypeProvider enclosingType,
            IReadOnlyList<ConstructorProvider> currentConstructors,
            IReadOnlyList<ConstructorProvider> candidateConstructors,
            IReadOnlyList<ConstructorProvider> previousConstructors)
        {
            const MethodSignatureModifiers privateProtected = MethodSignatureModifiers.Private | MethodSignatureModifiers.Protected;
            foreach (var previousConstructor in previousConstructors)
            {
                if (!MethodSignatureHelper.IsPublicApi(previousConstructor.Signature))
                {
                    continue;
                }

                var previousParameters = previousConstructor.Signature.Parameters;

                // An existing generated or custom signature already satisfies the published contract.
                if (candidateConstructors.Any(c => ParametersMatch(c.Signature.Parameters, previousParameters)))
                {
                    continue;
                }

                var currentConstructor = currentConstructors.FirstOrDefault(c =>
                    (MethodSignatureHelper.IsPublicApi(c.Signature.Modifiers)
                        || (c.Signature.Modifiers & privateProtected) == privateProtected)
                    && MethodSignatureBase.SignatureComparer.Equals(c.Signature, previousConstructor.Signature));
                if (currentConstructor is null)
                {
                    continue;
                }

                var currentParameters = currentConstructor.Signature.Parameters;

                // Keep parameter objects aligned with their values when restoring a permutation.
                var hasFullMatch = MethodSignatureHelper.TryMatchParameterOrder(
                    currentParameters, previousParameters, out var matchedParameters, out var conflictingPartialMatch, matchAttributes: false);
                if (!hasFullMatch && conflictingPartialMatch)
                {
                    CodeModelGenerator.Instance.Emitter.Info(
                        $"Could not preserve parameter names on constructor '{enclosingType.Name}' from the last contract; surviving input identities contradict positional restoration.",
                        BackCompatibilityChangeCategory.ParameterNamePreserved);
                    continue;
                }
                IReadOnlyList<ParameterProvider> restoredParameters = hasFullMatch ? matchedParameters : currentParameters;
                if (!restoredParameters.Select((p, i) => p.Type.AreNamesEqual(previousParameters[i].Type)).All(match => match))
                {
                    continue;
                }

                var retainedExactNames = restoredParameters
                    .Where(p => p.IsExactName)
                    .Select(p => p.Name)
                    .ToHashSet(StringComparer.Ordinal);
                var proposedNames = restoredParameters.Select((parameter, index) =>
                    parameter.IsExactName || retainedExactNames.Contains(previousParameters[index].Name)
                        ? parameter.Name : previousParameters[index].Name).ToArray();
                if (proposedNames.Distinct(StringComparer.Ordinal).Count() != proposedNames.Length)
                {
                    CodeModelGenerator.Instance.Emitter.Info(
                        $"Could not preserve parameter names on constructor '{enclosingType.Name}' from the last contract; the proposed names collide with a retained current or exact parameter name.",
                        BackCompatibilityChangeCategory.ParameterNamePreserved);
                    continue;
                }
                for (int i = 0; i < restoredParameters.Count; i++)
                {
                    var restoredName = previousParameters[i].Name;
                    if (string.Equals(restoredParameters[i].Name, restoredName, StringComparison.Ordinal)
                        || restoredParameters[i].IsExactName)
                    {
                        continue;
                    }

                    if (retainedExactNames.Contains(restoredName))
                    {
                        CodeModelGenerator.Instance.Emitter.Info(
                            $"Could not preserve parameter name '{restoredName}' at position {i} on constructor '{enclosingType.Name}' from the last contract; it collides with the exact name of another parameter.",
                            BackCompatibilityChangeCategory.ParameterNamePreserved);
                        continue;
                    }

                    CodeModelGenerator.Instance.Emitter.Debug(
                        $"Preserved parameter name '{restoredName}' at position {i} on constructor '{enclosingType.Name}' from last contract (instead of '{restoredParameters[i].Name}').",
                        BackCompatibilityChangeCategory.ParameterNamePreserved);
                    restoredParameters[i].Update(name: restoredName);
                }

                if (!currentParameters.SequenceEqual(restoredParameters, ReferenceEqualityComparer.Instance))
                {
                    // This(...) arguments were captured in the target constructor's original order.
                    foreach (var caller in currentConstructors)
                    {
                        if (caller.Signature.Initializer is not { IsBase: false } initializer ||
                            initializer.Arguments.Count != currentParameters.Count ||
                            !initializer.Arguments.Select((argument, index) =>
                                ReferenceEquals(argument, currentParameters[index].AsVariable()) ||
                                ReferenceEquals(argument, currentParameters[index].InitializationValue)).All(matches => matches))
                        {
                            continue;
                        }

                        var argumentByParameter = new Dictionary<ParameterProvider, ValueExpression>(ReferenceEqualityComparer.Instance);
                        for (int i = 0; i < currentParameters.Count; i++)
                        {
                            argumentByParameter.Add(currentParameters[i], initializer.Arguments[i]);
                        }
                        caller.Signature.Update(initializer: new ConstructorInitializer(false,
                            restoredParameters.Select(parameter => argumentByParameter[parameter]).ToArray()));
                        caller.Update(signature: caller.Signature);
                    }
                }
                currentConstructor.Signature.Update(parameters: [.. restoredParameters]);
                currentConstructor.Update(signature: currentConstructor.Signature);
            }
        }

        public static void RestorePreviousParameterNames(
            TypeProvider enclosingType,
            IReadOnlyList<MethodProvider> currentMethods)
        {
            var lastContractView = enclosingType.LastContractView;
            if (lastContractView?.Methods is not { Count: > 0 } previousMethods)
            {
                return;
            }

            foreach (var method in currentMethods)
            {
                // Custom partial declarations choose their names explicitly and take precedence over the last contract.
                if (method.IsPartialMethod)
                {
                    continue;
                }

                var modifiers = method.Signature.Modifiers;
                var isPublicOrProtected = modifiers.HasFlag(MethodSignatureModifiers.Public)
                    || modifiers.HasFlag(MethodSignatureModifiers.Protected);
                if (!isPublicOrProtected)
                {
                    continue;
                }

                var currentParameters = method.Signature.Parameters;
                var matchingPrevious = FindMethodWithSameSignatureIgnoringNames(previousMethods, method.Signature);

                if (matchingPrevious != null
                    && TryRestorePreviousParameterOrder(method, matchingPrevious.Signature))
                {
                    currentParameters = method.Signature.Parameters;
                }

                for (int i = 0; i < currentParameters.Count; i++)
                {
                    var parameter = currentParameters[i];
                    if (parameter.IsExactName)
                    {
                        continue;
                    }

                    string? preservedName = null;

                    var inputParameter = parameter.InputParameter;
                    if (inputParameter is not null && !parameter.IsContentParameter)
                    {
                        if (matchingPrevious != null)
                        {
                            preservedName = matchingPrevious.Signature.Parameters.FirstOrDefault(p =>
                                string.Equals(p.Name, inputParameter.OriginalName, StringComparison.OrdinalIgnoreCase))?.Name;
                        }
                        else
                        {
                            // Date/time inputs keep the legacy fallback even when their names also contain acronyms.
                            var hasAcronymRename = inputParameter.Name != inputParameter.Name.NormalizeCSharpAcronyms(useCamelCase: true);
                            if (!hasAcronymRename || inputParameter.Type.IsDateTimeInputType())
                            {
                                preservedName = FindPreviousParameterName(
                                    lastContractView, inputParameter.OriginalName, method.Signature.Name);
                            }
                        }
                    }

                    // Fall back to a positional match for synthesized parameters
                    if (string.IsNullOrEmpty(preservedName))
                    {
                        preservedName = matchingPrevious?.Signature.Parameters[i].Name;
                    }

                    // A casing-only difference is still a source-breaking rename for named arguments,
                    // so compare case-sensitively and restore the previously-published spelling.
                    if (string.IsNullOrEmpty(preservedName) || string.Equals(parameter.Name, preservedName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // Skip the rename when applying it would collide with another current parameter's
                    // name (e.g. two same-typed parameters whose order changed between the previous and
                    // current contracts, or a parameter whose exact name is retained above). A rename in
                    // that case would produce a duplicate parameter name and, for name-based argument
                    // lookups, silently wire the wrong value.
                    bool wouldCollide = false;
                    for (int j = 0; j < currentParameters.Count; j++)
                    {
                        if (j != i && string.Equals(currentParameters[j].Name, preservedName, StringComparison.Ordinal))
                        {
                            wouldCollide = true;
                            break;
                        }
                    }

                    if (wouldCollide)
                    {
                        continue;
                    }

                    CodeModelGenerator.Instance.Emitter.Debug(
                        $"Preserved parameter name '{preservedName}' on '{enclosingType.Name}.{method.Signature.Name}' from last contract (instead of '{parameter.Name}').",
                        BackCompatibilityChangeCategory.ParameterNamePreserved);
                    parameter.Update(name: preservedName);
                }
            }
        }

        /// <summary>
        /// Finds the last-contract method whose signature matches <paramref name="currentSignature"/> on
        /// method name plus parameter count and types (ignoring parameter names), or null when none.
        /// </summary>
        private static MethodProvider? FindMethodWithSameSignatureIgnoringNames(
            IReadOnlyList<MethodProvider> previousMethods,
            MethodSignature currentSignature)
        {
            foreach (var previousMethod in previousMethods)
            {
                if (!MethodSignatureHelper.IsPublicApi(previousMethod.Signature))
                {
                    continue;
                }

                if (MethodSignature.MethodSignatureComparer.Equals(currentSignature, previousMethod.Signature))
                {
                    return previousMethod;
                }
            }

            return null;
        }

        /// <summary>
        /// Restores the previous parameter order on <paramref name="methodToReorder"/> in place
        /// (updating XML docs). Returns true when a change was made.
        /// </summary>
        public static bool TryRestorePreviousParameterOrder(
            MethodProvider methodToReorder,
            MethodSignature previousSignature)
        {
            var currentSignature = methodToReorder.Signature;
            if (methodToReorder.IsPartialMethod
                || !MethodSignatureHelper.TryMatchParameterOrder(currentSignature.Parameters, previousSignature.Parameters, out var reorderedParameters))
            {
                return false;
            }

            bool orderChanged = false;
            for (int i = 0; i < reorderedParameters.Length; i++)
            {
                if (!ReferenceEquals(currentSignature.Parameters[i], reorderedParameters[i]))
                {
                    orderChanged = true;
                    break;
                }
            }
            if (!orderChanged)
            {
                return false;
            }

            for (int i = 0; i < reorderedParameters.Length; i++)
            {
                var matchingParam = reorderedParameters[i];
                var previousParam = previousSignature.Parameters[i];
                if (matchingParam.DefaultValue is not null
                    && previousParam.DefaultValue is not null)
                {
                    matchingParam.Update(defaultValue: previousParam.DefaultValue);
                }
            }

            var updatedSignature = new MethodSignature(
                currentSignature.Name,
                currentSignature.Description,
                currentSignature.Modifiers,
                currentSignature.ReturnType,
                currentSignature.ReturnDescription,
                reorderedParameters,
                currentSignature.Attributes,
                currentSignature.GenericArguments,
                currentSignature.GenericParameterConstraints,
                currentSignature.ExplicitInterface,
                currentSignature.NonDocumentComment);

            UpdateXmlDocProviderForParamReorder(methodToReorder.XmlDocs, updatedSignature);
            methodToReorder.Update(signature: updatedSignature, xmlDocProvider: methodToReorder.XmlDocs);

            return true;
        }

        private static void UpdateXmlDocProviderForParamReorder(
            XmlDocProvider xmlDocs,
            MethodSignature updatedSignature)
        {
            var paramDocsByName = xmlDocs.Parameters.ToDictionary(s => s.Parameter.Name);
            var reorderedParamDocs = new List<XmlDocParamStatement>(updatedSignature.Parameters.Count);

            foreach (var param in updatedSignature.Parameters)
            {
                if (paramDocsByName.TryGetValue(param.Name, out var paramDoc))
                {
                    reorderedParamDocs.Add(paramDoc);
                }
            }

            if (reorderedParamDocs.Count == xmlDocs.Parameters.Count &&
                !reorderedParamDocs.SequenceEqual(xmlDocs.Parameters))
            {
                xmlDocs.Update(parameters: reorderedParamDocs);
            }
        }

        /// <summary>
        /// Adds hidden back-compat overloads for public/protected methods whose signature changed in a
        /// recoverable way relative to the last contract: either one or more new optional non-body
        /// parameters were added, or a value-type parameter's nullability was removed (<c>T?</c> became
        /// <c>T</c>). Both scenarios are detected in a single scan of the current methods so they are not
        /// re-classified once per scenario, and each produces a hidden overload reproducing the
        /// previously-published signature that delegates to the current method. When both scenarios apply
        /// to the same previous signature, the new-optional-parameter overload is preferred because it
        /// forwards the shared parameters directly rather than unwrapping a nullable value type.
        /// </summary>
        public static void AddBackCompatOverloads(TypeProvider enclosingType, List<MethodProvider> methods)
        {
            if (enclosingType.LastContractView?.Methods is not { Count: > 0 } previousMethods)
            {
                return;
            }

            var currentMethods = enclosingType.CustomCodeView?.Methods is { } customMethods
                ? methods.Concat(customMethods)
                : methods;

            if (!currentMethods.Any())
            {
                return;
            }

            var currentMethodsByName = new Dictionary<string, List<MethodProvider>>();
            foreach (var method in currentMethods)
            {
                if (!currentMethodsByName.TryGetValue(method.Signature.Name, out var bucket))
                {
                    bucket = [];
                    currentMethodsByName[method.Signature.Name] = bucket;
                }
                bucket.Add(method);
            }

            foreach (var previousMethod in previousMethods)
            {
                var previousSignature = previousMethod.Signature;
                if (previousSignature.Modifiers.HasFlag(MethodSignatureModifiers.Abstract) ||
                    !MethodSignatureHelper.IsPublicApi(previousSignature) ||
                    !currentMethodsByName.TryGetValue(previousSignature.Name, out var candidates))
                {
                    continue;
                }

                bool previousStillExists = false;
                MethodProvider? newOptionalMatch = null;
                MethodProvider? nullabilityMatch = null;
                MethodProvider? optionalityMatch = null;

                foreach (var candidate in candidates)
                {
                    var candidateSignature = candidate.Signature;
                    bool candidateIsAccessible = MethodSignatureHelper.IsPublicApi(candidateSignature.Modifiers);

                    if (candidateSignature.Modifiers.HasFlag(MethodSignatureModifiers.Static)
                        != previousSignature.Modifiers.HasFlag(MethodSignatureModifiers.Static))
                    {
                        continue;
                    }

                    if (MethodSignature.MethodSignatureComparer.Equals(candidateSignature, previousSignature))
                    {
                        if (candidateIsAccessible && IsSingleNullableParameterOptionalToRequired(previousSignature, candidateSignature))
                        {
                            optionalityMatch = candidate;
                        }
                        else
                        {
                            previousStillExists = true;
                        }
                        break;
                    }

                    // The remaining scenarios add a public/protected shim, so only accessible candidates matter.
                    if (!candidateIsAccessible)
                    {
                        continue;
                    }

                    if (newOptionalMatch is null && HasNewOptionalNonBodyParametersOnly(previousSignature, candidateSignature))
                    {
                        newOptionalMatch = candidate;
                    }

                    if (nullabilityMatch is null && HasRelaxedNullableValueTypeParametersOnly(previousSignature, candidateSignature))
                    {
                        nullabilityMatch = candidate;
                    }
                }

                if (previousStillExists)
                {
                    continue;
                }

                // Prefer, in order: the optionality-restoration overload (identical types, a nullable
                // parameter became required), then the new-optional-parameter overload (forwards shared
                // parameters directly), then the nullability overload (which unwraps the previously-nullable
                // value type with .Value).
                bool canAddNewOptional = newOptionalMatch is not null;
                if (optionalityMatch is null && !canAddNewOptional && nullabilityMatch is null)
                {
                    continue;
                }

                if (IsMethodRemovalAcceptedInBaseline(enclosingType, previousSignature))
                {
                    continue;
                }

                var (overload, category, reason) = true switch
                {
                    _ when optionalityMatch is not null => (
                        BuildOptionalityRestorationOverload(enclosingType, previousMethod, optionalityMatch),
                        BackCompatibilityChangeCategory.SvcMethodParameterOptionalityRestorationOverloadAdded,
                        "to restore a nullable parameter that changed from optional to required relative to the last contract."),
                    _ when canAddNewOptional => (
                        BuildNewOptionalParameterOverload(enclosingType, previousMethod, newOptionalMatch!),
                        BackCompatibilityChangeCategory.SvcMethodNewOptionalParameterOverloadAdded,
                        "to handle new optional parameter(s) introduced relative to the last contract."),
                    _ => (
                        BuildChangedParameterNullabilityOverload(enclosingType, previousMethod, nullabilityMatch!),
                        BackCompatibilityChangeCategory.SvcMethodParameterNullabilityChangeOverloadAdded,
                        "to preserve a parameter whose nullability was removed relative to the last contract."),
                };

                // Do not add if the new overload would be identical to an existing method
                if (candidates.Any(c => MethodSignatureBase.SignatureComparer.Equals(c.Signature, overload.Signature)))
                {
                    continue;
                }

                if (optionalityMatch is not null
                    && candidates.Any(c => HasSameRequiredParameterTypes(c.Signature, overload.Signature)))
                {
                    continue;
                }

                ApplyCurrentExperimentalMetadata(
                    enclosingType,
                    overload,
                    optionalityMatch ?? newOptionalMatch ?? nullabilityMatch!);
                candidates.Add(overload);
                methods.Add(overload);
                CodeModelGenerator.Instance.Emitter.Debug(
                    $"Added back-compat overload for '{enclosingType.Name}.{previousSignature.Name}' {reason}",
                    category);
            }
        }

        private static void ApplyCurrentExperimentalMetadata(TypeProvider enclosingType, MethodProvider overload, MethodProvider currentMethod)
        {
            var customMethod = currentMethod.IsPartialMethod
                ? enclosingType.CustomCodeView?.Methods.FirstOrDefault(
                    method => MethodSignatureBase.SignatureComparer.Equals(method.Signature, currentMethod.Signature))
                : null;
            var attribute = customMethod?.Signature.Attributes.FirstOrDefault(ExperimentalApiHelpers.IsExperimentalAttribute)
                ?? currentMethod.Signature.Attributes.FirstOrDefault(ExperimentalApiHelpers.IsExperimentalAttribute);

            // Graduation and custom partial attributes follow the current API, not the last contract.
            overload.Signature.Update(attributes:
            [
                .. overload.Signature.Attributes.Where(a => !ExperimentalApiHelpers.IsExperimentalAttribute(a)),
                .. attribute is null ? Array.Empty<AttributeStatement>() : [attribute]
            ]);
            overload.Update(suppressions: ExperimentalApiHelpers.MergeSuppressions(overload.Suppressions, currentMethod.Suppressions));
        }

        // Returns true when both signatures have the same return type (matched by name); a null return type
        // matches only another null return type. Compares in both directions so that a return type whose
        // (possibly generic) parts are unresolved in the customization compilation still matches by name.
        private static bool ReturnTypesMatch(MethodSignature previous, MethodSignature current)
        {
            if (previous.ReturnType is null || current.ReturnType is null)
            {
                return previous.ReturnType is null && current.ReturnType is null;
            }

            return previous.ReturnType.AreNamesEqual(current.ReturnType) || current.ReturnType.AreNamesEqual(previous.ReturnType);
        }

        private static bool HasSameRequiredParameterTypes(MethodSignatureBase a, MethodSignatureBase b)
        {
            var requiredA = a.Parameters.Where(p => p.DefaultValue is null).ToList();
            var requiredB = b.Parameters.Where(p => p.DefaultValue is null).ToList();
            if (requiredA.Count != requiredB.Count)
            {
                return false;
            }

            for (int i = 0; i < requiredA.Count; i++)
            {
                var typeA = requiredA[i].Type;
                var typeB = requiredB[i].Type;
                if (typeA.IsNullable != typeB.IsNullable
                    || (!typeA.AreNamesEqual(typeB) && !typeB.AreNamesEqual(typeA)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Returns true when <paramref name="currentSignature"/> contains all parameters of
        /// <paramref name="previousSignature"/> in the same relative order (matched by variable name and
        /// type) with the same return type, every "extra" current parameter is optional, and none of the
        /// extras are body parameters.
        /// </summary>
        public static bool HasNewOptionalNonBodyParametersOnly(
            MethodSignature previousSignature,
            MethodSignature currentSignature)
        {
            if (currentSignature.Parameters.Count <= previousSignature.Parameters.Count)
            {
                return false;
            }

            if (!ReturnTypesMatch(previousSignature, currentSignature))
            {
                return false;
            }

            // Walk current parameters and ensure previous parameters appear in the same relative order
            // (matched by variable name and type), with every "extra" parameter being optional and non-body.
            int previousIndex = 0;
            for (int currentIndex = 0; currentIndex < currentSignature.Parameters.Count; currentIndex++)
            {
                var currentParam = currentSignature.Parameters[currentIndex];

                if (previousIndex < previousSignature.Parameters.Count)
                {
                    var previousParam = previousSignature.Parameters[previousIndex];
                    if (currentParam.Name.ToVariableName() == previousParam.Name.ToVariableName() &&
                        currentParam.Type.AreNamesEqual(previousParam.Type))
                    {
                        previousIndex++;
                        continue;
                    }
                }

                if (currentParam.DefaultValue is null)
                {
                    return false;
                }

                if (currentParam.Location is ParameterLocation.Body or ParameterLocation.Unknown)
                {
                    return false;
                }
            }

            return previousIndex == previousSignature.Parameters.Count;
        }

        private static MethodProvider BuildNewOptionalParameterOverload(
            TypeProvider enclosingType,
            MethodProvider previousMethod,
            MethodProvider currentMethod)
        {
            var previousSignature = previousMethod.Signature;
            var currentSignature = currentMethod.Signature;

            var previousParametersByName = new Dictionary<string, ParameterProvider>();
            foreach (var parameter in previousSignature.Parameters)
            {
                previousParametersByName.TryAdd(parameter.Name.ToVariableName(), parameter);
            }

            // Build the delegating call: forward each previous parameter and pass default for the new ones.
            // Named argument syntax cannot be combined with 'ref'/'out', so when any parameter is passed by
            // reference every argument is forwarded positionally instead (the arguments are already built in
            // the current method's parameter order).
            bool hasByRefParameter = currentSignature.Parameters.Any(p => p.IsRef || p.IsOut);

            var arguments = new List<ValueExpression>(currentSignature.Parameters.Count);
            var nullGuards = new List<MethodBodyStatement>();
            foreach (var currentParam in currentSignature.Parameters)
            {
                var variableName = currentParam.Name.ToVariableName();
                ValueExpression value = previousParametersByName.TryGetValue(variableName, out var previousParam)
                    ? ForwardParameter(previousParam, currentParam.Type, nullGuards)
                    : currentParam.DefaultValue ?? Default;

                AddForwardedArgument(arguments, currentParam, value, hasByRefParameter);
            }

            var body = BuildDelegatingBody(enclosingType, currentSignature, arguments, nullGuards);

            // Preserve the previous parameter optionality when every previous parameter is required in the
            // current method: the current method then cannot bind a call that omits a trailing parameter, so
            // this hidden overload can keep its optional defaults without creating an ambiguous call site,
            // and callers that omitted an optional parameter still compile. Otherwise the defaults are
            // stripped (BuildBackCompatMethodSignature does this) to avoid an ambiguous call with the current
            // method over a shared optional parameter (e.g. a trailing optional CancellationToken); in that
            // case the current method itself still serves the omitting callers.
            int requiredCurrentParameterCount = currentSignature.Parameters.Count(p => p.DefaultValue is null);
            var preservedDefaults = requiredCurrentParameterCount >= previousSignature.Parameters.Count
                ? previousSignature.Parameters.Select(p => p.DefaultValue).ToArray()
                : null;

            // The shim delegates without awaiting, so it must not be declared 'async'.
            var signature = MethodSignatureHelper.BuildBackCompatMethodSignature(previousSignature, hideMethod: true, shouldNotBeAsync: true);

            if (preservedDefaults is not null)
            {
                for (int i = 0; i < signature.Parameters.Count; i++)
                {
                    signature.Parameters[i].DefaultValue = preservedDefaults[i];
                }
            }

            return new MethodProvider(
                signature,
                body,
                enclosingType,
                BuildOverloadXmlDocs(currentMethod, signature, enclosingType));
        }

        // Forwards a previous parameter to the current method. When the parameter's value-type nullability
        // was removed (T? -> T) it is unwrapped with .Value and a null-guard is appended (T? does not
        // implicitly convert to T, and the guard turns a null argument into a clear ArgumentNullException);
        // otherwise it is forwarded unchanged.
        private static ValueExpression ForwardParameter(
            ParameterProvider previousParam,
            CSharpType currentParamType,
            List<MethodBodyStatement> nullGuards)
        {
            if (IsNullabilityRelaxedValueType(previousParam.Type, currentParamType))
            {
                nullGuards.Add(ArgumentSnippets.AssertNotNull(previousParam));
                return previousParam.Property(nameof(Nullable<int>.Value));
            }

            return previousParam;
        }

        private static void AddForwardedArgument(
            List<ValueExpression> arguments,
            ParameterProvider currentParam,
            ValueExpression value,
            bool hasByRefParameter)
        {
            if (hasByRefParameter)
            {
                arguments.Add(currentParam.IsRef || currentParam.IsOut
                    ? value.AsArgument(isRef: currentParam.IsRef, isOut: currentParam.IsOut)
                    : value);
            }
            else
            {
                var argumentName = currentParam.AsVariable().Declaration.RequestedName;
                arguments.Add(PositionalReference(argumentName, value));
            }
        }

        // Builds the shim body that forwards to the current method: any argument null-guards followed by the
        // delegating call (returned directly, or terminated for a void return).
        private static MethodBodyStatement BuildDelegatingBody(
            TypeProvider enclosingType,
            MethodSignature currentSignature,
            IReadOnlyList<ValueExpression> arguments,
            List<MethodBodyStatement>? nullGuards = null)
        {
            var invocationTarget = currentSignature.Modifiers.HasFlag(MethodSignatureModifiers.Static)
                ? Static(enclosingType.Type)
                : This;
            var delegatingCall = invocationTarget.Invoke(currentSignature.Name, arguments);
            var returnType = currentSignature.ReturnType;
            bool returnsVoid = returnType is null || (returnType.IsFrameworkType && returnType.FrameworkType == typeof(void));
            MethodBodyStatement delegatingStatement = returnsVoid
                ? delegatingCall.Terminate()
                : Return(delegatingCall);

            if (nullGuards is { Count: > 0 })
            {
                nullGuards.Add(delegatingStatement);
                return nullGuards;
            }

            return delegatingStatement;
        }

        // Builds a hidden (EditorBrowsable.Never) overload signature from a previous signature, replacing
        // its parameters and clearing the 'async' modifier (the shim delegates without awaiting).
        private static MethodSignature BuildHiddenOverloadSignature(
            MethodSignature previousSignature,
            IReadOnlyList<ParameterProvider> parameters)
        {
            return new MethodSignature(
                previousSignature.Name,
                previousSignature.Description,
                previousSignature.Modifiers & ~MethodSignatureModifiers.Async,
                previousSignature.ReturnType,
                previousSignature.ReturnDescription,
                parameters,
                Attributes: [new(typeof(EditorBrowsableAttribute), FrameworkEnumValue(EditorBrowsableState.Never))]);
        }

        /// <summary>
        /// Returns true when <paramref name="currentSignature"/> has the same name, parameter count, and
        /// return type as <paramref name="previousSignature"/>, every parameter matches by name and type,
        /// and at least one parameter differs only in that a nullable value type (<c>T?</c>) became its
        /// non-nullable form (<c>T</c>).
        /// </summary>
        public static bool HasRelaxedNullableValueTypeParametersOnly(
            MethodSignature previousSignature,
            MethodSignature currentSignature)
        {
            if (previousSignature.Parameters.Count != currentSignature.Parameters.Count)
            {
                return false;
            }

            if (!ReturnTypesMatch(previousSignature, currentSignature))
            {
                return false;
            }

            bool foundNullabilityChange = false;
            for (int i = 0; i < currentSignature.Parameters.Count; i++)
            {
                var previousParam = previousSignature.Parameters[i];
                var currentParam = currentSignature.Parameters[i];

                if (previousParam.Name.ToVariableName() != currentParam.Name.ToVariableName())
                {
                    return false;
                }

                // An unchanged parameter (identical type, including nullability).
                if (previousParam.Type.IsNullable == currentParam.Type.IsNullable &&
                    previousParam.Type.AreNamesEqual(currentParam.Type))
                {
                    continue;
                }

                // A value-type parameter whose nullability was removed (T? -> T).
                if (IsNullabilityRelaxedValueType(previousParam.Type, currentParam.Type))
                {
                    // A ref/out parameter cannot be forwarded through .Value
                    if (currentParam.IsRef || currentParam.IsOut || previousParam.IsRef || previousParam.IsOut)
                    {
                        return false;
                    }

                    foundNullabilityChange = true;
                    continue;
                }

                // Any other difference disqualifies the method from this scenario.
                return false;
            }

            return foundNullabilityChange;
        }

        private static bool IsNullabilityRelaxedValueType(CSharpType previousType, CSharpType currentType)
        {
            if (previousType is not { IsValueType: true, IsNullable: true })
            {
                return false;
            }

            // The current parameter resolved to the non-nullable value type. Compare names in both
            // directions so a type that is unresolved in the customization compilation still matches by name.
            if (currentType is { IsValueType: true, IsNullable: false })
            {
                return previousType.AreNamesEqual(currentType) || currentType.AreNamesEqual(previousType);
            }

            return !currentType.IsNullable
               && !currentType.IsFrameworkType
               && string.IsNullOrEmpty(currentType.Namespace)
               && currentType.Name == previousType.Name;
        }

        private static MethodProvider BuildChangedParameterNullabilityOverload(
            TypeProvider enclosingType,
            MethodProvider previousMethod,
            MethodProvider currentMethod)
        {
            var previousSignature = previousMethod.Signature;
            var currentSignature = currentMethod.Signature;

            // Making the changed (nullability-relaxed) parameter required avoids an ambiguous call site
            // with the current (non-nullable) method, but that is only necessary when the current
            // parameter is itself optional. When the current parameter is required, the previous optional
            // default is preserved: the current required overload wins for concrete values while this
            // optional overload still binds for omitted/null callers, so omit-callers do not break.
            // To keep a valid required-before-optional ordering, strip defaults from every parameter up to
            // and including the last one that must become required.
            int lastRequiredIndex = -1;
            for (int i = 0; i < previousSignature.Parameters.Count; i++)
            {
                if (IsNullabilityRelaxedValueType(previousSignature.Parameters[i].Type, currentSignature.Parameters[i].Type)
                    && currentSignature.Parameters[i].DefaultValue is not null)
                {
                    lastRequiredIndex = i;
                }
            }

            var shimParameters = new ParameterProvider[previousSignature.Parameters.Count];
            for (int i = 0; i < shimParameters.Length; i++)
            {
                var previousParam = previousSignature.Parameters[i];
                shimParameters[i] = PartialMethodCustomization.CloneParameterWithName(
                    previousParam,
                    previousParam.Name,
                    removeDefault: i <= lastRequiredIndex);
            }

            // Build the delegating call, unwrapping each previously-nullable value-type argument with .Value
            // (guarded first) to match the current non-nullable parameter type.
            bool hasByRefParameter = currentSignature.Parameters.Any(p => p.IsRef || p.IsOut);
            var arguments = new List<ValueExpression>(currentSignature.Parameters.Count);
            var nullGuards = new List<MethodBodyStatement>();
            for (int i = 0; i < currentSignature.Parameters.Count; i++)
            {
                var currentParam = currentSignature.Parameters[i];
                var value = ForwardParameter(shimParameters[i], currentParam.Type, nullGuards);
                AddForwardedArgument(arguments, currentParam, value, hasByRefParameter);
            }

            var body = BuildDelegatingBody(enclosingType, currentSignature, arguments, nullGuards);
            var signature = BuildHiddenOverloadSignature(previousSignature, shimParameters);

            return new MethodProvider(
                signature,
                body,
                enclosingType,
                BuildOverloadXmlDocs(currentMethod, signature, enclosingType));
        }

        // Given two signatures already known to have equal parameter count and types (including nullability),
        // e.g. verified via MethodSignatureComparer, returns true when their only difference is
        // that exactly one nullable parameter changed from optional to required and dropping it in a
        // reduced-arity overload stays unambiguous (its type differs from every other parameter's type).
        internal static bool IsSingleNullableParameterOptionalToRequired(
            MethodSignature previousSignature,
            MethodSignature currentSignature)
        {
            if (!ReturnTypesMatch(previousSignature, currentSignature))
            {
                return false;
            }

            int becameRequiredIndex = -1;
            for (int i = 0; i < currentSignature.Parameters.Count; i++)
            {
                var previousParam = previousSignature.Parameters[i];
                var currentParam = currentSignature.Parameters[i];

                if (previousParam.Name.ToVariableName() != currentParam.Name.ToVariableName())
                {
                    return false;
                }

                if (previousParam.DefaultValue is not null && currentParam.DefaultValue is null)
                {
                    // Only a nullable parameter is in scope, and only a single one so the reduced-arity
                    // overload stays unambiguous.
                    if (!currentParam.Type.IsNullable || becameRequiredIndex != -1)
                    {
                        return false;
                    }
                    becameRequiredIndex = i;
                }
            }

            if (becameRequiredIndex == -1)
            {
                return false;
            }

            // The reduced-arity overload drops the became-required parameter; a single positional argument
            // could bind to both overloads if any remaining parameter shares its (underlying) type.
            var droppedType = currentSignature.Parameters[becameRequiredIndex].Type;
            for (int i = 0; i < currentSignature.Parameters.Count; i++)
            {
                if (i != becameRequiredIndex && droppedType.AreNamesEqual(currentSignature.Parameters[i].Type))
                {
                    return false;
                }
            }

            return true;
        }

        private static MethodProvider BuildOptionalityRestorationOverload(
            TypeProvider enclosingType,
            MethodProvider previousMethod,
            MethodProvider currentMethod)
        {
            var previousSignature = previousMethod.Signature;
            var currentSignature = currentMethod.Signature;

            // Find the single nullable parameter that changed from optional to required.
            int droppedIndex = -1;
            for (int i = 0; i < currentSignature.Parameters.Count; i++)
            {
                if (previousSignature.Parameters[i].DefaultValue is not null && currentSignature.Parameters[i].DefaultValue is null)
                {
                    droppedIndex = i;
                    break;
                }
            }

            var droppedParameter = previousSignature.Parameters[droppedIndex];

            // The overload reproduces the previous signature without the dropped parameter, preserving the
            // previous optionality of the remaining parameters.
            var shimParameters = previousSignature.Parameters.Where((_, i) => i != droppedIndex).ToList();

            // Delegate to the current (required) method, supplying the dropped parameter's previous default.
            bool hasByRefParameter = currentSignature.Parameters.Any(p => p.IsRef || p.IsOut);
            var arguments = new List<ValueExpression>(currentSignature.Parameters.Count);
            for (int i = 0; i < currentSignature.Parameters.Count; i++)
            {
                var currentParam = currentSignature.Parameters[i];
                ValueExpression value = i == droppedIndex
                    ? droppedParameter.DefaultValue ?? Default
                    : previousSignature.Parameters[i];
                AddForwardedArgument(arguments, currentParam, value, hasByRefParameter);
            }

            var body = BuildDelegatingBody(enclosingType, currentSignature, arguments);
            var signature = BuildHiddenOverloadSignature(previousSignature, shimParameters);

            return new MethodProvider(
                signature,
                body,
                enclosingType,
                BuildOverloadXmlDocs(currentMethod, signature, enclosingType));
        }

        // Released XML has already been flattened by NamedTypeSymbolProvider. Use the current
        // documentation, binding parameter tags/references to the shim without mutating either method.
        private static XmlDocProvider BuildOverloadXmlDocs(
            MethodProvider currentMethod,
            MethodSignature signature,
            TypeProvider enclosingType)
        {
            var docs = currentMethod.XmlDocs;
            var parametersByName = signature.Parameters.ToDictionary(p => p.Name.ToVariableName());
            var parameterDocsByName = docs.Parameters.ToDictionary(p => p.Parameter.Name.ToVariableName());
            var parameters = new List<XmlDocParamStatement>();
            foreach (var parameter in signature.Parameters)
            {
                if (parameterDocsByName.TryGetValue(parameter.Name.ToVariableName(), out var parameterDoc))
                {
                    parameters.Add(new XmlDocParamStatement(parameter, parameterDoc.Lines, [.. parameterDoc.InnerStatements]));
                }
            }

            var exceptions = new List<XmlDocExceptionStatement>();
            foreach (var exceptionDoc in docs.Exceptions)
            {
                var remaining = exceptionDoc.Parameters
                    .Select(p => parametersByName.GetValueOrDefault(p.Name.ToVariableName()))
                    .OfType<ParameterProvider>()
                    .ToArray();

                if (exceptionDoc.Parameters.Count > 0 && remaining.Length == 0)
                {
                    continue;
                }

                exceptions.Add(exceptionDoc.WithParameters(remaining));
            }

            // The shim can validate more than its target, notably before unwrapping T? to T.
            foreach (var exceptionDoc in MethodProviderHelpers.BuildXmlDocs(signature, enclosingType).Exceptions)
            {
                AddValidationException(exceptionDoc);
            }
            var currentParametersByName = currentMethod.Signature.Parameters.ToDictionary(p => p.Name.ToVariableName());
            var unwrappedParameters = signature.Parameters.Where(p =>
                currentParametersByName.TryGetValue(p.Name.ToVariableName(), out var currentParameter)
                && IsNullabilityRelaxedValueType(p.Type, currentParameter.Type)).ToArray();
            if (unwrappedParameters.Length > 0)
            {
                AddValidationException(new XmlDocExceptionStatement(typeof(ArgumentNullException), unwrappedParameters));
            }

            return new XmlDocProvider(docs.Summary, parameters, exceptions, docs.Returns, docs.Inherit);

            void AddValidationException(XmlDocExceptionStatement exceptionDoc)
            {
                var documentedParameters = exceptions.Where(e => e.ExceptionType == exceptionDoc.ExceptionType)
                    .SelectMany(e => e.Parameters).ToHashSet();
                var missingParameters = exceptionDoc.Parameters.Where(p => !documentedParameters.Contains(p)).ToArray();
                if (missingParameters.Length > 0)
                {
                    exceptions.Add(exceptionDoc.WithParameters(missingParameters));
                }
            }
        }
    }
}
