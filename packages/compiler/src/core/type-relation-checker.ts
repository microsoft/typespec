import { MultiKeyMap } from "../utils/misc.js";
import type { Checker } from "./checker.js";
import { walkPropertiesInherited } from "./checker.js";
import { compilerAssert } from "./diagnostics.js";
import { getEntityName, getTypeName } from "./helpers/type-name-utils.js";
import {
  getMaxItemsAsNumeric,
  getMaxLengthAsNumeric,
  getMaxValueAsNumeric,
  getMaxValueExclusiveAsNumeric,
  getMinItemsAsNumeric,
  getMinLengthAsNumeric,
  getMinValueAsNumeric,
  getMinValueExclusiveAsNumeric,
} from "./intrinsic-type-state.js";
import type { CompilerDiagnostics } from "./messages.js";
import { createDiagnostic } from "./messages.js";
import { numericRanges } from "./numeric-ranges.js";
import type { Numeric } from "./numeric.js";
import type { Program } from "./program.js";
import {
  isArrayModelType,
  isNeverType,
  isTypeRefType,
  isUnknownType,
  isValue,
  isVoidType,
} from "./type-utils.js";
import type {
  ArrayModelType,
  ArrayValue,
  Diagnostic,
  DiagnosticReport,
  Entity,
  Enum,
  FunctionType,
  IndeterminateEntity,
  MixedFunctionParameter,
  MixedParameterConstraint,
  Model,
  ModelIndexer,
  ModelProperty,
  Namespace,
  Node,
  NumericLiteral,
  Scalar,
  StringLiteral,
  StringTemplate,
  Tuple,
  Type,
  Union,
  Value,
} from "./types.js";
import { NoTarget, SyntaxKind } from "./types.js";

export interface TypeRelation {
  isTypeAssignableTo(
    source: Entity | IndeterminateEntity,
    target: Entity,
    diagnosticTarget: Entity | Node,
  ): [boolean, readonly Diagnostic[]];

  isValueOfType(
    source: Value,
    target: Type,
    diagnosticTarget: Entity | Node,
  ): [boolean, readonly Diagnostic[]];

  isReflectionType(type: Type): type is Model & { name: ReflectionTypeName };

  areScalarsRelated(source: Scalar, target: Scalar): boolean;
}

enum Related {
  false = 0,
  true = 1,
  maybe = 2,
}

interface TypeRelationError {
  code:
    | "unassignable"
    | "property-unassignable"
    | "missing-index"
    | "property-required"
    | "missing-property"
    | "unexpected-property"
    | "parameter-required";
  messageId?: string;
  message: string;
  children: readonly TypeRelationError[];
  target: Entity | Node;
  /** If the first error and it has a child show the child error at this target instead */
  skipIfFirst?: boolean;
}

/**
 * Result of a relation check.
 *
 * The errors are cached together with the result: returning a cached `Related.false` without its
 * errors would make callers like {@link areModelsRelated} see a failure with nothing to report and
 * turn it back into a success.
 */
type RelationResult = [Related, readonly TypeRelationError[]];

/**
 * Cache of the relation between two entities for the duration of a single top level check.
 *
 * It doubles as the guard that makes recursive types terminate: a relation is seeded with
 * {@link Related.maybe} before its members are walked, so a cycle coming back to the same pair
 * resolves optimistically instead of recursing forever.
 */
type RelationCache = MultiKeyMap<[Entity | IndeterminateEntity, Entity], RelationResult>;

function createRelationCache(): RelationCache {
  return new MultiKeyMap<[Entity | IndeterminateEntity, Entity], RelationResult>();
}

/**
 * Mapping from the reflection models to Type["kind"] value
 */
const ReflectionNameToKind = {
  Enum: "Enum",
  EnumMember: "EnumMember",
  Interface: "Interface",
  Model: "Model",
  ModelProperty: "ModelProperty",
  Namespace: "Namespace",
  Operation: "Operation",
  Scalar: "Scalar",
  StringTemplate: "StringTemplate",
  TemplateParameter: "TemplateParameter",
  Tuple: "Tuple",
  Union: "Union",
  UnionVariant: "UnionVariant",
} as const satisfies Record<string, Type["kind"]>;

type ReflectionTypeName = keyof typeof ReflectionNameToKind;

