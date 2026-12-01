# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# -------------------------------------------------------------------------
"""Tests for constrained discriminated-union generation and runtime behavior."""

import ast
import importlib
import sys
from typing import get_args, get_type_hints

from jinja2 import Environment, PackageLoader
import pytest

from pygen.codegen.models import CodeModel, DPGModelType, build_type
from pygen.codegen.models.model_type import TypedDictModelType
from pygen.codegen.serializers.model_serializer import DpgModelSerializer
from pygen.codegen.serializers.types_serializer import TypesSerializer


@pytest.fixture
def code_model():
    return CodeModel(
        {
            "namespace": "discriminated_union_test",
            "clients": [
                {
                    "name": "client",
                    "namespace": "discriminated_union_test",
                    "moduleName": "discriminated_union_test",
                    "parameters": [],
                    "url": "",
                    "operationGroups": [],
                }
            ],
        },
        options={
            "show-send-request": True,
            "builders-visibility": "public",
            "show-operations": True,
            "models-mode": "dpg",
            "flavor": "unbranded",
            "client-side-validation": False,
            "keep-setup-py": False,
            "basic-setup-py": False,
            "no-namespace-folders": False,
            "generation-subdir": None,
        },
    )


@pytest.fixture
def env():
    return Environment(loader=PackageLoader("pygen.codegen", "templates"), trim_blocks=True, lstrip_blocks=True)


def _make_model(code_model, name, usage, model_cls=DPGModelType):
    return model_cls(
        yaml_data={
            "type": "model",
            "base": "dpg",
            "name": name,
            "snakeCaseName": name.lower(),
            "usage": usage,
            "properties": [],
        },
        code_model=code_model,
    )


def _make_discriminated_base(code_model, name, usage, subtypes, model_cls=DPGModelType):
    return model_cls(
        yaml_data={
            "type": "model",
            "base": "dpg",
            "name": name,
            "snakeCaseName": name.lower(),
            "usage": usage,
            "properties": [],
        },
        code_model=code_model,
        discriminated_subtypes={subtype.name.lower(): subtype for subtype in subtypes},
    )


@pytest.mark.parametrize("root_knows_leaf", [True, False])
def test_transitive_discriminator_registration_uses_declared_variants(code_model, env, root_knows_leaf):
    def model(name, union_base=False):
        return build_type(
            {
                "type": "model",
                "base": "dpg",
                "name": name,
                "snakeCaseName": name.lower(),
                "properties": [],
                "isDiscriminatedUnionBase": union_base,
            },
            code_model,
        )

    root = model("Root", union_base=True)
    layer = model("Layer", union_base=True)
    middle, leaf, sibling = (model(name) for name in ("Middle", "Leaf", "Sibling"))
    layer.parents = [root]
    middle.parents = [layer]
    leaf.parents = [middle]
    tag = 'cat"s\nkind'
    layer.discriminated_subtypes = {tag: leaf}
    root.discriminated_subtypes = {tag: leaf if root_knows_leaf else sibling}

    runtime = env.get_template("model_base.py.jinja2").render(code_model=code_model)
    namespace = {"__name__": "transitive_discriminator_test", "tag": tag}
    exec(compile(runtime, "<model_base>", "exec"), namespace)
    exec(
        """
class Root(Model):
    __mapping__ = {}
    kind = rest_discriminator(name="kind")

class Layer(Root):
    __mapping__ = {}
    kind = rest_discriminator(name="kind")

class Middle(Layer):
    __mapping__ = {}
    kind = rest_discriminator(name="kind")

class Leaf(Middle, discriminator=tag):
    kind = rest_discriminator(name="kind")

class Sibling(Root, discriminator="dog"):
    kind = rest_discriminator(name="kind")
""",
        namespace,
    )
    serializer = DpgModelSerializer(code_model, env, models=[leaf])
    exec("\n".join(serializer.transitive_discriminator_registrations(leaf)), namespace)

    data = {"kind": tag}
    expected_root = namespace["Leaf"] if root_knows_leaf else namespace["Root"]
    assert type(namespace["Root"]._deserialize(data, [])) is expected_root
    assert type(namespace["Layer"]._deserialize(data, [])) is namespace["Leaf"]
    assert type(namespace["Layer"]._deserialize({"kind": "dog"}, [])) is namespace["Layer"]
    assert type(namespace["Root"]._deserialize({"kind": "dog"}, [])) is namespace["Sibling"]


