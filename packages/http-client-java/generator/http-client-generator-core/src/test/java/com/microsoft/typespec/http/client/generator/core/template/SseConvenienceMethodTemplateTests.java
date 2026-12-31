// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.template;

import com.microsoft.typespec.http.client.generator.core.MockUnitJavagen;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Language;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Languages;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ObjectSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Property;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Relations;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Schema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SchemaContext;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SseEventMetadata;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SseMetadata;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SseSchemaMetadata;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.StringSchema;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.mapper.Mappers;
import com.microsoft.typespec.http.client.generator.core.mapper.ModelMapper;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodParameter;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodSseMetadata;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModel;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModels;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ConvenienceMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.GenericType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ParameterTransformation;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ParameterTransformations;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ReturnValue;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.Versioning;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaBlock;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaClass;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaFile;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaFileContents;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaPackage;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaVisibility;
import com.microsoft.typespec.http.client.generator.core.util.SseUtil;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.stream.Collectors;
import javax.tools.ToolProvider;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.io.TempDir;
import org.junit.jupiter.api.parallel.Isolated;

@Isolated
public class SseConvenienceMethodTemplateTests {
    @TempDir
    Path compilationDirectory;

    @AfterEach
    public void restoreSettings() {
        new MockUnitJavagen();
        ClientModels.getInstance().clear();
        JavaSettings.clear();
    }

    @Test
    public void avoidsEnclosingParametersAndSuffixes() {
        String output = render(true, List.of("response", "response1"), List.of());
        Assertions.assertTrue(output.contains(".flatMapMany(response2 -> "), output);
        Assertions.assertTrue(output.contains("toFlux(response2, "), output);
    }

    @Test
    public void avoidsTransformationLocalsAndSuffixes() {
        String output = render(true, List.of("response1"), List.of("response", "response2"));
        Assertions.assertTrue(output.contains(".flatMapMany(response3 -> "), output);
        Assertions.assertTrue(output.contains("toFlux(response3, "), output);
    }

    @Test
    public void preservesOrdinaryNamesAndNamedTerminalReferences() {
        for (boolean async : List.of(false, true)) {
            String output = render(async, List.of(), List.of());
            Assertions.assertTrue(output.contains(", Event::isTerminal)"), output);
            if (async) {
                Assertions.assertTrue(output.contains(".flatMapMany(response -> "), output);
            }
        }
    }

    @Test
    public void preservesFullAuthoredDescriptionAndStandardSseGuidance() {
        String description = "First sentence. Second sentence with https://example.com/v1.2 and "
            + "{@link java.time.Instant#parse(CharSequence)}.\nFinal authored line.";
        for (boolean async : List.of(false, true)) {
            String output = renderMethod(async, description);
            Assertions.assertTrue(output.contains("First sentence."), output);
            Assertions.assertTrue(output.contains("Second sentence with https://example.com/v1.2"), output);
            Assertions.assertTrue(output.contains("{@link java.time.Instant#parse(CharSequence)}"), output);
            Assertions.assertTrue(output.contains("Final authored line."), output);
            Assertions.assertTrue(output.contains("see {@link Event} for the known subtypes"), output);
            Assertions.assertFalse(output.contains("UpdateStreamEvent#getValue()"), output);
            Assertions.assertTrue(
                output.contains("terminal {@code response.completed} or {@code error} event is emitted before"),
                output);
            Assertions.assertTrue(output.contains("The client does not reconnect automatically."), output);
            if (async) {
                Assertions.assertTrue(output.contains("reactive error path"), output);
            } else {
                Assertions.assertTrue(output.contains("Events are decoded lazily by a single iterator."), output);
                Assertions.assertTrue(output.contains("Use try-with-resources"), output);
            }
        }
    }

    @Test
    public void emptyDescriptionStillRendersSseGuidance() {
        for (boolean async : List.of(false, true)) {
            String output = renderMethod(async, "");
            Assertions.assertTrue(output.contains("Events are polymorphic: see {@link Event} for the known subtypes."),
                output);
            Assertions.assertFalse(output.contains("null"), output);
        }
    }

