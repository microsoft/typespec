// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.Expressions;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.SourceInput;
using Microsoft.TypeSpec.Generator.Statements;
using static Microsoft.TypeSpec.Generator.Snippets.Snippet;

namespace Microsoft.TypeSpec.Generator.Providers
{
    internal sealed class NamedTypeSymbolProvider : TypeProvider
    {
        private static readonly ConditionalWeakTable<Compilation, string[]> _globalUsingNamespaceCandidates = new();
        private INamedTypeSymbol _namedTypeSymbol;
        private readonly Compilation _compilation;
        private string? _metadataName;
        private string? _metadataSimpleName;
        private TypeProvider? _baseTypeProvider;

        public NamedTypeSymbolProvider(INamedTypeSymbol namedTypeSymbol, Compilation compilation)
        {
            _namedTypeSymbol = namedTypeSymbol;
            _compilation = compilation;
            IsExperimental = HasExperimentalAttribute(namedTypeSymbol);
        }

        internal string MetadataName
        {
            get
            {
                if (_metadataName != null)
                {
                    return _metadataName;
                }

                var ns = _namedTypeSymbol.ContainingNamespace.GetFullyQualifiedNameFromDisplayString();
                var typeName = GetMetadataName(_namedTypeSymbol);
                _metadataName = string.IsNullOrEmpty(ns) ? typeName : $"{ns}.{typeName}";
                return _metadataName;
            }
        }

        internal string MetadataSimpleName => _metadataSimpleName ??= _namedTypeSymbol.Name;

        internal bool IsExperimental { get; }

    internal IEnumerable<string> DeclaredMemberNames => _namedTypeSymbol.GetMembers().Select(member => member.Name);

        // Explicit flattening may be referenced by a storage-free forwarding helper.
        // Do not admit constructors, custom storage/accessors, or arbitrary method bodies.
        internal bool HasOnlyNonWireForwardingMethods =>
            Properties.Count == 0 && Fields.Count == 0 && Constructors.Count == 0 && Methods.Count > 0 &&
            _namedTypeSymbol.GetTypeMembers().Length == 0 &&
            _namedTypeSymbol.GetMembers().OfType<IMethodSymbol>().Where(m => !m.IsImplicitlyDeclared).All(method =>
                method.MethodKind == MethodKind.Ordinary && !method.IsStatic && method.ReturnsVoid &&
                method.Parameters is [var parameter] &&
                method.DeclaringSyntaxReferences is [var syntax] &&
                syntax.GetSyntax() is MethodDeclarationSyntax
                {
                    Body: null,
                    ExpressionBody.Expression: InvocationExpressionSyntax
                    {
                        Expression: IdentifierNameSyntax target,
                        ArgumentList.Arguments: [var argument]
                    }
                } && target.Identifier.ValueText == parameter.Name && argument.Expression is IdentifierNameSyntax);

        // ConstructorProvider intentionally does not retain custom bodies. Inspect
        // source syntax before allowing a customized owner through flattening; an
        // empty provider body is not evidence of a storage-free constructor.
        internal bool HasOnlyStorageFreeDelegatingConstructor =>
            _namedTypeSymbol.GetMembers() is var members && members.Length == 1 &&
            members[0] is IMethodSymbol { MethodKind: MethodKind.Constructor, IsStatic: false, IsImplicitlyDeclared: false, Parameters.Length: 0 } constructor &&
            constructor.DeclaringSyntaxReferences is [var syntax] &&
            syntax.GetSyntax() is ConstructorDeclarationSyntax
            {
                ExpressionBody: null,
                Body.Statements.Count: 0,
                Initializer: { } initializer
            } && initializer.ThisOrBaseKeyword.IsKind(SyntaxKind.ThisKeyword) &&
            initializer.ArgumentList.Arguments is [var argument] && argument.NameColon == null &&
            (argument.Expression.IsKind(SyntaxKind.DefaultLiteralExpression) || argument.Expression is DefaultExpressionSyntax);

        internal bool CanDelegateToFlattenedParameter(CSharpType parameterType)
        {
            var constructor = _namedTypeSymbol.InstanceConstructors.Single();
            var syntax = (ConstructorDeclarationSyntax)constructor.DeclaringSyntaxReferences.Single().GetSyntax();
            var expression = syntax.Initializer!.ArgumentList.Arguments.Single().Expression;
            // A typed default keeps its original CLR type after projection. Unlike the
            // default literal, default(Wrapper) cannot bind to a replacement scalar slot.
            return expression is not DefaultExpressionSyntax ||
                _compilation.GetSemanticModel(expression.SyntaxTree).GetTypeInfo(expression).Type is { } type &&
                type.GetCSharpType().Equals(parameterType);
        }

        private static bool HasExperimentalAttribute(ISymbol symbol)
            => symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == typeof(ExperimentalAttribute).FullName);

        // Nested declarations are not materialized as providers for this symbol-backed view.
        internal bool HasPublicApiNestedTypes => _namedTypeSymbol.GetTypeMembers().Any(type =>
            type.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected or
                Accessibility.ProtectedOrInternal or Accessibility.ProtectedAndInternal);

        private protected sealed override NamedTypeSymbolProvider? BuildCustomCodeView(string? generatedTypeName = default, string? generatedTypeNamespace = default) => null;
        private protected sealed override TypeProvider? BuildLastContractView(string? generatedTypeName = default, string? generatedTypeNamespace = default) => null;

        protected override CSharpType[] GetTypeArguments() =>
            [.. _namedTypeSymbol.TypeParameters.Select(parameter => parameter.GetCSharpType())];

        private static string GetMetadataName(INamedTypeSymbol symbol)
        {
            if (symbol.ContainingType is null)
            {
                return symbol.MetadataName;
            }

            return $"{GetMetadataName(symbol.ContainingType)}+{symbol.MetadataName}";
        }

        protected override string BuildRelativeFilePath() => throw new InvalidOperationException("This type should not be writing in generation");

        protected override string BuildName() => _namedTypeSymbol.Name;

        protected override string BuildNamespace() => _namedTypeSymbol.ContainingNamespace.GetFullyQualifiedNameFromDisplayString();

        protected override IReadOnlyList<AttributeStatement> BuildAttributes()
            => [.. _namedTypeSymbol.GetAttributes().Select(a => new AttributeStatement(a))];

        protected internal override CSharpType[] BuildImplements()
            => [.. _namedTypeSymbol.AllInterfaces.Select(i => i.GetCSharpType())];

        internal override TypeProvider? BaseTypeProvider => _baseTypeProvider ??= BuildBaseTypeProvider();

