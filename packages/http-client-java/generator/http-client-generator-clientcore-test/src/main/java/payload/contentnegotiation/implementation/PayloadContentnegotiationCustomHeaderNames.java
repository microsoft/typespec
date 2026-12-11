package payload.contentnegotiation.implementation;

import io.clientcore.core.http.models.HttpHeaderName;

/**
 * Shared header names for internal use.
 */
public final class PayloadContentnegotiationCustomHeaderNames {
    public static final HttpHeaderName ACCEPT = HttpHeaderName.fromString("accept");

    private PayloadContentnegotiationCustomHeaderNames() {
    }
}
