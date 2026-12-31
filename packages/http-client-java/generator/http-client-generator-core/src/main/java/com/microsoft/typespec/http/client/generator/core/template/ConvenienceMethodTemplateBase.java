// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.template;

import static com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType.BOOLEAN;
import static com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType.BYTE;
import static com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType.CHAR;
import static com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType.DOUBLE;
import static com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType.FLOAT;
import static com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType.INT;
import static com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType.LONG;

import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.RequestParameterLocation;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.Annotation;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ArrayType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodParameter;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodSseMetadata;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModel;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModelProperty;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ConvenienceMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.EnumType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.GenericType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.IType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.IterableType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.MapType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.MethodPageDetails;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ParameterMapping;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ParameterSynthesizedOrigin;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ParameterTransformation;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ParameterTransformations;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodParameter;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaBlock;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaClass;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaJavadocComment;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaType;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaVisibility;
import com.microsoft.typespec.http.client.generator.core.template.util.ModelTemplateHeaderHelper;
import com.microsoft.typespec.http.client.generator.core.util.ClientModelUtil;
import com.microsoft.typespec.http.client.generator.core.util.CodeNamer;
import com.microsoft.typespec.http.client.generator.core.util.CollectionFormat;
import com.microsoft.typespec.http.client.generator.core.util.ExperimentalAnnotationUtil;
import com.microsoft.typespec.http.client.generator.core.util.MethodUtil;
import com.microsoft.typespec.http.client.generator.core.util.SseUtil;
import com.microsoft.typespec.http.client.generator.core.util.TemplateUtil;
import java.lang.reflect.ParameterizedType;
import java.lang.reflect.Type;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collection;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Objects;
import java.util.Set;
import java.util.TreeMap;
import java.util.function.BiFunction;
import java.util.function.Consumer;
import java.util.function.Function;
import java.util.stream.Collectors;

abstract class ConvenienceMethodTemplateBase {

    // Name of the static ObjectSerializer member used for XML serialization on the convenience client.
    static final String XML_SERIALIZER_MEMBER_NAME = "XML_SERIALIZER";

    protected ConvenienceMethodTemplateBase() {
    }

    /**
     * Whether XML serialization via an explicit {@link com.azure.core.util.serializer.ObjectSerializer} is supported.
     * It is only required for the azure-core (v1) data-plane flavor; management (Fluent) and vanilla clients, as well
     * as
     * the azure-core v2 / clientcore flavor, are excluded.
     *
     * @return whether XML serialization via an explicit serializer is supported.
     */
    static boolean isXmlSerializationSupported() {
        JavaSettings settings = JavaSettings.getInstance();
        return settings.isAzureV1() && settings.isDataPlaneClient();
    }

    /**
     * Whether the given payload type is serialized/deserialized as a model when the payload is XML. Raw binary payloads
     * ({@code byte[]}, {@code Base64Url}, {@link com.azure.core.util.BinaryData}) are passed through as-is and do not
     * involve model serialization, so the XML {@link com.azure.core.util.serializer.ObjectSerializer} must not be used
     * for them.
     *
     * @param type the payload (request body or response body) type.
     * @return whether the type is serialized as a model.
     */
    static boolean isXmlSerializableType(IType type) {
        return type != null
            && type != ClassType.BINARY_DATA
            && type != ArrayType.BYTE_ARRAY
            && type != ClassType.BASE_64_URL;
    }

    /**
     * Whether the XML {@link com.azure.core.util.serializer.ObjectSerializer} overload should be used for the given
     * MIME type and payload type. XML serialization via an explicit serializer is only required for the azure-core (v1)
     * data-plane flavor, and only when the payload is an actual model (not a raw binary payload).
     *
     * @param mimeType the MIME type.
     * @param type the payload (request body or response body) type.
     * @return whether to use the XML serializer overload of {@code toObject}/{@code fromObject}.
     */
    static boolean useXmlObjectSerializer(SupportedMimeType mimeType, IType type) {
        return mimeType == SupportedMimeType.XML && isXmlSerializationSupported() && isXmlSerializableType(type);
    }

    /**
     * The additional argument (e.g. {@code ", SERIALIZER"}) to append to {@code toObject}/{@code fromObject} calls when
     * the XML serializer overload should be used, or an empty string otherwise.
     *
     * @param mimeType the MIME type.
     * @param type the payload (request body or response body) type.
     * @return the serializer argument, possibly empty.
     */
    static String xmlSerializerArgument(SupportedMimeType mimeType, IType type) {
        return useXmlObjectSerializer(mimeType, type) ? ", " + XML_SERIALIZER_MEMBER_NAME : "";
    }

    /**
     * Whether any of the convenience methods requires XML serialization (request or response). Used to decide whether
     * the convenience client needs a static XML serializer member. Only applicable to the azure-core (v1) data-plane
     * flavor.
     *
     * @param convenienceMethods the convenience methods on the client.
     * @return whether a static XML serializer member is required.
     */
    public boolean useXmlSerializerMember(Collection<ConvenienceMethod> convenienceMethods) {
        if (!isXmlSerializationSupported() || convenienceMethods == null) {
            return false;
        }
        for (ConvenienceMethod convenienceMethod : convenienceMethods) {
            if (!isMethodIncluded(convenienceMethod)) {
                continue;
            }
            ProxyMethod proxyMethod = convenienceMethod.getProtocolMethod().getProxyMethod();
            // getResponseKnownMimeType simply parses a MIME string, so it is reused here for the request content type.
            String requestContentType = proxyMethod.getRequestContentType();
            boolean xmlRequest = requestContentType != null
                && SupportedMimeType.getResponseKnownMimeType(List.of(requestContentType)) == SupportedMimeType.XML;
            Set<String> responseContentTypes = proxyMethod.getResponseContentTypes();
            boolean xmlResponse = responseContentTypes != null
                && !responseContentTypes.isEmpty()
                && SupportedMimeType.getResponseKnownMimeType(responseContentTypes) == SupportedMimeType.XML;
            if (!xmlRequest && !xmlResponse) {
                continue;
            }
            // Inspect the convenience method body types (models), not the protocol method (which uses BinaryData). The
            // XML serializer is only needed when an actual model is serialized/deserialized as XML.
            for (ClientMethod method : convenienceMethod.getConvenienceMethods()) {
                if (!isMethodIncluded(method)) {
                    continue;
                }
                if (xmlResponse && isXmlSerializableType(getConvenienceResponseBodyType(method))) {
                    return true;
                }
                if (xmlRequest && isXmlSerializableType(getConvenienceRequestBodyType(method))) {
                    return true;
                }
            }
        }
        return false;
    }

    /**
     * Gets the (unwrapped) response body type of a convenience method, peeling reactive and response wrappers such as
     * {@code Mono}, {@code Response}, {@code ResponseBase}, {@code PagedIterable} and {@code PagedFlux}.
     *
     * @param method the convenience method.
     * @return the response body type.
     */
    protected static IType getConvenienceResponseBodyType(ClientMethod method) {
        IType type = method.getReturnValue().getType();
        while (type instanceof GenericType) {
            GenericType genericType = (GenericType) type;
            String name = genericType.getName();
            IType[] typeArguments = genericType.getTypeArguments();
            if ((ClassType.MONO.getName().equals(name)
                || ClassType.FLUX.getName().equals(name)
                || ClassType.RESPONSE.getName().equals(name)
                || ClassType.PAGED_ITERABLE.getName().equals(name)
                || ClassType.PAGED_FLUX.getName().equals(name)) && typeArguments.length >= 1) {
                type = typeArguments[0];
            } else if ((ClassType.RESPONSE_BASE.getName().equals(name)
                || ClassType.PAGED_RESPONSE_BASE.getName().equals(name)) && typeArguments.length >= 2) {
                type = typeArguments[1];
            } else {
                break;
            }
        }
        return type;
    }

    /**
     * Whether the convenience method returns the significant response headers as a strongly-typed model (opt-in via
     * the "responseHeadersAsModel" client option). In this case the model has no serialization and is constructed
     * directly from the response headers.
     *
     * @param method the convenience method.
     * @return whether the convenience method returns response headers as a strongly-typed model.
     */
    protected static boolean isResponseHeadersAsModel(ClientMethod method) {
        final IType bodyType = getConvenienceResponseBodyType(method);
        if (bodyType instanceof ClassType) {
            final ClientModel model = ClientModelUtil.getClientModel(((ClassType) bodyType).getName());
            return model != null && model.isStronglyTypedHeader();
        }
        return false;
    }

    protected static boolean isResponseBase(IType type) {
        return type instanceof GenericType && ClassType.RESPONSE_BASE.getName().equals(((GenericType) type).getName());
    }

    protected static GenericType getResponseBaseType(IType type) {
        if (type instanceof GenericType && ClassType.MONO.getName().equals(((GenericType) type).getName())) {
            type = ((GenericType) type).getTypeArguments()[0];
        }
        return isResponseBase(type) ? (GenericType) type : null;
    }

    protected static String getBodylessResponseCondition(ClientMethod protocolMethod) {
        return protocolMethod.getProxyMethod()
            .getResponseBodylessStatusCodes()
            .stream()
            .map(status -> "protocolMethodResponse.getStatusCode() == " + status)
            .collect(Collectors.joining(" || "));
    }

