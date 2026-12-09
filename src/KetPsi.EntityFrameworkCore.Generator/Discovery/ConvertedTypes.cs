using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
    public static ITypeSymbol? ConvertedClass(IMethodSymbol method)
        => method.ContainingType is { Name: "PropertyBuilder" or "PropertiesConfigurationBuilder", IsGenericType: true } builder
            && builder.TypeArguments[0] is { IsReferenceType: true, SpecialType: not SpecialType.System_String } type
            && type is not IArrayTypeSymbol and not ITypeParameterSymbol
            && !type.AllInterfaces.Any(static i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
                ? type
                : null;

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
                    names.Add(Key(type));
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
                    if (model.GetSymbolInfo(invocation).Symbol is IMethodSymbol method && ConvertedClass(method) is { } converted)
                    {
                        names.Add(Key(converted));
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
