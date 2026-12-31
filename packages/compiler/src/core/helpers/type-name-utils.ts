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

/** State of a single {@link getTypeName} or {@link getEntityName} call, passed to every nested name. */
interface TypeNameContext {
  readonly options: TypeNameOptions | undefined;
  /** Model expressions whose properties are currently being printed, used to stop at recursive references. */
  readonly modelExpressionsInProgress: Set<Model>;
}

/** Format a type's name or inline representation, omitting standard-library namespace prefixes. */
export function getTypeName(type: Type, options?: TypeNameOptions): string {
  return typeName(type, createTypeNameContext(options));
}

/** Format a type, preview a value, or display the alternatives of a mixed parameter constraint. */
export function getEntityName(entity: Entity, options?: TypeNameOptions): string {
  return entityName(entity, createTypeNameContext(options));
}

function createTypeNameContext(options: TypeNameOptions | undefined): TypeNameContext {
  return { options, modelExpressionsInProgress: new Set() };
}

// Nested names must go through `typeName` and `entityName` with the current context. Calling the public
// functions would start a new context and lose track of the recursion.
function typeName(type: Type, context: TypeNameContext): string {
  switch (type.kind) {
    case "Namespace":
      return getNamespaceFullName(type, context.options);
    case "TemplateParameter":
      return getIdentifierName(type.node.id.sv, context.options);
    case "TemplateParameterAccess":
      return type.path;
    case "Scalar":
      return getScalarName(type, context);
    case "Model":
      return getModelName(type, context);
    case "ModelProperty":
      return getModelPropertyName(type, context);
    case "Interface":
      return getInterfaceName(type, context);
    case "Operation":
      return getOperationName(type, context);
    case "Enum":
      return getEnumName(type, context.options);
    case "EnumMember":
      return `${getEnumName(type.enum, context.options)}.${getIdentifierName(type.name, context.options)}`;
    case "Union":
      return getUnionName(type, context);
    case "UnionVariant":
      return typeName(type.type, context);
    case "Tuple":
      return "[" + type.values.map((x) => typeName(x, context)).join(", ") + "]";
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
      return getFunctionSignature(type, context);
    default:
      return `(unnamed type)`;
  }
}

function getFunctionSignature(type: FunctionType, context: TypeNameContext) {
  const parameters = [...type.parameters].map((x) => {
    const rest = x.rest ? "..." : "";
    const optional = x.optional ? "?" : "";
    return `${rest}${x.name}${optional}: ${entityName(x.type, context)}`;
  });
  return `fn (${parameters.join(", ")}) => ${entityName(type.returnType, context)}`;
}

function getValuePreview(value: Value, context: TypeNameContext): string {
  switch (value.valueKind) {
    case "ObjectValue":
      return `#{${[...value.properties.entries()].map(([name, value]) => `${name}: ${getValuePreview(value.value, context)}`).join(", ")}}`;
    case "ArrayValue":
      return `#[${value.values.map((x) => getValuePreview(x, context)).join(", ")}]`;
    case "StringValue":
      return `"${value.value}"`;
    case "BooleanValue":
      return `${value.value}`;
    case "NumericValue":
      return `${value.value.toString()}`;
    case "EnumValue":
      return typeName(value.value, context);
    case "NullValue":
      return "null";
    case "ScalarValue":
      return `${typeName(value.type, context)}.${value.value.name}(${value.value.args.map((x) => getValuePreview(x, context)).join(", ")}})`;
    case "Function": {
      return `fn ${value.name ?? "<anonymous>"}`;
    }
    case "TypeRefValue":
      return `typeref(${typeName(value.target, context)})`;
  }
}

