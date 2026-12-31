import type {
  CreateSdkContextOptions,
  DecoratedType,
  SdkArrayType,
  SdkBodyParameter,
  SdkBuiltInType,
  SdkClientType,
  SdkConstantType,
  SdkContext,
  SdkDateTimeType,
  SdkDictionaryType,
  SdkDurationType,
  SdkEnumType,
  SdkEnumValueType,
  SdkHeaderParameter,
  SdkHttpErrorResponse,
  SdkHttpOperation,
  SdkHttpResponse,
  SdkLroPagingServiceMethod,
  SdkLroServiceMetadata,
  SdkLroServiceMethod,
  SdkMethodResponse,
  SdkModelPropertyType,
  SdkModelType,
  SdkPathParameter,
  SdkQueryParameter,
  SdkServiceMethod,
  SdkServiceResponseHeader,
  SdkSseMetadata,
  SdkType,
  SdkUnionType,
} from "@azure-tools/typespec-client-generator-core";
import {
  InitializedByFlags,
  UsageFlags,
  createSdkContext,
  getAllModels,
  getClientNameOverride,
  getClientOptions,
  getHttpOperationParameter,
  isHttpMetadata,
  isSdkBuiltInKind,
  isSdkIntKind,
} from "@azure-tools/typespec-client-generator-core";
import type {
  DiagnosticTarget,
  EmitContext,
  Interface,
  Namespace,
  Operation,
  Program,
  Type,
  TypeNameOptions,
  Union,
} from "@typespec/compiler";
import {
  NoTarget,
  compilerAssert,
  getDoc,
  getNamespaceFullName,
  getOverloadedOperation,
  getSummary,
  isArrayModelType,
  isRecordModelType,
  listServices,
} from "@typespec/compiler";
import { $ } from "@typespec/compiler/typekit";
import type { Authentication, HttpStatusCodeRange, HttpStatusCodesEntry } from "@typespec/http";
import { Visibility, getAuthentication } from "@typespec/http";
import type {} from "@typespec/http-client/typekit";
import { getSegment } from "@typespec/rest";
import { getAddedOnVersions } from "@typespec/versioning";
import type {
  Client as CodeModelClient,
  EncodedProperty,
  EncodedSchema,
  Serializable,
} from "./common/client.js";
import {
  addGlobalParameters,
  addSubClient,
  createClient,
  createPageableContinuationToken,
} from "./common/client.js";
import type { CodeModel } from "./common/code-model.js";
import { addGlobalParameter, createCodeModel } from "./common/code-model.js";
import type {
  LongRunningMetadata,
  LongRunningOperationIdMetadata,
} from "./common/long-running-metadata.js";
import { createLongRunningMetadata } from "./common/long-running-metadata.js";
import type { Operation as CodeModelOperation, Request, SseMetadata } from "./common/operation.js";
import {
  addException,
  addOperation,
  addParameter,
  addRequest,
  addResponse,
  createConvenienceApi,
  createOperation,
  createOperationGroup,
  createRequest,
} from "./common/operation.js";
import { addSchema } from "./common/schemas.js";
import type { ChoiceSchema, SealedChoiceSchema } from "./common/schemas/choice.js";
import { createChoiceSchema, createSealedChoiceSchema } from "./common/schemas/choice.js";
import type { ConstantSchema } from "./common/schemas/constant.js";
import { createConstantSchema, createConstantValue } from "./common/schemas/constant.js";
import type {
  AnySchema,
  ArraySchema,
  BinarySchema,
  BooleanSchema,
  ByteArraySchema,
  ChoiceValue,
  DateSchema,
  DateTimeSchema,
  DictionarySchema,
  GroupSchema,
  HttpHeader,
  License,
  Metadata,
  NumberSchema,
  ObjectSchema,
  Parameter,
  Property,
  Response,
  Schema,
  SecurityScheme,
  StringSchema,
  TimeSchema,
  UnixTimeSchema,
  UriSchema,
  UuidSchema,
} from "./common/schemas/model.js";
import {
  ImplementationLocation,
  KnownMediaType,
  ParameterLocation,
  SchemaType,
  SerializationStyle,
  addProperty,
  createAnySchema,
  createArraySchema,
  createBinaryResponse,
  createBinarySchema,
  createBooleanSchema,
  createByteArraySchema,
  createChoiceValue,
  createDateSchema,
  createDateTimeSchema,
  createDictionarySchema,
  createDiscriminator,
  createGroupProperty,
  createGroupSchema,
  createHttpHeader,
  createHttpParameter,
  createKeySecurityScheme,
  createLicense,
  createMetadata,
  createNumberSchema,
  createOAuth2SecurityScheme,
  createObjectSchema,
  createParameter,
  createProperty,
  createRelations,
  createResponse,
  createSchemaResponse,
  createSecurity,
  createStringSchema,
  createTimeSchema,
  createUnixTimeSchema,
  createUriSchema,
  createUuidSchema,
  createVirtualParameter,
  isPrimitiveSchema,
  isSchemaResponse,
  isVirtualParameter,
} from "./common/schemas/model.js";
import { createOrSchema } from "./common/schemas/relationship.js";
import type { DurationSchema } from "./common/schemas/time.js";
import { createDurationSchema } from "./common/schemas/time.js";
import type { SchemaUsage } from "./common/schemas/usage.js";
import { SchemaContext } from "./common/schemas/usage.js";
import { createPollOperationDetailsSchema, getFileDetailsSchema } from "./external-schemas.js";
import { createDiagnostic, reportDiagnostic } from "./lib.js";
import { ClientContext } from "./models.js";
import {
  ORIGIN_API_VERSION,
  SPECIAL_HEADER_NAMES,
  cloneOperationParameter,
  findResponsePropertySegments,
  getServiceVersion,
  isContentTypeHeader,
  isKnownContentType,
  isLroNewPollingStrategy,
  operationIsJsonMergePatch,
  operationIsMultipart,
  operationIsMultipleContentTypes,
} from "./operation-utils.js";
import type { DevOptions, EmitterOptions } from "./options.js";
import { LIB_NAME } from "./options.js";
import { createSseSchemas, type SseSchemas } from "./sse-utils.js";
import {
  BYTES_KNOWN_ENCODING,
  DATETIME_KNOWN_ENCODING,
  DURATION_KNOWN_ENCODING,
  ProcessingCache,
  getAccess,
  getDurationFormat,
  getExternalJavaClassName,
  getNonNullSdkType,
  getPropertySerializedName,
  getUnionDescription,
  getUsage,
  getXmlSerializationFormat,
  modelIs,
  pushDistinct,
} from "./type-utils.js";
import {
  DiagnosticError,
  escapeJavaKeywords,
  getNamespace,
  optionBoolean,
  pascalCase,
  removeClientSuffix,
  stringArrayContainsIgnoreCase,
  trace,
} from "./utils.js";
import {
  InconsistentVersions,
  getFilteredApiVersions,
  getServiceApiVersions,
  isStableApiVersionString,
  resolveApiVersionOption,
} from "./versioning-utils.js";

export interface EmitterOptionsDev {
  flavor?: string;

  // service
  namespace?: string;
  "service-name"?: string;
  "service-versions"?: string[]; // consider to remove

  // license
  license?: License;

  // sample and test
  "generate-samples"?: boolean;
  "generate-tests"?: boolean;

  // customization
  "partial-update"?: boolean;
  "models-subpackage"?: string;
  "custom-types"?: string;
  "custom-types-subpackage"?: string;
  "customization-class"?: string;
  "experimental-annotation"?: string;
  "use-default-http-status-code-to-exception-type-mapping"?: boolean;

  // configure
  "skip-special-headers"?: string[];
  "enable-subclient"?: boolean;

  // not recommended to set
  "required-fields-as-ctor-args"?: boolean;
  "group-etag-headers"?: boolean;
  "enable-sync-stack"?: boolean;
  "max-overload"?: "model";
  "stream-style-serialization"?: boolean;
  "use-object-for-unknown"?: boolean;
  "float32-as-double"?: boolean;
  "uuid-as-string"?: boolean;
  polling?: any;

  // versioning
  "api-version"?: string;
  "advanced-versioning"?: boolean;
  "service-version-exclude-preview"?: boolean;

  // dev options
  "dev-options"?: DevOptions;

  // internal use for codegen
  "output-dir": string;
  arm?: boolean;
  "license-header"?: string;
}

type SdkHttpOperationParameterType = SdkHttpOperation["parameters"][number];

const AZURE_CORE_FOUNDATIONS_ERROR_ID = "Azure.Core.Foundations.Error";

interface SseSchemaBundle {
  owner: object;
  schemas: SseSchemas;
}

export class CodeModelBuilder {
  private program: Program;
  private typeNameOptions: TypeNameOptions;
  private namespace: string;
  private baseJavaNamespace!: string;
  private sdkContext!: SdkContext;
  private includeOperationExamples = false;
  private options: Partial<EmitterOptionsDev>;
  private codeModel: CodeModel;
  private emitterContext: EmitContext<EmitterOptions>;
  private serviceNamespace: Namespace;

  private readonly specialHeaderNames = new Set(SPECIAL_HEADER_NAMES);
  private readonly javaNamespaceCache = new Map<string, string>();
  private readonly sseSchemaBundles = new Map<string, SseSchemaBundle>();

  readonly schemaCache = new ProcessingCache((type: SdkType, name: string) =>
    this.processSchemaImpl(type, name),
  );

  // current apiVersion name to generate code
  // it would be undefined, if mixed api-versions
  // when it has value, its usage is at "getFilteredApiVersions" (to filter the api-versions for
  // the client), and as the constant value of the "api-version" parameter for ARM
  private apiVersion: string | undefined;

  // enum types with UsageFlags.ApiVersionEnum, collected in processVersionEnum()
  private apiVersionEnums: SdkEnumType[] = [];

  public constructor(
    program1: Program,
    context: EmitContext<EmitterOptions & Partial<EmitterOptionsDev>>,
  ) {
    this.options = context.options;
    this.program = program1;
    this.emitterContext = context;

    if (this.options["skip-special-headers"]) {
      this.options["skip-special-headers"].forEach((it) =>
        this.specialHeaderNames.add(it.toLowerCase()),
      );
    }

    const service = listServices(this.program)[0];
    if (!service) {
      reportDiagnostic(this.program, {
        code: "no-service",
        target: NoTarget,
      });
    }
    this.serviceNamespace = service?.type ?? this.program.getGlobalNamespaceType();

    this.namespace = getNamespaceFullName(this.serviceNamespace) || "Client";

    const namespace1 = this.namespace;
    this.typeNameOptions = {
      // shorten type names by removing TypeSpec and service namespace
      namespaceFilter(ns) {
        const name = getNamespaceFullName(ns);
        return name !== "TypeSpec" && name !== namespace1;
      },
    };

    // init code model
    const title = this.options["service-name"] ?? this.serviceNamespace.name;

    const description = this.getDoc(this.serviceNamespace);
    this.codeModel = createCodeModel(title, {
      info: {
        description: description,
      },
      language: {
        default: {
          name: title,
          description: description,
          summary: this.getSummary(this.serviceNamespace),
          namespace: this.namespace,
        },
        java: {},
      },
    });
  }

  public async build(): Promise<CodeModel> {
    if (this.program.hasError()) {
      return this.codeModel;
    }

    // Metadata-only consumers may load a different version of Alloy.
    if (this.isBranded() && this.options["experimental-annotation"] !== undefined) {
      await import("@typespec/http-client/typekit");
    }

    // on filtering of preview version: TCGC only do this on "apiVersion" parameter in clientInitialization
    const sdkContextOptions: CreateSdkContextOptions =
      this.options["service-version-exclude-preview"] === false
        ? {
            versioning: { previewStringRegex: /$/ },
          }
        : {};
    sdkContextOptions.additionalDecorators = ["Azure\\.ClientGenerator\\.Core\\.@override"];
    this.sdkContext = await createSdkContext(this.emitterContext, LIB_NAME, sdkContextOptions);
    this.program.reportDiagnostics(this.sdkContext.diagnostics);
    // Samples and tests consume examples only in the Azure data-plane and management generators.
    // Missing options default to enabled in the Java launcher.
    this.includeOperationExamples =
      (this.sdkContext.arm || this.isAzureV1()) &&
      (optionBoolean(this.options["generate-samples"]) !== false ||
        optionBoolean(this.options["generate-tests"]) !== false);

    // metadata
    if (this.sdkContext.sdkPackage.metadata.apiVersions) {
      this.codeModel.apiVersionMap = Object.fromEntries(
        this.sdkContext.sdkPackage.metadata.apiVersions,
      );
    }
    // cross-language metadata
    this.codeModel.crossLanguagePackageId = this.sdkContext.sdkPackage.crossLanguagePackageId;
    this.codeModel.crossLanguageVersion = this.sdkContext.sdkPackage.crossLanguageVersion;

    // license
    if (this.sdkContext.sdkPackage.licenseInfo) {
      this.codeModel.info.license = createLicense(this.sdkContext.sdkPackage.licenseInfo.name, {
        url: this.sdkContext.sdkPackage.licenseInfo.link,
        extensions: {
          header: this.sdkContext.sdkPackage.licenseInfo.header,
          company: this.sdkContext.sdkPackage.licenseInfo.company,
        },
      });
    }

    // baseJavaNamespace is used for model from Azure.Core/Azure.ResourceManager but cannot be mapped to azure-core,
    // or some model (e.g. Options, FileDetails) that is created in this emitter.
    // otherwise, the clientNamespace from SdkType will be used.
    if (this.options.namespace) {
      this.baseJavaNamespace = this.options.namespace;
    } else {
      this.baseJavaNamespace = this.getBaseJavaNamespace();
    }
    this.codeModel.language.java!.namespace = this.baseJavaNamespace;

    // auth
    // TODO: it is not very likely, but different client could have different auth
    const auth = getAuthentication(this.program, this.serviceNamespace);
    if (auth) {
      this.processAuth(auth, this.serviceNamespace);
    }

    if (this.sdkContext.arm) {
      // ARM
      this.codeModel.arm = true;
      const resourceProviders = this.sdkContext.sdkPackage.metadata.resourceProviders;
      if (resourceProviders) {
        this.codeModel.resourceProviders = resourceProviders;
      }
      this.options["group-etag-headers"] = false;
    }

    this.processVersionEnum();

    this.processClients();

    this.processModels();

    this.registerSseSchemas();

    this.processSchemaUsage();

    this.deduplicateSchemaName();

    return this.codeModel;
  }

  private processHostParameters(sdkPathParameters: SdkPathParameter[]): Parameter[] {
    const hostParameters: Parameter[] = [];
    let parameter;
    sdkPathParameters.forEach((arg) => {
      if (this.isApiVersionParameter(arg)) {
        parameter = this.createApiVersionParameter(arg.name, ParameterLocation.Uri);
      } else {
        const schema = this.processSchema(arg.type, arg.name);
        this.trackSchemaUsage(schema, {
          usage: [SchemaContext.Input, SchemaContext.Output, SchemaContext.Public],
        });
        parameter = createParameter(arg.name, arg.doc ?? "", schema, {
          implementation: ImplementationLocation.Client,
          origin: "modelerfour:synthesized/host",
          required: true,
          protocol: {
            http: createHttpParameter(ParameterLocation.Uri),
          },
          language: {
            default: {
              serializedName: arg.serializedName,
            },
          },
          extensions: {
            "x-ms-skip-url-encoding": arg.allowReserved,
          },
          clientDefaultValue: arg.clientDefaultValue,
        });
        if (arg.isExactName) {
          parameter.language.java = parameter.language.java ?? {};
          parameter.language.java.name = arg.name;
        }
      }
      hostParameters.push(addGlobalParameter(this.codeModel, parameter));
    });

    return hostParameters;
  }

  private processAuth(auth: Authentication, serviceNamespace: Namespace | Interface | Operation) {
    const securitySchemes: SecurityScheme[] = [];
    for (const option of auth.options) {
      for (const scheme of option.schemes) {
        switch (scheme.type) {
          case "oauth2":
            {
              const oauth2Scheme = createOAuth2SecurityScheme({
                scopes: [],
              });
              scheme.flows.forEach((it) =>
                oauth2Scheme.scopes.push(...it.scopes.map((it) => it.value)),
              );
              oauth2Scheme.flows = scheme.flows;
              securitySchemes.push(oauth2Scheme);
            }
            break;
          case "apiKey":
            {
              if (scheme.in === "header") {
                const keyScheme = createKeySecurityScheme({
                  name: scheme.name,
                });
                securitySchemes.push(keyScheme);
              } else {
                reportDiagnostic(this.program, {
                  code: "auth-scheme-not-supported",
                  messageId: "apiKeyLocation",
                  target: serviceNamespace,
                });
              }
            }
            break;

          case "http":
            {
              let schemeOrApiKeyPrefix: string = scheme.scheme;
              if (schemeOrApiKeyPrefix === "basic" || schemeOrApiKeyPrefix === "bearer") {
                // HTTP Authentication should use "Basic token" or "Bearer token"
                schemeOrApiKeyPrefix = pascalCase(schemeOrApiKeyPrefix);

                if (this.isBranded()) {
                  // Azure would not allow BasicAuth or BearerAuth
                  reportDiagnostic(this.program, {
                    code: "auth-scheme-not-supported",
                    messageId: "basicAuthBranded",
                    format: { scheme: scheme.scheme },
                    target: serviceNamespace,
                  });
                  continue;
                }
              }

              const keyScheme = createKeySecurityScheme({
                name: "authorization",
              });
              keyScheme.prefix = schemeOrApiKeyPrefix;
              securitySchemes.push(keyScheme);
            }
            break;
        }
      }
    }
    if (securitySchemes.length > 0) {
      this.codeModel.security = createSecurity(true, {
        schemes: securitySchemes,
      });
    }
  }

  private isBranded(): boolean {
    return (
      this.options["flavor"]?.toLocaleLowerCase() === "azure" ||
      this.options["flavor"]?.toLocaleLowerCase() === "azurev2"
    );
  }

  private isAzureV1(): boolean {
    return this.options["flavor"]?.toLocaleLowerCase() === "azure";
  }

  private isAzureV2(): boolean {
    return this.options["flavor"]?.toLocaleLowerCase() === "azurev2";
  }

