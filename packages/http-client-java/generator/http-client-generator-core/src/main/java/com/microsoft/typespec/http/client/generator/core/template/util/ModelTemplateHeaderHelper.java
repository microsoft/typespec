// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.template.util;

import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ArrayType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModel;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientModelProperty;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.EnumType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.GenericType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.IType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.MapType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaBlock;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaClass;
import com.microsoft.typespec.http.client.generator.core.template.ModelTemplate;
import io.clientcore.core.http.models.HttpHeaderName;
import io.clientcore.core.utils.CoreUtils;
import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.TreeMap;

/**
 * Utility class for {@link ModelTemplate} that handles generating {@code HttpHeaders} deserialization to POJOs.
 */
public final class ModelTemplateHeaderHelper {
    private static final Map<String, HeaderNameConstant> CLIENTCORE_HEADER_NAMES
        = getHeaderNameConstants(HttpHeaderName.class);
    private static final Map<String, HeaderNameConstant> AZURE_CORE_HEADER_NAMES = getAzureCoreHeaderNameConstants();

    /**
     * Adds an {@code HttpHeaders}-based constructor to a model.
     *
     * @param classBlock The class block for the model.
     * @param model The model itself.
     * @param settings Autorest generation settings.
     */
    public static void addCustomStronglyTypedHeadersConstructor(JavaClass classBlock, ClientModel model,
        JavaSettings settings) {
        classBlock.lineComment("HttpHeaders containing the raw property values.");
        classBlock.javadocComment(comment -> {
            comment.description("Creates an instance of " + model.getName() + " class.");
            comment.param("rawHeaders", "The raw HttpHeaders that will be used to create the property values.");
        });
        classBlock.publicConstructor(model.getName() + "(HttpHeaders rawHeaders)", constructor -> {
            // HeaderCollections need special handling as they may have multiple values that need to be retrieved from
            // the raw headers.
            List<ClientModelProperty> collectionProperties = new ArrayList<>();
            for (ClientModelProperty property : model.getProperties()) {
                if (property.isConstant()) {
                    continue;
                }

                if (CoreUtils.isNullOrEmpty(property.getHeaderCollectionPrefix())) {
                    generateHeaderDeserializationFunction(property, constructor);
                } else {
                    collectionProperties.add(property);
                }
            }

            if (!CoreUtils.isNullOrEmpty(collectionProperties)) {
                // Bundle all collection properties into one iteration over the HttpHeaders.
                generateHeaderCollectionDeserialization(collectionProperties, constructor);
            }
        });
    }

    /**
     * Gets a predefined header constant when available, otherwise a creation expression for the generator to collect.
     *
     * @param headerName The header name.
     * @return The header-name expression.
     */
    public static String getHttpHeaderNameInstanceExpression(String headerName) {
        String constant = getKnownHeaderNameConstant(headerName);
        return constant == null
            ? "HttpHeaderName.fromString(" + ClassType.STRING.defaultValueExpression(headerName) + ")"
            : "HttpHeaderName." + constant;
    }

    /**
     * Gets the name of the runtime {@code HttpHeaderName} constant for a header, if one exists.
     *
     * @param headerName The header name.
     * @return The constant name, or {@code null} if the runtime has no constant for the header.
     */
    public static String getKnownHeaderNameConstant(String headerName) {
        HeaderNameConstant constant
            = (JavaSettings.getInstance().isAzureV1() ? AZURE_CORE_HEADER_NAMES : CLIENTCORE_HEADER_NAMES)
                .get(headerName);
        return constant != null && constant.wireName().equals(headerName) ? constant.name() : null;
    }

    private static Map<String, HeaderNameConstant> getAzureCoreHeaderNameConstants() {
        Map<String, HeaderNameConstant> constants = new TreeMap<>(String::compareToIgnoreCase);
        constants.putAll(CLIENTCORE_HEADER_NAMES);
        constants.remove("Keep-Alive");
        addHeaderNameConstant(constants, "Azure-AsyncOperation", "AZURE_ASYNCOPERATION");
        addHeaderNameConstant(constants, "azure-deprecating", "AZURE_DEPRECATING");
        addHeaderNameConstant(constants, "HTTP2-Settings", "HTTP2_SETTINGS");
        addHeaderNameConstant(constants, "Operation-Location", "OPERATION_LOCATION");
        addHeaderNameConstant(constants, "retry-after-ms", "RETRY_AFTER_MS");
        addHeaderNameConstant(constants, "x-ms-client-id", "X_MS_CLIENT_ID");
        addHeaderNameConstant(constants, "x-ms-client-request-id", "X_MS_CLIENT_REQUEST_ID");
        addHeaderNameConstant(constants, "x-ms-date", "X_MS_DATE");
        addHeaderNameConstant(constants, "x-ms-request-id", "X_MS_REQUEST_ID");
        addHeaderNameConstant(constants, "x-ms-retry-after-ms", "X_MS_RETRY_AFTER_MS");
        return Collections.unmodifiableMap(constants);
    }

