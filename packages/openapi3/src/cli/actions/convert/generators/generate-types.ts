import { printIdentifier } from "@typespec/compiler";
import type {
  OpenAPI3Encoding,
  OpenAPISchema3_2,
  Refable,
  SupportedOpenAPISchema,
} from "../../../../types.js";
import { unwrapSingleAnyOfOneOf } from "../transforms/transform-component-schemas.js";
import type { Context } from "../utils/context.js";
import {
  getDecoratorsForSchema,
  normalizeObjectValueToTSValueExpression,
} from "../utils/decorators.js";
import { getScopeAndName } from "../utils/get-scope-and-name.js";
import { getStringType, stringLiteral } from "./common.js";
import { generateDecorators } from "./generate-decorators.js";

export class SchemaToExpressionGenerator {
  constructor(public rootNamespace: string) {}

  public generateTypeFromRefableSchema(
    schema: Refable<SupportedOpenAPISchema>,
    callingScope: string[],
    isHttpPart = false,
    encoding?: Record<string, OpenAPI3Encoding>,
    context?: Context,
  ): string {
    const hasRef = "$ref" in schema;
    if (hasRef) {
      // In JSON Schema 2020-12 (used in OpenAPI 3.1+), sibling keywords alongside $ref are allowed
      // Check if there's a default value alongside the $ref
      let type = this.getRefName(schema.$ref, callingScope);

      // Cast to allow access to sibling properties
      const schemaWithSiblings = schema as SupportedOpenAPISchema & { $ref: string };
      if (schemaWithSiblings.default !== undefined) {
        const defaultValue = this.generateDefaultValueForRef(
          schemaWithSiblings,
          schema.$ref,
          callingScope,
          context,
        );
        if (defaultValue) {
          type += ` = ${defaultValue}`;
        }
      }

      return type;
    }
    return this.getTypeFromSchema(schema, callingScope, isHttpPart, encoding, context);
  }

  public generateArrayType(
    schema: SupportedOpenAPISchema,
    callingScope: string[],
    context?: Context,
  ): string {
    const items = schema.items;
    if (!items) {
      return "unknown[]";
    }

    if ("$ref" in items) {
      return `${this.getRefName(items.$ref, callingScope)}[]`;
    }

    // Prettier will get rid of the extra parenthesis for us
    return `(${this.getTypeFromSchema(items, callingScope, false, undefined, context)})[]`;
  }

  public getRefName(ref: string, callingScope: string[]): string {
    const { scope, name } = this.getRefScopeAndName(ref, callingScope);
    return [...scope, name].join(".");
  }

  private getRefScopeAndName(
    ref: string,
    callingScope: string[],
  ): ReturnType<typeof getScopeAndName> {
    const parts = ref.split("/");
    const name = parts.pop() ?? "";
    const componentType = parts.pop()?.toLowerCase() ?? "";
    const scopeAndName = getScopeAndName(name);

    switch (componentType) {
      case "schemas":
        if (callingScope.length) {
          /* 
            Since schemas are generated in the file namespace,
            need to reference them against the file namespace
            to prevent name collisions.
            Example:
              namespace Service;
              scalar Foo extends string;
              namespace Parameters {
                model Foo {
                  @query foo: Service.Foo
                }      
              }
          */
          scopeAndName.scope.unshift(this.rootNamespace);
        }
        break;
      case "parameters":
        scopeAndName.scope.unshift("Parameters");
        break;
      case "responses":
        scopeAndName.scope.unshift("Responses");
        break;
    }

    return scopeAndName;
  }