function entityName(entity: Entity, context: TypeNameContext): string {
  if (isValue(entity)) {
    return getValuePreview(entity, context);
  } else if (isType(entity)) {
    return typeName(entity, context);
  } else {
    switch (entity.entityKind) {
      case "MixedParameterConstraint":
        return [
          entity.type && entityName(entity.type, context),
          entity.valueType && `valueof ${entityName(entity.valueType, context)}`,
        ]
          .filter(isDefined)
          .join(" | ");
      case "Indeterminate":
        return typeName(entity.type, context);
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

function getScalarName(scalar: Scalar, context: TypeNameContext): string {
  // A scalar used in expression position is anonymous; render what it extends
  // (there is no inline literal syntax for it) instead of a namespace-only name.
  if (scalar.name === "") {
    return scalar.baseScalar ? `scalar extends ${typeName(scalar.baseScalar, context)}` : "scalar";
  }
  const nsPrefix = scalar.expression ? "" : getNamespacePrefix(scalar.namespace, context.options);
  return `${nsPrefix}${getIdentifierName(scalar.name, context.options)}`;
}

function getModelExpressionName(model: Model, context: TypeNameContext): string {
  const { modelExpressionsInProgress } = context;
  if (modelExpressionsInProgress.has(model)) {
    return "{ ... }";
  }
  modelExpressionsInProgress.add(model);
  const properties = [...model.properties.values()].map(
    (prop) => `${prop.name}: ${typeName(prop.type, context)}`,
  );
  // The same expression can be printed again as long as it isn't inside itself.
  modelExpressionsInProgress.delete(model);
  return `{ ${properties.join(", ")} }`;
}

function getModelName(model: Model, context: TypeNameContext) {
  // Declarations used in expression position are anonymous and not addressable, so
  // they should not be namespace-qualified (mirrors union expression naming).
  const nsPrefix = model.expression ? "" : getNamespacePrefix(model.namespace, context.options);
  if (model.name === "") {
    const operationParametersName = getOperationParametersName(model, context.options);
    if (operationParametersName !== undefined) {
      return operationParametersName;
    }
  }
  if (model.name === "" && model.properties.size === 0) {
    return "{}";
  }
  if (model.indexer && model.indexer.key.kind === "Scalar") {
    if (model.name === "Array" && isInTypeSpecNamespace(model)) {
      return `${typeName(model.indexer.value!, context)}[]`;
    }
  }

  if (model.name === "") {
    return nsPrefix + getModelExpressionName(model, context);
  }
  const modelName = nsPrefix + getIdentifierName(model.name, context.options);
  if (isTemplateInstance(model)) {
    // template instantiation
    const args = model.templateMapper.args.map((x) => entityName(x, context));
    return `${modelName}<${args.join(", ")}>`;
  } else if ((model.node as ModelStatementNode)?.templateParameters?.length > 0) {
    // template
    const params = (model.node as ModelStatementNode).templateParameters.map((t) => {
      const cachedRawText = getCachedRawText(t);
      return getIdentifierName(t.id.sv, context.options, cachedRawText);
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

function getUnionName(type: Union, context: TypeNameContext): string {
  const nsPrefix = type.expression ? "" : getNamespacePrefix(type.namespace, context.options);
  const unionName = type.name
    ? getIdentifierName(type.name, context.options)
    : [...type.variants.values()].map((x) => typeName(x.type, context)).join(" | ");
  return nsPrefix + unionName;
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

function getModelPropertyName(prop: ModelProperty, context: TypeNameContext) {
  if (context.options?.nameOnly === true) {
    return prop.name;
  }
  const modelName = prop.model ? getModelName(prop.model, context) : undefined;

  return `${modelName ?? "(anonymous model)"}.${prop.name}`;
}

function getInterfaceName(iface: Interface, context: TypeNameContext) {
  let interfaceName = getIdentifierName(iface.name, context.options);
  if (isTemplateInstance(iface)) {
    interfaceName += `<${iface.templateMapper.args.map((x) => entityName(x, context)).join(", ")}>`;
  } else if (iface.node && iface.node.templateParameters.length > 0) {
    const params = iface.node.templateParameters.map((t) => {
      const cachedRawText = getCachedRawText(t);
      return getIdentifierName(t.id.sv, context.options, cachedRawText);
    });
    interfaceName += `<${params.join(", ")}>`;
  }
  return `${getNamespacePrefix(iface.namespace, context.options)}${interfaceName}`;
}

function getOperationName(op: Operation, context: TypeNameContext) {
  let opName = getIdentifierName(op.name, context.options);
  if (op.node && op.node.templateParameters.length > 0) {
    // template
    const params = op.node.templateParameters.map((t) =>
      getIdentifierName(t.id.sv, context.options),
    );
    opName += `<${params.join(", ")}>`;
  }
  if (context.options?.nameOnly === true) {
    return opName;
  } else {
    const prefix = op.interface
      ? getInterfaceName(op.interface, context) + "."
      : getNamespacePrefix(op.namespace, context.options);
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
