---
changeKind: feature
packages:
  - "@typespec/http-client-python"
---

Azure operations using `@lroStatusMetadata` or `@lroOperationId` share a `MetadataLROPoller` (or `AsyncMetadataLROPoller`) by default. Its `details` mapping exposes selected status metadata and, when available, the server-issued identifier under `operation_id`. Set `@clientOption("lroPollerName", "<Name>", "python")` on a namespace or client to rename the shared poller, and `@clientOption("lroOperationIdProperty", "<name>", "python")` to add the named top-level ID property to that class. Individual operations can override either option. These values refresh on polling and repopulate after resuming from a continuation token. Operations without these annotations retain their existing pollers.

```python
poller = client.begin_analyze_document(document)
result = poller.result()
print(poller.details["operation_id"])
print(poller.details)
```