def test_union_variant_with_diamond_inheritance_has_unique_constructor_parameters(code_model, env):
    def model(name, properties, parents=()):
        return {
            "type": "model",
            "base": "dpg",
            "name": name,
            "snakeCaseName": name.lower(),
            "properties": [
                {
                    "wireName": prop,
                    "clientName": prop,
                    "optional": False,
                    "type": {"type": "string"},
                }
                for prop in properties
            ],
            "parents": list(parents),
        }

    base = model("Base", ["name"])
    root = model("UnionRoot", ["name"])
    variant = model("Variant", ["value"], [base])
    isolated_data = model("Isolated", [], [root, variant])
    root["discriminatedSubtypes"] = {"variant": isolated_data}
    variant["properties"].append({"wireName": "friend", "clientName": "friend", "optional": True, "type": root})
    isolated_data["properties"] = list(variant["properties"])
    build_type(variant, code_model)
    isolated = build_type(isolated_data, code_model)
    source = DpgModelSerializer(code_model, env, models=[isolated]).serialize()

    ast.parse(source)
    assert [prop.client_name for prop in isolated.properties].count("name") == 1
    assert {prop.client_name for prop in isolated.properties} == {"name", "value", "friend"}


def test_union_variant_typeddict_flattens_inherited_discriminator_override(code_model, env):
    base = {
        "type": "model",
        "base": "dpg",
        "name": "Mammal",
        "snakeCaseName": "mammal",
        "usage": 2,
        "properties": [
            {"wireName": "kind", "clientName": "kind", "optional": False, "type": {"type": "string"}},
            {"wireName": "name", "clientName": "name", "optional": False, "type": {"type": "string"}},
        ],
    }
    cat = {
        "type": "model",
        "base": "dpg",
        "name": "Cat",
        "snakeCaseName": "cat",
        "usage": 2,
        "isDiscriminatedUnionVariant": True,
        "parents": [base],
        "properties": [
            {
                "wireName": "kind",
                "clientName": "kind",
                "optional": False,
                "isDiscriminator": True,
                "type": {"type": "constant", "value": "cat", "valueType": {"type": "string"}},
            },
            {"wireName": "meow", "clientName": "meow", "optional": False, "type": {"type": "boolean"}},
        ],
    }
    parent, variant = (build_type(model, code_model) for model in (base, cat))
    serializer = TypesSerializer(code_model, env, models=[parent, variant])
    output = serializer.serialize()

    assert "class Cat(TypedDict, total=False):" in output
    assert 'kind: Required[Literal["cat"]]' in output
    assert "name: Required[str]" in output
    assert "meow: Required[bool]" in output


def test_transitive_discriminator_registration_ignores_non_union_models(code_model, env):
    def model(name):
        return build_type(
            {"type": "model", "base": "dpg", "name": name, "snakeCaseName": name.lower(), "properties": []},
            code_model,
        )

    root, middle, leaf = (model(name) for name in ("Root", "Middle", "Leaf"))
    middle.parents = [root]
    leaf.parents = [middle]
    root.discriminated_subtypes = {"leaf": leaf}

    serializer = DpgModelSerializer(code_model, env, models=[leaf])
    assert serializer.transitive_discriminator_registrations(leaf) == []


