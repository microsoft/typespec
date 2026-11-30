import type {
  SdkArrayType,
  SdkBuiltInType,
  SdkConstantType,
  SdkCredentialType,
  SdkDateTimeType,
  SdkDictionaryType,
  SdkDurationType,
  SdkEndpointType,
  SdkEnumType,
  SdkEnumValueType,
  SdkModelPropertyType,
  SdkModelType,
  SdkType,
  SdkUnionType,
} from "@azure-tools/typespec-client-generator-core";
import { isHttpMetadata, UsageFlags } from "@azure-tools/typespec-client-generator-core";
import type { Type } from "@typespec/compiler";
import { getDiscriminator, getEncode, NoTarget } from "@typespec/compiler";
import { isEvents } from "@typespec/events";
import type { HttpAuth } from "@typespec/http";
import { Visibility } from "@typespec/http";
import { dump } from "js-yaml";
import type { PythonSdkContext } from "./lib.js";
import { reportDiagnostic } from "./lib.js";
import {
  camelToSnakeCase,
  emitParamBase,
  getAddedOn,
  getClientName,
  getClientNamespace,
  getImplementation,
} from "./utils.js";

export interface CredentialType {
  kind: "Credential";
  scheme: HttpAuth;
}

export interface CredentialTypeUnion {
  kind: "CredentialTypeUnion";
  types: CredentialType[];
}

interface MultiPartFileType {
  kind: "multipartfile";
  type: SdkType;
}

function isEmptyModel(type: SdkType): boolean {
  // object, {} will be treated as empty model, user defined empty model will not
  return (
    type.kind === "model" &&
    type.properties.length === 0 &&
    !type.baseModel &&
    !type.discriminatedSubtypes &&
    !type.discriminatorValue &&
    (type.isGeneratedName || type.name === "object")
  );
}

export function getSimpleTypeResult(
  context: PythonSdkContext,
  result: Record<string, any>,
): Record<string, any> {
  const key = dump(result, { sortKeys: true });
  const value = context.__simpleTypesMap.get(key);
  if (value) {
    result = value;
  } else {
    context.__simpleTypesMap.set(key, result);
  }
  return result;
}

export function getType(
  context: PythonSdkContext,
  type: CredentialType | CredentialTypeUnion | Type | SdkType | MultiPartFileType,
): Record<string, any> {
  switch (type.kind) {
    case "model":
      return emitModel(context, type);
    case "union":
      return emitUnion(context, type);
    case "enum":
      return emitEnum(context, type);
    case "constant":
      return emitConstant(context, type)!;
    case "array":
    case "dict":
      return emitArrayOrDict(context, type)!;
    case "utcDateTime":
    case "offsetDateTime":
    case "duration":
      return emitDurationOrDateType(context, type);
    case "enumvalue":
      return emitEnumMember(context, type, emitEnum(context, type.enumType));
    case "credential":
      return emitCredential(context, type);
    case "bytes":
    case "boolean":
    case "plainDate":
    case "plainTime":
    case "numeric":
    case "integer":
    case "safeint":
    case "int8":
    case "uint8":
    case "int16":
    case "uint16":
    case "int32":
    case "uint32":
    case "int64":
    case "uint64":
    case "float":
    case "float32":
    case "float64":
    case "decimal":
    case "decimal128":
    case "string":
    case "url":
      return emitBuiltInType(context, type);
    case "unknown":
      return KnownTypes.any;
    case "nullable":
      return getType(context, type.type);
    case "multipartfile":
      return emitMultiPartFile(context, type);
    default:
      throw Error(`Not supported ${type.kind}`);
  }
}

function emitMultiPartFile(
  context: PythonSdkContext,
  type: MultiPartFileType,
): Record<string, any> {
  if (type.type.kind === "array") {
    return getSimpleTypeResult(context, {
      type: "list",
      elementType: getType(context, createMultiPartFileType(type.type.valueType)),
    });
  }
  return getSimpleTypeResult(context, {
    type: type.kind,
    description: type.type.summary ? type.type.summary : type.type.doc,
  });
}

