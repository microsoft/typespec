// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.util;

import com.microsoft.typespec.http.client.generator.core.Javagen;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.PluginLogger;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ArrayType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethod;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClientMethodType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.EnumType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.GenericType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.IType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.MethodPollingDetails;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.PrimitiveType;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ProxyMethodParameter;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaClass;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaFileContents;
import com.microsoft.typespec.http.client.generator.core.model.javamodel.JavaType;
import com.microsoft.typespec.http.client.generator.core.template.ClientUtilitiesTemplate;
import com.microsoft.typespec.http.client.generator.core.template.Templates;
import io.clientcore.core.serialization.json.JsonWriter;
import io.clientcore.core.utils.CoreUtils;
import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.util.AbstractMap;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.function.Supplier;
import java.util.stream.Collectors;
import org.slf4j.Logger;

public class TemplateUtil {

    private static final Logger LOGGER = new PluginLogger(Javagen.getPluginInstance(), TemplateUtil.class);

    // begin of constant for template replacement, used in ResourceUtil.loadTextFromResource
    public static final String SERVICE_NAME = "service-name";
    public static final String SERVICE_DESCRIPTION = "service-description";

    public static final String GROUP_ID = "group-id";
    public static final String ARTIFACT_ID = "artifact-id";
    public static final String ARTIFACT_VERSION = "artifact-version";
    public static final String PACKAGE_NAME = "package-name";
    // public static final String IMPRESSION_PIXEL = "impression-pixel";

    public static final String MANAGER_CLASS = "manager-class";

    public static final String SAMPLE_CODES = "sample-codes";

    public static final String DATE_UTC = "date-utc";

    private static final String[] ESCAPE_REPLACEMENT;

    static {
        ESCAPE_REPLACEMENT = new String[128];
        ESCAPE_REPLACEMENT['\\'] = "\\\\";
        ESCAPE_REPLACEMENT['\t'] = "\\t";
        ESCAPE_REPLACEMENT['\b'] = "\\b";
        ESCAPE_REPLACEMENT['\n'] = "\\n";
        ESCAPE_REPLACEMENT['\r'] = "\\r";
        ESCAPE_REPLACEMENT['\f'] = "\\f";
        ESCAPE_REPLACEMENT['\"'] = "\\\"";
    }

    // end of constant for template replacement

    /**
     * Print object to JSON string with indent.
     *
     * @param jsonObject the Java object
     * @return the JSON string
     */
    public static String prettyPrintToJson(Object jsonObject) {
        try (ByteArrayOutputStream outputStream = new ByteArrayOutputStream();
            JsonWriter jsonWriter = JsonWriter.toStream(outputStream)) {
            jsonWriter.writeUntyped(jsonObject).flush();

            return outputStream.toString(StandardCharsets.UTF_8);
        } catch (IOException e) {
            throw new RuntimeException(e);
        }
    }

    /**
     * Load text from resources, with string replacement.
     *
     * @param filename the filename of the text template.
     * @param replacements the string replacement to apply to the text template.
     * @return the text, with string replacement applied.
     */
    public static String loadTextFromResource(String filename, String... replacements) {
        String text = "";
        try (InputStream inputStream = TemplateUtil.class.getClassLoader().getResourceAsStream(filename)) {
            if (inputStream != null) {
                text = new BufferedReader(new InputStreamReader(inputStream, StandardCharsets.UTF_8)).lines()
                    .collect(Collectors.joining(Constants.NEW_LINE));
                if (!text.isEmpty()) {
                    text += Constants.NEW_LINE;
                }

                if (replacements.length > 0) {
                    if (replacements.length % 2 == 0) {
                        // replacement in template
                        for (int i = 0; i < replacements.length; i += 2) {
                            String key = replacements[i];
                            String value = replacements[i + 1];
                            text = text.replace("{{" + key + "}}", value);
                        }
                    } else {
                        LOGGER.warn("Replacements skipped due to incorrect length: {}", Arrays.asList(replacements));
                    }
                }
            }
            return text;
        } catch (IOException e) {
            LOGGER.error("Failed to read file '{}'", filename);
            throw new IllegalStateException(e);
        }
    }

