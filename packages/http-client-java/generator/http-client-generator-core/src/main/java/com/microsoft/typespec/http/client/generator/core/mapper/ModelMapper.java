// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.mapper;

import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ArraySchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.DictionarySchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Language;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Languages;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ObjectSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Property;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Schema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SchemaContext;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SseSchemaMetadata;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.XmlSerializationFormat;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ApiMetadata;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModel;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModelProperty;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModelPropertyReference;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModels;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ExternalPackage;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.IType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ImplementationDetails;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.SseModelMetadata;
import com.microsoft.typespec.http.client.generator.core.util.CodeNamer;
import com.microsoft.typespec.http.client.generator.core.util.SchemaUtil;
import com.microsoft.typespec.http.client.generator.core.util.SseUtil;
import io.clientcore.core.utils.CoreUtils;
import java.util.ArrayList;
import java.util.Collection;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.ListIterator;
import java.util.Objects;
import java.util.Set;
import java.util.function.Function;
import java.util.stream.Collectors;
import java.util.stream.Stream;

public class ModelMapper implements IMapper<ObjectSchema, ClientModel>, NeedsPlainObjectCheck {
    private static final ModelMapper INSTANCE = new ModelMapper();
    private final ClientModels serviceModels = ClientModels.getInstance();

    private final static String PROPERTY_NAME_ADDITIONAL_PROPERTIES = "additionalProperties";

    protected ModelMapper() {
    }

    public static ModelMapper getInstance() {
        return INSTANCE;
    }

