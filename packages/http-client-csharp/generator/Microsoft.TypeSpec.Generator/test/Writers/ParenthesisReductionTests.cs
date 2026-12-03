// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Snippets;
using Microsoft.TypeSpec.Generator.Statements;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Tests.Writers
{
    public class ParenthesisReductionTests
    {
        [SetUp]
        public void Setup() => MockHelpers.LoadMockGenerator();

        [Test]
        public void RootSlotsOmitRedundantBinaryAndCastParentheses()
        {
            var a = new VariableExpression(typeof(int?), "a");
            var b = new VariableExpression(typeof(int?), "b");
            var x = new VariableExpression(typeof(object), "x");

            using var ifWriter = new CodeWriter();
            new IfStatement(a.Equal(Null)) { Return() }.Write(ifWriter);
            StringAssert.Contains("if (a == null)", ifWriter.ToString(false));

            using var whileWriter = new CodeWriter();
            new WhileStatement(a.NotEqual(Null)) { Break }.Write(whileWriter);
            StringAssert.Contains("while (a != null)", whileWriter.ToString(false));

            using var returnWriter = new CodeWriter();
            Return(a.Equal(b)).Write(returnWriter);
            Assert.AreEqual("return a == b;\n", returnWriter.ToString(false));

            using var assignWriter = new CodeWriter();
            a.Assign(x.CastTo(typeof(int?))).Terminate().Write(assignWriter);
            Assert.AreEqual("a = (int?)x;\n", assignWriter.ToString(false));

            using var callWriter = new CodeWriter();
            Static().Invoke("Foo", [a.Equal(Null), x.CastTo(typeof(string))]).Terminate().Write(callWriter);
            Assert.AreEqual("Foo(a == null, (string)x);\n", callWriter.ToString(false));

            using var propWriter = new CodeWriter();
            var prop = new PropertyProvider(null, MethodSignatureModifiers.Public, typeof(bool), "IsNull", new ExpressionPropertyBody(a.Equal(Null)), new TestTypeProvider());
            propWriter.WriteProperty(prop);
            StringAssert.Contains("public bool IsNull => a == null;", propWriter.ToString(false));
        }

        [Test]
        public void PatternCombinatorsOmitRedundantGroupingAndKeepMixedParens()
        {
            var status = new VariableExpression(typeof(int), "status");
            var rangePattern = ValueExpression.Empty.GreaterThanOrEqual(Literal(200))
                .AndExpr(ValueExpression.Empty.LessThan(Literal(300)));

            using var switchWriter = new CodeWriter();
            new SwitchStatement(status, [new SwitchCaseStatement(rangePattern, Return(True))]).Write(switchWriter);
            StringAssert.Contains("case >= 200 and < 300:", switchWriter.ToString(false));

            var mixedPattern = ValueExpression.Empty.LessThan(Literal(200))
                .OrPattern(rangePattern);
            using var mixedWriter = new CodeWriter();
            new SwitchStatement(status, [new SwitchCaseStatement(mixedPattern, Return(False))]).Write(mixedWriter);
            StringAssert.Contains("case < 200 or (>= 200 and < 300):", mixedWriter.ToString(false));
        }

        [Test]
        public void PrecedenceOmitsSafeParensAndRetainsSensitiveBoundaries()
        {
            var a = new VariableExpression(typeof(int?), "a");
            var b = new VariableExpression(typeof(int?), "b");
            var c = new VariableExpression(typeof(int?), "c");
            var flagA = new VariableExpression(typeof(bool), "flagA").As<bool>();
            var flagB = new VariableExpression(typeof(bool), "flagB").As<bool>();
            var flagC = new VariableExpression(typeof(bool), "flagC").As<bool>();

            // Equality inside && and negated &&
            var innerAnd = a.Is(new DeclarationExpression(typeof(int), "v", out var v)).And(v.GreaterThan(Literal(0)));
            var combined = a.NotEqual(Null).And(Not(innerAnd));
            using var writer = new CodeWriter();
            new IfStatement(combined) { Return() }.Write(writer);
            StringAssert.Contains("if (a != null && !(a is int v && v > 0))", writer.ToString(false));

            // Left-associative same-op chain omits parens on left; mixed && / || retains parens
            using var chainWriter = new CodeWriter();
            Return(flagA.And(flagB).And(flagC)).Write(chainWriter);
            Assert.AreEqual("return flagA && flagB && flagC;\n", chainWriter.ToString(false));

            using var mixedLogicalWriter = new CodeWriter();
            Return(flagA.And(flagB).Or(flagC)).Write(mixedLogicalWriter);
            Assert.AreEqual("return (flagA && flagB) || flagC;\n", mixedLogicalWriter.ToString(false));

            // Right-side same-op retains parens (e.g., subtraction)
            var subRight = new BinaryOperatorExpression("-", a, new BinaryOperatorExpression("-", b, c));
            using var subWriter = new CodeWriter();
            Return(subRight).Write(subWriter);
            Assert.AreEqual("return a - (b - c);\n", subWriter.ToString(false));

            // Left-associative bitwise | chain (e.g., AttributeUsage)
            var attrFlags = new BinaryOperatorExpression(
                "|",
                new BinaryOperatorExpression("|", FrameworkEnumValue(AttributeTargets.Class), FrameworkEnumValue(AttributeTargets.Enum)),
                FrameworkEnumValue(AttributeTargets.Struct));
            using var attrWriter = new CodeWriter();
            new AttributeStatement(typeof(AttributeUsageAttribute), [attrFlags]).Write(attrWriter);
            Assert.AreEqual(
                "[global::System.AttributeUsageAttribute(global::System.AttributeTargets.Class | global::System.AttributeTargets.Enum | global::System.AttributeTargets.Struct)]",
                attrWriter.ToString(false));

            // Mixed bitwise retains parens
            var mixedBitwise = new BinaryOperatorExpression("|", new BinaryOperatorExpression("&", a, b), c);
            using var bitwiseWriter = new CodeWriter();
            Return(mixedBitwise).Write(bitwiseWriter);
            Assert.AreEqual("return (a & b) | c;\n", bitwiseWriter.ToString(false));
        }

        [Test]
        public void CastRetainsOuterParensOnReceiversUnaryLambdaAndStackAlloc()
        {
            var x = new VariableExpression(typeof(object), "x");
            var n = new VariableExpression(typeof(int), "n");

            // Member access receiver keeps outer parens
            using var memberWriter = new CodeWriter();
            Return(x.CastTo(typeof(string)).Property("Length")).Write(memberWriter);
            Assert.AreEqual("return ((string)x).Length;\n", memberWriter.ToString(false));

            // Invocation receiver keeps outer parens
            using var invokeWriter = new CodeWriter();
            Return(x.CastTo(typeof(string)).Invoke("Trim")).Write(invokeWriter);
            Assert.AreEqual("return ((string)x).Trim();\n", invokeWriter.ToString(false));

            // Indexer receiver keeps outer parens
            using var indexWriter = new CodeWriter();
            Return(new IndexerExpression(x.CastTo(typeof(int[])), Literal(0))).Write(indexWriter);
            Assert.AreEqual("return ((int[])x)[0];\n", indexWriter.ToString(false));

            // Unary operand inside cast keeps outer parens
            using var unaryCastWriter = new CodeWriter();
            Return(new UnaryOperatorExpression("-", n, false).CastTo(typeof(long))).Write(unaryCastWriter);
            Assert.AreEqual("return ((long)-n);\n", unaryCastWriter.ToString(false));

            // Lambda operand inside cast keeps outer parens
            var lambda = new FuncExpression([], Static().Invoke("Foo"));
            using var lambdaCastWriter = new CodeWriter();
            Return(lambda.CastTo(typeof(Action))).Write(lambdaCastWriter);
            Assert.AreEqual("return ((global::System.Action)() => Foo());\n", lambdaCastWriter.ToString(false));

            // stackalloc operand inside cast keeps outer parens
            var stackAlloc = new NewArrayExpression(typeof(byte), Size: Literal(4), IsStackAlloc: true);
            using var stackAllocCastWriter = new CodeWriter();
            Return(stackAlloc.CastTo(typeof(Span<byte>))).Write(stackAllocCastWriter);
            Assert.AreEqual("return ((global::System.Span<byte>)stackalloc byte[4]);\n", stackAllocCastWriter.ToString(false));

            // AsExpression and unparenthesized binary operands inside cast keep outer parens
            using var asCastWriter = new CodeWriter();
            Return(new BinaryOperatorExpression("+", new AsExpression(x, typeof(string)).CastTo(typeof(object)), Literal("s"))).Write(asCastWriter);
            Assert.AreEqual("return ((object)x as string) + \"s\";\n", asCastWriter.ToString(false));

            using var bareBinaryCastWriter = new CodeWriter();
            Return(new BinaryOperatorExpression("*", new BinaryOperatorExpression("+", n, Literal(1), AddParentheses: false).CastTo(typeof(long)), Literal(2))).Write(bareBinaryCastWriter);
            Assert.AreEqual("return ((long)n + 1) * 2;\n", bareBinaryCastWriter.ToString(false));

            // checked keyword preserves parentheses around its binary operand
            using var checkedWriter = new CodeWriter();
            Return(Checked(new BinaryOperatorExpression("+", n, Literal(1)).As<int>())).Write(checkedWriter);
            Assert.AreEqual("return checked (n + 1);\n", checkedWriter.ToString(false));
        }

        [Test]
        public void TernaryOmitsRedundantConditionAndBranchParensAndKeepsNullCoalesceParens()
        {
            var a = new VariableExpression(typeof(string), "a");
            var b = new VariableExpression(typeof(bool?), "b");
            var c = new VariableExpression(typeof(bool), "c");

            using var writer = new CodeWriter();
            Return(new TernaryConditionalExpression(a.Equal(Null), Null.CastTo(typeof(string)), a)).Write(writer);
            Assert.AreEqual("return a == null ? (string)null : a;\n", writer.ToString(false));

            using var coalesceCondWriter = new CodeWriter();
            Return(new TernaryConditionalExpression(b.NullCoalesce(c), Literal(1), Literal(0))).Write(coalesceCondWriter);
            Assert.AreEqual("return (b ?? c) ? 1 : 0;\n", coalesceCondWriter.ToString(false));
        }

        [Test]
        public void StandaloneToDisplayStringRemainsConservative()
        {
            var a = new VariableExpression(typeof(int), "a");
            var b = new VariableExpression(typeof(int), "b");
            Assert.AreEqual("(a == b)", a.Equal(b).ToDisplayString());
            Assert.AreEqual("((long)a)", a.CastTo(typeof(long)).ToDisplayString());
        }

        [Test]
        public void EmittedPatternAndExpressionsCompileCleanly()
        {
            var status = new VariableExpression(typeof(int), "status");
            var rangePattern = ValueExpression.Empty.GreaterThanOrEqual(Literal(200))
                .AndExpr(ValueExpression.Empty.LessThan(Literal(300)));
            var sw = new SwitchStatement(status, [
                new SwitchCaseStatement(rangePattern, Return(True)),
                SwitchCaseStatement.Default(Return(False))
            ]);

            using var writer = new CodeWriter();
            sw.Write(writer);
            var source = $"public class C {{ public bool M(int status) {{ {writer.ToString(false)} }} }}";
            var tree = CSharpSyntaxTree.ParseText(source);
            var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("ParenCheck", [tree], refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
        }
    }
}
