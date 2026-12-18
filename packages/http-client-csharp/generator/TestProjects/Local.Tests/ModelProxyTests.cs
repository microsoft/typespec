// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Buffers;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using NUnit.Framework;
using SampleTypeSpec;

#pragma warning disable SCME0007 // Model proxies are evaluation-only.

namespace TestProjects.Local.Tests
{
    public class ModelProxyTests
    {
        [Test]
        public void NestedModelReadsUseRegisteredProxy()
        {
            var proxy = new ThingProxy();
            var options = CreateOptions(proxy);

            var page = ReadPage("""{"items":[{"name":"first"},{"name":"second"}]}""", options);
            var roundTrip = ModelReaderWriter.Read<RoundTripModel>(
                BinaryData.FromString("""{"requiredModel":{"name":"nested"}}"""), options, SampleTypeSpecContext.Default);

            Assert.AreEqual(new[] { "proxy:first", "proxy:second" }, page.Items.Select(item => item.Rename));
            Assert.AreEqual("proxy:nested", roundTrip?.RequiredModel.Rename);
            Assert.AreEqual(3, proxy.ReadCount);
        }

        // A proxy that implements only the JSON members reads and writes nested models through the generated serialization:
        // its BinaryData read defaults to the JSON reader.
        [Test]
        public void NestedModelsUseJsonOnlyProxy()
        {
            var proxy = new JsonOnlyThingProxy();
            var options = CreateOptions(proxy);

            var roundTrip = ModelReaderWriter.Read<RoundTripModel>(
                BinaryData.FromString("""{"requiredModel":{"name":"nested"}}"""), options, SampleTypeSpecContext.Default);
            var written = ModelReaderWriter.Write(new PageThing([CreateThing("item")]), options, SampleTypeSpecContext.Default);

            Assert.AreEqual("json:nested", roundTrip?.RequiredModel.Rename);
            using var document = JsonDocument.Parse(written);
            Assert.AreEqual("item", document.RootElement.GetProperty("items")[0].GetProperty("json").GetString());
        }

        [Test]
        public void NestedModelWritesUseRegisteredProxy()
        {
            var proxy = new ThingProxy();
            var page = new PageThing([CreateThing("first"), CreateThing("second")]);

            var result = ModelReaderWriter.Write(page, CreateOptions(proxy), SampleTypeSpecContext.Default);

            using var document = JsonDocument.Parse(result);
            var items = document.RootElement.GetProperty("items").EnumerateArray().ToArray();
            Assert.AreEqual(new[] { "first", "second" }, items.Select(item => item.GetProperty("proxied").GetString()));
            Assert.AreEqual(2, proxy.WriteCount);
        }

        [Test]
        public void NestedDynamicModelReadsUseRegisteredProxy()
        {
            var proxy = new AnotherDynamicModelProxy();

            var model = ModelReaderWriter.Read<DynamicModel>(
                BinaryData.FromString("""{"name":"root","foo":{"bar":"single"},"listFoo":[{"bar":"item"}],"dictionaryFoo":{"key":{"bar":"value"}}}"""),
                CreateOptions(proxy),
                SampleTypeSpecContext.Default);

            Assert.AreEqual("proxy:single", model?.Foo.Bar);
            Assert.AreEqual("proxy:item", model?.ListFoo.Single().Bar);
            Assert.AreEqual("proxy:value", model?.DictionaryFoo["key"].Bar);
            Assert.AreEqual(3, proxy.ReadCount);
        }

        [Test]
        public void NestedDynamicModelWritesUseRegisteredProxy()
        {
            var proxy = new AnotherDynamicModelProxy();
            var model = new DynamicModel(
                "root",
                [1],
                new Dictionary<string, int>(),
                new Dictionary<string, int>(),
                new AnotherDynamicModel("single"),
                [new AnotherDynamicModel("item")],
                [],
                new Dictionary<string, AnotherDynamicModel> { ["key"] = new AnotherDynamicModel("value") },
                new Dictionary<string, IDictionary<string, AnotherDynamicModel>>(),
                new Dictionary<string, IList<AnotherDynamicModel>>(),
                []);

            var result = ModelReaderWriter.Write(model, CreateOptions(proxy), SampleTypeSpecContext.Default);

            using var document = JsonDocument.Parse(result);
            var root = document.RootElement;
            Assert.AreEqual("single", root.GetProperty("foo").GetProperty("proxied").GetString());
            Assert.AreEqual("item", root.GetProperty("listFoo")[0].GetProperty("proxied").GetString());
            Assert.AreEqual("value", root.GetProperty("dictionaryFoo").GetProperty("key").GetProperty("proxied").GetString());
            Assert.AreEqual(3, proxy.WriteCount);
        }

        [Test]
        public void DecliningProxyFallsBackToModelSerialization()
        {
            var proxy = new ThingProxy(canHandle: false);
            var options = CreateOptions(proxy);

            var page = ReadPage("""{"items":[{"name":"first"}]}""", options);
            var result = ModelReaderWriter.Write(new PageThing([CreateThing("second")]), options, SampleTypeSpecContext.Default);

            Assert.AreEqual("first", page.Items.Single().Rename);
            using var document = JsonDocument.Parse(result);
            var item = document.RootElement.GetProperty("items")[0];
            Assert.AreEqual("second", item.GetProperty("name").GetString());
            Assert.IsFalse(item.TryGetProperty("proxied", out _));
            Assert.AreEqual(0, proxy.ReadCount);
            Assert.AreEqual(0, proxy.WriteCount);
        }

        [Test]
        public void NestedXmlModelReadsUseRegisteredProxy()
        {
            var nestedProxy = new XmlNestedModelProxy();
            var itemProxy = new XmlItemProxy();
            var options = new ModelReaderWriterOptions("W");
            options.AddProxy(nestedProxy);
            options.AddProxy(itemProxy);

            var model = ModelReaderWriter.Read<XmlAdvancedModel>(
                BinaryData.FromString("""<XmlAdvancedModel><name>root</name><ItemCollection><Item itemId="1"><itemName>first</itemName><itemValue>1</itemValue></Item></ItemCollection><nestedModel nestedId="7"><value>nested</value></nestedModel></XmlAdvancedModel>"""),
                options,
                SampleTypeSpecContext.Default);

            Assert.AreEqual("proxy:nested", model?.NestedModel.Value);
            Assert.AreEqual(7, model?.NestedModel.NestedId);
            Assert.AreEqual("proxy:first", model?.Items.Single().ItemName);
            Assert.AreEqual(1, nestedProxy.ReadCount);
            Assert.AreEqual(1, itemProxy.ReadCount);
        }

        // Clients copy the proxies configured on their options into the options they use for every operation.
        [Test]
        public void ClientResponsesUseClientOptionsProxies()
        {
            var proxy = new ThingProxy();
            var handler = new StubHandler(("""{"name":"hi"}""", "application/json"));

            var result = CreateClient(handler, proxy).SayHi("head", "query");

            Assert.AreEqual("proxy:hi", result.Value.Rename);
            Assert.AreEqual(1, proxy.ReadCount);
        }

