import com.azure.core.http.rest.Response;
import com.azure.core.util.BinaryData;
import com.azure.core.util.CloseableIterableStream;
import java.io.Closeable;
import java.io.IOException;
import java.io.InputStream;
import java.io.UncheckedIOException;
import java.nio.ByteBuffer;
import java.time.Duration;
import java.util.Iterator;
import java.util.NoSuchElementException;
import java.util.Objects;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.function.BiFunction;
import java.util.function.BiPredicate;
import java.util.function.Function;
import java.util.function.Predicate;
import reactor.core.publisher.Flux;
import reactor.core.publisher.Mono;

/**
 * Consumes and parses a server-sent event stream with automatic reconnection on EOF.
 */
public final class ServerSentEventStreamReconnectHelper {
    private ServerSentEventStreamReconnectHelper() {
    }

    /**
     * Decodes an SSE stream and automatically reconnects on EOF using {@code Last-Event-ID} and {@code retry} delay
     * until an inclusive terminal event, HTTP 204, cancellation, or an error occurs.
     *
     * @param requestSupplier Supplies the initial response ({@code null} last-event-id) and reconnect responses.
     * @param converter Converts an event name and data payload into the event data type.
     * @param terminalEvent Identifies an inclusive terminal event that ends processing and stops reconnection.
     * @param <T> The event data type.
     * @return A flux of decoded events.
     */
    public static <T> Flux<T> toFlux(Function<String, Mono<Response<BinaryData>>> requestSupplier,
        BiFunction<String, String, T> converter, Predicate<T> terminalEvent) {
        Objects.requireNonNull(requestSupplier, "'requestSupplier' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        Objects.requireNonNull(terminalEvent, "'terminalEvent' cannot be null.");
        return toFlux(requestSupplier, converter, terminalEvent, null,
            ServerSentEventStreamHelper.SseStreamState.DEFAULT_RETRY_DELAY_MILLIS);
    }

    /**
     * Decodes an SSE stream and automatically reconnects on EOF using {@code Last-Event-ID} and {@code retry} delay
     * until an exclusive terminal sentinel frame, an inclusive terminal event, HTTP 204, cancellation, or an error
     * occurs.
     *
     * @param requestSupplier Supplies the initial response ({@code null} last-event-id) and reconnect responses.
     * @param converter Converts an event name and data payload into the event data type.
     * @param terminalEvent Identifies an inclusive terminal event that ends processing and stops reconnection.
     * @param terminalFrame Identifies an exclusive terminal sentinel frame that is dropped and stops reconnection.
     * @param <T> The event data type.
     * @return A flux of decoded events.
     */
    public static <T> Flux<T> toFlux(Function<String, Mono<Response<BinaryData>>> requestSupplier,
        BiFunction<String, String, T> converter, Predicate<T> terminalEvent,
        BiPredicate<String, String> terminalFrame) {
        Objects.requireNonNull(requestSupplier, "'requestSupplier' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        Objects.requireNonNull(terminalEvent, "'terminalEvent' cannot be null.");
        Objects.requireNonNull(terminalFrame, "'terminalFrame' cannot be null.");
        return toFlux(requestSupplier, converter, terminalEvent, terminalFrame,
            ServerSentEventStreamHelper.SseStreamState.DEFAULT_RETRY_DELAY_MILLIS);
    }

    static <T> Flux<T> toFlux(Function<String, Mono<Response<BinaryData>>> requestSupplier,
        BiFunction<String, String, T> converter, Predicate<T> terminalEvent, BiPredicate<String, String> terminalFrame,
        long defaultRetryDelayMillis) {
        AtomicBoolean subscribed = new AtomicBoolean();
        return Flux.defer(() -> {
            if (!subscribed.compareAndSet(false, true)) {
                return Flux
                    .error(new IllegalStateException("This server-sent event stream supports only one subscription."));
            }
            ServerSentEventStreamHelper.SseStreamState state
                = new ServerSentEventStreamHelper.SseStreamState(defaultRetryDelayMillis);
            AtomicBoolean firstAttempt = new AtomicBoolean(true);
            return Flux.defer(() -> {
                if (state.isClosed() || state.isTerminalSeen()) {
                    return Flux.empty();
                }
                boolean isInitial = firstAttempt.compareAndSet(true, false);
                Mono<Response<BinaryData>> requestMono = isInitial
                    ? requestSupplier.apply(null)
                    : Mono.defer(() -> {
                        if (state.isClosed() || state.isTerminalSeen()) {
                            return Mono.empty();
                        }
                        long delayMillis = state.getRetryDelayMillis();
                        Mono<Void> delay
                            = delayMillis > 0 ? Mono.delay(Duration.ofMillis(delayMillis)).then() : Mono.empty();
                        return delay.then(Mono.defer(() -> {
                            if (state.isClosed() || state.isTerminalSeen()) {
                                return Mono.empty();
                            }
                            return requestSupplier.apply(state.getLastEventId());
                        }));
                    });
                return requestMono.flatMapMany(response -> {
                    ServerSentEventStreamResponse streamResponse = ServerSentEventStreamResponse.fromResponse(response);
                    if (streamResponse.getStatusCode() == 204) {
                        state.markTerminalSeen();
                        return Flux.empty();
                    }
                    return ServerSentEventStreamHelper.decode(streamResponse.getBody(), converter, terminalEvent,
                        terminalFrame, state);
                });
            }).repeat(() -> !state.isClosed() && !state.isTerminalSeen()).doOnCancel(state::markClosed);
        });
    }

    /**
     * Lazily decodes an SSE stream and automatically reconnects on EOF using {@code Last-Event-ID} and {@code retry}
     * delay until an inclusive terminal event, HTTP 204, close, or an error occurs.
     *
     * @param requestSupplier Supplies the initial response ({@code null} last-event-id) and reconnect responses.
     * @param converter Converts an event name and data payload into the event data type.
     * @param terminalEvent Identifies an inclusive terminal event that ends processing and stops reconnection.
     * @param <T> The event data type.
     * @return A closeable stream of decoded events.
     */
    public static <T> CloseableIterableStream<T> toIterableStream(
        Function<String, Response<BinaryData>> requestSupplier, BiFunction<String, String, T> converter,
        Predicate<T> terminalEvent) {
        Objects.requireNonNull(requestSupplier, "'requestSupplier' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        Objects.requireNonNull(terminalEvent, "'terminalEvent' cannot be null.");
        return toIterableStream(requestSupplier, converter, terminalEvent, null,
            ServerSentEventStreamHelper.SseStreamState.DEFAULT_RETRY_DELAY_MILLIS);
    }

    /**
     * Lazily decodes an SSE stream and automatically reconnects on EOF using {@code Last-Event-ID} and {@code retry}
     * delay until an exclusive terminal sentinel frame, an inclusive terminal event, HTTP 204, close, or an error
     * occurs.
     *
     * @param requestSupplier Supplies the initial response ({@code null} last-event-id) and reconnect responses.
     * @param converter Converts an event name and data payload into the event data type.
     * @param terminalEvent Identifies an inclusive terminal event that ends processing and stops reconnection.
     * @param terminalFrame Identifies an exclusive terminal sentinel frame that is dropped and stops reconnection.
     * @param <T> The event data type.
     * @return A closeable stream of decoded events.
     */
    public static <T> CloseableIterableStream<T> toIterableStream(
        Function<String, Response<BinaryData>> requestSupplier, BiFunction<String, String, T> converter,
        Predicate<T> terminalEvent, BiPredicate<String, String> terminalFrame) {
        Objects.requireNonNull(requestSupplier, "'requestSupplier' cannot be null.");
        Objects.requireNonNull(converter, "'converter' cannot be null.");
        Objects.requireNonNull(terminalEvent, "'terminalEvent' cannot be null.");
        Objects.requireNonNull(terminalFrame, "'terminalFrame' cannot be null.");
        return toIterableStream(requestSupplier, converter, terminalEvent, terminalFrame,
            ServerSentEventStreamHelper.SseStreamState.DEFAULT_RETRY_DELAY_MILLIS);
    }

    static <T> CloseableIterableStream<T> toIterableStream(Function<String, Response<BinaryData>> requestSupplier,
        BiFunction<String, String, T> converter, Predicate<T> terminalEvent, BiPredicate<String, String> terminalFrame,
        long defaultRetryDelayMillis) {
        ServerSentEventStreamResponse initialResponse
            = ServerSentEventStreamResponse.fromSyncResponse(requestSupplier.apply(null));
        ReconnectingServerSentEventIterator<T> iterator = new ReconnectingServerSentEventIterator<>(requestSupplier,
            initialResponse, converter, terminalEvent, terminalFrame, defaultRetryDelayMillis);
        AtomicBoolean iterated = new AtomicBoolean();
        return new CloseableIterableStream<>(() -> {
            if (!iterated.compareAndSet(false, true)) {
                throw new IllegalStateException("This server-sent event stream supports only one iterator.");
            }
            return iterator;
        }, iterator);
    }

    private static final class ReconnectingServerSentEventIterator<T> implements Iterator<T>, Closeable {
        private final Function<String, Response<BinaryData>> requestSupplier;
        private final BiFunction<String, String, T> converter;
        private final Predicate<T> terminalEvent;
        private final BiPredicate<String, String> terminalFrame;
        private final ServerSentEventStreamHelper.SseStreamState state;
        private final Object sleepLock = new Object();
        private final byte[] readBuffer = new byte[8192];
        private final ByteBuffer input = ByteBuffer.wrap(readBuffer);
        private ServerSentEventStreamHelper.ServerSentEventDecoder decoder;
        private BinaryData currentBody;
        private InputStream currentStream;
        private boolean http204Seen;
        private T next;
        private Exception pendingCloseFailure;

        private ReconnectingServerSentEventIterator(Function<String, Response<BinaryData>> requestSupplier,
            ServerSentEventStreamResponse initialResponse, BiFunction<String, String, T> converter,
            Predicate<T> terminalEvent, BiPredicate<String, String> terminalFrame, long defaultRetryDelayMillis) {
            this.requestSupplier = requestSupplier;
            this.converter = converter;
            this.terminalEvent = terminalEvent;
            this.terminalFrame = terminalFrame;
            this.state = new ServerSentEventStreamHelper.SseStreamState(defaultRetryDelayMillis);
            this.decoder = new ServerSentEventStreamHelper.ServerSentEventDecoder(state);
            this.http204Seen = initialResponse.getStatusCode() == 204;
            this.currentBody = http204Seen ? null : initialResponse.getBody();
            this.input.limit(0);
        }

        @Override
        public boolean hasNext() {
            try {
                reportPendingCloseFailure();
            } catch (IOException exception) {
                throw new UncheckedIOException("Failed to close the server-sent event stream.", exception);
            }
            if (state.isClosed()) {
                return false;
            }
            if (next != null) {
                return true;
            }
            try {
                if (http204Seen || state.isTerminalSeen() || currentBody == null) {
                    close();
                    return false;
                }
                while (!state.isClosed()) {
                    ServerSentEventStreamHelper.checkInterrupted();
                    ServerSentEventStreamHelper.ServerSentEventFrame frame = decoder.nextFrame(input);
                    if (frame != null) {
                        if (terminalFrame != null && terminalFrame.test(frame.event, frame.data)) {
                            state.markTerminalSeen();
                            close();
                            return false;
                        }
                        T value = converter.apply(frame.event, frame.data);
                        if (value != null) {
                            if (terminalEvent != null && terminalEvent.test(value)) {
                                state.markTerminalSeen();
                            }
                            next = value;
                            return true;
                        }
                    } else {
                        InputStream source = openCurrentStream();
                        int read = source.read(readBuffer);
                        if (read == -1) {
                            decoder.finish();
                            closeCurrentStream();
                            if (state.isClosed() || state.isTerminalSeen()) {
                                close();
                                return false;
                            }
                            long delayMillis = state.getRetryDelayMillis();
                            if (delayMillis > 0) {
                                try {
                                    waitForRetryDelay(delayMillis);
                                } catch (InterruptedException exception) {
                                    Thread.currentThread().interrupt();
                                    throw fail(new RuntimeException(
                                        "Interrupted while waiting to reconnect the server-sent event stream.",
                                        exception));
                                }
                            }
                            if (state.isClosed()) {
                                return false;
                            }
                            ServerSentEventStreamResponse nextResponse
                                = ServerSentEventStreamResponse.fromSyncResponse(
                                    requestSupplier.apply(state.getLastEventId()));
                            if (nextResponse.getStatusCode() == 204) {
                                http204Seen = true;
                                close();
                                return false;
                            }
                            synchronized (this) {
                                if (state.isClosed()) {
                                    closeBodyQuietly(nextResponse.getBody());
                                    return false;
                                }
                                currentBody = nextResponse.getBody();
                                currentStream = null;
                            }
                            decoder = new ServerSentEventStreamHelper.ServerSentEventDecoder(state);
                            input.limit(0);
                        } else {
                            input.position(0);
                            input.limit(read);
                        }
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
            if (state.isTerminalSeen()) {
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

        private synchronized InputStream openCurrentStream() {
            if (state.isClosed()) {
                throw new IllegalStateException("The server-sent event stream is closed.");
            }
            if (currentStream == null) {
                currentStream = currentBody.toStream();
            }
            return currentStream;
        }

        private synchronized void closeCurrentStream() throws IOException {
            InputStream streamToClose = currentStream;
            BinaryData bodyToClose = currentBody;
            currentStream = null;
            currentBody = null;
            if (streamToClose != null) {
                streamToClose.close();
            } else if (bodyToClose != null) {
                bodyToClose.toStream().close();
            }
        }

        private static void closeBodyQuietly(BinaryData body) throws IOException {
            if (body != null) {
                body.toStream().close();
            }
        }

        private void waitForRetryDelay(long delayMillis) throws InterruptedException {
            long startNanos = System.nanoTime();
            long remainingMillis = delayMillis;
            synchronized (sleepLock) {
                while (!state.isClosed() && remainingMillis > 0L) {
                    sleepLock.wait(remainingMillis);
                    long elapsedMillis = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - startNanos);
                    remainingMillis = delayMillis - elapsedMillis;
                }
            }
        }

        @Override
        public synchronized void close() throws IOException {
            reportPendingCloseFailure();
            if (!state.markClosed()) {
                return;
            }
            synchronized (sleepLock) {
                sleepLock.notifyAll();
            }
            next = null;
            closeCurrentStream();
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
}
