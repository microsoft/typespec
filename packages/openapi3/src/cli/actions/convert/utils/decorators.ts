import { printIdentifier } from "@typespec/compiler";
import type { ExtensionKey } from "@typespec/openapi";
import type {
  Extensions,
  OpenAPI3Parameter,
  OpenAPI3Schema,
  OpenAPIParameter3_2,
  OpenAPISchema3_1,
  OpenAPISchema3_2,
  Refable,
  SupportedOpenAPISchema,
} from "../../../../types.js";
import { getStringType, stringLiteral } from "../generators/common.js";
import type { TSValue, TypeSpecDecorator, TypeSpecDirective } from "../interfaces.js";
import type { Context } from "./context.js";

const validLocations = ["header", "query", "path", "cookie"];
const extensionDecoratorName = "extension";

export function getExtensions(element: Extensions): TypeSpecDecorator[] {
  const decorators: TypeSpecDecorator[] = [];

  for (const key of Object.keys(element)) {
    if (isExtensionKey(key)) {
      // Handle x-ms-list extension specially
      if (key === "x-ms-list" && element[key] === true) {
        decorators.push({
          name: "list",
          args: [],
        });
      }

      decorators.push({
        name: extensionDecoratorName,
        args: [key, normalizeObjectValue(element[key])],
      });
    }
  }

  return decorators;
}

function getPagingLinkDecorators(schema: OpenAPI3Schema | OpenAPISchema3_1 | OpenAPISchema3_2) {
  const decorators: TypeSpecDecorator[] = [];

  // Map of x-ms-list-*-link extensions to their corresponding TypeSpec decorators
  const linkExtensions = {
    "x-ms-list-prev-link": "prevLink",
    "x-ms-list-next-link": "nextLink",
    "x-ms-list-first-link": "firstLink",
    "x-ms-list-last-link": "lastLink",
  } as const;

  for (const [extensionKey, decoratorName] of Object.entries(linkExtensions)) {
    const extensionValue = (schema as any)[extensionKey];
    if (extensionValue === true) {
      decorators.push({
        name: decoratorName,
        args: [],
      });
    }
  }

  return decorators;
}

function normalizeObjectValue(source: unknown): string | number | object | TSValue {
  if (source !== null && typeof source === "object") {
    const result = createTSValueFromObjectValue(source);
    if (result) {
      return result;
    }
  }
  return source as string | number;
}

function isExtensionKey(key: string): key is ExtensionKey {
  return key.startsWith("x-");
}

export function getParameterDecorators(
  parameter: OpenAPI3Parameter | OpenAPIParameter3_2,
  context?: Context,
) {
  const decorators: TypeSpecDecorator[] = [];

  decorators.push(...getExtensions(parameter));

  // Add @offset decorator if x-ms-list-offset extension is true
  const xMsListOffset = (parameter as any)["x-ms-list-offset"];
  if (xMsListOffset === true) {
    decorators.push({ name: "offset", args: [] });
  }

  // The `spaceDelimited`/`pipeDelimited` query parameter styles are represented in TypeSpec
  // via the `@encode` decorator with `ArrayEncoding` rather than as part of `@query`'s options.
  const arrayEncoding = getArrayEncodingDecorator(parameter);
  if (arrayEncoding) {
    decorators.push(arrayEncoding);
  }

  if ("schema" in parameter && parameter.schema) {
    decorators.push(...getDecoratorsForSchema(parameter.schema, context));
  }

  // Add @pageSize decorator if x-ms-list-page-size extension is true
  const xmsListPageSize = (parameter as any)["x-ms-list-page-size"];
  if (xmsListPageSize === true) {
    decorators.push({
      name: "pageSize",
      args: [],
    });
  }

  // Handle x-ms-list-continuation-token extension on parameter itself
  const xmsListContinuationToken = (parameter as any)["x-ms-list-continuation-token"];
  if (xmsListContinuationToken === true) {
    decorators.push({
      name: "continuationToken",
      args: [],
    });
  }

  // Add @pageIndex decorator if x-ms-list-page-index extension is true
  const xmsListPageIndex = (parameter as any)["x-ms-list-page-index"];
  if (xmsListPageIndex === true) {
    decorators.push({ name: "pageIndex", args: [] });
  }

  const locationDecorator = getLocationDecorator(parameter);
  if (locationDecorator) decorators.push(locationDecorator);

  return decorators;
}