        [Test]
        public void ClientRequestBodiesUseClientOptionsProxies()
        {
            var proxy = new ThingProxy();
            var handler = new StubHandler(("""{"requiredModel":{"name":"response"}}""", "application/json"));
            var action = new RoundTripModel(
                "value",
                1,
                [],
                new Dictionary<string, StringExtensibleEnum>(),
                CreateThing("request"),
                BinaryData.FromString("1"),
                new Dictionary<string, BinaryData>(),
                new ModelWithRequiredNullableProperties(null, null, null),
                BinaryData.FromBytes([1]));

            var result = CreateClient(handler, proxy).HelloAgain("p2", "p1", action);

            using var request = JsonDocument.Parse(handler.RequestBodies.Single());
            Assert.AreEqual("request", request.RootElement.GetProperty("requiredModel").GetProperty("proxied").GetString());
            Assert.AreEqual("proxy:response", result.Value.RequiredModel.Rename);
            Assert.AreEqual(1, proxy.WriteCount);
            Assert.AreEqual(1, proxy.ReadCount);
        }

        [Test]
        public void ClientPagesUseClientOptionsProxies()
        {
            var proxy = new ThingProxy();
            var handler = new StubHandler(
                ("""{"things":[{"name":"first"}],"next":"https://example.com/link?page=2"}""", "application/json"),
                ("""{"things":[{"name":"second"}]}""", "application/json"));

            var items = CreateClient(handler, proxy).GetWithNextLink().ToArray();

            Assert.AreEqual(new[] { "proxy:first", "proxy:second" }, items.Select(item => item.Rename));
            Assert.AreEqual(2, handler.RequestBodies.Count);
        }

        // A proxy registered for a public page model also drives paging. The service here returns the next link under
        // another name and the proxy maps it, so reading the next link without the proxy would stop after the first page.
        [Test]
        public void PageModelProxyDrivesNextLink()
        {
            var proxy = new ThingPageProxy();
            var handler = new StubHandler(
                ("""{"things":[{"name":"first"}],"nextPage":"https://example.com/link/public?page=2"}""", "application/json"),
                ("""{"things":[{"name":"second"}]}""", "application/json"));

            var items = CreateClient(handler, proxy).GetWithPublicPageModel().ToArray();

            Assert.AreEqual(new[] { "first", "second" }, items.Select(item => item.Rename));
            Assert.AreEqual(2, handler.RequestBodies.Count);
        }

        // Continuation token paging reads the token from each page with the client's options too.
        [Test]
        public void ClientContinuationTokenPagesUseClientOptionsProxies()
        {
            var proxy = new ThingProxy();
            var handler = new StubHandler(
                ("""{"things":[{"name":"first"}],"nextToken":"next"}""", "application/json"),
                ("""{"things":[{"name":"second"}]}""", "application/json"));

            var items = CreateClient(handler, proxy).GetWithContinuationToken().ToArray();

            Assert.AreEqual(new[] { "proxy:first", "proxy:second" }, items.Select(item => item.Rename));
            Assert.AreEqual(2, handler.RequestBodies.Count);
        }

        [Test]
        public void ClientRootRequestBodiesUseClientOptionsProxies()
        {
            var proxy = new ThingProxy();
            var handler = new StubHandler(("""{"name":"response"}""", "application/json"));

            var result = CreateClient(handler, proxy).CreateLiteral(CreateThing("request"));

            using var request = JsonDocument.Parse(handler.RequestBodies.Single());
            Assert.AreEqual("request", request.RootElement.GetProperty("proxied").GetString());
            Assert.AreEqual("proxy:response", result.Value.Rename);
            Assert.AreEqual(1, proxy.WriteCount);
            Assert.AreEqual(1, proxy.ReadCount);
        }

        // Spread operations build the body model from the method's parameters, then write it with the client's options.
        [Test]
        public void ClientSpreadRequestBodiesUseClientOptionsProxies()
        {
            var proxy = new ThingProxy();
            var handler = new StubHandler(("""{"name":"response"}""", "application/json"));

            CreateClient(handler, proxy).AnonymousBody(
                "request", BinaryData.FromString("\"union\""), "nullable", null, "description", [1], "docs");

            using var request = JsonDocument.Parse(handler.RequestBodies.Single());
            Assert.AreEqual("request", request.RootElement.GetProperty("proxied").GetString());
            Assert.AreEqual(1, proxy.WriteCount);
        }

        [Test]
        public void ClientXmlResponsesUseClientOptionsProxiesForNestedModels()
        {
            var nestedProxy = new XmlNestedModelProxy();
            var itemProxy = new XmlItemProxy();
            var handler = new StubHandler(
                ("""<XmlAdvancedModel><name>root</name><ItemCollection><Item itemId="1"><itemName>first</itemName><itemValue>1</itemValue></Item></ItemCollection><nestedModel nestedId="7"><value>nested</value></nestedModel></XmlAdvancedModel>""", "application/xml"));

            var result = CreateClient(handler, options =>
            {
                options.AddProxy(nestedProxy);
                options.AddProxy(itemProxy);
            }).GetXmlAdvancedModel();

            Assert.AreEqual("proxy:nested", result.Value.NestedModel.Value);
            Assert.AreEqual("proxy:first", result.Value.Items.Single().ItemName);
            Assert.AreEqual(1, nestedProxy.ReadCount);
            Assert.AreEqual(1, itemProxy.ReadCount);
        }

        [Test]
        public void ClientXmlRequestBodiesUseClientOptionsProxiesForNestedModels()
        {
            var proxy = new XmlNestedModelProxy();
            var handler = new StubHandler(("""<XmlAdvancedModel><name>response</name></XmlAdvancedModel>""", "application/xml"));
            var body = SampleTypeSpecModelFactory.XmlAdvancedModel(
                name: "root",
                id: "id",
                originalName: "original",
                xmlIdentifier: "identifier",
                content: "content",
                label: "label",
                data: BinaryData.FromString("data"),
                nestedModel: SampleTypeSpecModelFactory.XmlNestedModel("nested", 7),
                anotherModel: SampleTypeSpecModelFactory.XmlNestedModel("another", 8));

            CreateClient(handler, proxy).UpdateXmlAdvancedModel(body);

            var request = XElement.Parse(handler.RequestBodies.Single());
            Assert.AreEqual("proxied:nested", request.Element("nestedModel")?.Element("value")?.Value);
            Assert.AreEqual("7", request.Element("nestedModel")?.Attribute("nestedId")?.Value);
            Assert.AreEqual("proxied:another", request.Element(XName.Get("anotherModel", "http://www.contoso.com/anothermodel.dtd"))?.Element("value")?.Value);
            Assert.AreEqual(2, proxy.WriteCount);
        }

        // Sub-clients receive the parent's options, so their JSON and XML reads and writes use the same proxies.
        [TestCase("application/json")]
        [TestCase("application/xml")]
        public void SubClientOperationsUseClientOptionsProxies(string contentType)
        {
            var proxy = new TreeProxy();
            var isXml = contentType == "application/xml";
            var response = isXml
                ? """<Tree><species>tree</species><id>response</id><height>10</height><age>5</age></Tree>"""
                : """{"species":"tree","id":"response","height":10,"age":5}""";
            var handler = new StubHandler((response, contentType));
            var plants = CreateClient(handler, proxy).GetPlantOperationsClient();

            var result = isXml ? plants.UpdateTree(new Tree("request", 10, 5)) : plants.UpdateTreeAsJson(new Tree("request", 10, 5));

            StringAssert.Contains("proxied:request", handler.RequestBodies.Single());
            Assert.AreEqual("proxy:response", result.Value.Id);
            Assert.AreEqual(isXml ? "X" : "J", proxy.LastWriteFormat);
            Assert.AreEqual(isXml ? "X" : "J", proxy.LastReadFormat);
            Assert.AreEqual(1, proxy.WriteCount);
            Assert.AreEqual(1, proxy.ReadCount);
        }

