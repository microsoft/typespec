# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
import builtins
import logging
from pathlib import Path
from typing import Any, Union, Literal, Optional, cast

from .base import BaseType
from .enum_type import EnumType
from .model_type import ModelType, UsageFlags
from .combined_type import CombinedType
from .primitive_types import ExternalType
from .client import Client
from .request_builder import RequestBuilder, OverloadedRequestBuilder
from .operation_group import OperationGroup
from .lro_operation import LROOperationBase
from .response import LROResponse
from .utils import NamespaceType
from .._utils import DEFAULT_HEADER_TEXT, DEFAULT_LICENSE_DESCRIPTION
from ... import OptionsDict
from ...utils import is_typeddict_only

_LOGGER = logging.getLogger(__name__)

# Module-level names in the generated `_polling.py`. A poller class with one of these names would
# shadow them (for example `T` or `AsyncLROPoller`) and break the module.
_POLLING_MODULE_NAMES = frozenset(
    {
        "logging",
        "re",
        "Any",
        "Callable",
        "Mapping",
        "Optional",
        "TypeVar",
        "unquote",
        "urlsplit",
        "Self",
        "LROPoller",
        "AsyncLROPoller",
        "LROBasePolling",
        "AsyncLROBasePolling",
        "ARMPolling",
        "AsyncARMPolling",
        "T",
        "_MISSING",
        "_LOGGER",
        "_read_property",
        "_LroMetadata",
        "_MetadataPolling",
        "_AsyncMetadataPolling",
        "_MetadataLROPoller",
        "_AsyncMetadataLROPoller",
    }
) | frozenset(dir(builtins))


def _is_legacy(options) -> bool:
    return not (options.get("version-tolerant") or options.get("low-level-client"))


def get_all_operation_groups_recursively(clients: list[Client]) -> list[OperationGroup]:
    operation_groups = []
    queue = []
    for client in clients:
        queue.extend(client.operation_groups)
    while queue:
        operation_groups.append(queue.pop(0))
        if operation_groups[-1].operation_groups:
            queue.extend(operation_groups[-1].operation_groups)
    return operation_groups


class ClientNamespaceType:
    def __init__(
        self,
        clients: Optional[list[Client]] = None,
        models: Optional[list[ModelType]] = None,
        enums: Optional[list[EnumType]] = None,
        operation_groups: Optional[list[OperationGroup]] = None,
    ):
        self.clients = clients or []
        self.models = models or []
        self.enums = enums or []
        self.operation_groups = operation_groups or []


