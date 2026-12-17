import type {
  SdkBasicServiceMethod,
  SdkClientInitializationType,
  SdkClientType,
  SdkCredentialParameter,
  SdkCredentialType,
  SdkEndpointParameter,
  SdkEndpointType,
  SdkEnumType,
  SdkLroPagingServiceMethod,
  SdkLroServiceMethod,
  SdkMethodParameter,
  SdkPagingServiceMethod,
  SdkServiceMethod,
  SdkServiceOperation,
  SdkUnionType,
} from "@azure-tools/typespec-client-generator-core";
import {
  UsageFlags,
  getCrossLanguagePackageId,
  isAzureCoreModel,
} from "@azure-tools/typespec-client-generator-core";
import { ignoreDiagnostics } from "@typespec/compiler";
import {
  ReferredByOperationTypes,
  emitBasicHttpMethod,
  emitLroHttpMethod,
  emitLroPagingHttpMethod,
  emitPagingHttpMethod,
} from "./http.js";
import type { PythonSdkContext } from "./lib.js";
import {
  KnownTypes,
  emitEndpointType,
  emitServiceAudience,
  getSimpleTypeResult,
  getType,
} from "./types.js";
import { emitParamBase, getClientNamespace, getImplementation, getRootNamespace } from "./utils.js";

function emitBasicMethod<TServiceOperation extends SdkServiceOperation>(
  context: PythonSdkContext,
  rootClient: SdkClientType<TServiceOperation>,
  method: SdkBasicServiceMethod<TServiceOperation>,
  operationGroup: SdkClientType<TServiceOperation>,
  serviceApiVersions: string[],
): Record<string, any>[] {
  if (method.operation.kind !== "http")
    throw new Error("We only support HTTP operations right now");
  switch (method.operation.kind) {
    case "http":
      return emitBasicHttpMethod(
        context,
        rootClient,
        method,
        operationGroup.name,
        serviceApiVersions,
      );
    default:
      throw new Error("We only support HTTP operations right now");
  }
}

function emitLroMethod<TServiceOperation extends SdkServiceOperation>(
  context: PythonSdkContext,
  rootClient: SdkClientType<TServiceOperation>,
  method: SdkLroServiceMethod<TServiceOperation>,
  operationGroup: SdkClientType<TServiceOperation>,
  serviceApiVersions: string[],
): Record<string, any>[] {
  if (method.operation.kind !== "http")
    throw new Error("We only support HTTP operations right now");
  switch (method.operation.kind) {
    case "http":
      return emitLroHttpMethod(
        context,
        rootClient,
        method,
        operationGroup.name,
        serviceApiVersions,
      );
    default:
      throw new Error("We only support HTTP operations right now");
  }
}

function emitPagingMethod<TServiceOperation extends SdkServiceOperation>(
  context: PythonSdkContext,
  rootClient: SdkClientType<TServiceOperation>,
  method: SdkPagingServiceMethod<TServiceOperation>,
  operationGroup: SdkClientType<TServiceOperation>,
  serviceApiVersions: string[],
): Record<string, any>[] {
  if (method.operation.kind !== "http")
    throw new Error("We only support HTTP operations right now");
  switch (method.operation.kind) {
    case "http":
      return emitPagingHttpMethod(
        context,
        rootClient,
        method,
        operationGroup.name,
        serviceApiVersions,
      );
    default:
      throw new Error("We only support HTTP operations right now");
  }
}

function emitLroPagingMethod<TServiceOperation extends SdkServiceOperation>(
  context: PythonSdkContext,
  rootClient: SdkClientType<TServiceOperation>,
  method: SdkLroPagingServiceMethod<TServiceOperation>,
  operationGroup: SdkClientType<TServiceOperation>,
  serviceApiVersions: string[],
): Record<string, any>[] {
  if (method.operation.kind !== "http")
    throw new Error("We only support HTTP operations right now");
  switch (method.operation.kind) {
    case "http":
      return emitLroPagingHttpMethod(
        context,
        rootClient,
        method,
        operationGroup.name,
        serviceApiVersions,
      );
    default:
      throw new Error("We only support HTTP operations right now");
  }
}

