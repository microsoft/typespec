# Spector

Spector is a tool and typespec library used to describe spec for various protocols and running mock server and mock client based on these specs and some mock apis data.

## Scenario project features

Scenario compilation and mock API validation honor compiler feature flags in the scenario's project configuration. For example, place this `tspconfig.yaml` next to a scenario using `union extends`:

```yaml
kind: project
features:
  - union-extends
```

Configuration errors are reported alongside TypeSpec diagnostics. Spector continues to compile without emitting code and treats compiler warnings as errors; emitter and linter settings do not change its validation behavior.

## Mock API routing

Mock API `uri` values are Express route patterns by default. Named parameters, including mid-segment parameters such as `/files:extension`, work whether or not `request.pathParams` is supplied. `request.pathParams` only provides values for outgoing server-test calls; it does not declare route parameters.

Set `uriMode: "literal"` to match an exact path instead. This prevents a colon action such as `/translations:start` from capturing `/translations:start-with-path`:

```ts
{
  kind: "MockApiDefinition",
  method: "post",
  uri: "/translations:start",
  uriMode: "literal",
  response: { status: 202 },
}
```

Opt in on each affected endpoint. In literal mode, all route pattern characters are literal, matching is case-sensitive, and trailing slashes must match exactly. Server-test calls use the `uri` unchanged, without Express unescaping or `request.pathParams` substitution. Query values from `request.query` are still appended normally. Existing Express patterns and escaped colons continue to work without opting in.

## Commands

### `serve`

```bash
tsp serve ./path/to/specs/
tsp serve ./path/to/specs/ --port 3000
```

### `server start` and `server stop`

Start the server and stop the server in a separate process.

```bash
tsp server start ./path/to/specs/
... run tests ...
tsp server stop
```

### `knock`

```bash
tsp knock ./path/to/specs/
tsp knock ./path/to/specs/ --baseUrl http://localhost:3000
tsp knock ./path/to/specs/ --filter "payload/multipart/**/*"
```

### Options:

| Option      | Description                              | Default                 |
| ----------- | ---------------------------------------- | ----------------------- |
| `--baseUrl` | Base url for the server                  | `http://localhost:3000` |
| `--filter`  | Filters for which scenarios to run(glob) |                         |