function getLocationDecorator(
  parameter: OpenAPI3Parameter | OpenAPIParameter3_2,
): TypeSpecDecorator | undefined {
  if (!validLocations.includes(parameter.in)) return;

  const decorator: TypeSpecDecorator = {
    name: parameter.in,
    args: [],
  };

  let decoratorArgs: TypeSpecDecorator["args"][0] | undefined;
  switch (parameter.in) {
    case "header":
      decoratorArgs = getHeaderArgs(parameter.explode ?? false);
      break;
    case "query":
      decoratorArgs = getQueryArgs({ explode: parameter.explode ?? true, style: parameter.style });
      break;
  }

  if (decoratorArgs) {
    decorator.args.push(decoratorArgs);
  }

  return decorator;
}

function getArrayEncodingDecorator(
  parameter: OpenAPI3Parameter | OpenAPIParameter3_2,
): TypeSpecDecorator | undefined {
  if (parameter.in !== "query") return undefined;

  switch (parameter.style) {
    case "spaceDelimited":
      return { name: "encode", args: [createTSValue("ArrayEncoding.spaceDelimited")] };
    case "pipeDelimited":
      return { name: "encode", args: [createTSValue("ArrayEncoding.pipeDelimited")] };
    default:
      return undefined;
  }
}

function createTSValueFromObjectValue(value: object): TSValue | undefined {
  if (Object.keys(value).length || Array.isArray(value)) {
    return {
      __kind: "value",
      value: normalizeObjectValueToTSValueExpression(value),
    };
  }
  return undefined;
}
export function normalizeObjectValueToTSValueExpression(value: any): string {
  if (value !== null && typeof value === "object" && !Array.isArray(value)) {
    return `#{${Object.entries(value)
      .map(([key, v]) => {
        return `${printIdentifier(key, "disallow-reserved")}: ${normalizeObjectValueToTSValueExpression(v)}`;
      })
      .join(", ")}}`;
  } else if (Array.isArray(value)) {
    return `#[${value.map((v) => normalizeObjectValueToTSValueExpression(v)).join(", ")}]`;
  } else if (typeof value === "string") {
    return stringLiteral(value);
  } else return `${JSON.stringify(value)}`;
}

function getQueryArgs(parameter: { explode: boolean; style?: string }): TSValue | undefined {
  const queryOptions = getNormalizedQueryOptions(parameter);
  return createTSValueFromObjectValue(queryOptions);
}

type QueryOptions = { explode?: boolean };

function getNormalizedQueryOptions({
  explode,
  style = "",
}: {
  explode?: boolean;
  style?: string;
}): QueryOptions {
  const queryOptions: QueryOptions = {};
  // In OpenAPI 3, default style is 'form', and explode is true when 'form' is the style
  if (typeof explode !== "boolean") {
    if (style === "form" || !style) {
      explode = true;
    } else {
      explode = false;
    }
  }

  // In TypeSpec, default explode is "false"
  if (explode) {
    queryOptions.explode = true;
  }

  return queryOptions;
}

function getHeaderArgs(explode: boolean): TSValue | undefined {
  if (explode === true) {
    return createTSValue(`#{ explode: true }`);
  }

  return undefined;
}