function emitMethodParameter(
  context: PythonSdkContext,
  parameter: SdkEndpointParameter | SdkCredentialParameter | SdkMethodParameter,
  serviceApiVersions: string[] = [],
  collapseOAuthCredentials = false,
): Record<string, any>[] {
  if (parameter.kind === "endpoint") {
    if (parameter.type.kind === "union") {
      for (const endpointVal of parameter.type.variantTypes) {
        return emitEndpointType(context, endpointVal as SdkEndpointType, serviceApiVersions);
      }
    } else {
      return emitEndpointType(context, parameter.type, serviceApiVersions);
    }
  }
  let optional = parameter.optional;
  // filter out credential that python does not support for now
  if (parameter.kind === "credential") {
    const filteredCredentialType = [];
    const originalCredentialType =
      parameter.type.kind === "union" ? parameter.type.variantTypes : [parameter.type];
    let hasOAuth = false;
    for (const credentialType of originalCredentialType) {
      if (
        credentialType.scheme.type === "oauth2" ||
        credentialType.scheme.type === "http" ||
        (credentialType.scheme.type === "apiKey" && credentialType.scheme.in === "header")
      ) {
        if (credentialType.scheme.type === "oauth2") {
          // Azure's bearer policy uses the selected scopes, irrespective of how many
          // OAuth schemes contribute to the native client credential type.
          if (collapseOAuthCredentials && hasOAuth) continue;
          hasOAuth = true;
        }
        filteredCredentialType.push(credentialType);
      } else if (credentialType.scheme.type === "noAuth") {
        optional = true;
      }
    }
    if (filteredCredentialType.length === 0) {
      return [];
    } else if (filteredCredentialType.length === 1) {
      if (collapseOAuthCredentials) {
        parameter = { ...parameter, type: filteredCredentialType[0] };
      } else {
        parameter.type = filteredCredentialType[0];
      }
    } else if (!collapseOAuthCredentials) {
      (parameter.type as SdkUnionType<SdkCredentialType>).variantTypes = filteredCredentialType;
    } else {
      parameter = {
        ...parameter,
        type: {
          ...(parameter.type as SdkUnionType<SdkCredentialType>),
          variantTypes: filteredCredentialType,
        },
      };
    }
  }
  const base = {
    ...emitParamBase(context, parameter, undefined, serviceApiVersions),
    implementation: getImplementation(context, parameter),
    clientDefaultValue: parameter.clientDefaultValue,
    location: parameter.kind,
    optional,
  };
  if (parameter.isApiVersionParam) {
    return [
      {
        ...base,
        location: "query",
        wireName: "api-version",
        in_docstring: false,
      },
    ];
  }
  return [base];
}

function emitMethod<TServiceOperation extends SdkServiceOperation>(
  context: PythonSdkContext,
  rootClient: SdkClientType<TServiceOperation>,
  operationGroup: SdkClientType<TServiceOperation>,
  method: SdkServiceMethod<TServiceOperation>,
  serviceApiVersions: string[],
): Record<string, any>[] {
  switch (method.kind) {
    case "basic":
      return emitBasicMethod(context, rootClient, method, operationGroup, serviceApiVersions);
    case "lro":
      return emitLroMethod(context, rootClient, method, operationGroup, serviceApiVersions);
    case "paging":
      return emitPagingMethod(context, rootClient, method, operationGroup, serviceApiVersions);
    default:
      return emitLroPagingMethod(context, rootClient, method, operationGroup, serviceApiVersions);
  }
}