        private TypeProvider? BuildBaseTypeProvider()
        {
            if (ShouldSkipBaseType(_namedTypeSymbol.BaseType))
            {
                return null;
            }

            return new NamedTypeSymbolProvider(_namedTypeSymbol.BaseType!, _compilation);
        }

        protected override CSharpType? BuildBaseType()
        {
            if (ShouldSkipBaseType(_namedTypeSymbol.BaseType))
            {
                return null;
            }

            return _namedTypeSymbol.BaseType!.GetCSharpType();
        }

        private bool ShouldSkipBaseType(INamedTypeSymbol? baseType)
            => baseType == null
                || baseType.SpecialType == SpecialType.System_Object
                || baseType.SpecialType == SpecialType.System_ValueType
                || baseType.SpecialType == SpecialType.System_Array
                || baseType.SpecialType == SpecialType.System_Enum
                || TypeSymbolExtensions.ContainsTypeAsArgument(baseType, _namedTypeSymbol);

        protected override TypeSignatureModifiers BuildDeclarationModifiers()
        {
            var declaredModifiers = GetAccessModifiers(_namedTypeSymbol.DeclaredAccessibility);
            if (_namedTypeSymbol.IsReadOnly)
            {
                declaredModifiers |= TypeSignatureModifiers.ReadOnly;
            }
            if (_namedTypeSymbol.IsStatic)
            {
                declaredModifiers |= TypeSignatureModifiers.Static;
            }
            if (_namedTypeSymbol.IsAbstract)
            {
                declaredModifiers |= TypeSignatureModifiers.Abstract;
            }
            switch (_namedTypeSymbol.TypeKind)
            {
                case TypeKind.Class:
                    declaredModifiers |= TypeSignatureModifiers.Class;
                    if (_namedTypeSymbol.IsSealed)
                    {
                        declaredModifiers |= TypeSignatureModifiers.Sealed;
                    }
                    break;
                case TypeKind.Enum:
                    declaredModifiers |= TypeSignatureModifiers.Enum;
                    break;
                case TypeKind.Struct:
                    declaredModifiers |= TypeSignatureModifiers.Struct;
                    break;
                case TypeKind.Interface:
                    declaredModifiers |= TypeSignatureModifiers.Interface;
                    break;
            }
            return declaredModifiers;

            static TypeSignatureModifiers GetAccessModifiers(Accessibility accessibility) => accessibility switch
            {
                Accessibility.Private => TypeSignatureModifiers.Private,
                Accessibility.Protected => TypeSignatureModifiers.Protected,
                Accessibility.Internal => TypeSignatureModifiers.Internal,
                Accessibility.Public => TypeSignatureModifiers.Public,
                Accessibility.ProtectedOrInternal => TypeSignatureModifiers.Protected | TypeSignatureModifiers.Internal,
                _ => TypeSignatureModifiers.None
            };
        }

        protected internal override FieldProvider[] BuildFields()
        {
            List<FieldProvider> fields = new List<FieldProvider>();
            foreach (var fieldSymbol in _namedTypeSymbol.GetMembers().OfType<IFieldSymbol>())
            {
                if (!fieldSymbol.Name.EndsWith("k__BackingField"))
                {
                    var modifiers = GetFieldsAccessModifier(fieldSymbol.DeclaredAccessibility);
                    if (fieldSymbol.IsStatic)
                    {
                        modifiers |= FieldModifiers.Static;
                    }
                    if (fieldSymbol.IsReadOnly)
                    {
                        modifiers |= FieldModifiers.ReadOnly;
                    }
                    if (fieldSymbol.IsConst)
                    {
                        modifiers |= FieldModifiers.Const;
                    }

                    var fieldProvider = new FieldProvider(
                        modifiers,
                        fieldSymbol.Type.GetCSharpType(),
                        fieldSymbol.Name,
                        this,
                        GetSymbolXmlDoc(fieldSymbol, "summary"),
                        initializationValue: GetFieldInitializer(fieldSymbol),
                        attributes: fieldSymbol.GetAttributes().Select(a => new AttributeStatement(a)).ToArray())
                    {
                        OriginalName = GetOriginalName(fieldSymbol)
                    };

                    fields.Add(fieldProvider);
                }
            }
            return [.. fields];
        }

        protected internal override PropertyProvider[] BuildProperties()
        {
            List<PropertyProvider> properties = new List<PropertyProvider>();
            foreach (var propertySymbol in _namedTypeSymbol.GetMembers().OfType<IPropertySymbol>())
            {
                var modifiers = GetAccessModifier(propertySymbol.DeclaredAccessibility);
                if (propertySymbol.IsStatic)
                {
                    modifiers |= MethodSignatureModifiers.Static;
                }
                if (propertySymbol.IsVirtual)
                {
                    modifiers |= MethodSignatureModifiers.Virtual;
                }
                if (propertySymbol.IsOverride)
                {
                    modifiers |= MethodSignatureModifiers.Override;
                }
                if (propertySymbol.IsAbstract)
                {
                    modifiers |= MethodSignatureModifiers.Abstract;
                }
                if (propertySymbol.IsSealed)
                {
                    modifiers |= MethodSignatureModifiers.Sealed;
                }

                var propertyProvider = new PropertyProvider(
                    GetSymbolXmlDoc(propertySymbol, "summary"),
                    modifiers,
                    propertySymbol.Type.GetCSharpType(),
                    propertySymbol.Name,
                    new AutoPropertyBody(
                        propertySymbol.SetMethod is not null,
                        propertySymbol.SetMethod is null
                            ? MethodSignatureModifiers.None
                            : GetAccessModifier(propertySymbol.SetMethod.DeclaredAccessibility),
                        GetPropertyInitializer(propertySymbol)),
                    this,
                    attributes: propertySymbol.GetAttributes().Select(a => new AttributeStatement(a)).ToArray())
                {
                    OriginalName = GetOriginalName(propertySymbol),
                    IsInitOnly = propertySymbol.SetMethod?.IsInitOnly == true,
                    HasUnsupportedBaseContract = propertySymbol.IsIndexer || propertySymbol.ReturnsByRef ||
                        propertySymbol.ReturnsByRefReadonly || propertySymbol.IsRequired ||
                        propertySymbol.GetMethod is null ||
                        propertySymbol.GetMethod.DeclaredAccessibility != propertySymbol.DeclaredAccessibility,
                    CustomProvider = new(() => propertySymbol.Type is INamedTypeSymbol propertyNamedTypeSymbol
                        ? new NamedTypeSymbolProvider(propertyNamedTypeSymbol, _compilation)
                        : null)
                };
                properties.Add(propertyProvider);
            }
            return [.. properties];
        }

