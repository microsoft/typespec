# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------

"""Tests for TypedDict generation, unions generation, and models-mode interactions."""

from jinja2 import PackageLoader, Environment
import pytest

from pygen.codegen.models import CodeModel, CombinedType, JSONModelType, DPGModelType, build_type
from pygen.codegen.models.imports import ImportType, FileImport, TypingSection
from pygen.codegen.models.model_type import TypedDictModelType
from pygen.codegen.models.property import Property
from pygen.codegen.models.list_type import ListType
from pygen.codegen.models.utils import NamespaceType
from pygen.codegen.serializers import JinjaSerializer
from pygen.codegen.serializers.types_serializer import (
    TypesSerializer,
    _qualify_shadowed_builtins,
)
from pygen.codegen.serializers.import_serializer import FileImportSerializer
from pygen.codegen.serializers.model_serializer import DpgModelSerializer
from pygen.codegen.serializers.unions_serializer import UnionsSerializer


def _make_code_model(models_mode="dpg"):
    options = {
        "show-send-request": True,
        "builders-visibility": "public",
        "show-operations": True,
        "models-mode": models_mode,
        "flavor": "unbranded",
        "client-side-validation": False,
        "keep-setup-py": False,
        "basic-setup-py": False,
        "no-namespace-folders": False,
        "generation-subdir": None,
    }
    # The deprecated 'typeddict' models-mode is represented internally as models-mode
    # none (falsy) + generate-typeddict enabled on a TypeSpec input.
    if models_mode == "typeddict":
        options["models-mode"] = None
        options["generate-typeddict"] = True
        options["tsp_file"] = True
    return CodeModel(
        {
            "clients": [
                {
                    "name": "client",
                    "namespace": "blah",
                    "moduleName": "blah",
                    "parameters": [],
                    "url": "",
                    "operationGroups": [],
                }
            ],
            "namespace": "namespace",
        },
        options=options,
    )


def _make_model(code_model, name, model_cls=None, properties=None):
    """Create a model of the given class attached to code_model."""
    if model_cls is None:
        if code_model.generate_typeddict_only:
            model_cls = TypedDictModelType
        elif code_model.options["models-mode"] == "dpg":
            model_cls = DPGModelType
        else:
            model_cls = JSONModelType
    return model_cls(
        yaml_data={
            "name": name,
            "type": "model",
            "snakeCaseName": name.lower(),
            "usage": 2,
        },
        code_model=code_model,
        properties=properties or [],
    )


def _make_env():
    return Environment(
        loader=PackageLoader("pygen.codegen", "templates"),
        trim_blocks=True,
        lstrip_blocks=True,
    )


# ---------- models-mode=none ----------


def test_models_mode_none_produces_json_model_type():
    """When models-mode is none (False), all models should be JSONModelType."""
    code_model = _make_code_model(models_mode=False)
    model = _make_model(code_model, "Foo", model_cls=JSONModelType)
    assert model.base == "json"


def test_models_mode_none_no_typeddict_models():
    """TypesSerializer.typeddict_models should be empty when models-mode=none."""
    code_model = _make_code_model(models_mode=False)
    m1 = _make_model(code_model, "Foo", model_cls=JSONModelType)
    m2 = _make_model(code_model, "Bar", model_cls=JSONModelType)

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[m1, m2])
    assert ts.typeddict_models == []


def test_models_mode_none_types_file_has_no_typeddict_imports():
    """When models-mode=none, the types.py should not import TypedDict."""
    code_model = _make_code_model(models_mode=False)
    m1 = _make_model(code_model, "Foo", model_cls=JSONModelType)
    code_model.model_types = [m1]

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[m1])
    output = ts.serialize()
    assert "TypedDict" not in output
    assert "Required" not in output


# ---------- models-mode=dpg ----------


def test_models_mode_dpg_operation_typeddict_models_included():
    """A DPG model with an operation-facing TypedDict copy appears in types.py."""
    code_model = _make_code_model(models_mode="dpg")
    model = _make_model(code_model, "Foo", model_cls=DPGModelType)
    typeddict_copy = _make_model(code_model, "Foo", model_cls=TypedDictModelType)

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[model, typeddict_copy])
    assert ts.typeddict_models == [model]


def _make_model_with_clid(code_model, name, clid, model_cls):
    """Create a model carrying an explicit crossLanguageDefinitionId."""
    return model_cls(
        yaml_data={
            "name": name,
            "type": "model",
            "snakeCaseName": name.lower(),
            "usage": 2,
            "crossLanguageDefinitionId": clid,
        },
        code_model=code_model,
        properties=[],
    )


def test_typeddict_models_shared_cross_language_id_not_collapsed():
    """Distinct models that share a template crossLanguageDefinitionId must all render.

    Template-instantiated models such as ``ResourceUpdateModel<Cache, CacheProperties>`` and
    ``ResourceUpdateModel<Volume, VolumeProperties>`` are named ``CacheUpdate`` / ``VolumeUpdate``
    but share the template's cross-language id. The dpg/copy deduplication must key on the model name so
    these distinct models are not collapsed into one (which previously dropped ``CacheUpdate`` from
    types.py, leaving a dangling ``_types.CacheUpdate`` reference in operations).
    """
    code_model = _make_code_model(models_mode="dpg")
    clid = "Azure.ResourceManager.Foundations.ResourceUpdateModel"
    cache_dpg = _make_model_with_clid(code_model, "CacheUpdate", clid, DPGModelType)
    cache_td = _make_model_with_clid(code_model, "CacheUpdate", clid, TypedDictModelType)
    volume_dpg = _make_model_with_clid(code_model, "VolumeUpdate", clid, DPGModelType)
    volume_td = _make_model_with_clid(code_model, "VolumeUpdate", clid, TypedDictModelType)

    env = _make_env()
    ts = TypesSerializer(
        code_model=code_model,
        env=env,
        models=[cache_dpg, cache_td, volume_dpg, volume_td],
    )
    rendered = ts.typeddict_models
    # Both distinct models render exactly once, and the dpg copy is preferred over the typeddict copy.
    assert sorted(m.name for m in rendered) == ["CacheUpdate", "VolumeUpdate"]
    assert all(m.base == "dpg" for m in rendered)


