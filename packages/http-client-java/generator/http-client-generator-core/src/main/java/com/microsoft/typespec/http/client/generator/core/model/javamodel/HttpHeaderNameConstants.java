// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.model.javamodel;

import com.github.javaparser.StaticJavaParser;
import com.github.javaparser.ast.CompilationUnit;
import com.github.javaparser.ast.body.MethodDeclaration;
import com.github.javaparser.ast.body.Parameter;
import com.github.javaparser.ast.body.TypeDeclaration;
import com.github.javaparser.ast.body.VariableDeclarator;
import com.github.javaparser.ast.expr.FieldAccessExpr;
import com.github.javaparser.ast.expr.MethodCallExpr;
import com.github.javaparser.ast.expr.NameExpr;
import com.github.javaparser.ast.expr.SimpleName;
import com.github.javaparser.printer.lexicalpreservation.LexicalPreservingPrinter;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.template.util.ModelTemplateHeaderHelper;
import com.microsoft.typespec.http.client.generator.core.util.CodeNamer;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.TreeSet;
import java.util.stream.Collectors;
import javax.lang.model.SourceVersion;

/**
 * Collects literal header-name creations after templates have finished, then replaces their usages with shared fields.
 */
final class HttpHeaderNameConstants {
    private String packageName;
    private final String className;
    private final String headerType;
    private final List<Usage> usages = new ArrayList<>();
    private final Map<String, String> customHeaders = new LinkedHashMap<>();
    private final Map<String, String> knownHeaders = new LinkedHashMap<>();

    HttpHeaderNameConstants(JavaSettings settings, String metadataSuffix) {
        this.packageName = settings.getPackage(settings.getImplementationSubpackage());
        this.className = Arrays.stream(settings.getPackage().split("\\."))
            .map(CodeNamer::toPascalCase)
            .collect(Collectors.joining()) + encodeMetadataSuffix(metadataSuffix) + "CustomHeaderNames";
        this.headerType = ClassType.HTTP_HEADER_NAME.getFullName();
    }

    private static String encodeMetadataSuffix(String metadataSuffix) {
        if (metadataSuffix == null || metadataSuffix.isEmpty()) {
            return "";
        }

        // Keep the encoding distinct even on case-insensitive file systems.
        StringBuilder suffix = new StringBuilder("For");
        metadataSuffix.codePoints().forEach(character -> {
            if (character >= 'a' && character < 'z' || character >= '0' && character <= '9') {
                suffix.appendCodePoint(character);
            } else {
                suffix.append('Z').append(Integer.toHexString(character)).append('Z');
            }
        });
        return suffix.toString();
    }

    void collect(JavaFile file) {
        String source = file.getContents().toString();
        if (!source.contains("HttpHeaderName") || !source.contains("fromString")) {
            return;
        }
        CompilationUnit unit = StaticJavaParser.parse(source);
        boolean imported = unit.getImports()
            .stream()
            .anyMatch(value -> !value.isStatic() && value.getNameAsString().equals(headerType))
            && unit.findAll(TypeDeclaration.class)
                .stream()
                .noneMatch(type -> type.getNameAsString().equals("HttpHeaderName"))
            && unit.findAll(VariableDeclarator.class)
                .stream()
                .noneMatch(variable -> variable.getNameAsString().equals("HttpHeaderName"))
            && unit.findAll(Parameter.class)
                .stream()
                .noneMatch(parameter -> parameter.getNameAsString().equals("HttpHeaderName"));
        boolean staticallyImported = unit.getImports()
            .stream()
            .anyMatch(value -> value.isStatic()
                && (value.getNameAsString().equals(headerType + ".fromString")
                    || (value.isAsterisk() && value.getNameAsString().equals(headerType))))
            && unit.findAll(MethodDeclaration.class)
                .stream()
                .noneMatch(method -> method.getNameAsString().equals("fromString"));
        List<MethodCallExpr> calls = unit.findAll(MethodCallExpr.class, call -> {
            if (!call.getNameAsString().equals("fromString")
                || call.getArguments().size() != 1
                || !call.getArgument(0).isStringLiteralExpr()) {
                return false;
            }
            return call.getScope()
                .map(scope -> scope.toString().equals(headerType)
                    || (imported
                        && scope.isNameExpr()
                        && scope.asNameExpr().getNameAsString().equals("HttpHeaderName")))
                .orElse(staticallyImported);
        });
        if (!calls.isEmpty()) {
            usages.add(new Usage(file, unit, calls));
        }
    }

