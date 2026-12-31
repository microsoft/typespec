# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
from types import SimpleNamespace

import pytest
from jinja2 import Environment, PackageLoader


@pytest.fixture(scope="session", autouse=True)
def testserver():
    yield


@pytest.fixture
def serializer():
    env = Environment(loader=PackageLoader("pygen.codegen", "templates"))
    source = env.get_template("serialization.py.jinja2").render(
        code_model=SimpleNamespace(license_header="", core_library="corehttp")
    )
    namespace = {}
    exec(compile(source, "<serialization>", "exec"), namespace)
    return namespace["Serializer"]()


@pytest.mark.parametrize("value", [".", ".."])
def test_url_rejects_dot_segments(serializer, value):
    with pytest.raises(ValueError, match="slot"):
        serializer.url("slot", value, "str")


@pytest.mark.parametrize(
    "value, expected",
    [
        ("...", "..."),
        (".hidden", ".hidden"),
        ("a..b", "a..b"),
        ("../x", "..%2Fx"),
        ("%2e%2e", "%252e%252e"),
        ("", ""),
    ],
)
def test_url_keeps_other_values_with_dots(serializer, value, expected):
    assert serializer.url("slot", value, "str") == expected


@pytest.mark.parametrize("value", [".", "..", "a/../b"])
def test_url_skip_quote_keeps_dot_segments(serializer, value):
    assert serializer.url("path", value, "str", skip_quote=True) == value
