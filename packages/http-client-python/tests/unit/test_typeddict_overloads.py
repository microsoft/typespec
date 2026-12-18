# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
"""Tests for body-parameter overload generation in ``models-mode=typeddict``.

In typeddict-only mode the binary (``IO[bytes]``) overload is intentionally
skipped and the model/JSON overloads collapse into a single TypedDict variant.
That left a lone ``@overload`` on the generated method, which mypy rejects with
``Single overload definition, multiple required``.  The preprocess plugin must
instead keep the body as a plain single type so no ``@overload`` is emitted.
"""
import pytest

from pygen.preprocess import PreProcessPlugin, add_overload, add_overloads_for_body_param


def _plugin(models_mode: str, generate_typeddict: bool = True) -> PreProcessPlugin:
    return PreProcessPlugin(
        output_folder="",
        **{
            "version-tolerant": True,
            "models-mode": models_mode,
            "generate-typeddict": generate_typeddict,
            "tsp_file": True,
            "show-operations": True,
            "show-send-request": True,
            "builders-visibility": "public",
        },
    )


def _content_type_param() -> dict:
    return {
        "wireName": "Content-Type",
        "clientName": "content_type",
        "location": "header",
        "optional": True,
        "implementation": "Method",
        "inOverload": False,
        "inDocstring": True,
        "type": {"type": "string"},
    }


def _json_model_operation() -> tuple[dict, dict, dict]:
    """A single JSON-body operation whose body is a (dpg) model."""
    model_type = {
        "type": "model",
        "base": "dpg",
        "name": "InputRecord",
        "crossLanguageDefinitionId": "Type.Model.Usage.InputRecord",
        "properties": [],
    }
    body_parameter = {
        "wireName": "input",
        "clientName": "input",
        "location": "body",
        "optional": False,
        "implementation": "Method",
        "contentTypes": ["application/json"],
        "type": model_type,
    }
    yaml_data = {
        "name": "input",
        "bodyParameter": body_parameter,
        "parameters": [_content_type_param()],
        "overloads": [],
        "responses": [],
        "exceptions": [],
    }
    code_model = {"types": [model_type]}
    return code_model, yaml_data, model_type


def _named_union_operation(member_count: int) -> dict:
    member_types = [{"type": "string"}, {"type": "integer"}]
    union_type = {
        "type": "combined",
        "name": "GenerateAgentRequest",
        "types": member_types[:member_count],
    }
    return {
        "name": "generate",
        "bodyParameter": {
            "wireName": "body",
            "clientName": "body",
            "location": "body",
            "optional": False,
            "implementation": "Method",
            "contentTypes": ["application/json"],
            "type": union_type,
        },
        "parameters": [_content_type_param()],
        "overloads": [],
        "responses": [],
        "exceptions": [],
    }


def _etag_parameters(*, optional: bool) -> tuple[list[dict], dict, dict]:
    etag_type = {"type": "string"}
    match_condition_type = {"type": "sdkcore", "name": "MatchConditions"}
    return (
        [
            {
                "wireName": "If-Match",
                "clientName": "etag",
                "location": "header",
                "optional": optional,
                "implementation": "Method",
                "type": etag_type,
            },
            {
                "wireName": "If-None-Match",
                "clientName": "match_condition",
                "location": "header",
                "etagRole": "ifNoneMatch",
                "optional": optional,
                "implementation": "Method",
                "type": match_condition_type,
            },
        ],
        etag_type,
        match_condition_type,
    )


@pytest.mark.parametrize("optional", [False, True])
def test_named_single_member_union_emits_no_overload(optional: bool):
    """The implementation annotation carries the alias without an invalid lone overload."""
    yaml_data = _named_union_operation(member_count=1)
    named_union = yaml_data["bodyParameter"]["type"]
    etag_parameters, etag_type, match_condition_type = _etag_parameters(optional=optional)
    yaml_data["parameters"].extend(etag_parameters)

    add_overloads_for_body_param(yaml_data)

    assert yaml_data["overloads"] == []
    assert yaml_data["bodyParameter"]["type"] is named_union
    assert yaml_data["bodyParameter"]["type"]["name"] == "GenerateAgentRequest"
    assert yaml_data["parameters"][-2]["type"] is etag_type
    assert yaml_data["parameters"][-1]["type"] is match_condition_type
    assert all(parameter["optional"] is optional for parameter in yaml_data["parameters"][-2:])