export function getDecoratorsForSchema(
  schema: Refable<OpenAPI3Schema | OpenAPISchema3_1 | OpenAPISchema3_2>,
  context?: Context,
  exampleTargetType?: string,
): TypeSpecDecorator[] {
  const decorators: TypeSpecDecorator[] = [];

  // In JSON Schema 2020-12 (used in OpenAPI 3.1+), sibling keywords alongside $ref are allowed
  // We should process them even when $ref is present
  // If only $ref is present without sibling keywords, return early
  if ("$ref" in schema) {
    // Check if there are any sibling keywords besides $ref
    const hasSiblingKeywords = Object.keys(schema).some((key) => key !== "$ref");
    if (!hasSiblingKeywords) {
      return decorators;
    }
    // If we have sibling keywords, we need to resolve the $ref to determine the type
    // so we can apply the correct constraint decorators
  }

  // At this point, either schema doesn't have $ref, or it has $ref with sibling keywords
  // Cast to allow access to schema properties
  const schemaWithoutRef = schema as OpenAPI3Schema | OpenAPISchema3_1 | OpenAPISchema3_2;

  decorators.push(...getExtensions(schemaWithoutRef));
  decorators.push(...getExampleDecoratorsForSchema(schema, context, exampleTargetType));

  // Handle readOnly and writeOnly properties
  // These are mutually exclusive - if both are present, emit a warning and ignore both
  const readOnly = schemaWithoutRef.readOnly;
  const writeOnly = schemaWithoutRef.writeOnly;

  if (readOnly && writeOnly) {
    // Both readOnly and writeOnly are present - this is invalid
    context?.logger.warn(
      `Property has both readOnly and writeOnly set to true, which is invalid. Both will be ignored.`,
    );
  } else if (readOnly) {
    // readOnly: true maps to @visibility(Lifecycle.Read)
    decorators.push({
      name: "visibility",
      args: [createTSValue("Lifecycle.Read")],
    });
  } else if (writeOnly) {
    // writeOnly: true maps to @visibility(Lifecycle.Create)
    decorators.push({
      name: "visibility",
      args: [createTSValue("Lifecycle.Create")],
    });
  }

  // Handle x-ms-list-page-items extension with @pageItems decorator
  // This must be after getExtensions to ensure both decorators are present
  const xmsListPageItems = (schema as any)["x-ms-list-page-items"];
  if (xmsListPageItems === true) {
    decorators.push({ name: "pageItems", args: [] });
  }

  // Handle x-ms-list-continuation-token extension by adding @continuationToken decorator
  const xmsListContinuationToken = (schema as any)["x-ms-list-continuation-token"];
  if (xmsListContinuationToken === true) {
    decorators.push({
      name: "continuationToken",
      args: [],
    });
  }

  // Handle x-ms-list-*-link extensions
  decorators.push(...getPagingLinkDecorators(schemaWithoutRef));

  // Determine the effective type - if schema has $ref with sibling keywords, resolve the ref
  let effectiveType: string | undefined;
  if ("$ref" in schema && context) {
    const refSchema = context.getSchemaByRef(schema.$ref);
    if (refSchema) {
      effectiveType = Array.isArray(refSchema.type)
        ? refSchema.type.find((t) => t !== "null")
        : refSchema.type;
    }
  } else {
    // Handle OpenAPI 3.1 type arrays like ["integer", "null"]
    // Extract the non-null type to determine which decorators to apply
    effectiveType = Array.isArray(schemaWithoutRef.type)
      ? schemaWithoutRef.type.find((t) => t !== "null")
      : schemaWithoutRef.type;
  }

  // If effectiveType is still undefined, infer it from anyOf/oneOf members.
  // This handles schemas like `{ anyOf: [{ type: "array", ... }, { type: "null" }], minItems: 2 }`
  // where constraints live on the outer schema but the type is only in the union members.
  if (!effectiveType) {
    const unionMembers = schemaWithoutRef.anyOf || schemaWithoutRef.oneOf;
    if (unionMembers) {
      const nonNullMembers = unionMembers.filter((m) => !("$ref" in m) && m.type !== "null");
      if (nonNullMembers.length === 1 && !("$ref" in nonNullMembers[0])) {
        const memberType = nonNullMembers[0].type;
        effectiveType = Array.isArray(memberType)
          ? memberType.find((t) => t !== "null")
          : memberType;
      }
    }
  }

  // Handle x-ms-duration extension with @encode decorator
  // Must be after effectiveType extraction to handle type arrays correctly
  const xmsDuration = (schemaWithoutRef as any)["x-ms-duration"];
  if (xmsDuration === "seconds" || xmsDuration === "milliseconds") {
    decorators.push(...getDurationSchemaDecorators(schemaWithoutRef, effectiveType));
  }

  // Handle unixtime format with @encode decorator
  // Check both direct format and format from anyOf/oneOf members
  let formatToUse = schemaWithoutRef.format;
  let typeForFormat = effectiveType;

  // If format is not directly on the schema, check anyOf/oneOf members for unixtime format
  if (!formatToUse) {
    const unionMembers = schemaWithoutRef.anyOf || schemaWithoutRef.oneOf;
    if (unionMembers) {
      for (const member of unionMembers) {
        if ("$ref" in member) continue;
        // Check if this is a non-null member with unixtime format
        if (member.format === "unixtime" && member.type !== "null") {
          formatToUse = member.format;
          // Extract effective type from member (handle type arrays)
          const memberType = Array.isArray(member.type)
            ? member.type.find((t) => t !== "null")
            : member.type;
          // Only use if we found a valid type
          if (memberType) {
            typeForFormat = memberType;
          }
          break;
        }
      }
    }
  }

  if (formatToUse === "unixtime") {
    decorators.push(...getUnixtimeSchemaDecorators(typeForFormat));
  }

  switch (effectiveType) {
    case "array":
      decorators.push(...getArraySchemaDecorators(schemaWithoutRef));
      break;
    case "integer":
    case "number":
      decorators.push(...getNumberSchemaDecorators(schemaWithoutRef));
      break;
    case "string":
      decorators.push(...getStringSchemaDecorators(schemaWithoutRef));
      break;
    default:
      break;
  }

  if (schemaWithoutRef.title) {
    decorators.push({ name: "summary", args: [schemaWithoutRef.title] });
  }

  if (schemaWithoutRef.discriminator) {
    if (schemaWithoutRef.oneOf || schemaWithoutRef.anyOf) {
      decorators.push({
        name: "discriminated",
        args: [
          createTSValue(
            `#{ envelope: "none", discriminatorPropertyName: ${JSON.stringify(schemaWithoutRef.discriminator.propertyName)} }`,
          ),
        ],
      });
    } else {
      decorators.push({
        name: "discriminator",
        args: [schemaWithoutRef.discriminator.propertyName],
      });
    }
  }

  if (schemaWithoutRef.oneOf) {
    decorators.push(...getOneOfSchemaDecorators(schemaWithoutRef));
  }

  return decorators;
}

