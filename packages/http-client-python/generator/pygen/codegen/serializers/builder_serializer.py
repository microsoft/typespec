# pylint: disable=too-many-lines
# -------------------------------------------------------------------------
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License. See License.txt in the project root for
# license information.
# --------------------------------------------------------------------------
from abc import abstractmethod
from collections import defaultdict
from typing import Generic, Type, TypeVar, Union, Optional, cast

from ..models import (
    Operation,
    PagingOperation,
    CodeModel,
    LROOperation,
    LROPagingOperation,
    ModelType,
    DictionaryType,
    ListType,
    RequestBuilder,
    ParameterLocation,
    Response,
    BinaryType,
    BodyParameter,
    ParameterMethodLocation,
    OverloadedRequestBuilder,
    Property,
    RequestBuilderType,
    CombinedType,
    JSONModelType,
    DPGModelType,
    ParameterListType,
    ByteArraySchema,
)
from ..models.utils import NamespaceType, escape_sphinx_field_name, python_string_literal
from .parameter_serializer import ParameterSerializer, PopKwargType, check_body_optional
from ..models.parameter_list import ParameterType
from ..models.response import (
    DEFAULT_SSE_EVENT_TYPE,
    StreamingEvent,
    get_streaming_event_discriminator,
)
from . import utils
from ...utils import xml_serializable, json_serializable

T = TypeVar("T")
OrderedSet = dict[T, None]


def _sse_event_data_expression(payload_content_type: Optional[str]) -> str:
    """Return the generated expression that decodes an SSE event's UTF-8 data field."""
    media_type = payload_content_type.split(";", 1)[0].strip().lower() if payload_content_type else None
    is_json = media_type is None or media_type == "application/json" or media_type.endswith("+json")
    return "json.loads(_event.data)" if is_json else "_event.data"


def _sse_fallback_data_expression(events: list[StreamingEvent]) -> str:
    """Decode fallback events only when every candidate payload is JSON."""
    if not events:
        return "_event.data"
    expressions = {_sse_event_data_expression(event.payload_content_type) for event in events}
    return "json.loads(_event.data)" if expressions == {"json.loads(_event.data)"} else "_event.data"


BuilderType = TypeVar(
    "BuilderType",
    bound=Union[
        RequestBuilder,
        Operation,
        PagingOperation,
        LROOperation,
        LROPagingOperation,
        OverloadedRequestBuilder,
    ],
)
OperationType = TypeVar(
    "OperationType",
    bound=Union[Operation, PagingOperation, LROOperation, LROPagingOperation],
)


def _all_same(data: list[list[str]]) -> bool:
    return len(data) > 1 and all(sorted(data[0]) == sorted(data[i]) for i in range(1, len(data)))


def _xml_config(send_xml: bool, content_types: list[str]) -> str:
    if not (send_xml and "xml" in str(content_types)):
        return ""
    if len(content_types) == 1:
        return ", is_xml=True"
    return ", is_xml='xml' in str(content_type)"


def _escape_str(input_str: str) -> str:
    replace = input_str.replace("'", "\\'")
    return f'"{replace}"'


def _get_polymorphic_subtype_template(polymorphic_subtype: ModelType) -> list[str]:
    retval: list[str] = []
    retval.append("")
    discriminator_value = python_string_literal(polymorphic_subtype.discriminator_value)
    retval.append(f"# JSON input template for discriminator value {discriminator_value}:")
    subtype_template = utils.json_dumps_template(
        polymorphic_subtype.get_json_template_representation(),
    )

    def _get_polymorphic_parent(
        polymorphic_subtype: Optional[ModelType],
    ) -> Optional[ModelType]:
        if not polymorphic_subtype:
            return None
        try:
            return next(p for p in polymorphic_subtype.parents if p.discriminated_subtypes)
        except StopIteration:
            return None

    polymorphic_parent = _get_polymorphic_parent(polymorphic_subtype)
    while _get_polymorphic_parent(polymorphic_parent):
        polymorphic_parent = _get_polymorphic_parent(polymorphic_parent)
    retval.extend(f"{cast(ModelType, polymorphic_parent).snake_case_name} = {subtype_template}".splitlines())
    return retval


def _serialize_grouped_body(builder: BuilderType) -> list[str]:
    retval: list[str] = []
    for grouped_parameter in builder.parameters.grouped:
        retval.append(f"{grouped_parameter.client_name} = None")
    groupers = [p for p in builder.parameters if p.grouper]
    for grouper in groupers:
        retval.append(f"if {grouper.client_name} is not None:")
        # Keys in property_to_parameter_name are original client names (e.g. "from", "custom_header").
        # Attribute access needs the padded client_name from the model property (e.g. "from_property").
        # Build lookup from both wire_name and client_name to handle all cases.
        grouper_model = cast(ModelType, grouper.type)
        prop_name_to_client = {}
        for prop in grouper_model.properties:
            prop_name_to_client[prop.wire_name] = prop.client_name
            prop_name_to_client[prop.client_name] = prop.client_name
        retval.extend(
            [
                f"    {parameter} = {grouper.client_name}.{prop_name_to_client[prop_name]}"
                for prop_name, parameter in grouper.property_to_parameter_name.items()
            ]
        )
    return retval


def _serialize_flattened_body(body_parameter: BodyParameter) -> list[str]:
    retval: list[str] = []
    if not body_parameter.property_to_parameter_name:
        raise ValueError("This method can't be called if the operation doesn't need parameter flattening")

    parameter_string = ", ".join(
        f"{property_name}={parameter_name}"
        for property_name, parameter_name in body_parameter.property_to_parameter_name.items()
    )
    model_type = cast(ModelType, body_parameter.type)
    retval.append(f"{body_parameter.client_name} = _models.{model_type.name}({parameter_string})")
    return retval


def _serialize_json_model_body(body_parameter: BodyParameter, parameters: list[ParameterType]) -> list[str]:
    retval: list[str] = []
    if not body_parameter.property_to_parameter_name:
        raise ValueError("This method can't be called if the operation doesn't need parameter flattening")

    retval.append(f"if {body_parameter.client_name} is _Unset:")
    for p in parameters:
        if p.client_default_value is None and not p.optional and p.default_to_unset_sentinel:
            retval.append(f"    if {p.client_name} is _Unset:")
            retval.append(f"            raise TypeError('missing required argument: {p.client_name}')")
    parameter_string = ", \n".join(
        f"{python_string_literal(property_name)}: {parameter_name}"
        for property_name, parameter_name in body_parameter.property_to_parameter_name.items()
    )
    model_type = cast(ModelType, body_parameter.type)
    if isinstance(model_type, CombinedType) and model_type.target_model_subtype((JSONModelType,)):
        model_type = model_type.target_model_subtype((JSONModelType,))
    retval.append(f"    {body_parameter.client_name} = {{{parameter_string}}}")
    retval.append(f"    {body_parameter.client_name} =  {{")
    retval.append(f"        k: v for k, v in {body_parameter.client_name}.items() if v is not None")
    retval.append("    }")
    return retval


def _serialize_multipart_body(builder: BuilderType) -> list[str]:
    retval: list[str] = []
    body_param = builder.parameters.body_parameter
    # we have to construct our form data before passing to the request as well
    retval.append("# Construct form data")
    retval.append(f"_{body_param.client_name} = {{")
    for param in body_param.entries:
        retval.append(f"    {python_string_literal(param.wire_name)}: {param.client_name},")
    retval.append("}")
    return retval


def _get_json_response_template_to_status_codes(
    builder: OperationType,
) -> dict[str, list[str]]:
    retval = defaultdict(list)
    for response in builder.responses:
        json_template = response.get_json_template_representation()
        if not json_template:
            continue
        status_codes = [str(status_code) for status_code in response.status_codes]
        response_json = utils.json_dumps_template(json_template)
        retval[response_json].extend(status_codes)
    return retval


def is_json_model_type(parameters: ParameterListType) -> bool:
    return (
        parameters.has_body
        and parameters.body_parameter.has_json_model_type
        and any(p.in_flattened_body for p in parameters.parameters)
    )


def _is_dpg_or_typeddict_body(body_param: BodyParameter) -> bool:
    """Check if a body parameter is a DPG model or a CombinedType wrapping one."""
    body_type = body_param.type
    if isinstance(body_type, DPGModelType):
        return True
    if isinstance(body_type, CombinedType):
        return body_type.target_model_subtype((DPGModelType,)) is not None
    return False


