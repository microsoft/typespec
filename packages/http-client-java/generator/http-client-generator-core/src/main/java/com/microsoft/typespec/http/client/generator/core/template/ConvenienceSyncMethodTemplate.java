// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.template;

import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodParameter;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ConvenienceMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.GenericType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.IType;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaBlock;
import com.microsoft.typespec.http.client.generator.core.util.SseUtil;
import io.clientcore.core.utils.CoreUtils;
import java.util.List;
import java.util.Set;
import java.util.stream.Collectors;

public class ConvenienceSyncMethodTemplate extends ConvenienceMethodTemplateBase {

    private static final ConvenienceSyncMethodTemplate INSTANCE = new ConvenienceSyncMethodTemplate();
    private static final String ASYNC_CLIENT_VAR_NAME = "client";

    protected ConvenienceSyncMethodTemplate() {
    }

    public static ConvenienceSyncMethodTemplate getInstance() {
        return INSTANCE;
    }

    public void addImports(Set<String> imports, List<ConvenienceMethod> convenienceMethods) {
        if (!CoreUtils.isNullOrEmpty(convenienceMethods)) {
            super.addImports(imports, convenienceMethods);
        }

        if (JavaSettings.getInstance().isUseClientLogger()) {
            ClassType.CLIENT_LOGGER.addImportsTo(imports, false);
        }
    }

    @Override
    protected boolean isMethodIncluded(ClientMethod method) {
        return !isMethodAsync(method) && isMethodVisible(method) && !method.isImplementationOnly();
    }

    @Override
    protected boolean isMethodIncluded(ConvenienceMethod method) {
        boolean hasSseMethod = method.getConvenienceMethods()
            .stream()
            .anyMatch(clientMethod -> clientMethod.getType() == ClientMethodType.SseSync);
        return !isMethodAsync(method.getProtocolMethod())
            && isMethodVisible(method.getProtocolMethod())
            && (!hasSseMethod || method.getProtocolMethod().getType() == ClientMethodType.SimpleSyncRestResponse)
            // for LRO, we actually choose the protocol method of "WithModel"
            && (method.getProtocolMethod().getType() != ClientMethodType.LongRunningBeginSync
                || (method.getProtocolMethod().getImplementationDetails() != null
                    && method.getProtocolMethod().getImplementationDetails().isImplementationOnly()));
    }

    @Override
    protected void writeMethodImplementation(ClientMethod protocolMethod, ClientMethod convenienceMethod,
        JavaBlock methodBlock, Set<GenericType> typeReferenceStaticClasses) {
        if (!JavaSettings.getInstance().isSyncStackEnabled()) {
            if (protocolMethod.getType() == ClientMethodType.PagingSync) {
                // Call the convenience method from async client
                // It would need rework, when underlying sync method in Impl is switched to sync protocol method

                String methodInvoke = "new PagedIterable<>(" + getMethodInvokeViaAsyncClient(convenienceMethod) + ")";

                methodBlock.methodReturn(methodInvoke);
            } else if (protocolMethod.getType() == ClientMethodType.LongRunningBeginSync) {
                // Call the convenience method from async client
                String methodInvoke = getMethodInvokeViaAsyncClient(convenienceMethod) + ".getSyncPoller()";

                methodBlock.methodReturn(methodInvoke);
            } else {
                super.writeMethodImplementation(protocolMethod, convenienceMethod, methodBlock,
                    typeReferenceStaticClasses);
            }
        } else {
            super.writeMethodImplementation(protocolMethod, convenienceMethod, methodBlock, typeReferenceStaticClasses);
        }
    }