function emitCredential(
  context: PythonSdkContext,
  credential: SdkCredentialType,
): Record<string, any> {
  let credential_type: Record<string, any> = {};
  const scheme = credential.scheme;
  if (scheme.type === "oauth2") {
    credential_type = {
      type: "OAuth2",
      policy: {
        type: "BearerTokenCredentialPolicy",
        credentialScopes: [],
        flows: (context.emitContext.options as any).flavor === "azure" ? [] : scheme.flows,
      },
    };
    for (const flow of scheme.flows) {
      for (const scope of flow.scopes) {
        credential_type.policy.credentialScopes.push(scope.value);
      }
      credential_type.policy.credentialScopes.push();
    }
  } else if (scheme.type === "apiKey") {
    credential_type = {
      type: "Key",
      policy: {
        type: "KeyCredentialPolicy",
        key: scheme.name,
      },
    };
  } else if (scheme.type === "http") {
    credential_type = {
      type: "Key",
      policy: {
        type: "KeyCredentialPolicy",
        key: "Authorization",
        scheme: scheme.scheme[0].toUpperCase() + scheme.scheme.slice(1),
      },
    };
  }
  return getSimpleTypeResult(context, credential_type);
}

function visibilityMapping(visibility?: Visibility[]): string[] | undefined {
  if (visibility === undefined) {
    return undefined;
  }
  const result = [];
  for (const v of visibility) {
    if (v === Visibility.Read) {
      result.push("read");
    } else if (v === Visibility.Create) {
      result.push("create");
    } else if (v === Visibility.Update) {
      result.push("update");
    } else if (v === Visibility.Delete) {
      result.push("delete");
    } else if (v === Visibility.Query) {
      result.push("query");
    }
  }
  return result;
}

function createMultiPartFileType(type: SdkType): MultiPartFileType {
  return { kind: "multipartfile", type };
}

function addDisableGenerationMap(context: PythonSdkContext, type: SdkType): void {
  if (context.__disableGenerationMap.has(type)) return;

  context.__disableGenerationMap.add(type);
  if (type.kind === "model" && type.baseModel) {
    addDisableGenerationMap(context, type.baseModel);
  } else if (type.kind === "array") {
    addDisableGenerationMap(context, type.valueType);
  }
}

function emitProperty(
  context: PythonSdkContext,
  property: SdkModelPropertyType,
): Record<string, any> {
  const isMultipartFileInput = property.serializationOptions?.multipart?.isFilePart;
  let sourceType: SdkType | MultiPartFileType = property.type;
  if (isMultipartFileInput) {
    sourceType = createMultiPartFileType(property.type);
    // Python convert all the type of file part to FileType so clear these models' usage so that they won't be generated
    addDisableGenerationMap(context, property.type);
  }
  const isNullable = !isMultipartFileInput && sourceType.kind === "nullable";
  const booleanEncode =
    property.type.kind === "boolean" && property.__raw
      ? getEncode(context.program, property.__raw)
      : undefined;
  return {
    clientName: getClientName(property),
    isExactName: property.isExactName,
    wireName:
      (property.serializationOptions?.multipart
        ? property.serializationOptions?.multipart?.name
        : property.serializationOptions?.json?.name) ?? property.name,
    type: getType(context, sourceType),
    optional: property.optional,
    nullable: isNullable,
    description: property.summary ? property.summary : property.doc,
    addedOn: getAddedOn(context, property),
    apiVersions: property.apiVersions,
    visibility: visibilityMapping(property.visibility),
    isDiscriminator: property.discriminator,
    flatten: property.flatten,
    isMultipartFileInput: isMultipartFileInput,
    xmlMetadata: getXmlMetadata(property),
    encode: property.encode ?? (booleanEncode?.type.name === "string" ? "str" : undefined),
    clientDefaultValue: property.clientDefaultValue,
  };
}

