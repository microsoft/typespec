import { isDefined } from "../../utils/misc.js";
import { isTemplateInstance, isType, isValue } from "../type-utils.js";
import type {
  Entity,
  Enum,
  FunctionType,
  Interface,
  Model,
  ModelProperty,
  ModelStatementNode,
  Namespace,
  Operation,
  Scalar,
  StringTemplate,
  Type,
  Union,
  Value,
} from "../types.js";
import { SyntaxKind } from "../types.js";
import { getCachedRawText } from "./raw-text-cache.js";
import { printIdentifier } from "./syntax-utils.js";

/** Control qualification and identifier escaping when displaying semantic entities. */
export interface TypeNameOptions {
  /** Stop namespace qualification at the first namespace for which this returns false. */
  namespaceFilter?: (ns: Namespace) => boolean;
  /** Escape identifiers as TypeSpec source rather than displaying their unescaped names. */
  printable?: boolean;
  /** Omit enclosing namespace and member-container qualification where supported. */
  nameOnly?: boolean;
}

/** Format a type's name or inline representation, omitting standard-library namespace prefixes. */
export function getTypeName(type: Type, options?: TypeNameOptions): string {
  switch (type.kind) {
    case "Namespace":
      return getNamespaceFullName(type, options);
    case "TemplateParameter":
      return getIdentifierName(type.node.id.sv, options);
    case "TemplateParameterAccess":
      return type.path;
    case "Scalar":
      return getScalarName(type, options);
    case "Model":
      return getModelName(type, options);
    case "ModelProperty":
      return getModelPropertyName(type, options);
    case "Interface":
      return getInterfaceName(type, options);
    case "Operation":
      return getOperationName(type, options);
    case "Enum":
      return getEnumName(type, options);
    case "EnumMember":
      return `${getEnumName(type.enum, options)}.${getIdentifierName(type.name, options)}`;
    case "Union":
      return getUnionName(type, options);
    case "UnionVariant":
      return getTypeName(type.type, options);
    case "Tuple":
      return "[" + type.values.map((x) => getTypeName(x, options)).join(", ") + "]";
    case "StringTemplate":
      return getStringTemplateName(type);
    case "String":
      return `"${type.value}"`;
    case "Number":
      return type.valueAsString;
    case "Boolean":
      return type.value.toString();
    case "Intrinsic":
      return type.name;
    case "FunctionType":
      return getFunctionSignature(type);
    default:
      return `(unnamed type)`;
  }
}

function getFunctionSignature(type: FunctionType) {
  const parameters = [...type.parameters].map((x) => {
    const rest = x.rest ? "..." : "";
    const optional = x.optional ? "?" : "";
    return `${rest}${x.name}${optional}: ${getEntityName(x.type)}`;
  });
  return `fn (${parameters.join(", ")}) => ${getEntityName(type.returnType)}`;
}

function getValuePreview(value: Value, options?: TypeNameOptions): string {
  switch (value.valueKind) {
    case "ObjectValue":
      return `#{${[...value.properties.entries()].map(([name, value]) => `${name}: ${getValuePreview(value.value, options)}`).join(", ")}}`;
    case "ArrayValue":
      return `#[${value.values.map((x) => getValuePreview(x, options)).join(", ")}]`;
    case "StringValue":
      return `"${value.value}"`;
    case "BooleanValue":
      return `${value.value}`;
    case "NumericValue":
      return `${value.value.toString()}`;
    case "EnumValue":
      return getTypeName(value.value);
    case "NullValue":
      return "null";
    case "ScalarValue":
      return `${getTypeName(value.type, options)}.${value.value.name}(${value.value.args.map((x) => getValuePreview(x, options)).join(", ")}})`;
    case "Function": {
      return `fn ${value.name ?? "<anonymous>"}`;
    }
    case "TypeRefValue":
      return `typeref(${getTypeName(value.target, options)})`;
  }
}

/** Format a type, preview a value, or display the alternatives of a mixed parameter constraint. */
export function getEntityName(entity: Entity, options?: TypeNameOptions): string {
  if (isValue(entity)) {
    return getValuePreview(entity, options);
  } else if (isType(entity)) {
    return getTypeName(entity, options);
  } else {
    switch (entity.entityKind) {
      case "MixedParameterConstraint":
        return [
          entity.type && getEntityName(entity.type),
          entity.valueType && `valueof ${getEntityName(entity.valueType)}`,
        ]
          .filter(isDefined)
          .join(" | ");
      case "Indeterminate":
        return getTypeName(entity.type, options);
    }
  }
}

