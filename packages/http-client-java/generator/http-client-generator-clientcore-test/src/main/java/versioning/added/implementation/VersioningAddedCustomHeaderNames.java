// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package versioning.added.implementation;

import io.clientcore.core.http.models.HttpHeaderName;

/**
 * Shared header names for internal use.
 */
public final class VersioningAddedCustomHeaderNames {
    public static final HttpHeaderName HEADER_V2 = HttpHeaderName.fromString("header-v2");

    private VersioningAddedCustomHeaderNames() {
    }
}