def _make_model_with_usage(code_model, name, usage, model_cls):
    """Create a model with an explicit usage bitmask (2=Input, 4=Output, 6=both)."""
    return model_cls(
        yaml_data={
            "name": name,
            "type": "model",
            "snakeCaseName": name.lower(),
            "usage": usage,
        },
        code_model=code_model,
        properties=[],
    )


def test_dpg_unreferenced_input_model_excluded_from_typeddict_models():
    """An input model used only through models must not render in types.py."""
    code_model = _make_code_model(models_mode="dpg")
    json_request = _make_model_with_usage(code_model, "JsonRequest", 2, DPGModelType)
    json_request_copy = _make_model_with_usage(code_model, "JsonRequest", 2, TypedDictModelType)
    xml_request = _make_model_with_usage(code_model, "XmlRequest", 2, DPGModelType)

    env = _make_env()
    ts = TypesSerializer(
        code_model=code_model,
        env=env,
        models=[json_request, json_request_copy, xml_request],
    )

    assert [m.name for m in ts.typeddict_models] == ["JsonRequest"]


def test_dpg_output_only_model_excluded_from_typeddict_models():
    """In dpg mode, response-only models must not render as TypedDicts in types.py.

    Anonymous response bodies (e.g. ``GetResponse``) render as classes in ``models/`` and are only
    referenced via ``_models.*``; a TypedDict for them in types.py is never referenced via
    ``_types.*`` and is dead code. Only input models belong in types.py.
    """
    code_model = _make_code_model(models_mode="dpg")
    send_request = _make_model_with_usage(code_model, "SendRequest", 2, DPGModelType)  # Input
    send_request_copy = _make_model_with_usage(code_model, "SendRequest", 2, TypedDictModelType)
    get_response = _make_model_with_usage(code_model, "GetResponse", 4, DPGModelType)  # Output-only

    env = _make_env()
    ts = TypesSerializer(
        code_model=code_model,
        env=env,
        models=[send_request, send_request_copy, get_response],
    )
    rendered = [m.name for m in ts.typeddict_models]
    assert rendered == ["SendRequest"]
    assert "GetResponse" not in rendered


def test_dpg_input_output_model_included_in_typeddict_models():
    """A DPG model used as input and output renders when an operation uses its TypedDict copy."""
    code_model = _make_code_model(models_mode="dpg")
    cat = _make_model_with_usage(code_model, "Cat", 6, DPGModelType)  # Input | Output
    cat_copy = _make_model_with_usage(code_model, "Cat", 2, TypedDictModelType)

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[cat, cat_copy])
    assert [m.name for m in ts.typeddict_models] == ["Cat"]


def test_typeddict_mode_output_only_model_included():
    """In full typeddict mode, every model (incl. output-only) is consumed as a TypedDict."""
    code_model = _make_code_model(models_mode="typeddict")
    get_response = _make_model_with_usage(code_model, "GetResponse", 4, TypedDictModelType)  # Output-only

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[get_response])
    # is_typed_dict_only is True for all models in typeddict mode, so it is kept despite being output-only.
    assert [m.name for m in ts.typeddict_models] == ["GetResponse"]


def test_dpg_typeddict_copy_without_input_usage_still_kept():
    """A spread-body typeddict copy must be kept even when its usage lacks the Input bit.

    Spread request bodies (e.g. ``SendRequest``) are marked ``Json | Spread`` by tcgc but NOT
    ``Input``. The referenced type is the ``base == "typeddict"`` copy, so operations import
    ``_types.SendRequest``. Filtering these out would leave a dangling reference, so typeddict
    copies are always kept regardless of their usage flags.
    """
    code_model = _make_code_model(models_mode="dpg")
    # usage 320 == Json(256) | Spread(64), no Input(2) bit — mirrors real tcgc output.
    send_copy = _make_model_with_usage(code_model, "SendRequest", 320, TypedDictModelType)

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[send_copy])
    assert [m.name for m in ts.typeddict_models] == ["SendRequest"]
    assert not send_copy.is_usage_input  # the copy is kept despite lacking the Input flag


def _make_discriminated_base(code_model, name, usage, subtypes, model_cls=DPGModelType):
    """Create a discriminated base model carrying a discriminator_value->subtype mapping."""
    return model_cls(
        yaml_data={
            "name": name,
            "type": "model",
            "snakeCaseName": name.lower(),
            "usage": usage,
        },
        code_model=code_model,
        properties=[],
        discriminated_subtypes={s.name.lower(): s for s in subtypes},
    )


def test_dpg_output_only_discriminated_base_excluded():
    """An output-only discriminated base (e.g. ``Dinosaur = Union[TRex]``) must not render.

    Regression for the ``NameError: name 'TRex' is not defined`` import crash: the output-only base
    was emitted as a union alias in types.py while its subtype ``TRex`` was correctly excluded,
    leaving the alias referencing an undefined name.
    """
    code_model = _make_code_model(models_mode="dpg")
    trex = _make_model_with_usage(code_model, "TRex", 4, DPGModelType)  # Output-only subtype
    dinosaur = _make_discriminated_base(code_model, "Dinosaur", 4, [trex])  # Output-only base

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[dinosaur, trex])
    assert [m.name for m in ts.discriminated_base_models] == []
    # The subtype is not force-included because no rendered base references it.
    assert [m.name for m in ts.typeddict_models] == []


def test_dpg_input_discriminated_base_included_with_subtypes():
    """An input discriminated base renders as a union and its subtypes render as TypedDicts."""
    code_model = _make_code_model(models_mode="dpg")
    eagle = _make_model_with_usage(code_model, "Eagle", 2, DPGModelType)  # Input
    goose = _make_model_with_usage(code_model, "Goose", 2, DPGModelType)  # Input
    bird = _make_discriminated_base(code_model, "Bird", 2, [eagle, goose], model_cls=TypedDictModelType)

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[bird, eagle, goose])
    assert [m.name for m in ts.discriminated_base_models] == ["Bird"]
    assert sorted(m.name for m in ts.typeddict_models) == ["Eagle", "Goose"]


