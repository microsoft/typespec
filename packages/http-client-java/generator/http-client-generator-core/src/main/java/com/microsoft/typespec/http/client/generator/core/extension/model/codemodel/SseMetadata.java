// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.extension.model.codemodel;

import java.util.ArrayList;
import java.util.List;

/**
 * Describes a server-sent event operation.
 */
public class SseMetadata {
    private String sseStreamId;
    private String streamName;
    private ObjectSchema baseSchema;
    private List<SseEventMetadata> events = new ArrayList<>();
    private SseTerminalSentinelMetadata terminalSentinel;

    public String getSseStreamId() {
        return sseStreamId;
    }

    public void setSseStreamId(String sseStreamId) {
        this.sseStreamId = sseStreamId;
    }

    public String getStreamName() {
        return streamName;
    }

    public void setStreamName(String streamName) {
        this.streamName = streamName;
    }

    public ObjectSchema getBaseSchema() {
        return baseSchema;
    }

    public void setBaseSchema(ObjectSchema baseSchema) {
        this.baseSchema = baseSchema;
    }

    public List<SseEventMetadata> getEvents() {
        return events;
    }

    public void setEvents(List<SseEventMetadata> events) {
        this.events = events;
    }

    public SseTerminalSentinelMetadata getTerminalSentinel() {
        return terminalSentinel;
    }

    public void setTerminalSentinel(SseTerminalSentinelMetadata terminalSentinel) {
        this.terminalSentinel = terminalSentinel;
    }
}