        private ValueExpression? GetPropertyInitializer(IPropertySymbol propertySymbol)
        {
            var syntaxReference = propertySymbol.DeclaringSyntaxReferences.FirstOrDefault();
            if (syntaxReference?.GetSyntax() is PropertyDeclarationSyntax propertySyntax)
            {
                var initializerValue = propertySyntax.Initializer?.Value;
                if (initializerValue == null)
                {
                    return null;
                }

                // Get the semantic model to evaluate constant values
                var semanticModel = _compilation.GetSemanticModel(propertySyntax.SyntaxTree);
                // Check if this is an enum member access
                var symbolInfo = semanticModel.GetSymbolInfo(initializerValue);
                if (symbolInfo.Symbol is IFieldSymbol fieldSymbol
                    && fieldSymbol.ContainingType?.TypeKind == TypeKind.Enum)
                {
                    var enumType = fieldSymbol.ContainingType.GetCSharpType();
                    return new MemberExpression(TypeReferenceExpression.FromType(enumType), fieldSymbol.Name);
                }

                var constantValue = semanticModel.GetConstantValue(initializerValue);

                if (constantValue.HasValue)
                {
                    return Literal(constantValue.Value);
                }

                // For non-constant expressions, return the expression text
                return Literal(initializerValue.ToString());
            }
            return null;
        }

        private static LiteralExpression? GetFieldInitializer(IFieldSymbol fieldSymbol)
        {
            return fieldSymbol.HasConstantValue &&
                fieldSymbol.ConstantValue != null &&
                LiteralExpression.TryCreate(fieldSymbol.ConstantValue, out var initializer)
                ? initializer
                : null;
        }

        private static string? GetOriginalName(ISymbol symbol)
        {
            var codeGenAttribute = symbol.GetAttributes().SingleOrDefault(
                a => a.AttributeClass?.Name == CodeGenAttributes.CodeGenMemberAttributeName);
            string? originalName = null;
            if (codeGenAttribute != null)
            {
                CodeGenAttributes.TryGetCodeGenMemberAttributeValue(codeGenAttribute, out originalName);
            }

            return originalName;
        }

        protected internal override ConstructorProvider[] BuildConstructors()
        {
            List<ConstructorProvider> constructors = new List<ConstructorProvider>();
            foreach (var constructorSymbol in _namedTypeSymbol.Constructors)
            {
                if (constructorSymbol.IsImplicitlyDeclared)
                {
                    continue;
                }

                var initializer = ExtractConstructorInitializer(constructorSymbol);
                var signature = new ConstructorSignature(
                    Type,
                    GetSymbolXmlDoc(constructorSymbol, "summary"),
                    GetAccessModifier(constructorSymbol.DeclaredAccessibility),
                    [.. constructorSymbol.Parameters.Select(p => ConvertToParameterProvider(constructorSymbol, p))],
                    attributes: [.. constructorSymbol.GetAttributes()
                        .Where(a => a.AttributeClass?.ToDisplayString() == typeof(ExperimentalAttribute).FullName)
                        .Select(a => new AttributeStatement(a))],
                    initializer: initializer);
                constructors.Add(new ConstructorProvider(signature, MethodBodyStatement.Empty, this));
            }
            return [.. constructors];
        }

        protected internal override MethodProvider[] BuildMethods()
        {
            List<MethodProvider> methods = new List<MethodProvider>();
            foreach (var methodSymbol in _namedTypeSymbol.GetMembers().OfType<IMethodSymbol>())
            {
                // skip property accessors
                if (methodSymbol.AssociatedSymbol is IPropertySymbol)
                {
                    continue;
                }

                // skip constructors
                if (methodSymbol.MethodKind == MethodKind.Constructor)
                {
                    continue;
                }

                var modifiers = GetAccessModifier(methodSymbol.DeclaredAccessibility);

                // We want the simple name for the method, not the full name which matches the behavior for generated types
                var format = new SymbolDisplayFormat(
                    memberOptions: SymbolDisplayMemberOptions.None,
                    kindOptions: SymbolDisplayKindOptions.None);

                AddAdditionalModifiers(methodSymbol, ref modifiers);

                bool isPartialDeclaration = IsPartialMethodDeclaration(methodSymbol);
                if (isPartialDeclaration)
                {
                    modifiers |= MethodSignatureModifiers.Partial;
                }

                var explicitInterface = methodSymbol.ExplicitInterfaceImplementations.FirstOrDefault();

                // For conversion operators, use the target type name as the method name to match generated code
                string methodName;
                if (methodSymbol.MethodKind == MethodKind.Conversion)
                {
                    // Use the return type name for conversion operators (explicit/implicit)
                    methodName = methodSymbol.ReturnType.Name;
                }
                else
                {
                    methodName = methodSymbol.ToDisplayString(format);
                }

                var signature = new MethodSignature(
                    methodName,
                    GetSymbolXmlDoc(methodSymbol, "summary"),
                    // remove private modifier for explicit interface implementations
                    explicitInterface != null ? modifiers & ~MethodSignatureModifiers.Private : modifiers,
                    GetNullableCSharpType(methodSymbol.ReturnType),
                    GetSymbolXmlDoc(methodSymbol, "returns"),
                    [.. methodSymbol.Parameters.Select(p => ConvertToParameterProvider(methodSymbol, p))],
                    Attributes: [.. methodSymbol.GetAttributes()
                        .Where(a => a.AttributeClass?.ToDisplayString() == typeof(ExperimentalAttribute).FullName)
                        .Select(a => new AttributeStatement(a))],
                    GenericArguments: methodSymbol.TypeParameters.IsEmpty
                        ? null
                        : [.. methodSymbol.TypeParameters.Select(parameter => parameter.GetCSharpType())],
                    ExplicitInterface: explicitInterface?.ContainingType?.GetCSharpType())
                {
                    HasUnsupportedBaseContract = methodSymbol.ReturnsByRef || methodSymbol.ReturnsByRefReadonly ||
                        methodSymbol.IsVararg
                };

                methods.Add(new MethodProvider(signature, MethodBodyStatement.Empty, this));
            }
            return [.. methods];
        }

        protected internal override IReadOnlyList<CSharpType> BuildBodyDependencyTypes()
        {
            var dependencies = new HashSet<CSharpType>();
            foreach (var syntaxReference in _namedTypeSymbol.DeclaringSyntaxReferences)
            {
                var syntax = syntaxReference.GetSyntax();
                if (IsGeneratedSourceFile(syntax.SyntaxTree.FilePath))
                {
                    continue;
                }

                AddBodyDependencyTypes(syntax, dependencies);
            }

            return [.. dependencies];
        }

