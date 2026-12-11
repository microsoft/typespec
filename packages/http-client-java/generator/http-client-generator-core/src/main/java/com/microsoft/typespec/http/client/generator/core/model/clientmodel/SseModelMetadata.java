// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.model.clientmodel;

import java.util.Objects;

/**
 * Rendering information for a mapped server-sent event envelope model.
 */
public final class SseModelMetadata {
    /**
     * Rendering information for a drop-and-stop literal terminal sentinel.
     */
    public static final class TerminalSentinel {
        private final String eventName;
        private final String literalValue;
        private final String contentType;

        public TerminalSentinel(String eventName, String literalValue, String contentType) {
            this.eventName = eventName;
            this.literalValue = literalValue;
            this.contentType = contentType;
        }

        public String getEventName() {
            return eventName;
        }

        public String getLiteralValue() {
            return literalValue;
        }

        public String getContentType() {
            return contentType;
        }

        @Override
        public boolean equals(Object obj) {
            if (this == obj) {
                return true;
            }
            if (!(obj instanceof TerminalSentinel)) {
                return false;
            }
            TerminalSentinel other = (TerminalSentinel) obj;
            return Objects.equals(eventName, other.eventName)
                && Objects.equals(literalValue, other.literalValue)
                && Objects.equals(contentType, other.contentType);
        }

        @Override
        public int hashCode() {
            return Objects.hash(eventName, literalValue, contentType);
        }
    }

    private final String streamName;
    private final String eventName;
    private final boolean terminal;
    private final ClassType baseEventType;
    private final ClassType serializerType;
    private final TerminalSentinel terminalSentinel;

    public SseModelMetadata(String streamName, String eventName, boolean terminal, ClassType baseEventType,
        ClassType serializerType) {
        this(streamName, eventName, terminal, baseEventType, serializerType, null);
    }

    public SseModelMetadata(String streamName, String eventName, boolean terminal, ClassType baseEventType,
        ClassType serializerType, TerminalSentinel terminalSentinel) {
        this.streamName = streamName;
        this.eventName = eventName;
        this.terminal = terminal;
        this.baseEventType = baseEventType;
        this.serializerType = serializerType;
        this.terminalSentinel = terminalSentinel;
    }

    public String getStreamName() {
        return streamName;
    }

    public String getEventName() {
        return eventName;
    }

    public boolean isTerminal() {
        return terminal;
    }

    public ClassType getBaseEventType() {
        return baseEventType;
    }

    public ClassType getSerializerType() {
        return serializerType;
    }

    public TerminalSentinel getTerminalSentinel() {
        return terminalSentinel;
    }

    public boolean isBaseModel() {
        return eventName == null;
    }

    @Override
    public boolean equals(Object obj) {
        if (this == obj) {
            return true;
        }
        if (!(obj instanceof SseModelMetadata)) {
            return false;
        }
        SseModelMetadata other = (SseModelMetadata) obj;
        return terminal == other.terminal
            && baseEventType == other.baseEventType
            && Objects.equals(streamName, other.streamName)
            && Objects.equals(eventName, other.eventName)
            && Objects.equals(serializerType, other.serializerType)
            && Objects.equals(terminalSentinel, other.terminalSentinel);
    }

    @Override
    public int hashCode() {
        return Objects.hash(streamName, eventName, terminal, System.identityHashCode(baseEventType), serializerType,
            terminalSentinel);
    }
}