class CodeModel:  # pylint: disable=too-many-public-methods, disable=too-many-instance-attributes
    """Top level code model

    :param options: Options of the code model. I.e., whether this is for management generation
    :type options: dict[str, bool]
    :param str module_name: The module name for the client. Is in snake case.
    :param str class_name: The class name for the client. Is in pascal case.
    :param str description: The description of the client
    :param str namespace: The namespace of our module
    :param schemas: The list of schemas we are going to serialize in the models files. Maps their yaml
     id to our created ModelType.
    :type schemas: dict[int, ~autorest.models.ModelType]
    :param sorted_schemas: Our schemas in order by inheritance and alphabet
    :type sorted_schemas: list[~autorest.models.ModelType]
    :param enums: The enums, if any, we are going to serialize. Maps their yaml id to our created EnumType.
    :type enums: Dict[int, ~autorest.models.EnumType]
    :param primitives: List of schemas we've created that are not EnumSchemas or ObjectSchemas. Maps their
     yaml id to our created schemas.
    :type primitives: Dict[int, ~autorest.models.BaseType]
    :param package_dependency: All the dependencies needed in setup.py
    :type package_dependency: Dict[str, str]
    """

    def __init__(
        self,
        yaml_data: dict[str, Any],
        options: OptionsDict,
    ) -> None:
        self.yaml_data = yaml_data
        self.options = options
        self.namespace = self.yaml_data["namespace"]
        self.types_map: dict[int, BaseType] = {}  # map yaml id to schema
        self._model_types: list[ModelType] = []
        from . import build_type

        for type_yaml in yaml_data.get("types", []):
            build_type(yaml_data=type_yaml, code_model=self)
        self.clients: list[Client] = [
            Client.from_yaml(client_yaml_data, self) for client_yaml_data in yaml_data["clients"]
        ]
        self._metadata_poller_operation_id_properties: dict[str, Optional[str]] = {}
        self._metadata_poller_exported: dict[str, bool] = {}
        self._metadata_poller_names = self._assign_metadata_poller_names()
        if (self.options["models-mode"] or self.generate_typeddict_only) and self.model_types:
            self.sort_model_types()
        self.named_unions: list[CombinedType] = [
            t for t in self.types_map.values() if isinstance(t, CombinedType) and t.name
        ]
        self.cross_language_package_id = self.yaml_data.get("crossLanguagePackageId")
        self.cross_language_version = self.yaml_data.get("crossLanguageVersion")
        self.for_test: bool = False
        # key is typespec namespace, value is models/clients/opeartion_groups/enums cache in the namespace
        self._client_namespace_types: dict[str, ClientNamespaceType] = {}
        self.has_subnamespace = False
        self._operations_folder_name: dict[str, str] = {}
        self._relative_import_path: dict[str, str] = {}
        self.metadata: dict[str, Any] = yaml_data.get("metadata", {})
        self.has_external_type = any(isinstance(t, ExternalType) for t in self.types_map.values())

    @staticmethod
    def get_imported_namespace_for_client(imported_namespace: str, async_mode: bool = False) -> str:
        return imported_namespace + (".aio" if async_mode else "")

    @staticmethod
    def get_imported_namespace_for_model(imported_namespace: str) -> str:
        return imported_namespace + ".models"

    def get_imported_namespace_for_operation(self, imported_namespace: str, async_mode: bool = False) -> str:
        module_namespace = f".{self.operations_folder_name(imported_namespace)}"
        return self.get_imported_namespace_for_client(imported_namespace, async_mode) + module_namespace

    # | serialize_namespace  | imported_namespace   | relative_import_path |
    # |----------------------|----------------------|----------------------|
    # |azure.test.operations | azure.test.operations| .                    |
    # |azure.test.operations | azure.test           | ..                   |
    # |azure.test.operations | azure.test.subtest   | ..subtest            |
    # |azure.test.operations | azure                | ...                  |
    # |azure.test.aio.operations | azure.test       | ...                  |
    # |azure.test.subtest.aio.operations|azure.test | ....                 |
    # |azure.test            |azure.test.subtest    | .subtest             |
    def get_relative_import_path(
        self,
        serialize_namespace: str,
        imported_namespace: Optional[str] = None,
        module_name: Optional[str] = None,
    ) -> str:
        if imported_namespace is None:
            imported_namespace = self.namespace

        key = f"{serialize_namespace}-{imported_namespace}"
        if key not in self._relative_import_path:
            idx = 0
            serialize_namespace_split = serialize_namespace.split(".")
            imported_namespace_split = cast(str, imported_namespace).split(".")
            while idx < min(len(serialize_namespace_split), len(imported_namespace_split)):
                if serialize_namespace_split[idx] != imported_namespace_split[idx]:
                    break
                idx += 1
            self._relative_import_path[key] = "." * (len(serialize_namespace_split[idx:]) + 1) + ".".join(
                imported_namespace_split[idx:]
            )
        result = self._relative_import_path[key]
        if module_name is None:
            return result
        return f"{result}{module_name}" if result.endswith(".") else f"{result}.{module_name}"

    def _get_unique_import_alias(self, serialize_namespace: str, imported_namespace: str, module_name: str) -> str:
        if not self.has_subnamespace:
            return f"_{module_name}"
        relative_path = self.get_relative_import_path(
            serialize_namespace, self.get_imported_namespace_for_model(imported_namespace)
        )
        dot_num = max(relative_path.count(".") - 1, 0)
        path_parts = [p for p in relative_path.split(".") if p]
        # For "models", keep existing format: _<path_parts><dot_num> (e.g. _models1, _firstnamespace_models2)
        # For other modules like "types", prefix with module name: _types_<path_parts><dot_num>
        if module_name == "models":
            parts = [""] + (path_parts or [module_name])
        else:
            parts = [f"_{module_name}"] + (path_parts or [])
        return "_".join(parts) + (str(dot_num) if dot_num > 0 else "")

    def get_unique_models_alias(self, serialize_namespace: str, imported_namespace: str) -> str:
        return self._get_unique_import_alias(serialize_namespace, imported_namespace, "models")

    def get_unique_types_alias(self, serialize_namespace: str, imported_namespace: str) -> str:
        return self._get_unique_import_alias(serialize_namespace, imported_namespace, "types")

    @property
    def generate_typeddict_only(self) -> bool:
        """Whether this is TypedDict-only generation ('models-mode: none' + TypedDicts)."""
        return is_typeddict_only(self.options)

    @property
    def client_namespace_types(self) -> dict[str, ClientNamespaceType]:
        if not self._client_namespace_types:
            # calculate client namespace types for each kind of client namespace
            for client in self.clients:
                if client.client_namespace not in self._client_namespace_types:
                    self._client_namespace_types[client.client_namespace] = ClientNamespaceType()
                self._client_namespace_types[client.client_namespace].clients.append(client)
            for model in self.model_types:
                if model.client_namespace not in self._client_namespace_types:
                    self._client_namespace_types[model.client_namespace] = ClientNamespaceType()
                self._client_namespace_types[model.client_namespace].models.append(model)
            # TypedDict copies (base="typeddict") are excluded from model_types to keep
            # them out of _models.py, but they need to be in the namespace model list
            # so the TypesSerializer can render them in types.py.
            for t in self.types_map.values():
                if isinstance(t, ModelType) and t.base == "typeddict" and t.usage != UsageFlags.Default.value:
                    if t.client_namespace not in self._client_namespace_types:
                        self._client_namespace_types[t.client_namespace] = ClientNamespaceType()
                    self._client_namespace_types[t.client_namespace].models.append(t)
            for enum in self.enums:
                if enum.client_namespace not in self._client_namespace_types:
                    self._client_namespace_types[enum.client_namespace] = ClientNamespaceType()
                self._client_namespace_types[enum.client_namespace].enums.append(enum)
            for operation_group in get_all_operation_groups_recursively(self.clients):
                if operation_group.client_namespace not in self._client_namespace_types:
                    self._client_namespace_types[operation_group.client_namespace] = ClientNamespaceType()
                self._client_namespace_types[operation_group.client_namespace].operation_groups.append(operation_group)

            # here we can check and record whether there are multi kinds of client namespace
            if len(self._client_namespace_types.keys()) > 1:
                self.has_subnamespace = True

            # insert namespace to make sure it is continuous(e.g. ("", "azure", "azure.mgmt", "azure.mgmt.service"))
            # When there is nothing to generate (no clients, models or enums, e.g. a service without
            # operations), keep the map empty so the serializer writes no files instead of crashing.
            if self._client_namespace_types:
                longest_namespace = sorted(self._client_namespace_types.keys())[-1]
                namespace_parts = longest_namespace.split(".")
                for idx in range(len(namespace_parts) + 1):
                    namespace = ".".join(namespace_parts[:idx])
                    if namespace not in self._client_namespace_types:
                        self._client_namespace_types[namespace] = ClientNamespaceType()
        return self._client_namespace_types

    @property
    def has_form_data(self) -> bool:
        return any(og.has_form_data_body for client in self.clients for og in client.operation_groups)

    @property
    def has_etag(self) -> bool:
        return any(client.has_etag for client in self.clients)

    @staticmethod
    def clients_has_operations(clients: list[Client]) -> bool:
        return any(c for c in clients if c.has_operations)

    @property
    def has_operations(self) -> bool:
        return self.clients_has_operations(self.clients)

    @property
    def has_non_abstract_operations(self) -> bool:
        return any(c for c in self.clients if c.has_non_abstract_operations)

    def lookup_request_builder(self, request_builder_id: int) -> Union[RequestBuilder, OverloadedRequestBuilder]:
        """Find the request builder based off of id"""
        for client in self.clients:
            try:
                return client.lookup_request_builder(request_builder_id)
            except KeyError:
                pass
        raise KeyError(f"No request builder with id {request_builder_id} found.")

    @property
    def is_azure_flavor(self) -> bool:
        return self.options["flavor"] == "azure"

    @property
    def rest_layer_name(self) -> str:
        """If we have a separate rest layer, what is its name?"""
        return "rest" if self.options["builders-visibility"] == "public" else "_rest"

    @property
    def client_filename(self) -> str:
        return self.clients[0].filename

    def get_clients(self, client_namespace: str) -> list[Client]:
        """Get all clients in specific namespace"""
        return self.client_namespace_types.get(client_namespace, ClientNamespaceType()).clients

    def is_top_namespace(self, client_namespace: str) -> bool:
        """Whether the namespace is the top namespace. For example, a package named 'azure-mgmt-service',
        'azure.mgmt.service' is the top namespace.
        """
        return client_namespace == self.namespace

    def need_utils_folder(self, async_mode: bool, client_namespace: str) -> bool:
        return (
            self.need_utils_utils(async_mode, client_namespace)
            or self.need_utils_serialization
            or self.options["models-mode"] == "dpg"
            or self.has_structured_stream
        )

    @property
    def need_utils_serialization(self) -> bool:
        return not self.options["client-side-validation"]

    @property
    def has_structured_stream(self) -> bool:
        return any(
            op.has_structured_stream_response
            for client in self.clients
            for og in client.operation_groups
            for op in og.operations
        )

    def _assign_metadata_poller_names(self) -> list[str]:
        # Both variants are defined in the same module and exported next to the SDK's clients.
        used_names = set(_POLLING_MODULE_NAMES)
        used_names.add("models")
        used_names.update(client.name for client in self.clients if client.client_namespace == self.namespace)
        assigned: dict[tuple[str, Optional[str]], str] = {}
        operation_names: list[tuple[LROOperationBase, str]] = []
        names = []
        for client in self.clients:
            for operation in client.lro_operations:
                if not isinstance(operation, LROOperationBase) or not operation.lro_metadata or operation.abstract:
                    continue
                configured = operation.lro_metadata.get("pollerName")
                requested = configured or "MetadataLROPoller"
                key = (requested, operation.operation_id_property)
                if key not in assigned:
                    stem = requested.removesuffix("LROPoller")
                    suffix = requested[len(stem) :]
                    name = requested
                    index = 2
                    while name in used_names or LROResponse.metadata_poller_class_name(name, True) in used_names:
                        name = f"{stem}{index}{suffix}"
                        index += 1
                    if configured and name != requested:
                        _LOGGER.warning(
                            "LRO poller name %r for operation %r is already used by another export or by a "
                            "poller with a different lroOperationIdProperty; generating %r instead.",
                            requested,
                            operation.name,
                            name,
                        )
                    used_names.update((name, LROResponse.metadata_poller_class_name(name, True)))
                    assigned[key] = name
                    names.append(name)
                    self._metadata_poller_operation_id_properties[name] = operation.operation_id_property
                    self._metadata_poller_exported[name] = False
                if not operation.internal:
                    # Only export pollers that a public operation returns.
                    self._metadata_poller_exported[assigned[key]] = True
                has_operation_id = operation.operation_id_path or operation.lro_metadata.get("operationIdUri")
                if has_operation_id and "operation_id" in dict(operation.status_metadata):
                    _LOGGER.warning(
                        "Selected status property 'operation_id' on operation %r is replaced by the operation ID "
                        "in the poller's details. Rename it with @clientName to keep both.",
                        operation.name,
                    )
                operation_names.append((operation, assigned[key]))
        for operation, name in operation_names:
            operation.set_metadata_poller_name(name, exported=self._metadata_poller_exported[name])
        return names

    def get_metadata_poller_names(self, async_mode: bool, *, public_only: bool = False) -> list[str]:
        return [
            LROResponse.metadata_poller_class_name(name, async_mode)
            for name in self._metadata_poller_names
            if not public_only or self._metadata_poller_exported[name]
        ]

    def get_metadata_pollers(self, async_mode: bool) -> list[dict[str, Optional[str]]]:
        return [
            {
                "name": LROResponse.metadata_poller_class_name(name, async_mode),
                "operation_id_property": self._metadata_poller_operation_id_properties[name],
            }
            for name in self._metadata_poller_names
        ]

    def need_utils_utils(self, async_mode: bool, client_namespace: str) -> bool:
        return (
            self.need_utils_form_data(async_mode, client_namespace)
            or self.need_utils_etag(client_namespace)
            or self.need_utils_abstract(client_namespace)
            or self.need_utils_mixin
        )

    def need_utils_form_data(self, async_mode: bool, client_namespace: str) -> bool:
        return (
            (not async_mode)
            and self.is_top_namespace(client_namespace)
            and self.has_form_data
            and self.options["models-mode"] == "dpg"
        )

    def need_utils_etag(self, client_namespace: str) -> bool:
        return self.is_top_namespace(client_namespace) and self.has_etag

    def need_utils_abstract(self, client_namespace: str) -> bool:
        return self.is_top_namespace(client_namespace) and self.has_abstract_operations

    @property
    def need_utils_mixin(self) -> bool:
        return any(c_n for c_n in self.client_namespace_types if self.has_mixin(c_n))

    def has_mixin(self, client_namespace: str) -> bool:
        return any(c for c in self.get_clients(client_namespace) if c.has_mixin)

    @property
    def has_abstract_operations(self) -> bool:
        return any(c for c in self.clients if c.has_abstract_operations)

    def operations_folder_name(self, client_namespace: str) -> str:
        """Get the name of the operations folder that holds operations."""
        if client_namespace not in self._operations_folder_name:
            name = "operations"
            operation_groups = self.client_namespace_types.get(client_namespace, ClientNamespaceType()).operation_groups
            if self.options["version-tolerant"] and all(og.is_mixin for og in operation_groups):
                name = f"_{name}"
            self._operations_folder_name[client_namespace] = name
        return self._operations_folder_name[client_namespace]

    def get_serialize_namespace(
        self,
        client_namespace: str,
        async_mode: bool = False,
        client_namespace_type: NamespaceType = NamespaceType.CLIENT,
    ) -> str:
        """calculate the namespace for serialization from client namespace"""
        if client_namespace_type == NamespaceType.CLIENT:
            return client_namespace + (".aio" if async_mode else "")
        if client_namespace_type == NamespaceType.MODEL:
            return client_namespace + ".models"

        operations_folder_name = self.operations_folder_name(client_namespace)
        return client_namespace + (".aio." if async_mode else ".") + operations_folder_name

    @property
    def description(self) -> str:
        return self.clients[0].description

    def lookup_type(self, schema_id: int) -> BaseType:
        """Looks to see if the schema has already been created.

        :param int schema_id: The yaml id of the schema
        :return: If created, we return the created schema, otherwise, we throw.
        :rtype: ~autorest.models.BaseType
        :raises KeyError: if schema is not found
        """
        try:
            return next(type for id, type in self.types_map.items() if id == schema_id)
        except StopIteration as exc:
            raise KeyError(f"Couldn't find schema with id {schema_id}") from exc

    @property
    def model_types(self) -> list[ModelType]:
        """All of the model types in this class"""
        if not self._model_types:
            self._model_types = [
                t
                for t in self.types_map.values()
                if isinstance(t, ModelType) and t.usage != UsageFlags.Default.value and t.base != "typeddict"
            ]
        return self._model_types

    @model_types.setter
    def model_types(self, val: list[ModelType]) -> None:
        self._model_types = val

    @staticmethod
    def get_public_model_types(models: list[ModelType]) -> list[ModelType]:
        return [m for m in models if not m.internal and not m.base == "json" and not m.is_typed_dict_only]

    @property
    def public_model_types(self) -> list[ModelType]:
        return self.get_public_model_types(self.model_types)

    @property
    def enums(self) -> list[EnumType]:
        """All of the enums"""
        return [t for t in self.types_map.values() if isinstance(t, EnumType)]

    @property
    def core_library(self) -> Literal["azure.core", "corehttp"]:
        return "azure.core" if self.is_azure_flavor else "corehttp"

    def _sort_model_types_helper(
        self,
        current: ModelType,
        seen_schema_keys: set[tuple[str, str]],
        seen_schema_yaml_ids: set[int],
    ):
        if current.id in seen_schema_yaml_ids:
            return []
        current_schema_key = (current.client_namespace, current.name)
        if current_schema_key in seen_schema_keys:
            raise ValueError(
                f"We have already generated a schema with name {current.name} "
                f"in namespace {current.client_namespace}"
            )
        ancestors = [current]
        if current.parents:
            for parent in current.parents:
                if parent.id in seen_schema_yaml_ids:
                    continue
                seen_schema_keys.add(current_schema_key)
                seen_schema_yaml_ids.add(current.id)
                ancestors = self._sort_model_types_helper(parent, seen_schema_keys, seen_schema_yaml_ids) + ancestors
        seen_schema_keys.add(current_schema_key)
        seen_schema_yaml_ids.add(current.id)
        return ancestors

    def sort_model_types(self) -> None:
        """Sorts the final object schemas by inheritance and by alphabetical order.

        :return: None
        :rtype: None
        """
        seen_schema_keys: set[tuple[str, str]] = set()
        seen_schema_yaml_ids: set[int] = set()
        sorted_object_schemas: list[ModelType] = []
        for schema in sorted(self.model_types, key=lambda x: x.name.lower()):
            sorted_object_schemas.extend(self._sort_model_types_helper(schema, seen_schema_keys, seen_schema_yaml_ids))
        self.model_types = sorted_object_schemas

    @property
    def models_filename(self) -> str:
        """Get the names of the model file(s)"""
        if self.is_legacy:
            return "_models_py3"
        return "_models"

    @property
    def enums_filename(self) -> str:
        """The name of the enums file"""
        if self.is_legacy:
            return f"_{self.clients[0].legacy_filename}_enums"
        return "_enums"

    @property
    def is_legacy(self) -> bool:
        return _is_legacy(self.options)

    @staticmethod
    def has_non_json_models(models: list[ModelType]) -> bool:
        return any(m for m in models if m.base != "json")

    @property
    def is_tsp(self) -> bool:
        return self.options.get("tsp_file") is not None

    @property
    def license_header(self) -> str:
        if self.yaml_data.get("licenseInfo") or not self.is_azure_flavor:
            # typespec unbranded case and azure case with custom license
            license_header = self.yaml_data.get("licenseInfo", {}).get("header", "")
        else:
            # typespec azure case without custom license and swagger case
            license_header = self.options.get("header-text") or DEFAULT_HEADER_TEXT
        if license_header:
            license_header = license_header.replace("\n", "\n# ")
            license_header = (
                "# --------------------------------------------------------------------------\n# " + license_header
            )
            license_header += "\n# --------------------------------------------------------------------------"
        return license_header

    @property
    def license_description(self) -> str:
        if self.yaml_data.get("licenseInfo") or not self.is_azure_flavor:
            # typespec unbranded case and azure case with custom license
            return self.yaml_data.get("licenseInfo", {}).get("description", "")
        # typespec azure case without custom license and swagger case
        return DEFAULT_LICENSE_DESCRIPTION

    @property
    def company_name(self) -> str:
        if self.yaml_data.get("licenseInfo") or not self.is_azure_flavor:
            # typespec unbranded case and azure case with custom license
            return self.yaml_data.get("licenseInfo", {}).get("company", "")
        # typespec azure case without custom license and swagger case
        return "Microsoft Corporation"

    def get_root_dir(self) -> Path:
        if self.options["no-namespace-folders"]:
            # when output folder contains parts different from the namespace, we fall back to current folder directly.
            return Path(".")
        return Path(*self.namespace.split("."))

    def get_generation_dir(self, namespace: str) -> Path:
        """The directory to generate the code in.

        If 'generation-subdir' is specified, it will be used as a subdirectory.
        """
        root_dir = self.get_root_dir()
        retval = self._get_relative_generation_dir(root_dir, namespace)
        return retval

    def _get_relative_generation_dir(self, root_dir: Path, namespace: str) -> Path:
        if self.options["no-namespace-folders"]:
            return Path(".")
        if self.options.get("generation-subdir"):
            # For the main namespace, return root_dir + generation-subdir
            if namespace in ("", self.namespace):
                return root_dir / self.options["generation-subdir"]

            # For subnamespaces, extract the subnamespace part and append it to generation-subdir
            if namespace.startswith(self.namespace + "."):
                subnamespace_parts = namespace[len(self.namespace) + 1 :].split(".")
                return root_dir / self.options["generation-subdir"] / Path(*subnamespace_parts)

        # No generation-subdir specified, use the namespace path directly
        return Path(*namespace.split("."))

    @property
    def has_operation_named_list(self) -> bool:
        return any(o.name.lower() == "list" for c in self.clients for og in c.operation_groups for o in og.operations)

    @property
    def has_property_named_list(self) -> bool:
        return any(p.client_name.lower() == "list" for m in self.model_types for p in m.properties)

    @property
    def has_padded_model_property(self) -> bool:
        for model_type in self.model_types:
            for prop in model_type.properties:
                if prop.original_tsp_name:
                    return True
        return False

    @property
    def external_types(self) -> list[ExternalType]:
        """All of the external types"""
        return [t for t in self.types_map.values() if isinstance(t, ExternalType)]