    protected static String expressionConvertFromBinaryData(IType responseBodyType, IType rawType,
        String invocationExpression, Set<String> mediaTypes, Set<GenericType> typeReferenceStaticClasses) {
        if (responseBodyType == ClassType.BINARY_DATA) {
            return invocationExpression;
        }
        SupportedMimeType mimeType = SupportedMimeType.getResponseKnownMimeType(mediaTypes);
        String serializerArgument = xmlSerializerArgument(mimeType, responseBodyType);
        switch (mimeType) {
            case TEXT:
                if (responseBodyType == ArrayType.BYTE_ARRAY) {
                    return invocationExpression + ".toBytes()";
                }
                String basicText = invocationExpression + ".toString()";
                if (isStringEncodedBoolean(rawType) || isStringEncodedBoolean(responseBodyType)) {
                    return "Boolean.parseBoolean(" + basicText + ")";
                }
                if (!rawType.isNullable()) {
                    return wrapPrimitiveMimeTypeText(basicText, (PrimitiveType) rawType);
                }
                return basicText;

            case BINARY:
                return invocationExpression;

            default:
                if (mimeType == SupportedMimeType.JSON
                    && (isStringEncodedBoolean(rawType) || isStringEncodedBoolean(responseBodyType))) {
                    return "java.util.Optional.ofNullable(" + invocationExpression
                        + ".toObject(String.class)).map(Boolean::parseBoolean).orElse(null)";
                }
                if (responseBodyType instanceof EnumType) {
                    IType elementType = ((EnumType) responseBodyType).getElementType();
                    return String.format("%1$s.from%2$s(%3$s.toObject(%2$s.class%4$s))", responseBodyType, elementType,
                        invocationExpression, serializerArgument);
                } else if (responseBodyType instanceof GenericType) {
                    typeReferenceStaticClasses.add((GenericType) responseBodyType);
                    return String.format("%2$s.toObject(%1$s%3$s)",
                        TemplateUtil.getTypeReferenceCreation(responseBodyType), invocationExpression,
                        serializerArgument);
                } else if (responseBodyType == ArrayType.BYTE_ARRAY) {
                    if (rawType == ClassType.BASE_64_URL) {
                        return invocationExpression + ".toObject(" + ClassType.BASE_64_URL.getName() + ".class"
                            + serializerArgument + ").decodedBytes()";
                    } else {
                        return invocationExpression + ".toObject(byte[].class" + serializerArgument + ")";
                    }
                } else {
                    return String.format("%2$s.toObject(%1$s.class%3$s)", responseBodyType.asNullable(),
                        invocationExpression, serializerArgument);
                }
        }
    }

    static boolean isStringEncodedBoolean(IType type) {
        return type != null && type.asNullable() == ClassType.BOOLEAN_AS_STRING;
    }

    /**
     * Gets the client type of the request body (BODY location) parameter of a convenience method, or {@code null} if
     * the method has no request body.
     *
     * @param method the convenience method.
     * @return the request body type, or {@code null}.
     */
    private static IType getConvenienceRequestBodyType(ClientMethod method) {
        return method.getMethodParameters()
            .stream()
            .filter(p -> p.getRequestParameterLocation() == RequestParameterLocation.BODY)
            .map(ClientMethodParameter::getClientType)
            .findFirst()
            .orElse(null);
    }

    public void write(ConvenienceMethod convenienceMethodObj, JavaClass classBlock,
        Set<GenericType> typeReferenceStaticClasses) {
        if (!isMethodIncluded(convenienceMethodObj)) {
            return;
        }

        ClientMethod protocolMethod = convenienceMethodObj.getProtocolMethod();
        List<ClientMethod> convenienceMethods = convenienceMethodObj.getConvenienceMethods()
            .stream()
            .filter(this::isMethodIncluded)
            .collect(Collectors.toList());
        convenienceMethods.forEach(convenienceMethod -> {
            // javadoc
            if (convenienceMethod.getSseMetadata() == null) {
                classBlock.javadocComment(comment -> ClientMethodTemplate.generateJavadoc(convenienceMethod, comment,
                    convenienceMethod.getProxyMethod(), false));
            } else {
                classBlock.javadocComment(comment -> writeSseJavadoc(convenienceMethod, comment));
            }

            addGeneratedAnnotation(classBlock);
            ExperimentalAnnotationUtil.write(classBlock, convenienceMethod.getApiMetadata());
            TemplateUtil.writeClientMethodServiceMethodAnnotation(convenienceMethod, classBlock);

            JavaVisibility methodVisibility = convenienceMethod.getMethodVisibilityInWrapperClient();

            // convenience method
            String methodDeclaration = String.format("%1$s %2$s(%3$s)", convenienceMethod.getReturnValue().getType(),
                getMethodName(convenienceMethod), convenienceMethod.getParametersDeclaration());
            classBlock.method(methodVisibility, null, methodDeclaration, methodBlock -> {
                if (convenienceMethod.getSseMetadata() == null) {
                    methodBlock.line("// Generated convenience method for " + getMethodName(protocolMethod));
                }

                writeMethodImplementation(protocolMethod, convenienceMethod, methodBlock, typeReferenceStaticClasses);
            });
        });
    }

    private void writeSseJavadoc(ClientMethod method, JavaJavadocComment comment) {
        ClientMethodSseMetadata metadata = method.getSseMetadata();
        String baseEventName = metadata.getEventType().getName();
        comment.description(method.getDescription());

        comment.paragraph("Events are polymorphic: see {@link " + baseEventName
            + "} for the known subtypes. Use a known subtype's {@code getValue()} to access its typed payload"
            + ". Unrecognized events expose only their names through {@link " + baseEventName
            + "#getEventName()}; their payloads are not available.");

        List<String> terminalEventNames = metadata.getTerminalEventNames();
        String terminalEvents = terminalEventNames.stream()
            .map(eventName -> "{@code " + eventName + "}")
            .collect(Collectors.joining(" or "));
        boolean reconnectEnabled = JavaSettings.getInstance().isSseReconnectEnabled();
        if (isMethodAsync(method)) {
            if (reconnectEnabled) {
                comment.paragraph((terminalEventNames.isEmpty()
                    ? ""
                    : "If received, the terminal " + terminalEvents + " event is emitted before the stream completes. ")
                    + "On end-of-stream without a terminal event or HTTP 204, the client automatically reconnects "
                    + "after the server-specified {@code retry} delay (default 3000 ms), sending "
                    + "{@code Last-Event-ID} when available. Transport and decoding failures are propagated through "
                    + "the reactive error path without reconnecting.");
            } else {
                comment.paragraph((terminalEventNames.isEmpty()
                    ? "The stream completes at end-of-stream. "
                    : "If received, the terminal " + terminalEvents + " event is emitted before the stream completes. ")
                    + "End-of-stream without a terminal event completes "
                    + "normally. Transport and decoding failures are propagated through the reactive error path. The "
                    + "client does not reconnect automatically.");
            }
        } else {
            comment.paragraph("Events are decoded lazily by a single iterator. Use try-with-resources to close the "
                + "stream when iteration ends early. The response is also closed on end-of-stream, a terminal event, "
                + "or an iteration failure. Closing the stream is idempotent and may throw {@link java.io.IOException}.");
            if (reconnectEnabled) {
                comment.paragraph((terminalEventNames.isEmpty()
                    ? ""
                    : "If received, the terminal " + terminalEvents
                        + " event is emitted before iteration ends. A failure while closing after a terminal event is "
                        + "reported by the next iterator access or explicit close, after the terminal event is delivered. ")
                    + "On end-of-stream without a terminal event or HTTP 204, the client automatically reconnects "
                    + "after the server-specified {@code retry} delay (default 3000 ms), sending "
                    + "{@code Last-Event-ID} when available. Transport and decoding failures are thrown during "
                    + "iteration without reconnecting.");
            } else {
                comment.paragraph((terminalEventNames.isEmpty()
                    ? "The stream completes at end-of-stream. "
                    : "If received, the terminal " + terminalEvents
                        + " event is emitted before iteration ends. A failure while closing after a terminal event is "
                        + "reported by the next iterator access or explicit close, after the terminal event is delivered. ")
                    + "End-of-stream without a terminal event completes normally. Transport and decoding failures are "
                    + "thrown during iteration. The client does not reconnect automatically.");
            }
        }

        for (ClientMethodParameter parameter : method.getMethodInputParameters()) {
            comment.param(parameter.getName(), parameter.getDescription());
        }
        comment.methodReturns((isMethodAsync(method) ? "A stream of typed " : "A closeable stream of typed ")
            + SseUtil.getStreamDescription(method) + " events");
    }