def test_dpg_input_base_forces_output_only_subtype_into_types():
    """A subtype referenced by a rendered input base must render even if the subtype is output-only.

    ``Bird = Union[Eagle]`` requires ``Eagle`` to be defined in types.py; if ``Eagle``'s own usage
    flags would exclude it, it must still be force-included so the union alias does not reference an
    undefined name.
    """
    code_model = _make_code_model(models_mode="dpg")
    eagle = _make_model_with_usage(code_model, "Eagle", 4, DPGModelType)  # Output-only subtype
    bird = _make_discriminated_base(code_model, "Bird", 2, [eagle], model_cls=TypedDictModelType)

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[bird, eagle])
    assert [m.name for m in ts.discriminated_base_models] == ["Bird"]
    assert [m.name for m in ts.typeddict_models] == ["Eagle"]


@pytest.mark.parametrize("variant_first", [False, True])
def test_discriminated_union_cross_namespace_types_are_importable(tmp_path, monkeypatch, variant_first):
    """A union base can reference input variants in a different client namespace."""
    import importlib
    from typing import get_args, get_type_hints

    code_model = _make_code_model(models_mode="dpg")
    code_model.namespace = f"union_namespace_test_{variant_first}"
    code_model.has_subnamespace = True
    base_namespace = f"{code_model.namespace}.animals"
    variant_namespace = f"{code_model.namespace}.kinds"
    common = _make_model_with_usage(code_model, "Common", 2, DPGModelType)
    common.client_namespace = base_namespace
    cat = _make_model_with_usage(code_model, "Cat", 2, DPGModelType)
    dog = _make_model_with_usage(code_model, "Dog", 2, DPGModelType)
    for model in (cat, dog):
        model.client_namespace = variant_namespace
        model.yaml_data["isDiscriminatedUnionVariant"] = True
    base = _make_discriminated_base(code_model, "PetBase", 2, [cat, dog], model_cls=TypedDictModelType)
    base.client_namespace = base_namespace
    base.yaml_data["isDiscriminatedUnionBase"] = True
    base.parents = [common]
    cat.parents = [base, common]
    dog.parents = [base]

    env = _make_env()
    base_types = TypesSerializer(code_model, env, client_namespace=base_namespace, models=[common, base])
    variant_types = TypesSerializer(code_model, env, client_namespace=variant_namespace, models=[cat, dog])
    assert sorted(model.name for model in variant_types.typeddict_models) == ["Cat", "Dog"]

    root = tmp_path / code_model.namespace
    for directory in (root, root / "animals", root / "kinds"):
        directory.mkdir(exist_ok=True)
        (directory / "__init__.py").write_text("", encoding="utf-8")
    (root / "animals" / "types.py").write_text(base_types.serialize(), encoding="utf-8")
    (root / "kinds" / "types.py").write_text(variant_types.serialize(), encoding="utf-8")
    monkeypatch.syspath_prepend(str(tmp_path))

    if variant_first:
        variant_module = importlib.import_module(f"{variant_namespace}.types")
        base_module = importlib.import_module(f"{base_namespace}.types")
    else:
        base_module = importlib.import_module(f"{base_namespace}.types")
        variant_module = importlib.import_module(f"{variant_namespace}.types")

    def operation(pet: base_module.PetBase):
        pass

    assert set(get_args(get_type_hints(operation)["pet"])) == {variant_module.Cat, variant_module.Dog}
    assert issubclass(variant_module.Cat, dict)


def test_discriminated_union_variant_does_not_create_unused_input_types():
    code_model = _make_code_model(models_mode="dpg")
    variant = _make_model_with_usage(code_model, "Cat", 4, DPGModelType)
    variant.yaml_data["isDiscriminatedUnionVariant"] = True
    assert not variant.is_used_in_operations_via_types

    variant.usage = 2
    code_model.options["generate-typeddict"] = False
    assert not variant.is_used_in_operations_via_types


def _make_property(code_model, name, prop_type):
    """Create a Property named ``name`` whose type is ``prop_type``."""
    return Property(
        yaml_data={"wireName": name, "clientName": name, "optional": True},
        code_model=code_model,
        type=prop_type,
    )


def test_dpg_input_model_pulls_in_output_only_property_type():
    """An output-only model referenced only as an input model's property type must still render.

    Regression for ``NameError: name 'SystemData' is not defined``: ARM ``Resource`` (input) has a
    read-only ``systemData: "SystemData"`` property. ``SystemData`` is output-only, so it would be
    dropped from types.py, leaving the forward reference dangling. The reachability closure must
    keep it.
    """
    code_model = _make_code_model(models_mode="dpg")
    system_data = _make_model_with_usage(code_model, "SystemData", 4, DPGModelType)  # Output-only
    resource = _make_model_with_usage(code_model, "Resource", 2, DPGModelType)  # Input
    resource.properties = [_make_property(code_model, "systemData", system_data)]
    resource_copy = _make_model_with_usage(code_model, "Resource", 2, TypedDictModelType)
    resource_copy.properties = resource.properties
    # An unrelated output-only response model that nothing input references must stay excluded.
    get_response = _make_model_with_usage(code_model, "GetResponse", 4, DPGModelType)

    env = _make_env()
    ts = TypesSerializer(
        code_model=code_model,
        env=env,
        models=[resource, resource_copy, system_data, get_response],
    )
    rendered = sorted(m.name for m in ts.typeddict_models)
    assert rendered == ["Resource", "SystemData"]
    assert "GetResponse" not in rendered


def test_dpg_input_model_pulls_in_output_only_type_inside_container():
    """Reachability must descend into list/dict element types, not just direct property references."""
    code_model = _make_code_model(models_mode="dpg")
    item = _make_model_with_usage(code_model, "Item", 4, DPGModelType)  # Output-only element
    container = _make_model_with_usage(code_model, "Container", 2, DPGModelType)  # Input
    list_type = ListType(yaml_data={"type": "list"}, code_model=code_model, element_type=item)
    container.properties = [_make_property(code_model, "items", list_type)]
    container_copy = _make_model_with_usage(code_model, "Container", 2, TypedDictModelType)
    container_copy.properties = container.properties

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[container, container_copy, item])
    assert sorted(m.name for m in ts.typeddict_models) == ["Container", "Item"]


# ---------- models-mode=typeddict ----------


def test_models_mode_typeddict_models_included():
    """TypedDictModelType models should appear in typeddict_models."""
    code_model = _make_code_model(models_mode="typeddict")
    m1 = _make_model(code_model, "Foo", model_cls=TypedDictModelType)
    m2 = _make_model(code_model, "Bar", model_cls=TypedDictModelType)

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[m1, m2])
    assert len(ts.typeddict_models) == 2