function emitModel(context: PythonSdkContext, type: SdkModelType): Record<string, any> {
  if (isEmptyModel(type)) {
    return KnownTypes.any;
  }
  if (context.__typesMap.has(type)) {
    return context.__typesMap.get(type)!;
  }
  if (type.crossLanguageDefinitionId === "Azure.Core.Foundations.Error") {
    return {
      type: "sdkcore",
      name: "ODataV4Format",
      submodule: "exceptions",
    };
  }
  if (type.crossLanguageDefinitionId === "Azure.Core.Foundations.ErrorResponse") {
    return {
      type: "sdkcore",
      name: "HttpResponseError",
      submodule: "exceptions",
    };
  }
  if (type.external) {
    return getSimpleTypeResult(context, {
      type: "external",
      externalTypeInfo: type.external,
    });
  }
  const isDiscriminatedUnionBase = [...(context.__discriminatedUnionModels?.values() ?? [])].some(
    (base) => base === type.__raw,
  );
  const parents: Record<string, any>[] = [];
  const newValue = {
    type: type.kind,
    name: type.name,
    description: type.summary ? type.summary : type.doc,
    parents: parents,
    discriminatorValue: type.discriminatorValue,
    discriminatedSubtypes: {} as Record<string, Record<string, any>>,
    properties: new Array<Record<string, any>>(),
    snakeCaseName: camelToSnakeCase(type.name),
    base: "dpg",
    internal: type.access === "internal",
    crossLanguageDefinitionId: type.crossLanguageDefinitionId,
    usage: type.usage,
    isXml: type.usage & UsageFlags.Xml ? true : false,
    xmlMetadata: getXmlMetadata(type),
    clientNamespace: getClientNamespace(context, type.namespace),
    ...(isDiscriminatedUnionBase ? { isDiscriminatedUnionBase: true } : {}),
  };

  context.__typesMap.set(type, newValue);
  newValue.parents = type.baseModel ? [getType(context, type.baseModel)] : newValue.parents;
  for (const property of type.properties.values()) {
    if (property.kind === "property" && !isHttpMetadata(context, property)) {
      newValue.properties.push(emitProperty(context, property));
      // type for base discriminator returned by TCGC changes from constant to string while
      // autorest treat all discriminator as constant type, so we need to change to constant type here
      if (type.discriminatedSubtypes && property.discriminator) {
        newValue.properties[newValue.properties.length - 1].isPolymorphic = true;
        if (property.type.kind === "string") {
          newValue.properties[newValue.properties.length - 1].type = getConstantType(context, null);
        }
      }
    }
  }
  if (type.discriminatedSubtypes) {
    for (const key in type.discriminatedSubtypes) {
      const subtype = getType(context, type.discriminatedSubtypes[key]);
      if (isDiscriminatedUnionBase) {
        subtype.isDiscriminatedUnionVariant = true;
      }
      newValue.discriminatedSubtypes[key] = subtype;
    }
  }
  return newValue;
}

function getConstantFromEnumValueType(
  context: PythonSdkContext,
  type: SdkEnumValueType,
): Record<string, any> {
  return getSimpleTypeResult(context, {
    type: "constant",
    value: type.value,
    valueType: emitBuiltInType(context, type.valueType),
  });
}

function emitEnum(context: PythonSdkContext, type: SdkEnumType): Record<string, any> {
  if (context.__typesMap.has(type)) {
    return context.__typesMap.get(type)!;
  }
  if (type.isGeneratedName) {
    const types = [];
    for (const value of type.values) {
      types.push(getConstantFromEnumValueType(context, value));
    }
    if (!type.isFixed) {
      types.push(emitBuiltInType(context, type.valueType));
    }

    const newValue = {
      description: "",
      internal: true,
      type: "combined",
      types,
      xmlMetadata: {},
    };
    context.__typesMap.set(type, newValue);
    return newValue;
  }
  const values: Record<string, any>[] = [];
  const name = type.name;
  const newValue = {
    name: name,
    snakeCaseName: camelToSnakeCase(name),
    description: (type.summary ? type.summary : type.doc) ?? `Type of ${name}`,
    internal: type.access === "internal",
    type: type.kind,
    valueType: emitBuiltInType(context, type.valueType),
    values,
    xmlMetadata: {},
    crossLanguageDefinitionId: type.crossLanguageDefinitionId,
    clientNamespace: getClientNamespace(context, type.namespace),
  };
  for (const value of type.values) {
    newValue.values.push(emitEnumMember(context, value, newValue));
  }
  context.__typesMap.set(type, newValue);
  return newValue;
}

function enumName(name: string): string {
  return camelToSnakeCase(name).toUpperCase();
}

