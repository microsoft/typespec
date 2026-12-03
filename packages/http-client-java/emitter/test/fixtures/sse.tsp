import "@typespec/http";
import "@typespec/rest";
import "@typespec/events";
import "@typespec/sse";
import "@azure-tools/typespec-client-generator-core";

using TypeSpec.Http;
using TypeSpec.Rest;
using TypeSpec.Events;
using TypeSpec.SSE;
using Azure.ClientGenerator.Core;

namespace SseStatusCodes {
  @events
  union Events {
    message: string,
  }

  model CreatedStream is SSEStream<Events> {
    @statusCode statusCode: 201;
  }

  @minValue(200)
  @maxValue(202)
  scalar StreamingStatus extends int32;

  model RangedStream is SSEStream<Events> {
    @statusCode statusCode: StreamingStatus;
  }

  @error
  model Failure {
    @statusCode statusCode: 400 | 500;
    message: string;
  }

  @events
  union UnsupportedEvents {
    message: "literal",
  }

  @route("/standard") @get op standard(): SSEStream<Events> | NoContentResponse | Failure;
  @route("/created") @post op created(): CreatedStream | NoContentResponse | Failure;
  @route("/ranged") @get op ranged(): RangedStream | Failure;
  @route("/protocol")
  @get
  @convenientAPI(false, "java")
  op protocol(): CreatedStream;
  @route("/ordinary") @post op ordinary(): {
    @statusCode statusCode: 201;
    value: string;
  };
  @route("/unsupported") @get op unsupported(): {
    @statusCode statusCode: 201;
    ...SSEStream<UnsupportedEvents>;
  };
}

namespace SseStatusSuppressed {
  @events
  union Events {
    message: string,
  }

  #suppress "@typespec/http-client-java/sse-nonstandard-status-code" "The service uses 201."
  @route("/created") @post op created(): {
    @statusCode statusCode: 201;
    ...SSEStream<Events>;
  };
}

// Scenario: supported named payloads, API gates, and recursive collections.
@server("https://example.org")
namespace SseTest {
  model RetrievalStarted {
    requestId: string;
  }

  model ResponseCompleted {
    statusCode: int32;
  }

  model ProtocolOnlyPayload {
    value: string;
  }

  model ScalarFirstEvent {
    @data
    value: string;
  }

  model ScalarSecondEvent {
    @data
    value: string;
  }

  model DictionaryPayload {
    message: string;
  }

  model DirectDictionaryEvent {
    @data
    value: Record<string>;
  }

  model ArrayOfDictionariesEvent {
    @data
    value: Record<string>[];
  }

  model NestedDictionaryEvent {
    @data
    value: Record<Record<string[]>>;
  }

  model ModelDictionaryEvent {
    @data
    value: Record<DictionaryPayload>;
  }

  @clientNamespace("SseTest.Retrieve", "java")
  model RetrievalStartedStreamEvent {
    @data
    payload: RetrievalStarted;
  }

  @clientNamespace("SseTest.Retrieve", "java")
  model RetrievalResponseCompletedStreamEvent {
    @data
    payload: ResponseCompleted;
  }

  model ProtocolOnlyMessageStreamEvent {
    @data
    payload: ProtocolOnlyPayload;
  }

  @events
  union RetrievalStreamEvents {
    `retrieval.started`: RetrievalStartedStreamEvent,

    @terminalEvent
    `response.completed`: RetrievalResponseCompletedStreamEvent,
  }

  @events
  union ProtocolOnlyStreamEvents {
    message: ProtocolOnlyMessageStreamEvent,
  }

  @events
  union ScalarEvents {
    first: ScalarFirstEvent,
    second: ScalarSecondEvent,
  }

  @events
  union RecursiveDictionaryEvents {
    direct: DirectDictionaryEvent,
    array: ArrayOfDictionariesEvent,
    nested: NestedDictionaryEvent,
    modelMap: ModelDictionaryEvent,
  }

  @clientNamespace("SseTest.Retrieve", "java")
  interface Retrieve {
    @route("/retrieve-protocol")
    @post
    @convenientAPI(false, "java")
    @protocolAPI(true, "java")
    retrieveProtocol(
      @body request: {
        query: string;
      },
    ): SSEStream<RetrievalStreamEvents>;

