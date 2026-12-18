import "@typespec/rest";
import "@typespec/http";
import "@typespec/http/streams";
import "@typespec/sse";
import "@typespec/events";
import "@typespec/xml";
import "@typespec/http-client";
import "@azure-tools/typespec-client-generator-core";
import "@azure-tools/typespec-azure-core";

@versioned(Versions)
@service(#{ title: "hello world" })
@doc("This is a sample typespec project.")
@server(
  "{sampleTypeSpecUrl}",
  "Endpoint Service",
  {
    sampleTypeSpecUrl: url,
  }
)
@useAuth(ApiKeyAuth<ApiKeyLocation.header, "my-api-key"> | SampleOAuth2)
namespace SampleTypeSpec;

using TypeSpec.Http;
using TypeSpec.Http.Streams;
using TypeSpec.Versioning;
using TypeSpec.Xml;
using TypeSpec.Events;
using TypeSpec.SSE;
using Azure.ClientGenerator.Core;

alias SampleOAuth2 = OAuth2Auth<[
  {
    type: OAuth2FlowType.implicit;
    authorizationUrl: "https://api.example.com/oauth2/authorize";
    refreshUrl: "https://api.example.com/oauth2/refresh";
    scopes: ["read"];
  }
]>;

enum Versions {
  `2024-07-16-preview`,

  @TypeSpec.HttpClient.experimental(#{
    emitterScope: "@typespec/http-client-csharp",
    diagnosticId: "SAMPLE0010",
  })
  `2024-08-16-preview`,
}

@TypeSpec.HttpClient.experimental(#{
  emitterScope: "@typespec/http-client-csharp",
  diagnosticId: "SAMPLE0003",
  dependsOn: #["SAMPLE0004"],
})
model PreviewDetails {
  choice: PreviewChoice;
}

@TypeSpec.HttpClient.experimental(#{
  emitterScope: "@typespec/http-client-csharp",
  diagnosticId: "SAMPLE0004",
})
enum PreviewChoice {
  One: "one",

  @TypeSpec.HttpClient.experimental(#{
    emitterScope: "@typespec/http-client-csharp",
    diagnosticId: "SAMPLE0007",
  })
  Two: "two",
}

@TypeSpec.HttpClient.experimental(#{
  emitterScope: "@typespec/http-client-csharp",
  diagnosticId: "SAMPLE0005",
})
union PreviewExtensibleChoice {
  string,
  One: "one",

  @TypeSpec.HttpClient.experimental(#{
    emitterScope: "@typespec/http-client-csharp",
    diagnosticId: "SAMPLE0006",
  })
  Two: "two",
}

model LifecycleModel {
  @TypeSpec.HttpClient.experimental(#{
    emitterScope: "@typespec/http-client-csharp",
    diagnosticId: "SAMPLE0008",
    dependsOn: #["SAMPLE0003"],
  })
  preview?: PreviewDetails;

  choice: PreviewExtensibleChoice;
}

@TypeSpec.HttpClient.experimental(#{
  emitterScope: "@typespec/http-client-csharp",
  diagnosticId: "SAMPLE0009",
})
interface ExperimentalSamples {
  @route("/experimental")
  @get
  read(): LifecycleModel;

  @route("/experimental/pages")
  @get
  @list
  list(): Page<PreviewDetails>;
}

@doc("float fixed enum")
enum FloatFixedEnumWithIntValue {
  One: 1.0,
  Two: 2.0,
  Four: 4.0,
}

@doc("float fixed enum")
enum FloatFixedEnum {
  OneDotOne: 1.1,
  TwoDotTwo: 2.2,
  FourDotFour: 4.4,
}

@doc("int fixed enum")
enum IntFixedEnum {
  One: 1,
  Two: 2,
  Four: 4,
  Ip: 10,
  Db: 20,
  Os: 30,
  Ipv4: 40,
  IpV6: 60,
}

@doc("Simple enum")
enum StringFixedEnum {
  One: "1",
  Two: "2",
  Four: "4",
  Ip: "ip",
  Db: "db",
  Os: "os",
  IpV4: "ipv4",
  Ipv6: "ipv6",
}

@doc("Int based extensible enum")
union IntExtensibleEnum {
  int32,
  One: 1,
  Two: 2,
  Four: 4,
}

@doc("Float based extensible enum")
union FloatExtensibleEnum {
  float32,
  OneDotOne: 1.1,
  TwoDotTwo: 2.2,
  FourDotFour: 4.4,
}

@doc("float fixed enum")
union FloatExtensibleEnumWithIntValue {
  float32,
  One: 1.0,
  Two: 2.0,
  Four: 4.0,
}

@doc("Extensible enum")
union StringExtensibleEnum {
  string,
  One: "1",
  Two: "2",
  Four: "4",
  Ip: "ip",
  Db: "db",
  Os: "os",
  Ipv4: "ipv4",
  IpV6: "ipv6",
}

union StringFixedUnion {
  Ip: "ip",
  Db: "db",
  Os: "os",
  IpV4: "ipv4",
  Ipv6: "ipv6",
}

