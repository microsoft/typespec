import {
  createTypeSpecLibrary,
  definePackageFlags,
  type JSONSchemaType,
  paramMessage,
} from "@typespec/compiler";

/**
 * File type
 */
export type FileType = "yaml" | "json";

/**
 * Strategy for handling the int64 type in the resulting json schema.
 * - string: As a string
 * - number: As a number (In JavaScript, int64 cannot be accurately represented as number)
 *
 */
export type Int64Strategy = "string" | "number";

/**
 * Strategy for handling models with the discriminator decorator.
 * - ignore: Emit as regular object schema (default)
 * - oneOf: Emit a oneOf schema with references to all derived models (closed union)
 * - anyOf: Emit an anyOf schema with references to all derived models (open union)
 */
export type PolymorphicModelsStrategy = "ignore" | "oneOf" | "anyOf";

/**
 * Json schema emitter options
 */
export interface JSONSchemaEmitterOptions {
  /**
   * Serialize the schema as either yaml or json.
   * @defaultValue yaml
   */
  "file-type"?: FileType;

  /**
   * File name template for each schema. Supports `{name}` for the declaration name
   * and `{ext}` for the extension selected by `file-type`.
   * Directory separators and `#` are not allowed; use `emitter-output-dir` for the output directory.
   * Also determines implicit schema ids and references. Does not change the bundle
   * file name, which is controlled by `bundleId`.
   * @defaultValue `{name}.{ext}`
   */
  "file-name"?: string;

  /**
   * How to handle 64-bit integers on the wire. Options are:
   *
   * - string: Serialize as a string (widely interoperable)
   * - number: Serialize as a number (not widely interoperable)
   */
  "int64-strategy"?: Int64Strategy;

  /**
   * When provided, bundle all the schemas into a single JSON Schema document
   * with schemas under $defs. The provided id is the id of the root document
   * and is also used for the file name.
   */
  bundleId?: string;

  /**
   * When true, emit all model declarations to JSON Schema without requiring
   * the `@jsonSchema` decorator.
   */
  emitAllModels?: boolean;

  /**
   * When true, emit all references as JSON Schema files, even if the referenced
   * type does not have the `@jsonSchema` decorator or is not within a namespace
   * with the `@jsonSchema` decorator.
   */
  emitAllRefs?: boolean;

  /**
   * If true, then for models emitted as object schemas we default `unevaluatedProperties` to `{ not: {} }`,
   * if not explicitly specified elsewhere.
   * @defaultValue false
   */
  "seal-object-schemas"?: boolean;

  /**
   * Strategy for emitting models with the discriminator decorator.
   * - ignore: Emit as regular object schema (default)
   * - oneOf: Emit a oneOf schema with references to all derived models (closed union)
   * - anyOf: Emit an anyOf schema with references to all derived models (open union)
   * @defaultValue "ignore"
   */
  "polymorphic-models-strategy"?: PolymorphicModelsStrategy;
}

/**
 * Internal: Json Schema emitter options schema
 */
export const EmitterOptionsSchema: JSONSchemaType<JSONSchemaEmitterOptions> = {
  type: "object",
  additionalProperties: false,
  properties: {
    "file-type": {
      type: "string",
      enum: ["yaml", "json"],
      nullable: true,
      description: "Serialize the schema as either yaml or json.",
    },
    "file-name": {
      type: "string",
      nullable: true,
      default: "{name}.{ext}",
      description: [
        "File name template for each schema. Supports `{name}` for the declaration name",
        "and `{ext}` for the extension selected by `file-type`.",
        "Directory separators and `#` are not allowed; use `emitter-output-dir` for the output directory.",
        "Also determines implicit schema ids and references. Does not change the bundle",
        "file name, which is controlled by `bundleId`.",
      ].join("\n"),
    },
    "int64-strategy": {
      type: "string",
      enum: ["string", "number"],
      nullable: true,
      description: `How to handle 64 bit integers on the wire. Options are:

* string: serialize as a string (widely interoperable)
* number: serialize as a number (not widely interoperable)`,
    },
    bundleId: {
      type: "string",
      nullable: true,
      description:
        "When provided, bundle all the schemas into a single json schema document with schemas under $defs. The provided id is the id of the root document and is also used for the file name.",
    },
    emitAllModels: {
      type: "boolean",
      nullable: true,
      description:
        "When true, emit all model declarations to JSON Schema without requiring the @jsonSchema decorator.",
    },
    emitAllRefs: {
      type: "boolean",
      nullable: true,
      description:
        "When true, emit all references as json schema files, even if the referenced type does not have the `@jsonSchema` decorator or is not within a namespace with the `@jsonSchema` decorator.",
    },
    "seal-object-schemas": {
      type: "boolean",
      nullable: true,
      default: false,
      description: [
        "If true, then for models emitted as object schemas we default `unevaluatedProperties` to `{ not: {} }`,",
        "if not explicitly specified elsewhere.",
        "Default: `false`",
      ].join("\n"),
    },
    "polymorphic-models-strategy": {
      type: "string",
      enum: ["ignore", "oneOf", "anyOf"],
      nullable: true,
      default: "ignore",
      description: [
        "Strategy for emitting models with the @discriminator decorator:",
        "- ignore: Emit as regular object schema (default). Derived models use allOf to reference their base model.",
        "- oneOf: Emit a oneOf schema with references to all derived models (closed union)",
        "- anyOf: Emit an anyOf schema with references to all derived models (open union)",
        "",
        "When using oneOf or anyOf, derived models will inline all properties from their base model",
        "instead of using allOf references. This avoids circular references in the generated schemas,",
        "since the base model references derived models via oneOf/anyOf.",
      ].join("\n"),
    },
  },
  required: [],
};