    private static void addHeaderNameConstant(Map<String, HeaderNameConstant> constants, String wireName,
        String constantName) {
        constants.put(wireName, new HeaderNameConstant(constantName, wireName));
    }

    private static Map<String, HeaderNameConstant> getHeaderNameConstants(Class<?> headerNameClass) {
        Map<String, HeaderNameConstant> constants = new TreeMap<>(String::compareToIgnoreCase);
        try {
            Method getCaseInsensitiveName = headerNameClass.getMethod("getCaseInsensitiveName");
            Method getCaseSensitiveName = headerNameClass.getMethod("getCaseSensitiveName");
            for (Field field : headerNameClass.getDeclaredFields()) {
                if (field.getType() != headerNameClass || !isPublicConstant(field.getModifiers())) {
                    continue;
                }

                Object value = field.get(null);
                String key = (String) getCaseInsensitiveName.invoke(value);
                String wireName = (String) getCaseSensitiveName.invoke(value);
                constants.put(key, new HeaderNameConstant(field.getName(), wireName));
            }
        } catch (ReflectiveOperationException e) {
            throw new ExceptionInInitializerError(e);
        }
        return Collections.unmodifiableMap(constants);
    }

    private record HeaderNameConstant(String name, String wireName) {
    }

    private static void generateHeaderDeserializationFunction(ClientModelProperty property, JavaBlock javaBlock) {
        IType wireType = property.getWireType();
        boolean needsNullGuarding = wireType != ClassType.STRING
            && (wireType instanceof ArrayType
                || wireType instanceof ClassType
                || wireType instanceof EnumType
                || wireType instanceof GenericType);

        // No matter the wire type the rawHeaders will need to be accessed.
        String httpHeaderName = getHttpHeaderNameInstanceExpression(property.getSerializedName());

        String rawHeaderAccess = "rawHeaders.getValue(" + httpHeaderName + ")";
        if (needsNullGuarding) {
            javaBlock.line("String " + property.getName() + " = " + rawHeaderAccess + ";");
            rawHeaderAccess = property.getName();
        }

        boolean needsTryCatch = false;
        String setter;
        if (wireType == PrimitiveType.BOOLEAN
            || wireType == ClassType.BOOLEAN
            || wireType == PrimitiveType.BOOLEAN_AS_STRING
            || wireType == ClassType.BOOLEAN_AS_STRING) {
            setter = "Boolean.parseBoolean(" + rawHeaderAccess + ")";
        } else if (wireType == PrimitiveType.DOUBLE || wireType == ClassType.DOUBLE) {
            setter = "Double.parseDouble(" + rawHeaderAccess + ")";
        } else if (wireType == PrimitiveType.FLOAT || wireType == ClassType.FLOAT) {
            setter = "Float.parseFloat(" + rawHeaderAccess + ")";
        } else if (wireType == PrimitiveType.INT || wireType == ClassType.INTEGER) {
            setter = "Integer.parseInt(" + rawHeaderAccess + ")";
        } else if (wireType == PrimitiveType.LONG || wireType == ClassType.LONG) {
            setter = "Long.parseLong(" + rawHeaderAccess + ")";
        } else if (wireType == ArrayType.BYTE_ARRAY) {
            setter = "Base64.getDecoder().decode(" + rawHeaderAccess + ")";
        } else if (wireType == ClassType.STRING) {
            setter = rawHeaderAccess;
        } else if (wireType == ClassType.DATE_TIME_RFC_1123) {
            setter = "new DateTimeRfc1123(" + rawHeaderAccess + ")";
        } else if (wireType == ClassType.DATE_TIME) {
            setter = "OffsetDateTime.parse(" + rawHeaderAccess + ")";
        } else if (wireType == ClassType.LOCAL_DATE) {
            setter = "LocalDate.parse(" + rawHeaderAccess + ")";
        } else if (wireType == ClassType.DURATION) {
            setter = "Duration.parse(" + rawHeaderAccess + ")";
        } else if (wireType == ClassType.UUID) {
            setter = "UUID.fromString(" + rawHeaderAccess + ")";
        } else if (wireType == ClassType.URL) {
            needsTryCatch = true;
            setter = "new URL(" + rawHeaderAccess + ")";
        } else if (wireType instanceof EnumType) {
            EnumType enumType = (EnumType) wireType;
            setter = enumType.getName() + "." + enumType.getFromMethodName() + "(" + rawHeaderAccess + ")";
        } else {
            // TODO (alzimmer): Check if the wire type is a Swagger type that could use stream-style serialization.
            needsTryCatch = true;
            setter = "JacksonAdapter.createDefaultSerializerAdapter().deserializeHeader(" + "rawHeaders.get(\""
                + property.getSerializedName() + "\"), " + getWireTypeJavaType(wireType) + ")";
        }

        if (needsTryCatch) {
            javaBlock.line("try {");
            javaBlock.increaseIndent();
        }

        // String is special as the setter is null safe for it, unlike other nullable types.
        if (needsNullGuarding) {
            javaBlock
                .ifBlock(property.getName() + " != null",
                    ifBlock -> ifBlock.line("this." + property.getName() + " = " + setter + ";"))
                .elseBlock(elseBlock -> elseBlock.line(
                    "this." + property.getName() + " = " + property.getClientType().defaultValueExpression() + ";"));
        } else {
            javaBlock.line("this." + property.getName() + " = " + setter + ";");
        }

        if (needsTryCatch) {
            // At this time all try-catching is for IOExceptions.
            javaBlock.decreaseIndent();
            javaBlock.line("} catch (IOException ex) {");
            javaBlock.indent(() -> javaBlock.line("throw LOGGER.atError().log(new UncheckedIOException(ex));"));
            javaBlock.line("}");
        }
    }

