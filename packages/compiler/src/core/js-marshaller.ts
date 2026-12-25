import { $ } from "../typekit/index.js";
import { compilerAssert } from "./diagnostics.js";
import { numericRanges } from "./numeric-ranges.js";
import { isNumeric, Numeric, numericAsNumberOrNull } from "./numeric.js";
import type { Program } from "./program.js";
import type {
  ArrayValue,
  MarshalledValue,
  NumericValue,
  ObjectValue,
  ObjectValuePropertyDescriptor,
  Scalar,
  TemplateValue,
  Type,
  Value,
} from "./types.js";

export function marshalTypeForJs<T extends Value | TemplateValue>(
  value: T,
  valueConstraint: Type | undefined,
): MarshalledValue<T> {
  switch (value.valueKind) {
    case "BooleanValue":
    case "StringValue":
      return value.value as any;
    case "NumericValue":
      return numericValueToJs(value, valueConstraint) as any;
    case "ObjectValue":
      return objectValueToJs(value) as any;
    case "ArrayValue":
      return arrayValueToJs(value) as any;
    case "NullValue":
    case "TemplateValue":
      return null as any;
    case "ScalarValue":
    case "EnumValue":
    case "Function":
    case "TypeRefValue":
      return value as any;
    default:
      compilerAssert(
        false,
        `Cannot marshal value of kind '${(value satisfies never as Value).valueKind}' to JS.`,
      );
  }
}

function isNumericScalar(scalar: Scalar) {
  let current: Scalar | undefined = scalar;

  while (current) {
    if (current.name === "numeric" && current.namespace?.name === "TypeSpec") {
      return true;
    }
    current = current.baseScalar;
  }
  return false;
}

export function canNumericConstraintBeJsNumber(type: Type | undefined): boolean {
  if (type === undefined) return true;
  switch (type.kind) {
    case "Scalar":
      if (isNumericScalar(type)) {
        return numericRanges[type.name as keyof typeof numericRanges]?.[2].isJsNumber;
      } else {
        return true;
      }
    case "Union":
      return [...type.variants.values()].every((x) => canNumericConstraintBeJsNumber(x.type));
    default:
      return true;
  }
}

function isUnconstrained(type: Type | undefined): boolean {
  if (type === undefined) return true;
  switch (type.kind) {
    case "Intrinsic":
      return type.name === "unknown";
    case "Union":
      return [...type.variants.values()].some((x) => isUnconstrained(x.type));
    default:
      return false;
  }
}

function numericValueToJs(type: NumericValue, valueConstraint: Type | undefined): number | Numeric {
  const canBeANumber = canNumericConstraintBeJsNumber(valueConstraint);
  if (canBeANumber) {
    const asNumber = numericAsNumberOrNull(type.value);
    // `unknown` (or no constraint) does not promise a JS number, so keep the exact value.
    if (asNumber === null && isUnconstrained(valueConstraint)) {
      return type.value;
    }
    compilerAssert(
      asNumber !== null,
      `Numeric value '${type.value.toString()}' is not able to convert to a number without losing precision.`,
    );
    return asNumber;
  }
  return type.value;
}

function objectValueToJs(type: ObjectValue): Record<string, unknown> {
  // Object.fromEntries defines every member as an own property, so special names
  // like `__proto__` or `constructor` never interact with Object.prototype.
  return Object.fromEntries(
    [...type.properties].map(([key, value]) => [key, marshalTypeForJs(value.value, undefined)]),
  );
}
function arrayValueToJs(type: ArrayValue) {
  return type.values.map((x) => marshalTypeForJs(x, undefined));
}

export function unmarshalJsToValue(
  program: Program,
  value: unknown,
  onInvalid: (value: unknown) => void,
): Value | null {
  if (
    typeof value === "object" &&
    value !== null &&
    "entityKind" in value &&
    value.entityKind === "Value"
  ) {
    return value as Value;
  }

  if (value === null || value === undefined) {
    return {
      entityKind: "Value",
      valueKind: "NullValue",
      value: null,
      type: program.checker.nullType,
    };
  } else if (typeof value === "boolean") {
    const boolean = program.checker.getStdType("boolean");
    return {
      entityKind: "Value",
      valueKind: "BooleanValue",
      value,
      type: boolean,
      scalar: boolean,
    };
  } else if (typeof value === "string") {
    const string = program.checker.getStdType("string");
    return {
      entityKind: "Value",
      valueKind: "StringValue",
      value,
      type: string,
      scalar: string,
    };
  } else if (typeof value === "number" || isNumeric(value)) {
    const numeric = typeof value === "number" ? Numeric(String(value)) : value;
    const numericType = program.checker.getStdType("numeric");
    return {
      entityKind: "Value",
      valueKind: "NumericValue",
      value: numeric,
      type: $(program).literal.createNumeric(value),
      scalar: numericType,
    };
  } else if (Array.isArray(value)) {
    const values: Value[] = [];
    const uniqueTypes = new Set<Type>();

    for (const item of value) {
      const itemValue = unmarshalJsToValue(program, item, onInvalid);

      if (itemValue) {
        values.push(itemValue);
        uniqueTypes.add(itemValue.type);
      }
    }

    return {
      entityKind: "Value",
      valueKind: "ArrayValue",
      type: $(program).array.create($(program).union.create([...uniqueTypes])),
      values,
    };
  } else if (typeof value === "object" && !("entityKind" in value)) {
    const properties: Map<string, ObjectValuePropertyDescriptor> = new Map();
    for (const [key, val] of Object.entries(value)) {
      const propertyValue = unmarshalJsToValue(program, val, onInvalid);
      if (propertyValue) {
        properties.set(key, { name: key, value: propertyValue });
      }
    }
    return {
      entityKind: "Value",
      valueKind: "ObjectValue",
      properties,
      type: $(program).model.create({
        properties: Object.fromEntries(
          [...properties.entries()].map(
            ([k, v]) =>
              [k, $(program).modelProperty.create({ name: k, type: v.value.type })] as const,
          ),
        ),
      }),
    };
  } else {
    onInvalid(value);
    return null;
  }
}