@pytest.mark.parametrize("optional", [False, True])
def test_named_multiple_member_union_emits_variant_overloads(optional: bool):
    """Multi-member named unions keep one overload per variant."""
    yaml_data = _named_union_operation(member_count=2)
    named_union = yaml_data["bodyParameter"]["type"]
    etag_parameters, etag_type, match_condition_type = _etag_parameters(optional=optional)
    yaml_data["parameters"].extend(etag_parameters)

    add_overloads_for_body_param(yaml_data)

    assert len(yaml_data["overloads"]) == 2
    assert yaml_data["bodyParameter"]["type"] is named_union
    assert all(
        overload["bodyParameter"]["type"] is member_type
        for overload, member_type in zip(yaml_data["overloads"], named_union["types"])
    )
    for overload in yaml_data["overloads"]:
        assert overload["parameters"][-2]["type"] is etag_type
        assert overload["parameters"][-1]["type"] is match_condition_type
        assert all(parameter["optional"] is optional for parameter in overload["parameters"][-2:])


def test_add_overload_preserves_types_after_filtering_flattened_parameters():
    """Filtering a flattened parameter must not shift later parameter types."""
    yaml_data = _named_union_operation(member_count=2)
    flattened_type = {"type": "string", "name": "FlattenedType"}
    etag_type = {"type": "string", "name": "EtagType"}
    match_condition_type = {"type": "sdkcore", "name": "MatchConditions"}
    yaml_data["parameters"].extend(
        [
            {
                "wireName": "flattened",
                "clientName": "flattened",
                "location": "body",
                "optional": True,
                "implementation": "Method",
                "inFlattenedBody": True,
                "type": flattened_type,
            },
            {
                "wireName": "If-Match",
                "clientName": "etag",
                "location": "header",
                "optional": True,
                "implementation": "Method",
                "type": etag_type,
            },
            {
                "wireName": "If-None-Match",
                "clientName": "match_condition",
                "location": "header",
                "etagRole": "ifNoneMatch",
                "optional": True,
                "implementation": "Method",
                "type": match_condition_type,
            },
        ]
    )

    overload = add_overload(yaml_data, yaml_data["bodyParameter"]["type"]["types"][0])

    assert [parameter["clientName"] for parameter in overload["parameters"]] == [
        "content_type",
        "etag",
        "match_condition",
    ]
    assert overload["parameters"][1]["type"] is etag_type
    assert overload["parameters"][2]["type"] is match_condition_type


def test_lro_overloads_preserve_monitor_schema_reference():
    """LRO metadata in JSON-body overloads must point at the registered monitor schema."""
    plugin = _plugin("dpg")
    code_model, yaml_data, _ = _json_model_operation()
    monitor_type = {"type": "model", "base": "dpg", "name": "Monitor", "properties": []}
    yaml_data["discriminator"] = "lro"
    yaml_data["lroMetadata"] = {
        "responseModel": monitor_type,
        "statusMetadata": [],
        "operationIdPath": None,
        "operationIdUri": None,
    }

    skip_single_body_json = plugin.add_body_param_type(code_model, yaml_data["bodyParameter"])
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    assert len(yaml_data["overloads"]) >= 2
    for overload in yaml_data["overloads"]:
        assert overload["lroMetadata"]["responseModel"] is monitor_type