  private getTypeFromSchema(
    schema: SupportedOpenAPISchema,
    callingScope: string[],
    isHttpPart = false,
    encoding?: Record<string, OpenAPI3Encoding>,
    context?: Context,
  ): string {
    let type = "unknown";

    // Handle OpenAPI 3.1 type arrays like ["integer", "null"]
    // Only handle the case of exactly 2 types where one is "null"
    if (Array.isArray(schema.type) && schema.type.length === 2 && schema.type.includes("null")) {
      const types: string[] = [];
      for (const t of schema.type) {
        if (t === "null") {
          types.push("null");
        } else {
          // Create a schema with a single type to reuse existing type extraction logic
          // Remove type array, nullable, and default to avoid double-processing
          const singleTypeSchema: SupportedOpenAPISchema = {
            ...schema,
            type: t as any,
            nullable: undefined,
            default: undefined,
          };
          types.push(
            this.getTypeFromSchema(singleTypeSchema, callingScope, isHttpPart, encoding, context),
          );
        }
      }
      type = types.join(" | ");
    } else if (schema.const !== undefined) {
      type = JSON.stringify(schema.const);
    } else if (schema.enum) {
      type = getEnum(schema.enum);
    } else if (schema.anyOf?.length) {
      type = this.getUnionType(schema.anyOf, callingScope, context);
    } else if (schema.allOf?.length) {
      type = this.getAllOfType(schema, callingScope, context);
    } else if (schema?.items) {
      // we should never test on type array as it's not required
      // but rather on the presence of a schema for items
      type = this.generateArrayType(schema, callingScope, context);
    } else if (schema.type === "boolean") {
      type = "boolean";
    } else if ((schema as any).type === "null") {
      type = "null";
    } else if (schema.type === "integer") {
      type = getIntegerType(schema);
    } else if (schema.type === "number") {
      type = getNumberType(schema);
    } else if (
      (schema?.properties && Object.keys(schema.properties).length) ||
      schema?.additionalProperties
    ) {
      // we should never test on type object as it's not required
      // but rather on the presence of properties which indicates an object type
      type = this.getObjectType(schema, callingScope, isHttpPart, encoding, context);
    } else if (schema.oneOf?.length) {
      type = this.getUnionType(schema.oneOf, callingScope, context);
    } else if (schema.type === "string") {
      type = getStringType(schema);
    } else if (schema.type === "object") {
      // this is a fallback to maintain compatibility and it needs to be in the last cases
      type = this.getObjectType(schema, callingScope, isHttpPart, encoding, context);
    } else if (schema.type === "array") {
      // this is a fallback to maintain compatibility and it needs to be in the last cases
      type = this.generateArrayType(schema, callingScope, context);
    }

    if ("nullable" in schema && schema.nullable) {
      type += ` | null`;
    }

    // Check for default value - either at top level or from union members
    if (schema.default || schema.anyOf?.length || schema.oneOf?.length) {
      const defaultValue = this.generateDefaultValue(schema, callingScope, context);
      if (defaultValue) {
        type += ` = ${defaultValue}`;
      }
    }

    return type;
  }

  private generateDefaultValue(
    schema: SupportedOpenAPISchema,
    callingScope: string[],
    context?: Context,
  ): string | undefined {
    if (schema.default && typeof schema.default === "object") {
      return normalizeObjectValueToTSValueExpression(schema.default);
    }

    // If this schema has a top-level default, use it
    // Check if this is a union type (anyOf or oneOf) with a default value that might match an enum member
    if (context && schema.default && (schema.anyOf?.length || schema.oneOf?.length)) {
      const unionMembers = schema.anyOf || schema.oneOf || [];

      // Try to find an enum reference that contains this default value
      for (const member of unionMembers) {
        if ("$ref" in member) {
          const refSchema = context.getSchemaByRef(member.$ref);
          // This is an enum type, check if the default value matches any enum member
          if (
            refSchema?.enum &&
            refSchema.type === "string" &&
            refSchema.enum.includes(schema.default)
          ) {
            const enumRefName = this.getRefName(member.$ref, callingScope);
            // Convert the default value to a valid identifier for the enum member
            const memberName = printIdentifier(schema.default as string, "disallow-reserved");
            return `${enumRefName}.${memberName}`;
          }
        }
      }
    }

    // If this is a union type without a top-level default, find the first default from members
    if (schema.anyOf?.length || schema.oneOf?.length) {
      const unionMembers = schema.anyOf || schema.oneOf || [];

      for (const member of unionMembers) {
        if ("$ref" in member === false && member.default) {
          // Found a member with a default value, use it for the union
          if (member.default && typeof member.default === "object") {
            return normalizeObjectValueToTSValueExpression(member.default);
          }
          return JSON.stringify(member.default);
        }
      }
    }

    // Fallback if no default found - return a sentinel value to indicate no default
    if (schema.default) {
      return JSON.stringify(schema.default);
    }
    return undefined; // Return undefined to indicate no default found
  }