/** Internal: TypeSpec library definition */
export const $lib = createTypeSpecLibrary({
  name: "@typespec/json-schema",
  diagnostics: {
    "invalid-file-name": {
      severity: "error",
      messages: {
        default:
          "The 'file-name' option must not contain directory separators. Use 'emitter-output-dir' to configure the output directory.",
        empty:
          "The 'file-name' option must resolve to a non-empty file name other than '.' or '..'. Use '{name}' and '{ext}' as placeholders.",
        fragment: "The 'file-name' option must not contain '#', which is a URI fragment delimiter.",
      },
    },
    "duplicate-output-file": {
      severity: "error",
      messages: {
        default: paramMessage`Multiple schemas emit to the same file "${"file"}". Configure 'file-name' to produce unique filenames.`,
      },
    },
    "invalid-prefix-items": {
      severity: "error",
      messages: {
        default: "@prefixItems requires a tuple of types.",
      },
    },
    "invalid-default": {
      severity: "error",
      messages: {
        default: paramMessage`Invalid type '${"type"}' for a default value`,
      },
    },
    "duplicate-id": {
      severity: "error",
      messages: {
        default: paramMessage`There are multiple types with the same id "${"id"}".`,
      },
    },
    "inline-cycle": {
      severity: "error",
      messages: {
        default: paramMessage`Cycle detected in '${"type"}'. Declare it as a named model so it can be referenced.`,
      },
    },
    "unknown-scalar": {
      severity: "warning",
      messages: {
        default: paramMessage`Scalar '${"name"}' is not a known scalar type and doesn't extend a known scalar type.`,
      },
    },
  },
  emitter: {
    options: EmitterOptionsSchema as JSONSchemaType<JSONSchemaEmitterOptions>,
  },
  state: {
    JsonSchema: { description: "State indexing types marked with @jsonSchema" },
    "JsonSchema.baseURI": { description: "Contains data configured with @baseUri decorator" },
    "JsonSchema.multipleOf": { description: "Contains data configured with @multipleOf decorator" },
    "JsonSchema.id": { description: "Contains data configured with @id decorator" },
    "JsonSchema.oneOf": { description: "Contains data configured with @oneOf decorator" },
    "JsonSchema.contains": { description: "Contains data configured with @contains decorator" },
    "JsonSchema.minContains": {
      description: "Contains data configured with @minContains decorator",
    },
    "JsonSchema.maxContains": {
      description: "Contains data configured with @maxContains decorator",
    },
    "JsonSchema.uniqueItems": {
      description: "Contains data configured with @uniqueItems decorator",
    },
    "JsonSchema.minProperties": {
      description: "Contains data configured with @minProperties decorator",
    },
    "JsonSchema.maxProperties": {
      description: "Contains data configured with @maxProperties decorator",
    },
    "JsonSchema.contentEncoding": {
      description: "Contains data configured with @contentEncoding decorator",
    },
    "JsonSchema.contentSchema": {
      description: "Contains data configured with @contentSchema decorator",
    },
    "JsonSchema.contentMediaType": {
      description: "Contains data configured with @contentMediaType decorator",
    },
    "JsonSchema.prefixItems": {
      description: "Contains data configured with @prefixItems decorator",
    },
    "JsonSchema.extension": { description: "Contains data configured with @extension decorator" },
  },
} as const);

/** Internal: TypeSpec flags */
export const $flags = definePackageFlags({});

export const { reportDiagnostic, createStateSymbol, stateKeys: JsonSchemaStateKeys } = $lib;

export type JsonSchemaLibrary = typeof $lib;