@pytest.mark.parametrize("optional", [False, True])
def test_spread_body_overloads_preserve_etag_parameter_types(optional: bool):
    """Flattened, JSON, and binary overloads keep the shared ETag pair."""
    plugin = _plugin("dpg")
    cross_language_id = "Contoso.TelephonyTransferTargets"
    original = _dpg_body_parameter("TelephonyTransferTargets", cross_language_id)["type"]
    spread_body = _json_spread_body_parameter("ReplaceTransferTargetsRequest", cross_language_id)
    flattened_type = {"type": "list", "elementType": {"type": "string"}}
    flattened_parameter = {
        "wireName": "transfer_targets",
        "clientName": "transfer_targets",
        "location": "body",
        "optional": False,
        "implementation": "Method",
        "inFlattenedBody": True,
        "type": flattened_type,
    }
    etag_parameters, etag_type, match_condition_type = _etag_parameters(optional=optional)
    yaml_data = {
        "name": "replace",
        "bodyParameter": spread_body,
        "parameters": [_content_type_param(), flattened_parameter, *etag_parameters],
        "overloads": [],
        "responses": [],
        "exceptions": [],
    }
    code_model = {"types": [original, spread_body["type"]]}

    skip_single_body_json = plugin.add_body_param_type(code_model, spread_body)
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    assert len(yaml_data["overloads"]) == 3
    flattened_overloads = [
        overload for overload in yaml_data["overloads"] if overload["bodyParameter"].get("flattened")
    ]
    assert len(flattened_overloads) == 1
    assert flattened_overloads[0]["parameters"][1]["type"] is flattened_type
    for overload in yaml_data["overloads"]:
        parameters_by_name = {parameter["clientName"]: parameter for parameter in overload["parameters"]}
        assert parameters_by_name["etag"]["type"] is etag_type
        assert parameters_by_name["match_condition"]["type"] is match_condition_type
        assert parameters_by_name["etag"]["optional"] is optional
        assert parameters_by_name["match_condition"]["optional"] is optional
        if not overload["bodyParameter"].get("flattened"):
            assert "transfer_targets" not in parameters_by_name


def test_typeddict_only_single_body_emits_no_overload():
    """A lone TypedDict body variant must NOT produce a single ``@overload``."""
    plugin = _plugin("typeddict")
    code_model, yaml_data, model_type = _json_model_operation()
    body_parameter = yaml_data["bodyParameter"]

    skip_single_body_json = plugin.add_body_param_type(code_model, body_parameter)
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    # A single overload is illegal for mypy; we expect none at all.
    assert len(yaml_data["overloads"]) == 0
    # No TypedDict replacement is inserted when the body collapses to a single type.
    assert skip_single_body_json is False
    assert len(yaml_data["overloads"]) == 0
    # The body stays a plain single type rather than a one-member combined type.
    assert body_parameter["type"] is model_type
    assert body_parameter["type"]["type"] == "model"


def test_models_mode_none_maps_to_typeddict_only():
    """User-facing ``models-mode: none`` (TypeSpec) behaves as typeddict-only.

    ``generate-typeddict`` defaults to ``True``, so ``none`` generates TypedDicts.
    Internally ``models-mode`` stays ``none`` (falsy) and typeddict-only generation
    is expressed via ``generate_typeddict_only``. A lone TypedDict body variant must
    still NOT emit a single ``@overload``.
    """
    plugin = _plugin("none")
    # models-mode stays 'none' (falsy); TypedDict-only is expressed via generate_typeddict_only.
    assert plugin.options["models-mode"] is False
    assert plugin.options.generate_typeddict_only is True
    code_model, yaml_data, model_type = _json_model_operation()
    body_parameter = yaml_data["bodyParameter"]

    skip_single_body_json = plugin.add_body_param_type(code_model, body_parameter)
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    assert len(yaml_data["overloads"]) == 0
    assert body_parameter["type"] is model_type


def test_dpg_mode_still_emits_multiple_overloads():
    """Regression guard: dpg mode keeps its binary + typeddict overloads."""
    plugin = _plugin("dpg")
    code_model, yaml_data, _ = _json_model_operation()
    body_parameter = yaml_data["bodyParameter"]

    skip_single_body_json = plugin.add_body_param_type(code_model, body_parameter)
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    # dpg mode adds at least the binary overload alongside the model, so the
    # combined type has multiple members and overloads are generated.
    assert body_parameter["type"]["type"] == "combined"
    assert len(yaml_data["overloads"]) >= 2


def test_dpg_mode_can_disable_typeddict_autogeneration():
    """Opting out reverts to the pre-TypedDict overloads: model + raw-JSON + binary."""
    plugin = _plugin("dpg", generate_typeddict=False)
    code_model, yaml_data, model_type = _json_model_operation()
    body_parameter = yaml_data["bodyParameter"]

    skip_single_body_json = plugin.add_body_param_type(code_model, body_parameter)
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    assert body_parameter["type"]["type"] == "combined"
    # Opting out inserts no TypedDict replacement, so the single-body JSON overload is kept.
    assert skip_single_body_json is False
    # The dict-body overload is the raw-JSON ``any-object`` (not a TypedDict).
    assert body_parameter["type"]["types"] == [model_type, {"type": "any-object"}, {"type": "binary"}]
    assert len(yaml_data["overloads"]) == 3
    overload_types = [o["bodyParameter"]["type"]["type"] for o in yaml_data["overloads"]]
    assert overload_types == ["model", "any-object", "binary"]
    assert not any(t for t in code_model["types"] if t.get("base") == "typeddict")


