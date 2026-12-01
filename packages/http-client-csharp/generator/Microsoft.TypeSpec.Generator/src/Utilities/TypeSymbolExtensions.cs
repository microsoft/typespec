// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.TypeSpec.Generator.Input;
using Microsoft.TypeSpec.Generator.Primitives;
using Microsoft.TypeSpec.Generator.Utilities;

namespace Microsoft.TypeSpec.Generator
{
    internal static class TypeSymbolExtensions
    {
        private const string GlobalPrefix = "global::";
        private const string NullableTypeName = "System.Nullable";
        private const string TupleTypeName = "System.ValueTuple";
        private const string GeneratedCode = "GeneratedCode";

        public static bool IsSameType(this INamedTypeSymbol symbol, CSharpType type)
        {
            if (type.IsValueType && type.IsNullable)
            {
                if (symbol.ConstructedFrom.SpecialType != SpecialType.System_Nullable_T)
                {
                    return false;
                }

                return IsSameType((INamedTypeSymbol)symbol.TypeArguments.Single(), type.WithNullable(false));
            }

            if (symbol.ContainingNamespace.ToString() != type.Namespace || symbol.Name != type.Name || symbol.TypeArguments.Length != type.Arguments.Count)
            {
                return false;
            }

            for (int i = 0; i < type.Arguments.Count; ++i)
            {
                if (!IsSameType((INamedTypeSymbol)symbol.TypeArguments[i], type.Arguments[i]))
                {
                    return false;
                }
            }
            return true;
        }

        public static CSharpType GetCSharpType(this ITypeSymbol typeSymbol)
            => GetCSharpType(typeSymbol, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));

        private static CSharpType GetCSharpType(this ITypeSymbol typeSymbol, HashSet<ITypeSymbol> visited)
        {
            if (typeSymbol is IArrayTypeSymbol arrayType)
            {
                return GetCSharpType(arrayType.ElementType, visited).MakeArrayType(arrayType.Rank);
            }

            var fullyQualifiedName = GetFullyQualifiedName(typeSymbol);
            var namedTypeSymbol = typeSymbol as INamedTypeSymbol;

            Type? type = CodeModelGenerator.Instance.TypeFactory.CreateFrameworkType(fullyQualifiedName);
            if (typeSymbol.ContainingAssembly is { } assembly
                && !string.Equals(assembly.Name, GeneratedCode, StringComparison.InvariantCultureIgnoreCase)
                && assembly.Identity.Version != null
                && type == null)
            {
                // Finally, if project depends on alpha version, this information is not contained in Assembly
                if (type == null)
                {
                    StringBuilder sbTypeName = new();
                    ITypeSymbol nextTypeSymbol = typeSymbol;
                    while (nextTypeSymbol.ContainingType != null)
                    {
                        sbTypeName.Insert(0, nextTypeSymbol.Name);
                        sbTypeName.Insert(0, '+');
                        nextTypeSymbol = nextTypeSymbol.ContainingType;
                    }
                    sbTypeName.Insert(0, GetFullyQualifiedName(nextTypeSymbol));
                    InputExternalTypeMetadata metadata = new(
                        identity: sbTypeName.ToString(),
                        package: assembly.Name,
                        minVersion: null);
                    type = ExternalTypeReferenceResolver.TryResolve(metadata);
                }

                if (type != null && type.IsValueType && !type.IsEnum)
                {
                    // A referenced extensible enum is implemented as a value-type struct, so the resolved
                    // framework type is not recognized as an enum via reflection and loses its enum semantics.
                    // Rebuild it preserving the underlying enum type so downstream serialization emits inline
                    // construction (e.g. new Kind(value)) instead of a broken ModelReaderWriter.Read<T> fallback.
                    IMethodSymbol? oneConstructor = typeSymbol
                        .GetMembers()
                        .Where(m => m is IMethodSymbol constructor && constructor.MethodKind == MethodKind.Constructor && constructor.Parameters.Length == 1)
                        .Select(p => (IMethodSymbol)p)
                        .FirstOrDefault();

                    if (oneConstructor != null)
                    {
                        Type? underlyingType = CodeModelGenerator.Instance.TypeFactory.CreateFrameworkType(GetFullyQualifiedName(oneConstructor.Parameters[0].Type));
                        if (underlyingType != null)
                        {
                            return (new CSharpType(type)).WithUnderlyingEnumType(underlyingType);
                        }
                    }
                }
                else if (type?.IsEnum == true)
                {
                    CSharpType enumType = new(type);
                    return new CSharpType(
                        name: type.Name,
                        ns: enumType.Namespace,
                        isValueType: type.IsValueType,
                        isNullable: enumType.IsNullable,
                        declaringType: enumType.DeclaringType,
                        args: enumType.Arguments,
                        isPublic: enumType.IsPublic,
                        isStruct: false,
                        baseType: enumType.BaseType,
                        underlyingEnumType: Enum.GetUnderlyingType(type));
                }
            }

            if (type is null)
            {
                // Resolve Nullable<T> of a known framework type to a nullable framework CSharpType.
                if (namedTypeSymbol?.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T &&
                    namedTypeSymbol.TypeArguments.Length == 1)
                {
                    var underlying = GetCSharpType(namedTypeSymbol.TypeArguments[0], visited);
                    if (underlying.IsFrameworkType)
                    {
                        return underlying.WithNullable(true);
                    }
                }

                return ConstructCSharpTypeFromSymbol(typeSymbol, fullyQualifiedName, namedTypeSymbol, visited);
            }

            CSharpType result = new CSharpType(type);
            if (namedTypeSymbol is not null && namedTypeSymbol.IsGenericType && !result.IsNullable)
            {
                return result.MakeGenericType([.. namedTypeSymbol.TypeArguments.Select(t => GetCSharpType(t, visited))]);
            }

            return result;
        }

