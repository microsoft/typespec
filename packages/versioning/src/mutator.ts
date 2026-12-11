import type {
  EnumMember,
  ModelProperty,
  Namespace,
  Operation,
  Program,
  Type,
} from "@typespec/compiler";
import {
  registerScopeViewAxis,
  type unsafe_MutatorWithNamespace as MutatorWithNamespace,
} from "@typespec/compiler/experimental";
import {
  getMadeOptionalOn,
  getMadeRequiredOn,
  getRenamedFrom,
  getReturnTypeChangedFrom,
  getTypeChangedFrom,
  getVersion,
} from "./decorators.js";
import { hasChangedOptionality } from "./optionality.js";
import type { Version } from "./types.js";
import { VersioningTimeline, type TimelineMoment } from "./versioning-timeline.js";
import {
  Availability,
  getAvailabilityMapInTimeline,
  getVersions,
  resolveVersions,
} from "./versioning.js";

/**
 * Register the version axes of a program with the conditional-scope views. Only root services
 * contribute an axis: dependency versions are implied by the root version and pinned
 * `@useDependency` versions are the only selectable member of their axis.
 * @internal
 */
export function registerVersioningScopeAxes(
  program: Program,
  namespaces: readonly Namespace[],
): void {
  const versioned = namespaces.filter((namespace) => getVersion(program, namespace));
  const dependencies = new Set<Namespace>();
  const pinnedDependencies = new Set<Namespace>();
  for (const namespace of namespaces) {
    for (const resolution of resolveVersions(program, namespace)) {
      for (const [dependency, version] of resolution.versions) {
        if (dependency === namespace) continue;
        dependencies.add(dependency);
        if (!resolution.rootVersion) {
          pinnedDependencies.add(dependency);
          registerScopeViewAxis(program, {
            enum: version.enumMember.enum,
            ordered: true,
            members: [version.enumMember],
          });
        }
      }
    }
  }
  for (const namespace of versioned) {
    if (!dependencies.has(namespace)) {
      registerRootAxis(program, namespace);
    } else if (!pinnedDependencies.has(namespace)) {
      const versionMap = getVersion(program, namespace);
      const first = versionMap?.getVersions()[0];
      if (first) {
        registerScopeViewAxis(program, {
          enum: first.enumMember.enum,
          ordered: true,
        });
      }
    }
  }
}

function registerRootAxis(program: Program, namespace: Namespace): void {
  const resolutions = resolveVersions(program, namespace).filter((x) => x.rootVersion);
  if (resolutions.length === 0) return;
  const timeline = new VersioningTimeline(
    program,
    resolutions.map((x) => x.versions),
  );
  const helper = new VersioningHelper(program, timeline);
  const byMember = new Map(resolutions.map((x) => [x.rootVersion!.enumMember, x] as const));
  const momentOf = (member: EnumMember) => timeline.get(byMember.get(member)!.rootVersion!);
  const namespaces = new Set(resolutions.flatMap((resolution) => [...resolution.versions.keys()]));
  const includes = (type: Type) => {
    if (type.kind === "Namespace") {
      for (const ns of namespaces) {
        for (let cur: Namespace | undefined = ns; cur; cur = cur.namespace) {
          if (cur === type) return true;
        }
      }
    }
    let owner = getVersions(program, type)[0];
    while (owner) {
      if (namespaces.has(owner)) return true;
      owner = owner.namespace;
    }
    return false;
  };
  registerScopeViewAxis(program, {
    enum: resolutions[0].rootVersion!.enumMember.enum,
    ordered: true,
    implied(member) {
      const resolution = byMember.get(member);
      return resolution ? [...resolution.versions.values()].map((x) => x.enumMember) : [];
    },
    project(member) {
      const mutator = createVersionMutator(helper, momentOf(member));
      return {
        ...Object.fromEntries(
          Object.entries(mutator).map(([kind, record]) => [
            kind,
            typeof record === "string"
              ? record
              : typeof record === "function"
                ? { filter: includes, mutate: record }
                : { ...record, filter: includes },
          ]),
        ),
        name: mutator.name,
      };
    },
  });
}