class _BuilderBaseSerializer(Generic[BuilderType]):
    def __init__(self, code_model: CodeModel, async_mode: bool, client_namespace: str) -> None:
        self.code_model = code_model
        self.async_mode = async_mode
        self.client_namespace = client_namespace
        self.parameter_serializer = ParameterSerializer(self.serialize_namespace)

    @property
    def serialize_namespace(self) -> str:
        return self.code_model.get_serialize_namespace(
            self.client_namespace,
            async_mode=self.async_mode,
            client_namespace_type=NamespaceType.OPERATION,
        )

    @property
    @abstractmethod
    def _need_self_param(self) -> bool: ...

    @property
    @abstractmethod
    def _function_def(self) -> str:
        """The def keyword for the builder we're serializing, i.e. 'def' or 'async def'"""

    @property
    @abstractmethod
    def _call_method(self) -> str:
        """How to call network calls. Await if we have to await network calls"""

    @property
    @abstractmethod
    def serializer_name(self) -> str:
        """Name of serializer"""

    @abstractmethod
    def response_docstring(self, builder: BuilderType) -> list[str]:
        """Response portion of the docstring"""

    def decorators(self, builder: BuilderType) -> list[str]:
        """Decorators for the method"""
        retval: list[str] = []
        if builder.is_overload:
            return ["@overload"]
        if self.code_model.options["tracing"] and builder.want_tracing:
            retval.append(f"@distributed_trace{'_async' if self.async_mode else ''}")
        return retval

    def _method_signature(self, builder: BuilderType) -> str:
        return self.parameter_serializer.serialize_method(
            function_def=self._function_def,
            method_name=builder.name,
            need_self_param=self._need_self_param,
            method_param_signatures=builder.method_signature(
                self.async_mode, serialize_namespace=self.serialize_namespace
            ),
            pylint_disable=builder.pylint_disable(self.async_mode),
        )

    def method_signature_and_response_type_annotation(
        self, builder: BuilderType, *, want_decorators: Optional[bool] = True
    ) -> str:
        response_type_annotation = builder.response_type_annotation(
            async_mode=self.async_mode, serialize_namespace=self.serialize_namespace
        )
        method_signature = self._method_signature(builder)
        decorators = self.decorators(builder)
        decorators_str = ""
        if decorators and want_decorators:
            decorators_str = "\n".join(decorators) + "\n"
        return decorators_str + utils.method_signature_and_response_type_annotation_template(
            method_signature=method_signature,
            response_type_annotation=response_type_annotation,
        )

    def description_and_summary(self, builder: BuilderType) -> list[str]:
        description_list: list[str] = []
        description_list.append(f"{builder.summary.strip() if builder.summary else builder.description.strip()}")
        if builder.summary and builder.description:
            description_list.append("")
            description_list.append(builder.description.strip())
        description_list.append("")
        return description_list

    @staticmethod
    def line_too_long(docs: list[str], indentation: int = 0) -> bool:
        return any(len(line) > (120 - indentation) for line in docs)

    def example_template(self, builder: BuilderType) -> list[str]:
        template = []
        if builder.abstract:
            return []
        if self._json_input_example_template(builder):
            template.append("")
            template += self._json_input_example_template(builder)
        return template

    def param_description(self, builder: BuilderType) -> list[str]:
        description_list: list[str] = []
        for param in builder.parameters.method:
            if (
                not param.in_docstring
                or param.hide_in_operation_signature
                or param.method_location == ParameterMethodLocation.KWARG
            ):
                continue
            escaped_name = escape_sphinx_field_name(param.client_name)
            description_list.extend(
                f":{param.description_keyword} {escaped_name}: {param.description}".replace("\n", "\n ").split("\n")
            )
            docstring_type = param.docstring_type(
                async_mode=self.async_mode,
                serialize_namespace=self.serialize_namespace,
            )
            description_list.append(f":{param.docstring_type_keyword} {escaped_name}: {docstring_type}")
        return description_list

    def param_description_and_response_docstring(self, builder: BuilderType) -> list[str]:
        if builder.abstract:
            return []
        return self.param_description(builder) + self.response_docstring(builder)

    @property
    @abstractmethod
    def _json_response_template_name(self) -> str: ...

    def _json_input_example_template(self, builder: BuilderType) -> list[str]:
        template: list[str] = []
        if not builder.parameters.has_body or builder.parameters.body_parameter.flattened:
            # No input template if now body parameter
            return template

        body_param = builder.parameters.body_parameter
        if not isinstance(body_param.type, (ListType, DictionaryType, ModelType, CombinedType)):
            return template

        if (
            isinstance(body_param.type, (ListType, DictionaryType))
            and self.code_model.options["models-mode"] == "msrest"
        ):
            return template

        if isinstance(body_param.type, ModelType) and body_param.type.base == "msrest":
            return template

        json_type = body_param.type
        if isinstance(body_param.type, CombinedType):
            target_model_type = body_param.type.target_model_subtype((JSONModelType, DPGModelType))
            if target_model_type is None:
                return template
            json_type = target_model_type

        polymorphic_subtypes: list[ModelType] = []
        json_type.get_polymorphic_subtypes(polymorphic_subtypes)
        if polymorphic_subtypes:
            # we just assume one kind of polymorphic body for input
            discriminator_name = cast(Property, polymorphic_subtypes[0].discriminator).wire_name
            template.append(
                "# The input is polymorphic. The following are possible polymorphic "
                f"inputs based off discriminator {python_string_literal(discriminator_name)}:"
            )
            for idx in range(
                min(
                    self.code_model.options["polymorphic-examples"],
                    len(polymorphic_subtypes),
                )
            ):
                template.extend(_get_polymorphic_subtype_template(polymorphic_subtypes[idx]))
            template.append("")
        template.append("# JSON input template you can fill out and use as your body input.")
        json_template = utils.json_dumps_template(
            json_type.get_json_template_representation(),
        )
        template.extend(f"{builder.parameters.body_parameter.client_name} = {json_template}".splitlines())
        return template

    def serialize_path(self, builder: BuilderType) -> list[str]:
        return self.parameter_serializer.serialize_path(builder.parameters.path, self.serializer_name)

    @property
    def pipeline_name(self) -> str:
        return f"{'_' if self.code_model.is_azure_flavor else ''}pipeline"


############################## REQUEST BUILDERS ##############################


class RequestBuilderSerializer(_BuilderBaseSerializer[RequestBuilderType]):

    def description_and_summary(self, builder: RequestBuilderType) -> list[str]:
        retval = super().description_and_summary(builder)
        retval += [
            "See https://aka.ms/azsdk/dpcodegen/python/send_request for how to incorporate this "
            "request builder into your code flow.",
            "",
        ]
        return retval

    @property
    def _call_method(self) -> str:
        return ""

    @property
    def serializer_name(self) -> str:
        return "_SERIALIZER"

    @property
    def _json_response_template_name(self) -> str:
        return "response.json()"

    @staticmethod
    def declare_non_inputtable_headers_queries(
        builder: RequestBuilderType,
    ) -> list[str]:
        def _get_value(param):
            if param.constant:
                declaration = param.get_declaration()
            elif param.client_default_value_declaration is not None:
                declaration = param.client_default_value_declaration
            else:
                declaration = None
            if param.location in [ParameterLocation.HEADER, ParameterLocation.QUERY]:
                kwarg_dict = "headers" if param.location == ParameterLocation.HEADER else "params"
                return f"_{kwarg_dict}.pop('{param.wire_name}', {declaration})"
            return declaration

        return [
            f"{p.client_name} = {_get_value(p)}"
            for p in (builder.parameters.headers + builder.parameters.query)
            if not p.in_method_signature
        ]

    @property
    def _function_def(self) -> str:
        return "def"

    @property
    def _need_self_param(self) -> bool:
        return False

    def response_docstring(self, builder: RequestBuilderType) -> list[str]:
        request_full_path = f"{self.code_model.core_library}.rest.HttpRequest"
        response_str = (
            f":return: Returns an :class:`~{request_full_path}` that you will pass to the client's "
            + "`send_request` method. See https://aka.ms/azsdk/dpcodegen/python/send_request for how to "
            + "incorporate this response into your code flow."
        )
        rtype_str = f":rtype: ~{request_full_path}"
        return [response_str, rtype_str]

    def pop_kwargs_from_signature(self, builder: RequestBuilderType) -> list[str]:
        return self.parameter_serializer.pop_kwargs_from_signature(
            builder.parameters.kwargs_to_pop,
            check_kwarg_dict=True,
            pop_headers_kwarg=(PopKwargType.CASE_INSENSITIVE if bool(builder.parameters.headers) else PopKwargType.NO),
            pop_params_kwarg=(PopKwargType.CASE_INSENSITIVE if bool(builder.parameters.query) else PopKwargType.NO),
            is_body_optional=builder.parameters.has_body and builder.parameters.body_parameter.optional,
        )

    @staticmethod
    def create_http_request(builder: RequestBuilderType) -> list[str]:
        retval = ["return HttpRequest("]
        retval.append(f'    method="{builder.method}",')
        retval.append("    url=_url,")
        if builder.parameters.query:
            retval.append("    params=_params,")
        if builder.parameters.headers:
            retval.append("    headers=_headers,")
        if builder.parameters.has_body and builder.parameters.body_parameter.in_method_signature:
            body_param = builder.parameters.body_parameter
            if body_param.constant or body_param.method_location != ParameterMethodLocation.KWARG:
                # we only need to pass it through if it's not a kwarg or it's a popped kwarg
                retval.append(
                    f"    {builder.parameters.body_parameter.client_name}="
                    f"{builder.parameters.body_parameter.client_name},"
                )
        retval.append("    **kwargs")
        retval.append(")")
        return retval

    def serialize_headers(self, builder: RequestBuilderType) -> list[str]:
        headers = [
            h
            for h in builder.parameters.headers
            if not builder.has_form_data_body or h.wire_name.lower() != "content-type"
        ]
        is_body_optional = builder.parameters.has_body and builder.parameters.body_parameter.optional
        retval = ["# Construct headers"] if headers else []
        for header in headers:
            retval.extend(
                self.parameter_serializer.serialize_query_header(
                    header,
                    "headers",
                    self.serializer_name,
                    self.code_model.is_legacy,
                    is_body_optional=is_body_optional,
                )
            )
        return retval

    def serialize_query(self, builder: RequestBuilderType) -> list[str]:
        retval = ["# Construct parameters"]
        for parameter in builder.parameters.query:
            retval.extend(
                self.parameter_serializer.serialize_query_header(
                    parameter,
                    "params",
                    self.serializer_name,
                    self.code_model.is_legacy,
                )
            )
        return retval

    def construct_url(self, builder: RequestBuilderType) -> str:
        if any(o for o in ["low-level-client", "version-tolerant"] if self.code_model.options.get(o)):
            url_value = _escape_str(builder.url)
        else:
            url_value = f'kwargs.pop("template_url", {_escape_str(builder.url)})'
        return "_url = " + url_value


############################## NORMAL OPERATIONS ##############################