    /**
     * Helper function to write client methods to service client and method group
     *
     * @param classBlock Java class block
     * @param clientMethods collection of client methods
     */
    public static void writeClientMethodsAndHelpers(JavaClass classBlock, List<ClientMethod> clientMethods) {
        writeClientMethodsAndHelpers(classBlock, clientMethods, false);
    }

    public static void writeClientMethodsAndHelpers(JavaClass classBlock, List<ClientMethod> clientMethods,
        boolean implementsGeneratedInterface) {
        JavaSettings settings = JavaSettings.getInstance();
        // A client method shadows a static import of the same name, even with a different signature.
        classBlock
            .reserveStaticMethodNames(clientMethods.stream().map(ClientMethod::getName).collect(Collectors.toSet()));
        writeStringConstants(classBlock, clientMethods);
        writeClientPropertyValidator(classBlock, clientMethods);

        // collect types of TypeReference<T>
        Set<GenericType> typeReferenceStaticClasses = new LinkedHashSet<>();

        for (ClientMethod clientMethod : clientMethods) {
            if (implementsGeneratedInterface) {
                Templates.getClientMethodTemplate().writeWithInheritedDocumentation(clientMethod, classBlock);
            } else {
                Templates.getClientMethodTemplate().write(clientMethod, classBlock);
            }

            // this is coupled with ClientMethodTemplate.generateLongRunningBeginAsync, see
            // getLongRunningOperationTypeReferenceExpression
            if (clientMethod.getType() == ClientMethodType.LongRunningBeginAsync
                && clientMethod.getMethodPollingDetails() != null) {
                if (clientMethod.getMethodPollingDetails().getPollResultType() instanceof GenericType) {
                    typeReferenceStaticClasses
                        .add((GenericType) clientMethod.getMethodPollingDetails().getPollResultType());
                }

                if (clientMethod.getMethodPollingDetails().getFinalResultType() instanceof GenericType) {
                    typeReferenceStaticClasses
                        .add((GenericType) clientMethod.getMethodPollingDetails().getFinalResultType());
                }
            }
        }

        // static classes for LRO
        for (GenericType typeReferenceStaticClass : typeReferenceStaticClasses) {
            writeTypeReferenceStaticVariable(classBlock, typeReferenceStaticClass);
        }

        // helper methods for LLC
        if (settings.isDataPlaneClient()
            && settings.isAzureV1()
            && clientMethods.stream().anyMatch(m -> m.getMethodPageDetails() != null)) {
            writePagingHelperMethods(classBlock);
            if (clientMethods.stream().anyMatch(TemplateUtil::isXmlPagingMethod)) {
                writeXmlPagingHelperMethods(classBlock);
            }
        }
    }

    private static void writeStringConstants(JavaClass classBlock, List<ClientMethod> methods) {
        Map<String, String> constants = new LinkedHashMap<>();
        Set<String> names = new LinkedHashSet<>(List.of("LOGGER", "XML_SERIALIZER"));
        methods.forEach(method -> method.getParameters().forEach(parameter -> names.add(parameter.getName())));
        methods.stream()
            .map(ClientMethod::getMethodPollingDetails)
            .filter(java.util.Objects::nonNull)
            .forEach(details -> {
                for (IType type : Arrays.asList(details.getPollResultType(), details.getFinalResultType())) {
                    if (type instanceof GenericType) {
                        names.add(
                            CodeNamer.getEnumMemberName("TypeReference" + ((GenericType) type).toJavaPropertyString()));
                    }
                }
            });
        for (ClientMethod method : methods) {
            if (method.getProxyMethod() == null) {
                continue;
            }
            for (ProxyMethodParameter parameter : method.getProxyMethod().getParameters()) {
                if (!ClientMethod.isHoistableStringConstant(parameter)
                    || constants.containsKey(parameter.getDefaultValue())) {
                    continue;
                }
                String baseName = parameter.getDefaultValue().isEmpty()
                    ? "EMPTY_STRING"
                    : CodeNamer.getEnumMemberName(parameter.getDefaultValue());
                if (baseName == null || baseName.isBlank()) {
                    baseName = "STRING_CONSTANT";
                }
                String name = baseName;
                for (int suffix = 2; !names.add(name); suffix++) {
                    name = baseName + "_" + suffix;
                }
                constants.put(parameter.getDefaultValue(), name);
                classBlock.privateStaticFinalVariable(
                    "String " + name + " = " + ClassType.STRING.defaultValueExpression(parameter.getDefaultValue()));
            }
        }
        methods.forEach(method -> method.setConstantStringNames(constants));
    }

