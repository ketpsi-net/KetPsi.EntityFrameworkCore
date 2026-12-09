using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// Reads EF Core model configuration: translates <c>HasQueryFilter</c>, and reports the mappings milestone 1 does
/// not support. This runs in the project that configures the model, which may not be the one that queries it.
/// </summary>
internal static class ModelConfigurationAnalyzer
{
    private const string EntityFrameworkNamespace = "Microsoft.EntityFrameworkCore";
    private const string HasQueryFilter = "HasQueryFilter";

    private static readonly HashSet<string> ConverterMethods = new(StringComparer.Ordinal) { "HasConversion", "HaveConversion" };


    public static bool IsCandidate(SyntaxNode node, CancellationToken cancellationToken) => node switch
    {
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Name.Identifier.ValueText is var name
            && (name == HasQueryFilter || ConverterMethods.Contains(name)),
        _ => false,
    };

    public static ModelConfiguration? Analyze(GeneratorSyntaxContext context, CancellationToken cancellationToken)
        => Analyze(context.Node, context.SemanticModel, cancellationToken);

    public static ModelConfiguration? Analyze(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        using var converted = ConvertedTypes.Enter(model.Compilation);
        try
        {
            return node switch
            {
                InvocationExpressionSyntax invocation => AnalyzeInvocation(invocation, model, cancellationToken),
                _ => null,
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Reject(DiagnosticDescriptors.InternalError, node, exception.Message);
        }
    }

    private static ModelConfiguration? AnalyzeInvocation(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method
            || method.ContainingNamespace?.ToDisplayString().StartsWith(EntityFrameworkNamespace, StringComparison.Ordinal) != true)
        {
            return null;
        }

        // Points at the method name, without type arguments.
        var name = LocationInfo.From(((MemberAccessExpressionSyntax)invocation.Expression).Name.Identifier.GetLocation());
        if (ConverterMethods.Contains(method.Name))
        {
            return ConverterProblem(method, invocation, model) is { } reason
                ? new ModelConfiguration(null, DiagnosticInfo.Create(DiagnosticDescriptors.ValueConverterNotSupported, name, method.Name, reason))
                : ConvertedTypes.ConvertedClass(method, invocation, model) is { } converted
                    ? new ModelConfiguration(null, null, new[] { ConvertedTypes.Key(converted) }.ToEquatableArray())
                    : ConvertedTypes.ConvertedCollections(method, invocation, model) is { Count: > 0 } collections
                        ? new ModelConfiguration(null, null, collections.ToEquatableArray())
                        : null;
        }

        return method.Name == HasQueryFilter ? AnalyzeQueryFilter(invocation, method, model, cancellationToken) : null;
    }

