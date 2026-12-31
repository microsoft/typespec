import { printIdentifier } from "@typespec/compiler";
import type { OpenAPI3Encoding, Refable, SupportedOpenAPISchema } from "../../../../types.js";
import type {
  TypeSpecAlias,
  TypeSpecDataTypes,
  TypeSpecEnum,
  TypeSpecModel,
  TypeSpecModelProperty,
  TypeSpecScalar,
  TypeSpecUnion,
} from "../interfaces.js";
import type { Context } from "../utils/context.js";
import { getDecoratorsForSchema } from "../utils/decorators.js";
import { generateDocs } from "../utils/docs.js";
import { literalType } from "./common.js";
import { generateDecorators, generateDirectives } from "./generate-decorators.js";
import {
  getTypeSpecPrimitiveFromSchema,
  isReferencedEnumType,
  isReferencedUnionType,
  SchemaToExpressionGenerator,
} from "./generate-types.js";

const SSE_TERMINAL_EVENT_EXTENSION = "x-ms-sse-terminal-event";

export function generateDataType(type: TypeSpecDataTypes, context: Context): string {
  switch (type.kind) {
    case "alias":
      return generateAlias(type, context);
    case "enum":
      return generateEnum(type);
    case "model":
      return generateModel(type, context);
    case "scalar":
      return generateScalar(type, context);
    case "union":
      return generateUnion(type, context);
  }
}

function generateAlias(alias: TypeSpecAlias, context: Context): string {
  // Since aliases are not represented in the TypeGraph,
  // generate a model so that the model name is present in emitted OpenAPI3.
  // May revisit to allow emitting actual alias.
  const sourceModel = context.getRefName(alias.ref, alias.scope);
  return `model ${alias.name} is ${sourceModel};`;
}

function generateEnum(tsEnum: TypeSpecEnum): string {
  const definitions: string[] = [];

  if (tsEnum.doc) {
    definitions.push(generateDocs(tsEnum.doc));
  }

  definitions.push(...generateDirectives(tsEnum.directives));
  definitions.push(...generateDecorators(tsEnum.decorators));
  definitions.push(`enum ${tsEnum.name} {`);

  const schema = tsEnum.schema;

  if (schema.enum) {
    definitions.push(...schema.enum.map((e) => `${printIdentifier(`${e}`, "disallow-reserved")},`));
  }

  definitions.push("}");

  return definitions.join("\n");
}

function generateScalar(scalar: TypeSpecScalar, context: Context): string {
  const definitions: string[] = [];

  if (scalar.doc) {
    definitions.push(generateDocs(scalar.doc));
  }

  definitions.push(...generateDirectives(scalar.directives));
  definitions.push(...generateDecorators(scalar.decorators));
  const type = context.generateTypeFromRefableSchema(scalar.schema, scalar.scope);

  if (type === "unknown") {
    definitions.push(
      scalar.decorators.some((decorator) => decorator.name === "example")
        ? `union ${scalar.name} { unknown }`
        : `scalar ${scalar.name};`,
    );
  } else {
    definitions.push(`scalar ${scalar.name} extends ${type};`);
  }

  return definitions.join("\n");
}

