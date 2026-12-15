// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.mapper;

import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ArraySchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ChoiceSchema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.ChoiceValue;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Operation;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.Schema;
import com.microsoft.typespec.http.client.generator.core.extension.model.codemodel.SchemaContext;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ApiMetadata;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientEnumValue;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.EnumType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.IType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ImplementationDetails;
import com.microsoft.typespec.http.client.generator.core.util.CodeNamer;
import com.microsoft.typespec.http.client.generator.core.util.SchemaUtil;
import io.clientcore.core.utils.CoreUtils;
import java.util.ArrayList;
import java.util.List;

/**
 * Contains utility methods to help map from modelerfour to Java Autorest.
 */
public final class MapperUtils {
    /**
     * Create enum client type from code model.
     *
     * @param enumType code model schema for enum
     * @param expandable whether it's expandable enum
     * @param useCodeModelNameForEnumMember whether to use code model enum member name for client enum member name
     * @return enum client type
     */
    public static IType createEnumType(ChoiceSchema enumType, boolean expandable,
        boolean useCodeModelNameForEnumMember) {
        return createEnumType(enumType, expandable, useCodeModelNameForEnumMember, null, null);
    }

    /**
     * Create enum client type from code model.
     *
     * @param enumType code model schema for enum
     * @param expandable whether it's expandable enum
     * @param useCodeModelNameForEnumMember whether to use code model enum member name for client enum member name
     * @param serializationMethodName method name for serialization
     * @param deserializationMethodName method name for deserialization
     * @return enum client type
     */
    public static IType createEnumType(ChoiceSchema enumType, boolean expandable, boolean useCodeModelNameForEnumMember,
        String serializationMethodName, String deserializationMethodName) {
        JavaSettings settings = JavaSettings.getInstance();
        String enumTypeName = enumType.getLanguage().getJava().getName();

        if (enumTypeName == null || enumTypeName.isEmpty() || enumTypeName.equals("enum")) {
            return ClassType.STRING;
        } else {
            String enumPackage = settings.getPackage();
            String[] packageSuffixes;
            if (enumType.isAudience()) {
                // Audience types live in the service package for SDK compatibility. The Java namespace
                // alone only sets the base package; regular enums still get a models suffix.
                packageSuffixes = new String[0];
            } else if (settings.isCustomType(enumTypeName)) {
                packageSuffixes = new String[] { settings.getCustomTypesSubpackage() };
            } else if ((settings.isDataPlaneClient() || settings.isFluent())
                && (enumType.getUsage() != null && enumType.getUsage().contains(SchemaContext.INTERNAL))) {
                // internal type, which is not exposed to user
                packageSuffixes
                    = new String[] { settings.getImplementationSubpackage(), settings.getModelsSubpackage() };
            } else {
                packageSuffixes = new String[] { settings.getModelsSubpackage() };
            }
            if (!CoreUtils.isNullOrEmpty(enumType.getLanguage().getJava().getNamespace())) {
                enumPackage = settings.getPackageName(enumType.getLanguage().getJava().getNamespace(), packageSuffixes);
            } else {
                enumPackage = settings.getPackage(packageSuffixes);
            }

            String summary = enumType.getSummary();
            String description
                = enumType.getLanguage().getJava() == null ? null : enumType.getLanguage().getJava().getDescription();
            description = SchemaUtil.mergeSummaryWithDescription(summary, description);
            if (CoreUtils.isNullOrEmpty(description)) {
                description = "Defines values for " + enumTypeName + ".";
            }

            return new EnumType.Builder().packageName(enumPackage)
                .name(enumTypeName)
                .description(description)
                .expandable(expandable)
                .values(createEnumValues(enumType, useCodeModelNameForEnumMember))
                .elementType(Mappers.getSchemaMapper().map(enumType.getChoiceType()))
                .implementationDetails(
                    new ImplementationDetails.Builder().usages(SchemaUtil.mapSchemaContext(enumType.getUsage()))
                        .build())
                .apiMetadata(new ApiMetadata.Builder()
                    .crossLanguageDefinitionId(SchemaUtil.getCrossLanguageDefinitionId(enumType))
                    .experimental(SchemaUtil.getExperimental(enumType))
                    .build())
                .fromMethodName(deserializationMethodName)
                .toMethodName(serializationMethodName)
                .build();
        }
    }

