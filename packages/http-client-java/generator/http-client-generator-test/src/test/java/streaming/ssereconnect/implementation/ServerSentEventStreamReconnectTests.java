// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package streaming.ssereconnect.implementation;

import com.azure.core.http.HttpHeaderName;
import com.azure.core.http.HttpHeaders;
import com.azure.core.http.rest.Response;
import com.azure.core.http.rest.SimpleResponse;
import com.azure.core.util.BinaryData;
import com.azure.core.util.CloseableIterableStream;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Iterator;
import java.util.List;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.stream.Collectors;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import reactor.core.publisher.Mono;

public class ServerSentEventStreamReconnectTests {

    private static Response<BinaryData> sseResponse(int statusCode, String body) {
        HttpHeaders headers = new HttpHeaders();
        if (statusCode != 204) {
            headers.set(HttpHeaderName.CONTENT_TYPE, "text/event-stream");
        }
        return new SimpleResponse<>(null, statusCode, headers, body == null ? null : BinaryData.fromString(body));
    }

    @Test
    public void syncAndAsyncReconnectWithLastEventIdAndStopOnHttp204() throws IOException {
        List<String> syncIds = new ArrayList<>();
        AtomicInteger syncAttempt = new AtomicInteger();
        try (CloseableIterableStream<String> stream = ServerSentEventStreamReconnectHelper.toIterableStream(id -> {
            syncIds.add(id);
            int attempt = syncAttempt.getAndIncrement();
            if (attempt == 0) {
                return sseResponse(200, "id: evt-1\nretry: 0\nevent: msg\ndata: first\n\n");
            } else if (attempt == 1) {
                return sseResponse(200, "id: evt-2\nevent: msg\ndata: second\n\n");
            }
            return sseResponse(204, null);
        }, (event, data) -> event + ":" + data, v -> false, null, 0L)) {
            Assertions.assertEquals(List.of("msg:first", "msg:second"), stream.stream().collect(Collectors.toList()));
        }
        Assertions.assertEquals(java.util.Arrays.asList(null, "evt-1", "evt-2"), syncIds);

        List<String> asyncIds = new ArrayList<>();
        AtomicInteger asyncAttempt = new AtomicInteger();
        List<String> asyncEvents = ServerSentEventStreamReconnectHelper.toFlux(id -> {
            asyncIds.add(id);
            int attempt = asyncAttempt.getAndIncrement();
            if (attempt == 0) {
                return Mono.just(sseResponse(200, "id: evt-1\nretry: 0\nevent: msg\ndata: first\n\n"));
            } else if (attempt == 1) {
                return Mono.just(sseResponse(200, "id: evt-2\nevent: msg\ndata: second\n\n"));
            }
            return Mono.just(sseResponse(204, null));
        }, (event, data) -> event + ":" + data, v -> false, null, 0L).collectList().block();
        Assertions.assertEquals(List.of("msg:first", "msg:second"), asyncEvents);
        Assertions.assertEquals(java.util.Arrays.asList(null, "evt-1", "evt-2"), asyncIds);
    }

    @Test
    public void whatwgIdAndRetryRules() throws IOException {
        List<String> observedIds = new ArrayList<>();
        AtomicInteger attempt = new AtomicInteger();
        try (CloseableIterableStream<String> stream = ServerSentEventStreamReconnectHelper.toIterableStream(id -> {
            observedIds.add(id);
            switch (attempt.getAndIncrement()) {
                case 0:
                    // Metadata-only block commits id: meta-1; invalid id with U+0000 is ignored; invalid/overflow retry
                    // ignored.
                    return sseResponse(200, "id: meta-1\nretry: not-a-number\nretry: 99999999999999999999999\n\n"
                        + "id: bad\u0000id\ndata: one\n\n");

                case 1:
                    // Incomplete block at EOF without trailing blank line discards pendingEventId.
                    return sseResponse(200, "data: two\n\nid: incomplete-eof");

                case 2:
                    // Empty id: clears lastEventId to "".
                    return sseResponse(200, "id:\ndata: three\n\n");

                default:
                    return sseResponse(204, null);
            }
        }, (event, data) -> data, v -> false, null, 0L)) {
            Assertions.assertEquals(List.of("one", "two", "three"), stream.stream().collect(Collectors.toList()));
        }
        Assertions.assertEquals(java.util.Arrays.asList(null, "meta-1", "meta-1", ""), observedIds);
    }

