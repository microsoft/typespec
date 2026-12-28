import type {
  OpenAPI3Encoding,
  OpenAPIDocument3_1,
  Refable,
  SupportedOpenAPIDocuments,
  SupportedOpenAPISchema,
} from "../../../../types.js";
import type { Logger } from "../../../types.js";
import { SchemaToExpressionGenerator } from "../generators/generate-types.js";
import { generateNamespaceName } from "./generate-namespace-name.js";

export interface Context {
  readonly openApi3Doc: SupportedOpenAPIDocuments;
  readonly rootNamespace: string;
  readonly logger: Logger;
  readonly skipDocs?: boolean;

  generateTypeFromRefableSchema(
    schema: Refable<SupportedOpenAPISchema>,
    callingScope: string[],
    isHttpPart?: boolean,
    encoding?: Record<string, OpenAPI3Encoding>,
  ): string;
  /** Generate a type for comparison without descriptions or repeated warnings. */
  generateTypeWithoutDocs(
    schema: Refable<SupportedOpenAPISchema>,
    callingScope: string[],
    isHttpPart?: boolean,
    encoding?: Record<string, OpenAPI3Encoding>,
  ): string;
  getRefName(ref: string, callingScope: string[]): string;
  getSchemaByRef(ref: string): SupportedOpenAPISchema | undefined;
  getByRef<T>(ref: string): T | undefined;

  /**
   * Register a schema as being used in a multipart form context with encoding information.
   * This allows the schema generator to wrap properties with HttpPart when generating the schema definition.
   */
  registerMultipartSchema(ref: string, encoding?: Record<string, OpenAPI3Encoding>): void;

  /**
   * Get the encoding registered for the component schema if any.
   */
  getMultipartSchemaEncoding(ref: string): Record<string, OpenAPI3Encoding> | undefined;
  /**
   * Checks whether a component schema is registered for multipart forms.
   */
  isSchemaReferenceRegisteredForMultipartForm(ref: string): boolean;
  /**
   * Get the type to use for a property that may be an http part.
   * If the property is an http part, it will be wrapped in HttpPart<...>.
   */
  getPartType(
    schema: Refable<SupportedOpenAPISchema>,
    callingScope: string[],
    name: string,
    isHttpPart: boolean,
    encoding: Record<string, OpenAPI3Encoding> | undefined,
    isEnumType: boolean,
    isUnionType: boolean,
  ): string;

  /**
   * Register a schema as representing SSE events.
   * This allows the schema generator to use `@events` instead of @oneOf.
   */
  registerSSEEventSchema(ref: string): void;

  /**
   * Register a schema as being used in an error response body.
   */
  registerErrorResponseSchema(ref: string): void;

  /**
   * Checks whether a schema is registered as an SSE event schema.
   */
  isSSEEventSchema(ref: string): boolean;

  /**
   * Checks whether a schema is registered as an error response body.
   */
  isErrorResponseSchema(ref: string): boolean;

  /**
   * Register a generated component response model.
   */
  registerComponentResponse(ref: string, statusCode: string, name: string): void;

  /**
   * Get the generated model name for a component response and status code, if any.
   */
  getComponentResponseName(ref: string, statusCode: string): string | undefined;

  /**
   * Mark that SSE features are being used, which will trigger including SSE-related imports.
   */
  markSSEUsage(): void;

  /**
   * Check if SSE features are being used.
   */
  isSSEUsed(): boolean;
}