class _OperationSerializer(_BuilderBaseSerializer[OperationType]):
    def description_and_summary(self, builder: OperationType) -> list[str]:
        retval = super().description_and_summary(builder)
        if builder.deprecated:
            retval.append(".. warning::")
            retval.append("    This method is deprecated")
            retval.append("")
        if builder.external_docs and builder.external_docs.get("url"):
            retval.append(".. seealso::")
            retval.append(f"   - {builder.external_docs['url']}")
            retval.append("")
        return retval

    @property
    def _json_response_template_name(self) -> str:
        return "response"

    def example_template(self, builder: OperationType) -> list[str]:
        if self.code_model.options["models-mode"] in ("msrest", "dpg"):
            return []
        retval = super().example_template(builder)
        for response in builder.responses:
            polymorphic_subtypes: list[ModelType] = []
            if not response.type:
                continue
            response.get_polymorphic_subtypes(polymorphic_subtypes)
            if polymorphic_subtypes:
                # we just assume one kind of polymorphic body for input
                discriminator_name = cast(Property, polymorphic_subtypes[0].discriminator).wire_name
                retval.append("")
                retval.append(
                    "# The response is polymorphic. The following are possible polymorphic "
                    f"responses based off discriminator {python_string_literal(discriminator_name)}:"
                )
                for idx in range(
                    min(
                        self.code_model.options["polymorphic-examples"],
                        len(polymorphic_subtypes),
                    )
                ):
                    retval.extend(_get_polymorphic_subtype_template(polymorphic_subtypes[idx]))

        if _get_json_response_template_to_status_codes(builder):
            retval.append("")
            for (
                response_body,
                status_codes,
            ) in _get_json_response_template_to_status_codes(builder).items():
                retval.append("# response body for status code(s): {}".format(", ".join(status_codes)))
                retval.extend(f"{self._json_response_template_name} == {response_body}".splitlines())
        return retval

    def make_pipeline_call(self, builder: OperationType) -> list[str]:
        retval = []
        type_ignore = self.async_mode and builder.group_name == ""  # is in a mixin
        if builder.stream_value:
            retval.append("_decompress = kwargs.pop('decompress', True)")
        pylint_disable = " # pylint: disable=protected-access" if self.code_model.is_azure_flavor else ""
        retval.extend(
            [
                f"_stream = {builder.stream_value}",
                f"pipeline_response: PipelineResponse = {self._call_method}self._client.{self.pipeline_name}.run(  "
                + f"{'# type: ignore' if type_ignore else ''}{pylint_disable}",
                "    _request,",
                "    stream=_stream,",
                "    **kwargs",
                ")",
            ]
        )
        return retval

    @property
    def _function_def(self) -> str:
        return "async def" if self.async_mode else "def"

    @property
    def _need_self_param(self) -> bool:
        return True

    @property
    def serializer_name(self) -> str:
        return "self._serialize"

    def decorators(self, builder: OperationType) -> list[str]:
        """Decorators for the method"""
        retval = super().decorators(builder)
        if self._api_version_validation(builder):
            retval.append(self._api_version_validation(builder))
        return retval

    def _api_version_validation(self, builder: OperationType) -> str:
        if builder.is_overload:
            return ""
        retval: list[str] = []
        if builder.added_on:
            retval.append(f'    method_added_on="{builder.added_on}",')
        params_added_on = defaultdict(list)
        for parameter in builder.parameters:
            if parameter.added_on:
                params_added_on[parameter.added_on].append(parameter.client_name)
        if params_added_on:
            retval.append(f"    params_added_on={dict(params_added_on)},")
        if retval:
            if builder.api_versions:
                retval.append(f"   api_versions_list={builder.api_versions},")
            retval_str = "\n".join(retval)
            return f"@api_version_validation(\n{retval_str}\n)"
        return ""

    def pop_kwargs_from_signature(self, builder: OperationType) -> list[str]:
        exact_names = builder.exact_name_params
        kwargs_to_pop = [k for k in builder.parameters.kwargs_to_pop if k.client_name not in exact_names]
        kwargs = self.parameter_serializer.pop_kwargs_from_signature(
            kwargs_to_pop,
            check_kwarg_dict=True,
            pop_headers_kwarg=(
                PopKwargType.CASE_INSENSITIVE
                if builder.has_kwargs_to_pop_with_default(kwargs_to_pop, ParameterLocation.HEADER)  # type: ignore
                else PopKwargType.SIMPLE
            ),
            pop_params_kwarg=(
                PopKwargType.CASE_INSENSITIVE
                if builder.has_kwargs_to_pop_with_default(kwargs_to_pop, ParameterLocation.QUERY)  # type: ignore
                else PopKwargType.SIMPLE
            ),
            check_client_input=True,
            body_parameter=builder.parameters.body_parameter if builder.parameters.has_body else None,
        )
        for p in builder.parameters.parameters:
            if p.hide_in_operation_signature and not p.is_continuation_token and p.client_name not in exact_names:
                kwargs.append(f'{p.client_name} = kwargs.pop("{p.client_name}", None)')
        cls_annotation = builder.cls_type_annotation(
            async_mode=self.async_mode, serialize_namespace=self.serialize_namespace
        )
        kwargs.append(f"cls: {cls_annotation} = kwargs.pop(\n    'cls', None\n)")
        return kwargs

    def response_docstring(self, builder: OperationType) -> list[str]:
        response_str = f":return: {builder.response_docstring_text(async_mode=self.async_mode)}"
        response_docstring_type = builder.response_docstring_type(
            async_mode=self.async_mode, serialize_namespace=self.serialize_namespace
        )
        rtype_str = f":rtype: {response_docstring_type}"
        return [
            response_str,
            rtype_str,
            f":raises ~{self.code_model.core_library}.exceptions.HttpResponseError:",
        ]

    def _serialize_body_parameter(self, builder: OperationType) -> list[str]:
        """We need to serialize params if they're not meant to be streamed in.

        This function serializes the body params that need to be serialized.
        """
        retval: list[str] = []
        body_param = builder.parameters.body_parameter
        if body_param.is_form_data:
            model_type = cast(
                ModelType,
                (
                    body_param.type.target_model_subtype((JSONModelType, DPGModelType))
                    if isinstance(body_param.type, CombinedType)
                    else body_param.type
                ),
            )
            file_fields = [p.wire_name for p in model_type.properties if p.is_multipart_file_input]
            data_fields = [p.wire_name for p in model_type.properties if not p.is_multipart_file_input]
            retval.extend(
                [
                    "_body = (",
                    f"    {body_param.client_name}.as_dict()",
                    f"    if isinstance({body_param.client_name}, _Model) else",
                    f"    {body_param.client_name}",
                    ")",
                    f"_file_fields: list[str] = {file_fields}",
                    f"_data_fields: list[str] = {data_fields}",
                    "_files = prepare_multipart_form_data(_body, _file_fields, _data_fields)",
                ]
            )
            return retval

        body_kwarg_name = builder.request_builder.parameters.body_parameter.client_name
        send_xml = builder.parameters.body_parameter.type.is_xml
        xml_serialization_ctxt = body_param.type.xml_serialization_ctxt if send_xml else None
        ser_ctxt_name = "serialization_ctxt"
        if xml_serialization_ctxt and (
            self.code_model.options["models-mode"] or self.code_model.generate_typeddict_only
        ):
            retval.append(f'{ser_ctxt_name} = {{"xml": {{{xml_serialization_ctxt}}}}}')
        if self.code_model.options["models-mode"] == "msrest":
            is_xml_cmd = _xml_config(send_xml, builder.parameters.body_parameter.content_types)
            serialization_ctxt_cmd = f", {ser_ctxt_name}={ser_ctxt_name}" if xml_serialization_ctxt else ""
            serialization_type = body_param.type.serialization_type(serialize_namespace=self.serialize_namespace)
            create_body_call = (
                f"_{body_kwarg_name} = self._serialize.body({body_param.client_name}, "
                f"'{serialization_type}'{is_xml_cmd}{serialization_ctxt_cmd})"
            )
        elif self.code_model.generate_typeddict_only:
            # TypedDict-only models are plain dicts — no serialization needed
            create_body_call = f"_{body_kwarg_name} = {body_param.client_name}"
        elif self.code_model.options["models-mode"] == "dpg":
            # Check if this is a typeddict-only model within dpg mode — skip serialization
            body_model_type = body_param.type
            if isinstance(body_model_type, CombinedType):
                body_model_type = body_model_type.target_model_subtype((DPGModelType,))
            is_typeddict_only_body = isinstance(body_model_type, DPGModelType) and getattr(
                body_model_type, "is_typed_dict_only", False
            )
            if is_typeddict_only_body:
                create_body_call = f"_{body_kwarg_name} = {body_param.client_name}"
            elif json_serializable(body_param.default_content_type):
                if hasattr(body_param.type, "encode") and body_param.type.encode:  # type: ignore
                    create_body_call = (
                        f"_{body_kwarg_name} = json.dumps({body_param.client_name}, "
                        "cls=SdkJSONEncoder, exclude_readonly=True, "
                        f"format='{body_param.type.encode}')  # type: ignore"  # type: ignore
                    )
                else:
                    create_body_call = (
                        f"_{body_kwarg_name} = json.dumps({body_param.client_name}, "
                        "cls=SdkJSONEncoder, exclude_readonly=True)  # type: ignore"
                    )
            elif xml_serializable(body_param.default_content_type):
                create_body_call = f"_{body_kwarg_name} = _get_element({body_param.client_name})"
            else:
                create_body_call = f"_{body_kwarg_name} = {body_param.client_name}"
        else:
            create_body_call = f"_{body_kwarg_name} = {body_param.client_name}"
        if body_param.optional:
            retval.append(f"if {body_param.client_name} is not None:")
            retval.append("    " + create_body_call)
            retval.append("else:")
            retval.append(f"    _{body_kwarg_name} = None")
        else:
            retval.append(create_body_call)
        return retval

    def _create_body_parameter(
        self,
        builder: OperationType,
    ) -> list[str]:
        """Create the body parameter before we pass it as either json or content to the request builder"""
        retval = []
        body_param = builder.parameters.body_parameter
        if body_param.entries:
            return _serialize_multipart_body(builder)
        body_kwarg_name = builder.request_builder.parameters.body_parameter.client_name
        body_param_type = body_param.type
        if isinstance(body_param_type, BinaryType) or (
            isinstance(body_param.type, ByteArraySchema) and body_param.default_content_type != "application/json"
        ):
            retval.append(f"_{body_kwarg_name} = {body_param.client_name}")
            if (
                not body_param.default_content_type
                and not next(p for p in builder.parameters if p.wire_name.lower() == "content-type").optional
            ):
                content_types = "'" + "', '".join(body_param.content_types) + "'"
                retval.extend(
                    [
                        "if not content_type:",
                        f'    raise TypeError("Missing required keyword-only argument: content_type. '
                        f'Known values are:" + "{content_types}")',
                    ]
                )
        else:
            retval.extend(self._serialize_body_parameter(builder))
        return retval

    @staticmethod
    def _collapsed_binary_bytes_overload(builder: OperationType) -> Optional[OperationType]:
        """Return the binary overload of a binary ``bytes`` body, or ``None``.

        A binary ``bytes`` body pairs a ``bytes`` overload (binary content type) with the added
        ``IO[bytes]`` overload. Both serialize to raw content on the same content kwarg, so body
        serialization collapses to a single unconditional assignment. This returns the binary
        overload to serialize in that case, or ``None`` when the isinstance branch is needed.
        """
        if not builder.overloads:
            return None
        binary_ov = next(
            (o for o in builder.overloads if isinstance(o.parameters.body_parameter.type, BinaryType)), None
        )
        other_ov = next(
            (o for o in builder.overloads if not isinstance(o.parameters.body_parameter.type, BinaryType)), None
        )
        if (
            binary_ov is not None
            and other_ov is not None
            and isinstance(other_ov.parameters.body_parameter.type, ByteArraySchema)
            and other_ov.parameters.body_parameter.default_content_type != "application/json"
            and binary_ov.request_builder.parameters.body_parameter.client_name
            == other_ov.request_builder.parameters.body_parameter.client_name
        ):
            return cast(OperationType, binary_ov)
        return None

    def _initialize_overloads(self, builder: OperationType, is_paging: bool = False) -> list[str]:
        retval: list[str] = []
        # For paging, we put body parameter in local place outside `prepare_request`
        if is_paging:
            return retval
        same_content_type = len(set(o.parameters.body_parameter.default_content_type for o in builder.overloads)) == 1
        check_body_suffix = ""
        if builder.parameters.has_body:
            body_parameter = builder.parameters.body_parameter
            is_body_optional = check_body_optional(body_parameter)
            if is_body_optional:
                check_body_suffix = f" if {body_parameter.client_name} else None" if is_body_optional else ""

        if same_content_type:
            default_content_type = builder.overloads[0].parameters.body_parameter.default_content_type
            retval.append(f'content_type = content_type or "{default_content_type}"{check_body_suffix}')
        client_names = [
            overload.request_builder.parameters.body_parameter.client_name for overload in builder.overloads
        ]
        all_dpg_model_overloads = False
        if (
            self.code_model.options["models-mode"] == "dpg" or self.code_model.generate_typeddict_only
        ) and builder.overloads:
            all_dpg_model_overloads = all(
                _is_dpg_or_typeddict_body(o.parameters.body_parameter) for o in builder.overloads
            )
        # A binary `bytes` body pairs a `bytes` overload (binary content type) with the added
        # `IO[bytes]` overload. Both serialize to raw content on the same content kwarg, so we
        # emit a single unconditional assignment instead of an `isinstance` branch (which would be
        # redundant and confuse mypy's type narrowing). Since the assignment is unconditional, the
        # `_<body> = None` pre-init below is skipped for this case as well.
        collapsed_binary_bytes_overload = self._collapsed_binary_bytes_overload(builder)

        if not all_dpg_model_overloads and collapsed_binary_bytes_overload is None:
            for v in sorted(set(client_names), key=client_names.index):
                retval.append(f"_{v} = None")

        if collapsed_binary_bytes_overload is not None:
            collapsed_body_param = collapsed_binary_bytes_overload.parameters.body_parameter
            if collapsed_body_param.default_content_type and not same_content_type:
                retval.append(
                    f'content_type = content_type or "{collapsed_body_param.default_content_type}"{check_body_suffix}'
                )
            retval.extend(self._create_body_parameter(collapsed_binary_bytes_overload))
            return retval

        try:
            # if there is a binary overload, we do a binary check first.
            binary_overload = cast(
                OperationType,
                next((o for o in builder.overloads if isinstance(o.parameters.body_parameter.type, BinaryType))),
            )
            binary_body_param = binary_overload.parameters.body_parameter
            other_overload = cast(
                OperationType,
                next((o for o in builder.overloads if not isinstance(o.parameters.body_parameter.type, BinaryType))),
            )
            retval.append(f"if {binary_body_param.type.instance_check_template.format(binary_body_param.client_name)}:")
            if binary_body_param.default_content_type and not same_content_type:
                retval.append(
                    f'    content_type = content_type or "{binary_body_param.default_content_type}"{check_body_suffix}'
                )
            retval.extend(f"    {l}" for l in self._create_body_parameter(binary_overload))
            retval.append("else:")
            retval.extend(f"    {l}" for l in self._create_body_parameter(other_overload))
            if other_overload.parameters.body_parameter.default_content_type and not same_content_type:
                retval.append(
                    "    content_type = content_type or "
                    f'"{other_overload.parameters.body_parameter.default_content_type}"{check_body_suffix}'
                )
        except StopIteration:
            if all_dpg_model_overloads:
                retval.extend(f"{l}" for l in self._create_body_parameter(cast(OperationType, builder.overloads[0])))
            else:
                for idx, overload in enumerate(builder.overloads):
                    if_statement = "if" if idx == 0 else "elif"
                    body_param = overload.parameters.body_parameter
                    retval.append(
                        f"{if_statement} {body_param.type.instance_check_template.format(body_param.client_name)}:"
                    )
                    if body_param.default_content_type and not same_content_type:
                        retval.append(
                            f'    content_type = content_type or "{body_param.default_content_type}"{check_body_suffix}'
                        )
                    retval.extend(f"    {l}" for l in self._create_body_parameter(cast(OperationType, overload)))
        return retval

    def _create_request_builder_call(
        self,
        builder: OperationType,
        request_builder: RequestBuilderType,
        is_next_request: bool = False,
    ) -> list[str]:
        retval: list[str] = []
        if self.code_model.options["builders-visibility"] == "embedded":
            request_path_name = request_builder.name
        else:
            group_name = request_builder.group_name
            request_path_name = "rest{}.{}".format(
                ("_" + group_name) if group_name else "",
                request_builder.name,
            )
        retval.append(f"_request = {request_path_name}(")
        for parameter in request_builder.parameters.method:
            if parameter.location == ParameterLocation.BODY:
                # going to pass in body later based off of overloads
                continue
            if (
                is_next_request
                and builder.operation_type == "paging"
                and not bool(builder.next_request_builder)  # type: ignore
                and parameter.location == ParameterLocation.QUERY
            ):
                # if we don't want to reformat query parameters for next link calls
                # in paging operations with a single swagger operation defintion,
                # we skip passing query params when building the next request
                continue
            type_ignore = (
                parameter.grouped_by
                and parameter.client_default_value is not None
                and next(p for p in builder.parameters if p.grouper and p.client_name == parameter.grouped_by).optional
            )
            retval.append(
                f"    {parameter.client_name}={parameter.name_in_high_level_operation},"
                f"{'  # type: ignore' if type_ignore else ''}"
            )
        if builder.parameters.has_body and builder.parameters.body_parameter.entries:
            # this is for legacy
            client_name = builder.parameters.body_parameter.client_name
            retval.append(f"    {client_name}=_{client_name},")
        elif request_builder.has_form_data_body:
            retval.append("    files=_files,")
        elif request_builder.overloads:
            seen_body_params = set()
            for overload in request_builder.overloads:
                body_param = overload.parameters.body_parameter
                if body_param.client_name in seen_body_params:
                    continue
                seen_body_params.add(body_param.client_name)

                retval.append(f"    {body_param.client_name}={body_param.name_in_high_level_operation},")
        elif request_builder.parameters.has_body:
            body_param = request_builder.parameters.body_parameter
            retval.append(f"    {body_param.client_name}={body_param.name_in_high_level_operation},")
        retval.append("    headers=_headers,")
        retval.append("    params=_params,")
        retval.append(")")
        return retval

    def _postprocess_http_request(self, builder: OperationType, template_url: Optional[str] = None) -> list[str]:
        retval: list[str] = []
        if builder.parameters.path:
            retval.extend(self.serialize_path(builder))
        url_to_format = "_request.url"
        if self.code_model.options["version-tolerant"] and template_url:
            url_to_format = template_url
        retval.append(
            "_request.url = self._client.format_url({}{})".format(
                url_to_format,
                ", **path_format_arguments" if builder.parameters.path else "",
            )
        )
        return retval

    def _call_request_builder_helper(
        self,
        builder: OperationType,
        request_builder: RequestBuilderType,
        template_url: Optional[str] = None,
        is_next_request: bool = False,
        is_paging: bool = False,
    ) -> list[str]:
        retval = []
        if builder.parameters.grouped:
            # request builders don't allow grouped parameters, so we group them before making the call
            retval.extend(_serialize_grouped_body(builder))
        if builder.parameters.has_body and builder.parameters.body_parameter.flattened:
            # serialize flattened body before passing to request builder as well
            retval.extend(_serialize_flattened_body(builder.parameters.body_parameter))
        if is_json_model_type(builder.parameters) and not is_paging:
            # For paging, we put the json model body outside `prepare_request`
            retval.extend(_serialize_json_model_body(builder.parameters.body_parameter, builder.parameters.parameters))
        if builder.has_form_data_body:
            retval.extend(self._create_body_parameter(builder))
        elif builder.overloads:
            # we are only dealing with two overloads. If there are three, we generate an abstract operation
            retval.extend(self._initialize_overloads(builder, is_paging=is_paging))
        elif builder.parameters.has_body:
            # non-overloaded body
            retval.extend(self._create_body_parameter(builder))
        retval.append("")
        retval.extend(self._create_request_builder_call(builder, request_builder, is_next_request))
        retval.extend(self._postprocess_http_request(builder, template_url))
        return retval

    def call_request_builder(self, builder: OperationType, is_paging: bool = False) -> list[str]:
        retval = self._call_request_builder_helper(builder, builder.request_builder, is_paging=is_paging)
        if (
            self.code_model.options["enable-sse-reconnect"]
            and builder.has_structured_stream_response
            and any(response.streaming_kind == "sse" for response in builder.responses)
        ):
            retval.insert(0, '_last_event_id = kwargs.pop("last_event_id", None)')
            retval.extend(
                [
                    "",
                    "if _last_event_id is not None:",
                    '    _request.headers["Last-Event-ID"] = _last_event_id',
                ]
            )
        return retval

    def response_headers_and_deserialization(
        self,
        builder: OperationType,
        response: Response,
    ) -> list[str]:
        return self.response_headers(response) + self.response_deserialization(builder, response)

    def response_headers(self, response: Response) -> list[str]:
        retval: list[str] = [
            (
                f"response_headers['{response_header.wire_name}']=self._deserialize("
                f"'{response_header.serialization_type(serialize_namespace=self.serialize_namespace)}', response.headers.get('{response_header.wire_name}'))"  # pylint: disable=line-too-long
            )
            for response_header in response.headers
        ]
        if response.headers:
            retval.append("")
        return retval

    def response_deserialization(  # pylint: disable=too-many-statements
        self,
        builder: OperationType,
        response: Response,
    ) -> list[str]:
        retval: list[str] = []
        deserialize_code: list[str] = []
        stream_logic = True
        if builder.has_stream_response:
            if isinstance(response.type, ByteArraySchema):
                deserialized = f"{'await ' if self.async_mode else ''}response.read()"
            else:
                stream_logic = False
                if self.code_model.options["version-tolerant"]:
                    deserialized = "response.iter_bytes() if _decompress else response.iter_raw()"
                else:
                    deserialized = (
                        f"response.stream_download(self._client.{self.pipeline_name}, decompress=_decompress)"
                    )
            deserialize_code.append(f"deserialized = {deserialized}")
        elif response.type:
            pylint_disable = ""
            if isinstance(response.type, ModelType) and response.type.internal:
                pylint_disable = "  # pylint: disable=protected-access"
            if self.code_model.options["models-mode"] == "msrest":
                deserialize_code.append("deserialized = self._deserialize(")
                serialization_type = response.serialization_type(serialize_namespace=self.serialize_namespace)
                deserialize_code.append(f"    '{serialization_type}',{pylint_disable}")
                deserialize_code.append(" pipeline_response.http_response")
                deserialize_code.append(")")
            elif self.code_model.options["models-mode"] == "dpg":
                if builder.has_stream_response:
                    deserialize_code.append("deserialized = response.content")
                elif isinstance(response.type, ModelType) and response.type.is_typed_dict_only:
                    # Typed-dict-only models skip deserialization — return raw JSON
                    deserialize_code.append("if response.content:")
                    deserialize_code.append("    deserialized = response.json()")
                    deserialize_code.append("else:")
                    deserialize_code.append("    deserialized = None")
                else:
                    format_filed = (
                        f', format="{response.type.encode}"'
                        if isinstance(response.type, ByteArraySchema)
                        and response.default_content_type == "application/json"
                        else ""
                    )
                    response_attr = "json" if json_serializable(str(response.default_content_type)) else "text"
                    deserialize_func = "_deserialize"
                    if xml_serializable(str(response.default_content_type)):
                        deserialize_func = "_deserialize_xml"
                    deserialize_code.append(f"deserialized = {deserialize_func}(")
                    type_annotation = response.type.type_annotation(
                        is_operation_file=True, serialize_namespace=self.serialize_namespace
                    )
                    deserialize_code.append(f"    {type_annotation},{pylint_disable}")
                    deserialize_code.append(f"    response.{response_attr}(){response.result_property}{format_filed}")
                    deserialize_code.append(")")

            else:
                deserialized_value = "ET.fromstring(response.text())" if response.type.is_xml else "response.json()"
                deserialize_code.append("if response.content:")
                deserialize_code.append(f"    deserialized = {deserialized_value}")
                deserialize_code.append("else:")
                deserialize_code.append("    deserialized = None")
        if len(deserialize_code) > 0:
            if builder.expose_stream_keyword and stream_logic:
                retval.append("if _stream:")
                retval.append("    deserialized = response.iter_bytes() if _decompress else response.iter_raw()")
                retval.append("else:")
                retval.extend([f"    {dc}" for dc in deserialize_code])
            else:
                retval.extend(deserialize_code)
        return retval

    def handle_error_response(  # pylint: disable=too-many-statements, too-many-branches
        self,
        builder: OperationType,
        *,
        response_name: str = "response",
        pipeline_response_name: str = "pipeline_response",
        success_status_codes: Optional[list[int]] = None,
        stream_value: Optional[Union[str, bool]] = None,
        response_read_name: Optional[str] = None,
    ) -> list[str]:
        async_await = "await " if self.async_mode else ""
        success_status_codes = builder.success_status_codes if success_status_codes is None else success_status_codes
        stream_value = builder.stream_value if stream_value is None else stream_value
        retval = [f"if {response_name}.status_code not in {str(success_status_codes)}:"]
        if response_read_name:
            response_read = [f"    {async_await}{response_read_name}({response_name})"]
        else:
            response_read = [
                "    try:",
                f"        {async_await}{response_name}.read()  # Load the body in memory and close the socket",
                "    except (StreamConsumedError, StreamClosedError):",
                "        pass",
            ]
        if stream_value is True:  # _stream is True so no need to judge it
            retval.extend(response_read)
        elif isinstance(stream_value, str):  # _stream is not sure, so we need to judge it
            retval.append("    if _stream:")
            retval.extend([f"    {l}" for l in response_read])
        retval.append(
            f"    map_error(status_code={response_name}.status_code, " f"response={response_name}, error_map=error_map)"
        )
        error_model = ""
        if builder.non_default_errors and (  # pylint: disable=too-many-nested-blocks
            self.code_model.options["models-mode"] or self.code_model.generate_typeddict_only
        ):
            error_model = ", model=error"
            condition = "if"
            retval.append("    error = None")
            for e in builder.non_default_errors:
                # single status code
                if isinstance(e.type, ModelType) and e.type.internal:
                    pylint_disable = "  # pylint: disable=protected-access"
                else:
                    pylint_disable = ""
                if isinstance(e.status_codes[0], int):
                    for status_code in e.status_codes:
                        retval.append(f"    {condition} {response_name}.status_code == {status_code}:")
                        type_annotation = e.type.type_annotation(  # type: ignore
                            is_operation_file=True, skip_quote=True, serialize_namespace=self.serialize_namespace
                        )
                        if self.code_model.options["models-mode"] == "dpg":
                            if xml_serializable(str(e.default_content_type)):
                                fn = "_failsafe_deserialize_xml"
                            else:
                                fn = "_failsafe_deserialize"
                            retval.append(
                                f"        error = {fn}({type_annotation},{pylint_disable}\n  {response_name})"
                            )
                        else:
                            retval.extend(
                                [
                                    "        error = self._deserialize.failsafe_deserialize(",
                                    f"            {type_annotation},{pylint_disable}",
                                    f"            {pipeline_response_name},",
                                    "        )",
                                ]
                            )
                        # The dedicated azure-core error type for a standard status
                        # code is raised by ``map_error`` via the error map, so here
                        # we only deserialize the customized error body (used by the
                        # generic ``HttpResponseError`` fallback for non-standard
                        # status codes within the response).
                        condition = "elif"
                # ranged status code only exist in typespec and will not have multiple status codes
                else:
                    retval.append(
                        f"    {condition} {e.status_codes[0][0]} <= "
                        f"{response_name}.status_code <= {e.status_codes[0][1]}:"
                    )
                    type_annotation = e.type.type_annotation(  # type: ignore
                        is_operation_file=True, skip_quote=True, serialize_namespace=self.serialize_namespace
                    )
                    if self.code_model.options["models-mode"] == "dpg":
                        if xml_serializable(str(e.default_content_type)):
                            retval.append(
                                "        error = _failsafe_deserialize_xml("
                                f"{type_annotation},{pylint_disable}\n  {response_name})"
                            )
                        else:
                            retval.append(
                                f"        error = _failsafe_deserialize("
                                f"{type_annotation},{pylint_disable}\n  {response_name})"
                            )
                    else:
                        retval.extend(
                            [
                                "        error = self._deserialize.failsafe_deserialize(",
                                f"            {type_annotation},{pylint_disable}",
                                f"            {pipeline_response_name},",
                                "        )",
                            ]
                        )
                    condition = "elif"
        # default error handling
        default_error_deserialization = builder.default_error_deserialization(self.serialize_namespace)
        if default_error_deserialization and (
            self.code_model.options["models-mode"] or self.code_model.generate_typeddict_only
        ):
            error_model = ", model=error"
            indent = "        " if builder.non_default_errors else "    "
            if builder.non_default_errors:
                retval.append("    else:")
            if self.code_model.options["models-mode"] == "dpg":
                default_exception = next(e for e in builder.exceptions if "default" in e.status_codes and e.type)
                if xml_serializable(str(default_exception.default_content_type)):
                    fn = "_failsafe_deserialize_xml"
                else:
                    fn = "_failsafe_deserialize"
                retval.extend(
                    [
                        f"{indent}error = {fn}(",
                        f"{indent}    {default_error_deserialization}",
                        f"{indent}    {response_name},",
                        f"{indent})",
                    ]
                )
            else:
                retval.extend(
                    [
                        f"{indent}error = self._deserialize.failsafe_deserialize(",
                        f"{indent}    {default_error_deserialization}",
                        f"{indent}    {pipeline_response_name},",
                        f"{indent})",
                    ]
                )
        retval.append(
            "    raise HttpResponseError(response={}{}{})".format(
                response_name,
                error_model,
                (", error_format=ARMErrorFormat" if self.code_model.options["azure-arm"] else ""),
            )
        )
        return retval

    # pylint: disable=too-many-statements
    def handle_structured_stream_response(self, builder: OperationType) -> list[str]:
        """Emit the body for an operation returning a structured (JSONL / SSE) stream.

        Produces a per-event deserialization callback and returns a ``Stream`` /
        ``AsyncStream`` wrapping the streamed HTTP response.
        """
        response = next(r for r in builder.responses if r.is_structured_stream)
        item_annotation = response.stream_item_annotation(
            is_operation_file=True, serialize_namespace=self.serialize_namespace
        )
        stream_class = response.stream_class_name(self.async_mode)  # type: ignore[attr-defined]
        terminal_event = getattr(response, "terminal_event", None)
        terminal_event_names = getattr(response, "terminal_event_names", [])
        streaming_events = getattr(response, "streaming_events", [])
        unnamed_events = [event for event in streaming_events if event.event_type is None]
        unnamed_discriminator = get_streaming_event_discriminator(unnamed_events)
        retval: list[str] = []
        retval.append("def _callback(_http_response, _event):")
        if response.streaming_kind == "sse":  # type: ignore[attr-defined]
            named_events = [event for event in streaming_events if event.event_type is not None]

            def emit_deserialized_event(event: StreamingEvent, indent: str) -> None:
                event_item_type = event.payload_type
                event_annotation = event_item_type.type_annotation(
                    is_operation_file=True,
                    serialize_namespace=self.serialize_namespace,
                )
                if self.code_model.options["models-mode"] == "msrest":
                    serialization_type = event_item_type.serialization_type(
                        serialize_namespace=self.serialize_namespace
                    )
                    retval.append(f"{indent}deserialized = self._deserialize(")
                    retval.append(f"{indent}    '{serialization_type}',")
                    retval.append(f"{indent}    _event_json")
                    retval.append(f"{indent})")
                else:
                    retval.append(f"{indent}deserialized = _deserialize({event_annotation}, _event_json)")

            def emit_typed_event(event: StreamingEvent, indent: str) -> None:
                event_json = _sse_event_data_expression(event.payload_content_type)
                retval.append(f"{indent}_event_json = {event_json}")
                emit_deserialized_event(event, indent)

            def emit_multiple_unnamed_events(events: list[StreamingEvent], indent: str) -> None:
                event_json = _sse_fallback_data_expression(events)
                retval.append(f"{indent}_event_json = {event_json}")
                if unnamed_discriminator is None or event_json != "json.loads(_event.data)":
                    retval.append(f"{indent}deserialized = _event_json")
                    return
                discriminator_name, variants = unnamed_discriminator
                for index, (discriminator_value, event) in enumerate(variants):
                    keyword = "if" if index == 0 else "elif"
                    retval.append(
                        f"{indent}{keyword} isinstance(_event_json, dict) "
                        f"and _event_json.get({discriminator_name!r}) == {discriminator_value!r}:"
                    )
                    emit_deserialized_event(event, indent + "    ")
                retval.append(f"{indent}else:")
                retval.append(f"{indent}    deserialized = _event_json")

            def emit_message_branch(keyword: str) -> None:
                retval.append(f"    {keyword} _event.event == {DEFAULT_SSE_EVENT_TYPE!r}:")
                if len(unnamed_events) == 1:
                    emit_typed_event(unnamed_events[0], "        ")
                else:
                    emit_multiple_unnamed_events(unnamed_events, "        ")

            if named_events:
                for index, event in enumerate(named_events):
                    event_type = event.event_type
                    keyword = "if" if index == 0 else "elif"
                    retval.append(f"    {keyword} _event.event == {event_type!r}:")
                    emit_typed_event(event, "        ")
                if unnamed_events:
                    emit_message_branch("elif")
            elif unnamed_events:
                emit_message_branch("if")

            if named_events or unnamed_events:
                retval.append("    else:")
                retval.append('        raise ValueError(f"Unknown SSE event type: {_event.event!r}")')
            else:
                retval.append('    raise ValueError(f"Unknown SSE event type: {_event.event!r}")')
        else:
            retval.append("    _event_json = _event.json()")
            if self.code_model.options["models-mode"] == "msrest":
                serialization_type = response.stream_item_type.serialization_type(
                    serialize_namespace=self.serialize_namespace
                )
                retval.append("    deserialized = self._deserialize(")
                retval.append(f"        '{serialization_type}',")
                retval.append("        _event_json")
                retval.append("    )")
            else:
                retval.append(f"    deserialized = _deserialize({item_annotation}, _event_json)")
        retval.append("    return deserialized")
        retval.append("")
        stream_kwargs = ["response=response", "deserialization_callback=_callback"]
        if terminal_event is not None:
            stream_kwargs.append(f"terminal_event={terminal_event!r}")
        if terminal_event_names:
            stream_kwargs.append(f"terminal_event_names={terminal_event_names!r}")
        if response.streaming_kind == "sse" and self.code_model.options["enable-sse-reconnect"]:
            retval.append("")
            retval.append(
                "async def _reconnect(_last_event_id, _reconnect_delay):"
                if self.async_mode
                else "def _reconnect(_last_event_id, _reconnect_delay):"
            )
            retval.append("    _transport: Any = pipeline_response.context.transport")
            retval.append(f"    {'await ' if self.async_mode else ''}_transport.sleep(_reconnect_delay)")
            retval.append("    _update_sse_request_headers(_request, _last_event_id)")
            retval.append(
                f"    _reconnect_response = {self._call_method}self._client.send_request("
                "_request, stream=True, **kwargs)"
            )
            reconnect_status_codes = list(builder.success_status_codes)
            if 204 not in reconnect_status_codes:
                reconnect_status_codes.append(204)
            retval.extend(
                [
                    f"    {line}"
                    for line in self.handle_error_response(
                        builder,
                        response_name="_reconnect_response",
                        pipeline_response_name=(
                            "PipelineResponse(_request, _reconnect_response, pipeline_response.context)"
                        ),
                        success_status_codes=reconnect_status_codes,
                        stream_value=True,
                        response_read_name=("_read_sse_response_async" if self.async_mode else "_read_sse_response"),
                    )
                ]
            )
            retval.append("    return _reconnect_response")
            stream_kwargs.append("last_event_id=_last_event_id")
            stream_kwargs.append("reconnect_callback=_reconnect")
        unnamed_terminal_values = (
            [discriminator_value for discriminator_value, event in unnamed_discriminator[1] if event.is_terminal]
            if unnamed_discriminator is not None
            else []
        )
        if unnamed_terminal_values:
            discriminator_name = unnamed_discriminator[0]  # type: ignore[index]
            retval.append("")
            retval.append("def _is_terminal_event(_event):")
            retval.append(f"    if _event.event != {DEFAULT_SSE_EVENT_TYPE!r}:")
            retval.append("        return False")
            retval.append("    try:")
            retval.append("        _event_json = json.loads(_event.data)")
            retval.append("    except (TypeError, ValueError):")
            retval.append("        return False")
            retval.append(
                f"    return isinstance(_event_json, dict) "
                f"and _event_json.get({discriminator_name!r}) in {unnamed_terminal_values!r}"
            )
            stream_kwargs.append("terminal_event_predicate=_is_terminal_event")
        retval.append(
            f"deserialized: {stream_class}[{item_annotation}] = "
            f"{stream_class}({', '.join(stream_kwargs)})  # type: ignore"
        )
        retval.append("if cls:")
        retval.append("    return cls(pipeline_response, deserialized, {})  # type: ignore")
        retval.append("return deserialized")
        return retval

    def _handle_response_body(self, builder: OperationType) -> list[str]:
        retval: list[str] = []
        if builder.has_response_body or builder.any_response_has_headers:  # pylint: disable=too-many-nested-blocks
            if len(builder.responses) > 1:
                status_codes, res_headers, res_deserialization = [], [], []
                for status_code in builder.success_status_codes:
                    response = builder.get_response_from_status(status_code)  # type: ignore
                    if response.headers or response.type:
                        status_codes.append(status_code)
                        res_headers.append(self.response_headers(response))
                        res_deserialization.append(self.response_deserialization(builder, response))

                is_headers_same = _all_same(res_headers)
                is_deserialization_same = _all_same(res_deserialization)
                if is_deserialization_same:
                    if is_headers_same:
                        retval.extend(res_headers[0])
                        retval.extend(res_deserialization[0])
                        retval.append("")
                    else:
                        for status_code, headers in zip(status_codes, res_headers):
                            if headers:
                                retval.append(f"if response.status_code == {status_code}:")
                                retval.extend([f"    {line}" for line in headers])
                                retval.append("")
                        retval.extend(res_deserialization[0])
                        retval.append("")
                else:
                    for status_code, headers, deserialization in zip(status_codes, res_headers, res_deserialization):
                        retval.append(f"if response.status_code == {status_code}:")
                        retval.extend([f"    {line}" for line in headers])
                        retval.extend([f"    {line}" for line in deserialization])
                        retval.append("")
            else:
                retval.extend(self.response_headers_and_deserialization(builder, builder.responses[0]))
                retval.append("")
        return retval

    def handle_response(self, builder: OperationType) -> list[str]:
        retval: list[str] = ["response = pipeline_response.http_response"]
        retval.append("")
        retval.extend(self.handle_error_response(builder))
        retval.append("")
        if builder.has_structured_stream_response:
            retval.extend(self.handle_structured_stream_response(builder))
            return retval
        if builder.has_optional_return_type:
            retval.append("deserialized = None")
        if builder.any_response_has_headers:
            retval.append("response_headers = {}")
        retval.extend(self._handle_response_body(builder))
        if (
            builder.has_optional_return_type
            or self.code_model.options["models-mode"]
            or self.code_model.generate_typeddict_only
        ):
            deserialized = "deserialized"
        else:
            deserialized = f"cast({builder.response_type_annotation(async_mode=self.async_mode)}, deserialized)"
        retval.append("if cls:")
        retval.append(
            "    return cls(pipeline_response, {}, {}){}".format(
                deserialized if builder.has_response_body else "None",
                "response_headers" if builder.any_response_has_headers else "{}",
                " # type: ignore",
            )
        )
        if builder.has_response_body and any(
            response.is_stream_response or response.type for response in builder.responses
        ):
            retval.append("")
            retval.append(f"return {deserialized}  # type: ignore")
        if builder.request_builder.method == "HEAD" and self.code_model.options["head-as-boolean"]:
            retval.append("return 200 <= response.status_code <= 299")
        return retval

    def error_map(self, builder: OperationType) -> list[str]:
        retval = ["error_map: MutableMapping = {"]
        # Always map the standard status codes to their dedicated azure-core error
        # type so ``map_error`` raises the correct semantic error, even when a
        # customized error model (single, ranged, or default) covers them. The
        # customized error body is still deserialized in ``handle_error_response``
        # for the generic ``HttpResponseError`` fallback.
        retval.append(
            "    401: ClientAuthenticationError, 404: ResourceNotFoundError, 409: ResourceExistsError, "
            "304: ResourceNotModifiedError"
        )
        retval.append("}")
        if builder.has_etag:
            retval.extend(
                [
                    "if match_condition == MatchConditions.IfNotModified:",
                    "    error_map[412] = ResourceModifiedError",
                    "elif match_condition == MatchConditions.IfPresent:",
                    "    error_map[412] = ResourceNotFoundError",
                    "elif match_condition == MatchConditions.IfMissing:",
                    "    error_map[412] = ResourceExistsError",
                ]
            )
        retval.append("error_map.update(kwargs.pop('error_map', {}) or {})")
        return retval

    @property
    def _call_method(self) -> str:
        return "await " if self.async_mode else ""