    @Override
    public ClientModel map(ObjectSchema compositeType) {
        JavaSettings settings = JavaSettings.getInstance();
        ObjectMapper objectMapper = Mappers.getObjectMapper();

        ClassType modelType = objectMapper.map(compositeType);
        String modelName = modelType.getName();
        ClientModel result = serviceModels.getModel(modelType.getName());
        boolean sseModel = compositeType.getUsage() != null && compositeType.getUsage().contains(SchemaContext.SSE);
        SseModelMetadata sseMetadata = sseModel ? getSseModelMetadata(compositeType, modelType) : null;
        if (sseModel
            && result != null
            && (result.getType() != modelType || !result.hasUsage(ImplementationDetails.Usage.SSE))) {
            throw new IllegalStateException("SSE schema '" + modelType.getFullName()
                + "' conflicts with the existing ModelMapper cache entry '" + result.getFullName() + "'.");
        }
        if (sseModel && result != null && !sseMetadata.equals(result.getSseMetadata())) {
            throw new IllegalStateException(
                "Conflicting SSE rendering information for schema '" + modelType.getFullName() + "'.");
        }
        if (result == null && !isPlainObject(compositeType)) {
            Set<ImplementationDetails.Usage> usages = SchemaUtil.mapSchemaContext(compositeType.getUsage());
            if (isPredefinedModel(modelType)) {
                // TODO (weidxu): a more consistent handling of external model for all data-plane
                if (settings.isAzureV1() && !settings.isDataPlaneClient()) {
                    return result;
                } else {
                    usages = new LinkedHashSet<>(usages);
                    usages.add(ImplementationDetails.Usage.EXTERNAL);
                }
            }

            if (usages.contains(ImplementationDetails.Usage.JSON_MERGE_PATCH)
                && (settings.isFluent() || !usages.contains(ImplementationDetails.Usage.INPUT))) {
                // JSON merge patch models are only supported for non-Fluent input models.
                usages.remove(ImplementationDetails.Usage.JSON_MERGE_PATCH);
            }

            ClientModel.Builder builder = new ClientModel.Builder().name(modelName)
                .packageName(modelType.getPackage())
                .type(modelType)
                .stronglyTypedHeader(compositeType.isStronglyTypedHeader())
                .usedInXml(SchemaUtil.treatAsXml(compositeType))
                .serializationFormats(compositeType.getSerializationFormats())
                .implementationDetails(new ImplementationDetails.Builder().usages(usages).build());
            if (sseModel) {
                builder.sseMetadata(sseMetadata);
            }

            boolean isPolymorphic
                = compositeType.getDiscriminator() != null || compositeType.getDiscriminatorValue() != null;
            builder.polymorphic(isPolymorphic);

            Set<String> modelImports = new LinkedHashSet<>();

            String parentModelName = null;
            boolean hasAdditionalProperties = false;
            List<ObjectSchema> parentsNeedFlatten = List.of();
            if (compositeType.getParents() != null && compositeType.getParents().getImmediate() != null) {
                hasAdditionalProperties
                    = compositeType.getParents().getImmediate().stream().anyMatch(s -> s instanceof DictionarySchema);

                ParentSchemaInfo parentSchemaInfo = getParentSchemaInfo(compositeType);
                if (parentSchemaInfo.hasParentSchema()) {
                    parentsNeedFlatten = parentSchemaInfo.getFlattenedParentSchemas();

                    ClassType parentType = objectMapper.map(parentSchemaInfo.getParentSchema());
                    parentModelName = parentType.getName();
                    modelImports.add(parentType.getPackage() + "." + parentModelName);
                }
            }
            builder.parentModelName(parentModelName);

            List<Property> compositeTypeProperties = compositeType.getProperties()
                .stream()
                .filter(p -> !p.isIsDiscriminator())
                .collect(Collectors.toList());
            if (!parentsNeedFlatten.isEmpty()) {
                // Take properties from base class of multiple inheritance as properties of this class.
                for (ObjectSchema parent : parentsNeedFlatten) {
                    compositeTypeProperties.addAll(parent.getProperties()
                        .stream()
                        .filter(p -> !p.isIsDiscriminator())
                        .collect(Collectors.toList()));
                    if (parent.getParents() != null) {
                        compositeTypeProperties.addAll(parent.getParents()
                            .getAll()
                            .stream()
                            .filter(s -> s instanceof ObjectSchema)
                            .flatMap(s -> ((ObjectSchema) s).getProperties().stream())
                            .filter(p -> !p.isIsDiscriminator())
                            .collect(Collectors.toList()));
                    }
                }
            }
            for (Property autoRestProperty : compositeTypeProperties) {
                IType propertyType = Mappers.getSchemaMapper().map(autoRestProperty.getSchema());
                if (!autoRestProperty.isRequired()) {
                    propertyType = propertyType.asNullable();
                }
                propertyType.addImportsTo(modelImports, false);

                IType propertyClientType = Mappers.getSchemaMapper().map(autoRestProperty.getSchema()).getClientType();
                propertyClientType.addImportsTo(modelImports, false);
            }

            boolean compositeTypeUsedWithXml = SchemaUtil.treatAsXml(compositeType);
            if (!compositeTypeProperties.isEmpty()) {
                if (compositeTypeUsedWithXml) {
                    modelImports.add("com.fasterxml.jackson.dataformat.xml.annotation.JacksonXmlRootElement");

                    if (compositeTypeProperties.stream().anyMatch(p -> p.getSchema() instanceof ArraySchema)) {
                        modelImports.add(ArrayList.class.getName());
                    }

                    if (compositeTypeProperties.stream().anyMatch(p -> {
                        if (p.getSchema().getSerialization() == null
                            || p.getSchema().getSerialization().getXml() == null) {
                            return false;
                        }

                        XmlSerializationFormat xmlSchema = p.getSchema().getSerialization().getXml();
                        return xmlSchema.isAttribute() || xmlSchema.getNamespace() != null;
                    })) {
                        modelImports.add("com.fasterxml.jackson.dataformat.xml.annotation.JacksonXmlProperty");
                    }

                    if (compositeTypeProperties.stream().anyMatch(p -> {
                        if (p.getSchema().getSerialization() == null
                            || p.getSchema().getSerialization().getXml() == null) {
                            return false;
                        }

                        return p.getSchema().getSerialization().getXml().isText();
                    })) {
                        modelImports.add("com.fasterxml.jackson.dataformat.xml.annotation.JacksonXmlText");
                    }

                    if (compositeTypeProperties.stream()
                        .anyMatch(p -> p.getSchema().getSerialization() == null
                            || p.getSchema().getSerialization().getXml() == null
                            || !p.getSchema().getSerialization().getXml().isAttribute())) {
                        modelImports.add("com.fasterxml.jackson.annotation.JsonProperty");
                    }

                    if (compositeTypeProperties.stream()
                        .anyMatch(p -> p.getSchema().getSerialization() != null
                            && p.getSchema().getSerialization().getXml() != null
                            && p.getSchema().getSerialization().getXml().isWrapped())) {
                        modelImports.add("com.fasterxml.jackson.annotation.JsonCreator");
                    }

                } else {
                    modelImports.add("com.fasterxml.jackson.annotation.JsonProperty");
                }
            }
            if (hasAdditionalProperties) {
                for (Property property : compositeTypeProperties) {
                    if (property.getLanguage().getJava().getName().equals(PROPERTY_NAME_ADDITIONAL_PROPERTIES)) {
                        property.getLanguage().getJava().setName(PROPERTY_NAME_ADDITIONAL_PROPERTIES + "Property");
                    }
                }
            }

            String summary = compositeType.getSummary();
            String description = compositeType.getLanguage().getJava() == null
                ? null
                : compositeType.getLanguage().getJava().getDescription();
            if (CoreUtils.isNullOrEmpty(summary) && CoreUtils.isNullOrEmpty(description)) {
                builder.description(String.format("The %s model.", compositeType.getLanguage().getJava().getName()));
            } else {
                builder.description(SchemaUtil.mergeSummaryWithDescription(summary, description));
            }

            String modelSerializedName = compositeType.getDiscriminatorValue();
            if (modelSerializedName == null && compositeType.getLanguage().getDefault() != null) {
                modelSerializedName = compositeType.getLanguage().getDefault().getName();
            }
            builder.serializedName(modelSerializedName);

            List<ClientModel> derivedTypes = new ArrayList<>();
            boolean hasChildren
                = compositeType.getChildren() != null && compositeType.getChildren().getImmediate() != null;
            if (hasChildren) {
                for (Schema childSchema : compositeType.getChildren().getImmediate()) {
                    if (childSchema instanceof ObjectSchema) {
                        ClientModel model = this.map((ObjectSchema) childSchema);
                        derivedTypes.add(model);
                    } else {
                        throw new RuntimeException(
                            "Wait what? How? Child is not an object but a " + childSchema.getClass() + "?");
                    }
                }
            }
            builder.derivedModels(derivedTypes);

            // Only configure XML information if XML is listed as one of the serialization formats in the ObjectSchema.
            if (SchemaUtil.treatAsXml(compositeType)) {
                boolean hasXmlFormat
                    = compositeType.getSerialization() != null && compositeType.getSerialization().getXml() != null;
                if (hasXmlFormat) {
                    final XmlSerializationFormat xml = compositeType.getSerialization().getXml();
                    String xmlName = CoreUtils.isNullOrEmpty(xml.getName())
                        ? compositeType.getLanguage().getDefault().getName()
                        : xml.getName();
                    builder.xmlName(xmlName);
                    builder.xmlNamespace(xml.getNamespace());
                } else {
                    builder.xmlName(compositeType.getLanguage().getDefault().getName());
                }
            }

            List<ClientModelProperty> properties = new ArrayList<>();

            boolean needsFlatten = false;
            if (settings.getModelerSettings().isFlattenModel()  // enabled by modelerfour
                && settings.getClientFlattenAnnotationTarget() == JavaSettings.ClientFlattenAnnotationTarget.TYPE) {
                needsFlatten = hasFlattenedProperty(compositeType, parentsNeedFlatten);
            }

            String polymorphicDiscriminator = null;
            if (isPolymorphic) {
                String discriminatorSerializedName = SchemaUtil.getDiscriminatorSerializedName(compositeType);
                // Only escape the discriminator if the model will be flattened.
                polymorphicDiscriminator
                    = needsFlatten ? discriminatorSerializedName.replace(".", "\\\\.") : discriminatorSerializedName;

                final String finalPolymorphicDiscriminator = polymorphicDiscriminator;
                ClientModelProperty discriminatorProperty
                    = createDiscriminatorProperty(
                        settings, hasChildren, compositeType, annotationArgs -> annotationArgs
                            .replace(discriminatorSerializedName, finalPolymorphicDiscriminator),
                        polymorphicDiscriminator);

                if (discriminatorProperty != null) {
                    properties.add(discriminatorProperty);

                    if (!settings.isStreamStyleSerialization()) {
                        modelImports.add("com.fasterxml.jackson.annotation.JsonTypeId");
                    }
                }

                builder.polymorphicDiscriminatorName(polymorphicDiscriminator)
                    .polymorphicDiscriminator(discriminatorProperty);
            }

            builder.needsFlatten(needsFlatten);
            builder.imports(new ArrayList<>(modelImports));

            final boolean mutablePropertyAsOptional = usages.contains(ImplementationDetails.Usage.JSON_MERGE_PATCH)
                && settings.isStreamStyleSerialization();
            List<ClientModelPropertyReference> propertyReferences = new ArrayList<>();
            for (Property property : compositeTypeProperties) {
                ClientModelProperty modelProperty
                    = Mappers.getModelPropertyMapper().map(property, mutablePropertyAsOptional);
                if (Objects.equals(polymorphicDiscriminator, modelProperty.getSerializedName())) {
                    // Discriminator is defined both as the discriminator and a property in the model.
                    // Make the discriminator property required if the property is required. But don't add the property
                    // again as it would result in two properties for the same serialized name.
                    properties.get(0).setRequired(modelProperty.isRequired());

                    // If the model has children models, copy the requirement logic to the children models with the same
                    // polymorphic discriminator.
                    // Passing from the parent is performed instead of children checking the parent as children will
                    // complete mapping before the parent. So, the parent is last to complete and the children models
                    // will be fully defined. If the inverse was done, children checking the parent, the parent would
                    // be null or an infinite loop would happen.
                    if (!CoreUtils.isNullOrEmpty(derivedTypes)) {
                        for (ClientModel derivedType : derivedTypes) {
                            if (Objects.equals(derivedType.getPolymorphicDiscriminator().getSerializedName(),
                                polymorphicDiscriminator)) {
                                derivedType.getPolymorphicDiscriminator().setRequired(modelProperty.isRequired());
                            }
                        }
                    }

                    continue;
                }

                properties.add(modelProperty);

                if (modelProperty.getClientFlatten()
                    && settings.getClientFlattenAnnotationTarget() == JavaSettings.ClientFlattenAnnotationTarget.NONE) {
                    propertyReferences.addAll(collectPropertiesFromFlattenedModel(compositeType, property,
                        modelProperty, propertyReferences));
                }
            }

            if (hasAdditionalProperties) {
                DictionarySchema schema = (DictionarySchema) compositeType.getParents()
                    .getImmediate()
                    .stream()
                    .filter(s -> s instanceof DictionarySchema)
                    .findFirst()
                    .orElseThrow(() -> new IllegalStateException(
                        "Unable to find DictionarySchema for additional properties property."));
                Property additionalProperties = new Property();
                additionalProperties.setReadOnly(false);
                additionalProperties.setSchema(schema);
                additionalProperties.setSerializedName("");

                additionalProperties.setLanguage(new Languages());
                additionalProperties.getLanguage().setJava(new Language());
                additionalProperties.getLanguage().getJava().setName(PROPERTY_NAME_ADDITIONAL_PROPERTIES);
                String additionalPropertiesDescription = schema.getLanguage().getJava().getDescription();
                if (CoreUtils.isNullOrEmpty(additionalPropertiesDescription)) {
                    additionalPropertiesDescription = "Additional properties";
                }
                additionalProperties.getLanguage().getJava().setDescription(additionalPropertiesDescription);

                properties.add(Mappers.getModelPropertyMapper().map(additionalProperties));
            }

            builder.properties(properties);
            builder.propertyReferences(propertyReferences);
            builder.apiMetadata(new ApiMetadata.Builder()
                .crossLanguageDefinitionId(SchemaUtil.getCrossLanguageDefinitionId(compositeType))
                .experimental(SchemaUtil.getExperimental(compositeType))
                .build());
            if (settings.isAzureV1()
                && !settings.isFluent()
                && compositeType.getExtensions() != null
                && compositeType.getExtensions().getXmsLroOperationId() != null) {
                builder.lroOperationId(compositeType.getExtensions().getXmsLroOperationId());
            }

            result = builder.build();

            if (isPolymorphic && !CoreUtils.isNullOrEmpty(derivedTypes)) {
                // Preserve the fixed outer discriminator when a child starts a nested discriminator hierarchy.
                for (ClientModel derivedType : result.getDirectPolymorphicDerivedModels()) {
                    if (!Objects.equals(polymorphicDiscriminator, derivedType.getPolymorphicDiscriminatorName())) {
                        ClientModelProperty parentDiscriminator = result.getPolymorphicDiscriminator()
                            .newBuilder()
                            .defaultValue(result.getPolymorphicDiscriminator()
                                .getClientType()
                                .defaultValueExpression(derivedType.getSerializedName()))
                            .constant(true)
                            .build();

                        passPolymorphicDiscriminatorToChildren(parentDiscriminator, derivedType);
                    }
                }
            }

            serviceModels.addModel(result);
        }

        return result;
    }

