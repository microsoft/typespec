// Copyright (c) Microsoft Corporation
// Licensed under the MIT License.

import { Realm } from "../experimental/realm.js";
import { isCompilerFeatureEnabled } from "./features.js";
import { getTypeName } from "./helpers/type-name-utils.js";
import { createDiagnostic } from "./messages.js";
import type { Program } from "./program.js";
import {
  SyntaxKind,
  type AugmentDecoratorStatementNode,
  type DecoratorExpressionNode,
  type DecoratorFunction,
  type Enum,
  type EnumMember,
  type Node,
  type Type,
  type WhenClauseNode,
} from "./types.js";

/**
 * One literal of a `when` clause: an enum member, or an open-ended range of an ordered axis.
 * @internal
 */
export interface ScopeCondition {
  readonly member: EnumMember;
  readonly relation?: "since" | "before";
}

/**
 * A resolved `when` clause in disjunctive normal form. `[[]]` is the always-true condition
 * used for unconditioned applications.
 * @internal
 */
export interface ScopeConditionSet {
  readonly groups: readonly (readonly ScopeCondition[])[];
}

/** How multiple active scoped applications of the same decorator combine. */
export type ScopableDecoratorMerge = "override" | "accumulate";

/** Opt-in configuration allowing an `extern dec` to be used with `when` clauses. */
export interface ScopableDecoratorConfig {
  readonly merge: ScopableDecoratorMerge;
}

/** One recorded scoped metadata entry captured during single-pass type checking. */
export interface ScopedDecoratorEntry {
  readonly node: DecoratorExpressionNode | AugmentDecoratorStatementNode;
  readonly decoratorFqn: string;
  readonly target: Type;
  readonly condition: ScopeConditionSet;
  readonly merge: ScopableDecoratorMerge;
  readonly stateKey: symbol;
  readonly value: unknown;
  readonly kind: "map" | "set";
}

/** @internal */
export interface ScopeAxisInfo {
  readonly enum: Enum;
  readonly ordered?: boolean;
  readonly members?: readonly EnumMember[];
  readonly implied?: (member: EnumMember) => readonly EnumMember[];
}

interface ScopedMetadataStore {
  readonly mapEntries: Map<symbol, Map<Type, ScopedDecoratorEntry[]>>;
  readonly setEntries: Map<symbol, Map<Type, ScopedDecoratorEntry[]>>;
  readonly allEntries: ScopedDecoratorEntry[];
  readonly clauses: Set<WhenClauseNode>;
}

export const scopeParentKey = Symbol.for("TypeSpec.Scopes.parent");

const alwaysTrue: ScopeConditionSet = { groups: [[]] };
const conditionCache = new WeakMap<Program, Map<WhenClauseNode, ScopeConditionSet | null>>();

// Shared through the global symbol registry so libraries and the playground share registrations
// even if separate copies of @typespec/compiler are loaded.
const scopableDecorators: WeakMap<DecoratorFunction, ScopableDecoratorConfig> = ((
  globalThis as any
)[Symbol.for("TypeSpec.scopableDecorators")] ??= new WeakMap());

const metadataStores: WeakMap<Program, ScopedMetadataStore> = ((globalThis as any)[
  Symbol.for("TypeSpec.scopedMetadataStores")
] ??= new WeakMap());

const axisRegistry: WeakMap<Program, ScopeAxisInfo[]> = ((globalThis as any)[
  Symbol.for("TypeSpec.scopeAxisRegistry")
] ??= new WeakMap());

const viewCache: WeakMap<Program, Map<string, Program>> = ((globalThis as any)[
  Symbol.for("TypeSpec.programViews")
] ??= new WeakMap());

const viewMetadata: WeakMap<Program, { base: Program; selection: readonly EnumMember[] }> = ((
  globalThis as any
)[Symbol.for("TypeSpec.programViewMetadata")] ??= new WeakMap());