def test_models_mode_typeddict_does_not_write_empty_models_folder(tmp_path, monkeypatch):
    """TypedDict-only generation must not write models package scaffolding."""
    code_model = _make_code_model(models_mode="typeddict")
    model = _make_model(code_model, "Foo", model_cls=TypedDictModelType)
    serializer = JinjaSerializer(code_model=code_model, output_folder=tmp_path)
    written_paths = []
    monkeypatch.setattr(serializer, "write_file", lambda path, content: written_paths.append(path))
    monkeypatch.setattr(serializer, "read_file", lambda path: "")

    serializer._serialize_and_write_models_folder(
        env=_make_env(), namespace=code_model.namespace, models=[model], enums=[]
    )

    assert written_paths == []


def test_models_mode_typeddict_serialize_contains_class():
    """Serialized types.py output should contain TypedDict class definitions."""
    code_model = _make_code_model(models_mode="typeddict")
    m1 = _make_model(code_model, "Foo", model_cls=TypedDictModelType)
    code_model.model_types = [m1]

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[m1])
    output = ts.serialize()
    assert "class Foo(TypedDict, total=False):" in output
    assert "TypedDict" in output


def test_models_mode_typeddict_docstring_uses_wire_name():
    """TypedDict docstrings in types.py should document the on-the-wire property name."""
    code_model = _make_code_model(models_mode="typeddict")
    string_type = build_type({"type": "string"}, code_model)
    model = TypedDictModelType(
        yaml_data={"name": "Foo", "type": "model", "snakeCaseName": "foo", "usage": 2},
        code_model=code_model,
        properties=[
            Property(
                yaml_data={
                    "wireName": "paramName",
                    "clientName": "param_name",
                    "optional": True,
                },
                code_model=code_model,
                type=string_type,
            )
        ],
    )
    code_model.model_types = [model]

    env = _make_env()
    output = TypesSerializer(code_model=code_model, env=env, models=[model]).serialize()

    assert ":ivar paramName:" in output
    assert ":vartype paramName: str" in output
    assert ":ivar param_name:" not in output
    assert ":vartype param_name:" not in output


def test_models_mode_typeddict_docstring_escapes_at_sign():
    """A wire name containing "@" is wrapped in double backticks in the Sphinx info field,
    but the TypedDict key itself must keep the raw "@"."""
    code_model = _make_code_model(models_mode="typeddict")
    string_type = build_type({"type": "string"}, code_model)
    model = TypedDictModelType(
        yaml_data={"name": "Foo", "type": "model", "snakeCaseName": "foo", "usage": 2},
        code_model=code_model,
        properties=[
            Property(
                yaml_data={
                    "wireName": "@search.facets",
                    "clientName": "search_facets",
                    "optional": True,
                },
                code_model=code_model,
                type=string_type,
            )
        ],
    )
    code_model.model_types = [model]

    env = _make_env()
    output = TypesSerializer(code_model=code_model, env=env, models=[model]).serialize()

    # Docstring field target is wrapped in double backticks (no backslash escape)
    assert ":ivar ``@search.facets``:" in output
    assert ":vartype ``@search.facets``: str" in output
    assert "\\@search.facets" not in output
    # The actual TypedDict key keeps the raw "@" (must NOT be escaped in code)
    assert '"@search.facets":' in output


def test_types_file_has_no_named_unions():
    """Serialized types.py should not contain named union definitions."""
    code_model = _make_code_model(models_mode="dpg")
    m1 = _make_model(code_model, "Foo", model_cls=DPGModelType)
    code_model.model_types = [m1]

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[m1])
    output = ts.serialize()
    # Named unions should be in _unions.py, not types.py
    assert "named_unions" not in output


# ---------- unions serializer ----------


def test_unions_serializer_no_unions():
    """UnionsSerializer with no named unions should produce minimal output."""
    code_model = _make_code_model(models_mode="dpg")

    env = _make_env()
    us = UnionsSerializer(code_model=code_model, env=env)
    output = us.serialize()
    assert "TypedDict" not in output
    assert "Union" not in output


def test_unions_serializer_single_member_alias():
    """A named single-member union must remain a valid static type alias."""
    code_model = _make_code_model(models_mode="dpg")
    model = _make_model(code_model, "GenerateVoiceAgentRequest", model_cls=DPGModelType)
    named_union = CombinedType(
        {"type": "combined", "name": "GenerateAgentRequest"},
        code_model,
        [model],
    )
    code_model.named_unions = [named_union]

    output = UnionsSerializer(code_model=code_model, env=_make_env()).serialize()

    assert "from typing import TYPE_CHECKING, TypeAlias, Union" in output
    assert 'GenerateAgentRequest: TypeAlias = "_models.GenerateVoiceAgentRequest"' in output
    assert named_union.type_annotation() == '"_unions.GenerateAgentRequest"'


def test_unions_serializer_multiple_member_alias():
    """A named multi-member union remains a Union type alias."""
    code_model = _make_code_model(models_mode="dpg")
    voice_model = _make_model(code_model, "GenerateVoiceAgentRequest", model_cls=DPGModelType)
    text_model = _make_model(code_model, "GenerateTextAgentRequest", model_cls=DPGModelType)
    named_union = CombinedType(
        {"type": "combined", "name": "GenerateAgentRequest"},
        code_model,
        [voice_model, text_model],
    )
    code_model.named_unions = [named_union]

    output = UnionsSerializer(code_model=code_model, env=_make_env()).serialize()

    assert "from typing import TYPE_CHECKING, TypeAlias, Union" in output
    assert (
        'GenerateAgentRequest: TypeAlias = Union["_models.GenerateVoiceAgentRequest", '
        '"_models.GenerateTextAgentRequest"]' in output
    )


@pytest.mark.parametrize("member_count", [1, 2])
def test_unions_serializer_deduplicates_named_aliases(member_count: int):
    """Equivalent single- and multi-member copies produce one alias declaration."""
    code_model = _make_code_model(models_mode="dpg")
    voice_model = _make_model(code_model, "GenerateVoiceAgentRequest", model_cls=DPGModelType)
    text_model = _make_model(code_model, "GenerateTextAgentRequest", model_cls=DPGModelType)
    members = [voice_model, text_model][:member_count]
    first = CombinedType(
        {"type": "combined", "name": "GenerateAgentRequest"},
        code_model,
        members,
    )
    duplicate = CombinedType(
        {"type": "combined", "name": "GenerateAgentRequest"},
        code_model,
        members.copy(),
    )
    code_model.named_unions = [first, duplicate]

    output = UnionsSerializer(code_model=code_model, env=_make_env()).serialize()

    assert output.count("GenerateAgentRequest: TypeAlias =") == 1