/** Check for the global `TypeSpec` or `TypeSpec.Reflection` namespace by its namespace ancestry. */
export function isStdNamespace(namespace: Namespace): boolean {
  return (
    (namespace.name === "TypeSpec" && namespace.namespace?.name === "") ||
    (namespace.name === "Reflection" &&
      namespace.namespace?.name === "TypeSpec" &&
      namespace.namespace?.namespace?.name === "")
  );
}

/**
 * Return the full name of the namespace(e.g. "Foo.Bar")
 * @param type namespace type
 * @param options
 * @returns
 */
export function getNamespaceFullName(type: Namespace, options?: TypeNameOptions): string {
  const filter = options?.namespaceFilter;
  const segments = [];
  let current: Namespace | undefined = type;
  while (current && current.name !== "") {
    if (filter && !filter(current)) {
      break;
    }
    segments.unshift(getIdentifierName(current.name, options));
    current = current.namespace;
  }

  return segments.join(".");
}

function getNamespacePrefix(type: Namespace | undefined, options?: TypeNameOptions) {
  if (type === undefined || isStdNamespace(type) || options?.nameOnly === true) {
    return "";
  }
  const namespaceFullName = getNamespaceFullName(type, options);
  return namespaceFullName !== "" ? namespaceFullName + "." : "";
}

function getEnumName(e: Enum, options: TypeNameOptions | undefined): string {
  // An enum used in expression position is anonymous; render its members inline
  // instead of a (namespace-prefixed) name.
  if (e.name === "") {
    return `{ ${[...e.members.values()].map((m) => m.name).join(", ")} }`;
  }
  const nsPrefix = e.expression ? "" : getNamespacePrefix(e.namespace, options);
  return `${nsPrefix}${getIdentifierName(e.name, options)}`;
}

function getScalarName(scalar: Scalar, options: TypeNameOptions | undefined): string {
  // A scalar used in expression position is anonymous; render what it extends
  // (there is no inline literal syntax for it) instead of a namespace-only name.
  if (scalar.name === "") {
    return scalar.baseScalar
      ? `scalar extends ${getTypeName(scalar.baseScalar, options)}`
      : "scalar";
  }
  const nsPrefix = scalar.expression ? "" : getNamespacePrefix(scalar.namespace, options);
  return `${nsPrefix}${getIdentifierName(scalar.name, options)}`;
}

/** Model expressions whose properties are currently being printed, used to stop at recursive references. */
const modelExpressionsInProgress = new Set<Model>();

function getModelExpressionName(model: Model, options: TypeNameOptions | undefined): string {
  if (modelExpressionsInProgress.has(model)) {
    return "{ ... }";
  }
  modelExpressionsInProgress.add(model);
  try {
    return `{ ${[...model.properties.values()].map((prop) => `${prop.name}: ${getTypeName(prop.type, options)}`).join(", ")} }`;
  } finally {
    modelExpressionsInProgress.delete(model);
  }
}

function getModelName(model: Model, options: TypeNameOptions | undefined) {
  // Declarations used in expression position are anonymous and not addressable, so
  // they should not be namespace-qualified (mirrors union expression naming).
  const nsPrefix = model.expression ? "" : getNamespacePrefix(model.namespace, options);
  if (model.name === "") {
    const operationParametersName = getOperationParametersName(model, options);
    if (operationParametersName !== undefined) {
      return operationParametersName;
    }
  }
  if (model.name === "" && model.properties.size === 0) {
    return "{}";
  }
  if (model.indexer && model.indexer.key.kind === "Scalar") {
    if (model.name === "Array" && isInTypeSpecNamespace(model)) {
      return `${getTypeName(model.indexer.value!, options)}[]`;
    }
  }

  if (model.name === "") {
    return nsPrefix + getModelExpressionName(model, options);
  }
  const modelName = nsPrefix + getIdentifierName(model.name, options);
  if (isTemplateInstance(model)) {
    // template instantiation
    const args = model.templateMapper.args.map((x) => getEntityName(x, options));
    return `${modelName}<${args.join(", ")}>`;
  } else if ((model.node as ModelStatementNode)?.templateParameters?.length > 0) {
    // template
    const params = (model.node as ModelStatementNode).templateParameters.map((t) => {
      const cachedRawText = getCachedRawText(t);
      return getIdentifierName(t.id.sv, options, cachedRawText);
    });
    return `${modelName}<${params.join(", ")}>`;
  } else {
    // regular old model.
    return modelName;
  }
}