    @route("/retrieve")
    @post
    retrieve(
      @body request: {
        query: string;
      },
      @header authorization?: string,
    ): SSEStream<RetrievalStreamEvents>;

    @route("/protocol-only-payload")
    @get
    @convenientAPI(false, "java")
    @protocolAPI(true, "java")
    protocolOnlyPayload(): SSEStream<ProtocolOnlyStreamEvents>;

    @route("/scalar-events")
    @get
    scalarEvents(): SSEStream<ScalarEvents>;

    @route("/recursive-dictionary-events")
    @get
    recursiveDictionaryEvents(): SSEStream<RecursiveDictionaryEvents>;
  }
}

// Scenario: named-only support and whole-stream binary fallback.
namespace SseVariants {
  model Payload {
    value: string;
  }

  model Envelope {
    @data value: Record<Payload[]>[];
  }

  model LiteralPropertyPayload {
    kind: "fixed";
    value: string;
    nullableValue: string | null;
  }

  model NullablePayloadEnvelope {
    @data value: string | null;
  }

  model NestedNullablePayloadEnvelope {
    @data value: Record<(string | null)[]>;
  }

  // Unsupported unnamed and mixed named/unnamed streams.
  @events
  union Unnamed {
    string,
  }
  @events
  union Mixed {
    Payload,
    update: Payload,
  }

  // Supported named payloads, including literal-valued and nullable model properties.
  @events
  union Named {
    message: string,
    count: int32,
    enabled: boolean,
    collections: Envelope,
    payloadModel: LiteralPropertyPayload,

    @terminalEvent
    done: Payload,
  }

  // Unsupported literal event payloads.
  @events
  union StringLiteral {
    "literal",
  }
  @events
  union NamedStringLiteral {
    named: "literal",
  }
  @events
  union TerminalLiteral {
    @terminalEvent
    done: "[DONE]",
  }
  @events
  union NumberLiteral {
    42,
  }
  @events
  union NamedNumberLiteral {
    named: 42,
  }
  @events
  union BooleanLiteral {
    true,
  }
  @events
  union NamedBooleanLiteral {
    named: true,
  }

  // Unsupported non-JSON and nullable event payloads.
  @events
  union UnsupportedPayloadEncoding {
    @TypeSpec.Events.contentType("application/xml") named: Payload,
  }
  @events
  union NullablePayload {
    direct: NullablePayloadEnvelope,
    nested: NestedNullablePayloadEnvelope,
    valid: Payload,
  }

  @route("/unnamed") @get op unnamed(): SSEStream<Unnamed>;
  @route("/named") @get op named(): SSEStream<Named>;
  @route("/mixed") @get op mixed(): SSEStream<Mixed>;
  @route("/string-literal") @get op stringLiteral(): SSEStream<StringLiteral>;
  @route("/named-string-literal") @get op namedStringLiteral(): SSEStream<NamedStringLiteral>;
  @route("/terminal-literal") @get op terminalLiteral(): SSEStream<TerminalLiteral>;
  @route("/number-literal") @get op numberLiteral(): SSEStream<NumberLiteral>;
  @route("/named-number-literal") @get op namedNumberLiteral(): SSEStream<NamedNumberLiteral>;
  @route("/boolean-literal") @get op booleanLiteral(): SSEStream<BooleanLiteral>;
  @route("/named-boolean-literal") @get op namedBooleanLiteral(): SSEStream<NamedBooleanLiteral>;
  @route("/unsupported-payload-encoding") @get op unsupportedPayloadEncoding(
  ): SSEStream<UnsupportedPayloadEncoding>;
  @route("/nullable-payload") @get op nullablePayload(): SSEStream<NullablePayload>;
}

namespace SseSuppressedUnsupported {
  @events
  union StringLiteral {
    "literal",
  }

  #suppress "@typespec/http-client-java/sse-unsupported" "The binary fallback is expected."
  @route("/read")
  @get
  op read(): SSEStream<StringLiteral>;
}

// Scenario: distinct generic instantiations with different numeric payloads.
namespace SseGeneric {
  @events
  union GenericEvents<T> {
    value: T,
  }
  @route("/first") @get op first(): SSEStream<GenericEvents<int32>>;
  @route("/second") @get op second(): SSEStream<GenericEvents<int64>>;
}

