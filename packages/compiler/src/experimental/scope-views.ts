import { getTypeName } from "../core/helpers/type-name-utils.js";
import { createDiagnostic } from "../core/messages.js";
import { visitChildren } from "../core/parser.js";
import type { Program } from "../core/program.js";
import {
  createProgramView,
  getBaseProgram,
  getScopeParents,
  getScopedMetadataStore,
  getWhenCondition,
  matchesScope,
  registerScopeAxisInfo,
  scopeParentKey,
  selectMostSpecific,
  type ScopeConditionSet,
  type ScopedDecoratorEntry,
} from "../core/scope.js";
import { navigateProgram } from "../core/semantic-walker.js";
import {
  SyntaxKind,
  type Enum,
  type EnumMember,
  type Namespace,
  type Node,
  type WhenClauseNode,
} from "../core/types.js";
import { getRawVisibilityStore } from "../core/visibility/core.js";
import { getLifecycleVisibilityEnum } from "../core/visibility/lifecycle.js";
import { mutateSubgraphWithNamespace, type MutatorWithNamespace } from "./mutators.js";

/**
 * Lets a library describe a scope axis it owns (e.g. service versions).
 */
export interface ScopeViewAxis {
  readonly enum: Enum;
  /** Whether `since(...)` and `before(...)` range predicates are valid on this axis. */
  readonly ordered?: boolean;
  /** Restrict the selectable members, e.g. a pinned dependency version. */
  readonly members?: readonly EnumMember[];
  /** Members of other axes implied by selecting `member`, e.g. dependency versions. */
  readonly implied?: (member: EnumMember) => readonly EnumMember[];
  /** Optional graph projection applied when displaying `member` (e.g. versioning snapshot). */
  readonly project?: (member: EnumMember) => MutatorWithNamespace;
}

/** One concrete scope selection and its lightweight `Program` view over the canonical graph. */
export interface ScopeView {
  readonly name: string;
  /** Selected members (including any implied dependency versions). */
  readonly selections: readonly EnumMember[];
  /** Lightweight `Program` view resolving scoped metadata for this selection. */
  readonly program: Program;
  /** Global namespace with library projections (e.g. versioning) applied, if any. */
  getGlobalNamespaceType(): Namespace;
}

interface ScopeViewState {
  readonly axes: ScopeViewAxis[];
  views: readonly ScopeView[];
}

/** Upper bound on enumerated combinations; exceeding it fails closed with a diagnostic. */
const maxSelections = 4096;

// Shared through the global symbol registry: the playground and libraries may load separate
// copies of this module while operating on the same program.
const states: WeakMap<Program, ScopeViewState> = ((globalThis as any)[
  Symbol.for("TypeSpec.scopeViews")
] ??= new WeakMap());
const whenClauses = new WeakMap<Program, readonly WhenClauseNode[]>();

function state(program: Program): ScopeViewState {
  const base = getBaseProgram(program);
  let result = states.get(base);
  if (!result) {
    result = { axes: [], views: [] };
    states.set(base, result);
  }
  return result;
}

export function registerScopeViewAxis(program: Program, axis: ScopeViewAxis): void {
  state(program).axes.push(axis);
  registerScopeAxisInfo(program, axis);
}

/** Scope views of a program, available after validation. Empty without `when` clauses. */
export function getScopeViews(program: Program): readonly ScopeView[] {
  return state(program).views;
}

export function hasScopeConditions(program: Program): boolean {
  return getWhenClauses(program).length > 0;
}

function getWhenClauses(program: Program): readonly WhenClauseNode[] {
  const base = getBaseProgram(program);
  let result = whenClauses.get(base);
  if (!result) {
    const found: WhenClauseNode[] = [];
    const visit = (node: Node): undefined => {
      if (node.kind === SyntaxKind.WhenClause) {
        found.push(node);
        return;
      }
      if ("when" in node && node.when) found.push(node.when as WhenClauseNode);
      visitChildren(node, visit);
      return;
    };
    for (const file of base.sourceFiles.values()) visit(file);
    result = [...new Set(found)];
    whenClauses.set(base, result);
  }
  return result;
}

function memberName(member: EnumMember): string {
  return getTypeName(member);
}

function viewName(selection: readonly EnumMember[]): string {
  return selection.map(memberName).join(" + ");
}

/**
 * Validate `when` clauses, scope hierarchies, reachability and override ambiguity in a single
 * pass over the canonical program, without re-compiling or mutating the type graph.
 * @internal
 */
