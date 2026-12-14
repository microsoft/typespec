# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import pytest
from specs.azure.clientgenerator.core.lro.operationid import MetadataLROPoller, OperationIdClient, models

pytestmark = pytest.mark.xdist_group(name="lro_metadata")


@pytest.fixture
def client():
    with OperationIdClient() as client:
        yield client


def test_polling_uri_id_and_resume(client):
    initial = client.begin_analyze("document-1", polling=False)
    assert type(initial) is MetadataLROPoller
    assert not hasattr(initial, "operation_id")
    assert initial.details == {"operation_id": "analysis-123"}
    poller = client.begin_analyze("document-1", polling_interval=0)
    assert poller.result() == models.DocumentAnalysisResult(summary="The document contains three sections.")
    resumed = client.begin_analyze("document-1", continuation_token=poller.continuation_token(), polling_interval=0)
    assert not hasattr(resumed, "operation_id")
    assert resumed.details == {"operation_id": "analysis-123"}
    resumed.result()


@pytest.mark.parametrize("with_path", [False, True])
def test_monitor_body_id(client, with_path):
    begin = client.begin_start_translation_with_path if with_path else client.begin_start_translation
    initial = begin(polling=False)
    assert initial.details == ({"operation_id": "translation-456"} if with_path else {})
    poller = begin(polling_interval=0)
    assert poller.result() == models.TranslationResult(translated_characters=84 if with_path else 42)
    assert poller.details.get("operation_id") == ("translation-456" if with_path else "translation-123")
