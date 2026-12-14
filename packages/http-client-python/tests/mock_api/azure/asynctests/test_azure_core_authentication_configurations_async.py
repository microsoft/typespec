# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import pytest
from specs.azure.core.authentication.configurations.aio import ConfigurationsClient


@pytest.mark.asyncio
@pytest.mark.parametrize(
    "configuration,options,operation",
    [
        ("public", {}, "default_configuration"),
        ("government", {"service_configuration": "government"}, "government_configuration"),
    ],
)
async def test_paired_configuration(configuration_credential, configuration, options, operation):
    async with ConfigurationsClient(configuration_credential(configuration, async_mode=True), **options) as client:
        assert await getattr(client, operation)(enforce_https=False) is None
