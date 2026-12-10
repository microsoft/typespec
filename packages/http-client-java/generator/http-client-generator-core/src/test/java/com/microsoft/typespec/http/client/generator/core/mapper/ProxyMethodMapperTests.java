// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.mapper;

import com.microsoft.typespec.http.client.generator.core.MockUnitJavagen;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Language;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Languages;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Operation;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Protocol;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Protocols;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Request;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Response;
import com.microsoft.typespec.http.client.generator.core.extension.model.extensionmodel.XmsExamples;
import com.microsoft.typespec.http.client.generator.core.extension.model.extensionmodel.XmsExtensions;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.mapper.clientcore.ClientCoreProxyMethodMapper;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodExample;
import com.microsoft.typespec.http.client.generator.core.util.XmsExampleWrapper;
import io.clientcore.core.http.models.HttpHeaderName;
import io.clientcore.core.utils.IOExceptionCheckedFunction;
import java.util.List;
import java.util.Map;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.stream.Collectors;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.parallel.Isolated;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

@Isolated
public class ProxyMethodMapperTests {
    @AfterEach
    public void resetSettings() {
        new MockUnitJavagen();
        JavaSettings.clear();
        Mappers.setFactory(new DefaultMapperFactory());
    }

    @ParameterizedTest
    @CsvSource({
        "false, false, false",
        "false, true, false",
        "false, false, true",
        "false, true, true",
        "true, false, false",
        "true, true, false",
        "true, false, true",
        "true, true, true" })
    public void sharesMappedExamplesAcrossRequests(boolean clientCore, boolean samples, boolean tests) {
        new MockUnitJavagen() {
            @Override
            @SuppressWarnings("unchecked")
            public <T> T getValue(String key, IOExceptionCheckedFunction<String, T> converter) {
                switch (key) {
                    case "generate-samples":
                        return (T) Boolean.valueOf(samples);

                    case "generate-tests":
                        return (T) Boolean.valueOf(tests);

                    default:
                        return super.getValue(key, converter);
                }
            }
        };
        JavaSettings.clear();
        AtomicInteger mappingCalls = new AtomicInteger();
        ProxyMethodExampleMapper exampleMapper = new ProxyMethodExampleMapper() {
            @Override
            public ProxyMethodExample map(XmsExampleWrapper example) {
                mappingCalls.incrementAndGet();
                return super.map(example);
            }
        };
        Mappers.setFactory(new DefaultMapperFactory() {
            @Override
            public ProxyMethodExampleMapper getProxyMethodExampleMapper() {
                return exampleMapper;
            }
        });

        Operation operation = new Operation();
        Language language = new Language();
        language.setName("read");
        Languages languages = new Languages();
        languages.setDefault(language);
        languages.setJava(language);
        operation.setLanguage(languages);
        operation.setOperationId("Widgets_Read");
        operation.setRequests(List.of(request(languages, "application/json"), request(languages, "text/plain")));
        Protocol responseHttp = new Protocol();
        responseHttp.setStatusCodes(List.of("200"));
        Protocols responseProtocols = new Protocols();
        responseProtocols.setHttp(responseHttp);
        Response response = new Response();
        response.setProtocol(responseProtocols);
        operation.setResponses(List.of(response));
        XmsExamples examples = new XmsExamples();
        examples.setExamples(
            Map.of("Read widget", Map.of("parameters", Map.of("name", "sample-widget"), "responses", Map.of("200", Map
                .of("body", Map.of("name", "sample-widget"), "headers", Map.of("x-request-id", "sample-request"))))));
        XmsExtensions extensions = new XmsExtensions();
        extensions.setXmsExamples(examples);
        operation.setExtensions(extensions);

        ProxyMethodMapper mapper = clientCore ? ClientCoreProxyMethodMapper.getInstance() : new ProxyMethodMapper();
        Map<Request, List<ProxyMethod>> mapped = mapper.map(operation);
        Assertions.assertEquals(2, mapped.size());
        mapped.values().forEach(methods -> Assertions.assertFalse(methods.isEmpty()));
        List<ProxyMethod> methods = mapped.values().stream().flatMap(List::stream).collect(Collectors.toList());
        Assertions.assertEquals(samples || tests ? 1 : 0, mappingCalls.get());
        if (samples || tests) {
            Map<String, ProxyMethodExample> shared = methods.get(0).getExamples();
            Assertions.assertEquals(1, shared.size());
            ProxyMethodExample example = shared.get("Read widget");
            Assertions.assertEquals("sample-widget", example.getParameters().get("name").getObjectValue());
            Assertions.assertEquals(200, example.getPrimaryResponse().getStatusCode());
            Assertions.assertEquals(Map.of("name", "sample-widget"), example.getPrimaryResponse().getBody());
            Assertions.assertEquals("sample-request",
                example.getPrimaryResponse().getHttpHeaders().getValue(HttpHeaderName.fromString("x-request-id")));
            Assertions.assertEquals("com.azure.mock.generated.widgets-read.read-widget",
                example.getCodeSnippetIdentifier());
            methods.forEach(method -> {
                Assertions.assertSame(shared, method.getExamples());
                Assertions.assertSame(example, method.getExamples().get("Read widget"));
            });
        } else {
            methods.forEach(method -> Assertions.assertNull(method.getExamples()));
        }
        Assertions.assertEquals(mapped, mapper.map(operation));
        Assertions.assertEquals(samples || tests ? 1 : 0, mappingCalls.get());
    }

    private static Request request(Languages languages, String contentType) {
        Protocol http = new Protocol();
        http.setMethod("GET");
        http.setUri("https://example.org");
        http.setPath("/widgets");
        http.setMediaTypes(List.of(contentType));
        Protocols protocols = new Protocols();
        protocols.setHttp(http);
        Request request = new Request();
        request.setLanguage(languages);
        request.setProtocol(protocols);
        return request;
    }
}