        protected internal override IReadOnlyList<CSharpType> BuildSignatureDependencyTypes()
        {
            var dependencies = new HashSet<CSharpType>();
            foreach (var syntaxReference in _namedTypeSymbol.DeclaringSyntaxReferences)
            {
                var syntax = syntaxReference.GetSyntax();
                if (IsGeneratedSourceFile(syntax.SyntaxTree.FilePath) ||
                    syntax is not TypeDeclarationSyntax typeDeclaration ||
                    !IsPublic(typeDeclaration.Modifiers))
                {
                    continue;
                }

                var semanticModel = _compilation.GetSemanticModel(typeDeclaration.SyntaxTree);
                var namespaceCandidates = GetNamespaceCandidates(typeDeclaration, semanticModel);
                AddPublicTypeSignatureDependencyTypes(typeDeclaration, dependencies, semanticModel, namespaceCandidates);
            }

            return [.. dependencies];
        }

        private void AddBodyDependencyTypes(SyntaxNode syntax, HashSet<CSharpType> dependencies)
        {
            var semanticModel = _compilation.GetSemanticModel(syntax.SyntaxTree);
            AddSyntaxTypeReferences(syntax, dependencies, semanticModel, GetNamespaceCandidates(syntax, semanticModel));

            foreach (var invocation in syntax.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var invocationName = GetInvocationName(invocation);
                if (invocationName == null)
                {
                    continue;
                }

                foreach (var provider in CodeModelGenerator.Instance.GetCustomCodeMethodDependencies(invocationName))
                {
                    dependencies.Add(provider.Type);
                }
            }
        }

        private void AddPublicSignatureDependencyTypes(MemberDeclarationSyntax member, HashSet<CSharpType> dependencies)
        {
            var semanticModel = _compilation.GetSemanticModel(member.SyntaxTree);
            var namespaceCandidates = GetNamespaceCandidates(member, semanticModel);
            switch (member)
            {
                case MethodDeclarationSyntax method:
                    AddSyntaxTypeReferences(method.ReturnType, dependencies, semanticModel, namespaceCandidates);
                    AddSyntaxTypeReferences(method.ParameterList, dependencies, semanticModel, namespaceCandidates);
                    AddSyntaxTypeReferences(method.ConstraintClauses, dependencies, semanticModel, namespaceCandidates);
                    break;
                case ConstructorDeclarationSyntax constructor:
                    AddSyntaxTypeReferences(constructor.ParameterList, dependencies, semanticModel, namespaceCandidates);
                    break;
                case ConversionOperatorDeclarationSyntax conversion:
                    AddSyntaxTypeReferences(conversion.Type, dependencies, semanticModel, namespaceCandidates);
                    AddSyntaxTypeReferences(conversion.ParameterList, dependencies, semanticModel, namespaceCandidates);
                    break;
                case OperatorDeclarationSyntax @operator:
                    AddSyntaxTypeReferences(@operator.ReturnType, dependencies, semanticModel, namespaceCandidates);
                    AddSyntaxTypeReferences(@operator.ParameterList, dependencies, semanticModel, namespaceCandidates);
                    break;
                case PropertyDeclarationSyntax property:
                    AddSyntaxTypeReferences(property.Type, dependencies, semanticModel, namespaceCandidates);
                    break;
                case IndexerDeclarationSyntax indexer:
                    AddSyntaxTypeReferences(indexer.Type, dependencies, semanticModel, namespaceCandidates);
                    AddSyntaxTypeReferences(indexer.ParameterList, dependencies, semanticModel, namespaceCandidates);
                    break;
                case FieldDeclarationSyntax field:
                    AddSyntaxTypeReferences(field.Declaration.Type, dependencies, semanticModel, namespaceCandidates);
                    break;
                case EventFieldDeclarationSyntax eventField:
                    AddSyntaxTypeReferences(eventField.Declaration.Type, dependencies, semanticModel, namespaceCandidates);
                    break;
                case EventDeclarationSyntax @event:
                    AddSyntaxTypeReferences(@event.Type, dependencies, semanticModel, namespaceCandidates);
                    break;
                case DelegateDeclarationSyntax @delegate:
                    AddSyntaxTypeReferences(@delegate.ReturnType, dependencies, semanticModel, namespaceCandidates);
                    AddSyntaxTypeReferences(@delegate.ParameterList, dependencies, semanticModel, namespaceCandidates);
                    AddSyntaxTypeReferences(@delegate.ConstraintClauses, dependencies, semanticModel, namespaceCandidates);
                    break;
                case TypeDeclarationSyntax type:
                    AddPublicTypeSignatureDependencyTypes(type, dependencies, semanticModel, namespaceCandidates);
                    break;
                case BaseTypeDeclarationSyntax type:
                    AddSyntaxTypeReferences(type.BaseList, dependencies, semanticModel, namespaceCandidates);
                    break;
            }
        }

        private void AddPublicTypeSignatureDependencyTypes(
            TypeDeclarationSyntax typeDeclaration,
            HashSet<CSharpType> dependencies,
            SemanticModel semanticModel,
            IReadOnlyList<string> namespaceCandidates)
        {
            AddSyntaxTypeReferences(typeDeclaration.BaseList, dependencies, semanticModel, namespaceCandidates);
            AddSyntaxTypeReferences(typeDeclaration.ConstraintClauses, dependencies, semanticModel, namespaceCandidates);
            foreach (var member in typeDeclaration.Members)
            {
                if (IsPublicApiMember(member))
                {
                    AddPublicSignatureDependencyTypes(member, dependencies);
                }
            }
        }

        private static void AddSyntaxTypeReferences(SyntaxNode? node, HashSet<CSharpType> dependencies, SemanticModel semanticModel, IReadOnlyList<string> namespaceCandidates)
        {
            if (node == null)
            {
                return;
            }

            foreach (var type in node.DescendantNodesAndSelf().OfType<TypeSyntax>())
            {
                if (type.IsPartOfStructuredTrivia() ||
                    type.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax)
                {
                    continue;
                }

                AddSyntaxTypeReference(type, dependencies, semanticModel, namespaceCandidates);
            }
        }

        private static void AddSyntaxTypeReferences(IEnumerable<SyntaxNode> nodes, HashSet<CSharpType> dependencies, SemanticModel semanticModel, IReadOnlyList<string> namespaceCandidates)
        {
            foreach (var node in nodes)
            {
                AddSyntaxTypeReferences(node, dependencies, semanticModel, namespaceCandidates);
            }
        }