        // Clients read and write models that also support JSON with the XML copy of their options when the payload is XML.
        // Proxies registered for other types don't change those operations: they match a client without proxies.
        [Test]
        public void UnrelatedProxiesDoNotChangeXmlOperations()
        {
            const string response = """<Tree><species>tree</species><id>response</id><height>10</height><age>5</age></Tree>""";
            var proxy = new ThingProxy();
            var withProxy = new StubHandler((response, "application/xml"));
            var withoutProxy = new StubHandler((response, "application/xml"));

            var proxied = CreateClient(withProxy, proxy).GetPlantOperationsClient().UpdateTree(new Tree("request", 10, 5));
            var plain = CreateClient(withoutProxy, _ => { }).GetPlantOperationsClient().UpdateTree(new Tree("request", 10, 5));

            Assert.AreEqual(withoutProxy.RequestBodies.Single(), withProxy.RequestBodies.Single());
            Assert.AreEqual("response", proxied.Value.Id);
            Assert.AreEqual(plain.Value.Id, proxied.Value.Id);
            Assert.AreEqual(0, proxy.ReadCount);
            Assert.AreEqual(0, proxy.WriteCount);
        }

        // Proxies see the "X" format for XML payloads, so a proxy that only supports JSON can decline them and the model's
        // own XML serialization is used.
        [Test]
        public void JsonOnlyProxyCanDeclineXmlOperations()
        {
            var handler = new StubHandler(
                ("""{"species":"tree","id":"json","height":10,"age":5}""", "application/json"),
                ("""<Tree><species>tree</species><id>xml</id><height>10</height><age>5</age></Tree>""", "application/xml"));
            var plants = CreateClient(handler, new JsonOnlyTreeProxy()).GetPlantOperationsClient();

            var json = plants.UpdateTreeAsJson(new Tree("json-request", 10, 5));
            var xml = plants.UpdateTree(new Tree("xml-request", 10, 5));

            StringAssert.Contains("json:json-request", handler.RequestBodies[0]);
            Assert.AreEqual("json:json", json.Value.Id);
            StringAssert.Contains("<id>xml-request</id>", handler.RequestBodies[1]);
            Assert.AreEqual("xml", xml.Value.Id);
        }

        // Each client creates one XML copy of its options and reuses it, so a proxy that reenters ModelReaderWriter with the
        // options it received is still stopped by System.ClientModel's reentry guard instead of recursing.
        [Test]
        public void ProxyReentryWithXmlOptionsIsDetected()
        {
            var handler = new StubHandler(("""<Tree><species>tree</species><id>response</id><height>10</height><age>5</age></Tree>""", "application/xml"));
            var plants = CreateClient(handler, new ReentrantTreeProxy()).GetPlantOperationsClient();

            var exception = Assert.Throws<InvalidOperationException>(() => plants.GetTree());
            StringAssert.Contains("reenter", exception?.Message);
        }

        // A proxy registered for a base type also reads and writes the types derived from it, whatever static type the
        // operation uses.
        [Test]
        public void BaseTypeProxyHandlesDerivedModels()
        {
            var proxy = new AnimalProxy();
            var handler = new StubHandler(
                ("""{"kind":"dog","name":"rex","trained":true,"breed":"lab"}""", "application/json"),
                ("""{"kind":"pet","name":"tom","trained":true}""", "application/json"));
            var client = CreateClient(handler, proxy);

            var dog = client.GetAnimalOperationsClient().UpdateDogAsAnimal(new Dog("rex", true, "lab"));
            var pet = client.GetPetOperationsClient().UpdatePetAsPet(new Pet("tom", true));

            Assert.AreEqual(new[] { "rex", "tom" }, handler.RequestBodies.Select(body => JsonDocument.Parse(body).RootElement.GetProperty("proxied").GetString()));
            Assert.IsInstanceOf<Dog>(dog.Value);
            Assert.AreEqual("proxy:rex", dog.Value.Name);
            Assert.AreEqual("proxy:tom", pet.Value.Name);
            Assert.AreEqual(2, proxy.WriteCount);
            Assert.AreEqual(2, proxy.ReadCount);
        }

        // A proxy for a base type can decline derived models through CanHandle; those keep their own serialization.
        [Test]
        public void BaseTypeProxyCanDeclineDerivedModels()
        {
            var proxy = new AnimalProxy(handlesDogs: false);
            var handler = new StubHandler(
                ("""{"kind":"dog","name":"rex","trained":true,"breed":"lab"}""", "application/json"),
                ("""{"kind":"pet","name":"tom","trained":true}""", "application/json"));
            var animals = CreateClient(handler, proxy).GetAnimalOperationsClient();

            var dog = animals.UpdateDogAsAnimal(new Dog("rex", true, "lab"));
            var pet = animals.UpdatePetAsAnimal(new Pet("tom", true));

            using var dogRequest = JsonDocument.Parse(handler.RequestBodies[0]);
            Assert.AreEqual("lab", dogRequest.RootElement.GetProperty("breed").GetString());
            Assert.AreEqual("rex", dog.Value.Name);
            using var petRequest = JsonDocument.Parse(handler.RequestBodies[1]);
            Assert.AreEqual("tom", petRequest.RootElement.GetProperty("proxied").GetString());
            Assert.AreEqual("proxy:tom", pet.Value.Name);
            Assert.AreEqual(1, proxy.WriteCount);
            Assert.AreEqual(1, proxy.ReadCount);
        }

        // A proxy registered for a derived type doesn't handle its base types. Writes pick proxies by the model's runtime
        // type and reads by the requested type, so a dog sent as a pet is written by the dog proxy but read back as a pet.
        [Test]
        public void DerivedTypeProxyDoesNotHandleBaseModels()
        {
            var proxy = new DogProxy();
            var handler = new StubHandler(
                ("""{"kind":"pet","name":"tom","trained":true}""", "application/json"),
                ("""{"kind":"dog","name":"rex","trained":true,"breed":"lab"}""", "application/json"),
                ("""{"kind":"dog","name":"max","trained":true,"breed":"pug"}""", "application/json"));
            var client = CreateClient(handler, proxy);

            var pet = client.GetPetOperationsClient().UpdatePetAsPet(new Pet("tom", true));
            var dog = client.GetDogOperationsClient().UpdateDogAsDog(new Dog("rex", true, "lab"));
            var dogAsPet = client.GetPetOperationsClient().UpdateDogAsPet(new Dog("max", true, "pug"));

            using var petRequest = JsonDocument.Parse(handler.RequestBodies[0]);
            Assert.AreEqual("tom", petRequest.RootElement.GetProperty("name").GetString());
            Assert.AreEqual("tom", pet.Value.Name);
            using var dogRequest = JsonDocument.Parse(handler.RequestBodies[1]);
            Assert.AreEqual("rex", dogRequest.RootElement.GetProperty("proxied").GetString());
            Assert.AreEqual("proxy:rex", dog.Value.Name);
            using var dogAsPetRequest = JsonDocument.Parse(handler.RequestBodies[2]);
            Assert.AreEqual("max", dogAsPetRequest.RootElement.GetProperty("proxied").GetString());
            Assert.AreEqual("max", dogAsPet.Value.Name);
            Assert.AreEqual(2, proxy.WriteCount);
            Assert.AreEqual(1, proxy.ReadCount);
        }

