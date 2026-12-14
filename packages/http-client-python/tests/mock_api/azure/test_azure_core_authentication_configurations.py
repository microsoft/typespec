# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import pytest
from specs.azure.core.authentication.configurations import ConfigurationsClient


@pytest.mark.parametrize(
    "configuration,options,operation",
    [
        ("public", {}, "default_configuration"),
        ("government", {"service_configuration": "government"}, "government_configuration"),
    ],
)
def test_paired_configuration(configuration_credential, configuration, options, operation):
    with ConfigurationsClient(configuration_credential(configuration), **options) as client:
        assert getattr(client, operation)(enforce_https=False) is None


def test_configuration_overrides(configuration_credential):
    credential = configuration_credential("government")
    endpoint = "http://localhost:3000/government"
    with ConfigurationsClient(credential, endpoint=endpoint, audience="https://api.loganalytics.us/") as client:
        assert client.government_configuration(enforce_https=False) is None

    with ConfigurationsClient(
        credential,
        endpoint=endpoint,
        audience="https://unused.example",
        credential_scopes=["https://api.loganalytics.us/.default"],
    ) as client:
        assert client.government_configuration(enforce_https=False) is None


def test_invalid_configuration(configuration_credential):
    with pytest.raises(ValueError, match="Unknown service configuration: 'invalid'"):
        ConfigurationsClient(configuration_credential("public"), service_configuration="invalid")
