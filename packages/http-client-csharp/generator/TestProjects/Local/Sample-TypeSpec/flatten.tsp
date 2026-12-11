import "@typespec/http";
import "@azure-tools/typespec-client-generator-core";

namespace SampleTypeSpec;

using TypeSpec.Http;
using Azure.ClientGenerator.Core;

/** Explicitly flattened public leaves retain their nested JSON wire shape. */
model ExplicitFlattenModel {
  @Legacy.flattenProperty
  properties: ExplicitFlattenProperties;
}

model ExplicitFlattenProperties {
  name: string;
  count: int32;
}

model ChainedExplicitFlattenModel {
  @Legacy.flattenProperty
  details: ExplicitFlattenModel;
}

model UnflattenedModel {
  properties: ExplicitFlattenProperties;
}

@route("/explicit-flatten/chained")
@post
op roundTripChainedExplicitFlatten(
  @body body: ChainedExplicitFlattenModel,
): ChainedExplicitFlattenModel;

@route("/explicit-flatten/unmarked")
@post
op roundTripUnflattened(@body body: UnflattenedModel): UnflattenedModel;

@route("/explicit-flatten")
@post
op roundTripExplicitFlatten(@body body: ExplicitFlattenModel): ExplicitFlattenModel;

/** Coverage: optional/nullable wrappers × integer/fixed/extensible enum leaves. */
enum FlattenFixedState {
  Ready: "ready",
  Busy: "busy",
}

union FlattenExtensibleState {
  string,
  Ready: "ready",
  Busy: "busy",
}

model IntegerFlattenLeaf {
  value: int32;
}
model FixedEnumFlattenLeaf {
  value: FlattenFixedState;
}
model ExtensibleEnumFlattenLeaf {
  value: FlattenExtensibleState;
}

/** Missing optional nonnullable wrappers expose nullable public values. */
model OptionalIntegerFlattenModel {
  @Legacy.flattenProperty details?: IntegerFlattenLeaf;
  sibling?: string;
}
model OptionalFixedEnumFlattenModel {
  @Legacy.flattenProperty details?: FixedEnumFlattenLeaf;
  sibling?: string;
}
model OptionalExtensibleEnumFlattenModel {
  @Legacy.flattenProperty details?: ExtensibleEnumFlattenLeaf;
  sibling?: string;
}

/** Required nullable wrappers preserve explicit JSON null. */
model NullableIntegerFlattenModel {
  @Legacy.flattenProperty details: IntegerFlattenLeaf | null;
  sibling?: string;
}
model NullableFixedEnumFlattenModel {
  @Legacy.flattenProperty details: FixedEnumFlattenLeaf | null;
  sibling?: string;
}
model NullableExtensibleEnumFlattenModel {
  @Legacy.flattenProperty details: ExtensibleEnumFlattenLeaf | null;
  sibling?: string;
}

/** A required parent, optional child, and required nullable grandchild. */
model MixedIntegerFlattenSettings {
  @Legacy.flattenProperty payload: IntegerFlattenLeaf | null;
}
model MixedFixedEnumFlattenSettings {
  @Legacy.flattenProperty payload: FixedEnumFlattenLeaf | null;
}
model MixedExtensibleEnumFlattenSettings {
  @Legacy.flattenProperty payload: ExtensibleEnumFlattenLeaf | null;
}
model MixedIntegerFlattenDetails {
  @Legacy.flattenProperty settings?: MixedIntegerFlattenSettings;
}
model MixedFixedEnumFlattenDetails {
  @Legacy.flattenProperty settings?: MixedFixedEnumFlattenSettings;
}
model MixedExtensibleEnumFlattenDetails {
  @Legacy.flattenProperty settings?: MixedExtensibleEnumFlattenSettings;
}
model MixedIntegerFlattenModel {
  @Legacy.flattenProperty details: MixedIntegerFlattenDetails;
  sibling?: string;
}
model MixedFixedEnumFlattenModel {
  @Legacy.flattenProperty details: MixedFixedEnumFlattenDetails;
  sibling?: string;
}
model MixedExtensibleEnumFlattenModel {
  @Legacy.flattenProperty details: MixedExtensibleEnumFlattenDetails;
  sibling?: string;
}