  private applyExperimental(
    target: Type | undefined,
    metadata: Pick<Metadata, "experimental">,
  ): void {
    if (
      !this.isBranded() ||
      this.options["experimental-annotation"] === undefined ||
      target === undefined
    ) {
      return;
    }

    const [details, diagnostics] = $(
      this.program,
    ).client.getFeatureLifecycleDetails.withDiagnostics(target, {
      emitterName: LIB_NAME,
    });
    this.program.reportDiagnostics(diagnostics);
    if (details) {
      metadata.experimental =
        details.diagnosticId === undefined ? {} : { diagnosticId: details.diagnosticId };
    }
  }

  private processModels() {
    const processedSdkModels: Set<SdkModelType | SdkEnumType> = new Set();

    // cache resolved value of access/usage for the namespace
    // the value can be set as undefined
    // it resolves the value from that namespace and its parent namespaces
    const accessCache: Map<Namespace, string | undefined> = new Map();
    const usageCache: Map<Namespace, SchemaContext[] | undefined> = new Map();

    const sdkModels: (SdkModelType | SdkEnumType)[] = getAllModels(this.sdkContext);

    // process sdk models
    for (const model of sdkModels) {
      if (!processedSdkModels.has(model)) {
        const access = getAccess(model.__raw, accessCache);
        if (access === "public") {
          const schema = this.processSchema(model, "");

          this.trackSchemaUsage(schema, {
            usage: [SchemaContext.Public],
          });
          if (schema.type === SchemaType.Object && schema.usage) {
            const schemaUsage: SchemaContext[] | undefined = schema.usage;
            // And, remove the Paged, as we assume customer explicitly asks Public
            const index = schemaUsage.indexOf(SchemaContext.Paged);
            if (index >= 0) {
              schemaUsage.splice(index, 1);
            }
          }
        } else if (access === "internal") {
          const schema = this.processSchema(model, model.name);

          this.trackSchemaUsage(schema, {
            usage: [SchemaContext.Internal],
          });
        }

        const usage = getUsage(model.__raw, usageCache);
        if (usage) {
          const schema = this.processSchema(model, "");

          this.trackSchemaUsage(schema, {
            usage: usage,
          });
        }

        processedSdkModels.add(model);
      }
    }
  }

  private processSchemaUsage() {
    this.codeModel.schemas.objects
      ?.filter((it) => !it.usage?.includes(SchemaContext.Sse))
      .forEach((it) => this.propagateSchemaUsage(it));

    // post process for schema usage
    this.codeModel.schemas.objects?.forEach((it) => this.resolveSchemaUsage(it));
    this.codeModel.schemas.groups?.forEach((it) => this.resolveSchemaUsage(it));
    this.codeModel.schemas.choices?.forEach((it) => this.resolveSchemaUsage(it));
    this.codeModel.schemas.sealedChoices?.forEach((it) => this.resolveSchemaUsage(it));
    this.codeModel.schemas.ors?.forEach((it) => this.resolveSchemaUsage(it));
    this.codeModel.schemas.constants?.forEach((it) => this.resolveSchemaUsage(it));
  }

  private registerSseSchemas() {
    for (const bundle of this.sseSchemaBundles.values()) {
      addSchema(this.codeModel.schemas, bundle.schemas.baseSchema);
      bundle.schemas.eventSchemas.forEach((schema) => addSchema(this.codeModel.schemas, schema));
    }
  }

  private deduplicateSchemaName() {
    // deduplicate model name

    // packages to skip
    const packagesToSkip: string[] = [];
    if (!this.isBranded() || this.isAzureV2()) {
      // clientcore
      packagesToSkip.push("io.clientcore.core.");
    }
    if (this.isAzureV2()) {
      // core v2
      packagesToSkip.push("com.azure.v2.core.");
    }
    if (this.isAzureV1()) {
      // core
      packagesToSkip.push("com.azure.core.");
    }

    const nameCount = new Map<string, number>();
    const deduplicateName = (schema: Schema) => {
      // skip models under "com.azure.core." etc. in java, or "Azure." in typespec, if branded
      // skip models under "io.clientcore.core." in java, if unbranded
      const skipDeduplicate =
        (this.isBranded() && schema.language.default?.namespace?.startsWith("Azure.")) ||
        (schema.language.java?.namespace &&
          packagesToSkip.some((it) => schema.language.java?.namespace?.startsWith(it)));
      const name = schema.language.default.name;
      if (name && !skipDeduplicate) {
        if (!nameCount.has(name)) {
          nameCount.set(name, 1);
        } else {
          const count = nameCount.get(name)!;
          nameCount.set(name, count + 1);
          schema.language.default.name = name + count;
        }
      }
    };
    const ordinaryObjects = this.codeModel.schemas.objects?.filter(
      (it) => !it.usage?.includes(SchemaContext.Sse),
    );
    const sseObjects = this.codeModel.schemas.objects?.filter((it) =>
      it.usage?.includes(SchemaContext.Sse),
    );
    ordinaryObjects?.forEach((it) => deduplicateName(it));
    this.codeModel.schemas.groups?.forEach((it) => deduplicateName(it)); // it may contain RequestConditions under "com.azure.core."
    this.codeModel.schemas.choices?.forEach((it) => deduplicateName(it));
    this.codeModel.schemas.sealedChoices?.forEach((it) => deduplicateName(it));
    this.codeModel.schemas.ors?.forEach((it) => deduplicateName(it));
    this.codeModel.schemas.constants?.forEach((it) => deduplicateName(it));
    sseObjects?.forEach((it) => deduplicateName(it));
  }

  private resolveSchemaUsage(schema: Schema) {
    if (
      schema.type === SchemaType.Object ||
      schema.type === SchemaType.Group ||
      schema.type === SchemaType.Choice ||
      schema.type === SchemaType.SealedChoice ||
      schema.type === SchemaType.Or ||
      schema.type === SchemaType.Constant
    ) {
      const schemaUsage: SchemaContext[] | undefined = schema.usage;

      // Public override Internal
      if (schemaUsage?.includes(SchemaContext.Public)) {
        const index = schemaUsage.indexOf(SchemaContext.Internal);
        if (index >= 0) {
          schemaUsage.splice(index, 1);
        }
      }

      // Internal on PublicSpread, but Public takes precedence
      if (schemaUsage?.includes(SchemaContext.PublicSpread)) {
        // remove PublicSpread as it now served its purpose
        schemaUsage.splice(schemaUsage.indexOf(SchemaContext.PublicSpread), 1);

        // Public would override PublicSpread, hence do nothing if this schema is Public
        if (!schemaUsage?.includes(SchemaContext.Public)) {
          // set the model as Internal, so that it is not exposed to user
          if (!schemaUsage.includes(SchemaContext.Internal)) {
            schemaUsage.push(SchemaContext.Internal);
          }
        }
      }
    }
  }

  private processVersionEnum() {
    this.apiVersionEnums = [];
    for (const model of getAllModels(this.sdkContext)) {
      if (model.kind === "enum" && model.usage & UsageFlags.ApiVersionEnum) {
        this.apiVersionEnums.push(model);
      }
    }
  }

  private processClients() {
    // preprocess group-etag-headers

    this.options["group-etag-headers"] = this.options["group-etag-headers"] ?? true;

    const sdkPackage = this.sdkContext.sdkPackage;
    for (const client of sdkPackage.clients) {
      this.processClient(client);
    }
  }

  private processClient(client: SdkClientType<SdkHttpOperation>): CodeModelClient {
    let clientName = client.name;
    let javaNamespace = this.getJavaNamespace(client);
    const clientFullName = client.name;
    const clientNameSegments = clientFullName.split(".");
    if (clientNameSegments.length > 1) {
      clientName = clientNameSegments.at(-1)!;
      const clientSubNamespace = clientNameSegments.slice(0, -1).join(".").toLowerCase();
      javaNamespace = javaNamespace + "." + clientSubNamespace;
    }

    if (this.isArm()) {
      if (
        this.options["service-name"] &&
        client.__raw &&
        client.__raw.type &&
        !getClientNameOverride(this.sdkContext, client.__raw.type)
      ) {
        // When no `@clientName` override, use "service-name" to infer the client name
        clientName = this.options["service-name"].replace(/\s+/g, "") + "ManagementClient";
      }
    }
    const codeModelClient = createClient(clientName, client.doc ?? "", {
      summary: client.summary,
      language: {
        default: {
          namespace: this.namespace,
        },
        java: {
          namespace: javaNamespace,
        },
      },

      // at present, use global security definition
      security: this.codeModel.security,
    });
    codeModelClient.language.default.crossLanguageDefinitionId = client.crossLanguageDefinitionId;
    this.applyExperimental(client.__raw?.type, codeModelClient);
    if (client.isExactName) {
      codeModelClient.language.java = codeModelClient.language.java ?? {};
      codeModelClient.language.java.name = clientName;
    }

    const configurations = client.clientInitialization.serviceConfigurations;
    if (this.isBranded() && configurations?.audience) {
      // TCGC exposes the synthesized enum through client initialization, not sdkPackage.enums.
      const schema = this.processSchema(configurations.audience, configurations.audience.name);
      compilerAssert(schema.type === SchemaType.Choice, "Audience must be an extensible enum.");
      schema.language.java!.namespace = this.baseJavaNamespace;
      schema.language.java!.packagePlacement = "module";
      this.trackSchemaUsage(schema, { usage: [SchemaContext.Input, SchemaContext.Public] });
      codeModelClient.audience = schema;
      const defaultConfiguration = configurations.configurations.find(
        (configuration) => configuration.name === configurations.defaultConfiguration,
      );
      codeModelClient.audienceDefaultScopes = defaultConfiguration?.authentication.options.flatMap(
        (option) =>
          option.schemes.flatMap((scheme) =>
            scheme.type === "oauth2"
              ? scheme.flows.flatMap((flow) => flow.scopes.map((scope) => scope.value))
              : [],
          ),
      );
    }

    // versioning, here we handle consistent api-versions for the client
    const apiVersionOption = resolveApiVersionOption(this.sdkContext.apiVersion);
    const versions = getServiceApiVersions(this.program, client, apiVersionOption);
    if (Array.isArray(versions) && versions.length > 0) {
      // consistent api-versions
      if (!apiVersionOption || ["all", "latest"].includes(apiVersionOption)) {
        this.apiVersion = versions[versions.length - 1].value;
      } else {
        this.apiVersion = versions.find((it) => it.value === apiVersionOption)?.value;
        if (!this.apiVersion) {
          reportDiagnostic(this.program, {
            code: "invalid-api-version",
            format: { apiVersion: apiVersionOption },
            target: NoTarget,
          });
        }
      }

      codeModelClient.apiVersions = [];
      for (const version of getFilteredApiVersions(
        this.program,
        this.apiVersion,
        versions,
        !(this.options["service-version-exclude-preview"] === false),
      )) {
        const apiVersion = { version: version.value };
        codeModelClient.apiVersions.push(apiVersion);
      }

      // if there is exactly 1 api-version enum, use its values to override codeModelClient.apiVersions
      // this is due to this issue in TCGC https://github.com/Azure/typespec-azure/issues/4914
      if (codeModelClient.apiVersions.length > 0 && this.apiVersionEnums.length === 1) {
        codeModelClient.apiVersions = [];
        for (const enumValue of this.apiVersionEnums[0].values) {
          const apiVersion = { version: String(enumValue.value ?? enumValue.name) };
          codeModelClient.apiVersions.push(apiVersion);
        }
      }
    }

    // client initialization
    let baseUri = "{endpoint}";
    let hostParameters: Parameter[] = [];
    client.clientInitialization.parameters.forEach((initializationProperty) => {
      if (initializationProperty.kind === "endpoint") {
        let sdkPathParameters: SdkPathParameter[] = [];
        if (initializationProperty.type.kind === "union") {
          // Keep the full URL overridable: audience selection changes token scopes, not the endpoint.
          // For a catalog with two literal URLs, TCGC emits a union like:
          //   { serverUrl: "{endpoint}", templateArguments: [{ clientDefaultValue: ".../public" }] }
          //   { serverUrl: "{endpoint}", templateArguments: [{ clientDefaultValue: ".../government" }] }
          // The legacy two-variant path skips both because it expects a non-{endpoint} template.
          // Use the first variant only if every variant is {endpoint}; otherwise keep the legacy
          // handling for templates with parameters. Variants don't identify their catalog entry,
          // so the default URL depends on ordering (Azure Core emits the public default first).
          const variants = initializationProperty.type.variantTypes;
          const endpoint =
            codeModelClient.audience &&
            variants.every(
              (variant) => variant.kind === "endpoint" && variant.serverUrl === "{endpoint}",
            )
              ? variants[0]
              : undefined;
          if (endpoint?.kind === "endpoint") {
            sdkPathParameters = endpoint.templateArguments;
          } else if (initializationProperty.type.variantTypes.length === 2) {
            // only get the sdkPathParameters from the endpoint whose serverUrl is not {"endpoint"}
            for (const endpointType of initializationProperty.type.variantTypes) {
              if (endpointType.kind === "endpoint" && endpointType.serverUrl !== "{endpoint}") {
                sdkPathParameters = endpointType.templateArguments;
                baseUri = endpointType.serverUrl;
              }
            }
          } else if (initializationProperty.type.variantTypes.length > 2) {
            reportDiagnostic(this.program, {
              code: "multiple-server-not-supported",
              target: initializationProperty.type.__raw ?? NoTarget,
            });
          }
        } else if (initializationProperty.type.kind === "endpoint") {
          sdkPathParameters = initializationProperty.type.templateArguments;
          baseUri = initializationProperty.type.serverUrl;
        }

        hostParameters = this.processHostParameters(sdkPathParameters);
        addGlobalParameters(codeModelClient, hostParameters);
      }
    });

    const clientContext = new ClientContext(
      this.program,
      baseUri,
      hostParameters,
      codeModelClient.globalParameters!,
      // versioning: consistent api-versions, or MixedVersions for mixed api-versions, undefined if not versioned
      versions === InconsistentVersions.MixedVersions
        ? InconsistentVersions.MixedVersions
        : codeModelClient.apiVersions,
      this.codeModel.apiVersionMap === undefined
        ? false
        : Object.values(this.codeModel.apiVersionMap).every((version) =>
            isStableApiVersionString(version),
          ) && !(this.options["service-version-exclude-preview"] === false),
    );

    const enableSubclient: boolean = optionBoolean(this.options["enable-subclient"]) ?? false;

    // preprocess operation groups and operations
    // operations without operation group
    const serviceMethodsWithoutSubClient = client.methods;
    let codeModelGroup = createOperationGroup("");
    codeModelGroup.language.default.crossLanguageDefinitionId = client.crossLanguageDefinitionId;
    for (const serviceMethod of serviceMethodsWithoutSubClient) {
      if (!this.needToSkipProcessingOperation(serviceMethod.__raw, clientContext)) {
        addOperation(codeModelGroup, this.processOperation(serviceMethod, clientContext, ""));
      }
    }
    if ((codeModelGroup.operations?.length ?? 0) > 0 || enableSubclient) {
      codeModelClient.operationGroups.push(codeModelGroup);
    }

    const subClients = this.listSubClientsUnderClient(client, !enableSubclient);
    if (enableSubclient) {
      // subclient, no operation group
      for (const subClient of subClients) {
        const codeModelSubclient = this.processClient(subClient);
        const buildMethodPublic = Boolean(
          subClient.clientInitialization.initializedBy & InitializedByFlags.Individually,
        );
        const parentAccessorPublic = Boolean(
          subClient.clientInitialization.initializedBy & InitializedByFlags.Parent ||
          subClient.clientInitialization.initializedBy === InitializedByFlags.Default,
        );
        addSubClient(codeModelClient, codeModelSubclient, buildMethodPublic, parentAccessorPublic);
      }
    } else {
      // operations under operation groups
      for (const subClient of subClients) {
        const serviceMethods = subClient.methods;
        // operation group with no operation is skipped
        if (serviceMethods.length > 0) {
          codeModelGroup = createOperationGroup(subClient.name);
          if (subClient.isExactName) {
            codeModelGroup.language.java = codeModelGroup.language.java ?? {};
            codeModelGroup.language.java.name = subClient.name;
          }
          codeModelGroup.language.default.crossLanguageDefinitionId =
            subClient.crossLanguageDefinitionId;
          this.applyExperimental(subClient.__raw?.type, codeModelGroup);
          for (const serviceMethod of serviceMethods) {
            if (!this.needToSkipProcessingOperation(serviceMethod.__raw, clientContext)) {
              addOperation(
                codeModelGroup,
                this.processOperation(serviceMethod, clientContext, subClient.name),
              );
            }
          }
          codeModelClient.operationGroups.push(codeModelGroup);
        }
      }
    }

    this.codeModel.clients.push(codeModelClient);

    // postprocess for ServiceVersion
    let apiVersionSameForAllClients = true;
    let sharedApiVersions = undefined;
    for (const client of this.codeModel.clients) {
      const apiVersions = client.apiVersions;
      if (!apiVersions) {
        // client does not have apiVersions
        apiVersionSameForAllClients = false;
      } else if (!sharedApiVersions) {
        // first client, set it to sharedApiVersions
        sharedApiVersions = apiVersions;
      } else {
        // Compare the api-version strings, not the ApiVersion object references. Each client
        // builds its own API-version objects, so reference
        // equality ("===") would always be false for clients that in fact share the same
        // api-versions, incorrectly producing a separate ServiceVersion enum per client.
        apiVersionSameForAllClients =
          sharedApiVersions.length === apiVersions.length &&
          sharedApiVersions.every((it, index) => it.version === apiVersions[index].version);
      }
      if (!apiVersionSameForAllClients) {
        break;
      }
    }
    if (apiVersionSameForAllClients) {
      const serviceVersion = getServiceVersion(this.codeModel);
      for (const client of this.codeModel.clients) {
        client.serviceVersion = serviceVersion;
      }
    } else {
      for (const client of this.codeModel.clients) {
        const apiVersions = client.apiVersions;
        if (apiVersions) {
          client.serviceVersion = getServiceVersion(client);
        }
      }
    }

    return codeModelClient;
  }

