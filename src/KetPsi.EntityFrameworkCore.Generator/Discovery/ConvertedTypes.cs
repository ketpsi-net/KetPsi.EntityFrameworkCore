using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// The classes a value converter stores in a column, such as a value object converted to a string with
/// <c>Property(x =&gt; x.Email).HasConversion(...)</c>: a property of such a type is a column, not a navigation. They
/// are found in the configuration of the compilation and, through the <c>KetPsiConvertedType</c> attributes the
/// generator writes there, of the assemblies it references; EF Core's own converters store <c>Uri</c>,
/// <c>IPAddress</c> and <c>PhysicalAddress</c>.
/// </summary>
internal static class ConvertedTypes
{
    /// <summary>The attribute the generator writes for each converted class of the assembly that configures it.</summary>
    public const string AttributeName = "KetPsi.EntityFrameworkCore.Infrastructure.KetPsiConvertedTypeAttribute";

    private static readonly HashSet<string> ConverterMethods = new(StringComparer.Ordinal) { "HasConversion", "HaveConversion" };

    // The classes EF Core converts with its own converters, which need no configuration.
    private static readonly HashSet<string> BuiltIn = new(StringComparer.Ordinal)
    {
        "global::System.Uri", "global::System.Net.IPAddress", "global::System.Net.NetworkInformation.PhysicalAddress",
    };

    private static readonly ConditionalWeakTable<Compilation, HashSet<string>> Cache = new();

    [ThreadStatic]
    private static HashSet<string>? t_current;

    /// <summary>
    /// Whether a property of <paramref name="type"/>, a class, is a column a converter stores, or a vector of SQL Server
    /// 2025, which the provider reads as it is.
    /// </summary>
    public static bool Contains(ITypeSymbol type)
    {
        var name = Key(type);
        return BuiltIn.Contains(name) || t_current?.Contains(name) == true
            || type.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == SqlVector;
    }

    private const string SqlVector = "global::Microsoft.Data.SqlTypes.SqlVector<T>";

    /// <summary>
    /// Whether the property, or the one of that name of an entity or a base type, has a converter
    /// that stores its collection in one column, such as a <c>List&lt;string&gt;</c> stored as a comma-separated string:
    /// it is a column read through the converter, not a primitive collection.
    /// </summary>
    public static bool ContainsProperty(IPropertySymbol property)
        => t_current?.Contains(Key(property.Type)) == true && IsCollection(property.Type)
            || property.ContainingType is { } owner && ContainsProperty(owner, property.Name);

    /// <inheritdoc cref="ContainsProperty(IPropertySymbol)"/>
    public static bool ContainsProperty(INamedTypeSymbol entity, string name)
    {
        for (var type = entity; type is not null && t_current is { } current; type = type.BaseType)
        {
            if (current.Contains(PropertyKey(Key(type), name)))
            {
                return true;
            }

            // A collection type converted for every property of it, with Properties<T>().HaveConversion(...).
            if (type.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault() is { } member)
            {
                return current.Contains(Key(member.Type)) && IsCollection(member.Type);
            }
        }

        return false;
    }

    /// <summary>The name a converted collection property is known by: its entity's <see cref="Key"/>, a bar and its name.</summary>
    public static string PropertyKey(string entityKey, string name) => entityKey + "|" + name;

    /// <summary>
    /// The converted collection properties a converter call configures, as <see cref="PropertyKey"/>s, or none: a
    /// collection other than <c>string</c> and <c>byte[]</c>, converted on <c>Property(x => x.Name)</c> or
    /// <c>Property("Name")</c> of an entity type builder whose entities the build knows, one for each of them.
    /// </summary>
    public static IReadOnlyList<string> ConvertedCollections(IMethodSymbol method, InvocationExpressionSyntax invocation, SemanticModel model)
    {
        // A collection type converted for every property of it is known by the type's own name.
        if (method.ContainingType is { Name: "PropertiesConfigurationBuilder", IsGenericType: true } properties
            && IsCollection(properties.TypeArguments[0]))
        {
            return [Key(properties.TypeArguments[0])];
        }

        if (method.ContainingType?.Name != "PropertyBuilder" || !IsCollection(ConvertedType(method, invocation, model))
            || invocation.Expression is not MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax property }
            || property.Expression is not MemberAccessExpressionSyntax receiver)
        {
            return [];
        }

