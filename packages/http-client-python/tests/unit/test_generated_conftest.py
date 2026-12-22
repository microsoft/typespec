# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
"""Tests for the shared recorded-test setup generated for ARM and data-plane clients."""

import ast
import sys
from types import ModuleType, SimpleNamespace
from unittest.mock import Mock, call

import pytest
from jinja2 import Environment, PackageLoader, StrictUndefined

from pygen.codegen.serializers.test_serializer import TestGeneralSerializer as ConftestSerializer


@pytest.mark.parametrize("azure_arm", [True, False])
@pytest.mark.parametrize("async_mode", [True, False])
def test_generated_conftest(azure_arm, async_mode, monkeypatch):
    code_model = SimpleNamespace(
        namespace="sample",
        license_header="",
        options={"azure-arm": azure_arm},
        clients=[SimpleNamespace(name="WidgetClient"), SimpleNamespace(name="GadgetClient")],
    )
    env = Environment(
        loader=PackageLoader("pygen.codegen", "templates"),
        undefined=StrictUndefined,
        keep_trailing_newline=True,
        trim_blocks=True,
        lstrip_blocks=True,
    )
    source = ConftestSerializer(code_model, env, async_mode=async_mode).serialize_conftest()
    tree = ast.parse(source)
    testutils_imports = [
        node for node in tree.body if isinstance(node, ast.ImportFrom) and node.module == "devtools_testutils"
    ]
    assert len(testutils_imports) == 1
    imports = [alias.name for alias in testutils_imports[0].names]
    assert imports.count("ignore_api_version") == int(azure_arm)
    helper_calls = [
        node
        for node in ast.walk(tree)
        if isinstance(node, ast.Call) and isinstance(node.func, ast.Name) and node.func.id == "ignore_api_version"
    ]
    assert len(helper_calls) == int(azure_arm)
    fixture = next(node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == "add_sanitizers")
    assert [arg.arg for arg in fixture.args.args] == ["test_proxy"]
    assert {kw.arg: ast.literal_eval(kw.value) for kw in fixture.decorator_list[0].keywords} == {
        "scope": "session",
        "autouse": True,
    }
    if azure_arm:
        assert fixture.body[0].value is helper_calls[0]
        assert not helper_calls[0].args
        assert not helper_calls[0].keywords
    else:
        assert "ignore_api_version" not in source

    calls = Mock()
    testutils = ModuleType("devtools_testutils")
    testutils.test_proxy = object()
    sanitizer_names = ("add_general_regex_sanitizer", "add_body_key_sanitizer", "add_header_regex_sanitizer")
    for name in sanitizer_names:
        setattr(testutils, name, getattr(calls, name))
    if azure_arm:
        testutils.ignore_api_version = calls.ignore_api_version
    monkeypatch.setitem(sys.modules, "devtools_testutils", testutils)
    dotenv = ModuleType("dotenv")
    dotenv.load_dotenv = Mock()
    monkeypatch.setitem(sys.modules, "dotenv", dotenv)

    namespace = {}
    exec(compile(source, "conftest.py", "exec"), namespace)  # pylint: disable=exec-used
    assert not calls.mock_calls
    setup = namespace["add_sanitizers"]
    setup.__wrapped__(testutils.test_proxy)
    assert calls.ignore_api_version.call_count == int(azure_arm)
    assert calls.add_general_regex_sanitizer.call_count == 8
    assert calls.add_header_regex_sanitizer.call_count == 2
    calls.add_body_key_sanitizer.assert_called_once_with(json_path="$..access_token", value="access_token")
    if azure_arm:
        assert calls.mock_calls[0] == call.ignore_api_version()
