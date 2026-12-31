# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------

"""A TypeSpec program with nothing to generate (e.g. a service with only an empty interface)
must not crash the generator. See https://github.com/microsoft/typespec/issues/7835."""

from pygen.codegen.models import CodeModel
from pygen.codegen.serializers import JinjaSerializer


def _make_empty_code_model():
    # Shape of the code model the emitter produces for a service without operations:
    # no clients, an empty root namespace, and no models or enums.
    return CodeModel(
        {
            "clients": [],
            "namespace": "",
            "types": [{"type": "string"}, {"type": "any"}],
        },
        options={
            "show-send-request": True,
            "builders-visibility": "public",
            "show-operations": True,
            "models-mode": "dpg",
            "flavor": "unbranded",
            "package-mode": "azure-dataplane",
            "client-side-validation": False,
            "keep-setup-py": False,
            "basic-setup-py": False,
            "no-namespace-folders": False,
            "generation-subdir": None,
        },
    )


def test_client_namespace_types_empty_without_clients_models_or_enums():
    code_model = _make_empty_code_model()

    assert code_model.client_namespace_types == {}
    assert not code_model.has_subnamespace


def test_serialize_writes_nothing_without_clients_models_or_enums(tmp_path, monkeypatch):
    code_model = _make_empty_code_model()
    serializer = JinjaSerializer(code_model=code_model, output_folder=tmp_path)
    written_paths = []
    monkeypatch.setattr(serializer, "write_file", lambda path, content: written_paths.append(path))

    serializer.serialize()

    assert written_paths == []
