// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.mapper;

import com.azure.core.http.HttpHeaders;
import com.azure.json.JsonProviders;
import com.azure.json.JsonReader;
import com.azure.json.JsonSerializable;
import com.azure.json.JsonWriter;
import com.azure.xml.XmlReader;
import com.azure.xml.XmlSerializable;
import com.azure.xml.XmlToken;
import com.azure.xml.XmlWriter;
import com.microsoft.typespec.http.client.generator.core.MockUnitJavagen;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.BooleanSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ChoiceValue;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ConstantSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ConstantValue;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Discriminator;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Language;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Languages;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.NumberSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ObjectSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Property;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Relations;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Schema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SchemaContext;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SealedChoiceSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SerializationFormats;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SseSchemaMetadata;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.StringSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.XmlSerializationFormat;
import com.microsoft.typespec.http.client.generator.core.extension.model.extensionmodel.XmsExtensions;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodSseMetadata;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModel;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModelProperty;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModels;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.EnumType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ImplementationDetails;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.SseModelMetadata;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaFile;
import com.microsoft.typespec.http.client.generator.core.template.ClientUtilitiesTemplate;
import com.microsoft.typespec.http.client.generator.core.template.EnumTemplate;
import com.microsoft.typespec.http.client.generator.core.template.ModelTestTemplate;
import com.microsoft.typespec.http.client.generator.core.template.StreamSerializationModelTemplate;
import io.clientcore.core.utils.IOExceptionCheckedFunction;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.lang.reflect.InvocationTargetException;
import java.net.URL;
import java.net.URLClassLoader;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import javax.tools.ToolProvider;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.io.TempDir;
import org.junit.jupiter.api.parallel.Isolated;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.ValueSource;

@Isolated
public class ModelMapperTests {
    @TempDir
    Path compilationDirectory;

    @BeforeEach
    @AfterEach
    public void resetModelsAndSettings() {
        ClientModels.getInstance().clear();
        new MockUnitJavagen();
        JavaSettings.clear();
    }

    @ParameterizedTest
    @CsvSource({
        "create,true,true",
        "update,true,false",
        ",true,true",
        "create,false,false",
        "update,false,false",
        ",false,false" })
    public void mergePatchRequiredForCreateRespectsMutability(String mutability, boolean required,
        boolean expectedRequiredForCreate) {
        Property source = property("state", new StringSchema());
        source.setRequired(required);
        if (mutability != null) {
            XmsExtensions extensions = new XmsExtensions();
            extensions.setXmsMutability(List.of("read", mutability));
            source.setExtensions(extensions);
        }
        ClientModelProperty mapped = ModelPropertyMapper.getInstance().map(source, true);
        Assertions.assertFalse(mapped.isRequired());
        Assertions.assertEquals(expectedRequiredForCreate, mapped.isRequiredForCreate());

        ClientModel model = new ClientModel.Builder().name("ChatTopic")
            .packageName("com.azure.mock.models")
            .properties(List.of(mapped))
            .build();
        JavaFile file = new JavaFile("ChatTopic.java");
        StreamSerializationModelTemplate.getInstance().write(model, file);
        String generated = file.getContents().toString();
        Assertions.assertTrue(generated.contains("setState(String state)"), generated);
        Assertions.assertEquals(expectedRequiredForCreate, generated.contains("Required when create the resource."),
            generated);
    }