def test_unions_serializer_collapses_same_name_aliases():
    """Two unions sharing an alias name emit a single declaration (first wins)."""
    code_model = _make_code_model(models_mode="dpg")
    voice_model = _make_model(code_model, "GenerateVoiceAgentRequest", model_cls=DPGModelType)
    text_model = _make_model(code_model, "GenerateTextAgentRequest", model_cls=DPGModelType)
    code_model.named_unions = [
        CombinedType(
            {"type": "combined", "name": "GenerateAgentRequest"},
            code_model,
            [voice_model],
        ),
        CombinedType(
            {"type": "combined", "name": "GenerateAgentRequest"},
            code_model,
            [text_model],
        ),
    ]

    output = UnionsSerializer(code_model=code_model, env=_make_env()).serialize()

    assert output.count("GenerateAgentRequest: TypeAlias =") == 1


# ---------- typed-dict-only ----------


def _make_typed_dict_only_model(code_model, name, **extra_yaml):
    """Create a TypedDictModelType with typedDictOnly=True."""
    yaml_data = {
        "name": name,
        "type": "model",
        "snakeCaseName": name.lower(),
        "usage": 2,
        "typedDictOnly": True,
        **extra_yaml,
    }
    return TypedDictModelType(
        yaml_data=yaml_data,
        code_model=code_model,
        properties=[],
    )


def test_typed_dict_only_property():
    """is_typed_dict_only should be True when yaml_data has typedDictOnly=True or models-mode is typeddict."""
    code_model = _make_code_model(models_mode="typeddict")
    model = _make_typed_dict_only_model(code_model, "Foo")
    assert model.is_typed_dict_only is True

    # In typeddict mode, ALL models are typed-dict-only
    normal_model = _make_model(code_model, "Bar", model_cls=TypedDictModelType)
    assert normal_model.is_typed_dict_only is True

    # In dpg mode, only models with typedDictOnly=True are typed-dict-only
    dpg_code_model = _make_code_model(models_mode="dpg")
    dpg_normal = _make_model(dpg_code_model, "Baz", model_cls=TypedDictModelType)
    assert dpg_normal.is_typed_dict_only is False


def test_typed_dict_only_excluded_from_public_model_types():
    """Typed-dict-only models should not appear in public_model_types."""
    code_model = _make_code_model(models_mode="typeddict")
    normal = _make_model(code_model, "Normal", model_cls=TypedDictModelType)
    td_only = _make_typed_dict_only_model(code_model, "TdOnly")
    code_model.model_types = [normal, td_only]

    public = code_model.public_model_types
    # In typeddict mode, all models are typed-dict-only and excluded from public model types
    assert normal not in public
    assert td_only not in public


def test_typed_dict_only_still_in_types_file():
    """Typed-dict-only models should still appear in types.py as TypedDicts."""
    code_model = _make_code_model(models_mode="typeddict")
    td_only = _make_typed_dict_only_model(code_model, "MyModel")
    code_model.model_types = [td_only]

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[td_only])
    output = ts.serialize()
    assert "class MyModel(TypedDict, total=False):" in output


def test_typed_dict_only_type_annotation():
    """Typed-dict-only models should use the types module alias, not _models."""
    code_model = _make_code_model(models_mode="typeddict")
    model = _make_typed_dict_only_model(code_model, "Foo")

    # In operation files, the types module is imported as ``types as _types``,
    # so the annotation references the ``_types`` alias.
    annotation = model.type_annotation(is_operation_file=True)
    assert annotation == "_types.Foo"
    assert "_models" not in annotation


def test_typed_dict_only_docstring_type():
    """Typed-dict-only models should reference types module, not models."""
    code_model = _make_code_model(models_mode="typeddict")
    model = _make_typed_dict_only_model(code_model, "Foo")

    docstring = model.docstring_type()
    assert "types.Foo" in docstring
    assert "models.Foo" not in docstring


# ---------- constant enum value (EnumValue) annotation & imports ----------


def _make_enum_value(code_model, enum_name="Color", member_name="RED", value="red"):
    """Build a single constant EnumValue attached to code_model."""
    value_type_yaml = {"type": "string"}
    enum_yaml = {
        "type": "enum",
        "name": enum_name,
        "valueType": value_type_yaml,
        "values": [],
    }
    enum_value_yaml = {
        "type": "enumvalue",
        "name": member_name,
        "value": value,
        "enumType": enum_yaml,
        "valueType": value_type_yaml,
    }
    return build_type(enum_value_yaml, code_model)


def _local_import_modules(file_import):
    """Collect all LOCAL import module names from a FileImport."""
    modules = set()
    for section in file_import.to_dict().values():
        modules.update(section.get(ImportType.LOCAL, {}).keys())
    return modules


def test_enum_value_dpg_annotation_uses_enum_member():
    """In dpg mode a constant enum value annotates as ``Literal[Color.RED]``."""
    code_model = _make_code_model(models_mode="dpg")
    enum_value = _make_enum_value(code_model)
    assert enum_value.type_annotation() == "Literal[Color.RED]"


def test_enum_value_typeddict_annotation_uses_literal_value():
    """In typeddict mode a constant enum value annotates with its literal value.

    Enums are ``Literal`` aliases in types.py with no member attributes, so the
    annotation must be ``Literal["red"]`` rather than ``Literal[Color.RED]``.
    """
    code_model = _make_code_model(models_mode="typeddict")
    enum_value = _make_enum_value(code_model)
    assert enum_value.type_annotation() == 'Literal["red"]'


def test_enum_value_typeddict_does_not_import_enums_module():
    """In typeddict mode ``_enums.py`` is never generated, so no import of it."""
    code_model = _make_code_model(models_mode="typeddict")
    enum_value = _make_enum_value(code_model)
    modules = _local_import_modules(enum_value.imports())
    assert not any("_enums" in module for module in modules)


def test_enum_value_dpg_imports_enums_module():
    """In dpg mode a constant enum value imports the enum from ``_enums.py``."""
    code_model = _make_code_model(models_mode="dpg")
    enum_value = _make_enum_value(code_model)
    modules = _local_import_modules(enum_value.imports())
    assert any("_enums" in module for module in modules)