def test_discriminated_union_loads_cross_namespace_variants_for_dispatch(code_model, env, tmp_path, monkeypatch):
    package = "union_cross_namespace_runtime"
    code_model.namespace = package
    code_model.has_subnamespace = True
    base_namespace = f"{package}.animals"
    variant_namespace = f"{package}.kinds"

    def model(name, namespace, tag=None):
        return build_type(
            {
                "type": "model",
                "base": "dpg",
                "name": name,
                "snakeCaseName": name.lower(),
                "clientNamespace": namespace,
                "discriminatorValue": tag,
                "isDiscriminatedUnionBase": tag is None,
                "properties": [
                    {
                        "wireName": "kind",
                        "clientName": "kind",
                        "optional": False,
                        "isDiscriminator": True,
                        "isPolymorphic": tag is None,
                        "type": {"type": "constant", "value": tag, "valueType": {"type": "string"}},
                    }
                ],
            },
            code_model,
        )

    base = model("PetBase", base_namespace)
    cat = model("Cat", variant_namespace, "cat")
    base.discriminated_subtypes = {"cat": cat}
    cat.parents = [base]

    root = tmp_path / package
    for directory in (
        root,
        root / "_utils",
        root / "animals",
        root / "animals" / "models",
        root / "kinds",
        root / "kinds" / "models",
    ):
        directory.mkdir(exist_ok=True)
        (directory / "__init__.py").write_text("", encoding="utf-8")
    (root / "_utils" / "model_base.py").write_text(
        env.get_template("model_base.py.jinja2").render(code_model=code_model), encoding="utf-8"
    )
    for namespace, item, folder in (
        (base_namespace, base, root / "animals" / "models"),
        (variant_namespace, cat, root / "kinds" / "models"),
    ):
        (folder / "_models.py").write_text(
            DpgModelSerializer(code_model, env, models=[item], client_namespace=namespace).serialize(),
            encoding="utf-8",
        )
        (folder / "__init__.py").write_text(f"from ._models import {item.name}\n", encoding="utf-8")
    monkeypatch.syspath_prepend(str(tmp_path))

    base_module = importlib.import_module(f"{base_namespace}.models")
    runtime = importlib.import_module(f"{package}._utils.model_base")
    assert f"{variant_namespace}.models" not in sys.modules
    result = runtime._deserialize(base_module.PetBase, {"kind": "cat"})
    assert result.__class__.__name__ == "Cat"
    assert type(runtime._deserialize(base_module.PetBase, {"kind": "unknown"})) is base_module.PetBase


@pytest.mark.parametrize("variant_first", [False, True])
def test_discriminated_union_cross_namespace_types_are_importable(tmp_path, monkeypatch, variant_first):
    """A union base can reference input variants in a different client namespace."""
    code_model = CodeModel(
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
        options={
            "show-send-request": True,
            "builders-visibility": "public",
            "show-operations": True,
            "models-mode": "dpg",
            "flavor": "unbranded",
            "client-side-validation": False,
            "keep-setup-py": False,
            "basic-setup-py": False,
            "no-namespace-folders": False,
            "generation-subdir": None,
        },
    )
    code_model.namespace = f"union_namespace_test_{variant_first}"
    code_model.has_subnamespace = True
    base_namespace = f"{code_model.namespace}.animals"
    variant_namespace = f"{code_model.namespace}.kinds"
    common = _make_model(code_model, "Common", 2)
    common.client_namespace = base_namespace
    cat = _make_model(code_model, "Cat", 2)
    dog = _make_model(code_model, "Dog", 2)
    for model in (cat, dog):
        model.client_namespace = variant_namespace
        model.yaml_data["isDiscriminatedUnionVariant"] = True
    base = _make_discriminated_base(code_model, "PetBase", 2, [cat, dog], model_cls=TypedDictModelType)
    base.client_namespace = base_namespace
    base.yaml_data["isDiscriminatedUnionBase"] = True
    base.parents = [common]
    cat.parents = [base, common]
    dog.parents = [base]

    env = Environment(loader=PackageLoader("pygen.codegen", "templates"), trim_blocks=True, lstrip_blocks=True)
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
    code_model = CodeModel(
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
        options={
            "show-send-request": True,
            "builders-visibility": "public",
            "show-operations": True,
            "models-mode": "dpg",
            "flavor": "unbranded",
            "client-side-validation": False,
            "keep-setup-py": False,
            "basic-setup-py": False,
            "no-namespace-folders": False,
            "generation-subdir": None,
        },
    )
    variant = _make_model(code_model, "Cat", 4)
    variant.yaml_data["isDiscriminatedUnionVariant"] = True
    assert not variant.is_used_in_operations_via_types

    variant.usage = 2
    code_model.options["generate-typeddict"] = False
    assert not variant.is_used_in_operations_via_types