class OperationSerializer(_OperationSerializer[Operation]): ...


############################## PAGING OPERATIONS ##############################

PagingOperationType = TypeVar("PagingOperationType", bound=Union[PagingOperation, LROPagingOperation])


class _PagingOperationSerializer(_OperationSerializer[PagingOperationType]):

    def serialize_path(self, builder: PagingOperationType) -> list[str]:
        return self.parameter_serializer.serialize_path(builder.parameters.path, self.serializer_name)

    def decorators(self, builder: PagingOperationType) -> list[str]:
        """Decorators for the method"""
        retval: list[str] = []
        if builder.is_overload:
            return ["@overload"]
        if self.code_model.options["tracing"] and builder.want_tracing:
            retval.append("@distributed_trace")
        if self._api_version_validation(builder):
            retval.append(self._api_version_validation(builder))
        return retval

    def call_next_link_request_builder(self, builder: PagingOperationType) -> list[str]:
        if builder.next_request_builder:
            request_builder = builder.next_request_builder
            template_url = None
        else:
            request_builder = builder.request_builder
            template_url = "next_link"

        request_builder = builder.next_request_builder or builder.request_builder
        if builder.next_request_builder:
            return self._call_request_builder_helper(
                builder,
                request_builder,
                template_url=template_url,
                is_next_request=True,
            )
        retval: list[str] = []
        query_str = ""
        next_link_str = "next_link"
        try:
            api_version_param = next(
                p for p in builder.client.parameters if p.is_api_version and p.location == ParameterLocation.QUERY
            )
            retval.append("# make call to next link with the client's api-version")
            retval.append("_parsed_next_link = urllib.parse.urlparse(next_link)")
            retval.extend(
                [
                    "_next_request_params = case_insensitive_dict({",
                    "    key: [urllib.parse.quote(v) for v in value]"
                    "    for key, value in urllib.parse.parse_qs(_parsed_next_link.query).items()"
                    "})",
                ]
            )
            api_version = api_version_param.full_client_name
            retval.append(f'_next_request_params["api-version"] = {api_version}')
            if builder.next_link_reinjected_parameters:
                for param in builder.next_link_reinjected_parameters:
                    if param.location == ParameterLocation.QUERY:
                        retval.extend(
                            self.parameter_serializer.serialize_query_header(
                                param,
                                "next_request_params",
                                self.serializer_name,
                                self.code_model.is_legacy,
                            )
                        )
            query_str = ", params=_next_request_params"
            next_link_str = "urllib.parse.urljoin(next_link, _parsed_next_link.path)"
        except StopIteration:
            pass

        header_str = ", headers=_headers"
        retval.append(f'_request = HttpRequest("{builder.next_link_verb}", {next_link_str}{header_str}{query_str})')
        retval.extend(self._postprocess_http_request(builder, "_request.url"))

        return retval

    def _prepare_request_callback(self, builder: PagingOperationType) -> list[str]:
        retval: list[str] = []
        # The json model body must be constructed before `_initialize_overloads`
        # serializes it into the request content, and outside `prepare_request` so
        # the closure doesn't treat `body` as an unbound local.
        if is_json_model_type(builder.parameters):
            retval.extend(_serialize_json_model_body(builder.parameters.body_parameter, builder.parameters.parameters))
        retval.extend(self._initialize_overloads(builder))
        if builder.has_continuation_token:
            retval.append(f"def prepare_request({builder.next_variable_name}=None):")
            retval.extend([f"    {line}" for line in self.call_request_builder(builder, is_paging=True)])
        else:
            retval.append("def prepare_request(next_link=None):")
            retval.append("    if not next_link:")
            retval.extend([f"        {line}" for line in self.call_request_builder(builder, is_paging=True)])
            retval.append("")
            retval.append("    else:")
            retval.extend([f"        {line}" for line in self.call_next_link_request_builder(builder)])
            if not builder.next_request_builder and self.code_model.is_legacy:
                retval.append('        _request.method = "GET"')
            else:
                retval.append("")
        retval.append("    return _request")
        return retval

    @property
    def _function_def(self) -> str:
        return "def"

    def _extract_data_callback(  # pylint: disable=too-many-statements,too-many-branches
        self, builder: PagingOperationType
    ) -> list[str]:
        retval = [f"{'async ' if self.async_mode else ''}def extract_data(pipeline_response):"]
        response = builder.responses[0]
        if builder.is_xml_paging:
            deserialized = "ET.fromstring(pipeline_response.http_response.text())"
        else:
            deserialized = "pipeline_response.http_response.json()"
        if self.code_model.options["models-mode"] == "msrest":
            suffix = ".http_response" if hasattr(builder, "initial_operation") else ""
            deserialize_type = response.serialization_type(serialize_namespace=self.serialize_namespace)
            pylint_disable = "  # pylint: disable=protected-access"
            if isinstance(response.type, ModelType) and not response.type.internal:
                deserialize_type = f'"{response.serialization_type(serialize_namespace=self.serialize_namespace)}"'
                pylint_disable = ""
            deserialized = (
                f"self._deserialize(\n    {deserialize_type},{pylint_disable}\n    pipeline_response{suffix}\n)"
            )
            retval.append(f"    deserialized = {deserialized}")
        elif self.code_model.options["models-mode"] == "dpg":
            # we don't want to generate paging models for DPG
            retval.append(f"    deserialized = {deserialized}")
        else:
            retval.append(f"    deserialized = {deserialized}")
        item_name = builder.item_name
        if self.code_model.options["models-mode"] == "msrest":
            access = f".{item_name}"
        elif builder.is_xml_paging:
            # For XML, use .find() to navigate the element tree
            item_name_array = item_name.split(".")
            access = "".join([f'.find("{i}")' for i in item_name_array])
        else:
            item_name_array = item_name.split(".")
            access = (
                "".join([f'.get("{i}", {{}})' for i in item_name_array[:-1]]) + f'.get("{item_name_array[-1]}", [])'
            )
        pylint_disable = ""
        if self.code_model.options["models-mode"] == "dpg":
            is_item_typed_dict_only = isinstance(builder.item_type, ModelType) and builder.item_type.is_typed_dict_only
            if is_item_typed_dict_only:
                # Typed-dict-only models skip deserialization — return raw JSON items
                list_of_elem_deserialized = [f"deserialized{access}"]
            else:
                item_type = builder.item_type.type_annotation(
                    is_operation_file=True, serialize_namespace=self.serialize_namespace
                )
                pylint_disable = (
                    "  # pylint: disable=protected-access" if getattr(builder.item_type, "internal", False) else ""
                )
                list_of_elem_deserialized = [
                    "_deserialize(",
                    f"{item_type},{pylint_disable}",
                    f"deserialized{access},",
                    ")",
                ]
        else:
            list_of_elem_deserialized = [f"deserialized{access}"]
        list_of_elem_deserialized_str = "\n    ".join(list_of_elem_deserialized)
        retval.append(f"    list_of_elem = {list_of_elem_deserialized_str}")
        retval.append("    if cls:")
        retval.append("        list_of_elem = cls(list_of_elem) # type: ignore")

        cont_token_expr: Optional[str] = None  # For XML, we need to extract find() result first
        if builder.has_continuation_token:
            location = builder.continuation_token.get("output", {}).get("location")
            wire_name = builder.continuation_token.get("output", {}).get("wireName") or ""
            if location == "header":
                cont_token_property = f'pipeline_response.http_response.headers.get("{wire_name}") or None'
            elif builder.is_xml_paging:
                wire_name_array = wire_name.split(".")
                wire_name_call = "".join([f'.find("{i}")' for i in wire_name_array])
                cont_token_expr = f"deserialized{wire_name_call}"
                cont_token_property = "_cont_token_elem.text if _cont_token_elem is not None else None"
            else:
                wire_name_array = wire_name.split(".")
                wire_name_call = (
                    "".join([f'.get("{i}", {{}})' for i in wire_name_array[:-1]]) + f'.get("{wire_name_array[-1]}")'
                )
                cont_token_property = f"deserialized{wire_name_call} or None"
        else:
            next_link_name = builder.next_link_name
            if not next_link_name:
                cont_token_property = "None"
            elif self.code_model.options["models-mode"] == "msrest":
                cont_token_property = f"deserialized.{next_link_name} or None"
            elif builder.is_xml_paging:
                next_link_name_array = next_link_name.split(".")
                access = "".join([f'.find("{i}")' for i in next_link_name_array])
                cont_token_expr = f"deserialized{access}"
                cont_token_property = "_cont_token_elem.text if _cont_token_elem is not None else None"
            elif builder.next_link_is_nested:
                next_link_name_array = next_link_name.split(".")
                access = (
                    "".join([f'.get("{i}", {{}})' for i in next_link_name_array[:-1]])
                    + f'.get("{next_link_name_array[-1]}")'
                )
                cont_token_property = f"deserialized{access} or None"
            else:
                cont_token_property = f'deserialized.get("{next_link_name}") or None'
        list_type = "AsyncList" if self.async_mode else "iter"
        if cont_token_expr:
            retval.append(f"    _cont_token_elem = {cont_token_expr}")
        retval.append(f"    return {cont_token_property}, {list_type}(list_of_elem)")
        return retval

    def _get_next_callback(self, builder: PagingOperationType) -> list[str]:
        retval = [f"{'async ' if self.async_mode else ''}def get_next({builder.next_variable_name}=None):"]
        retval.append(f"    _request = prepare_request({builder.next_variable_name})")
        retval.append("")
        retval.extend([f"    {l}" for l in self.make_pipeline_call(builder)])
        retval.append("    response = pipeline_response.http_response")
        retval.append("")
        retval.extend([f"    {line}" for line in self.handle_error_response(builder)])
        retval.append("")
        retval.append("    return pipeline_response")
        return retval

    def set_up_params_for_pager(self, builder: PagingOperationType) -> list[str]:
        retval = []
        retval.extend(self.error_map(builder))
        retval.extend(self._prepare_request_callback(builder))
        retval.append("")
        retval.extend(self._extract_data_callback(builder))
        retval.append("")
        retval.extend(self._get_next_callback(builder))
        return retval