    JavaFile createFile(JavaFileFactory factory, Set<String> existingPaths) {
        if (usages.isEmpty()) {
            return null;
        }
        Set<String> usedNames = new HashSet<>();
        usages.stream()
            .filter(usage -> conflictsWithClassName(usage.unit()))
            .flatMap(usage -> usage.unit().findAll(SimpleName.class).stream())
            .forEach(name -> usedNames.add(name.asString()));
        Set<String> names = new TreeSet<>();
        usages.forEach(usage -> usage.calls().forEach(call -> names.add(headerName(call))));
        for (String wireName : names) {
            String knownHeader = ModelTemplateHeaderHelper.getKnownHeaderNameConstant(wireName);
            if (knownHeader != null) {
                knownHeaders.put(wireName, knownHeader);
                continue;
            }
            String base = CodeNamer.getEnumMemberName(wireName.toLowerCase(Locale.ROOT));
            if (!SourceVersion.isIdentifier(base) || SourceVersion.isKeyword(base)) {
                base = "HEADER";
            }
            String name = base;
            for (int suffix = 2; !usedNames.add(name); suffix++) {
                name = base + "_" + suffix;
            }
            customHeaders.put(wireName, name);
        }

        if (customHeaders.isEmpty()) {
            return null;
        }

        JavaFile file = factory.createSourceFileWithDefaultLicense(packageName, className);
        while (existingPaths.contains(file.getFilePath())) {
            packageName += ".headers";
            file = factory.createSourceFileWithDefaultLicense(packageName, className);
        }
        file.declareImport(headerType);
        file.javadocComment(comment -> comment.description("Shared header names for internal use."));
        file.publicFinalClass(className, block -> {
            for (Map.Entry<String, String> header : customHeaders.entrySet()) {
                block.publicStaticFinalVariable("HttpHeaderName " + header.getValue() + " = HttpHeaderName.fromString("
                    + ClassType.STRING.defaultValueExpression(header.getKey()) + ")");
            }
            block.privateConstructor(className + "()", constructor -> {
            });
        });
        return file;
    }

    void replaceUsages(List<JavaFile> files) {
        String fullClassName = packageName + "." + className;
        for (Usage usage : usages) {
            CompilationUnit unit = LexicalPreservingPrinter.setup(usage.unit());
            boolean conflictingType = conflictsWithClassName(unit);
            boolean usesKnownHeader
                = usage.calls().stream().anyMatch(call -> knownHeaders.containsKey(headerName(call)));
            boolean shadowed = usesKnownHeader && shadowsHttpHeaderName(unit);
            boolean usesCustomHeader
                = usage.calls().stream().anyMatch(call -> customHeaders.containsKey(headerName(call)));
            if (usesCustomHeader
                && !conflictingType
                && !unit.getPackageDeclaration()
                    .map(value -> value.getNameAsString().equals(packageName))
                    .orElse(false)) {
                unit.addImport(fullClassName);
            }
            if (usesKnownHeader
                && !shadowed
                && !unit.getPackageDeclaration()
                    .map(value -> value.getNameAsString().equals(ClassType.HTTP_HEADER_NAME.getPackage()))
                    .orElse(false)) {
                unit.addImport(headerType);
            }
            String typeName = shadowed ? headerType : "HttpHeaderName";
            for (MethodCallExpr call : usage.calls()) {
                String name = headerName(call);
                String field = customHeaders.get(name);
                if (field == null) {
                    call.replace(StaticJavaParser.parseExpression(typeName + "." + knownHeaders.get(name)));
                    continue;
                }
                if (conflictingType) {
                    unit.addImport(fullClassName + "." + field, true, false);
                    call.replace(new NameExpr(field));
                } else {
                    call.replace(new FieldAccessExpr(new NameExpr(className), field));
                }
            }
            JavaFile replacement = new JavaFile(usage.file().getFilePath());
            replacement.text(LexicalPreservingPrinter.print(unit));
            files.set(files.indexOf(usage.file()), replacement);
        }
    }

    private boolean conflictsWithClassName(CompilationUnit unit) {
        return unit.findAll(SimpleName.class).stream().anyMatch(name -> name.asString().equals(className))
            || unit.getImports()
                .stream()
                .anyMatch(value -> !value.isAsterisk()
                    && value.getName().getIdentifier().equals(className)
                    && !value.getNameAsString().equals(packageName + "." + className));
    }

    private boolean shadowsHttpHeaderName(CompilationUnit unit) {
        return unit.findAll(TypeDeclaration.class)
            .stream()
            .anyMatch(type -> type.getNameAsString().equals("HttpHeaderName"))
            || unit.findAll(VariableDeclarator.class)
                .stream()
                .anyMatch(variable -> variable.getNameAsString().equals("HttpHeaderName"))
            || unit.findAll(Parameter.class)
                .stream()
                .anyMatch(parameter -> parameter.getNameAsString().equals("HttpHeaderName"))
            || unit.getImports()
                .stream()
                .anyMatch(value -> !value.isAsterisk()
                    && value.getName().getIdentifier().equals("HttpHeaderName")
                    && (!value.isStatic() && !value.getNameAsString().equals(headerType) || value.isStatic()));
    }

    private static String headerName(MethodCallExpr call) {
        return call.getArgument(0).asStringLiteralExpr().asString();
    }

    private record Usage(JavaFile file, CompilationUnit unit, List<MethodCallExpr> calls) {
    }
}
