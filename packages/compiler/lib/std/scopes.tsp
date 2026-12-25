import "../../dist/src/lib/tsp-index.js";

using TypeSpec.Reflection;

namespace TypeSpec.Scopes;

/**
 * Declares a scope hierarchy edge: selecting `target` also satisfies conditions on `parent`.
 * A member can have several parents, possibly from another enum, as long as they share the
 * same root axis. Parent scopes remain concrete and selectable as views themselves.
 */
extern dec parent(target: EnumMember, parent: EnumMember);

/**
 * Assign an emitted target name for the decorated declaration or member without changing its
 * canonical TypeSpec or wire name. Read via `getName(program, target)` or `$.type.getName(target)`.
 */
auto dec name(target: unknown, name: valueof string);