  /**
   * Generate a default value for a schema that has a $ref and a sibling default keyword.
   * This handles the case where a schema references another schema but overrides the default value.
   */
  private generateDefaultValueForRef(
    schema: SupportedOpenAPISchema & { $ref: string },
    ref: string,
    callingScope: string[],
    context?: Context,
  ): string | undefined {
    if (schema.default === undefined) {
      return undefined;
    }

    if (typeof schema.default === "object") {
      return normalizeObjectValueToTSValueExpression(schema.default);
    }

    // Check if the referenced schema is an enum
    if (context) {
      const refSchema = context.getSchemaByRef(ref);
      if (
        refSchema?.enum &&
        refSchema.type === "string" &&
        refSchema.enum.includes(schema.default)
      ) {
        const enumRefName = this.getRefName(ref, callingScope);
        // Convert the default value to a valid identifier for the enum member
        const memberName = printIdentifier(schema.default as string, "disallow-reserved");
        return `${enumRefName}.${memberName}`;
      }
    }

    // For non-enum types, just use JSON.stringify
    return JSON.stringify(schema.default);
  }

  private getAllOfType(
    schema: SupportedOpenAPISchema,
    callingScope: string[],
    context?: Context,
  ): string {
    const required: string[] = [];
    let properties: SchemaProperties = {};
    const references: string[] = [];

    // The properties next to `allOf` are part of the type too
    for (const member of [...(schema.allOf ?? []), schema]) {
      if ("$ref" in member) {
        // If it's a $ref, process it as inheritance/extension and add to the list
        references.push(member.$ref);
      } else if (member.properties) {
        properties = mergeProperties(properties, member.properties);
      }
      if ("required" in member && member.required) {
        required.push(...member.required);
      }
    }

    const types = references.map((ref) => {
      const type = this.getRefName(ref, callingScope);
      const inherited = flattenAllOf({ $ref: ref }, context);
      // An intersection cannot have the same property twice
      const overridden = Object.keys(properties).filter((name) =>
        inherited.some((s) => s.properties && Object.hasOwn(s.properties, name)),
      );
      // Overriding a property doesn't remove its constraints or make it optional
      for (const { properties: inheritedProperties } of inherited) {
        properties = mergeProperties(
          Object.fromEntries(
            Object.entries(inheritedProperties ?? {}).filter(([name]) => overridden.includes(name)),
          ),
          properties,
        );
      }
      required.push(...inherited.flatMap((s) => s.required ?? []));
      return overridden.length > 0
        ? `OmitProperties<${type}, ${overridden.map(stringLiteral).join(" | ")}>`
        : type;
    });
    if (types.length === 0 || Object.keys(properties).length > 0) {
      const ownSchema = { type: "object", properties, required } as SupportedOpenAPISchema;
      types.push(this.getObjectType(ownSchema, callingScope, false, undefined, context));
    }
    return types.join(" & ");
  }