export function createContext(
  openApi3Doc: SupportedOpenAPIDocuments,
  logger?: Logger,
  namespace?: string,
): Context {
  const rootNamespace = namespace
    ? generateNamespaceName(namespace)
    : generateNamespaceName(openApi3Doc.info.title);
  const schemaExpressionGenerator = new SchemaToExpressionGenerator(rootNamespace);

  // Track schemas that are used in multipart forms with their encoding information
  const multipartSchemas = new Map<string, Record<string, OpenAPI3Encoding> | null>();

  // Track schemas that represent SSE events
  const sseEventSchemas = new Set<string>();

  // Track schemas that are used as error response bodies
  const errorResponseSchemas = new Set<string>();

  // Track generated component response models by response reference and status code
  const componentResponseNames = new Map<string, string>();

  // Track if SSE features are used
  let sseUsed = false;

  // Create a default no-op logger if none provided
  const defaultLogger: Logger = {
    trace: () => {},
    warn: () => {},
    error: () => {},
  };

  const context: Context = {
    openApi3Doc,
    rootNamespace,
    logger: logger ?? defaultLogger,
    getRefName(ref: string, callingScope: string[]) {
      return schemaExpressionGenerator.getRefName(ref, callingScope);
    },
    generateTypeFromRefableSchema(
      schema: Refable<SupportedOpenAPISchema>,
      callingScope: string[],
      isHttpPart = false,
      encoding?: Record<string, OpenAPI3Encoding>,
    ) {
      return schemaExpressionGenerator.generateTypeFromRefableSchema(
        schema,
        callingScope,
        isHttpPart,
        encoding,
        this,
      );
    },
    generateTypeWithoutDocs(schema, callingScope, isHttpPart, encoding) {
      return schemaExpressionGenerator.generateTypeFromRefableSchema(
        schema,
        callingScope,
        isHttpPart,
        encoding,
        { ...this, skipDocs: true, logger: defaultLogger },
      );
    },
    getSchemaByRef(ref) {
      return this.getByRef(ref);
    },
    getByRef<T>(ref: string): T | undefined {
      const splitRef = ref.split("/");
      const componentKind = splitRef[2]; // #/components/schemas/Pet -> components
      const componentName = splitRef[3]; // #/components/schemas/Pet -> Pet
      switch (componentKind) {
        case "schemas":
          return openApi3Doc.components?.schemas?.[componentName] as T;
        case "responses":
          return openApi3Doc.components?.responses?.[componentName] as T;
        case "parameters":
          return openApi3Doc.components?.parameters?.[componentName] as T;
        case "examples":
          return openApi3Doc.components?.examples?.[componentName] as T;
        case "requestBodies":
          return openApi3Doc.components?.requestBodies?.[componentName] as T;
        case "headers":
          return openApi3Doc.components?.headers?.[componentName] as T;
        case "securitySchemes":
          return openApi3Doc.components?.securitySchemes?.[componentName] as T;
        case "links":
          return openApi3Doc.components?.links?.[componentName] as T;
        case "callbacks":
          return (openApi3Doc as unknown as OpenAPIDocument3_1).components?.callbacks?.[
            componentName
          ] as T;
        default:
          this.logger.warn(`Unsupported component kind in $ref: ${ref}`);
          return undefined;
      }
    },
    registerMultipartSchema(ref: string, encoding?: Record<string, OpenAPI3Encoding>) {
      multipartSchemas.set(ref, encoding ?? null);
    },
    getMultipartSchemaEncoding(ref: string) {
      const result = multipartSchemas.get(ref);
      return result === null ? undefined : result;
    },
    isSchemaReferenceRegisteredForMultipartForm(ref: string): boolean {
      return multipartSchemas.has(ref);
    },
    getPartType(
      schema: Refable<SupportedOpenAPISchema>,
      callingScope: string[],
      name: string,
      isHttpPart: boolean,
      encoding: Record<string, OpenAPI3Encoding> | undefined,
      isEnumType: boolean,
      isUnionType: boolean,
    ): string {
      return schemaExpressionGenerator.getPartType(
        schema,
        callingScope,
        name,
        isHttpPart,
        encoding,
        isEnumType,
        isUnionType,
        this,
      );
    },
    registerSSEEventSchema(ref: string) {
      sseEventSchemas.add(ref);
    },
    isSSEEventSchema(ref: string): boolean {
      return sseEventSchemas.has(ref);
    },
    registerErrorResponseSchema(ref: string) {
      errorResponseSchemas.add(ref);
    },
    isErrorResponseSchema(ref: string): boolean {
      return errorResponseSchemas.has(ref);
    },
    registerComponentResponse(ref: string, statusCode: string, name: string) {
      componentResponseNames.set(`${ref}:${statusCode}`, name);
    },
    getComponentResponseName(ref: string, statusCode: string): string | undefined {
      return componentResponseNames.get(`${ref}:${statusCode}`);
    },
    markSSEUsage() {
      sseUsed = true;
    },
    isSSEUsed(): boolean {
      return sseUsed;
    },
  };

  return context;
}