    /**
     * Write the implementation of the convenience method.
     *
     * @param protocolMethod the protocol method.
     * @param convenienceMethod the convenience method.
     * @param methodBlock the code block.
     */
    protected void writeMethodImplementation(ClientMethod protocolMethod, ClientMethod convenienceMethod,
        JavaBlock methodBlock, Set<GenericType> typeReferenceStaticClasses) {
        // matched parameters from convenience method to protocol method
        Map<MethodParameter, MethodParameter> parametersMap
            = findParametersForConvenienceMethod(convenienceMethod, protocolMethod);

        if (convenienceMethod.getSseMetadata() != null && JavaSettings.getInstance().isSseReconnectEnabled()) {
            writeReconnectingSseMethodImplementation(protocolMethod, convenienceMethod, methodBlock, parametersMap);
            return;
        }

        // RequestOptions
        boolean hasRequestOptionsParameter = convenienceMethod.getMethodInputParameters()
            .stream()
            .anyMatch(parameter -> parameter.getClientType() == ClassType.REQUEST_OPTIONS);
        if (hasRequestOptionsParameter) {
            methodBlock.line("requestOptions = requestOptions == null ? new RequestOptions() : requestOptions;");
        } else {
            createEmptyRequestOptions(methodBlock);
        }
        boolean hasHeaderCollectionParameter = parametersMap.keySet()
            .stream()
            .map(MethodParameter::getProxyMethodParameter)
            .filter(Objects::nonNull)
            .anyMatch(parameter -> parameter.getRequestParameterLocation() == RequestParameterLocation.HEADER
                && parameter.getHeaderCollectionPrefix() != null
                && !parameter.getHeaderCollectionPrefix().isEmpty()
                && parameter.getClientType() instanceof MapType);
        String requestOptionsForHeaders = "requestOptions";
        if (hasRequestOptionsParameter && hasHeaderCollectionParameter) {
            requestOptionsForHeaders = "requestOptionsLocal";
            methodBlock.line("RequestOptions requestOptionsLocal = requestOptions;");
        }

        // parameter transformation
        final ParameterTransformations transformations = convenienceMethod.getParameterTransformations();
        if (!transformations.isEmpty()) {
            transformations.asStream().forEach(d -> {
                ClientMethodParameter requestBodyClientParameter
                    = writeParameterTransformation(d, convenienceMethod, protocolMethod, methodBlock, parametersMap);
                if (requestBodyClientParameter != null && !requestBodyClientParameter.isRequired()) {
                    // protocol method parameter does not exist, set the parameter via RequestOptions
                    methodBlock.line("requestOptions.setBody(" + requestBodyClientParameter.getName() + ");");
                }
            });
        }

        writeValidationForVersioning(convenienceMethod, parametersMap.keySet(), methodBlock);

        boolean isJsonMergePatchOperation = protocolMethod != null
            && protocolMethod.getProxyMethod() != null
            && "application/merge-patch+json".equalsIgnoreCase(protocolMethod.getProxyMethod().getRequestContentType());
        Map<String, String> parameterExpressionsMap = new LinkedHashMap<>();
        boolean hasInitialContinuationToken = needsInitialContinuationToken(protocolMethod);
        String initialTokenExpression = "null";
        for (Map.Entry<MethodParameter, MethodParameter> entry : parametersMap.entrySet()) {
            MethodParameter parameter = entry.getKey();
            MethodParameter protocolParameter = entry.getValue();

            if (hasInitialContinuationToken
                && ClientMethodTemplateBase.isContinuationTokenParameter(protocolMethod,
                    parameter.getProxyMethodParameter())) {
                initialTokenExpression = parameter.getName();
            } else if (parameter.getProxyMethodParameter() != null
                && parameter.getProxyMethodParameter().getOrigin() == ParameterSynthesizedOrigin.CONTEXT) {
                // Context
                methodBlock.line(String.format("requestOptions.setContext(%s);", parameter.getName()));
            } else if (protocolParameter != null) {
                // protocol method parameter exists
                String expression = expressionConvertToType(parameter.getName(), parameter,
                    protocolMethod.getProxyMethod().getRequestContentType());
                parameterExpressionsMap.put(protocolParameter.getName(), expression);
            } else if (parameter.getProxyMethodParameter() != null) {
                // protocol method parameter does not exist, set the parameter via RequestOptions
                switch (parameter.getProxyMethodParameter().getRequestParameterLocation()) {
                    case HEADER:
                        writeHeader(parameter, requestOptionsForHeaders, methodBlock);
                        break;

                    case QUERY:
                        writeQueryParam(parameter, methodBlock);
                        break;

                    case BODY:
                        Consumer<JavaBlock> writeLine = javaBlock -> {
                            IType parameterType = parameter.getClientMethodParameter().getClientType();
                            String expression = expressionConvertToBinaryData(parameter.getName(),
                                parameter.getClientMethodParameter().getWireType(),
                                protocolMethod.getProxyMethod().getRequestContentType());

                            if (isJsonMergePatchOperation
                                && ClientModelUtil.isClientModel(parameterType)
                                && ClientModelUtil.isJsonMergePatchModel(
                                    ClientModelUtil.getClientModel(((ClassType) parameterType).getName()),
                                    JavaSettings.getInstance())) {
                                String variableName = writeParameterConversionExpressionWithJsonMergePatchEnabled(
                                    javaBlock, parameterType.toString(), parameter.getName(), expression);
                                addRequestCallback(javaBlock, variableName);
                            } else {
                                addRequestCallback(javaBlock, expression);
                            }
                        };
                        if (!parameter.getClientMethodParameter().isRequired()) {
                            methodBlock.ifBlock(parameter.getName() + " != null", writeLine);
                        } else {
                            writeLine.accept(methodBlock);
                        }
                        break;
                }
            }
        }

        // invocation with protocol method parameters and RequestOptions
        String invocationExpression = protocolMethod.getMethodInputParameters()
            .stream()
            .filter(p -> !protocolMethod.isPageStreamingType()
                || !protocolMethod.getMethodPageDetails().shouldHideParameter(p))
            .map(p -> {
                String parameterName = p.getName();
                String expression = parameterExpressionsMap.get(parameterName);
                IType parameterRawType = p.getRawType();
                if (isJsonMergePatchOperation
                    && ClientModelUtil.isClientModel(parameterRawType)
                    && RequestParameterLocation.BODY.equals(p.getRequestParameterLocation())
                    && ClientModelUtil.isJsonMergePatchModel(
                        ClientModelUtil.getClientModel(((ClassType) parameterRawType).getName()),
                        JavaSettings.getInstance())) {
                    ClientModel clientModel = ClientModelUtil.getClientModel(((ClassType) parameterRawType).getName());
                    // If it is polymorphic model, we need to enable json merge patch through root parent model
                    ClientModel rootParentModel = ClientModelUtil.getRootParent(clientModel);
                    IType rootParentModelType = rootParentModel.getType();

                    return writeParameterConversionExpressionWithJsonMergePatchEnabled(methodBlock,
                        rootParentModelType.toString(), parameterName, expression);
                } else {
                    return expression == null ? parameterName : expression;
                }
            })
            .collect(Collectors.joining(", "));
        if (hasInitialContinuationToken) {
            invocationExpression = initialTokenExpression + ", " + invocationExpression;
        }

        // write the invocation of protocol method, and related type conversion
        writeInvocationAndConversion(convenienceMethod, protocolMethod, invocationExpression, methodBlock,
            typeReferenceStaticClasses);
    }