    @Override
    protected void writeInvocationAndConversion(ClientMethod convenienceMethod, ClientMethod protocolMethod,
        String invocationExpression, JavaBlock methodBlock, Set<GenericType> typeReferenceStaticClasses) {

        IType responseBodyType = getConvenienceResponseBodyType(convenienceMethod);
        IType protocolResponseBodyType = getConvenienceResponseBodyType(protocolMethod);
        IType rawResponseBodyType = convenienceMethod.getProxyMethod().getRawResponseBodyType();

        if (convenienceMethod.getType() == ClientMethodType.SseSync) {
            String serializerName = convenienceMethod.getSseMetadata().getSerializerType().getName();
            String terminalFrameArg = convenienceMethod.getSseMetadata().hasTerminalSentinel()
                ? ", " + serializerName + "::isTerminalFrame"
                : "";
            methodBlock.methodReturn(String.format("%5$s.toIterableStream(%1$s(%2$s), %3$s::deserialize, %4$s%6$s)",
                getMethodName(protocolMethod), invocationExpression, serializerName,
                SseUtil.getClientTerminalPredicate(convenienceMethod), SseUtil.getRuntimeType().getName(),
                terminalFrameArg));
            return;
        }

        if (convenienceMethod.getType() == ClientMethodType.SimpleSync
            && responseBodyType.asNullable() == ClassType.VOID
            && protocolResponseBodyType == ClassType.BINARY_DATA) {
            methodBlock.line("%1$s(%2$s);", getMethodName(protocolMethod), invocationExpression);
            return;
        }

        if (convenienceMethod.getType() == ClientMethodType.SimpleSync && isResponseHeadersAsModel(convenienceMethod)) {
            // The convenience method returns the strongly-typed response-headers model, built from the response
            // headers of the protocol method (which returns Response<Void>).
            methodBlock.line(getProtocolMethodResponseStatement(protocolMethod, invocationExpression));
            methodBlock.methodReturn(String.format("new %1$s(protocolMethodResponse.getHeaders())", responseBodyType));
            return;
        }

        String convertFromResponse
            = convenienceMethod.getType() == ClientMethodType.SimpleSyncRestResponse ? "" : ".getValue()";
        // Only simple BinaryData responses need status-aware deserialization. Paging/LRO methods use other
        // conversion paths, and synthetic paging proxy methods may not have response-status metadata.
        String bodylessResponseCondition = protocolResponseBodyType == ClassType.BINARY_DATA
            && (convenienceMethod.getType() == ClientMethodType.SimpleSync
                || convenienceMethod.getType() == ClientMethodType.SimpleSyncRestResponse)
                    ? getBodylessResponseCondition(protocolMethod)
                    : "";

        // Keep the response status until conversion: a declared bodyless success must return null, not parse XML/JSON.
        if (convenienceMethod.getType() == ClientMethodType.SimpleSync
            && protocolResponseBodyType == ClassType.BINARY_DATA
            && responseBodyType != ClassType.BINARY_DATA
            && !bodylessResponseCondition.isEmpty()) {
            methodBlock.line(getProtocolMethodResponseStatement(protocolMethod, invocationExpression));
            methodBlock.ifBlock(bodylessResponseCondition, ifBlock -> ifBlock.methodReturn("null"));
            methodBlock.methodReturn(expressionConvertFromBinaryData(responseBodyType, rawResponseBodyType,
                "protocolMethodResponse.getValue()", protocolMethod.getProxyMethod().getResponseContentTypes(),
                typeReferenceStaticClasses));
            return;
        }

        if (convenienceMethod.getType() == ClientMethodType.PagingSync) {
            String mapPageExpression = "";
            if (JavaSettings.getInstance().isAzureV1()) {
                String bodyItemValue = ClientMethodTemplateBase.availablePagingVariableName("bodyItemValue",
                    ClientMethodTemplateBase.pagingVariableNames(convenienceMethod));
                mapPageExpression
                    = ".mapPage(" + bodyItemValue + " -> "
                        + expressionConvertFromBinaryData(responseBodyType, rawResponseBodyType, bodyItemValue,
                            protocolMethod.getProxyMethod().getResponseContentTypes(), typeReferenceStaticClasses)
                        + ")";
            }
            methodBlock.methodReturn(String.format("serviceClient.%1$s(%2$s)%3$s", protocolMethod.getName(),
                invocationExpression, mapPageExpression));
        } else if (convenienceMethod.getType() == ClientMethodType.LongRunningBeginSync) {
            String methodName = protocolMethod.getName();
            methodBlock.methodReturn(String.format("serviceClient.%1$s(%2$s)", methodName, invocationExpression));
        } else if (convenienceMethod.getType() == ClientMethodType.SimpleSyncRestResponse
            && isResponseHeadersAsModel(convenienceMethod)) {
            methodBlock.line(getProtocolMethodResponseStatement(protocolMethod, invocationExpression));
            methodBlock.methodReturn(String.format(
                "new SimpleResponse<>(protocolMethodResponse, new %1$s(" + "protocolMethodResponse.getHeaders()))",
                responseBodyType));
        } else if (convenienceMethod.getType() == ClientMethodType.SimpleSyncRestResponse
            && responseBodyType != ClassType.BINARY_DATA
            && !(responseBodyType.asNullable() == ClassType.VOID
                && protocolResponseBodyType.asNullable() == ClassType.VOID)) {

            // protocolMethodResponse = ...
            methodBlock.line(getProtocolMethodResponseStatement(protocolMethod, invocationExpression));

            // e.g. protocolMethodResponse.getValue().toObject(...)
            String expressConversion
                = responseBodyType.asNullable() == ClassType.VOID ? "null" : "protocolMethodResponse.getValue()";
            if (protocolResponseBodyType == ClassType.BINARY_DATA && responseBodyType.asNullable() != ClassType.VOID) {
                expressConversion
                    = expressionConvertFromBinaryData(responseBodyType, rawResponseBodyType, expressConversion,
                        protocolMethod.getProxyMethod().getResponseContentTypes(), typeReferenceStaticClasses);
                if (!bodylessResponseCondition.isEmpty()) {
                    expressConversion = bodylessResponseCondition + " ? null : " + expressConversion;
                }
            }

            if (isResponseBase(convenienceMethod.getReturnValue().getType())) {
                IType headerType = ((GenericType) convenienceMethod.getReturnValue().getType()).getTypeArguments()[0];
                methodBlock.methodReturn(String.format(
                    "new ResponseBase<>(protocolMethodResponse.getRequest(), protocolMethodResponse.getStatusCode(), protocolMethodResponse.getHeaders(), %1$s, new %2$s(protocolMethodResponse.getHeaders()))",
                    expressConversion, headerType));
            } else {
                methodBlock
                    .methodReturn(String.format("new SimpleResponse<>(protocolMethodResponse, %s)", expressConversion));
            }
        } else {
            String statement = String.format("%1$s(%2$s)%3$s", getMethodName(protocolMethod), invocationExpression,
                convertFromResponse);
            if (protocolResponseBodyType == ClassType.BINARY_DATA) {
                statement = expressionConvertFromBinaryData(responseBodyType, rawResponseBodyType, statement,
                    protocolMethod.getProxyMethod().getResponseContentTypes(), typeReferenceStaticClasses);
            }
            if (convenienceMethod.getType() == ClientMethodType.SimpleSyncRestResponse) {
                if (isResponseBase(convenienceMethod.getReturnValue().getType())) {
                    IType headerType
                        = ((GenericType) convenienceMethod.getReturnValue().getType()).getTypeArguments()[0];
                    String responseValue = responseBodyType.asNullable() == ClassType.VOID
                        ? "null"
                        : "protocolMethodResponse.getValue()";

                    methodBlock.line(getProtocolMethodResponseStatement(protocolMethod, invocationExpression));

                    methodBlock.methodReturn(String.format(
                        "new ResponseBase<>(protocolMethodResponse.getRequest(), protocolMethodResponse.getStatusCode(), protocolMethodResponse.getHeaders(), %1$s, new %2$s(protocolMethodResponse.getHeaders()))",
                        responseValue, headerType));
                } else {
                    methodBlock.methodReturn(statement);
                }
            } else if (responseBodyType.asNullable() == ClassType.VOID) {
                methodBlock.line(statement + ";");
            } else {
                methodBlock.methodReturn(statement);
            }
        }
    }