    /**
     * Propagates a fixed discriminator from an outer hierarchy through a nested discriminator hierarchy.
     * <p>
     * The {@code parentDiscriminator} is the fixed outer selection, while {@code child}'s discriminator remains the
     * active discriminator for its own descendants. For example, given an outer {@code type} discriminator, a
     * {@code type="message"} child that introduces {@code role}, and a {@code role="assistant"} grandchild, both nested
     * models retain the canonical {@code type="message"} value while {@code role} controls nested dispatch.
     * <p>
     * A child can also declare an ordinary fixed property with the same wire name as the propagated discriminator.
     * Keeping both representations would generate duplicate fields and accessors. Such a property must match
     * {@code parentDiscriminator}'s Java name, wire type, client type, and fixed value, and must be constant; otherwise
     * mapping fails. A valid property is removed from {@link ClientModel#getProperties()}, leaving
     * {@code parentDiscriminator} as the canonical entry in
     * {@link ClientModel#getParentPolymorphicDiscriminators()}.
     * <p>
     * Parent models map after their children, so the canonical entry is inserted at index zero to retain
     * outer-to-inner discriminator order. The fixed discriminator is then recursively propagated to every descendant.
     * For current stream-style JSON, same-package hierarchies may serialize this metadata through shared
     * {@code toJsonShared} code. When hierarchy models are in different packages, or sharing is disabled, each model
     * serializes inherited discriminator metadata through {@code serializeParentJsonProperties}, which consumes
     * {@link ClientModel#getParentPolymorphicDiscriminators()}.
     *
     * @param parentDiscriminator the fixed discriminator selected by the outer hierarchy
     * @param child the nested-hierarchy model that receives the fixed discriminator
     * @throws IllegalStateException if the child declares the same wire name without matching constant status, Java
     * name, wire type, client type, and fixed value
     */
    private static void passPolymorphicDiscriminatorToChildren(ClientModelProperty parentDiscriminator,
        ClientModel child) {
        ListIterator<ClientModelProperty> iterator = child.getProperties().listIterator();
        while (iterator.hasNext()) {
            ClientModelProperty childProperty = iterator.next();
            if (!Objects.equals(parentDiscriminator.getSerializedName(), childProperty.getSerializedName())) {
                continue;
            }

            if (!childProperty.isConstant()
                || !Objects.equals(parentDiscriminator.getName(), childProperty.getName())
                || !Objects.equals(parentDiscriminator.getWireType(), childProperty.getWireType())
                || !Objects.equals(parentDiscriminator.getClientType(), childProperty.getClientType())
                || !Objects.equals(parentDiscriminator.getDefaultValue(), childProperty.getDefaultValue())) {
                throw new IllegalStateException("Property '" + childProperty.getSerializedName() + "' on model '"
                    + child.getName() + "' does not match its inherited polymorphic discriminator. Expected (name="
                    + parentDiscriminator.getName() + ", constant=true, type=" + parentDiscriminator.getClientType()
                    + ", value=" + String.valueOf(parentDiscriminator.getDefaultValue()) + "), but found (name="
                    + childProperty.getName() + ", constant=" + childProperty.isConstant() + ", type="
                    + childProperty.getClientType() + ", value=" + String.valueOf(childProperty.getDefaultValue())
                    + ").");
            }

            iterator.remove();
            break;
        }

        child.getParentPolymorphicDiscriminators().add(0, parentDiscriminator);

        for (ClientModel derived : child.getDerivedModels()) {
            passPolymorphicDiscriminatorToChildren(parentDiscriminator, derived);
        }
    }

