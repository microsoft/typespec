# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import pytest
from versioning.madeoptional import MadeOptionalClient
from versioning.madeoptional.models import TestModel


@pytest.fixture(params=["v1", "v2"])
def version(request):
    return request.param


@pytest.fixture
def client(version):
    with MadeOptionalClient(endpoint="http://localhost:3000", version=version) as client:
        yield client


def test(client: MadeOptionalClient, version):
    result, url = client.test(
        TestModel(prop="foo"),
        cls=lambda response, model, _: (model, response.http_request.url),
    )
    assert result == TestModel(prop="foo")
    assert url == f"http://localhost:3000/versioning/made-optional/api-version:{version}/test"