    @Test
    public void passesTerminalFramePredicateWhenTerminalSentinelPresent() {
        for (boolean async : List.of(false, true)) {
            SseMetadata metadata = metadata("test", eventDefinition("update", false));
            ClientMethod protocol
                = new ClientMethod.Builder().name(async ? "readWithResponseAsync" : "readWithResponse")
                    .parameters(List.of(ClientMethodParameter.REQUEST_OPTIONS_PARAMETER))
                    .proxyMethod(new ProxyMethod.Builder().name("read")
                        .parameters(List.of())
                        .allParameters(List.of())
                        .httpMethod(io.clientcore.core.http.models.HttpMethod.GET)
                        .returnType(ClassType.BINARY_DATA)
                        .build())
                    .type(async ? ClientMethodType.SimpleAsyncRestResponse : ClientMethodType.SimpleSyncRestResponse)
                    .methodVisibility(JavaVisibility.Public)
                    .methodVisibilityInWrapperClient(JavaVisibility.Public)
                    .returnValue(new ReturnValue("response",
                        async
                            ? GenericType.mono(GenericType.response(ClassType.BINARY_DATA))
                            : GenericType.response(ClassType.BINARY_DATA)))
                    .build();
            ClassType eventType = eventType(metadata);
            ClientMethod convenience = new ClientMethod.Builder().name(async ? "readAsync" : "read")
                .description("Reads events.")
                .parameters(List.of())
                .parameterTransformations(new ParameterTransformations(List.of()))
                .proxyMethod(protocol.getProxyMethod())
                .sseMetadata(new ClientMethodSseMetadata(eventType, SseUtil.getSerializerType(metadata.getBaseSchema()),
                    List.of(), true))
                .type(async ? ClientMethodType.SseAsync : ClientMethodType.SseSync)
                .methodVisibility(JavaVisibility.Public)
                .methodVisibilityInWrapperClient(JavaVisibility.Public)
                .returnValue(new ReturnValue("events",
                    async ? GenericType.flux(eventType) : GenericType.closeableIterableStream(eventType)))
                .build();
            JavaFileContents contents = new JavaFileContents();
            ConvenienceMethodTemplateBase template
                = async ? ConvenienceAsyncMethodTemplate.getInstance() : ConvenienceSyncMethodTemplate.getInstance();
            template.write(new ConvenienceMethod(protocol, List.of(convenience)), new JavaClass(contents),
                new HashSet<>());
            String output = contents.toString();
            Assertions.assertTrue(output.contains("EventSerializer::isTerminalFrame"), output);
            Assertions.assertTrue(output.contains("ServerSentEventStreamHelper."), output);
            Assertions.assertFalse(output.contains("ServerSentEventStreamReconnectHelper"), output);
        }
    }

    @Test
    public void emitsReconnectFactoryAndJavadocWhenSseReconnectEnabled() {
        new MockUnitJavagen() {
            @SuppressWarnings("unchecked")
            @Override
            public <T> T getValue(String key,
                io.clientcore.core.utils.IOExceptionCheckedFunction<String, T> converter) {
                if ("enable-sse-reconnect".equals(key)) {
                    return (T) Boolean.TRUE;
                }
                return super.getValue(key, converter);
            }
        };
        JavaSettings.clear();
        for (boolean async : List.of(false, true)) {
            SseMetadata metadata = metadata("test", eventDefinition("update", false));
            ClientMethod protocol
                = new ClientMethod.Builder().name(async ? "readWithResponseAsync" : "readWithResponse")
                    .parameters(List.of(ClientMethodParameter.REQUEST_OPTIONS_PARAMETER))
                    .proxyMethod(new ProxyMethod.Builder().name("read")
                        .parameters(List.of())
                        .allParameters(List.of())
                        .httpMethod(io.clientcore.core.http.models.HttpMethod.GET)
                        .returnType(ClassType.BINARY_DATA)
                        .build())
                    .type(async ? ClientMethodType.SimpleAsyncRestResponse : ClientMethodType.SimpleSyncRestResponse)
                    .methodVisibility(JavaVisibility.Public)
                    .methodVisibilityInWrapperClient(JavaVisibility.Public)
                    .returnValue(new ReturnValue("response",
                        async
                            ? GenericType.mono(GenericType.response(ClassType.BINARY_DATA))
                            : GenericType.response(ClassType.BINARY_DATA)))
                    .build();
            ClassType eventType = eventType(metadata);
            ClientMethod convenience = new ClientMethod.Builder().name(async ? "readAsync" : "read")
                .description("Reads events.")
                .parameters(List.of())
                .parameterTransformations(new ParameterTransformations(List.of()))
                .proxyMethod(protocol.getProxyMethod())
                .sseMetadata(new ClientMethodSseMetadata(eventType, SseUtil.getSerializerType(metadata.getBaseSchema()),
                    List.of(), true))
                .type(async ? ClientMethodType.SseAsync : ClientMethodType.SseSync)
                .methodVisibility(JavaVisibility.Public)
                .methodVisibilityInWrapperClient(JavaVisibility.Public)
                .returnValue(new ReturnValue("events",
                    async ? GenericType.flux(eventType) : GenericType.closeableIterableStream(eventType)))
                .build();
            Set<String> imports = new HashSet<>();
            ConvenienceMethodTemplateBase template
                = async ? ConvenienceAsyncMethodTemplate.getInstance() : ConvenienceSyncMethodTemplate.getInstance();
            template.addImports(imports, List.of(new ConvenienceMethod(protocol, List.of(convenience))));
            Assertions.assertTrue(imports.contains("java.util.function.Function"), imports.toString());
            Assertions.assertTrue(imports.stream().anyMatch(i -> i.endsWith(".ServerSentEventStreamReconnectHelper")),
                imports.toString());

            JavaFileContents contents = new JavaFileContents();
            template.write(new ConvenienceMethod(protocol, List.of(convenience)), new JavaClass(contents),
                new HashSet<>());
            String output = contents.toString();
            Assertions.assertTrue(output.contains("Function<String, RequestOptions> requestOptionsFactory"), output);
            Assertions.assertTrue(output.contains("HttpHeaderName.fromString(\"Last-Event-ID\")"), output);
            Assertions.assertTrue(
                output.contains("httpRequest.getHeaders().remove(HttpHeaderName.fromString(\"Last-Event-ID\"))"),
                output);
            Assertions.assertTrue(output.contains("ServerSentEventStreamReconnectHelper."), output);
            Assertions.assertTrue(output.contains("EventSerializer::isTerminalFrame"), output);
            Assertions.assertTrue(output.contains("automatically reconnects"), output);
            Assertions.assertFalse(output.contains("The client does not reconnect automatically."), output);
        }
    }