    private SseModelMetadata getSseModelMetadata(ObjectSchema schema, ClassType modelType) {
        SseSchemaMetadata metadata = schema.getSseMetadata();
        if (metadata == null || metadata.getStreamName() == null || metadata.getStreamName().isEmpty()) {
            throw new IllegalStateException(
                "SSE schema '" + modelType.getFullName() + "' was mapped without its rendering metadata.");
        }
        ObjectSchema baseSchema = schema;
        if (metadata.getEventName() != null) {
            baseSchema = schema.getParents() == null || schema.getParents().getImmediate() == null
                ? null
                : getParentSchemaInfo(schema).getParentSchema();
        }
        if (baseSchema == null) {
            throw new IllegalStateException("SSE event schema '" + modelType.getFullName() + "' has no base schema.");
        }
        ClassType baseEventType = Mappers.getObjectMapper().map(baseSchema);
        SseModelMetadata.TerminalSentinel sentinel = metadata.getTerminalSentinel() == null
            ? null
            : new SseModelMetadata.TerminalSentinel(metadata.getTerminalSentinel().getEventName(),
                metadata.getTerminalSentinel().getLiteralValue(), metadata.getTerminalSentinel().getContentType());
        return new SseModelMetadata(metadata.getStreamName(), metadata.getEventName(), metadata.isTerminal(),
            baseEventType, SseUtil.getSerializerType(baseSchema), sentinel);
    }