export function getExampleDecoratorsForSchema(
  schema: Refable<OpenAPI3Schema | OpenAPISchema3_1 | OpenAPISchema3_2>,
  context?: Context,
  exampleTargetType?: string,
): TypeSpecDecorator[] {
  const schemaWithoutRef = schema as OpenAPI3Schema | OpenAPISchema3_1 | OpenAPISchema3_2;
  if (!("examples" in schemaWithoutRef)) {
    return [];
  }

  if (!Array.isArray(schemaWithoutRef.examples)) {
    context?.logger.warn("Schema examples must be an array. The examples will be ignored.");
    return [];
  }

  // Decorators are applied in reverse order, so reverse to preserve the examples array order.
  const decorators: TypeSpecDecorator[] = [];
  for (const example of [...schemaWithoutRef.examples].reverse()) {
    const expression = getValueExpression(example, schema, context, {
      typeName: exampleTargetType,
      description: "example",
    });
    if (expression !== undefined) {
      decorators.push({ name: "example", args: [createTSValue(expression)] });
    }
  }
  return decorators;
}

interface ValueExpressionOptions {
  /** What the value is used for, for the warnings. */
  description: "example" | "default value";
  /** Name of the type generated for the schema, if it has one. */
  typeName?: string;
  /** Scope the value is written in. Defaults to a scope that needs fully qualified names. */
  callingScope?: string[];
  /** References already followed to get to the schema. */
  refs?: ReadonlySet<string>;
}

/**
 * Generates the TypeSpec value for a JSON value that is described by the given schema.
 * Returns undefined, after a warning, if TypeSpec has no way to write that value.
 */