    private static void writeClientPropertyValidator(JavaClass classBlock, List<ClientMethod> methods) {
        JavaSettings settings = JavaSettings.getInstance();
        methods.forEach(method -> method.setClientPropertiesValidationMethodNames(Map.of()));
        if (!settings.isAzureV1() || !settings.isClientSideValidations()) {
            return;
        }
        // Keep client checks contiguous to preserve their order relative to method and nested validations.
        Map<List<Map.Entry<String, String>>, String> validators = new LinkedHashMap<>();
        Set<String> methodNames = methods.stream().map(ClientMethod::getName).collect(Collectors.toSet());
        for (ClientMethod method : methods) {
            if (method.getProxyMethod() == null) {
                continue;
            }
            Set<String> properties = method.getProxyMethod()
                .getParameters()
                .stream()
                .filter(ProxyMethodParameter::isFromClient)
                .map(ProxyMethodParameter::getParameterReference)
                .collect(Collectors.toSet());
            if (properties.isEmpty()) {
                continue;
            }
            List<String> required = method.getRequiredNullableParameterExpressions();
            if (required.stream().noneMatch(properties::contains)) {
                continue;
            }
            Map<String, String> validations = getValidationExpressions(method);
            Map<Integer, String> methodValidators = new LinkedHashMap<>();
            for (int index = 0; index < required.size(); index++) {
                if (!properties.contains(required.get(index))) {
                    validations.remove(required.get(index));
                    continue;
                }
                int startIndex = index;
                List<Map.Entry<String, String>> group = new ArrayList<>();
                do {
                    String expression = required.get(index++);
                    group.add(new AbstractMap.SimpleImmutableEntry<>(expression, validations.remove(expression)));
                } while (index < required.size() && properties.contains(required.get(index)));
                index--;
                String name = validators.get(group);
                if (name == null) {
                    String baseName = "validateClientProperties";
                    name = baseName;
                    for (int suffix = 2; !methodNames.add(name); suffix++) {
                        name = baseName + suffix;
                    }
                    validators.put(group, name);
                }
                methodValidators.put(startIndex, name);
            }
            method.setClientPropertiesValidationMethodNames(methodValidators);
        }
        validators
            .forEach((group, name) -> classBlock.privateMethod("IllegalArgumentException " + name + "()", block -> {
                for (int index = 0; index < group.size(); index++) {
                    Map.Entry<String, String> property = group.get(index);
                    String expression = property.getKey();
                    String check = ClientUtilitiesTemplate.reference(block,
                        ClientUtilitiesTemplate.UtilityMethod.VALIDATE_NOT_NULL) + "(" + expression + ", "
                        + ClassType.STRING.defaultValueExpression(expression) + ")";
                    boolean last = index == group.size() - 1;
                    if (last && property.getValue() == null) {
                        block.methodReturn(check);
                    } else {
                        block.line("%s = %s;", index == 0 ? "IllegalArgumentException error" : "error", check);
                        block.ifBlock("error != null", invalid -> invalid.methodReturn("error"));
                        if (property.getValue() != null) {
                            block.line(property.getValue() + ";");
                        }
                        if (last) {
                            block.methodReturn("null");
                        }
                    }
                }
            }));
    }

    /**
     * Gets validations applicable to a method after omitting optional overload parameters.
     *
     * @param clientMethod The method to validate.
     * @return An ordered, mutable map of validation expressions.
     */
    public static Map<String, String> getValidationExpressions(ClientMethod clientMethod) {
        Map<String, String> validations = new LinkedHashMap<>(clientMethod.getValidateExpressions());
        if (clientMethod.getOverloadedClientMethod() != null) {
            clientMethod.getOverloadedClientMethod()
                .getMethodParameters()
                .stream()
                .filter(parameter -> !parameter.isRequired() && !clientMethod.getMethodParameters().contains(parameter))
                .forEach(parameter -> validations.remove(parameter.getName()));
        }
        return validations;
    }