/**
 * Opt an `extern dec` implementation into supporting `when` clauses.
 *
 * Scopable `extern dec`s must only record metadata into `stateMap`/`stateSet` (never mutate
 * canonical `Type` structure or names). `auto dec`s are automatically scopable with `override`.
 */
export function registerScopableDecorator(
  impl: DecoratorFunction,
  config: Partial<ScopableDecoratorConfig> = {},
): void {
  scopableDecorators.set(impl, { merge: config.merge ?? "override" });
}

/** @internal */
export function getScopableDecoratorConfig(
  impl: DecoratorFunction,
): ScopableDecoratorConfig | undefined {
  return scopableDecorators.get(impl);
}

/** @internal */
export function registerScopeAxisInfo(program: Program, axis: ScopeAxisInfo): void {
  const base = getBaseProgram(program);
  let axes = axisRegistry.get(base);
  if (!axes) {
    axes = [];
    axisRegistry.set(base, axes);
  }
  axes.push(axis);
}

/** @internal */
export function getScopeAxisInfos(program: Program): readonly ScopeAxisInfo[] {
  return axisRegistry.get(getBaseProgram(program)) ?? [];
}

/** @internal */
export function getScopedMetadataStore(program: Program): ScopedMetadataStore {
  const base = getBaseProgram(program);
  let store = metadataStores.get(base);
  if (!store) {
    store = {
      mapEntries: new Map(),
      setEntries: new Map(),
      allEntries: [],
      clauses: new Set(),
    };
    metadataStores.set(base, store);
  }
  return store;
}

/** @internal */
export function getBaseProgram(program: Program): Program {
  return viewMetadata.get(program)?.base ?? program;
}

/**
 * The enum members selecting the scope view of `program`, or an empty array for the default
 * canonical program.
 */
export function getProgramViewSelection(program: Program): readonly EnumMember[] {
  return viewMetadata.get(program)?.selection ?? [];
}

/**
 * Resolve a `when` clause. Diagnostics are reported once per program; an invalid or disabled
 * clause resolves to `undefined`.
 * @internal
 */
export function getWhenCondition(
  program: Program,
  when: WhenClauseNode,
): ScopeConditionSet | undefined {
  const base = getBaseProgram(program);
  getScopedMetadataStore(base).clauses.add(when);
  let cache = conditionCache.get(base);
  if (!cache) {
    cache = new Map();
    conditionCache.set(base, cache);
  }
  if (!cache.has(when)) {
    cache.set(when, null);
    cache.set(when, resolveWhenClause(base, when) ?? null);
  }
  return cache.get(when) ?? undefined;
}

function resolveWhenClause(program: Program, when: WhenClauseNode): ScopeConditionSet | undefined {
  if (!isCompilerFeatureEnabled(program, "scoped-decorators", when)) {
    program.reportDiagnostic(createDiagnostic({ code: "scoped-decorator-disabled", target: when }));
    return undefined;
  }
  const resolveMember = (node: Node) =>
    program.checker.getTypeForNode(
      node.kind === SyntaxKind.Identifier || node.kind === SyntaxKind.MemberExpression
        ? { ...node, kind: SyntaxKind.TypeReference, target: node, arguments: [] }
        : node,
    );
  const conditions: ScopeCondition[] = [];
  for (const condition of when.conditions) {
    if (condition.kind !== SyntaxKind.CallExpression) {
      const member = resolveMember(condition);
      if (member.kind !== "EnumMember") {
        program.reportDiagnostic(
          createDiagnostic({ code: "invalid-scope-condition", target: condition }),
        );
        return undefined;
      }
      conditions.push({ member });
      continue;
    }
    const name = condition.target.kind === SyntaxKind.Identifier ? condition.target.sv : "";
    if (name !== "since" && name !== "before") {
      program.reportDiagnostic(
        createDiagnostic({
          code: "unknown-when-filter",
          format: { name, expected: "enum member, since, before" },
          target: condition.target,
        }),
      );
      return undefined;
    }
    const member =
      condition.arguments.length === 1 ? resolveMember(condition.arguments[0]) : undefined;
    if (member?.kind !== "EnumMember") {
      program.reportDiagnostic(
        createDiagnostic({ code: "invalid-scope-condition", target: condition }),
      );
      return undefined;
    }
    conditions.push({ member, relation: name });
  }
  const groups: ScopeCondition[][] = [[]];
  for (let i = 0; i < conditions.length; i++) {
    if (i > 0 && (when.operators?.[i - 1] ?? "|") === "|") groups.push([]);
    groups[groups.length - 1].push(conditions[i]);
  }
  return { groups };
}