    @org.junit.jupiter.api.Test
    public void encodedBooleanPropertiesUseStringsWithoutChangingOrdinaryBooleans() throws Exception {
        ObjectSchema schema = object("BooleanValues", null);
        BooleanSchema encodedBoolean = new BooleanSchema();
        encodedBoolean.setType(Schema.AllSchemaTypes.BOOLEAN);
        encodedBoolean.setEncode("string");
        Property encoded = property("encoded", encodedBoolean);
        encoded.setRequired(true);
        BooleanSchema ordinaryBoolean = new BooleanSchema();
        ordinaryBoolean.setType(Schema.AllSchemaTypes.BOOLEAN);
        Property ordinary = property("ordinary", ordinaryBoolean);
        ordinary.setRequired(true);
        schema.getProperties().add(encoded);
        schema.getProperties().add(ordinary);

        ClientModel model = ModelMapper.getInstance().map(schema);
        JavaFile file = new JavaFile("BooleanValues.java");
        StreamSerializationModelTemplate.getInstance().write(model, file);
        String generated = file.getContents().toString();

        Assertions.assertTrue(generated.contains("writeStringField(\"encoded\", Boolean.toString(this.encoded))"),
            generated);
        Assertions.assertTrue(generated.contains("writeBooleanField(\"ordinary\", this.ordinary)"), generated);
        Assertions.assertTrue(generated.contains("reader.getBoolean()"), generated);
        Assertions.assertTrue(generated.contains("public boolean isEncoded()"), generated);

        compileModels(model);
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            Class<?> modelClass = loader.loadClass(model.getFullName());
            Object value;
            try (JsonReader reader = JsonProviders.createReader("{\"encoded\":\"FaLsE\",\"ordinary\":false}")) {
                value = modelClass.getMethod("fromJson", JsonReader.class).invoke(null, reader);
            }
            Assertions.assertFalse((boolean) modelClass.getMethod("isEncoded").invoke(value));
            Assertions.assertFalse((boolean) modelClass.getMethod("isOrdinary").invoke(value));

            ByteArrayOutputStream output = new ByteArrayOutputStream();
            try (JsonWriter writer = JsonProviders.createWriter(output)) {
                writer.writeJson((JsonSerializable<?>) value);
            }
            Assertions.assertEquals("{\"encoded\":\"false\",\"ordinary\":false}",
                output.toString(StandardCharsets.UTF_8));
        }
    }

    @org.junit.jupiter.api.Test
    public void stringEncodedResponseHeadersUseBooleanParsing() throws Exception {
        ObjectSchema schema = object("EncodedBooleanHeaders", null);
        schema.setStronglyTypedHeader(true);
        BooleanSchema encodedBoolean = new BooleanSchema();
        encodedBoolean.setType(Schema.AllSchemaTypes.BOOLEAN);
        encodedBoolean.setEncode("string");
        Property required = property("requiredFlag", encodedBoolean);
        required.setSerializedName("x-required-flag");
        required.setRequired(true);
        Property optional = property("optionalFlag", encodedBoolean);
        optional.setSerializedName("x-optional-flag");
        schema.getProperties().addAll(List.of(required, optional));

        ClientModel model = ModelMapper.getInstance().map(schema);
        String source = compileModels(model);
        Assertions.assertFalse(source.contains("JacksonAdapter.createDefaultSerializerAdapter()"), source);
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            Class<?> modelClass = loader.loadClass(model.getFullName());
            var constructor = modelClass.getConstructor(HttpHeaders.class);
            HttpHeaders headers = new HttpHeaders().set("x-required-flag", "TrUe");
            Object decoded = constructor.newInstance(headers);
            Assertions.assertEquals(true, modelClass.getMethod("isRequiredFlag").invoke(decoded));
            Assertions.assertNull(modelClass.getMethod("isOptionalFlag").invoke(decoded));

            headers.set("x-optional-flag", "FaLsE");
            decoded = constructor.newInstance(headers);
            Assertions.assertEquals(false, modelClass.getMethod("isOptionalFlag").invoke(decoded));
        }
    }

    @org.junit.jupiter.api.Test
    public void stringEncodedModelPropertiesRejectInvalidValues() throws Exception {
        ObjectSchema schema = object("EncodedScalars", null);
        BooleanSchema booleanSchema = new BooleanSchema();
        booleanSchema.setType(Schema.AllSchemaTypes.BOOLEAN);
        booleanSchema.setEncode("string");
        NumberSchema intSchema = new NumberSchema();
        intSchema.setType(Schema.AllSchemaTypes.INTEGER);
        intSchema.setPrecision(32);
        intSchema.setEncode("string");
        NumberSchema longSchema = new NumberSchema();
        longSchema.setType(Schema.AllSchemaTypes.INTEGER);
        longSchema.setPrecision(64);
        longSchema.setEncode("string");

        schema.getProperties()
            .addAll(List.of(property("enabled", booleanSchema), property("count", intSchema),
                property("total", longSchema)));
        schema.getProperties().forEach(p -> p.setRequired(true));
        Property nullable = property("nullableEnabled", booleanSchema);
        nullable.setNullable(true);
        schema.getProperties().add(nullable);

        ClientModel model = ModelMapper.getInstance().map(schema);
        compileModels(model);
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            Class<?> modelClass = loader.loadClass(model.getFullName());
            var fromJson = modelClass.getMethod("fromJson", JsonReader.class);
            Map<String, String> invalidValues
                = Map.of("{\"enabled\":null}", "Expected a JSON string containing true or false.", "{\"enabled\":true}",
                    "Expected a JSON string containing true or false.", "{\"enabled\":\"not-boolean\"}",
                    "Expected the encoded boolean to be true or false.", "{\"nullableEnabled\":\"not-boolean\"}",
                    "Expected the encoded boolean to be true or false.", "{\"count\":null}",
                    "Expected a non-null encoded integer.", "{\"total\":null}", "Expected a non-null encoded integer.");
            for (Map.Entry<String, String> invalid : invalidValues.entrySet()) {
                try (JsonReader reader = JsonProviders.createReader(invalid.getKey())) {
                    Throwable cause
                        = Assertions.assertThrows(InvocationTargetException.class, () -> fromJson.invoke(null, reader))
                            .getCause();
                    Assertions.assertInstanceOf(IOException.class, cause);
                    Assertions.assertEquals(invalid.getValue(), cause.getMessage(), invalid.getKey());
                }
            }
            try (JsonReader reader = JsonProviders.createReader("{\"count\":\"not-integer\"}")) {
                Throwable cause
                    = Assertions.assertThrows(InvocationTargetException.class, () -> fromJson.invoke(null, reader))
                        .getCause();
                Assertions.assertInstanceOf(NumberFormatException.class, cause);
            }
            try (JsonReader reader = JsonProviders.createReader(
                "{\"enabled\":\"TrUe\",\"count\":\"42\",\"total\":\"2147483648\",\"nullableEnabled\":null}")) {
                Object decoded = fromJson.invoke(null, reader);
                Assertions.assertEquals(true, modelClass.getMethod("isEnabled").invoke(decoded));
                Assertions.assertEquals(42, modelClass.getMethod("getCount").invoke(decoded));
                Assertions.assertEquals(2147483648L, modelClass.getMethod("getTotal").invoke(decoded));
                Assertions.assertNull(modelClass.getMethod("isNullableEnabled").invoke(decoded));
            }
        }
    }

    @org.junit.jupiter.api.Test
    public void boxedEncodedBooleanAloneEmitsReader() throws Exception {
        ObjectSchema schema = object("BoxedEncodedBoolean", null);
        BooleanSchema booleanSchema = new BooleanSchema();
        booleanSchema.setType(Schema.AllSchemaTypes.BOOLEAN);
        booleanSchema.setEncode("string");
        Property nullable = property("enabled", booleanSchema);
        nullable.setNullable(true);
        schema.getProperties().add(nullable);

        ClientModel model = ModelMapper.getInstance().map(schema);
        compileModels(model);
        try (
            URLClassLoader loader
                = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader());
            JsonReader reader = JsonProviders.createReader("{\"enabled\":\"FaLsE\"}")) {
            Class<?> modelClass = loader.loadClass(model.getFullName());
            Object decoded = modelClass.getMethod("fromJson", JsonReader.class).invoke(null, reader);
            Assertions.assertEquals(false, modelClass.getMethod("isEnabled").invoke(decoded));
        }
    }

    @org.junit.jupiter.api.Test
    public void generatedModelTestsIncludeRequiredEncodedBooleans() throws Exception {
        new MockUnitJavagen() {
            @Override
            @SuppressWarnings("unchecked")
            public <T> T getValue(String key, IOExceptionCheckedFunction<String, T> converter) {
                return "required-fields-as-ctor-args".equals(key) ? (T) Boolean.TRUE : super.getValue(key, converter);
            }
        };
        JavaSettings.clear();
        ObjectSchema schema = object("EncodedValues", null);
        BooleanSchema encodedBoolean = new BooleanSchema();
        encodedBoolean.setType(Schema.AllSchemaTypes.BOOLEAN);
        encodedBoolean.setEncode("string");
        Property encoded = property("enabled", encodedBoolean);
        encoded.setRequired(true);
        schema.getProperties().add(encoded);
        ClientModel model = ModelMapper.getInstance().map(schema);
        String modelSource = compileModels(model);
        Assertions.assertTrue(modelSource.contains("Missing required property: enabled"), modelSource);

        JavaFile test = new JavaFile("EncodedValuesTests.java");
        String testPackage = model.getPackage() + ".generated";
        test.declarePackage(testPackage);
        ModelTestTemplate.getInstance()
            .write(new ModelTestTemplate.ModelUnitTestInfo("EncodedValuesTests", model), test);
        String source = test.getContents().toString();
        Assertions.assertTrue(source.contains("\\\"enabled\\\":\\\""), source);
        Assertions.assertTrue(source.contains("model.isEnabled()"), source);
        Path testPath = compilationDirectory.resolve("EncodedValuesTests.java");
        Files.writeString(testPath, source);
        ByteArrayOutputStream diagnostics = new ByteArrayOutputStream();
        String classpath
            = System.getProperty("java.class.path") + System.getProperty("path.separator") + compilationDirectory;
        Assertions.assertEquals(0,
            ToolProvider.getSystemJavaCompiler()
                .run(null, diagnostics, diagnostics, "-classpath", classpath, "-d", compilationDirectory.toString(),
                    testPath.toString()),
            diagnostics.toString(StandardCharsets.UTF_8));
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            Class<?> generatedTest = loader.loadClass(testPackage + ".EncodedValuesTests");
            Object instance = generatedTest.getConstructor().newInstance();
            generatedTest.getMethod("testDeserialize").invoke(instance);
            generatedTest.getMethod("testSerialize").invoke(instance);
        }
    }

    @ParameterizedTest
    @CsvSource({ ",true", ",false", "lite,true", "lite,false", "premium,true", "premium,false" })
    public void mergePatchModelsAreOnlyGeneratedForNonFluentInput(String fluent, boolean input) {
        new MockUnitJavagen() {
            @Override
            @SuppressWarnings("unchecked")
            public <T> T getValue(String key, IOExceptionCheckedFunction<String, T> converter) {
                if ("fluent".equals(key)) {
                    return (T) fluent;
                }
                return "stream-style-serialization".equals(key) ? (T) Boolean.TRUE : super.getValue(key, converter);
            }
        };
        JavaSettings.clear();
        ObjectSchema schema = object("MergePatchModel", null);
        schema.setUsage(input
            ? Set.of(SchemaContext.INPUT, SchemaContext.OUTPUT, SchemaContext.PUBLIC, SchemaContext.JSON_MERGE_PATCH)
            : Set.of(SchemaContext.OUTPUT, SchemaContext.PUBLIC, SchemaContext.JSON_MERGE_PATCH));
        Property value = property("value", new StringSchema());
        value.setRequired(true);
        schema.getProperties().add(value);

        ClientModel model = ModelMapper.getInstance().map(schema);
        boolean mergePatch = fluent == null && input;
        Assertions.assertEquals(mergePatch,
            model.getImplementationDetails().getUsages().contains(ImplementationDetails.Usage.JSON_MERGE_PATCH));
        Assertions.assertEquals(!mergePatch, model.getProperties().get(0).isRequired());

        JavaFile file = new JavaFile("MergePatchModel.java");
        StreamSerializationModelTemplate.getInstance().write(model, file);
        String generated = file.getContents().toString();
        Assertions.assertEquals(mergePatch, generated.contains("updatedProperties"), generated);
        Assertions.assertEquals(mergePatch, generated.contains("JsonMergePatchHelper"), generated);
        Assertions.assertEquals(mergePatch, generated.contains("toJsonMergePatch"), generated);
    }

    @ParameterizedTest
    @org.junit.jupiter.params.provider.ValueSource(booleans = { false, true })
    public void mapsSseSchemasIndependentlyWithCanonicalCacheReuse(boolean eventFirst) {
        SchemaContext sseContext = SchemaContext.fromValue("sse");
        ObjectSchema baseSchema = object("EventsEvent", null);
        baseSchema.setUsage(Set.of(SchemaContext.OUTPUT, SchemaContext.PUBLIC, sseContext));
        ObjectSchema eventSchema = object("UpdateStreamEvent", null);
        eventSchema.setUsage(Set.of(SchemaContext.OUTPUT, SchemaContext.PUBLIC, sseContext));
        Relations children = new Relations();
        children.setImmediate(List.of(eventSchema));
        children.setAll(List.of(eventSchema));
        baseSchema.setChildren(children);
        Relations parents = new Relations();
        parents.setImmediate(List.of(baseSchema));
        parents.setAll(List.of(baseSchema));
        eventSchema.setParents(parents);
        ModelMapper mapper = ModelMapper.getInstance();
        Assertions.assertTrue(Assertions.assertThrows(IllegalStateException.class, () -> mapper.map(baseSchema))
            .getMessage()
            .contains("without its rendering metadata"));
        SseSchemaMetadata baseMetadata = new SseSchemaMetadata();
        baseMetadata.setStreamName("Events");
        baseSchema.setSseMetadata(baseMetadata);
        SseSchemaMetadata eventMetadata = new SseSchemaMetadata();
        eventMetadata.setStreamName("Events");
        eventMetadata.setEventName("update");
        eventSchema.setSseMetadata(eventMetadata);
        ClientModel first = mapper.map(eventFirst ? eventSchema : baseSchema);
        ClientModel base = mapper.map(baseSchema);
        ClientModel mappedEvent = mapper.map(eventSchema);
        List<ClientModel> models = List.of(base, mappedEvent);

        Assertions.assertSame(eventFirst ? mappedEvent : base, first);
        Assertions.assertSame(mappedEvent, base.getDerivedModels().get(0));
        Assertions.assertSame(base, mapper.map(baseSchema));
        Assertions.assertSame(mappedEvent, mapper.map(eventSchema));

        Assertions.assertEquals("sse", ImplementationDetails.Usage.fromValue("sse").value());
        Assertions.assertEquals(2, models.size());
        Assertions.assertTrue(models.stream()
            .allMatch(model -> model.getImplementationDetails()
                .getUsages()
                .contains(ImplementationDetails.Usage.fromSchemaContext(sseContext))));
        Assertions.assertTrue(models.stream().allMatch(model -> model.getSseMetadata() != null));
        Assertions.assertSame(base, mapper.map(baseSchema));
        baseMetadata.setStreamName("ConflictingEvents");
        Assertions.assertTrue(Assertions.assertThrows(IllegalStateException.class, () -> mapper.map(baseSchema))
            .getMessage()
            .contains("Conflicting SSE rendering"));

        ObjectSchema otherBase = object("EventsEvent", null);
        otherBase.setUsage(baseSchema.getUsage());
        otherBase.setSseMetadata(baseMetadata);
        Assertions.assertTrue(Assertions.assertThrows(IllegalStateException.class, () -> mapper.map(otherBase))
            .getMessage()
            .contains("existing ModelMapper cache entry"));
    }

    @org.junit.jupiter.api.Test
    public void mappedSseMetadataDoesNotRetainCodeModelGraphs() {
        for (Class<?> metadataType : List.of(ClientMethodSseMetadata.class, SseModelMetadata.class)) {
            Assertions.assertTrue(
                java.util.Arrays.stream(metadataType.getDeclaredFields())
                    .noneMatch(field -> field.getType().getPackageName().contains(".extension.model.codemodel")),
                metadataType.getName());
        }
    }

    @ParameterizedTest
    @CsvSource({
        "1,false,false,false,false",
        "1,true,false,false,false",
        "2,false,false,false,false",
        "2,true,false,false,false",
        "1,false,true,false,false",
        "1,true,true,false,false",
        "2,false,true,false,false",
        "2,true,true,false,false",
        "1,false,true,true,false",
        "1,true,true,true,false",
        "1,false,true,false,true",
        "1,true,true,false,true",
        "1,false,true,true,true",
        "1,true,true,true,true" })
    public void untaggedIntermediatesDoNotSelectDiscriminatorValues(int depth, boolean shareJsonCode,
        boolean crossPackage, boolean taggedParent, boolean xml) throws Exception {
        configureJsonSharing(shareJsonCode);
        ObjectSchema root = object("PetBase", null);
        discriminator(root, "kind");
        root.getProperties().add(property("name", new StringSchema()));
        ObjectSchema parent = root;
        for (int i = 0; i < depth; i++) {
            parent = object("Mammal" + i, parent);
            if (i == 0) {
                parent.getProperties().add(property("coat", new StringSchema()));
            }
        }
        if (taggedParent) {
            parent = object("Feline", parent);
            parent.setDiscriminatorValue("feline");
            parent.getLanguage().getJava().setNamespace("com.azure.feline");
        }
        ObjectSchema cat = object("Cat", parent);
        if (crossPackage) {
            cat.getLanguage().getJava().setNamespace("com.azure.cat");
        }
        cat.setDiscriminatorValue("cat");
        cat.getProperties().add(property("kind", constant("cat")));
        cat.getProperties().add(property("sound", new StringSchema()));
        if (xml) {
            configureXml(root);
        }

        ClientModel mappedRoot = ModelMapper.getInstance().map(root);
        ClientModel mappedCat = ClientModels.getInstance().getModel("Cat");
        Assertions.assertEquals("\"cat\"", mappedCat.getPolymorphicDiscriminator().getDefaultValue());
        Assertions.assertTrue(mappedCat.getParentPolymorphicDiscriminators().isEmpty());
        ClientModel intermediate = mappedRoot.getDerivedModels().get(0);
        Assertions.assertNull(intermediate.getPolymorphicDiscriminatorName());
        Assertions.assertTrue(intermediate.getParentPolymorphicDiscriminators().isEmpty());

        String rootSource = compileModels(mappedRoot);
        Assertions.assertTrue(rootSource.contains("\"cat\".equals(discriminatorValue)"), rootSource);
        Assertions.assertFalse(rootSource.contains("\"Mammal0\".equals(discriminatorValue)"), rootSource);
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            Object deserialized = assertRoundTrip(loader, mappedRoot, mappedCat,
                Map.of("kind", "cat", "name", "Milo", "coat", "tabby", "sound", "meow"));
            Assertions.assertEquals("tabby", deserialized.getClass().getMethod("getCoat").invoke(deserialized));
            Assertions.assertEquals("meow", deserialized.getClass().getMethod("getSound").invoke(deserialized));
            if (taggedParent) {
                assertRoundTrip(loader, mappedRoot, ClientModels.getInstance().getModel("Feline"),
                    Map.of("kind", "feline", "name", "Milo", "coat", "tabby"));
            }
        }
    }

    @ParameterizedTest
    @CsvSource({
        "0,0,false,false,false",
        "0,0,true,false,false",
        "1,0,false,false,false",
        "1,0,true,false,false",
        "2,0,false,false,false",
        "2,0,true,false,false",
        "0,1,false,false,false",
        "0,1,true,false,false",
        "0,2,false,false,false",
        "0,2,true,false,false",
        "1,1,false,false,false",
        "1,1,true,false,false",
        "1,2,false,false,false",
        "1,2,true,false,false",
        "2,1,false,false,false",
        "2,1,true,false,false",
        "2,2,false,false,false",
        "2,2,true,false,false",
        "0,0,false,true,false",
        "0,0,true,true,false",
        "1,0,false,true,false",
        "1,0,true,true,false",
        "0,1,false,true,false",
        "0,1,true,true,false",
        "1,1,false,true,false",
        "1,1,true,true,false",
        "1,0,false,false,true",
        "1,0,true,false,true",
        "1,1,false,false,true",
        "1,1,true,false,true",
        "1,0,false,true,true",
        "1,0,true,true,true",
        "1,1,false,true,true",
        "1,1,true,true,true" })
    public void nestedDiscriminatorsCrossUntaggedIntermediates(int before, int after, boolean shareJsonCode,
        boolean xml, boolean crossPackage) throws Exception {
        configureJsonSharing(shareJsonCode);
        Map<String, String> expected = new LinkedHashMap<>(
            Map.of("kind", "message", "role", "assistant", "name", "root", "body", "hello", "answer", "42"));
        ObjectSchema root = object("Base", null);
        discriminator(root, "kind");
        root.getProperties().add(property("name", new StringSchema()));
        ObjectSchema parent = root;
        for (int i = 0; i < before; i++) {
            parent = object("Before" + i, parent);
            parent.getProperties().add(property("before" + i, new StringSchema()));
            expected.put("before" + i, "before" + i);
        }
        ObjectSchema message = object("Message", parent);
        message.setDiscriminatorValue("message");
        discriminator(message, "role");
        Property kind = property("kind", constant("message"));
        kind.setRequired(true);
        message.getProperties().add(kind);
        message.getProperties().add(property("body", new StringSchema()));
        parent = message;
        for (int i = 0; i < after; i++) {
            parent = object("After" + i, parent);
            parent.getProperties().add(property("after" + i, new StringSchema()));
            expected.put("after" + i, "after" + i);
        }
        ObjectSchema assistant = object("Assistant", parent);
        if (crossPackage) {
            message.getLanguage().getJava().setNamespace("com.azure.message");
            assistant.getLanguage().getJava().setNamespace("com.azure.assistant");
        }
        assistant.setDiscriminatorValue("assistant");
        Property role = property("role", constant("assistant"));
        role.setRequired(true);
        assistant.getProperties().add(role);
        assistant.getProperties().add(property("answer", new StringSchema()));
        if (xml) {
            configureXml(root);
        }

        ClientModel mappedRoot = ModelMapper.getInstance().map(root);
        ClientModel mapped = ClientModels.getInstance().getModel("Assistant");
        compileModels(mappedRoot);
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            Object deserialized = assertRoundTrip(loader, mappedRoot, mapped, expected);
            Assertions.assertEquals("message", deserialized.getClass().getMethod("getKind").invoke(deserialized));
            Assertions.assertEquals("assistant", deserialized.getClass().getMethod("getRole").invoke(deserialized));
            expected.remove("answer");
            for (int i = 0; i < after; i++) {
                expected.remove("after" + i);
            }
            expected.put("role", "unknown");
            assertRoundTrip(loader, mappedRoot, ClientModels.getInstance().getModel("Message"), expected);
            Map<String, String> beforeProperties = new LinkedHashMap<>(Map.of("kind", "unknown", "name", "root"));
            for (int i = 0; i < before; i++) {
                beforeProperties.put("before" + i, "before" + i);
                ClientModel intermediate = ClientModels.getInstance().getModel("Before" + i);
                Object value = assertRoundTrip(loader, intermediate, intermediate, beforeProperties);
                Assertions.assertEquals("unknown", value.getClass().getMethod("getKind").invoke(value));
                Map<String, String> knownProperties = new LinkedHashMap<>(beforeProperties);
                knownProperties.put("kind", "message");
                assertRoundTrip(loader, intermediate, intermediate, knownProperties);
            }
            Map<String, String> afterProperties = new LinkedHashMap<>(expected);
            for (int i = 0; i < after; i++) {
                afterProperties.put("after" + i, "after" + i);
                ClientModel intermediate = ClientModels.getInstance().getModel("After" + i);
                Object value = assertRoundTrip(loader, intermediate, intermediate, afterProperties);
                Assertions.assertEquals("unknown", value.getClass().getMethod("getRole").invoke(value));
                Map<String, String> knownProperties = new LinkedHashMap<>(afterProperties);
                knownProperties.put("role", "assistant");
                assertRoundTrip(loader, intermediate, intermediate, knownProperties);
            }
            assertRoundTrip(loader, mappedRoot, mappedRoot, Map.of("kind", "assistant", "name", "root"));
        }
        Assertions.assertEquals("role", mapped.getPolymorphicDiscriminatorName());
        Assertions.assertEquals(1, mapped.getParentPolymorphicDiscriminators().size());
        Assertions.assertEquals("kind", mapped.getParentPolymorphicDiscriminators().get(0).getSerializedName());
        Assertions.assertEquals("\"message\"", mapped.getParentPolymorphicDiscriminators().get(0).getDefaultValue());
    }

    @ParameterizedTest
    @CsvSource({ "false,false", "false,true", "true,false", "true,true" })
    public void optionalInheritedDiscriminatorWithReadOnlyConstructorFlag(boolean shareJsonCode,
        boolean constructorArgs) throws Exception {
        configureSettings(Map.of("share-jsonserializable-code", shareJsonCode, "required-fields-as-ctor-args",
            constructorArgs, "include-read-only-in-constructor-args", true));
        ObjectSchema root = object("PetBase", null);
        discriminator(root, "kind");
        Property name = property("name", new StringSchema());
        name.setRequired(true);
        root.getProperties().add(name);
        ObjectSchema intermediate = object("Mammal", root);
        Property coat = property("coat", new StringSchema());
        coat.setRequired(true);
        intermediate.getProperties().add(coat);
        ObjectSchema cat = object("Cat", intermediate);
        cat.setDiscriminatorValue("cat");

        ClientModel mappedRoot = ModelMapper.getInstance().map(root);
        ClientModel mappedIntermediate = ClientModels.getInstance().getModel("Mammal");
        compileModels(mappedRoot);
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            assertRoundTrip(loader, mappedRoot, ClientModels.getInstance().getModel("Cat"),
                Map.of("kind", "cat", "name", "Milo", "coat", "tabby"));
            assertRoundTrip(loader, mappedIntermediate, mappedIntermediate,
                Map.of("kind", "unknown", "name", "Milo", "coat", "tabby"));
        }
    }

    @ParameterizedTest
    @CsvSource({
        "false,false,false",
        "false,false,true",
        "false,true,false",
        "false,true,true",
        "true,false,false",
        "true,false,true",
        "true,true,false",
        "true,true,true" })
    public void ordinaryAncestorDiscriminatorIsReconciled(boolean shareJsonCode, boolean constructorArgs,
        boolean includeReadOnly) throws Exception {
        configureSettings(Map.of("share-jsonserializable-code", shareJsonCode, "required-fields-as-ctor-args",
            constructorArgs, "include-read-only-in-constructor-args", includeReadOnly));
        ObjectSchema plain = object("Plain", null);
        Property kind = property("kind", new StringSchema());
        kind.setRequired(true);
        plain.getProperties().add(kind);
        ObjectSchema root = object("Base", plain);
        discriminator(root, "kind");
        ObjectSchema intermediate = object("Untagged", root);
        Property extra = property("extra", new StringSchema());
        extra.setRequired(true);
        intermediate.getProperties().add(extra);
        ObjectSchema cat = object("Cat", intermediate);
        cat.setDiscriminatorValue("cat");

        compileModels(ModelMapper.getInstance().map(plain));
        ClientModel mappedRoot = ClientModels.getInstance().getModel("Base");
        ClientModel mappedIntermediate = ClientModels.getInstance().getModel("Untagged");
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            assertRoundTrip(loader, mappedRoot, ClientModels.getInstance().getModel("Cat"),
                Map.of("kind", "cat", "extra", "value"));
            Object value = assertRoundTrip(loader, mappedIntermediate, mappedIntermediate,
                Map.of("kind", "unknown", "extra", "value"));
            Assertions.assertEquals("unknown", value.getClass().getMethod("getKind").invoke(value));
            if (constructorArgs) {
                Assertions.assertNotNull(value.getClass().getConstructor(String.class, String.class));
            }
        }
    }

    @ParameterizedTest
    @ValueSource(booleans = { false, true })
    public void inheritedEnumDiscriminatorImportsItsType(boolean shareJsonCode) throws Exception {
        configureJsonSharing(shareJsonCode);
        SealedChoiceSchema kind = new SealedChoiceSchema();
        kind.setType(Schema.AllSchemaTypes.SEALED_CHOICE);
        kind.setLanguage(language("Kind"));
        kind.getLanguage().getJava().setNamespace("com.azure.shared");
        StringSchema string = new StringSchema();
        string.setType(Schema.AllSchemaTypes.STRING);
        kind.setChoiceType(string);
        for (String tag : List.of("cat", "dog")) {
            ChoiceValue choice = new ChoiceValue();
            choice.setValue(tag);
            choice.setLanguage(language(tag));
            kind.getChoices().add(choice);
        }
        ObjectSchema root = object("EnumBase", null);
        Property discriminatorProperty = property("kind", kind);
        discriminatorProperty.setIsDiscriminator(true);
        Discriminator discriminator = new Discriminator();
        discriminator.setProperty(discriminatorProperty);
        root.setDiscriminator(discriminator);
        ObjectSchema intermediate = object("EnumIntermediate", root);
        intermediate.getProperties().add(property("extra", new StringSchema()));
        ObjectSchema cat = object("EnumCat", intermediate);
        cat.setDiscriminatorValue("cat");
        ClientModel mappedRoot = ModelMapper.getInstance().map(root);
        ClientModel mappedIntermediate = ClientModels.getInstance().getModel("EnumIntermediate");
        EnumType enumType = Assertions.assertInstanceOf(EnumType.class, Mappers.getSealedChoiceMapper().map(kind));
        String enumFullName = enumType.getPackage() + "." + enumType.getName();
        Assertions.assertTrue(root.getProperties().isEmpty());
        Assertions.assertFalse(mappedRoot.getImports().contains(enumFullName));
        compileModels(mappedRoot, enumType);
        String intermediateSource = Files.readString(compilationDirectory.resolve("EnumIntermediate.java"));
        Assertions.assertTrue(intermediateSource.contains("import " + enumFullName + ";"));
        try (URLClassLoader loader
            = new URLClassLoader(new URL[] { compilationDirectory.toUri().toURL() }, getClass().getClassLoader())) {
            assertRoundTrip(loader, mappedRoot, ClientModels.getInstance().getModel("EnumCat"),
                Map.of("kind", "cat", "extra", "value"));
            assertRoundTrip(loader, mappedIntermediate, mappedIntermediate, Map.of("kind", "dog", "extra", "value"));
        }
    }

    private static void configureJsonSharing(boolean shareJsonCode) {
        configureSettings(Map.of("share-jsonserializable-code", shareJsonCode));
    }

    private static void configureSettings(Map<String, Boolean> settings) {
        new MockUnitJavagen() {
            @Override
            @SuppressWarnings("unchecked")
            public <T> T getValue(String key, IOExceptionCheckedFunction<String, T> converter) {
                return settings.containsKey(key) ? (T) settings.get(key) : super.getValue(key, converter);
            }
        };
        JavaSettings.clear();
    }

    private static void configureXml(ObjectSchema model) {
        model.setSerializationFormats(Set.of("xml"));
        if (model.getDiscriminator() != null) {
            XmlSerializationFormat xml = new XmlSerializationFormat();
            xml.setAttribute(true);
            SerializationFormats serialization = new SerializationFormats();
            serialization.setXml(xml);
            model.getDiscriminator().getProperty().setSerialization(serialization);
        }
        for (Schema child : model.getChildren().getImmediate()) {
            configureXml((ObjectSchema) child);
        }
    }

    private static Object assertRoundTrip(URLClassLoader loader, ClientModel root, ClientModel expectedModel,
        Map<String, String> expected) throws Exception {
        if (root.isUsedInXml()) {
            return assertXmlRoundTrip(loader, root, expectedModel, expected);
        }
        ByteArrayOutputStream input = new ByteArrayOutputStream();
        try (JsonWriter writer = JsonProviders.createWriter(input)) {
            writer.writeMap(expected, JsonWriter::writeString);
        }
        Object deserialized;
        try (JsonReader reader = JsonProviders.createReader(input.toString(StandardCharsets.UTF_8))) {
            deserialized
                = loader.loadClass(root.getFullName()).getMethod("fromJson", JsonReader.class).invoke(null, reader);
        }
        Assertions.assertEquals(expectedModel.getFullName(), deserialized.getClass().getName());
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        try (JsonWriter writer = JsonProviders.createWriter(output)) {
            writer.writeJson((JsonSerializable<?>) deserialized);
        }
        String serialized = output.toString(StandardCharsets.UTF_8);
        for (String key : expected.keySet()) {
            String field = "\"" + key + "\":";
            Assertions.assertEquals(serialized.indexOf(field), serialized.lastIndexOf(field), serialized);
        }
        try (JsonReader reader = JsonProviders.createReader(serialized)) {
            Assertions.assertEquals(expected, reader.readMap(JsonReader::getString));
        }
        return deserialized;
    }

    private static Object assertXmlRoundTrip(URLClassLoader loader, ClientModel root, ClientModel expectedModel,
        Map<String, String> expected) throws Exception {
        ByteArrayOutputStream input = new ByteArrayOutputStream();
        try (XmlWriter writer = XmlWriter.toStream(input)) {
            writer.writeStartElement(root.getXmlName());
            for (String discriminator : List.of("kind", "role")) {
                if (expected.containsKey(discriminator)) {
                    writer.writeStringAttribute(discriminator, expected.get(discriminator));
                }
            }
            for (Map.Entry<String, String> field : expected.entrySet()) {
                if (!"kind".equals(field.getKey()) && !"role".equals(field.getKey())) {
                    writer.writeStringElement(field.getKey(), field.getValue());
                }
            }
            writer.writeEndElement();
        }
        Object deserialized;
        try (XmlReader reader = XmlReader.fromBytes(input.toByteArray())) {
            deserialized
                = loader.loadClass(root.getFullName()).getMethod("fromXml", XmlReader.class).invoke(null, reader);
        }
        Assertions.assertEquals(expectedModel.getFullName(), deserialized.getClass().getName());
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        try (XmlWriter writer = XmlWriter.toStream(output)) {
            writer.writeXml((XmlSerializable<?>) deserialized, root.getXmlName());
        }
        try (XmlReader reader = XmlReader.fromBytes(output.toByteArray())) {
            Map<String, String> actual = reader.readObject(root.getXmlName(), objectReader -> {
                Map<String, String> fields = new LinkedHashMap<>();
                for (String discriminator : List.of("kind", "role")) {
                    String value = objectReader.getStringAttribute(null, discriminator);
                    if (value != null) {
                        fields.put(discriminator, value);
                    }
                }
                while (objectReader.nextElement() != XmlToken.END_ELEMENT) {
                    String name = objectReader.getElementName().getLocalPart();
                    Assertions.assertNull(fields.put(name, objectReader.getStringElement()), name);
                }
                return fields;
            });
            Assertions.assertEquals(expected, actual);
        }
        return deserialized;
    }

    private String compileModels(ClientModel root, EnumType... enums) throws Exception {
        List<String> arguments = new ArrayList<>(
            List.of("-classpath", System.getProperty("java.class.path"), "-d", compilationDirectory.toString()));
        List<JavaFile> modelFiles = new ArrayList<>();
        for (EnumType enumType : enums) {
            JavaFile file = new JavaFile(enumType.getName() + ".java");
            file.declarePackage(enumType.getPackage());
            EnumTemplate.getInstance().write(enumType, file);
            Path path = compilationDirectory.resolve(enumType.getName() + ".java");
            Files.writeString(path, file.getContents().toString());
            arguments.add(path.toString());
        }
        String rootSource = null;
        for (ClientModel model : ClientModels.getInstance().getModels()) {
            JavaFile file = new JavaFile(model.getName() + ".java");
            file.declarePackage(model.getPackage());
            StreamSerializationModelTemplate.getInstance().write(model, file);
            modelFiles.add(file);
            String source = file.getContents().toString();
            if (model == root) {
                rootSource = source;
            }
            Path path = compilationDirectory.resolve(model.getName() + ".java");
            Files.writeString(path, source);
            arguments.add(path.toString());
        }
        Set<ClientUtilitiesTemplate.UtilityMethod> methods = ClientUtilitiesTemplate.getUsedMethods(modelFiles);
        if (!methods.isEmpty()) {
            String className = ClientUtilitiesTemplate.getClassName();
            String qualifiedName = ClientUtilitiesTemplate.getFullClassName();
            JavaFile file = new JavaFile(className + ".java");
            file.declarePackage(qualifiedName.substring(0, qualifiedName.lastIndexOf('.')));
            ClientUtilitiesTemplate.write(methods, file);
            Path path = compilationDirectory.resolve(className + ".java");
            Files.writeString(path, file.getContents().toString());
            arguments.add(path.toString());
        }
        ByteArrayOutputStream diagnostics = new ByteArrayOutputStream();
        Assertions.assertEquals(0,
            ToolProvider.getSystemJavaCompiler().run(null, diagnostics, diagnostics, arguments.toArray(new String[0])),
            diagnostics.toString(StandardCharsets.UTF_8));
        return rootSource;
    }

    private static ObjectSchema object(String name, ObjectSchema parent) {
        ObjectSchema schema = new ObjectSchema();
        schema.setType(Schema.AllSchemaTypes.OBJECT);
        schema.setLanguage(language(name));
        schema.setUsage(Set.of(SchemaContext.INPUT, SchemaContext.OUTPUT, SchemaContext.PUBLIC));
        schema.setChildren(new Relations());
        schema.getChildren().setImmediate(new ArrayList<>());
        schema.getChildren().setAll(new ArrayList<>());
        schema.setParents(new Relations());
        schema.getParents().setImmediate(new ArrayList<>());
        schema.getParents().setAll(new ArrayList<>());
        if (parent != null) {
            schema.getParents().getImmediate().add(parent);
            schema.getParents().getAll().add(parent);
            schema.getParents().getAll().addAll(parent.getParents().getAll());
            parent.getChildren().getImmediate().add(schema);
            parent.getChildren().getAll().add(schema);
            for (Schema ancestor : parent.getParents().getAll()) {
                ((ObjectSchema) ancestor).getChildren().getAll().add(schema);
            }
        }
        return schema;
    }

    private static void discriminator(ObjectSchema schema, String name) {
        Property property = property(name, new StringSchema());
        property.setIsDiscriminator(true);
        Discriminator discriminator = new Discriminator();
        discriminator.setProperty(property);
        schema.setDiscriminator(discriminator);
    }

    private static Property property(String name, Schema schema) {
        if (schema instanceof StringSchema) {
            schema.setType(Schema.AllSchemaTypes.STRING);
        }
        Property property = new Property();
        property.setLanguage(language(name));
        property.setSerializedName(name);
        property.setSchema(schema);
        return property;
    }

    private static ConstantSchema constant(String value) {
        ConstantSchema schema = new ConstantSchema();
        schema.setType(Schema.AllSchemaTypes.CONSTANT);
        StringSchema string = new StringSchema();
        string.setType(Schema.AllSchemaTypes.STRING);
        schema.setValueType(string);
        ConstantValue constant = new ConstantValue();
        constant.setValue(value);
        schema.setValue(constant);
        return schema;
    }

    private static Languages language(String name) {
        Languages languages = new Languages();
        Language language = new Language();
        language.setName(name);
        languages.setDefault(language);
        languages.setJava(language);
        return languages;
    }
}
