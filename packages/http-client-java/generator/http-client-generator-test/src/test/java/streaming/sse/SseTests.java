// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package streaming.sse;

import com.azure.core.http.HttpHeaderName;
import com.azure.core.http.rest.RequestOptions;
import com.azure.core.http.rest.Response;
import com.azure.core.util.BinaryData;
import com.azure.core.util.CloseableIterableStream;
import java.io.IOException;
import java.util.List;
import java.util.stream.Collectors;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Disabled;
import org.junit.jupiter.api.Test;
import streaming.sse.protocol.models.MessageProtocolEvent;
import streaming.sse.protocol.models.ProtocolEvent;
import streaming.sse.retrieve.models.RetrievalRequest;

public final class SseTests {

    private final UnnamedClient unnamedClient = new SseClientBuilder().buildUnnamedClient();
    private final NamedClient namedClient = new SseClientBuilder().buildNamedClient();
    private final RetrieveClient retrieveClient = new SseClientBuilder().buildRetrieveClient();
    private final ProtocolDataClient protocolDataClient = new SseClientBuilder().buildProtocolDataClient();
    private final ProtocolClient protocolClient = new SseClientBuilder().buildProtocolClient();
    private final ProtocolAsyncClient protocolAsyncClient = new SseClientBuilder().buildProtocolAsyncClient();

    @Test
    @Disabled("Unnamed SSE event variants are not yet supported for typed streaming.")
    public void testUnnamedReceive() {
        // TODO: Support unnamed SSE event variants for typed streaming (UnnamedEvents).
        BinaryData data = unnamedClient.receive();
        Assertions.assertNotNull(data);
        String body = data.toString();
        Assertions.assertTrue(body.contains("data: {\"desc\": \"one\"}"));
        Assertions.assertTrue(body.contains("data: {\"desc\": \"two\"}"));
        Assertions.assertTrue(body.contains("data: {\"desc\": \"three\"}"));
    }

    @Test
    public void testNamedReceive() {
        // TODO: Support unnamed text/plain literal "[DONE]" terminal events for typed streaming (ResponseEvents).
        BinaryData data = namedClient.receive();
        Assertions.assertNotNull(data);
        String body = data.toString();
        Assertions.assertTrue(body.contains("event: responseCreated"));
        Assertions.assertTrue(body.contains("data: {\"id\": \"resp_1\"}"));
        Assertions.assertTrue(body.contains("event: responseDelta"));
        Assertions.assertTrue(body.contains("data: {\"delta\": \"Hello\"}"));
        Assertions.assertTrue(body.contains("data: {\"delta\": \" world\"}"));
        Assertions.assertTrue(body.contains("data: [DONE]"));
    }

    @Test
    public void testRetrieveStream() {
        // TODO: Support unnamed text/plain literal "[DONE]" terminal events for typed streaming (RetrievalEvents).
        BinaryData data = retrieveClient.stream(new RetrievalRequest("what is typespec?"));
        Assertions.assertNotNull(data);
        String body = data.toString();
        Assertions.assertTrue(body.contains("event: partialResult"));
        Assertions.assertTrue(body.contains("data: {\"text\": \"partial one\"}"));
        Assertions.assertTrue(body.contains("data: {\"text\": \"partial two\"}"));
        Assertions.assertTrue(body.contains("event: finalResult"));
        Assertions.assertTrue(body.contains("data: {\"references\": [\"doc1\", \"doc2\"]}"));
        Assertions.assertTrue(body.contains("data: [DONE]"));
    }

    @Test
    public void testProtocolDataWithEnvelope() {
        // TODO: Support text/plain SSE event payloads for typed streaming (DataEvents.withEnvelope).
        BinaryData data = protocolDataClient.withEnvelope();
        Assertions.assertNotNull(data);
        String body = data.toString();
        Assertions.assertTrue(body.contains("event: withEnvelope"));
        Assertions.assertTrue(body.contains("data: hello"));
    }

    @Test
    public void testProtocolDataWithoutEnvelope() {
        // TODO: Support text/plain SSE event payloads so shared DataEvents uses typed streaming.
        BinaryData data = protocolDataClient.withoutEnvelope();
        Assertions.assertNotNull(data);
        String body = data.toString();
        Assertions.assertTrue(body.contains("event: withoutEnvelope"));
        Assertions.assertTrue(body.contains("data: {\"metadata\": {\"source\": \"test\"}, \"contents\": \"world\"}"));
    }

    @Test
    public void testProtocolId() throws IOException {
        try (CloseableIterableStream<ProtocolEvent> events = protocolClient.id()) {
            assertSingleHelloEvent(events.stream().collect(Collectors.toList()));
        }
        assertSingleHelloEvent(protocolAsyncClient.id().collectList().block());
    }

    @Test
    public void testProtocolInvalidId() throws IOException {
        try (CloseableIterableStream<ProtocolEvent> events = protocolClient.invalidId()) {
            assertSingleHelloEvent(events.stream().collect(Collectors.toList()));
        }
        assertSingleHelloEvent(protocolAsyncClient.invalidId().collectList().block());
    }

    @Test
    public void testProtocolRetry() throws IOException {
        try (CloseableIterableStream<ProtocolEvent> events = protocolClient.retry()) {
            assertSingleHelloEvent(events.stream().collect(Collectors.toList()));
        }
        assertSingleHelloEvent(protocolAsyncClient.retry().collectList().block());
    }

    @Test
    public void testProtocolInvalidRetry() throws IOException {
        try (CloseableIterableStream<ProtocolEvent> events = protocolClient.invalidRetry()) {
            assertSingleHelloEvent(events.stream().collect(Collectors.toList()));
        }
        assertSingleHelloEvent(protocolAsyncClient.invalidRetry().collectList().block());
    }

    @Test
    @Disabled("Automatic SSE reconnection with Last-Event-ID is not supported.")
    public void testProtocolReconnect() throws IOException {
        try (CloseableIterableStream<ProtocolEvent> events = protocolClient.reconnect()) {
            assertSingleHelloEvent(events.stream().collect(Collectors.toList()));
        }
        assertSingleHelloEvent(protocolAsyncClient.reconnect().collectList().block());

        // Uses protocol Response<BinaryData> to send Last-Event-ID because Java SSE does not auto-reconnect.
        Response<BinaryData> reconnectResponse = protocolClient.reconnectWithResponse(
            new RequestOptions().setHeader(HttpHeaderName.fromString("Last-Event-ID"), "event-1"));
        Assertions.assertEquals(200, reconnectResponse.getStatusCode());
        Assertions.assertNotNull(reconnectResponse.getValue());
        String reconnectBody = reconnectResponse.getValue().toString();
        Assertions.assertTrue(reconnectBody.contains("id: event-2"));
        Assertions.assertTrue(reconnectBody.contains("event: message"));
        Assertions.assertTrue(reconnectBody.contains("data: {\"message\": \"world\"}"));
    }

    private static void assertSingleHelloEvent(List<ProtocolEvent> events) {
        Assertions.assertNotNull(events);
        Assertions.assertEquals(1, events.size());
        MessageProtocolEvent event = Assertions.assertInstanceOf(MessageProtocolEvent.class, events.get(0));
        Assertions.assertEquals("message", event.getEventName());
        Assertions.assertFalse(event.isTerminal());
        Assertions.assertNotNull(event.getValue());
        Assertions.assertEquals("hello", event.getValue().getMessage());
    }
}