  private stripDefaultsFromSchema(
    schema: Refable<SupportedOpenAPISchema>,
  ): Refable<SupportedOpenAPISchema> {
    if ("$ref" in schema) {
      return schema;
    }

    const strippedSchema = { ...schema };
    delete strippedSchema.default;

    // Recursively strip defaults from nested structures
    if (strippedSchema.items) {
      strippedSchema.items = this.stripDefaultsFromSchema(strippedSchema.items);
    }

    // in the next blocks the casts are ugly but safe because the stripped schema is going to be the same as the original one
    if (strippedSchema.anyOf) {
      strippedSchema.anyOf = strippedSchema.anyOf.map((item) =>
        this.stripDefaultsFromSchema(item),
      ) as unknown as OpenAPISchema3_2[];
    }

    if (strippedSchema.oneOf) {
      strippedSchema.oneOf = strippedSchema.oneOf.map((item) =>
        this.stripDefaultsFromSchema(item),
      ) as unknown as OpenAPISchema3_2[];
    }

    if (strippedSchema.allOf) {
      strippedSchema.allOf = strippedSchema.allOf.map((item) =>
        this.stripDefaultsFromSchema(item),
      ) as unknown as OpenAPISchema3_2[];
    }

    if (strippedSchema.properties) {
      const strippedProperties: Record<string, Refable<SupportedOpenAPISchema>> = {};
      for (const [key, prop] of Object.entries(strippedSchema.properties)) {
        strippedProperties[key] = this.stripDefaultsFromSchema(prop);
      }
      strippedSchema.properties = strippedProperties as unknown as Record<string, OpenAPISchema3_2>;
    }

    if (
      strippedSchema.additionalProperties &&
      typeof strippedSchema.additionalProperties === "object"
    ) {
      strippedSchema.additionalProperties = this.stripDefaultsFromSchema(
        strippedSchema.additionalProperties,
      );
    }

    return strippedSchema;
  }

  private getUnionType(
    members: Refable<SupportedOpenAPISchema>[],
    callingScope: string[],
    context?: Context,
  ): string {
    const definitions: string[] = [];

    for (const item of members) {
      // Generate type without defaults for union members by recursively stripping all defaults
      const itemWithoutDefaults = this.stripDefaultsFromSchema(item);
      definitions.push(
        this.generateTypeFromRefableSchema(
          itemWithoutDefaults,
          callingScope,
          false,
          undefined,
          context,
        ),
      );
    }

    return definitions.join(" | ");
  }

  public getPartType(
    propType: string,
    name: string,
    isHttpPart: boolean,
    encoding: Record<string, OpenAPI3Encoding> | undefined,
    isEnumType: boolean,
    isUnionType: boolean,
  ): string {
    if (!isHttpPart) {
      return propType;
    }
    const propTypeWithoutDefault = propType.replace(/ = .*/, "");
    const propTypeWithoutNull = propTypeWithoutDefault.replace(/ \| null/g, "");
    const encodingForProperty = encoding?.[name];
    const filePartType =
      encodingForProperty?.contentType &&
      this.shouldUpgradeToFileDefinition(propTypeWithoutDefault, encodingForProperty.contentType)
        ? `File<"${encodingForProperty.contentType}">`
        : undefined;
    const contentTypeHeader =
      encodingForProperty?.contentType &&
      !filePartType &&
      !this.isDefaultPartType(propTypeWithoutNull, encodingForProperty.contentType) &&
      !this.isInlineUnionType(propTypeWithoutNull) &&
      !isUnionType &&
      !this.isScalarType(propTypeWithoutNull) &&
      !isEnumType
        ? ` & { @header contentType: "${encodingForProperty.contentType}" }`
        : "";
    return `HttpPart<${filePartType ?? propTypeWithoutDefault}${contentTypeHeader}>`;
  }

  private isInlineUnionType(partType: string): boolean {
    return partType.includes("|");
  }

  private isScalarType(partType: string): boolean {
    return (
      partType === "string" ||
      partType === "boolean" ||
      partType === "null" ||
      this.numericTypes[partType]
    );
  }

  private isDefaultPartType(partType: string, partMediaType: string): boolean {
    return (
      ((partType === "string" || this.numericTypes[partType]) && partMediaType === "text/plain") ||
      (partType === "bytes" && partMediaType === "application/octet-stream")
    );
  }