class PagingOperationSerializer(_PagingOperationSerializer[PagingOperation]): ...


############################## LRO OPERATIONS ##############################

LROOperationType = TypeVar("LROOperationType", bound=Union[LROOperation, LROPagingOperation])


class _LROOperationSerializer(_OperationSerializer[LROOperationType]):
    def serialize_path(self, builder: LROOperationType) -> list[str]:
        return self.parameter_serializer.serialize_path(builder.parameters.path, self.serializer_name)

    def initial_call(self, builder: LROOperationType) -> list[str]:
        retval = [
            f"polling: Union[bool, {builder.get_base_polling_method(self.async_mode)}] = kwargs.pop('polling', True)",
        ]
        retval.append("lro_delay = kwargs.pop(")
        retval.append("    'polling_interval',")
        retval.append("    self._config.polling_interval")
        retval.append(")")
        retval.append("cont_token: Optional[str] = kwargs.pop('continuation_token', None)")
        retval.append("if cont_token is None:")
        retval.append(
            f"    raw_result = {self._call_method}self.{builder.initial_operation.name}("
            f"{'' if any(rsp.type for rsp in builder.initial_operation.responses) else '  # type: ignore'}"
        )
        retval.extend(
            [f"        {parameter.client_name}={parameter.client_name}," for parameter in builder.parameters.method]
        )
        retval.append("        cls=lambda x,y,z: x,")
        retval.append("        headers=_headers,")
        retval.append("        params=_params,")
        retval.append("        **kwargs")
        retval.append("    )")
        retval.append(f"    {'await ' if self.async_mode else ''}raw_result.http_response.read() # type: ignore")

        retval.append("kwargs.pop('error_map', None)")
        return retval

    def return_lro_poller(self, builder: LROOperationType) -> list[str]:
        retval = []
        metadata_argument = "lro_metadata=lro_metadata," if builder.lro_metadata else ""
        if builder.lro_metadata:
            retval.extend(["lro_metadata = _LroMetadata(", "    status_metadata={"])
            for name, path in builder.status_metadata:
                retval.append(f"        {name!r}: {path!r},")
            deserialize = "value"
            deserialize_comment = ""
            if (
                (builder.status_metadata or builder.operation_id_path)
                and builder.status_monitor_type
                and builder.metadata_uses_models
            ):
                if self.code_model.options["models-mode"] == "msrest":
                    serialization_type = builder.status_monitor_type.serialization_type(
                        serialize_namespace=self.serialize_namespace
                    )
                    # The msrest deserializer looks public models up by name; an internal model is
                    # passed as the class itself, as the paging deserializer does.
                    monitor_type = builder.status_monitor_type
                    if isinstance(monitor_type, ModelType) and monitor_type.internal:
                        deserialize_comment = "  # pylint: disable=protected-access"
                    else:
                        serialization_type = repr(serialization_type)
                    deserialize = f"self._deserialize({serialization_type}, value)"
                elif self.code_model.options["models-mode"] == "dpg":
                    annotation = builder.status_monitor_type.type_annotation(
                        serialize_namespace=self.serialize_namespace, is_operation_file=True
                    )
                    deserialize = f"_deserialize({annotation}, value)"
                    if isinstance(builder.status_monitor_type, ModelType) and builder.status_monitor_type.internal:
                        deserialize_comment = "  # pylint: disable=protected-access"
            retval.extend(
                [
                    "    },",
                    f"    deserialize_monitor=lambda value: {deserialize},{deserialize_comment}",
                    f"    operation_id_path={builder.operation_id_path!r},",
                    *(
                        [
                            "    status_wire_paths={",
                            *[f"        {name!r}: {path!r}," for name, path in builder.status_wire_paths],
                            "    },",
                            f"    operation_id_wire_path={builder.operation_id_wire_path!r},",
                        ]
                        if builder.metadata_uses_models
                        and (builder.status_wire_paths or builder.operation_id_wire_path)
                        else []
                    ),
                    f"    operation_id_uri={builder.lro_metadata.get('operationIdUri')!r},",
                    f"    initial_response_is_monitor={builder.lro_metadata['initialResponseIsMonitor']!r},",
                    ")",
                ]
            )
        lro_options_str = (
            "lro_options={'final-state-via': '" + builder.lro_options["final-state-via"] + "'},"
            if builder.lro_options
            else ""
        )
        path_format_arguments_str = ""
        if builder.parameters.path:
            path_format_arguments_str = "path_format_arguments=path_format_arguments,"
            retval.extend(self.serialize_path(builder))
            retval.append("")
        retval.extend(
            [
                "if polling is True:",
                f"    polling_method: {builder.get_base_polling_method(self.async_mode)} "
                + f"= cast({builder.get_base_polling_method(self.async_mode)}, "
                f"{builder.get_polling_method(self.async_mode)}(",
                "        lro_delay,",
                f"        {metadata_argument}",
                f"        {lro_options_str}",
                f"        {path_format_arguments_str}",
                "        **kwargs",
                "))",
            ]
        )
        retval.append(
            f"elif polling is False: polling_method = cast({builder.get_base_polling_method(self.async_mode)}, "
            f"{builder.get_no_polling_method(self.async_mode)}())"
        )
        retval.append("else: polling_method = polling")
        retval.append("if cont_token:")
        retval.append(f"    return {builder.get_poller_with_response_type(self.async_mode)}.from_continuation_token(")
        retval.append("        polling_method=polling_method,")
        retval.append("        continuation_token=cont_token,")
        retval.append("        client=self._client,")
        retval.append("        deserialization_callback=get_long_running_output" + ("," if metadata_argument else ""))
        if metadata_argument:
            retval.append(f"        {metadata_argument}")
        retval.append("    )")
        retval.append(f"return {builder.get_poller_with_response_type(self.async_mode)}(")
        if metadata_argument:
            retval.extend(
                [
                    "    self._client,",
                    "    raw_result,  # type: ignore",
                    "    get_long_running_output,",
                    "    polling_method,",
                    f"    {metadata_argument}",
                ]
            )
        else:
            retval.append("    self._client, raw_result, get_long_running_output, polling_method  # type: ignore")
        retval.append("    )")
        return retval

    def get_long_running_output(self, builder: LROOperationType) -> list[str]:
        pylint_disable = ""
        if not builder.lro_response:
            pylint_disable = "  # pylint: disable=inconsistent-return-statements"
        retval = [f"def get_long_running_output(pipeline_response):{pylint_disable}"]
        if builder.lro_response:
            if builder.lro_response.headers:
                retval.append("    response_headers = {}")
            if (
                not self.code_model.options["models-mode"]
                or self.code_model.options["models-mode"] == "dpg"
                or builder.lro_response.headers
            ):
                retval.append("    response = pipeline_response.http_response")
            retval.extend(
                [f"    {line}" for line in self.response_headers_and_deserialization(builder, builder.lro_response)]
            )
        retval.append("    if cls:")
        retval.append(
            "        return cls(pipeline_response, {}, {}){}".format(
                ("deserialized" if builder.lro_response and builder.lro_response.type else "None"),
                ("response_headers" if builder.lro_response and builder.lro_response.headers else "{}"),
                " # type: ignore",
            )
        )
        if builder.lro_response and builder.lro_response.type:
            retval.append("    return deserialized")
        return retval