/**
 * Create a lightweight recording `Program` facade that captures `stateMap`/`stateSet` writes
 * from one conditioned decorator execution without mutating the canonical program.
 * @internal
 */
export function createScopedRecordingProgram(baseProgram: Program): {
  readonly program: Program;
  readonly recordedMaps: Map<symbol, Map<Type, unknown>>;
  readonly recordedSets: Map<symbol, Set<Type>>;
} {
  const recordedMaps = new Map<symbol, Map<Type, unknown>>();
  const recordedSets = new Map<symbol, Set<Type>>();
  const program: Program = Object.create(baseProgram, {
    stateMap: {
      value(key: symbol) {
        let map = recordedMaps.get(key);
        if (!map) {
          map = new Map<Type, unknown>();
          recordedMaps.set(key, map);
        }
        return map;
      },
    },
    stateSet: {
      value(key: symbol) {
        let set = recordedSets.get(key);
        if (!set) {
          set = new Set<Type>();
          recordedSets.set(key, set);
        }
        return set;
      },
    },
    stateMaps: {
      get() {
        return recordedMaps;
      },
    },
    stateSets: {
      get() {
        return recordedSets;
      },
    },
  });
  return { program, recordedMaps, recordedSets };
}

/**
 * Store stateMap/stateSet writes captured from a conditioned decorator application.
 * @internal
 */
export function recordScopedDecoratorWrites(
  program: Program,
  node: DecoratorExpressionNode | AugmentDecoratorStatementNode,
  decoratorFqn: string,
  condition: ScopeConditionSet,
  merge: ScopableDecoratorMerge,
  recordedMaps: Map<symbol, Map<Type, unknown>>,
  recordedSets: Map<symbol, Set<Type>>,
): void {
  const store = getScopedMetadataStore(program);
  for (const [stateKey, map] of recordedMaps) {
    let byTarget = store.mapEntries.get(stateKey);
    if (!byTarget) {
      byTarget = new Map();
      store.mapEntries.set(stateKey, byTarget);
    }
    for (const [target, value] of map) {
      const entry: ScopedDecoratorEntry = {
        node,
        decoratorFqn,
        target,
        condition,
        merge,
        stateKey,
        value,
        kind: "map",
      };
      let list = byTarget.get(target);
      if (!list) {
        list = [];
        byTarget.set(target, list);
      }
      list.push(entry);
      store.allEntries.push(entry);
    }
  }
  for (const [stateKey, set] of recordedSets) {
    let byTarget = store.setEntries.get(stateKey);
    if (!byTarget) {
      byTarget = new Map();
      store.setEntries.set(stateKey, byTarget);
    }
    for (const target of set) {
      const entry: ScopedDecoratorEntry = {
        node,
        decoratorFqn,
        target,
        condition,
        merge,
        stateKey,
        value: true,
        kind: "set",
      };
      let list = byTarget.get(target);
      if (!list) {
        list = [];
        byTarget.set(target, list);
      }
      list.push(entry);
      store.allEntries.push(entry);
    }
  }
}

/**
 * Copy recorded scoped metadata entries from `source` to `target` (e.g. for `op a is b`
 * signature reuse).
 * @internal
 */
