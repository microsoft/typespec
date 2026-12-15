// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package parameters.spread.implementation;

import io.clientcore.core.http.models.HttpHeaderName;

/**
 * Shared header names for internal use.
 */
public final class ParametersSpreadCustomHeaderNames {
    public static final HttpHeaderName TEST_HEADER = HttpHeaderName.fromString("test-header");

    public static final HttpHeaderName X_MS_TEST_HEADER = HttpHeaderName.fromString("x-ms-test-header");

    private ParametersSpreadCustomHeaderNames() {
    }
}
