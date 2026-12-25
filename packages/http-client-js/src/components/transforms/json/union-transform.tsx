import type { Children, Refkey } from "@alloy-js/core";
import { code, refkey } from "@alloy-js/core";
import * as ts from "@alloy-js/typescript";
import type { Type, Union } from "@typespec/compiler";
import type { Typekit } from "@typespec/compiler/typekit";
import { useTsp } from "@typespec/emitter-framework";
import {
  getJsonTransformDiscriminatorRefkey,
  JsonTransformDiscriminatorDeclaration,
} from "./json-transform-discriminator.jsx";
import { JsonTransform } from "./json-transform.jsx";

export interface JsonUnionTransformProps {
  itemRef: Refkey | Children;
  type: Union;
  target: "transport" | "application";
}

function includesUnion(union: Union, target: Union, visited = new Set<Union>()): boolean {
  if (visited.has(union)) {
    return false;
  }
  visited.add(union);
  return [...union.variants.values()].some(
    ({ type }) =>
      type === target || (type.kind === "Union" && includesUnion(type, target, visited)),
  );
}

/**
 * Types a union can be transformed through. A nested union that leads back to `root` is replaced
 * with its own variants: transforming through it would call the transform of `root` again.
 */
function getCandidates(root: Union, union = root, visited = new Set([root])): Type[] {
  return [...union.variants.values()].flatMap(({ type }) => {
    if (type.kind !== "Union" || !includesUnion(type, root)) {
      return [type];
    }
    if (visited.has(type)) {
      return [];
    }
    visited.add(type);
    return getCandidates(root, type, visited);
  });
}

function findExtensibleSupertype($: Typekit, union: Union): Type | undefined {
  const candidates = getCandidates(union);
  return candidates.find((candidate) =>
    candidates.every((other) => $.type.isAssignableTo(other, candidate)),
  );
}

export function JsonUnionTransform(props: JsonUnionTransformProps) {
  const { $ } = useTsp();
  const discriminator = $.union.getDiscriminatedUnion(props.type);
  if (discriminator?.options.discriminatorPropertyName) {
    // return <JsonTransformDiscriminator {...props} discriminator={discriminator}/>;
    return (
      <>
        {getJsonTransformDiscriminatorRefkey(props.type, props.target)}({props.itemRef})
      </>
    );
  }

  const supertype = findExtensibleSupertype($, props.type);
  if (!supertype) {
    return props.itemRef;
  }

  // TODO: Handle non-discriminated unions
  return <JsonTransform {...props} type={supertype} />;
}

export function getJsonUnionTransformRefkey(
  type: Union,
  target: "transport" | "application",
): Refkey {
  return refkey(type, "json_union_transform", target);
}
export interface JsonUnionTransformDeclarationProps {
  type: Union;
  target: "transport" | "application";
}

export function JsonUnionTransformDeclaration(props: JsonUnionTransformDeclarationProps) {
  const namePolicy = ts.useTSNamePolicy();
  const transformName = namePolicy.getName(
    `json_${props.type.name}_to_${props.target}_transform`,
    "function",
  );

  const typeRef = refkey(props.type);
  const returnType = props.target === "transport" ? "any" : typeRef;
  const inputType = props.target === "transport" ? <>{typeRef} | null</> : "any";
  const inputRef = refkey();

  const parameters: ts.ParameterDescriptor[] = [
    { name: "input_", type: inputType, refkey: inputRef, optional: true },
  ];

  const declarationRefkey = getJsonUnionTransformRefkey(props.type, props.target);
  return (
    <>
      <JsonTransformDiscriminatorDeclaration target={props.target} type={props.type} />
      <ts.FunctionDeclaration
        name={transformName}
        export
        returnType={returnType}
        parameters={parameters}
        refkey={declarationRefkey}
      >
        {code`
    if(!${inputRef}) {
      return ${inputRef} as any;
    }
    `}
        return <JsonUnionTransform {...props} itemRef={inputRef} />
      </ts.FunctionDeclaration>
    </>
  );
}