        // System.ClientModel doesn't expose whether options have proxies. Proxies can't be added to the shared options, so
        // nested reads with them keep the static deserializers; any other options may have proxies.
        [Test]
        public void ShouldReadThroughProxySkipsSharedOptionsAndUnbuildableModels()
        {
            Assert.IsFalse(ModelSerializationExtensions.WireOptions.ShouldReadThroughProxy<Thing>(SampleTypeSpecContext.Default));
            Assert.IsFalse(ModelReaderWriterOptions.Json.ShouldReadThroughProxy<Thing>(SampleTypeSpecContext.Default));
            Assert.IsFalse(ModelReaderWriterOptions.Xml.ShouldReadThroughProxy<Thing>(SampleTypeSpecContext.Default));

            var options = CreateOptions(new ThingProxy());

            Assert.IsTrue(options.ShouldReadThroughProxy<Thing>(SampleTypeSpecContext.Default));
            // Internal models are not registered in the generated context, so they keep the static deserializer.
            Assert.IsFalse(options.ShouldReadThroughProxy<PageThing>(SampleTypeSpecContext.Default));
        }

        // Clients create the XML copy of their options along with the wire options, so models that also support JSON keep
        // the client's proxies when they're read or written as XML.
        [Test]
        public void ToXmlOptionsReturnsXmlCopyOfClientOptions()
        {
            var proxy = new TreeProxy();
            var clientOptions = new SampleTypeSpecClientOptions();
            clientOptions.AddProxy(proxy);

            var options = clientOptions.ToWireOptions();
            var xmlOptions = options.ToXmlOptions();
            var tree = ModelReaderWriter.Read<Tree>(
                BinaryData.FromString("""<Tree><species>tree</species><id>response</id><height>10</height><age>5</age></Tree>"""),
                xmlOptions,
                SampleTypeSpecContext.Default);

            Assert.AreEqual("W", options.Format);
            Assert.AreEqual("X", xmlOptions.Format);
            Assert.AreSame(xmlOptions, options.ToXmlOptions());
            Assert.AreSame(xmlOptions, xmlOptions.ToXmlOptions());
            Assert.AreEqual("proxy:response", tree?.Id);
            Assert.AreEqual("X", proxy.LastReadFormat);
        }

        // Models that also support JSON are written with the XML copy of the client's options when nested in XML, so the
        // client's proxies still apply to them.
        [Test]
        public void NestedXmlWritesOfDualFormatModelsUseClientOptionsProxies()
        {
            var proxy = new TreeProxy();
            var clientOptions = new SampleTypeSpecClientOptions();
            clientOptions.AddProxy(proxy);
            var builder = new StringBuilder();

            using (var writer = XmlWriter.Create(builder, new XmlWriterSettings { OmitXmlDeclaration = true }))
            {
                writer.WriteStartElement("tree");
                writer.WriteObjectValue(new Tree("request", 10, 5), clientOptions.ToWireOptions());
                writer.WriteEndElement();
            }

            Assert.AreEqual("proxied:request", XElement.Parse(builder.ToString()).Element("id")?.Value);
            Assert.AreEqual("X", proxy.LastWriteFormat);
            Assert.AreEqual(1, proxy.WriteCount);
        }

        // Generated models write a nested model with its own serialization, except when a registered proxy applies to it.
        // A nested model that also supports JSON and derives from another model is written as XML either way, and its proxies
        // are resolved with the XML options it's written with, so a proxy that only handles XML applies to it.
        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void NestedXmlRequestModelsUseProxiesOnlyWhenTheyApply(bool withTreeProxy, bool handlesOnlyXml)
        {
            var proxy = new TreeProxy { HandlesOnlyXml = handlesOnlyXml };
            var handler = new StubHandler(("""<AdvancedXmlModel><name>response</name></AdvancedXmlModel>""", "application/xml"));
            var tree = new Tree("request", 10, 5);
            var body = SampleTypeSpecModelFactory.XmlAdvancedModel(
                name: "root",
                id: "id",
                originalName: "original",
                xmlIdentifier: "identifier",
                label: "label",
                data: BinaryData.FromString("data"),
                nestedModel: SampleTypeSpecModelFactory.XmlNestedModel("nested", 7),
                anotherModel: SampleTypeSpecModelFactory.XmlNestedModel("another", 8),
                tree: tree);

            (withTreeProxy ? CreateClient(handler, proxy) : CreateClient(handler, _ => { })).UpdateXmlAdvancedModel(body);

            var written = XElement.Parse(handler.RequestBodies.Single()).Element("tree");
            var own = XElement.Parse(ModelReaderWriter.Write(tree, ModelReaderWriterOptions.Xml, SampleTypeSpecContext.Default).ToString());
            Assert.AreEqual(withTreeProxy ? "proxied:request" : "request", written?.Element("id")?.Value);
            Assert.AreEqual(withTreeProxy ? 1 : 0, proxy.WriteCount);
            if (withTreeProxy)
            {
                Assert.AreEqual("X", proxy.LastWriteFormat);
            }
            else
            {
                Assert.IsTrue(XNode.DeepEquals(new XElement("tree", own.Attributes(), own.Nodes()), written), written?.ToString());
            }
        }

        // Nested models are written through their persistable serialization, so a consumer's model that derives from a
        // generated model and overrides PersistableModelWriteCore is written with its override, with or without proxies.
        [TestCase(true)]
        [TestCase(false)]
        public void NestedXmlRequestModelsUseDerivedPersistableModelWriteCore(bool withUnrelatedProxy)
        {
            var handler = new StubHandler(("""<AdvancedXmlModel><name>response</name></AdvancedXmlModel>""", "application/xml"));
            var body = SampleTypeSpecModelFactory.XmlAdvancedModel(
                name: "root",
                id: "id",
                originalName: "original",
                xmlIdentifier: "identifier",
                label: "label",
                data: BinaryData.FromString("data"),
                nestedModel: SampleTypeSpecModelFactory.XmlNestedModel("nested", 7),
                anotherModel: SampleTypeSpecModelFactory.XmlNestedModel("another", 8),
                tree: new CustomTree("request", 10, 5));
            var client = withUnrelatedProxy ? CreateClient(handler, new ThingProxy()) : CreateClient(handler, _ => { });

            client.UpdateXmlAdvancedModel(body);

            Assert.AreEqual("custom:request", XElement.Parse(handler.RequestBodies.Single()).Element("tree")?.Element("id")?.Value);
        }