function generateSSEEventVariants(
  members: Refable<SupportedOpenAPISchema>[],
  union: TypeSpecUnion,
  context: Context,
  getVariantName: (member: Refable<SupportedOpenAPISchema>) => string,
): string[] {
  // Generate SSE event variants: eventName: DataType,
  // Sort so terminal events come last
  const sortedMembers = [...members].sort((a, b) => {
    const aSchema = "$ref" in a ? context.getSchemaByRef(a.$ref) : a;
    const bSchema = "$ref" in b ? context.getSchemaByRef(b.$ref) : b;

    const aIsTerminal = !!aSchema?.[SSE_TERMINAL_EVENT_EXTENSION];
    const bIsTerminal = !!bSchema?.[SSE_TERMINAL_EVENT_EXTENSION];

    if (aIsTerminal && !bIsTerminal) return 1; // a comes after b
    if (!aIsTerminal && bIsTerminal) return -1; // a comes before b
    return 0; // maintain original order for same type
  });

  return sortedMembers.map((member) => {
    try {
      const memberSchema = "$ref" in member ? context.getSchemaByRef(member.$ref) : member;
      if (!memberSchema || typeof memberSchema !== "object" || !memberSchema.properties) {
        // Fallback to regular generation if we can't parse the event structure
        return (
          getVariantName(member) + context.generateTypeFromRefableSchema(member, union.scope) + ","
        );
      }

      // Use any to access properties since the types are complex
      const props = memberSchema.properties;

      // Extract event name from event.const
      let eventName: string | undefined;
      if (props.event) {
        const eventProp = props.event;
        if ("const" in eventProp && eventProp.const && typeof eventProp.const === "string") {
          eventName = eventProp.const;
        } else if (
          "enum" in eventProp &&
          eventProp.enum?.[0] &&
          typeof eventProp.enum[0] === "string"
        ) {
          eventName = eventProp.enum[0];
        }
      }

      // Check for terminal events or special cases
      if (!eventName) {
        // Check if this is a terminal event (no event name, just data)
        if ("const" in props.data && props.data.const) {
          const terminalValue = props.data.const;
          const isTerminal = memberSchema[SSE_TERMINAL_EVENT_EXTENSION];
          const contentType = "contentMediaType" in props.data && props.data.contentMediaType;

          let decorators = "";
          if (contentType) {
            decorators += `\n  @TypeSpec.Events.contentType("${contentType}")`;
          }
          if (isTerminal) {
            decorators += `\n  @TypeSpec.SSE.terminalEvent`;
            decorators += `\n  @extension("${SSE_TERMINAL_EVENT_EXTENSION}", true)`;
          }

          return `${decorators}\n  "${terminalValue}",`;
        }
        // Fallback to regular generation
        return (
          getVariantName(member) + context.generateTypeFromRefableSchema(member, union.scope) + ","
        );
      }

      // Extract data type and content type from data.contentSchema
      let dataType = "unknown";
      let contentType: string | undefined;

      if (props.data) {
        const dataProp = props.data;

        // Get content type if specified
        if ("contentMediaType" in dataProp && dataProp.contentMediaType) {
          contentType = dataProp.contentMediaType;
        }

        // Check for contentSchema (OpenAPI extension)
        if ("contentSchema" in dataProp && dataProp.contentSchema) {
          const contentSchema = dataProp.contentSchema;
          // Special handling for byte data which should map to Base64/bytes
          if (
            contentSchema &&
            typeof contentSchema === "object" &&
            "type" in contentSchema &&
            contentSchema.type === "object" &&
            contentSchema.properties?.data
          ) {
            const dataProperty = contentSchema.properties.data;
            if (
              "type" in dataProperty &&
              dataProperty.type === "string" &&
              "format" in dataProperty &&
              dataProperty.format === "byte"
            ) {
              dataType = "Base64";
            } else {
              dataType = context.generateTypeFromRefableSchema(dataProp.contentSchema, union.scope);
            }
          } else {
            dataType = context.generateTypeFromRefableSchema(dataProp.contentSchema, union.scope);
          }
        } else if ("type" in dataProp && dataProp.type && typeof dataProp.type === "string") {
          // Simple type like string
          dataType = dataProp.type;
        }
      }

      // Build decorators for this event variant
      let decorators = "";
      if (contentType && contentType !== "application/json") {
        decorators += `\n  @TypeSpec.Events.contentType("${contentType}")`;
      }

      // Check if this is a terminal event
      const isTerminal = memberSchema[SSE_TERMINAL_EVENT_EXTENSION];
      if (isTerminal) {
        decorators += `\n  @TypeSpec.SSE.terminalEvent`;
        decorators += `\n  @extension("${SSE_TERMINAL_EVENT_EXTENSION}", true)`;
      }

      return `${decorators}\n  ${printIdentifier(eventName)}: ${dataType},`;
    } catch (error) {
      // If any error occurs, fall back to regular generation
      return (
        getVariantName(member) + context.generateTypeFromRefableSchema(member, union.scope) + ","
      );
    }
  });
}

