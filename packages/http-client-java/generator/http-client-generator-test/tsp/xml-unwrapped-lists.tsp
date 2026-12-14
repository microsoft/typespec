import "@typespec/http";
import "@typespec/xml";

using TypeSpec.Http;

@service
namespace TspTest.XmlUnwrappedLists;

model WithRequired {
  id: string;

  @TypeSpec.Xml.name("Item")
  @TypeSpec.Xml.unwrapped
  items?: string[];
}

model WithoutRequired {
  @TypeSpec.Xml.name("Item")
  @TypeSpec.Xml.unwrapped
  items?: string[];
}

@get
@route("/xml-unwrapped/with-required")
op getWithRequired(): {
  @header contentType: "application/xml";
  @body body: WithRequired;
};

@get
@route("/xml-unwrapped/without-required")
op getWithoutRequired(): {
  @header contentType: "application/xml";
  @body body: WithoutRequired;
};
