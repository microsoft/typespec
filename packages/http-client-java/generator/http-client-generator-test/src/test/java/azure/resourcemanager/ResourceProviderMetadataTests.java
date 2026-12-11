// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package azure.resourcemanager;

import com.azure.json.JsonProviders;
import com.azure.json.JsonReader;
import java.io.IOException;
import java.io.InputStream;
import java.util.List;
import java.util.Map;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;

public class ResourceProviderMetadataTests {
    @Test
    public void exportsVersionedArmResourceTypes() throws IOException {
        Map<String, Object> metadata = readMetadata("azure-resourcemanager-armversioned-generated");
        Assertions.assertEquals(List.of(Map.of("providerNamespace", "TspTest.ArmVersioned", "apiVersion", "2024-12-01",
            "resourceTypes", List.of("topLevelArmResources"))), metadata.get("resourceProviders"));
    }

    @Test
    public void keepsResourceTypesForDifferentVersionsOfTheSameProviderSeparate() throws IOException {
        Map<String, Object> metadata = readMetadata("azure-resourcemanager-combined-generated");
        Assertions.assertEquals(List.of(
            Map.of("providerNamespace", "Microsoft.Compute", "apiVersion", "2025-01-02", "resourceTypes",
                List.of("disks")),
            Map.of("providerNamespace", "Microsoft.Compute", "apiVersion", "2025-04-01", "resourceTypes",
                List.of("virtualMachines"))),
            metadata.get("resourceProviders"));
    }

    @Test
    public void omitsResourceProvidersForDataPlane() throws IOException {
        Assertions.assertFalse(readMetadata("azure-core-basic").containsKey("resourceProviders"));
    }

    private static Map<String, Object> readMetadata(String artifactId) throws IOException {
        String path = "/META-INF/" + artifactId + "_metadata.json";
        try (InputStream input = ResourceProviderMetadataTests.class.getResourceAsStream(path)) {
            Assertions.assertNotNull(input, path);
            try (JsonReader reader = JsonProviders.createReader(input)) {
                return reader.readMap(JsonReader::readUntyped);
            }
        }
    }
}