export function validateScopeViews(program: Program): void {
  const clauses = getWhenClauses(program);
  if (clauses.length === 0) return;

  const adapters = state(program).axes;
  const orderedAxes = new Set<Enum>(
    adapters.filter((adapter) => adapter.ordered).map((adapter) => adapter.enum),
  );
  const visibilityClasses = getVisibilityClasses(program);

  const conditions: { node: WhenClauseNode; condition: ScopeConditionSet }[] = [];
  for (const node of clauses) {
    const condition = getWhenCondition(program, node);
    if (!condition) continue;
    const literals = condition.groups.flat();
    const visibilityMember = literals.find((literal) => visibilityClasses.has(literal.member.enum));
    if (visibilityMember) {
      program.reportDiagnostic(
        createDiagnostic({
          code: "invalid-scope-condition",
          messageId: "visibility",
          format: { name: visibilityMember.member.enum.name },
          target: node,
        }),
      );
      continue;
    }
    const invalidRange = literals.find(
      (literal) => literal.relation !== undefined && !orderedAxes.has(literal.member.enum),
    );
    if (invalidRange) {
      program.reportDiagnostic(
        createDiagnostic({
          code: "invalid-scope-condition",
          messageId: "range",
          target: node,
        }),
      );
      continue;
    }
    conditions.push({ node, condition });
  }
  if (conditions.length === 0) return;

  const hierarchy = buildHierarchy(program, conditions);
  const enumerated = enumerateSelections(program, conditions, hierarchy);
  if (enumerated.exceeded) {
    program.reportDiagnostic(
      createDiagnostic({
        code: "scope-validation-limit-exceeded",
        format: { limit: String(maxSelections), count: String(enumerated.totalCount) },
        target: conditions[0].node,
      }),
    );
    return;
  }

  const selections = enumerated.selections;

  const reachable = new Set<number>();
  for (const selection of selections) {
    conditions.forEach(({ condition }, index) => {
      if (matchesScope(program, selection, condition)) reachable.add(index);
    });
  }
  conditions.forEach(({ node }, index) => {
    if (!reachable.has(index)) {
      program.reportDiagnostic(
        createDiagnostic({ code: "unreachable-scope-condition", target: node }),
      );
    }
  });

  validateOverrideAmbiguities(program, selections);

  const views = selections.map((selection) => createView(program, selection));
  state(program).views = views.sort((a, b) => a.name.localeCompare(b.name));
}

function validateOverrideAmbiguities(
  program: Program,
  selections: readonly (readonly EnumMember[])[],
): void {
  const store = getScopedMetadataStore(program);
  // Group override entries by (target, decoratorFqn), deduplicating multiple state writes
  // produced by the same decorator application node.
  const groups = new Map<string, { entries: ScopedDecoratorEntry[]; nodes: Set<Node> }>();
  const targetIds = new WeakMap<object, number>();
  let nextTargetId = 1;
  const idOf = (target: object) => {
    let id = targetIds.get(target);
    if (id === undefined) {
      id = nextTargetId++;
      targetIds.set(target, id);
    }
    return id;
  };

  for (const entry of store.allEntries) {
    if (entry.merge !== "override") continue;
    const key = `${idOf(entry.target)}|${entry.decoratorFqn}`;
    let group = groups.get(key);
    if (!group) {
      group = { entries: [], nodes: new Set() };
      groups.set(key, group);
    }
    if (!group.nodes.has(entry.node)) {
      group.nodes.add(entry.node);
      group.entries.push(entry);
    }
  }

  const reportedNodes = new Set<Node>();
  for (const { entries } of groups.values()) {
    if (entries.length < 2) continue;
    const checkedVectors = new Set<string>();
    for (const selection of selections) {
      const active: ScopedDecoratorEntry[] = [];
      let vector = "";
      for (const entry of entries) {
        if (matchesScope(program, selection, entry.condition)) {
          active.push(entry);
          vector += "1";
        } else {
          vector += "0";
        }
      }
      if (active.length < 2 || checkedVectors.has(vector)) continue;
      checkedVectors.add(vector);
      const { selected, ambiguous } = selectMostSpecific(
        program,
        active.map((entry) => ({ item: entry, condition: entry.condition })),
      );
      if (ambiguous && !reportedNodes.has(selected[0].node)) {
        reportedNodes.add(selected[0].node);
        const diagnostic = createDiagnostic({
          code: "ambiguous-scoped-value",
          format: { decorator: `@${selected[0].decoratorFqn}` },
          target: selected[0].node,
        });
        program.reportDiagnostic({
          ...diagnostic,
          message: `${diagnostic.message} (in scope view: ${viewName(selection)})`,
        });
      }
    }
  }
}

interface Hierarchy {
  readonly axisOf: (member: EnumMember) => Enum;
  readonly concrete: Map<Enum, EnumMember[]>;
}

