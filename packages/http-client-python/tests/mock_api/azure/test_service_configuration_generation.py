# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
from importlib import import_module
from inspect import Parameter, signature

import pytest
import yaml
from azure.core.credentials import AzureKeyCredential
from azure.core.pipeline.policies import AzureKeyCredentialPolicy, SansIOHTTPPolicy
from jinja2 import Environment, PackageLoader

from pygen import OptionsDict
from pygen.codegen import CodeGenerator
from pygen.codegen.models import CodeModel
from pygen.codegen.serializers.general_serializer import GeneralSerializer
from pygen.preprocess import PreProcessPlugin


@pytest.fixture(scope="module")
def generated_configuration(tmp_path_factory):
    tmp_path = tmp_path_factory.mktemp("service-configuration")

    def parameter(name, param_type, optional=True):
        return {
            "clientName": name,
            "type": param_type,
            "optional": optional,
            "implementation": "Client",
            "location": "keyword" if optional else "other",
            "serviceConfigurationParameter": True,
        }

    string = {"type": "string"}
    scopes = ["https://public.example/.default"]
    audience = {
        "type": "enum",
        "name": "exactAudience",
        "isExactName": True,
        "isServiceAudience": True,
        "valueType": string,
        "values": [
            {"type": "enumvalue", "name": "PublicCloud", "isExactName": True, "value": "https://public.example"}
        ],
    }
    audience["values"][0]["enumType"] = audience
    audience["values"][0]["valueType"] = string
    account = parameter("account", string, optional=False)
    region = parameter("region", string)
    port = parameter("port", {"type": "integer"})
    credential = {
        **parameter(
            "credential",
            {
                "type": "combined",
                "types": [
                    {"type": "Key", "policy": {"type": "KeyCredentialPolicy", "key": "x-api-key"}},
                    {"type": "OAuth2", "policy": {"type": "BearerTokenCredentialPolicy", "credentialScopes": scopes}},
                ],
            },
            optional=False,
        ),
        "location": "credential",
        "serviceConfigurationParameter": False,
    }
    catalog = {
        "defaultConfiguration": "public",
        "audience": audience,
        "configurations": [
            {
                "name": "public",
                "endpoint": "https://{accountName}.{regionName}.example",
                "parameters": [
                    {"wireName": "accountName", "parameter": account, "required": True},
                    {"wireName": "regionName", "parameter": region, "required": False, "defaultValue": "west"},
                ],
                "scopes": scopes,
            },
            {
                "name": "government",
                "endpoint": "https://{accountName}.gov.example:{portNumber}",
                "parameters": [
                    {"wireName": "accountName", "parameter": account, "required": True},
                    {"wireName": "portNumber", "parameter": port, "required": True},
                ],
                "scopes": ["https://gov.example/.default"],
            },
        ],
    }
    parameters = [
        account,
        credential,
        parameter("endpoint", string),
        region,
        port,
        parameter("service_configuration", string),
        parameter("audience", audience),
    ]
    client = {
        "name": "Client",
        "clientNamespace": "configuration_test_sdk",
        "description": "",
        "url": "",
        "parameters": parameters,
        "serviceConfigurations": catalog,
    }
    endpoint = parameter("endpoint", string, optional=False)
    caller_endpoint_client = {
        **client,
        "name": "CallerEndpointClient",
        "parameters": [endpoint, credential, *parameters[-2:]],
        "serviceConfigurations": {
            **catalog,
            "callerSuppliedEndpoint": True,
            "configurations": [
                {
                    **entry,
                    "endpoint": "{endpoint}",
                    "parameters": [{"wireName": "endpoint", "parameter": endpoint, "required": True}],
                }
                for entry in catalog["configurations"]
            ],
        },
    }
    model = {
        "namespace": "configuration_test_sdk",
        "clients": [client, {**client, "name": "OtherClient"}, caller_endpoint_client],
        "types": [p["type"] for p in parameters],
    }
    input_file = tmp_path / "model.yaml"
    input_file.write_text(yaml.safe_dump(model), encoding="utf-8")
    options = {
        "flavor": "azure",
        "from-typespec": True,
        "models-mode": "none",
        "package-version": "1.0.0",
    }
    PreProcessPlugin(output_folder=tmp_path, tsp_file=input_file, **options).process()
    CodeGenerator(output_folder=tmp_path, tsp_file=input_file, **options).process()
    code_model = CodeModel(yaml.safe_load(input_file.read_text(encoding="utf-8")), OptionsDict(options))
    env = Environment(loader=PackageLoader("pygen.codegen", "templates"), trim_blocks=True, lstrip_blocks=True)
    config_source = GeneralSerializer(code_model, env).serialize_config_file(code_model.clients)
    (tmp_path / "configuration_test_sdk" / "_configuration.py").write_text(config_source, encoding="utf-8")
    with pytest.MonkeyPatch.context() as monkeypatch:
        monkeypatch.syspath_prepend(str(tmp_path))
        return import_module("configuration_test_sdk"), import_module("configuration_test_sdk._configuration")


def test_parameterized_configuration(generated_configuration):
    _, config_module = generated_configuration
    configuration = config_module.ClientConfiguration
    credential = AzureKeyCredential("mock-key")
    assert signature(configuration).parameters["account"].kind == Parameter.POSITIONAL_OR_KEYWORD
    assert signature(configuration).parameters["port"].kind == Parameter.KEYWORD_ONLY
    assert configuration("acct", credential).endpoint == "https://acct.west.example"
    assert configuration("acct", credential, region="east").endpoint == "https://acct.east.example"
    assert (
        configuration("acct", credential, service_configuration="government", port=8080).endpoint
        == "https://acct.gov.example:8080"
    )
    with pytest.raises(ValueError, match="'port'.*government"):
        configuration("acct", credential, service_configuration="government")
    assert (
        configuration(
            "acct", credential, service_configuration="government", endpoint="https://override.example"
        ).endpoint
        == "https://override.example"
    )


def test_required_caller_endpoint(generated_configuration):
    _, config_module = generated_configuration
    configuration = config_module.CallerEndpointClientConfiguration
    endpoint = signature(configuration).parameters["endpoint"]
    assert endpoint.kind == Parameter.POSITIONAL_OR_KEYWORD
    assert endpoint.default == Parameter.empty
    config = configuration("https://caller.example", AzureKeyCredential("mock-key"), service_configuration="government")
    assert config.endpoint == "https://caller.example"
    assert config.credential_scopes == ["https://gov.example/.default"]


def test_shared_audience_and_key_policy(generated_configuration):
    sdk, config_module = generated_configuration
    configuration = config_module.ClientConfiguration
    audience = sdk.exactAudience.PublicCloud
    assert config_module.exactAudience is sdk.exactAudience
    assert "exactAudience" in sdk.__all__
    assert str(audience) == "https://public.example"
    config = configuration("acct", AzureKeyCredential("mock-key"), audience=audience)
    assert isinstance(config.authentication_policy, AzureKeyCredentialPolicy)
    assert config.credential_scopes == ["https://public.example/.default"]
    config = config_module.OtherClientConfiguration("acct", AzureKeyCredential("mock-key"), audience=audience)
    assert config.audience is audience

    class ExplicitPolicy(SansIOHTTPPolicy):
        def __bool__(self):
            return False

    policy = ExplicitPolicy()
    config = configuration("acct", object(), authentication_policy=policy, audience="https://ignored.example")
    assert config.authentication_policy is policy
    assert config.credential_scopes == ["https://public.example/.default"]