export function copyScopedMetadata(program: Program, source: Type, target: Type): void {
  const store = getScopedMetadataStore(program);
  for (const byTarget of store.mapEntries.values()) {
    const entries = byTarget.get(source);
    if (!entries?.length) continue;
    let targetList = byTarget.get(target);
    if (!targetList) {
      targetList = [];
      byTarget.set(target, targetList);
    }
    for (const entry of entries) {
      const copied: ScopedDecoratorEntry = { ...entry, target };
      targetList.push(copied);
      store.allEntries.push(copied);
    }
  }
  for (const byTarget of store.setEntries.values()) {
    const entries = byTarget.get(source);
    if (!entries?.length) continue;
    let targetList = byTarget.get(target);
    if (!targetList) {
      targetList = [];
      byTarget.set(target, targetList);
    }
    for (const entry of entries) {
      const copied: ScopedDecoratorEntry = { ...entry, target };
      targetList.push(copied);
      store.allEntries.push(copied);
    }
  }
}

/**
 * Inspect all scoped decorator entries recorded on `target` for a given state key or auto
 * decorator FQN. Intended for multi-version SDK emitters and tooling introspection.
 */
export function getScopedDecoratorEntries(
  program: Program,
  keyOrFqn: symbol | string,
  target: Type,
): readonly ScopedDecoratorEntry[] {
  const store = getScopedMetadataStore(program);
  const key = typeof keyOrFqn === "string" ? Symbol.for(`dec:${keyOrFqn}`) : keyOrFqn;
  const resolved = Realm.sourceOf(target);
  const mapList = store.mapEntries.get(key)?.get(resolved) ?? [];
  const setList = store.setEntries.get(key)?.get(resolved) ?? [];
  if (mapList.length === 0) return setList;
  if (setList.length === 0) return mapList;
  return [...mapList, ...setList];
}

/** Direct parents declared with `@Scopes.parent`. */
export function getScopeParents(program: Program, member: EnumMember): readonly EnumMember[] {
  const base = getBaseProgram(program);
  return (base.stateMap(scopeParentKey).get(member) as EnumMember[] | undefined) ?? [];
}

/** The member and every transitive parent. */
export function getScopeAncestors(program: Program, member: EnumMember): Set<EnumMember> {
  const result = new Set<EnumMember>();
  const visit = (current: EnumMember) => {
    if (result.has(current)) return;
    result.add(current);
    for (const parent of getScopeParents(program, current)) visit(parent);
  };
  visit(member);
  return result;
}

function indexOf(member: EnumMember): number {
  return [...member.enum.members.values()].indexOf(member);
}

function matchesCondition(
  program: Program,
  selection: readonly EnumMember[],
  condition: ScopeCondition,
): boolean {
  if (condition.relation) {
    const selected = selection.find((x) => x.enum === condition.member.enum);
    if (selected === undefined) return false;
    return condition.relation === "since"
      ? indexOf(selected) >= indexOf(condition.member)
      : indexOf(selected) < indexOf(condition.member);
  }
  return selection.some((selected) => getScopeAncestors(program, selected).has(condition.member));
}

/** @internal */
export function matchesScope(
  program: Program,
  selection: readonly EnumMember[],
  set: ScopeConditionSet,
): boolean {
  return set.groups.some((group) =>
    group.every((condition) => matchesCondition(program, selection, condition)),
  );
}

/** Interval of member indexes on an ordered axis; versions are open-ended. */
function interval(condition: ScopeCondition): [number, number] {
  const index = indexOf(condition.member);
  switch (condition.relation) {
    case "since":
      return [index, Infinity];
    case "before":
      return [0, index];
    default:
      return [index, index + 1];
  }
}

function literalImplies(program: Program, a: ScopeCondition, b: ScopeCondition): boolean {
  if (!a.relation && !b.relation) return getScopeAncestors(program, a.member).has(b.member);
  if (a.member.enum !== b.member.enum) return false;
  const [aStart, aEnd] = interval(a);
  const [bStart, bEnd] = interval(b);
  return aStart >= bStart && aEnd <= bEnd;
}

/**
 * Sound, syntactic implication between conditions. It depends only on the conditions, the
 * declared hierarchy and member order, never on which views currently exist.
 * @internal
 */
