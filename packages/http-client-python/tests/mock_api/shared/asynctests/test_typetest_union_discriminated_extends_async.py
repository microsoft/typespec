# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
from typing import get_args, get_type_hints

import pytest
import pytest_asyncio
from type.union.discriminated.extends.aio import ExtendsClient
from type.union.discriminated.extends.customdiscriminator import models as custom_models
from type.union.discriminated.extends.enumdiscriminator import models as enum_models
from type.union.discriminated.extends.explicitdiscriminator import models as explicit_models
from type.union.discriminated.extends.injecteddiscriminator import models as injected_models
from type.union.discriminated.extends.recursive import models as recursive_models

CASES = [
    pytest.param("explicit_discriminator", explicit_models, "kind", "cat", "dog", id="explicit"),
    pytest.param("injected_discriminator", injected_models, "kind", "cat", "dog", id="injected"),
    pytest.param("custom_discriminator", custom_models, "pet_type", "feline", "canine", id="custom"),
    pytest.param(
        "enum_discriminator", enum_models, "kind", enum_models.PetKind.CAT, enum_models.PetKind.DOG, id="enum"
    ),
]


@pytest_asyncio.fixture
async def client():
    async with ExtendsClient() as client:
        yield client


def pet(models, variant):
    if variant == "cat":
        return models.Cat(name="Whiskers", meow=True)
    return models.Dog(name="Rex", bark=False)


def recursive_pet():
    return recursive_models.Cat(
        name="Whiskers",
        meow=True,
        friend=recursive_models.Dog(name="Rex", bark=False),
        friends=[recursive_models.Cat(name="Kitten", meow=False)],
        lookup={"best": recursive_models.Dog(name="Rex", bark=False)},
    )


@pytest.mark.asyncio
@pytest.mark.parametrize("group,models,discriminator,cat_tag,dog_tag", CASES)
@pytest.mark.parametrize("variant", ["cat", "dog"])
async def test_get_variant(client, group, models, discriminator, cat_tag, dog_tag, variant):
    operation = getattr(getattr(client, group).operations, f"get_{variant}")
    expected = pet(models, variant)

    assert get_type_hints(operation)["return"] is models.PetBase
    result = await operation()
    assert isinstance(result, type(expected))
    assert isinstance(result, models.PetBase)
    assert result == expected
    assert getattr(result, discriminator) == (cat_tag if variant == "cat" else dog_tag)
    if group == "explicit_discriminator" and variant == "cat":
        assert isinstance(result, explicit_models.Mammal)


@pytest.mark.asyncio
@pytest.mark.parametrize("group,models,discriminator,cat_tag,dog_tag", CASES)
@pytest.mark.parametrize("variant", ["cat", "dog"])
async def test_put_variant(client, group, models, discriminator, cat_tag, dog_tag, variant):
    operation = getattr(getattr(client, group).operations, f"put_{variant}")
    body = pet(models, variant)

    assert models.PetBase in get_args(get_type_hints(operation)["input"])
    assert getattr(body, discriminator) == (cat_tag if variant == "cat" else dog_tag)
    assert await operation(body) is None


@pytest.mark.asyncio
async def test_get_recursive(client):
    assert get_type_hints(client.recursive.get)["return"] is recursive_models.PetBase
    result = await client.recursive.get()
    assert isinstance(result, recursive_models.Cat)
    assert isinstance(result.friend, recursive_models.Dog)
    assert isinstance(result.friends[0], recursive_models.Cat)
    assert isinstance(result.lookup["best"], recursive_models.Dog)
    assert result == recursive_pet()


@pytest.mark.asyncio
async def test_put_recursive(client):
    assert recursive_models.PetBase in get_args(get_type_hints(client.recursive.put)["input"])
    assert await client.recursive.put(recursive_pet()) is None