    @Override
    protected void writeReconnectingSseInvocation(ClientMethod convenienceMethod, ClientMethod protocolMethod,
        String lastEventIdName, String invocationExpression, JavaBlock methodBlock) {
        String serializerName = convenienceMethod.getSseMetadata().getSerializerType().getName();
        String terminalFrameArg = convenienceMethod.getSseMetadata().hasTerminalSentinel()
            ? ", " + serializerName + "::isTerminalFrame"
            : "";
        methodBlock.methodReturn(String.format("%5$s.toIterableStream(%6$s -> %1$s(%2$s), %3$s::deserialize, %4$s%7$s)",
            getMethodName(protocolMethod), invocationExpression, serializerName,
            SseUtil.getClientTerminalPredicate(convenienceMethod), SseUtil.getReconnectRuntimeType().getName(),
            lastEventIdName, terminalFrameArg));
    }

    @Override
    protected void writeReconnectingSseMultipartInvocation(ClientMethod convenienceMethod, ClientMethod protocolMethod,
        String lastEventIdName, JavaBlock methodBlock, java.util.function.Consumer<JavaBlock> requestSupplierBody) {
        String serializerName = convenienceMethod.getSseMetadata().getSerializerType().getName();
        String terminalFrameArg = convenienceMethod.getSseMetadata().hasTerminalSentinel()
            ? ", " + serializerName + "::isTerminalFrame"
            : "";
        methodBlock.line(
            "return " + SseUtil.getReconnectRuntimeType().getName() + ".toIterableStream(" + lastEventIdName + " -> {");
        methodBlock.indent(() -> requestSupplierBody.accept(methodBlock));
        methodBlock.line("}, " + serializerName + "::deserialize, "
            + SseUtil.getClientTerminalPredicate(convenienceMethod) + terminalFrameArg + ");");
    }

    @Override
    protected void writeThrowException(ClientMethodType methodType, String exceptionExpression, JavaBlock methodBlock) {
        if (JavaSettings.getInstance().isUseClientLogger()) {
            methodBlock.line(String.format("throw LOGGER.atError().log(%s);", exceptionExpression));
        } else {
            methodBlock.line(String.format("throw %s;", exceptionExpression));
        }
    }

    private static String getMethodInvokeViaAsyncClient(ClientMethod convenienceMethod) {
        List<String> parameterNames = convenienceMethod.getMethodInputParameters()
            .stream()
            .filter(p -> !convenienceMethod.isPageStreamingType()
                || !convenienceMethod.getMethodPageDetails().shouldHideParameter(p))
            .map(ClientMethodParameter::getName)
            .collect(Collectors.toList());

        return String.format("%1$s.%2$s(%3$s)", ASYNC_CLIENT_VAR_NAME, convenienceMethod.getName(),
            String.join(", ", parameterNames));
    }

    private String getProtocolMethodResponseStatement(ClientMethod protocolMethod, String invocationExpression) {
        String statement = String.format("%1$s(%2$s)", getMethodName(protocolMethod), invocationExpression);

        return String.format("%1$s protocolMethodResponse = %2$s;", protocolMethod.getReturnValue().getType(),
            statement);
    }

}