    @Test
    public void preparesRequiredJsonMergePatchBodyOnceUpFrontWhenSseReconnectEnabled() {
        new MockUnitJavagen() {
            @SuppressWarnings("unchecked")
            @Override
            public <T> T getValue(String key,
                io.clientcore.core.utils.IOExceptionCheckedFunction<String, T> converter) {
                if ("enable-sse-reconnect".equals(key)) {
                    return (T) Boolean.TRUE;
                }
                return super.getValue(key, converter);
            }
        };
        JavaSettings.clear();

        ClassType patchModelType = new ClassType.Builder().packageName("test.models").name("PatchModel").build();
        ClientModel patchModel = new ClientModel.Builder().packageName("test.models")
            .name("PatchModel")
            .type(patchModelType)
            .implementationDetails(
                new com.microsoft.typespec.http.client.generator.core.model.clientmodel.ImplementationDetails.Builder()
                    .usages(Set.of(
                        com.microsoft.typespec.http.client.generator.core.model.clientmodel.ImplementationDetails.Usage.JSON_MERGE_PATCH))
                    .build())
            .build();
        ClientModels.getInstance().addModel(patchModel);

        com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodParameter proxyBodyParam
            = new com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodParameter.Builder()
                .name("body")
                .requestParameterName("body")
                .requestParameterLocation(
                    com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.RequestParameterLocation.BODY)
                .rawType(patchModelType)
                .wireType(ClassType.BINARY_DATA)
                .clientType(ClassType.BINARY_DATA)
                .required(true)
                .build();
        ClientMethodParameter protocolBodyParam = new ClientMethodParameter.Builder().name("body")
            .annotations(List.of())
            .requestParameterLocation(
                com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.RequestParameterLocation.BODY)
            .rawType(patchModelType)
            .wireType(ClassType.BINARY_DATA)
            .required(true)
            .build();
        ClientMethodParameter convenienceBodyParam = new ClientMethodParameter.Builder().name("body")
            .annotations(List.of())
            .requestParameterLocation(
                com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.RequestParameterLocation.BODY)
            .rawType(patchModelType)
            .wireType(patchModelType)
            .required(true)
            .build();

        for (boolean async : List.of(false, true)) {
            SseMetadata metadata = metadata("test", eventDefinition("update", false));
            ProxyMethod proxy = new ProxyMethod.Builder().name("patchStream")
                .requestContentType("application/merge-patch+json")
                .parameters(List.of(proxyBodyParam))
                .allParameters(List.of(proxyBodyParam))
                .httpMethod(io.clientcore.core.http.models.HttpMethod.PATCH)
                .returnType(ClassType.BINARY_DATA)
                .build();
            ClientMethod protocol
                = new ClientMethod.Builder().name(async ? "patchStreamWithResponseAsync" : "patchStreamWithResponse")
                    .parameters(List.of(protocolBodyParam, ClientMethodParameter.REQUEST_OPTIONS_PARAMETER))
                    .proxyMethod(proxy)
                    .type(async ? ClientMethodType.SimpleAsyncRestResponse : ClientMethodType.SimpleSyncRestResponse)
                    .methodVisibility(JavaVisibility.Public)
                    .methodVisibilityInWrapperClient(JavaVisibility.Public)
                    .returnValue(new ReturnValue("response",
                        async
                            ? GenericType.mono(GenericType.response(ClassType.BINARY_DATA))
                            : GenericType.response(ClassType.BINARY_DATA)))
                    .build();
            ClassType eventType = eventType(metadata);
            ClientMethod convenience = new ClientMethod.Builder().name(async ? "patchStreamAsync" : "patchStream")
                .description("Streams merge-patch updates.")
                .parameters(List.of(convenienceBodyParam))
                .parameterTransformations(new ParameterTransformations(List.of()))
                .proxyMethod(proxy)
                .sseMetadata(new ClientMethodSseMetadata(eventType, SseUtil.getSerializerType(metadata.getBaseSchema()),
                    List.of(), false))
                .type(async ? ClientMethodType.SseAsync : ClientMethodType.SseSync)
                .methodVisibility(JavaVisibility.Public)
                .methodVisibilityInWrapperClient(JavaVisibility.Public)
                .returnValue(new ReturnValue("events",
                    async ? GenericType.flux(eventType) : GenericType.closeableIterableStream(eventType)))
                .build();

            JavaFileContents contents = new JavaFileContents();
            ConvenienceMethodTemplateBase template
                = async ? ConvenienceAsyncMethodTemplate.getInstance() : ConvenienceSyncMethodTemplate.getInstance();
            template.write(new ConvenienceMethod(protocol, List.of(convenience)), new JavaClass(contents),
                new HashSet<>());
            String output = contents.toString();
            Assertions.assertTrue(output.contains(
                "JsonMergePatchHelper.getPatchModelAccessor().prepareModelForJsonMergePatch(body, true);"), output);
            Assertions.assertTrue(output.contains("BinaryData bodyInBinaryData = BinaryData.fromObject(body);"),
                output);
            Assertions.assertTrue(output.contains("bodyInBinaryData.getLength();"), output);
            Assertions.assertTrue(
                output.contains(
                    "JsonMergePatchHelper.getPatchModelAccessor().prepareModelForJsonMergePatch(body, false);"),
                output);
            Assertions.assertTrue(
                output.contains("patchStreamWithResponse(bodyInBinaryData, requestOptionsFactory.apply(lastEventId))"),
                output);
        }
    }