// Scenario: repeated use of one generic instantiation.
namespace SseGenericReused {
  @events
  union GenericEvents<T> {
    value: T,
  }
  @route("/first") @get op first(): SSEStream<GenericEvents<int64>>;
  @route("/second") @get op second(): SSEStream<GenericEvents<int64>>;
}

// Scenario: distinct generic instantiations with different wire encodings.
namespace SseGenericEncoded {
  @encode(string)
  scalar EncodedInteger extends int64;
  @events
  union GenericEvents<T> {
    value: T,
  }
  @route("/first") @get op first(): SSEStream<GenericEvents<int64>>;
  @route("/second") @get op second(): SSEStream<GenericEvents<EncodedInteger>>;
}

// Scenario: unsupported generic instantiations do not claim a shared TCGC CID.
namespace SseGenericSupportedFirst {
  model Heartbeat {
    value: string;
  }
  @events
  union GenericEvents<T> {
    value: T,
    heartbeat: Heartbeat,
  }
  @route("/supported") @get op supported(): SSEStream<GenericEvents<string>>;
  @route("/unsupported") @get op unsupported(): SSEStream<GenericEvents<"done">>;
}

namespace SseGenericUnsupportedFirst {
  model Heartbeat {
    value: string;
  }
  @events
  union GenericEvents<T> {
    value: T,
    heartbeat: Heartbeat,
  }
  @route("/unsupported") @get op unsupported(): SSEStream<GenericEvents<"done">>;
  @route("/supported") @get op supported(): SSEStream<GenericEvents<string>>;
}

// Scenario: emitter-owned SSE name patterns with generator-owned Java normalization.
namespace SseNaming {
  model RetrievalStartedStreamEvent {
    @data value: string;
  }

  model RetrievalResponseCompletedStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseRetrievalStartedStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseActivityStartedStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseActivityCompletedStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseAnswerCompletedStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseReferencesCompletedStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseErrorStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseResponseCompletedStreamEvent {
    @data value: string;
  }

  @events
  union RetrievalStreamEvents {
    `retrieval.started`: RetrievalStartedStreamEvent,
    `response.completed`: RetrievalResponseCompletedStreamEvent,
  }

  @events
  union KnowledgeBaseRetrievalStreamEvents {
    `retrieval.started`: KnowledgeBaseRetrievalStartedStreamEvent,
    `activity.started`: KnowledgeBaseActivityStartedStreamEvent,
    `activity.completed`: KnowledgeBaseActivityCompletedStreamEvent,
    `answer.completed`: KnowledgeBaseAnswerCompletedStreamEvent,
    `references.completed`: KnowledgeBaseReferencesCompletedStreamEvent,
    error: KnowledgeBaseErrorStreamEvent,
    `response.completed`: KnowledgeBaseResponseCompletedStreamEvent,
  }

  @events
  union StreamEvents {
    `123.done`: string,
  }

  @events
  union `123Events` {
    done: string,
  }

  @route("/retrieval") @get op retrieval(): SSEStream<RetrievalStreamEvents>;
  @route("/knowledge-base") @get op knowledgeBase(): SSEStream<KnowledgeBaseRetrievalStreamEvents>;
  @route("/digit-event") @get op digitEvent(): SSEStream<StreamEvents>;
  @route("/digit-stream") @get op digitStream(): SSEStream<`123Events`>;
}

namespace SseNamingResponseOnly {
  model RetrievalResponseCompletedStreamEvent {
    @data value: string;
  }

  @events
  union RetrievalStreamEvents {
    `response.completed`: RetrievalResponseCompletedStreamEvent,
  }

  @route("/") @get op read(): SSEStream<RetrievalStreamEvents>;
}

namespace SseNamingWithRetrieval {
  model RetrievalStartedStreamEvent {
    @data value: string;
  }

  model RetrievalResponseCompletedStreamEvent {
    @data value: string;
  }

  @events
  union RetrievalStreamEvents {
    `retrieval.started`: RetrievalStartedStreamEvent,
    `response.completed`: RetrievalResponseCompletedStreamEvent,
  }

  @route("/") @get op read(): SSEStream<RetrievalStreamEvents>;
}

namespace SseNamingOrderFirst {
  model KnowledgeBaseRetrievalStartedStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseRetrievalCompletedStreamEvent {
    @data value: string;
  }

