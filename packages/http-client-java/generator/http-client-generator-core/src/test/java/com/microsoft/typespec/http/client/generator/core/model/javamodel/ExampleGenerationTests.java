// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.model.javamodel;

import com.microsoft.typespec.http.client.generator.core.MockUnitJavagen;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.RequestParameterLocation;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.AsyncSyncClient;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientBuilder;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodExample;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodParameter;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.GenericType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ListType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.MapType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ParameterTransformations;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProtocolExample;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodExample;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodParameter;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ReturnValue;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ServiceClient;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.TestContext;
import com.microsoft.typespec.http.client.generator.core.template.ClientMethodSampleTemplate;
import com.microsoft.typespec.http.client.generator.core.template.ClientMethodTestTemplate;
import com.microsoft.typespec.http.client.generator.core.template.ProtocolSampleTemplate;
import com.microsoft.typespec.http.client.generator.core.template.ProtocolTestTemplate;
import io.clientcore.core.http.models.HttpMethod;
import io.clientcore.core.utils.IOExceptionCheckedFunction;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.atomic.AtomicInteger;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.parallel.Isolated;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

@Isolated
public class ExampleGenerationTests {
    @AfterEach
    public void resetSettings() {
        new MockUnitJavagen();
        JavaSettings.clear();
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
    public void samplesAndTestsUseOnePreparedExample(boolean protocol, boolean samples, boolean tests) {
        MockUnitJavagen host = new MockUnitJavagen() {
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
        ServiceClient serviceClient = new ServiceClient.Builder().packageName("com.azure.mock")
            .className("ExampleClientImpl")
            .interfaceName("ExampleClient")
            .properties(List.of())
            .clientMethods(List.of())
            .methodGroupClients(List.of())
            .build();
        AsyncSyncClient syncClient = new AsyncSyncClient.Builder().packageName("com.azure.mock")
            .className("ExampleClient")
            .serviceClient(serviceClient)
            .build();
        ClientBuilder clientBuilder = new ClientBuilder("com.azure.mock", "ExampleClientBuilder", serviceClient,
            List.of(syncClient), List.of(), null);
        syncClient.setClientBuilder(clientBuilder);
        ProxyMethodParameter proxyParameter = new ProxyMethodParameter.Builder().name("name")
            .requestParameterName("name")
            .requestParameterLocation(RequestParameterLocation.PATH)
            .wireType(ClassType.STRING)
            .clientType(ClassType.STRING)
            .required(true)
            .build();
        var bodyType = protocol ? ClassType.BINARY_DATA : new MapType(new ListType(ClassType.STRING));
        ProxyMethodParameter bodyParameter = new ProxyMethodParameter.Builder().name("body")
            .requestParameterName("body")
            .requestParameterLocation(RequestParameterLocation.BODY)
            .wireType(bodyType)
            .clientType(bodyType)
            .required(true)
            .build();
        ProxyMethod proxyMethod = new ProxyMethod.Builder().name("read")
            .httpMethod(HttpMethod.GET)
            .parameters(List.of(proxyParameter, bodyParameter))
            .allParameters(List.of(proxyParameter, bodyParameter))
            .responseContentTypes(Set.of("application/json"))
            .build();
        ClientMethodParameter parameter = new ClientMethodParameter.Builder().name("name")
            .wireType(ClassType.STRING)
            .annotations(List.of())
            .required(true)
            .build();
        ClientMethod method = new ClientMethod.Builder().name("read")
            .proxyMethod(proxyMethod)
            .parameters(List.of(parameter,
                new ClientMethodParameter.Builder().name("body")
                    .wireType(bodyType)
                    .annotations(List.of())
                    .required(true)
                    .build()))
            .onlyRequiredParameters(false)
            .parameterTransformations(new ParameterTransformations(List.of()))
            .type(protocol ? ClientMethodType.SimpleSyncRestResponse : ClientMethodType.SimpleSync)
            .returnValue(new ReturnValue("", protocol ? GenericType.response(ClassType.BINARY_DATA) : ClassType.STRING))
            .build();
        ProxyMethodExample example = new ProxyMethodExample.Builder().name("Read widget")
            .parameter("body", Map.of("tags", List.of("red", "green")))
            .response(200, Map.of("body", "response-widget"))
            .build();
        AtomicInteger parameterReads = new AtomicInteger();
        example.getParameters().put("name", new ProxyMethodExample.ParameterValue("sample-widget") {
            @Override
            public Object getObjectValue() {
                parameterReads.incrementAndGet();
                return super.getObjectValue();
            }
        });
        JavaPackage javaPackage = new JavaPackage(host);
        TestContext<Void> testContext = new TestContext<>(List.of(serviceClient), List.of(syncClient));
        ProtocolExample protocolExample = new ProtocolExample(method, syncClient, clientBuilder, "ReadSample", example);
        ClientMethodExample methodExample
            = new ClientMethodExample(method, syncClient, clientBuilder, "ReadSample", example);
        if (protocol) {
            if (samples) {
                javaPackage.addProtocolExamples(protocolExample);
            }
            if (tests) {
                javaPackage.addProtocolTest(new TestContext<>(testContext, protocolExample));
            }
        } else {
            if (samples) {
                javaPackage.addClientMethodExamples(methodExample);
            }
            if (tests) {
                javaPackage.addClientMethodTest(new TestContext<>(testContext, methodExample));
            }
        }

        Assertions.assertEquals((samples ? 1 : 0) + (tests ? 1 : 0), javaPackage.getJavaFiles().size());
        Assertions.assertEquals(samples || tests ? 1 : 0, parameterReads.get(),
            "Samples and tests should prepare parameter values only once");
        for (JavaFile file : javaPackage.getJavaFiles()) {
            String source = file.getContents().toString();
            Assertions.assertTrue(source.contains("exampleClient.read(\"sample-widget\","), source);
            Assertions.assertTrue(source.contains("red") && source.contains("green"), source);
            boolean testFile = file.getFilePath().endsWith("Tests.java");
            if (testFile) {
                Assertions.assertTrue(source.contains("response-widget"), source);
                Assertions.assertTrue(source.contains("Assertions."), source);
            } else {
                Assertions.assertFalse(source.contains("Assertions.assert"), source);
            }
            JavaFileFactory fileFactory = new JavaFileFactory(JavaSettings.getInstance());
            JavaFile standalone = testFile
                ? fileFactory.createTestFile(testContext.getPackageName(), "ReadSampleTests")
                : fileFactory.createSampleFile(JavaSettings.getInstance().getPackage("generated"), "ReadSample");
            if (protocol) {
                if (testFile) {
                    ProtocolTestTemplate.getInstance()
                        .write(new TestContext<>(testContext, protocolExample), standalone);
                } else {
                    ProtocolSampleTemplate.getInstance().write(protocolExample, standalone);
                }
            } else if (testFile) {
                ClientMethodTestTemplate.getInstance().write(new TestContext<>(testContext, methodExample), standalone);
            } else {
                ClientMethodSampleTemplate.getInstance().write(methodExample, standalone);
            }
            Assertions.assertEquals(standalone.getContents().toString(), source,
                "Sharing preparation must preserve independently generated sample and test contents");
        }
        Assertions.assertEquals("{\"tags\":[\"red\",\"green\"]}", example.getParameters().get("body").getJsonString());
        if (samples || tests) {
            int previousReads = parameterReads.get();
            JavaPackage nextGeneration = new JavaPackage(host);
            if (protocol) {
                if (samples) {
                    nextGeneration.addProtocolExamples(protocolExample);
                } else {
                    nextGeneration.addProtocolTest(new TestContext<>(testContext, protocolExample));
                }
            } else if (samples) {
                nextGeneration.addClientMethodExamples(methodExample);
            } else {
                nextGeneration.addClientMethodTest(new TestContext<>(testContext, methodExample));
            }
            Assertions.assertEquals(previousReads + 1, parameterReads.get(),
                "Prepared examples must not be shared across generation runs");
        }
    }
}
