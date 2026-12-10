// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.model.clientmodel;

import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.CodeModel;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.CodeModelCustomConstructor;
import io.clientcore.core.serialization.json.JsonReader;
import io.clientcore.core.serialization.json.JsonWriter;
import java.io.IOException;
import java.io.StringWriter;
import java.util.List;
import java.util.Map;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import org.yaml.snakeyaml.LoaderOptions;
import org.yaml.snakeyaml.Yaml;

class TypeSpecMetadataTests {
    @Test
    void preservesProviderEntriesFromCodeModelInJson() throws IOException {
        CodeModel codeModel = new Yaml(new CodeModelCustomConstructor(new LoaderOptions())).loadAs("""
            resourceProviders:
              - providerNamespace: Microsoft.Compute
                apiVersion: '2026-03-02'
                resourceTypes: [disks]
              - providerNamespace: Microsoft.Compute
                apiVersion: all
                resourceTypes: [virtualMachines, virtualMachines/extensions]
              - providerNamespace: Microsoft.Example
                resourceTypes: []
            """, CodeModel.class);
        TypeSpecMetadata metadata = new TypeSpecMetadata.Builder().flavor("Azure")
            .apiVersions(Map.of("Compute", "2026-03-02"))
            .resourceProviders(codeModel.getResourceProviders())
            .build();

        String json = serialize(metadata);
        try (JsonReader reader = JsonReader.fromString(json)) {
            Map<String, Object> fields = reader.readMap(JsonReader::readUntyped);
            Assertions.assertEquals(Map.of("Compute", "2026-03-02"), fields.get("apiVersions"));
            Assertions.assertEquals(
                List.of(
                    Map.of("providerNamespace", "Microsoft.Compute", "apiVersion", "2026-03-02", "resourceTypes",
                        List.of("disks")),
                    Map.of("providerNamespace", "Microsoft.Compute", "apiVersion", "all", "resourceTypes",
                        List.of("virtualMachines", "virtualMachines/extensions")),
                    Map.of("providerNamespace", "Microsoft.Example", "resourceTypes", List.of())),
                fields.get("resourceProviders"));
        }
        try (JsonReader reader = JsonReader.fromString(json)) {
            Assertions.assertEquals(json, serialize(TypeSpecMetadata.fromJson(reader)));
        }
    }

    @Test
    void olderMetadataStillReadsAndOmitsProviderField() throws IOException {
        String json = """
            {"flavor":"Azure","apiVersions":{},"generatedFiles":["src/main/java/Example.java"]}
            """.strip();
        try (JsonReader reader = JsonReader.fromString(json)) {
            TypeSpecMetadata metadata = TypeSpecMetadata.fromJson(reader);
            Assertions.assertEquals(List.of("src/main/java/Example.java"), metadata.getGeneratedFiles());
            Assertions.assertEquals(json, serialize(metadata));
        }
    }

    private static String serialize(TypeSpecMetadata metadata) throws IOException {
        StringWriter output = new StringWriter();
        try (JsonWriter writer = JsonWriter.toWriter(output)) {
            metadata.toJson(writer).flush();
        }
        return output.toString();
    }
}