  @events
  union KnowledgeBaseRetrievalStreamEvents {
    `retrieval.started`: KnowledgeBaseRetrievalStartedStreamEvent,
    `baseRetrieval.completed`: KnowledgeBaseRetrievalCompletedStreamEvent,
  }

  @route("/") @get op read(): SSEStream<KnowledgeBaseRetrievalStreamEvents>;
}

namespace SseNamingOrderSecond {
  model KnowledgeBaseRetrievalStartedStreamEvent {
    @data value: string;
  }

  model KnowledgeBaseRetrievalCompletedStreamEvent {
    @data value: string;
  }

  @events
  union KnowledgeBaseRetrievalStreamEvents {
    `baseRetrieval.completed`: KnowledgeBaseRetrievalCompletedStreamEvent,
    `retrieval.started`: KnowledgeBaseRetrievalStartedStreamEvent,
  }

  @route("/") @get op read(): SSEStream<KnowledgeBaseRetrievalStreamEvents>;
}

namespace SseNamingCollision {
  @events
  union RetrievalStreamEvents {
    `retrieval.started`: string,
    `retrieval-started`: string,
  }

  @route("/") @get op read(): SSEStream<RetrievalStreamEvents>;
}

namespace SseEnvelopeNaming {
  model DirectPayload {
    value: string;
  }

  model AuthoredNamedStreamEvent {
    @data value: string;
  }

  @clientName("ClientRenamedStreamEvent", "java")
  model RenamedEnvelope {
    @data value: string;
  }

  @clientName(exact("XMLStreamEvent"), "java")
  model ExactEnvelope {
    @data value: string;
  }

  @events
  union EnvelopeEvents {
    authored: AuthoredNamedStreamEvent,
    renamed: RenamedEnvelope,
    exact: ExactEnvelope,
  }

  @events
  union FallbackEvents {
    direct: DirectPayload,
    anonymous: {
      @data value: string,
    },
  }

  @events
  union RetrievalStreamEvents {
    `retrieval.started`: {
      @data value: string,
    },
  }

  @route("/envelopes") @get op envelopes(): SSEStream<EnvelopeEvents>;
  @route("/fallbacks") @get op fallbacks(): SSEStream<FallbackEvents>;
  @route("/repeated-words") @get op repeatedWords(): SSEStream<RetrievalStreamEvents>;
}

namespace SseEnvelopeReuse {
  model SharedNamedStreamEvent {
    @data value: string;
  }

  @events
  union ReusedEnvelopeEvents {
    first: SharedNamedStreamEvent,
    second: SharedNamedStreamEvent,
  }

  @route("/") @get op read(): SSEStream<ReusedEnvelopeEvents>;
}

namespace SseEnvelopeClientNameCollision {
  namespace One {
    @clientNamespace("SseEnvelopeClientNameCollision", "java")
    model SameNamedStreamEvent {
      @data value: string;
    }
  }

  namespace Two {
    @clientNamespace("SseEnvelopeClientNameCollision", "java")
    model SameNamedStreamEvent {
      @data value: string;
    }
  }

  @events
  union DuplicateClientNameEvents {
    first: One.SameNamedStreamEvent,
    second: Two.SameNamedStreamEvent,
  }

  @route("/") @get op read(): SSEStream<DuplicateClientNameEvents>;
}

// Scenario: authored envelope hierarchy and reuse never define the generated hierarchy.
namespace SseSchemaIsolation {
  model AuthoredEnvelopeBase {}

  model FirstEnvelope extends AuthoredEnvelopeBase {
    @data value: string;
  }

  model SecondEnvelope extends AuthoredEnvelopeBase {
    @data value: string;
  }

  model SharedEnvelope {
    @data value: string;
  }

  @events
  union FirstEvents {
    first: FirstEnvelope,
  }

  @events
  union SecondEvents {
    second: SecondEnvelope,
  }

  @events
  union ReusableOneEvents {
    one: SharedEnvelope,
  }

  @events
  union ReusableTwoEvents {
    two: SharedEnvelope,
  }

  @route("/first") @get op first(): SSEStream<FirstEvents>;
  @route("/second") @get op second(): SSEStream<SecondEvents>;
  @route("/reusable-one") @get op reusableOne(): SSEStream<ReusableOneEvents>;
  @route("/reusable-two") @get op reusableTwo(): SSEStream<ReusableTwoEvents>;
  @route("/authored-base") @get op authoredBase(): AuthoredEnvelopeBase;
}

