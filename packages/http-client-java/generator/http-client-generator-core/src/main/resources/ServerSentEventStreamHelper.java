import com.azure.core.http.rest.Response;
import com.azure.core.util.BinaryData;
import com.azure.core.util.CloseableIterableStream;
import com.azure.core.util.FluxUtil;
import com.azure.core.util.logging.ClientLogger;
import java.io.Closeable;
import java.io.IOException;
import java.io.InputStream;
import java.io.UncheckedIOException;
import java.nio.ByteBuffer;
import java.nio.charset.CharacterCodingException;
import java.nio.charset.CodingErrorAction;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Iterator;
import java.util.List;
import java.util.Objects;
import java.util.NoSuchElementException;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.function.BiFunction;
import java.util.function.BiPredicate;
import java.util.function.Predicate;
import reactor.core.publisher.Flux;

/**
 * Consumes and parses a single HTTP response as a server-sent event stream.
 */
public final class ServerSentEventStreamHelper {
    private static final ClientLogger LOGGER = new ClientLogger(ServerSentEventStreamHelper.class);
    private static final String DEFAULT_EVENT = "message";

    private ServerSentEventStreamHelper() {
    }

    /**
     * Decodes an SSE response until the response body ends.
     *
     * @param response The streaming response.
     * @param converter Converts an event name and data payload into the event data type.
     * @param <T> The event data type.
     * @return A flux of decoded events.
     */
    public static <T> Flux<T> toFlux(Response<BinaryData> response, BiFunction<String, String, T> converter) {
        Objects.requireNonNull(response, "'response' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        return toFluxInternal(response, converter, null, null);
    }

    /**
     * Decodes an SSE response until an inclusive terminal event is emitted.
     *
     * <p>HTTP 204 and response-body EOF complete normally without requiring a terminal event.</p>
     *
     * @param response The streaming response.
     * @param converter Converts an event name and data payload into the event data type.
     * @param terminalEvent Identifies an inclusive terminal event that ends processing early.
     * @param <T> The event data type.
     * @return A flux of decoded events.
     */
    public static <T> Flux<T> toFlux(Response<BinaryData> response, BiFunction<String, String, T> converter,
        Predicate<T> terminalEvent) {
        Objects.requireNonNull(response, "'response' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        Objects.requireNonNull(terminalEvent, "'terminalEvent' cannot be null.");
        return toFluxInternal(response, converter, terminalEvent, null);
    }

    /**
     * Decodes an SSE response until an exclusive terminal sentinel frame or an inclusive terminal event is received.
     *
     * <p>HTTP 204 and response-body EOF complete normally without requiring a terminal event.</p>
     *
     * @param response The streaming response.
     * @param converter Converts an event name and data payload into the event data type.
     * @param terminalEvent Identifies an inclusive terminal event that ends processing early.
     * @param terminalFrame Identifies an exclusive terminal sentinel frame that is dropped and ends processing early.
     * @param <T> The event data type.
     * @return A flux of decoded events.
     */
    public static <T> Flux<T> toFlux(Response<BinaryData> response, BiFunction<String, String, T> converter,
        Predicate<T> terminalEvent, BiPredicate<String, String> terminalFrame) {
        Objects.requireNonNull(response, "'response' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        Objects.requireNonNull(terminalEvent, "'terminalEvent' cannot be null.");
        Objects.requireNonNull(terminalFrame, "'terminalFrame' cannot be null.");
        return toFluxInternal(response, converter, terminalEvent, terminalFrame);
    }

    private static <T> Flux<T> toFluxInternal(Response<BinaryData> response, BiFunction<String, String, T> converter,
        Predicate<T> terminalEvent, BiPredicate<String, String> terminalFrame) {
        AtomicBoolean subscribed = new AtomicBoolean();
        return Flux.defer(() -> {
            if (!subscribed.compareAndSet(false, true)) {
                return Flux
                    .error(new IllegalStateException("This server-sent event stream supports only one subscription."));
            }

            ServerSentEventStreamResponse streamResponse = ServerSentEventStreamResponse.fromResponse(response);
            if (streamResponse.getStatusCode() == 204) {
                return Flux.empty();
            }
            SseStreamState state = new SseStreamState(SseStreamState.DEFAULT_RETRY_DELAY_MILLIS);
            return decode(streamResponse.getBody(), converter, terminalEvent, terminalFrame, state);
        });
    }

    /**
     * Lazily decodes an SSE response until the response body ends.
     *
     * @param response The streaming response.
     * @param converter Converts an event name and data payload into the event data type.
     * @param <T> The event data type.
     * @return A closeable stream of decoded events.
     */
    public static <T> CloseableIterableStream<T> toIterableStream(Response<BinaryData> response,
        BiFunction<String, String, T> converter) {
        Objects.requireNonNull(response, "'response' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        return toIterableStreamInternal(response, converter, null, null);
    }

    /**
     * Lazily decodes an SSE response until an inclusive terminal event is emitted.
     *
     * <p>HTTP 204 and response-body EOF close normally without requiring a terminal event.</p>
     *
     * @param response The streaming response.
     * @param converter Converts an event name and data payload into the event data type.
     * @param terminalEvent Identifies an inclusive terminal event that ends processing early.
     * @param <T> The event data type.
     * @return A closeable stream of decoded events.
     */
    public static <T> CloseableIterableStream<T> toIterableStream(Response<BinaryData> response,
        BiFunction<String, String, T> converter, Predicate<T> terminalEvent) {
        Objects.requireNonNull(response, "'response' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        Objects.requireNonNull(terminalEvent, "'terminalEvent' cannot be null.");
        return toIterableStreamInternal(response, converter, terminalEvent, null);
    }

    /**
     * Lazily decodes an SSE response until an exclusive terminal sentinel frame or an inclusive terminal event is
     * received.
     *
     * <p>HTTP 204 and response-body EOF close normally without requiring a terminal event.</p>
     *
     * @param response The streaming response.
     * @param converter Converts an event name and data payload into the event data type.
     * @param terminalEvent Identifies an inclusive terminal event that ends processing early.
     * @param terminalFrame Identifies an exclusive terminal sentinel frame that is dropped and ends processing early.
     * @param <T> The event data type.
     * @return A closeable stream of decoded events.
     */
    public static <T> CloseableIterableStream<T> toIterableStream(Response<BinaryData> response,
        BiFunction<String, String, T> converter, Predicate<T> terminalEvent,
        BiPredicate<String, String> terminalFrame) {
        Objects.requireNonNull(response, "'response' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        Objects.requireNonNull(terminalEvent, "'terminalEvent' cannot be null.");
        Objects.requireNonNull(terminalFrame, "'terminalFrame' cannot be null.");
        return toIterableStreamInternal(response, converter, terminalEvent, terminalFrame);
    }

    private static <T> CloseableIterableStream<T> toIterableStreamInternal(Response<BinaryData> response,
        BiFunction<String, String, T> converter, Predicate<T> terminalEvent,
        BiPredicate<String, String> terminalFrame) {
        ServerSentEventStreamResponse streamResponse = ServerSentEventStreamResponse.fromSyncResponse(response);
        ServerSentEventIterator<T> iterator = new ServerSentEventIterator<>(
            streamResponse.getStatusCode() == 204 ? null : streamResponse.getBody(), converter, terminalEvent,
            terminalFrame);
        AtomicBoolean iterated = new AtomicBoolean();
        return new CloseableIterableStream<>(() -> {
            if (!iterated.compareAndSet(false, true)) {
                throw new IllegalStateException("This server-sent event stream supports only one iterator.");
            }
            return iterator;
        }, iterator);
    }

    static <T> Flux<T> decode(BinaryData body, BiFunction<String, String, T> converter, Predicate<T> terminalEvent,
        BiPredicate<String, String> terminalFrame, SseStreamState state) {
        ServerSentEventDecoder decoder = new ServerSentEventDecoder(state);
        // Own transport bytes before queuing them: the backing memory may be reclaimed when onNext returns.
        Flux<ByteBuffer> buffers
            = body.toFluxByteBuffer().map(buffer -> ByteBuffer.wrap(FluxUtil.byteBufferToArray(buffer.duplicate())));
        // Serialize transport errors after preceding buffers so they cannot displace an inclusive terminal event.
        Flux<ServerSentEventFrame> frames = buffers.materialize().hide().concatMap(signal -> {
            if (signal.isOnError()) {
                return Flux.error(signal.getThrowable());
            }
            if (!signal.hasValue()) {
                return Flux.empty();
            }
            ByteBuffer input = signal.get().duplicate();
            // Iterable exhaustion completes without another request after the last frame.
            return Flux.fromIterable(() -> new Iterator<ServerSentEventFrame>() {
                private ServerSentEventFrame next;

                @Override
                public boolean hasNext() {
                    if (next == null) {
                        next = decoder.nextFrame(input);
                    }
                    return next != null;
                }

                @Override
                public ServerSentEventFrame next() {
                    if (!hasNext()) {
                        throw LOGGER.logExceptionAsError(new NoSuchElementException());
                    }
                    ServerSentEventFrame frame = next;
                    next = null;
                    return frame;
                }
            });
        }, 1).concatWith(Flux.defer(() -> {
            decoder.finish();
            return Flux.empty();
        }));
        if (terminalFrame != null) {
            frames = frames.takeWhile(frame -> {
                if (terminalFrame.test(frame.event, frame.data)) {
                    state.markTerminalSeen();
                    return false;
                }
                return true;
            });
        }
        Flux<T> events = frames.handle((frame, sink) -> {
            T data = converter.apply(frame.event, frame.data);
            if (data != null) {
                sink.next(data);
            }
        });
        if (terminalEvent != null) {
            events = events.takeUntil(value -> {
                if (terminalEvent.test(value)) {
                    state.markTerminalSeen();
                    return true;
                }
                return false;
            });
        }
        return events;
    }

    private static final class ServerSentEventIterator<T> implements Iterator<T>, Closeable {
        private final BinaryData body;
        private final BiFunction<String, String, T> converter;
        private final Predicate<T> terminalEvent;
        private final BiPredicate<String, String> terminalFrame;
        private final SseStreamState state = new SseStreamState(SseStreamState.DEFAULT_RETRY_DELAY_MILLIS);
        private final ServerSentEventDecoder decoder = new ServerSentEventDecoder(state);
        private final byte[] readBuffer = new byte[8192];
        private final ByteBuffer input = ByteBuffer.wrap(readBuffer);
        private volatile boolean closed;
        private InputStream stream;
        private T next;
        private boolean terminal;
        private Exception pendingCloseFailure;

        private ServerSentEventIterator(BinaryData body, BiFunction<String, String, T> converter,
            Predicate<T> terminalEvent, BiPredicate<String, String> terminalFrame) {
            this.body = body;
            this.converter = converter;
            this.terminalEvent = terminalEvent;
            this.terminalFrame = terminalFrame;
            input.limit(0);
        }

        @Override
        public boolean hasNext() {
            try {
                reportPendingCloseFailure();
            } catch (IOException exception) {
                throw new UncheckedIOException("Failed to close the server-sent event stream.", exception);
            }
            if (closed) {
                return false;
            }
            if (next != null) {
                return true;
            }
            try {
                if (body == null || terminal) {
                    close();
                    return false;
                }
                InputStream source = openStream();
                while (!closed) {
                    checkInterrupted();
                    ServerSentEventFrame frame = decoder.nextFrame(input);
                    if (frame != null) {
                        if (terminalFrame != null && terminalFrame.test(frame.event, frame.data)) {
                            state.markTerminalSeen();
                            close();
                            return false;
                        }
                        T value = converter.apply(frame.event, frame.data);
                        if (value != null) {
                            terminal = terminalEvent != null && terminalEvent.test(value);
                            if (terminal) {
                                state.markTerminalSeen();
                            }
                            next = value;
                            return true;
                        }
                    } else {
                        int read = source.read(readBuffer);
                        if (read == -1) {
                            decoder.finish();
                            close();
                            return false;
                        }
                        input.position(0);
                        input.limit(read);
                    }
                }
                return false;
            } catch (IOException exception) {
                throw fail(new UncheckedIOException("Failed to read the server-sent event stream.", exception));
            } catch (RuntimeException exception) {
                throw fail(exception);
            } catch (Error error) {
                throw fail(error);
            }
        }

        @Override
        public T next() {
            if (!hasNext()) {
                throw new NoSuchElementException();
            }
            T value = next;
            next = null;
            if (terminal) {
                closeAfterTerminal();
            }
            return value;
        }

        private synchronized void closeAfterTerminal() {
            try {
                close();
            } catch (IOException | RuntimeException exception) {
                // Deliver terminal data before reporting its cleanup failure on the next access or explicit close.
                pendingCloseFailure = exception;
            }
        }

        private synchronized InputStream openStream() {
            if (closed) {
                throw new IllegalStateException("The server-sent event stream is closed.");
            }
            if (stream == null) {
                stream = body.toStream();
            }
            return stream;
        }

        @Override
        public synchronized void close() throws IOException {
            reportPendingCloseFailure();
            if (closed) {
                return;
            }
            closed = true;
            next = null;
            if (stream != null) {
                stream.close();
            } else if (body != null) {
                body.toStream().close();
            }
        }

        private synchronized void reportPendingCloseFailure() throws IOException {
            Exception failure = pendingCloseFailure;
            pendingCloseFailure = null;
            if (failure instanceof IOException) {
                throw (IOException) failure;
            }
            if (failure instanceof RuntimeException) {
                throw (RuntimeException) failure;
            }
        }

        private <E extends Throwable> E fail(E exception) {
            try {
                close();
            } catch (IOException | RuntimeException closeException) {
                exception.addSuppressed(closeException);
            }
            return exception;
        }
    }

    static void checkInterrupted() {
        if (Thread.currentThread().isInterrupted()) {
            throw new RuntimeException("Interrupted while processing the server-sent event stream.",
                new InterruptedException());
        }
    }

    private static String removeOptionalSpace(String value) {
        return value.startsWith(" ") ? value.substring(1) : value;
    }

    private static boolean isAsciiDigits(String value) {
        if (value.isEmpty()) {
            return false;
        }
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            if (c < '0' || c > '9') {
                return false;
            }
        }
        return true;
    }

    static final class SseStreamState {
        static final long DEFAULT_RETRY_DELAY_MILLIS = 3000L;

        private volatile String lastEventId;
        private volatile long retryDelayMillis;
        private volatile boolean terminalSeen;
        private final AtomicBoolean closed = new AtomicBoolean();

        SseStreamState(long defaultRetryDelayMillis) {
            this.retryDelayMillis = defaultRetryDelayMillis;
        }

        String getLastEventId() {
            return lastEventId;
        }

        void setLastEventId(String lastEventId) {
            this.lastEventId = lastEventId;
        }

        long getRetryDelayMillis() {
            return retryDelayMillis;
        }

        void setRetryDelayMillis(long retryDelayMillis) {
            this.retryDelayMillis = retryDelayMillis;
        }

        boolean isTerminalSeen() {
            return terminalSeen;
        }

        void markTerminalSeen() {
            this.terminalSeen = true;
        }

        boolean isClosed() {
            return closed.get();
        }

        boolean markClosed() {
            return closed.compareAndSet(false, true);
        }
    }

    static final class ServerSentEventDecoder {
        private final SseStreamState state;
        private byte[] lineBytes = new byte[256];
        private int lineLength;
        private boolean pendingCarriageReturn;
        private boolean firstLine = true;
        private String event;
        private List<String> data;
        private boolean hasPendingEventId;
        private String pendingEventId;

        ServerSentEventDecoder(SseStreamState state) {
            this.state = state;
        }

        ServerSentEventFrame nextFrame(ByteBuffer buffer) {
            while (buffer.hasRemaining()) {
                byte value = buffer.get();
                if (pendingCarriageReturn) {
                    pendingCarriageReturn = false;
                    if (value == '\n') {
                        continue;
                    }
                }
                ServerSentEventFrame frame = null;
                if (value == '\n') {
                    frame = processLine(decodeLine());
                } else if (value == '\r') {
                    frame = processLine(decodeLine());
                    pendingCarriageReturn = true;
                } else {
                    appendByte(value);
                }
                if (frame != null) {
                    return frame;
                }
            }
            return null;
        }

        void finish() {
            if (lineLength > 0) {
                // Validate trailing bytes even though an unterminated SSE event is discarded.
                decodeLine();
            }
        }

        private void appendByte(byte value) {
            if (lineLength == lineBytes.length) {
                int expandedLength
                    = lineBytes.length > Integer.MAX_VALUE / 2 ? Integer.MAX_VALUE : lineBytes.length * 2;
                lineBytes = Arrays.copyOf(lineBytes, expandedLength);
            }
            lineBytes[lineLength++] = value;
        }

        private String decodeLine() {
            String line;
            try {
                line = StandardCharsets.UTF_8.newDecoder()
                    .onMalformedInput(CodingErrorAction.REPORT)
                    .onUnmappableCharacter(CodingErrorAction.REPORT)
                    .decode(ByteBuffer.wrap(lineBytes, 0, lineLength))
                    .toString();
            } catch (CharacterCodingException exception) {
                throw new IllegalStateException("Failed to decode the server-sent event stream.", exception);
            }
            lineLength = 0;
            if (firstLine) {
                firstLine = false;
                if (!line.isEmpty() && line.charAt(0) == (char) 0xFEFF) {
                    return line.substring(1);
                }
            }
            return line;
        }

        /**
         * Processes a decoded line, updating the pending SSE event.
         *
         * @param line The decoded SSE line.
         * @return The completed event frame, or {@code null} if this line produces no frame.
         */
        private ServerSentEventFrame processLine(String line) {
            if (line.isEmpty()) {
                return buildEvent();
            }
            if (line.charAt(0) == ':') {
                return null;
            }

            int colonIndex = line.indexOf(':');
            String field = colonIndex < 0 ? line : line.substring(0, colonIndex);
            String value = colonIndex < 0 ? "" : removeOptionalSpace(line.substring(colonIndex + 1));
            switch (field) {
                case "event":
                    event = value;
                    break;

                case "data":
                    if (data == null) {
                        data = new ArrayList<>();
                    }
                    data.add(value);
                    break;

                case "id":
                    if (value.indexOf('\u0000') < 0) {
                        hasPendingEventId = true;
                        pendingEventId = value;
                    }
                    break;

                case "retry":
                    if (isAsciiDigits(value)) {
                        try {
                            state.setRetryDelayMillis(Long.parseLong(value));
                        } catch (NumberFormatException ignored) {
                            // Ignore retry values that overflow long.
                        }
                    }
                    break;

                default:
                    break;
            }
            return null;
        }

        private ServerSentEventFrame buildEvent() {
            String currentEvent = event;
            List<String> currentData = data;
            event = null;
            data = null;

            if (hasPendingEventId) {
                state.setLastEventId(pendingEventId);
                hasPendingEventId = false;
                pendingEventId = null;
            }

            if (currentData == null) {
                return null;
            }
            if (currentEvent == null || currentEvent.isEmpty()) {
                currentEvent = DEFAULT_EVENT;
            }
            return new ServerSentEventFrame(currentEvent, String.join("\n", currentData));
        }
    }

    static final class ServerSentEventFrame {
        final String event;
        final String data;

        ServerSentEventFrame(String event, String data) {
            this.event = event;
            this.data = data;
        }
    }
}