  private shouldUpgradeToFileDefinition(partType: string, partMediaType: string): boolean {
    return partType === "bytes" && !this.isDefaultPartType(partType, partMediaType);
  }
  private readonly numericTypes: Record<string, boolean> = {
    // https://typespec.io/docs/language-basics/built-in-types/
    numeric: true,
    integer: true,
    float: true,
    float32: true,
    float64: true,
    int8: true,
    int16: true,
    int32: true,
    int64: true,
    safeint: true,
    uint8: true,
    uint16: true,
    uint32: true,
    uint64: true,
    decimal: true,
    decimal128: true,
  };

  public static readonly decoratorNamesToExcludeForParts: string[] = ["minValue", "maxValue"];

  private getObjectType(
    schema: SupportedOpenAPISchema,
    callingScope: string[],
    isHttpPart = false,
    encoding?: Record<string, OpenAPI3Encoding>,
    context?: Context,
  ): string {
    // If we have `additionalProperties`, treat that as an 'indexer' and convert to a record.
    const recordType =
      schema.additionalProperties === true
        ? "Record<unknown>"
        : typeof schema.additionalProperties === "object"
          ? `Record<${this.generateTypeFromRefableSchema(schema.additionalProperties, callingScope, false, undefined, context)}>`
          : "";

    const requiredProps = schema.required ?? [];

    const props: string[] = [];
    if (schema.properties) {
      for (const name of Object.keys(schema.properties)) {
        const originalPropSchema = schema.properties[name];
        const isEnumType = !!context && isReferencedEnumType(originalPropSchema, context);
        const isUnionType = !!context && isReferencedUnionType(originalPropSchema, context);
        const propType = this.generateTypeFromRefableSchema(
          originalPropSchema,
          callingScope,
          false,
          undefined,
          context,
        );

        const decorators = generateDecorators(
          getDecoratorsForSchema(originalPropSchema, context),
          isHttpPart ? SchemaToExpressionGenerator.decoratorNamesToExcludeForParts : [],
        )
          .map((d) => `${d}\n`)
          .join("");
        const isOptional = !requiredProps.includes(name) ? "?" : "";
        props.push(
          `${decorators}${printIdentifier(name)}${isOptional}: ${this.getPartType(propType, name, isHttpPart, encoding, isEnumType, isUnionType)}`,
        );
      }
    }

    let objectBody = "unknown";
    if (props.length > 0) {
      objectBody = `{${props.join("; ")}}`;
    }

    if (recordType) {
      if (props.length > 0) {
        objectBody = `{${props.join("; ")}; ...${recordType}}`;
      } else {
        objectBody = recordType;
      }
    } else {
      if (props.length === 0) {
        objectBody = "{}";
      }
    }
    return objectBody;
  }
}

type SchemaProperties = Record<string, Refable<SupportedOpenAPISchema>>;

/** Combines the properties of two schemas that both apply. */
function mergeProperties(base: SchemaProperties, properties: SchemaProperties): SchemaProperties {
  return {
    ...base,
    ...Object.fromEntries(
      Object.entries(properties).map(([name, schema]) => [
        name,
        Object.hasOwn(base, name) ? mergeSchemas(base[name], schema) : schema,
      ]),
    ),
  };
}

/** Combines two schemas that both apply. The second one wins if both have the same keyword or if their types differ. */
function mergeSchemas(
  base: Refable<SupportedOpenAPISchema>,
  schema: Refable<SupportedOpenAPISchema>,
): Refable<SupportedOpenAPISchema> {
  if ("$ref" in base || "$ref" in schema) return schema;
  if (base.type && schema.type && String(base.type) !== String(schema.type)) return schema;

  const merged = { ...base, ...schema } as SupportedOpenAPISchema;
  if ("nullable" in base && !("nullable" in schema)) {
    // The value has to match both schemas
    delete (merged as { nullable?: boolean }).nullable;
  }
  if (base.required && schema.required) {
    merged.required = [...base.required, ...schema.required];
  }
  if (base.properties && schema.properties) {
    merged.properties = mergeProperties(base.properties, schema.properties) as any;
  }
  return merged;
}

