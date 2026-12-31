# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import AsyncMock, Mock
import json

import pytest
from azure.core.pipeline import PipelineContext, PipelineResponse
from azure.core.pipeline.transport import HttpRequest
from azure.core.polling import AsyncNoPolling, NoPolling
from azure.core.polling.base_polling import BadStatus
from azure.core.utils import case_insensitive_dict
from jinja2 import Environment, FileSystemLoader, StrictUndefined

from pygen import OptionsDict
from pygen.codegen.models import CodeModel, build_type
from pygen.codegen.models.lro_operation import LROOperationBase
from pygen.codegen.models.response import LROResponse
from pygen.codegen.serializers.builder_serializer import LROOperationSerializer


@pytest.fixture(scope="session", autouse=True)
def testserver():
    yield


@pytest.fixture(params=[False, True], ids=["data-plane", "arm"])
def polling(request):
    env = Environment(
        loader=FileSystemLoader(Path(__file__).parents[3] / "generator/pygen/codegen/templates"),
        undefined=StrictUndefined,
        trim_blocks=True,
        lstrip_blocks=True,
    )
    namespace = {}
    exec(
        env.get_template("polling.py.jinja2").render(
            code_model=SimpleNamespace(
                license_header="",
                options={"azure-arm": request.param},
                get_metadata_pollers=lambda async_mode: [
                    {
                        "name": "AsyncMetadataLROPoller" if async_mode else "MetadataLROPoller",
                        "operation_id_property": None,
                    },
                    {
                        "name": "AsyncGetJobLROPoller" if async_mode else "GetJobLROPoller",
                        "operation_id_property": "id",
                    },
                ],
            )
        ),
        namespace,
    )
    return SimpleNamespace(**namespace)


def response(body, headers=None, status_code=200):
    return SimpleNamespace(
        json=lambda: body,
        text=lambda: json.dumps(body),
        content=b"json" if body is not None else b"",
        headers=headers or {},
        status_code=status_code,
    )


def test_latest_metadata_replaces_missing_and_changed_values(polling):
    state = polling._LroMetadata({k: [k] for k in ("progress", "errors")}, deserialize_monitor=lambda body: body)
    assert state.details == {"progress": None, "errors": None}
    state.update(response({"progress": 10}))
    assert state.details == {"progress": 10, "errors": None}
    for terminal_state in ("Failed", "Canceled"):
        state.update(response({"status": terminal_state, "errors": ["item error"]}))
        assert state.details == {"progress": None, "errors": ["item error"]}
    state.update(response(None))
    assert state.details == {"progress": None, "errors": None}


def test_monitor_is_deserialized_once_and_selected_client_properties_are_preserved(polling):
    calls = []

    def deserialize(body):
        calls.append(body)
        return SimpleNamespace(
            operation_id=body["metadataId"],
            progress=SimpleNamespace(completed=body["progress"]["done"]),
            server_id=body.get("serverId"),
        )

    state = polling._LroMetadata(
        {"operation_id": ["operation_id"], "completed": ["progress", "completed"]},
        deserialize_monitor=deserialize,
        operation_id_path=["server_id"],
    )
    state.update(response({"metadataId": "metadata", "progress": {"done": 2}, "serverId": "server"}))
    assert len(calls) == 1
    assert state.details == {"operation_id": "server", "completed": 2}
    assert state.operation_id == "server"
    state.update(response({"metadataId": "metadata", "progress": {"done": 3}}))
    assert state.details == {"operation_id": "metadata", "completed": 3}
    assert state.operation_id is None


def test_metadata_decode_errors_preserve_last_snapshot(polling, caplog):
    def deserialize(body):
        if body.get("bad"):
            raise ValueError("invalid monitor value")
        return body

    state = polling._LroMetadata({"progress": ["progress"]}, deserialize_monitor=deserialize)
    state.update(response({"progress": 1}))
    invalid_json = response({})
    invalid_json.json = lambda: json.loads("not json")
    state.update(invalid_json)
    state.update(response({"bad": True}))
    assert state.details == {"progress": 1}
    assert "metadata" in caplog.text.lower()
    state.update(response({"progress": 2}))
    assert state.details == {"progress": 2}