def test_spread_body_opt_out_keeps_json_overload():
    """Spread bodies revert to pre-TypedDict: flattened + single-body JSON + binary."""
    plugin = _plugin("dpg", generate_typeddict=False)
    spread_body = _json_spread_body_parameter("CreateRequest", "Contoso.Widget")
    yaml_data = {
        "name": "create",
        "bodyParameter": spread_body,
        "parameters": [_content_type_param()],
        "overloads": [],
        "responses": [],
        "exceptions": [],
    }
    code_model = {"types": [spread_body["type"]]}

    skip_single_body_json = plugin.add_body_param_type(code_model, spread_body)
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    assert spread_body["type"]["type"] == "combined"
    # Opting out inserts no TypedDict replacement, so the single-body JSON overload is kept.
    assert skip_single_body_json is False
    assert spread_body["type"]["types"][0]["base"] == "json"
    assert spread_body["type"]["types"][1] == {"type": "binary"}
    assert len(yaml_data["overloads"]) == 3
    json_overloads = [o for o in yaml_data["overloads"] if o["bodyParameter"]["type"].get("base") == "json"]
    # Both a flattened (keyword params) overload AND a single-body raw-JSON overload.
    assert any(o["bodyParameter"].get("flattened") for o in json_overloads)
    assert any(not o["bodyParameter"].get("flattened") for o in json_overloads)
    assert not any(t for t in code_model["types"] if t.get("base") == "typeddict")


def test_spread_body_dpg_typeddict_on_skips_single_json_overload():
    """dpg + generate-typeddict on: the TypedDict overload replaces the single-body JSON one."""
    plugin = _plugin("dpg")
    clid = "Contoso.Widget"
    original = _dpg_body_parameter("Widget", clid)["type"]
    spread_body = _json_spread_body_parameter("CreateRequest", clid)
    yaml_data = {
        "name": "create",
        "bodyParameter": spread_body,
        "parameters": [_content_type_param()],
        "overloads": [],
        "responses": [],
        "exceptions": [],
    }
    code_model = {"types": [original, spread_body["type"]]}

    skip_single_body_json = plugin.add_body_param_type(code_model, spread_body)
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    # Combined types: [json_model, typeddict, binary]; the single-body JSON overload is
    # replaced by the TypedDict, so only the flattened JSON overload remains.
    assert skip_single_body_json is True
    json_overloads = [o for o in yaml_data["overloads"] if o["bodyParameter"]["type"].get("base") == "json"]
    assert all(o["bodyParameter"].get("flattened") for o in json_overloads)
    assert not any(not o["bodyParameter"].get("flattened") for o in json_overloads)


def test_spread_body_typeddict_mode_skips_single_json_overload():
    """models-mode: typeddict spread bodies must NOT keep the single-body JSON overload.

    The inserted overload is the original ``base: dpg`` model (it renders as a TypedDict
    via models-mode), so a ``base == "typeddict"`` sniff would miss it. The
    ``skip_single_body_json`` signal returned by ``add_body_param_type`` ensures the
    single-body JSON overload is still skipped.
    """
    plugin = _plugin("typeddict")
    clid = "Contoso.Widget"
    original = _dpg_body_parameter("Widget", clid)["type"]
    spread_body = _json_spread_body_parameter("CreateRequest", clid)
    yaml_data = {
        "name": "create",
        "bodyParameter": spread_body,
        "parameters": [_content_type_param()],
        "overloads": [],
        "responses": [],
        "exceptions": [],
    }
    code_model = {"types": [original, spread_body["type"]]}

    skip_single_body_json = plugin.add_body_param_type(code_model, spread_body)
    add_overloads_for_body_param(yaml_data, skip_single_body_json=skip_single_body_json)

    assert spread_body["type"]["type"] == "combined"
    assert skip_single_body_json is True
    # typeddict-only mode omits the binary overload; the inserted overload is the
    # original dpg model referenced directly.
    assert spread_body["type"]["types"][0]["base"] == "json"
    assert spread_body["type"]["types"][1] is original
    # Exactly the flattened JSON overload plus the original-model overload; the
    # single-body JSON overload must be absent.
    json_overloads = [o for o in yaml_data["overloads"] if o["bodyParameter"]["type"].get("base") == "json"]
    assert len(json_overloads) == 1
    assert json_overloads[0]["bodyParameter"].get("flattened") is True