export function getValueExpression(
  value: unknown,
  schema: Refable<SupportedOpenAPISchema>,
  context: Context | undefined,
  options: ValueExpressionOptions,
): string | undefined {
  const warnings = new Set<string>();
  const expression = generateValueExpression(value, schema, context, options, warnings);
  if (expression === undefined) {
    warnings.forEach((warning) => context?.logger.warn(warning));
  }
  return expression;
}

function generateValueExpression(
  value: unknown,
  schema: Refable<SupportedOpenAPISchema>,
  context: Context | undefined,
  options: ValueExpressionOptions,
  warnings: Set<string>,
): string | undefined {
  if (value === null) return "null";

  const { callingScope, description, refs = new Set<string>() } = options;

  const isRef = "$ref" in schema;
  const referencedSchema = isRef ? context?.getSchemaByRef(schema.$ref) : undefined;
  // The type generated for a reference ignores the keywords next to it
  const effectiveSchema: SupportedOpenAPISchema = isRef ? (referencedSchema ?? {}) : schema;
  const typeName = isRef
    ? context?.getRefName(schema.$ref, callingScope ?? [context.rootNamespace])
    : options.typeName;
  const nullable =
    Array.isArray(effectiveSchema.type) ||
    ("nullable" in effectiveSchema && effectiveSchema.nullable);

  if (
    typeName &&
    !nullable &&
    effectiveSchema.type === "string" &&
    effectiveSchema.enum?.includes(value as string)
  ) {
    return `${typeName}.${printIdentifier(String(value), "disallow-reserved")}`;
  }

  // The type of a schema with `const` or `enum` is made of literals, whatever else it is composed of
  const hasLiteralType = effectiveSchema.const !== undefined || effectiveSchema.enum !== undefined;

  const unionMembers = effectiveSchema.anyOf ?? effectiveSchema.oneOf;
  if (unionMembers && !hasLiteralType) {
    const activeRefs = isRef ? new Set([...refs, schema.$ref]) : refs;
    const matchingMembers = unionMembers.filter((member) =>
      isExampleValueCompatible(value, member, context, activeRefs),
    );
    for (const member of matchingMembers) {
      const memberOptions = { callingScope, description, refs: activeRefs };
      const expression = generateValueExpression(value, member, context, memberOptions, warnings);
      if (expression !== undefined) return expression;
    }
    if (matchingMembers.length > 0) return undefined;
  }

  // `allOf` with a single member is the OpenAPI 3.0 way to add keywords, such as a default, to a reference
  if (effectiveSchema.allOf?.length === 1 && !hasLiteralType && typeof value !== "object") {
    const [member] = effectiveSchema.allOf;
    if (!("$ref" in member) || !refs.has(member.$ref)) {
      const memberRefs = "$ref" in member ? new Set([...refs, member.$ref]) : refs;
      const memberOptions = { callingScope, description, refs: memberRefs };
      return generateValueExpression(value, member, context, memberOptions, warnings);
    }
  }

  if (!hasLiteralType) {
    const types = Array.isArray(effectiveSchema.type)
      ? effectiveSchema.type
      : [effectiveSchema.type];
    if (typeof value === "string" && types.includes("string")) {
      const scalar = getStringType(effectiveSchema);
      switch (scalar) {
        case "utcDateTime":
        case "plainDate":
        case "plainTime":
        case "duration":
          return scalarExampleFromISO((!nullable && typeName) || scalar, value);
        case "bytes":
          warnings.add(`Schema ${description} contains a bytes value and will be ignored.`);
          return undefined;
      }
    } else if (typeof value === "number") {
      const encoding = effectiveSchema["x-ms-duration"];
      if (
        (types.includes("integer") || types.includes("number")) &&
        (encoding === "seconds" || encoding === "milliseconds")
      ) {
        const seconds = encoding === "milliseconds" ? value / 1000 : value;
        const magnitude = Math.abs(seconds);
        const decimal = magnitude.toLocaleString("en-US", {
          useGrouping: false,
          maximumFractionDigits: 9,
        });
        if (
          magnitude > Number.MAX_SAFE_INTEGER ||
          Math.abs(Number(decimal) - magnitude) > magnitude * Number.EPSILON
        ) {
          warnings.add(
            `Schema ${description} contains an unrepresentable duration and will be ignored.`,
          );
          return undefined;
        }
        return scalarExampleFromISO(
          (!nullable && typeName) || "duration",
          `${seconds < 0 ? "-" : ""}PT${decimal}S`,
        );
      }
      if (types.includes("integer") && effectiveSchema.format === "unixtime") {
        const date = new Date(value * 1000);
        if (Number.isNaN(date.getTime())) {
          warnings.add(
            `Schema ${description} contains an out-of-range Unix timestamp and will be ignored.`,
          );
          return undefined;
        }
        return scalarExampleFromISO((!nullable && typeName) || "utcDateTime", date.toISOString());
      }
    }
  }

  if (Array.isArray(value)) {
    const items: string[] = [];
    for (const item of value) {
      const itemOptions = { callingScope, description };
      const itemSchema = effectiveSchema.items ?? {};
      const expression = generateValueExpression(item, itemSchema, context, itemOptions, warnings);
      if (expression === undefined) return undefined;
      items.push(expression);
    }
    return `#[${items.join(", ")}]`;
  }

  if (typeof value === "object") {
    const properties: string[] = [];
    const additionalProperties =
      effectiveSchema.additionalProperties ??
      findExampleAdditionalProperties(effectiveSchema, context);
    for (const [key, propertyValue] of Object.entries(value)) {
      const propertySchema =
        findExamplePropertySchema(effectiveSchema, key, context) ??
        (typeof additionalProperties === "object" ? additionalProperties : {});
      const expression = generateValueExpression(
        propertyValue,
        propertySchema,
        context,
        { callingScope, description },
        warnings,
      );
      if (expression === undefined) return undefined;
      properties.push(`${printIdentifier(key, "disallow-reserved")}: ${expression}`);
    }
    return `#{${properties.join(", ")}}`;
  }

  function scalarExampleFromISO(scalar: string, value: string): string {
    return `${scalar}.fromISO(${stringLiteral(value)})`;
  }

  return typeof value === "string" ? stringLiteral(value) : JSON.stringify(value);
}