    /**
     * Gets the expression of the intermediate and final type in LRO operation, used for "PollerFlux.create".
     *
     * @param details the MethodPollingDetails of LRO operation.
     * @return the expression
     */
    public static String getLongRunningOperationTypeReferenceExpression(MethodPollingDetails details) {
        // see writeTypeReferenceStaticClass
        return getTypeReferenceCreation(details.getPollResultType()) + ", "
            + getTypeReferenceCreation(details.getFinalResultType());
    }

    /**
     * Gets the expression of the creation of TypeReference for different types.
     * It uses a static variable for Generic type. See {@link #writeTypeReferenceStaticVariable(JavaClass, GenericType)}
     *
     * @param type the type.
     * @return the expression
     */
    public static String getTypeReferenceCreation(IType type) {
        // see writeTypeReferenceStaticClass
        // Array, class, enum, and primitive types are all able to use TypeReference.createInstance which will create
        // or use a singleton instance.
        // Generic types must use a custom instance that supports complex generic parameters.
        if (!JavaSettings.getInstance().isAzureV1()) {
            return (type instanceof ArrayType
                || type instanceof ClassType
                || type instanceof EnumType
                || type instanceof PrimitiveType)
                    ? type.asNullable() + ".class"
                    : CodeNamer.getEnumMemberName("TypeReference" + ((GenericType) type).toJavaPropertyString());
        } else {
            return (type instanceof ArrayType
                || type instanceof ClassType
                || type instanceof EnumType
                || type instanceof PrimitiveType)
                    ? "TypeReference.createInstance(" + type.asNullable() + ".class)"
                    : CodeNamer.getEnumMemberName("TypeReference" + ((GenericType) type).toJavaPropertyString());
        }
    }

    /**
     * Writes a static final variable for TypeReference.
     * See {@link #getTypeReferenceCreation(IType)}
     *
     * @param classBlock the class block to write the code.
     * @param type the generic type.
     */
    public static void writeTypeReferenceStaticVariable(JavaClass classBlock, GenericType type) {
        // see getLongRunningOperationTypeReferenceExpression

        if (!JavaSettings.getInstance().isAzureV1()) {
            StringBuilder sb = new StringBuilder();
            for (IType typeArgument : type.getTypeArguments()) {
                if (sb.length() > 0) {
                    sb.append(", ");
                }
                sb.append(typeArgument.getClientType().toString()).append(".class");
            }
            classBlock.privateStaticFinalVariable(String.format(
                "Type %1$s = new ParameterizedType() {" + "@Override public Type getRawType() { return "
                    + type.getName() + ".class; }"
                    + "@Override public Type[] getActualTypeArguments() { return new Type[] { " + sb + " }; }"
                    + "@Override public Type getOwnerType() { return null; } }",
                CodeNamer.getEnumMemberName("TypeReference" + type.toJavaPropertyString())));
        } else {
            classBlock
                .privateStaticFinalVariable(String.format("TypeReference<%1$s> %2$s = new TypeReference<%1$s>() {}",
                    type, CodeNamer.getEnumMemberName("TypeReference" + type.toJavaPropertyString())));
        }
    }

    /**
     * Helper function to write helper methods for LLC paging
     *
     * @param classBlock Java class block
     */
    private static void writePagingHelperMethods(JavaClass classBlock) {
        classBlock.privateMethod("List<BinaryData> getValues(BinaryData binaryData, String... path)", block -> {
            block.line("try {");
            block.line("Object value = binaryData.toObject(Map.class);");
            block.line("for (String segment : path) {");
            block.indent(() -> block.line("value = ((Map<?, ?>) value).get(segment);"));
            block.line("}");
            block.line("List<?> values = (List<?>) value;");
            block.line("return values.stream().map(BinaryData::fromObject).collect(Collectors.toList());");
            block.line("} catch (RuntimeException e) { return null; }");
        });
        classBlock.privateMethod("String getNextLink(BinaryData binaryData, String... path)", block -> {
            block.line("try {");
            block.line("Object value = binaryData.toObject(Map.class);");
            block.line("for (String segment : path) {");
            block.indent(() -> block.line("value = ((Map<?, ?>) value).get(segment);"));
            block.line("}");
            block.line("return (String) value;");
            block.line("} catch (RuntimeException e) { return null; }");
        });
    }