export function conditionImplies(
  program: Program,
  a: ScopeConditionSet,
  b: ScopeConditionSet,
): boolean {
  return a.groups.every((left) =>
    b.groups.some((right) =>
      right.every((literal) =>
        left.some((candidate) => literalImplies(program, candidate, literal)),
      ),
    ),
  );
}

/**
 * Choose among active applications of the same `override` decorator: the unique most specific
 * condition wins and an unconditioned application acts as the always-true default.
 * @internal
 */
export function selectMostSpecific<T>(
  program: Program,
  entries: readonly { readonly item: T; readonly condition?: ScopeConditionSet }[],
): { readonly selected: readonly T[]; readonly ambiguous: boolean } {
  if (entries.every((entry) => entry.condition === undefined)) {
    return { selected: entries.map((entry) => entry.item), ambiguous: false };
  }
  const condition = (entry: (typeof entries)[number]) => entry.condition ?? alwaysTrue;
  const winners = entries.filter((winner) =>
    entries.every(
      (other) =>
        other === winner ||
        (conditionImplies(program, condition(winner), condition(other)) &&
          !conditionImplies(program, condition(other), condition(winner))),
    ),
  );
  if (winners.length === 1) return { selected: [winners[0].item], ambiguous: false };
  const last = [...entries].reverse().find((entry) => entry.condition !== undefined)!;
  return { selected: [last.item], ambiguous: true };
}

function expandSelection(
  baseProgram: Program,
  selection: readonly EnumMember[],
): readonly EnumMember[] {
  const axes = getScopeAxisInfos(baseProgram);
  const result: EnumMember[] = [];
  const add = (member: EnumMember) => {
    if (!result.includes(member)) result.push(member);
  };
  for (const member of selection) add(member);
  for (const member of [...result]) {
    for (const axis of axes) {
      if (axis.enum === member.enum && axis.implied) {
        for (const implied of axis.implied(member)) {
          if (!result.some((existing) => existing.enum === implied.enum)) {
            add(implied);
          }
        }
      }
    }
  }
  return result;
}

function resolveEntriesValue(
  baseProgram: Program,
  selection: readonly EnumMember[],
  entries: readonly ScopedDecoratorEntry[],
  baseValue: unknown,
): unknown {
  const active = entries.filter((entry) => matchesScope(baseProgram, selection, entry.condition));
  if (active.length === 0) return baseValue;
  if (active[0].merge === "accumulate") {
    const baseItems = Array.isArray(baseValue)
      ? baseValue
      : baseValue !== undefined
        ? [baseValue]
        : [];
    const scopedItems = active.flatMap((entry) =>
      Array.isArray(entry.value) ? entry.value : [entry.value],
    );
    return [...baseItems, ...scopedItems];
  }
  const { selected } = selectMostSpecific(
    baseProgram,
    active.map((entry) => ({ item: entry, condition: entry.condition })),
  );
  return selected[0].value;
}

class ScopedStateMapView<V> implements Map<Type, V> {
  #baseProgram: Program;
  #selection: readonly EnumMember[];
  #key: symbol;
  #baseMap: Map<Type, V>;
  #localMap: Map<Type, V>;

  constructor(
    baseProgram: Program,
    selection: readonly EnumMember[],
    key: symbol,
    baseMap: Map<Type, V>,
    localMap: Map<Type, V>,
  ) {
    this.#baseProgram = baseProgram;
    this.#selection = selection;
    this.#key = key;
    this.#baseMap = baseMap;
    this.#localMap = localMap;
  }