function emitEnumMember(
  context: PythonSdkContext,
  type: SdkEnumValueType,
  enumType: Record<string, any>,
): Record<string, any> {
  if (context.__typesMap.has(type)) {
    return context.__typesMap.get(type)!;
  }
  // python don't generate enum created by TCGC, so we shall not generate type for enum member of the enum, either.
  if (type.enumType.isGeneratedName) {
    return getConstantFromEnumValueType(context, type);
  }

  const result = {
    name: type.isExactName ? type.name : enumName(type.name),
    isExactName: type.isExactName,
    value: type.value,
    description: type.summary ? type.summary : type.doc,
    enumType,
    type: type.kind,
    valueType: enumType["valueType"],
  };
  context.__typesMap.set(type, result);
  return result;
}

function emitDurationOrDateType(
  context: PythonSdkContext,
  type: SdkDurationType | SdkDateTimeType,
): Record<string, any> {
  return getSimpleTypeResult(context, {
    ...emitBuiltInType(context, type),
    wireType: emitBuiltInType(context, type.wireType),
  });
}

function emitArrayOrDict(
  context: PythonSdkContext,
  type: SdkArrayType | SdkDictionaryType,
): Record<string, any> {
  const kind = type.kind === "array" ? "list" : type.kind;
  return getSimpleTypeResult(context, {
    type: kind,
    elementType: getType(context, type.valueType),
  });
}

function emitConstant(context: PythonSdkContext, type: SdkConstantType) {
  return getSimpleTypeResult(context, {
    type: type.kind,
    value: type.value,
    valueType: emitBuiltInType(context, type.valueType),
  });
}

const sdkScalarKindToPythonKind: Record<string, string> = {
  numeric: "float",
  integer: "integer",
  safeint: "integer",
  int8: "integer",
  uint8: "integer",
  int16: "integer",
  uint16: "integer",
  int32: "integer",
  uint32: "integer",
  int64: "integer",
  uint64: "integer",
  float: "float",
  float32: "float",
  float64: "float",
  decimal: "decimal",
  decimal128: "decimal",
  string: "string",
  password: "string",
  guid: "string",
  url: "string",
  uri: "string",
  uuid: "string",
  etag: "string",
  armId: "string",
  ipAddress: "string",
  azureLocation: "string",
};

const supportedPythonEncodings = new Map<string, ReadonlySet<string>>([
  ["boolean", new Set(["string"])],
  ["integer", new Set(["string"])],
  ["bytes", new Set(["bytes", "base64", "base64url"])],
]);

function emitBuiltInType(
  context: PythonSdkContext,
  type: SdkBuiltInType | SdkDurationType | SdkDateTimeType,
): Record<string, any> {
  const pythonType = sdkScalarKindToPythonKind[type.kind] || type.kind;
  if (type.encode) {
    if (type.kind === "duration") {
      if (type.encode === "ISO8601") {
        return getSimpleTypeResult(context, {
          type: type.kind,
          encode: type.encode,
        });
      }
      if (type.encode === "seconds" || type.encode === "milliseconds") {
        return getSimpleTypeResult(context, {
          type: type.kind,
          encode: type.encode,
          wireType: getType(context, type.wireType),
        });
      }
    }
    if (type.kind === "utcDateTime" || type.kind === "offsetDateTime") {
      if (type.encode === "unixTimestamp") {
        return getSimpleTypeResult(context, {
          type: "unixtime",
          encode: type.encode,
        });
      }
      if (type.encode === "rfc3339" || type.encode === "rfc7231") {
        return getSimpleTypeResult(context, {
          type: type.kind,
          encode: type.encode,
        });
      }
    }

    if (supportedPythonEncodings.get(pythonType)?.has(type.encode)) {
      return getSimpleTypeResult(context, {
        type: pythonType,
        encode: type.encode,
      });
    }

    // Python cannot apply unknown/custom encodings, so expose the wire type instead of silently ignoring the encoding.
    if ("wireType" in type && type.wireType !== undefined) {
      return getSimpleTypeResult(context, {
        type: sdkScalarKindToPythonKind[type.wireType.kind] || type.wireType.kind,
        encode: type.encode,
      });
    }
  }

  return getSimpleTypeResult(context, {
    type: pythonType,
    encode: type.encode,
  });
}