        private static bool IsPublicApiMember(MemberDeclarationSyntax member)
            => member switch
            {
                EventDeclarationSyntax @event => IsPublic(@event.Modifiers) || IsImplicitPublicInterfaceMember(@event),
                EventFieldDeclarationSyntax @event => IsPublic(@event.Modifiers) || IsImplicitPublicInterfaceMember(@event),
                BaseFieldDeclarationSyntax field => IsPublic(field.Modifiers) || IsImplicitPublicInterfaceMember(field),
                BaseMethodDeclarationSyntax method => IsPublic(method.Modifiers) || IsImplicitPublicInterfaceMember(method),
                BasePropertyDeclarationSyntax property => IsPublic(property.Modifiers) || IsImplicitPublicInterfaceMember(property),
                DelegateDeclarationSyntax @delegate => IsPublic(@delegate.Modifiers) || IsImplicitPublicInterfaceMember(@delegate),
                BaseTypeDeclarationSyntax type => IsPublic(type.Modifiers) || IsImplicitPublicInterfaceMember(type),
                _ => false
            };

        private static bool IsPublic(SyntaxTokenList modifiers)
            => modifiers.Any(static modifier => modifier.IsKind(SyntaxKind.PublicKeyword)) ||
                (modifiers.Any(static modifier => modifier.IsKind(SyntaxKind.ProtectedKeyword)) &&
                 !modifiers.Any(static modifier => modifier.IsKind(SyntaxKind.PrivateKeyword)));

        private static bool IsImplicitPublicInterfaceMember(MemberDeclarationSyntax member)
            => member.Parent is InterfaceDeclarationSyntax &&
                !member.Modifiers.Any(static modifier =>
                    modifier.IsKind(SyntaxKind.PrivateKeyword) ||
                    modifier.IsKind(SyntaxKind.InternalKeyword));

        private static bool IsGeneratedSourceFile(string filePath) =>
            filePath.Contains("/Generated/", StringComparison.Ordinal) ||
            filePath.Contains("\\Generated\\", StringComparison.Ordinal);

        private static CSharpType CreateUnresolvedDependencyType(string name, int genericArgumentCount = 0)
            => new(
                name,
                string.Empty,
                isValueType: false,
                isNullable: false,
                declaringType: null,
                args: [.. Enumerable.Range(0, genericArgumentCount).Select(static _ => CreateUnresolvedDependencyType(string.Empty))],
                isPublic: false,
                isStruct: false);

        private static void AddSyntaxTypeReference(TypeSyntax type, HashSet<CSharpType> dependencies, SemanticModel semanticModel, IReadOnlyList<string> namespaceCandidates)
        {
            if (TryAddSemanticTypeReference(type, dependencies, semanticModel))
            {
                return;
            }

            if (!IsSyntacticTypeReference(type))
            {
                return;
            }

            switch (type)
            {
                case IdentifierNameSyntax identifier:
                    AddUnresolvedDependencyType(dependencies, identifier.Identifier.ValueText, namespaceCandidates);
                    break;
                case GenericNameSyntax genericName:
                    AddUnresolvedDependencyType(dependencies, genericName.Identifier.ValueText, namespaceCandidates, genericName.TypeArgumentList.Arguments.Count);
                    foreach (var argument in genericName.TypeArgumentList.Arguments)
                    {
                        AddSyntaxTypeReference(argument, dependencies, semanticModel, namespaceCandidates);
                    }
                    break;
                case QualifiedNameSyntax qualifiedName:
                    AddQualifiedUnresolvedDependencyType(dependencies, qualifiedName, semanticModel, namespaceCandidates);
                    if (qualifiedName.Right is GenericNameSyntax qualifiedGenericName)
                    {
                        foreach (var argument in qualifiedGenericName.TypeArgumentList.Arguments)
                        {
                            AddSyntaxTypeReference(argument, dependencies, semanticModel, namespaceCandidates);
                        }
                    }
                    break;
                case AliasQualifiedNameSyntax aliasQualifiedName:
                    AddSyntaxTypeReference(aliasQualifiedName.Name, dependencies, semanticModel, namespaceCandidates);
                    break;
                case ArrayTypeSyntax arrayType:
                    AddSyntaxTypeReference(arrayType.ElementType, dependencies, semanticModel, namespaceCandidates);
                    break;
                case NullableTypeSyntax nullableType:
                    AddSyntaxTypeReference(nullableType.ElementType, dependencies, semanticModel, namespaceCandidates);
                    break;
                case PointerTypeSyntax pointerType:
                    AddSyntaxTypeReference(pointerType.ElementType, dependencies, semanticModel, namespaceCandidates);
                    break;
                case TupleTypeSyntax tupleType:
                    foreach (var element in tupleType.Elements)
                    {
                        AddSyntaxTypeReference(element.Type, dependencies, semanticModel, namespaceCandidates);
                    }
                    break;
            }
        }

        private static bool TryAddSemanticTypeReference(TypeSyntax type, HashSet<CSharpType> dependencies, SemanticModel semanticModel)
        {
            var typeSymbol = semanticModel.GetTypeInfo(type).Type ??
                semanticModel.GetTypeInfo(type).ConvertedType ??
                (semanticModel.GetSymbolInfo(type).Symbol as INamedTypeSymbol);
            if (typeSymbol is not INamedTypeSymbol namedTypeSymbol ||
                namedTypeSymbol.TypeKind == TypeKind.Error ||
                namedTypeSymbol.SpecialType == SpecialType.System_Void)
            {
                return false;
            }

            dependencies.Add(namedTypeSymbol.GetCSharpType());
            return true;
        }

        private static void AddUnresolvedDependencyType(HashSet<CSharpType> dependencies, string name, IReadOnlyList<string> namespaceCandidates, int genericArgumentCount = 0)
        {
            if (string.Equals(name, "var", StringComparison.Ordinal) ||
                string.Equals(name, "dynamic", StringComparison.Ordinal))
            {
                return;
            }

            dependencies.Add(CreateUnresolvedDependencyType(name, genericArgumentCount));
            foreach (var ns in namespaceCandidates)
            {
                dependencies.Add(CreateDependencyType(name, ns, genericArgumentCount));
            }
        }

        private static void AddQualifiedUnresolvedDependencyType(
            HashSet<CSharpType> dependencies,
            QualifiedNameSyntax qualifiedName,
            SemanticModel semanticModel,
            IReadOnlyList<string> namespaceCandidates)
        {
            var name = qualifiedName.Right.Identifier.ValueText;
            var arity = qualifiedName.Right is GenericNameSyntax genericName ? genericName.Arity : 0;
            var qualifier = qualifiedName.Left.ToString();
            const string globalAliasPrefix = "global::";
            if (qualifier.StartsWith(globalAliasPrefix, StringComparison.Ordinal))
            {
                dependencies.Add(CreateDependencyType(name, qualifier.Substring(globalAliasPrefix.Length), arity));
                return;
            }

            var qualifierSymbol = semanticModel.GetSymbolInfo(qualifiedName.Left).Symbol;
            if (qualifierSymbol is INamespaceSymbol ||
                qualifierSymbol is INamedTypeSymbol { TypeKind: not TypeKind.Error })
            {
                dependencies.Add(CreateDependencyType(name, qualifierSymbol.ToDisplayString(), arity));
                return;
            }

            dependencies.Add(CreateDependencyType(name, qualifier, arity));
            foreach (var ns in namespaceCandidates)
            {
                dependencies.Add(CreateDependencyType(name, $"{ns}.{qualifier}", arity));
            }
            for (var scope = semanticModel.GetEnclosingSymbol(qualifiedName.SpanStart); scope != null; scope = scope.ContainingSymbol)
            {
                if (scope is INamedTypeSymbol || scope is INamespaceSymbol { IsGlobalNamespace: false })
                {
                    dependencies.Add(CreateDependencyType(name, $"{scope.ToDisplayString()}.{qualifier}", arity));
                }
            }
        }