function generateUnion(union: TypeSpecUnion, context: Context): string {
  const definitions: string[] = [];

  if (union.doc) {
    definitions.push(generateDocs(union.doc));
  }

  definitions.push(...generateDirectives(union.directives));
  definitions.push(...generateDecorators(union.decorators));

  definitions.push(`union ${union.name} {`);

  const schema = union.schema;

  const getVariantName = (member: Refable<SupportedOpenAPISchema>) => {
    const discriminator = schema.discriminator;
    if (discriminator === undefined) {
      return "";
    }

    let mappedName: string | undefined;
    if ("$ref" in member) {
      mappedName = Object.entries(discriminator.mapping ?? {}).find(
        ([, target]) => target === member.$ref,
      )?.[0];
      if (mappedName === undefined && "defaultMapping" in discriminator) {
        const { defaultMapping } = discriminator;
        if (
          defaultMapping !== undefined &&
          (member.$ref === defaultMapping ||
            member.$ref === `#/components/schemas/${defaultMapping}`)
        ) {
          return "";
        }
      }
    }

    const memberSchema = "$ref" in member ? context.getSchemaByRef(member.$ref) : member;
    const propertySchema = memberSchema?.properties?.[discriminator.propertyName];
    const value =
      mappedName ??
      (propertySchema && "const" in propertySchema && typeof propertySchema.const === "string"
        ? propertySchema.const
        : undefined) ??
      (propertySchema && "enum" in propertySchema && propertySchema.enum?.[0]);
    if (value === "") {
      return "``: ";
    }
    return value ? `${printIdentifier(`${value}`, "disallow-reserved")}: ` : "";
  };
  if (schema.enum) {
    definitions.push(...schema.enum.map((e) => `${literalType(e)},`));
  } else if (schema.oneOf) {
    // Check if this is an SSE event union
    const isSSEEventUnion = union.decorators.some(
      (d) => d.name === "TypeSpec.Events.events" || d.name === "events",
    );

    if (isSSEEventUnion) {
      definitions.push(...generateSSEEventVariants(schema.oneOf, union, context, getVariantName));
    } else {
      // Regular union generation
      definitions.push(
        ...schema.oneOf.map(
          (member) =>
            getVariantName(member) +
            context.generateTypeFromRefableSchema(member, union.scope) +
            ",",
        ),
      );
    }
  } else if (schema.anyOf) {
    definitions.push(
      ...schema.anyOf.map(
        (member) =>
          getVariantName(member) + context.generateTypeFromRefableSchema(member, union.scope) + ",",
      ),
    );
  } else if (
    Array.isArray(schema.type) &&
    schema.type.length === 2 &&
    schema.type.includes("null")
  ) {
    // Handle OpenAPI 3.1 type arrays like ["integer", "null"]
    // Only handle the case of exactly 2 types where one is "null"
    for (const t of schema.type) {
      if (t === "null") {
        definitions.push("null,");
      } else {
        // Create a schema with a single type to reuse existing logic
        const singleTypeSchema = { ...schema, type: t, nullable: undefined };
        const type = context.generateTypeFromRefableSchema(singleTypeSchema, union.scope);
        definitions.push(`${type},`);
      }
    }
  } else {
    // check if it's a primitive type
    const primitiveType = getTypeSpecPrimitiveFromSchema(schema);
    if (primitiveType) {
      definitions.push(`${primitiveType},`);
    } else if (schema.type === "array" || schema.items) {
      // For arrays, we'll create a non-nullable schema and let the union itself handle
      // the nullability of the schema overall.
      const schemaWithoutNullable = { ...schema, nullable: undefined };
      const arrayType = context.generateTypeFromRefableSchema(schemaWithoutNullable, union.scope);
      definitions.push(`${arrayType},`);
    }
  }

  if ("nullable" in schema && schema.nullable) {
    definitions.push("null,");
  }

  definitions.push("}");

  return definitions.join("\n");
}