    private static String getWireTypeJavaType(IType iType) {
        if (iType instanceof ArrayType || iType instanceof ClassType) {
            // Both ArrayType and ClassType have toString methods that return the text representation of the type,
            // for example "int[]" or "HttpHeaders". These support adding ".class" to get the Java runtime Class.
            return iType + ".class";
        } else {
            // All other types are GenericTypes. GenericType's toString returns the Java code generic representation,
            // such as "List<Integer>" or "Map<String, Object>".
            //
            // Use a new TypeReference to get the representing Type for the wire type.
            return "new TypeReference<" + iType + ">() {}.getJavaType()";
        }
    }

    private static void generateHeaderCollectionDeserialization(List<ClientModelProperty> properties, JavaBlock block) {
        for (ClientModelProperty property : properties) {
            // HeaderCollections are always Maps that use String as the key.
            MapType wireType = (MapType) property.getWireType();

            // Prefix the map with the property name for the cases where multiple header collections exist.
            block.line(wireType + " " + property.getName() + "HeaderCollection = new LinkedHashMap<>();");
        }

        block.line();

        block.block("rawHeaders.stream().forEach(header -> ", body -> {
            if (JavaSettings.getInstance().isAzureV1()) {
                body.line("String headerName = header.getName();");
            } else {
                body.line("String headerName = header.getName().getValue();");
            }
            body.line("String headerNameLowerCase = headerName.toLowerCase(Locale.ROOT);");
            int propertiesSize = properties.size();
            for (int i = 0; i < propertiesSize; i++) {
                ClientModelProperty property = properties.get(i);
                boolean needsContinue = i < propertiesSize - 1;
                String headerCollectionPrefix = property.getHeaderCollectionPrefix().toLowerCase(Locale.ROOT);
                body.ifBlock("headerNameLowerCase.startsWith(\"" + headerCollectionPrefix + "\")", ifBlock -> {
                    ifBlock.line("%sHeaderCollection.put(headerName.substring(%d), header.getValue());",
                        property.getName(), property.getHeaderCollectionPrefix().length());
                    if (needsContinue) {
                        ifBlock.line("return;");
                    }
                });
            }
        });

        block.text(");");
        block.line();

        for (ClientModelProperty property : properties) {
            block.line("this." + property.getName() + " = " + property.getName() + "HeaderCollection;");
        }
    }

    private static boolean isPublicConstant(int modifiers) {
        return Modifier.isPublic(modifiers) && Modifier.isStatic(modifiers) && Modifier.isFinal(modifiers);
    }

    private ModelTemplateHeaderHelper() {
    }
}