@pytest.mark.asyncio
@pytest.mark.parametrize("async_mode", [False, True], ids=["sync", "async"])
async def test_non_success_poll_preserves_last_metadata(polling, monkeypatch, async_mode):
    state = polling._LroMetadata({"progress": ["progress"]}, deserialize_monitor=lambda body: body)
    state.update(response({"progress": 1}))
    cls = polling._AsyncMetadataPolling if async_mode else polling._MetadataPolling
    method = cls(0, lro_metadata=state)
    method._operation = SimpleNamespace(get_polling_url=lambda: POLL_URL)
    failed_response = pipeline_response({"error": "failed"})
    failed_response.http_response.status_code = 400
    if async_mode:

        async def request_status(*args, **kwargs):
            return failed_response

    else:

        def request_status(*args, **kwargs):
            return failed_response

    monkeypatch.setattr(cls.__mro__[1], "request_status", request_status)
    with pytest.raises(BadStatus):
        result = method.update_status()
        if async_mode:
            await result
    assert state.details == {"progress": 1}


@pytest.mark.asyncio
@pytest.mark.parametrize("async_mode", [False, True], ids=["sync", "async"])
async def test_metadata_decode_error_does_not_fail_polling(polling, monkeypatch, caplog, async_mode):
    def deserialize(body):
        if body.get("bad"):
            raise ValueError("invalid monitor metadata")
        return body

    state = polling._LroMetadata({"progress": ["progress"]}, deserialize_monitor=deserialize)
    state.update(response({"progress": 1}))
    cls = polling._AsyncMetadataPolling if async_mode else polling._MetadataPolling
    method = cls(0, lro_metadata=state)
    method._operation = SimpleNamespace(get_polling_url=lambda: POLL_URL, get_status=lambda _: "Succeeded")
    response_mock = AsyncMock if async_mode else Mock
    monkeypatch.setattr(
        cls.__mro__[1],
        "request_status",
        response_mock(return_value=pipeline_response({"status": "Succeeded", "bad": True})),
    )

    result = method.update_status()
    if async_mode:
        await result
    assert method.status() == "Succeeded"
    assert state.details == {"progress": 1}
    assert "metadata" in caplog.text.lower()


@pytest.mark.parametrize("location", ["ResponseHeader", "ResponseBody", "Self"])
def test_selected_uri_segment_and_body_precedence(polling, location):
    state = polling._LroMetadata(
        {},
        deserialize_monitor=lambda body: body,
        operation_id_path=["wire-id"],
        operation_id_uri={
            "location": location,
            "property": "monitor",
            "pattern": r"/operations/(?P<operation_id>[^/]+)/status/?$",
        },
    )
    url = "https://example.test/prefix/operations/uri%20id/status?api-version=1#fragment"
    initial = response(url if location == "Self" else {"monitor": url}, {"monitor": url})
    state.initialize(initial)
    assert state.operation_id == "uri id"
    assert state.details == {"operation_id": "uri id"}
    state.update(response({"wire-id": "body-id"}))
    assert state.operation_id == "body-id"
    assert state.details == {"operation_id": "body-id"}
    state.update(response({"wire-id": None}))
    assert state.operation_id == "uri id"
    assert state.details == {"operation_id": "uri id"}


def test_unmatched_uri_does_not_invent_an_operation_id(polling):
    state = polling._LroMetadata(
        {},
        deserialize_monitor=lambda body: body,
        operation_id_uri={
            "location": "ResponseHeader",
            "property": "Operation-Location",
            "pattern": r"/operations/(?P<operation_id>[^/]+)/status/?$",
        },
    )
    state.initialize(response(None, {"Operation-Location": "https://example.test/unrelated"}))
    assert state.operation_id is None
    assert "operation_id" not in state.details


@pytest.mark.parametrize("location", ["ResponseBody", "Self"])
def test_rehydrated_polling_link_from_response_text(polling, location):
    state = polling._LroMetadata(
        {},
        deserialize_monitor=lambda body: body,
        operation_id_uri={"location": location, "property": "link", "pattern": r"/jobs/(?P<operation_id>[^/]+)$"},
    )
    link = "https://example.test/jobs/resumed%20job"
    text = json.dumps(link if location == "Self" else {"link": link})
    state.rehydrated = True
    state.initialize(SimpleNamespace(content=text.encode(), text=lambda: text))
    assert state.details == {"operation_id": "resumed job"}