function getOperationParametersName(
  model: Model,
  options: TypeNameOptions | undefined,
): string | undefined {
  const node = model.node;
  if (node?.kind !== SyntaxKind.ModelExpression) return undefined;
  const signature = node.parent;
  if (
    signature?.kind !== SyntaxKind.OperationSignatureDeclaration ||
    signature.parameters !== node
  ) {
    return undefined;
  }
  const operation = signature.parent;
  if (operation?.kind !== SyntaxKind.OperationStatement) return undefined;

  const opName = getIdentifierName(operation.id.sv, options);
  if (options?.nameOnly === true) {
    return `${opName}::parameters`;
  }
  const iface = operation.parent;
  const prefix =
    iface?.kind === SyntaxKind.InterfaceStatement
      ? `${getNamespacePrefix(model.namespace, options)}${getIdentifierName(iface.id.sv, options)}.`
      : getNamespacePrefix(model.namespace, options);
  return `${prefix}${opName}::parameters`;
}

function getUnionName(type: Union, options: TypeNameOptions | undefined): string {
  const nsPrefix = type.expression ? "" : getNamespacePrefix(type.namespace, options);
  const typeName = type.name
    ? getIdentifierName(type.name, options)
    : [...type.variants.values()].map((x) => getTypeName(x.type, options)).join(" | ");
  return nsPrefix + typeName;
}

/**
 * Check if the given namespace is the standard library `TypeSpec` namespace.
 */
function isTypeSpecNamespace(
  namespace: Namespace,
): namespace is Namespace & { name: "TypeSpec"; namespace: Namespace } {
  return namespace.name === "TypeSpec" && namespace.namespace?.name === "";
}

/**
 * Check if the given type is defined right in the TypeSpec namespace.
 */
function isInTypeSpecNamespace(type: Type & { namespace?: Namespace }): boolean {
  return Boolean(type.namespace && isTypeSpecNamespace(type.namespace));
}

function getModelPropertyName(prop: ModelProperty, options: TypeNameOptions | undefined) {
  if (options?.nameOnly === true) {
    return prop.name;
  }
  const modelName = prop.model ? getModelName(prop.model, options) : undefined;

  return `${modelName ?? "(anonymous model)"}.${prop.name}`;
}

function getInterfaceName(iface: Interface, options: TypeNameOptions | undefined) {
  let interfaceName = getIdentifierName(iface.name, options);
  if (isTemplateInstance(iface)) {
    interfaceName += `<${iface.templateMapper.args
      .map((x) => getEntityName(x, options))
      .join(", ")}>`;
  } else if (iface.node && iface.node.templateParameters.length > 0) {
    const params = iface.node.templateParameters.map((t) => {
      const cachedRawText = getCachedRawText(t);
      return getIdentifierName(t.id.sv, options, cachedRawText);
    });
    interfaceName += `<${params.join(", ")}>`;
  }
  return `${getNamespacePrefix(iface.namespace, options)}${interfaceName}`;
}

function getOperationName(op: Operation, options: TypeNameOptions | undefined) {
  let opName = getIdentifierName(op.name, options);
  if (op.node && op.node.templateParameters.length > 0) {
    // template
    const params = op.node.templateParameters.map((t) => getIdentifierName(t.id.sv, options));
    opName += `<${params.join(", ")}>`;
  }
  if (options?.nameOnly === true) {
    return opName;
  } else {
    const prefix = op.interface
      ? getInterfaceName(op.interface, options) + "."
      : getNamespacePrefix(op.namespace, options);
    return `${prefix}${opName}`;
  }
}

function getIdentifierName(
  name: string,
  options: TypeNameOptions | undefined,
  nodeIncludeRawText?: string,
) {
  return nodeIncludeRawText ?? (options?.printable ? printIdentifier(name) : name);
}

function getStringTemplateName(type: StringTemplate): string {
  if (type.stringValue) {
    return `"${type.stringValue}"`;
  }
  return "string";
}
