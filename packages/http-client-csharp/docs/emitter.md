---
title: "Emitter usage"
---

## Emitter usage

1. Via the command line

```bash
tsp compile . --emit=@typespec/http-client-csharp
```

2. Via the config

```yaml
emit:
  - "@typespec/http-client-csharp"
```

The config can be extended with options as follows:

```yaml
emit:
  - "@typespec/http-client-csharp"
options:
  "@typespec/http-client-csharp":
    option: value
```

## C# acronym casing

The generator implements the [casing](https://github.com/Azure/azure-sdk-for-net/blob/main/.github/skills/code-review/references/naming-rules.md#fdg-naming-casing)
and [acronym](https://github.com/Azure/azure-sdk-for-net/blob/main/.github/skills/code-review/references/naming-rules.md#fdg-naming-acronyms)
rules using an explicit whitelist, within the documented
[public-surface](https://github.com/Azure/azure-sdk-for-net/blob/main/.github/skills/code-review/references/naming-rules.md#naming-public-surface)
and [new-or-renamed API](https://github.com/Azure/azure-sdk-for-net/blob/main/.github/skills/code-review/references/naming-rules.md#naming-new-or-renamed)
scope. It does not infer a convention for every abbreviation or implement the other naming rules.

`IO`, `IP`, `DB`, and `OS` remain uppercase; `Id` and `Vm` are exceptions.
The recognized longer tokens use `Http`, `Https`, `Xml`, `Json`, `Sql`, `Uri`, `Tls`,
`Ssl`, `Cpu`, `Gpu`, `Dns`, `Tcp`, `Udp`, `Sas`, `Aks`, `Acl`, and `Api`.
Existing `Ipv4`/`IpV4` and `Ipv6`/`IpV6` conversions produce `IPv4` and `IPv6`.
Parameters lowercase the initial token only: `IOStream` becomes `ioStream`, while
`SourceIPAddress` becomes `sourceIPAddress`.

Matching respects identifier boundaries. An uppercase run is split only if the
entire run consists of known tokens: `HTTPSQLClient` becomes `HttpSqlClient`,
`HTTPSASKey` becomes `HttpSasKey`, and `HTTPXMLClient` becomes `HttpXmlClient`.
`HTTPSClient` still uses the complete `Https` token. A longer prefix is not chosen
when it would leave an unrecognized remainder.

Unknown uppercase runs and ambiguous mixed spellings such as `IoT` are preserved;
an initial `IoT` parameter uses normal camel casing (`ioT`), not an `IOT` acronym rewrite.
Algorithm-specific tokens such as `AES`, `ECDSA`, `ECDH`, `DSA`, and `EC` are not
in this whitelist and are not automatically expanded or respelled.
This casing rule does not change `Url` to `Uri` or insert version underscores.
Existing, separate naming conventions still apply.

Names are chosen on providers, so references and serialization use the same final
symbol. Acronym projection does not rewrite wire names or shared parameter/property inputs. Exact names,
handwritten customizations, factory-provided parameter names, and matching published
contracts take precedence. Historical lookups include the generator's previous
`Ip`/`Db`/`Os`/IP-version spelling, not just the raw input identifier.
If normalization would merge declarations, the generator retains their distinct
names, preferring a free historical spelling before a raw fallback. Existing
collision mechanisms add a suffix only when needed; incompatible explicit method
names use the existing signature-collision diagnostic rather than silently merging calls.

Use a C#-scoped exact override in `client.tsp` when a spelling is intentional:

```typespec
@@clientName(MyService.Widget, Azure.ClientGenerator.Core.exact("HTTPWidget"), "csharp");
```

For existing GA libraries, supply the last-contract inputs used by the generator
and review the generated API diff before adopting the new conventions. Do not
bulk-rename shipped APIs or change aliases/suppressions merely to match the defaults.

## Emitter options

### `emitter-output-dir`

**Type:** `absolutePath`

Defines the emitter output directory. Defaults to `{output-dir}/@typespec/http-client-csharp`
See [Configuring output directory for more info](https://typespec.io/docs/handbook/configuration/configuration/#configuring-output-directory)

### `api-version`

**Type:** `string`

For TypeSpec files using the [`@versioned`](https://typespec.io/docs/libraries/versioning/reference/decorators/#@TypeSpec.Versioning.versioned) decorator, set this option to the version that should be used to generate against.

### `generate-protocol-methods`

**Type:** `boolean`

Set to `false` to skip generation of protocol methods. The default value is `true`.

### `generate-convenience-methods`

**Type:** `boolean`

Set to `false` to skip generation of convenience methods. The default value is `true`.

### `unreferenced-types-handling`

**Type:** `"removeOrInternalize" | "internalize" | "keepAll"`

Defines the strategy on how to handle unreferenced types. The default value is `removeOrInternalize`.

### `new-project`

**Type:** `boolean`

Set to `true` to overwrite the csproj if it already exists. The default value is `false`.

### `save-inputs`

**Type:** `boolean`

Set to `true` to save the `tspCodeModel.json` and `Configuration.json` files that are emitted and used as inputs to the generator. The default value is `false`.

### `package-name`

**Type:** `string`

Define the package name. If not specified, the first namespace defined in the TypeSpec is used as the package name.

### `debug`

**Type:** `boolean`

Set to `true` to automatically attempt to attach to a debugger when executing the C# generator. The default value is `false`.

### `logLevel`

**Type:** `"info" | "debug" | "verbose"`

Set the log level for which to collect traces. The default value is `info`.

### `disable-xml-docs`

**Type:** `boolean`

Set to `true` to disable XML documentation generation. The default value is `false`.

### `disable-roslyn-reduce`

**Type:** `boolean`

Set to `true` to skip the Roslyn reduce (simplification) post-processing step. This speeds up generation and is useful when iterating quickly. The default value is `false`.

### `generator-name`

**Type:** `string`

The name of the generator. By default this is set to `ScmCodeModelGenerator`. Generator authors can set this to the name of a generator that inherits from `ScmCodeModelGenerator`.

### `emitter-extension-path`

**Type:** `string`

Allows emitter authors to specify the path to a custom emitter package, allowing you to extend the emitter behavior. This should be set to `import.meta.url` if you are using a custom emitter.

### `plugins`

**Type:** `array`

Paths to generator plugin assemblies (DLLs) or directories containing plugin assemblies. Each plugin must contain a class that extends `GeneratorPlugin`. Paths may be absolute or relative to the resolved `emitter-output-dir`. For example, to load plugins that live in a `codegen` folder under the output directory:

```yaml
options:
  "@typespec/http-client-csharp":
    plugins:
      - "codegen/MyPlugin.dll" # file relative to emitter-output-dir
      - "codegen" # directory containing plugin assemblies
      - "/abs/path/to/MyPlugin.dll" # absolute path used as-is
```

See [Generator plugins](./plugins.md) for a walkthrough on authoring and using plugins.

### `license`

**Type:** `object`

License information for the generated client code.

### `sdk-context-options`

**Type:** `object`

The SDK context options that implement the `CreateSdkContextOptions` interface from the [`@azure-tools/typespec-client-generator-core`](https://www.npmjs.com/package/@azure-tools/typespec-client-generator-core) package to be used by the CSharp emitter.