def test_initial_monitor_and_rehydration(polling):
    state = polling._LroMetadata(
        {"progress": ["progress"]}, deserialize_monitor=lambda body: body, initial_response_is_monitor=True
    )
    state.initialize(response({"progress": 1}))
    assert state.details == {"progress": 1}
    resumed = polling._LroMetadata(
        {"progress": ["progress"]}, deserialize_monitor=lambda body: body, initial_response_is_monitor=True
    )
    resumed.rehydrated = True
    resumed.initialize(response({"progress": 1}))
    assert resumed.details == {"progress": None}
    resumed.update(response({"progress": 2}))
    assert resumed.details == {"progress": 2}


POLL_URL = "https://example.test/operations/uri%20id/status?api-version=1&token=opaque"
FINAL_URL = "https://example.test/result"


class _HttpResponse:
    def __init__(self, request, body, initial):
        self.content = json.dumps(body).encode()
        self.request = request
        self.status_code = 202 if initial else 200
        self.reason = "Accepted" if initial else "OK"
        self.headers = case_insensitive_dict(
            {"Operation-Location": POLL_URL, "Azure-AsyncOperation": POLL_URL, "Location": FINAL_URL} if initial else {}
        )

    def json(self):
        return json.loads(self.content)

    def body(self):
        return self.content

    def text(self):
        return self.content.decode()


def pipeline_response(body, *, initial=False):
    request = HttpRequest(
        "POST" if initial else "GET",
        "https://example.test/start" if initial else POLL_URL,
        headers={"x-ms-client-request-id": "request-id"},
    )
    http_response = _HttpResponse(request, body, initial)
    return PipelineResponse(request, http_response, PipelineContext(None))


def metadata_state(polling):
    return polling._LroMetadata(
        {"progress": ["progress"]},
        deserialize_monitor=lambda body: body,
        operation_id_path=["id"],
        operation_id_uri={
            "location": "ResponseHeader",
            "property": "Operation-Location",
            "pattern": r"/operations/(?P<operation_id>[^/]+)/status/?$",
        },
        initial_response_is_monitor=True,
    )


@pytest.mark.asyncio
@pytest.mark.parametrize("async_mode", [False, True], ids=["sync", "async"])
async def test_final_get_at_polling_url_preserves_monitor_metadata(polling, async_mode):
    urls = []
    bodies = iter([{"status": "Succeeded", "progress": 2, "id": "body-id"}, {"final": True}])

    def run_sync(request, **kwargs):
        urls.append(request.url)
        return pipeline_response(next(bodies))

    async def run_async(request, **kwargs):
        return run_sync(request, **kwargs)

    run = run_async if async_mode else run_sync
    client = SimpleNamespace(
        send_request=run,
        get=lambda url: HttpRequest("GET", url),
        _pipeline=SimpleNamespace(run=run, _transport=SimpleNamespace(sleep=lambda _: None)),
    )
    initial = pipeline_response({"status": "Running", "progress": 0}, initial=True)
    initial.http_response.headers["Location"] = POLL_URL
    state = metadata_state(polling)
    method_class = polling._AsyncMetadataPolling if async_mode else polling._MetadataPolling
    poller_class = polling.AsyncMetadataLROPoller if async_mode else polling.MetadataLROPoller
    poller = poller_class(
        client,
        initial,
        lambda value: value.http_response.json(),
        method_class(0, lro_metadata=state),
        lro_metadata=state,
    )

    result = await poller.result() if async_mode else poller.result()
    assert result == {"final": True}
    assert urls == [POLL_URL, POLL_URL]
    assert poller.details == {"progress": 2, "operation_id": "body-id"}
    assert not hasattr(type(poller), "operation_id")