function emitUnion(context: PythonSdkContext, type: SdkUnionType): Record<string, any> {
  const discriminatedModel = emitConstrainedDiscriminatedUnion(context, type);
  if (discriminatedModel) {
    return discriminatedModel;
  }
  return getSimpleTypeResult(context, {
    name: type.isGeneratedName ? undefined : type.name,
    snakeCaseName: type.isGeneratedName ? undefined : camelToSnakeCase(type.name),
    description: type.isGeneratedName ? "" : `Type of ${type.name}`,
    internal: true,
    type: "combined",
    types: type.variantTypes.map((x) => getType(context, x)),
    xmlMetadata: {},
    clientNamespace: getClientNamespace(context, type.namespace),
  });
}

function emitConstrainedDiscriminatedUnion(
  context: PythonSdkContext,
  type: SdkUnionType,
): Record<string, any> | undefined {
  const cachedRoot = context.__discriminatedUnionRoots.get(type);
  if (cachedRoot) {
    return cachedRoot;
  }

  const base = type.baseType;
  const discriminator = type.discriminatedOptions;
  if (
    !base ||
    base.kind !== "model" ||
    discriminator?.envelope !== "none" ||
    type.__raw?.kind !== "Union" ||
    isEvents(context.program, type.__raw)
  ) {
    return undefined;
  }

  const variants = getConstrainedUnionVariants(type);
  if (!variants) {
    return undefined;
  }

  const fail = (reason: string): undefined => reportUnionModelConflict(context, type, reason);
  const propertyName = discriminator.discriminatorPropertyName;
  if (
    base.external ||
    variants.some(([, variant]) => variant.external || variant === base) ||
    new Set(variants.map(([, variant]) => variant)).size !== variants.length
  ) {
    return fail("the base and variants must be distinct, generated models");
  }
  for (const model of [base, ...variants.map(([, variant]) => variant)]) {
    let foundProperty = false;
    for (let current: SdkModelType | undefined = model; current; current = current.baseModel) {
      if (current.__raw && getDiscriminator(context.program, current.__raw)) {
        return fail(`model '${current.name}' already uses @discriminator`);
      }
      const property = !foundProperty
        ? current.properties.find((item) => (item.__raw?.name ?? item.name) === propertyName)
        : undefined;
      if (property !== undefined) {
        if (
          (property.serializationOptions?.json?.name ?? property.__raw?.name ?? property.name) !==
          propertyName
        ) {
          return fail(`the discriminator property '${propertyName}' has a different encoded name`);
        }
        foundProperty = true;
      }
    }
  }
  for (const [otherUnion, otherBase] of context.__discriminatedUnionBases) {
    if (
      otherUnion !== type &&
      otherBase !== base &&
      variants.some(([, variant]) => [...otherUnion.variants.values()].includes(variant))
    ) {
      return fail("a variant is already used by a discriminated union with another base");
    }
  }

  // TCGC leaves structurally assignable variants as a union; represent only the
  // discriminated form as a polymorphic model for the Python generator.
  context.__discriminatedUnionBases.set(type, base);
  const unionRoot: Record<string, any> = {};
  context.__discriminatedUnionRoots.set(type, unionRoot);
  const root = getType(context, base);
  Object.assign(unionRoot, root);
  for (const [, variant] of variants) {
    getType(context, variant);
  }
  return unionRoot;
}

function getConstrainedUnionVariants(type: SdkUnionType): [string, SdkModelType][] | undefined {
  const variants: [string, SdkModelType][] = [];
  for (const [tag, variant] of type.variants) {
    if (typeof tag !== "string" || variant.kind !== "model") {
      return undefined;
    }
    variants.push([tag, variant]);
  }
  return variants.length > 0 ? variants : undefined;
}

function reportUnionModelConflict(
  context: PythonSdkContext,
  type: SdkUnionType,
  reason: string,
): undefined {
  context.__discriminatedUnionBases.delete(type);
  context.__discriminatedUnionRoots.delete(type);
  context.__discriminatedUnionConversionFailed = true;
  if (!context.__discriminatedUnionConflicts.has(type)) {
    context.__discriminatedUnionConflicts.add(type);
    reportDiagnostic(context.program, {
      code: "discriminated-union-model-conflict",
      target: type.__raw ?? NoTarget,
      format: { unionName: type.name, reason },
    });
  }
  return undefined;
}