  private listSubClientsUnderClient(
    client: SdkClientType<SdkHttpOperation>,
    includeNestedSubClients: boolean,
  ): SdkClientType<SdkHttpOperation>[] {
    const isRootClient = !client.parent;
    const subClients: SdkClientType<SdkHttpOperation>[] = [];
    if (client.children) {
      for (const subClient of client.children) {
        if (!isRootClient) {
          // if it is not root client, append the parent client's name
          subClient.name =
            removeClientSuffix(client.name) + removeClientSuffix(pascalCase(subClient.name));
        }
        subClients.push(subClient);
        if (includeNestedSubClients) {
          for (const operationGroup of this.listSubClientsUnderClient(
            subClient,
            includeNestedSubClients,
          )) {
            subClients.push(operationGroup);
          }
        }
      }
    }
    return subClients;
  }

  private needToSkipProcessingOperation(
    operation: Operation | undefined,
    clientContext: ClientContext,
  ): boolean {
    // don't generate protocol and convenience method for overloaded operations
    // issue link: https://github.com/Azure/autorest.java/issues/1958#issuecomment-1562558219 we will support generate overload methods for non-union type in future (TODO issue: https://github.com/Azure/autorest.java/issues/2160)
    if (operation === undefined) {
      return true;
    }
    if (getOverloadedOperation(this.program, operation)) {
      this.trace(
        `Operation '${operation.name}' is temporary skipped, as it is an overloaded operation`,
      );
      return true;
    }
    return false;
  }

  /**
   * Whether we support advanced versioning in non-breaking fashion.
   */
  private supportsAdvancedVersioning(): boolean {
    return optionBoolean(this.options["advanced-versioning"]) ?? false;
  }

  private getOperationExample(
    sdkMethod: SdkServiceMethod<SdkHttpOperation>,
  ): Record<string, any> | undefined {
    const httpOperationExamples = sdkMethod.operation.examples;
    if (httpOperationExamples && httpOperationExamples.length > 0) {
      const operationExamples: Record<string, any> = {};
      for (const example of httpOperationExamples) {
        const operationExample = example.rawExample;

        // example.filePath is relative path from sdkContext.examplesDir
        // this is not a URL format (file:// or https://)
        operationExample["x-ms-original-file"] = example.filePath;

        operationExamples[
          operationExample.title ?? operationExample.operationId ?? sdkMethod.name
        ] = operationExample;
      }
      return operationExamples;
    } else {
      return undefined;
    }
  }

  private processOperation(
    sdkMethod: SdkServiceMethod<SdkHttpOperation>,
    clientContext: ClientContext,
    groupName: string,
  ): CodeModelOperation {
    const operationName = sdkMethod.name;
    const httpOperation = sdkMethod.operation;
    const operationId = groupName ? `${groupName}_${operationName}` : `${operationName}`;

    const operationExamples = this.includeOperationExamples
      ? this.getOperationExample(sdkMethod)
      : undefined;
    const codeModelOperation = createOperation(operationName, sdkMethod.doc ?? "", {
      operationId: operationId,
      summary: sdkMethod.summary,
      extensions: {
        "x-ms-examples": operationExamples,
      },
    });
    if (sdkMethod.isExactName) {
      codeModelOperation.language.java = codeModelOperation.language.java ?? {};
      codeModelOperation.language.java.name = sdkMethod.name;
    }

    codeModelOperation.language.default.crossLanguageDefinitionId =
      sdkMethod.crossLanguageDefinitionId;
    this.applyExperimental(httpOperation.__raw.operation, codeModelOperation);
    codeModelOperation.internalApi = sdkMethod.access === "internal";
    codeModelOperation.sseMetadata = this.processSseMetadata(sdkMethod.response, sdkMethod.__raw);
    if (codeModelOperation.sseMetadata) {
      this.reportNonstandardSseStatusCodes(sdkMethod);
    }

    const convenienceApiName = this.getConvenienceApiName(sdkMethod);
    let generateConvenienceApi: boolean = sdkMethod.generateConvenient;
    let generateProtocolApi: boolean = sdkMethod.generateProtocol;

    let diagnostic = undefined;
    if (generateConvenienceApi && this.isAzureV1()) {
      // check if the convenience API need to be disabled for some special cases
      if (operationIsMultipart(httpOperation)) {
        // do not generate protocol method for multipart/form-data, as it be very hard for user to prepare the request body as BinaryData
        generateProtocolApi = false;
        diagnostic = createDiagnostic({
          code: "dpg-protocol-api-not-generated",
          messageId: "multipartFormData",
          format: { operationName: operationName },
          target: sdkMethod.__raw ?? NoTarget,
        });
        this.program.reportDiagnostic(diagnostic);
      } else if (operationIsMultipleContentTypes(httpOperation)) {
        // and multiple content types
        // issue link: https://github.com/Azure/autorest.java/issues/1958#issuecomment-1562558219
        generateConvenienceApi = false;
        diagnostic = createDiagnostic({
          code: "dpg-convenience-api-not-generated",
          messageId: "multipleContentType",
          format: { operationName: operationName },
          target: sdkMethod.__raw ?? NoTarget,
        });
        this.program.reportDiagnostic(diagnostic);
      } else if (
        operationIsJsonMergePatch(httpOperation) &&
        this.options["stream-style-serialization"] === false
      ) {
        // do not generate convenient method for json merge patch operation if stream-style-serialization is not enabled
        generateConvenienceApi = false;
        diagnostic = createDiagnostic({
          code: "dpg-convenience-api-not-generated",
          messageId: "jsonMergePatch",
          format: { operationName: operationName },
          target: sdkMethod.__raw ?? NoTarget,
        });
        this.program.reportDiagnostic(diagnostic);
      }
    }
    if (generateConvenienceApi && convenienceApiName) {
      if (this.isAzureV1() && this.options["max-overload"] === "model") {
        // The model WithResponse overload replaces the public protocol method of the same name.
        // This is scoped to convenience APIs because their model types are required for the
        // replacement; the protocol method remains generated internally for delegation.
        generateProtocolApi = false;
      }
      codeModelOperation.convenienceApi = createConvenienceApi(convenienceApiName);
      if (sdkMethod.isExactName) {
        codeModelOperation.convenienceApi.language.java =
          codeModelOperation.convenienceApi.language.java ?? {};
        codeModelOperation.convenienceApi.language.java.name = convenienceApiName;
      }

      // opt-in: return significant response headers as a strongly-typed model from the convenience method
      const responseHeadersAsModel = getClientOptions(sdkMethod, "responseHeadersAsModel") as
        boolean | undefined;
      if (responseHeadersAsModel === true) {
        if (sdkMethod.response.type !== undefined) {
          // the model is built purely from response headers, hence the operation must not have a response body
          this.program.reportDiagnostic(
            createDiagnostic({
              code: "response-headers-as-model-with-body",
              format: { operationName: operationName },
              target: sdkMethod.__raw ?? NoTarget,
            }),
          );
        } else {
          codeModelOperation.convenienceApi.responseHeadersAsModel = true;
        }
      }
    }
    if (codeModelOperation.convenienceApi && codeModelOperation.sseMetadata) {
      this.trackSseSchemaUsage(codeModelOperation.sseMetadata);
    }
    if (diagnostic) {
      codeModelOperation.language.java = codeModelOperation.language.java ?? {};
      codeModelOperation.language.java.comment = diagnostic.message;
    }

    // check for generating protocol api or not
    codeModelOperation.generateProtocolApi = generateProtocolApi;
    addRequest(
      codeModelOperation,
      createRequest({
        protocol: {
          http: {
            path: httpOperation.path,
            method: httpOperation.verb,
            uri: clientContext.baseUri,
          },
        },
      }),
    );

    // host
    clientContext.hostParameters.forEach((it) => addParameter(codeModelOperation, it));
    // path/query/header parameters
    for (const param of httpOperation.parameters) {
      if (param.kind === "cookie") {
        // ignore cookie parameter
        continue;
      }

      // if it's paged operation with request body, skip content-type header added by TCGC, as next link call should not have content type header
      if (
        (sdkMethod.kind === "paging" || sdkMethod.kind === "lropaging") &&
        httpOperation.bodyParam &&
        param.kind === "header"
      ) {
        if (isContentTypeHeader(param)) {
          continue;
        }
      }
      // if the request body is optional, skip content-type header added by TCGC
      // TODO: add optional content type to code-model, and support optional content-type from codegen, https://github.com/Azure/autorest.java/issues/2930
      if (httpOperation.bodyParam && httpOperation.bodyParam.optional) {
        if (isContentTypeHeader(param)) {
          continue;
        }
      }
      this.processParameter(codeModelOperation, param, clientContext);
    }

    // body
    let bodyParameterFlattened = false;
    if (httpOperation.bodyParam && httpOperation.__raw && httpOperation.bodyParam.type.__raw) {
      bodyParameterFlattened = this.processParameterBody(
        codeModelOperation,
        sdkMethod,
        httpOperation.bodyParam,
        clientContext,
      );
    }

    if (generateConvenienceApi) {
      this.processParameterGrouping(codeModelOperation, sdkMethod, bodyParameterFlattened);
    }

    // lro metadata
    let lroMetadata = createLongRunningMetadata(false);
    if (sdkMethod.kind === "lro" || sdkMethod.kind === "lropaging") {
      lroMetadata = this.processLroMetadata(codeModelOperation, sdkMethod);
    }

    // TCGC only supports response replacement with void or bytes.
    // Infer replacement when no declared HTTP body type matches the method return type.
    // A no-content variant alone must not classify a parameter-only override as a replacement.
    let responseReplacement: "void" | "bytes" | undefined =
      sdkMethod.isOverride &&
      sdkMethod.kind === "basic" &&
      (sdkMethod.response.type === undefined || sdkMethod.response.type.kind === "bytes") &&
      httpOperation.responses.some((response) => response.type !== sdkMethod.response.type) &&
      !httpOperation.responses.some(
        (response) => response.type !== undefined && response.type === sdkMethod.response.type,
      )
        ? sdkMethod.response.type === undefined
          ? "void"
          : "bytes"
        : undefined;
    if (
      responseReplacement === "bytes" &&
      httpOperation.responses.every((response) => response.type === undefined)
    ) {
      reportDiagnostic(this.program, {
        code: "bytes-response-replacement-without-body",
        format: { operationName },
        target: sdkMethod.__raw ?? httpOperation.__raw.operation,
      });
      responseReplacement = undefined;
    }
    // responses
    for (const response of sdkMethod.operation.responses) {
      this.processResponse(
        codeModelOperation,
        response.statusCodes,
        response,
        lroMetadata.longRunning,
        false,
        responseReplacement,
      );
    }

    // exception
    for (const response of sdkMethod.operation.exceptions) {
      this.processResponse(
        codeModelOperation,
        response.statusCodes,
        response,
        lroMetadata.longRunning,
        true,
      );
    }

    // check for paged
    this.processRouteForPaged(codeModelOperation, sdkMethod);

    // check for long-running operation
    this.processRouteForLongRunning(codeModelOperation, lroMetadata);

    return codeModelOperation;
  }

  private reportNonstandardSseStatusCodes(sdkMethod: SdkServiceMethod<SdkHttpOperation>): void {
    const statusCodes = [
      ...new Set(
        sdkMethod.operation.responses
          .filter((response) => response.streamMetadata?.contentTypes.includes("text/event-stream"))
          .flatMap((response) => this.getStatusCodes(response.statusCodes))
          .filter((statusCode) => statusCode !== "200" && statusCode !== "204"),
      ),
    ].sort((left, right) => Number(left) - Number(right));
    if (statusCodes.length > 0) {
      reportDiagnostic(this.program, {
        code: "sse-nonstandard-status-code",
        format: { operationName: sdkMethod.name, statusCodes: statusCodes.join(", ") },
        target: sdkMethod.__raw ?? sdkMethod.operation.__raw.operation,
      });
    }
  }

  private processSseMetadata(
    response: SdkMethodResponse,
    diagnosticTarget: DiagnosticTarget | undefined,
  ): SseMetadata | undefined {
    if (!this.isAzureV1() || this.sdkContext.arm) {
      return undefined;
    }

    if (!response.streamMetadata?.contentTypes.includes("text/event-stream")) {
      return undefined;
    }

    const unsupported = () => {
      reportDiagnostic(this.program, {
        code: "sse-unsupported",
        target: diagnosticTarget ?? NoTarget,
      });
      return undefined;
    };
    if (this.options["stream-style-serialization"] === false) {
      return unsupported();
    }
    const sseMetadata: SdkSseMetadata | undefined = response.sseMetadata;
    if (!sseMetadata || sseMetadata.events.length === 0) {
      return unsupported();
    }

    const streamType = response.streamMetadata.streamType;
    if (streamType.kind !== "union" || !streamType.name) {
      return unsupported();
    }
    const id = streamType.crossLanguageDefinitionId;
    if (!id) {
      throw new Error(`SSE union '${streamType.name}' has no cross-language definition ID.`);
    }
    const seenEventNames = new Set<string>();
    for (const event of sseMetadata.events) {
      const contentType = (event.payloadContentType ?? "application/json")
        .split(";")[0]
        .trim()
        .toLowerCase();
      const isJson = /^application\/(?:[\w.+-]+\+)?json$/.test(contentType);
      // TODO(xiaofei): Typed SSE is limited to nonliteral application/json or +json payloads; add event literals in a future PR.
      if (
        typeof event.eventType !== "string" ||
        event.eventType.length === 0 ||
        event.payloadType.kind === "constant" ||
        this.hasUnsupportedSseNullablePayload(event.payloadType) ||
        !isJson ||
        seenEventNames.has(event.eventType)
      ) {
        return unsupported();
      }
      seenEventNames.add(event.eventType);
    }

    const events = sseMetadata.events.map((event) => {
      const payloadSchemaNameHint = event
        .eventType!.split(/[^A-Za-z0-9]+/)
        .filter((segment) => segment.length > 0)
        .map(pascalCase)
        .join("");
      const payload = this.processSchema(event.payloadType, `${payloadSchemaNameHint}EventPayload`);
      const explicitClientName =
        event.type.kind === "model" && event.type.__raw
          ? getClientNameOverride(this.sdkContext, event.type.__raw)
          : undefined;
      const envelope =
        event.isEventEnvelope &&
        event.type.kind === "model" &&
        event.type.name.trim().length > 0 &&
        (!event.type.isGeneratedName || explicitClientName !== undefined)
          ? {
              schemaName: event.type.name,
              isExactName: event.type.isExactName,
            }
          : {};
      return {
        event,
        payload,
        ...envelope,
      };
    });
    const supportedEvents = events;
    const modelNamespaces = new Set(
      supportedEvents.map(({ event }) => {
        if (
          event.type.kind !== "model" &&
          event.type.kind !== "enum" &&
          event.type.kind !== "union"
        ) {
          return undefined;
        }
        return this.getJavaNamespace(event.type);
      }),
    );
    modelNamespaces.delete(undefined);
    if (modelNamespaces.size > 1) {
      return unsupported();
    }
    const modelNamespace =
      modelNamespaces.values().next().value ?? this.getJavaNamespace(streamType);
    if (!modelNamespace) {
      return unsupported();
    }

    // TCGC may produce repeated SDK wrappers for the same effective source union.
    const owner = streamType.__raw ?? streamType;
    const existingBundle = this.sseSchemaBundles.get(id);
    // Distinct supported generic union instantiations can share a TCGC CID while carrying different payloads.
    if (existingBundle && existingBundle.owner !== owner) {
      throw new Error(`Distinct SSE unions claim cross-language definition ID '${id}'.`);
    }

    let bundle = existingBundle;
    if (!bundle) {
      bundle = {
        owner,
        schemas: createSseSchemas({
          streamName: streamType.name,
          sourceNamespace: getNamespace(streamType.__raw),
          javaNamespace: modelNamespace,
          events: supportedEvents.map(({ event, payload, schemaName, isExactName }) => ({
            name: event.eventType!,
            payload,
            terminal: event.isTerminalEvent,
            schemaName,
            isExactName,
          })),
        }),
      };
      this.sseSchemaBundles.set(id, bundle);
    }

    const metadata: SseMetadata = {
      sseStreamId: id,
      streamName: streamType.name,
      baseSchema: bundle.schemas.baseSchema,
      events: supportedEvents.map(({ event }) => {
        const eventSchema = bundle.schemas.eventSchemas.get(event.eventType!);
        if (!eventSchema) {
          throw new Error(
            `SSE union '${streamType.name}' has no cached schema for event '${event.eventType}'.`,
          );
        }
        return {
          name: event.eventType!,
          eventSchema,
          terminal: event.isTerminalEvent,
        };
      }),
    };
    return metadata;
  }

  private hasUnsupportedSseNullablePayload(type: SdkType): boolean {
    if (type.kind === "nullable") {
      return true;
    }
    if (type.kind === "array" || type.kind === "dict") {
      return this.hasUnsupportedSseNullablePayload(type.valueType);
    }
    return false;
  }

  private trackSseSchemaUsage(metadata: SseMetadata): void {
    this.trackSchemaUsage(metadata.baseSchema, {
      usage: [SchemaContext.Output, SchemaContext.Public],
    });
    for (const event of metadata.events) {
      this.trackSchemaUsage(event.eventSchema, {
        usage: [SchemaContext.Output, SchemaContext.Public],
      });
      const payload = event.eventSchema.properties?.find(
        (property) => property.serializedName === "value",
      )?.schema;
      if (!payload) {
        throw new Error(`SSE event '${event.name}' has no value property schema.`);
      }
      this.trackSchemaUsage(payload, {
        usage: [SchemaContext.Output, SchemaContext.Public],
        serializationFormats: [KnownMediaType.Json],
      });
    }
  }