    @Test
    public void keepsMultipartRequestOptionsInSamePerAttemptLambdaWhenSseReconnectEnabled() {
        new MockUnitJavagen() {
            @SuppressWarnings("unchecked")
            @Override
            public <T> T getValue(String key,
                io.clientcore.core.utils.IOExceptionCheckedFunction<String, T> converter) {
                if ("enable-sse-reconnect".equals(key)) {
                    return (T) Boolean.TRUE;
                }
                return super.getValue(key, converter);
            }
        };
        JavaSettings.clear();

        ClassType multipartModelType = new ClassType.Builder().packageName("test.models").name("UploadModel").build();
        ClientModel multipartModel = new ClientModel.Builder().packageName("test.models")
            .name("UploadModel")
            .type(multipartModelType)
            .properties(List.of(
                new com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModelProperty.Builder()
                    .name("note")
                    .serializedName("note")
                    .clientType(ClassType.STRING)
                    .wireType(ClassType.STRING)
                    .required(true)
                    .build()))
            .serializationFormats(Set
                .of(com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.KnownMediaType.MULTIPART
                    .value()))
            .build();
        ClientModels.getInstance().addModel(multipartModel);

        com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodParameter proxyBodyParam
            = new com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodParameter.Builder()
                .name("body")
                .requestParameterName("body")
                .requestParameterLocation(
                    com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.RequestParameterLocation.BODY)
                .rawType(multipartModelType)
                .wireType(ClassType.BINARY_DATA)
                .clientType(ClassType.BINARY_DATA)
                .required(true)
                .build();
        ClientMethodParameter protocolBodyParam = new ClientMethodParameter.Builder().name("body")
            .annotations(List.of())
            .requestParameterLocation(
                com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.RequestParameterLocation.BODY)
            .rawType(multipartModelType)
            .wireType(ClassType.BINARY_DATA)
            .required(true)
            .build();
        ClientMethodParameter convenienceBodyParam = new ClientMethodParameter.Builder().name("body")
            .annotations(List.of())
            .requestParameterLocation(
                com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.RequestParameterLocation.BODY)
            .rawType(multipartModelType)
            .wireType(multipartModelType)
            .required(true)
            .build();

        for (boolean async : List.of(false, true)) {
            SseMetadata metadata = metadata("test", eventDefinition("update", false));
            ProxyMethod proxy = new ProxyMethod.Builder().name("uploadStream")
                .requestContentType("multipart/form-data")
                .parameters(List.of(proxyBodyParam))
                .allParameters(List.of(proxyBodyParam))
                .httpMethod(io.clientcore.core.http.models.HttpMethod.POST)
                .returnType(ClassType.BINARY_DATA)
                .build();
            ClientMethod protocol
                = new ClientMethod.Builder().name(async ? "uploadStreamWithResponseAsync" : "uploadStreamWithResponse")
                    .parameters(List.of(protocolBodyParam, ClientMethodParameter.REQUEST_OPTIONS_PARAMETER))
                    .proxyMethod(proxy)
                    .type(async ? ClientMethodType.SimpleAsyncRestResponse : ClientMethodType.SimpleSyncRestResponse)
                    .methodVisibility(JavaVisibility.Public)
                    .methodVisibilityInWrapperClient(JavaVisibility.Public)
                    .returnValue(new ReturnValue("response",
                        async
                            ? GenericType.mono(GenericType.response(ClassType.BINARY_DATA))
                            : GenericType.response(ClassType.BINARY_DATA)))
                    .build();
            ClassType eventType = eventType(metadata);
            ClientMethod convenience = new ClientMethod.Builder().name(async ? "uploadStreamAsync" : "uploadStream")
                .description("Streams multipart upload events.")
                .parameters(List.of(convenienceBodyParam))
                .parameterTransformations(new ParameterTransformations(List.of()))
                .proxyMethod(proxy)
                .sseMetadata(new ClientMethodSseMetadata(eventType, SseUtil.getSerializerType(metadata.getBaseSchema()),
                    List.of(), false))
                .type(async ? ClientMethodType.SseAsync : ClientMethodType.SseSync)
                .methodVisibility(JavaVisibility.Public)
                .methodVisibilityInWrapperClient(JavaVisibility.Public)
                .returnValue(new ReturnValue("events",
                    async ? GenericType.flux(eventType) : GenericType.closeableIterableStream(eventType)))
                .build();

            JavaFileContents contents = new JavaFileContents();
            ConvenienceMethodTemplateBase template
                = async ? ConvenienceAsyncMethodTemplate.getInstance() : ConvenienceSyncMethodTemplate.getInstance();
            template.write(new ConvenienceMethod(protocol, List.of(convenience)), new JavaClass(contents),
                new HashSet<>());
            String output = contents.toString();
            Assertions.assertFalse(output.contains("requestOptionsFactory"), output);
            Assertions.assertTrue(output.contains("RequestOptions requestOptions = new RequestOptions();"), output);
            Assertions.assertTrue(output.contains("new MultipartFormDataHelper(requestOptions)"), output);
            Assertions.assertTrue(output.contains("HttpHeaderName.fromString(\"Last-Event-ID\")"), output);
            Assertions.assertTrue(output.contains("return uploadStreamWithResponse("), output);
            Assertions.assertTrue(output.contains(", requestOptions);"), output);
        }
    }