export function finalizeDiscriminatedUnions(
  context: PythonSdkContext,
  clients: Record<string, any>[],
): void {
  const models = [...context.__typesMap.values()].filter((item) => item.type === "model");
  const modelSet = new Set(models);
  const unionRoots = new Set(context.__discriminatedUnionRoots.values());
  const directlyUsed = new Set<Record<string, any>>();
  const visited = new Set<object>();
  const visit = (value: unknown): void => {
    if (!value || typeof value !== "object" || visited.has(value)) return;
    visited.add(value);
    if (modelSet.has(value as Record<string, any>)) {
      directlyUsed.add(value as Record<string, any>);
      for (const parent of (value as Record<string, any>).parents ?? []) visit(parent);
      return;
    }
    if (unionRoots.has(value as Record<string, any>)) return;
    for (const child of Object.values(value)) visit(child);
  };
  visit(clients);
  if (clients.length === 0) {
    for (const model of models) visit(model);
  }
  for (const model of models) {
    for (const property of model.properties) visit(property.type);
  }

  const names = new Set(models.map((model) => `${model.clientNamespace}:${model.name}`));
  const uniqueName = (namespace: string, preferred: string): string => {
    let name = preferred;
    let index = 2;
    while (names.has(`${namespace}:${name}`)) name = `${preferred}${index++}`;
    names.add(`${namespace}:${name}`);
    return name;
  };
  const replacements = new Map<Record<string, any>, Record<string, any>>();
  const unions = [...context.__discriminatedUnionBases];
  for (const [type, base] of unions) {
    const variants = getConstrainedUnionVariants(type)!;
    const originalRoot = getType(context, base);
    const originalVariants = variants.map(
      ([tag, variant]) => [tag, getType(context, variant)] as const,
    );
    const hasDifferentUnion = unions.some(([other, otherBase]) => {
      if (other === type || otherBase !== base) return false;
      const otherVariants = getConstrainedUnionVariants(other)!;
      return (
        variants.length !== otherVariants.length ||
        variants.some(
          ([tag, variant]) => !otherVariants.some(([t, v]) => t === tag && v === variant),
        )
      );
    });
    const isolate =
      hasDifferentUnion ||
      directlyUsed.has(originalRoot) ||
      originalVariants.some(([, variant]) => directlyUsed.has(variant));
    const unionRoot = context.__discriminatedUnionRoots.get(type)!;
    if (!isolate) {
      replacements.set(unionRoot, originalRoot);
      finalizeDiscriminatedUnion(context, type, originalRoot, originalVariants);
      continue;
    }

    const rootName = uniqueName(
      originalRoot.clientNamespace,
      type.name || `${originalRoot.name}Union`,
    );
    Object.assign(unionRoot, originalRoot, {
      name: rootName,
      snakeCaseName: camelToSnakeCase(rootName),
      crossLanguageDefinitionId: undefined,
      parents: [...originalRoot.parents],
      properties: originalRoot.properties.map((property: Record<string, any>) => ({ ...property })),
      discriminatedSubtypes: {},
    });
    const isolatedVariants = originalVariants.map(([tag, original]) => {
      const name = uniqueName(original.clientNamespace, `${original.name}For${rootName}`);
      const variant = {
        ...original,
        name,
        snakeCaseName: camelToSnakeCase(name),
        crossLanguageDefinitionId: undefined,
        parents: [unionRoot, original],
        properties: original.properties.map((property: Record<string, any>) => ({ ...property })),
        discriminatedSubtypes: {},
      };
      context.__extraDiscriminatedUnionModels.push(variant);
      return [tag, variant] as const;
    });
    context.__extraDiscriminatedUnionModels.push(unionRoot);
    finalizeDiscriminatedUnion(context, type, unionRoot, isolatedVariants);
  }

  const rewritten = new Set<object>();
  const replace = (value: unknown): void => {
    if (!value || typeof value !== "object" || rewritten.has(value)) return;
    rewritten.add(value);
    for (const [key, child] of Object.entries(value)) {
      const replacement = replacements.get(child as Record<string, any>);
      if (replacement) {
        (value as Record<string, any>)[key] = replacement;
        replace(replacement);
      } else {
        replace(child);
      }
    }
  };
  replace(clients);
  for (const model of [
    ...context.__typesMap.values(),
    ...context.__extraDiscriminatedUnionModels,
  ]) {
    replace(model);
  }
}