export function findExamplePropertySchema(
  schema: Refable<SupportedOpenAPISchema>,
  key: string,
  context?: Context,
  visited = new Set<Refable<SupportedOpenAPISchema>>(),
): Refable<SupportedOpenAPISchema> | undefined {
  if (visited.has(schema)) return undefined;
  visited.add(schema);

  if ("$ref" in schema) {
    const target = context?.getSchemaByRef(schema.$ref);
    return target && findExamplePropertySchema(target, key, context, visited);
  }

  if (schema.properties && Object.hasOwn(schema.properties, key)) {
    return schema.properties[key];
  }
  for (const member of schema.allOf ?? []) {
    const property = findExamplePropertySchema(member, key, context, visited);
    if (property) return property;
  }
  return undefined;
}

export function findExampleAdditionalProperties(
  schema: Refable<SupportedOpenAPISchema>,
  context?: Context,
  visited = new Set<string>(),
): Refable<SupportedOpenAPISchema> | boolean | undefined {
  if ("$ref" in schema) {
    if (visited.has(schema.$ref)) return undefined;
    visited.add(schema.$ref);
    const target = context?.getSchemaByRef(schema.$ref);
    return target && findExampleAdditionalProperties(target, context, visited);
  }

  if (schema.additionalProperties !== undefined) return schema.additionalProperties;
  for (const member of schema.allOf ?? []) {
    // Only referenced members contribute an indexer to the generated model.
    if (!("$ref" in member)) continue;
    const additionalProperties = findExampleAdditionalProperties(member, context, visited);
    if (additionalProperties !== undefined) return additionalProperties;
  }
  return undefined;
}