        public static string GetFullyQualifiedName(this ITypeSymbol typeSymbol)
        {
            // Handle special cases for built-in types
            switch (typeSymbol.SpecialType)
            {
                case SpecialType.System_Object:
                    return "System.Object";
                case SpecialType.System_Void:
                    return "System.Void";
                case SpecialType.System_Boolean:
                    return "System.Boolean";
                case SpecialType.System_Char:
                    return "System.Char";
                case SpecialType.System_SByte:
                    return "System.SByte";
                case SpecialType.System_Byte:
                    return "System.Byte";
                case SpecialType.System_Int16:
                    return "System.Int16";
                case SpecialType.System_UInt16:
                    return "System.UInt16";
                case SpecialType.System_Int32:
                    return "System.Int32";
                case SpecialType.System_UInt32:
                    return "System.UInt32";
                case SpecialType.System_Int64:
                    return "System.Int64";
                case SpecialType.System_UInt64:
                    return "System.UInt64";
                case SpecialType.System_Decimal:
                    return "System.Decimal";
                case SpecialType.System_Single:
                    return "System.Single";
                case SpecialType.System_Double:
                    return "System.Double";
                case SpecialType.System_String:
                    return "System.String";
                case SpecialType.System_DateTime:
                    return "System.DateTime";
            }

            // Handle array types
            if (typeSymbol is IArrayTypeSymbol arrayTypeSymbol)
            {
                return GetFullyQualifiedName(arrayTypeSymbol.ElementType) + "[" + new string(',', arrayTypeSymbol.Rank - 1) + "]";
            }
            // Handle tuples & generic types
            if (typeSymbol is INamedTypeSymbol namedTypeSymbol)
            {
                if (typeSymbol.IsTupleType)
                {
                    string[] elementTypes = [.. namedTypeSymbol.TupleElements.Select(e => GetFullyQualifiedName(e.Type))];
                    return $"{TupleTypeName}`{elementTypes.Length}[{string.Join(", ", elementTypes)}]";
                }

                if (namedTypeSymbol.IsGenericType)
                {
                    // Handle nullable types
                    if (typeSymbol.NullableAnnotation == NullableAnnotation.Annotated && typeSymbol.IsValueType && !IsCollectionType(namedTypeSymbol))
                    {
                        var argTypeSymbol = namedTypeSymbol.TypeArguments.FirstOrDefault();

                        if (argTypeSymbol != null)
                        {
                            // If the argument type is an error type, then fall back to using the ToString of the arg type symbol. This means that the
                            // arg may not be fully qualified, but it is better than not having any type information at all.
                            if (argTypeSymbol.TypeKind == TypeKind.Error)
                            {
                                return $"{NullableTypeName}`1[{argTypeSymbol}]";
                            }

                            string[] typeArguments = [.. namedTypeSymbol.TypeArguments.Select(arg => "[" + GetFullyQualifiedName(arg) + "]")];
                            return $"{NullableTypeName}`{namedTypeSymbol.TypeArguments.Length}[{string.Join(", ", typeArguments)}]";
                        }
                    }
                    else if (namedTypeSymbol.TypeArguments.Length > 0 && !IsCollectionType(namedTypeSymbol))
                    {
                        return GetNonNullableGenericTypeName(namedTypeSymbol);
                    }

                    var constructedFrom = namedTypeSymbol.ConstructedFrom;
                    var ns = constructedFrom.ContainingNamespace.GetFullyQualifiedNameFromDisplayString();
                    var name = constructedFrom.MetadataName;
                    var tickIndex = name.IndexOf('`', StringComparison.Ordinal);
                    if (tickIndex >= 0)
                    {
                        name = name.Substring(0, tickIndex);
                    }

                    return $"{(string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}")}`{namedTypeSymbol.TypeArguments.Length}";
                }
            }

            // Default to fully qualified name
            return GetFullyQualifiedNameFromDisplayString(typeSymbol);
        }

        public static string GetFullyQualifiedNameFromDisplayString(this ISymbol typeSymbol)
        {
            var fullyQualifiedName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return fullyQualifiedName.StartsWith(GlobalPrefix, StringComparison.Ordinal) ? fullyQualifiedName.Substring(GlobalPrefix.Length) : fullyQualifiedName;
        }

        private static CSharpType ConstructCSharpTypeFromSymbol(
            ITypeSymbol typeSymbol,
            string fullyQualifiedName,
            INamedTypeSymbol? namedTypeSymbol,
            HashSet<ITypeSymbol> visited)
        {
            if (!visited.Add(typeSymbol))
            {
                return ConstructShallowCSharpTypeFromSymbol(typeSymbol, fullyQualifiedName);
            }

            var typeArg = namedTypeSymbol?.TypeArguments.FirstOrDefault();
            bool isValueType = typeSymbol.IsValueType;
            bool isNullable = fullyQualifiedName.StartsWith(NullableTypeName);
            bool isEnum = typeSymbol.TypeKind == TypeKind.Enum || (isNullable && typeArg?.TypeKind == TypeKind.Enum);
            bool isNullableUnknownType = isNullable && typeArg?.TypeKind == TypeKind.Error;
            string name = isNullableUnknownType
                ? fullyQualifiedName
                : typeSymbol is IArrayTypeSymbol
                    ? fullyQualifiedName[(fullyQualifiedName.LastIndexOf('.') + 1)..]
                    : typeSymbol.Name;
            // get everything before ` in case of generics
            string[] pieces = fullyQualifiedName.Split('`')[0].Split('.');
            List<CSharpType> arguments = [];
            INamedTypeSymbol? namedTypeArg = typeArg as INamedTypeSymbol;
            INamedTypeSymbol? enumUnderlyingType = !isNullable ? namedTypeSymbol?.EnumUnderlyingType : namedTypeArg?.EnumUnderlyingType;

            // For nullable types, we need to get the type arguments from the underlying type.
            if (namedTypeSymbol?.IsGenericType == true &&
                (!isNullable || (namedTypeArg?.IsGenericType == true)))
            {
                arguments.AddRange(namedTypeSymbol.TypeArguments.Select(t => GetCSharpType(t, visited)));
            }

            // handle nullables
            if (isNullable && typeArg != null)
            {
                // System.Nullable`1[T] -> T
                name = typeArg.Name;
                pieces = GetFullyQualifiedName(typeArg).Split('.');
            }

            string ns = string.Join('.', pieces.Take(pieces.Length - 1));
            CSharpType? containingType = null;

            if (typeSymbol.ContainingType != null && typeSymbol.TypeKind != TypeKind.TypeParameter)
            {
                containingType = GetCSharpType(typeSymbol.ContainingType, visited);
                ns = string.Join('.', pieces.Take(pieces.Length - 2));
            }

            CSharpType? baseType = null;
            if (typeSymbol.BaseType is not null &&
                typeSymbol.BaseType.TypeKind != TypeKind.Error &&
                !isNullableUnknownType &&
                !ContainsTypeAsArgument(typeSymbol.BaseType, typeSymbol))
            {
                baseType = GetCSharpType(typeSymbol.BaseType, visited);
            }

            var result = new CSharpType(
                name,
                ns,
                isValueType,
                isNullable,
                containingType,
                arguments,
                typeSymbol.DeclaredAccessibility == Accessibility.Public,
                isValueType && !isEnum,
                baseType: baseType,
                underlyingEnumType: enumUnderlyingType != null
                    ? GetCSharpType(enumUnderlyingType, visited).FrameworkType
                    : null);
            visited.Remove(typeSymbol);
            return result;
        }