function finalizeDiscriminatedUnion(
  context: PythonSdkContext,
  type: SdkUnionType,
  root: Record<string, any>,
  emittedVariants: readonly (readonly [string, Record<string, any>])[],
): void {
  const variants = getConstrainedUnionVariants(type);
  const discriminator = type.discriminatedOptions;
  if (!variants || !discriminator) {
    reportUnionModelConflict(context, type, "the union no longer has valid model variants");
    return;
  }

  const fail = (reason: string): undefined => reportUnionModelConflict(context, type, reason);
  const propertyName = discriminator.discriminatorPropertyName;
  if (root.type !== "model" || emittedVariants.some(([, variant]) => variant.type !== "model")) {
    return fail("the base and variants must be generated models");
  }

  const existingDiscriminator = root.properties.find(
    (property: Record<string, any>) => property.isDiscriminator && property.isPolymorphic,
  );
  if (existingDiscriminator && existingDiscriminator.wireName !== propertyName) {
    return fail("the base already has a different discriminator property");
  }
  for (const [tag, variant] of emittedVariants) {
    if (
      (variant.discriminatorValue !== undefined && variant.discriminatorValue !== tag) ||
      (Object.hasOwn(root.discriminatedSubtypes, tag) &&
        root.discriminatedSubtypes[tag] !== variant) ||
      Object.entries(root.discriminatedSubtypes).some(
        ([existingTag, existingVariant]) => existingTag !== tag && existingVariant === variant,
      )
    ) {
      return fail("the variants have conflicting discriminator tags");
    }
    if (hasEmittedAncestor(root, variant)) {
      return fail("the generated model inheritance would be circular");
    }
  }

  root.isDiscriminatedUnionBase = true;
  root.discriminatedSubtypes = Object.assign(Object.create(null), root.discriminatedSubtypes);
  const rootDiscriminator = setUnionDiscriminator(context, root, propertyName);
  for (const [tag, variant] of emittedVariants) {
    if (!hasEmittedAncestor(variant, root)) {
      variant.parents.unshift(root);
    }
    variant.discriminatorValue = tag;
    variant.isDiscriminatedUnionVariant = true;
    setUnionDiscriminator(context, variant, propertyName, tag, rootDiscriminator.type);
    root.discriminatedSubtypes[tag] = variant;
  }
}

function hasEmittedAncestor(model: Record<string, any>, ancestor: Record<string, any>): boolean {
  const seen = new Set<Record<string, any>>();
  const pending = [...model.parents];
  while (pending.length > 0) {
    const current = pending.pop()!;
    if (current === ancestor) return true;
    if (seen.has(current)) continue;
    seen.add(current);
    pending.push(...(current.parents ?? []));
  }
  return false;
}

function setUnionDiscriminator(
  context: PythonSdkContext,
  model: Record<string, any>,
  name: string,
  tag?: string,
  discriminatorType?: Record<string, any>,
): Record<string, any> {
  let property = model.properties.find((item: Record<string, any>) => item.wireName === name);
  if (!property) {
    const inherited = findInheritedProperty(model, name);
    property = inherited
      ? { ...inherited }
      : { clientName: camelToSnakeCase(name), wireName: name, optional: false };
    model.properties.unshift(property);
  }
  property.optional = false;
  property.isDiscriminator = true;
  if (tag === undefined) {
    property.isPolymorphic = true;
    if (!property.type || property.type.type === "string") {
      property.type = getConstantType(context, null);
    }
  } else {
    property.isPolymorphic = false;
    const enumValue =
      discriminatorType?.type === "enum"
        ? discriminatorType.values.find((value: Record<string, any>) => value.value === tag)
        : undefined;
    if (enumValue) {
      property.type = enumValue;
    } else if (property.type?.type !== "enumvalue" || property.type.value !== tag) {
      property.type = getConstantType(context, tag);
    }
  }
  return property;
}