        // A proxy can write a nested model as an empty element, which has no end element to copy up to, so writing the
        // request must not wait for one.
        [Test]
        public void NestedXmlProxyOutputCanBeAnEmptyElement()
        {
            var handler = new StubHandler(("""<AdvancedXmlModel><name>response</name></AdvancedXmlModel>""", "application/xml"));
            var client = CreateClient(handler, new EmptyXmlNestedModelProxy());

            var update = Task.Run(() => client.UpdateXmlAdvancedModel(CreateXmlAdvancedModel()));

            Assert.IsTrue(update.Wait(TimeSpan.FromSeconds(30)), "Writing the request didn't complete.");
            AssertXml(ReadTestData(), handler.RequestBodies.Single());
        }

        // Under a name hint, proxy output keeps the prefix, namespace and namespace declarations it writes the element with,
        // as the model's own serialization does.
        [Test]
        public void NestedXmlProxyOutputKeepsItsNamespacesWithNameHint()
        {
            var clientOptions = new SampleTypeSpecClientOptions();
            clientOptions.AddProxy(new XmlModelWithNamespaceProxy());

            using var content = BinaryContentHelper.FromEnumerable(new[] { new XmlModelWithNamespace("item") }, "items", "item", clientOptions.ToWireOptions());
            using var stream = new MemoryStream();
            content.WriteTo(stream);

            AssertXml(ReadTestData(), Encoding.UTF8.GetString(stream.ToArray()));
        }

        // Without a name hint, the caller writes the element, so the nested model's namespace declarations aren't copied onto
        // it. The request matches the model's own serialization whether or not the client has proxies for other models.
        [TestCase(true)]
        [TestCase(false)]
        public void NestedXmlModelsDoNotDeclareTheirElementNamespaceOnTheParentElement(bool withUnrelatedProxy)
        {
            var handler = new StubHandler(("""<AdvancedXmlModel><name>response</name></AdvancedXmlModel>""", "application/xml"));
            var client = withUnrelatedProxy ? CreateClient(handler, new ThingProxy()) : CreateClient(handler, _ => { });

            client.UpdateXmlAdvancedModel(CreateXmlAdvancedModel());

            AssertXml(ReadTestData(), handler.RequestBodies.Single());
        }

        // A prefix used only in an attribute value, such as the type in xsi:type="t:Special", still resolves to its
        // namespace in the parent's XML.
        [Test]
        public void NestedXmlProxiesKeepNamespacesUsedInAttributeValues()
        {
            var handler = new StubHandler(("""<XmlAdvancedModel><name>response</name></XmlAdvancedModel>""", "application/xml"));

            CreateClient(handler, new TypedXmlNestedModelProxy()).UpdateXmlAdvancedModel(CreateXmlAdvancedModel());

            var nested = XElement.Parse(handler.RequestBodies.Single()).Element("nestedModel");
            Assert.AreEqual("{urn:types}Special", nested == null ? null : ResolveQualifiedName(nested, nested.Attribute(XsiType)?.Value ?? string.Empty));
        }

        // Proxies can write any XML for a nested model, and it's copied into the parent's XML. The copy must keep its
        // meaning, with or without a name hint and under a parent element whose prefix the output may also use: the same
        // element name, attributes and content, with xsi:type naming the same type.
        [Test]
        public void NestedXmlProxyOutputKeepsItsMeaning(
            [Values(
                "Empty",
                "Text",
                "MixedContent",
                "XmlAttributes",
                "NamespacedElement",
                "DefaultNamespace",
                "ParentPrefixInSameNamespace",
                "ParentPrefixInOtherNamespace",
                "TypeInOtherNamespace",
                "TypeInElementNamespace",
                "TypeInDefaultNamespace",
                "TypeInParentPrefix")] string payload,
            [Values(null, "item")] string? nameHint)
        {
            var proxyOutput = ReadTestData(payload);
            var builder = new StringBuilder();

            using (var writer = XmlWriter.Create(builder, new XmlWriterSettings { OmitXmlDeclaration = true }))
            {
                writer.WriteStartElement("bar", "parent", "urn:bar");
                writer.WriteObjectValue(SampleTypeSpecModelFactory.XmlNestedModel("nested", 7), CreateOptions(new RawXmlNestedModelProxy(proxyOutput)), nameHint);
                writer.WriteEndElement();
            }

            var expected = XElement.Parse(proxyOutput);
            var parent = XElement.Parse(builder.ToString());
            var actual = nameHint == null ? parent : parent.Elements().Single();
            if (nameHint != null)
            {
                Assert.AreEqual(expected.Name.Namespace + nameHint, actual.Name, builder.ToString());
            }
            CollectionAssert.AreEquivalent(DescribeAttributes(expected), DescribeAttributes(actual), builder.ToString());
            Assert.IsTrue(XNode.DeepEquals(ContentWithoutNamespaceDeclarations(expected), ContentWithoutNamespaceDeclarations(actual)), builder.ToString());
        }

        // Clients without proxies keep the shared options, whose XML counterpart is the shared XML options.
        [Test]
        public void ClientOptionsWithoutProxiesUseSharedOptions()
        {
            var options = new SampleTypeSpecClientOptions().ToWireOptions();

            Assert.AreSame(ModelSerializationExtensions.WireOptions, options);
            Assert.AreSame(ModelReaderWriterOptions.Xml, options.ToXmlOptions());
        }

        // Multipart bodies write their model parts with the client's options.
        [Test]
        public void ClientMultipartBodiesUseClientOptionsProxies()
        {
            var proxy = new ThingProxy();
            var handler = new StubHandler(HttpStatusCode.NoContent);
#pragma warning disable SCME0004 // Multipart file parts and content are evaluation-only.
            var cat = new Cat(
                "id",
                true,
                1,
                2,
                3,
                4,
                5,
                6,
                7,
                new Dictionary<string, string>(),
                new Dictionary<string, Thing> { ["key"] = CreateThing("value") },
                [],
                [CreateThing("item")],
                [],
                BinaryData.FromString("image"),
                StringExtensibleEnum.One,
                StringFixedEnum.One,
                IntExtensibleEnum.One,
                IntFixedEnum.One);

            CreateClient(handler, proxy).UploadCat(cat);
#pragma warning restore SCME0004

            var body = handler.RequestBodies.Single();
            StringAssert.Contains("""{"proxied":"item"}""", body);
            StringAssert.Contains("""{"proxied":"value"}""", body);
            Assert.AreEqual(2, proxy.WriteCount);
        }

        // JSON Lines request bodies write each item with the client's options, so the client's proxies apply to every line.
        [Test]
        public async Task ClientJsonLinesRequestBodiesUseClientOptionsProxies()
        {
            var proxy = new StreamingItemProxy();
            var handler = new StubHandler(HttpStatusCode.NoContent);

            await CreateClient(handler, proxy).SendJsonLinesAsync(ToAsyncEnumerable(new StreamingItem("first"), new StreamingItem("second")));

            var proxied = handler.RequestBodies.Single().Split('\n').Select(line =>
            {
                using var document = JsonDocument.Parse(line);
                return document.RootElement.GetProperty("proxied").GetString();
            });
            Assert.AreEqual(new[] { "first", "second" }, proxied);
            Assert.AreEqual(2, proxy.WriteCount);
        }

