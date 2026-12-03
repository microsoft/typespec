// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.extension.model.codemodel;

import java.util.Objects;

/**
 * Describes a drop-and-stop literal terminal sentinel in a server-sent event stream.
 */
public class SseTerminalSentinelMetadata {
    private String eventName;
    private String literalValue;
    private String contentType;

    public String getEventName() {
        return eventName;
    }

    public void setEventName(String eventName) {
        this.eventName = eventName;
    }

    public String getLiteralValue() {
        return literalValue;
    }

    public void setLiteralValue(String literalValue) {
        this.literalValue = literalValue;
    }

    public String getContentType() {
        return contentType;
    }

    public void setContentType(String contentType) {
        this.contentType = contentType;
    }

    @Override
    public boolean equals(Object obj) {
        if (this == obj) {
            return true;
        }
        if (!(obj instanceof SseTerminalSentinelMetadata)) {
            return false;
        }
        SseTerminalSentinelMetadata other = (SseTerminalSentinelMetadata) obj;
        return Objects.equals(eventName, other.eventName)
            && Objects.equals(literalValue, other.literalValue)
            && Objects.equals(contentType, other.contentType);
    }

    @Override
    public int hashCode() {
        return Objects.hash(eventName, literalValue, contentType);
    }
}
