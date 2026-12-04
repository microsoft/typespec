# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import pytest
from azure.core.exceptions import HttpResponseError

from specs.azure.clientgenerator.core.lro.result import ResultClient
from specs.azure.clientgenerator.core.lro.result.models import Job


@pytest.fixture
def client():
    with ResultClient() as client:
        yield client


def test_default_lro_result_failure(client, polling_method):
    with pytest.raises(HttpResponseError):
        client.begin_create_default_failure(
            id="default-failure",
            resource=Job(status="Running"),
            polling_interval=0,
            polling=polling_method,
        ).result()


def test_client_lro_result_failure(client, polling_method):
    with pytest.raises(HttpResponseError):
        client.begin_create_client_result_failure(
            id="client-result-failure",
            resource=Job(status="Running"),
            polling_interval=0,
            polling=polling_method,
        ).result()
