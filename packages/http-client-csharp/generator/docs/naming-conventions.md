# Automatic naming conversions

<!-- cspell:ignore IOIP XHTTP Ecdiffie IPHTTP -->

The C# HTTP client emitter converts TypeSpec names into C# identifiers and applies additional .NET
naming conventions. These conversions affect generated API names, not HTTP parameter names, JSON
property names, or enum values on the wire.

This reference describes the built-in `ScmCodeModelGenerator`. Custom generators and plugins can
change these rules. Examples assume a new SDK without handwritten C# customizations or a previously
published contract. See [overrides and backward compatibility](#overrides-and-backward-compatibility)
for cases where the generated name differs.

The scope is SDK declaration names and generated public parameters, not temporary variables inside
generated method bodies.

The shared client-generator core first determines SDK names, including names for anonymous types,
operation groups, and client customizations. The C# emitter then applies the conversions below.
Consequently, an input name in a table is the SDK name reaching the C# naming step, which need not be
the original TypeSpec declaration name.

## Identifier casing and cleanup

Types, model properties, enum members, and operations normally use PascalCase. Parameters and
property-derived constructor or model-factory parameters use camelCase.

| Input       | PascalCase identifier | camelCase identifier |
| ----------- | --------------------- | -------------------- |
| `petName`   | `PetName`             | `petName`            |
| `pet_name`  | `PetName`             | `petName`            |
| `pet-name`  | `PetName`             | `petName`            |
| `Tls_1_0`   | `Tls10`               | `tls10`              |
| `OSProfile` | `OSProfile`           | `osProfile`          |
| `DNS`       | `Dns`                 | `dns`                |
| `123Name`   | `_123Name`            | `_123Name`           |

Underscores and characters that are not valid identifier parts act as word separators: they are
removed, and the next character is capitalized. Leading characters that cannot start an identifier
are skipped; a name starting with a digit instead receives an underscore prefix. Existing internal
capitalization is otherwise retained. This is not a general word tokenizer: for example,
`UPPER_CASE` becomes `UPPERCASE`, not `UpperCase`.

C# keywords recognized by the generator are escaped with `@` when written as identifiers, for
example a parameter named `class` becomes `@class`. The `@` is C# syntax, not part of the wire name.

## Acronyms

The following replacements apply to new model, enum, and client type names, model properties, enum
members, and public operation names:

Internal input model/enum declarations and their members, internal discriminator properties, and
internal operations/parameters do not receive the new acronym corrections. Effective type visibility
includes handwritten `CodeGenType` partials, even when input access is omitted; the pre-existing
IP/DB/OS and date/time conversions remain compatible with the baseline. Framework and third-party types
are referenced using their existing C# identities, not renamed. Private implementation helpers do
not receive independent acronym corrections; names derived from a public declaration can follow that
declaration so generated references remain consistent.
Visibility is evaluated when names are projected. A downstream visitor that later changes a public
declaration to internal does not cause a second naming pass.
An operation with no emitted public protocol or convenience overload keeps its legacy spelling,
even when its input accessibility says public. Child initialization also checks the actual accessor
or constructor visibility, including handwritten internal parent clients.
Effective internal client partials retain legacy operation and method-parameter spellings, and
effective internal options keep their original property spelling, factory overrides, and date/time
convention rather than receiving public acronym corrections.

| Input sequence   | Replacement | Example                                     |
| ---------------- | ----------- | ------------------------------------------- |
| `Ipv4` or `IpV4` | `IPv4`      | `Ipv4Address` becomes `IPv4Address`         |
| `Ipv6` or `IpV6` | `IPv6`      | `IpV6Address` becomes `IPv6Address`         |
| `Io`             | `IO`        | `IoStream` becomes `IOStream`               |
| `Ip`             | `IP`        | `PublicIpAddress` becomes `PublicIPAddress` |
| `Db`             | `DB`        | `CosmosDbAccount` becomes `CosmosDBAccount` |
| `Os`             | `OS`        | `OsProfile` becomes `OSProfile`             |
| `ID`             | `Id`        | `ResourceID` becomes `ResourceId`           |
| `VM`             | `Vm`        | `VMName` becomes `VmName`                   |

The canonical dictionary also recognizes these longer acronyms: `Http`, `Https`, `Xml`, `Json`,
`Sql`, `Uri`, `Url`, `Tls`, `Ssl`, `Cpu`, `Gpu`, `Dns`, `Tcp`, `Udp`, `Sas`, `Aks`, `Acl`, and `Api`.
Their all-uppercase tokens become PascalCase: `HTTPClient` becomes `HttpClient`, `XMLDocument`
becomes `XmlDocument`, and `SQLDatabase` becomes `SqlDatabase`. Already-correct `Http`, `Sql`,
`Uri`, and the other PascalCase spellings are not violations and are not uppercased.

Matching uses identifier-token boundaries, not arbitrary substrings. A recognized token must end
the name or precede another uppercase-starting word. An uppercase run ends before the capital
starting a lowercase word: `HTTPClient` contains `HTTP` and `Client`. The emitter does not split
an unfamiliar uppercase run into guessed dictionary entries: `HTTPXMLClient`, `IOIP`, and
`XHTTPClient` are left unchanged. Already-separated input such as `HttpIpAddress` becomes
`HttpIPAddress`. `Identity`, `Position`, `Ionic`, and `Ipaddress` remain unchanged. Matching is
case-sensitive except at the beginning of a method parameter.
A new lowercase-ending correction also needs a distinct following word or complete known token:
`IoStream` and `IoIP` are separated, whereas `IoT`, `AzureIoTConnectionString`, and `IoXYZConnection`
retain their mixed or ambiguous spelling rather than interpreting only their `Io` prefix.

If an acronym correction would merge distinct sibling properties or enum members, the emitter
retains their pre-correction spelling. For example, `sourceECDHKey` stays `SourceECDHKey` when
`SourceECDiffieHellmanKey` already exists. Initialization settings/options use the same collision
decision for declarations and references, including explicit property customizations.
An explicitly mapped custom field also owns its name: a field named `SourceIOStream` targeting
`Tenant` cannot consume a separate `sourceIoStream` option, which retains `SourceIoStream`.
Property, enum-member, and operation fallbacks are checked too: a free legacy spelling is preferred when the
canonical name is occupied, and a numeric fallback is checked if both legacy and original names
are taken. Operation checks reserve both synchronous and `Async` forms at every step.
REST method parameters also check every legacy, original, and numeric fallback against effective
factory-provided parameter names. Fixed enum member projections with a previous contract use the
same case-insensitive name comparison as their compatibility processing; extensible members and
declarations without that compatibility index retain case-sensitive comparison.
Generated options version properties also retain their identifiers: a multi-service `FooApiVersion`
property cannot be taken by correcting a separate `fooAPIVersion` option.
Model and enum type names share one declaration index, retaining the pre-acronym identity so
distinct declarations cannot share a generated file. Client names are allocated before their
request/options/settings providers are built, reserving the settings and options declarations that
will actually be generated (including shared options). When retaining the original spelling still conflicts
on a case-insensitive file system, numeric filename disambiguation applies.
An existing model or enum contract's legacy identity takes precedence over a provisional client
correction. A new declaration whose corrected spelling merely matches another type's published
name does not acquire that contract's ownership.
Fixed-enum serialization helpers also reserve their C# type identities in the corresponding
namespace. A client cannot be corrected onto its own shared options declaration, and initialization
properties cannot be corrected onto their enclosing settings/options class name.
An enclosing type correction is also skipped or disambiguated when an unchanged property would
collide with the new class name. Inherited effective property names participate in sibling ownership,
while genuine overrides retain their shared identity. Canonical direct inputs own explicit type
mappings before suffix aliases; client allocation reserves customized model/enum identities too.
Literal input names retain mapping ownership before both canonical and historical suffix aliases;
an alias-only match can fall back without attaching the literal input's partial to another model.
An explicit direct-input model mapping also takes precedence over a provisional client projection;
the client backs off rather than capturing the model's handwritten partial.
Synthesized unknown discriminator variants participate in the same reservation, even when they are
not listed as top-level input models.
Model type and property corrections also reserve non-explicit generated serialization methods for
the model's formats, such as `JsonModelWriteCore`, `JsonModelCreateCore`, `XmlModelWriteCore`, and
the model-specific deserializer. Formats not emitted for that model do not reserve those methods.
A proposed type correction must also keep its generated deserializer distinct from unchanged
properties; the property need not itself be renamed to introduce that collision.
The same type-dependent checks apply to every model fallback candidate, not just the first correction.
Dynamic collection helper methods are private implementation details. When `Active{property}` or
`TryResolve{property}Array` conflicts with an effective model member, the helper and all its calls
receive a distinct name without backing off the public property or changing its wire identity.
Projecting an input property already declared by a base model again retains that input identity even
when a downstream provider omits `PropertyProvider.InputProperty`; it is not a competing inherited
member. This keeps date-time projections such as `createdDate` -> `CreatedOn` from becoming duplicate
same-wire properties in derived models.
Factory-provided initialization names are checked before accepting client corrections, including
model-typed inputs. An original options/settings customization keeps its associated client identity
when a rename would disconnect that companion. Historical contract lookup runs before accepting
an enclosing-name backoff, so collision protection does not discard an existing published type.
Companion-only customizations and contracts also reserve the historical acronym family, such as
`PublicIPHTTPClientOptions` and `PublicIPHTTPClientSettings`. A literal client input owns that family
before an alias; otherwise the associated client retains the historical spelling to keep its companion.
Backing-symbol checks follow the effective enum provider, including fixed enums customized into
structs. A client fallback ignores only its own provisional projections; other input owners and
already allocated names still block it, preserving case-only companion customizations safely.
Every numeric client fallback is checked against its own effective initialization properties.
Client type corrections and numeric fallbacks also reserve synchronous and `Async` operation aliases,
including unchanged and list-normalized operation names, without merging the input operations.
Child accessors reserve their names within the parent, including sibling accessor aliases and parent
operations. Distinct child types cannot be corrected onto the same parameterless accessor or change
which parent operation a call selects.
Non-explicit handwritten parent properties and fields also own accessor names; explicit interface
properties do not prevent an otherwise valid accessor correction.
Parent type names and child accessors reserve each other in both directions, including original,
corrected, and allocated fallback names.
Operation corrections also reserve unchanged child accessors, so a no-argument call cannot start
selecting a child factory instead of the operation's optional-parameter overload.
When a customized enum struct must keep its type name, a conflicting private backing-field name is
disambiguated independently, preserving the public member, wire value, and partial customization.
Model/enum fallback candidates are checked against their own member identities too, including
exact enum names and the model property's enclosing-name `Property` suffix.
Operation corrections reserve both synchronous and `Async` names against the enclosing type and
handwritten properties/fields while preserving intentional custom method replacements. Enum private
backing fields also reserve unannotated handwritten properties, not just explicitly renamed members.
Non-explicit handwritten method names also own their C# member identifiers, including enum
backing-field names. Explicit interface methods do not block an unrelated generated property.
This reservation also applies when allocating numeric private backing-field fallbacks.

Method parameters retain camelCase: `IOStream` becomes `ioStream`, `HTTPClient` becomes `httpClient`,
`dbAccount` stays `dbAccount`, `sourceIpAddress` becomes `sourceIPAddress`, and `resourceID` becomes
`resourceId`. A leading IPv4/IPv6 acronym is written as `ipv4`/`ipv6`, for example `IPv6Address`
becomes `ipv6Address`. Public client constructors and child-client accessors apply these rules too.
Their options/settings properties use the corresponding PascalCase acronym spelling: `ioStream`
is exposed as `IOStream`, and `sourceIoStream` becomes a `sourceIOStream` parameter and
`SourceIOStream` property. Private backing fields and wire names keep their existing spelling.
Parameters derived from model properties use the generated property name converted to camelCase.

Method-parameter corrections are skipped when they would merge distinct parameters. Forwarding
matches the retained input identity before comparing generated names; exact case-distinct names
remain distinct. An operation's path-parameter identity also takes precedence over client wire aliases.
Client URI placeholders are resolved within the client-parameter scope independently of operation
query/header names. Settings ownership checks use the spelling before parameter projection, and
enum corrections reserve the enclosing type and generated backing-field names as well as siblings.
Type corrections also retain the original enum spelling when an unchanged member would collide with
the new enclosing name. Explicit custom-member targets retain ownership of their generated symbols.

Client initialization preserves exact names and factory-provided parameter customizations, including
factory spellings that happen to match the automatic canonical spelling. Matching
handwritten or previously published constructors and options/settings properties retain their chosen
names. A client-parameter correction is skipped when it would collapse distinct initialization
parameters onto the same name; all constructor, accessor, and settings references use that decision.
Compatibility lookup includes the spelling produced by the previous acronym rules, for example
`PublicIpHTTPAddress` previously emitted `PublicIPHTTPAddress`. Constructor permutations match original
input identity before restoring published names so equal-typed arguments keep their own values.
Constructor name restoration validates the complete proposed name set before mutating parameters.
If an exact override forces a current name to remain and the combined proposal is ambiguous, the
constructor keeps its current names and reports why the published-name restoration was skipped.
It also skips a positional guess when surviving input matches contradict that order, rather than
assigning a surviving stream input's name or value to a different parameter.
Historical spellings remain customization aliases as well; exact input names take precedence over
these aliases so an old `CodeGenMember` target cannot claim an unrelated literal input.
Published enum member names are read from the actual previous C# representation. An extensible
input projected through a fixed-enum plugin can still have a fixed-enum contract: its public literal
fields, not nonexistent struct properties, own the old member names. Struct backing fields and
unrelated constants are not treated as published enum values; new members still follow the new rules.

Unknown acronyms are not expanded or assigned a guessed meaning. Digits do not establish an acronym
boundary: `Ip2Address` and `TLS12` are retained, and this rule never inserts version underscores.
Casing alone does not turn `CallbackUrl` into `CallbackUri`. The separate, pre-existing
[final `Url` rule](#url-suffix) still applies on its documented surfaces.

The generator also implements the explicit .NET algorithm spellings described by management-plane
naming guidance:

| Known input token  | Canonical spelling | Member/type example                    | Leading parameter example              |
| ------------------ | ------------------ | -------------------------------------- | -------------------------------------- |
| `AES`              | `Aes`              | `AESKey` becomes `AesKey`              | `AESKey` becomes `aesKey`              |
| `ECDSA` or `Ecdsa` | `ECDsa`            | `ECDSAKey` becomes `ECDsaKey`          | `ECDSAKey` becomes `ecDsaKey`          |
| `ECDH` or `Ecdh`   | `ECDiffieHellman`  | `ECDHKey` becomes `ECDiffieHellmanKey` | `ECDHKey` becomes `ecDiffieHellmanKey` |

`EcDsa`, `EcdiffieHellman`, and `EcDiffieHellman` are corrected to `ECDsa` or `ECDiffieHellman`;
these forms can also arise when turning a camelCase initialization parameter into a property.
Already-correct `Aes`, `ECDsa`, and
`ECDiffieHellman` are preserved. Internal parameter tokens keep their canonical spelling:
`sourceECDHKey` becomes `sourceECDiffieHellmanKey`.

These are documented algorithm exceptions, not guessed expansions of unfamiliar acronyms. The
shared input model has no management/data-plane discriminator, so the current generator applies
this explicit dictionary at its existing public naming step rather than guessing the plane from
a namespace or wire name. Exact overrides, customizations, existing contracts, and nonpublic
exclusions still apply. Ambiguous runs such as `ECDSAECDHKey`, unfamiliar `ECDHXYZKey`, and
digit-adjacent `ECDH256Key` are not rewritten. No separate generator change is required.

Adopt these conversions incrementally for new or intentionally renamed APIs. Supply a previous
published contract and review the generated API diff before regenerating a released SDK; use
C#-scoped exact names for intentional exceptions. Historical scans that counted correct `Sql`,
`Uri`, `Http`, or `Json` names as violations are not valid rollout estimates. A broad SDK rollout
requires a fresh assessment of effective generated public/protected names, including customizations,
collisions, and previous-contract preservation; no cross-SDK impact count is implied here.

## Date and time names

Model properties and parameters with an SDK date-time type, or `plainDate`, normalize recognized
suffixes to `On`. Nullable wrappers receive the same treatment. The conversion is based on the input
SDK type, not just the spelling of the name or a custom C# type mapping. A string named `startTime`
does not receive a date-time rename.
Client options retain their existing property-name convention: a date-time `startTime` option remains
`StartTime`, even though the corresponding constructor parameter is named `startsOn`. Acronym casing
does not introduce date-time renames on that surface.
If constructor acronym casing backs off because another parameter owns its name, options still
project from the original options spelling and retain matching previous-contract properties.

The recognized suffixes are `Timestamp`, `TimeStamp`, `DateTime`, `Time`, `Date`, `On`, and `At`.
Suffix matching is case-sensitive, except for standalone `date` and `timestamp` spellings, which are
left unchanged. An existing `On` suffix still participates in the noun-to-verb rules below.

The `DateTime` suffix is recognized only in names longer than `DateTime`. A standalone `DateTime`
instead matches `Time`, producing the property name `DateOn` or parameter name `dateOn`.

| Date/time input name  | Generated property  | Generated parameter |
| --------------------- | ------------------- | ------------------- |
| `createdAt`           | `CreatedOn`         | `createdOn`         |
| `deletedTime`         | `DeletedOn`         | `deletedOn`         |
| `stateTransitionTime` | `StateTransitionOn` | `stateTransitionOn` |
| `startTime`           | `StartsOn`          | `startsOn`          |
| `endOn`               | `EndsOn`            | `endsOn`            |
| `leaseStartDateTime`  | `LeaseStartsOn`     | `leaseStartsOn`     |
| `accountCreationDate` | `AccountCreatedOn`  | `accountCreatedOn`  |
| `ipStartTime`         | `IPStartsOn`        | `ipStartsOn`        |
| `dateTime`            | `DateOn`            | `dateOn`            |

The stem before the suffix is also converted from these nouns to verbs:

| Stem           | Replacement |
| -------------- | ----------- |
| `Change`       | `Changed`   |
| `Creation`     | `Created`   |
| `Deletion`     | `Deleted`   |
| `End`          | `Ends`      |
| `Expiration`   | `Expires`   |
| `Expire`       | `Expires`   |
| `Modification` | `Modified`  |
| `Start`        | `Starts`    |

These rules match an entire stem case-insensitively, or a final PascalCase component of a compound
stem. For example, `AccessTierChangeTime` becomes `AccessTierChangedOn`, while `RecreationTime`
becomes `RecreationOn`, not `RecreatedOn`.

The following names are excluded from date/time normalization, although ordinary identifier casing
and acronym rules can still apply:

| Exclusion                                                                | Examples                                                 |
| ------------------------------------------------------------------------ | -------------------------------------------------------- |
| The selected suffix is the entire name                                   | `Date`, `Timestamp`, `TimeStamp`                         |
| The entire stem is `First` or `Last`, ignoring case                      | `firstTimestamp`, `LastAt`                               |
| The name starts with `From` or `To`, ignoring case                       | `fromTime`, `toDate`, `TotalTime`, `TokenExpirationDate` |
| The name ends with `PointInTime`, ignoring case                          | `pointInTime`, `recoveryPointInTime`                     |
| The entire name is `StatusTimestamp` or `StatusTimeStamp`, ignoring case | `statusTimestamp`, `StatusTimeStamp`                     |

The `From`/`To` exclusion checks a prefix, not a word boundary. The `StatusTimestamp` exclusion is
an exact-name exclusion: `lastSyncTimestamp` still becomes `LastSyncOn` as a property.

## Model names ending in Request or Response

A model whose generated name ends with the case-sensitive suffix `Request` uses `Content`
instead. For example, `WidgetRequest` becomes `WidgetContent`, and `IpRequest` becomes `IPContent`.
This applies regardless of model usage, including input, output, shared, and error models. This changes
only the final suffix, not property names or occurrences of `Request` elsewhere in the name.

An exact name, an existing handwritten type, or a previous contract can retain the `Request`
spelling.

A non-error model whose generated name ends with the case-sensitive suffix `Response` uses `Result`
instead. For example, `WidgetResponse` becomes `WidgetResult`. This rule is not limited to models
used only as operation outputs.

The emitter keeps `Response` when the model is an error model, has an exact name, or an existing
handwritten type or previous contract requires the `Response` spelling. Acronym normalization can
combine with this rule: a new `IpResponse` model becomes `IPResult`.

Before applying either suffix conversion, the generator reserves the generated model and enum names,
including synthesized unknown-discriminator models, acronym normalization, exact names, custom names,
and previous contract spellings. Explicit customizations retain ownership of their names; when a
direct input name and an implicit suffix conversion match the same customization, the direct input
owns that customization and the implicit conversion is reverted.
The comparison ignores case and namespace because model files share an output directory and must
remain distinct on case-insensitive file systems. If the converted name is already in use, the model
retains its name before suffix conversion. For example, a library containing both `WidgetRequest` and `WidgetContent`
generates two distinct types with those names, rather than overwriting `WidgetContent`. Likewise,
`WidgetResponse` stays `WidgetResponse` if another model already uses `WidgetResult`. If the name before
suffix conversion is also occupied, the generator appends `1`, `2`, and subsequent numeric suffixes
until the filename is available and the name does not claim another input's customization lookup
name. Resolved client names are also reserved within their namespaces to
prevent a model's suffix conversion from merging unrelated client and model declarations. A client
with the same name in another namespace does not block the conversion.

## Operation names

After identifier cleanup, operations receive these conversions:

| Input operation      | Generated synchronous method | Rule                                                     |
| -------------------- | ---------------------------- | -------------------------------------------------------- |
| `list`               | `GetAll`                     | The entire name is `List`                                |
| `listPets`           | `GetPets`                    | `List` followed by an uppercase character becomes `Get`  |
| `listall`            | `Listall`                    | No uppercase character after `List`; no verb replacement |
| `getCallbackUrl`     | `GetCallbackUri`             | A final `Url` becomes `Uri`                              |
| `getPublicIpAddress` | `GetPublicIPAddress`         | Acronym normalization                                    |

The `List` convention applies to operation names regardless of whether the operation is pageable.
The emitter does not infer or remove other verb prefixes from the HTTP method.

Asynchronous methods append `Async` to the resulting name, for example `GetPetsAsync`. This suffix
is still added when the operation has an exact name.

### Url suffix

The case-sensitive final `Url` replacement applies to operation names and enum member names.
For example, an enum member `callbackUrl` becomes `CallbackUri`. It does **not** apply generally
to model names, model properties, parameters, or namespace segments.

`CallbackURL`, `CallbackUrls`, and `CallbackUrlValue` do not match the suffix rule. Existing
customizations or a previous contract can preserve a `Url` spelling.

If applying an operation's `Url` or acronym normalization would collide with another operation's
projected name, including its `Async` counterpart, the emitter retains that operation's name before
those normalizations. This is not a general resolver for every possible method-name collision.

## Parameter names

In addition to casing, acronym, and date/time rules, paging operations apply these conversions:

| Input                                                    | Generated name | Scope                                                                                                |
| -------------------------------------------------------- | -------------- | ---------------------------------------------------------------------------------------------------- |
| `top`, ignoring case                                     | `maxCount`     | A paging operation parameter whose original name is `top`, unless it is also the page-size parameter |
| A casing variant of `maxPageSize`, such as `maxpagesize` | `maxPageSize`  | The parameter identified by paging metadata as the page-size parameter                               |

Other page-size names are not generally changed to `maxPageSize`. These paging conversions do not
apply to non-paging operations. Exact names and matching previously published parameter names can
prevent a conversion.

Page-size metadata is applied after the `top` conversion. If the original parameter name and the
page-size metadata name are both `top`, the metadata supersedes `maxCount` and the parameter stays
`top`, even without an exact name or a previous contract.

Some parameters describe generated infrastructure rather than a renamed service parameter:

| Generated surface                                 | Name                                                       |
| ------------------------------------------------- | ---------------------------------------------------------- |
| Raw request-body parameter on protocol methods    | `content`                                                  |
| Generated content-type parameter                  | `contentType`                                              |
| Convenience-method cancellation token             | `cancellationToken`                                        |
| Protocol request options                          | `options` in the built-in generator                        |
| Client options and settings constructor arguments | `options`, `settings`                                      |
| Key/token credential constructor arguments        | `credential`; token-provider arguments use `tokenProvider` |

If a protocol method already has a service parameter named `options`, the generated request-options
parameter becomes `requestOptions`. If that also conflicts, it uses `requestOptions1`,
`requestOptions2`, and so on. These collision checks ignore case.

Multipart file constructor overloads derive auxiliary names from the part parameter: for a part
named `file`, the generated names can include `fileFilename`, `fileContentType`, and `filePath`.
Literal filename or content-type metadata does not need its own argument; stream/data overloads
keep the part parameter's name rather than adding `Path`.

## Enum members and API versions

Ordinary fixed and extensible enum members use identifier cleanup, final `Url` replacement, and
acronym normalization. In particular, underscores are normally removed: `Tls_1_0` becomes `Tls10`.
This changes the C# member, not its serialized value. Extensible enums use a private backing
constant named `<MemberName>Value`.

When a previous enum has a uniquely matching member after ignoring underscores and case, the
generator can retain its published spelling, for example `Tls_1_0`. Ambiguous matches or names
already claimed by custom members are not automatically reassigned.

API-version enums use a separate convention:

| Input or situation                                   | Generated name                                                                       |
| ---------------------------------------------------- | ------------------------------------------------------------------------------------ |
| Single-service API-version enum                      | `ServiceVersion`                                                                     |
| Multiple API-version enums on a multi-service client | `<LastServiceNamespaceSegment>ServiceVersion`                                        |
| Colliding last service-namespace segments            | `<ShortestUniqueNamespaceSuffix>Version`, with the suffix cleaned into an identifier |
| Version `1.0.0`, `v1.0.0`, or `V1.0.0`               | `V1_0_0`                                                                             |
| Version `v2022.05.15-preview`                        | `V2022_05_15_Preview`                                                                |

Version-member conversion removes an existing leading `v`/`V`, prepends `V`, replaces dots and
hyphens with underscores, and applies invariant title casing. These members are not processed by
the ordinary enum-member underscore-removal rule.

For multi-service namespace disambiguation, the generator adds namespace segments from right to
left until the suffix is unique. If the full namespace still collides, the input enum name is
appended. On the non-colliding last-segment path, the `ServiceVersion` suffix is not repeated when
the last segment already ends with that suffix, ignoring case.

The namespace-disambiguation path always appends `Version`, even when the unique suffix already
ends in `Version`. For example, `A.ServiceVersion` and `B.ServiceVersion` produce
`AServiceVersionVersion` and `BServiceVersionVersion`.

## Namespace and client names

Each namespace segment receives PascalCase identifier cleanup independently. For example,
`pet_store.models` becomes `PetStore.Models`. Namespace segments do not receive the acronym,
date/time, or `Url` conversions above.

The segments `Type`, `Array`, and `Enum` are prefixed with `_` after cleanup, for example
`type.array` becomes `_Type._Array`. A client adds a name to this escaping list only when its final
namespace segment exactly matches its cleaned, nested-prefixed client name during code-model
loading. For example, a `PetsClient` in `PetsClient.Services` alone does not register `PetsClient`;
a `PetsClient` in `Services.PetsClient` does. Registered names are then escaped wherever they occur
as matching namespace segments. When escaping changes a client's final namespace segment, the
generator reports `client-namespace-conflict`; use a client-name customization to resolve it.

When `package-name` supplies the root namespace, hyphens become dots and the first letter of each
segment is capitalized: `pet-store` produces `Pet.Store`. Otherwise, root namespace selection uses
the service or multi-service SDK namespace.

The shared client-generator core determines the initial client names and hierarchy. C# additionally:

- Appends `Client` to a non-exact multi-service root client name unless it already ends in `Client`,
  ignoring case.
- Cleans client names while loading the code model. Root clients and direct children keep their
  cleaned names; deeper clients prepend ancestor client names, excluding the root. For a hierarchy
  `A` -> `B` -> `C`, the deepest client is named `BC`.
- Applies the type-name acronym rules, subject to exact names, customizations, and compatibility.
- Names a child-client accessor `Get<ClientName>`, appending `Client` if the client name does not
  already end in it, ignoring case. Both `Pets` and `PetsClient` therefore produce `GetPetsClient`.

### Names derived from generated types

| Generated declaration                                        | Naming convention                                                                                              |
| ------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------- |
| Client-specific options type                                 | `<ClientName>Options`                                                                                          |
| Client settings type                                         | `<ClientName>Settings`                                                                                         |
| Shared options type, when clients are eligible to share one  | `<RootNamespaceWithoutDots>ClientOptions`                                                                      |
| Model factory type                                           | `<RootNamespaceWithoutDots>ModelFactory`                                                                       |
| Model factory method                                         | The generated model name                                                                                       |
| Properties exposed for client parameters in options/settings | The parameter name converted to PascalCase                                                                     |
| Single-service options version property                      | `Version`                                                                                                      |
| Multi-service options version property                       | `<LastServiceNamespaceSegment>ApiVersion`, disambiguated with the shortest unique namespace suffix when needed |

Options sharing requires multiple root clients without multi-service or per-service version
requirements, nonstandard endpoint parameters, or defaulted custom parameters requiring their own
options properties. It does not apply to every multi-client library.

Derived names follow a generated client's effective name, including acronym changes. Explicitly
customized dependent types are not automatically renamed.

## Synthesized names and collisions

Some naming decisions happen while building or loading the code model rather than in a C# casing
helper:

| Situation                                                        | Behavior                                                                                                                                                             |
| ---------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Constant or constant-derived enum used as a model property       | Uses `<ModelName><PropertyNameWithFirstLetterCapitalized>`                                                                                                           |
| Repeated constant names                                          | Later occurrences receive `1`, `2`, and subsequent numeric suffixes                                                                                                  |
| Repeated model names in the same target namespace                | Later occurrences receive `1`, `2`, and subsequent numeric suffixes                                                                                                  |
| Model property has the same name as its enclosing generated type | Appends `Property`, for example `Widget.Widget` becomes `Widget.WidgetProperty`                                                                                      |
| Additional-properties dictionaries                               | The first exposed dictionary is `AdditionalProperties`; additional dictionaries derive names from their value/collection types, such as `AdditionalStringProperties` |

When raw additional-property data is exposed alongside typed dictionaries, its property is named
`AdditionalBinaryDataProperties`; if it is the only exposed dictionary, it uses `AdditionalProperties`.

Anonymous models, unions converted to enums, and names derived from template instantiations can
already have synthesized names from the shared client-generator core before these steps run.
Numeric suffixes depend on discovery order and are not a naming-customization mechanism.

The collision rules in this reference are specific to their surfaces. There is no universal promise
that every pair of names collapsing to the same C# identifier will be disambiguated automatically.

## Overrides and backward compatibility

An ordinary `@clientName("...", "csharp")` supplies an SDK name but does not, by itself, disable
C# naming conversions. Use the shared client-generator core's `exact` helper when a supported
declaration must opt out of the normal name transformations:

```typespec
import "@azure-tools/typespec-client-generator-core";

using Azure.ClientGenerator.Core;

model Widget {
  @clientName(exact("CreationTime"), "csharp")
  creationTime: utcDateTime;

  ioStream: string;
}

// In client.tsp, preserve an intentional C# spelling without changing the wire name.
@@clientName(Widget.ioStream, exact("IoStream"), "csharp");
```

The property is named `CreationTime` rather than `CreatedOn`. Directly named model/enum types,
properties, enum values, operations, and method parameters with an exact name skip their normal
provider-level conversions and do not have a previous contract's spelling substituted for them.

An exact name is not an override of every generated declaration or language constraint:

- Client-name cleanup and nested-client prefixing happen while loading the code model, before
  provider-level exact-name handling.
- Constant-derived names and duplicate model/constant numbering are code-model building steps,
  separate from provider-level exact-name handling.
- A property matching its enclosing type still receives the `Property` collision suffix.
- Parameters derived from an exactly named property still use a camelCase form of the property name.
- Async methods and generated companion types still receive their usual suffixes.
- Namespace cleanup, generated API-version names, and C# keyword escaping are separate steps.

Handwritten C# customizations can explicitly rename or replace types and members. Matching
customizations take precedence over automatic normalization, including when a previous contract
also exists. See the [customization guide](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/.tspd/docs/customization.md)
for `[CodeGenType]`, `[CodeGenMember]`, and partial-method customization.

When a prior published contract is available, the generator preserves compatible existing names
rather than treating the tables above as a migration:

- Matching type names can retain their previous acronym, `Request`, or `Response` spelling.
- Matching public properties can retain their pre-normalization name. Date/time properties can
  also match a previous `<Stem>On` spelling when the type and semantic stem agree and no sibling or
  explicit customization owns the name.
- Operations and enum members can retain previously published `Url` and acronym spellings.
- Unambiguous enum members can retain underscores and casing.
- Method parameters, constructors, and model-factory methods can retain published parameter names
  to avoid breaking callers using named arguments.

These are matching rules, not a blanket guarantee that arbitrary renames will be inferred. See the
[backward-compatibility guide](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/docs/backward-compatibility.md)
for the supported contract-matching scenarios.

## Implementation reference

The following sources define the built-in rules and their exceptions:

| Area                                          | Source                                                                                                                                                                                                                                                                                                                                                                               |
| --------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Identifier cleanup and parameter casing       | [Input `StringExtensions`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator.Input/src/Extensions/StringExtensions.cs)                                                                                                                                                                                              |
| Acronyms, date/time names, and `Url` suffixes | [`CSharpNameExtensions`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/src/Shared/CSharpNameExtensions.cs)                                                                                                                                                                                                      |
| Models and properties                         | [`ModelProvider`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/src/Providers/ModelProvider.cs), [`PropertyProvider`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/src/Providers/PropertyProvider.cs)                                     |
| Enums and API versions                        | [`EnumProvider`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/src/Providers/EnumProvider.cs), [`ApiVersionEnumProvider`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/src/Providers/ApiVersionEnumProvider.cs)                           |
| Clients, operation names, and derived types   | [`ClientProvider`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator.ClientModel/src/Providers/ClientProvider.cs), [`ClientOptionsProvider`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator.ClientModel/src/Providers/ClientOptionsProvider.cs) |
| Paging parameters                             | [`RestClientProvider`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator.ClientModel/src/Providers/RestClientProvider.cs)                                                                                                                                                                                           |
| Code-model client cleanup and nesting         | [`TypeSpecSerialization`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator.Input/src/InputTypes/Serialization/TypeSpecSerialization.cs)                                                                                                                                                                            |
| Synthesized names and duplicate numbering     | [`client-model-builder`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/emitter/src/lib/client-model-builder.ts)                                                                                                                                                                                                                                        |
| Namespace cleanup and root-name selection     | [`TypeFactory`](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/generator/Microsoft.TypeSpec.Generator/src/TypeFactory.cs), [emitter utilities](https://github.com/microsoft/typespec/blob/main/packages/http-client-csharp/emitter/src/lib/utils.ts)                                                                                                    |