        // Streamed JSON Lines responses read each item with the client's options.
        [Test]
        public async Task ClientJsonLinesResponsesUseClientOptionsProxies()
        {
            var proxy = new StreamingItemProxy();
            var handler = new StubHandler(("{\"message\":\"first\"}\n{\"message\":\"second\"}", "application/jsonl"));

            await using var result = await CreateClient(handler, proxy).ReceiveJsonLinesAsync();
            var messages = new List<string>();
            await foreach (var item in result)
            {
                messages.Add(item.Message);
            }

            Assert.AreEqual(new[] { "proxy:first", "proxy:second" }, messages);
            Assert.AreEqual(2, proxy.ReadCount);
        }

        // Async operations and async paging read with the client's options too.
        [Test]
        public async Task ClientAsyncOperationsUseClientOptionsProxies()
        {
            var proxy = new ThingProxy();
            var handler = new StubHandler(
                ("""{"name":"hi"}""", "application/json"),
                ("""{"things":[{"name":"first"}],"next":"https://example.com/link?page=2"}""", "application/json"),
                ("""{"things":[{"name":"second"}]}""", "application/json"));
            var client = CreateClient(handler, proxy);

            var result = await client.SayHiAsync("head", "query");
            var items = new List<Thing>();
            await foreach (var item in client.GetWithNextLinkAsync())
            {
                items.Add(item);
            }

            Assert.AreEqual("proxy:hi", result.Value.Rename);
            Assert.AreEqual(new[] { "proxy:first", "proxy:second" }, items.Select(item => item.Rename));
        }

        // Creating a client freezes its options, so its proxies can't change afterward; the sub-clients it caches with
        // its options always see the same proxies.
        [Test]
        public void ProxiesCannotBeAddedAfterClientConstruction()
        {
            var options = new SampleTypeSpecClientOptions();
            _ = new SampleTypeSpecClient(new Uri("https://example.com"), new ApiKeyCredential("key"), options);

            Assert.Throws<InvalidOperationException>(() => options.AddProxy(new ThingProxy()));
        }

        private static ModelReaderWriterOptions CreateOptions<T>(PersistableModelProxy<T> proxy)
        {
            var options = new ModelReaderWriterOptions("W");
            options.AddProxy(proxy);
            return options;
        }

        private static SampleTypeSpecClient CreateClient<T>(StubHandler handler, PersistableModelProxy<T> proxy)
            => CreateClient(handler, options => options.AddProxy(proxy));

        private static SampleTypeSpecClient CreateClient(StubHandler handler, Action<SampleTypeSpecClientOptions> addProxies)
        {
            var options = new SampleTypeSpecClientOptions
            {
                Transport = new HttpClientPipelineTransport(new HttpClient(handler)),
                RetryPolicy = new ClientRetryPolicy(0)
            };
            addProxies(options);
            return new SampleTypeSpecClient(new Uri("https://example.com"), new ApiKeyCredential("key"), options);
        }

        // Returns the queued responses in order, or an empty response with the given status, and records each request body.
        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Queue<(string Content, string ContentType)> _responses;
            private readonly HttpStatusCode _statusCode = HttpStatusCode.OK;

            public StubHandler(params (string Content, string ContentType)[] responses)
            {
                _responses = new(responses);
            }

            public StubHandler(HttpStatusCode statusCode)
            {
                _responses = new();
                _statusCode = statusCode;
            }

            public List<string> RequestBodies { get; } = [];

            protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                RequestBodies.Add(request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult() ?? string.Empty);
                if (_responses.Count == 0)
                {
                    return new HttpResponseMessage(_statusCode);
                }
                var (content, contentType) = _responses.Dequeue();
                return new HttpResponseMessage(_statusCode) { Content = new StringContent(content, Encoding.UTF8, contentType) };
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(Send(request, cancellationToken));
        }

        // PageThing is internal, so it is not buildable through the generated context; read it through its own interface.
        private static PageThing ReadPage(string json, ModelReaderWriterOptions options)
            => ((IPersistableModel<PageThing>)new PageThing([])).Create(BinaryData.FromString(json), options)
                ?? throw new InvalidOperationException("The payload doesn't contain a page.");

        // Reads the model a proxy transforms; the payloads in these tests always contain one.
        private static T ReadModel<T>(BinaryData data, ModelReaderWriterOptions options) where T : class
            => ModelReaderWriter.Read<T>(data, options, SampleTypeSpecContext.Default) ?? throw new InvalidOperationException($"The payload doesn't contain a {typeof(T).Name}.");

        // The model a proxy is writing; ProxiedModel is only null outside a proxy call.
        private static T GetProxiedModel<T>(ModelReaderWriterOptions options)
            => options.ProxiedModel is T model ? model : throw new InvalidOperationException($"The proxy isn't writing a {typeof(T).Name}.");

        private static Thing CreateThing(string name)
            => new(name, BinaryData.FromString("\"union\""), "nullable", null, "description", [1], "docs");

        // The XML request body whose nested models, in and out of namespaces, the XML tests write.
        private static XmlAdvancedModel CreateXmlAdvancedModel()
            => SampleTypeSpecModelFactory.XmlAdvancedModel(
                name: "root",
                id: "id",
                originalName: "original",
                xmlIdentifier: "identifier",
                label: "label",
                data: BinaryData.FromString("data"),
                nestedModel: SampleTypeSpecModelFactory.XmlNestedModel("nested", 7),
                anotherModel: SampleTypeSpecModelFactory.XmlNestedModel("another", 8),
                modelsWithNamespaces: [SampleTypeSpecModelFactory.XmlModelWithNamespace("wrapped")],
                unwrappedModelsWithNamespaces: [SampleTypeSpecModelFactory.XmlModelWithNamespace("unwrapped")]);

