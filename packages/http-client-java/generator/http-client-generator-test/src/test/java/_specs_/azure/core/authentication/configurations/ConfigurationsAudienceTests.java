// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package _specs_.azure.core.authentication.configurations;

import com.azure.core.credential.AccessToken;
import com.azure.core.credential.TokenCredential;
import com.azure.core.http.HttpClient;
import com.azure.core.http.HttpPipeline;
import com.azure.core.http.HttpPipelineBuilder;
import com.azure.core.test.http.MockHttpResponse;
import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.List;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import reactor.core.publisher.Mono;

public class ConfigurationsAudienceTests {
    @Test
    public void selectsScopesForSyncAndAsyncClientsWithoutChangingEndpoint() {
        List<String> scopes = new ArrayList<>();
        List<String> urls = new ArrayList<>();
        TokenCredential credential = request -> {
            scopes.addAll(request.getScopes());
            return Mono.just(new AccessToken("token", OffsetDateTime.now().plusHours(1)));
        };
        HttpClient http = request -> {
            urls.add(request.getUrl().toString());
            return Mono.just(new MockHttpResponse(request, 204));
        };
        ConfigurationsClientBuilder builder = new ConfigurationsClientBuilder().endpoint("https://custom.example")
            .httpClient(http)
            .credential(credential);

        builder.buildClient().defaultConfiguration();
        assertRequest(scopes, urls, "https://api.loganalytics.io/.default", "/default");

        builder.audience(ConfigurationsAudience.AZURE_GOVERNMENT).buildAsyncClient().governmentConfiguration().block();
        assertRequest(scopes, urls, "https://api.loganalytics.us/.default", "/government");

        builder.audience(ConfigurationsAudience.fromString("https://custom-audience/"))
            .buildClient()
            .defaultConfiguration();
        assertRequest(scopes, urls, "https://custom-audience//.default", "/default");

        builder.audience(null).buildClient().defaultConfiguration();
        assertRequest(scopes, urls, "https://api.loganalytics.io/.default", "/default");

        HttpPipeline pipeline = new HttpPipelineBuilder().httpClient(http).build();
        builder.pipeline(pipeline)
            .audience(ConfigurationsAudience.AZURE_GOVERNMENT)
            .buildClient()
            .defaultConfiguration();
        Assertions.assertTrue(scopes.isEmpty());
        Assertions.assertEquals(1, urls.size());
        Assertions.assertTrue(urls.get(0).startsWith("https://custom.example/"));
    }

    private static void assertRequest(List<String> scopes, List<String> urls, String expectedScope, String path) {
        Assertions.assertEquals(List.of(expectedScope), scopes);
        Assertions.assertEquals(1, urls.size());
        Assertions.assertTrue(urls.get(0).startsWith("https://custom.example/"));
        Assertions.assertTrue(urls.get(0).endsWith(path));
        scopes.clear();
        urls.clear();
    }
}
