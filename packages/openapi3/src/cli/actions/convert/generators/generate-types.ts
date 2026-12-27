import { printIdentifier } from "@typespec/compiler";
import type { OpenAPI3Encoding, Refable, SupportedOpenAPISchema } from "../../../../types.js";
import type { Context } from "../utils/context.js";
import { getDecoratorsForSchema, getValueExpression } from "../utils/decorators.js";
import { getScopeAndName } from "../utils/get-scope-and-name.js";
import { getStringType } from "./common.js";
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
      return this.getRefName(schema.$ref, callingScope);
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

    return type;
  }

  /**
   * Generates the ` = value` part of a property or parameter, or an empty string if it has no default value.
   * Only properties and parameters can have a default value in TypeSpec, types cannot.
   */
  public generateDefaultValue(
    schema: Refable<SupportedOpenAPISchema>,
    callingScope: string[],
    context: Context,
  ): string {
    // Sibling keywords alongside $ref are allowed in OpenAPI 3.1+
    let schemaWithDefault: Refable<SupportedOpenAPISchema> & { default?: unknown } = schema;
    if (schemaWithDefault.default === undefined && !("$ref" in schema)) {
      // A union without its own default value uses the first one of its members
      schemaWithDefault =
        (schema.anyOf ?? schema.oneOf)?.find(
          (member) => !("$ref" in member) && member.default !== undefined,
        ) ?? schema;
    }

    const value = schemaWithDefault.default;
    if (value === undefined || (value === null && !acceptsNull(schema, context))) {
      return "";
    }
    const expression = getValueExpression(value, schemaWithDefault, context, {
      callingScope,
      description: "default value",
    });
    return expression === undefined ? "" : ` = ${expression}`;
  }

  private getAllOfType(
    schema: SupportedOpenAPISchema,
    callingScope: string[],
    context?: Context,
  ): string {
    const requiredProps: string[] = schema.required || [];
    let properties: Record<string, Refable<SupportedOpenAPISchema>> = {};
    const baseTypes: string[] = [];

    for (const member of schema.allOf || []) {
      if ("$ref" in member) {
        // If it's a $ref, process it as inheritance/extension and add to the list
        baseTypes.push(this.getRefName(member.$ref, callingScope));
      } else if (member.properties) {
        properties = { ...properties, ...member.properties };
        if (member.required) {
          requiredProps.push(...member.required);
        }
      }
    }

    const props: string[] = [];
    for (const name of Object.keys(properties)) {
      const isOptional = !requiredProps.includes(name) ? "?" : "";
      const type = this.generateTypeFromRefableSchema(
        properties[name],
        callingScope,
        false,
        undefined,
        context,
      );
      const defaultValue = context
        ? this.generateDefaultValue(properties[name], callingScope, context)
        : "";
      props.push(`${printIdentifier(name)}${isOptional}: ${type}${defaultValue}`);
    }

    if (baseTypes.length > 0 && props.length > 0) {
      // When there are both inherited types and properties
      return `${baseTypes.join(" & ")} & {${props.join("; ")}}`;
    } else if (baseTypes.length > 0) {
      // When there are only inherited types
      return baseTypes.join(" & ");
    } else {
      // When there are only properties
      return `{${props.join("; ")}}`;
    }
  }

  private getUnionType(
    members: Refable<SupportedOpenAPISchema>[],
    callingScope: string[],
    context?: Context,
  ): string {
    const definitions: string[] = [];

    for (const item of members) {
      definitions.push(
        this.generateTypeFromRefableSchema(item, callingScope, false, undefined, context),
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
    const propTypeWithoutNull = propType.replace(/ \| null/g, "");
    const encodingForProperty = encoding?.[name];
    const filePartType =
      encodingForProperty?.contentType &&
      this.shouldUpgradeToFileDefinition(propType, encodingForProperty.contentType)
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
    return `HttpPart<${filePartType ?? propType}${contentTypeHeader}>`;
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
        const defaultValue =
          context && !isHttpPart
            ? this.generateDefaultValue(originalPropSchema, callingScope, context)
            : "";
        props.push(
          `${decorators}${printIdentifier(name)}${isOptional}: ${this.getPartType(propType, name, isHttpPart, encoding, isEnumType, isUnionType)}${defaultValue}`,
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

/** Whether a schema has no keyword that determines a type, so that an inline type for it is `unknown`. */
function isUnconstrained(schema: Refable<SupportedOpenAPISchema>): boolean {
  return ["$ref", "type", "const", "enum", "anyOf", "oneOf", "allOf"]
    .concat("items", "properties", "additionalProperties")
    .every((keyword) => (schema as Record<string, unknown>)[keyword] === undefined);
}

/** Whether `null` can be assigned to the type generated for a schema. */
function acceptsNull(
  schema: Refable<SupportedOpenAPISchema>,
  context: Context,
  visitedRefs: ReadonlySet<string> = new Set(),
): boolean {
  if ("$ref" in schema) {
    if (visitedRefs.has(schema.$ref)) return false;
    const target = context.getSchemaByRef(schema.$ref);
    if (!target) return true;
    // A component without any keyword becomes a scalar, which is not `unknown`
    return (
      !isUnconstrained(target) &&
      acceptsNull(target, context, new Set([...visitedRefs, schema.$ref]))
    );
  }
  const memberAcceptsNull = (member: Refable<SupportedOpenAPISchema>) =>
    acceptsNull(member, context, visitedRefs);
  return (
    isUnconstrained(schema) ||
    ("nullable" in schema && schema.nullable === true) ||
    (Array.isArray(schema.type) ? schema.type.includes("null") : (schema.type as any) === "null") ||
    schema.const === null ||
    (schema.enum as unknown[] | undefined)?.includes(null) === true ||
    [...(schema.anyOf ?? []), ...(schema.oneOf ?? [])].some(memberAcceptsNull) ||
    // Inline members of `allOf` become an object type
    (schema.allOf?.length === 1 && "$ref" in schema.allOf[0] && memberAcceptsNull(schema.allOf[0]))
  );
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
