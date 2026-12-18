# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import pytest
from azure.core.exceptions import HttpResponseError
from azure.core.polling import LROPoller
from specs.azure.clientgenerator.core.lro.result import ResultClient, models


@pytest.fixture
def client():
    with ResultClient() as client:
        yield client


def test_lro_result_create_default(client):
    poller = client.begin_create_default(
        id="default",
        resource=models.Job(status="Running"),
        polling_interval=0,
    )
    assert type(poller) is LROPoller
    result = poller.result()

    assert result.id == "default"
    assert result.status == "Succeeded"
    assert result.result == models.JobResult(value="completed")


def test_lro_result_create_with_client_lro_result(client):
    result = client.begin_create_with_client_lro_result(
        id="client-result",
        resource=models.Job(status="Running"),
        polling_interval=0,
    ).result()

    assert result == models.JobResult(value="completed")


def test_default_lro_result_failure(client):
    with pytest.raises(HttpResponseError):
        client.begin_create_default_failure(
            id="default-failure",
            resource=models.Job(status="Running"),
            polling_interval=0,
        ).result()


def test_client_lro_result_failure(client):
    with pytest.raises(HttpResponseError):
        client.begin_create_client_result_failure(
            id="client-result-failure",
            resource=models.Job(status="Running"),
            polling_interval=0,
        ).result()