    private void writeReconnectingSseMethodImplementation(ClientMethod protocolMethod, ClientMethod convenienceMethod,
        JavaBlock methodBlock, Map<MethodParameter, MethodParameter> parametersMap) {
        boolean isMultipartOperation = protocolMethod != null
            && protocolMethod.getProxyMethod() != null
            && "multipart/form-data".equalsIgnoreCase(protocolMethod.getProxyMethod().getRequestContentType());
        if (isMultipartOperation) {
            writeValidationForVersioning(convenienceMethod, parametersMap.keySet(), methodBlock);
            Set<String> usedNames = new HashSet<>(MethodUtil.getMethodVariableNames(convenienceMethod));
            String lastEventIdName = MethodUtil.getAvailableVariableName("lastEventId", usedNames);
            usedNames.add(lastEventIdName);
            String requestCallbackName = MethodUtil.getAvailableVariableName("httpRequest", usedNames);
            writeReconnectingSseMultipartInvocation(convenienceMethod, protocolMethod, lastEventIdName, methodBlock,
                lambdaBlock -> {
                    createEmptyRequestOptions(lambdaBlock);
                    final ParameterTransformations transformations = convenienceMethod.getParameterTransformations();
                    if (!transformations.isEmpty()) {
                        transformations.asStream().forEach(d -> {
                            ClientMethodParameter requestBodyClientParameter = writeParameterTransformation(d,
                                convenienceMethod, protocolMethod, lambdaBlock, parametersMap);
                            if (requestBodyClientParameter != null && !requestBodyClientParameter.isRequired()) {
                                lambdaBlock
                                    .line("requestOptions.setBody(" + requestBodyClientParameter.getName() + ");");
                            }
                        });
                    }
                    Map<String, String> parameterExpressionsMap = new LinkedHashMap<>();
                    for (Map.Entry<MethodParameter, MethodParameter> entry : parametersMap.entrySet()) {
                        MethodParameter parameter = entry.getKey();
                        MethodParameter protocolParameter = entry.getValue();
                        if (parameter.getProxyMethodParameter() != null
                            && parameter.getProxyMethodParameter().getOrigin() == ParameterSynthesizedOrigin.CONTEXT) {
                            lambdaBlock.line(String.format("requestOptions.setContext(%s);", parameter.getName()));
                        } else if (protocolParameter != null) {
                            String expression = expressionConvertToType(parameter.getName(), parameter,
                                protocolMethod.getProxyMethod().getRequestContentType());
                            parameterExpressionsMap.put(protocolParameter.getName(), expression);
                        } else if (parameter.getProxyMethodParameter() != null) {
                            switch (parameter.getProxyMethodParameter().getRequestParameterLocation()) {
                                case HEADER:
                                    writeHeader(parameter, "requestOptions", lambdaBlock);
                                    break;

                                case QUERY:
                                    writeQueryParam(parameter, lambdaBlock);
                                    break;

                                case BODY:
                                    Consumer<JavaBlock> writeLine = javaBlock -> {
                                        String expression = expressionConvertToBinaryData(parameter.getName(),
                                            parameter.getClientMethodParameter().getWireType(),
                                            protocolMethod.getProxyMethod().getRequestContentType());
                                        addRequestCallback(javaBlock, expression);
                                    };
                                    if (!parameter.getClientMethodParameter().isRequired()) {
                                        lambdaBlock.ifBlock(parameter.getName() + " != null", writeLine);
                                    } else {
                                        writeLine.accept(lambdaBlock);
                                    }
                                    break;

                                default:
                                    break;
                            }
                        }
                    }
                    lambdaBlock.ifBlock(lastEventIdName + " != null", ifBlock -> {
                        ifBlock
                            .ifBlock("!" + lastEventIdName + ".isEmpty()",
                                setBlock -> setBlock
                                    .line("requestOptions.setHeader(HttpHeaderName.fromString(\"Last-Event-ID\"), "
                                        + lastEventIdName + ");"))
                            .elseBlock(clearBlock -> clearBlock.line("requestOptions.addRequestCallback("
                                + requestCallbackName + " -> " + requestCallbackName
                                + ".getHeaders().remove(HttpHeaderName.fromString(\"Last-Event-ID\")));"));
                    });
                    String invocationExpression = protocolMethod.getMethodInputParameters().stream().map(p -> {
                        String parameterName = p.getName();
                        String expression = parameterExpressionsMap.get(parameterName);
                        return expression == null ? parameterName : expression;
                    }).collect(Collectors.joining(", "));
                    lambdaBlock
                        .methodReturn(String.format("%1$s(%2$s)", getMethodName(protocolMethod), invocationExpression));
                });
            return;
        }

        // parameter transformation (runs once up front)
        List<String> optionalBodyVariables = new ArrayList<>();
        final ParameterTransformations transformations = convenienceMethod.getParameterTransformations();
        if (!transformations.isEmpty()) {
            transformations.asStream().forEach(d -> {
                ClientMethodParameter requestBodyClientParameter
                    = writeParameterTransformation(d, convenienceMethod, protocolMethod, methodBlock, parametersMap);
                if (requestBodyClientParameter != null && !requestBodyClientParameter.isRequired()) {
                    optionalBodyVariables.add(requestBodyClientParameter.getName());
                }
            });
        }

        writeValidationForVersioning(convenienceMethod, parametersMap.keySet(), methodBlock);

        boolean isJsonMergePatchOperation = protocolMethod != null
            && protocolMethod.getProxyMethod() != null
            && "application/merge-patch+json".equalsIgnoreCase(protocolMethod.getProxyMethod().getRequestContentType());
        Map<String, String> parameterExpressionsMap = new LinkedHashMap<>();
        for (Map.Entry<MethodParameter, MethodParameter> entry : parametersMap.entrySet()) {
            MethodParameter parameter = entry.getKey();
            MethodParameter protocolParameter = entry.getValue();
            if (protocolParameter != null) {
                String expression = expressionConvertToType(parameter.getName(), parameter,
                    protocolMethod.getProxyMethod().getRequestContentType());
                parameterExpressionsMap.put(protocolParameter.getName(), expression);
            }
        }

        Set<String> usedNames = new HashSet<>(MethodUtil.getMethodVariableNames(convenienceMethod));
        String factoryName = MethodUtil.getAvailableVariableName("requestOptionsFactory", usedNames);
        usedNames.add(factoryName);
        String lastEventIdName = MethodUtil.getAvailableVariableName("lastEventId", usedNames);
        usedNames.add(lastEventIdName);
        String requestCallbackName = MethodUtil.getAvailableVariableName("httpRequest", usedNames);

        methodBlock.line("Function<String, RequestOptions> " + factoryName + " = " + lastEventIdName + " -> {");
        methodBlock.indent(() -> {
            createEmptyRequestOptions(methodBlock);
            for (String optionalBodyVar : optionalBodyVariables) {
                methodBlock.line("requestOptions.setBody(" + optionalBodyVar + ");");
            }
            for (Map.Entry<MethodParameter, MethodParameter> entry : parametersMap.entrySet()) {
                MethodParameter parameter = entry.getKey();
                MethodParameter protocolParameter = entry.getValue();
                if (parameter.getProxyMethodParameter() != null
                    && parameter.getProxyMethodParameter().getOrigin() == ParameterSynthesizedOrigin.CONTEXT) {
                    methodBlock.line(String.format("requestOptions.setContext(%s);", parameter.getName()));
                } else if (protocolParameter == null && parameter.getProxyMethodParameter() != null) {
                    switch (parameter.getProxyMethodParameter().getRequestParameterLocation()) {
                        case HEADER:
                            writeHeader(parameter, "requestOptions", methodBlock);
                            break;

                        case QUERY:
                            writeQueryParam(parameter, methodBlock);
                            break;

                        case BODY:
                            Consumer<JavaBlock> writeLine = javaBlock -> {
                                IType parameterType = parameter.getClientMethodParameter().getClientType();
                                String expression = expressionConvertToBinaryData(parameter.getName(),
                                    parameter.getClientMethodParameter().getWireType(),
                                    protocolMethod.getProxyMethod().getRequestContentType());

                                if (isJsonMergePatchOperation
                                    && ClientModelUtil.isClientModel(parameterType)
                                    && ClientModelUtil.isJsonMergePatchModel(
                                        ClientModelUtil.getClientModel(((ClassType) parameterType).getName()),
                                        JavaSettings.getInstance())) {
                                    String variableName = writeParameterConversionExpressionWithJsonMergePatchEnabled(
                                        javaBlock, parameterType.toString(), parameter.getName(), expression);
                                    addRequestCallback(javaBlock, variableName);
                                } else {
                                    addRequestCallback(javaBlock, expression);
                                }
                            };
                            if (!parameter.getClientMethodParameter().isRequired()) {
                                methodBlock.ifBlock(parameter.getName() + " != null", writeLine);
                            } else {
                                writeLine.accept(methodBlock);
                            }
                            break;

                        default:
                            break;
                    }
                }
            }
            methodBlock.ifBlock(lastEventIdName + " != null", ifBlock -> {
                ifBlock.ifBlock("!" + lastEventIdName + ".isEmpty()",
                    setBlock -> setBlock.line("requestOptions.setHeader(HttpHeaderName.fromString(\"Last-Event-ID\"), "
                        + lastEventIdName + ");"))
                    .elseBlock(clearBlock -> clearBlock
                        .line("requestOptions.addRequestCallback(" + requestCallbackName + " -> " + requestCallbackName
                            + ".getHeaders().remove(HttpHeaderName.fromString(\"Last-Event-ID\")));"));
            });
            methodBlock.methodReturn("requestOptions");
        });
        methodBlock.line("};");

        String invocationExpression = protocolMethod.getMethodInputParameters().stream().map(p -> {
            if (p.getClientType() == ClassType.REQUEST_OPTIONS) {
                return factoryName + ".apply(" + lastEventIdName + ")";
            }
            String parameterName = p.getName();
            String expression = parameterExpressionsMap.get(parameterName);
            IType parameterRawType = p.getRawType();
            if (isJsonMergePatchOperation
                && ClientModelUtil.isClientModel(parameterRawType)
                && RequestParameterLocation.BODY.equals(p.getRequestParameterLocation())
                && ClientModelUtil.isJsonMergePatchModel(
                    ClientModelUtil.getClientModel(((ClassType) parameterRawType).getName()),
                    JavaSettings.getInstance())) {
                ClientModel clientModel = ClientModelUtil.getClientModel(((ClassType) parameterRawType).getName());
                // If it is polymorphic model, we need to enable json merge patch through root parent model
                ClientModel rootParentModel = ClientModelUtil.getRootParent(clientModel);
                IType rootParentModelType = rootParentModel.getType();

                return writeParameterConversionExpressionWithJsonMergePatchEnabled(methodBlock,
                    rootParentModelType.toString(), parameterName, expression);
            } else {
                return expression == null ? parameterName : expression;
            }
        }).collect(Collectors.joining(", "));

        writeReconnectingSseInvocation(convenienceMethod, protocolMethod, lastEventIdName, invocationExpression,
            methodBlock);
    }

    protected void writeReconnectingSseInvocation(ClientMethod convenienceMethod, ClientMethod protocolMethod,
        String lastEventIdName, String invocationExpression, JavaBlock methodBlock) {
        throw new UnsupportedOperationException("Reconnecting SSE invocation is not supported by this template.");
    }

