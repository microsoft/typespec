// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Providers;
using Microsoft.TypeSpec.Generator.Tests.Common;
using NUnit.Framework;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Tests.Writers
{
    public class OptionalParameterDefaultTests
    {
        [SetUp]
        public void Setup() => MockHelpers.LoadMockGenerator();

        [TestCase(typeof(CancellationToken), "global::System.Threading.CancellationToken value = default")]
        [TestCase(typeof(string), "string value = null")]
        [TestCase(typeof(int?), "int? value = null")]
        public void DefaultOfExactParameterTypeHasNoCast(Type type, string expected)
        {
            var parameterType = new CSharpType(type);
            using var writer = new CodeWriter();
            writer.WriteParameter(new ParameterProvider("value", $"The value.", parameterType, DefaultOf(parameterType)));
            Assert.AreEqual(expected, writer.ToString(false));
        }

        [Test]
        public void LiteralNullWithExactReferenceTypeHasNoCast()
        {
            using var writer = new CodeWriter();
            writer.WriteParameter(new ParameterProvider("value", $"The value.", typeof(string), new LiteralExpression(null).CastTo(typeof(string))));
            Assert.AreEqual("string value = null", writer.ToString(false));
        }

        [Test]
        public void MismatchedAndNonDefaultCastsRemain()
        {
            using var mismatched = new CodeWriter();
            mismatched.WriteParameter(new ParameterProvider("value", $"The value.", typeof(long), Default.CastTo(typeof(int))));
            Assert.AreEqual("long value = ((int)default)", mismatched.ToString(false));

            using var nonDefault = new CodeWriter();
            nonDefault.WriteParameter(new ParameterProvider("value", $"The value.", typeof(int), Literal(1).CastTo(typeof(int))));
            Assert.AreEqual("int value = ((int)1)", nonDefault.ToString(false));

            using var nullableMismatch = new CodeWriter();
            nullableMismatch.WriteParameter(new ParameterProvider("value", $"The value.", new CSharpType(typeof(int), true), Null.CastTo(typeof(int))));
            Assert.AreEqual("int? value = ((int)null)", nullableMismatch.ToString(false));

            using var referenceMismatch = new CodeWriter();
            referenceMismatch.WriteParameter(new ParameterProvider("value", $"The value.", typeof(string), Null.CastTo(new CSharpType(typeof(string), true))));
            Assert.AreEqual("string value = ((string)null)", referenceMismatch.ToString(false));

            using var invalidNull = new CodeWriter();
            invalidNull.WriteParameter(new ParameterProvider("value", $"The value.", typeof(int), Null.CastTo(typeof(int))));
            Assert.AreEqual("int value = ((int)null)", invalidNull.ToString(false));

            using var keywordWithOperand = new CodeWriter();
            keywordWithOperand.WriteParameter(new ParameterProvider("value", $"The value.", typeof(int), new KeywordExpression("default", Literal(1)).CastTo(typeof(int))));
            Assert.AreEqual("int value = ((int)default 1)", keywordWithOperand.ToString(false));
        }

        [Test]
        public void UnconstrainedGenericNullCastRemains()
        {
            var genericType = new CSharpType(typeof(GenericHolder<>).GetGenericArguments()[0]);
            using var writer = new CodeWriter();
            writer.WriteParameter(new ParameterProvider("value", $"The value.", genericType, Null.CastTo(genericType)));
            Assert.AreEqual("T value = ((T)null)", writer.ToString(false));
        }

        private class GenericHolder<T> { }

        [Test]
        public void ParameterMutationAndExpressionIdentityArePreserved()
        {
            var value = Default.CastTo(new CSharpType(typeof(int)));
            var parameter = new ParameterProvider("value", $"The value.", new CSharpType(typeof(int)), value);
            using var exact = new CodeWriter();
            exact.WriteParameter(parameter);
            Assert.AreEqual("int value = default", exact.ToString(false));
            Assert.AreSame(value, parameter.DefaultValue);

            parameter.Type = typeof(long);
            using var changed = new CodeWriter();
            changed.WriteParameter(parameter);
            Assert.AreEqual("long value = ((int)default)", changed.ToString(false));
            Assert.AreSame(value, parameter.DefaultValue);
        }

        [Test]
        public void DefaultOfOutsideParameterRetainsCast()
        {
            Assert.AreEqual("((int)default)", DefaultOf(typeof(int)).ToDisplayString());
            Assert.AreEqual("((string)null)", DefaultOf(typeof(string)).ToDisplayString());
        }

        [Test]
        public void CancellationTokenDefaultCompilesBeforeReduction()
        {
            using var writer = new CodeWriter();
            writer.WriteParameter(new ParameterProvider("cancellationToken", $"The cancellation token.", typeof(CancellationToken), DefaultOf(typeof(CancellationToken))));
            var tree = CSharpSyntaxTree.ParseText($"public class C {{ public void M({writer.ToString(false)}) {{ }} }}");
            var trustedAssemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
            var references = trustedAssemblies.Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("OptionalDefault", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
        }
    }
}
