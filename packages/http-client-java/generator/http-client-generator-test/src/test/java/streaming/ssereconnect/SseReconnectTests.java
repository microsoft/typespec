// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package streaming.ssereconnect;

import com.azure.core.util.CloseableIterableStream;
import java.io.IOException;
import java.util.Iterator;
import java.util.List;
import java.util.stream.Collectors;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import streaming.ssereconnect.models.FinalResultRetrievalEvent;
import streaming.ssereconnect.models.MessageProtocolEvent;
import streaming.ssereconnect.models.PartialResultRetrievalEvent;
import streaming.ssereconnect.models.ProtocolEvent;
import streaming.ssereconnect.models.ResponseCreatedResponseEvent;
import streaming.ssereconnect.models.ResponseDeltaResponseEvent;
import streaming.ssereconnect.models.ResponseEvent;
import streaming.ssereconnect.models.RetrievalEvent;
import streaming.ssereconnect.models.RetrievalRequest;

public final class SseReconnectTests {

    private final ProtocolClient protocolClient = new SseClientBuilder().buildProtocolClient();
    private final ProtocolAsyncClient protocolAsyncClient = new SseClientBuilder().buildProtocolAsyncClient();
    private final NamedClient namedClient = new SseClientBuilder().buildNamedClient();
    private final NamedAsyncClient namedAsyncClient = new SseClientBuilder().buildNamedAsyncClient();
    private final RetrieveClient retrieveClient = new SseClientBuilder().buildRetrieveClient();
    private final RetrieveAsyncClient retrieveAsyncClient = new SseClientBuilder().buildRetrieveAsyncClient();

    @Test
    public void testProtocolReconnectSync() throws IOException {
        try (CloseableIterableStream<ProtocolEvent> events = protocolClient.reconnect()) {
            Iterator<ProtocolEvent> iterator = events.iterator();
            Assertions.assertTrue(iterator.hasNext());
            MessageProtocolEvent first = Assertions.assertInstanceOf(MessageProtocolEvent.class, iterator.next());
            Assertions.assertEquals("hello", first.getValue().getMessage());

            Assertions.assertTrue(iterator.hasNext());
            MessageProtocolEvent second = Assertions.assertInstanceOf(MessageProtocolEvent.class, iterator.next());
            Assertions.assertEquals("world", second.getValue().getMessage());
        }
    }

    @Test
    public void testProtocolReconnectAsync() {
        List<ProtocolEvent> events = protocolAsyncClient.reconnect().take(2).collectList().block();
        Assertions.assertNotNull(events);
        Assertions.assertEquals(2, events.size());
        MessageProtocolEvent first = Assertions.assertInstanceOf(MessageProtocolEvent.class, events.get(0));
        Assertions.assertEquals("hello", first.getValue().getMessage());
        MessageProtocolEvent second = Assertions.assertInstanceOf(MessageProtocolEvent.class, events.get(1));
        Assertions.assertEquals("world", second.getValue().getMessage());
    }

    @Test
    public void testTerminalSentinelStopsWithoutReconnecting() throws IOException {
        try (CloseableIterableStream<ResponseEvent> events = namedClient.receive()) {
            List<ResponseEvent> list = events.stream().collect(Collectors.toList());
            Assertions.assertEquals(3, list.size());
            Assertions.assertInstanceOf(ResponseCreatedResponseEvent.class, list.get(0));
            Assertions.assertInstanceOf(ResponseDeltaResponseEvent.class, list.get(1));
            Assertions.assertInstanceOf(ResponseDeltaResponseEvent.class, list.get(2));
        }
        List<ResponseEvent> asyncNamed = namedAsyncClient.receive().collectList().block();
        Assertions.assertNotNull(asyncNamed);
        Assertions.assertEquals(3, asyncNamed.size());

        try (CloseableIterableStream<RetrievalEvent> events
            = retrieveClient.stream(new RetrievalRequest("what is typespec?"))) {
            List<RetrievalEvent> list = events.stream().collect(Collectors.toList());
            Assertions.assertEquals(3, list.size());
            Assertions.assertInstanceOf(PartialResultRetrievalEvent.class, list.get(0));
            Assertions.assertInstanceOf(PartialResultRetrievalEvent.class, list.get(1));
            Assertions.assertInstanceOf(FinalResultRetrievalEvent.class, list.get(2));
        }
        List<RetrievalEvent> asyncRetrieve
            = retrieveAsyncClient.stream(new RetrievalRequest("what is typespec?")).collectList().block();
        Assertions.assertNotNull(asyncRetrieve);
        Assertions.assertEquals(3, asyncRetrieve.size());
    }
}