/**
 * Snapshot mutators for a service with its own declared versions.
 */
export interface VersionedMutators {
  /** Discriminant for a result containing one snapshot per root version. */
  readonly kind: "versioned";
  /** Newly allocated list in root version enum order; each entry selects its own dependency versions. */
  readonly snapshots: VersionSnapshotMutation[];
}

/** Mutator to mutate the service to the specific version. */
export interface VersionSnapshotMutation {
  /** Shared source metadata identifying the root version represented by this snapshot. */
  readonly version: Version;
  /** Mutation recipe to apply with the compiler's experimental namespace mutation API. */
  readonly mutator: MutatorWithNamespace;
}

/**
 * A single dependency-version snapshot for a service without its own versions.
 */
export interface TransientVersioningMutator {
  /** Discriminant for an unversioned root with versioned dependencies. */
  readonly kind: "transient";
  /** Mutation recipe applying the selected dependency versions without adding a root version. */
  readonly mutator: MutatorWithNamespace;
}

/**
 * Resolve the set of mutators needed to apply versioning to the service.
 * This constructs mutation recipes without modifying the source namespace.
 * Apply a recipe with `unsafe_mutateSubgraphWithNamespace` from
 * `@typespec/compiler/experimental` to obtain a snapshot with version-specific
 * names, types, optionality, and unavailable members removed.
 * @returns either:
 *   - VersionedMutators when the service is versioned.
 *   - TransientVersioningMutator when the service is not versioned but use specific version from another library.
 *   - undefined when neither the service nor its resolved dependencies are versioned.
 */
export function getVersioningMutators(
  program: Program,
  namespace: Namespace,
): VersionedMutators | TransientVersioningMutator | undefined {
  const versions = resolveVersions(program, namespace);
  const timeline = new VersioningTimeline(
    program,
    versions.map((x) => x.versions),
  );
  const helper = new VersioningHelper(program, timeline);
  if (
    versions.length === 1 &&
    versions[0].rootVersion === undefined &&
    versions[0].versions.size > 0
  ) {
    return {
      kind: "transient",
      mutator: createVersionMutator(
        helper,
        timeline.get(versions[0].versions.values().next().value!),
      ),
    };
  }
  const snapshots: VersionSnapshotMutation[] = versions
    .map((resolution) => {
      if (resolution.versions.size === 0) {
        return undefined;
      } else {
        return {
          version: resolution.rootVersion!,
          mutator: createVersionMutator(
            helper,
            timeline.get(resolution.versions.values().next().value!),
          ),
        };
      }
    })
    .filter((x) => x !== undefined);
  if (snapshots.length === 0) {
    return undefined;
  }
  return {
    kind: "versioned",
    snapshots,
  };
}