def test_enum_value_docstring_type_references_enum_class():
    """The ``:vartype`` of a constant enum value (e.g. a discriminator) must reference the enum class.

    The enum member name (``RED``) is not a symbol of the models module, so ``~<ns>.models.RED``
    is an unresolvable Sphinx cross-reference; ``~<ns>.models.Color`` is the exported enum type.
    """
    code_model = _make_code_model(models_mode="dpg")
    enum_value = _make_enum_value(code_model)
    namespace = enum_value.enum_type.client_namespace
    assert enum_value.docstring_type() == f"str or ~{namespace}.models.Color"
    assert enum_value.docstring_type() == enum_value.enum_type.docstring_type()


def test_enum_value_docstring_type_with_generation_subdir():
    """``generation-subdir`` is still honored when referencing the enum class."""
    code_model = _make_code_model(models_mode="dpg")
    code_model.options["generation-subdir"] = "_generated"
    enum_value = _make_enum_value(code_model)
    namespace = enum_value.enum_type.client_namespace
    assert enum_value.docstring_type() == f"str or ~{namespace}._generated.models.Color"


def test_discriminator_vartype_references_enum_class():
    """A discriminator subclass's ``:vartype`` points at the discriminator enum, not the member name."""
    code_model = _make_code_model(models_mode="dpg")
    enum_value = _make_enum_value(
        code_model, enum_name="ActivityRecordType", member_name="MODEL_WEB_SUMMARIZATION", value="modelWebSummarization"
    )
    prop = Property(
        yaml_data={"wireName": "type", "clientName": "type", "optional": False, "isDiscriminator": True},
        code_model=code_model,
        type=enum_value,
    )
    namespace = enum_value.enum_type.client_namespace
    vartype = DpgModelSerializer.variable_documentation_string(prop)[-1]
    assert vartype == f":vartype type: str or ~{namespace}.models.ActivityRecordType"
    assert "MODEL_WEB_SUMMARIZATION" not in vartype


# ---------- builtin-shadowing qualification (Literal-value false positives) ----------


def _make_required_property(code_model, name, prop_type):
    """Create a required Property named ``name`` whose type is ``prop_type``."""
    return Property(
        yaml_data={"wireName": name, "clientName": name, "optional": False},
        code_model=code_model,
        type=prop_type,
    )


def test_qualify_shadowed_builtins_ignores_literal_value():
    """A builtin name that only appears inside a ``Literal[...]`` value must not be rewritten."""
    # ``type`` is a builtin, but here it is a literal string value, not a type reference.
    assert _qualify_shadowed_builtins('Required[Literal["type"]]', frozenset({"type"})) == 'Required[Literal["type"]]'


def test_qualify_shadowed_builtins_ignores_quoted_forward_reference():
    """A builtin name inside a quoted forward reference must not be rewritten."""
    assert _qualify_shadowed_builtins('list["type"]', frozenset({"type"})) == 'list["type"]'


def test_qualify_shadowed_builtins_rewrites_genuine_bare_reference():
    """A genuine bare builtin type reference is qualified as ``builtins.X``."""
    assert _qualify_shadowed_builtins("bytes", frozenset({"bytes"})) == "builtins.bytes"
    # Only the bare reference is rewritten; the quoted forward reference is left untouched.
    assert _qualify_shadowed_builtins('Union["Model", bytes]', frozenset({"bytes"})) == 'Union["Model", builtins.bytes]'


def test_qualify_shadowed_builtins_skips_already_dotted_names():
    """An already-qualified ``builtins.X`` reference must not be double-qualified."""
    assert _qualify_shadowed_builtins("builtins.bytes", frozenset({"bytes"})) == "builtins.bytes"


def test_qualify_shadowed_builtins_mixes_real_and_literal():
    """Within one annotation, a real reference is rewritten while a Literal value is preserved."""
    assert (
        _qualify_shadowed_builtins('dict[str, Literal["type"]]', frozenset({"type", "str"}))
        == 'dict[builtins.str, Literal["type"]]'
    )


def test_literal_value_matching_builtin_not_detected_as_shadowed():
    """A ``Literal["type"]`` value must not make ``type`` count as a shadowed builtin.

    Regression: ``TypeParam`` has a ``type: Literal["type"]`` field and no sibling annotated
    with the bare builtin ``type``, so no shadowing occurs.
    """
    code_model = _make_code_model(models_mode="typeddict")
    const = build_type(
        {"type": "constant", "value": "type", "valueType": {"type": "string"}},
        code_model,
    )
    text = build_type({"type": "string"}, code_model)
    model = TypedDictModelType(
        yaml_data={
            "name": "TypeParam",
            "type": "model",
            "snakeCaseName": "typeparam",
            "usage": 2,
        },
        code_model=code_model,
        properties=[
            _make_required_property(code_model, "type", const),
            _make_required_property(code_model, "text", text),
        ],
    )
    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[model])
    assert ts.get_shadowed_builtins(model) == frozenset()


def test_literal_value_false_positive_no_builtins_import_and_value_preserved():
    """The reported bug: ``Literal["type"]`` must stay intact and no ``import builtins`` is added."""
    code_model = _make_code_model(models_mode="typeddict")
    const = build_type(
        {"type": "constant", "value": "type", "valueType": {"type": "string"}},
        code_model,
    )
    text = build_type({"type": "string"}, code_model)
    model = TypedDictModelType(
        yaml_data={
            "name": "TypeParam",
            "type": "model",
            "snakeCaseName": "typeparam",
            "usage": 2,
        },
        code_model=code_model,
        properties=[
            _make_required_property(code_model, "type", const),
            _make_required_property(code_model, "text", text),
        ],
    )
    code_model.model_types = [model]

    env = _make_env()
    output = TypesSerializer(code_model=code_model, env=env, models=[model]).serialize()
    assert 'Literal["type"]' in output
    assert "builtins.type" not in output
    assert "import builtins" not in output