        // Reads the payload stored for the calling test in TestData/ModelProxyTests, or one of its cases.
        private static string ReadTestData(string? caseName = null, [CallerMemberName] string testName = "")
            => File.ReadAllText(caseName == null
                ? Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", nameof(ModelProxyTests), $"{testName}.xml")
                : Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", nameof(ModelProxyTests), testName, $"{caseName}.xml"));

        // Compares XML without the indentation of the stored payloads; namespace declarations still have to match.
        private static void AssertXml(string expected, string actual)
            => Assert.AreEqual(
                XElement.Parse(expected).ToString(SaveOptions.DisableFormatting),
                XElement.Parse(actual).ToString(SaveOptions.DisableFormatting));

        private static readonly XName XsiType = XName.Get("type", XmlSchema.InstanceNamespace);

        // The expanded name a qualified name such as "t:Special" refers to in the element's scope.
        private static string ResolveQualifiedName(XElement element, string qualifiedName)
        {
            var separator = qualifiedName.IndexOf(':');
            var ns = separator < 0 ? element.GetDefaultNamespace() : element.GetNamespaceOfPrefix(qualifiedName.Substring(0, separator));
            return ns == null ? $"unresolved {qualifiedName}" : (ns + qualifiedName.Substring(separator + 1)).ToString();
        }

        // The element's attributes by expanded name, with xsi:type values resolved, since prefixes can change when XML is copied.
        private static string[] DescribeAttributes(XElement element)
            => [.. element.Attributes()
                .Where(attribute => !attribute.IsNamespaceDeclaration)
                .Select(attribute => $"{attribute.Name}={(attribute.Name == XsiType ? ResolveQualifiedName(element, attribute.Value) : attribute.Value)}")];

        // The element's content by expanded names, without the namespace declarations that only decide which prefixes it uses.
        private static XElement ContentWithoutNamespaceDeclarations(XElement element)
        {
            var content = new XElement("content", element.Nodes());
            content.Descendants().Attributes().Where(attribute => attribute.IsNamespaceDeclaration).Remove();
            return content;
        }

        private static async IAsyncEnumerable<T> ToAsyncEnumerable<T>(params T[] items)
        {
            foreach (var item in items)
            {
                await Task.Yield();
                yield return item;
            }
        }

        private sealed class StreamingItemProxy : TestProxy<StreamingItem>
        {
            protected override StreamingItem Transform(StreamingItem model)
            {
                model.Message = $"proxy:{model.Message}";
                return model;
            }

            protected override string? Describe(StreamingItem model) => model.Message;
        }

        // Implements only the JSON members and declines XML payloads and XML writes.
        private sealed class JsonOnlyTreeProxy : PersistableModelProxy<Tree>
        {
            public override bool CanHandle(Tree model, ModelReaderWriterOptions options) => options.Format != "X";

            public override bool CanHandle(ReadOnlyMemory<byte> data, ModelReaderWriterOptions options)
                => options.Format != "X" && base.CanHandle(data, options);

            public override Tree Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options)
            {
                using var document = JsonDocument.ParseValue(ref reader);
                var tree = ReadModel<Tree>(BinaryData.FromString(document.RootElement.GetRawText()), ModelReaderWriterOptions.Json);
                tree.Id = $"json:{tree.Id}";
                return tree;
            }

            public override void Write(Utf8JsonWriter writer, ModelReaderWriterOptions options)
            {
                var tree = GetProxiedModel<Tree>(options);
                writer.WriteStartObject();
                writer.WriteString("species", "tree");
                writer.WriteString("id", $"json:{tree.Id}");
                writer.WriteNumber("height", tree.Height);
                writer.WriteNumber("age", tree.Age);
                writer.WriteEndObject();
            }
        }

        // Passes reads through by reentering ModelReaderWriter with the options it received, which System.ClientModel rejects.
        private sealed class ReentrantTreeProxy : PersistableModelProxy<Tree>
        {
            public override Tree Create(BinaryData data, ModelReaderWriterOptions options) => ReadModel<Tree>(data, options);

            public override Tree Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options) => throw new NotSupportedException();

