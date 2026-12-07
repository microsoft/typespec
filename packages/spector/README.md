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

Mock API `uri` values are registered as Express 5 route patterns. By default, Spector automatically escapes unescaped mid-segment `:name` suffixes (such as `/translations:start`) before registering the route with Express so literal colon actions do not act as route parameters or match longer actions like `/translations:start-with-path`.

```ts
{
  kind: "MockApiDefinition",
  method: "post",
  uri: "/translations:start",
  response: { status: 202 },
}
```

Segment-leading parameters (such as `/items/:id` or `/optional{/:id}`) and mid-segment parameters with a matching key in `request.pathParams` remain Express route parameters. Pre-escaped literal colons (`\\:`) continue to work and have their escape removed in server-test requests.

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
