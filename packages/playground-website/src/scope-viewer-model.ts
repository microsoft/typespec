import {
  getDoc,
  getLocationContext,
  getName,
  getNamespaceFullName,
  getTags,
  getTypeName,
  walkPropertiesInherited,
  type EnumMember,
  type Namespace,
  type Program,
  type Type,
} from "@typespec/compiler";
import type { ScopeView } from "@typespec/compiler/experimental";

export function getScopeAxes(views: readonly ScopeView[]) {
  const axes = new Map<string, { name: string; label: string; members: EnumMember[] }>();
  for (const view of views) {
    for (const member of view.selections) {
      const name = getTypeName(member.enum);
      let axis = axes.get(name);
      if (!axis) {
        axis = { name, label: member.enum.name, members: [] };
        axes.set(name, axis);
      }
      if (!axis.members.some((x) => x.name === member.name)) axis.members.push(member);
    }
  }
  return [...axes.values()];
}

export function selectScopeView(
  views: readonly ScopeView[],
  current: ScopeView | undefined,
  axis: string,
  member: string,
): ScopeView | undefined {
  const candidates = views.filter((view) =>
    view.selections.some((s) => getTypeName(s.enum) === axis && s.name === member),
  );
  const score = (view: ScopeView) =>
    view.selections.filter((s) =>
      current?.selections.some(
        (previous) =>
          getTypeName(previous.enum) === getTypeName(s.enum) && previous.name === s.name,
      ),
    ).length;
  return candidates.reduce<ScopeView | undefined>(
    (best, view) => (!best || score(view) > score(best) ? view : best),
    undefined,
  );
}

/** Project declarations of a (possibly projected) global namespace. */
export function getScopeDeclarations(
  program: Program,
  root: Namespace = program.getGlobalNamespaceType(),
): Type[] {
  const result: Type[] = [];
  const visit = (namespace: Namespace) => {
    for (const collection of [
      namespace.models,
      namespace.scalars,
      namespace.enums,
      namespace.unions,
      namespace.interfaces,
      namespace.operations,
    ]) {
      for (const type of collection.values()) {
        if (getLocationContext(program, type).type === "project") result.push(type);
      }
    }
    for (const child of namespace.namespaces.values()) visit(child);
  };
  visit(root);
  return result;
}

/** Union of declaration names across graphs, keeping first-seen order. */
export function getScopeDeclarationNames(...graphs: readonly Type[][]): string[] {
  return [...new Set(graphs.flat().map((type) => getTypeName(type)))];
}

export function findScopeDeclaration(declarations: readonly Type[], name: string | undefined) {
  return name === undefined ? undefined : declarations.find((type) => getTypeName(type) === name);
}

export function getScopeGraphPath(type: Type | undefined): string {
  if (!type || !("namespace" in type) || !("name" in type)) return "$";
  const collections = {
    Model: "models",
    Scalar: "scalars",
    Enum: "enums",
    Union: "unions",
    Interface: "interfaces",
    Operation: "operations",
  } as const;
  if (!(type.kind in collections)) return "$";
  const namespace = type.namespace ? getNamespaceFullName(type.namespace) : "";
  return `$.${namespace || "(global)"}.${collections[type.kind as keyof typeof collections]}.${type.name}`;
}

function resolvedType(type: Type, seen = new Set<Type>()): string {
  if (type.kind !== "Union" || seen.has(type)) return getTypeName(type);
  const next = new Set([...seen, type]);
  return [...type.variants.values()].map((v) => resolvedType(v.type, next)).join(" | ") || "never";
}

function displayName(type: Type & { name: string }, program?: Program): string {
  const targetName = program ? getName(program, type) : type.name;
  return targetName !== type.name ? `${targetName} /* wire: ${type.name} */` : targetName;
}

function members(type: Type | undefined, program?: Program): Map<string, string> {
  switch (type?.kind) {
    case "Model":
      return new Map(
        [...walkPropertiesInherited(type)].map((p) => [
          p.name,
          `${displayName(p, program)}${p.optional ? "?" : ""}: ${resolvedType(p.type)}`,
        ]),
      );
    case "Interface":
      return new Map(
        [...type.operations.values()].map((op) => [op.name, renderScopeType(op, program)]),
      );
    case "Union":
      return new Map(
        [...type.variants.values()].map((v, i) => [
          typeof v.name === "string" ? v.name : `variant ${i + 1}`,
          resolvedType(v.type),
        ]),
      );
    case "Enum":
      return new Map(
        [...type.members.values()].map((m) => [
          m.name,
          m.value === undefined
            ? displayName(m, program)
            : `${displayName(m, program)}: ${JSON.stringify(m.value)}`,
        ]),
      );
    default:
      return new Map();
  }
}

export function getScopeMemberChanges(
  base: Type | undefined,
  selected: Type | undefined,
  baseProgram?: Program,
  selectedProgram?: Program,
) {
  const before = members(base, baseProgram);
  const after = members(selected, selectedProgram);
  return [...new Set([...before.keys(), ...after.keys()])].map((name) => ({
    name,
    before: before.get(name),
    after: after.get(name),
    status: !after.has(name)
      ? "removed"
      : !before.has(name)
        ? "added"
        : before.get(name) !== after.get(name)
          ? "changed"
          : "unchanged",
  }));
}

export function renderScopeType(type: Type | undefined, program?: Program): string {
  if (!type) return "// Declaration is not present in this scope.";
  const prefixLines: string[] = [];
  if (program) {
    const doc = getDoc(program, type);
    if (doc) prefixLines.push(`/** ${doc} */`);
    const tags = getTags(program, type);
    for (const tag of tags) prefixLines.push(`@tag(${JSON.stringify(tag)})`);
  }
  const prefix = prefixLines.length ? `${prefixLines.join("\n")}\n` : "";
  const templateParameters =
    type.node && "templateParameters" in type.node
      ? type.node.templateParameters.map((p) => p.id.sv)
      : [];
  const rawName =
    "name" in type && typeof type.name === "string"
      ? displayName(type as Type & { name: string }, program)
      : getTypeName(type);
  const name = rawName + (templateParameters.length ? `<${templateParameters.join(", ")}>` : "");
  const body = (lines: string[]) => `{\n${lines.map((l) => `  ${l}`).join("\n")}\n}`;
  switch (type.kind) {
    case "Model":
      return `${prefix}model ${name} ${body([...members(type, program).values()].map((p) => `${p};`))}`;
    case "Union":
      return `${prefix}union ${name} ${body(
        [...type.variants.values()].map(
          (v) => `${typeof v.name === "string" ? `${v.name}: ` : ""}${resolvedType(v.type)},`,
        ),
      )}`;
    case "Enum":
      return `${prefix}enum ${name} ${body([...members(type, program).values()].map((m) => `${m},`))}`;
    case "Scalar":
      return `${prefix}scalar ${name}${type.baseScalar ? ` extends ${getTypeName(type.baseScalar)}` : ""};`;
    case "Operation":
      return `${prefix}op ${name}(${[...members(type.parameters, program).values()].join(", ")}): ${resolvedType(type.returnType)};`;
    case "Interface":
      return `${prefix}interface ${name} ${body([...type.operations.values()].map((op) => renderScopeType(op, program)))}`;
    default:
      return `${prefix}${getTypeName(type)}`;
  }
}