def test_genuine_sibling_builtin_is_detected_and_qualified():
    """A field whose wire name shadows a builtin used bare by a sibling annotation must qualify.

    ``Numbers`` has ``int: str`` (wire name ``int``) and ``count: int``. The bare ``int`` in
    ``count`` is emitted as-is in the types file, so pyright would resolve it to the earlier
    field; it must be qualified as ``builtins.int``.
    """
    code_model = _make_code_model(models_mode="typeddict")
    str_type = build_type({"type": "string"}, code_model)
    int_type = build_type({"type": "integer"}, code_model)
    model = TypedDictModelType(
        yaml_data={
            "name": "Numbers",
            "type": "model",
            "snakeCaseName": "numbers",
            "usage": 2,
        },
        code_model=code_model,
        properties=[
            _make_required_property(code_model, "int", str_type),
            _make_required_property(code_model, "count", int_type),
        ],
    )
    code_model.model_types = [model]

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[model])
    assert ts.get_shadowed_builtins(model) == frozenset({"int"})

    output = ts.serialize()
    assert "import builtins" in output
    assert "count: Required[builtins.int]" in output


def test_type_changing_under_types_file_does_not_cause_spurious_builtins_import():
    """Detection must use the emitted annotation: a ``bytes`` field renders as ``str`` in types.py.

    ``Blob`` has ``bytes: int`` (wire name ``bytes``) and ``content: bytes``. In the types file a
    bytes type is emitted as ``str``, so nothing genuinely references the bare builtin ``bytes``
    and no ``import builtins`` should be added.
    """
    code_model = _make_code_model(models_mode="typeddict")
    int_type = build_type({"type": "integer"}, code_model)
    bytes_type = build_type({"type": "bytes", "encode": "base64"}, code_model)
    model = TypedDictModelType(
        yaml_data={
            "name": "Blob",
            "type": "model",
            "snakeCaseName": "blob",
            "usage": 2,
        },
        code_model=code_model,
        properties=[
            _make_required_property(code_model, "bytes", int_type),
            _make_required_property(code_model, "content", bytes_type),
        ],
    )
    code_model.model_types = [model]

    env = _make_env()
    ts = TypesSerializer(code_model=code_model, env=env, models=[model])
    assert ts.get_shadowed_builtins(model) == frozenset()

    output = ts.serialize()
    assert "import builtins" not in output


# ---------- Bug 3: TypedDict requiredness override via inheritance (issue #11626) ----------


def _make_typed_property(code_model, name, prop_type, *, optional):
    """Create a Property with an explicit requiredness."""
    return Property(
        yaml_data={"wireName": name, "clientName": name, "optional": optional},
        code_model=code_model,
        type=prop_type,
    )


def test_typeddict_requiredness_override_uses_flat_form():
    """A child that changes an inherited field's requiredness must render as a flat TypedDict.

    Regression for mypy ``Overwriting TypedDict field "generatedKeyName" while extending [misc]``.
    PEP 589 forbids changing an inherited key's requiredness via subclassing, so the child is
    emitted as a flat ``class Child(TypedDict, total=False):`` listing every field (inherited + own)
    rather than subclassing the parent.
    """
    code_model = _make_code_model(models_mode="dpg")
    str_type = build_type({"type": "string"}, code_model)

    parent = _make_model_with_usage(code_model, "SearchIndexerKnowledgeStoreProjectionSelector", 2, DPGModelType)
    parent.is_typed_dict_only = True
    parent.properties = [
        _make_typed_property(code_model, "referenceKeyName", str_type, optional=True),
        _make_typed_property(code_model, "generatedKeyName", str_type, optional=True),
    ]

    child = DPGModelType(
        yaml_data={
            "name": "SearchIndexerKnowledgeStoreTableProjectionSelector",
            "type": "model",
            "snakeCaseName": "searchindexerknowledgestoretableprojectionselector",
            "usage": 2,
        },
        code_model=code_model,
        # Merged property list: the inherited field is the *same object*, the overridden field is new.
        properties=[
            parent.properties[0],  # referenceKeyName inherited unchanged
            _make_typed_property(code_model, "generatedKeyName", str_type, optional=False),  # now required
        ],
        parents=[parent],
    )
    child.is_typed_dict_only = True
    code_model.model_types = [parent, child]

    assert TypesSerializer.needs_flat_typeddict(child) is True

    env = _make_env()
    output = TypesSerializer(code_model=code_model, env=env, models=[parent, child]).serialize()

    # Parent renders normally.
    assert "class SearchIndexerKnowledgeStoreProjectionSelector(TypedDict, total=False):" in output
    # Child renders flat — NOT subclassing the parent (which would violate PEP 589).
    assert "class SearchIndexerKnowledgeStoreTableProjectionSelector(TypedDict, total=False):" in output
    assert (
        "class SearchIndexerKnowledgeStoreTableProjectionSelector(SearchIndexerKnowledgeStoreProjectionSelector)"
        not in output
    )
    # The overridden field is required and the inherited field is flattened in.
    assert "generatedKeyName: Required[str]" in output
    assert "referenceKeyName: str" in output


def test_typeddict_inheritance_without_requiredness_change_still_subclasses():
    """A child that only adds fields (no requiredness change) keeps normal subclassing."""
    code_model = _make_code_model(models_mode="dpg")
    str_type = build_type({"type": "string"}, code_model)

    parent = _make_model_with_usage(code_model, "Base", 2, DPGModelType)
    parent.is_typed_dict_only = True
    parent.properties = [_make_typed_property(code_model, "name", str_type, optional=True)]

    child = DPGModelType(
        yaml_data={"name": "Derived", "type": "model", "snakeCaseName": "derived", "usage": 2},
        code_model=code_model,
        properties=[
            parent.properties[0],  # inherited unchanged
            _make_typed_property(code_model, "extra", str_type, optional=True),  # new, same requiredness
        ],
        parents=[parent],
    )
    child.is_typed_dict_only = True
    code_model.model_types = [parent, child]

    assert TypesSerializer.needs_flat_typeddict(child) is False

    env = _make_env()
    output = TypesSerializer(code_model=code_model, env=env, models=[parent, child]).serialize()
    assert "class Derived(Base):" in output


# ---------- Bug 1: internal enum reference/import in types.py (issue #11626) ----------


def _make_enum_type(code_model, name, *, internal, client_namespace=None):
    """Build an EnumType (with no members) attached to code_model."""
    yaml_data = {
        "type": "enum",
        "name": name,
        "valueType": {"type": "string"},
        "values": [],
        "internal": internal,
    }
    if client_namespace is not None:
        yaml_data["clientNamespace"] = client_namespace
    return build_type(yaml_data, code_model)