        private static CSharpType CreateDependencyType(string name, string ns, int genericArgumentCount = 0)
            => new(
                name,
                ns,
                isValueType: false,
                isNullable: false,
                declaringType: null,
                args: [.. Enumerable.Range(0, genericArgumentCount).Select(static _ => CreateUnresolvedDependencyType(string.Empty))],
                isPublic: false,
                isStruct: false);

        private static IReadOnlyList<string> GetNamespaceCandidates(SyntaxNode node, SemanticModel semanticModel)
        {
            var namespaces = new HashSet<string>(StringComparer.Ordinal);
            for (var current = node; current != null; current = current.Parent)
            {
                switch (current)
                {
                    case BaseNamespaceDeclarationSyntax namespaceDeclaration:
                        namespaces.Add(namespaceDeclaration.Name.ToString());
                        foreach (var usingDirective in namespaceDeclaration.Usings)
                        {
                            AddUsingNamespace(namespaces, usingDirective, semanticModel);
                        }
                        break;
                }
            }

            if (node.SyntaxTree.GetRoot() is CompilationUnitSyntax compilationUnit)
            {
                foreach (var usingDirective in compilationUnit.Usings)
                {
                    AddUsingNamespace(namespaces, usingDirective, semanticModel);
                }
            }

            namespaces.UnionWith(GetGlobalUsingNamespaceCandidates(semanticModel.Compilation));
            return [.. namespaces];
        }

        internal static IReadOnlyList<string> GetGlobalUsingNamespaceCandidates(Compilation compilation)
            => _globalUsingNamespaceCandidates.GetValue(compilation, static compilation =>
            {
                HashSet<string>? namespaces = null;
                foreach (var syntaxTree in compilation.SyntaxTrees)
                {
                    if (syntaxTree.GetRoot() is not CompilationUnitSyntax compilationUnit)
                    {
                        continue;
                    }

                    foreach (var usingDirective in compilationUnit.Usings)
                    {
                        if (usingDirective.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                        {
                            namespaces ??= new HashSet<string>(StringComparer.Ordinal);
                            AddUsingNamespace(namespaces, usingDirective, compilation.GetSemanticModel(syntaxTree));
                        }
                    }
                }

                return namespaces is null ? [] : [.. namespaces];
            });

        private static void AddUsingNamespace(HashSet<string> namespaces, UsingDirectiveSyntax usingDirective, SemanticModel semanticModel)
        {
            if (usingDirective.Alias == null &&
                usingDirective.Name != null)
            {
                if (usingDirective.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) &&
                    semanticModel.GetSymbolInfo(usingDirective.Name).Symbol is INamedTypeSymbol { TypeKind: not TypeKind.Error } type)
                {
                    namespaces.Add(type.ToDisplayString());
                }
                else
                {
                    namespaces.Add(usingDirective.Name.ToString());
                }
            }
        }

        private static bool IsSyntacticTypeReference(TypeSyntax type)
        {
            var parent = type.Parent;
            return parent switch
            {
                ArrayTypeSyntax arrayType => arrayType.ElementType == type && IsSyntacticTypeReference(arrayType),
                NullableTypeSyntax nullableType => nullableType.ElementType == type && IsSyntacticTypeReference(nullableType),
                PointerTypeSyntax pointerType => pointerType.ElementType == type && IsSyntacticTypeReference(pointerType),
                TupleElementSyntax tupleElement => tupleElement.Type == type,
                TypeArgumentListSyntax typeArgumentList => typeArgumentList.Arguments.Contains(type),
                QualifiedNameSyntax qualifiedName => qualifiedName.Right == type && IsSyntacticTypeReference(qualifiedName),
                AliasQualifiedNameSyntax aliasQualifiedName => aliasQualifiedName.Name == type && IsSyntacticTypeReference(aliasQualifiedName),
                SimpleBaseTypeSyntax simpleBaseType => simpleBaseType.Type == type,
                ParameterSyntax parameter => parameter.Type == type,
                VariableDeclarationSyntax variableDeclaration => variableDeclaration.Type == type,
                PropertyDeclarationSyntax property => property.Type == type,
                IndexerDeclarationSyntax indexer => indexer.Type == type,
                MethodDeclarationSyntax method => method.ReturnType == type,
                LocalFunctionStatementSyntax localFunction => localFunction.ReturnType == type,
                DelegateDeclarationSyntax @delegate => @delegate.ReturnType == type,
                OperatorDeclarationSyntax @operator => @operator.ReturnType == type,
                ConversionOperatorDeclarationSyntax conversion => conversion.Type == type,
                TypeConstraintSyntax typeConstraint => typeConstraint.Type == type,
                ObjectCreationExpressionSyntax objectCreation => objectCreation.Type == type,
                MemberAccessExpressionSyntax memberAccess => memberAccess.Expression == type && LooksLikeTypeName(type),
                CastExpressionSyntax cast => cast.Type == type,
                BinaryExpressionSyntax binary =>
                    (binary.IsKind(SyntaxKind.IsExpression) || binary.IsKind(SyntaxKind.AsExpression)) &&
                    binary.Right == type,
                DeclarationPatternSyntax declarationPattern => declarationPattern.Type == type,
                TypePatternSyntax typePattern => typePattern.Type == type,
                RecursivePatternSyntax recursivePattern => recursivePattern.Type == type,
                DefaultExpressionSyntax @default => @default.Type == type,
                SizeOfExpressionSyntax sizeOf => sizeOf.Type == type,
                TypeOfExpressionSyntax typeOf => typeOf.Type == type,
                DeclarationExpressionSyntax declaration => declaration.Type == type,
                _ => IsNameOfTypeReference(type)
            };
        }