def _dpg_body_parameter(name: str, cross_lang_id: str) -> dict:
    """A JSON dpg-model body parameter for the given model name and cross-language id."""
    model_type = {
        "type": "model",
        "base": "dpg",
        "name": name,
        "crossLanguageDefinitionId": cross_lang_id,
        "properties": [],
    }
    return {
        "wireName": "body",
        "clientName": "body",
        "location": "body",
        "optional": False,
        "implementation": "Method",
        "contentTypes": ["application/json"],
        "type": model_type,
    }


def test_dpg_mode_shared_cross_language_id_creates_distinct_typeddict_copies():
    """Distinct models sharing a template cross-language id get their own typeddict copy.

    Template-instantiated models (e.g. ``ResourceUpdateModel<Cache, ...>`` and
    ``ResourceUpdateModel<Volume, ...>``) share the template's crossLanguageDefinitionId but have
    different names. ``_find_existing_typeddict`` must match on name as well, otherwise the second
    model reuses the first model's typeddict copy and its operation references the wrong type.
    """
    plugin = _plugin("dpg")
    clid = "Azure.ResourceManager.Foundations.ResourceUpdateModel"
    cache_body = _dpg_body_parameter("CacheUpdate", clid)
    volume_body = _dpg_body_parameter("VolumeUpdate", clid)
    code_model = {"types": [cache_body["type"], volume_body["type"]]}

    plugin.add_body_param_type(code_model, cache_body)
    plugin.add_body_param_type(code_model, volume_body)

    typeddict_copies = [t for t in code_model["types"] if t.get("type") == "model" and t.get("base") == "typeddict"]
    # Two distinct copies, one per model name.
    assert sorted(t["name"] for t in typeddict_copies) == [
        "CacheUpdate",
        "VolumeUpdate",
    ]
    # Each operation's typeddict overload references its OWN model, not a shared/wrong one.
    cache_td = cache_body["type"]["types"][1]
    volume_td = volume_body["type"]["types"][1]
    assert cache_td["name"] == "CacheUpdate"
    assert volume_td["name"] == "VolumeUpdate"
    assert cache_td is not volume_td


def test_dpg_mode_same_model_reused_across_operations_shares_one_copy():
    """Regression guard for the intended deduplication: one model used in two bodies shares a single copy."""
    plugin = _plugin("dpg")
    clid = "Contoso.Widget"
    first_body = _dpg_body_parameter("Widget", clid)
    second_body = _dpg_body_parameter("Widget", clid)
    code_model = {"types": [first_body["type"]]}

    plugin.add_body_param_type(code_model, first_body)
    plugin.add_body_param_type(code_model, second_body)

    typeddict_copies = [t for t in code_model["types"] if t.get("type") == "model" and t.get("base") == "typeddict"]
    assert [t["name"] for t in typeddict_copies] == ["Widget"]
    # Both operations reference the very same copy object.
    assert first_body["type"]["types"][1] is second_body["type"]["types"][1]


def _dpg_list_body_parameter(name: str, cross_lang_id: str) -> dict:
    """A JSON list body whose element is a dpg model with the given name and cross-language id."""
    element_type = {
        "type": "model",
        "base": "dpg",
        "name": name,
        "crossLanguageDefinitionId": cross_lang_id,
        "properties": [],
    }
    return {
        "wireName": "body",
        "clientName": "body",
        "location": "body",
        "optional": False,
        "implementation": "Method",
        "contentTypes": ["application/json"],
        "type": {"type": "list", "elementType": element_type},
    }