/** Unmarked candidates stay nested here; opt-in behavior is covered by unit runtime fixtures. */
model AutomaticIntegerFlattenDetails {
  value: int32;
}
model AutomaticIntegerFlattenModel {
  details: AutomaticIntegerFlattenDetails;
}
model AutomaticChainedIntegerFlattenDetails {
  settings: IntegerFlattenLeaf;
}
model AutomaticChainedIntegerFlattenModel {
  details?: AutomaticChainedIntegerFlattenDetails;
}
model StaticHelperFlattenDetails {
  value: int32;
}
model StaticHelperFlattenModel {
  details: StaticHelperFlattenDetails;
}
model InternalSiblingFlattenDetails {
  value: int32;
}
model InternalSiblingFlattenModel {
  details: InternalSiblingFlattenDetails;
}
model PrivateSiblingFlattenDetails {
  value: int32;
}
model PrivateSiblingFlattenModel {
  details: PrivateSiblingFlattenDetails;
}

/** Unsupported controls, NOT implemented flattening scenarios. */
model OptionalNullableFlattenControl {
  @Legacy.flattenProperty details?: IntegerFlattenLeaf | null;
}
model ClearableMultipleLeavesFlattenControl {
  @Legacy.flattenProperty details?: ExplicitFlattenProperties;
}
model OptionalFlattenLeaf {
  value?: int32 | null;
}
model OptionalLeafFlattenControl {
  @Legacy.flattenProperty details: OptionalFlattenLeaf;
}

@route("/flatten/optional/integer")
@post
op roundTripOptionalIntegerFlatten(
  @body body: OptionalIntegerFlattenModel,
): OptionalIntegerFlattenModel;
@route("/flatten/optional/fixed-enum")
@post
op roundTripOptionalFixedEnumFlatten(
  @body body: OptionalFixedEnumFlattenModel,
): OptionalFixedEnumFlattenModel;
@route("/flatten/optional/extensible-enum")
@post
op roundTripOptionalExtensibleEnumFlatten(
  @body body: OptionalExtensibleEnumFlattenModel,
): OptionalExtensibleEnumFlattenModel;
@route("/flatten/nullable/integer")
@post
op roundTripNullableIntegerFlatten(
  @body body: NullableIntegerFlattenModel,
): NullableIntegerFlattenModel;
@route("/flatten/nullable/fixed-enum")
@post
op roundTripNullableFixedEnumFlatten(
  @body body: NullableFixedEnumFlattenModel,
): NullableFixedEnumFlattenModel;
@route("/flatten/nullable/extensible-enum")
@post
op roundTripNullableExtensibleEnumFlatten(
  @body body: NullableExtensibleEnumFlattenModel,
): NullableExtensibleEnumFlattenModel;
@route("/flatten/mixed/integer")
@post
op roundTripMixedIntegerFlatten(@body body: MixedIntegerFlattenModel): MixedIntegerFlattenModel;
@route("/flatten/mixed/fixed-enum")
@post
op roundTripMixedFixedEnumFlatten(
  @body body: MixedFixedEnumFlattenModel,
): MixedFixedEnumFlattenModel;
@route("/flatten/mixed/extensible-enum")
@post
op roundTripMixedExtensibleEnumFlatten(
  @body body: MixedExtensibleEnumFlattenModel,
): MixedExtensibleEnumFlattenModel;
@route("/flatten/automatic/integer")
@post
op roundTripAutomaticIntegerFlatten(
  @body body: AutomaticIntegerFlattenModel,
): AutomaticIntegerFlattenModel;
@route("/flatten/automatic/chained-integer")
@post
op roundTripAutomaticChainedIntegerFlatten(
  @body body: AutomaticChainedIntegerFlattenModel,
): AutomaticChainedIntegerFlattenModel;
@route("/flatten/automatic/static-helper")
@post
op roundTripStaticHelperFlatten(@body body: StaticHelperFlattenModel): StaticHelperFlattenModel;
@route("/flatten/automatic/internal-sibling")
@post
op roundTripInternalSiblingFlatten(
  @body body: InternalSiblingFlattenModel,
): InternalSiblingFlattenModel;
@route("/flatten/automatic/private-sibling")
@post
op roundTripPrivateSiblingFlatten(
  @body body: PrivateSiblingFlattenModel,
): PrivateSiblingFlattenModel;
@route("/flatten/control/optional-nullable")
@post
op roundTripOptionalNullableFlattenControl(
  @body body: OptionalNullableFlattenControl,
): OptionalNullableFlattenControl;
@route("/flatten/control/clearable-multiple-leaves")
@post
op roundTripClearableMultipleLeavesFlattenControl(
  @body body: ClearableMultipleLeavesFlattenControl,
): ClearableMultipleLeavesFlattenControl;
@route("/flatten/control/optional-leaf")
@post
op roundTripOptionalLeafFlattenControl(
  @body body: OptionalLeafFlattenControl,
): OptionalLeafFlattenControl;