        private static bool IsNameOfTypeReference(TypeSyntax type)
        {
            if (!LooksLikeTypeName(type))
            {
                return false;
            }

            SyntaxNode current = type;
            while (current.Parent is MemberAccessExpressionSyntax memberAccess &&
                (memberAccess.Expression == current || memberAccess.Name == current))
            {
                current = memberAccess;
            }

            return current.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } } &&
                invocation.Expression is IdentifierNameSyntax identifier &&
                string.Equals(identifier.Identifier.ValueText, "nameof", StringComparison.Ordinal);
        }

        private static bool LooksLikeTypeName(TypeSyntax type)
            => type switch
            {
                IdentifierNameSyntax identifier => IsUppercaseIdentifier(identifier.Identifier.ValueText),
                GenericNameSyntax genericName => IsUppercaseIdentifier(genericName.Identifier.ValueText),
                QualifiedNameSyntax qualifiedName => LooksLikeTypeName(qualifiedName.Right),
                AliasQualifiedNameSyntax aliasQualifiedName => LooksLikeTypeName(aliasQualifiedName.Name),
                _ => false
            };

        private static bool IsUppercaseIdentifier(string name)
            => name.Length > 0 && char.IsUpper(name[0]);

        private static string? GetInvocationName(InvocationExpressionSyntax invocation)
            => invocation.Expression switch
            {
                IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
                MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
                GenericNameSyntax genericName => genericName.Identifier.ValueText,
                _ => null
            };

        private static bool IsPartialMethodDeclaration(IMethodSymbol methodSymbol)
        {
            foreach (var syntaxReference in methodSymbol.DeclaringSyntaxReferences)
            {
                if (syntaxReference.GetSyntax() is MethodDeclarationSyntax methodSyntax)
                {
                    bool hasPartialModifier = methodSyntax.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword));
                    bool hasNoBody = methodSyntax.Body == null && methodSyntax.ExpressionBody == null;
                    if (hasPartialModifier && hasNoBody)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        protected override bool GetIsEnum() => _namedTypeSymbol.TypeKind == TypeKind.Enum;

        protected override CSharpType BuildEnumUnderlyingType() => GetIsEnum() ? new CSharpType(typeof(int)) : throw new InvalidOperationException("This type is not an enum");

        private static ParameterProvider ConvertToParameterProvider(IMethodSymbol methodSymbol, IParameterSymbol parameterSymbol)
        {
            return new ParameterProvider(
                parameterSymbol.Name,
                FormattableStringHelpers.FromString(GetParameterXmlDocumentation(methodSymbol, parameterSymbol)) ?? FormattableStringHelpers.Empty,
                parameterSymbol.Type.GetCSharpType(),
                defaultValue: CreateDefaultValue(parameterSymbol),
                isIn: parameterSymbol.RefKind == RefKind.In,
                isOut: parameterSymbol.RefKind == RefKind.Out,
                isRef: parameterSymbol.RefKind == RefKind.Ref,
                isParams: parameterSymbol.IsParams)
            {
                HasUnsupportedParameterModifiers = parameterSymbol.RefKind is not
                    (RefKind.None or RefKind.Ref or RefKind.In or RefKind.Out),
                HasUnsupportedDefaultValue = parameterSymbol.IsOptional &&
                    (!parameterSymbol.HasExplicitDefaultValue ||
                        parameterSymbol.ExplicitDefaultValue is not (null or string or bool or int or double or float or long))
            };
        }

        private void AddAdditionalModifiers(IMethodSymbol methodSymbol, ref MethodSignatureModifiers modifiers)
        {
            if (methodSymbol.IsVirtual)
            {
                modifiers |= MethodSignatureModifiers.Virtual;
            }
            if (methodSymbol.IsOverride)
            {
                modifiers |= MethodSignatureModifiers.Override;
            }
            if (methodSymbol.IsSealed)
            {
                modifiers |= MethodSignatureModifiers.Sealed;
            }
            if (methodSymbol.IsAbstract)
            {
                modifiers |= MethodSignatureModifiers.Abstract;
            }
            if (methodSymbol.IsAsync)
            {
                modifiers |= MethodSignatureModifiers.Async;
            }
            if (methodSymbol.IsStatic)
            {
                modifiers |= MethodSignatureModifiers.Static;
            }
            if (methodSymbol.IsExtensionMethod)
            {
                modifiers |= MethodSignatureModifiers.Extension;
            }
            // Handle conversion operators (explicit and implicit)
            if (methodSymbol.MethodKind == MethodKind.Conversion)
            {
                modifiers |= MethodSignatureModifiers.Operator;
                // Check if it's explicit or implicit
                if (methodSymbol.Name == "op_Explicit")
                {
                    modifiers |= MethodSignatureModifiers.Explicit;
                }
                else if (methodSymbol.Name == "op_Implicit")
                {
                    modifiers |= MethodSignatureModifiers.Implicit;
                }
            }
            // Handle user-defined operators
            else if (methodSymbol.MethodKind == MethodKind.UserDefinedOperator)
            {
                modifiers |= MethodSignatureModifiers.Operator;
            }
        }

        private static FormattableString? GetSymbolXmlDoc(ISymbol propertySymbol, string tag)
        {
            var xmlDocumentation = propertySymbol.GetDocumentationCommentXml();
            if (!string.IsNullOrEmpty(xmlDocumentation))
            {
                XDocument xDocument = ParseXml(propertySymbol, xmlDocumentation);
                XElement? tagElement = xDocument.Descendants(tag).FirstOrDefault();
                try
                {
                    if (tagElement != null)
                    {
                        string processedContent = ProcessXmlContent(tagElement);
                        return FormattableStringHelpers.FromString(processedContent);
                    }
                }
                catch
                {
                    return FormattableStringHelpers.FromString(tagElement?.Value.Trim());
                }
            }
            return null;
        }

        private static string ProcessXmlContent(XElement element)
        {
            const string SeeTagName = "see";
            const string CrefAttributeName = "cref";
            const string SeeTagOpen = "<see cref=\"";
            const string SeeTagClose = "\"/>";

            var result = new StringBuilder(Math.Max(128, element.ToString().Length));

            foreach (var node in element.Nodes())
            {
                switch (node)
                {
                    case XText textNode:
                        result.Append(textNode.Value);
                        break;

                    case XElement childElement when string.Equals(childElement.Name.LocalName, SeeTagName, StringComparison.Ordinal):
                        var cref = childElement.Attribute(CrefAttributeName)?.Value;

                        if (!string.IsNullOrEmpty(cref))
                        {
                            // Find the type prefix ('T:') separator and strip it
                            int colonIndex = cref.IndexOf(':');
                            string cleanCref = colonIndex >= 0 ? cref.Substring(colonIndex + 1) : cref;

                            result.Append(SeeTagOpen)
                                  .Append(cleanCref)
                                  .Append(SeeTagClose);
                        }
                        else
                        {
                            result.Append(childElement.ToString());
                        }
                        break;

                    case XElement childElement:
                        result.Append(ProcessXmlContent(childElement));
                        break;
                }
            }

            string resultString = result.ToString();
            return resultString.Length > 0 && (char.IsWhiteSpace(resultString[0]) ||
                   char.IsWhiteSpace(resultString[resultString.Length - 1]))
                ? resultString.Trim()
                : resultString;
        }

        private static XDocument ParseXml(ISymbol docsSymbol, string xmlDocumentation)
        {
            XDocument xDocument;
            try
            {
                xDocument = XDocument.Parse(xmlDocumentation);
            }
            catch (XmlException ex)
            {
                var files = new List<string>();
                foreach (var reference in docsSymbol.DeclaringSyntaxReferences)
                {
                    files.Add(reference.SyntaxTree.FilePath);
                }

                throw new InvalidOperationException($"Failed to parse XML documentation for {docsSymbol.Name}. " +
                                                    $"The malformed XML documentation is located in one or more of the following files: {string.Join(',', files)}", ex);
            }

            return xDocument;
        }

        private static string? GetParameterXmlDocumentation(IMethodSymbol methodSymbol, IParameterSymbol parameterSymbol)
        {
            var xmlDocumentation = methodSymbol.GetDocumentationCommentXml();

            if (string.IsNullOrWhiteSpace(xmlDocumentation))
            {
                return null;
            }

            var xmlDoc = ParseXml(methodSymbol, xmlDocumentation);
            var paramElement = xmlDoc.Descendants("param")
                                     .FirstOrDefault(e => e.Attribute("name")?.Value == parameterSymbol.Name);

            return paramElement is null ? null : ProcessXmlContent(paramElement);
        }

        private static MethodSignatureModifiers GetAccessModifier(Accessibility accessibility) => accessibility switch
        {
            Accessibility.Private => MethodSignatureModifiers.Private,
            Accessibility.Protected => MethodSignatureModifiers.Protected,
            Accessibility.Internal => MethodSignatureModifiers.Internal,
            Accessibility.Public => MethodSignatureModifiers.Public,
            Accessibility.ProtectedOrInternal => MethodSignatureModifiers.Protected | MethodSignatureModifiers.Internal,
            Accessibility.ProtectedAndInternal => MethodSignatureModifiers.Protected | MethodSignatureModifiers.Private,
            _ => MethodSignatureModifiers.None
        };

        private static FieldModifiers GetFieldsAccessModifier(Accessibility accessibility) => accessibility switch
        {
            Accessibility.Private => FieldModifiers.Private,
            Accessibility.Protected => FieldModifiers.Protected,
            Accessibility.Internal => FieldModifiers.Internal,
            Accessibility.Public => FieldModifiers.Public,
            Accessibility.ProtectedOrInternal => FieldModifiers.Protected | FieldModifiers.Internal,
            Accessibility.ProtectedAndInternal => FieldModifiers.Protected | FieldModifiers.Private,
            _ => FieldModifiers.Private
        };

        private CSharpType? GetNullableCSharpType(ITypeSymbol typeSymbol)
        {
            var fullyQualifiedName = typeSymbol.GetFullyQualifiedName();
            if (fullyQualifiedName == "System.Void")
            {
                return null;
            }
            return typeSymbol.GetCSharpType();
        }

        private static ValueExpression? CreateDefaultValue(IParameterSymbol parameterSymbol)
        {
            if (!parameterSymbol.HasExplicitDefaultValue)
            {
                return null;
            }

            var explicitDefaultValue = parameterSymbol.ExplicitDefaultValue;
            if (explicitDefaultValue == null)
            {
                return Default;
            }

            return explicitDefaultValue switch
            {
                string stringValue => Literal(stringValue),
                bool boolValue => boolValue ? True : False,
                int intValue => Int(intValue),
                double doubleValue => Double(doubleValue),
                float floatValue => Float(floatValue),
                long longValue => Long(longValue),
                _ => Default
            };
        }

        private ConstructorInitializer? ExtractConstructorInitializer(IMethodSymbol constructorSymbol)
        {
            // Get the first syntax reference for the constructor
            var syntaxReference = constructorSymbol.DeclaringSyntaxReferences.FirstOrDefault();
            if (syntaxReference == null)
            {
                return null;
            }

            // Get the syntax node and cast to constructor declaration
            var syntaxNode = syntaxReference.GetSyntax();
            if (syntaxNode is not ConstructorDeclarationSyntax constructorSyntax)
            {
                return null;
            }

            // Check if there's an initializer
            if (constructorSyntax.Initializer == null)
            {
                return null;
            }

            // Determine if it's 'this' or 'base'
            var isBase = constructorSyntax.Initializer.ThisOrBaseKeyword.IsKind(SyntaxKind.BaseKeyword);

            // Extract arguments from the initializer
            var arguments = new List<ValueExpression>();
            foreach (var arg in constructorSyntax.Initializer.ArgumentList.Arguments)
            {
                // Convert argument syntax to appropriate expression
                var argumentExpression = ConvertArgumentToExpression(arg);
                if (argumentExpression != null)
                {
                    arguments.Add(argumentExpression);
                }
            }

            return new ConstructorInitializer(isBase, arguments);
        }

        private ValueExpression? ConvertArgumentToExpression(ArgumentSyntax argument)
        {
            // For now, we'll handle the most common cases
            // This could be extended to handle more complex expressions if needed
            var expression = argument.Expression;

            return expression switch
            {
                // Handle literal expressions
                LiteralExpressionSyntax literal => ConvertLiteralToExpression(literal),

                // Handle identifier (parameter/variable names)
                IdentifierNameSyntax identifier => new VariableExpression(typeof(object), identifier.Identifier.ValueText),

                // For other expression types, we'll create a literal string representation
                // This is a fallback - more specific handling could be added as needed
                _ => Literal(expression.ToString())
            };
        }

        private ValueExpression ConvertLiteralToExpression(LiteralExpressionSyntax literal)
        {
            return literal.Token.Kind() switch
            {
                SyntaxKind.StringLiteralToken => Literal(literal.Token.ValueText),
                SyntaxKind.NumericLiteralToken =>
                    int.TryParse(literal.Token.ValueText, out var intValue) ? Literal(intValue) :
                    double.TryParse(literal.Token.ValueText, out var doubleValue) ? Literal(doubleValue) :
                    Literal(literal.Token.ValueText),
                SyntaxKind.TrueKeyword => True,
                SyntaxKind.FalseKeyword => False,
                SyntaxKind.NullKeyword => Null,
                _ => Literal(literal.Token.ValueText)
            };
        }
    }
}
