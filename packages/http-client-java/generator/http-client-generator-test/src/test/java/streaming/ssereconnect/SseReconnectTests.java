// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package streaming.ssereconnect;

import com.azure.core.util.CloseableIterableStream;
import java.io.IOException;
import java.util.Iterator;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import streaming.ssereconnect.models.MessageProtocolEvent;
import streaming.ssereconnect.models.ProtocolEvent;

public final class SseReconnectTests {

    private final ProtocolClient protocolClient = new SseClientBuilder().buildProtocolClient();

    @Test
    public void testProtocolReconnect() throws IOException {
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
}
