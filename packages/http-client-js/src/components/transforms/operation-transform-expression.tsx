import { code } from "@alloy-js/core";
import * as ts from "@alloy-js/typescript";
import type { Type } from "@typespec/compiler";
import type { HasName } from "@typespec/emitter-framework";
import { TransformNamePolicyContext, useTsp } from "@typespec/emitter-framework";
import type { HttpOperation } from "@typespec/http";
import { reportDiagnostic } from "../../lib.js";
import { getEncodeFormUrlEncodedReference } from "../static-helpers/form-url-encoded-helpers.jsx";
import { ContentTypeEncodingProvider } from "./content-type-encoding-provider.jsx";
import { JsonTransform } from "./json/json-transform.jsx";
import { MultipartTransform } from "./multipart/multipart-transform.jsx";
import { defaultTransportNameGetter } from "./transform-name-policy.js";

export interface OperationTransformToTransportExpression {
  httpOperation: HttpOperation;
}

export function OperationTransformExpression(props: OperationTransformToTransportExpression) {
  const body = props.httpOperation.parameters.body;

  if (!body) {
    return;
  }

  const itemRef = body.property ? payloadApplicationNameGetter(body.property) : null;

  if (body.bodyKind === "multipart") {
    return <MultipartTransform body={body} />;
  }

  // TODO: Handle content types other than application/json and multipart
  // And multiple content types
  const contentType = body.contentTypes[0];
  const payloadType = body.type;
  const transform = (
    <ContentTypeEncodingProvider contentType={contentType}>
      <TransformNamePolicyContext.Provider
        value={{
          getTransportName: defaultTransportNameGetter,
          getApplicationName: payloadApplicationNameGetter,
        }}
      >
        <JsonTransform itemRef={itemRef} target="transport" type={payloadType} />
      </TransformNamePolicyContext.Provider>
    </ContentTypeEncodingProvider>
  );

  // The runtime serializes objects as JSON, so a form body has to be handed over as a string
  if (contentType.split(";")[0].trim().toLowerCase() === "application/x-www-form-urlencoded") {
    return code`${getEncodeFormUrlEncodedReference()}(${transform})`;
  }

  return transform;
}

function payloadApplicationNameGetter(type: HasName<Type>) {
  const { $ } = useTsp();
  if (typeof type.name !== "string") {
    reportDiagnostic($.program, { code: "symbol-name-not-supported", target: type });
    return "";
  }

  const namePolicy = ts.useTSNamePolicy();
  let name = namePolicy.getName(type.name, "object-member-data");

  if ($.modelProperty.is(type) && type.optional) {
    name = `options?.${name}`;
  }

  return name;
}