@pytest.mark.parametrize("async_mode", [False, True], ids=["sync", "async"])
def test_operation_id_property_is_generated_only_when_configured(polling, async_mode):
    poller_class = polling.AsyncGetJobLROPoller if async_mode else polling.GetJobLROPoller
    default_class = polling.AsyncMetadataLROPoller if async_mode else polling.MetadataLROPoller
    state = metadata_state(polling)
    state.update(response({"status": "Running", "progress": 4, "id": "body-id"}))
    poller = poller_class.__new__(poller_class)
    poller._lro_metadata = state

    assert poller.id == "body-id"
    assert not hasattr(default_class, "operation_id")


@pytest.mark.asyncio
@pytest.mark.parametrize("async_mode", [False, True], ids=["sync", "async"])
async def test_metadata_poller_constructor_and_resume_accept_missing_metadata(polling, async_mode):
    poller_class = polling.AsyncMetadataLROPoller if async_mode else polling.MetadataLROPoller
    polling_method_class = polling._AsyncMetadataPolling if async_mode else polling._MetadataPolling
    client = SimpleNamespace(
        send_request=AsyncMock() if async_mode else Mock(),
        get=lambda url: HttpRequest("GET", url),
        _pipeline=SimpleNamespace(run=AsyncMock() if async_mode else Mock(), _transport=SimpleNamespace(sleep=Mock())),
    )
    initial = pipeline_response({"status": "Running"}, initial=True)
    polling_method = polling_method_class(0)
    poller = poller_class(client, initial, lambda value: value.http_response.json(), polling_method)

    assert poller.details == {}
    polling_method.from_continuation_token = Mock(return_value=(client, initial, lambda value: value))
    resumed = poller_class.from_continuation_token(polling_method, "token")

    assert type(resumed) is poller_class
    assert resumed.details == {}


@pytest.mark.asyncio
@pytest.mark.parametrize("async_mode", [False, True], ids=["sync", "async"])
async def test_resume_no_polling_with_decoded_response(polling, async_mode):
    strategy = AsyncNoPolling if async_mode else NoPolling
    poller_class = polling.AsyncMetadataLROPoller if async_mode else polling.MetadataLROPoller
    original = strategy()
    original.initialize(None, {"result": "ready"}, lambda response: response["result"])
    resumed = poller_class.from_continuation_token(
        strategy(), original.get_continuation_token(), deserialization_callback=lambda response: response["result"]
    )
    assert (await resumed.result() if async_mode else resumed.result()) == "ready"
    assert resumed.details == {}


@pytest.mark.asyncio
@pytest.mark.parametrize("async_mode", [False, True], ids=["sync", "async"])
async def test_public_resume_restores_metadata_from_polling_method(polling, async_mode):
    def run_sync(request, **kwargs):
        return pipeline_response({"status": "Succeeded", "progress": 7, "id": "body-id"})

    async def run_async(request, **kwargs):
        return run_sync(request, **kwargs)

    run = run_async if async_mode else run_sync
    client = SimpleNamespace(
        send_request=run,
        get=lambda url: HttpRequest("GET", url),
        _pipeline=SimpleNamespace(run=run, _transport=SimpleNamespace(sleep=lambda _: None)),
    )
    initial = pipeline_response({"status": "Running", "progress": 0}, initial=True)
    original_state = metadata_state(polling)
    method_class = polling._AsyncMetadataPolling if async_mode else polling._MetadataPolling
    poller_class = polling.AsyncGetJobLROPoller if async_mode else polling.GetJobLROPoller
    polling_method = method_class(0, lro_metadata=original_state)
    polling_method.from_continuation_token = Mock(return_value=(client, initial, lambda value: None))

    resumed = poller_class.from_continuation_token(polling_method, "token")

    assert resumed.polling_method()._lro_metadata is resumed._lro_metadata
    assert resumed._lro_metadata is not original_state
    await resumed.result() if async_mode else resumed.result()
    assert resumed.details == {"progress": 7, "operation_id": "body-id"}
    assert resumed.id == "body-id"


class _TestLROOperationSerializer(LROOperationSerializer):
    def response_headers_and_deserialization(self, builder, response):
        return ["deserialized = response.json()"]


