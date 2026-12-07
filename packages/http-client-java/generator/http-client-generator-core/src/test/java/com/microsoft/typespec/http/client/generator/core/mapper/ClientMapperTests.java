// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.mapper;

import com.microsoft.typespec.http.client.generator.core.MockUnitJavagen;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.CodeModel;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Info;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Language;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Languages;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Operation;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.OperationGroup;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Schemas;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.Client;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModel;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModels;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.GraalVmConfig;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ImplementationDetails;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.Proxy;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ServiceClient;
import io.clientcore.core.utils.IOExceptionCheckedFunction;
import java.util.ArrayList;
import java.util.List;
import java.util.Set;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.stream.Collectors;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.parallel.Isolated;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

@Isolated
public class ClientMapperTests {
    @BeforeEach
    @AfterEach
    public void resetSettings() {
        new MockUnitJavagen();
        JavaSettings.clear();
        ClientModels.getInstance().clear();
        Mappers.setFactory(new DefaultMapperFactory());
    }

    @ParameterizedTest
    @ValueSource(booleans = { false, true })
    public void mapsGraalVmConfigurationOnlyWhenEnabled(boolean enabled) {
        new MockUnitJavagen() {
            @Override
            @SuppressWarnings("unchecked")
            public <T> T getValue(String key, IOExceptionCheckedFunction<String, T> converter) {
                return "graal-vm-config".equals(key) ? (T) Boolean.valueOf(enabled) : super.getValue(key, converter);
            }
        };
        JavaSettings.clear();

        ClientModel errorModel = new ClientModel.Builder().name("ErrorModel")
            .packageName("com.azure.mock.models")
            .implementationDetails(
                new ImplementationDetails.Builder().usages(Set.of(ImplementationDetails.Usage.EXCEPTION)).build())
            .build();
        ClientModels.getInstance().addModel(errorModel);
        ServiceClient serviceClient = new ServiceClient.Builder().packageName("com.azure.mock")
            .className("ExampleClient")
            .interfaceName("ExampleClient")
            .methodGroupClients(List.of())
            .properties(List.of())
            .clientMethods(List.of())
            .builderDisabled(true)
            .proxy(new Proxy.Builder().name("ExampleService").build())
            .build();
        AtomicInteger mappingCalls = new AtomicInteger();
        GraalVmConfigMapper graalVmMapper = new GraalVmConfigMapper() {
            @Override
            public GraalVmConfig map(ServiceAndModel data) {
                mappingCalls.incrementAndGet();
                return super.map(data);
            }
        };
        Mappers.setFactory(new DefaultMapperFactory() {
            @Override
            public GraalVmConfigMapper getGraalVmConfigMapper() {
                return graalVmMapper;
            }

            @Override
            public ServiceClientMapper getServiceClientMapper() {
                return new ServiceClientMapper() {
                    @Override
                    public ServiceClient map(CodeModel codeModel) {
                        return serviceClient;
                    }
                };
            }
        });

        CodeModel codeModel = new CodeModel();
        codeModel.setSchemas(new Schemas());
        codeModel.setInfo(new Info());
        Language language = new Language();
        language.setName("ExampleClient");
        Languages languages = new Languages();
        languages.setDefault(language);
        languages.setJava(language);
        codeModel.setLanguage(languages);
        OperationGroup group = new OperationGroup();
        Operation operation = new Operation();
        operation.setRequests(List.of());
        group.setOperations(List.of(operation));
        codeModel.setOperationGroups(List.of(group));

        Client client = ClientMapper.getInstance().map(codeModel);
        Assertions.assertEquals(enabled ? 1 : 0, mappingCalls.get());
        if (enabled) {
            Assertions.assertNotNull(client.getGraalVmConfig());
            Assertions.assertEquals("[[\"com.azure.mock.ExampleClient$ExampleService\"]]",
                client.getGraalVmConfig().toProxyConfigJson().replaceAll("\\s", ""));
            Assertions.assertEquals(
                "[{\"name\":\"com.azure.mock.models.ErrorModel\",\"allDeclaredConstructors\":true,"
                    + "\"allDeclaredFields\":true,\"allDeclaredMethods\":true}]",
                client.getGraalVmConfig().toReflectConfigJson().replaceAll("\\s", ""));
        } else {
            Assertions.assertNull(client.getGraalVmConfig());
        }
    }

    @Test
    public void preservesOrdinaryModelPackageCollection() {
        List<ClientModel> models
            = List.of(new ClientModel.Builder().name("Zebra").packageName("com.azure.zebra.models").build(),
                new ClientModel.Builder().name("Apple").packageName("com.azure.apple.models").build(),
                new ClientModel.Builder().name("Mango").packageName("com.azure.mango.models").build());
        List<String> expected
            = new ArrayList<>(models.stream().map(ClientModel::getPackage).collect(Collectors.toSet()));

        Assertions.assertEquals(expected, ClientMapper.getInstance().getModelsPackages(models, List.of(), List.of()));
    }
}