    @Test
    public void importsReactorFluxForSseMethods() {
        SseMetadata metadata = metadata("test", eventDefinition("update", false));
        ClientMethod protocol = new ClientMethod.Builder().name("readWithResponseAsync")
            .parameters(List.of())
            .type(ClientMethodType.SimpleAsyncRestResponse)
            .methodVisibility(JavaVisibility.Public)
            .returnValue(new ReturnValue("response", GenericType.mono(GenericType.response(ClassType.BINARY_DATA))))
            .build();
        ClientMethod convenience = new ClientMethod.Builder().name("read")
            .parameters(List.of())
            .sseMetadata(clientMetadata(metadata))
            .type(ClientMethodType.SseAsync)
            .methodVisibility(JavaVisibility.Public)
            .returnValue(new ReturnValue("events", GenericType.flux(eventType(metadata))))
            .build();
        Set<String> imports = new HashSet<>();

        ConvenienceAsyncMethodTemplate.getInstance()
            .addImports(imports, List.of(new ConvenienceMethod(protocol, List.of(convenience))));

        Assertions.assertTrue(imports.contains(ClassType.FLUX.getFullName()), imports.toString());
    }

    @Test
    public void qualifiesVersionedSseFluxError() throws IOException {
        ClientMethodParameter added = new ClientMethodParameter.Builder().name("added")
            .annotations(List.of())
            .wireType(ClassType.STRING)
            .versioning(new Versioning.Builder().added(List.of("2026-01-01")).build())
            .build();
        ClientMethod convenience
            = new ClientMethod.Builder().parameters(List.of()).type(ClientMethodType.SseAsync).build();
        JavaFileContents contents = new JavaFileContents();
        ConvenienceAsyncMethodTemplate.getInstance()
            .writeValidationForVersioning(convenience,
                Set.of(new ConvenienceMethodTemplateBase.MethodParameter(null, added)), new JavaBlock(contents));

        String validation = contents.toString();
        Path client = compilationDirectory.resolve("VersionedSseValidationCompilation.java");
        String source = "package test;\n" + "import java.util.Arrays;\n" + "import reactor.core.publisher.Flux;\n"
            + "public class VersionedSseValidationCompilation {\n"
            + "    private final ServiceClient serviceClient = new ServiceClient();\n"
            + "    public Flux<String> read(String added) {\n" + validation + "\n" + "        return Flux.empty();\n"
            + "    }\n" + "    private static final class ServiceClient {\n"
            + "        private ServiceVersion getServiceVersion() { return new ServiceVersion(); }\n" + "    }\n"
            + "    private static final class ServiceVersion {\n"
            + "        private String getVersion() { return \"2025-01-01\"; }\n" + "    }\n" + "}\n";
        Files.writeString(client, source);
        ByteArrayOutputStream diagnostics = new ByteArrayOutputStream();
        int result = ToolProvider.getSystemJavaCompiler()
            .run(null, diagnostics, diagnostics, "--release", "11", "-classpath",
                System.getProperty("surefire.test.class.path", System.getProperty("java.class.path")), "-d",
                compilationDirectory.toString(), client.toString());

        Assertions.assertEquals(0, result, () -> diagnostics.toString(StandardCharsets.UTF_8) + "\n" + source);
        Assertions.assertTrue(validation.contains("return Flux.error("), validation);
    }

