// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.extension.model.codemodel;

/**
 * Source rendering information for a synthetic server-sent event envelope schema.
 */
public class SseSchemaMetadata {
    private String streamName;
    private String eventName;
    private boolean terminal;
    private SseTerminalSentinelMetadata terminalSentinel;

    public String getStreamName() {
        return streamName;
    }

    public void setStreamName(String streamName) {
        this.streamName = streamName;
    }

    public String getEventName() {
        return eventName;
    }

    public void setEventName(String eventName) {
        this.eventName = eventName;
    }

    public boolean isTerminal() {
        return terminal;
    }

    public void setTerminal(boolean terminal) {
        this.terminal = terminal;
    }

    public SseTerminalSentinelMetadata getTerminalSentinel() {
        return terminalSentinel;
    }

    public void setTerminalSentinel(SseTerminalSentinelMetadata terminalSentinel) {
        this.terminalSentinel = terminalSentinel;
    }
}