  private processRouteForPaged(
    op: CodeModelOperation,
    sdkMethod: SdkServiceMethod<SdkHttpOperation>,
  ) {
    if (sdkMethod.kind !== "paging" && sdkMethod.kind !== "lropaging") {
      return;
    }
    // TCGC should already verified that there is 1 response, and response body is a model
    const responses = sdkMethod.operation.responses;
    if (responses.length === 0) {
      return;
    }
    if (!responses.some((r) => r.type && r.type.kind === "model")) {
      // abort, if none of the responses contains model type
      // this operation is not valid for pageable (which should return a JSON object), and hence will be generated without pageable
      return;
    }

    op.responses?.forEach((r) => {
      if (isSchemaResponse(r)) {
        this.trackSchemaUsage(r.schema, { usage: [SchemaContext.Paged] });
      }
    });

    // pageItems
    const pageItemsResponseProperty = findResponsePropertySegments(
      op,
      sdkMethod.response.resultSegments,
    );
    // "sdkMethod.response.resultSegments" should not be empty for "paging"/"lropaging"
    // "itemSerializedName" take 1st property for backward compatibility
    const itemSerializedName =
      pageItemsResponseProperty && pageItemsResponseProperty.length > 0
        ? pageItemsResponseProperty[0].serializedName
        : undefined;

    // nextLink
    // TODO: nextLink can also be a response header, similar to "sdkMethod.pagingMetadata.continuationTokenResponseSegments"
    const nextLinkResponseProperty = findResponsePropertySegments(
      op,
      sdkMethod.pagingMetadata.nextLinkSegments,
    );
    // "nextLinkSerializedName" take 1st property for backward compatibility
    const nextLinkSerializedName =
      nextLinkResponseProperty && nextLinkResponseProperty.length > 0
        ? nextLinkResponseProperty[0].serializedName
        : undefined;

    // continuationToken
    let continuationTokenParameter: Parameter | undefined;
    let continuationTokenResponseProperty: Property[] | undefined;
    let continuationTokenResponseHeader: HttpHeader | undefined;
    // parameter would either be query or header parameter, so taking the last segment would be enough
    const continuationTokenParameterSegment =
      sdkMethod.pagingMetadata.continuationTokenParameterSegments?.at(-1);
    // response could be response header, where the last segment would do; or it be json path in the response body, where we use "findResponsePropertySegments" to find them
    const continuationTokenResponseSegment =
      sdkMethod.pagingMetadata.continuationTokenResponseSegments?.at(-1);
    if (continuationTokenParameterSegment && op.parameters) {
      // for now, continuationToken is either request query or header parameter
      const parameter = getHttpOperationParameter(sdkMethod, continuationTokenParameterSegment);
      if (parameter) {
        for (const param of op.parameters) {
          if (param.protocol.http?.in === parameter.kind) {
            if (
              parameter.kind === "header" &&
              param.language.default.serializedName?.toLowerCase() ===
                parameter.serializedName.toLowerCase()
            ) {
              continuationTokenParameter = param;
              break;
            } else if (
              parameter.kind === "query" &&
              param.language.default.serializedName === parameter.serializedName
            ) {
              continuationTokenParameter = param;
              break;
            }
          }
        }
      }
    }
    if (continuationTokenResponseSegment && op.responses) {
      if (continuationTokenResponseSegment?.kind === "responseheader") {
        // continuationToken is response header
        for (const response of op.responses) {
          if (isSchemaResponse(response) && response.protocol.http) {
            for (const header of response.protocol.http.headers ?? []) {
              if (
                header.header.toLowerCase() ===
                continuationTokenResponseSegment.serializedName.toLowerCase()
              ) {
                continuationTokenResponseHeader = header;
                break;
              }
            }
          }
          if (continuationTokenResponseHeader) {
            break;
          }
        }
      } else if (continuationTokenResponseSegment?.kind === "property") {
        // continuationToken is response body property
        continuationTokenResponseProperty = findResponsePropertySegments(
          op,
          sdkMethod.pagingMetadata.continuationTokenResponseSegments,
        );
      }
    }

    // nextLinkReInjectedParameters
    let nextLinkReInjectedParameters: Parameter[] | undefined;
    if (this.isBranded()) {
      // nextLinkReInjectedParameters is only supported in Azure
      if (
        sdkMethod.pagingMetadata.nextLinkReInjectedParametersSegments &&
        sdkMethod.pagingMetadata.nextLinkReInjectedParametersSegments.length > 0
      ) {
        nextLinkReInjectedParameters = [];
        for (const parameterSegments of sdkMethod.pagingMetadata
          .nextLinkReInjectedParametersSegments) {
          const nextLinkReInjectedParameterSegment = parameterSegments?.at(-1);
          if (nextLinkReInjectedParameterSegment && op.parameters) {
            const parameter = getHttpOperationParameter(
              sdkMethod,
              nextLinkReInjectedParameterSegment,
            );
            if (parameter) {
              // find the corresponding parameter in the code model operation
              for (const opParam of op.parameters) {
                if (
                  opParam.language.default.serializedName ===
                    (parameter.kind === "property"
                      ? getPropertySerializedName(parameter)
                      : parameter.serializedName) &&
                  opParam.protocol.http?.in === parameter.kind
                ) {
                  nextLinkReInjectedParameters.push(opParam);
                  break;
                }
              }
            }
          }
        }
      }
    }

    op.extensions = op.extensions ?? {};
    op.extensions["x-ms-pageable"] = {
      // this part need to be compatible with modelerfour
      itemName: itemSerializedName,
      nextLinkName: nextLinkSerializedName,
      // this part is only available in TypeSpec
      pageItemsProperty: pageItemsResponseProperty,
      nextLinkProperty: nextLinkResponseProperty,
      continuationToken: continuationTokenParameter
        ? createPageableContinuationToken(
            continuationTokenParameter,
            continuationTokenResponseProperty,
            continuationTokenResponseHeader,
            continuationTokenParameterSegment !== undefined &&
              getClientOptions(
                continuationTokenParameterSegment,
                "includeContinuationTokenParameter",
              ) === true,
          )
        : undefined,
      nextLinkReInjectedParameters: nextLinkReInjectedParameters,
      nextLinkVerb: sdkMethod.pagingMetadata.nextLinkVerb ?? "GET",
    };
  }

  private processLroMetadata(
    op: CodeModelOperation,
    sdkMethod: SdkLroServiceMethod<SdkHttpOperation> | SdkLroPagingServiceMethod<SdkHttpOperation>,
  ): LongRunningMetadata {
    const trackConvenienceApi: boolean = Boolean(op.convenienceApi);

    const lroMetadata = sdkMethod.lroMetadata;
    if (lroMetadata && lroMetadata.pollingStep) {
      let pollingSchema = undefined;
      let finalSchema = undefined;

      let pollingStrategy: Metadata | undefined = undefined;
      let finalResultPropertySerializedName: string | undefined = undefined;

      const verb = sdkMethod.operation.verb;
      const useNewPollStrategy = isLroNewPollingStrategy(sdkMethod.operation, lroMetadata);
      if (useNewPollStrategy) {
        // use OperationLocationPollingStrategy
        pollingStrategy = createMetadata({
          language: {
            java: {
              name: "OperationLocationPollingStrategy",
              namespace: this.baseJavaNamespace + ".implementation",
            },
          },
        });
      }

      // pollingSchema
      if (
        lroMetadata.pollingStep.responseBody &&
        modelIs(lroMetadata.pollingStep.responseBody, "OperationStatus", "Azure.Core.Foundations")
      ) {
        pollingSchema = this.pollResultSchema;
      } else {
        const pollType = lroMetadata.pollingStep.responseBody;
        if (pollType) {
          pollingSchema = this.processSchema(pollType, "pollResult");
        }
      }

      // finalSchema
      if (
        verb !== "delete" &&
        lroMetadata.finalResponse &&
        lroMetadata.finalResponse.result &&
        lroMetadata.finalResponse.envelopeResult
      ) {
        const finalResult = useNewPollStrategy
          ? lroMetadata.finalResponse.result
          : lroMetadata.finalResponse.envelopeResult;
        finalSchema = this.processSchema(finalResult, "finalResult");

        if (
          useNewPollStrategy &&
          lroMetadata.finalStep &&
          lroMetadata.finalStep.kind === "pollingSuccessProperty" &&
          lroMetadata.finalResponse.resultSegments
        ) {
          // TODO: in future the property could be nested, so that the "resultSegments" would contain more than 1 element
          const lastSegment =
            lroMetadata.finalResponse.resultSegments[
              lroMetadata.finalResponse.resultSegments.length - 1
            ];
          finalResultPropertySerializedName = getPropertySerializedName(lastSegment);
        }
      }

      // track usage
      if (pollingSchema) {
        this.trackSchemaUsage(pollingSchema, { usage: [SchemaContext.Output] });
        if (trackConvenienceApi) {
          this.trackSchemaUsage(pollingSchema, {
            usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
          });
        }
      }
      if (finalSchema) {
        this.trackSchemaUsage(finalSchema, { usage: [SchemaContext.Output] });
        if (trackConvenienceApi) {
          this.trackSchemaUsage(finalSchema, {
            usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
          });
        }
      }

      // operation ID, only for poll result model (not the PollOperationDetails, which already has it)
      let operationId: LongRunningOperationIdMetadata | undefined = undefined;
      if (pollingSchema && pollingSchema !== this._pollResultSchema) {
        operationId = this.processLroOperationIdMetadata(lroMetadata);
        if (operationId) {
          pollingSchema.extensions = pollingSchema.extensions ?? {};
          const previous = pollingSchema.extensions["x-ms-lro-operation-id"] as
            LongRunningOperationIdMetadata | undefined;
          if (
            previous?.propertySerializedName &&
            operationId.propertySerializedName &&
            previous.propertySerializedName !== operationId.propertySerializedName
          ) {
            reportDiagnostic(this.program, {
              code: "generator-error",
              format: {
                errorMessage:
                  "Long-running operations using the same status model select different operation ID properties.",
              },
              target: lroMetadata.operation.__raw?.operation ?? NoTarget,
            });
          }
          pollingSchema.extensions["x-ms-lro-operation-id"] = {
            ...operationId,
            ...previous,
          };
        }
      }

      op.lroMetadata = createLongRunningMetadata(
        true,
        pollingSchema,
        finalSchema,
        pollingStrategy,
        finalResultPropertySerializedName,
        operationId,
        this.getLroPollingHeaderName(lroMetadata),
      );
      return op.lroMetadata;
    }

    return createLongRunningMetadata(false);
  }

  private getLroPollingHeaderName(lroMetadata: SdkLroServiceMetadata): string | undefined {
    const step = lroMetadata.statusMonitorStep;
    const link = step?.kind === "nextOperationReference" ? step.target.link : step?.target;
    if (link?.location === "ResponseHeader") {
      const headerName = link.property.serializedName.toLowerCase();
      return headerName === "operation-location" ? undefined : headerName;
    }
    return undefined;
  }

  private processLroOperationIdMetadata(
    lroMetadata: SdkLroServiceMetadata,
  ): LongRunningOperationIdMetadata | undefined {
    if (!lroMetadata.operationId || lroMetadata.operationId.length === 0) {
      return undefined;
    }
    const operationId: LongRunningOperationIdMetadata = {};
    for (const selection of lroMetadata.operationId) {
      if (selection.kind === "path") {
        const statusMonitorStep = lroMetadata.statusMonitorStep;
        const selectedLink =
          statusMonitorStep?.kind === "nextOperationReference"
            ? statusMonitorStep.target.link
            : statusMonitorStep?.target;
        const statusMonitorOperation =
          selectedLink === selection.source
            ? statusMonitorStep?.kind === "nextOperationReference"
              ? statusMonitorStep.target.operation
              : statusMonitorStep?.operation
            : undefined;
        const source = selection.source;
        if (
          statusMonitorOperation &&
          source.location === "ResponseHeader" &&
          statusMonitorOperation.path.includes(`{${selection.pathParameter.serializedName}}`)
        ) {
          operationId.pathTemplate = statusMonitorOperation.path;
          operationId.pathParameterSerializedName = selection.pathParameter.serializedName;
          operationId.pollingHeaderName = source.property.serializedName.toLowerCase();
        } else {
          reportDiagnostic(this.program, {
            code: "generator-warning",
            format: {
              warningMessage:
                "Cannot expose the long-running operation ID from the selected polling URL: its header or status-monitor path could not be resolved.",
            },
            target: selection.pathParameter.__raw ?? NoTarget,
          });
        }
      } else if (selection.kind === "property" && selection.propertySegments.length === 1) {
        // nested property is not supported, TCGC currently only provides a single segment
        operationId.propertySerializedName = getPropertySerializedName(
          selection.propertySegments[0],
        );
      } else if (selection.kind === "property") {
        reportDiagnostic(this.program, {
          code: "generator-warning",
          format: {
            warningMessage: "Nested long-running operation ID properties are not supported.",
          },
          target: selection.property.__raw ?? NoTarget,
        });
      }
    }
    return operationId.pathTemplate || operationId.propertySerializedName ? operationId : undefined;
  }

  private processRouteForLongRunning(op: CodeModelOperation, lroMetadata: LongRunningMetadata) {
    if (lroMetadata.longRunning) {
      op.extensions = op.extensions ?? {};
      op.extensions["x-ms-long-running-operation"] = true;
      return;
    }
  }

  private processParameter(
    op: CodeModelOperation,
    param: SdkHttpOperationParameterType,
    clientContext: ClientContext,
  ) {
    if (clientContext.apiVersions && this.isApiVersionParameter(param) && param.kind !== "cookie") {
      // pre-condition for "isApiVersion": the client supports ApiVersions
      if (clientContext.apiVersions === InconsistentVersions.MixedVersions) {
        // mixed api-versions
        const parameter = this.createApiVersionParameter(
          param.serializedName,
          param.kind === "query"
            ? ParameterLocation.Query
            : param.kind === "header"
              ? ParameterLocation.Header
              : ParameterLocation.Path,
          String(param.clientDefaultValue),
          ImplementationLocation.Method,
        );
        addParameter(op, parameter);
      } else {
        // consistent api-versions
        if (this.isArm()) {
          const apiVersion = this.apiVersion;
          if (!this._armApiVersionParameter) {
            this._armApiVersionParameter = this.createApiVersionParameter(
              "api-version",
              param.kind === "query" ? ParameterLocation.Query : ParameterLocation.Path,
              apiVersion,
            );
            clientContext.addGlobalParameter(this._armApiVersionParameter);
          }
          addParameter(op, this._armApiVersionParameter);
        } else {
          const parameter = this.getApiVersionParameter(param);
          addParameter(op, parameter);
          clientContext.addGlobalParameter(parameter);
        }
      }
    } else if (param.kind === "path" && param.onClient && this.isSubscriptionId(param)) {
      const parameter = this.subscriptionIdParameter(param);
      addParameter(op, parameter);
      clientContext.addGlobalParameter(parameter);
    } else if (
      param.kind === "header" &&
      this.specialHeaderNames.has(param.serializedName.toLowerCase())
    ) {
      // special headers
      op.specialHeaders = op.specialHeaders ?? [];
      if (!stringArrayContainsIgnoreCase(op.specialHeaders, param.serializedName)) {
        op.specialHeaders.push(param.serializedName);
      }
    } else {
      // schema
      const sdkType = getNonNullSdkType(param.type);
      const schema = this.processSchema(sdkType, param.name);
      let extensions:
        | {
            [id: string]: any;
          }
        | undefined = undefined;
      if (param.kind === "path") {
        if (param.allowReserved) {
          extensions = extensions ?? {};
          extensions["x-ms-skip-url-encoding"] = true;
        }
      }
      // TODO: deprecate this logic of string/url for x-ms-skip-url-encoding
      if (
        (param.kind === "query" || param.kind === "path") &&
        isSdkBuiltInKind(sdkType.kind) &&
        schema.type === SchemaType.Uri
      ) {
        extensions = extensions ?? {};
        extensions["x-ms-skip-url-encoding"] = true;
      }

      if (param.kind === "header") {
        const collectionHeaderPrefix = this.getCollectionHeaderPrefix(param);
        if (collectionHeaderPrefix) {
          extensions = extensions ?? {};
          extensions["x-ms-header-collection-prefix"] = collectionHeaderPrefix;
        }
      }

      // format if array
      let style = undefined;
      let explode = undefined;
      if (sdkType.kind === "array") {
        if (param.kind === "query") {
          const format = param.collectionFormat;
          switch (format) {
            case "csv":
            case "simple":
              style = SerializationStyle.Simple;
              break;

            case "ssv":
              style = SerializationStyle.SpaceDelimited;
              break;

            case "tsv":
              style = SerializationStyle.TabDelimited;
              break;

            case "pipes":
              style = SerializationStyle.PipeDelimited;
              break;

            case "multi":
            case "form":
              style = SerializationStyle.Form;
              explode = true;
              break;
          }

          if (param.explode && !param.collectionFormat) {
            style = SerializationStyle.Form;
            explode = true;
          }
        } else if (param.kind === "header") {
          const format = param.collectionFormat;
          switch (format) {
            case "csv":
              style = SerializationStyle.Simple;
              break;

            default:
              if (format) {
                reportDiagnostic(this.program, {
                  code: "header-parameter-format-not-supported",
                  format: { format: format },
                  target: param.__raw ?? NoTarget,
                });
              }
              break;
          }
        }
      }

      let parameterName = param.name;
      const parameterOnClient = param.onClient;
      if (parameterOnClient) {
        // use parameter name from client parameter, as the name could be an alias
        if (
          param.methodParameterSegments &&
          param.methodParameterSegments[0] &&
          param.methodParameterSegments[0].at(-1)
        ) {
          parameterName = param.methodParameterSegments[0].at(-1)!.name;
        }
      }

      const nullable = param.type.kind === "nullable";
      const parameter = createParameter(parameterName, param.doc ?? "", schema, {
        summary: param.summary,
        implementation: parameterOnClient
          ? ImplementationLocation.Client
          : ImplementationLocation.Method,
        required: this.isPropertyRequired(param),
        nullable: nullable,
        protocol: {
          http: createHttpParameter(param.kind, {
            style: style,
            explode: explode,
          }),
        },
        language: {
          default: {
            serializedName: param.serializedName, // it uses param.name previously, but better to use param.serializedName directly
          },
        },
        extensions: extensions,
      });
      this.applyParameterVersioning(param, parameter, clientContext);
      this.applyExperimental(param.__raw, parameter);
      if (param.isExactName) {
        parameter.language.java = parameter.language.java ?? {};
        parameter.language.java.name = param.name;
      }
      addParameter(op, parameter);
      if (parameterOnClient) {
        clientContext.addGlobalParameter(parameter);
      }

      this.trackSchemaUsage(schema, { usage: [SchemaContext.Input] });

      if (op.convenienceApi) {
        this.trackSchemaUsage(schema, {
          usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
        });
      }
    }
  }

