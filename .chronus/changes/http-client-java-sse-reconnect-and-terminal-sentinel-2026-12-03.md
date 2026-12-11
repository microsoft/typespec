---
changeKind: feature
packages:
  - "@typespec/http-client-java"
---

Add opt-in SSE automatic reconnection (`enable-sse-reconnect`, default `false`) and drop-and-stop literal `@terminalEvent` sentinel support for typed Server-Sent Events (SSE) streams.

```tsp
@events
union ResponseEvents {
  @Events.contentType("application/json")
  responseCreated: ResponseCreated,

  @Events.contentType("application/json")
  responseDelta: ResponseDelta,

  @Events.contentType("text/plain")
  @terminalEvent
  "[DONE]",
}
```
