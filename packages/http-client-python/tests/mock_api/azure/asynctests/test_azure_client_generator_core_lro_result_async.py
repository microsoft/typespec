# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import pytest
import pytest_asyncio
from azure.core.exceptions import HttpResponseError

from specs.azure.clientgenerator.core.lro.result.aio import ResultClient
from specs.azure.clientgenerator.core.lro.result.models import Job


@pytest_asyncio.fixture
async def client():
    async with ResultClient() as client:
        yield client


@pytest.mark.asyncio
async def test_default_lro_result_failure(client, async_polling_method):
    poller = await client.begin_create_default_failure(
        id="default-failure",
        resource=Job(status="Running"),
        polling_interval=0,
        polling=async_polling_method,
    )
    with pytest.raises(HttpResponseError):
        await poller.result()


@pytest.mark.asyncio
async def test_client_lro_result_failure(client, async_polling_method):
    poller = await client.begin_create_client_result_failure(
        id="client-result-failure",
        resource=Job(status="Running"),
        polling_interval=0,
        polling=async_polling_method,
    )
    with pytest.raises(HttpResponseError):
        await poller.result()
