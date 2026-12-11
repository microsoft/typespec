// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.model.javamodel;

import com.github.javaparser.StaticJavaParser;
import com.github.javaparser.ast.expr.MethodCallExpr;
import com.microsoft.typespec.http.client.generator.core.MockUnitJavagen;
import com.microsoft.typespec.http.client.generator.core.extension.plugin.JavaSettings;
import com.microsoft.typespec.http.client.generator.core.model.clientmodel.ClassType;
import com.microsoft.typespec.http.client.generator.core.template.util.ModelTemplateHeaderHelper;
import java.io.IOException;
import java.io.StringWriter;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import javax.tools.ToolProvider;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Assertions;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.io.TempDir;
import org.junit.jupiter.api.parallel.Isolated;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;

@Isolated
public class JavaPackageHeaderNamesTests {
    private static final List<String> MIT_HEADER
        = List.of("// Copyright (c) Microsoft Corporation. All rights reserved.", "// Licensed under the MIT License.");

    @AfterEach
    public void restoreSettings() {
        new MockUnitJavagen();
        JavaSettings.clear();
    }

    @Test
    public void replacesManualCreationsAcrossFilesAndResourceTemplates() {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen());
        String headerType = ClassType.HTTP_HEADER_NAME.getFullName();
        JavaFile first = source("First", headerType, """
            private static final HttpHeaderName MARKER = HttpHeaderName.fromString("X-Marker");
            HttpHeaderName header() { return HttpHeaderName.fromString("X-Marker"); }
            HttpHeaderName alias() { return MARKER; }
            HttpHeaderName dynamic(String name) { return HttpHeaderName.fromString(name); }
            HttpHeaderName predefined() { return HttpHeaderName.CONTENT_TYPE; }
            HttpHeaderName known() { return HttpHeaderName.fromString("Accept"); }
            """);
        JavaFile second = source("Second", headerType, """
            HttpHeaderName header() { return HttpHeaderName.fromString("X-Marker"); }
            HttpHeaderName collision() { return HttpHeaderName.fromString("X_Marker"); }
            """);
        javaPackage.addJavaFile(first);
        javaPackage.addJavaFile(second);
        javaPackage.addJavaFromResources("com.azure.mock.implementation", "PollingUtils");

        javaPackage.addCustomHeaderNames();