@pytest.mark.parametrize("models_mode", [None, "dpg"])
@pytest.mark.parametrize("generate_typeddict_only", [False, True])
def test_lro_response_is_available_for_deserialization(models_mode, generate_typeddict_only):
    code_model = SimpleNamespace(
        options={"models-mode": models_mode},
        generate_typeddict_only=generate_typeddict_only,
        get_serialize_namespace=lambda *args, **kwargs: "test",
    )
    serializer = _TestLROOperationSerializer(code_model, async_mode=False, client_namespace="test")
    operation = SimpleNamespace(
        lro_response=SimpleNamespace(headers=[], type=object()),
    )

    generated = serializer.get_long_running_output(operation)

    assert "    response = pipeline_response.http_response" in generated
    assert "    deserialized = response.json()" in generated


@pytest.mark.parametrize(
    "models_mode, typed_dict_only, expected",
    [
        ("dpg", False, ["parent_", "class_"]),
        ("msrest", False, ["parent_", "class_"]),
        ("none", False, ["wire.parent", "wire.class"]),
        ("dpg", True, ["wire.parent", "wire.class"]),
    ],
)
def test_monitor_metadata_paths_use_model_names_or_wire_names(models_mode, typed_dict_only, expected):
    code_model = CodeModel(
        {
            "namespace": "sample",
            "clients": [
                {
                    "name": "client",
                    "namespace": "sample",
                    "moduleName": "sample",
                    "parameters": [],
                    "url": "",
                    "operationGroups": [],
                }
            ],
        },
        OptionsDict({"models-mode": models_mode, "flavor": "azure", "tsp_file": True}),
    )
    monitor = build_type(
        {
            "type": "model",
            "base": "dpg",
            "name": "Monitor",
            "snakeCaseName": "monitor",
            "typedDictOnly": typed_dict_only,
            "properties": [
                {
                    "wireName": "wire.parent",
                    "clientName": "parent_",
                    "optional": True,
                    "type": {
                        "type": "model",
                        "base": "dpg",
                        "name": "Details",
                        "snakeCaseName": "details",
                        "properties": [
                            {
                                "wireName": "wire.class",
                                "clientName": "class_",
                                "optional": True,
                                "type": {"type": "string"},
                            }
                        ],
                    },
                }
            ],
        },
        code_model,
    )
    operation = LROOperationBase.__new__(LROOperationBase)
    operation.code_model = code_model
    operation.status_monitor_type = monitor
    properties = operation._metadata_properties(["wire.parent", "wire.class"])
    assert properties[-1].client_name == "class_"
    assert operation._metadata_path(properties) == expected


@pytest.mark.parametrize("async_mode", [False, True])
@pytest.mark.parametrize("subdir", [None, "_generated"])
@pytest.mark.parametrize("name", ["AnalyzeDocumentLROPoller", "_AnalyzeDocumentLROPoller"])
def test_metadata_poller_paths_use_the_public_package(async_mode, subdir, name):
    response = LROResponse.__new__(LROResponse)
    response.code_model = SimpleNamespace(namespace="sample", options={"generation-subdir": subdir})
    response.metadata_poller_name = name
    package = f"sample.{subdir}" if subdir else "sample"

    if name.startswith("_"):
        expected = f"{package}._polling.{'_AsyncAnalyzeDocumentLROPoller' if async_mode else name}"
    else:
        expected = f"{package}.aio.AsyncAnalyzeDocumentLROPoller" if async_mode else f"{package}.{name}"
    assert response.get_poller_path(async_mode) == expected
    assert response.get_polling_method_path(async_mode) == (
        f"{package}._polling._AsyncMetadataPolling" if async_mode else f"{package}._polling._MetadataPolling"
    )


def _metadata_operation(name, *, poller_name=None, operation_id_property=None):
    operation = LROOperationBase.__new__(LROOperationBase)
    operation.name = name
    operation.internal = False
    operation.abstract = False
    operation.lro_metadata = {"pollerName": poller_name} if poller_name else {"statusMetadata": []}
    operation.operation_id_property = operation_id_property
    operation.operation_id_path = None
    operation.status_metadata = []
    operation.responses = [SimpleNamespace()]
    operation.overloads = []
    return operation


