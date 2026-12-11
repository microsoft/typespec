// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package encode.duration.implementation;

import io.clientcore.core.http.models.HttpHeaderName;

/**
 * Shared header names for internal use.
 */
public final class EncodeDurationCustomHeaderNames {
    public static final HttpHeaderName DURATION = HttpHeaderName.fromString("duration");

    private EncodeDurationCustomHeaderNames() {
    }
}