        JavaFile constants = javaPackage.getJavaFiles()
            .stream()
            .filter(file -> file.getFilePath().endsWith("/ComAzureMockCustomHeaderNames.java"))
            .findFirst()
            .orElseThrow();
        String constantsSource = constants.getContents().toString();
        Assertions.assertEquals(MIT_HEADER, constantsSource.lines().limit(2).toList());
        List<MethodCallExpr> creations = StaticJavaParser.parse(constantsSource)
            .findAll(MethodCallExpr.class, call -> call.getNameAsString().equals("fromString"));
        Assertions.assertEquals(1,
            creations.stream()
                .filter(call -> call.getArgument(0).asStringLiteralExpr().asString().equals("X-Marker"))
                .count());
        Assertions.assertEquals(1,
            creations.stream()
                .filter(call -> call.getArgument(0).asStringLiteralExpr().asString().equals("X_Marker"))
                .count());
        String operationLocationConstant = ModelTemplateHeaderHelper.getKnownHeaderNameConstant("Operation-Location");
        Assertions.assertEquals(operationLocationConstant == null, creations.stream()
            .anyMatch(call -> call.getArgument(0).asStringLiteralExpr().asString().equals("Operation-Location")));
        Assertions.assertFalse(
            creations.stream().anyMatch(call -> call.getArgument(0).asStringLiteralExpr().asString().equals("Accept")));
        String transformed = javaPackage.getJavaFiles().get(0).getContents().toString();
        Assertions.assertTrue(transformed.contains("ComAzureMockCustomHeaderNames.X_MARKER"), transformed);
        Assertions.assertTrue(transformed.contains("return MARKER;"), transformed);
        Assertions.assertTrue(transformed.contains("HttpHeaderName.fromString(name)"), transformed);
        Assertions.assertTrue(transformed.contains("HttpHeaderName.CONTENT_TYPE"), transformed);
        Assertions.assertTrue(transformed.contains("HttpHeaderName.ACCEPT"), transformed);
        Assertions.assertTrue(javaPackage.getJavaFiles()
            .stream()
            .filter(file -> file != constants)
            .flatMap(
                file -> StaticJavaParser.parse(file.getContents().toString()).findAll(MethodCallExpr.class).stream())
            .noneMatch(call -> call.getNameAsString().equals("fromString")
                && call.getArguments().size() == 1
                && call.getArgument(0).isStringLiteralExpr()));
    }

    @Test
    public void handlesQualifiedAndStaticallyImportedCallsWithoutRewritingText() {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen());
        String headerType = ClassType.HTTP_HEADER_NAME.getFullName();
        JavaFile file = new JavaFile("src/main/java/com/azure/mock/First.java");
        file.text("""
            package com.azure.mock;
            import static %1$s.fromString;
            import %1$s;
            class First {
                // HttpHeaderName.fromString("comment")
                String text = "HttpHeaderName.fromString(\\"text\\")";
                HttpHeaderName first() { return fromString("x-marker"); }
                HttpHeaderName second() { return %1$s.fromString("x-marker"); }
                HttpHeaderName dynamic(String key) { return fromString("prefix-" + key); }
            }
            """.formatted(headerType));
        javaPackage.addJavaFile(file);

        javaPackage.addCustomHeaderNames();

        String transformed = javaPackage.getJavaFiles().get(0).getContents().toString();
        Assertions.assertTrue(transformed.contains("// HttpHeaderName.fromString(\"comment\")"), transformed);
        Assertions.assertTrue(transformed.contains("String text = \"HttpHeaderName.fromString(\\\"text\\\")\""),
            transformed);
        Assertions.assertTrue(transformed.contains("fromString(\"prefix-\" + key)"), transformed);
        Assertions.assertEquals(2,
            StaticJavaParser.parse(transformed)
                .findAll(com.github.javaparser.ast.expr.FieldAccessExpr.class,
                    field -> field.toString().equals("ComAzureMockCustomHeaderNames.X_MARKER"))
                .size());
        String constants = javaPackage.getJavaFiles().get(1).getContents().toString();
        Assertions.assertFalse(constants.contains("comment"), constants);
        Assertions.assertFalse(constants.contains("\\\"text\\\""), constants);
    }

    @Test
    public void doesNotChangeUnrelatedFactoriesOrDynamicNames() {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen());
        JavaFile unrelated = source("Other", "example.HttpHeaderName", """
            HttpHeaderName header() { return HttpHeaderName.fromString("x-other"); }
            """);
        JavaFile dynamic = source("Dynamic", ClassType.HTTP_HEADER_NAME.getFullName(), """
            HttpHeaderName header(String name) { return HttpHeaderName.fromString(name); }
            HttpHeaderName empty() { return HttpHeaderName.fromString(null); }
            """);
        javaPackage.addJavaFile(unrelated);
        javaPackage.addJavaFile(dynamic);
        List<JavaFile> original = new ArrayList<>(javaPackage.getJavaFiles());

        javaPackage.addCustomHeaderNames();

        Assertions.assertEquals(original, javaPackage.getJavaFiles());
    }

    @Test
    public void reusesGlobalConstantsWithoutCreatingAnAreaSpecificClass() {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen());
        javaPackage.addJavaFile(source("Known", ClassType.HTTP_HEADER_NAME.getFullName(), """
            HttpHeaderName header() { return HttpHeaderName.fromString("Accept"); }
            """));

        javaPackage.addCustomHeaderNames();

        Assertions.assertEquals(1, javaPackage.getJavaFiles().size());
        String transformed = javaPackage.getJavaFiles().get(0).getContents().toString();
        Assertions.assertTrue(transformed.contains("HttpHeaderName.ACCEPT"), transformed);
        Assertions.assertFalse(transformed.contains("HttpHeaderName.fromString("), transformed);
    }

    @Test
    public void preservesWireCaseWhenItDiffersFromTheGlobalConstant(@TempDir Path directory) throws IOException {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen());
        javaPackage.addJavaFile(source("LowerCaseHeader", ClassType.HTTP_HEADER_NAME.getFullName(), """
            HttpHeaderName header() { return HttpHeaderName.fromString("accept"); }
            """));

        javaPackage.addCustomHeaderNames();

        Assertions.assertEquals(2, javaPackage.getJavaFiles().size());
        String transformed = javaPackage.getJavaFiles().get(0).getContents().toString();
        Assertions.assertTrue(transformed.contains("ComAzureMockCustomHeaderNames.ACCEPT"), transformed);
        String holder = javaPackage.getJavaFiles().get(1).getContents().toString();
        Assertions.assertTrue(holder.contains("HttpHeaderName.fromString(\"accept\")"), holder);
        compile(directory, javaPackage.getJavaFiles());
    }

    @Test
    public void qualifiesGlobalConstantsWhenAnUnrelatedTypeUsesTheSameSimpleName(@TempDir Path directory)
        throws IOException {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen());
        String headerType = ClassType.HTTP_HEADER_NAME.getFullName();
        JavaFile knownHeader = new JavaFile("src/main/java/com/azure/mock/KnownHeader.java");
        knownHeader
            .text("package com.azure.mock;\nimport static example.Types.HttpHeaderName;\nclass KnownHeader {\n    "
                + headerType + " header() { return " + headerType + ".fromString(\"Accept\"); }\n}\n");
        JavaFile conflictingType = new JavaFile("src/main/java/example/Types.java");
        conflictingType.text("package example;\npublic class Types { public static class HttpHeaderName {} }\n");
        javaPackage.addJavaFile(knownHeader);
        javaPackage.addJavaFile(conflictingType);

        javaPackage.addCustomHeaderNames();

        Assertions.assertEquals(2, javaPackage.getJavaFiles().size());
        String transformed = javaPackage.getJavaFiles().get(0).getContents().toString();
        Assertions.assertTrue(transformed.contains(headerType + ".ACCEPT"), transformed);
        Assertions.assertFalse(transformed.contains("import " + headerType + ";"), transformed);
        compile(directory, javaPackage.getJavaFiles());
    }

    @Test
    public void staticallyImportsHolderWhenItsSimpleNameIsShadowed(@TempDir Path directory) throws IOException {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen());
        javaPackage.addJavaFile(source("Shadowed", ClassType.HTTP_HEADER_NAME.getFullName(), """
            HttpHeaderName header(String ComAzureMockCustomHeaderNames, String com, String X_MARKER) {
                return HttpHeaderName.fromString("x-marker");
            }
            """));

        javaPackage.addCustomHeaderNames();

        String transformed = javaPackage.getJavaFiles().get(0).getContents().toString();
        Assertions.assertTrue(transformed.contains("return X_MARKER_2;"), transformed);
        Assertions.assertTrue(transformed.contains(
            "import static com.azure.mock.implementation.ComAzureMockCustomHeaderNames.X_MARKER_2;"), transformed);
        Assertions.assertFalse(
            transformed.contains("import com.azure.mock.implementation.ComAzureMockCustomHeaderNames;"), transformed);
        compile(directory, javaPackage.getJavaFiles());
    }

    @Test
    public void preservesHolderNameWhenItsPackageHasAPathCollision(@TempDir Path directory) throws IOException {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen());
        javaPackage.addJavaFile(source("First", ClassType.HTTP_HEADER_NAME.getFullName(), """
            HttpHeaderName header() { return HttpHeaderName.fromString("x-marker"); }
            """));
        JavaFile annotation = new JavaFileFactory(JavaSettings.getInstance())
            .createSourceFile("com.azure.mock.implementation", "ComAzureMockCustomHeaderNames");
        annotation.text("public @interface ComAzureMockCustomHeaderNames {}");
        javaPackage.addJavaFile(annotation);

        javaPackage.addCustomHeaderNames();

        Assertions.assertSame(annotation, javaPackage.getJavaFiles().get(1));
        JavaFile constants = javaPackage.getJavaFiles().get(2);
        Assertions
            .assertTrue(constants.getFilePath().endsWith("/implementation/headers/ComAzureMockCustomHeaderNames.java"));
        Assertions.assertEquals(MIT_HEADER, constants.getContents().toString().lines().limit(2).toList());
        compile(directory, javaPackage.getJavaFiles());
    }

    @ParameterizedTest
    @CsvSource({ "Custom header, // Custom header", "NONE, package com.azure.mock.implementation;" })
    public void preservesExplicitLicenseHeaderSettings(String licenseHeader, String expectedFirstLine) {
        JavaSettings.clear();
        JavaPackage javaPackage = new JavaPackage(new MockUnitJavagen() {
            @Override
            public String getStringValue(String key) {
                return "license-header".equals(key) ? licenseHeader : super.getStringValue(key);
            }
        });
        javaPackage.addJavaFile(source("First", ClassType.HTTP_HEADER_NAME.getFullName(), """
            HttpHeaderName header() { return HttpHeaderName.fromString("x-marker"); }
            """));

        javaPackage.addCustomHeaderNames();

        String constants = javaPackage.getJavaFiles().get(1).getContents().toString();
        Assertions.assertEquals(expectedFirstLine, constants.lines().findFirst().orElseThrow());
    }

    @Test
    public void doesNotShareTrackedHeadersBetweenGenerationRuns() {
        JavaSettings.clear();
        JavaPackage first = new JavaPackage(new MockUnitJavagen());
        first.addJavaFile(source("First", ClassType.HTTP_HEADER_NAME.getFullName(), """
            HttpHeaderName header() { return HttpHeaderName.fromString("x-first"); }
            """));
        first.addCustomHeaderNames();
        JavaPackage second = new JavaPackage(new MockUnitJavagen());
        second.addJavaFile(source("Second", ClassType.HTTP_HEADER_NAME.getFullName(), """
            HttpHeaderName header() { return HttpHeaderName.fromString("x-second"); }
            """));
        second.addCustomHeaderNames();

        String constants = second.getJavaFiles().get(1).getContents().toString();
        Assertions.assertTrue(constants.contains("HttpHeaderName.fromString(\"x-second\")"), constants);
        Assertions.assertFalse(constants.contains("x-first"), constants);
    }

    private static JavaFile source(String name, String headerType, String body) {
        JavaFile file = new JavaFile("src/main/java/com/azure/mock/" + name + ".java");
        file.text("package com.azure.mock;\nimport " + headerType + ";\nclass " + name + " {\n" + body + "}\n");
        return file;
    }

    private static void compile(Path directory, List<JavaFile> files) throws IOException {
        var compiler = ToolProvider.getSystemJavaCompiler();
        try (var manager = compiler.getStandardFileManager(null, null, null)) {
            List<Path> paths = new ArrayList<>();
            for (JavaFile file : files) {
                Path path = directory.resolve(file.getFilePath());
                Files.createDirectories(path.getParent());
                Files.writeString(path, file.getContents().toString());
                paths.add(path);
            }
            StringWriter diagnostics = new StringWriter();
            Assertions
                .assertTrue(
                    compiler
                        .getTask(diagnostics, manager, null,
                            List.of("--release", "11", "-proc:none", "-classpath",
                                System.getProperty("java.class.path")),
                            null, manager.getJavaFileObjectsFromPaths(paths))
                        .call(),
                    diagnostics.toString());
        }
    }
}