function generateModel(model: TypeSpecModel, context: Context): string {
  const definitions: string[] = [];
  const modelDeclaration = generateModelDeclaration(model);

  if (model.doc) {
    definitions.push(generateDocs(model.doc));
  }

  definitions.push(...generateDirectives(model.directives));
  definitions.push(...generateDecorators(model.decorators));
  definitions.push(modelDeclaration.open);

  if (model.spread?.length) {
    definitions.push(...model.spread.map((spread) => `...${spread};`));
  }

  definitions.push(
    ...model.properties.map((prop) =>
      generateModelProperty(
        prop,
        model.scope,
        context,
        model.isModelReferencedAsMultipartRequestBody,
        model.encoding,
      ),
    ),
  );

  if (model.additionalProperties) {
    definitions.push(
      `...Record<${context.generateTypeFromRefableSchema(model.additionalProperties, model.scope)}>;`,
    );
  }

  if (modelDeclaration.close) definitions.push(modelDeclaration.close);

  return definitions.join("\n");
}

export function generateModelProperty(
  prop: TypeSpecModelProperty,
  containerScope: string[],
  context: Context,
  isModelReferencedAsMultipartRequestBody?: boolean,
  encoding?: Record<string, OpenAPI3Encoding>,
): string {
  const propertyType = context.generateTypeFromRefableSchema(prop.schema, containerScope);

  // Directives come before decorators
  const directives = generateDirectives(prop.directives);

  // Decorators will be a combination of top-level (parameters) and
  // schema-level decorators.
  const hasExamples = prop.decorators.some((decorator) => decorator.name === "example");
  const decorators = generateDecorators(
    [
      ...prop.decorators,
      ...getDecoratorsForSchema(prop.schema, context).filter(
        (decorator) => decorator.name !== "example" || !hasExamples,
      ),
    ],
    isModelReferencedAsMultipartRequestBody
      ? SchemaToExpressionGenerator.decoratorNamesToExcludeForParts
      : [],
  ).join(" ");

  const isEnumType = isReferencedEnumType(prop.schema, context);
  const isUnionType = isReferencedUnionType(prop.schema, context);

  const defaultValue = isModelReferencedAsMultipartRequestBody
    ? ""
    : context.generateDefaultValue(prop.schema, containerScope);

  const doc = prop.doc ? generateDocs(prop.doc) : "";

  // Format: doc, directives (each on new line), decorators (space separated), property definition
  const directiveLines = directives.length > 0 ? directives.join("\n") + "\n" : "";

  return `${doc}${directiveLines}${decorators} ${prop.name}${prop.isOptional ? "?" : ""}: ${context.getPartType(propertyType, prop.name, isModelReferencedAsMultipartRequestBody ?? false, encoding, isEnumType, isUnionType)}${defaultValue};`;
}

export function generateModelExpression(
  props: TypeSpecModelProperty[],
  containerScope: string[],
  context: Context,
): string {
  return `{ ${props.map((prop) => generateModelProperty(prop, containerScope, context)).join(" ")} }`;
}

type ModelDeclarationOutput = { open: string; close?: string };

function generateModelDeclaration(model: TypeSpecModel): ModelDeclarationOutput {
  const modelName = model.name;

  if (model.is) {
    return { open: `model ${modelName} is ${model.is};` };
  }

  if (model.extends) {
    return { open: `model ${modelName} extends ${model.extends} {`, close: "}" };
  }

  return { open: `model ${modelName} {`, close: "}" };
}