// TCGC does not supply apiVersions information for each type that could facilitate versioning at the service level,
// therefore, it is necessary to provide it incrementally so that the `getAddedOn` function can use.
function emitOperationGroups<TServiceOperation extends SdkServiceOperation>(
  context: PythonSdkContext,
  client: SdkClientType<TServiceOperation>,
  rootClient: SdkClientType<TServiceOperation>,
  prefix: string,
  serviceApiVersions: string[],
): Record<string, any>[] | undefined {
  const operationGroups: Record<string, any>[] = [];

  for (const operationGroup of client.children ?? []) {
    const name = `${prefix}${operationGroup.name}`;
    const operationGroupWithPrefixedName = {
      ...operationGroup,
      name,
    } as SdkClientType<TServiceOperation>;
    let operations: Record<string, any>[] = [];
    const apiVersions =
      serviceApiVersions.length > 0 ? serviceApiVersions : operationGroup.apiVersions;
    for (const method of operationGroup.methods) {
      operations = operations.concat(
        emitMethod(context, rootClient, operationGroupWithPrefixedName, method, apiVersions),
      );
    }
    operationGroups.push({
      name: name,
      className: name,
      propertyName: operationGroup.name,
      operations: operations,
      operationGroups: emitOperationGroups(context, operationGroup, rootClient, name, apiVersions),
      clientNamespace: getClientNamespace(context, operationGroup.namespace),
    });
  }

  // root client should deal with mixin operation group
  if (prefix === "") {
    const mixinGroup = { ...client, name: "" } as SdkClientType<TServiceOperation>;
    let operations: Record<string, any>[] = [];
    for (const method of client.methods) {
      operations = operations.concat(
        emitMethod(context, rootClient, mixinGroup, method, serviceApiVersions),
      );
    }
    if (operations.length > 0) {
      operationGroups.push({
        name: "",
        className: "",
        propertyName: "",
        operations: operations,
        clientNamespace: getClientNamespace(context, client.namespace),
      });
    }
  }

  // operation has same clientNamespace as the operation group
  for (const og of operationGroups) {
    for (const op of og.operations) {
      op.clientNamespace = og.clientNamespace;
    }
  }

  return operationGroups.length > 0 ? operationGroups : undefined;
}

function emitClient<TServiceOperation extends SdkServiceOperation>(
  context: PythonSdkContext,
  client: SdkClientType<TServiceOperation>,
): Record<string, any> {
  if (client.clientInitialization) {
    context.__endpointPathParameters = [];
  }

  // get all init parameters including children clients
  const initParameters: (SdkEndpointParameter | SdkCredentialParameter | SdkMethodParameter)[] = [];
  const paramNames = new Set<string>();
  const serviceApiVersions = client.apiVersions;
  function collectParameters(client: SdkClientType<TServiceOperation>) {
    if (client.clientInitialization?.parameters) {
      for (const param of client.clientInitialization.parameters) {
        if (param.isApiVersionParam && serviceApiVersions.length === 0) {
          // for multi-service client with different api-versions, skip adding api-version param here
          continue;
        } else if (!paramNames.has(param.name)) {
          initParameters.push(param);
          paramNames.add(param.name);
        }
      }
    }
    for (const child of client.children ?? []) {
      collectParameters(child);
    }
  }
  collectParameters(client);

  const catalog = client.clientInitialization?.serviceConfigurations;
  const options = context.emitContext.options;
  const azureFlavor = "flavor" in options && options.flavor === "azure";
  const useServiceConfigurations = !context.arm && catalog && catalog.configurations.length >= 2;
  const parameters = initParameters.flatMap((parameter) =>
    useServiceConfigurations && parameter.kind === "endpoint"
      ? []
      : emitMethodParameter(
          context,
          parameter,
          client.apiVersions,
          Boolean(useServiceConfigurations && azureFlavor),
        ),
  );
  const serviceConfigurations = useServiceConfigurations
    ? emitServiceConfigurations(context, catalog, parameters, client.apiVersions)
    : undefined;

  const endpointParameter = initParameters.find((x) => x.kind === "endpoint") as
    SdkEndpointParameter | undefined;
  const operationGroups = emitOperationGroups(context, client, client, "", client.apiVersions);
  let url: string | undefined;
  if (endpointParameter?.type.kind === "union") {
    url = (endpointParameter.type.variantTypes[0] as SdkEndpointType).serverUrl;
  } else {
    url = endpointParameter?.type.serverUrl;
  }
  return {
    name: client.name.endsWith("Client") ? client.name : `${client.name}Client`,
    description: (client.summary ? client.summary : client.doc) ?? "",
    parameters,
    operationGroups,
    url,
    apiVersions: client.apiVersions,
    arm: context.arm,
    clientNamespace: getClientNamespace(context, client.namespace),
    ...(serviceConfigurations && { serviceConfigurations }),
  };
}

