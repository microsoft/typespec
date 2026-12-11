// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package specialheaders.repeatability.implementation;

import io.clientcore.core.http.models.HttpHeaderName;

/**
 * Shared header names for internal use.
 */
public final class SpecialheadersRepeatabilityCustomHeaderNames {
    public static final HttpHeaderName REPEATABILITY_FIRST_SENT = HttpHeaderName.fromString("repeatability-first-sent");

    public static final HttpHeaderName REPEATABILITY_REQUEST_ID = HttpHeaderName.fromString("repeatability-request-id");

    private SpecialheadersRepeatabilityCustomHeaderNames() {
    }
}