export function createVersionMutator(
  versioning: VersioningHelper,
  moment: TimelineMoment,
): MutatorWithNamespace {
  function deleteFromMap<T extends Map<string | symbol, NameableType>>(map: T) {
    for (const [name, type] of map) {
      if (!versioning.existsAtVersion(type, moment)) {
        map.delete(name);
      }
    }
  }
  function deleteFromArray<T extends Array<NameableType>>(array: T) {
    for (let i = array.length - 1; i >= 0; i--) {
      if (!versioning.existsAtVersion(array[i], moment)) {
        array.splice(i, 1);
      }
    }
  }

  function rename(original: NameableType, type: NameableType) {
    if (type.name !== undefined) {
      const nameAtVersion = versioning.getNameAtVersion(original, moment);
      if (nameAtVersion !== undefined && nameAtVersion !== type.name) {
        type.name = nameAtVersion;
      }
    }
  }
  return {
    name: `VersionSnapshot ${moment.name}`,
    Namespace: {
      mutate: (original, clone, p, realm) => {
        deleteFromMap(clone.models);
        deleteFromMap(clone.operations);
        deleteFromMap(clone.interfaces);
        deleteFromMap(clone.enums);
        deleteFromMap(clone.unions);
        deleteFromMap(clone.namespaces);
        deleteFromMap(clone.scalars);
      },
    },
    Interface: (original, clone, p, realm) => {
      rename(original, clone);
      deleteFromMap(clone.operations);
    },
    Model: (original, clone, p, realm) => {
      rename(original, clone);
      deleteFromMap(clone.properties);
      deleteFromArray(clone.derivedModels);
    },
    Union: (original, clone, p, realm) => {
      rename(original, clone);
      deleteFromMap(clone.variants);
    },
    UnionVariant: (original, clone, p, realm) => {
      rename(original, clone);
    },
    Enum: (original, clone, p, realm) => {
      rename(original, clone);
      deleteFromMap(clone.members);
    },
    Scalar: (original, clone, p, realm) => {
      rename(original, clone);
      deleteFromArray(clone.derivedScalars);
    },
    EnumMember: (original, clone, p, realm) => {
      rename(original, clone);
    },
    Operation: (original, clone, p, realm) => {
      rename(original, clone);
      const returnTypeAtVersion = versioning.getReturnTypeAtVersion(original, moment);
      if (returnTypeAtVersion !== clone.returnType) {
        clone.returnType = returnTypeAtVersion;
      }
    },
    Tuple: (original, clone, p, realm) => {},
    ModelProperty: (original, clone, p, realm) => {
      rename(original, clone);
      clone.optional = versioning.getOptionalAtVersion(original, moment);
      const typeAtVersion = versioning.getTypeAtVersion(original, moment);
      if (typeAtVersion !== clone.type) {
        clone.type = typeAtVersion;
      }
    },
  };
}

class VersioningHelper {
  #program: Program;
  #timeline: VersioningTimeline;

  constructor(program: Program, timeline: VersioningTimeline) {
    this.#program = program;
    this.#timeline = timeline;
  }

  existsAtVersion(type: Type, moment: TimelineMoment) {
    const availability = getAvailabilityMapInTimeline(this.#program, type, this.#timeline);
    if (!availability) return true;
    const isAvail = availability.get(moment)!;
    return isAvail === Availability.Added || isAvail === Availability.Available;
  }

  getNameAtVersion<T extends NameableType>(type: T, moment: TimelineMoment): T["name"] {
    const allValues = getRenamedFrom(this.#program, type);

    if (!allValues) return type.name;

    for (const val of allValues) {
      if (this.#timeline.isBefore(moment, val.version)) {
        return val.oldName;
      }
    }
    return type.name;
  }

  getTypeAtVersion(type: ModelProperty, moment: TimelineMoment): Type {
    const map = getTypeChangedFrom(this.#program, type);
    if (!map) return type.type;

    for (const [changedAtVersion, val] of map) {
      if (this.#timeline.isBefore(moment, changedAtVersion)) {
        return val;
      }
    }
    return type.type;
  }

  getReturnTypeAtVersion(type: Operation, moment: TimelineMoment): Type {
    const map = getReturnTypeChangedFrom(this.#program, type);
    if (!map) return type.returnType;

    for (const [changedAtVersion, val] of map) {
      if (this.#timeline.isBefore(moment, changedAtVersion)) {
        return val;
      }
    }
    return type.returnType;
  }
  getOptionalAtVersion(type: ModelProperty, moment: TimelineMoment): boolean {
    // Compare before creating the snapshot, whose optionality may legitimately
    // differ from its declaration because of versioning itself.
    if (hasChangedOptionality(type)) return type.optional;

    const optionalAt = getMadeOptionalOn(this.#program, type);
    const requiredAt = getMadeRequiredOn(this.#program, type);
    if (!optionalAt && !requiredAt) return type.optional;

    if (optionalAt) {
      if (this.#timeline.isBefore(moment, optionalAt)) {
        return false;
      } else {
        return true;
      }
    }
    if (requiredAt) {
      if (this.#timeline.isBefore(moment, requiredAt)) {
        return true;
      } else {
        return false;
      }
    }
    return type.optional;
  }
}

type NameableType = Type & { name?: string | symbol };