// Older supported TCGC versions provide the catalog but not its optional audience enum.
type ServiceConfigurationCatalog = NonNullable<
  SdkClientInitializationType["serviceConfigurations"]
> & {
  audience?: SdkEnumType;
};

function emitServiceConfigurations(
  context: PythonSdkContext,
  catalog: ServiceConfigurationCatalog,
  parameters: Record<string, any>[],
  apiVersions: string[],
) {
  const mergedParameters = new Map<string, Record<string, any>>();
  function addParameter(
    name: string,
    type: Record<string, any>,
    description: string,
    required = false,
    isExactName = false,
  ) {
    const existing = mergedParameters.get(name);
    if (existing) {
      if (existing.type !== type) {
        const types = existing.type.type === "combined" ? existing.type.types : [existing.type];
        existing.type = getSimpleTypeResult(context, {
          type: "combined",
          types: [...new Set([...types, type])],
        });
      }
      if (required) {
        existing.optional = false;
        existing.location = "other";
      }
      return existing;
    }
    const parameter = {
      clientName: name,
      type,
      description,
      isExactName,
      implementation: "Client",
      location: required ? "other" : "keyword",
      optional: !required,
      serviceConfigurationParameter: true,
    };
    mergedParameters.set(name, parameter);
    return parameter;
  }

  const callerSuppliedEndpoint = catalog.configurations.every(
    ({ endpoint }) =>
      endpoint.serverUrl === "{endpoint}" &&
      endpoint.templateArguments.length === 1 &&
      !endpoint.templateArguments[0].optional &&
      endpoint.templateArguments[0].clientDefaultValue == null,
  );
  const endpointOverride = addParameter(
    "endpoint",
    KnownTypes.string,
    "The service endpoint URL.",
    callerSuppliedEndpoint,
  );
  const reservedNames = new Set([
    "endpoint",
    "service_configuration",
    "audience",
    "authentication_policy",
    "credential_scopes",
    "kwargs",
    "self",
    "_endpoint",
    "_configuration_scopes",
    ...parameters.map((parameter) => parameter.clientName),
  ]);
  const argumentNames = new Map<string, string>();
  function getEndpointArgumentName(name: string) {
    let chosen = argumentNames.get(name);
    if (!chosen) {
      chosen = name;
      while (reservedNames.has(chosen)) chosen += "_";
      reservedNames.add(chosen);
      argumentNames.set(name, chosen);
    }
    return chosen;
  }
  const configurations = catalog.configurations.map(({ name, endpoint, authentication }) => {
    const endpointParameters = endpoint.templateArguments.map((argument) => {
      const base = emitParamBase(context, argument, undefined, apiVersions);
      const required = !argument.optional && argument.clientDefaultValue == null;
      const wireName = argument.__raw?.name ?? argument.serializedName;
      const parameter =
        endpoint.serverUrl === "{endpoint}" && wireName === "endpoint"
          ? endpointOverride
          : addParameter(
              getEndpointArgumentName(base.clientName),
              base.type,
              base.description,
              required && name === catalog.defaultConfiguration,
              base.isExactName,
            );
      return { wireName, parameter, required, defaultValue: argument.clientDefaultValue };
    });
    const oauth = authentication.options
      .flatMap((option) => option.schemes)
      .filter((scheme) => scheme.type === "oauth2");
    const scopes = oauth.length
      ? [
          ...new Set(
            oauth.flatMap((scheme) =>
              scheme.flows.flatMap((flow) => flow.scopes.map((scope) => scope.value)),
            ),
          ),
        ]
      : undefined;
    return {
      name,
      endpoint: endpoint.serverUrl,
      parameters: endpointParameters,
      ...(scopes && { scopes }),
    };
  });
  addParameter(
    "service_configuration",
    getSimpleTypeResult(context, {
      type: "combined",
      types: configurations.map(({ name }) => ({
        type: "constant",
        value: name,
        valueType: KnownTypes.string,
      })),
    }),
    `The service configuration to select. Defaults to ${catalog.defaultConfiguration}.`,
  );
  const audience =
    parameters.some((parameter) => parameter.location === "credential") &&
    configurations.some((configuration) => configuration.scopes !== undefined)
      ? addParameter(
          "audience",
          catalog.audience ? emitServiceAudience(context, catalog.audience) : KnownTypes.string,
          "The OAuth audience URL. Overrides the scope of the selected service configuration.",
        )
      : undefined;
  parameters.unshift(...mergedParameters.values());
  return {
    defaultConfiguration: catalog.defaultConfiguration,
    configurations,
    ...(callerSuppliedEndpoint && { callerSuppliedEndpoint }),
    ...(audience && catalog.audience && { audience: audience.type }),
  };
}

