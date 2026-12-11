// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package encode.datetime.implementation;

import io.clientcore.core.http.models.HttpHeaderName;

/**
 * Shared header names for internal use.
 */
public final class EncodeDatetimeCustomHeaderNames {
    public static final HttpHeaderName VALUE = HttpHeaderName.fromString("value");

    private EncodeDatetimeCustomHeaderNames() {
    }
}
