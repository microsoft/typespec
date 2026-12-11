---
changeKind: feature
packages:
  - "@typespec/http-client-python"
---

Generate operation-specific pollers for Azure operations using `@lroStatusMetadata` or `@lroOperationId`. For example, `begin_analyze_document` returns an `AnalyzeDocumentLROPoller` or an `AsyncAnalyzeDocumentLROPoller`. Their `details` mapping exposes selected status metadata and, when available, the server-issued identifier under `operation_id`. Configure `@clientOption("lroOperationIdProperty", "<name>", "python")` on an operation to also expose the identifier through the named top-level poller property. These values refresh on polling and repopulate after resuming from a continuation token. Operations without these annotations retain their existing pollers.

```python
poller = client.begin_analyze_document(document)
result = poller.result()
print(poller.details["operation_id"])
print(poller.details)
```