    @Test
    public void compilesNormalSseReferencesAndResponseLambdaNames() throws IOException {
        for (String namespace : List.of("com.example", "contoso.example", "response.example")) {
            JavaSettings.clear();
            MockUnitJavagen host = new MockUnitJavagen() {
                @Override
                @SuppressWarnings("unchecked")
                public <T> T getValue(String key,
                    io.clientcore.core.utils.IOExceptionCheckedFunction<String, T> converter) {
                    return "namespace".equals(key) ? (T) namespace : super.getValue(key, converter);
                }
            };
            SseMetadata metadata = metadata(namespace.equals("contoso.example") ? "response" : "events",
                eventDefinition("update", true));
            JavaPackage javaPackage = new JavaPackage(host);
            addMappedSseFamily(javaPackage, metadata);
            for (String resource : List.of("ServerSentEventStreamHelper", "ServerSentEventStreamResponse")) {
                javaPackage.addJavaFromResources(SseUtil.getRuntimePackage(), resource);
            }
            List<Path> sources = new ArrayList<>();
            for (JavaFile javaFile : javaPackage.getJavaFiles()) {
                Path source = compilationDirectory.resolve(namespace).resolve(javaFile.getFilePath());
                Files.createDirectories(source.getParent());
                Files.writeString(source, javaFile.getContents().toString());
                sources.add(source);
            }
            List<String> names = List.of("authorization", "request", "events", "event", "event1");
            String parameterNames = names.stream().map(name -> "String " + name).collect(Collectors.joining(", "));
            StringBuilder client = new StringBuilder("package ").append(namespace)
                .append(";\nimport java.util.Arrays;\n")
                .append("import reactor.core.publisher.Flux;\n")
                .append("import ")
                .append(eventType(metadata).getPackage())
                .append(".Event;\n")
                .append("import ")
                .append(SseUtil.getSerializerType(metadata.getBaseSchema()).getPackage())
                .append(".EventSerializer;\n")
                .append("import ")
                .append(SseUtil.getRuntimePackage())
                .append(".ServerSentEventStreamHelper;\n")
                .append("public class ShadowingClient {\n")
                .append("private final ServiceClient serviceClient = new ServiceClient();\n")
                .append("private final Object requestOptions = null;\n");
            for (boolean async : List.of(false, true)) {
                for (boolean local : List.of(false, true)) {
                    String body = render(async, local ? List.of() : names, local ? names : List.of(), metadata);
                    String eventType = eventType(metadata).getName();
                    client.append("public ")
                        .append(async
                            ? "Flux<" + eventType.substring(eventType.lastIndexOf('.') + 1) + ">"
                            : "com.azure.core.util.CloseableIterableStream<" + eventType + ">")
                        .append(" read")
                        .append(async)
                        .append(local)
                        .append("(")
                        .append(local ? "" : parameterNames)
                        .append(") {\n");
                    if (local) {
                        for (String name : names) {
                            client.append("String ").append(name).append(" = null;\n");
                        }
                    }
                    client.append(body).append("}\n");
                }
            }
            ClientMethodParameter added = new ClientMethodParameter.Builder().name("reactor")
                .annotations(List.of())
                .wireType(ClassType.STRING)
                .versioning(new Versioning.Builder().added(List.of("2026-01-01")).build())
                .build();
            JavaFileContents validation = new JavaFileContents();
            ConvenienceAsyncMethodTemplate.getInstance()
                .writeValidationForVersioning(
                    new ClientMethod.Builder().parameters(List.of()).type(ClientMethodType.SseAsync).build(),
                    Set.of(new ConvenienceMethodTemplateBase.MethodParameter(null,
                        parameter(added.getName()).newBuilder().versioning(added.getVersioning()).build())),
                    new JavaBlock(validation));
            client.append("public Flux<String> versioned(String ")
                .append("reactor")
                .append(") {\n")
                .append(validation)
                .append("return Flux.empty();\n}\n")
                .append(
                    "com.azure.core.http.rest.Response<com.azure.core.util.BinaryData> readWithResponse(Object options) { return null; }\n")
                .append(
                    "reactor.core.publisher.Mono<com.azure.core.http.rest.Response<com.azure.core.util.BinaryData>> readAsyncWithResponse(Object options) { return null; }\n")
                .append("private static final class ServiceClient {\n")
                .append("ServiceVersion getServiceVersion() { return new ServiceVersion(); }\n}\n")
                .append(
                    "private static final class ServiceVersion { String getVersion() { return \"2025-01-01\"; } }\n}\n");
            Path clientSource = compilationDirectory.resolve(namespace).resolve("ShadowingClient.java");
            Files.writeString(clientSource, client);
            sources.add(clientSource);
            List<String> arguments = new ArrayList<>(List.of("--release", "11", "-classpath",
                System.getProperty("surefire.test.class.path", System.getProperty("java.class.path")), "-d",
                compilationDirectory.resolve(namespace).toString()));
            arguments.addAll(sources.stream().map(Path::toString).collect(Collectors.toList()));
            ByteArrayOutputStream diagnostics = new ByteArrayOutputStream();
            Assertions.assertEquals(0,
                ToolProvider.getSystemJavaCompiler()
                    .run(null, diagnostics, diagnostics, arguments.toArray(new String[0])),
                () -> diagnostics.toString(StandardCharsets.UTF_8) + "\n" + client);
        }
    }