function buildHierarchy(
  program: Program,
  conditions: readonly { condition: ScopeConditionSet }[],
): Hierarchy {
  const axes = new Map<EnumMember, Enum>();
  const visiting = new Set<EnumMember>();
  const axisOf = (member: EnumMember): Enum => {
    const cached = axes.get(member);
    if (cached) return cached;
    if (visiting.has(member)) {
      program.reportDiagnostic(
        createDiagnostic({ code: "invalid-scope-hierarchy", target: member }),
      );
      return member.enum;
    }
    visiting.add(member);
    const parents = getScopeParents(program, member);
    let axis = member.enum;
    if (parents.length > 0) {
      axis = axisOf(parents[0]);
      for (const parent of parents.slice(1)) {
        const other = axisOf(parent);
        if (other !== axis) {
          program.reportDiagnostic(
            createDiagnostic({
              code: "invalid-scope-hierarchy",
              messageId: "root",
              format: { member: memberName(member), first: axis.name, second: other.name },
              target: member,
            }),
          );
        }
      }
    }
    visiting.delete(member);
    axes.set(member, axis);
    return axis;
  };

  const members = new Set<EnumMember>();
  for (const [child, childParents] of program.stateMap(scopeParentKey) as Map<
    EnumMember,
    EnumMember[]
  >) {
    members.add(child);
    childParents.forEach((parent) => members.add(parent));
  }
  for (const { condition } of conditions) {
    for (const literal of condition.groups.flat()) members.add(literal.member);
  }
  for (const member of [...members]) {
    for (const sibling of axisOf(member).members.values()) members.add(sibling);
  }

  // Every declared scope member — including parent scopes — is concrete and selectable by default.
  const concrete = new Map<Enum, EnumMember[]>();
  for (const member of members) {
    const axis = axisOf(member);
    concrete.set(axis, [...(concrete.get(axis) ?? []), member]);
  }
  return { axisOf, concrete };
}

function enumerateSelections(
  program: Program,
  conditions: readonly { condition: ScopeConditionSet }[],
  hierarchy: Hierarchy,
): { selections: EnumMember[][]; exceeded: boolean; totalCount: number } {
  const adapters = state(program).axes;
  const axes = new Set<Enum>();
  for (const { condition } of conditions) {
    for (const literal of condition.groups.flat()) axes.add(hierarchy.axisOf(literal.member));
  }
  const implies = (member: EnumMember) =>
    adapters.flatMap((adapter) =>
      adapter.enum === member.enum ? (adapter.implied?.(member) ?? []) : [],
    );

  // Axes implied by another axis (e.g. dependency versions) follow that axis instead of
  // multiplying the views.
  const derived = new Set<Enum>();
  for (const axis of axes) {
    for (const member of hierarchy.concrete.get(axis) ?? []) {
      for (const implied of implies(member)) if (implied.enum !== axis) derived.add(implied.enum);
    }
  }
  for (const adapter of adapters) {
    if (adapter.members && axes.has(adapter.enum)) {
      hierarchy.concrete.set(adapter.enum, [...adapter.members]);
    }
  }

  let totalCount = 1;
  for (const axis of axes) {
    if (derived.has(axis)) continue;
    const count = (hierarchy.concrete.get(axis) ?? []).length;
    totalCount *= count;
    if (totalCount > maxSelections) {
      return { selections: [], exceeded: true, totalCount };
    }
  }

  let selections: EnumMember[][] = [[]];
  for (const axis of axes) {
    if (derived.has(axis)) continue;
    const members = hierarchy.concrete.get(axis) ?? [];
    selections = selections.flatMap((selection) => members.map((member) => [...selection, member]));
  }
  return {
    exceeded: false,
    totalCount,
    selections: selections.map((selection) => {
      const result = [...selection];
      for (const member of selection) {
        for (const implied of implies(member)) {
          if (!result.some((x) => x.enum === implied.enum)) result.push(implied);
        }
      }
      return result;
    }),
  };
}

function getVisibilityClasses(program: Program): Set<Enum> {
  const classes = new Set<Enum>([getLifecycleVisibilityEnum(program)]);
  navigateProgram(program, {
    modelProperty(property) {
      for (const visibilityClass of getRawVisibilityStore(program, property)?.keys() ?? []) {
        classes.add(visibilityClass);
      }
    },
  });
  return classes;
}

function createView(baseProgram: Program, selection: readonly EnumMember[]): ScopeView {
  const viewProgram = createProgramView(baseProgram, selection);
  let namespace: Namespace | undefined;
  return {
    name: viewName(selection),
    selections: selection,
    program: viewProgram,
    getGlobalNamespaceType() {
      if (namespace) return namespace;
      const mutators: MutatorWithNamespace[] = [];
      for (const adapter of state(baseProgram).axes) {
        if (!adapter.project) continue;
        const selected = selection.find((member) => member.enum === adapter.enum);
        if (!selected) continue;
        mutators.push(adapter.project(selected));
      }
      // Projections run in one pass: versioning state is keyed by canonical types, so a second
      // pass over already-projected clones would not recognize them.
      namespace =
        mutators.length === 0
          ? baseProgram.getGlobalNamespaceType()
          : (mutateSubgraphWithNamespace(
              baseProgram,
              mutators,
              baseProgram.getGlobalNamespaceType(),
            ).type as Namespace);
      return namespace;
    },
  };
}