@pytest.mark.parametrize("shared_name", [None, "LegacyLROPoller"])
def test_metadata_pollers_share_the_configured_class(shared_name):
    expected_name = shared_name or "MetadataLROPoller"
    operations = [
        _metadata_operation("begin_analyze_document", poller_name=shared_name, operation_id_property="id"),
        _metadata_operation("begin_analyze_layout", poller_name=shared_name, operation_id_property="id"),
        _metadata_operation("begin_translate", poller_name="TranslateLROPoller", operation_id_property="id"),
        _metadata_operation("begin_sample", poller_name="SampleClient"),
    ]
    code_model = CodeModel.__new__(CodeModel)
    code_model.namespace = "sample"
    code_model.clients = [SimpleNamespace(name="SampleClient", client_namespace="sample", lro_operations=operations)]
    code_model._metadata_poller_operation_id_properties = {}
    code_model._metadata_poller_exported = {}

    code_model._metadata_poller_names = code_model._assign_metadata_poller_names()

    assert [op.responses[0].metadata_poller_name for op in operations] == [
        expected_name,
        expected_name,
        "TranslateLROPoller",
        "SampleClient2",
    ]
    assert code_model.get_metadata_poller_names(async_mode=True) == [
        f"Async{expected_name}",
        "AsyncTranslateLROPoller",
        "AsyncSampleClient2",
    ]
    assert code_model.get_metadata_pollers(async_mode=False) == [
        {"name": expected_name, "operation_id_property": "id"},
        {"name": "TranslateLROPoller", "operation_id_property": "id"},
        {"name": "SampleClient2", "operation_id_property": None},
    ]


def _assign_poller_names(operations, client_names=("SampleClient",)):
    code_model = CodeModel.__new__(CodeModel)
    code_model.namespace = "sample"
    code_model.clients = [
        SimpleNamespace(name=name, client_namespace="sample", lro_operations=operations if i == 0 else [])
        for i, name in enumerate(client_names)
    ]
    code_model._metadata_poller_operation_id_properties = {}
    code_model._metadata_poller_exported = {}
    code_model._metadata_poller_names = code_model._assign_metadata_poller_names()
    return code_model


@pytest.mark.parametrize("requested", ["T", "Mapping", "LROBasePolling", "dict"])
def test_poller_names_do_not_shadow_polling_module_names(requested, caplog):
    operation = _metadata_operation("begin_sample", poller_name=requested)
    code_model = _assign_poller_names([operation])
    name = operation.responses[0].metadata_poller_name
    assert name != requested
    assert code_model.get_metadata_poller_names(async_mode=True) == [f"Async{name}"]
    assert "already used" in caplog.text


def test_configured_poller_name_collision_warns(caplog):
    operations = [
        _metadata_operation("begin_a", poller_name="LegacyLROPoller", operation_id_property="id"),
        _metadata_operation("begin_b", poller_name="LegacyLROPoller", operation_id_property="operation_id"),
    ]
    _assign_poller_names(operations)
    assert [op.responses[0].metadata_poller_name for op in operations] == ["LegacyLROPoller", "Legacy2LROPoller"]
    assert "LegacyLROPoller" in caplog.text and "already used" in caplog.text


@pytest.mark.parametrize("no_async", [False, True])
def test_root_exports_pollers_when_client_is_in_subnamespace(tmp_path, monkeypatch, no_async):
    from importlib import import_module
    from pygen.codegen.serializers import JinjaSerializer

    namespace = "sync_only_root" if no_async else "async_enabled_root"
    client = {
        "name": "JobsClient",
        "clientNamespace": f"{namespace}.jobs",
        "parameters": [],
        "url": "",
        "operationGroups": [],
    }
    code_model = CodeModel(
        {"namespace": namespace, "clients": [client]},
        OptionsDict(
            {"models-mode": "dpg", "no-async": no_async, "show-operations": True, "builders-visibility": "public"}
        ),
    )
    operation = _metadata_operation("begin_job")
    monkeypatch.setattr(type(code_model.clients[0]), "lro_operations", property(lambda self: [operation]))
    monkeypatch.setattr(CodeModel, "has_operations", property(lambda self: True))
    code_model._metadata_poller_names = code_model._assign_metadata_poller_names()
    JinjaSerializer(code_model=code_model, output_folder=tmp_path).serialize()
    monkeypatch.syspath_prepend(tmp_path)
    polling = import_module(f"{namespace}._polling")
    assert import_module(namespace).MetadataLROPoller is polling.MetadataLROPoller
    if no_async:
        assert not (tmp_path / namespace / "aio").exists()
    else:
        assert import_module(f"{namespace}.aio").AsyncMetadataLROPoller is polling.AsyncMetadataLROPoller