@doc("A model with a few properties of literal types")
model Thing {
  @doc("name of the Thing")
  name: string;

  @doc("required Union")
  requiredUnion: string | string[] | int32;

  @doc("required literal string")
  requiredLiteralString: "accept";

  @doc("required nullable string")
  requiredNullableString: string | null;

  @doc("required optional string")
  optionalNullableString?: string | null;

  @doc("required literal int")
  requiredLiteralInt: 123;

  @doc("required literal float")
  requiredLiteralFloat: 1.23;

  @doc("required literal bool")
  requiredLiteralBool: false;

  @doc("optional literal string")
  optionalLiteralString?: "reject";

  @doc("required nullable literal string")
  requiredNullableLiteralString: "someValue" | null;

  @doc("optional literal int")
  optionalLiteralInt?: 456;

  @doc("optional literal float")
  optionalLiteralFloat?: 4.56;

  @doc("optional literal bool")
  optionalLiteralBool?: true;

  @doc("description with xml <|endoftext|>")
  requiredBadDescription: string;

  @doc("optional nullable collection")
  optionalNullableList?: int32[] | null;

  @doc("required nullable collection")
  requiredNullableList: int32[] | null;

  /**
   * This tests:
   * - Simple bullet point. This bullet point is going to be very long to test how text wrapping is handled in bullet points within documentation comments. It should properly indent the wrapped lines.
   * - Another bullet point with **bold text**. This bullet point is also intentionally long to see how the formatting is preserved when the text wraps onto multiple lines in the generated documentation.
   * - Third bullet point with *italic text*. Similar to the previous points, this one is extended to ensure that the wrapping and formatting are correctly applied in the output.
   * - Complex bullet point with **bold** and *italic* combined. This bullet point combines both bold and italic formatting and is long enough to test the wrapping behavior in such cases.
   * - **Bold bullet point**: A bullet point that is entirely bolded. This point is also made lengthy to observe how the bold formatting is maintained across wrapped lines.
   * - *Italic bullet point*: A bullet point that is entirely italicized. This final point is extended to verify that italic formatting is correctly applied even when the text spans multiple lines.
   */
  propertyWithSpecialDocs: string;
}

@doc("A model with a few required nullable properties")
model ModelWithRequiredNullableProperties {
  @doc("required nullable primitive type")
  requiredNullablePrimitive: int32 | null;

  @doc("required nullable extensible enum type")
  requiredExtensibleEnum: StringExtensibleEnum | null;

  @doc("required nullable fixed enum type")
  requiredFixedEnum: StringFixedEnum | null;

  fixedUnion?: StringFixedUnion;
  numericEnum?: IntFixedEnum;
}

@doc("this is not a friendly model but with a friendly name")
@friendlyName("Friend")
model NotFriend {
  @doc("name of the NotFriend")
  name: string;
}

@doc("this is a model with a client name")
@clientName("RenamedModel")
model ModelWithClientName {
  @doc("name of the ModelWithClientName")
  otherName: string;
}

model ModelWithEmbeddedNonBodyParameters {
  @doc("name of the ModelWithEmbeddedNonBodyParameters")
  name: string;

  @doc("required header parameter")
  @header
  requiredHeader: string;

  @doc("optional header parameter")
  @header
  optionalHeader?: string;

  @doc("required query parameter")
  @query
  requiredQuery: string;

  @doc("optional query parameter")
  @query
  optionalQuery?: string;
}

@doc("this is a roundtrip model")
model RoundTripModel {
  @doc("Required string, illustrating a reference type property.")
  requiredString: string;

  @doc("Required int, illustrating a value type property.")
  @encode(string)
  requiredInt: int32;

  @doc("Required collection of enums")
  requiredCollection: StringFixedEnum[];

  @doc("Required dictionary of enums")
  requiredDictionary: Record<StringExtensibleEnum>;

  @doc("Required model")
  requiredModel: Thing;

  @doc("this is an int based extensible enum")
  intExtensibleEnum?: IntExtensibleEnum;

  @doc("this is a collection of int based extensible enum")
  intExtensibleEnumCollection?: IntExtensibleEnum[];

  @doc("this is a float based extensible enum")
  floatExtensibleEnum?: FloatExtensibleEnum;

  @doc("this is a float based extensible enum")
  floatExtensibleEnumWithIntValue?: FloatExtensibleEnumWithIntValue;

  @doc("this is a collection of float based extensible enum")
  floatExtensibleEnumCollection?: FloatExtensibleEnum[];

  @doc("this is a float based fixed enum")
  floatFixedEnum?: FloatFixedEnum;

  @doc("this is a float based fixed enum")
  floatFixedEnumWithIntValue?: FloatFixedEnumWithIntValue;

  @doc("this is a collection of float based fixed enum")
  floatFixedEnumCollection?: FloatFixedEnum[];

  @doc("this is a int based fixed enum")
  intFixedEnum?: IntFixedEnum;

  @doc("this is a collection of int based fixed enum")
  intFixedEnumCollection?: IntFixedEnum[];

  @doc("this is a string based fixed enum")
  stringFixedEnum?: StringFixedEnum;

  @doc("required unknown")
  requiredUnknown: unknown;

  @doc("optional unknown")
  optionalUnknown?: unknown;

  @doc("required record of unknown")
  requiredRecordUnknown: Record<unknown>;

  @doc("optional record of unknown")
  optionalRecordUnknown?: Record<unknown>;

  @doc("required readonly record of unknown")
  @visibility(Lifecycle.Read)
  readOnlyRequiredRecordUnknown: Record<unknown>;

  @doc("optional readonly record of unknown")
  @visibility(Lifecycle.Read)
  readOnlyOptionalRecordUnknown?: Record<unknown>;

  @doc("this is a model with required nullable properties")
  modelWithRequiredNullable: ModelWithRequiredNullableProperties;

  @doc("Required bytes")
  requiredBytes: bytes;
}

@doc("A sample dynamic model.")
@dynamicModel("csharp")
model DynamicModel {
  name: string;
  optionalUnknown?: unknown;
  optionalInt?: int32;
  optionalNullableList?: int32[] | null;
  requiredNullableList: int32[] | null;
  optionalNullableDictionary?: Record<int32> | null;
  requiredNullableDictionary: Record<int32> | null;
  primitiveDictionary: Record<int32>;
  foo: AnotherDynamicModel;
  listFoo: AnotherDynamicModel[];
  listOfListFoo: AnotherDynamicModel[][];
  dictionaryFoo: Record<AnotherDynamicModel>;
  dictionaryOfDictionaryFoo: Record<Record<AnotherDynamicModel>>;
  dictionaryListFoo: Record<AnotherDynamicModel[]>;
  listOfDictionaryFoo: Record<AnotherDynamicModel>[];
}

@doc("Another sample dynamic model.")
@dynamicModel("csharp")
model AnotherDynamicModel {
  bar: string;
}