    protected void writeReconnectingSseMultipartInvocation(ClientMethod convenienceMethod, ClientMethod protocolMethod,
        String lastEventIdName, JavaBlock methodBlock, Consumer<JavaBlock> requestSupplierBody) {
        throw new UnsupportedOperationException("Reconnecting SSE invocation is not supported by this template.");
    }

    protected void addRequestCallback(JavaBlock javaBlock, String variableName) {
        javaBlock.line("requestOptions.setBody(" + variableName + ");");
    }

    protected void createEmptyRequestOptions(JavaBlock methodBlock) {
        methodBlock.line("RequestOptions requestOptions = new RequestOptions();");
    }

    /**
     * Write the validation for parameters against current api-version.
     *
     * @param parameters the parameters
     * @param methodBlock the method block
     */
    protected void writeValidationForVersioning(ClientMethod convenienceMethod, Set<MethodParameter> parameters,
        JavaBlock methodBlock) {
        // validate parameter for versioning
        for (MethodParameter parameter : parameters) {
            if (parameter.getClientMethodParameter().getVersioning() != null
                && parameter.getClientMethodParameter().getVersioning().getAdded() != null) {
                String condition
                    = String.format("!Arrays.asList(%s).contains(serviceClient.getServiceVersion().getVersion())",
                        parameter.getClientMethodParameter()
                            .getVersioning()
                            .getAdded()
                            .stream()
                            .map(ClassType.STRING::defaultValueExpression)
                            .collect(Collectors.joining(", ")));
                methodBlock.ifBlock(condition, ifBlock -> {
                    String exceptionExpression = String.format(
                        "new IllegalArgumentException(\"Parameter %1$s is only available in api-version %2$s.\")",
                        parameter.getName(),
                        String.join(", ", parameter.getClientMethodParameter().getVersioning().getAdded()));
                    writeThrowException(convenienceMethod.getType(), exceptionExpression, ifBlock);
                });
            }
        }
    }

    abstract void writeThrowException(ClientMethodType methodType, String exceptionExpression, JavaBlock methodBlock);

    /**
     * Writes the code for parameter transformation.
     * Return the client parameter of the request body, if the BinaryData of the object is written.
     *
     * @param transformation the parameter transformation
     * @param convenienceMethod the convenience method
     * @param protocolMethod the protocol method
     * @param methodBlock the block to write code
     * @param parametersMap the map of matched parameters from convenience method to protocol method
     * @return the client parameter of request body, if the BinaryData of the object is written.
     */
    private static ClientMethodParameter writeParameterTransformation(ParameterTransformation transformation,
        ClientMethod convenienceMethod, ClientMethod protocolMethod, JavaBlock methodBlock,
        Map<MethodParameter, MethodParameter> parametersMap) {

        ClientMethodParameter requestBodyClientParameter = null;

        if (transformation.isGroupBy()) {
            // parameter grouping
            /*
             * sample code:
             * String id = options.getId();
             * String header = options.getHeader();
             */
            final ClientMethodParameter sourceParameter = transformation.getGroupByInParameter();

            boolean sourceParameterInMethod = false;
            for (MethodParameter parameter : parametersMap.keySet()) {
                if (parameter.clientMethodParameter != null
                    && parameter.clientMethodParameter.getName() != null
                    && Objects.equals(parameter.clientMethodParameter.getName(), sourceParameter.getName())) {
                    sourceParameterInMethod = true;
                    break;
                }
            }

            if (sourceParameterInMethod) {
                // null check on input parameter
                String assignmentExpression = "%1$s %2$s = %3$s.%4$s();";
                if (!sourceParameter.isRequired()) {
                    assignmentExpression = "%1$s %2$s = %3$s == null ? null : %3$s.%4$s();";
                }

                methodBlock.line(String.format(assignmentExpression, transformation.getOutParameter().getClientType(),
                    transformation.getOutParameter().getName(), sourceParameter.getName(),
                    CodeNamer.getModelNamer().modelPropertyGetterName(transformation.getGroupByInParameterProperty())));

                if (transformation.getOutParameter().getRequestParameterLocation() != null) {
                    ClientMethodParameter clientMethodParameter = transformation.getOutParameter();
                    ProxyMethodParameter proxyMethodParameter = convenienceMethod.getProxyMethod()
                        .getAllParameters()
                        .stream()
                        .filter(p -> clientMethodParameter.getName()
                            .equals(CodeNamer.getEscapedReservedClientMethodParameterName(p.getName())))
                        .findFirst()
                        .orElse(null);
                    if (proxyMethodParameter != null) {
                        MethodParameter methodParameter
                            = new MethodParameter(proxyMethodParameter, clientMethodParameter);
                        parametersMap.put(methodParameter,
                            findProtocolMethodParameterForConvenienceMethod(methodParameter, protocolMethod));
                    }
                }
            }
        } else {
            // request body flatten (possible with parameter grouping, handled in "mapping.getInParameterProperty()")
            /*
             * sample code:
             * Body bodyObj = new Body(name).setProperty(options.getProperty());
             * BinaryData body = BinaryData.fromObject(bodyObj);
             */
            ClientMethodParameter targetParameter = transformation.getOutParameter();

            // if the request body is optional, when this client method overload contains only required parameters,
            // body expression is not needed (as there is no property in this overload for the request body)
            final boolean noBodyPropertyForOptionalBody
                = !targetParameter.isRequired() && convenienceMethod.getOnlyRequiredParameters();
            if (!noBodyPropertyForOptionalBody && targetParameter.getWireType() == ClassType.BINARY_DATA) {
                IType targetType = targetParameter.getRawType();

                StringBuilder ctorExpression = new StringBuilder();
                StringBuilder setterExpression = new StringBuilder();
                String targetParameterName = targetParameter.getName();
                String targetParameterObjectName = targetParameterName + "Obj";
                for (ParameterMapping mapping : transformation.getMappings()) {
                    String inputPath = mapping.getInParameter().getName();
                    boolean propertyRequired = mapping.getInParameter().isRequired();
                    if (mapping.getInParameterProperty() != null) {
                        inputPath = String.format("%s.%s()", mapping.getInParameter().getName(),
                            CodeNamer.getModelNamer().modelPropertyGetterName(mapping.getInParameterProperty()));
                        propertyRequired = mapping.getInParameterProperty().isRequired();
                    }
                    if (propertyRequired) {
                        // required
                        if (JavaSettings.getInstance().isRequiredFieldsAsConstructorArgs()) {
                            if (ctorExpression.length() > 0) {
                                ctorExpression.append(", ");
                            }
                            ctorExpression.append(inputPath);
                        } else {
                            setterExpression.append(".")
                                .append(mapping.getOutParameterProperty().getSetterName())
                                .append("(")
                                .append(inputPath)
                                .append(")");
                        }
                    } else if (!convenienceMethod.getOnlyRequiredParameters()) {
                        // optional
                        setterExpression.append(".")
                            .append(mapping.getOutParameterProperty().getSetterName())
                            .append("(")
                            .append(inputPath)
                            .append(")");
                    }
                }
                methodBlock.line(String.format("%1$s %2$s = new %1$s(%3$s)%4$s;", targetType, targetParameterObjectName,
                    ctorExpression, setterExpression));

                String expression = null;
                if (targetParameter.getRawType() instanceof ClassType) {
                    ClientModel model = ClientModelUtil.getClientModel(targetParameter.getRawType().toString());
                    // serialize model for multipart/form-data
                    if (model != null && ClientModelUtil.isMultipartModel(model)) {
                        expression = expressionMultipartFormDataToBinaryData(targetParameterObjectName, model);
                    }
                }
                if (expression == null) {
                    expression = expressionConvertToBinaryData(targetParameterObjectName, targetParameter.getRawType(),
                        protocolMethod.getProxyMethod().getRequestContentType());
                }
                methodBlock.line(String.format("BinaryData %1$s = %2$s;", targetParameterName, expression));

                requestBodyClientParameter = targetParameter;
            }
        }
        return requestBodyClientParameter;
    }