namespace Azure.SseSchemaDeduplication {
  model AzureCollisionEvent {
    value: string;
  }

  model SkippedEvent {
    value: string;
  }

  model SkippedEventMessageStreamEvent {
    value: string;
  }

  model Envelope {
    @data value: SkippedEvent;
  }

  @events
  union SkippedEvents {
    message: Envelope,
  }

  @route("/stream") @get op stream(): SSEStream<SkippedEvents>;
  @route("/ordinary-wrapper") @get op ordinaryWrapper(): SkippedEventMessageStreamEvent;
}

// Scenario: registered SSE schemas share ordinary deduplication rules and limitations.
namespace SseSchemaDeduplication {
  model CollisionEvent {
    value: string;
  }

  model CollisionEvent1 {
    value: string;
  }

  @clientName("ExactCollisionEvent", "java")
  model ExactOrdinary {
    value: string;
  }

  model CollisionEnvelope {
    @data value: CollisionEvent;
  }

  model ExactEnvelope {
    @data value: ExactOrdinary;
  }

  model AzureEnvelope {
    @data value: Azure.SseSchemaDeduplication.AzureCollisionEvent;
  }

  model SharedEnvelope {
    @data value: string;
  }

  model SharedEventMessageStreamEvent {
    value: string;
  }

  @events
  union CollisionEvents {
    message: CollisionEnvelope,
  }

  @events
  union ExactCollisionEvents {
    message: ExactEnvelope,
  }

  @events
  union AzureCollisionEvents {
    message: AzureEnvelope,
  }

  namespace One {
    @events
    union SharedEvents {
      message: SseSchemaDeduplication.SharedEnvelope,
    }
  }

  namespace Two {
    @events
    union SharedEvents {
      message: SseSchemaDeduplication.SharedEnvelope,
    }
  }

  @route("/collision") @get op collision(): SSEStream<CollisionEvents>;
  @route("/collision-one") @get op collisionOne(): CollisionEvent1;
  @route("/exact") @get op exact(): SSEStream<ExactCollisionEvents>;
  @route("/azure") @get op azure(): SSEStream<AzureCollisionEvents>;
  @route("/one") @get op one(): SSEStream<One.SharedEvents>;
  @route("/two") @get op two(): SSEStream<Two.SharedEvents>;
  @route("/again") @get op again(): SSEStream<One.SharedEvents>;
  @route("/ordinary-wrapper") @get op ordinaryWrapper(): SharedEventMessageStreamEvent;
}

namespace SseTerminalSentinel {
  model Created {
    id: string;
  }

  model Delta {
    delta: string;
  }

  @events
  union UnnamedPlainTextSentinel {
    @TypeSpec.Events.contentType("application/json")
    responseCreated: Created,

    @TypeSpec.Events.contentType("application/json")
    responseDelta: Delta,

    @TypeSpec.Events.contentType("text/plain")
    @terminalEvent
    "[DONE]",
  }

  @events
  union NamedJsonSentinel {
    @TypeSpec.Events.contentType("application/json")
    responseCreated: Created,

    @TypeSpec.Events.contentType("application/json")
    @terminalEvent
    done: "[DONE]",
  }

  @events
  union MultipleSentinels {
    responseCreated: Created,

    @TypeSpec.Events.contentType("text/plain")
    @terminalEvent
    "[DONE]",

    @TypeSpec.Events.contentType("application/json")
    @terminalEvent
    end: "[END]",
  }

  @events
  union UnsupportedSentinelContentType {
    responseCreated: Created,

    @TypeSpec.Events.contentType("application/xml")
    @terminalEvent
    "[DONE]",
  }

  @events
  union NonStringTerminalLiteral {
    responseCreated: Created,

    @terminalEvent
    done: 42,
  }

  @route("/unnamed-plain-text") @get op unnamedPlainText(): SSEStream<UnnamedPlainTextSentinel>;
  @route("/named-json") @get op namedJson(): SSEStream<NamedJsonSentinel>;
  @route("/multiple") @get op multiple(): SSEStream<MultipleSentinels>;
  @route("/unsupported-content-type") @get op unsupportedContentType(
  ): SSEStream<UnsupportedSentinelContentType>;
  @route("/non-string-terminal") @get op nonStringTerminal(): SSEStream<NonStringTerminalLiteral>;
}

