# @typespec/http-specs

## 0.1.0-alpha.47

### Bug Fixes

- [#12686](https://github.com/microsoft/typespec/pull/12686) Parameterize the version segment in the `versioning/madeOptional` mock API route so `v1` and `v2` client requests both match after literal colon escaping.


## 0.1.0-alpha.46

No changes, version bump only.

## 0.1.0-alpha.45

### Features

- [#12288](https://github.com/microsoft/typespec/pull/12288) Add Spector scenarios for discriminated unions with model constraints, covering explicit and injected discriminators, custom wire tags, enum discriminators, transitive inheritance, and recursive containers.


## 0.1.0-alpha.44

### Features

- [#12038](https://github.com/microsoft/typespec/pull/12038) Add named-model query parameter scenarios for standard expansion, standard continuation, and exploded continuation.
  
  ```typespec
  model ExpandParameters {
    field: string;
    value: string;
  }
  ```

### Bug Fixes

- [#11940](https://github.com/microsoft/typespec/pull/11940) Include smoke test specifications in the published package.


## 0.1.0-alpha.43

### Bug Fixes

- [#11920](https://github.com/microsoft/typespec/pull/11920) Use a unique `ProtocolInfo` model name in the SSE protocol scenarios to avoid model-name collisions in generated clients.


## 0.1.0-alpha.42

### Features

- [#11677](https://github.com/microsoft/typespec/pull/11677) Add scenario for an operation whose successful response is either a model body (`200`) or no content (`204`).
  
  ```tsp
  op getBody(): {
    @statusCode statusCode: 200;
    @body layout: BlobLayout;
  } | {
    @statusCode statusCode: 204;
  };
  ```
- [#11613](https://github.com/microsoft/typespec/pull/11613) Add SSE protocol coverage for event IDs, retry fields, and reconnection
  
  ```tsp
  op reconnect(): SSEStream<ProtocolEvents>;
  ```

### Bug Fixes

- [#11590](https://github.com/microsoft/typespec/pull/11590) Exclude build artifacts from published packages


## 0.1.0-alpha.41

No changes, version bump only.

## 0.1.0-alpha.40

### Features

- [#11239](https://github.com/microsoft/typespec/pull/11239) Add SSE tests


## 0.1.0-alpha.39

### Features

- [#11125](https://github.com/microsoft/typespec/pull/11125) Add `Routes_QueryParameters_QueryExpansion_Explode_model` scenario covering a named model-valued query parameter with explode expansion (`{?param*}`), which per RFC 6570 form explode expands each property into its own query entry (`?field=status&value=active`).
- [#10875](https://github.com/microsoft/typespec/pull/10875) Allow `@encode(string)` on boolean targets, define case-insensitive `true`/`false` string semantics, and add shared case-insensitive string matcher support with encode/boolean Spector coverage.
  
  ```tsp
  model FeatureFlags {
    @encode(string)
    enabled: boolean;
  }
  ```

### Bug Fixes

- [#10962](https://github.com/microsoft/typespec/pull/10962) Fix the dollar-sign query scenario route to match the mock API.
- [#10978](https://github.com/microsoft/typespec/pull/10978) Fix the swapped mock api uris for the `Routes_fixed` and `Routes_InInterface` scenarios so they match the routes defined in the spec.


## 0.1.0-alpha.38

### Features

- [#10841](https://github.com/microsoft/typespec/pull/10841) add test for discriminator model without subtypes and query params with `# @typespec/http-specs prefixes


## 0.1.0-alpha.37

### Features

- [#10194](https://github.com/microsoft/typespec/pull/10194) Add HEAD payload e2e test scenario with Content-Type and x-ms-meta response headers
- [#10529](https://github.com/microsoft/typespec/pull/10529) Add test scenario for operation body parameters with reserved names (e.g., `items`) to verify wire name is not mangled.


## 0.1.0-alpha.36

### Features

- [#10011](https://github.com/microsoft/typespec/pull/10011) Add matcher framework for flexible value comparison in scenarios. `match.dateTime()` enables semantic datetime comparison that handles precision and timezone differences across languages.


## 0.1.0-alpha.35

### Features

- Added new scenario for next link based pagination where the initial verb is not GET
- Add missing scenarios for xml handling

### Bug Fixes

- Accept both `2022-08-26T18:38:00.000Z` and `2022-08-26T18:38:00Z` as valid RFC3339 UTC datetime forms in the `ModelWithDatetime` XML scenario.


## 0.1.0-alpha.34

### Bug Fixes

- [#9953](https://github.com/microsoft/typespec/pull/9953) Fix response type of putExtensibleStringValue to include explicit content-type header


## 0.1.0-alpha.33

### Features

- [#9785](https://github.com/microsoft/typespec/pull/9785) Add spector case for extensible enum with special word member names
- [#9660](https://github.com/microsoft/typespec/pull/9660) Add test case for XML model with datetime properties (rfc3339 and rfc7231 encodings)
- [#9660](https://github.com/microsoft/typespec/pull/9660) Add test case for XML model with enum property

### Bump dependencies

- [#9838](https://github.com/microsoft/typespec/pull/9838) Upgrade dependencies

### Bug Fixes

- [#9945](https://github.com/microsoft/typespec/pull/9945) Fix float comparison in duration encode mockapi for query and header params to use numeric comparison instead of string comparison, allowing values like `35625.0` to match `35625`


## 0.1.0-alpha.32

### Features

- [#9390](https://github.com/microsoft/typespec/pull/9390) Add array encoding test for enum and extensible enum arrays.
- [#9513](https://github.com/microsoft/typespec/pull/9513) Add Spector tests for File type with various content types (body and multipart)
- [#9499](https://github.com/microsoft/typespec/pull/9499) Add test for xml error deserialization
- [#9455](https://github.com/microsoft/typespec/pull/9455) Add test for xml pagination with next link
- [#9455](https://github.com/microsoft/typespec/pull/9455) Add test for xml paging

### Bug Fixes

- [#9570](https://github.com/microsoft/typespec/pull/9570) Fix payload/xml XmlErrorValue response to wrap SimpleModel with content-type "application/xml" for consistency with XmlError
- [#9636](https://github.com/microsoft/typespec/pull/9636) Fix expectation for query larger unit tests


## 0.1.0-alpha.31

### Features

- [#9299](https://github.com/microsoft/typespec/pull/9299) Add test for services that accept `NoAuth` unioned with other auth type

### Bug Fixes

- [#9200](https://github.com/microsoft/typespec/pull/9200) Fix bulletPointsModel API signature to match runtime behavior - changed response type to OkResponse and updated request body structure


## 0.1.0-alpha.30

### Features

- [#8836](https://github.com/microsoft/typespec/pull/8836) Add case for constant query
- [#9139](https://github.com/microsoft/typespec/pull/9139) Add new test case for multipart

### Bump dependencies

- [#9223](https://github.com/microsoft/typespec/pull/9223) Upgrade dependencies


## 0.1.0-alpha.29

### Features

- [#9106](https://github.com/microsoft/typespec/pull/9106) Add tests for array encode.
- [#8929](https://github.com/microsoft/typespec/pull/8929) add test for documentation generation
- [#9019](https://github.com/microsoft/typespec/pull/9019) Add test case for special words about model property name

### Bump dependencies

- [#9046](https://github.com/microsoft/typespec/pull/9046) Upgrade dependencies

### Bug Fixes

- [#9039](https://github.com/microsoft/typespec/pull/9039) Fix EncodeDuration tests with larger unit durations being too strict by making query parameter expectations match input types as numbers instead of strings
- [#8985](https://github.com/microsoft/typespec/pull/8985) Add new `sourceUrl` handling for the go to source navigation


## 0.1.0-alpha.28

### Features

- [#8729](https://github.com/microsoft/typespec/pull/8729) Add scenario for encode duration with larger units
- [#8938](https://github.com/microsoft/typespec/pull/8938) Resolve packageName and spec display name from spec set package.json

### Bump dependencies

- [#8823](https://github.com/microsoft/typespec/pull/8823) Upgrade dependencies


## 0.1.0-alpha.27

### Features

- [#8307](https://github.com/microsoft/typespec/pull/8307) Add `@pageSize` parameter tests for pageable payload specs
- [#8498](https://github.com/microsoft/typespec/pull/8498) Add specs for DurationKnownEncoding.milliseconds


## 0.1.0-alpha.26

### Features

- [#8200](https://github.com/microsoft/typespec/pull/8200) Add spector scenario for nextLink defined as string
- [#8255](https://github.com/microsoft/typespec/pull/8255) Enhanced body-optionality scenario to validate Content-Type header presence/absence based on optional body parameters
- [#7651](https://github.com/microsoft/typespec/pull/7651) Add Spector scenario for simple pagination without nextlink or continuationToken. This covers basic pagination patterns using only @pageItems decorator without any continuation mechanism.

### Bump dependencies

- [#8317](https://github.com/microsoft/typespec/pull/8317) Upgrade dependencies


## 0.1.0-alpha.25

### Bump dependencies

- [#7978](https://github.com/microsoft/typespec/pull/7978) Upgrade dependencies


## 0.1.0-alpha.24

### Features

- [#7602](https://github.com/microsoft/typespec/pull/7602) Add discriminated union spector test cases covering default serialization, custom property names, and inline discriminator scenarios
- [#6477](https://github.com/microsoft/typespec/pull/6477) Add nested cases for paging

### Bump dependencies

- [#7674](https://github.com/microsoft/typespec/pull/7674) Upgrade dependencies


## 0.1.0-alpha.23

### Features

- [#7529](https://github.com/microsoft/typespec/pull/7529) Add smoke tests


## 0.1.0-alpha.22

### Bug Fixes

- [#7230](https://github.com/microsoft/typespec/pull/7230) Handle new behavior of `@patch` keeping old behavior


## 0.1.0-alpha.21

### Bug Fixes

- [#7066](https://github.com/microsoft/typespec/pull/7066) Update paging scenario to use new dynamic builder for full url
- [#7163](https://github.com/microsoft/typespec/pull/7163) Fixed the `@encode` value for `/encode/bytes/body/response/base64url` to explicitly specify `base64url`.


## 0.1.0-alpha.20

No changes, version bump only.

## 0.1.0-alpha.19

No changes, version bump only.

## 0.1.0-alpha.18

### Features

- [#6926](https://github.com/microsoft/typespec/pull/6926) Upgrade to express v5
- [#6943](https://github.com/microsoft/typespec/pull/6943) Spector test for optional path parameter.

### Bug Fixes

- [#6954](https://github.com/microsoft/typespec/pull/6954) Updated expected float value of 1.1 to 1.25 - a value that can be exactly represented as IEEE754 (specs/payload/json-merge-patch/).


## 0.1.0-alpha.17

No changes, version bump only.

## 0.1.0-alpha.16

### Bug Fixes

- [#6565](https://github.com/microsoft/typespec/pull/6565) Fix specs to handle body correctly with new spector change
- [#6533](https://github.com/microsoft/typespec/pull/6533) Update outdated multipart cases

### Bump dependencies

- [#6595](https://github.com/microsoft/typespec/pull/6595) Upgrade dependencies


## 0.1.0-alpha.15

### Bug Fixes

- [#6521](https://github.com/microsoft/typespec/pull/6528) Add explicit `application/json` content type for some test cases to avoid wrong content type inferred from http lib.


## 0.1.0-alpha.14

### Bug Fixes

- [#6521](https://github.com/microsoft/typespec/pull/6521) Fix response scenarios


## 0.1.0-alpha.13

### Breaking Changes

- [#6361](https://github.com/microsoft/typespec/pull/6361) Remove tsv test and migrate ssv/pipes test of collection format.

### Bug Fixes

- [#6464](https://github.com/microsoft/typespec/pull/6464) Suppress implicit multipart deprecation for this release
- [#6425](https://github.com/microsoft/typespec/pull/6425) Remove SpreadRecordForDiscriminatedUnion case


## 0.1.0-alpha.12

### Features

- [#6327](https://github.com/microsoft/typespec/pull/6327) Remove reference to delete projection feature
- [#6201](https://github.com/microsoft/typespec/pull/6201) Add tests for basic jsonl streaming.

### Bump dependencies

- [#6266](https://github.com/microsoft/typespec/pull/6266) Update dependencies

### Bug Fixes

- [#6286](https://github.com/microsoft/typespec/pull/6286) Replace @discriminator union with @discriminated

## 0.1.0-alpha.11

### Features

- [#6140](https://github.com/microsoft/typespec/pull/6140) all parameters including headers and queries shall be passed when next call for continuation token paging

## 0.1.0-alpha.10

### Bug Fixes

- [#6013](https://github.com/microsoft/typespec/pull/6013) Fixed paths in the specs/routes.

### Features

- [#6038](https://github.com/microsoft/typespec/pull/6038) Add test case for continuationtoken paging

## 0.1.0-alpha.9

### Bug Fixes

- [#5717](https://github.com/microsoft/typespec/pull/5717) Fixed paths in the specs/routes.
- [#5875](https://github.com/microsoft/typespec/pull/5875) Upgrade to new `@visibility` syntax

### Bump dependencies

- [#5690](https://github.com/microsoft/typespec/pull/5690) Upgrade dependencies

### Features

- [#5577](https://github.com/microsoft/typespec/pull/5577) Add test case on status code range

## 0.1.0-alpha.8

### Bug Fixes

- [#5717](https://github.com/microsoft/typespec/pull/5717) Fixed paths in the specs/routes.

## 0.1.0-alpha.7

No changes, version bump only.

## 0.1.0-alpha.6

### Bug Fixes

- [#5545](https://github.com/microsoft/typespec/pull/5545) remove unsupported pageable things
- [#5401](https://github.com/microsoft/typespec/pull/5401) fix missing `@list` decorator for unbranded pageable operation

## 0.1.0-alpha.5

### Bug Fixes

- [#5049](https://github.com/microsoft/typespec/pull/5049) Fix dotnet compatibility failure in http-specs
- [#5184](https://github.com/microsoft/typespec/pull/5184) Fix api-key mockapi
- [#5217](https://github.com/microsoft/typespec/pull/5217) update code in versioning/removed and removed type/model/templated.

### Features

- [#5211](https://github.com/microsoft/typespec/pull/5211) add link case of server driven pagination test
- [#5210](https://github.com/microsoft/typespec/pull/5210) add none visibility test

## 0.1.0-alpha.4

- Update Versioning/Removed Project And Removed Type/Model/Templated. Please refer [PR #5217](https://github.com/microsoft/typespec/pull/5217) for further details.

## 0.1.0-alpha.3

- Create coverages container if not existing

## 0.1.0-alpha.2

- Minor `api-key` in the `authentication` specs

## 0.1.0-alpha.1

No changes, version bump only.