function isExampleValueCompatible(
  value: unknown,
  schema: Refable<SupportedOpenAPISchema>,
  context?: Context,
  refs: ReadonlySet<string> = new Set(),
): boolean {
  if ("$ref" in schema) {
    if (refs.has(schema.$ref)) return false;
    const referencedSchema = context?.getSchemaByRef(schema.$ref);
    return (
      !referencedSchema ||
      isExampleValueCompatible(value, referencedSchema, context, new Set([...refs, schema.$ref]))
    );
  }

  if (schema.const !== undefined && schema.const !== value) return false;
  if (schema.enum && !schema.enum.includes(value as never)) return false;

  const unionMembers = schema.anyOf ?? schema.oneOf;
  if (
    (unionMembers &&
      !unionMembers.some((member) => isExampleValueCompatible(value, member, context, refs))) ||
    (schema.allOf &&
      !schema.allOf.every((member) => isExampleValueCompatible(value, member, context, refs)))
  ) {
    return false;
  }

  if (value === null && "nullable" in schema && schema.nullable) return true;

  const types = Array.isArray(schema.type) ? schema.type : [schema.type];
  if (!types.some((type) => isExampleTypeCompatible(value, type))) return false;

  // Inspect nested values independently: a recursive schema can recur at a different value.
  if (Array.isArray(value) && schema.items) {
    const items = schema.items;
    return value.every((item) => isExampleValueCompatible(item, items, context));
  }
  if (value !== null && typeof value === "object" && !Array.isArray(value)) {
    return (
      (schema.required ?? []).every((key) => Object.hasOwn(value, key)) &&
      Object.entries(value).every(([key, propertyValue]) => {
        const propertySchema =
          schema.properties && Object.hasOwn(schema.properties, key)
            ? schema.properties[key]
            : schema.additionalProperties;
        return typeof propertySchema === "object"
          ? isExampleValueCompatible(propertyValue, propertySchema, context)
          : propertySchema !== false;
      })
    );
  }
  return true;
}

function isExampleTypeCompatible(value: unknown, type: string | undefined): boolean {
  switch (type) {
    case "null":
      return value === null;
    case "array":
      return Array.isArray(value);
    case "object":
      return value !== null && typeof value === "object" && !Array.isArray(value);
    case "string":
      return typeof value === "string";
    case "boolean":
      return typeof value === "boolean";
    case "integer":
      return typeof value === "number" && Number.isInteger(value);
    case "number":
      return typeof value === "number";
    default:
      return true;
  }
}

export function getDirectivesForSchema(
  schema: Refable<OpenAPI3Schema | OpenAPISchema3_1 | OpenAPISchema3_2>,
): TypeSpecDirective[] {
  const directives: TypeSpecDirective[] = [];

  // In JSON Schema 2020-12 (used in OpenAPI 3.1+), sibling keywords alongside $ref are allowed
  // We should process them even when $ref is present
  // If only $ref is present without sibling keywords, return early
  if ("$ref" in schema) {
    // Check if there are any sibling keywords besides $ref
    const hasSiblingKeywords = Object.keys(schema).some((key) => key !== "$ref");
    if (!hasSiblingKeywords) {
      return directives;
    }
    // If we have sibling keywords, we need to process them
    // Cast to the non-ref type since TypeScript doesn't understand that we have sibling keywords
  }

  // At this point, either schema doesn't have $ref, or it has $ref with sibling keywords
  const schemaWithoutRef = schema as OpenAPI3Schema | OpenAPISchema3_1 | OpenAPISchema3_2;

  if (schemaWithoutRef.deprecated) {
    directives.push({ name: "deprecated", message: "deprecated" });
  }

  return directives;
}

function createTSValue(value: string): TSValue {
  return { __kind: "value", value };
}

function getOneOfSchemaDecorators(schema: OpenAPI3Schema | OpenAPISchema3_1): TypeSpecDecorator[] {
  return [{ name: "oneOf", args: [] }];
}

function getArraySchemaDecorators(schema: OpenAPI3Schema | OpenAPISchema3_1) {
  const decorators: TypeSpecDecorator[] = [];

  if (typeof schema.minItems === "number") {
    decorators.push({ name: "minItems", args: [schema.minItems] });
  }

  if (typeof schema.maxItems === "number") {
    decorators.push({ name: "maxItems", args: [schema.maxItems] });
  }

  return decorators;
}