/** Resolves a schema into the list of inline schemas that it is made of through references and `allOf`. */
function flattenAllOf(
  schema: Refable<SupportedOpenAPISchema>,
  context: Context | undefined,
  visitedRefs = new Set<string>(),
): SupportedOpenAPISchema[] {
  if ("$ref" in schema) {
    if (visitedRefs.has(schema.$ref)) return [];
    visitedRefs.add(schema.$ref);
    const target = context?.getSchemaByRef(schema.$ref);
    if (!target) return [];
    // The model of a component is generated from the unwrapped schema
    const modelSchema = "$ref" in target ? target : unwrapSingleAnyOfOneOf(target);
    return flattenAllOf(modelSchema, context, visitedRefs);
  }
  return [
    schema,
    ...(schema.allOf ?? []).flatMap((member) => flattenAllOf(member, context, visitedRefs)),
  ];
}

export function isReferencedEnumType(
  propSchema: Refable<SupportedOpenAPISchema>,
  context: Context,
): boolean {
  let isEnumType = false;
  try {
    isEnumType =
      ("$ref" in propSchema && context.getSchemaByRef(propSchema.$ref)?.enum) ||
      ("items" in propSchema &&
        propSchema.items &&
        "$ref" in propSchema.items &&
        context.getSchemaByRef(propSchema.items.$ref)?.enum)
        ? true
        : false;
  } catch {
    // ignore errors - we couldn't resolve the reference - so we assume it's not an enum
  }
  return isEnumType;
}

export function isReferencedUnionType(
  propSchema: Refable<SupportedOpenAPISchema>,
  context: Context,
): boolean {
  let isUnionType = false;
  try {
    const resolvedSchema =
      "$ref" in propSchema ? context.getSchemaByRef(propSchema.$ref) : undefined;
    const resolvedItemsSchema =
      "items" in propSchema && propSchema.items && "$ref" in propSchema.items
        ? context.getSchemaByRef(propSchema.items.$ref)
        : undefined;
    isUnionType =
      (resolvedSchema && (resolvedSchema.oneOf?.length || resolvedSchema.anyOf?.length)) ||
      (resolvedItemsSchema &&
        (resolvedItemsSchema.oneOf?.length || resolvedItemsSchema.anyOf?.length))
        ? true
        : false;
  } catch {
    // ignore errors - we couldn't resolve the reference - so we assume it's not a union
  }
  return isUnionType;
}

export function getTypeSpecPrimitiveFromSchema(schema: SupportedOpenAPISchema): string | undefined {
  if (schema.type === "boolean") {
    return "boolean";
  } else if ((schema as any).type === "null") {
    return "null";
  } else if (schema.type === "integer") {
    return getIntegerType(schema);
  } else if (schema.type === "number") {
    return getNumberType(schema);
  } else if (schema.type === "string") {
    return getStringType(schema);
  }
  return;
}

function getIntegerType(schema: SupportedOpenAPISchema): string {
  const format = schema.format ?? "";

  // Check for x-ms-duration extension
  const xmsDuration = (schema as any)["x-ms-duration"];
  if (xmsDuration === "seconds" || xmsDuration === "milliseconds") {
    return "duration";
  }

  switch (format) {
    case "int8":
    case "int16":
    case "int32":
    case "int64":
    case "uint8":
    case "uint16":
    case "uint32":
    case "uint64":
      return format;
    case "double-int":
      return "safeint";
    case "unixtime":
      return "utcDateTime";
    default:
      return "integer";
  }
}

function getNumberType(schema: SupportedOpenAPISchema): string {
  const format = schema.format ?? "";

  // Check for x-ms-duration extension
  const xmsDuration = (schema as any)["x-ms-duration"];
  if (xmsDuration === "seconds" || xmsDuration === "milliseconds") {
    return "duration";
  }

  switch (format) {
    case "decimal":
    case "decimal128":
      return format;
    case "double":
      return "float64";
    case "float":
      return "float32";
    default:
      // Could be either 'float' or 'numeric' - add FIXME?
      return "numeric";
  }
}

function getEnum(schemaEnum: (string | number | boolean | null)[]): string {
  return schemaEnum.map((e) => JSON.stringify(e)).join(" | ");
}