def test_dpg_list_body_shared_cross_language_id_creates_distinct_element_copies():
    """List-body element models that share a template clid must each get their own typeddict copy."""
    plugin = _plugin("dpg")
    clid = "Azure.ResourceManager.Foundations.ResourceUpdateModel"
    cache_body = _dpg_list_body_parameter("CacheUpdate", clid)
    volume_body = _dpg_list_body_parameter("VolumeUpdate", clid)
    code_model = {"types": [cache_body["type"]["elementType"], volume_body["type"]["elementType"]]}

    plugin.add_body_param_type(code_model, cache_body)
    plugin.add_body_param_type(code_model, volume_body)

    typeddict_copies = [t for t in code_model["types"] if t.get("type") == "model" and t.get("base") == "typeddict"]
    assert sorted(t["name"] for t in typeddict_copies) == ["CacheUpdate", "VolumeUpdate"]
    # The inserted list overload's element references the matching model, not a shared/wrong one.
    assert cache_body["type"]["types"][1]["elementType"]["name"] == "CacheUpdate"
    assert volume_body["type"]["types"][1]["elementType"]["name"] == "VolumeUpdate"


def _json_spread_body_parameter(name: str, cross_lang_id: str) -> dict:
    """A spread (base='json') body parameter, as the emitter emits for spread request bodies."""
    model_type = {
        "type": "model",
        "base": "json",
        "name": name,
        "crossLanguageDefinitionId": cross_lang_id,
        "properties": [],
    }
    return {
        "wireName": "body",
        "clientName": "body",
        "location": "body",
        "optional": False,
        "implementation": "Method",
        "contentTypes": ["application/json"],
        "type": model_type,
    }


def test_spread_body_reuses_single_underlying_model():
    """A spread body with exactly one same-clid original reuses that original's TypedDict."""
    plugin = _plugin("dpg")
    clid = "Contoso.Widget"
    widget = _dpg_body_parameter("Widget", clid)["type"]
    # Emitter renames a shared spread body clone to ``<Method>Request`` but keeps the clid.
    create_body = _json_spread_body_parameter("CreateRequest", clid)
    code_model = {"types": [widget, create_body["type"]]}

    plugin.add_body_param_type(code_model, create_body)

    inserted = create_body["type"]["types"][1]
    # Unambiguous single original -> reference the real model's TypedDict.
    assert inserted["name"] == "Widget"
    assert inserted["base"] == "typeddict"


def test_spread_body_matches_original_by_name_not_first_clid_sibling():
    """When siblings share a clid, a non-renamed spread body must match the SAME-named original."""
    plugin = _plugin("dpg")
    clid = "Azure.ResourceManager.Foundations.ResourceUpdateModel"
    gadget = _dpg_body_parameter("Gadget", clid)["type"]
    widget = _dpg_body_parameter("Widget", clid)["type"]
    widget_spread = _json_spread_body_parameter("Widget", clid)
    # ``Gadget`` is listed first on purpose: a clid-only lookup would wrongly pick it.
    code_model = {"types": [gadget, widget, widget_spread["type"]]}

    plugin.add_body_param_type(code_model, widget_spread)

    inserted = widget_spread["type"]["types"][1]
    assert inserted["name"] == "Widget"


def test_spread_body_shared_clid_renamed_clones_avoid_cross_reference():
    """Ambiguous same-clid siblings: renamed spread clones must NOT reference the wrong model.

    Both spread bodies are renamed clones (``<Method>Request``) of distinct template instantiations
    that share the template clid. Since neither renamed name matches an original and multiple
    originals share the clid, the choice is ambiguous. Rather than pick the wrong original (the
    pre-fix bug produced a dangling ``_types.CacheUpdate`` in the volume operation), each body falls
    back to its own uniquely-named TypedDict.
    """
    plugin = _plugin("dpg")
    clid = "Azure.ResourceManager.Foundations.ResourceUpdateModel"
    cache = _dpg_body_parameter("CacheUpdate", clid)["type"]
    volume = _dpg_body_parameter("VolumeUpdate", clid)["type"]
    cache_body = _json_spread_body_parameter("CacheUpdateRequest", clid)
    volume_body = _json_spread_body_parameter("VolumeUpdateRequest", clid)
    code_model = {"types": [cache, volume, cache_body["type"], volume_body["type"]]}

    plugin.add_body_param_type(code_model, cache_body)
    plugin.add_body_param_type(code_model, volume_body)

    cache_td = cache_body["type"]["types"][1]
    volume_td = volume_body["type"]["types"][1]
    # No cross-reference: the volume operation must not reference CacheUpdate.
    assert cache_td["name"] == "CacheUpdateRequest"
    assert volume_td["name"] == "VolumeUpdateRequest"
    assert volume_td["name"] != "CacheUpdate"
    assert cache_td is not volume_td