@dynamicModel("csharp")
@usage(Usage.input | Usage.json)
@access(Access.public)
model NullableDynamicModel {
  modelValue?: AnotherDynamicModel | null;
  children?: (AnotherDynamicModel | null)[] | null;
  childDictionary?: Record<AnotherDynamicModel | null> | null;
  nestedChildren?: ((AnotherDynamicModel | null)[] | null)[] | null;
  nestedChildDictionary?: Record<Record<AnotherDynamicModel | null> | null> | null;
  dictionaryChildren?: Record<(AnotherDynamicModel | null)[] | null> | null;
  listOfDictionaries?: (Record<AnotherDynamicModel | null> | null)[] | null;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model OptionalNullableBase {
  inheritedNullable?: string | null;
}

@dynamicModel("csharp")
@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model OptionalNullableDynamicProperties extends OptionalNullableBase {}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model OptionalNullableChild {
  value: string;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model OptionalNullableProperties extends OptionalNullableBase {
  nullableModel?: OptionalNullableChild | null;
  nullableString?: string | null;
  nullableInt?: int32 | null;
  nullableBoolean?: boolean | null;
  nullableEnum?: StringFixedEnum | null;
  nullableDateTime?: utcDateTime | null;
  nullableBytes?: bytes | null;
  nullableList?: (string | null)[] | null;
  nullableDictionary?: Record<int32 | null> | null;

  @visibility(Lifecycle.Read)
  readOnlyNullable?: string | null;

  requiredNullable: string | null;
  optionalNonNullable?: string;
  optionalNonNullableInt?: int32;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model OptionalNullableContainer {
  child: OptionalNullableProperties;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model OptionalNullableFieldNames extends Record<string | null> {
  additionalStringProperties?: string | null;
  additionalStringPropertiesIsDefined?: string | null;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model UnionAdditionalProperties extends Record<string | int32 | boolean | null> {}

@nsDeclarations
enum XmlNamespaces {
  ns1: "https://example.com/ns1",
  ns2: "https://example.com/ns2",
}

@doc("An advanced XML model for testing various property types and XML features.")
@Xml.name("AdvancedXmlModel")
model XmlAdvancedModel {
  @doc("A simple string property")
  name: string;

  @doc("An integer property")
  age: int32;

  @doc("A boolean property")
  enabled: boolean;

  @doc("A float property")
  score: float32;

  @doc("An optional string")
  optionalString?: string;

  @doc("An optional integer")
  optionalInt?: int32;

  @doc("A nullable string")
  nullableString: string | null;

  @doc("A string as XML attribute")
  @attribute
  id: string;

  @doc("An integer as XML attribute")
  @attribute
  version: int32;

  @doc("A boolean as XML attribute")
  @attribute
  isActive: boolean;

  @doc("A property with a custom XML element name")
  @Xml.name("RenamedProperty")
  originalName: string;

  @doc("An attribute with a custom XML name")
  @attribute
  @Xml.name("xml-id")
  xmlIdentifier: string;

  @doc("Text content in the element (unwrapped string)")
  @unwrapped
  content: string;

  @doc("An unwrapped array of strings - items appear directly without wrapper")
  @unwrapped
  unwrappedStrings: string[];

  @doc("An unwrapped array of integers")
  @unwrapped
  unwrappedCounts: int32[];

  @doc("An unwrapped array of models")
  @unwrapped
  unwrappedItems: XmlItem[];

  @doc("A wrapped array of strings (default)")
  wrappedColors: string[];

  @doc("A wrapped array with custom wrapper name")
  @Xml.name("ItemCollection")
  items: XmlItem[];

  @doc("A nested model property")
  nestedModel: XmlNestedModel;

  @doc("An optional nested model")
  optionalNestedModel?: XmlNestedModel;

  @doc("A dictionary property")
  metadata: Record<string>;

  @doc("A date-time property")
  createdAt: utcDateTime;

  @doc("A duration property")
  duration: duration;

  @doc("A bytes property")
  data: bytes;

  @doc("optional record of unknown")
  optionalRecordUnknown?: Record<unknown>;

  @doc("A fixed enum property")
  fixedEnum: StringFixedEnum;

  @doc("An extensible enum property")
  extensibleEnum: StringExtensibleEnum;

  @doc("An optional fixed enum property")
  optionalFixedEnum?: IntFixedEnum;

  @doc("An optional extensible enum property")
  optionalExtensibleEnum?: IntExtensibleEnum;

  @attribute
  @ns(XmlNamespaces.ns1)
  label: string;

  @ns(XmlNamespaces.ns2)
  daysUsed: int32;

  @ns("http://www.contoso.com/anotherbook.dtd", "foo")
  fooItems: string[];

  @ns("http://www.contoso.com/anothermodel.dtd", "bar")
  anotherModel: XmlNestedModel;

  modelsWithNamespaces: XmlModelWithNamespace[];

  @unwrapped
  unwrappedModelsWithNamespaces: XmlModelWithNamespace[];

  listOfListFoo: XmlItem[][];
  dictionaryFoo: Record<XmlItem>;
  dictionaryOfDictionaryFoo: Record<Record<XmlItem>>;
  dictionaryListFoo: Record<XmlItem[]>;
  listOfDictionaryFoo: Record<XmlItem>[];

  @doc("A nested model that also supports JSON and derives from another model")
  tree?: Tree;
}

@doc("A nested model for XML testing")
model XmlNestedModel {
  @doc("The value of the nested model")
  value: string;

  @doc("An attribute on the nested model")
  @attribute
  nestedId: int32;
}

@doc("An item model for XML array testing")
@Xml.name("Item")
model XmlItem {
  @doc("The item name")
  itemName: string;

  @doc("The item value")
  itemValue: int32;

  @doc("Item ID as attribute")
  @attribute
  itemId: string;
}

@ns("http://www.example.com/namespace", "ns1")
model XmlModelWithNamespace {
  foo: string;
}

model Wrapper {
  @doc("header parameter")
  @header
  p1: string;

  @doc("body parameter")
  @body
  action: RoundTripModel;

  @doc("path parameter")
  @path
  p2: string;
}

union DaysOfWeekExtensibleEnum {
  string,
  Monday: "Monday",
  Tuesday: "Tuesday",
  Wednesday: "Wednesday",
  Thursday: "Thursday",
  Friday: "Friday",
  Saturday: "Saturday",
  Sunday: "Sunday",
}

@route("/hello")
@doc("Return hi")
@get
op sayHi(
  @header headParameter: string,
  @query queryParameter: string,
  @query optionalQuery?: string,
): Thing;

@route("/againHi")
@doc("Return hi again")
@get
@convenientAPI(true, "csharp")
op helloAgain(
  @header p1: string,
  @body action: RoundTripModel,
  @header contentType: "text/plain",
  @path p2: string,
): RoundTripModel;

@route("/noContentType")
@doc("Return hi again")
@get
op noContentType(
  @header p1: string,
  @body action: RoundTripModel,
  @path p2: string,
): RoundTripModel;

op noContentTypeOverride(info: Wrapper): RoundTripModel;

@@override(noContentType, noContentTypeOverride);

@route("/demoHi")
@doc("Return hi in demo2")
@get
@convenientAPI(true, "csharp")
@TypeSpec.HttpClient.experimental(#{
  emitterScope: "@typespec/http-client-csharp",
  diagnosticId: "SAMPLE0001",
})
op helloDemo2(): Thing;

@route("/literal")
@doc("Create with literal value")
@post
@convenientAPI(true, "csharp")
op createLiteral(@body body: Thing): Thing;

@route("/helloLiteral")
@doc("Send literal parameters")
@get
@convenientAPI(true, "csharp")
op helloLiteral(@header p1: "test", @path p2: 123, @query p3: true): Thing;

@route("/top")
@doc("top level method")
@get
@convenientAPI(true, "csharp")
op topAction(@path action: utcDateTime): Thing;

@route("/top2")
@doc("top level method2")
@get
@convenientAPI(false, "csharp")
op topAction2(): Thing;

@route("/patch")
@doc("top level patch")
@patch
@convenientAPI(true, "csharp")
op patchAction(@body body: Thing): Thing;

@route("/anonymousBody")
@doc("body parameter without body decorator")
@post
@convenientAPI(true, "csharp")
op anonymousBody(
  ...Thing,
  @query requiredQueryParam: "someRequiredLiteralQueryParam",
  @header requiredHeader: "someRequiredLiteralHeader",
): Thing;

@route("/friendlyName")
@doc("Model can have its friendly name")
@post
@convenientAPI(true, "csharp")
op friendlyModel(...NotFriend): NotFriend;

op addTimeHeader(@header("Repeatability-First-Sent") repeatabilityFirstSent?: utcDateTime): void;

@route("/projectedName")
@doc("Model can have its projected name")
@post
@convenientAPI(true, "csharp")
op projectedNameModel(...ModelWithClientName): ModelWithClientName;

@route("/returnsAnonymousModel")
@doc("return anonymous model")
@post
@convenientAPI(true, "csharp")
op returnsAnonymousModel(): {
  @body body: {};
};

@get
@route("/unknown-value")
@doc("get extensible enum")
op getUnknownValue(): DaysOfWeekExtensibleEnum;

@doc("When set protocol false and convenient true, then the protocol method should be internal")
@route("internalProtocol")
@post
@convenientAPI(true, "csharp")
@protocolAPI(false, "csharp")
op internalProtocol(@body body: Thing): Thing;

@doc("When set protocol false and convenient true, the convenient method should be generated even it has the same signature as protocol one")
@route("stillConvenient")
@get
@convenientAPI(true, "csharp")
@protocolAPI(false, "csharp")
op stillConvenient(): void;

@route("/headAsBoolean")
@doc("Check whether a resource exists: return true for success, false for 404, and throw for unexpected responses.")
@head
@responseAsBool
@convenientAPI(true, "csharp")
op headAsBoolean(@path id: string): void;

@route("/WithApiVersion")
@doc("Return hi again")
@get
@convenientAPI(true, "csharp")
op WithApiVersion(@header p1: string, @query apiVersion: string): void;

@route("/link")
@doc("List things with nextlink")
@convenientAPI(true, "csharp")
@list
op ListWithNextLink(): {
  @pageItems
  things: Thing[];

  @nextLink next?: url;
};

@route("/linkString")
@doc("List things with nextlink")
@convenientAPI(true, "csharp")
@list
op ListWithStringNextLink(): {
  @pageItems
  things: Thing[];

  @nextLink next?: string;
};

@route("/continuation")
@doc("List things with continuation token")
@convenientAPI(true, "csharp")
@list
op ListWithContinuationToken(@query @continuationToken token?: string): {
  @pageItems
  things: Thing[];

  @continuationToken nextToken?: string;
};

@route("/continuation/header")
@doc("List things with continuation token header response")
@convenientAPI(true, "csharp")
@list
op ListWithContinuationTokenHeaderResponse(@query @continuationToken token?: string): {
  @pageItems
  things: Thing[];

  @header @continuationToken nextToken?: string;
};

model Page<T> {
  @pageItems items: T[];
}

@route("list/paging")
@doc("List things with paging")
@convenientAPI(true, "csharp")
@list
op ListWithPaging(): Page<Thing>;

@doc("A page of things whose model is public, so model proxies registered for it apply to paging.")
@access(Access.public)
model ThingPage {
  @pageItems
  things: Thing[];

  @nextLink next?: url;
}

@route("/link/public")
@doc("List things with nextlink using a public page model")
@convenientAPI(true, "csharp")
@list
op ListWithPublicPageModel(): ThingPage;

@route("embeddedParameters")
@doc("An operation with embedded parameters within the body")
@post
op EmbeddedParameters(@bodyRoot body: ModelWithEmbeddedNonBodyParameters): void;

@route("dynamicModel")
@doc("An operation with a dynamic model")
@post
@TypeSpec.HttpClient.experimental(#{
  emitterScope: "@typespec/http-client-csharp",
  diagnosticId: "SAMPLE0002",
  dependsOn: #["SCME0001"],
})
op DynamicModelOperation(@body body: DynamicModel): void;

@route("xmlAdvanced")
@doc("Get an advanced XML model with various property types")
@get
op GetXmlAdvancedModel(): {
  @header contentType: "application/xml";
  @body body: XmlAdvancedModel;
};

@route("xmlAdvanced")
@doc("Update an advanced XML model with various property types")
@put
op UpdateXmlAdvancedModel(@body body: XmlAdvancedModel, @header contentType: "application/xml"): {
  @header contentType: "application/xml";
  @body body: XmlAdvancedModel;
};

@doc("Base animal with discriminator")
@discriminator("kind")
model Animal {
  @doc("The kind of animal")
  kind: string;

  @doc("Name of the animal")
  name: string;
}

alias PetContent = {
  @doc("Whether the pet is trained")
  trained: boolean;
};

@doc("Pet is a discriminated animal")
model Pet extends Animal {
  kind: "pet";
  ...PetContent;
}

alias DogContent = {
  @doc("The breed of the dog")
  breed: string;
};

@doc("Dog is a specific type of pet with hierarchy building")
@Legacy.hierarchyBuilding(Pet)
model Dog extends Animal {
  kind: "dog";
  ...PetContent;
  ...DogContent;
}

@route("/animals")
interface AnimalOperations {
  @doc("Update a pet as an animal")
  @put
  @route("/pet/as-animal")
  updatePetAsAnimal(@body animal: Animal): Animal;

  @doc("Update a dog as an animal")
  @put
  @route("/dog/as-animal")
  updateDogAsAnimal(@body animal: Animal): Animal;
}

@route("/pets")
interface PetOperations {
  @doc("Update a pet as a pet")
  @put
  @route("/pet/as-pet")
  updatePetAsPet(@body pet: Pet): Pet;

  @doc("Update a dog as a pet")
  @put
  @route("/dog/as-pet")
  updateDogAsPet(@body pet: Pet): Pet;
}

@route("/dogs")
interface DogOperations {
  @doc("Update a dog as a dog")
  @put
  @route("/dog/as-dog")
  updateDogAsDog(@body dog: Dog): Dog;
}

@doc("Base plant with discriminator")
@discriminator("species")
model Plant {
  @doc("The species of plant")
  species: string;

  @doc("The unique identifier of the plant")
  id: string;

  @doc("The height of the plant in centimeters")
  height: int32;
}

@doc("Tree is a specific type of plant")
model Tree extends Plant {
  species: "tree";

  @doc("The age of the tree in years")
  age: int32;

  nullableText?: string | null;
  nullableLabels?: Record<string> | null;
}

@route("/plants")
interface PlantOperations {
  @doc("Get a tree as a plant")
  @get
  @route("/tree/as-plant")
  getTree(): {
    @header contentType: "application/xml";
    @body body: Tree;
  };

  @doc("Get a tree as a plant")
  @get
  @route("/tree/as-plant/json")
  getTreeAsJson(): {
    @header contentType: "application/json";
    @body body: Tree;
  };

  @doc("Update a tree as a plant")
  @put
  @route("/tree/as-plant")
  updateTree(@body tree: Tree, @header contentType: "application/xml"): {
    @header contentType: "application/xml";
    @body body: Tree;
  };

  @doc("Update a tree as a plant")
  @put
  @route("/tree/as-plant/json")
  updateTreeAsJson(@body tree: Tree, @header contentType: "application/json"): {
    @header contentType: "application/json";
    @body body: Tree;
  };
}

model MetricsClientParams {
  metricsNamespace: string;
}

@clientInitialization({
  initializedBy: InitializedBy.individually | InitializedBy.parent,
  parameters: MetricsClientParams,
})
interface Metrics {
  @doc("Get Widget metrics for given day of week")
  @get
  @route("/metrics/{metricsNamespace}/widgets/daysOfWeek")
  getWidgetMetrics(@path metricsNamespace: string, @path day: DaysOfWeekExtensibleEnum): {
    numSold: int32;
    averagePrice: float32;
  };
}

// E2E example demonstrating @paramAlias with @clientInitialization.
// The client parameter "notebook" is aliased to the operation's "notebookName" path parameter,
// allowing a different parameter name in client initialization while mapping to the original
// operation parameter name on the wire.
model NotebookClientParams {
  @paramAlias("notebookName")
  notebook: string;
}

@clientInitialization({
  initializedBy: InitializedBy.individually | InitializedBy.parent,
  parameters: NotebookClientParams,
})
interface Notebooks {
  @doc("Get a notebook by name")
  @get
  @route("/notebooks/{notebookName}")
  getNotebook(@path notebookName: string): {
    name: string;
    content: string;
  };
}

model Cat {
  id: HttpPart<string>;
  boolPart: HttpPart<boolean>;
  int32Part: HttpPart<int32>;
  int64Part: HttpPart<int64>;
  float32Part: HttpPart<float32>;
  float64Part: HttpPart<float64>;
  decimalPart: HttpPart<decimal128>;
  int8Part: HttpPart<int8>;
  uint8Part: HttpPart<uint8>;
  dictionaryPart: HttpPart<Record<string>>;
  dictionaryModelPart: HttpPart<Record<Thing>>;
  listPart: HttpPart<string[]>;
  listModelPart: HttpPart<Thing[]>;
  multipleListPart: HttpPart<string>[];
  profileImage: HttpPart<File>;
  extensibleEnumPart: HttpPart<StringExtensibleEnum>;
  fixedEnumPart: HttpPart<StringFixedEnum>;
  intExtensibleEnumPart: HttpPart<IntExtensibleEnum>;
  intFixedEnumPart: HttpPart<IntFixedEnum>;
}

@post
@route("/cats")
op uploadCat(
  @header contentType: "multipart/form-data",
  @multipartBody body: Cat,
): NoContentResponse;

model StreamingItem {
  message: string;
}

@events
union SampleEvents {
  @Events.contentType("application/json")
  item: StreamingItem,

  @Events.contentType("text/plain")
  @terminalEvent
  "[DONE]",
}

@post
@route("/streaming/jsonl/send")
op sendJsonLines(stream: JsonlStream<StreamingItem>): NoContentResponse;

@get
@route("/streaming/jsonl/receive")
op receiveJsonLines(): JsonlStream<StreamingItem>;

@get
@route("/streaming/sse/receive")
op receiveSse(): SSEStream<SampleEvents>;

model ResponseStreamEvent {
  sequenceNumber: int32;
}

model ResponseStreamCreated extends ResponseStreamEvent {
  id: string;
}

model ResponseStreamTextDelta extends ResponseStreamEvent {
  delta: string;
}

@events
union ResponseStreamEvents extends ResponseStreamEvent {
  @Events.contentType("application/json")
  `response.created`: ResponseStreamCreated,

  @Events.contentType("application/json")
  `response.output_text.delta`: ResponseStreamTextDelta,
}

@get
@route("/streaming/sse/receive-response-events")
op receiveResponseEvents(): SSEStream<ResponseStreamEvents>;

@route("/experimental/jsonl")
@get
op receiveExperimentalJsonLines(): JsonlStream<PreviewDetails>;

@route("/acronyms/{targetDbName}")
@doc("Send acronym-named path, query, and header parameters.")
@get
@convenientAPI(true, "csharp")
op getAcronymParameters(
  @path targetDbName: string,
  @query sourceIpAddress?: string,
  @header("X-Guest-OS-Type") guestOsType?: string,
): void;

@route("/acronyms/addresses")
@doc("Send parameters with leading IP version acronyms.")
@post
@convenientAPI(true, "csharp")
op setAcronymAddresses(@query ipV4Address: string, @query ipV6Address?: string): void;

model UnionPet {
  name: string;
}

model UnionCat extends UnionPet {
  meow: boolean;
}

model UnionDog extends UnionPet {
  bark: boolean;
}

@discriminated
union UnionPets extends UnionPet {
  cat: UnionCat,
  dog: UnionDog,
}

@discriminated(#{ discriminatorPropertyName: "type", envelopePropertyName: "data" })
union AlternateUnionPets extends UnionPet {
  feline: UnionCat,
  canine: UnionDog,
}

model UnionPetContainer {
  pet: UnionPets;
  nullablePet: UnionPets | null;
  pets?: UnionPets[];
  lookup?: Record<UnionPets>;
  alternatePet?: AlternateUnionPets;
}

model RawUnionPetContainer {
  pet: UnionPets;
  nullablePet?: UnionPets | null;
  pets?: UnionPets[];
  lookup?: Record<UnionPets>;
  rawPets?: UnionPets[];
  rawLookup?: Record<UnionPets>;
}

model CollisionPetsUnion {
  name: string;
}

model NestedMammal extends CollisionPetsUnion {}

@TypeSpec.HttpClient.experimental(#{ diagnosticId: "UNION001" })
model ExperimentalUnionCat extends NestedMammal {
  meow: boolean;
}

@discriminated
union CollisionPets extends CollisionPetsUnion {
  mammal: NestedMammal,
}

@discriminated
union NestedPets extends NestedMammal {
  cat: ExperimentalUnionCat,
}

namespace NestedUnions {
  @discriminated
  union CollisionPets extends NestedMammal {
    cat: ExperimentalUnionCat,
  }
}

model XmlUnionPet {
  name: string;
}

model XmlUnionCat extends XmlUnionPet {
  meow: boolean;
}

@discriminated
union XmlUnionPets extends XmlUnionPet {
  cat: XmlUnionCat,
}

model MappedUnionPet {}

model MappedUnionCat extends MappedUnionPet {
  name: string;
}

@alternateType(
  {
    identity: "System.Text.Json.JsonElement",
  },
  "csharp"
)
@discriminated
union MappedUnionPets extends MappedUnionPet {
  cat: MappedUnionCat,
}

@alternateType(
  {
    identity: "System.Object",
  },
  "csharp"
)
model ExternalUnionBase {}

model ExternalUnionCat extends ExternalUnionBase {
  name: string;
}

@discriminated
union ExternalBasePets extends ExternalUnionBase {
  cat: ExternalUnionCat,
}

model DirectUnionPet {
  name: string;
  deserializeDirectPetsUnion?: string;
  serializeDirectPetsUnion?: string;
}

model DirectUnionCat extends DirectUnionPet {
  meow: boolean;
}

@discriminated
union DirectPets extends DirectUnionPet {
  cat: DirectUnionCat,
}

model DirectUnionPetContainer {
  pet: DirectUnionPet;
}

@dynamicModel("csharp")
model DynamicUnionPetContainer {
  pets?: (UnionPets | null)[];
  lookup?: Record<UnionPets | null>;
  nested?: (UnionPets | null)[][];
  nestedLookup?: Record<UnionPets | null>[];
}

model DescendantUnionPet {
  name: string;
}

model DescendantUnionCat extends DescendantUnionPet {
  deserializeDescendantPetsUnion?: string;
  serializeDescendantPetsUnion?: string;
}

@discriminated
union DescendantPets extends DescendantUnionPet {
  cat: DescendantUnionCat,
}

model IntermediateUnionPet {}

@alternateType(
  {
    identity: "System.Object",
  },
  "csharp"
)
model IntermediateUnionMammal extends IntermediateUnionPet {}

model IntermediateUnionCat extends IntermediateUnionMammal {
  name: string;
}

@discriminated
union IntermediatePets extends IntermediateUnionPet {
  cat: IntermediateUnionCat,
}

model ExternalVariantBase {}

@alternateType(
  {
    identity: "System.Text.Json.JsonElement",
  },
  "csharp"
)
model ExternalVariantCat extends ExternalVariantBase {
  name: string;
}

@discriminated
union ExternalVariantPets extends ExternalVariantBase {
  cat: ExternalVariantCat,
}

@route("/union-extends")
interface UnionExtends {
  @post
  echo(@body pet: UnionPets): UnionPets;

  @route("/xml-response")
  @post
  readXmlUnion(@body pet: XmlUnionPets, @header contentType: "application/xml"): {
    @header contentType: "application/xml";
    @body pet: XmlUnionPets;
  };

  @route("/container")
  @post
  echoContainer(@body container: UnionPetContainer): UnionPetContainer;

  @route("/raw-container")
  @post
  echoRawContainer(@body container: RawUnionPetContainer): RawUnionPetContainer;

  @route("/nested-outer")
  @post
  echoNestedOuter(@body pet: CollisionPets): CollisionPets;

  @route("/nested-inner")
  @post
  echoNestedInner(@body pet: NestedPets): NestedPets;

  @route("/nested-same-name")
  @post
  echoNestedSameName(@body pet: NestedUnions.CollisionPets): NestedUnions.CollisionPets;

  @route("/xml-pets/json")
  @post
  echoXmlPets(@body pet: XmlUnionPets): XmlUnionPets;

  @route("/xml-pets/xml")
  @post
  echoXmlBase(@body pet: XmlUnionPet, @header contentType: "application/xml"): {
    @header contentType: "application/xml";
    @body pet: XmlUnionPet;
  };

  @route("/mapped-union")
  @post
  echoMappedUnion(@body pet: MappedUnionPets): MappedUnionPets;

  @route("/mapped-base")
  @post
  echoMappedBase(@body pet: ExternalBasePets): ExternalBasePets;

  @route("/mapped-variant")
  @post
  echoMappedVariant(@body pet: ExternalVariantPets): ExternalVariantPets;

  @route("/direct-base")
  @post
  echoDirectBase(@body pet: DirectUnionPet): DirectUnionPet;

  @route("/direct-union")
  @post
  echoDirectUnion(@body pet: DirectPets): DirectPets;

  @route("/direct-container")
  @post
  echoDirectContainer(@body container: DirectUnionPetContainer): DirectUnionPetContainer;

  @route("/dynamic-container")
  @post
  echoDynamicContainer(@body container: DynamicUnionPetContainer): DynamicUnionPetContainer;

  @route("/descendant-members")
  @post
  echoDescendantMembers(@body pet: DescendantPets): DescendantPets;

  @route("/mapped-intermediate")
  @post
  echoMappedIntermediate(@body pet: IntermediatePets): IntermediatePets;

  @route("/serialize-class-name")
  @post
  echoSerializeClassName(@body pet: SerializeClassNames.Pets): SerializeClassNames.Pets;

  @route("/deserialize-class-name")
  @post
  echoDeserializeClassName(@body pet: DeserializeClassNames.Pets): DeserializeClassNames.Pets;

  @route("/custom-base")
  @post
  echoCustomBase(@body pet: CustomUnionPets): CustomUnionPets;

  @route("/custom-container")
  @post
  echoCustomContainer(@body pet: CustomUnionPet): CustomUnionPet;

  @route("/custom-intermediate")
  @post
  echoCustomIntermediate(@body pet: CustomIntermediatePets): CustomIntermediatePets;

  @route("/rebased-variants")
  @post
  echoRebasedVariants(@body pet: RebasedPets): RebasedPets;

  @route("/rebased-base")
  @post
  echoRebasedBase(@body pet: RebasedBase.Pets): RebasedBase.Pets;

  @route("/rebased-derived")
  @post
  echoRebasedDerived(@body pet: RebasedDerived.Pets): RebasedDerived.Pets;

  @route("/descendant-deserializer")
  @post
  echoDescendantDeserializer(@body pet: DescendantDeserializer.Pets): DescendantDeserializer.Pets;

  @route("/jsonl/send")
  @post
  sendPets(stream: JsonlStream<UnionPets>): NoContentResponse;

  @route("/jsonl/bytes")
  @post
  sendBytes(stream: JsonlStream<bytes>): NoContentResponse;

  @route("/jsonl/receive")
  @get
  receivePets(): JsonlStream<UnionPets>;

  @route("/pets")
  @post
  echoPets(@body pets: UnionPets[]): UnionPets[];

  @route("/lookup")
  @post
  echoLookup(@body pets: Record<UnionPets>): Record<UnionPets>;

  @route("/cat")
  @get
  getCat(): UnionCat;
}

model SerializePetsUnion {
  name: string;
}

model SerializeNamedCat extends SerializePetsUnion {}

namespace SerializeClassNames {
  @discriminated
  union Pets extends SerializePetsUnion {
    cat: SerializeNamedCat,
  }
}

model DeserializePetsUnion {
  name: string;
}

model DeserializeNamedCat extends DeserializePetsUnion {}

namespace DeserializeClassNames {
  @discriminated
  union Pets extends DeserializePetsUnion {
    cat: DeserializeNamedCat,
  }
}

model CustomUnionPet {
  name?: string;
  children?: CustomUnionPets[];
}

model CustomUnionCat extends CustomUnionPet {
  meow: boolean;
}

@discriminated
union CustomUnionPets extends CustomUnionPet {
  cat: CustomUnionCat,
}

model CustomIntermediatePet {}

model CustomIntermediateMammal extends CustomIntermediatePet {}

model CustomIntermediateCat extends CustomIntermediateMammal {
  meow: boolean;
}

@discriminated
union CustomIntermediatePets extends CustomIntermediatePet {
  cat: CustomIntermediateCat,
}

model RebasedUnionPet {
  name: string;
}

model RebasedUnionA extends RebasedUnionPet {}

model RebasedUnionB extends RebasedUnionPet {}

model RebasedUnionALeaf extends RebasedUnionA {}

model RebasedUnionBLeaf extends RebasedUnionB {}

@discriminated
union RebasedPets extends RebasedUnionPet {
  a: RebasedUnionA,
  b: RebasedUnionB,
}

namespace RebasedBase {
  @discriminated
  union Pets extends RebasedUnionA {
    a: RebasedUnionALeaf,
  }
}

namespace RebasedDerived {
  @discriminated
  union Pets extends RebasedUnionB {
    b: RebasedUnionBLeaf,
  }
}

model DeserializerPet {
  name: string;
}

model PetsUnion extends DeserializerPet {}

namespace DescendantDeserializer {
  @discriminated
  union Pets extends DeserializerPet {
    pet: PetsUnion,
  }
}

model ConstructorBase {
  value: string;
  mode: "fixed";
  items: string[];
}

model ConstructorOverride extends ConstructorBase {
  @visibility(Lifecycle.Create)
  value: string;
}

interface ConstructorRequirements {
  @route("/constructor-override")
  @put
  send(@body body: ConstructorOverride): void;

  @route("/constructor-read-only-override")
  @put
  sendReadOnly(@body body: ConstructorReadOnlyOverride): void;

  @route("/constructor-read-only-leaf")
  @put
  sendReadOnlyLeaf(@body body: ConstructorReadOnlyLeaf): void;

  @route("/constructor-xml-override")
  @put
  sendXml(@body body: XmlConstructorOverride, @header contentType: "application/xml"): void;

  @route("/constructor-inherited-leaf")
  @put
  sendInheritedLeaf(@body body: ConstructorInheritedLeaf): void;

  @route("/constructor-renamed-override")
  @put
  sendRenamed(@body body: RenamedConstructorOverride): void;

  @route("/constructor-renamed-leaf")
  @put
  sendRenamedLeaf(@body body: RenamedConstructorLeaf): void;

  @route("/constructor-writable-leaf")
  @put
  sendWritableLeaf(@body body: ConstructorWritableLeaf): void;

  @route("/constructor-returned-name")
  @put
  sendReturnedName(@body body: RenamedConstructorReturnedName): void;

  @route("/constructor-required-renamed")
  @put
  sendRequiredRenamed(@body body: RequiredRenamedConstructorOverride): void;

  @route("/constructor-read-only-collections")
  @put
  sendReadOnlyCollections(@body body: ConstructorReadOnlyCollectionOverride): void;

  @route("/constructor-required-collections")
  @put
  sendRequiredCollections(@body body: ConstructorRequiredCollectionOverride): void;

  @route("/constructor-renamed-literal")
  @post
  sendRenamedLiteral(
    @body body: RenamedLiteralConstructorOverride,
  ): RenamedLiteralConstructorOverride;

  @route("/constructor-client-name-collision")
  @post
  sendClientNameCollision(
    @body body: ConstructorClientNameCollisionLeaf,
  ): ConstructorClientNameCollisionLeaf;
}

model ConstructorReadOnlyBase {
  @visibility(Lifecycle.Read)
  value: string;
}

model ConstructorReadOnlyOverride extends ConstructorReadOnlyBase {
  @visibility(Lifecycle.Create)
  value: string;
}

model ConstructorReadOnlyLeaf extends ConstructorReadOnlyOverride {
  @visibility(Lifecycle.Create)
  value: string;
}

model XmlConstructorBase {
  value: string;
  title: string;
}

model XmlConstructorMiddle extends XmlConstructorBase {
  note?: string;
}

model XmlConstructorOverride extends XmlConstructorMiddle {
  @visibility(Lifecycle.Create)
  value: string;
}

model ConstructorInheritedLeaf extends ConstructorOverride {}

model RenamedConstructorBase {
  value: string;
  title: string;
}

model RenamedConstructorOverride extends RenamedConstructorBase {
  @clientName("renamedValue", "csharp")
  @visibility(Lifecycle.Create)
  value: string;
}

model RenamedConstructorLeaf extends RenamedConstructorOverride {}

model ConstructorWritableBase {
  value: string;
}

model ConstructorReadOnlyMiddle extends ConstructorWritableBase {
  @visibility(Lifecycle.Read)
  value: string;
}

model ConstructorWritableLeaf extends ConstructorReadOnlyMiddle {
  @visibility(Lifecycle.Create)
  value: string;
}

model RenamedConstructorReturnedName extends RenamedConstructorOverride {
  @clientName("value", "csharp")
  @visibility(Lifecycle.Create)
  value: string;
}

model RequiredRenamedConstructorOverride extends RenamedConstructorOverride {
  @clientName("requiredValue", "csharp")
  value: string;
}

model ConstructorReadOnlyCollectionBase {
  @visibility(Lifecycle.Read)
  items: string[];

  @visibility(Lifecycle.Read)
  values: Record<string>;
}

model ConstructorReadOnlyCollectionOverride extends ConstructorReadOnlyCollectionBase {
  @clientName("renamedItems", "csharp")
  @visibility(Lifecycle.Create)
  items: string[];

  @clientName("renamedValues", "csharp")
  @visibility(Lifecycle.Create)
  values: Record<string>;
}

model ConstructorRequiredCollectionOverride extends ConstructorReadOnlyCollectionOverride {
  @clientName("requiredItems", "csharp")
  items: string[];

  @clientName("requiredValues", "csharp")
  values: Record<string>;
}

model LiteralConstructorBase {
  value: string;
}

model RenamedLiteralConstructorOverride extends LiteralConstructorBase {
  @clientName("renamedValue", "csharp")
  value: "fixed";
}

model ConstructorClientNameCollisionBase {
  @clientName("value", "csharp")
  original: string;
}

model ConstructorClientNameCollision extends ConstructorClientNameCollisionBase {
  @clientName("value", "csharp")
  other: string;
}

model ConstructorClientNameCollisionLeaf extends ConstructorClientNameCollision {}
