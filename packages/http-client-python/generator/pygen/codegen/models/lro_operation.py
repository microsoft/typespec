# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
from typing import Any, Optional, TYPE_CHECKING, TypeVar, Union
from .imports import FileImport
from .operation import OperationBase, Operation
from .response import LROPagingResponse, LROResponse, Response
from .imports import ImportType, TypingSection
from .request_builder import RequestBuilder
from .parameter_list import ParameterList
from .model_type import ModelType
from .property import Property

if TYPE_CHECKING:
    from .code_model import CodeModel
    from .client import Client
    from . import OperationType

LROResponseType = TypeVar("LROResponseType", bound=Union[LROResponse, LROPagingResponse])


class LROOperationBase(OperationBase[LROResponseType]):
    def __init__(
        self,
        yaml_data: dict[str, Any],
        code_model: "CodeModel",
        client: "Client",
        name: str,
        request_builder: RequestBuilder,
        parameters: ParameterList,
        responses: list[LROResponseType],
        exceptions: list[Response],
        *,
        overloads: Optional[list[Operation]] = None,
    ) -> None:
        super().__init__(
            code_model=code_model,
            client=client,
            yaml_data=yaml_data,
            name=name,
            request_builder=request_builder,
            parameters=parameters,
            responses=responses,
            exceptions=exceptions,
            overloads=overloads,
        )
        if not self.name.lstrip("_").startswith("begin"):
            self.name = ("_begin" if self.internal else "begin_") + self.name
        self.lro_options: dict[str, Any] = self.yaml_data.get("lroOptions", {})
        self.lro_metadata: dict[str, Any] = self.yaml_data.get("lroMetadata") or {}
        self.operation_id_property: Optional[str] = self.lro_metadata.get("operationIdProperty")
        self.status_monitor_type = (
            code_model.lookup_type(id(monitor)) if (monitor := self.lro_metadata.get("responseModel")) else None
        )
        self.status_metadata: list[tuple[str, list[str]]] = []
        self.operation_id_path: Optional[list[str]] = None
        # Wire paths into the raw monitor JSON, used to tell an omitted value from a model default.
        self.status_wire_paths: list[tuple[str, list[str]]] = []
        self.operation_id_wire_path: Optional[list[str]] = None
        if self.lro_metadata:
            for selection in self.lro_metadata.get("statusMetadata") or []:
                properties = self._metadata_properties(selection["propertySegments"])
                self.status_metadata.append((properties[-1].client_name, self._metadata_path(properties)))
                self.status_wire_paths.append((properties[-1].client_name, list(selection["propertySegments"])))
            if self.lro_metadata.get("operationIdPath"):
                self.operation_id_path = self._metadata_path(
                    self._metadata_properties(self.lro_metadata["operationIdPath"])
                )
                self.operation_id_wire_path = list(self.lro_metadata["operationIdPath"])
        self._initial_operation: Optional["OperationType"] = None

    def set_metadata_poller_name(self, name: str, *, exported: bool = True) -> None:
        for response in self.responses:
            response.metadata_poller_name = name
            response.metadata_poller_exported = exported
        for overload in self.overloads:
            if isinstance(overload, LROOperationBase):
                overload.set_metadata_poller_name(name, exported=exported)

    def _metadata_properties(self, wire_path: list[str]) -> list[Property]:
        model = self.status_monitor_type
        properties = []
        for wire_name in wire_path:
            if not isinstance(model, ModelType):
                raise ValueError(f"Status-monitor metadata path {wire_path!r} does not refer to a model property")
            prop = next((p for p in model.properties if p.wire_name == wire_name), None)
            if prop is None:
                raise ValueError(f"Status-monitor metadata property {wire_name!r} was not found on {model.name}")
            properties.append(prop)
            model = prop.type
        return properties

    @property
    def metadata_uses_models(self) -> bool:
        return self.code_model.options["models-mode"] in ("dpg", "msrest") and not (
            self.code_model.generate_typeddict_only
        )

    def _metadata_path(self, properties: list[Property]) -> list[str]:
        use_models = self.metadata_uses_models
        return [prop.client_name if use_models else prop.wire_name for prop in properties]

    @property
    def initial_operation(self) -> "OperationType":
        if not self._initial_operation:
            raise ValueError("You need to first call client.link_lro_initial_operations before accessing")
        return self._initial_operation

    @initial_operation.setter
    def initial_operation(self, val: "OperationType") -> None:
        self._initial_operation = val

    @property
    def operation_type(self) -> str:
        return "lro"

    @property
    def has_optional_return_type(self) -> bool:
        return False

    @property
    def lro_response(self) -> Optional[LROResponseType]:
        responses_with_bodies = [r for r in self.responses if r.type]
        num_response_schemas = {id(r.type.yaml_data) for r in responses_with_bodies if r.type}
        response = None
        if len(num_response_schemas) > 1:
            # choose the response that has a status code of 200
            try:
                response = next(r for r in responses_with_bodies if 200 in r.status_codes)
            except StopIteration as exc:
                raise ValueError(
                    "Your swagger is invalid because you have multiple response schemas for LRO"
                    + f" method {self.name} and none of them have a 200 status code."
                ) from exc

        elif num_response_schemas:
            response = responses_with_bodies[0]
        return response

    def response_type_annotation(self, **kwargs) -> str:
        lro_response = self.lro_response or next(iter(self.responses), None)
        if lro_response:
            return lro_response.type_annotation(**kwargs)
        return "None"

    def cls_type_annotation(self, *, async_mode: bool, **kwargs: Any) -> str:
        """We don't want the poller to show up in ClsType, so we call super() on response type annotation"""
        return f"ClsType[{Response.type_annotation(self.responses[0], async_mode=async_mode, **kwargs)}]"

    def get_poller_with_response_type(self, async_mode: bool) -> str:
        return self.response_type_annotation(async_mode=async_mode)

    def get_poller(self, async_mode: bool) -> str:
        return self.responses[0].get_poller(async_mode)

    def get_polling_method(self, async_mode: bool) -> str:
        return self.responses[0].get_polling_method(async_mode)

    def get_base_polling_method(self, async_mode: bool) -> str:
        return self.responses[0].get_base_polling_method(async_mode)

    def get_base_polling_method_path(self, async_mode: bool) -> str:
        return self.responses[0].get_base_polling_method_path(async_mode)

    def get_no_polling_method(self, async_mode: bool) -> str:
        return self.responses[0].get_no_polling_method(async_mode)

    def imports(self, async_mode: bool, **kwargs: Any) -> FileImport:
        file_import = super().imports(async_mode, **kwargs)
        if self.abstract:
            return file_import
        if async_mode and self.code_model.options["tracing"] and self.want_tracing:
            file_import.add_submodule_import(
                "azure.core.tracing.decorator_async",
                "distributed_trace_async",
                ImportType.SDKCORE,
            )
        if (
            self.code_model.options["models-mode"] == "dpg"
            and self.lro_response
            and self.lro_response.type
            and self.lro_response.type.type == "model"
        ):
            # used in the case if initial operation returns none
            # but final call returns a model
            serialize_namespace = kwargs.get("serialize_namespace", self.code_model.namespace)
            file_import.add_submodule_import(
                self.code_model.get_relative_import_path(serialize_namespace, module_name="_utils.model_base"),
                "_deserialize",
                ImportType.LOCAL,
            )
        file_import.add_submodule_import("typing", "Union", ImportType.STDLIB, TypingSection.REGULAR)
        file_import.add_submodule_import("typing", "cast", ImportType.STDLIB)
        if self.lro_metadata:
            serialize_namespace = kwargs.get("serialize_namespace", self.code_model.namespace)
            file_import.add_submodule_import(
                self.code_model.get_relative_import_path(serialize_namespace, module_name="_polling"),
                "_LroMetadata",
                ImportType.LOCAL,
            )
            if (
                (self.status_metadata or self.operation_id_path)
                and self.code_model.options["models-mode"] == "msrest"
                and self.status_monitor_type
            ):
                file_import.merge(self.status_monitor_type.imports(**kwargs))
            if (
                (self.status_metadata or self.operation_id_path)
                and self.code_model.options["models-mode"] == "dpg"
                and not self.code_model.generate_typeddict_only
            ):
                if self.status_monitor_type:
                    file_import.merge(self.status_monitor_type.imports(**kwargs))
                file_import.add_submodule_import(
                    self.code_model.get_relative_import_path(serialize_namespace, module_name="_utils.model_base"),
                    "_deserialize",
                    ImportType.LOCAL,
                )
        return file_import


class LROOperation(LROOperationBase[LROResponse]): ...