    private static class ParentSchemaInfo {
        private final ObjectSchema parentSchema;
        private final List<ObjectSchema> flattenedParentSchemas;

        public ParentSchemaInfo(ObjectSchema parentSchema, List<ObjectSchema> flattenedParentSchemas) {
            this.parentSchema = parentSchema;
            this.flattenedParentSchemas = flattenedParentSchemas;
        }

        public boolean hasParentSchema() {
            return parentSchema != null;
        }

        /**
         * @return the single parent schema to keep.
         */
        public ObjectSchema getParentSchema() {
            return parentSchema;
        }

        /**
         * @return the list of parent schemas to flatten into this schema.
         */
        public List<ObjectSchema> getFlattenedParentSchemas() {
            return flattenedParentSchemas;
        }
    }

    /**
     * Separate all immediate parents into: one to keep, and the rest to flatten.
     * <p>
     * If schema is not polymorphic, keep the first parent of type ObjectSchema. If schema is polymorphic (but not the
     * supertype), keep the parent in polymorphic hierarchy.
     *
     * @param compositeType the object schema
     * @return the info on parent schema.
     */
    private ParentSchemaInfo getParentSchemaInfo(ObjectSchema compositeType) {
        ObjectSchema parentSchema = null;
        List<ObjectSchema> flattenedParentSchemas = new ArrayList<>();

        if (compositeType.getDiscriminatorValue() != null) {
            for (Schema parent : compositeType.getParents().getImmediate()) {
                if (parent instanceof ObjectSchema) {
                    ObjectSchema parentAsObjectSchema = (ObjectSchema) parent;
                    if (parentSchema == null
                        && (parentAsObjectSchema.getDiscriminatorValue() != null
                            || parentAsObjectSchema.getDiscriminator() != null)) {
                        parentSchema = parentAsObjectSchema;
                    } else {
                        flattenedParentSchemas.add((ObjectSchema) parent);
                    }
                }
            }

            if (parentSchema == null) {
                // failed to find a parent being polymorphic
                // clean up and fallback to flow without polymorphic
                flattenedParentSchemas.clear();
            }
        }

        if (parentSchema == null) {
            for (Schema parent : compositeType.getParents().getImmediate()) {
                if (parent instanceof ObjectSchema) {
                    if (parentSchema == null) {
                        parentSchema = (ObjectSchema) parent;
                    } else {
                        flattenedParentSchemas.add((ObjectSchema) parent);
                    }
                }
            }
        }

        return new ParentSchemaInfo(parentSchema, flattenedParentSchemas);
    }