  get(target: Type): V | undefined {
    if (this.#localMap.has(target)) return this.#localMap.get(target);
    const source = Realm.sourceOf(target);
    let baseValue = this.#baseMap.get(target);
    if (baseValue === undefined && source !== target) {
      baseValue = this.#baseMap.get(source);
    }
    const store = getScopedMetadataStore(this.#baseProgram);
    const byTarget = store.mapEntries.get(this.#key);
    const entries =
      byTarget?.get(source) ?? (target !== source ? byTarget?.get(target) : undefined);
    if (!entries?.length) return baseValue;
    return resolveEntriesValue(this.#baseProgram, this.#selection, entries, baseValue) as
      V | undefined;
  }

  has(target: Type): boolean {
    return this.get(target) !== undefined;
  }

  set(target: Type, value: V): this {
    this.#localMap.set(target, value);
    return this;
  }

  delete(target: Type): boolean {
    return this.#localMap.delete(target);
  }

  clear(): void {
    this.#localMap.clear();
  }

  #allKeys(): Set<Type> {
    const keys = new Set<Type>();
    for (const k of this.#localMap.keys()) keys.add(k);
    for (const k of this.#baseMap.keys()) keys.add(k);
    const scopedByTarget = getScopedMetadataStore(this.#baseProgram).mapEntries.get(this.#key);
    if (scopedByTarget) {
      for (const k of scopedByTarget.keys()) {
        if (this.has(k)) keys.add(k);
      }
    }
    return keys;
  }

  get size(): number {
    return this.#allKeys().size;
  }

  *entries(): MapIterator<[Type, V]> {
    for (const key of this.#allKeys()) {
      const value = this.get(key);
      if (value !== undefined) yield [key, value];
    }
  }

  *keys(): MapIterator<Type> {
    for (const [key] of this.entries()) yield key;
  }

  *values(): MapIterator<V> {
    for (const [, value] of this.entries()) yield value;
  }

  forEach(cb: (value: V, key: Type, map: Map<Type, V>) => void, thisArg?: any): void {
    for (const [key, value] of this.entries()) {
      cb.call(thisArg, value, key, this);
    }
  }

  [Symbol.iterator](): MapIterator<[Type, V]> {
    return this.entries();
  }

  [Symbol.toStringTag] = "StateMap";
}

class ScopedStateSetView implements Set<Type> {
  #baseProgram: Program;
  #selection: readonly EnumMember[];
  #key: symbol;
  #baseSet: Set<Type>;
  #localSet: Set<Type>;

  constructor(
    baseProgram: Program,
    selection: readonly EnumMember[],
    key: symbol,
    baseSet: Set<Type>,
    localSet: Set<Type>,
  ) {
    this.#baseProgram = baseProgram;
    this.#selection = selection;
    this.#key = key;
    this.#baseSet = baseSet;
    this.#localSet = localSet;
  }

  has(target: Type): boolean {
    if (this.#localSet.has(target) || this.#baseSet.has(target)) return true;
    const source = Realm.sourceOf(target);
    if (source !== target && this.#baseSet.has(source)) return true;
    const byTarget = getScopedMetadataStore(this.#baseProgram).setEntries.get(this.#key);
    const entries =
      byTarget?.get(source) ?? (target !== source ? byTarget?.get(target) : undefined);
    return (
      entries?.some((entry) => matchesScope(this.#baseProgram, this.#selection, entry.condition)) ??
      false
    );
  }

  add(target: Type): this {
    this.#localSet.add(target);
    return this;
  }

  delete(target: Type): boolean {
    return this.#localSet.delete(target);
  }

  clear(): void {
    this.#localSet.clear();
  }

  #allValues(): Set<Type> {
    const values = new Set<Type>();
    for (const v of this.#localSet) values.add(v);
    for (const v of this.#baseSet) values.add(v);
    const scopedByTarget = getScopedMetadataStore(this.#baseProgram).setEntries.get(this.#key);
    if (scopedByTarget) {
      for (const v of scopedByTarget.keys()) {
        if (this.has(v)) values.add(v);
      }
    }
    return values;
  }

  get size(): number {
    return this.#allValues().size;
  }

  *values(): SetIterator<Type> {
    for (const v of this.#allValues()) yield v;
  }

  *keys(): SetIterator<Type> {
    yield* this.values();
  }

  *entries(): SetIterator<[Type, Type]> {
    for (const v of this.values()) yield [v, v];
  }

  forEach(cb: (value: Type, value2: Type, set: Set<Type>) => void, thisArg?: any): void {
    for (const v of this.values()) cb.call(thisArg, v, v, this);
  }

  [Symbol.iterator](): SetIterator<Type> {
    return this.values();
  }

  [Symbol.toStringTag] = "StateSet";
}

/**
 * Create (or return the cached) lightweight `Program` view whose metadata accessors
 * (`stateMap`, `stateSet`, `getName`, `getDoc`, `getTags`, `getAutoDecoratorValue`, TypeKit `$`)
 * resolve `when`-scoped decorators for `selection` without mutating or cloning the type graph.
 */
export function createProgramView(
  program: Program,
  selection: readonly (EnumMember | string)[],
): Program {
  const baseProgram = getBaseProgram(program);
  const resolvedMembers: EnumMember[] = [];
  for (const item of selection) {
    if (typeof item === "string") {
      const [type] = baseProgram.resolveTypeReference(item);
      if (type?.kind === "EnumMember") resolvedMembers.push(type);
    } else {
      resolvedMembers.push(item);
    }
  }
  const expanded = expandSelection(baseProgram, resolvedMembers);
  if (expanded.length === 0) return baseProgram;

  const cacheKey = expanded
    .map((m) => getTypeName(m))
    .sort()
    .join("|");
  let perProgram = viewCache.get(baseProgram);
  if (!perProgram) {
    perProgram = new Map();
    viewCache.set(baseProgram, perProgram);
  }
  const cached = perProgram.get(cacheKey);
  if (cached) return cached;

  const localStateMaps = new Map<symbol, Map<Type, unknown>>();
  const localStateSets = new Map<symbol, Set<Type>>();

  const getScopedStateMap = (key: symbol): Map<Type, any> => {
    let local = localStateMaps.get(key);
    if (!local) {
      local = new Map();
      localStateMaps.set(key, local);
    }
    return new ScopedStateMapView(baseProgram, expanded, key, baseProgram.stateMap(key), local);
  };

  const getScopedStateSet = (key: symbol): Set<Type> => {
    let local = localStateSets.get(key);
    if (!local) {
      local = new Set();
      localStateSets.set(key, local);
    }
    return new ScopedStateSetView(baseProgram, expanded, key, baseProgram.stateSet(key), local);
  };

  const view: Program = Object.create(baseProgram, {
    // Own properties so TypeKit (`Object.hasOwn(arg, "projectRoot")`) recognizes the view as a
    // Program and allocates its own isolated default realm instead of inheriting baseProgram's.
    projectRoot: {
      value: baseProgram.projectRoot,
      enumerable: true,
    },
    [Symbol.for("TypeSpec.Typekit.DEFAULT_TYPEKIT_REALM")]: {
      value: undefined,
      writable: true,
      configurable: true,
    },
    stateMap: {
      value: getScopedStateMap,
    },
    stateSet: {
      value: getScopedStateSet,
    },
    stateMaps: {
      get() {
        const result = new Map<symbol, Map<Type, unknown>>();
        const store = getScopedMetadataStore(baseProgram);
        for (const key of new Set([
          ...baseProgram.stateMaps.keys(),
          ...store.mapEntries.keys(),
          ...localStateMaps.keys(),
        ])) {
          result.set(key, getScopedStateMap(key));
        }
        return result;
      },
    },
    stateSets: {
      get() {
        const result = new Map<symbol, Set<Type>>();
        const store = getScopedMetadataStore(baseProgram);
        for (const key of new Set([
          ...baseProgram.stateSets.keys(),
          ...store.setEntries.keys(),
          ...localStateSets.keys(),
        ])) {
          result.set(key, getScopedStateSet(key));
        }
        return result;
      },
    },
  });

  viewMetadata.set(view, { base: baseProgram, selection: expanded });
  perProgram.set(cacheKey, view);
  return view;
}