        var keys = new List<string>();
        foreach (var entity in EntitiesOf(receiver.Expression, model))
        {
            if (PropertyKeyOf(entity, property, model) is { } key && !keys.Contains(key))
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    private static string? PropertyKeyOf(INamedTypeSymbol entity, InvocationExpressionSyntax property, SemanticModel model)
    {
        string? name = null;
        foreach (var argument in property.ArgumentList.Arguments)
        {
            name ??= argument.Expression switch
            {
                LambdaExpressionSyntax { Body: MemberAccessExpressionSyntax member } => member.Name.Identifier.ValueText,
                var expression when model.GetConstantValue(expression) is { HasValue: true, Value: string constant } => constant,
                _ => null,
            };
        }

        // Keyed by the type that declares it, which every entity of a hierarchy reads it through.
        for (var type = entity; name is not null && type is not null; type = type.BaseType)
        {
            if (type.GetMembers(name).OfType<IPropertySymbol>().Any())
            {
                return PropertyKey(Key(type), name);
            }
        }

        return name is null ? null : PropertyKey(Key(entity), name);
    }

    /// <summary>Whether the type is a collection a primitive collection or a navigation would read, not a string or bytes.</summary>
    public static bool IsCollection(ITypeSymbol? type)
        => type is not null && type.SpecialType != SpecialType.System_String
            && type is not IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte }
            && (type is IArrayTypeSymbol
                || type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
                || type.AllInterfaces.Any(static i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T));

    /// <summary>Makes the converted classes of <paramref name="compilation"/> the ones the analysis on this thread sees.</summary>
    public static Scope Enter(Compilation compilation)
    {
        var previous = t_current;
        t_current = Cache.GetValue(compilation, Find);
        return new Scope(previous);
    }

    /// <summary>
    /// The class a converter call converts, or <see langword="null"/>: the property type of
    /// <c>PropertyBuilder&lt;T&gt;.HasConversion</c> or <c>PropertiesConfigurationBuilder&lt;T&gt;.HaveConversion</c>
    /// when it is a class other than <c>string</c> and <c>byte[]</c> that is no collection, whose elements a
    /// primitive collection would store.
    /// </summary>
    public static ITypeSymbol? ConvertedClass(IMethodSymbol method, InvocationExpressionSyntax invocation, SemanticModel model)
        => ConvertedType(method, invocation, model) is { IsReferenceType: true, SpecialType: not SpecialType.System_String } type
            && type is not IArrayTypeSymbol and not ITypeParameterSymbol
            && !type.AllInterfaces.Any(static i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
                ? type
                : null;

    /// <summary>
    /// The type a converter call converts, or <see langword="null"/> when the build can't tell: the type argument of
    /// <c>PropertyBuilder&lt;T&gt;</c>, <c>PropertiesConfigurationBuilder&lt;T&gt;</c> and
    /// <c>TypeMappingConfigurationBuilder&lt;T&gt;</c>, or for the non-generic <c>Property("Name")</c> of an
    /// <c>EntityTypeBuilder&lt;TEntity&gt;</c>, the type of the entity's property of that name, or the type given with it.
    /// </summary>
    public static ITypeSymbol? ConvertedType(IMethodSymbol method, InvocationExpressionSyntax invocation, SemanticModel model)
    {
        switch (method.ContainingType)
        {
            case { Name: "PropertyBuilder" or "PropertiesConfigurationBuilder" or "TypeMappingConfigurationBuilder", IsGenericType: true } builder:
                return builder.TypeArguments[0];
            case { Name: "PropertyBuilder", IsGenericType: false }:
                break;
            default:
                return null;
        }

        // x.Property("Name") or x.Property(typeof(T), "Name") of an entity type builder.
        if (invocation.Expression is not MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax property }
            || model.GetSymbolInfo(property).Symbol is not IMethodSymbol { Name: "Property" })
        {
            return null;
        }

        string? name = null;
        foreach (var argument in property.ArgumentList.Arguments)
        {
            if (argument.Expression is TypeOfExpressionSyntax typeOf)
            {
                return model.GetTypeInfo(typeOf.Type).Type;
            }

            if (model.GetConstantValue(argument.Expression) is { HasValue: true, Value: string constant })
            {
                name = constant;
            }
        }

        // Property(string) is declared on the non-generic builder; the receiver's type is the generic one, or the
        // receiver is Entity(typeof(X)) or Entity("Namespace.X"), directly or through a local, a lambda's parameter or
        // a helper method's parameter. Every entity it configures must give the property the same type.
        if (name is null || property.Expression is not MemberAccessExpressionSyntax receiver)
        {
            return null;
        }

        ITypeSymbol? converted = null;
        foreach (var entity in EntitiesOf(receiver.Expression, model))
        {
            ITypeSymbol? found = null;
            for (var type = entity; type is not null && found is null; type = type.BaseType)
            {
                found = type.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault()?.Type;
            }

            if (found is null || converted is not null && !SymbolEqualityComparer.Default.Equals(converted, found))
            {
                return null;
            }

            converted = found;
        }

        return converted;
    }