    /**
     * Creates a {@link ClientModelProperty} for the discriminator type in a polymorphic Swagger model.
     * <p>
     * By default if the discriminator isn't passed to child type deserialization or if the type isn't a terminal, or
     * leaf type, in the hierarchy no {@link ClientModelProperty} will be created.
     * <p>
     * This method serves as an extension point for Fluent generator.
     *
     * @param settings The Autorest generation settings, used to determine whether a discriminator property should be
     * created.
     * @param hasChildren Flag indicating whether the Swagger model has children models.
     * @param compositeType The Swagger schema of the model.
     * @param annotationArgumentsMapper Function that maps the {@link ClientModelProperty#getAnnotationArguments()} of
     * the {@code compositeType} into the attributes of {@code JsonProperty} for the discriminator property.
     * @param serializedName The serialized name of the discriminator property.
     * @return A {@link ClientModelProperty} that is the discriminator field property, or null if either the
     * discriminator shouldn't be made into a property or if the model isn't a terminal, or leaf, type.
     */
    protected ClientModelProperty createDiscriminatorProperty(JavaSettings settings, boolean hasChildren,
        ObjectSchema compositeType, Function<String, String> annotationArgumentsMapper, String serializedName) {
        ClientModelProperty discriminatorProperty
            = Mappers.getModelPropertyMapper().map(SchemaUtil.getDiscriminatorProperty(compositeType));

        return discriminatorProperty.newBuilder()
            .annotationArguments(annotationArgumentsMapper.apply(discriminatorProperty.getAnnotationArguments()))
            .serializedName(serializedName)
            .defaultValue(
                discriminatorProperty.getClientType().defaultValueExpression(compositeType.getDiscriminatorValue()))
            .readOnly(true)
            .required(false)
            .polymorphicDiscriminator(true)
            .build();
    }