def test_poller_export_preserves_models_module(tmp_path, monkeypatch, caplog):
    from importlib import import_module

    operation = _metadata_operation("begin_sample", poller_name="models")
    code_model = _assign_poller_names([operation])
    code_model.namespace = "poller_collision"
    code_model.options = {"azure-arm": False, "flavor": "azure"}
    code_model.yaml_data = {}
    templates = Environment(
        loader=FileSystemLoader(Path(__file__).parents[3] / "generator/pygen/codegen/templates"),
        trim_blocks=True,
        lstrip_blocks=True,
    )
    package = tmp_path / code_model.namespace
    package.mkdir()
    (package / "models.py").write_text("class SomeModel: pass\n")
    (package / "_patch.py").write_text("__all__ = []\ndef patch_sdk(): pass\n")
    for template, filename in [("init", "__init__.py"), ("polling", "_polling.py")]:
        (package / filename).write_text(
            templates.get_template(f"{template}.py.jinja2").render(
                code_model=code_model, serialize_namespace=code_model.namespace, async_mode=False, clients=[]
            )
        )
    monkeypatch.syspath_prepend(tmp_path)
    sdk = import_module(code_model.namespace)
    from poller_collision import models

    assert models.SomeModel.__module__ == "poller_collision.models"
    assert sdk.models2 is sdk._polling.models2
    assert "already used" in caplog.text


def test_default_poller_name_does_not_warn(caplog):
    _assign_poller_names([_metadata_operation("begin_a"), _metadata_operation("begin_b")])
    assert "already used" not in caplog.text


def test_pollers_used_only_by_internal_operations_are_not_exported():
    internal = _metadata_operation("_begin_job", poller_name="JobLROPoller")
    internal.internal = True
    public = _metadata_operation("begin_analyze")
    code_model = _assign_poller_names([internal, public])
    assert code_model.get_metadata_poller_names(async_mode=False) == ["JobLROPoller", "MetadataLROPoller"]
    assert code_model.get_metadata_poller_names(async_mode=False, public_only=True) == ["MetadataLROPoller"]
    assert internal.responses[0].metadata_poller_exported is False
    assert public.responses[0].metadata_poller_exported is True

    response = LROResponse.__new__(LROResponse)
    response.code_model = SimpleNamespace(namespace="sample", options={"generation-subdir": None})
    response.metadata_poller_name = "JobLROPoller"
    response.metadata_poller_exported = False
    assert response.get_poller_path(async_mode=False) == "sample._polling.JobLROPoller"
    assert response.get_poller_path(async_mode=True) == "sample._polling.AsyncJobLROPoller"


def test_status_property_named_operation_id_warns(caplog):
    operation = _metadata_operation("begin_a")
    operation.status_metadata = [("operation_id", ["operation_id"])]
    operation.operation_id_path = ["id"]
    _assign_poller_names([operation])
    assert "replaced by the operation ID" in caplog.text


def test_omitted_status_values_are_none_even_with_model_defaults(polling):
    def deserialize(body):
        # Like a generated model, fill in a client default for omitted optional values.
        return SimpleNamespace(progress=body.get("progress", 7), job=SimpleNamespace(id=body.get("id", "default")))

    state = polling._LroMetadata(
        {"progress": ["progress"]},
        deserialize_monitor=deserialize,
        operation_id_path=["job", "id"],
        status_wire_paths={"progress": ["progress"]},
        operation_id_wire_path=["id"],
    )
    state.update(response({}))
    assert state.details == {"progress": None}
    assert state.operation_id is None
    state.update(response({"progress": 3, "id": "job-1"}))
    assert state.details == {"progress": 3, "operation_id": "job-1"}
    assert state.clone()._status_wire_paths == {"progress": ["progress"]}