  private processParameterGrouping(
    op: CodeModelOperation,
    sdkMethod: SdkServiceMethod<SdkHttpOperation>,
    bodyParameterFlattened: boolean,
  ) {
    const httpOperation = sdkMethod.operation;
    const methodSignatureOverridden = sdkMethod.decorators.some(
      (it) => it.name === "Azure.ClientGenerator.Core.@override",
    );

    if (methodSignatureOverridden) {
      // limit the effect of "SdkServiceMethod"
      // only process it and its parameters, when the "@override" is defined on the operation
      this.processSdkMethodOverride(op, sdkMethod);
    } else if (bodyParameterFlattened) {
      // only do this, if no explicit method override via "@override"
      this.checkGroupingAfterBodyParameterFlatten(op);
    }

    // group ETag header parameters, if exists
    if (this.options["group-etag-headers"]) {
      // the etag headers would be re-grouped, if they are already processed by override
      // this may not be the expected behavior
      this.processEtagHeaderParameters(op, httpOperation);
    }
  }

  private processSdkMethodOverride(
    op: CodeModelOperation,
    sdkMethod: SdkServiceMethod<SdkHttpOperation>,
  ) {
    // method be called, only if "op.convenienceApi"
    let request = op.convenienceApi?.requests?.[0];
    let requestParameters: Parameter[];
    if (request) {
      requestParameters = request.parameters!;
    } else {
      op.convenienceApi!.requests = [];
      request = createRequest({
        protocol: op.requests![0].protocol,
      });
      op.convenienceApi!.requests.push(request);

      requestParameters = op.parameters!;
    }
    request.parameters = [];
    request.signatureParameters = [];

    const thisSdkContext = this.sdkContext;
    function findOperationParameter(
      parameter: SdkHttpOperationParameterType | SdkBodyParameter | SdkModelPropertyType,
    ): Parameter | undefined {
      let opParameter;
      // ignore constant parameter, usually the "accept" and "content-type" header
      if (parameter.type.kind !== "constant") {
        if (parameter.kind === "body") {
          // there should be only 1 body parameter
          opParameter = requestParameters.find((it) => it.protocol.http?.in === "body");
        } else if (parameter.kind === "property" && !isHttpMetadata(thisSdkContext, parameter)) {
          // body property
          // if body property appears on method signature, it should already be flattened, hence the check on VirtualParameter
          opParameter = requestParameters.find(
            (it) =>
              isVirtualParameter(it) &&
              it.language.default.serializedName === getPropertySerializedName(parameter),
          );
        } else {
          // query, path, header
          opParameter = requestParameters.find(
            (it) =>
              it.language.default.serializedName ===
                (parameter.kind === "property"
                  ? getPropertySerializedName(parameter)
                  : parameter.serializedName) && it.protocol.http?.in === parameter.kind,
          );
        }
      }
      return opParameter;
    }

    for (const sdkMethodParameter of sdkMethod.parameters) {
      let httpOperationParameter = getHttpOperationParameter(sdkMethod, sdkMethodParameter);
      if (httpOperationParameter) {
        let opParameter = findOperationParameter(httpOperationParameter);
        if (opParameter) {
          // handle difference of parameter, between REST and SDK
          if (opParameter.required !== !sdkMethodParameter.optional) {
            const clonedOpParameter = cloneOperationParameter(opParameter);
            clonedOpParameter.required = !sdkMethodParameter.optional;

            if (opParameter.protocol.http?.in === "path" && !sdkMethodParameter.optional) {
              // TODO: remove this after we supported optional path parameter
              // set path parameter as required
              opParameter.required = !sdkMethodParameter.optional;
            }

            opParameter = clonedOpParameter;
          }

          this.applyExperimental(sdkMethodParameter.__raw, opParameter);
          request.signatureParameters.push(opParameter);
          request.parameters.push(opParameter);
        }
      } else {
        // sdkMethodParameter is a grouping parameter
        if (sdkMethodParameter.type.kind === "model") {
          const opParameters = [];
          const groupProperties = [];
          for (const property of sdkMethodParameter.type.properties) {
            httpOperationParameter = getHttpOperationParameter(sdkMethod, property);
            if (httpOperationParameter) {
              const opParameter = findOperationParameter(httpOperationParameter);
              if (opParameter) {
                opParameters.push(opParameter);
                groupProperties.push(property);
              }
            }
          }
          // group schema
          const groupSchema = this.processGroupSchema(
            sdkMethodParameter.type,
            opParameters,
            groupProperties,
            sdkMethodParameter.type.name,
          );
          this.trackSchemaUsage(groupSchema, { usage: [SchemaContext.Input] });
          if (op.convenienceApi) {
            this.trackSchemaUsage(groupSchema, {
              usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
            });
          }

          // group parameter
          const groupParameter = createParameter(
            sdkMethodParameter.name,
            sdkMethodParameter.doc ?? "",
            groupSchema,
            {
              summary: sdkMethodParameter.summary,
              implementation: ImplementationLocation.Method,
              required: this.isPropertyRequired(sdkMethodParameter),
              nullable: false,
            },
          );
          request.signatureParameters.push(groupParameter);
          request.parameters.push(...opParameters);
          request.parameters.push(groupParameter);

          opParameters.forEach((it) => {
            it.groupedBy = groupParameter;
          });
        }
      }
    }
  }

  private processGroupSchema(
    type: SdkModelType | undefined,
    parameters: Parameter[],
    groupProperties: SdkModelPropertyType[] | undefined,
    name: string,
    description: string | undefined = undefined,
  ): GroupSchema {
    // the "GroupSchema" is similar to "ObjectSchema", but the process is different

    if (type && this.schemaCache.has(type)) {
      return this.schemaCache.get(type) as GroupSchema;
    }

    // option bag schema
    const optionBagSchema = addSchema(
      this.codeModel.schemas,
      createGroupSchema(name, type?.doc ?? description ?? "", {
        summary: type?.summary,
        language: {
          default: {
            namespace: type ? getNamespace(type.__raw) : this.namespace,
          },
          java: {
            namespace: this.getJavaNamespace(type),
          },
        },
      }),
    );
    parameters.forEach((it, index) => {
      // use required/optional from the group property, if available
      const optional = groupProperties?.at(index)?.optional ?? !it.required;
      const property = createGroupProperty(
        it.language.default.name,
        it.language.default.description,
        it.schema,
        {
          experimental: it.experimental,
          language: { java: it.language.java },
          originalParameter: [it],
          summary: it.summary,
          required: !optional,
          nullable: it.nullable,
          readOnly: false,
          serializedName: it.language.default.serializedName,
        },
      );
      this.applyExperimental(groupProperties?.at(index)?.__raw, property);
      addProperty(optionBagSchema, property);
    });

    if (type) {
      // on cache: the GroupProperty actually has a reference to "originalParameter" (though on same type, the parameter should be identical)
      this.schemaCache.set(type, optionBagSchema);
    }
    return optionBagSchema;
  }

  private checkGroupingAfterBodyParameterFlatten(op: CodeModelOperation) {
    // method be called, only if "op.convenienceApi" is defined
    // method signature of the convenience API after body parameter flatten
    const request = op.convenienceApi?.requests?.[0];

    if (
      request &&
      request.signatureParameters &&
      request.parameters &&
      request.signatureParameters.length > 6
    ) {
      // create an option bag
      const name = op.language.default.name + "Options";
      const optionBagSchema = this.processGroupSchema(
        undefined,
        request.parameters,
        undefined,
        name,
        `Options for ${op.language.default.name} API`,
      );
      this.trackSchemaUsage(optionBagSchema, { usage: [SchemaContext.Input] });
      if (op.convenienceApi) {
        this.trackSchemaUsage(optionBagSchema, {
          usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
        });
      }

      // option bag parameter
      const optionBagParameter = createParameter(
        "options",
        optionBagSchema.language.default.description,
        optionBagSchema,
        {
          implementation: ImplementationLocation.Method,
          required: true,
          nullable: false,
        },
      );

      request.signatureParameters = [optionBagParameter];
      request.parameters.forEach((it) => (it.groupedBy = optionBagParameter));
      request.parameters.push(optionBagParameter);
    }
  }

  private processEtagHeaderParameters(op: CodeModelOperation, httpOperation: SdkHttpOperation) {
    if (op.convenienceApi && op.parameters && op.signatureParameters) {
      const etagHeadersNames = new Set<string>([
        "if-match",
        "if-none-match",
        "if-unmodified-since",
        "if-modified-since",
      ]);

      // collect etag headers in parameters
      const etagHeaders: string[] = [];
      if (op.parameters) {
        for (const parameter of op.parameters) {
          if (
            parameter.language.default.serializedName &&
            etagHeadersNames.has(parameter.language.default.serializedName.toLowerCase())
          ) {
            etagHeaders.push(parameter.language.default.serializedName);
          }
        }
      }

      let groupToRequestConditions = false;
      let groupToMatchConditions = false;

      if (etagHeaders.length === 4) {
        // all 4 headers available, use RequestConditions
        groupToRequestConditions = true;
      } else if (etagHeaders.length === 2) {
        const etagHeadersLowerCase = etagHeaders.map((it) => it.toLowerCase());
        if (
          etagHeadersLowerCase.includes("if-match") &&
          etagHeadersLowerCase.includes("if-none-match")
        ) {
          // only 2 headers available, use MatchConditions
          groupToMatchConditions = true;
        }
      }

      if (groupToRequestConditions || groupToMatchConditions) {
        // method be called, only if "op.convenienceApi"
        let request = op.convenienceApi?.requests?.[0];
        let requestParameters: Parameter[];
        let requestSignatureParameters: Parameter[];
        if (request) {
          requestParameters = request.parameters!;
          requestSignatureParameters = request.signatureParameters!;
        } else {
          op.convenienceApi!.requests = [];
          request = createRequest({
            protocol: op.requests![0].protocol,
          });
          op.convenienceApi!.requests.push(request);

          requestParameters = op.parameters!;
          requestSignatureParameters = op.signatureParameters!;
        }
        request.parameters = [];
        request.signatureParameters = [];

        for (const parameter of requestParameters) {
          // copy all parameters to request
          request.parameters.push(parameter);

          // copy signatureParameters, but exclude etag headers (as they won't be in method signature)
          if (
            requestSignatureParameters.includes(parameter) &&
            !(
              parameter.language.default.serializedName &&
              etagHeaders.includes(parameter.language.default.serializedName)
            )
          ) {
            request.signatureParameters.push(parameter);
          }
        }

        let schemaName = groupToRequestConditions ? "RequestConditions" : "MatchConditions";
        if (!this.isAzureV1()) {
          schemaName = "Http" + schemaName;
        }
        const schemaDescription = groupToRequestConditions
          ? "Specifies HTTP options for conditional requests based on modification time."
          : "Specifies HTTP options for conditional requests.";

        // group schema

        let coreNamespace;
        if (this.isAzureV1()) {
          coreNamespace = "com.azure.core.http";
        } else {
          coreNamespace = "io.clientcore.core.http.models";
        }
        const requestConditionsSchema = addSchema(
          this.codeModel.schemas,
          createGroupSchema(schemaName, schemaDescription, {
            language: {
              default: {
                namespace: this.namespace,
              },
              java: {
                namespace: coreNamespace,
              },
            },
          }),
        );

        this.trackSchemaUsage(requestConditionsSchema, {
          usage: [SchemaContext.External],
        });

        // parameter (optional) of the group schema
        const requestConditionsParameter = createParameter(
          schemaName,
          requestConditionsSchema.language.default.description,
          requestConditionsSchema,
          {
            implementation: ImplementationLocation.Method,
            required: false,
            nullable: true,
          },
        );

        this.trackSchemaUsage(requestConditionsSchema, {
          usage: [SchemaContext.Input, SchemaContext.External],
        });
        if (op.convenienceApi) {
          this.trackSchemaUsage(requestConditionsSchema, {
            usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
          });
        }

        // update group schema for properties
        for (const parameter of request.parameters) {
          if (
            parameter.language.default.serializedName &&
            etagHeaders.includes(parameter.language.default.serializedName)
          ) {
            if (parameter.groupedBy) {
              // remove etag header from its original groupBy schema
              if (
                parameter.groupedBy.schema.type === SchemaType.Group &&
                parameter.groupedBy.schema.properties
              ) {
                parameter.groupedBy.schema.properties =
                  parameter.groupedBy.schema.properties.filter(
                    (p) => p.serializedName !== parameter.language.default.serializedName,
                  );
              }
            }

            // add it to RequestConditions or MatchConditions
            parameter.groupedBy = requestConditionsParameter;
            addProperty(
              requestConditionsSchema,
              createGroupProperty(
                parameter.language.default.serializedName,
                parameter.language.default.description,
                parameter.schema,
                {
                  originalParameter: [parameter],
                  summary: parameter.summary,
                  required: false,
                  nullable: true,
                  readOnly: false,
                  serializedName: parameter.language.default.serializedName,
                },
              ),
            );
          }
        }

        // put RequestConditions/MatchConditions as last parameter/signatureParameters
        request.parameters.push(requestConditionsParameter);
        request.signatureParameters.push(requestConditionsParameter);
      }
    }
  }

  private applyParameterVersioning(
    source: SdkHttpOperationParameterType | SdkBodyParameter,
    parameter: Parameter,
    clientContext: ClientContext,
  ) {
    if (this.supportsAdvancedVersioning() && source.__raw) {
      const addedOn = getAddedOnVersions(this.program, source.__raw);
      if (addedOn) {
        parameter.extensions = parameter.extensions ?? {};
        parameter.extensions["x-ms-versioning-added"] = clientContext.getAddedVersions(
          source.__raw,
          [...addedOn],
        );
      }
    }
  }

  private processParameterBody(
    op: CodeModelOperation,
    sdkMethod: SdkServiceMethod<SdkHttpOperation>,
    sdkBody: SdkBodyParameter,
    clientContext: ClientContext,
  ): boolean {
    let bodyParameterFlattened = false;

    const sdkHttpOperation = sdkMethod.operation;
    // set contentTypes to mediaTypes
    op.requests![0].protocol.http!.mediaTypes = sdkBody.contentTypes;

    const sdkType: SdkType = sdkBody.type;
    this.validateXmlDictionaryBody(
      sdkType,
      sdkBody.contentTypes,
      sdkBody.__raw ?? sdkMethod.__raw ?? this.program.getGlobalNamespaceType(),
      sdkBody.name,
    );

    let requestBodyIsFile: boolean = false;
    if (
      sdkType &&
      sdkType.kind === "model" &&
      sdkType.serializationOptions.binary &&
      sdkType.serializationOptions.binary.isFile
    ) {
      // check for File
      requestBodyIsFile = true;
    } else if (sdkType && sdkType.kind === "bytes") {
      // check for bytes + unknown content-type
      const mediaTypes = op.requests![0].protocol.http!.mediaTypes;
      const unknownRequestBody =
        mediaTypes && mediaTypes.length > 0 && !isKnownContentType(mediaTypes);
      requestBodyIsFile = Boolean(unknownRequestBody);
    }

    let schema: Schema;
    if (requestBodyIsFile) {
      // binary/file
      schema = this.processBinarySchema(sdkType);
    } else {
      if (
        !requestBodyIsFile &&
        sdkBody.contentTypes.length === 1 &&
        sdkBody.contentTypes[0] === "text/plain" &&
        sdkType.kind === "enum"
      ) {
        // handle a common definition error of string based scalar type as body, without content-type
        reportDiagnostic(this.program, {
          code: "type-not-supported-on-text-plain",
          format: {
            operationName: op.language.default.name,
            payloadKind: "request body",
          },
          target: sdkMethod.__raw ?? NoTarget,
        });
        schema = this.stringSchema;
      } else {
        schema = this.processSchema(getNonNullSdkType(sdkType), sdkBody.name);
      }
    }

    const parameterName = sdkBody.name;
    const parameter = createParameter(parameterName, sdkBody.doc ?? "", schema, {
      summary: sdkBody.summary,
      implementation: ImplementationLocation.Method,
      required: this.isPropertyRequired(sdkBody),
      protocol: {
        http: createHttpParameter(ParameterLocation.Body),
      },
    });
    if (!parameter.required) {
      this.applyParameterVersioning(sdkBody, parameter, clientContext);
    }
    this.applyExperimental(sdkBody.__raw, parameter);
    addParameter(op, parameter);
    const jsonMergePatch = operationIsJsonMergePatch(sdkHttpOperation);

    const schemaIsPublicBeforeProcess =
      schema.type === SchemaType.Object &&
      (schema as SchemaUsage).usage?.includes(SchemaContext.Public);

    this.trackSchemaUsage(schema, { usage: [SchemaContext.Input] });

    if (op.convenienceApi) {
      // model/schema does not need to be Public or Internal, if it is not to be used in convenience API
      this.trackSchemaUsage(schema, {
        usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
      });
    }

    if (jsonMergePatch) {
      this.trackSchemaUsage(schema, { usage: [SchemaContext.JsonMergePatch] });
    }
    if (op.convenienceApi && operationIsMultipart(sdkHttpOperation)) {
      this.trackSchemaUsage(schema, { serializationFormats: [KnownMediaType.Multipart] });
    }

    if (op.convenienceApi) {
      /**
       * Explicit body parameter @body or @bodyRoot would result to the existence of rawHttpOperation.parameters.body.property
       * Implicit body parameter would result to rawHttpOperation.parameters.body.property be undefined
       * see https://typespec.io/docs/libraries/http/cheat-sheet#data-types
       */
      /**
       * In TCGC, the condition is 'sdkType.kind === "model" && sdkBody.type !== sdkBody.methodParameterSegments.at(0)?.at(-1)?.type'.
       * Basically, it means that the model of the SDK method parameters (typically, more than 1) be different from the model of this single HTTP body parameter.
       */
      const bodyParameterFlatten =
        !this.isArm() &&
        schema.type === SchemaType.Object &&
        sdkType.kind === "model" &&
        sdkBody.type !== sdkBody.methodParameterSegments.at(0)?.at(-1)?.type;
      if (schema.type === SchemaType.Object && bodyParameterFlatten) {
        // flatten body parameter
        const parameters = sdkHttpOperation.parameters;
        const bodyParameter = sdkHttpOperation.bodyParam;

        if (!parameter.language.default.name) {
          // name the parameter for documentation
          parameter.language.default.name = "request";
        }

        if (jsonMergePatch) {
          // skip model flatten, if "application/merge-patch+json"
          reportDiagnostic(this.program, {
            code: "spread-json-merge-patch-payload-not-supported",
            target: sdkMethod.__raw ?? NoTarget,
          });

          if (sdkType.isGeneratedName) {
            schema.language.default.name = pascalCase(op.language.default.name) + "PatchRequest";
          }
          return bodyParameterFlattened;
        }

        // flatten body parameter
        bodyParameterFlattened = true;

        const schemaUsage = (schema as SchemaUsage).usage;
        if (!schemaIsPublicBeforeProcess && schemaUsage?.includes(SchemaContext.Public)) {
          // Public added in this op, change it to PublicSpread
          // This means that if this op would originally add Public to this schema, it adds PublicSpread instead
          schemaUsage?.splice(schemaUsage?.indexOf(SchemaContext.Public), 1);
          this.trackSchemaUsage(schema, { usage: [SchemaContext.PublicSpread] });
        }

        op.convenienceApi.requests = [];
        const request = createRequest({
          protocol: op.requests![0].protocol,
        });
        request.parameters = [];
        op.convenienceApi.requests.push(request);

        // header/query/path params
        for (const opParameter of parameters) {
          this.addParameterOrBodyPropertyToCodeModelRequest(
            opParameter,
            op,
            request,
            schema,
            parameter,
          );
        }
        // body param
        if (bodyParameter) {
          if (bodyParameter.type.kind === "model") {
            for (const bodyProperty of bodyParameter.type.properties) {
              if (!isHttpMetadata(this.sdkContext, bodyProperty)) {
                this.addParameterOrBodyPropertyToCodeModelRequest(
                  bodyProperty,
                  op,
                  request,
                  schema,
                  parameter,
                );
              }
            }
          }
        }
        request.signatureParameters = request.parameters;
      }
    }
    return bodyParameterFlattened;
  }