    protected void addImports(Set<String> imports, List<ConvenienceMethod> convenienceMethods) {
        // methods
        JavaSettings settings = JavaSettings.getInstance();
        convenienceMethods.stream().flatMap(m -> m.getConvenienceMethods().stream()).forEach(m -> {
            // we need classes many of its parameters and models, hence "includeImplementationImports=true"
            m.addImportsTo(imports, true, settings);
            if (m.getSseMetadata() != null) {
                m.getSseMetadata().getSerializerType().addImportsTo(imports, false);
                if (settings.isSseReconnectEnabled()) {
                    SseUtil.getReconnectRuntimeType().addImportsTo(imports, false);
                    imports.add(Function.class.getName());
                } else {
                    SseUtil.getRuntimeType().addImportsTo(imports, false);
                }
            }

            // add imports from models, as some convenience API need to process model properties
            for (ClientMethodParameter p : m.getParameters()) {
                if (p.getWireType() instanceof ClassType) {
                    ClientModel model = ClientModelUtil.getClientModel(p.getWireType().toString());
                    if (model != null) {
                        model.addImportsTo(imports, settings);
                    }
                }
            }
        });

        ClassType.HTTP_HEADER_NAME.addImportsTo(imports, false);
        ClassType.BINARY_DATA.addImportsTo(imports, false);
        ClassType.REQUEST_OPTIONS.addImportsTo(imports, false);
        ClassType.SIMPLE_RESPONSE.addImportsTo(imports, false);
        ClassType.REQUEST_CONTEXT.addImportsTo((imports), false);
        imports.add(Collectors.class.getName());
        imports.add(Objects.class.getName());
        imports.add(ClassType.FLUX_UTIL.getFullName());

        // collection format
        imports.add(ClassType.JACKSON_ADAPTER.getFullName());
        imports.add(ClassType.COLLECTION_FORMAT.getFullName());
        imports.add(ClassType.TYPE_REFERENCE.getFullName());
        if (!JavaSettings.getInstance().isAzureV1() || JavaSettings.getInstance().isAzureV2()) {
            imports.add(Type.class.getName());
            imports.add(ParameterizedType.class.getName());
        }

        // byte[]
        ClassType.BASE_64_URL.addImportsTo(imports, false);
        if (settings.isAzureV1()) {
            ClassType.BASE_64_UTIL.addImportsTo(imports, false);
        } else {
            imports.add("java.util.Base64");
        }

        // flatten payload
        imports.add(Map.class.getName());
        imports.add(HashMap.class.getName());

        // MultipartFormDataHelper class
        imports.add(settings.getPackage(settings.getImplementationSubpackage()) + "."
            + ClientModelUtil.MULTI_PART_FORM_DATA_HELPER_CLASS_NAME);

        // versioning
        imports.add(Arrays.class.getName());

        // JsonMergePatchHelper class
        imports.add(settings.getPackage(settings.getImplementationSubpackage()) + "."
            + ClientModelUtil.JSON_MERGE_PATCH_HELPER_CLASS_NAME);
    }

    protected void addGeneratedAnnotation(JavaType typeBlock) {
        if (JavaSettings.getInstance().isAzureV1()) {
            typeBlock.annotation(Annotation.GENERATED.getName());
        } else {
            typeBlock.annotation(Annotation.METADATA.getName() + "(properties = {MetadataProperties.GENERATED})");
        }
    }

    /**
     * Whether the convenience method should be included.
     *
     * @param method the convenience method.
     * @return Whether include the convenience method.
     */
    protected abstract boolean isMethodIncluded(ClientMethod method);

    /**
     * Whether the convenience/protocol method should be included.
     *
     * @param method the convenience/protocol method.
     * @return Whether include the convenience/protocol method.
     */
    protected abstract boolean isMethodIncluded(ConvenienceMethod method);

    protected boolean isMethodAsync(ClientMethod method) {
        return method.getType().name().contains("Async");
    }

    protected boolean isMethodVisible(ClientMethod method) {
        return method.getMethodVisibility() == JavaVisibility.Public;
    }

    protected String getMethodName(ClientMethod method) {
        if (isMethodAsync(method)) {
            return method.getName().endsWith("Async")
                ? method.getName().substring(0, method.getName().length() - "Async".length())
                : method.getName();
        } else {
            return method.getName();
        }
    }

    protected String getProtocolMethodInvocationName(ClientMethod method) {
        return needsInitialContinuationToken(method) ? "serviceClient." + method.getName() : getMethodName(method);
    }

    private static boolean needsInitialContinuationToken(ClientMethod method) {
        return JavaSettings.getInstance().isAzureV1()
            && JavaSettings.getInstance().isDataPlaneClient()
            && method.isPageStreamingType()
            && method.getMethodPageDetails().getContinuationToken() != null
            && method.getMethodPageDetails().getContinuationToken().getClientMethodParameter() == null;
    }

    /**
     * Write the code of the method invocation of client method, and the conversion of parameters and return value.
     *
     * @param convenienceMethod the convenience method.
     * @param protocolMethod the protocol method.
     * @param invocationExpression the prepared expression of invocation on client method.
     * @param methodBlock the code block.
     */
    protected abstract void writeInvocationAndConversion(ClientMethod convenienceMethod, ClientMethod protocolMethod,
        String invocationExpression, JavaBlock methodBlock, Set<GenericType> typeReferenceStaticClasses);

    protected enum SupportedMimeType {
        TEXT, XML, MULTIPART, BINARY, JSON;

        // azure-core SerializerEncoding.SUPPORTED_MIME_TYPES
        private static final Map<String, SupportedMimeType> SUPPORTED_MIME_TYPES
            = new TreeMap<>(String.CASE_INSENSITIVE_ORDER);
        static {
            SUPPORTED_MIME_TYPES.put("text/xml", SupportedMimeType.XML);
            SUPPORTED_MIME_TYPES.put("application/xml", SupportedMimeType.XML);
            SUPPORTED_MIME_TYPES.put("application/json", SupportedMimeType.JSON);
            SUPPORTED_MIME_TYPES.put("text/css", SupportedMimeType.TEXT);
            SUPPORTED_MIME_TYPES.put("text/csv", SupportedMimeType.TEXT);
            SUPPORTED_MIME_TYPES.put("text/html", SupportedMimeType.TEXT);
            SUPPORTED_MIME_TYPES.put("text/javascript", SupportedMimeType.TEXT);
            SUPPORTED_MIME_TYPES.put("text/plain", SupportedMimeType.TEXT);
            // not in azure-core
            SUPPORTED_MIME_TYPES.put("application/merge-patch+json", SupportedMimeType.JSON);
        }

        public static SupportedMimeType getResponseKnownMimeType(Collection<String> mediaTypes) {
            // rfc https://datatracker.ietf.org/doc/html/rfc7231#section-5.3.2

            // Response adds a "application/json;q=0.9" if no "application/json" specified in media types.
            // This is mostly for the error response which is in JSON, and is not included in this calculation.

            for (String mediaType : mediaTypes) {
                // The declared mime type can be of the form "application/json; charset=utf-8" or "application/json"
                // So, we have to check if the mediaType starts with the supported mime type
                if (!mediaType.equals(MethodUtil.CONTENT_TYPE_APPLICATION_JSON_ERROR_WEIGHT)) { // skip the error media
                                                                                                // type
                    int semicolonIndex = mediaType.indexOf(';');
                    String mediaTypeWithoutParameter
                        = semicolonIndex >= 0 ? mediaType.substring(0, semicolonIndex) : mediaType;

                    SupportedMimeType type = SUPPORTED_MIME_TYPES.entrySet()
                        .stream()
                        .filter(supportedMimeType -> mediaTypeWithoutParameter.equals(supportedMimeType.getKey()))
                        .map(Map.Entry::getValue)
                        .findFirst()
                        .orElse(null);

                    if (mediaTypeWithoutParameter.startsWith("application/")
                        && mediaTypeWithoutParameter.endsWith("+json")) {
                        // special handling for "+json", rfc https://datatracker.ietf.org/doc/html/rfc6839#section-3.1
                        type = SupportedMimeType.JSON;

                        // TODO: we may need to handle "+xml" as well
                    }

                    if (type != null) {
                        return type;
                    }
                }
            }
            return SupportedMimeType.BINARY;    // BINARY if not recognized
        }
    }

    private static String expressionConvertToBinaryData(String name, IType type, String mediaType) {
        SupportedMimeType mimeType = SupportedMimeType.getResponseKnownMimeType(List.of(mediaType));
        switch (mimeType) {
            case TEXT:
                if (isStringEncodedBoolean(type)) {
                    String converted = "BinaryData.fromString(String.valueOf(" + name + "))";
                    return type.isNullable() ? name + " == null ? null : " + converted : converted;
                }
                return "BinaryData.fromString(" + name + ")";

            case BINARY:
                return name;

            default:
                // JSON, XML etc.
                String serializerArgument = xmlSerializerArgument(mimeType, type);
                if (type == ClassType.BINARY_DATA) {
                    return name;
                } else {
                    if (mimeType == SupportedMimeType.JSON && isStringEncodedBoolean(type)) {
                        return type.isNullable()
                            ? name + " == null ? BinaryData.fromString(\"null\") : BinaryData.fromObject(" + name
                                + ".toString())"
                            : "BinaryData.fromObject(String.valueOf(" + name + "))";
                    } else if (type == ClassType.BASE_64_URL) {
                        return "BinaryData.fromObject(" + ClassType.BASE_64_URL.getName() + ".encode(" + name + ")"
                            + serializerArgument + ")";
                    } else if (type instanceof EnumType) {
                        return "BinaryData.fromObject(" + name + " == null ? null : " + name + "."
                            + ((EnumType) type).getToMethodName() + "()" + serializerArgument + ")";
                    } else {
                        return "BinaryData.fromObject(" + name + serializerArgument + ")";
                    }
                }
        }
    }