    /**
     * Collect property reference from flattened model.
     *
     * @param compositeType the model
     * @param property the property of the model that specified to be flattened
     * @param modelProperty the ClientModelProperty of the property
     * @param existingPropertyReferences the list of existing property references from previously flattened models, for
     * disambiguate purpose
     * @return the list of property references from flattened model.
     */
    private List<ClientModelPropertyReference> collectPropertiesFromFlattenedModel(ObjectSchema compositeType,
        Property property, ClientModelProperty modelProperty,
        List<ClientModelPropertyReference> existingPropertyReferences) {

        List<ClientModelPropertyReference> propertyReferences = new ArrayList<>();
        ObjectSchema targetModelSchema = (ObjectSchema) property.getSchema();
        // use "property.getLanguage().getJava().getName()", not "modelProperty.getName()"
        String originalFlattenedPropertyName = property.getLanguage().getJava().getName();
        ClientModel targetModel = this.map(targetModelSchema);
        if (targetModel != null && targetModel.getProperties() != null) {
            // gather this type and its parents
            List<ObjectSchema> objectSchemaAndParents = new ArrayList<>();
            objectSchemaAndParents.add(compositeType);
            if (compositeType.getParents() != null && compositeType.getParents().getAll() != null) {
                objectSchemaAndParents.addAll(compositeType.getParents()
                    .getAll()
                    .stream()
                    .filter(p -> p instanceof ObjectSchema)
                    .map(p -> (ObjectSchema) p)
                    .collect(Collectors.toList()));
            }
            // gather property names for disambiguate
            Set<String> propertyNames = objectSchemaAndParents.stream()
                .flatMap(o -> o.getProperties().stream())
                .filter(p -> p.getExtensions() == null || !p.getExtensions().isXmsClientFlatten())
                .map(p -> p.getLanguage().getJava().getName())
                .collect(Collectors.toSet());
            propertyNames.addAll(existingPropertyReferences.stream()
                .map(ClientModelPropertyReference::getName)
                .collect(Collectors.toList()));
            // additional properties
            if (compositeType.getParents() != null
                && compositeType.getParents().getAll() != null
                && compositeType.getParents().getAll().stream().anyMatch(s -> s instanceof DictionarySchema)) {
                propertyNames.add(PROPERTY_NAME_ADDITIONAL_PROPERTIES);
            }

            Set<String> referencePropertyNames = new LinkedHashSet<>();
            // properties from the target model
            for (ClientModelProperty property1 : targetModel.getProperties()) {
                if (!property1.getClientFlatten() && !property1.isAdditionalProperties()) {
                    String name = disambiguatePropertyNameOfFlattenedSchema(propertyNames,
                        originalFlattenedPropertyName, property1.getName());
                    if (!referencePropertyNames.contains(name)) {
                        propertyReferences.add(ClientModelPropertyReference.ofFlattenProperty(modelProperty,
                            targetModel, property1, name));
                        referencePropertyNames.add(name);
                    }
                }
            }
            for (ClientModelPropertyReference property1 : targetModel.getPropertyReferences()) {
                if (property1.isFromFlattenedProperty()) {
                    String name = disambiguatePropertyNameOfFlattenedSchema(propertyNames,
                        originalFlattenedPropertyName, property1.getName());
                    if (!referencePropertyNames.contains(name)) {
                        propertyReferences.add(ClientModelPropertyReference.ofFlattenProperty(modelProperty,
                            targetModel, property1, name));
                        referencePropertyNames.add(name);
                    }
                }
            }
            // properties from the parents of the target model
            if (targetModelSchema.getParents() != null
                && !CoreUtils.isNullOrEmpty(targetModelSchema.getParents().getAll())) {
                // take parent of the target model, as rest parents (if any) is already flattened into the target model
                ParentSchemaInfo parentSchemaInfo = getParentSchemaInfo(targetModelSchema);
                if (parentSchemaInfo.hasParentSchema()) {
                    ObjectSchema parentSchema = parentSchemaInfo.getParentSchema();
                    Stream
                        .concat(Stream.of(parentSchema),
                            parentSchema.getParents() != null && parentSchema.getParents().getAll() != null
                                ? parentSchema.getParents().getAll().stream()
                                : Stream.empty())
                        .filter(o -> o instanceof ObjectSchema)
                        .map(o -> (ObjectSchema) o)
                        .forEach(objectSchema1 -> objectSchema1.getProperties()
                            .stream()
                            .filter(p -> !p.isIsDiscriminator())
                            .forEach(property1 -> {
                                if (property1.getExtensions() == null
                                    || !property1.getExtensions().isXmsClientFlatten()) {
                                    ClientModelProperty referenceProperty1
                                        = Mappers.getModelPropertyMapper().map(property1);
                                    String name = disambiguatePropertyNameOfFlattenedSchema(propertyNames,
                                        originalFlattenedPropertyName, referenceProperty1.getName());
                                    if (!referencePropertyNames.contains(name)) {
                                        propertyReferences.add(ClientModelPropertyReference
                                            .ofFlattenProperty(modelProperty, targetModel, referenceProperty1, name));
                                        referencePropertyNames.add(name);
                                    }
                                } else {
                                    // nested flattened model
                                    if (property1.getSchema() instanceof ObjectSchema
                                        && !isPlainObject((ObjectSchema) property.getSchema())) {
                                        ClientModelProperty modelProperty1
                                            = Mappers.getModelPropertyMapper().map(property1);
                                        List<ClientModelPropertyReference> nestedReferences
                                            = collectPropertiesFromFlattenedModel(objectSchema1, property1,
                                                modelProperty1, existingPropertyReferences);
                                        nestedReferences.forEach(property2 -> {
                                            String name = disambiguatePropertyNameOfFlattenedSchema(propertyNames,
                                                originalFlattenedPropertyName, property2.getName());
                                            if (!referencePropertyNames.contains(name)) {
                                                propertyReferences.add(ClientModelPropertyReference
                                                    .ofFlattenProperty(modelProperty, targetModel, property2, name));
                                                referencePropertyNames.add(name);
                                            }
                                        });
                                    }
                                }
                            }));
                }
            }
        }
        return propertyReferences;
    }