            public override void Write(Utf8JsonWriter writer, ModelReaderWriterOptions options) => throw new NotSupportedException();
        }

        // Maps the service's "nextPage" property to the page model's next link, as a library adapting another service's
        // page shape would.
        private sealed class ThingPageProxy : PersistableModelProxy<ThingPage>
        {
            public override ThingPage Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options)
            {
                using var document = JsonDocument.ParseValue(ref reader);
                var buffer = new ArrayBufferWriter<byte>();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        writer.WritePropertyName(property.NameEquals("nextPage") ? "next" : property.Name);
                        property.Value.WriteTo(writer);
                    }
                    writer.WriteEndObject();
                }
                return ReadModel<ThingPage>(new BinaryData(buffer.WrittenMemory), ModelReaderWriterOptions.Json);
            }

            public override void Write(Utf8JsonWriter writer, ModelReaderWriterOptions options) => throw new NotSupportedException();
        }

        private sealed class ThingProxy : TestProxy<Thing>
        {
            public ThingProxy(bool canHandle = true) : base(canHandle)
            {
            }

            protected override Thing Transform(Thing model)
            {
                model.Rename = $"proxy:{model.Rename}";
                return model;
            }

            protected override string? Describe(Thing model) => model.Rename;
        }

        // Implements only the abstract JSON members, as System.ClientModel recommends for JSON proxies.
        private sealed class JsonOnlyThingProxy : PersistableModelProxy<Thing>
        {
            public override Thing Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options)
            {
                using var document = JsonDocument.ParseValue(ref reader);
                var thing = ReadModel<Thing>(BinaryData.FromString(document.RootElement.GetRawText()), ModelReaderWriterOptions.Json);
                thing.Rename = $"json:{thing.Rename}";
                return thing;
            }

            public override void Write(Utf8JsonWriter writer, ModelReaderWriterOptions options)
            {
                writer.WriteStartObject();
                writer.WriteString("json", GetProxiedModel<Thing>(options).Rename);
                writer.WriteEndObject();
            }
        }

        private sealed class AnotherDynamicModelProxy : TestProxy<AnotherDynamicModel>
        {
            protected override AnotherDynamicModel Transform(AnotherDynamicModel model) => new($"proxy:{model.Bar}");

            protected override string? Describe(AnotherDynamicModel model) => model.Bar;
        }

        private sealed class XmlNestedModelProxy : XmlTestProxy<XmlNestedModel>
        {
            protected override XmlNestedModel Transform(XmlNestedModel model)
            {
                model.Value = $"proxy:{model.Value}";
                return model;
            }

            protected override string DescribeXml(XmlNestedModel model)
                => $"""<XmlNestedModel nestedId="{model.NestedId}"><value>proxied:{model.Value}</value></XmlNestedModel>""";
        }

        private sealed class XmlItemProxy : XmlTestProxy<XmlItem>
        {
            protected override XmlItem Transform(XmlItem model)
            {
                model.ItemName = $"proxy:{model.ItemName}";
                return model;
            }
        }

        // Writes nested models as empty elements, as a model whose properties are all unset is written.
        private sealed class EmptyXmlNestedModelProxy : XmlTestProxy<XmlNestedModel>
        {
            protected override XmlNestedModel Transform(XmlNestedModel model) => model;

            protected override string DescribeXml(XmlNestedModel model) => $"""<XmlNestedModel nestedId="{model.NestedId}" />""";
        }

        // Writes nested models with a schema type whose prefix is only used in the xsi:type attribute value.
        private sealed class TypedXmlNestedModelProxy : XmlTestProxy<XmlNestedModel>
        {
            protected override XmlNestedModel Transform(XmlNestedModel model) => model;

            protected override string DescribeXml(XmlNestedModel model)
                => $"""<XmlNestedModel xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:t="urn:types" xsi:type="t:Special" nestedId="{model.NestedId}"><value>{model.Value}</value></XmlNestedModel>""";
        }

        // Writes the given XML for nested models.
        private sealed class RawXmlNestedModelProxy : XmlTestProxy<XmlNestedModel>
        {
            private readonly string _xml;

            public RawXmlNestedModelProxy(string xml)
            {
                _xml = xml;
            }

            protected override XmlNestedModel Transform(XmlNestedModel model) => model;

            protected override string DescribeXml(XmlNestedModel model) => _xml;
        }

        // Writes the element in the model's namespace and declares a namespace for its content on it, as generated models
        // with a namespace declare the namespaces of their properties.
        private sealed class XmlModelWithNamespaceProxy : XmlTestProxy<XmlModelWithNamespace>
        {
            protected override XmlModelWithNamespace Transform(XmlModelWithNamespace model) => model;

            protected override string DescribeXml(XmlModelWithNamespace model)
                => $"""<ns1:XmlModelWithNamespace xmlns:ns1="http://www.example.com/namespace" xmlns:proxy="urn:proxy"><foo>{model.Foo}</foo><proxy:note>proxied</proxy:note></ns1:XmlModelWithNamespace>""";
        }

        // XML proxies override the non-JSON members; reads transform the model's own XML deserialization and writes
        // emit XML describing the original model.
        private abstract class XmlTestProxy<T> : PersistableModelProxy<T> where T : class
        {
            public int ReadCount { get; private set; }

            public int WriteCount { get; private set; }

            protected abstract T Transform(T model);

            protected virtual string DescribeXml(T model) => throw new NotSupportedException();

            public override T Create(BinaryData data, ModelReaderWriterOptions options)
            {
                ReadCount++;
                return Transform(ReadModel<T>(data, ModelReaderWriterOptions.Xml));
            }

            public override BinaryData Write(ModelReaderWriterOptions options)
            {
                WriteCount++;
                return BinaryData.FromString(DescribeXml(GetProxiedModel<T>(options)));
            }

            public override string GetFormatFromOptions(ModelReaderWriterOptions options) => "X";

            public override void Write(Utf8JsonWriter writer, ModelReaderWriterOptions options) => throw new NotSupportedException();

            public override T Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options) => throw new NotSupportedException();
        }

        // A consumer's model that derives from a generated model and writes its own XML.
        private sealed class CustomTree : Tree
        {
            public CustomTree(string id, int height, int age) : base(id, height, age)
            {
            }

            protected override BinaryData PersistableModelWriteCore(ModelReaderWriterOptions options)
                => options.Format == "X"
                    ? BinaryData.FromString($"<Tree><species>tree</species><id>custom:{Id}</id><height>{Height}</height><age>{Age}</age></Tree>")
                    : base.PersistableModelWriteCore(options);
        }

        // Tree supports JSON and XML, so its proxy reads and writes whichever format the operation requests and records it.
        private sealed class TreeProxy : PersistableModelProxy<Tree>
        {
            public int ReadCount { get; private set; }

            public int WriteCount { get; private set; }

            public string? LastReadFormat { get; private set; }

            public string? LastWriteFormat { get; private set; }

            // Whether the proxy only handles the model when it's written as XML.
            public bool HandlesOnlyXml { get; init; }

            public override bool CanHandle(Tree model, ModelReaderWriterOptions options) => !HandlesOnlyXml || options.Format == "X";

            public override string GetFormatFromOptions(ModelReaderWriterOptions options) => "J";

            public override Tree Create(BinaryData data, ModelReaderWriterOptions options)
            {
                if (options.Format != "X")
                {
                    return base.Create(data, options);
                }
                ReadCount++;
                LastReadFormat = "X";
                return Transform(ReadModel<Tree>(data, ModelReaderWriterOptions.Xml));
            }

            public override Tree Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options)
            {
                ReadCount++;
                LastReadFormat = "J";
                using var document = JsonDocument.ParseValue(ref reader);
                return Transform(ReadModel<Tree>(BinaryData.FromString(document.RootElement.GetRawText()), ModelReaderWriterOptions.Json));
            }

            public override BinaryData Write(ModelReaderWriterOptions options)
            {
                if (options.Format != "X")
                {
                    return base.Write(options);
                }
                WriteCount++;
                LastWriteFormat = "X";
                var tree = GetProxiedModel<Tree>(options);
                return BinaryData.FromString($"<Tree><species>tree</species><id>proxied:{tree.Id}</id><height>{tree.Height}</height><age>{tree.Age}</age></Tree>");
            }

            public override void Write(Utf8JsonWriter writer, ModelReaderWriterOptions options)
            {
                WriteCount++;
                LastWriteFormat = "J";
                var tree = GetProxiedModel<Tree>(options);
                writer.WriteStartObject();
                writer.WriteString("species", "tree");
                writer.WriteString("id", $"proxied:{tree.Id}");
                writer.WriteNumber("height", tree.Height);
                writer.WriteNumber("age", tree.Age);
                writer.WriteEndObject();
            }

            private static Tree Transform(Tree tree)
            {
                tree.Id = $"proxy:{tree.Id}";
                return tree;
            }
        }

        // Handles animals and every type derived from them; it can decline dogs so they keep their own serialization.
        private sealed class AnimalProxy : TestProxy<Animal>
        {
            private readonly bool _handlesDogs;

            public AnimalProxy(bool handlesDogs = true)
            {
                _handlesDogs = handlesDogs;
            }

            public override bool CanHandle(Animal model, ModelReaderWriterOptions options) => _handlesDogs || model is not Dog;

            public override bool CanHandle(ReadOnlyMemory<byte> data, ModelReaderWriterOptions options)
            {
                using var document = JsonDocument.Parse(data);
                return _handlesDogs || document.RootElement.GetProperty("kind").GetString() != "dog";
            }

            public override bool CanHandle(Utf8JsonReader reader, ModelReaderWriterOptions options)
            {
                using var document = JsonDocument.ParseValue(ref reader);
                return _handlesDogs || document.RootElement.GetProperty("kind").GetString() != "dog";
            }

            protected override Animal Transform(Animal model)
            {
                model.Name = $"proxy:{model.Name}";
                return model;
            }

            protected override string? Describe(Animal model) => model.Name;
        }

        private sealed class DogProxy : TestProxy<Dog>
        {
            protected override Dog Transform(Dog model)
            {
                model.Name = $"proxy:{model.Name}";
                return model;
            }

            protected override string? Describe(Dog model) => model.Name;
        }
        // Reads by delegating to the model's own serialization and transforming the result, and writes a marker
        // object describing the original model so tests can tell which serializer handled each nested model.
        private abstract class TestProxy<T> : PersistableModelProxy<T> where T : class
        {
            private readonly bool _canHandle;

            protected TestProxy(bool canHandle = true)
            {
                _canHandle = canHandle;
            }

            public int ReadCount { get; private set; }

            public int WriteCount { get; private set; }

            protected abstract T Transform(T model);

            protected abstract string? Describe(T model);

            public override bool CanHandle(T model, ModelReaderWriterOptions options) => _canHandle;

            public override bool CanHandle(ReadOnlyMemory<byte> data, ModelReaderWriterOptions options) => _canHandle;

            public override bool CanHandle(Utf8JsonReader reader, ModelReaderWriterOptions options) => _canHandle;

            public override T Create(BinaryData data, ModelReaderWriterOptions options)
            {
                ReadCount++;
                return Transform(ReadModel<T>(data, ModelReaderWriterOptions.Json));
            }

            public override void Write(Utf8JsonWriter writer, ModelReaderWriterOptions options)
            {
                WriteCount++;
                writer.WriteStartObject();
                writer.WriteString("proxied", Describe(GetProxiedModel<T>(options)));
                writer.WriteEndObject();
            }

            public override T Create(ref Utf8JsonReader reader, ModelReaderWriterOptions options)
            {
                using var document = JsonDocument.ParseValue(ref reader);
                return Create(BinaryData.FromString(document.RootElement.GetRawText()), options);
            }
        }
    }
}
