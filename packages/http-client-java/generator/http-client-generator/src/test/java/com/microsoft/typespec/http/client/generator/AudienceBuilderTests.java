// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator;

import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ChoiceSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ChoiceValue;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Language;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Languages;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Schema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Scheme;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.StringSchema;
import com.microsoft.typespec.http.client.generator.core.mapper.MapperUtils;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientBuilder;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.EnumType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.SecurityInfo;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ServiceClient;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaFile;
import com.microsoft.typespec.http.client.generator.core.template.ServiceClientBuilderTemplate;
import java.util.List;
import java.util.Map;
import java.util.Set;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

public class AudienceBuilderTests extends JavaSettingsTestBase {
    @Test
    public void preservesAudienceNamesAndUsesServicePackage() {
        configureJavaSettings(Map.of("namespace", "com.example", "flavor", "azure"));
        ChoiceSchema schema = new ChoiceSchema();
        schema.setLanguage(language("customAUDIENCE", "com.example"));
        StringSchema string = new StringSchema();
        string.setType(Schema.AllSchemaTypes.STRING);
        schema.setChoiceType(string);
        ChoiceValue member = new ChoiceValue();
        member.setLanguage(language("customGOV", null));
        member.setValue("https://example.com");
        schema.setChoices(List.of(member));
        EnumType defaultPlacement = (EnumType) MapperUtils.createEnumType(schema, true, true);
        Assertions.assertEquals("com.example.models", defaultPlacement.getPackage());

        schema.getLanguage().getJava().setPackagePlacement("module");
        EnumType audience = (EnumType) MapperUtils.createEnumType(schema, true, true);
        Assertions.assertEquals("com.example", audience.getPackage());
        Assertions.assertEquals("customAUDIENCE", audience.getName());
        Assertions.assertEquals("customGOV", audience.getValues().get(0).getName());
    }

    @ParameterizedTest
    @ValueSource(strings = { "azure", "azurev2" })
    public void emitsAudienceOverrideOnlyForAudienceEnabledClients(String flavor) {
        configureJavaSettings(Map.of("namespace", "com.example", "flavor", flavor));
        SecurityInfo security = new SecurityInfo();
        security.setSecurityTypes(Set.of(Scheme.SecuritySchemeType.OAUTH2, Scheme.SecuritySchemeType.KEY));
        security.setHeaderName("api-key");
        security.setScopes(Set.of("\"https://public.example/.default\""));
        EnumType audience = new EnumType.Builder().packageName("com.example")
            .name("ServiceAudience")
            .elementType(ClassType.STRING)
            .values(List.of())
            .expandable(true)
            .build();
        security.setAudience(audience);

        String source = builderSource(security);
        Assertions.assertTrue(
            source.contains("String[] DEFAULT_SCOPES = new String[] {\"https://public.example/.default\"}"), source);
        Assertions.assertTrue(source.contains("ServiceBuilder audience(ServiceAudience audience)"), source);
        Assertions.assertTrue(source.contains("audience == null ? DEFAULT_SCOPES"), source);
        Assertions.assertTrue(source.contains("audience.getValue() + \"/.default\""), source);
        Assertions.assertTrue(source.contains("BearerTokenAuthenticationPolicy(tokenCredential, scopes)"), source);
        if ("azure".equals(flavor)) {
            Assertions.assertTrue(source.contains("AzureKeyCredentialPolicy(\"api-key\", azureKeyCredential)"), source);
        }

        security.setAudience(null);
        String withoutAudience = builderSource(security);
        Assertions.assertFalse(withoutAudience.contains(" audience("), withoutAudience);
        Assertions.assertTrue(
            withoutAudience.contains("BearerTokenAuthenticationPolicy(tokenCredential, DEFAULT_SCOPES)"),
            withoutAudience);
    }

    private static String builderSource(SecurityInfo security) {
        ServiceClient client = new ServiceClient.Builder().packageName("com.example")
            .className("ServiceClient")
            .interfaceName("ServiceClient")
            .properties(List.of())
            .methodGroupClients(List.of())
            .clientMethods(List.of())
            .constructors(List.of())
            .defaultCredentialScopes("DEFAULT_SCOPES")
            .securityInfo(security)
            .build();
        ClientBuilder builder = new ClientBuilder("com.example", "ServiceBuilder", client, List.of(), List.of(), null);
        JavaFile file = new JavaFile("ServiceBuilder.java");
        ServiceClientBuilderTemplate.getInstance().write(builder, file);
        return file.getContents().toString();
    }

    private static Languages language(String name, String namespace) {
        Language java = new Language();
        java.setName(name);
        java.setNamespace(namespace);
        Languages languages = new Languages();
        languages.setDefault(java);
        languages.setJava(java);
        return languages;
    }
}