    private static boolean isXmlPagingMethod(ClientMethod clientMethod) {
        return clientMethod.getMethodPageDetails() != null
            && clientMethod.getProxyMethod().getRawResponseBodyType().isUsedInXml();
    }

    private static void writeXmlPagingHelperMethods(JavaClass classBlock) {
        classBlock.privateStaticFinalVariable(
            "com.azure.core.util.serializer.ObjectSerializer XML_SERIALIZER = XmlSerializerProviders.createInstance()");
        classBlock.privateMethod(
            "List<BinaryData> getXmlValues(BinaryData binaryData, "
                + "java.util.function.Function<com.azure.xml.XmlReader, BinaryData> valueReader, String... path)",
            block -> {
                block.line(
                    "try (com.azure.xml.XmlReader reader = com.azure.xml.XmlReader.fromBytes(binaryData.toBytes())) {");
                block.indent(() -> {
                    block.line("reader.nextElement();");
                    block.line("return getXmlValues(reader, valueReader, path, 0);");
                });
                block.line("} catch (javax.xml.stream.XMLStreamException e) {");
                block.indent(
                    () -> block.line("throw new IllegalStateException(\"Failed to read XML pageable response.\", e);"));
                block.line("}");
            });
        classBlock.privateMethod("List<BinaryData> getXmlValues(com.azure.xml.XmlReader reader, "
            + "java.util.function.Function<com.azure.xml.XmlReader, BinaryData> valueReader, String[] path, "
            + "int pathIndex) throws javax.xml.stream.XMLStreamException", block -> {
                block.line("List<BinaryData> values = new java.util.ArrayList<>();");
                block.line("while (reader.nextElement() != com.azure.xml.XmlToken.END_ELEMENT) {");
                block.indent(() -> {
                    block.line("if (!reader.elementNameMatches(path[pathIndex])) {");
                    block.indent(() -> block.line("reader.skipElement();"));
                    block.line("} else if (pathIndex == path.length - 1) {");
                    block.indent(() -> block.line("values.add(valueReader.apply(reader));"));
                    block.line("} else {");
                    block.indent(
                        () -> block.line("values.addAll(getXmlValues(reader, valueReader, path, pathIndex + 1));"));
                    block.line("}");
                });
                block.line("}");
                block.line("return values;");
            });
        classBlock.privateMethod(
            "String getXmlNextLink(BinaryData binaryData, boolean attribute, String namespace, String... path)",
            block -> {
                block.line(
                    "try (com.azure.xml.XmlReader reader = com.azure.xml.XmlReader.fromBytes(binaryData.toBytes())) {");
                block.indent(() -> {
                    block.line("reader.nextElement();");
                    block.line("return getXmlNextLink(reader, attribute, namespace, path, 0);");
                });
                block.line("} catch (javax.xml.stream.XMLStreamException e) {");
                block.indent(
                    () -> block.line("throw new IllegalStateException(\"Failed to read XML pageable response.\", e);"));
                block.line("}");
            });
        classBlock.privateMethod(
            "String getXmlNextLink(com.azure.xml.XmlReader reader, boolean attribute, String namespace, String[] path, int pathIndex) "
                + "throws javax.xml.stream.XMLStreamException",
            block -> {
                block.ifBlock("attribute && pathIndex == path.length - 1", attributeBlock -> attributeBlock
                    .line("return reader.getStringAttribute(namespace, path[pathIndex]);"));
                block.line("while (reader.nextElement() != com.azure.xml.XmlToken.END_ELEMENT) {");
                block.indent(() -> {
                    block.line(
                        "if (!reader.elementNameMatches(pathIndex == path.length - 1 ? namespace : null, path[pathIndex])) {");
                    block.indent(() -> block.line("reader.skipElement();"));
                    block.line("} else if (pathIndex == path.length - 1) {");
                    block.indent(() -> block.line("return reader.getStringElement();"));
                    block.line("} else {");
                    block.indent(
                        () -> block.line("return getXmlNextLink(reader, attribute, namespace, path, pathIndex + 1);"));
                    block.line("}");
                });
                block.line("}");
                block.line("return null;");
            });
    }