export function createTypeRelationChecker(program: Program, checker: Checker): TypeRelation {
  return {
    isTypeAssignableTo,
    isValueOfType,
    isReflectionType,
    areScalarsRelated,
  };

  /**
   * Check if the source type can be assigned to the target type.
   * @param source Source type
   * @param target Target type
   * @param diagnosticTarget Target for the diagnostic, unless something better can be inferred.
   */
  function isTypeAssignableTo(
    source: Entity | IndeterminateEntity,
    target: Entity,
    diagnosticTarget: Entity | Node,
  ): [boolean, readonly Diagnostic[]] {
    const [related, errors] = isTypeAssignableToInternal(
      source,
      target,
      diagnosticTarget,
      createRelationCache(),
    );
    return [related === Related.true, convertErrorsToDiagnostics(errors, diagnosticTarget)];
  }

  function isTargetChildOf(target: Entity | Node, base: Entity | Node) {
    const errorNode: Node =
      "kind" in target && typeof target.kind === "number" ? target : (target as any).node;
    const baseNode: Node =
      "kind" in base && typeof base.kind === "number" ? base : (base as any).node;
    let currentNode: Node | undefined = errorNode;
    while (currentNode) {
      if (currentNode === baseNode) {
        return true;
      }
      currentNode = currentNode.parent;
    }
    return false;
  }

  function convertErrorsToDiagnostics(
    errors: readonly TypeRelationError[],
    diagnosticBase: Entity | Node,
  ): readonly Diagnostic[] {
    return errors.flatMap((x) => convertErrorToDiagnostic(x, diagnosticBase));
  }

  function combineErrorMessage(error: TypeRelationError): string {
    let message = error.message;
    let current = error.children[0];
    let indent = "  ";
    while (current !== undefined) {
      message += current.message
        .split("\n")
        .map((line) => `\n${indent}${line}`)
        .join("");
      indent += "  ";
      current = current.children[0];
    }
    return message;
  }

  function flattenErrors(
    error: TypeRelationError,
    diagnosticBase: Entity | Node,
  ): TypeRelationError[] {
    if (!isTargetChildOf(error.target, diagnosticBase)) {
      return [{ ...error, target: diagnosticBase }];
    }
    if (error.children.length === 0) {
      return [error];
    }
    return error.children.flatMap((x) => flattenErrors(x, error.target));
  }
  function convertErrorToDiagnostic(
    error: TypeRelationError,
    diagnosticBase: Entity | Node,
  ): Diagnostic[] {
    const flattened = flattenErrors(error, diagnosticBase);
    return flattened.map((error) => {
      const messageBase =
        error.skipIfFirst && error.children.length > 0 ? error.children[0] : error;
      const message = combineErrorMessage(messageBase);

      return {
        severity: "error",
        code: error.code,
        message: message,
        target: error.target,
      };
    });
  }

  /**
   * Check if the given Value type is of the given type.
   * @param source Value
   * @param target Target type
   * @param diagnosticTarget Target for the diagnostic, unless something better can be inferred.
   */
  function isValueOfType(
    source: Value,
    target: Type,
    diagnosticTarget: Entity | Node,
  ): [boolean, readonly Diagnostic[]] {
    const [related, errors] = isValueOfTypeInternal(
      source,
      target,
      diagnosticTarget,
      createRelationCache(),
    );
    return [related === Related.true, convertErrorsToDiagnostics(errors, diagnosticTarget)];
  }

  function isTypeAssignableToInternal(
    source: Entity | IndeterminateEntity,
    target: Entity,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): RelationResult {
    const cached = relationCache.get([source, target]);
    if (cached !== undefined) {
      return cached;
    }
    const result = isTypeAssignableToWorker(source, target, diagnosticTarget, relationCache);
    relationCache.set([source, target], result);
    return result;
  }

  function isTypeAssignableToWorker(
    source: Entity | IndeterminateEntity,
    target: Entity,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    if (
      "kind" in source &&
      (source.kind === "TemplateParameter" || source.kind === "TemplateParameterAccess")
    ) {
      source = source.constraint ?? checker.anyType;
    }
    if (target.entityKind === "Indeterminate") {
      target = target.type;
    }

    if (source === target) return [Related.true, []];

    if (isValue(target)) {
      return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }
    if (source.entityKind === "Indeterminate") {
      return isIndeterminateEntityAssignableTo(source, target, diagnosticTarget, relationCache);
    }

    if (target.entityKind === "MixedParameterConstraint") {
      return isAssignableToMixedParameterConstraint(
        source,
        target,
        diagnosticTarget,
        relationCache,
      );
    }

    if (isValue(source) || (source.entityKind === "MixedParameterConstraint" && source.valueType)) {
      return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }
    if (source.entityKind === "MixedParameterConstraint") {
      return isTypeAssignableToInternal(source.type!, target, diagnosticTarget, relationCache);
    }

    // Reflection declarations represent their named kind, not their implementation's Model kind.
    const sourceKind = isReflectionType(source) ? ReflectionNameToKind[source.name] : source.kind;
    if (isReflectionType(target)) {
      return sourceKind === ReflectionNameToKind[target.name] || isNeverType(source)
        ? [Related.true, []]
        : [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }

    const isSimpleTypeRelated = isSimpleTypeAssignableTo(source, target, relationCache);
    if (isSimpleTypeRelated === true) {
      return [Related.true, []];
    } else if (isSimpleTypeRelated === false) {
      return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }

    if (source.kind === "Union") {
      // Seed the relation before walking the variants: a union can reach itself
      // (`union Foo { self: Foo }`) and would otherwise recurse forever.
      relationCache.set([source, target], [Related.maybe, []]);
      for (const variant of source.variants.values()) {
        const [variantAssignable] = isTypeAssignableToInternal(
          variant.type,
          target,
          diagnosticTarget,
          relationCache,
        );
        if (!variantAssignable) {
          return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
        }
      }
      return [Related.true, []];
    }

    if (source.kind === "Model" && sourceKind !== "Model" && target.kind === "Model") {
      return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }

    if (
      target.kind === "Model" &&
      source.kind === "Model" &&
      target.name !== "object" &&
      target.indexer === undefined &&
      source.indexer &&
      source.indexer.key.name === "integer"
    ) {
      return [
        Related.false,
        [
          createTypeRelationError({
            code: "missing-index",
            format: {
              indexType: getTypeName(source.indexer.key),
              sourceType: getTypeName(target),
            },
            diagnosticTarget,
          }),
        ],
      ];
    } else if (target.kind === "Model" && isArrayModelType(target) && source.kind === "Model") {
      if (isArrayModelType(source)) {
        return hasIndexAndIsAssignableTo(
          source,
          target as Model & { indexer: ModelIndexer },
          diagnosticTarget,
          relationCache,
        );
      } else {
        // For other models just fallback to unassignable
        return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
      }
    } else if (target.kind === "Model" && source.kind === "Model") {
      return areModelsRelated(source, target, diagnosticTarget, relationCache);
    } else if (target.kind === "Model" && isArrayModelType(target) && source.kind === "Tuple") {
      return isTupleAssignableToArray(source, target, diagnosticTarget, relationCache);
    } else if (target.kind === "Tuple" && source.kind === "Tuple") {
      return isTupleAssignableToTuple(source, target, diagnosticTarget, relationCache);
    } else if (target.kind === "Union") {
      return isAssignableToUnion(source, target, diagnosticTarget, relationCache);
    } else if (target.kind === "Enum") {
      return isAssignableToEnum(source, target, diagnosticTarget);
    } else if (target.kind === "FunctionType") {
      return isAssignableToFunctionType(source, target, diagnosticTarget, relationCache);
    }

    return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
  }

  function isIndeterminateEntityAssignableTo(
    indeterminate: IndeterminateEntity,
    target: Type | MixedParameterConstraint,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    const [typeRelated, typeDiagnostics] = isTypeAssignableToInternal(
      indeterminate.type,
      target,
      diagnosticTarget,
      relationCache,
    );
    if (typeRelated) {
      return [Related.true, []];
    }

    if (target.entityKind === "MixedParameterConstraint" && target.valueType) {
      const [valueRelated] = isTypeAssignableToInternal(
        indeterminate.type,
        target.valueType,
        diagnosticTarget,
        relationCache,
      );

      if (valueRelated) {
        return [Related.true, []];
      }
    }

    return [Related.false, typeDiagnostics];
  }

  function isAssignableToValueType(
    source: Entity,
    target: Type,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    if (!isValue(source)) {
      return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }

    return isValueOfTypeInternal(source, target, diagnosticTarget, relationCache);
  }

  function isAssignableToMixedParameterConstraint(
    source: Entity,
    target: MixedParameterConstraint,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    if ("entityKind" in source && source.entityKind === "MixedParameterConstraint") {
      if (source.type && target.type) {
        const [variantAssignable, diagnostics] = isTypeAssignableToInternal(
          source.type,
          target.type,
          diagnosticTarget,
          relationCache,
        );
        if (variantAssignable === Related.false) {
          return [Related.false, diagnostics];
        }
        return [Related.true, []];
      }
      if (source.valueType && target.valueType) {
        const [variantAssignable, diagnostics] = isTypeAssignableToInternal(
          source.valueType,
          target.valueType,
          diagnosticTarget,
          relationCache,
        );
        if (variantAssignable === Related.false) {
          return [Related.false, diagnostics];
        }
        return [Related.true, []];
      }
      return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }

    if (target.type) {
      const [related] = isTypeAssignableToInternal(
        source,
        target.type,
        diagnosticTarget,
        relationCache,
      );
      if (related) {
        return [Related.true, []];
      }
    }
    if (target.valueType) {
      const [related] = isAssignableToValueType(
        source,
        target.valueType,
        diagnosticTarget,
        relationCache,
      );
      if (related) {
        return [Related.true, []];
      }
    }
    return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
  }

  /** Check if the value is assignable to the given type. */
  function isValueOfTypeInternal(
    source: Value,
    target: Type,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    return isTypeAssignableToInternal(source.type, target, diagnosticTarget, relationCache);
  }

  function isReflectionType(type: Type): type is Model & { name: ReflectionTypeName } {
    return (
      type.kind === "Model" &&
      Object.hasOwn(ReflectionNameToKind, type.name) &&
      type.namespace?.name === "Reflection" &&
      type.namespace?.namespace?.name === "TypeSpec" &&
      type.namespace?.namespace?.namespace?.name === ""
    );
  }

  function isRelatedToScalar(
    source: Type,
    target: Scalar,
    relationCache: RelationCache,
  ): boolean | undefined {
    switch (source.kind) {
      case "Number":
        return isNumericLiteralRelatedTo(source, target);
      case "String":
      case "StringTemplate":
        return isStringLiteralRelatedTo(source, target);
      case "Boolean":
        return areScalarsRelated(target, checker.getStdType("boolean"));
      case "Scalar":
        return areScalarsRelated(source, target, relationCache);
      case "Union":
        return undefined;
      default:
        return false;
    }
  }

  function areScalarsRelated(
    source: Scalar,
    target: Scalar,
    relationCache?: RelationCache,
  ): boolean {
    if (isTypeRefType(program, target)) {
      if (!isTypeRefType(program, source)) return false;
      relationCache ??= createRelationCache();
      relationCache.set([source, target], [Related.maybe, []]);
      const [related] = isTypeAssignableToInternal(
        source.templateMapper?.args[0] ?? checker.unknownType,
        target.templateMapper?.args[0] ?? checker.unknownType,
        source,
        relationCache,
      );
      return related !== Related.false;
    }

    let current: Scalar | undefined = source;
    while (current) {
      if (current === target) {
        return true;
      }

      current = current.baseScalar;
    }
    return false;
  }

  function isSimpleTypeAssignableTo(
    source: Type,
    target: Type,
    relationCache: RelationCache,
  ): boolean | undefined {
    if (isNeverType(source)) return true;
    if (isVoidType(target)) return isVoidType(source);
    if (isUnknownType(target)) return true;

    if (target.kind === "Scalar") {
      return isRelatedToScalar(source, target, relationCache);
    }

    if (source.kind === "Scalar" && target.kind === "Model") {
      return false;
    }
    if (target.kind === "String") {
      return (
        (source.kind === "String" && source.value === target.value) ||
        (source.kind === "StringTemplate" && source.stringValue === target.value)
      );
    }
    if (target.kind === "StringTemplate" && target.stringValue) {
      return (
        (source.kind === "String" && source.value === target.stringValue) ||
        (source.kind === "StringTemplate" && source.stringValue === target.stringValue)
      );
    }
    if (target.kind === "Number") {
      return source.kind === "Number" && target.value === source.value;
    }

    return undefined;
  }

  function isAssignableToFunctionType(
    source: Type,
    target: FunctionType,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    if (source.kind !== "FunctionType") {
      return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }

    const { parameters: sourceParameters, returnType: sourceReturnType } = source;
    const { parameters: targetParameters, returnType: targetReturnType } = target;

    // Check that target parameters assignable to source parameters (contravariant relation)
    const [parametersAssignable, parameterErrors] = areParametersAssignable(
      targetParameters,
      sourceParameters,
      diagnosticTarget,
      relationCache,
    );

    // Check that source return type is assignable to target return type (covariant relation)
    const [returnTypeAssignable, returnTypeErrors] = isAssignableToMixedParameterConstraint(
      sourceReturnType,
      targetReturnType,
      diagnosticTarget,
      relationCache,
    );

    const related = returnTypeAssignable === Related.true && parametersAssignable === Related.true;

    return related
      ? [Related.true, []]
      : [
          Related.false,
          wrapUnassignableErrors(source, target, [...parameterErrors, ...returnTypeErrors]),
        ];
  }

  /**
   * Checks if a set of source parameter constraints are assignable to a set of target parameter constraints.
   *
   * This function assumes the directionality of source -> target has already been adjusted for contravariance. To check if
   * a function F1 is assignable to F2, check that F2.parameters are assignable to F1.parameters.
   *
   * @param sourceParameters
   * @param targetParameters
   * @param diagnosticTarget
   * @param relationCache
   */
  function areParametersAssignable(
    sourceParameters: readonly MixedFunctionParameter[],
    targetParameters: readonly MixedFunctionParameter[],
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    const queue = sourceParameters.slice();
    const errors: TypeRelationError[] = [];

    for (const targetParam of targetParameters) {
      if (targetParam.rest) {
        // Target is a rest parameter, so all remaining source parameters must be assignable to the rest parameter type.
        const restElementType = getArrayElementType(targetParam.type);

        for (const sourceParam of queue) {
          if (sourceParam.rest) {
            // Source is also a rest parameter, so its element type must be assignable to the target rest element type.
            const sourceRestElementType = getArrayElementType(sourceParam.type);

            const [assignable, innerErrors] = isTypeAssignableToInternal(
              sourceRestElementType,
              restElementType,
              diagnosticTarget,
              relationCache,
            );

            // Assignability check can terminate here, since nothing can follow a rest parameter.
            return assignable === Related.true
              ? [Related.true, []]
              : [Related.false, [...errors, ...innerErrors]];
          } else {
            const [assignable, innerErrors] = isTypeAssignableToInternal(
              sourceParam.type,
              restElementType,
              diagnosticTarget,
              relationCache,
            );

            if (!assignable) {
              errors.push(...innerErrors);
            }
          }
        }

        // Assignability check can again terminate here, because the target parameter was a rest parameter and we have drained
        // both source and target parameters.
        return errors.length === 0 ? [Related.true, []] : [Related.false, errors];
      } else {
        // Target is not a rest parameter.
        const nextSourceParam = queue.shift();

        if (!nextSourceParam) {
          if (!targetParam.optional) {
            // No more source params, but target param is required.
            errors.push(
              createTypeRelationError({
                code: "parameter-required",
                messageId: "missing",
                format: {
                  paramName: targetParam.name,
                },
                diagnosticTarget,
              }),
            );
          }
        } else {
          if (nextSourceParam.rest) {
            if (!targetParam.optional) {
              // Rest parameters are effectively optional for satisfying non-rest target parameters, so this is an error.
              errors.push(
                createTypeRelationError({
                  code: "parameter-required",
                  messageId: "rest-to-required",
                  format: {
                    paramName: nextSourceParam.name,
                  },
                  diagnosticTarget,
                }),
              );
            }
            // Source is a rest parameter, so its element type must be assignable to the target parameter type.
            const sourceRestElementType = getArrayElementType(nextSourceParam.type);
            const [assignable, innerErrors] = isTypeAssignableToInternal(
              sourceRestElementType,
              targetParam.type,
              diagnosticTarget,
              relationCache,
            );

            if (!assignable) {
              errors.push(...innerErrors);
            }

            queue.unshift(nextSourceParam); // Put it back since it can be used for subsequent target parameters as well.
          } else {
            if (nextSourceParam.optional && !targetParam.optional) {
              // Source parameter is optional and cannot satisfy required target parameter.
              errors.push(
                createTypeRelationError({
                  code: "parameter-required",
                  format: {
                    paramName: nextSourceParam.name,
                  },
                  diagnosticTarget,
                }),
              );
            }

            // Source is a normal parameter
            const [assignable, innerErrors] = isTypeAssignableToInternal(
              nextSourceParam.type,
              targetParam.type,
              diagnosticTarget,
              relationCache,
            );

            if (!assignable) {
              errors.push(...innerErrors);
            }
          }
        }
      }
    }

    return errors.length === 0 ? [Related.true, []] : [Related.false, errors];

    function getArrayElementType(constraint: MixedParameterConstraint): MixedParameterConstraint {
      // There are two cases:
      // - constraint has `type` only: there's only a type constraint
      // - constraint has `valueType` only: there's only a value constraint

      compilerAssert(
        (constraint.type || constraint.valueType) && (!constraint.type || !constraint.valueType),
        "Mixed parameter rest constraint cannot have both type and value constraints.",
      );

      if (constraint.type) {
        compilerAssert(
          constraint.type.kind === "Model" && isArrayModelType(constraint.type),
          "Expected rest parameter type constraint to be an array type.",
        );
        return {
          entityKind: "MixedParameterConstraint",
          node: constraint.node,
          type: constraint.type.indexer.value,
        };
      } else {
        compilerAssert(
          constraint.valueType &&
            constraint.valueType.kind === "Model" &&
            isArrayModelType(constraint.valueType),
          "Mixed parameter rest constraint must have either type or value constraint.",
        );

        return {
          entityKind: "MixedParameterConstraint",
          node: constraint.node,
          valueType: constraint.valueType.indexer.value,
        };
      }
    }
  }

  function isNumericLiteralRelatedTo(source: NumericLiteral, target: Scalar | ModelProperty) {
    if (
      target.kind === "Scalar" &&
      !isNumericAssignableToNumericScalar(source.numericValue, target)
    ) {
      return false;
    }
    const min = getMinValueAsNumeric(program, target);
    const max = getMaxValueAsNumeric(program, target);
    const minExclusive = getMinValueExclusiveAsNumeric(program, target);
    const maxExclusive = getMaxValueExclusiveAsNumeric(program, target);
    if (min && source.numericValue.lt(min)) {
      return false;
    }
    if (minExclusive && source.numericValue.lte(minExclusive)) {
      return false;
    }
    if (max && source.numericValue.gt(max)) {
      return false;
    }

    if (maxExclusive && source.numericValue.gte(maxExclusive)) {
      return false;
    }
    return true;
  }

  function isNumericAssignableToNumericScalar(source: Numeric, target: Scalar) {
    // if the target does not derive from numeric, then it can't be assigned a numeric literal
    if (!areScalarsRelated(target, checker.getStdType("numeric"))) {
      return false;
    }

    // With respect to literal assignability a custom numeric scalar is
    // equivalent to its nearest TypeSpec.* base. Adjust target accordingly.
    while (!target.namespace || !isTypeSpecNamespace(target.namespace)) {
      compilerAssert(
        target.baseScalar,
        "Should not be possible to be derived from TypeSpec.numeric and not have a base when not in TypeSpec namespace.",
      );
      target = target.baseScalar;
    }

    if (target.name === "numeric") return true;
    if (target.name === "decimal") return true;
    if (target.name === "decimal128") return true;

    const isInt = source.isInteger;
    if (target.name === "integer") return isInt;
    if (target.name === "float") return true;

    if (!(target.name in numericRanges)) return false;
    const [low, high, options] = numericRanges[target.name as keyof typeof numericRanges];
    return source.gte(low) && source.lte(high) && (!options.int || isInt);
  }

  function isStringLiteralRelatedTo(
    source: StringLiteral | StringTemplate,
    target: Scalar | ModelProperty,
  ) {
    if (target.kind === "Scalar" && !areScalarsRelated(target, checker.getStdType("string"))) {
      return false;
    }
    const value = source.kind === "StringTemplate" ? source.stringValue : source.value;
    if (value === undefined) {
      return true;
    }
    // Length and item bounds are integers. BigInt preserves large bounds and treats -0 and 0e1 as zero.
    const min = getMinLengthAsNumeric(program, target)?.asBigInt();
    const max = getMaxLengthAsNumeric(program, target)?.asBigInt();
    return (min == null || value.length >= min) && (max == null || value.length <= max);
  }

  function checkPropertyConstraints(
    source: ModelProperty,
    target: ModelProperty,
  ): TypeRelationError | undefined {
    const type = source.type;
    if (type.kind === "Tuple") {
      return checkTupleLength(type, target, source);
    }
    if (
      (type.kind === "Number" && !isNumericLiteralRelatedTo(type, target)) ||
      ((type.kind === "String" || type.kind === "StringTemplate") &&
        !isStringLiteralRelatedTo(type, target))
    ) {
      return createUnassignableDiagnostic(type, target, source);
    }
    return undefined;
  }

  function areModelsRelated(
    source: Model,
    target: Model,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    relationCache.set([source, target], [Related.maybe, []]);
    const errors: TypeRelationError[] = [];
    const remainingProperties = new Map(source.properties);

    for (const prop of walkPropertiesInherited(target)) {
      const sourceProperty = getProperty(source, prop.name);
      if (sourceProperty === undefined) {
        if (!prop.optional) {
          errors.push(
            createTypeRelationError({
              code: "missing-property",
              format: {
                propertyName: prop.name,
                sourceType: getTypeName(source),
                targetType: getTypeName(target),
              },
              diagnosticTarget: source,
            }),
          );
        }
      } else {
        remainingProperties.delete(prop.name);

        if (sourceProperty.optional && !prop.optional) {
          errors.push(
            createTypeRelationError({
              code: "property-required",
              format: {
                propName: prop.name,
                targetType: getTypeName(target),
              },
              diagnosticTarget,
            }),
          );
        }
        const [related, propErrors] = isTypeAssignableToInternal(
          sourceProperty.type,
          prop.type,
          diagnosticTarget,
          relationCache,
        );
        if (!related) {
          errors.push(...wrapUnassignablePropertyErrors(sourceProperty, propErrors));
        } else if (source.node?.kind === SyntaxKind.ObjectLiteral) {
          // Properties with the same type can have different constraints, so check them
          // separately from the cached relation between the two property types.
          const error = checkPropertyConstraints(sourceProperty, prop);
          if (error) {
            errors.push(...wrapUnassignablePropertyErrors(sourceProperty, [error]));
          }
        }
      }
    }

    if (target.indexer) {
      const [_, indexerDiagnostics] = arePropertiesAssignableToIndexer(
        remainingProperties,
        target.indexer.value,
        diagnosticTarget,
        relationCache,
      );
      errors.push(...indexerDiagnostics);

      // For anonymous models we don't need an indexer
      if (source.name !== "" && target.indexer.key.name !== "integer") {
        const [related, indexDiagnostics] = hasIndexAndIsAssignableTo(
          source,
          target as any,
          diagnosticTarget,
          relationCache,
        );
        if (!related) {
          errors.push(...indexDiagnostics);
        }
      }
    } else if (shouldCheckExcessProperties(source)) {
      for (const [propName, prop] of remainingProperties) {
        if (shouldCheckExcessProperty(prop)) {
          errors.push(
            createTypeRelationError({
              code: "unexpected-property",
              format: {
                propertyName: propName,
                type: getEntityName(target),
              },
              diagnosticTarget: prop,
            }),
          );
        }
      }
    }

    if (errors.length === 0) {
      return [Related.true, []];
    } else {
      return [Related.false, wrapUnassignableErrors(source, target, errors)];
    }
  }

  /** If we should check for excess properties on the given model. */
  function shouldCheckExcessProperties(model: Model) {
    return model.node?.kind === SyntaxKind.ObjectLiteral;
  }
  /** If we should check for this specific property */
  function shouldCheckExcessProperty(prop: ModelProperty) {
    return (
      prop.node?.kind === SyntaxKind.ObjectLiteralProperty && prop.node.parent === prop.model?.node
    );
  }

  function getProperty(model: Model, name: string): ModelProperty | undefined {
    return (
      model.properties.get(name) ??
      (model.baseModel !== undefined ? getProperty(model.baseModel, name) : undefined)
    );
  }

  function arePropertiesAssignableToIndexer(
    properties: Map<string, ModelProperty>,
    indexerConstaint: Type,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    for (const prop of properties.values()) {
      const [related, diagnostics] = isTypeAssignableToInternal(
        prop.type,
        indexerConstaint,
        diagnosticTarget,
        relationCache,
      );
      if (!related) {
        return [Related.false, diagnostics];
      }
    }

    return [Related.true, []];
  }

  /** Check that the source model has an index, the index key match and the value of the source index is assignable to the target index. */
  function hasIndexAndIsAssignableTo(
    source: Model,
    target: Model & { indexer: ModelIndexer },
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    if (source.indexer === undefined || source.indexer.key !== target.indexer.key) {
      return [
        Related.false,
        [
          createTypeRelationError({
            code: "missing-index",
            format: {
              indexType: getTypeName(target.indexer.key),
              sourceType: getTypeName(source),
            },
            diagnosticTarget,
          }),
        ],
      ];
    }
    return isTypeAssignableToInternal(
      source.indexer.value!,
      target.indexer.value,
      diagnosticTarget,
      relationCache,
    );
  }

  function checkTupleLength(
    source: Tuple,
    target: ArrayModelType | ModelProperty,
    diagnosticTarget: Entity | Node,
  ): TypeRelationError | undefined {
    const minItems = getMinItemsAsNumeric(program, target)?.asBigInt();
    const maxItems = getMaxItemsAsNumeric(program, target)?.asBigInt();
    if (minItems != null && source.values.length < minItems) {
      return createUnassignableDiagnostic(
        source,
        target,
        diagnosticTarget,
        `Source has ${source.values.length} element(s) but target requires ${minItems.toString()}.`,
      );
    }
    if (maxItems != null && source.values.length > maxItems) {
      return createUnassignableDiagnostic(
        source,
        target,
        diagnosticTarget,
        `Source has ${source.values.length} element(s) but target only allows ${maxItems.toString()}.`,
      );
    }
    return undefined;
  }

  function isTupleAssignableToArray(
    source: Tuple,
    target: ArrayModelType,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    const error = checkTupleLength(source, target, diagnosticTarget);
    if (error) {
      return [Related.false, [error]];
    }
    for (const item of source.values) {
      const [related, diagnostics] = isTypeAssignableToInternal(
        item,
        target.indexer.value!,
        diagnosticTarget,
        relationCache,
      );
      if (!related) {
        return [Related.false, diagnostics];
      }
    }
    return [Related.true, []];
  }

  function isTupleAssignableToTuple(
    source: Tuple | ArrayValue,
    target: Tuple,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, readonly TypeRelationError[]] {
    if (source.values.length !== target.values.length) {
      return [
        Related.false,
        [
          createUnassignableDiagnostic(
            source,
            target,
            diagnosticTarget,
            `Source has ${source.values.length} element(s) but target requires ${target.values.length}.`,
          ),
        ],
      ];
    }
    for (const [index, sourceItem] of source.values.entries()) {
      const targetItem = target.values[index];
      const [related, diagnostics] = isTypeAssignableToInternal(
        sourceItem,
        targetItem,
        diagnosticTarget,
        relationCache,
      );
      if (!related) {
        return [Related.false, diagnostics];
      }
    }
    return [Related.true, []];
  }

  function isAssignableToUnion(
    source: Type,
    target: Union,
    diagnosticTarget: Entity | Node,
    relationCache: RelationCache,
  ): [Related, TypeRelationError[]] {
    if (source.kind === "UnionVariant" && source.union === target) {
      return [Related.true, []];
    }
    // Seed the relation before walking the variants: a union can reach itself
    // (`union Foo { self: Foo }`) and would otherwise recurse forever. Being assignable to a union
    // means being assignable to at least one of its variants, so coming back to the same pair
    // brings no new information and is resolved as unrelated.
    relationCache.set(
      [source, target],
      [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]],
    );
    for (const option of target.variants.values()) {
      const [related] = isTypeAssignableToInternal(
        source,
        option.type,
        diagnosticTarget,
        relationCache,
      );
      if (related) {
        return [Related.true, []];
      }
    }
    return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
  }

  function isAssignableToEnum(
    source: Type,
    target: Enum,
    diagnosticTarget: Entity | Node,
  ): [Related, TypeRelationError[]] {
    switch (source.kind) {
      case "Enum":
        if (source === target) {
          return [Related.true, []];
        } else {
          return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
        }
      case "EnumMember":
        if (source.enum === target) {
          return [Related.true, []];
        } else {
          return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
        }
      default:
        return [Related.false, [createUnassignableDiagnostic(source, target, diagnosticTarget)]];
    }
  }

  function isTypeSpecNamespace(
    namespace: Namespace,
  ): namespace is Namespace & { name: "TypeSpec"; namespace: Namespace } {
    return (
      namespace.name === "TypeSpec" && namespace.namespace === checker.getGlobalNamespaceType()
    );
  }
}