    /// <summary>
    /// The entities an entity type builder configures: the type argument of <c>EntityTypeBuilder&lt;TEntity&gt;</c>, or
    /// the type of <c>Entity(typeof(X))</c> or <c>Entity("Namespace.X")</c> called on the model builder, found through a
    /// local initialized with it, the parameter of <c>Entity(typeof(X), b =&gt; ...)</c>'s lambda, and the parameter of
    /// a method of the compilation, from the builders its calls pass. None when the build can't tell, at any of them.
    /// </summary>
    private static IReadOnlyList<INamedTypeSymbol> EntitiesOf(ExpressionSyntax builder, SemanticModel model, int depth = 0)
    {
        while (builder is ParenthesizedExpressionSyntax parenthesized)
        {
            builder = parenthesized.Expression;
        }

        // A bound guards against helpers that pass the builder to each other.
        if (depth > 8)
        {
            return [];
        }

        if (model.GetTypeInfo(builder).Type is INamedTypeSymbol { IsGenericType: true } generic)
        {
            return generic.TypeArguments[generic.TypeArguments.Length - 1] is INamedTypeSymbol typed ? [typed] : [];
        }

        if (builder is InvocationExpressionSyntax { ArgumentList.Arguments: { Count: > 0 } arguments } entity
            && model.GetSymbolInfo(entity).Symbol is IMethodSymbol { Name: "Entity" })
        {
            return arguments[0].Expression switch
            {
                TypeOfExpressionSyntax typeOf when model.GetTypeInfo(typeOf.Type).Type is INamedTypeSymbol type => [type],
                var expression when model.GetConstantValue(expression) is { HasValue: true, Value: string name }
                    && model.Compilation.GetTypeByMetadataName(name) is { } named => [named],
                _ => [],
            };
        }

        switch (model.GetSymbolInfo(builder).Symbol)
        {
            case ILocalSymbol local when local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is VariableDeclaratorSyntax
                {
                    Initializer.Value: { } value,
                } && value.SyntaxTree == model.SyntaxTree:
                return EntitiesOf(value, model, depth + 1);
            case IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } } parameter
                when parameter.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is { } declaration
                    && declaration.FirstAncestorOrSelf<LambdaExpressionSyntax>() is
                    {
                        Parent: ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax configure } },
                    }
                    && configure.SyntaxTree == model.SyntaxTree
                    && model.GetSymbolInfo(configure).Symbol is IMethodSymbol { Name: "Entity" }:
                // modelBuilder.Entity(typeof(X), b => ...): the lambda configures the entity the call names.
                return EntitiesOf(configure, model, depth + 1);
            case IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.LocalFunction } method } parameter
                when method.DeclaringSyntaxReferences.Length > 0:
                return EntitiesPassedTo(method, parameter.Ordinal, model.Compilation, depth);
            default:
                return [];
        }
    }

    // The entities of the builders the calls of a method of the compilation pass for one of its parameters; none when
    // there are no calls or the build can't tell for one of them.
    private static IReadOnlyList<INamedTypeSymbol> EntitiesPassedTo(IMethodSymbol method, int ordinal, Compilation compilation, int depth)
    {
        var entities = new List<INamedTypeSymbol>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            SemanticModel? model = null;
            foreach (var call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var name = call.Expression switch
                {
                    MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
                    SimpleNameSyntax simple => simple.Identifier.ValueText,
                    _ => null,
                };
                if (name != method.Name)
                {
                    continue;
                }

                model ??= compilation.GetSemanticModel(tree);
                if (model.GetOperation(call) is not IInvocationOperation invocation
                    || !SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.OriginalDefinition, method.OriginalDefinition))
                {
                    continue;
                }

                var value = invocation.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == ordinal)?.Value;
                while (value is IConversionOperation { IsImplicit: true } conversion)
                {
                    value = conversion.Operand;
                }

                var found = value?.Syntax is ExpressionSyntax passed ? EntitiesOf(passed, model, depth + 1) : [];
                if (found.Count == 0)
                {
                    return [];
                }

                entities.AddRange(found.Where(e => !entities.Contains(e, SymbolEqualityComparer.Default)));
            }
        }

        return entities;
    }

    /// <summary>The name a converted class is known by: fully qualified, without a nullable annotation.</summary>
    public static string Key(ITypeSymbol type)
        => type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static HashSet<string> Find(Compilation compilation)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            foreach (var attribute in assembly.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() == AttributeName
                    && attribute.ConstructorArguments.Length == 1
                    && attribute.ConstructorArguments[0].Value is ITypeSymbol type)
                {
                    var property = attribute.NamedArguments.FirstOrDefault(static a => a.Key == "Property").Value.Value as string;
                    names.Add(property is null ? Key(type) : PropertyKey(Key(type), property));
                }
            }
        }

        foreach (var tree in compilation.SyntaxTrees)
        {
            SemanticModel? model = null;
            foreach (var invocation in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (invocation.Expression is MemberAccessExpressionSyntax access && ConverterMethods.Contains(access.Name.Identifier.ValueText))
                {
                    model ??= compilation.GetSemanticModel(tree);
                    if (model.GetSymbolInfo(invocation).Symbol is IMethodSymbol method)
                    {
                        if (ConvertedClass(method, invocation, model) is { } converted)
                        {
                            names.Add(Key(converted));
                        }
                        else
                        {
                            names.UnionWith(ConvertedCollections(method, invocation, model));
                        }
                    }
                }
            }
        }

        return names;
    }

    /// <summary>Restores the converted classes seen before <see cref="Enter"/>.</summary>
    public readonly struct Scope(HashSet<string>? previous) : IDisposable
    {
        public void Dispose() => t_current = previous;
    }
}