    /// <summary>
    /// Why KetPsi cannot read a property this converter is configured on, or null when it can. The runtime applies the
    /// converter of every property; the generated reader must only know the property is a column, which it does for
    /// value types, strings, byte arrays and the classes converters are configured for, which
    /// <see cref="ConvertedTypes"/> finds. A collection would be read as a primitive collection.
    /// </summary>
    private static string? ConverterProblem(IMethodSymbol method, InvocationExpressionSyntax invocation, SemanticModel model)
    {
        // PropertyBuilder<TProperty>.HasConversion, PropertiesConfigurationBuilder<TProperty>.HaveConversion and
        // TypeMappingConfigurationBuilder<TScalar>.HasConversion, which converts the results of SqlQuery.
        var builder = method.ContainingType;
        if (builder?.Name is not ("PropertyBuilder" or "PropertiesConfigurationBuilder" or "TypeMappingConfigurationBuilder"))
        {
            return "only the properties of an entity and default type mappings can be converted yet";
        }

        if (ConvertedTypes.ConvertedType(method, invocation, model) is not { } type)
        {
            return "configure the property with Property(x => x.Name), Property(\"Name\") of a generic EntityTypeBuilder<TEntity> or of Entity(typeof(T)), or Properties<T>(), so its type is known at build time";
        }

        return type.IsValueType || type.SpecialType == SpecialType.System_String
            || type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte }
            || type is ITypeParameterSymbol
            || ConvertedTypes.ConvertedClass(method, invocation, model) is not null
            || ConvertedTypes.ConvertedCollections(method, invocation, model).Count > 0
            ? null
            : $"the type '{type.ToDisplayString()}' is a collection, which KetPsi.EntityFrameworkCore reads as a primitive collection or a navigation unless its converter is configured on the property, with Property(x => x.Name) or Property(\"Name\"), or on Properties<T>()";
    }

    private static ModelConfiguration AnalyzeQueryFilter(
        InvocationExpressionSyntax invocation, IMethodSymbol method, SemanticModel model, CancellationToken cancellationToken)
    {
        // The generic EntityTypeBuilder<T> knows the entity type; the non-generic one takes an untyped lambda.
        if (method.ContainingType.TypeArguments.FirstOrDefault() is not INamedTypeSymbol entity
            || model.GetOperation(invocation, cancellationToken) is not IInvocationOperation operation)
        {
            return Reject(DiagnosticDescriptors.QueryFilterNotTranslatable, invocation, "use the generic EntityTypeBuilder<TEntity>");
        }

        string? filterKey = null;
        LambdaExpressionSyntax? lambda = null;
        foreach (var argument in operation.Arguments)
        {
            var syntax = argument.Value.Syntax as ExpressionSyntax;
            if (argument.Parameter?.Type.SpecialType == SpecialType.System_String)
            {
                if (syntax is null || model.GetConstantValue(syntax, cancellationToken) is not { HasValue: true, Value: string key })
                {
                    return Reject(DiagnosticDescriptors.QueryFilterNotTranslatable, argument.Value.Syntax, "the filter name must be a constant");
                }

                filterKey = key;
            }
            else if (syntax is not null)
            {
                lambda = PredicateTranslator.StripParentheses(syntax) as LambdaExpressionSyntax;
                if (lambda is null)
                {
                    return Reject(DiagnosticDescriptors.QueryFilterNotTranslatable, syntax, "the filter must be a lambda written in the call");
                }
            }
        }

        if (lambda is null)
        {
            return Reject(DiagnosticDescriptors.QueryFilterNotTranslatable, invocation, "the filter must be a lambda written in the call");
        }

        var contextType = EnclosingContext(invocation, model, cancellationToken);
        var reader = new ContextValueReader(model, contextType, cancellationToken);
        // A filter can read through reference navigations, as EF Core expands them; collections are not translated in one.
        var (predicate, diagnostic) = PredicateTranslator.Translate(lambda, model, cancellationToken, reader.Read, allowNavigations: true, readsCollections: true);
        if (diagnostic is not null)
        {
            return new ModelConfiguration(null, diagnostic);
        }

        return new ModelConfiguration(
            new QueryFilterModel(
                contextType is null ? "global::" + KnownTypes.DbContext : EntityDiscovery.TypeName(contextType),
                EntityDiscovery.TypeName(entity),
                filterKey,
                predicate!.TemplateCode,
                predicate.ValueCodes,
                reader.Accessors.ToEquatableArray()),
            null);
    }

    // OnModelCreating runs on a context; the filter belongs to that context type. Configuration classes are
    // shared, so their filters apply to every context.
    private static INamedTypeSymbol? EnclosingContext(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        var declaration = node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
        var dbContext = model.Compilation.GetTypeByMetadataName(KnownTypes.DbContext);
        if (declaration is null || dbContext is null || model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type)
        {
            return null;
        }

        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, dbContext))
            {
                return type;
            }
        }

        return null;
    }

    private static ModelConfiguration Reject(DiagnosticDescriptor descriptor, SyntaxNode node, string argument)
        => new(null, DiagnosticInfo.Create(descriptor, LocationInfo.From(node.GetLocation()), argument));
}