def test_internal_enum_types_file_annotation_uses_bare_name():
    """An internal enum annotated in types.py must use the bare name, not ``_enums.Name``.

    Regression for mypy ``Name "_enums" is not defined [name-defined]``: types.py imports the enum
    symbol directly, so the annotation must reference the bare name.
    """
    code_model = _make_code_model(models_mode="dpg")
    enum = _make_enum_type(code_model, "SemanticQueryRewritesResultType", internal=True)
    annotation = enum.type_annotation(serialize_namespace_type=NamespaceType.TYPES_FILE)
    assert annotation == 'Union[str, "SemanticQueryRewritesResultType"]'
    assert "_enums." not in annotation


def test_internal_enum_types_file_imports_from_private_enums_submodule():
    """Internal enums are not public, so types.py imports them from the private ``_enums`` submodule."""
    code_model = _make_code_model(models_mode="dpg")
    enum = _make_enum_type(code_model, "SemanticQueryRewritesResultType", internal=True)
    modules = _local_import_modules(enum.imports(serialize_namespace_type=NamespaceType.TYPES_FILE))
    suffix = f"models.{code_model.enums_filename}"
    assert any(module.endswith(suffix) for module in modules), modules


def test_public_enum_types_file_imports_from_models_package():
    """A non-internal enum keeps importing from the public ``models`` package (bare symbol)."""
    code_model = _make_code_model(models_mode="dpg")
    enum = _make_enum_type(code_model, "PublicEnum", internal=False)
    modules = _local_import_modules(enum.imports(serialize_namespace_type=NamespaceType.TYPES_FILE))
    assert any(module.endswith("models") for module in modules), modules
    assert not any(module.endswith(code_model.enums_filename) for module in modules), modules


def test_cross_namespace_internal_enum_types_file_import_path_is_dotted():
    """A cross-namespace internal enum import must keep the dot between the relative path and ``models``.

    Regression for a string-concatenation bug: ``get_relative_import_path`` returns values like
    ``..indexes`` (no trailing dot) for a sibling namespace, so ``f"{relative_path}models..."`` would
    produce an invalid ``..indexesmodels._enums`` path. Building the path with ``module_name=`` keeps
    it valid: ``..indexes.models._enums``.
    """
    code_model = _make_code_model(models_mode="dpg")
    enum = _make_enum_type(code_model, "KnowledgeSourceKind", internal=True, client_namespace="namespace.indexes")
    modules = _local_import_modules(
        enum.imports(
            serialize_namespace="namespace.knowledgebases",
            serialize_namespace_type=NamespaceType.TYPES_FILE,
        )
    )
    expected = f"..indexes.models.{code_model.enums_filename}"
    assert expected in modules, modules
    # The mangled (dot-less) form must never appear.
    assert not any("indexesmodels" in module for module in modules), modules


def test_cross_namespace_public_enum_types_file_import_path_is_dotted():
    """A cross-namespace public enum import must keep the dot before ``models`` (``..indexes.models``)."""
    code_model = _make_code_model(models_mode="dpg")
    enum = _make_enum_type(code_model, "PublicEnum", internal=False, client_namespace="namespace.indexes")
    modules = _local_import_modules(
        enum.imports(
            serialize_namespace="namespace.knowledgebases",
            serialize_namespace_type=NamespaceType.TYPES_FILE,
        )
    )
    assert "..indexes.models" in modules, modules
    assert not any("indexesmodels" in module for module in modules), modules


def test_internal_enum_property_types_file_serialize_is_consistent():
    """End-to-end: the internal enum annotation and its import agree in generated types.py."""
    code_model = _make_code_model(models_mode="dpg")
    enum = _make_enum_type(code_model, "SemanticQueryRewritesResultType", internal=True)
    model = _make_model_with_usage(code_model, "SearchDocumentsResult", 2, DPGModelType)
    model.is_typed_dict_only = True
    model.properties = [_make_property(code_model, "semanticQueryRewritesResultType", enum)]
    code_model.model_types = [model]

    env = _make_env()
    output = TypesSerializer(code_model=code_model, env=env, models=[model]).serialize()
    # The undefined ``_enums.`` prefix must never appear in types.py.
    assert f"{code_model.enums_filename}.SemanticQueryRewritesResultType" not in output
    # The enum symbol is imported (from the private submodule) so the forward ref resolves.
    assert "import SemanticQueryRewritesResultType" in output
    assert f"models.{code_model.enums_filename}" in output


# ---------- Bug 2: duplicate runtime + TYPE_CHECKING import (issue #11626) ----------


def test_duplicate_runtime_and_type_checking_import_is_deduped():
    """A symbol imported at runtime must not be re-imported under ``if TYPE_CHECKING:``.

    Regression for mypy ``Name "KnowledgeSourceKind" already defined [no-redef]``: the same enum was
    imported at runtime from its ``_enums`` submodule and again for its annotation from the public
    ``models`` package. The runtime import is sufficient; the TYPE_CHECKING duplicate is dropped.
    """
    code_model = _make_code_model(models_mode="dpg")
    file_import = FileImport(code_model)
    # Runtime import from the private submodule.
    file_import.add_submodule_import(
        "..indexes.models._enums", "KnowledgeSourceKind", ImportType.LOCAL, TypingSection.REGULAR
    )
    # TYPE_CHECKING import of the same bound name from a different module.
    file_import.add_submodule_import(
        "..indexes.models", "KnowledgeSourceKind", ImportType.LOCAL, typing_section=TypingSection.TYPING
    )

    output = str(FileImportSerializer(file_import))
    assert output.count("import KnowledgeSourceKind") == 1
    # No TYPE_CHECKING duplicate remains (that was the only typing import).
    assert "if TYPE_CHECKING:" not in output


def test_type_checking_import_kept_when_no_runtime_duplicate():
    """A TYPE_CHECKING import with no runtime counterpart is preserved."""
    code_model = _make_code_model(models_mode="dpg")
    file_import = FileImport(code_model)
    file_import.add_submodule_import(
        "..indexes.models", "OnlyForTyping", ImportType.LOCAL, typing_section=TypingSection.TYPING
    )
    output = str(FileImportSerializer(file_import))
    assert "if TYPE_CHECKING:" in output
    assert "import OnlyForTyping" in output
