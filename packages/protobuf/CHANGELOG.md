# Change Log - @typespec/protobuf

## 0.89.0

No changes, version bump only.

## 0.88.0

### Features

- [#12131](https://github.com/microsoft/typespec/pull/12131) Add `LongRunningOperation<Response, Metadata>` for long-running operations ([AIP-151](https://google.aip.dev/151)), and `WellKnown.Operation`. An operation that returns `LongRunningOperation` returns a `google.longrunning.Operation`, and the emitter writes its response and metadata types in the method's `google.longrunning.operation_info` option.
  
  ```tsp
  importBooks(...ImportBooksRequest): LongRunningOperation<ImportBooksResponse, ImportBooksMetadata>;
  ```
  
  ```proto
  rpc ImportBooks(ImportBooksRequest) returns (google.longrunning.Operation) {
    option (google.longrunning.operation_info) = {
      response_type: "ImportBooksResponse"
      metadata_type: "ImportBooksMetadata"
    };
  }
  ```

### Bug Fixes

- [#12191](https://github.com/microsoft/typespec/pull/12191) An object value, such as an `@opExample` or `const` value, can now fill a `Map<Key, Value>`: `Map` is a `Record` of its values. The emitted `map` is unchanged.


## 0.87.0

### Features

- [#12103](https://github.com/microsoft/typespec/pull/12103) Add an opt-in `enum-value-prefix: enum-name` emitter option to prefix enum values with the enum name in `UPPER_SNAKE_CASE`, without repeating the prefix in TypeSpec members.
  
  ```yaml
  options:
    "@typespec/protobuf":
      enum-value-prefix: enum-name
  ```
  
  For example, the `Shipped: 2` member of `OrderState` emits `ORDER_STATE_SHIPPED = 2`. Already-prefixed names are preserved, and collisions in the emitted package scope are reported as errors identifying the original conflicting symbol.
  
  Existing output remains unchanged by default. Enum members and numeric values remain explicit; this option does not add an `Unspecified` member or infer numbers.
- [#12106](https://github.com/microsoft/typespec/pull/12106) Support `oneof` from named unions. `@field` can now be applied to union variants. An optional property of a named union type without `@field` is emitted inline as a `oneof` that shares the containing message's field indices; a property with `@field` refers to a wrapper message containing a `oneof value`.
  
  ```tsp
  union Payment {
    @field(10) card: CardPayment,
    @field(11) bank_transfer: BankTransfer,
  }
  
  model Order {
    @field(1) id: string;
    payment?: Payment; // oneof payment { CardPayment card = 10; BankTransfer bank_transfer = 11; }
  }
  ```

### Bug Fixes

- [#11960](https://github.com/microsoft/typespec/pull/11960) Prevent TypeSpec-authored paths from escaping template and emitter output directories.
- [#12106](https://github.com/microsoft/typespec/pull/12106) Report an error when two fields of the same message use the same field index or name, instead of emitting an invalid Protobuf file.


## 0.86.0

### Bug Fixes

- [#11590](https://github.com/microsoft/typespec/pull/11590) Exclude build artifacts from published packages


## 0.85.0

No changes, version bump only.

## 0.84.0

No changes, version bump only.

## 0.83.0

No changes, version bump only.

## 0.82.0

### Features

- [#10598](https://github.com/microsoft/typespec/pull/10598) Map TypeSpec optionality (`?`) to protobuf `optional` where appropriate.
  
  - `optional` is applied to fields with protobuf scalar types to set explicit presence.
  - `optional` is _not_ applied to fields with message types, because they _always_ have explicit presence.
  - Attempting to convert a TypeSpec optional property where the type is an array or `Protobuf.Map` instance produces a warning, because protobuf cannot differentiate between "empty" and "unset" `repeated`/`map`-typed fields.


## 0.81.0

No changes, version bump only.

## 0.80.0

### Bump dependencies

- [#9838](https://github.com/microsoft/typespec/pull/9838) Upgrade dependencies


## 0.79.0

No changes, version bump only.

## 0.78.0

### Bump dependencies

- [#9223](https://github.com/microsoft/typespec/pull/9223) Upgrade dependencies


## 0.77.0

### Bump dependencies

- [#9046](https://github.com/microsoft/typespec/pull/9046) Upgrade dependencies


## 0.76.0

### Bump dependencies

- [#8823](https://github.com/microsoft/typespec/pull/8823) Upgrade dependencies


## 0.75.0

No changes, version bump only.

## 0.74.0

### Bump dependencies

- [#8317](https://github.com/microsoft/typespec/pull/8317) Upgrade dependencies


## 0.73.0

### Bump dependencies

- [#7978](https://github.com/microsoft/typespec/pull/7978) Upgrade dependencies


## 0.72.0

### Bump dependencies

- [#7674](https://github.com/microsoft/typespec/pull/7674) Upgrade dependencies


## 0.71.0

No changes, version bump only.

## 0.70.0

### Features

- [#7199](https://github.com/microsoft/typespec/pull/7199) Add "capitalize" string helper to compiler


## 0.69.0

### Bug Fixes

- [#7069](https://github.com/microsoft/typespec/pull/7069) Handle types without node


## 0.68.0

### Bump dependencies

- [#6595](https://github.com/microsoft/typespec/pull/6595) Upgrade dependencies


## 0.67.0

### Features

- [#6327](https://github.com/microsoft/typespec/pull/6327) Remove reference to delete projection feature

### Bump dependencies

- [#6266](https://github.com/microsoft/typespec/pull/6266) Update dependencies

### Bug Fixes

- [#6411](https://github.com/microsoft/typespec/pull/6411) Add support for new `dryRun` emitter option


## 0.66.0

No changes, version bump only.

## 0.65.0

### Bump dependencies

- [#5690](https://github.com/microsoft/typespec/pull/5690) Upgrade dependencies


## 0.64.0

No changes, version bump only.

## 0.63.0

No changes, version bump only.

## 0.62.0

### Bump dependencies

- [#4679](https://github.com/microsoft/typespec/pull/4679) Upgrade dependencies - October 2024


## 0.61.0

### Bump dependencies

- [#4424](https://github.com/microsoft/typespec/pull/4424) Bump dependencies


## 0.60.0

### Features

- [#4139](https://github.com/microsoft/typespec/pull/4139) Internals: Migrate to new api for declaring decorator implementation


## 0.59.0

### Bug Fixes

- [#3933](https://github.com/microsoft/typespec/pull/3933) Fix some diagnostic not showing the right message

### Bump dependencies

- [#3948](https://github.com/microsoft/typespec/pull/3948) Update dependencies


## 0.58.0

### Bump dependencies

- [#3718](https://github.com/microsoft/typespec/pull/3718) Dependency updates July 2024


## 0.57.0

### Bug Fixes

- [#3022](https://github.com/microsoft/typespec/pull/3022) Update to support new value types
- [#3561](https://github.com/microsoft/typespec/pull/3561) Corrected cross-package reference behavior in some buggy cases.

### Bump dependencies

- [#3401](https://github.com/microsoft/typespec/pull/3401) Update dependencies - May 2024


## 0.56.0

### Bump dependencies

- [#3169](https://github.com/microsoft/typespec/pull/3169) Update dependencies


## 0.55.0

### Bump dependencies

- [#3027](https://github.com/microsoft/typespec/pull/3027) Update dependencies


## 0.54.0

### Bump dependencies

- [#2900](https://github.com/microsoft/typespec/pull/2900) Update dependencies


## 0.53.0

### Minor Changes

- a3d6acf: Added support for template name expansion to the protobuf emitter.

### Patch Changes



## 0.52.0

Wed, 24 Jan 2024 05:46:53 GMT

### Updates

- Rename template parameters in preparation for named template argument instantiation.
- Update dependencies

## 0.51.0

Wed, 06 Dec 2023 19:40:58 GMT

_Version update only_

## 0.50.0

Wed, 08 Nov 2023 00:07:17 GMT

_Version update only_

## 0.49.0

Wed, 11 Oct 2023 23:31:35 GMT

### Updates

- Added support for emitting documentation comments in protobuf specifications.
- Update dependencies

## 0.48.0

Tue, 12 Sep 2023 21:47:11 GMT

### Updates

- Added support for the 'omit-unreachable-types' option.
- Automatically convert empty operation parameters into a reference to 'google.protobuf.Empty' instead of synthesizing an empty model.

## 0.47.0

Tue, 08 Aug 2023 22:32:10 GMT

_Version update only_

## 0.46.0

Tue, 11 Jul 2023 22:06:00 GMT

### Updates

- Update dependencies

## 0.44.0

Tue, 06 Jun 2023 22:44:16 GMT

### Minor changes

- Uptake doc comment changes
- Update decorators to use `valueof`

### Patches

- Update decorators signature to use `{}` instead of object

### Updates

- Fixed a test harness issue requiring unnecessary re-recording of protobuf tests.

## 0.43.1

Wed, 10 May 2023 21:24:00 GMT

### Patches

- Update compiler to be a peer dependency