class LROOperationSerializer(_LROOperationSerializer[LROOperation]): ...


############################## LRO PAGING OPERATIONS ##############################


class LROPagingOperationSerializer(
    _LROOperationSerializer[LROPagingOperation],
    _PagingOperationSerializer[LROPagingOperation],
):
    @property
    def _call_method(self) -> str:
        return "await " if self.async_mode else ""

    @property
    def _function_def(self) -> str:
        return "async def" if self.async_mode else "def"

    def get_long_running_output(self, builder: LROPagingOperation) -> list[str]:
        retval = ["def get_long_running_output(pipeline_response):"]
        retval.append(f"    {self._function_def} internal_get_next({builder.next_variable_name}=None):")
        retval.append(f"        if {builder.next_variable_name} is None:")
        retval.append("            return pipeline_response")
        retval.append(f"        return {self._call_method}get_next({builder.next_variable_name})")
        retval.append("")
        retval.append(f"    return {builder.get_pager(self.async_mode)}(")
        retval.append("        internal_get_next, extract_data")
        retval.append("    )")
        return retval

    def decorators(self, builder: LROPagingOperation) -> list[str]:
        """Decorators for the method"""
        return _LROOperationSerializer.decorators(self, builder)  # type: ignore


def get_operation_serializer(
    builder: Operation,
    code_model,
    async_mode: bool,
    client_namespace: str,
) -> Union[
    OperationSerializer,
    PagingOperationSerializer,
    LROOperationSerializer,
    LROPagingOperationSerializer,
]:
    ret_cls: Union[
        Type[OperationSerializer],
        Type[PagingOperationSerializer],
        Type[LROOperationSerializer],
        Type[LROPagingOperationSerializer],
    ] = OperationSerializer
    if builder.operation_type == "lropaging":
        ret_cls = LROPagingOperationSerializer
    elif builder.operation_type == "lro":
        ret_cls = LROOperationSerializer
    elif builder.operation_type == "paging":
        ret_cls = PagingOperationSerializer
    return ret_cls(code_model, async_mode, client_namespace)