function findInheritedProperty(
  model: Record<string, any>,
  name: string,
): Record<string, any> | undefined {
  const seen = new Set<Record<string, any>>();
  const pending = [...model.parents].reverse();
  while (pending.length > 0) {
    const current = pending.pop()!;
    if (seen.has(current)) continue;
    seen.add(current);
    const property = current.properties?.find(
      (item: Record<string, any>) => item.wireName === name,
    );
    if (property) return property;
    pending.push(...[...(current.parents ?? [])].reverse());
  }
  return undefined;
}

export function getConstantType(
  context: PythonSdkContext,
  key: string | null,
): Record<string, any> {
  const cache = context.__simpleTypesMap.get(key);
  if (cache) {
    return cache;
  }
  const type = {
    apiVersions: [],
    type: "constant",
    value: key,
    valueType: KnownTypes.string,
    xmlMetadata: {},
  };
  context.__simpleTypesMap.set(key, type);
  return type;
}

export const KnownTypes = {
  string: { type: "string" },
  anyObject: { type: "any-object" },
  any: { type: "any" },
};

/**
 * Detect whether an endpoint template parameter should be treated as an API
 * version parameter even when TCGC does not flag it as such.  This is a
 * compatibility shim for unreleased TCGC changes that gate the name-based
 * heuristic on `isMetadata`, which excludes server template parameters.
 */
function isEndpointApiVersionFallback(
  param: { name: string; isApiVersionParam: boolean },
  serviceApiVersions: string[],
): boolean {
  if (param.isApiVersionParam) return false;
  if (serviceApiVersions.length === 0) return false;
  const lower = param.name.toLowerCase();
  return lower === "apiversion" || lower === "api-version";
}

export function emitEndpointType(
  context: PythonSdkContext,
  type: SdkEndpointType,
  serviceApiVersions: string[],
): Record<string, any>[] {
  const params: Record<string, any>[] = [];
  for (const param of type.templateArguments) {
    const paramBase = emitParamBase(context, param, undefined, serviceApiVersions);
    paramBase.clientName = context.arm ? "base_url" : paramBase.clientName;

    let effectiveClientDefaultValue = param.clientDefaultValue;
    // If this endpoint template param looks like an api-version but TCGC
    // did not flag it, apply fallback: mark as api version and derive defaults.
    if (isEndpointApiVersionFallback(param, serviceApiVersions)) {
      paramBase.isApiVersion = true;
      if (!effectiveClientDefaultValue) {
        effectiveClientDefaultValue = serviceApiVersions[serviceApiVersions.length - 1];
      }
      paramBase.type = getSimpleTypeResult(context, {
        type: "constant",
        value: effectiveClientDefaultValue,
        valueType: paramBase.type,
      });
    }

    params.push({
      ...paramBase,
      optional: Boolean(effectiveClientDefaultValue),
      wireName: param.name,
      location: "endpointPath",
      implementation: getImplementation(context, param),
      clientDefaultValue: effectiveClientDefaultValue,
      skipUrlEncoding: param.allowReserved,
    });
    context.__endpointPathParameters!.push(params.at(-1)!);
  }
  return params;
}

function getXmlMetadata(
  type: SdkModelType | SdkModelPropertyType,
): Record<string, any> | undefined {
  if (type.serializationOptions.xml) {
    return {
      name: type.serializationOptions.xml.name,
      namespace: type.serializationOptions.xml.ns?.namespace,
      prefix: type.serializationOptions.xml.ns?.prefix,
      attribute: type.serializationOptions.xml.attribute,
      unwrapped:
        type.kind === "property" &&
        type.type.kind === "array" &&
        type.serializationOptions.xml.unwrapped,
      text:
        type.kind === "property" &&
        type.type.kind !== "array" &&
        type.serializationOptions.xml.unwrapped,
      itemsName: type.serializationOptions.xml.itemsName,
      itemsNs: type.serializationOptions.xml.itemsNs?.namespace,
      itemsPrefix: type.serializationOptions.xml.itemsNs?.prefix,
    };
  }
  return undefined;
}