    /**
     * Writes corresponding "ServiceMethod" annotation for client method.
     *
     * @param clientMethod the client method.
     * @param typeBlock the code block.
     */
    public static void writeClientMethodServiceMethodAnnotation(ClientMethod clientMethod, JavaType typeBlock) {
        switch (clientMethod.getType()) {
            case PagingSync:
            case PagingAsync:
            case SseSync:
            case SseAsync:
                typeBlock.annotation("ServiceMethod(returns = ReturnType.COLLECTION)");
                break;

            case LongRunningBeginSync:
            case LongRunningBeginAsync:
                typeBlock.annotation("ServiceMethod(returns = ReturnType.LONG_RUNNING_OPERATION)");
                break;

            default:
                typeBlock.annotation("ServiceMethod(returns = ReturnType.SINGLE)");
                break;
        }
    }

    /**
     * Helper function to add a JsonGetter to a class block.
     *
     * @param classBlock The class block being annotated.
     * @param settings The AutoRest settings to determine if JsonGetter should be added.
     * @param propertyName The JSON property name for the JsonGetter.
     */
    public static void addJsonGetter(JavaClass classBlock, JavaSettings settings, String propertyName) {
        if (!settings.isStreamStyleSerialization()) {
            addJsonGetterOrJsonSetter(classBlock, settings, () -> "JsonGetter(\"" + propertyName + "\")");
        }
    }

    /**
     * Helper function to add a JsonSetter to a class block.
     *
     * @param classBlock The class block being annotated.
     * @param settings The AutoRest settings to determine if JsonSetter should be added.
     * @param propertyName The JSON property name for the JsonSetter.
     */
    public static void addJsonSetter(JavaClass classBlock, JavaSettings settings, String propertyName) {
        if (!settings.isStreamStyleSerialization()) {
            addJsonGetterOrJsonSetter(classBlock, settings, () -> "JsonSetter(\"" + propertyName + "\")");
        }
    }

    private static void addJsonGetterOrJsonSetter(JavaClass classBlock, JavaSettings settings,
        Supplier<String> annotation) {
        if (settings.isGettersAndSettersAnnotatedForSerialization()) {
            classBlock.annotation(annotation.get());
        }
    }

    public static void addClientLogger(JavaClass classBlock, String className, JavaFileContents javaFileContents) {
        // Only need to check for usage of LOGGER as code will generate usages of ClientLogger with LOGGER.
        if (javaFileContents.contains("LOGGER")) {
            // hack to add LOGGER class variable only if LOGGER is used in code
            classBlock.privateStaticFinalVariable(
                ClassType.CLIENT_LOGGER + " LOGGER = new ClientLogger(" + className + ".class)");
        }
    }

    /**
     * Escape String for Java files.
     *
     * @param str string to escape
     * @return escaped string
     */
    public static String escapeString(String str) {
        if (CoreUtils.isNullOrEmpty(str)) {
            return str;
        }

        StringBuilder builder = null;

        int last = 0;
        for (int i = 0; i < str.length(); i++) {
            char c = str.charAt(i);
            String replacement = c < 128 ? ESCAPE_REPLACEMENT[c] : null;

            if (replacement == null) {
                continue;
            }

            if (builder == null) {
                builder = new StringBuilder(str.length() * 2);
            }

            if (last != i) {
                builder.append(str, last, i);
            }

            builder.append(replacement);
            last = i + 1;
        }

        if (builder == null) {
            return str;
        }

        builder.append(str, last, str.length());
        return builder.toString();
    }

    public static String getContextNone() {
        return JavaSettings.getInstance().isAzureV1() ? "Context.NONE" : "Context.none()";
    }

    public static String getRequestContextNone() {
        return "RequestContext.none()";
    }
}