function onlyUsedByPolling(usage: UsageFlags): boolean {
  return (
    ((usage & UsageFlags.LroInitial) > 0 ||
      (usage & UsageFlags.LroFinalEnvelope) > 0 ||
      (usage & UsageFlags.LroPolling) > 0) &&
    (usage & UsageFlags.Input) === 0 &&
    (usage & UsageFlags.Output) === 0
  );
}

export function emitCodeModel(sdkContext: PythonSdkContext) {
  // Get types
  const sdkPackage = sdkContext.sdkPackage;
  const codeModel: Record<string, any> = {
    namespace: getRootNamespace(sdkContext),
    clients: [],
  };
  if (sdkPackage.licenseInfo) {
    codeModel["licenseInfo"] = sdkPackage.licenseInfo;
  }
  for (const client of sdkPackage.clients) {
    codeModel["clients"].push(emitClient(sdkContext, client));
  }
  // loop through models and enums since there may be some orphaned models needs to be generated
  for (const model of sdkPackage.models) {
    // filter out spread models
    if (
      model.name === "" ||
      ((model.usage & UsageFlags.Spread) > 0 &&
        (model.usage & UsageFlags.Input) === 0 &&
        (model.usage & UsageFlags.Output) === 0)
    ) {
      continue;
    }
    // filter out models only used for polling and or envelope result
    if (onlyUsedByPolling(model.usage)) {
      continue;
    }
    // filter out specific models not used in python, e.g., pageable models
    if (sdkContext.__disableGenerationMap.has(model)) {
      continue;
    }
    // filter out core models
    if (isAzureCoreModel(model)) {
      continue;
    }
    getType(sdkContext, model);
  }
  for (const sdkEnum of sdkPackage.enums) {
    // filter out api version enum since python do not generate it
    if (sdkEnum.usage === UsageFlags.ApiVersionEnum) {
      continue;
    }
    if (onlyUsedByPolling(sdkEnum.usage)) {
      continue;
    }
    // filter out core enums
    if (isAzureCoreModel(sdkEnum)) {
      continue;
    }
    getType(sdkContext, sdkEnum);
  }

  // clear usage when a model is only used by paging
  for (const type of sdkContext.__typesMap.values()) {
    if (
      type["type"] === "model" &&
      type["referredByOperationType"] === ReferredByOperationTypes.PagingOnly &&
      (type["usage"] & UsageFlags.Input) === 0
    ) {
      type["usage"] = UsageFlags.None;
    }
  }

  codeModel["types"] = [
    ...sdkContext.__typesMap.values(),
    ...Object.values(KnownTypes),
    ...sdkContext.__simpleTypesMap.values(),
  ];
  codeModel["crossLanguagePackageId"] = ignoreDiagnostics(getCrossLanguagePackageId(sdkContext));
  codeModel["crossLanguageVersion"] = sdkContext.sdkPackage.crossLanguageVersion;
  if ((sdkContext.emitContext.options as any).flavor === "azure") {
    const metadata = { ...sdkPackage.metadata } as any;
    if (metadata.apiVersions) {
      metadata.apiVersions = Object.fromEntries(metadata.apiVersions);
    }
    codeModel["metadata"] = metadata;
  }
  return codeModel;
}