    @Test
    public void terminalSentinelDropsFrameAndSuppressesReconnect() throws IOException {
        AtomicInteger syncCalls = new AtomicInteger();
        try (CloseableIterableStream<String> stream = ServerSentEventStreamReconnectHelper.toIterableStream(id -> {
            syncCalls.incrementAndGet();
            return sseResponse(200, "event: delta\ndata: hi\n\ndata: [DONE]\n\nevent: delta\ndata: ignored\n\n");
        }, (event, data) -> data, v -> false, (event, data) -> "message".equals(event) && "[DONE]".equals(data), 0L)) {
            Assertions.assertEquals(List.of("hi"), stream.stream().collect(Collectors.toList()));
        }
        Assertions.assertEquals(1, syncCalls.get());

        AtomicInteger asyncCalls = new AtomicInteger();
        List<String> asyncEvents = ServerSentEventStreamReconnectHelper.toFlux(id -> {
            asyncCalls.incrementAndGet();
            return Mono
                .just(sseResponse(200, "event: delta\ndata: hi\n\ndata: [DONE]\n\nevent: delta\ndata: ignored\n\n"));
        }, (event, data) -> data, v -> false, (event, data) -> "message".equals(event) && "[DONE]".equals(data), 0L)
            .collectList()
            .block();
        Assertions.assertEquals(List.of("hi"), asyncEvents);
        Assertions.assertEquals(1, asyncCalls.get());
    }

    @Test
    public void inclusiveTerminalEventYieldsAndSuppressesReconnect() throws IOException {
        AtomicInteger syncCalls = new AtomicInteger();
        try (CloseableIterableStream<String> stream = ServerSentEventStreamReconnectHelper.toIterableStream(id -> {
            syncCalls.incrementAndGet();
            return sseResponse(200, "data: one\n\ndata: end\n\n");
        }, (event, data) -> data, "end"::equals, null, 0L)) {
            Assertions.assertEquals(List.of("one", "end"), stream.stream().collect(Collectors.toList()));
        }
        Assertions.assertEquals(1, syncCalls.get());

        AtomicInteger asyncCalls = new AtomicInteger();
        List<String> asyncEvents = ServerSentEventStreamReconnectHelper.toFlux(id -> {
            asyncCalls.incrementAndGet();
            return Mono.just(sseResponse(200, "data: one\n\ndata: end\n\n"));
        }, (event, data) -> data, "end"::equals, null, 0L).collectList().block();
        Assertions.assertEquals(List.of("one", "end"), asyncEvents);
        Assertions.assertEquals(1, asyncCalls.get());
    }

    @Test
    public void errorPropagatesWithoutReconnecting() {
        AtomicInteger syncCalls = new AtomicInteger();
        Assertions.assertThrows(IllegalStateException.class, () -> {
            try (CloseableIterableStream<String> stream = ServerSentEventStreamReconnectHelper.toIterableStream(id -> {
                if (syncCalls.getAndIncrement() == 0) {
                    return sseResponse(200, "id: 1\ndata: ok\n\n");
                }
                throw new IllegalStateException("network boom");
            }, (event, data) -> data, v -> false, null, 0L)) {
                Iterator<String> it = stream.iterator();
                Assertions.assertEquals("ok", it.next());
                it.hasNext();
            }
        });
        Assertions.assertEquals(2, syncCalls.get());

        AtomicInteger asyncCalls = new AtomicInteger();
        Assertions.assertThrows(IllegalStateException.class, () -> ServerSentEventStreamReconnectHelper.toFlux(id -> {
            if (asyncCalls.getAndIncrement() == 0) {
                return Mono.just(sseResponse(200, "id: 1\ndata: ok\n\n"));
            }
            return Mono.error(new IllegalStateException("network boom"));
        }, (event, data) -> data, v -> false, null, 0L).collectList().block());
        Assertions.assertEquals(2, asyncCalls.get());
    }

    @Test
    public void initialHttp204CompletesWithoutReconnecting() throws IOException {
        AtomicInteger syncCalls = new AtomicInteger();
        try (CloseableIterableStream<String> stream = ServerSentEventStreamReconnectHelper.toIterableStream(id -> {
            syncCalls.incrementAndGet();
            return sseResponse(204, null);
        }, (event, data) -> data, v -> false, null, 0L)) {
            Assertions.assertTrue(stream.stream().collect(Collectors.toList()).isEmpty());
        }
        Assertions.assertEquals(1, syncCalls.get());

        AtomicInteger asyncCalls = new AtomicInteger();
        List<String> asyncEvents = ServerSentEventStreamReconnectHelper.toFlux(id -> {
            asyncCalls.incrementAndGet();
            return Mono.just(sseResponse(204, null));
        }, (event, data) -> data, v -> false, null, 0L).collectList().block();
        Assertions.assertEquals(List.of(), asyncEvents);
        Assertions.assertEquals(1, asyncCalls.get());
    }
}