// #region Helpers
interface TypeRelationErrorInit<
  C extends TypeRelationError["code"],
  M extends keyof CompilerDiagnostics[C],
> {
  code: C;
  messageId?: M;
  diagnosticTarget: Entity | Node;
  format: DiagnosticReport<CompilerDiagnostics, C, M>["format"];
  details?: string;
  skipIfFirst?: boolean;
}

function wrapUnassignableErrors(
  source: Entity,
  target: Entity,
  errors: readonly TypeRelationError[],
): readonly TypeRelationError[] {
  const error = createUnassignableDiagnostic(source, target, source);
  error.children = errors;
  return [error];
}
function wrapUnassignablePropertyErrors(
  source: ModelProperty,
  errors: readonly TypeRelationError[],
): readonly TypeRelationError[] {
  const error = createTypeRelationError({
    code: "property-unassignable",
    diagnosticTarget: source,
    format: {
      propName: source.name,
    },
    skipIfFirst: true,
  });
  error.children = errors;
  return [error];
}
function createTypeRelationError<
  const C extends TypeRelationError["code"],
  M extends keyof CompilerDiagnostics[C] = "default",
>({
  code,
  messageId,
  format,
  details,
  diagnosticTarget,
  skipIfFirst,
}: TypeRelationErrorInit<C, M>): TypeRelationError {
  const diag = createDiagnostic({
    code: code as any,
    messageId,
    format: format,
    target: NoTarget,
  });

  return {
    code: code,
    message: details ? `${diag.message}\n  ${details}` : diag.message,
    target: diagnosticTarget,
    skipIfFirst,
    children: [],
  };
}

function createUnassignableDiagnostic(
  source: Entity,
  target: Entity,
  diagnosticTarget: Entity | Node,
  details?: string,
): TypeRelationError {
  return createTypeRelationError({
    code: "unassignable",
    format: {
      sourceType: getEntityName(source),
      targetType: getEntityName(target),
    },
    diagnosticTarget,
    details,
  });
}
// #endregion