  private addParameterOrBodyPropertyToCodeModelRequest(
    opParameter: SdkHttpOperationParameterType | SdkModelPropertyType,
    op: CodeModelOperation,
    request: Request,
    schema: ObjectSchema,
    originalParameter: Parameter,
  ) {
    const serializedName =
      opParameter.kind === "property"
        ? getPropertySerializedName(opParameter)
        : opParameter.serializedName;
    let existParameter: Parameter | undefined;
    if (opParameter.kind !== "property") {
      // not body property
      // header/query/path, same location and same serializedName
      existParameter = op.parameters?.find(
        (it) =>
          it.protocol.http?.in === opParameter.kind &&
          it.language.default.serializedName === serializedName,
      );
    }
    request.parameters = request.parameters ?? [];
    if (existParameter) {
      // parameter
      if (
        existParameter.implementation === ImplementationLocation.Method &&
        (existParameter.origin?.startsWith("modelerfour:synthesized/") ?? true) &&
        !(existParameter.schema.type === SchemaType.Constant)
      ) {
        request.parameters.push(cloneOperationParameter(existParameter));
      }
    } else {
      // property from anonymous model
      const existBodyProperty = schema.properties?.find(
        (it) => it.serializedName === serializedName,
      );
      if (
        existBodyProperty &&
        !existBodyProperty.readOnly &&
        !(existBodyProperty.schema.type === SchemaType.Constant)
      ) {
        const virtualParameter = createVirtualParameter(
          existBodyProperty.language.default.name,
          existBodyProperty.language.default.description,
          existBodyProperty.schema,
          {
            originalParameter: originalParameter,
            targetProperty: existBodyProperty,
            experimental: existBodyProperty.experimental,
            language: {
              default: {
                serializedName: existBodyProperty.serializedName,
              },
            },
            summary: existBodyProperty.summary,
            implementation: ImplementationLocation.Method,
            required: existBodyProperty.required,
            nullable: existBodyProperty.nullable,
          },
        );
        if (existBodyProperty.language?.java) {
          virtualParameter.language.java = existBodyProperty.language.java;
        }
        request.parameters.push(virtualParameter);
      }
    }
  }

  private processResponse(
    op: CodeModelOperation,
    statusCode: number | HttpStatusCodeRange | "*",
    sdkResponse: SdkHttpResponse | SdkHttpErrorResponse,
    longRunning: boolean,
    isErrorResponse: boolean,
    responseReplacement?: "void" | "bytes",
  ) {
    // TODO: what to do if more than 1 response?
    // It happens when the response type is Union, on one status code.
    // let response: Response;
    const headers: Array<HttpHeader> = [];

    // Azure V1 replaces only the convenience return type, preserving the protocol response.
    // Azure V2/ClientCore replace the operation response so the proxy handles void/raw bytes.
    const replaceConvenienceResponse =
      !isErrorResponse && responseReplacement !== undefined && this.isAzureV1();
    const replaceResponseBodyType =
      !isErrorResponse && responseReplacement !== undefined && !this.isAzureV1();
    let bodyType: SdkType | undefined = sdkResponse.type;
    if (!isErrorResponse && responseReplacement !== undefined) {
      switch (responseReplacement) {
        case "void":
          if (replaceConvenienceResponse && op.convenienceApi) {
            op.convenienceApi.response = createResponse();
          } else if (replaceResponseBodyType) {
            bodyType = undefined;
          }
          break;
        case "bytes":
          if (replaceConvenienceResponse && op.convenienceApi) {
            op.convenienceApi.response = createBinaryResponse();
          }
          break;
        default:
          compilerAssert(
            false,
            `Unsupported response replacement: ${responseReplacement satisfies never}`,
          );
      }
    }

    if (sdkResponse.headers) {
      for (const header of sdkResponse.headers) {
        const schema = this.processSchema(header.type, header.name);
        if (schema.type === SchemaType.Constant) {
          // skip constant header in response
          if (!isContentTypeHeader(header)) {
            // we do not warn on content-type as constant, as this is the most common case
            reportDiagnostic(this.program, {
              code: "constant-header-in-response-removed",
              format: { headerName: header.serializedName },
              target: header.__raw ?? NoTarget,
            });
          }
          continue;
        }

        const collectionHeaderPrefix = this.getCollectionHeaderPrefix(header);
        const httpHeader = createHttpHeader(header.serializedName, schema, {
          language: {
            default: {
              name: header.name,
              description: header.summary ?? header.doc,
            },
          },
          extensions: collectionHeaderPrefix
            ? { "x-ms-header-collection-prefix": collectionHeaderPrefix }
            : undefined,
        });
        if (header.isExactName) {
          httpHeader.language.java = httpHeader.language.java ?? {};
          httpHeader.language.java.name = header.name;
        }
        headers.push(httpHeader);
      }
    }

    let trackResponseBody: boolean = Boolean(op.convenienceApi) && !replaceConvenienceResponse;
    const trackResponseHeadersAsModel =
      Boolean(op.convenienceApi) &&
      (op.convenienceApi?.responseHeadersAsModel === true ||
        (this.isAzureV1() && this.options["max-overload"] === "model"));

    if (trackResponseHeadersAsModel) {
      // Typed header models are public convenience return types. Propagate that visibility to
      // referenced schemas so enum and model header properties are generated in the same package.
      for (const header of headers) {
        this.trackSchemaUsage(header.schema, {
          usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
        });
      }
    }

    let responseBodyIsFile: boolean = false;
    if (replaceResponseBodyType && responseReplacement === "bytes" && bodyType) {
      // Raw bytes bypass JSON/base64 decoding even for application/json responses.
      responseBodyIsFile = true;
    } else if (
      bodyType &&
      bodyType.kind === "model" &&
      bodyType.serializationOptions.binary &&
      bodyType.serializationOptions.binary.isFile
    ) {
      // check for File
      responseBodyIsFile = true;
    } else if (bodyType && bodyType.kind === "bytes") {
      // TCGC encode "bytes" means raw binary, unlike JSON bytes encoded as "base64"/"base64url".
      // Preserve raw bytes even when another offered content type is recognized (e.g. Arrow | XML).
      const unknownResponseBody =
        sdkResponse.contentTypes &&
        sdkResponse.contentTypes.length > 0 &&
        !isKnownContentType(sdkResponse.contentTypes);
      responseBodyIsFile = bodyType.encode === "bytes" || Boolean(unknownResponseBody);
    }

    let response: Response;
    if (responseBodyIsFile) {
      // binary/file
      response = createBinaryResponse({
        protocol: {
          http: {
            statusCodes: this.getStatusCodes(statusCode),
            headers: headers,
            mediaTypes: sdkResponse.contentTypes,
            knownMediaType: KnownMediaType.Binary,
          },
        },
        language: {
          default: {
            name: op.language.default.name + "Response",
            description: sdkResponse.description,
          },
        },
      });
    } else if (bodyType) {
      if (longRunning) {
        // LRO uses the LroMetadata for poll/final result, not the response of activation request
        // hence the schema below is not tracked for convenience API
        trackResponseBody = false;
      }

      // schema (usually JSON)
      let schema: Schema | undefined;
      if (
        !responseBodyIsFile &&
        sdkResponse.contentTypes &&
        sdkResponse.contentTypes.length === 1 &&
        sdkResponse.contentTypes[0] === "text/plain" &&
        bodyType?.kind === "enum"
      ) {
        // handle a common definition error of string based scalar type as body, without content-type
        reportDiagnostic(this.program, {
          code: "type-not-supported-on-text-plain",
          format: {
            operationName: op.language.default.name,
            payloadKind: "response body",
          },
          target: NoTarget,
        });
        schema = this.stringSchema;
      } else {
        this.validateXmlDictionaryBody(
          bodyType,
          sdkResponse.contentTypes,
          bodyType.__raw ?? this.program.getGlobalNamespaceType(),
          op.language.default.name + "Response",
        );
        schema = this.processSchema(
          getNonNullSdkType(bodyType),
          op.language.default.name + "Response",
        );
      }
      response = createSchemaResponse(schema, {
        protocol: {
          http: {
            statusCodes: this.getStatusCodes(statusCode),
            headers: headers,
            mediaTypes: sdkResponse.contentTypes,
          },
        },
        language: {
          default: {
            name: op.language.default.name + "Response",
            description: sdkResponse.description,
          },
        },
      });
    } else {
      // not binary nor schema, usually NoContent
      response = createResponse({
        protocol: {
          http: {
            statusCodes: this.getStatusCodes(statusCode),
            headers: headers,
          },
        },
        language: {
          default: {
            name: op.language.default.name + "Response",
            description: sdkResponse.description,
          },
        },
      });
    }

    if (isErrorResponse) {
      addException(op, response);
      if (isSchemaResponse(response)) {
        this.trackSchemaUsage(response.schema, { usage: [SchemaContext.Exception] });

        if (trackResponseBody) {
          let outputErrorModel = false;
          if (!this.isBranded()) {
            outputErrorModel = true;
          }
          if (
            this.isBranded() &&
            !(
              optionBoolean(
                this.options["use-default-http-status-code-to-exception-type-mapping"],
              ) ?? true
            )
          ) {
            outputErrorModel = true;
          }

          if (outputErrorModel) {
            this.trackSchemaUsage(response.schema, {
              usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
            });
          }
        }
      }
    } else {
      addResponse(op, response);
      if (isSchemaResponse(response)) {
        this.trackSchemaUsage(response.schema, { usage: [SchemaContext.Output] });

        if (trackResponseBody) {
          this.trackSchemaUsage(response.schema, {
            usage: [op.internalApi ? SchemaContext.Internal : SchemaContext.Public],
          });
        }
      }
    }
  }

  private getStatusCodes(statusCodes: HttpStatusCodesEntry): string[] {
    if (statusCodes === "*") {
      return ["default"];
    } else if (typeof statusCodes === "number") {
      return [statusCodes.toString()];
    } else {
      // HttpStatusCodeRange
      // azure-core does not support "status code range", hence here we expand the range to array of status codes
      return Array(statusCodes.end - statusCodes.start + 1)
        .fill(statusCodes.start)
        .map((it, index) => it + index)
        .map((it) => it.toString());
    }
  }

  private processSchema(type: SdkType, nameHint: string): Schema {
    const schema = this.schemaCache.process(type, nameHint);
    compilerAssert(schema, "Unable to process schema.");
    return schema;
  }

  private processSchemaImpl(type: SdkType, nameHint: string): Schema {
    if (isSdkBuiltInKind(type.kind)) {
      return this.processBuiltInType(type as SdkBuiltInType, nameHint);
    } else {
      switch (type.kind) {
        case "enum":
          return this.processChoiceSchema(type, type.name);

        case "enumvalue":
          return this.processConstantSchemaFromEnumValue(type, nameHint);

        case "union":
          return this.processUnionSchema(type, type.name);

        case "model":
          return this.processObjectSchema(type, type.name);

        case "dict":
          return this.processDictionarySchema(type, nameHint);

        case "array":
          return this.processArraySchema(type, nameHint);

        case "duration":
          if (DURATION_KNOWN_ENCODING.includes(type.encode)) {
            return this.processDurationSchema(type, nameHint, getDurationFormat(type));
          } else {
            reportDiagnostic(this.program, {
              code: "unknown-encode",
              format: { encode: type.encode },
              target: type.__raw ?? NoTarget,
            });
            return this.processBuiltInType(type.wireType, nameHint);
          }

        case "constant":
          return this.processConstantSchema(type, nameHint);

        case "utcDateTime":
        case "offsetDateTime":
          if (DATETIME_KNOWN_ENCODING.includes(type.encode)) {
            if (type.encode === "unixTimestamp") {
              return this.processUnixTimeSchema(type, nameHint);
            } else {
              return this.processDateTimeSchema(type, nameHint, type.encode === "rfc7231");
            }
          } else {
            reportDiagnostic(this.program, {
              code: "unknown-encode",
              format: { encode: type.encode },
              target: type.__raw ?? NoTarget,
            });
            return this.processBuiltInType(type.wireType, nameHint);
          }
      }
    }
    const diagnostic = createDiagnostic({
      code: "unrecognized-type",
      format: { typeKind: type.kind },
      target: type.__raw ?? NoTarget,
    });
    throw new DiagnosticError(diagnostic);
  }

  private processBuiltInType(type: SdkBuiltInType, nameHint: string): Schema {
    nameHint = nameHint || type.kind;

    if (isSdkIntKind(type.kind)) {
      const integerSize = type.kind === "safeint" || type.kind.includes("int64") ? 64 : 32;
      return this.processIntegerSchema(type, nameHint, integerSize);
    } else {
      switch (type.kind) {
        case "unknown":
          return this.processAnySchema();

        case "string":
          if (
            type.crossLanguageDefinitionId === "Azure.Core.uuid" &&
            optionBoolean(this.options["uuid-as-string"]) === false
          ) {
            return this.processUuidSchema(type, nameHint);
          }
          return this.processStringSchema(type, nameHint);

        case "float":
        case "float32":
        case "float64":
          return this.processNumberSchema(type, nameHint);

        case "decimal":
        case "decimal128":
          return this.processDecimalSchema(type, nameHint);

        case "bytes":
          if (!type.encode || BYTES_KNOWN_ENCODING.includes(type.encode)) {
            return this.processByteArraySchema(type, nameHint);
          } else {
            reportDiagnostic(this.program, {
              code: "unknown-encode",
              format: { encode: type.encode },
              target: type.__raw ?? NoTarget,
            });
            return this.processStringSchema(type, nameHint);
          }

        case "boolean":
          return this.processBooleanSchema(type, nameHint);

        case "plainTime":
          return this.processTimeSchema(type, nameHint);

        case "plainDate":
          return this.processDateSchema(type, nameHint);

        case "url":
          return this.processUrlSchema(type, nameHint);
      }
    }
  }

  private processAnySchema(): AnySchema {
    return this.anySchema;
  }

  private processStringSchema(type: SdkBuiltInType, name: string): StringSchema {
    return addSchema(
      this.codeModel.schemas,
      createStringSchema(name, type.doc ?? "", {
        summary: type.summary,
      }),
    );
  }

  private processUuidSchema(type: SdkBuiltInType, name: string): UuidSchema {
    return addSchema(
      this.codeModel.schemas,
      createUuidSchema(name, type.doc ?? "", {
        summary: type.summary,
      }),
    );
  }

  private processByteArraySchema(type: SdkBuiltInType, name: string): ByteArraySchema {
    const base64Encoded: boolean = type.encode === "base64url";
    return addSchema(
      this.codeModel.schemas,
      createByteArraySchema(name, type.doc ?? "", {
        summary: type.summary,
        format: base64Encoded ? "base64url" : "byte",
      }),
    );
  }

  private processIntegerSchema(
    type: SdkBuiltInType,
    name: string,
    precision: number,
  ): NumberSchema {
    const schema = createNumberSchema(name, type.doc ?? "", SchemaType.Integer, precision, {
      summary: type.summary,
    });
    if (type.encode === "string") {
      (schema as EncodedSchema).encode = type.encode;
    }
    return addSchema(this.codeModel.schemas, schema);
  }

  private processNumberSchema(type: SdkBuiltInType, name: string): NumberSchema {
    const precision =
      optionBoolean(this.options["float32-as-double"]) === false
        ? type.kind === "float32"
          ? 32
          : 64
        : 64;
    return addSchema(
      this.codeModel.schemas,
      createNumberSchema(name, type.doc ?? "", SchemaType.Number, precision, {
        summary: type.summary,
      }),
    );
  }

  private processDecimalSchema(type: SdkBuiltInType, name: string): NumberSchema {
    // "Infinity" maps to "BigDecimal" in Java
    return addSchema(
      this.codeModel.schemas,
      createNumberSchema(name, type.doc ?? "", SchemaType.Number, Infinity, {
        summary: type.summary,
      }),
    );
  }

  private processBooleanSchema(type: SdkBuiltInType, name: string): BooleanSchema {
    const schema = createBooleanSchema(name, type.doc ?? "", {
      summary: type.summary,
    });
    if (type.encode === "string") {
      schema.encode = type.encode;
    }
    return addSchema(this.codeModel.schemas, schema);
  }

  private processArraySchema(type: SdkArrayType, name: string): ArraySchema {
    let nullableItems = false;
    let elementType = type.valueType;
    if (elementType.kind === "nullable") {
      nullableItems = true;
      elementType = getNonNullSdkType(elementType);
    }

    const elementSchema = this.processSchema(elementType, name);
    return addSchema(
      this.codeModel.schemas,
      createArraySchema(name, type.doc ?? "", elementSchema, {
        summary: type.summary,
        nullableItems: nullableItems,
      }),
    );
  }