    private static boolean hasFlattenedProperty(ObjectSchema compositeType,
        Collection<ObjectSchema> parentsNeedFlatten) {
        boolean ret = compositeType.getProperties()
            .stream()
            .anyMatch(p -> p.getFlattenedNames() != null && !p.getFlattenedNames().isEmpty());
        if (!ret && !parentsNeedFlatten.isEmpty()) {
            // Check properties from base class of multiple inheritance as properties of this class.
            ret = parentsNeedFlatten.stream()
                .flatMap(s -> (s.getParents() != null && s.getParents().getAll() != null)
                    ? Stream.concat(Stream.of(s), s.getParents().getAll().stream())
                    : Stream.of(s))
                .filter(s -> s instanceof ObjectSchema)
                .flatMap(s -> ((ObjectSchema) s).getProperties().stream())
                .anyMatch(p -> p.getFlattenedNames() != null && !p.getFlattenedNames().isEmpty());
        }
        return ret;
    }

    /**
     * Extension for predefined types in azure-core.
     *
     * @param compositeType object type
     * @return Whether the type is predefined.
     */
    protected boolean isPredefinedModel(ClassType compositeType) {
        if ((JavaSettings.getInstance().isDataPlaneClient() && JavaSettings.getInstance().isAzureV1())
            || JavaSettings.getInstance().isAzureV2()
            || !JavaSettings.getInstance().isAzureV1()) {
            // see ObjectMapper.mapPredefinedModel
            // this might be too simplified.
            return compositeType.getPackage().startsWith(ExternalPackage.CORE.getPackageName() + ".");
        } else {
            return false;
        }
    }

    private static String disambiguatePropertyNameOfFlattenedSchema(Set<String> propertyNames,
        String originalFlattenedPropertyName, String propertyName) {
        String ret = propertyName;
        if (propertyNames.contains(propertyName)) {
            // follow pattern from m4
            ret = propertyName + CodeNamer.toPascalCase(originalFlattenedPropertyName)
                + CodeNamer.toPascalCase(propertyName);
        }
        return ret;
    }
}