    private static String render(boolean async, List<String> parameters, List<String> locals) {
        return render(async, parameters, locals, metadata("test", eventDefinition("update", true)));
    }

    private static String render(boolean async, List<String> parameters, List<String> locals, SseMetadata metadata) {
        ProxyMethod proxy = new ProxyMethod.Builder().name("read")
            .parameters(List.of())
            .allParameters(List.of())
            .responseBodyType(ClassType.BINARY_DATA)
            .rawResponseBodyType(ClassType.STRING)
            .responseContentTypes(java.util.Set.of("text/event-stream"))
            .build();
        ClientMethod protocol = new ClientMethod.Builder().name(async ? "readAsyncWithResponse" : "readWithResponse")
            .parameters(List.of())
            .proxyMethod(proxy)
            .type(async ? ClientMethodType.SimpleAsyncRestResponse : ClientMethodType.SimpleSyncRestResponse)
            .returnValue(new ReturnValue("response",
                async
                    ? GenericType.mono(GenericType.response(ClassType.BINARY_DATA))
                    : GenericType.response(ClassType.BINARY_DATA)))
            .build();
        ClientMethod convenience = new ClientMethod.Builder().name("read")
            .parameters(
                parameters.stream().map(SseConvenienceMethodTemplateTests::parameter).collect(Collectors.toList()))
            .parameterTransformations(new ParameterTransformations(locals.stream()
                .map(name -> new ParameterTransformation(parameter(name), List.of()))
                .collect(Collectors.toList())))
            .proxyMethod(proxy)
            .sseMetadata(clientMetadata(metadata))
            .type(async ? ClientMethodType.SseAsync : ClientMethodType.SseSync)
            .returnValue(new ReturnValue("events",
                async ? GenericType.flux(ClassType.STRING) : GenericType.closeableIterableStream(ClassType.STRING)))
            .build();
        JavaFileContents contents = new JavaFileContents();
        ConvenienceMethodTemplateBase template
            = async ? ConvenienceAsyncMethodTemplate.getInstance() : ConvenienceSyncMethodTemplate.getInstance();
        template.writeInvocationAndConversion(convenience, protocol, "requestOptions", new JavaBlock(contents),
            new HashSet<>());
        return contents.toString();
    }

    private static String renderMethod(boolean async, String description) {
        new MockUnitJavagen();
        JavaSettings.clear();
        SseMetadata metadata = metadata("test", eventDefinition("update", false),
            eventDefinition("response.completed", true), eventDefinition("error", true));
        ProxyMethod proxy = new ProxyMethod.Builder().name("read")
            .parameters(List.of())
            .allParameters(List.of())
            .responseBodyType(ClassType.BINARY_DATA)
            .rawResponseBodyType(ClassType.STRING)
            .responseContentTypes(java.util.Set.of("text/event-stream"))
            .build();
        ClientMethod protocol = new ClientMethod.Builder().name(async ? "readWithResponseAsync" : "readWithResponse")
            .description(description)
            .parameters(List.of())
            .proxyMethod(proxy)
            .type(async ? ClientMethodType.SimpleAsyncRestResponse : ClientMethodType.SimpleSyncRestResponse)
            .methodVisibility(JavaVisibility.Public)
            .methodVisibilityInWrapperClient(JavaVisibility.Public)
            .returnValue(new ReturnValue("response",
                async
                    ? GenericType.mono(GenericType.response(ClassType.BINARY_DATA))
                    : GenericType.response(ClassType.BINARY_DATA)))
            .build();
        ClassType eventType = eventType(metadata);
        ClientMethod convenience = new ClientMethod.Builder().name(async ? "readAsync" : "read")
            .description(description)
            .parameters(List.of())
            .parameterTransformations(new ParameterTransformations(List.of()))
            .proxyMethod(proxy)
            .sseMetadata(clientMetadata(metadata))
            .type(async ? ClientMethodType.SseAsync : ClientMethodType.SseSync)
            .methodVisibility(JavaVisibility.Public)
            .methodVisibilityInWrapperClient(JavaVisibility.Public)
            .returnValue(new ReturnValue("events",
                async ? GenericType.flux(eventType) : GenericType.closeableIterableStream(eventType)))
            .build();
        JavaFileContents contents = new JavaFileContents();
        ConvenienceMethodTemplateBase template
            = async ? ConvenienceAsyncMethodTemplate.getInstance() : ConvenienceSyncMethodTemplate.getInstance();
        template.write(new ConvenienceMethod(protocol, List.of(convenience)), new JavaClass(contents), new HashSet<>());
        return contents.toString();
    }

    private static ClientMethodSseMetadata clientMetadata(SseMetadata metadata) {
        ClassType eventType = eventType(metadata);
        return new ClientMethodSseMetadata(eventType, SseUtil.getSerializerType(metadata.getBaseSchema()),
            metadata.getEvents()
                .stream()
                .filter(SseEventMetadata::isTerminal)
                .map(SseEventMetadata::getName)
                .collect(Collectors.toList()));
    }

