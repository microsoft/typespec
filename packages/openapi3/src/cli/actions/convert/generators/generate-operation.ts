import type { Refable, SupportedOpenAPISchema } from "../../../../types.js";
import type {
  TypeSpecOperation,
  TypeSpecOperationParameter,
  TypeSpecRequestBody,
} from "../interfaces.js";
import type { Context } from "../utils/context.js";
import { generateDocs } from "../utils/docs.js";
import { generateDecorators, generateDirectives } from "./generate-decorators.js";
import { generateOperationReturnType } from "./generate-response-expressions.js";

export function generateOperation(operation: TypeSpecOperation, context: Context): string {
  const preamble: string[] = [];
  const operationParts: string[] = [];

  if (operation.doc) {
    preamble.push(generateDocs(operation.doc));
  }

  // Directives (e.g. #deprecated) must each be on their own line before the operation
  preamble.push(...generateDirectives(operation.directives));

  operationParts.push(...operation.tags.map((t) => `@tag("${t}")`));

  operationParts.push(generateDecorators(operation.decorators).join(" "));

  // generate parameters
  const parameters: string[] = [
    ...operation.parameters.map((p) => generateOperationParameter(operation, p, context)),
    ...generateRequestBodyParameters(operation.requestBodies, context),
  ];

  const responses = generateOperationReturnType(operation, context);
  operationParts.push(...responses.examples);

  if (operation.fixmes?.length) {
    operationParts.push("\n", ...operation.fixmes.map((f) => `// FIXME: ${f}\n`));
  }

  operationParts.push(`op ${operation.name}(${parameters.join(", ")}): ${responses.returnType};`);

  const preambleStr = preamble.join("\n");
  const operationStr = operationParts.join(" ");

  return preambleStr ? `${preambleStr}\n${operationStr}` : operationStr;
}

function generateOperationParameter(
  operation: TypeSpecOperation,
  parameter: Refable<TypeSpecOperationParameter>,
  context: Context,
) {
  if ("$ref" in parameter) {
    return `...${context.getRefName(parameter.$ref, operation.scope)}`;
  }

  const preamble: string[] = [];
  const definitions: string[] = [];

  if (parameter.doc) {
    preamble.push(generateDocs(parameter.doc));
  }

  preamble.push(...generateDirectives(parameter.directives));

  definitions.push(...generateDecorators(parameter.decorators));

  definitions.push(
    `${parameter.name}${parameter.isOptional ? "?" : ""}: ${context.generateTypeFromRefableSchema(parameter.schema, operation.scope)}${context.generateDefaultValue(parameter.schema, operation.scope)}`,
  );

  const preambleStr = preamble.join("\n");
  const parameterStr = definitions.join(" ");

  return preambleStr ? `${preambleStr}\n${parameterStr}` : parameterStr;
}

function generateRequestBodyParameters(
  requestBodies: TypeSpecRequestBody[],
  context: Context,
): string[] {
  if (!requestBodies.length) {
    return [];
  }

  const definitions: string[] = [];

  // Keep the declared media type when HTTP might infer a different one for an example body.
  const contentTypes = requestBodies.map((r) => r.contentType);
  const hasReferencedBodyExamples = requestBodies.some(({ schema }) => {
    const referenced = schema && "$ref" in schema && context.getSchemaByRef(schema.$ref);
    return referenced && "examples" in referenced;
  });
  if (!supportsOnlyJson(contentTypes) || hasReferencedBodyExamples) {
    definitions.push(`@header contentType: ${contentTypes.map((c) => `"${c}"`).join(" | ")}`);
  }

  // Check if any content type is multipart
  const isMultipart = requestBodies.some((r) => r.contentType.startsWith("multipart/"));
  // Get the set of referenced types
  const bodySchemas = requestBodies.filter((r) => !!r.schema);
  const body = Array.from(
    new Set(
      bodySchemas.map((r) =>
        context.generateTypeFromRefableSchema(r.schema!, [], isMultipart, r.encoding),
      ),
    ),
  ).join(" | ");

  if (body) {
    let doc = "";
    if (requestBodies[0].doc) {
      doc = generateDocs(requestBodies[0].doc);
    }
    if (isMultipart) {
      definitions.push(`${doc}@multipartBody body: ${body}`);
    } else {
      const defaultValue = generateBodyDefaultValue(
        bodySchemas.map((r) => r.schema!),
        context,
      );
      definitions.push(`${doc}@body body: ${body}${defaultValue}`);
    }
  }

  return definitions;
}

/** Several content types can have the same default value, but the body can only have one. */
function generateBodyDefaultValue(
  schemas: Refable<SupportedOpenAPISchema>[],
  context: Context,
): string {
  const expressions = new Set(schemas.map((schema) => context.generateDefaultValue(schema, [])));
  if (expressions.size > 1) {
    // The same value is written in different ways for different types, such as an enum and a string
    const [value, ...otherValues] = new Set(
      schemas.map((schema) => JSON.stringify((schema as { default?: unknown }).default)),
    );
    if (value === undefined || otherValues.length > 0) return "";
  }
  return [...expressions].find((expression) => expression !== "") ?? "";
}

function supportsOnlyJson(contentTypes: string[]) {
  return contentTypes.length === 1 && contentTypes[0] === "application/json";
}