    private static void writeHeader(MethodParameter parameter, String requestOptionsName, JavaBlock methodBlock) {
        ProxyMethodParameter proxyMethodParameter = parameter.getProxyMethodParameter();
        String headerCollectionPrefix = proxyMethodParameter.getHeaderCollectionPrefix();
        Consumer<JavaBlock> writeLine;
        if (headerCollectionPrefix != null
            && !headerCollectionPrefix.isEmpty()
            && parameter.getClientMethodParameter().getWireType() instanceof MapType) {
            IType valueType = ((MapType) parameter.getClientMethodParameter().getWireType()).getValueType();
            String valueExpression = expressionConvertToString("value", valueType, proxyMethodParameter);
            writeLine = javaBlock -> {
                javaBlock.line("%s.forEach((key, value) -> {", parameter.getName());
                javaBlock.indent(() -> javaBlock.ifBlock("key != null && value != null",
                    ifBlock -> ifBlock.line("%s.setHeader(HttpHeaderName.fromString(%s + key), %s);",
                        requestOptionsName, ClassType.STRING.defaultValueExpression(headerCollectionPrefix),
                        valueExpression)));
                javaBlock.line("});");
            };
        } else {
            writeLine = javaBlock -> javaBlock.line(String.format("%1$s.setHeader(%2$s, %3$s);", requestOptionsName,
                ModelTemplateHeaderHelper.getHttpHeaderNameInstanceExpression(parameter.getSerializedName()),
                expressionConvertToString(parameter.getName(), parameter.getClientMethodParameter().getWireType(),
                    proxyMethodParameter)));
        }
        if (!parameter.getClientMethodParameter().isRequired()) {
            methodBlock.ifBlock(String.format("%s != null", parameter.getName()), writeLine);
        } else {
            writeLine.accept(methodBlock);
        }
    }

    protected void writeQueryParam(MethodParameter parameter, JavaBlock methodBlock) {
        Consumer<JavaBlock> writeLine;
        if (parameter.proxyMethodParameter.getExplode()
            && parameter.getClientMethodParameter().getWireType() instanceof IterableType) {
            // multi
            IType elementType = ((IterableType) parameter.getClientMethodParameter().getWireType()).getElementType();
            String elementTypeExpression
                = expressionConvertToString("paramItemValue", elementType, parameter.getProxyMethodParameter());
            writeLine = javaBlock -> {
                String addQueryParamLine = getAddQueryParamExpression(parameter, elementTypeExpression);

                javaBlock.line(String.format("for (%1$s paramItemValue : %2$s) {", elementType, parameter.getName()));
                javaBlock.indent(() -> {
                    if (elementType instanceof PrimitiveType) {
                        javaBlock.line(addQueryParamLine);
                    } else {
                        javaBlock.ifBlock("paramItemValue != null", ifBlock -> ifBlock.line(addQueryParamLine));
                    }
                });
                javaBlock.line("}");
            };
        } else {
            writeLine = javaBlock -> javaBlock
                .line(getAddQueryParamExpression(parameter, expressionConvertToString(parameter.getName(),
                    parameter.getClientMethodParameter().getWireType(), parameter.getProxyMethodParameter())));
        }
        if (!parameter.getClientMethodParameter().isRequired()) {
            methodBlock.ifBlock(String.format("%s != null", parameter.getName()), writeLine);
        } else {
            writeLine.accept(methodBlock);
        }
    }

    protected String getAddQueryParamExpression(MethodParameter parameter, String variable) {
        return String.format("requestOptions.addQueryParam(%1$s, %2$s, %3$s);",
            ClassType.STRING.defaultValueExpression(parameter.getSerializedName()), variable,
            parameter.getProxyMethodParameter().getAlreadyEncoded());
    }

    private static String expressionConvertToString(String name, IType type, ProxyMethodParameter parameter) {
        if (type == ClassType.STRING) {
            return name;
        } else if (type == ArrayType.BYTE_ARRAY) {
            return JavaSettings.getInstance().isAzureV1()
                ? "Base64Util.encodeToString(" + name + ")"
                : name + " == null ? null : Base64.getEncoder().encodeToString(" + name + ")";
        } else if (type instanceof EnumType) {
            // enum
            EnumType enumType = (EnumType) type;
            if (enumType.getElementType() == ClassType.STRING) {
                return name + ".toString()";
            } else {
                return String.format("String.valueOf(%1$s.%2$s())", name, enumType.getToMethodName());
            }
        } else if (type instanceof IterableType) {
            if (parameter.getCollectionFormat() == CollectionFormat.MULTI && parameter.getExplode()) {
                // multi, RestProxy will handle the array with "multipleQueryParams = true"
                return name;
            } else {
                String delimiter
                    = ClassType.STRING.defaultValueExpression(parameter.getCollectionFormat().getDelimiter());
                IType elementType = ((IterableType) type).getElementType();
                if (elementType instanceof EnumType) {
                    // EnumTypes should provide a toString implementation that represents the wire value.
                    // Circumvent the use of JacksonAdapter and handle this manually.
                    EnumType enumType = (EnumType) elementType;
                    // Not enums will be backed by Strings. Get the backing value before converting to string, this
                    // will prevent using the enum name rather than the enum value when it isn't a String-based
                    // enum. Ex, a long-based enum with value 100 called HIGH will return "100" rather than
                    // "HIGH".
                    String enumToString = enumType.getElementType() == ClassType.STRING
                        ? "paramItemValue"
                        : "paramItemValue == null ? null : paramItemValue." + enumType.getToMethodName() + "()";
                    return name + ".stream()\n" + "    .map(paramItemValue -> Objects.toString(" + enumToString
                        + ", \"\"))\n" + "    .collect(Collectors.joining(" + delimiter + "))";
                } else if (elementType == ClassType.STRING
                    || (elementType instanceof ClassType && ((ClassType) elementType).isBoxedType())) {
                    return name + ".stream()\n" + "    .map(paramItemValue -> Objects.toString(paramItemValue, \"\"))\n"
                        + "    .collect(Collectors.joining(" + delimiter + "))";
                } else {
                    // Always use serializeIterable as Iterable supports both Iterable and List.

                    // this logic depends on rawType of proxy method parameter be List<WireType>
                    // alternative would be check wireType of client method parameter
                    IType elementWireType = parameter.getRawType() instanceof IterableType
                        ? ((IterableType) parameter.getRawType()).getElementType()
                        : elementType;

                    String serializeIterableInput = name;
                    if (elementWireType != elementType) {
                        // convert List<ClientType> to List<WireType>, if necessary
                        serializeIterableInput
                            = String.format("%s.stream().map(paramItemValue -> %s).collect(Collectors.toList())", name,
                                elementWireType.convertFromClientType("paramItemValue"));
                    }

                    // convert List<WireType> to String
                    return String.format(
                        "JacksonAdapter.createDefaultSerializerAdapter().serializeIterable(%s, CollectionFormat.%s)",
                        serializeIterableInput, parameter.getCollectionFormat().toString().toUpperCase(Locale.ROOT));
                }
            }
        } else {
            // primitive or date-time
            String conversionExpression = type.convertFromClientType(name);
            return String.format("String.valueOf(%s)", conversionExpression);
        }
    }

    private static String expressionConvertToType(String name, MethodParameter convenienceParameter, String mediaType) {
        if (convenienceParameter.getProxyMethodParameter() != null
            && convenienceParameter.getProxyMethodParameter().getRequestParameterLocation()
                == RequestParameterLocation.BODY) {
            IType bodyType = convenienceParameter.getProxyMethodParameter().getRawType();
            if (bodyType instanceof ClassType) {
                ClientModel model = ClientModelUtil.getClientModel(bodyType.toString());
                // serialize model for multipart/form-data
                if (model != null && ClientModelUtil.isMultipartModel(model)) {
                    return expressionMultipartFormDataToBinaryData(name, model);
                }
            }
            return expressionConvertToBinaryData(name, convenienceParameter.getClientMethodParameter().getWireType(),
                mediaType);
        } else {
            IType type = convenienceParameter.getClientMethodParameter().getWireType();
            if (type instanceof EnumType) {
                return expressionConvertToString(name, type, convenienceParameter.getProxyMethodParameter());
            } else if (type instanceof IterableType && ((IterableType) type).getElementType() instanceof EnumType) {
                IType enumType = ((IterableType) type).getElementType();
                IType enumValueType = ((EnumType) enumType).getElementType().asNullable();
                if (enumValueType == ClassType.STRING) {
                    return String.format(
                        "%1$s.stream().map(paramItemValue -> Objects.toString(paramItemValue, \"\")).collect(Collectors.toList())",
                        name);
                } else {
                    return String.format(
                        "%1$s.stream().map(paramItemValue -> paramItemValue == null ? \"\" : String.valueOf(paramItemValue.%2$s())).collect(Collectors.toList())",
                        name, ((EnumType) enumType).getToMethodName());
                }
            } else {
                return name;
            }
        }
    }

