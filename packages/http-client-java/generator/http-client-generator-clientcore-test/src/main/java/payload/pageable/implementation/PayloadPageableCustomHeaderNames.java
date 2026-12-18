// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package payload.pageable.implementation;

import io.clientcore.core.http.models.HttpHeaderName;

/**
 * Shared header names for internal use.
 */
public final class PayloadPageableCustomHeaderNames {
    public static final HttpHeaderName FOO = HttpHeaderName.fromString("foo");

    public static final HttpHeaderName NEXT_TOKEN = HttpHeaderName.fromString("next-token");

    public static final HttpHeaderName TOKEN = HttpHeaderName.fromString("token");

    private PayloadPageableCustomHeaderNames() {
    }
}