@pytest.mark.parametrize("value, expected", [(42, "42"), (True, None), (1.5, None), ("abc", "abc")])
def test_body_ids_accept_strings_and_integers(polling, value, expected):
    state = polling._LroMetadata({}, deserialize_monitor=lambda body: body, operation_id_path=["id"])
    state.update(response({"id": value}))
    assert state.operation_id == expected


def test_metadata_decode_failures_warn_once(polling, caplog):
    import logging

    def deserialize(body):
        raise ValueError("invalid monitor")

    state = polling._LroMetadata({"progress": ["progress"]}, deserialize_monitor=deserialize)
    with caplog.at_level(logging.DEBUG):
        for _ in range(3):
            state.update(response({"progress": 1}))
    levels = [record.levelno for record in caplog.records if "metadata" in record.getMessage().lower()]
    assert levels == [logging.WARNING, logging.DEBUG, logging.DEBUG]


@pytest.mark.parametrize("async_mode", [False, True])
def test_lro_paging_response_uses_the_metadata_poller(async_mode):
    from pygen.codegen.models.response import LROPagingResponse

    response = LROPagingResponse.__new__(LROPagingResponse)
    response.code_model = SimpleNamespace(
        namespace="sample", options={"generation-subdir": None, "version-tolerant": True}
    )
    response.metadata_poller_name = "AnalyzeDocumentsLROPoller"
    response.metadata_poller_exported = True
    expected = "AsyncAnalyzeDocumentsLROPoller" if async_mode else "AnalyzeDocumentsLROPoller"
    assert response.get_poller_path(async_mode) == (f"sample.aio.{expected}" if async_mode else f"sample.{expected}")
    assert response.get_polling_method_path(async_mode) == (
        "sample._polling._AsyncMetadataPolling" if async_mode else "sample._polling._MetadataPolling"
    )


@pytest.mark.parametrize("internal", [False, True])
@pytest.mark.parametrize("mode, typed_dict_only", [("msrest", False), ("dpg", False), ("dpg", True)])
def test_monitor_deserializer_handles_internal_models(internal, mode, typed_dict_only):
    from pygen.codegen.models.model_type import MsrestModelType

    class _Monitor(MsrestModelType):
        def __init__(self):  # pylint: disable=super-init-not-called
            self.internal = internal

        def serialization_type(self, **kwargs):
            return "_models._models.Monitor" if self.internal else "Monitor"

        def type_annotation(self, **kwargs):
            return "_models._models.Monitor" if self.internal else "_models.Monitor"

    code_model = SimpleNamespace(
        options={"models-mode": mode},
        generate_typeddict_only=False,
        get_serialize_namespace=lambda *args, **kwargs: "test",
    )
    serializer = LROOperationSerializer(code_model, async_mode=False, client_namespace="test")
    builder = SimpleNamespace(
        lro_metadata={"operationIdUri": None, "initialResponseIsMonitor": False},
        status_metadata=[("progress", ["progress"])],
        status_wire_paths=[("progress", ["percentComplete"])],
        operation_id_path=None,
        operation_id_wire_path=None,
        metadata_uses_models=not typed_dict_only,
        status_monitor_type=_Monitor(),
        lro_options={},
        parameters=SimpleNamespace(path=[]),
        get_base_polling_method=lambda async_mode: "PollingMethod",
        get_polling_method=lambda async_mode: "_MetadataPolling",
        get_no_polling_method=lambda async_mode: "NoPolling",
        get_poller_with_response_type=lambda async_mode: "MetadataLROPoller[Any]",
    )
    generated = "\n".join(serializer.return_lro_poller(builder))
    if typed_dict_only:
        assert "    deserialize_monitor=lambda value: value," in generated.splitlines()
        return
    deserialize = "self._deserialize" if mode == "msrest" else "_deserialize"
    annotation = "_models._models.Monitor" if internal else ("'Monitor'" if mode == "msrest" else "_models.Monitor")
    comment = "  # pylint: disable=protected-access" if internal else ""
    assert (
        f"    deserialize_monitor=lambda value: {deserialize}({annotation}, value),{comment}" in generated.splitlines()
    )
    assert "'progress': ['percentComplete']," in generated