    private static List<ClientEnumValue> createEnumValues(ChoiceSchema enumType,
        boolean useCodeModelNameForEnumMember) {
        List<ClientEnumValue> enumValues = new ArrayList<>();
        for (ChoiceValue enumValue : enumType.getChoices()) {
            String enumName = enumValue.getValue();
            String enumDescription = null;
            boolean useExactJavaName = false;
            if (useCodeModelNameForEnumMember) {
                if (enumValue.getLanguage() != null
                    && enumValue.getLanguage().getJava() != null
                    && enumValue.getLanguage().getJava().getName() != null) {
                    // when language.java.name exists, use this name as variable name, without escaping or case change
                    useExactJavaName = true;
                    enumName = enumValue.getLanguage().getJava().getName();
                    enumDescription = enumValue.getLanguage().getJava().getDescription();
                } else if (enumValue.getLanguage() != null
                    && enumValue.getLanguage().getDefault() != null
                    && enumValue.getLanguage().getDefault().getName() != null) {
                    enumName = enumValue.getLanguage().getDefault().getName();
                    enumDescription = enumValue.getLanguage().getDefault().getDescription();
                }
            }
            final String memberName = useExactJavaName ? enumName : CodeNamer.getEnumMemberName(enumName);
            long counter = enumValues.stream().filter(v -> v.getName().equals(memberName)).count();
            if (counter > 0) {
                enumValues.add(new ClientEnumValue(memberName + "_" + counter, enumValue.getValue(), enumDescription,
                    new ApiMetadata.Builder().experimental(enumValue.getExperimental()).build()));
            } else {
                enumValues.add(new ClientEnumValue(memberName, enumValue.getValue(), enumDescription,
                    new ApiMetadata.Builder().experimental(enumValue.getExperimental()).build()));
            }
        }
        return enumValues;
    }

    /**
     * Map to external enum client type, if applicable.
     *
     * @param enumType code model schema for enum
     * @param expandable whether it's expandable enum
     * @return enum client type, or null if not applicable.
     */
    public static EnumType mapExternalModel(ChoiceSchema enumType, boolean expandable) {
        EnumType type = null;
        if (enumType.getUsage() != null
            && enumType.getUsage().contains(SchemaContext.EXTERNAL)
            && enumType.getLanguage() != null
            && enumType.getLanguage().getJava() != null
            && enumType.getLanguage().getJava().getNamespace() != null
            && enumType.getLanguage().getJava().getName() != null) {

            IType elementType = Mappers.getSchemaMapper().map(enumType.getChoiceType());

            // schema is external model
            String namespace = enumType.getLanguage().getJava().getNamespace();
            String name = enumType.getLanguage().getJava().getName();

            String fromMethodName = null;
            String toMethodName = null;
            if (namespace.startsWith("java.")) {
                // a hack here, we know that built-in Java enum will not have "fromString" method
                // (and also won't be expandable)
                expandable = false;
                fromMethodName = "valueOf";
                toMethodName = "name";
            }

            if (expandable) {
                boolean isStringEnum = elementType == ClassType.STRING;
                JavaSettings javaSettings = JavaSettings.getInstance();
                if (!(isStringEnum && javaSettings.isAzureV1())) {
                    // core-v2 always use ExpandableEnum, as well as non-string enum in v1
                    fromMethodName = "getValue";
                    toMethodName = "fromValue";
                }
            }

            type = new EnumType.Builder().packageName(namespace)
                .name(name)
                .expandable(expandable)
                .values(createEnumValues(enumType, false))
                .elementType(elementType)
                .fromMethodName(fromMethodName)
                .toMethodName(toMethodName)
                .build();
        }

        return type;
    }

    public static IType getExpectedResponseBodyType(Operation operation, JavaSettings settings) {
        final Schema responseSchema = SchemaUtil.getLowestCommonParent(operation.getResponseSchemas().iterator());
        if (responseSchema != null && responseSchema.isXmlWrapped()) {
            if (responseSchema instanceof ArraySchema) {
                // Create and return type for the XML wrapped schema.
                //
                // Note: XML wrapped response schemas are defined as ArraySchema but in reality it's a specialized
                // ObjectSchema.
                final ArraySchema arraySchema = (ArraySchema) responseSchema;
                final String className = arraySchema.getElementType().getLanguage().getJava().getName() + "Wrapper";
                final String classPackage = settings.isCustomType(className)
                    ? settings.getPackage(className)
                    : settings.getPackage(settings.getImplementationSubpackage() + ".models");
                return new ClassType.Builder().packageName(classPackage)
                    .name(className)
                    .extensions(responseSchema.getExtensions())
                    .build();
            }
        }
        return SchemaUtil.getOperationResponseType(responseSchema, operation, settings);
    }

    private MapperUtils() {
    }
}