function getNumberSchemaDecorators(schema: OpenAPI3Schema | OpenAPISchema3_1) {
  const decorators: TypeSpecDecorator[] = [];

  if (typeof schema.minimum === "number") {
    if (schema.exclusiveMinimum) {
      decorators.push({ name: "minValueExclusive", args: [schema.minimum] });
    } else {
      decorators.push({ name: "minValue", args: [schema.minimum] });
    }
  }

  if (typeof schema.maximum === "number") {
    if (schema.exclusiveMaximum) {
      decorators.push({ name: "maxValueExclusive", args: [schema.maximum] });
    } else {
      decorators.push({ name: "maxValue", args: [schema.maximum] });
    }
  }

  return decorators;
}

function getUnixtimeSchemaDecorators(effectiveType: string | undefined) {
  const decorators: TypeSpecDecorator[] = [];

  // Only add @encode decorator for integer types
  // unixTimestamp encoding on utcDateTime must be serialized as integer
  if (effectiveType === "integer") {
    decorators.push({
      name: "encode",
      args: [createTSValue("DateTimeKnownEncoding.unixTimestamp"), createTSValue("integer")],
    });
  }

  return decorators;
}

function getDurationSchemaDecorators(
  schema: OpenAPI3Schema | OpenAPISchema3_1,
  effectiveType: string | undefined,
) {
  const decorators: TypeSpecDecorator[] = [];

  // Get the x-ms-duration value (seconds or milliseconds)
  const xmsDuration = (schema as any)["x-ms-duration"];
  if (!xmsDuration || (xmsDuration !== "seconds" && xmsDuration !== "milliseconds")) {
    return decorators;
  }

  // Determine the encoding type based on the schema's format and type
  let encodingType = "float32"; // default
  const format = schema.format ?? "";

  if (effectiveType === "integer") {
    // For integer types, use the specific format or default to integer
    switch (format) {
      case "int8":
      case "int16":
      case "int32":
      case "int64":
      case "uint8":
      case "uint16":
      case "uint32":
      case "uint64":
        encodingType = format;
        break;
      default:
        encodingType = "integer";
    }
  } else if (effectiveType === "number") {
    // For number types, use the specific format or default to float32
    switch (format) {
      case "int8":
      case "int16":
      case "int32":
      case "int64":
      case "uint8":
      case "uint16":
      case "uint32":
      case "uint64":
        // Number type can have integer formats (e.g., type: number, format: int64)
        encodingType = format;
        break;
      case "decimal":
      case "decimal128":
        encodingType = format;
        break;
      case "double":
        encodingType = "float64";
        break;
      case "float":
        encodingType = "float32";
        break;
      default:
        encodingType = "float32";
    }
  }

  decorators.push({
    name: "encode",
    args: [createTSValue(`"${xmsDuration}"`), createTSValue(encodingType)],
  });

  return decorators;
}

const knownStringFormats = new Set([
  "binary",
  "byte",
  "date",
  "date-time",
  "time",
  "duration",
  "uri",
]);

function getStringSchemaDecorators(schema: OpenAPI3Schema | OpenAPISchema3_1) {
  const decorators: TypeSpecDecorator[] = [];

  if (typeof schema.minLength === "number") {
    decorators.push({ name: "minLength", args: [schema.minLength] });
  }

  if (typeof schema.maxLength === "number") {
    decorators.push({ name: "maxLength", args: [schema.maxLength] });
  }

  if (typeof schema.pattern === "string") {
    decorators.push({ name: "pattern", args: [schema.pattern] });
  }

  if (typeof schema.format === "string" && !knownStringFormats.has(schema.format)) {
    decorators.push({ name: "format", args: [schema.format] });
  }

  // Handle contentEncoding: base64 for OpenAPI 3.1+ (indicates binary data encoded as base64 string)
  if ("contentEncoding" in schema && schema.contentEncoding === "base64") {
    decorators.push({
      name: "encode",
      args: [createTSValue(`"base64"`), createTSValue("string")],
    });
  }

  return decorators;
}