  private processDictionarySchema(type: SdkDictionaryType, name: string): DictionarySchema {
    const dictSchema = createDictionarySchema(name, type.doc ?? "", null, {
      summary: type.summary,
    });

    // cache this now before we accidentally recurse on this type.
    if (!this.schemaCache.has(type)) {
      this.schemaCache.set(type, dictSchema);
    }

    let nullableItems = false;
    let elementType = type.valueType;
    if (elementType.kind === "nullable") {
      nullableItems = true;
      elementType = getNonNullSdkType(elementType);
    }

    const elementSchema = this.processSchema(elementType, name);
    dictSchema.elementType = elementSchema;

    dictSchema.nullableItems = nullableItems;
    return addSchema(this.codeModel.schemas, dictSchema);
  }

  private processChoiceSchema(
    type: SdkEnumType,
    name: string,
  ): ChoiceSchema | SealedChoiceSchema | ConstantSchema {
    const rawEnumType = type.__raw;
    const namespace = getNamespace(rawEnumType);
    const valueType = this.processSchema(type.valueType, type.valueType.kind);
    compilerAssert(isPrimitiveSchema(valueType), "Choice values must use a primitive schema.");
    const choices: ChoiceValue[] = [];
    type.values.forEach((it: SdkEnumValueType) => {
      const choice = createChoiceValue(it.name, it.doc ?? "", it.value ?? it.name);
      this.applyExperimental(it.__raw, choice);
      if (it.isExactName) {
        choice.language.java = choice.language.java ?? {};
        choice.language.java.name = it.name;
      }
      choices.push(choice);
    });

    const schemaType = type.isFixed ? createSealedChoiceSchema : createChoiceSchema;

    const schema = schemaType(type.name ?? name, type.doc ?? "", {
      summary: type.summary,
      choiceType: valueType,
      choices: choices,
      language: {
        default: {
          namespace: namespace,
        },
        java: {
          namespace: this.getJavaNamespace(type),
        },
      },
    });
    if (type.isExactName) {
      schema.language.java = schema.language.java ?? {};
      schema.language.java.name = type.name;
    }
    if (type.external) {
      // java name
      schema.language.java = schema.language.java ?? {};
      schema.language.java.name = getExternalJavaClassName(type);

      // add external to usage
      this.trackSchemaUsage(schema, {
        usage: [SchemaContext.External],
      });
    }
    schema.language.default.crossLanguageDefinitionId = type.crossLanguageDefinitionId;
    this.applyExperimental(type.__raw, schema);
    return addSchema(this.codeModel.schemas, schema);
  }

  private processConstantSchema(type: SdkConstantType, name: string): ConstantSchema {
    const valueType = this.processSchema(type.valueType, type.valueType.kind);
    return addSchema(
      this.codeModel.schemas,
      createConstantSchema(type.name ?? name, type.doc ?? "", {
        summary: type.summary,
        valueType: valueType,
        value: createConstantValue(type.value),
      }),
    );
  }

  private processConstantSchemaFromEnumValue(type: SdkEnumValueType, name: string): ConstantSchema {
    const valueType = this.processSchema(type.enumType, type.enumType.name);
    return addSchema(
      this.codeModel.schemas,
      createConstantSchema(type.name ?? name, type.doc ?? "", {
        summary: type.summary,
        valueType: valueType,
        value: createConstantValue(type.value ?? type.name),
      }),
    );
  }

  private processUnixTimeSchema(type: SdkDateTimeType, name: string): UnixTimeSchema {
    return addSchema(
      this.codeModel.schemas,
      createUnixTimeSchema(name, type.doc ?? "", {
        summary: type.summary,
      }),
    );
  }

  private processDateTimeSchema(
    type: SdkDateTimeType,
    name: string,
    rfc1123: boolean,
  ): DateTimeSchema {
    return addSchema(
      this.codeModel.schemas,
      createDateTimeSchema(name, type.doc ?? "", {
        summary: type.summary,
        format: rfc1123 ? "date-time-rfc1123" : "date-time",
      }),
    );
  }

  private processDateSchema(type: SdkBuiltInType, name: string): DateSchema {
    return addSchema(
      this.codeModel.schemas,
      createDateSchema(name, type.doc ?? "", {
        summary: type.summary,
      }),
    );
  }

  private processTimeSchema(type: SdkBuiltInType, name: string): TimeSchema {
    return addSchema(
      this.codeModel.schemas,
      createTimeSchema(name, type.doc ?? "", {
        summary: type.summary,
      }),
    );
  }

  private processDurationSchema(
    type: SdkDurationType,
    name: string,
    format: DurationSchema["format"] = "duration-rfc3339",
  ): DurationSchema {
    return addSchema(
      this.codeModel.schemas,
      createDurationSchema(name, type.doc ?? "", {
        summary: type.summary,
        format: format,
      }),
    );
  }

  private processUrlSchema(type: SdkBuiltInType, name: string): UriSchema {
    return addSchema(
      this.codeModel.schemas,
      createUriSchema(name, type.doc ?? "", {
        summary: type.summary,
      }),
    );
  }

  private processObjectSchema(type: SdkModelType, name: string): ObjectSchema {
    const rawModelType = type.__raw;
    if (!name && !type.name) {
      reportDiagnostic(this.program, {
        code: "empty-name",
        target: rawModelType ?? NoTarget,
      });
    }
    const namespace = getNamespace(rawModelType);
    const objectSchema = createObjectSchema(type.name ?? name, type.doc ?? "", {
      summary: type.summary,
      language: {
        default: {
          namespace: namespace,
        },
        java: {
          namespace: this.getJavaNamespace(type),
        },
      },
    });
    if (type.isExactName) {
      objectSchema.language.java = objectSchema.language.java ?? {};
      objectSchema.language.java.name = type.name;
    }
    objectSchema.language.default.crossLanguageDefinitionId = type.crossLanguageDefinitionId;
    this.applyExperimental(rawModelType, objectSchema);

    if (type.external) {
      // java name
      objectSchema.language.java = objectSchema.language.java ?? {};
      objectSchema.language.java.name = getExternalJavaClassName(type);

      // add external to usage
      this.trackSchemaUsage(objectSchema, {
        usage: [SchemaContext.External],
      });
    }
    addSchema(this.codeModel.schemas, objectSchema);
    // cache this now before we accidentally recurse on this type.
    if (!this.schemaCache.has(type)) {
      this.schemaCache.set(type, objectSchema);
    }

    // discriminator
    if (type.discriminatorProperty) {
      objectSchema.discriminator = createDiscriminator(
        this.processModelProperty(type.discriminatorProperty),
      );
      if (type.discriminatedSubtypes) {
        objectSchema.discriminator.all = Object.fromEntries(
          Object.entries(type.discriminatedSubtypes).map(([value, subType]): [string, Schema] => [
            value,
            this.processSchema(subType, subType.name),
          ]),
        );
      }
    }

    // type is a subtype
    if (type.baseModel) {
      if (
        this.isBranded() &&
        type.baseModel.crossLanguageDefinitionId === AZURE_CORE_FOUNDATIONS_ERROR_ID
      ) {
        // com.azure.core.models.ResponseError class is final, we cannot extend it
        // therefore, copy all properties from "Error" to this class
        const parentSchema = this.processSchema(type.baseModel, type.baseModel.name);
        if (parentSchema.type === SchemaType.Object) {
          parentSchema.properties?.forEach((p) => {
            addProperty(objectSchema, p);
            // improve the casing for Java
            if (p.serializedName === "innererror") {
              p.language.default.name = "innerError";
              if (p.schema.type === SchemaType.Object) {
                p.schema.properties?.forEach((innerErrorProperty) => {
                  if (innerErrorProperty.serializedName === "innererror") {
                    innerErrorProperty.language.default.name = "innerError";
                  }
                });
              }
            }
          });
        }
      } else {
        const parentSchema = this.processSchema(type.baseModel, type.baseModel.name);
        objectSchema.parents = createRelations();
        objectSchema.parents.immediate.push(parentSchema);
        if (parentSchema.type === SchemaType.Object) {
          pushDistinct(objectSchema.parents.all, parentSchema);

          parentSchema.children = parentSchema.children || createRelations();
          pushDistinct(parentSchema.children.immediate, objectSchema);
          pushDistinct(parentSchema.children.all, objectSchema);

          if (parentSchema.parents) {
            pushDistinct(objectSchema.parents.all, ...parentSchema.parents.all);

            parentSchema.parents.all.forEach((it) => {
              if (it.type === SchemaType.Object && it.children) {
                pushDistinct(it.children.all, objectSchema);
              }
            });
          }
        }
        objectSchema.discriminatorValue = type.discriminatorValue;
      }
    }
    if (type.additionalProperties) {
      // model has additional property
      const sdkDictType: SdkDictionaryType = {
        kind: "dict",
        keyType: {
          kind: "string",
          encode: "string",
          decorators: [],
          name: "string",
          crossLanguageDefinitionId: type.crossLanguageDefinitionId,
        },
        doc: type.doc,
        valueType: type.additionalProperties,
        decorators: [],
      };
      const parentSchema = this.processSchema(sdkDictType, "Record");
      objectSchema.parents = objectSchema.parents ?? createRelations();
      objectSchema.parents.immediate.push(parentSchema);
      pushDistinct(objectSchema.parents.all, parentSchema);
      objectSchema.discriminatorValue = type.discriminatorValue;
    }

    // properties
    for (const prop of type.properties) {
      if (!isHttpMetadata(this.sdkContext, prop) && !prop.discriminator) {
        addProperty(objectSchema, this.processModelProperty(prop));
      }
    }

    // xml
    if (type.serializationOptions.xml) {
      if (type.additionalProperties) {
        reportDiagnostic(this.program, {
          code: "xml-additional-properties-not-supported",
          format: { modelName: type.name ?? name },
          target: rawModelType ?? NoTarget,
        });
      }
      objectSchema.serialization = objectSchema.serialization ?? {};
      objectSchema.serialization.xml = getXmlSerializationFormat(type);
    }

    return objectSchema;
  }

  private processModelProperty(modelProperty: SdkModelPropertyType): Property {
    let nullable = false;
    let nonNullType = modelProperty.type;
    if (nonNullType.kind === "nullable") {
      nullable = true;
      nonNullType = getNonNullSdkType(nonNullType);
    }
    let schema;

    let extensions: Record<string, any> | undefined = undefined;
    if (this.isSecret(modelProperty)) {
      extensions = extensions ?? {};
      extensions["x-ms-secret"] = true;
      // if the property does not return in response, it had to be nullable
      nullable = true;
    }
    if (modelProperty.flatten) {
      extensions = extensions ?? {};
      extensions["x-ms-client-flatten"] = true;
    }
    const mutability = this.getMutability(modelProperty);
    if (mutability) {
      extensions = extensions ?? {};
      extensions["x-ms-mutability"] = mutability;
    }

    if (modelProperty.serializationOptions.multipart) {
      if (modelProperty.serializationOptions.multipart?.isFilePart) {
        schema = this.processMultipartFormDataFilePropertySchema(modelProperty);
      } else {
        schema = this.processSchema(nonNullType, "");
      }
    } else {
      schema = this.processSchema(nonNullType, "");
    }

    const codeModelProperty = createProperty(modelProperty.name, modelProperty.doc ?? "", schema, {
      summary: modelProperty.summary,
      required: this.isPropertyRequired(modelProperty),
      nullable: nullable,
      readOnly: this.isReadOnly(modelProperty),
      serializedName: getPropertySerializedName(modelProperty),
      extensions: extensions,
    });
    this.applyExperimental(modelProperty.__raw, codeModelProperty);
    if (modelProperty.isExactName) {
      codeModelProperty.language.java = codeModelProperty.language.java ?? {};
      codeModelProperty.language.java.name = modelProperty.name;
    }
    if (modelProperty.encode) {
      if (schema.type === SchemaType.Array) {
        // ArrayEncoding
        (codeModelProperty as EncodedProperty).arrayEncoding = modelProperty.encode;
      }
    }

    // xml
    if (modelProperty.serializationOptions.xml) {
      if (this.hasUnsupportedXmlDictionary(nonNullType)) {
        reportDiagnostic(this.program, {
          code: "xml-additional-properties-not-supported",
          format: { modelName: modelProperty.__raw?.model?.name ?? modelProperty.name },
          target: modelProperty.__raw ?? NoTarget,
        });
      }
      // property.serializedName is set via getPropertySerializedName

      // "serialization" is set to the property in TypeSpec emitter, not in the schema
      // this avoid duplicate schema, when different property has different serialization options, but refers to the same schema
      const propertyWithSerialization = codeModelProperty as Serializable;
      propertyWithSerialization.serialization = propertyWithSerialization.serialization ?? {};
      propertyWithSerialization.serialization.xml = getXmlSerializationFormat(modelProperty);
    }

    return codeModelProperty;
  }

  private hasUnsupportedXmlDictionary(type: SdkType): boolean {
    const nonNullType = getNonNullSdkType(type);
    if (nonNullType.kind === "dict") {
      const valueType = getNonNullSdkType(nonNullType.valueType);
      return ["unknown", "dict", "array"].includes(valueType.kind);
    }
    if (nonNullType.kind === "array") {
      const valueType = getNonNullSdkType(nonNullType.valueType);
      return valueType.kind === "dict" || this.hasUnsupportedXmlDictionary(valueType);
    }
    return false;
  }

  private validateXmlDictionaryBody(
    type: SdkType,
    contentTypes: string[] | undefined,
    target: DiagnosticTarget,
    name: string,
  ): void {
    const isXml = contentTypes?.some((contentType) => {
      const mediaType = contentType.split(";")[0].trim().toLowerCase();
      return (
        mediaType === "application/xml" || mediaType === "text/xml" || mediaType.endsWith("+xml")
      );
    });
    if (
      isXml &&
      (getNonNullSdkType(type).kind === "dict" || this.hasUnsupportedXmlDictionary(type))
    ) {
      reportDiagnostic(this.program, {
        code: "xml-additional-properties-not-supported",
        format: { modelName: name },
        target,
      });
    }
  }

  private processUnionSchema(type: SdkUnionType, name: string): Schema {
    if (!(type.__raw && type.__raw.kind === "Union")) {
      reportDiagnostic(this.program, {
        code: "unrecognized-type",
        messageId: "unionType",
        format: { typeKind: type.kind },
        target: type.__raw ?? NoTarget,
      });
    }
    const rawUnionType: Union = type.__raw as Union;
    const namespace = getNamespace(rawUnionType);
    const baseName = type.name ?? pascalCase(name) + "Model";
    this.trace(
      `Convert TypeSpec Union '${getUnionDescription(rawUnionType, this.typeNameOptions)}' to Class '${baseName}'`,
    );
    const unionSchema = createOrSchema(baseName + "Base", type.doc ?? "", {
      summary: type.summary,
      anyOf: [],
    });
    type.variantTypes.forEach((it) => {
      const variantName = this.getUnionVariantName(it.__raw, { depth: 0 });
      const modelName = variantName + baseName;
      const propertyName = "value";

      // these ObjectSchema is not added to codeModel.schemas
      const objectSchema = createObjectSchema(modelName, it.doc ?? "", {
        summary: it.summary,
        language: {
          default: {
            namespace: namespace,
          },
          java: {
            namespace: this.getJavaNamespace(),
          },
        },
      });
      if (type.isExactName) {
        objectSchema.language.java = objectSchema.language.java ?? {};
        objectSchema.language.java.name = type.name;
      }

      const variantSchema = this.processSchema(it, variantName);
      addProperty(
        objectSchema,
        createProperty(propertyName, type.doc ?? "", variantSchema, {
          summary: type.summary,
          required: true,
          readOnly: false,
        }),
      );
      unionSchema.anyOf.push(objectSchema);
    });
    return addSchema(this.codeModel.schemas, unionSchema);
  }

  private processBinarySchema(type: SdkType): BinarySchema {
    return addSchema(
      this.codeModel.schemas,
      createBinarySchema(type.doc ?? "", {
        summary: type.summary,
      }),
    );
  }

  private getUnionVariantName(type: Type | undefined, option: any): string {
    if (type === undefined) {
      this.trace("Union variant type is undefined.");
      return "UnionVariant";
    }
    switch (type.kind) {
      case "Scalar": {
        const scalarName = type.name;
        let name = type.name;
        if (
          scalarName.startsWith("int") ||
          scalarName.startsWith("uint") ||
          scalarName === "safeint"
        ) {
          name = scalarName === "safeint" || scalarName.includes("int64") ? "Long" : "Integer";
        } else if (scalarName.startsWith("float")) {
          name = "Double";
        } else if (scalarName === "bytes") {
          name = "ByteArray";
        } else if (scalarName === "utcDateTime" || scalarName === "offsetDateTime") {
          name = "Time";
        }
        return pascalCase(name);
      }
      case "Enum":
        return pascalCase(type.name);
      case "Model":
        if (isArrayModelType(type)) {
          ++option.depth;
          if (option.depth === 1) {
            return this.getUnionVariantName(type.indexer.value, option) + "List";
          } else {
            return "ListOf" + this.getUnionVariantName(type.indexer.value, option);
          }
        } else if (isRecordModelType(type)) {
          ++option.depth;
          if (option.depth === 1) {
            return this.getUnionVariantName(type.indexer.value, option) + "Map";
          } else {
            return "MapOf" + this.getUnionVariantName(type.indexer.value, option);
          }
        } else {
          return pascalCase(type.name);
        }
      case "String":
        return pascalCase(type.value);
      case "Number":
        return pascalCase(type.valueAsString);
      case "Boolean":
        return pascalCase(type.value ? "True" : "False");
      case "Union":
        return type.name ?? "Union";
      case "UnionVariant":
        return (typeof type.name === "string" ? type.name : undefined) ?? "UnionVariant";
      default:
        this.trace(`Unrecognized type for union variable: '${type.kind}'.`);
        return "UnionVariant";
    }
  }

