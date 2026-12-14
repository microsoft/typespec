# Change Log - @typespec/http-server-csharp

## 0.58.0-alpha.35

### Bug Fixes

- [#12617](https://github.com/microsoft/typespec/pull/12617) Emit a `.gitignore` with `bin/` and `obj/` alongside the project files, so .NET build output isn't committed when the project is generated. An existing `.gitignore` is not replaced, even with the `overwrite` option.


## 0.58.0-alpha.34

### Bug Fixes

- [#11980](https://github.com/microsoft/typespec/pull/11980) Enum members use their `application/json` `@encodedName` as their serialized value, including members with an explicit value. A non-integer enum whose members are all encoded is typed as the enum instead of `double`.
- [#12143](https://github.com/microsoft/typespec/pull/12143) Write exactly one `JsonPropertyName` per property, with its JSON name. Fixes a duplicate attribute (CS0579) on a camelCase property with an `@encodedName`, and a property such as `Title` being written as `title`.


## 0.58.0-alpha.33

### Bug Fixes

- [#11905](https://github.com/microsoft/typespec/pull/11905) Handle `void | @error` responses as bodyless success responses in generated C# controllers.
- [#11902](https://github.com/microsoft/typespec/pull/11902) Use generated property types for error model constructor parameters, including records, arrays, tuples, and nullable unions.
- [#11907](https://github.com/microsoft/typespec/pull/11907) Honor `output-type: models` by emitting only models and their required support files.
- [#11895](https://github.com/microsoft/typespec/pull/11895) Emit nullable C# property and constructor parameter types for optional error model properties.
- [#11903](https://github.com/microsoft/typespec/pull/11903) Align positional controller call arguments with the generated business-interface parameter order.
- [#11908](https://github.com/microsoft/typespec/pull/11908) Use the namespace declared with `@service` as the generated C# service namespace, even when an imported or unrelated namespace is encountered first.
- [#11901](https://github.com/microsoft/typespec/pull/11901) Preserve original `@multipartBody` metadata when HTTP canonicalization is unavailable.
- [#11900](https://github.com/microsoft/typespec/pull/11900) Prevent optional nullable value parameters from emitting duplicate nullable suffixes in generated C# interfaces and mocks.
- [#11895](https://github.com/microsoft/typespec/pull/11895) Treat operations returning only error union variants as bodyless responses.


## 0.58.0-alpha.32

### Bug Fixes

- [#11591](https://github.com/microsoft/typespec/pull/11591) Apply C# naming conventions to generated type file names.


## 0.58.0-alpha.31

### Features

- [#11568](https://github.com/microsoft/typespec/pull/11568) Support running `@typespec/http-server-csharp` in browser environments, making C# server generation available in the TypeSpec playground.
  
  ```tsp
  @service
  namespace Demo;
  
  op ping(): string;
  ```

### Bug Fixes

- [#11457](https://github.com/microsoft/typespec/pull/11457) Add missing default values (`false` for `skip-format`, `null` for `http-port` and `https-port`) to emitter options schema and documentation.
- [#11458](https://github.com/microsoft/typespec/pull/11458) Fix generated controllers failing to compile when the service namespace starts with `Microsoft.` (as ARM resource providers do). `ControllerBase` and `IActionResult` are now emitted as `Microsoft.AspNetCore.Mvc` library references so they resolve in every namespace instead of being unresolved bare identifiers.
- [#11466](https://github.com/microsoft/typespec/pull/11466) Do not generate C# model classes for authentication scheme models (e.g. models referenced by `@useAuth`), aligning with the OpenAPI3 emitter which treats them as security metadata. Also fix a property typed as an enum member (e.g. `kind: Color.red`) rendering as an unresolved symbol; it now uses the parent enum type.
- [#11477](https://github.com/microsoft/typespec/pull/11477) Fix model file name for `@friendlyName` ARM-style template patterns (e.g. `@friendlyName("{name}TagsUpdate", Resource)` on `TagsUpdate<Resource>`). The instantiation now correctly receives the substituted name (e.g. `FooResourceTagsUpdate.cs`) from the compiler.
- [#11520](https://github.com/microsoft/typespec/pull/11520) Only emit types that belong to the service. Types declared outside the service namespace, for example in an imported library, are now emitted only when the service references them, directly or transitively.


## 0.58.0-alpha.30

### Bug Fixes

- [#10999](https://github.com/microsoft/typespec/pull/10999) Update the union definition to include unnamed string literals and null


## 0.58.0-alpha.29

### Features

- [#10372](https://github.com/microsoft/typespec/pull/10372) Rewrite using emitter framework and alloy engine


## 0.58.0-alpha.28

### Bug Fixes

- [#10327](https://github.com/microsoft/typespec/pull/10327) add arrayDeclarationContext


## 0.58.0-alpha.27

### Bug Fixes

- [#10175](https://github.com/microsoft/typespec/pull/10175) Emit C# class for models that extend another model with no additional properties


## 0.58.0-alpha.26

### Bump dependencies

- [#9838](https://github.com/microsoft/typespec/pull/9838) Upgrade dependencies

### Bug Fixes

- [#9896](https://github.com/microsoft/typespec/pull/9896) Fix missing `using` namespace imports in C# files generated from `MergePatchUpdate<T>` when model properties reference enum or named types from a different namespace
- [#9895](https://github.com/microsoft/typespec/pull/9895) Fix controller generation to use correct ASP.NET Core result methods for non-200/204 status codes. Previously all operations returned `Ok(...)` or `NoContent()` regardless of the declared status code. Now operations returning 202 use `Accepted(...)`, and other status codes use `StatusCode(code, ...)`.
- [#9894](https://github.com/microsoft/typespec/pull/9894) Fix crash when emitting interfaces that contain template operations. Template operations (e.g. `getItem<T>(): T`) within interfaces will simply be skipped when emitting the interface.


## 0.58.0-alpha.25

### Bump dependencies

- [#9446](https://github.com/microsoft/typespec/pull/9446) Upgrade dependencies


## 0.58.0-alpha.24

### Bump dependencies

- [#9223](https://github.com/microsoft/typespec/pull/9223) Upgrade dependencies


## 0.58.0-alpha.23

### Bump dependencies

- [#9046](https://github.com/microsoft/typespec/pull/9046) Upgrade dependencies


## 0.58.0-alpha.22

### Bump dependencies

- [#8823](https://github.com/microsoft/typespec/pull/8823) Upgrade dependencies


## 0.58.0-alpha.21

No changes, version bump only.

## 0.58.0-alpha.20

### Bump dependencies

- [#8317](https://github.com/microsoft/typespec/pull/8317) Upgrade dependencies


## 0.58.0-alpha.19

### Bump dependencies

- [#7978](https://github.com/microsoft/typespec/pull/7978) Upgrade dependencies


## 0.58.0-alpha.18

### Bump dependencies

- [#7674](https://github.com/microsoft/typespec/pull/7674) Upgrade dependencies


## 0.58.0-alpha.17

No changes, version bump only.

## 0.58.0-alpha.16

### Bug Fixes

- Fix reference issues with some declared types

## 0.58.0-alpha.15

### Breaking Changes

- [#6428](https://github.com/microsoft/typespec/pull/6428) ### Change in Array Scaffolding from TypeSpec to C#
  
  The default behavior for scaffolding arrays remains unchanged: arrays will continue to be scaffolded as `T[]` by default. However, for arrays decorated with the `@uniqueItems` decorator, they will now be scaffolded as `ISet<T>`, with `HashSet<T>` as the default implementation.
  
  Additionally, a new emitter option, `collection-type`, has been introduced to provide flexibility in how collections are generated:
  - **`collection-type`**:
    - **`array` (default)**: Generates arrays (`T[]`).
    - **`enumerable`**: Generates `IEnumerable<T>` for collections, with `List<T>` used as the default implementation when needed.
  
  #### Unique Items
  For arrays decorated with the `@uniqueItems` decorator, they will be scaffolded as `ISet<T>`, regardless of the `collection-type` option, with `HashSet<T>` as the default implementation.
  
  #### Byte Arrays
  The `bytes` type will always be treated as an array of bytes (`byte[]`) in C#, regardless of the `collection-type` option selected.

### Bug Fixes

- [#7196](https://github.com/microsoft/typespec/pull/7196) Fix issues with string union defaults and namespace management
- [#6845](https://github.com/microsoft/typespec/pull/6845) - Mirror namespaces from typespec document
  - Make many usings dynamic
  - Update management of scopes
  - Detect and substitute many language reserved words


## 0.58.0-alpha.14

### Bug Fixes

- [#7069](https://github.com/microsoft/typespec/pull/7069) Handle types without node


## 0.58.0-alpha.13

### Features

- [#6600](https://github.com/microsoft/typespec/pull/6600) This feature introduces changes to how error models (those using the `@error` decorator) are handled. Error models will now be represented as classes that extend exceptions, and when one of these custom-defined exceptions is thrown, it will produce HTTP errors as a result.
  
  The handling of the returned status code will be resolved in the following ways:
  
  #### If `@statusCode` is defined, the value of the `@statusCode` property will be returned
  In this case, 404 will be returned:
  ```tsp
  @error
  model NotFoundError{
    @statusCode _: 404
  }
  ```
  
  ### If `@statusCode` is not defined, the error `400` will be assigned by default
  In this case, 400 will be returned:
  ```tsp
  @error
  model NotFoundError{
    statusCode: string;
  }
  ```
  
  ### If `@min` and `@max` are defined instead of a specific value, the `@min` value will be returned
  In this case, 500 will be returned:
  
  ```tsp
  model Standard5XXResponse {
    @minValue(500)
    @maxValue(599)
    @statusCode
    statusCode: int32;
  }
  ```
  
  ### If `@statusCode` is defined as a union, the resulting model constructor will require a status code
  In this case, when the model is generated, it will require a status code to be provided:
  ```tsp
  model Standard4XXResponse {
    @statusCode
    statusCode: 400 | 402;
  }
  
  ```
  As a result, the status code must be passed when creating an instance of the model:
  ```csharp 
  throw new Standard4XXResponse(400);
  ```

### Bump dependencies

- [#6595](https://github.com/microsoft/typespec/pull/6595) Upgrade dependencies

### Bug Fixes

- [#6701](https://github.com/microsoft/typespec/pull/6701) Write scaffolding and project files in output dir and fix issues with some attribute application
- [#6710](https://github.com/microsoft/typespec/pull/6710) Updates to scaffolding script and scaffold commands for consistency
- [#6767](https://github.com/microsoft/typespec/pull/6767) Fix default status code and overridden properties
- [#6766](https://github.com/microsoft/typespec/pull/6766) Fix issue with trace parsing on some platforms
- [#6799](https://github.com/microsoft/typespec/pull/6799) Fix numeric enum support


## 0.58.0-alpha.12

### Features

- [#6507](https://github.com/microsoft/typespec/pull/6507) Scaffolding updates for rc

## 0.58.0-alpha.11

### Breaking Changes

- [#5977](https://github.com/microsoft/typespec/pull/5977) Minimum node version is now 20

### Features

- [#6327](https://github.com/microsoft/typespec/pull/6327) Remove reference to delete projection feature

### Bump dependencies

- [#6266](https://github.com/microsoft/typespec/pull/6266) Update dependencies

### Bug Fixes

- [#6267](https://github.com/microsoft/typespec/pull/6267) Fix the generation of long and multiline comments.
- [#6443](https://github.com/microsoft/typespec/pull/6443) Fix handling of record types
- [#6411](https://github.com/microsoft/typespec/pull/6411) Add support for new `dryRun` emitter option

## 0.58.0-alpha.10

### Bug Fixes

- [#6177](https://github.com/microsoft/typespec/pull/6177) Fix issues with sample mock tests
- [#5952](https://github.com/microsoft/typespec/pull/5952) Fixes to enums, operation signatures

## 0.58.0-alpha.9

No changes, version bump only.

## 0.58.0-alpha.8

### Bug Fixes

- [#5626](https://github.com/microsoft/typespec/pull/5626) Fixes controller generation with incorrect return when NoContent is in the spec
- [#5733](https://github.com/microsoft/typespec/pull/5733) Add scaffolding option for csharp generator

### Bump dependencies

- [#5690](https://github.com/microsoft/typespec/pull/5690) Upgrade dependencies

## 0.58.0-alpha.7

### Bug Fixes

- [#5505](https://github.com/microsoft/typespec/pull/5505) [http-server-csharp]: Fix routing issues with MFD requests
- [#5417](https://github.com/microsoft/typespec/pull/5417) Handle multipart operations in c-sharp service emitter

## 0.58.0-alpha.6

### Bug Fixes

- [#5140](https://github.com/microsoft/typespec/pull/5140) Fix #4308 Process sub-namespace of a service in csharp service emitter
  Fix #4998 Generator throws on void return type
  Fix #5000 Tuple types are not properly generated
  Fix #5001 OkResponse is generated as a model
  Fix #5024 Literal type is not properly generated
  Fix #5124 Templated model reported error while generating
  Fix #5125 No interfaces and controllers are generated for ops in a namespace
- [#5279](https://github.com/microsoft/typespec/pull/5279) Fix nullable types, anonymous types, and safeInt

## 0.58.0-alpha.5

### Bump dependencies

- [#4679](https://github.com/microsoft/typespec/pull/4679) Upgrade dependencies - October 2024

## 0.58.0-alpha.4

### Bump dependencies

- [#4424](https://github.com/microsoft/typespec/pull/4424) Bump dependencies

## 0.58.0-alpha.3

No changes, version bump only.

## 0.58.0-alpha.2

No changes, version bump only.