        private static CSharpType ConstructShallowCSharpTypeFromSymbol(ITypeSymbol typeSymbol, string fullyQualifiedName)
        {
            // Break recursive symbol graphs without recursively materializing arguments, bases, or containing types.
            string[] pieces = fullyQualifiedName.Split('`')[0].Split('.');
            return new CSharpType(
                typeSymbol.Name,
                string.Join('.', pieces.Take(pieces.Length - 1)),
                typeSymbol.IsValueType,
                fullyQualifiedName.StartsWith(NullableTypeName),
                null,
                [],
                typeSymbol.DeclaredAccessibility == Accessibility.Public,
                typeSymbol.IsValueType && typeSymbol.TypeKind != TypeKind.Enum);
        }

        internal static bool ContainsTypeAsArgument(ITypeSymbol potentialGenericType, ITypeSymbol targetType)
        {
            if (potentialGenericType is not INamedTypeSymbol namedType || !namedType.IsGenericType)
            {
                return false;
            }

            return namedType.TypeArguments.Any(arg =>
                SymbolEqualityComparer.Default.Equals(arg, targetType));
        }

        private static bool IsCollectionType(INamedTypeSymbol typeSymbol)
        {
            // Check if the type implements IEnumerable<T>, ICollection<T>, or IEnumerable
            return typeSymbol.AllInterfaces.Any(i =>
                i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T ||
                i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_ICollection_T ||
                i.OriginalDefinition.SpecialType == SpecialType.System_Collections_IEnumerable);
        }

        private static string GetNonNullableGenericTypeName(INamedTypeSymbol namedTypeSymbol)
        {
            string[] typeArguments = [.. namedTypeSymbol.TypeArguments.Select(GetFullyQualifiedName)];
            var fullName = namedTypeSymbol.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            // Remove the type arguments from the fully qualified name
            var typeArgumentStartIndex = fullName.IndexOf('<');
            var genericTypeName = typeArgumentStartIndex >= 0 ? fullName.Substring(0, typeArgumentStartIndex) : fullName;

            // Remove global:: prefix
            if (genericTypeName.StartsWith(GlobalPrefix, StringComparison.Ordinal))
            {
                genericTypeName = genericTypeName.Substring(GlobalPrefix.Length);
            }

            return $"{genericTypeName}`{namedTypeSymbol.TypeArguments.Length}[{string.Join(", ", typeArguments)}]";
        }
    }
}