    private static ClassType eventType(SseMetadata metadata) {
        return Mappers.getObjectMapper().map(metadata.getBaseSchema());
    }

    private static void addMappedSseFamily(JavaPackage javaPackage, SseMetadata metadata) {
        ClientModels.getInstance().clear();
        ObjectSchema baseSchema = metadata.getBaseSchema();
        SseSchemaMetadata baseMetadata = new SseSchemaMetadata();
        baseMetadata.setStreamName(metadata.getStreamName());
        baseSchema.setSseMetadata(baseMetadata);
        baseSchema.setUsage(Set.of(SchemaContext.OUTPUT, SchemaContext.PUBLIC, SchemaContext.SSE));
        List<Schema> eventSchemas
            = metadata.getEvents().stream().map(SseEventMetadata::getEventSchema).collect(Collectors.toList());
        Relations children = new Relations();
        children.setImmediate(eventSchemas);
        children.setAll(eventSchemas);
        baseSchema.setChildren(children);
        for (SseEventMetadata event : metadata.getEvents()) {
            event.getEventSchema().setUsage(Set.of(SchemaContext.OUTPUT, SchemaContext.PUBLIC, SchemaContext.SSE));
            SseSchemaMetadata eventMetadata = new SseSchemaMetadata();
            eventMetadata.setStreamName(metadata.getStreamName());
            eventMetadata.setEventName(event.getName());
            eventMetadata.setTerminal(event.isTerminal());
            event.getEventSchema().setSseMetadata(eventMetadata);
        }
        ClientModel baseModel = ModelMapper.getInstance().map(baseSchema);
        List<ObjectSchema> schemas = new ArrayList<>();
        schemas.add(baseSchema);
        metadata.getEvents().forEach(event -> schemas.add(event.getEventSchema()));
        for (ObjectSchema schema : schemas) {
            ClientModel model = ModelMapper.getInstance().map(schema);
            javaPackage.addModel(model.getPackage(), model.getName(), model);
        }
        javaPackage.addSseEventSerializer(baseModel);
    }

    private static EventDefinition eventDefinition(String name, boolean terminal) {
        return new EventDefinition(name, terminal);
    }

    private static SseMetadata metadata(String namespace, EventDefinition... definitions) {
        ObjectSchema baseSchema = objectSchema("Event", namespace);
        StringSchema eventNameSchema = new StringSchema();
        eventNameSchema.setType(Schema.AllSchemaTypes.STRING);
        baseSchema.setProperties(List.of(property("eventName", eventNameSchema)));
        List<SseEventMetadata> events = new ArrayList<>();
        for (EventDefinition definition : definitions) {
            ObjectSchema eventSchema = objectSchema(toWrapperName(definition.name), namespace);
            Relations parents = new Relations();
            parents.setImmediate(List.of(baseSchema));
            parents.setAll(List.of(baseSchema));
            eventSchema.setParents(parents);
            StringSchema payload = new StringSchema();
            payload.setType(Schema.AllSchemaTypes.STRING);
            eventSchema.setProperties(List.of(property("value", payload)));
            SseEventMetadata event = new SseEventMetadata();
            event.setName(definition.name);
            event.setEventSchema(eventSchema);
            event.setTerminal(definition.terminal);
            events.add(event);
        }
        SseMetadata metadata = new SseMetadata();
        metadata.setSseStreamId("Events");
        metadata.setStreamName("Events");
        metadata.setBaseSchema(baseSchema);
        metadata.setEvents(events);
        return metadata;
    }

    private static ObjectSchema objectSchema(String name, String namespace) {
        Language language = new Language();
        language.setName(name);
        language.setNamespace(namespace);
        language.setDescription(name);
        Languages languages = new Languages();
        languages.setDefault(language);
        languages.setJava(language);
        ObjectSchema schema = new ObjectSchema();
        schema.setType(Schema.AllSchemaTypes.OBJECT);
        schema.setLanguage(languages);
        return schema;
    }

    private static Property property(String name, Schema schema) {
        Language language = new Language();
        language.setName(name);
        language.setDescription(name);
        Languages languages = new Languages();
        languages.setDefault(language);
        languages.setJava(language);
        Property property = new Property();
        property.setLanguage(languages);
        property.setSerializedName(name);
        property.setRequired(true);
        property.setReadOnly(true);
        property.setSchema(schema);
        return property;
    }

    private static String toWrapperName(String eventName) {
        StringBuilder name = new StringBuilder();
        for (String segment : eventName.split("[^A-Za-z0-9]+")) {
            if (!segment.isEmpty()) {
                name.append(Character.toUpperCase(segment.charAt(0))).append(segment.substring(1));
            }
        }
        return name.append("StreamEvent").toString();
    }

    private static final class EventDefinition {
        private final String name;
        private final boolean terminal;

        private EventDefinition(String name, boolean terminal) {
            this.name = name;
            this.terminal = terminal;
        }
    }

    private static ClientMethodParameter parameter(String name) {
        return new ClientMethodParameter.Builder().name(name).annotations(List.of()).wireType(ClassType.STRING).build();
    }

}
