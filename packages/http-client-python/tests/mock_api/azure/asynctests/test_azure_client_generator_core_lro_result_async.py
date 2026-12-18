# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import pytest
import pytest_asyncio
from azure.core.exceptions import HttpResponseError
from azure.core.polling import AsyncLROPoller
from specs.azure.clientgenerator.core.lro.result import models
from specs.azure.clientgenerator.core.lro.result.aio import ResultClient


@pytest_asyncio.fixture
async def client():
    async with ResultClient() as client:
        yield client


@pytest.mark.asyncio
async def test_lro_result_create_default(client):
    poller = await client.begin_create_default(
        id="default",
        resource=models.Job(status="Running"),
        polling_interval=0,
    )
    assert type(poller) is AsyncLROPoller
    result = await poller.result()

    assert result.id == "default"
    assert result.status == "Succeeded"
    assert result.result == models.JobResult(value="completed")


@pytest.mark.asyncio
async def test_lro_result_create_with_client_lro_result(client):
    poller = await client.begin_create_with_client_lro_result(
        id="client-result",
        resource=models.Job(status="Running"),
        polling_interval=0,
    )
    result = await poller.result()

    assert result == models.JobResult(value="completed")


@pytest.mark.asyncio
async def test_default_lro_result_failure(client):
    poller = await client.begin_create_default_failure(
        id="default-failure",
        resource=models.Job(status="Running"),
        polling_interval=0,
    )
    with pytest.raises(HttpResponseError):
        await poller.result()


@pytest.mark.asyncio
async def test_client_lro_result_failure(client):
    poller = await client.begin_create_client_result_failure(
        id="client-result-failure",
        resource=models.Job(status="Running"),
        polling_interval=0,
    )
    with pytest.raises(HttpResponseError):
        await poller.result()
