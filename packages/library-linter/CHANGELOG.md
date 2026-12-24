# Change Log - @typespec/library-linter

## 0.89.0

No changes, version bump only.

## 0.88.0

No changes, version bump only.

## 0.87.0

No changes, version bump only.

## 0.86.0

No changes, version bump only.

## 0.85.0

### Features

- [#11543](https://github.com/microsoft/typespec/pull/11543) Add `missing-documentation` and `extraneous-documentation` rules
  
  `missing-documentation` reports public declarations and members of a library that have no doc
  comment or `@doc`, so gaps in the generated reference documentation are caught at build time.
  
  `extraneous-documentation` reports doc comments that document something that doesn't exist, such as
  a `@param` naming a parameter the operation doesn't have, a `@template` copied from an enclosing
  interface, or an unescaped code reference the parser mistook for a tag:
  
  ```typespec
  /**
   * Creates or updates an instance of the resource.
   * @template Resource The resource model.  // `create` is not templated: the interface is
   */
  create(resource: Resource): Resource;
  ```
  
  Declarations in a `Private` namespace and declarations marked `internal` are excluded.


## 0.84.0

### Deprecations

- [#10964](https://github.com/microsoft/typespec/pull/10964) Deprecate old testing framework (`createTestHost`, `createTestRunner`, `createTestWrapper`, `createTestLibrary`, `BasicTestRunner`, `TypeSpecTestLibrary`, etc.). Use `createTester` from `@typespec/compiler/testing` instead.


## 0.83.0

No changes, version bump only.

## 0.82.0

No changes, version bump only.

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

No changes, version bump only.

## 0.69.0

No changes, version bump only.

## 0.68.0

### Bump dependencies

- [#6595](https://github.com/microsoft/typespec/pull/6595) Upgrade dependencies


## 0.67.0

### Bump dependencies

- [#6266](https://github.com/microsoft/typespec/pull/6266) Update dependencies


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

No changes, version bump only.

## 0.59.0

### Bump dependencies

- [#3948](https://github.com/microsoft/typespec/pull/3948) Update dependencies


## 0.58.0

### Bump dependencies

- [#3718](https://github.com/microsoft/typespec/pull/3718) Dependency updates July 2024


## 0.57.0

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

### Patch Changes



## 0.52.0

Wed, 24 Jan 2024 05:46:53 GMT

### Updates

- Update dependencies

## 0.51.0

Wed, 06 Dec 2023 19:40:58 GMT

_Version update only_

## 0.50.0

Wed, 08 Nov 2023 00:07:17 GMT

### Updates

- `TypeScript` use `types` entry under `exports` of `package.json` instead of legacy `typesVersions` to provide the definition files

## 0.49.0

Wed, 11 Oct 2023 23:31:35 GMT

### Updates

- Update dependencies

## 0.48.0

Tue, 12 Sep 2023 21:47:11 GMT

_Version update only_

## 0.47.0

Tue, 08 Aug 2023 22:32:10 GMT

_Version update only_

## 0.46.0

Tue, 11 Jul 2023 22:06:00 GMT

### Updates

- Update dependencies

## 0.45.0

Tue, 06 Jun 2023 22:44:16 GMT

### Updates

- Add validation checking library decorators have a signature defined.

## 0.44.0

Wed, 10 May 2023 21:24:00 GMT

### Updates

- Update dependencies

## 0.43.0

Tue, 11 Apr 2023 18:49:17 GMT

_Version update only_

## 0.42.0

Mon, 13 Mar 2023 21:30:44 GMT

_Version update only_

## 0.41.0

Fri, 03 Mar 2023 19:59:17 GMT

### Updates

- Revert back changelog
- Update package.json entrypoint to tspMain
- Rename to TypeSpec
- Update homepage link

## 0.40.0

Tue, 07 Feb 2023 21:56:17 GMT

_Version update only_

## 0.39.0

Fri, 13 Jan 2023 00:05:26 GMT

_Version update only_

## 0.38.0

Wed, 07 Dec 2022 17:21:52 GMT

### Patches

- Update dependencies

## 0.2.2

Sat, 12 Nov 2022 00:14:04 GMT

_Version update only_

## 0.2.1

Wed, 12 Oct 2022 21:12:35 GMT

_Version update only_

## 0.2.0

Thu, 08 Sep 2022 01:04:53 GMT

### Minor changes

- React to Type suffix removal

## 0.1.3

Thu, 11 Aug 2022 19:05:23 GMT

_Version update only_

## 0.1.2

Fri, 08 Jul 2022 23:22:57 GMT

_Version update only_

## 0.1.1

Mon, 13 Jun 2022 23:42:28 GMT

### Updates

- Upgrade to TS4.7
