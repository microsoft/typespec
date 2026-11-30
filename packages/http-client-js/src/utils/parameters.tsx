import type { Refkey } from "@alloy-js/core";
import { code, mapJoin, refkey } from "@alloy-js/core";
import type * as ts from "@alloy-js/typescript";
import type { ModelProperty, Operation, Value } from "@typespec/compiler";
import { useTsp } from "@typespec/emitter-framework";
import { buildParameterDescriptor } from "@typespec/emitter-framework/typescript";
import type {
  AuthenticationReference,
  HttpAuth,
  HttpProperty,
  OAuth2FlowType,
} from "@typespec/http";
import type * as cl from "@typespec/http-client";
import { getClientContextOptionsRef } from "../components/client-context/client-context-options.jsx";
import { httpRuntimeTemplateLib } from "../components/external-packages/ts-http-runtime.js";

export function buildClientParameters(
  client: cl.Client,
  suffixRefkey: Refkey,
): ts.ParameterDescriptor[] {
  const { $ } = useTsp();
  const clientConstructor = $.client.getConstructor(client);
  const parameters = $.operation.getClientSignature(client, clientConstructor);
  const descriptors = parameters.flatMap((param) => {
    const descriptor = buildClientParameterDescriptor(client, param, suffixRefkey);
    return descriptor ? [{ descriptor, isCredential: $.modelProperty.isCredential(param) }] : [];
  });

  // Optional parameters are passed through the options bag, except for the credential, which stays
  // positional. It goes after the required parameters so the signature remains valid. Only the auth
  // credential gets this exception: an optional server URL parameter that happens to be named
  // `credential` is still read from the options bag by the client context.
  const params = descriptors.filter((d) => !d.descriptor.optional).map((d) => d.descriptor);
  params.push(
    ...descriptors.filter((d) => d.descriptor.optional && d.isCredential).map((d) => d.descriptor),
  );

  if (!params.some((p) => p.name === "options")) {
    params.push({
      name: "options",
      refkey: refkey("client-options", suffixRefkey),
      optional: true,
      type: getClientContextOptionsRef(client),
    });
  }

  return params;
}

function buildClientParameterDescriptor(
  client: cl.Client,
  modelProperty: ModelProperty,
  suffixRefkey: Refkey,
): ts.ParameterDescriptor | undefined {
  const { $ } = useTsp();
  const authSchemes = $.modelProperty.getCredentialAuth(modelProperty);

  if (authSchemes) {
    if (authSchemes.length === 1 && authSchemes[0].type === "noAuth") {
      return undefined;
    }

    const allowsAnonymous = clientAllowsAnonymousAccess(client, authSchemes);
    const credentialType = Array.from(
      new Set(authSchemes.filter((s) => s.type !== "noAuth").map((s) => getCredentialType(s))),
    );
    return {
      name: "credential",
      refkey: refkey(modelProperty, suffixRefkey),
      optional: modelProperty.optional || allowsAnonymous,
      type: mapJoin(
        () => credentialType,
        (t) => t,
        { joiner: " | " },
      ),
    };
  }

  return buildParameterDescriptor(modelProperty, suffixRefkey);
}

/**
 * Whether every operation of the client can be called without credentials, i.e. `NoAuth` is one of
 * the alternatives in the auth union that applies to each of them. The credential schemes are
 * collected service-wide, so a `noAuth` scheme alone is not enough: an operation in a nested
 * namespace using `@useAuth(NoAuth)` must not make the credential optional for the other operations.
 *
 * Only the operations this client can reach are checked: its own and those of the sub clients it
 * instantiates. A nested sub client with a different constructor is created on its own, so its
 * operations must not affect this client's credential.
 *
 * Each operation's auth already falls back to its interface or namespace auth, so the service default
 * only applies when no operation resolved any auth. Checking it otherwise would keep the credential
 * required when every operation overrides the service auth with a union that includes `NoAuth`.
 */
function clientAllowsAnonymousAccess(client: cl.Client, authSchemes: HttpAuth[]): boolean {
  const { $ } = useTsp();
  if (!authSchemes.some((s) => s.type === "noAuth")) {
    return false;
  }

  const auth = $.client.getAuth(client);
  const effectiveAuth = getReachableOperations(client).flatMap((op) => {
    const opAuth = auth.operationsAuth.get(op);
    return opAuth ? [opAuth] : [];
  });
  if (effectiveAuth.length === 0) {
    effectiveAuth.push(auth.defaultAuth);
  }
  return effectiveAuth.every(allowsAnonymousAccess);
}

/**
 * Operations of the client and of the sub clients it instantiates. Like the client constructor, a
 * sub client is only instantiated when it has the same constructor as its parent.
 */
function getReachableOperations(client: cl.Client): Operation[] {
  const { $ } = useTsp();
  return [
    ...client.operations.map((o) => o.httpOperation.operation),
    ...client.subClients
      .filter((subClient) => $.client.haveSameConstructor(subClient, client))
      .flatMap(getReachableOperations),
  ];
}

function allowsAnonymousAccess(reference: AuthenticationReference): boolean {
  return (
    reference.options.length === 0 ||
    reference.options.some((option) => option.all.every((ref) => ref.kind === "noAuth"))
  );
}

const oauth2FlowRefs: Record<OAuth2FlowType, Refkey> = {
  authorizationCode: httpRuntimeTemplateLib.AuthorizationCodeFlow,
  clientCredentials: httpRuntimeTemplateLib.ClientCredentialsFlow,
  password: httpRuntimeTemplateLib.PasswordFlow,
  implicit: httpRuntimeTemplateLib.ImplicitFlow,
};

function getCredentialType(scheme: HttpAuth) {
  switch (scheme.type) {
    case "apiKey":
      return httpRuntimeTemplateLib.ApiKeyCredential;
    case "http":
      if (scheme.scheme === "Basic") {
        return httpRuntimeTemplateLib.BasicCredential;
      } else {
        return httpRuntimeTemplateLib.BearerTokenCredential;
      }
    case "oauth2":
      const flowType = mapJoin(
        () => scheme.flows,
        (x) => oauth2FlowRefs[x.type],
        { joiner: " | " },
      );
      return code`${httpRuntimeTemplateLib.OAuth2TokenCredential}<${flowType}>`;
    default:
      return null;
  }
}

/**
 * Checks if a parameter has a default value. Only honors default values for content-type.
 * @param property Property to check
 * @returns whether the property has a default value
 */
export function hasDefaultValue(property: HttpProperty): boolean {
  return getDefaultValue(property) !== undefined;
}

export function getDefaultValue(property: ModelProperty): string | number | boolean | undefined;
export function getDefaultValue(property: HttpProperty): string | number | boolean | undefined;
export function getDefaultValue(
  httpOrModelProperty: HttpProperty | ModelProperty,
): string | number | boolean | undefined {
  let property;

  if ("kind" in httpOrModelProperty && httpOrModelProperty.kind === "ModelProperty") {
    property = httpOrModelProperty;
  } else {
    property = httpOrModelProperty.property;
  }

  if (property.defaultValue) {
    if ("value" in property.defaultValue) {
      return getValue(property.defaultValue);
    }
  }

  if (!property.optional && "value" in property.type && property.type.value !== undefined) {
    return JSON.stringify(property.type.value);
  }

  return undefined;
}

function getValue(value: Value | undefined) {
  if (!value) {
    return undefined;
  }
  switch (value.valueKind) {
    case "StringValue":
      return `"${value.value}"`;
    case "NumericValue":
      return value.value.asNumber() ?? undefined;
    case "BooleanValue":
      return value.value;
    default:
      return undefined;
  }
}