  private processMultipartFormDataFilePropertySchema(property: SdkModelPropertyType): Schema {
    const processSchemaFunc = (type: SdkType) => this.processSchema(type, "");
    const processNamespaceFunc = (type: SdkBuiltInType | SdkModelType) => {
      const namespace =
        type.kind === "model" ? (getNamespace(type.__raw) ?? this.namespace) : this.namespace;
      const javaNamespace =
        type.kind === "model" ? this.getJavaNamespace(type) : this.getJavaNamespace();
      return { namespace, javaNamespace };
    };

    if (property.type.kind === "bytes" || property.type.kind === "model") {
      const namespaceTuple = processNamespaceFunc(property.type);
      return getFileDetailsSchema(
        property,
        namespaceTuple.namespace,
        namespaceTuple.javaNamespace,
        this.codeModel.schemas,
        this.binarySchema,
        this.stringSchema,
        processSchemaFunc,
      );
    } else if (
      property.type.kind === "array" &&
      (property.type.valueType.kind === "bytes" || property.type.valueType.kind === "model")
    ) {
      const namespaceTuple = processNamespaceFunc(property.type.valueType);
      return createArraySchema(
        property.name,
        property.doc ?? "",
        getFileDetailsSchema(
          property,
          namespaceTuple.namespace,
          namespaceTuple.javaNamespace,
          this.codeModel.schemas,
          this.binarySchema,
          this.stringSchema,
          processSchemaFunc,
        ),
        {
          summary: property.summary,
        },
      );
    } else {
      const diagnostic = createDiagnostic({
        code: "unrecognized-type",
        messageId: "multipartFormData",
        format: { typeKind: property.type.kind },
        target: property.type.__raw ?? NoTarget,
      });
      throw new DiagnosticError(diagnostic);
    }
  }

  private getDoc(target: Type | undefined): string {
    return target ? getDoc(this.program, target) || "" : "";
  }

  private getSummary(target: Type | undefined): string | undefined {
    return target ? getSummary(this.program, target) : undefined;
  }

  private isReadOnly(target: SdkModelPropertyType): boolean {
    const segment = target.__raw ? getSegment(this.program, target.__raw) !== undefined : false;
    if (segment) {
      return true;
    } else {
      const visibility = target.visibility;
      if (visibility) {
        return (
          !visibility.includes(Visibility.All) &&
          !visibility.includes(Visibility.Create) &&
          !visibility.includes(Visibility.Update) &&
          !visibility.includes(Visibility.Delete) &&
          !visibility.includes(Visibility.Query)
        );
      } else {
        return false;
      }
    }
  }

  private isSecret(target: SdkModelPropertyType): boolean {
    if (target.visibility) {
      return !target.visibility.includes(Visibility.Read);
    } else {
      return false;
    }
  }

  private getMutability(target: SdkModelPropertyType): string[] | undefined {
    if (target.visibility) {
      const mutability: string[] = [];
      if (target.visibility.includes(Visibility.Create)) {
        mutability.push("create");
      }
      if (target.visibility.includes(Visibility.Update)) {
        mutability.push("update");
      }
      if (target.visibility.includes(Visibility.Read)) {
        mutability.push("read");
      }
      if (mutability.length === 3) {
        // if all 3 (supported) mutability values are present, there is no need to set the x-ms-mutability
        return undefined;
      } else {
        return mutability;
      }
    } else {
      return undefined;
    }
  }

  private getConvenienceApiName(sdkMethod: SdkServiceMethod<SdkHttpOperation>): string | undefined {
    // check @convenienceAPI
    if (sdkMethod.generateConvenient) {
      return sdkMethod.name;
    } else {
      return undefined;
    }
  }

  private getBaseJavaNamespace(): string {
    // hack, just find the shortest clientNamespace among all clients
    // hopefully it is the root namespace of the SDK
    let baseJavaNamespace: string | undefined = undefined;
    this.sdkContext.sdkPackage.clients
      .map((it) => it.namespace)
      .forEach((it) => {
        if (baseJavaNamespace === undefined || baseJavaNamespace.length > it.length) {
          baseJavaNamespace = it;
        }
      });
    // fallback if there is no client
    if (!baseJavaNamespace) {
      baseJavaNamespace = this.namespace;
    }
    return this.escapeJavaNamespace(baseJavaNamespace.toLowerCase());
  }

  private getJavaNamespace(
    type:
      | SdkModelType
      | SdkEnumType
      | SdkUnionType
      | SdkClientType<SdkHttpOperation>
      | undefined = undefined,
  ): string | undefined {
    // clientNamespace from TCGC
    const clientNamespace: string | undefined = type?.namespace;

    // we still keep the mapping of models from TypeSpec namespace and Azure namespace to "baseJavaNamespace"
    if (type) {
      const crossLanguageDefinitionId = type.crossLanguageDefinitionId;

      if (type.kind !== "client" && type.external) {
        // external model, Java namespace is on "external.identity"
        const fullyQualifiedClassName = type.external.identity;
        const javaNamespace = fullyQualifiedClassName.substring(
          0,
          fullyQualifiedClassName.lastIndexOf("."),
        );
        return this.escapeJavaNamespace(javaNamespace);
      } else if (this.isBranded()) {
        // special handling for namespace of model that cannot be mapped to azure-core
        if (crossLanguageDefinitionId === "TypeSpec.Http.File") {
          // TypeSpec.Http.File
          return this.baseJavaNamespace;
        } else if (crossLanguageDefinitionId === "Azure.Core.Foundations.OperationState") {
          // Azure.Core.OperationState
          return this.baseJavaNamespace;
        } else if (
          crossLanguageDefinitionId === "Azure.Core.ResourceOperationStatus" ||
          crossLanguageDefinitionId === "Azure.Core.Foundations.OperationStatus"
        ) {
          // Azure.Core.ResourceOperationStatus<>
          // Azure.Core.Foundations.OperationStatus<>
          // usually this model will not be generated, but javadoc of protocol method requires it be in SDK namespace
          return this.baseJavaNamespace;
        } else if (crossLanguageDefinitionId === "Azure.Core.Foundations.InnerError") {
          // Azure.Core.Foundations.InnerError
          // this model could be generated, if a model extends Error
          return this.baseJavaNamespace;
        } else if (type.crossLanguageDefinitionId.startsWith("Azure.ResourceManager.")) {
          // models in Azure.ResourceManager
          return this.baseJavaNamespace;
        }
      } else {
        // special handling for namespace of model in TypeSpec
        if (crossLanguageDefinitionId === "TypeSpec.Http.File") {
          // TypeSpec.Http.File
          return this.baseJavaNamespace;
        } else if (crossLanguageDefinitionId.startsWith("TypeSpec.Rest.Resource.")) {
          // models in TypeSpec.Rest.Resource
          return this.baseJavaNamespace;
        }
      }
    }

    if (!clientNamespace) {
      return this.baseJavaNamespace;
    } else {
      return this.escapeJavaNamespace(clientNamespace.toLowerCase());
    }
  }

  private escapeJavaNamespace(namespace: string): string {
    if (this.javaNamespaceCache.has(namespace)) {
      return this.javaNamespaceCache.get(namespace)!;
    } else {
      const processedJavaNamespace = namespace
        .split(".")
        .map((segment) => escapeJavaKeywords(segment, "namespace"))
        .join(".");
      if (processedJavaNamespace !== namespace) {
        reportDiagnostic(this.program, {
          code: "invalid-java-namespace",
          format: { namespace: namespace, processedNamespace: processedJavaNamespace },
          target: NoTarget,
        });
      }
      this.javaNamespaceCache.set(namespace, processedJavaNamespace);
      return processedJavaNamespace;
    }
  }

  private trace(msg: string) {
    trace(this.program, msg);
  }

  private _stringSchema?: StringSchema;
  get stringSchema(): StringSchema {
    return (
      this._stringSchema ||
      (this._stringSchema = addSchema(
        this.codeModel.schemas,
        createStringSchema("string", "simple string"),
      ))
    );
  }

  private _integerSchema?: NumberSchema;
  get integerSchema(): NumberSchema {
    return (
      this._integerSchema ||
      (this._integerSchema = addSchema(
        this.codeModel.schemas,
        createNumberSchema("integer", "simple integer", SchemaType.Integer, 64),
      ))
    );
  }

  private _doubleSchema?: NumberSchema;
  get doubleSchema(): NumberSchema {
    return (
      this._doubleSchema ||
      (this._doubleSchema = addSchema(
        this.codeModel.schemas,
        createNumberSchema("double", "simple float", SchemaType.Number, 64),
      ))
    );
  }

  private _booleanSchema?: BooleanSchema;
  get booleanSchema(): BooleanSchema {
    return (
      this._booleanSchema ||
      (this._booleanSchema = addSchema(
        this.codeModel.schemas,
        createBooleanSchema("boolean", "simple boolean"),
      ))
    );
  }

  private _anySchema?: AnySchema;
  get anySchema(): AnySchema {
    return (
      this._anySchema ??
      (this._anySchema = addSchema(this.codeModel.schemas, createAnySchema("Anything")))
    );
  }

  private _binarySchema?: BinarySchema;
  get binarySchema(): BinarySchema {
    return (
      this._binarySchema ||
      (this._binarySchema = addSchema(this.codeModel.schemas, createBinarySchema("simple binary")))
    );
  }

  private _pollResultSchema?: ObjectSchema;
  get pollResultSchema(): ObjectSchema {
    if (!this._pollResultSchema) {
      this._pollResultSchema = createPollOperationDetailsSchema(
        this.codeModel.schemas,
        this.stringSchema,
      );
      this.trackSchemaUsage(this._pollResultSchema, {
        usage: [SchemaContext.External],
      });
    }
    return this._pollResultSchema;
  }

  private createApiVersionParameter(
    serializedName: string,
    parameterLocation: ParameterLocation,
    value = "",
    implementationLocation = ImplementationLocation.Client,
  ): Parameter {
    return createParameter(
      serializedName,
      "Version parameter",
      addSchema(
        this.codeModel.schemas,
        createConstantSchema(serializedName, "API Version", {
          valueType: this.stringSchema,
          value: createConstantValue(value),
        }),
      ),
      {
        implementation: implementationLocation,
        origin: ORIGIN_API_VERSION,
        required: true,
        protocol: {
          http: createHttpParameter(parameterLocation),
        },
        language: {
          default: {
            serializedName: serializedName,
          },
        },
      },
    );
  }

  private isApiVersionParameter(param: SdkHttpOperationParameterType): boolean {
    return param.isApiVersionParam;
  }

  private _apiVersionParameter?: Parameter;
  private _apiVersionParameterInPath?: Parameter;
  private _apiVersionParameterInHeader?: Parameter;
  private _armApiVersionParameter?: Parameter;

  private getApiVersionParameter(
    param: SdkQueryParameter | SdkPathParameter | SdkHeaderParameter,
  ): Parameter {
    // apiVersionParameter is cached by param.kind
    // we didn't expect Azure service have more than 1 type of api-version, and certainly not more than 1 of each kind.
    if (param.kind === "query") {
      return (
        this._apiVersionParameter ||
        (this._apiVersionParameter = this.createApiVersionParameter(
          param.serializedName,
          ParameterLocation.Query,
        ))
      );
    } else if (param.kind === "path") {
      return (
        this._apiVersionParameterInPath ||
        (this._apiVersionParameterInPath = this.createApiVersionParameter(
          param.serializedName,
          ParameterLocation.Path,
        ))
      );
    } else {
      // param.kind === "header"
      return (
        this._apiVersionParameterInHeader ||
        (this._apiVersionParameterInHeader = this.createApiVersionParameter(
          param.serializedName,
          ParameterLocation.Header,
        ))
      );
    }
  }

  private isSubscriptionId(param: SdkPathParameter): boolean {
    return "subscriptionId".toLocaleLowerCase() === param.serializedName.toLocaleLowerCase();
  }

  private subscriptionIdParameter(parameter: SdkPathParameter): Parameter {
    if (!this._subscriptionParameter) {
      const description = parameter.doc;
      this._subscriptionParameter = createParameter(
        "subscriptionId",
        description ? description : "The ID of the target subscription.",
        this.stringSchema,
        {
          implementation: ImplementationLocation.Client,
          required: true,
          protocol: {
            http: createHttpParameter(ParameterLocation.Path),
          },
          language: {
            default: {
              serializedName: "subscriptionId",
            },
          },
        },
      );
    }
    return this._subscriptionParameter;
  }

  private _subscriptionParameter?: Parameter;

  private propagateSchemaUsage(schema: Schema): void {
    const processedSchemas = new Set<Schema>();

    const innerApplySchemaUsage = (schema: Schema, schemaUsage: SchemaUsage) => {
      this.trackSchemaUsage(schema, schemaUsage);
      innerPropagateSchemaUsage(schema, schemaUsage);
    };

    const innerPropagateSchemaUsage = (schema: Schema, schemaUsage: SchemaUsage) => {
      if (processedSchemas.has(schema)) {
        return;
      }

      processedSchemas.add(schema);
      if (schema.type === SchemaType.Object || schema.type === SchemaType.Group) {
        let skipPropergateProperties = false;
        if (
          this.isBranded() &&
          schema.language.default.crossLanguageDefinitionId === AZURE_CORE_FOUNDATIONS_ERROR_ID
        ) {
          // a temporary hack to avoid propergate usage for Azure.Core.Foundations.Error
          // the reason is that the InnerError within cannot be mapped to azure-core ResponseInnerError, as that class is not public
          // so generator had to generate the class, if used outside of Azure.Core.Foundations.Error (e.g., when a model extends Error)
          skipPropergateProperties = true;
        }

        if (schemaUsage.usage || schemaUsage.serializationFormats) {
          if (!skipPropergateProperties) {
            schema.properties?.forEach((p) => {
              if (p.readOnly && schemaUsage.usage?.includes(SchemaContext.Input)) {
                const schemaUsageWithoutInput = {
                  usage: schemaUsage.usage.filter((it) => it !== SchemaContext.Input),
                  serializationFormats: schemaUsage.serializationFormats,
                };
                innerApplySchemaUsage(p.schema, schemaUsageWithoutInput);
              } else {
                innerApplySchemaUsage(p.schema, schemaUsage);
              }
            });
          }
          if (schema.type === SchemaType.Object) {
            schema.parents?.all?.forEach((p) => innerApplySchemaUsage(p, schemaUsage));
            schema.parents?.immediate?.forEach((p) => innerApplySchemaUsage(p, schemaUsage));

            if (schema.discriminator) {
              // propagate access/usage to immediate children, if the schema is a discriminated model
              // if the schema is not a discriminated model, its children likely not valid for the mode/API
              schema.children?.immediate?.forEach((c) => innerApplySchemaUsage(c, schemaUsage));
              Object.values(schema.discriminator.all).forEach((c) =>
                innerApplySchemaUsage(c, schemaUsage),
              );
            }

            if (schema.discriminator?.property?.schema) {
              innerApplySchemaUsage(schema.discriminator?.property?.schema, schemaUsage);
            }
          }
        }
      } else if (schema.type === SchemaType.Dictionary) {
        compilerAssert(
          schema.elementType,
          "Dictionary element type must be resolved before propagating usage.",
        );
        innerApplySchemaUsage(schema.elementType, schemaUsage);
      } else if (schema.type === SchemaType.Array) {
        innerApplySchemaUsage(schema.elementType, schemaUsage);
      } else if (schema.type === SchemaType.Or) {
        schema.anyOf?.forEach((it) => innerApplySchemaUsage(it, schemaUsage));
      } else if (schema.type === SchemaType.Constant) {
        innerApplySchemaUsage(schema.valueType, schemaUsage);
      }
    };

    // Exclude context that not to be propagated
    const updatedSchemaUsage = (schema as SchemaUsage).usage?.filter(
      (it) =>
        it !== SchemaContext.Paged && it !== SchemaContext.PublicSpread && it !== SchemaContext.Sse,
    );
    const indexSpread = (schema as SchemaUsage).usage?.indexOf(SchemaContext.PublicSpread);
    if (
      updatedSchemaUsage &&
      indexSpread &&
      indexSpread >= 0 &&
      !(schema as SchemaUsage).usage?.includes(SchemaContext.Public)
    ) {
      // Propagate Public, if schema is PublicSpread
      updatedSchemaUsage.push(SchemaContext.Public);
    }
    const schemaUsage = {
      usage: updatedSchemaUsage,
      serializationFormats: (schema as SchemaUsage).serializationFormats?.filter(
        (it) => it !== KnownMediaType.Multipart,
      ),
    };
    // Propagate the usage of the initial schema itself
    innerPropagateSchemaUsage(schema, schemaUsage);
  }

  private trackSchemaUsage(schema: Schema, schemaUsage: SchemaUsage): void {
    if (
      schema.type === SchemaType.Object ||
      schema.type === SchemaType.Group ||
      schema.type === SchemaType.Choice ||
      schema.type === SchemaType.SealedChoice ||
      schema.type === SchemaType.Or ||
      schema.type === SchemaType.Constant
    ) {
      if (schemaUsage.usage) {
        pushDistinct((schema.usage = schema.usage || []), ...schemaUsage.usage);
      }
      if (schemaUsage.serializationFormats) {
        pushDistinct(
          (schema.serializationFormats = schema.serializationFormats || []),
          ...schemaUsage.serializationFormats,
        );
      }
    } else if (schema.type === SchemaType.Dictionary) {
      compilerAssert(
        schema.elementType,
        "Dictionary element type must be resolved before tracking usage.",
      );
      this.trackSchemaUsage(schema.elementType, schemaUsage);
    } else if (schema.type === SchemaType.Array) {
      this.trackSchemaUsage(schema.elementType, schemaUsage);
    }
  }

  private isArm(): boolean {
    return Boolean(this.codeModel.arm);
  }
  private isPropertyRequired(
    property: {
      optional: boolean;
    } & DecoratedType,
  ): boolean {
    const clientRequired = getClientOptions(property, "clientRequired") as boolean;
    if (clientRequired === false) {
      reportDiagnostic(this.program, {
        code: "client-required-false",
        target: (property as any).__raw ?? NoTarget,
      });
    }
    return clientRequired ?? !property.optional;
  }

  private getCollectionHeaderPrefix(
    header: SdkHeaderParameter | SdkServiceResponseHeader,
  ): string | undefined {
    const value = getClientOptions(header, "collectionHeaderPrefix");
    const type = getNonNullSdkType(header.type);
    return type.kind === "dict" && typeof value === "string" ? value : undefined;
  }
}
