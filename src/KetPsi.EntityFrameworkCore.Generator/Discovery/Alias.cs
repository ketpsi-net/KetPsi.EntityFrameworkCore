using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// What a lambda parameter, or a member of one, stands for in the query: an entity at a path, or a column. A query's
/// own parameter is the queried entity at <c>""</c>; a joined one is at its join path, such as <c>"$0"</c>; and a
/// projection that only renames them, such as the pair <c>new { p, b }</c> of a query-syntax join, has an alias for
/// each member, which the operators after it read through.
/// </summary>
/// <param name="MemberPath">The member chain from the parameter, such as <c>"b"</c>; <c>""</c> for the parameter itself.</param>
/// <param name="Path">The query path it stands for: <c>""</c>, <c>"$0"</c> or <c>"Blog"</c> for an entity, <c>"$0.Name"</c> for a column.</param>
/// <param name="Entity">The entity, or the entity that has the column.</param>
/// <param name="Property">The column's property, or <see langword="null"/> for an entity or a scalar result's column.</param>
/// <param name="ScalarType">For the column of a scalar result of <c>Database.SqlQuery</c>, its type.</param>
/// <param name="IsGroup">
/// Whether it is the group of a <c>GroupJoin</c>, the inner entities at its join path, which only the <c>SelectMany</c>
/// after it reads.
/// </param>
/// <param name="Set">
/// For the group of a <c>GroupJoin</c> its result selector reads, the rows it stands for: a correlated set the
/// projection counts, aggregates or tests.
/// </param>
internal sealed record Alias(
    string MemberPath,
    string Path,
    INamedTypeSymbol Entity,
    IPropertySymbol? Property = null,
    ITypeSymbol? ScalarType = null,
    bool IsGroup = false,
    GroupSet? Set = null)
{
    public bool IsEntity => Property is null && ScalarType is null && !IsGroup;

    /// <summary>A parameter that is the entity at <paramref name="path"/>.</summary>
    public static IReadOnlyList<Alias> At(string path, INamedTypeSymbol entity) => [new Alias("", path, entity)];

    /// <summary>
    /// Resolves the member chain <paramref name="operation"/> reads from one of <paramref name="parameters"/>: the alias
    /// it starts with, and the entity properties read after it. <see langword="null"/> when it reads none of them, or a
    /// member that stands for nothing, such as a computed one.
    /// </summary>
    public static AliasedPath? Resolve(IOperation operation, IReadOnlyDictionary<IParameterSymbol, IReadOnlyList<Alias>> parameters)
    {
        var chain = new List<IPropertySymbol>();
        while (operation is IPropertyReferenceOperation { Instance: { } instance, Property: { IsIndexer: false } property })
        {
            chain.Insert(0, property);
            operation = instance;
        }

        // A navigation of a derived type read through a cast of an entity parameter, ((Dog)x).Collars or (x as Cat).Toy:
        // the navigation is named with the type that declares it, such as Cat:Toy.
        if (operation is IConversionOperation { Operand: IParameterReferenceOperation { Parameter: var castParameter, Type: INamedTypeSymbol castFrom }, Type: INamedTypeSymbol { TypeKind: TypeKind.Class } }
            && chain.Count > 0 && EntityShapeBuilder.NavigationTarget(chain[0].Type) is not null
            && parameters.TryGetValue(castParameter, out var castAliases)
            && castAliases.FirstOrDefault(static a => a.MemberPath.Length == 0) is { IsEntity: true } castAlias)
        {
            return new AliasedPath(castAlias.Path, castAlias.Entity, chain, Column: null, FirstName: IncludePathTranslator.NavigationName(chain[0], castFrom));
        }

        if (operation is not IParameterReferenceOperation { Parameter: var parameter } || !parameters.TryGetValue(parameter, out var aliases))
        {
            return null;
        }

        // The longest member path that is an alias: an entity's properties follow it, a column ends the chain.
        for (var count = chain.Count; count >= 0; count--)
        {
            var member = string.Join(".", chain.Take(count).Select(static p => p.Name));
            if (aliases.FirstOrDefault(a => a.MemberPath == member) is not { } alias)
            {
                continue;
            }

            // A group stands for no row: only SelectMany reads it.
            if (alias.IsGroup)
            {
                return null;
            }

            if (alias.IsEntity)
            {
                return new AliasedPath(alias.Path, alias.Entity, [.. chain.Skip(count)], Column: null);
            }

            return count == chain.Count ? new AliasedPath(alias.Path, alias.Entity, [], alias.Property, alias.ScalarType) : null;
        }

        return null;
    }

    /// <summary>A path that starts with <paramref name="prefix"/>, followed by <paramref name="names"/>.</summary>
    public static string Combine(string prefix, IEnumerable<string> names)
        => string.Join(".", new[] { prefix }.Concat(names).Where(static n => n.Length > 0));
}

/// <summary>
/// The rows the group of a <c>GroupJoin</c> stands for: those of its inner query whose key matches the outer row's.
/// </summary>
/// <param name="Inner">The inner query, such as <c>db.Posts</c>.</param>
/// <param name="Correlation">The condition template that matches the inner key with the outer row's, whose names start with <c>^</c>.</param>
/// <param name="OuterKeys">The outer row's key paths.</param>
/// <param name="InnerKeys">The inner rows' key properties, in the order of <paramref name="OuterKeys"/>.</param>
internal sealed record GroupSet(
    Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax Inner, string Correlation, IReadOnlyList<string> OuterKeys, IReadOnlyList<string> InnerKeys);

/// <summary>A member chain resolved through an <see cref="Alias"/>.</summary>
/// <param name="Prefix">The query path of the alias.</param>
/// <param name="Owner">The aliased entity, or the entity that has the aliased column.</param>
/// <param name="Rest">The entity properties read after an aliased entity; empty for a column.</param>
/// <param name="Column">The aliased column's property, or <see langword="null"/> for an entity or a scalar result's column.</param>
/// <param name="ScalarType">For the column of a scalar result, its type.</param>
/// <param name="FirstName">
/// The name of the first of <paramref name="Rest"/> when it is not its own: a derived type's navigation read through a
/// cast, named with its type, such as <c>Cat:Toy</c>.
/// </param>
internal readonly record struct AliasedPath(
    string Prefix, INamedTypeSymbol Owner, List<IPropertySymbol> Rest, IPropertySymbol? Column, ITypeSymbol? ScalarType = null, string? FirstName = null)
{
    /// <summary>Whether the alias is a column, of an entity or of a scalar result.</summary>
    public bool IsColumn => Column is not null || ScalarType is not null;

    /// <summary>The names <see cref="Rest"/> reads, in the query path.</summary>
    public IEnumerable<string> RestNames
    {
        get
        {
            var first = FirstName;
            return Rest.Select((p, i) => i == 0 && first is not null ? first : p.Name);
        }
    }

    /// <summary>The query path the chain reads, such as <c>"$0.Name"</c>.</summary>
    public string Path => Alias.Combine(Prefix, RestNames);

    /// <summary>Whether the alias is a joined entity of <c>Join</c>, whose path starts with <c>$</c>.</summary>
    public bool IsThroughJoin => Prefix.Length > 0 && Prefix[0] == '$';
}
