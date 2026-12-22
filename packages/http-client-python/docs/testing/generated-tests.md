# Generated tests

This guide covers recorded-test setup produced by the Python emitter for Azure SDKs.
The generated setup uses shared utilities from the Azure SDK for Python repository.
Those utilities are not emitter-owned APIs.

## Prerequisites

Use an Azure SDK for Python checkout with the test dependencies required by the generated tests.
For management-plane tests, `devtools_testutils` must export `ignore_api_version()`, introduced
by [Azure/azure-sdk-for-python#50466](https://github.com/Azure/azure-sdk-for-python/issues/50466).

Do not regenerate or adopt this management-plane setup with older test utilities.
The helper must be available before the emitter change is released.

## Generated setup and scope

Generated test setup lives in `generated_tests/conftest.py` under the SDK output directory.
The session-scoped, automatically used `add_sanitizers(test_proxy)` fixture configures the test proxy
and existing sanitizers. This setup is shared by synchronous and asynchronous tests.

For management-plane (`azure-arm`) output, the fixture calls `ignore_api_version()` once per
pytest session, after the `test_proxy` dependency initializes. The helper is not called during import.
Data-plane output does not import or call this helper; its setup is unchanged.

## API-version matching

`ignore_api_version()` configures playback matching to ignore the value of the `api-version`
query parameter. It does not ignore whether the parameter is present.

The helper retains the common matcher header exclusions. It changes playback matching only:
recording and live behavior, requested API versions, and saved request URLs remain unchanged.
The emitter does not change the shared test-proxy startup defaults.

A call from the session fixture configures the shared proxy matcher, not a package-isolated matcher.
Review other tests and custom matcher settings that use the same proxy before adopting it.

## Adopt in existing tests

For hand-maintained management-plane setup, add the import and call to the existing session fixture.
The following excerpt omits sanitizer calls; keep the existing sanitizers when applying it.

```python
import pytest
from devtools_testutils import ignore_api_version, test_proxy


@pytest.fixture(scope="session", autouse=True)
def add_sanitizers(test_proxy):
    ignore_api_version()
```

Keep the `test_proxy` fixture dependency so proxy initialization happens before the helper call.
Do not call the helper at module scope or add a separate call for each synchronous and asynchronous
test.

Review custom matchers first. Later matcher customizations can replace the matcher configured by
this helper. Do not assume arbitrary matcher settings will be merged automatically.

## Regeneration and customization

Regenerating tests replaces `generated_tests/conftest.py`. Review the generated diff and reapply
required customizations, including sanitizer and matcher settings.

The generated fixture retains the existing identity, cookie, and access-token sanitizers.
Ignoring an API-version value is a matching policy, not a replacement for sanitizing sensitive data.

## Limitations

Successful playback does not establish compatibility with a different API version or payload schema.
Run live validation when service behavior changes.

## Related references

- [Documentation index](../README.md)
- [Generated fixture template](../../generator/pygen/codegen/templates/conftest.py.jinja2)
- [Fixture generation tests](../../tests/unit/test_generated_conftest.py)
- [Shared helper design](https://github.com/Azure/azure-sdk-for-python/issues/50466)