    private static String expressionMultipartFormDataToBinaryData(String name, ClientModel model) {
        BiFunction<String, String, String> nullableExpression
            = (propertyExpr, expr) -> propertyExpr + " == null ? null : " + expr;

        // serialize model for multipart/form-data
        StringBuilder builder = new StringBuilder().append("new MultipartFormDataHelper(requestOptions)");
        for (ClientModelProperty property : model.getProperties()) {
            String propertyGetExpression = name + "." + property.getGetterName() + "()";
            if (!property.isReadOnly()) {
                if (isMultipartModel(property.getWireType())) {
                    // file, usually application/octet-stream

                    String fileExpression = propertyGetExpression + ".getContent()";
                    String contentTypeExpression = propertyGetExpression + ".getContentType()";
                    String filenameExpression = propertyGetExpression + ".getFilename()";
                    if (!property.isRequired()) {
                        fileExpression = nullableExpression.apply(propertyGetExpression, fileExpression);
                        contentTypeExpression = nullableExpression.apply(propertyGetExpression, contentTypeExpression);
                        filenameExpression = nullableExpression.apply(propertyGetExpression, filenameExpression);
                    }

                    builder.append(String.format(".serializeFileField(%1$s, %2$s, %3$s, %4$s)",
                        ClassType.STRING.defaultValueExpression(property.getSerializedName()), fileExpression,
                        contentTypeExpression, filenameExpression));
                } else if (property.getWireType() instanceof IterableType
                    && isMultipartModel(((IterableType) property.getWireType()).getElementType())) {
                    // file array

                    // For now, we use 3 List, as we do not wish the Helper class refer to different ##FileDetails
                    // model.
                    // Later, if we switch to a shared class in azure-core, we can change the implementation.
                    String className = ((IterableType) property.getWireType()).getElementType().toString();
                    String streamExpressionFormat = "%1$s.stream().map(%2$s::%3$s).collect(Collectors.toList())";
                    String fileExpression
                        = String.format(streamExpressionFormat, propertyGetExpression, className, "getContent");
                    String contentTypeExpression
                        = String.format(streamExpressionFormat, propertyGetExpression, className, "getContentType");
                    String filenameExpression
                        = String.format(streamExpressionFormat, propertyGetExpression, className, "getFilename");
                    if (!property.isRequired()) {
                        fileExpression = nullableExpression.apply(propertyGetExpression, fileExpression);
                        contentTypeExpression = nullableExpression.apply(propertyGetExpression, contentTypeExpression);
                        filenameExpression = nullableExpression.apply(propertyGetExpression, filenameExpression);
                    }

                    builder.append(String.format(".serializeFileFields(%1$s, %2$s, %3$s, %4$s)",
                        ClassType.STRING.defaultValueExpression(property.getSerializedName()), fileExpression,
                        contentTypeExpression, filenameExpression));
                } else if (ClientModelUtil.isClientModel(property.getWireType())
                    || property.getWireType() instanceof MapType
                    || property.getWireType() instanceof IterableType) {
                    // application/json
                    builder.append(String.format(".serializeJsonField(%1$s, %2$s)",
                        ClassType.STRING.defaultValueExpression(property.getSerializedName()), propertyGetExpression));
                } else {
                    // text/plain
                    String stringExpression = propertyGetExpression;
                    // convert to String
                    if (property.getWireType() instanceof PrimitiveType) {
                        stringExpression = String.format("String.valueOf(%s)", stringExpression);
                    } else if (property.getWireType() != ClassType.STRING) {
                        stringExpression = String.format(
                            property.isRequired() ? "Objects.toString(%s)" : "Objects.toString(%s, null)",
                            stringExpression);
                    }
                    builder.append(String.format(".serializeTextField(%1$s, %2$s)",
                        ClassType.STRING.defaultValueExpression(property.getSerializedName()), stringExpression));
                }
            }
        }
        builder.append(".end().getRequestBody()");
        return builder.toString();
    }

    private static boolean isMultipartModel(IType type) {
        if (ClientModelUtil.isClientModel(type)) {
            return ClientModelUtil.isMultipartModel(ClientModelUtil.getClientModel(type.toString()));
        } else {
            return false;
        }
    }

    private static Map<MethodParameter, MethodParameter>
        findParametersForConvenienceMethod(ClientMethod convenienceMethod, ClientMethod protocolMethod) {
        Map<MethodParameter, MethodParameter> parameterMap = new LinkedHashMap<>();
        List<MethodParameter> convenienceParameters = getParameters(convenienceMethod, true);
        Map<String, MethodParameter> clientParameters = getParameters(protocolMethod, false).stream()
            .collect(Collectors.toMap(key -> key.getSerializedName() == null ? key.getName() : key.getSerializedName(),
                Function.identity()));
        for (MethodParameter convenienceParameter : convenienceParameters) {
            String name = convenienceParameter.getSerializedName();
            parameterMap.put(convenienceParameter, clientParameters.get(name));
        }
        if (convenienceMethod.isPageStreamingType()) {
            final MethodPageDetails pageDetails = convenienceMethod.getMethodPageDetails();
            parameterMap.entrySet()
                .removeIf(it -> pageDetails.shouldHideParameter(it.getKey().getClientMethodParameter()));
        }
        return parameterMap;
    }

    private static MethodParameter findProtocolMethodParameterForConvenienceMethod(MethodParameter parameter,
        ClientMethod protocolMethod) {
        List<MethodParameter> protocolParameters = getParameters(protocolMethod, false);
        return protocolParameters.stream()
            .filter(p -> Objects.equals(parameter.getSerializedName(), p.getSerializedName()))
            .findFirst()
            .orElse(null);
    }

    private static List<MethodParameter> getParameters(ClientMethod method, boolean useAllParameters) {
        List<ProxyMethodParameter> proxyMethodParameters
            = useAllParameters ? method.getProxyMethod().getAllParameters() : method.getProxyMethod().getParameters();
        Map<String, ProxyMethodParameter> proxyMethodParameterByClientParameterName = proxyMethodParameters.stream()
            .collect(Collectors.toMap(p -> CodeNamer.getEscapedReservedClientMethodParameterName(p.getName()),
                Function.identity()));
        return method.getMethodInputParameters().stream().filter(p -> !p.isConstant() && !p.isFromClient()).map(p -> {
            ProxyMethodParameter proxyMethodParameter = proxyMethodParameterByClientParameterName.get(p.getName());
            if (proxyMethodParameter != null) {
                if (p.getRequestParameterLocation() != proxyMethodParameter.getRequestParameterLocation()) {
                    proxyMethodParameter = null;
                }
            }
            return new MethodParameter(proxyMethodParameter, p);
        }).collect(Collectors.toList());
    }

    /**
     * Writes the expression to convert a convenience parameter to a protocol parameter and wrap it in
     * JsonMergePatchHelper.
     *
     * @param javaBlock
     * @param convenientParameterTypeName
     * @param convenientParameterName
     * @param expression
     * @return the name of the variable that holds the converted parameter
     */
    private static String writeParameterConversionExpressionWithJsonMergePatchEnabled(JavaBlock javaBlock,
        String convenientParameterTypeName, String convenientParameterName, String expression) {
        String variableName = convenientParameterName + "InBinaryData";
        javaBlock
            .line(String.format("JsonMergePatchHelper.get%1$sAccessor().prepareModelForJsonMergePatch(%2$s, true);",
                convenientParameterTypeName, convenientParameterName));
        javaBlock.line("BinaryData " + variableName + " = " + expression + ";");
        javaBlock
            .line("// BinaryData.fromObject() will not fire serialization, use getLength() to fire serialization.");
        javaBlock.line(variableName + ".getLength();");
        javaBlock
            .line(String.format("JsonMergePatchHelper.get%1$sAccessor().prepareModelForJsonMergePatch(%2$s, false);",
                convenientParameterTypeName, convenientParameterName));
        return variableName;
    }

    protected static class MethodParameter {

        private final ProxyMethodParameter proxyMethodParameter;
        private final ClientMethodParameter clientMethodParameter;

        public MethodParameter(ProxyMethodParameter proxyMethodParameter, ClientMethodParameter clientMethodParameter) {
            this.proxyMethodParameter = proxyMethodParameter;
            this.clientMethodParameter = clientMethodParameter;
        }

        public ProxyMethodParameter getProxyMethodParameter() {
            return proxyMethodParameter;
        }

        public ClientMethodParameter getClientMethodParameter() {
            return clientMethodParameter;
        }

        public String getName() {
            return this.getClientMethodParameter().getName();
        }

        public String getSerializedName() {
            if (this.getProxyMethodParameter() == null) {
                return null;
            } else {
                String name = this.getProxyMethodParameter().getRequestParameterName();
                if (name == null
                    && this.getProxyMethodParameter().getRequestParameterLocation() == RequestParameterLocation.BODY) {
                    name = "__internal_request_BODY";
                }
                return name;
            }
        }
    }

    /**
     * Helper method to wrap handling of mime type text for primitive types.
     *
     * @param baseHandling The base handling for mime type text.
     * @param type The primitive type.
     * @return The wrapped handling for primitive type using mime type text.
     * @throws IllegalStateException If the primitive type doesn't have a conversion.
     */
    static String wrapPrimitiveMimeTypeText(String baseHandling, PrimitiveType type) {
        // Dealing with a primitive type that needs to be converted.
        if (type == BOOLEAN) {
            return "Boolean.parseBoolean(" + baseHandling + ")";
        } else if (type == BYTE) {
            return "Byte.parseByte(" + baseHandling + ")";
        } else if (type == INT) {
            return "Integer.parseInt(" + baseHandling + ")";
        } else if (type == LONG) {
            return "Long.parseLong(" + baseHandling + ")";
        } else if (type == FLOAT) {
            return "Float.parseFloat(" + baseHandling + ")";
        } else if (type == DOUBLE) {
            return "Double.parseDouble(" + baseHandling + ")";
        } else if (type == CHAR) {
            return baseHandling + ".charAt(0)";
        }
        throw new IllegalStateException("Unexpected primitive type " + type);
    }
}
