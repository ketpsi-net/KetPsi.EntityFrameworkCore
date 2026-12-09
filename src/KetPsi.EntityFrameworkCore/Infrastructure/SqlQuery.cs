using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using KetPsi.EntityFrameworkCore.Binding;
using KetPsi.EntityFrameworkCore.Execution;
using KetPsi.EntityFrameworkCore.Infrastructure.Templates;
using KetPsi.EntityFrameworkCore.Query;
using KetPsi.EntityFrameworkCore.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Infrastructure;
using EfAsyncQueryProvider = Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider;

namespace KetPsi.EntityFrameworkCore.Infrastructure;

/// <summary>
/// Entry points for the interceptors emitted by KetPsi.EntityFrameworkCore.Generator.
/// Application code should keep using LINQ and never call these members directly.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SqlQuery
{
    /// <summary>
    /// Decides whether an intercepted operator composes a KetPsi query or falls back to the original LINQ operator.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when <paramref name="source"/> is a <see cref="DbSet{TEntity}"/> or a KetPsi query;
    /// <see langword="false"/> when it is some other queryable, such as LINQ to Objects.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="source"/> is an EF Core query composed by an operator that was not intercepted.
    /// </exception>
    public static bool IsInterceptable<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);

        if (source is SqlQueryable<T> or DbSet<T>)
        {
            return true;
        }

        if (source.Provider is EfAsyncQueryProvider)
        {
            throw new InvalidOperationException(ExceptionMessages.UninterceptedEntityFrameworkOperator);
        }

        return false;
    }

    /// <summary>
    /// The form of <see cref="IsInterceptable{T}(IQueryable{T})"/> that interceptors call in projects with the opt-in EF
    /// Core fallback: an EF Core query is one the generator left to EF Core, so the original operator composes it.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when <paramref name="source"/> is a <see cref="DbSet{TEntity}"/> or a KetPsi query;
    /// <see langword="false"/> when it is an EF Core query or some other queryable.
    /// </returns>
    public static bool IsInterceptableOrEfCore<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);

        return source is SqlQueryable<T> or DbSet<T>;
    }

    /// <summary>Appends <c>Where</c>.</summary>
    /// <param name="source">The query.</param>
    /// <param name="predicate">The predicate translated at build time.</param>
    /// <param name="values">The predicate's value slots, read from the lambda when the operator ran. The query takes ownership of the array.</param>
    /// <exception cref="ArgumentException"><paramref name="values"/> does not have one entry per value slot.</exception>
    public static IQueryable<T> Where<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, PredicateTemplate predicate, object?[] values)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length != predicate.ValueCount)
        {
            throw new ArgumentException(
                string.Format(CultureInfo.InvariantCulture, ExceptionMessages.ValueCountMismatch, predicate.ValueCount, values.Length),
                nameof(values));
        }

        var query = ToSqlQueryable(source);
        return query.WithTail(new WhereNode(query.Tail, predicate, values));
    }

    /// <summary>Appends <c>Where</c> when <paramref name="condition"/> is <see langword="true"/>; otherwise returns the query unchanged.</summary>
    /// <param name="source">The query.</param>
    /// <param name="condition">Whether to apply the predicate.</param>
    /// <param name="predicate">The predicate translated at build time.</param>
    /// <param name="values">The predicate's value slots, read from the lambda when the operator ran. The query takes ownership of the array.</param>
    /// <exception cref="ArgumentException"><paramref name="values"/> does not have one entry per value slot.</exception>
    public static IQueryable<T> WhereIf<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, bool condition, PredicateTemplate predicate, object?[] values)
        where T : class
        => condition ? Where(source, predicate, values) : ToSqlQueryable(source);

    /// <summary>Appends <c>AsNoTracking</c>.</summary>
    public static IQueryable<T> AsNoTracking<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => AppendTracking(source, QueryTrackingBehavior.NoTracking);

    /// <summary>Appends <c>AsNoTrackingWithIdentityResolution</c>: rows with the same key return one instance per execution.</summary>
    public static IQueryable<T> AsNoTrackingWithIdentityResolution<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => AppendTracking(source, QueryTrackingBehavior.NoTrackingWithIdentityResolution);

    /// <summary>Appends <c>AsTracking</c>: the entities are attached to the context's change tracker.</summary>
    public static IQueryable<T> AsTracking<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => AppendTracking(source, QueryTrackingBehavior.TrackAll);

    /// <summary>Appends <c>AsTracking(behavior)</c>.</summary>
    public static IQueryable<T> AsTracking<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, QueryTrackingBehavior behavior)
        where T : class
        => AppendTracking(source, behavior);

    private static SqlQueryable<T> AppendTracking<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, QueryTrackingBehavior behavior)
        where T : class
    {
        var query = ToSqlQueryable(source);
        return query.WithTail(new TrackingNode(query.Tail, behavior));
    }

    /// <summary>Appends <c>Include</c>: the navigation's related entities are loaded with the query's entities.</summary>
    /// <param name="source">The query.</param>
    /// <param name="navigationName">The navigation the include lambda reads, such as <c>Posts</c> for <c>b =&gt; b.Posts</c>.</param>
    public static IIncludableQueryable<T, TProperty> Include<[DynamicallyAccessedMembers(EntityMembers.Required)] T, TProperty>(
        IQueryable<T> source, string navigationName)
        where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(navigationName);

        var query = ToSqlQueryable(source);
        return new IncludableSqlQueryable<T, TProperty>(query.Context, new IncludeNode(query.Tail, navigationName.Split('.')));
    }

    /// <summary>
    /// Appends <c>Include("Posts.Comments")</c>: the related entities along the path are loaded with the query's entities.
    /// The names are found in the model when the query runs, as EF Core finds them.
    /// </summary>
    /// <param name="source">The query.</param>
    /// <param name="navigationPropertyPath">The navigation names, separated by dots.</param>
    public static IQueryable<T> Include<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, string navigationPropertyPath)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(navigationPropertyPath);

        var query = ToSqlQueryable(source);
        return query.WithTail(new IncludeNode(query.Tail, navigationPropertyPath.Split('.'), isStringPath: true));
    }

    /// <summary>Appends <c>Include</c> of a collection navigation with a filter, such as <c>b =&gt; b.Posts.Where(...).Take(3)</c>.</summary>
    /// <param name="source">The query.</param>
    /// <param name="navigationName">The collection navigation the filter starts from.</param>
    /// <param name="filter">The operators on the collection.</param>
    public static IIncludableQueryable<T, TProperty> Include<[DynamicallyAccessedMembers(EntityMembers.Required)] T, TProperty>(
        IQueryable<T> source, string navigationName, IncludeFilter filter)
        where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(navigationName);
        ArgumentNullException.ThrowIfNull(filter);

        var query = ToSqlQueryable(source);
        return new IncludableSqlQueryable<T, TProperty>(query.Context, new IncludeNode(query.Tail, navigationName.Split('.'), filter));
    }

    /// <summary>Appends <c>ThenInclude</c>: continues the path of the <c>Include</c> or <c>ThenInclude</c> before it.</summary>
    /// <param name="source">The query returned by <c>Include</c> or <c>ThenInclude</c>.</param>
    /// <param name="navigationName">The navigation of the previously included entity that the lambda reads.</param>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> does not end with an include.</exception>
    public static IIncludableQueryable<T, TProperty> ThenInclude<[DynamicallyAccessedMembers(EntityMembers.Required)] T, TProperty>(
        IQueryable<T> source, string navigationName)
        where T : class
        => ThenIncluded<T, TProperty>(source, navigationName, filter: null);

    /// <summary>Appends <c>ThenInclude</c> of a collection navigation with a filter.</summary>
    /// <param name="source">The query returned by <c>Include</c> or <c>ThenInclude</c>.</param>
    /// <param name="navigationName">The collection navigation the filter starts from.</param>
    /// <param name="filter">The operators on the collection.</param>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> does not end with an include.</exception>
    public static IIncludableQueryable<T, TProperty> ThenInclude<[DynamicallyAccessedMembers(EntityMembers.Required)] T, TProperty>(
        IQueryable<T> source, string navigationName, IncludeFilter filter)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(filter);
        return ThenIncluded<T, TProperty>(source, navigationName, filter);
    }

    private static IIncludableQueryable<T, TProperty> ThenIncluded<[DynamicallyAccessedMembers(EntityMembers.Required)] T, TProperty>(
        IQueryable<T> source, string navigationName, IncludeFilter? filter)
        where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(navigationName);

        var query = ToSqlQueryable(source);
        if (query.Tail is not IncludeNode include)
        {
            throw new InvalidOperationException(ExceptionMessages.ThenIncludeRequiresInclude);
        }

        return new IncludableSqlQueryable<T, TProperty>(query.Context, new IncludeNode(query.Tail, [.. include.Path, .. navigationName.Split('.')], filter));
    }

    /// <summary>
    /// Appends <c>OfType&lt;TResult&gt;()</c>, which keeps the rows of <typeparamref name="TResult"/> and the types
    /// derived from it, as EF Core does: on a set it queries <typeparamref name="TResult"/>'s set; after other operators
    /// it tests the discriminator.
    /// </summary>
    public static IQueryable<TResult> OfType<
        [DynamicallyAccessedMembers(EntityMembers.Required)] TSource,
        [DynamicallyAccessedMembers(EntityMembers.Required)] TResult>(IQueryable<TSource> source)
        where TSource : class
        where TResult : class
    {
        var query = ToSqlQueryable(source);
        return query.Tail is RootNode { Sql: null, Unmapped: null }
            ? new SqlQueryable<TResult>(query.Context, new RootNode(typeof(TResult)))
            : new SqlQueryable<TResult>(query.Context, new WhereNode(query.Tail, new TypeTestTemplate("", typeof(TResult), exact: false), []));
    }

    /// <summary>Appends <c>TagWith</c>: the tag is written as SQL comments before the statement, as in EF Core.</summary>
    public static IQueryable<T> TagWith<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, string tag)
        where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);

        var query = ToSqlQueryable(source);
        return query.WithTail(new TagNode(query.Tail, tag));
    }

    /// <summary>Appends <c>TagWithCallSite</c>: the tag names the file and line of the call, as in EF Core.</summary>
    public static IQueryable<T> TagWithCallSite<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, string? filePath, int lineNumber)
        where T : class
        => TagWith(source, CallSiteTag(filePath, lineNumber));

    /// <summary>Returns the query as an <see cref="IAsyncEnumerable{T}"/>, which runs it when enumerated: <c>AsAsyncEnumerable</c>.</summary>
    public static IAsyncEnumerable<T> AsAsyncEnumerable<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => ToSqlQueryable(source);

    /// <summary>The tag of <c>TagWithCallSite</c>, as EF Core writes it.</summary>
    internal static string CallSiteTag(string? filePath, int lineNumber)
        => "File: " + filePath + ":" + lineNumber.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Appends <c>IgnoreAutoIncludes()</c>, which includes none of the navigations the model configures with
    /// <c>AutoInclude()</c>.
    /// </summary>
    public static IQueryable<T> IgnoreAutoIncludes<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
    {
        var query = ToSqlQueryable(source);
        return query.WithTail(new IgnoreAutoIncludesNode(query.Tail));
    }

    /// <summary>Appends <c>IgnoreQueryFilters()</c>, which disables every model query filter.</summary>
    public static IQueryable<T> IgnoreQueryFilters<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
    {
        var query = ToSqlQueryable(source);
        return query.WithTail(new IgnoreQueryFiltersNode(query.Tail, filterKeys: null));
    }

    /// <summary>Appends <c>IgnoreQueryFilters(filterKeys)</c>, which disables only the named query filters.</summary>
    public static IQueryable<T> IgnoreQueryFilters<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, IReadOnlyCollection<string> filterKeys)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(filterKeys);

        var query = ToSqlQueryable(source);
        return query.WithTail(new IgnoreQueryFiltersNode(query.Tail, [.. filterKeys]));
    }

    /// <summary>Appends <c>OrderBy</c> on the entity property <paramref name="propertyName"/>, or a path to one through reference navigations.</summary>
    public static IOrderedQueryable<T> OrderBy<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, string propertyName)
        where T : class
        => AppendOrder(source, propertyName, descending: false, isThenBy: false);

    /// <summary>Appends <c>OrderByDescending</c> on the entity property <paramref name="propertyName"/>, or a path to one through reference navigations.</summary>
    public static IOrderedQueryable<T> OrderByDescending<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, string propertyName)
        where T : class
        => AppendOrder(source, propertyName, descending: true, isThenBy: false);

    /// <summary>Appends <c>ThenBy</c> on the entity property <paramref name="propertyName"/>, or a path to one through reference navigations.</summary>
    public static IOrderedQueryable<T> ThenBy<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IOrderedQueryable<T> source, string propertyName)
        where T : class
        => AppendOrder(source, propertyName, descending: false, isThenBy: true);

    /// <summary>Appends <c>ThenByDescending</c> on the entity property <paramref name="propertyName"/>, or a path to one through reference navigations.</summary>
    public static IOrderedQueryable<T> ThenByDescending<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IOrderedQueryable<T> source, string propertyName)
        where T : class
        => AppendOrder(source, propertyName, descending: true, isThenBy: true);

    /// <summary>Appends <c>OrderBy</c> on a computed value, such as <c>x.Price * x.Quantity</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="values"/> does not have one entry per value slot.</exception>
    public static IOrderedQueryable<T> OrderBy<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, ValueTemplate key, object?[] values)
        where T : class
        => AppendOrder(source, key, values, descending: false, isThenBy: false);

    /// <summary>Appends <c>OrderByDescending</c> on a computed value, such as <c>x.Price * x.Quantity</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="values"/> does not have one entry per value slot.</exception>
    public static IOrderedQueryable<T> OrderByDescending<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, ValueTemplate key, object?[] values)
        where T : class
        => AppendOrder(source, key, values, descending: true, isThenBy: false);

    /// <summary>Appends <c>ThenBy</c> on a computed value, such as <c>x.Price * x.Quantity</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="values"/> does not have one entry per value slot.</exception>
    public static IOrderedQueryable<T> ThenBy<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IOrderedQueryable<T> source, ValueTemplate key, object?[] values)
        where T : class
        => AppendOrder(source, key, values, descending: false, isThenBy: true);

    /// <summary>Appends <c>ThenByDescending</c> on a computed value, such as <c>x.Price * x.Quantity</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="values"/> does not have one entry per value slot.</exception>
    public static IOrderedQueryable<T> ThenByDescending<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IOrderedQueryable<T> source, ValueTemplate key, object?[] values)
        where T : class
        => AppendOrder(source, key, values, descending: true, isThenBy: true);

    /// <summary>Appends <c>Skip</c>.</summary>
    public static IQueryable<T> Skip<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, int count)
        where T : class
    {
        var query = ToSqlQueryable(source);
        return query.WithTail(new SkipNode(query.Tail, count));
    }

    /// <summary>Appends <c>Take</c>.</summary>
    public static IQueryable<T> Take<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, int count)
        where T : class
    {
        var query = ToSqlQueryable(source);
        return query.WithTail(new TakeNode(query.Tail, count));
    }

    /// <summary>Appends <c>Distinct</c>: duplicate entity rows are removed, and an ordering before it is dropped.</summary>
    public static IQueryable<T> Distinct<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
    {
        var query = ToSqlQueryable(source);
        return query.WithTail(new DistinctNode(query.Tail));
    }

    /// <summary>
    /// Appends <c>Reverse</c>: the query's ordering, reversed, as EF Core reverses it; a query without one is rejected.
    /// </summary>
    public static IQueryable<T> Reverse<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
    {
        var query = ToSqlQueryable(source);
        return query.WithTail(new ReverseOrderNode(query.Tail, nameof(Queryable.Reverse)));
    }

    /// <summary>Appends <c>Union</c>: the distinct entities of both queries.</summary>
    public static IQueryable<T> Union<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, IEnumerable<T> other)
        where T : class
        => Combine(source, other, SetOperation.Union);

    /// <summary>Appends <c>Concat</c>: the entities of both queries, a repeated one too.</summary>
    public static IQueryable<T> Concat<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, IEnumerable<T> other)
        where T : class
        => Combine(source, other, SetOperation.Concat);

    /// <summary>Appends <c>Intersect</c>: the entities both queries have.</summary>
    public static IQueryable<T> Intersect<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, IEnumerable<T> other)
        where T : class
        => Combine(source, other, SetOperation.Intersect);

    /// <summary>Appends <c>Except</c>: the entities of the query the other doesn't have.</summary>
    public static IQueryable<T> Except<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, IEnumerable<T> other)
        where T : class
        => Combine(source, other, SetOperation.Except);

    private static IQueryable<T> Combine<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, IEnumerable<T> other, SetOperation operation)
        where T : class
    {
        var query = ToSqlQueryable(source);
        var otherQuery = ToSqlQueryable(other as IQueryable<T> ?? throw new NotSupportedException(ExceptionMessages.SetOperationShapes));
        return query.WithTail(new SetOperationNode(query.Tail, operation, otherQuery.Tail));
    }

    /// <summary>Appends <c>DefaultIfEmpty</c>: the rows, or one null entity when there are none.</summary>
    public static IQueryable<T> DefaultIfEmpty<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
    {
        var query = ToSqlQueryable(source);
        return query.WithTail(new DefaultIfEmptyNode(query.Tail));
    }

    /// <summary>Appends <c>Select</c>: the query returns what <paramref name="reader"/> builds from each row.</summary>
    /// <param name="source">The entity query.</param>
    /// <param name="propertyNames">
    /// The property paths the reader reads, in the order of its ordinals: <c>"Name"</c> for <c>x.Name</c>, or
    /// <c>"Blog.Name"</c> for <c>x.Blog.Name</c> through a reference navigation.
    /// </param>
    /// <param name="entityPaths">
    /// The navigation paths of the entities the reader uses, in the order of its entities: <c>""</c> for <c>x</c>
    /// itself, or <c>"Blog"</c> for <c>x.Blog</c>.
    /// </param>
    /// <param name="reader">The generated reader: the <c>Select</c> lambda's body over the row's columns and entities.</param>
    /// <exception cref="ArgumentException">Both <paramref name="propertyNames"/> and <paramref name="entityPaths"/> are empty.</exception>
    public static IQueryable<TResult> Select<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TResult>(
        IQueryable<TSource> source, IReadOnlyList<string> propertyNames, IReadOnlyList<string> entityPaths, ProjectionReader<TResult> reader)
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(propertyNames);
        ArgumentNullException.ThrowIfNull(entityPaths);
        ArgumentNullException.ThrowIfNull(reader);
        if (propertyNames.Count == 0 && entityPaths.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.ProjectionRequiresColumns, nameof(propertyNames));
        }

        var query = ToSqlQueryable(source);
        return new ProjectedQueryable<TResult>(query.Context, new ProjectionNode(query.Tail, propertyNames, entityPaths), reader);
    }

    /// <summary>
    /// Appends <c>Select</c> with values computed in SQL, such as <c>x.Posts.Count()</c>: the reader reads each one at
    /// the ordinal after those of <paramref name="propertyNames"/>, in order.
    /// </summary>
    /// <param name="source">The entity query.</param>
    /// <param name="propertyNames">The property paths the reader reads, in the order of its ordinals.</param>
    /// <param name="entityPaths">The navigation paths of the entities the reader uses, in the order of its entities.</param>
    /// <param name="values">The computed values the reader reads after the properties, in order.</param>
    /// <param name="slotValues">The value slots of <paramref name="values"/>.</param>
    /// <param name="reader">The generated reader: the <c>Select</c> lambda's body over the row's columns, values and entities.</param>
    /// <exception cref="ArgumentException">The projection reads no property, value or entity.</exception>
    public static IQueryable<TResult> Select<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TResult>(
        IQueryable<TSource> source,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        IReadOnlyList<ValueTemplate> values,
        object?[] slotValues,
        ProjectionReader<TResult> reader)
        where TSource : class
        => Select(source, propertyNames, entityPaths, values, slotValues, members: null, reader);

    /// <inheritdoc cref="Select{TSource, TResult}(IQueryable{TSource}, IReadOnlyList{string}, IReadOnlyList{string}, IReadOnlyList{ValueTemplate}, object?[], ProjectionReader{TResult})"/>
    /// <param name="source">The entity query.</param>
    /// <param name="propertyNames">The property paths the reader reads, in the order of its ordinals.</param>
    /// <param name="entityPaths">The navigation paths of the entities the reader uses, in the order of its entities.</param>
    /// <param name="values">The computed values the reader reads after the properties, in order.</param>
    /// <param name="slotValues">The value slots of <paramref name="values"/>.</param>
    /// <param name="members">
    /// What each member of the projection reads, in order: a path of <paramref name="propertyNames"/>, or <c>=0</c>,
    /// <c>=1</c>, ... for a value, so a set operation matches it with the other side's by member.
    /// </param>
    /// <param name="reader">The generated reader: the <c>Select</c> lambda's body over the row's columns, values and entities.</param>
    public static IQueryable<TResult> Select<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TResult>(
        IQueryable<TSource> source,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        IReadOnlyList<ValueTemplate> values,
        object?[] slotValues,
        IReadOnlyList<string>? members,
        ProjectionReader<TResult> reader)
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(propertyNames);
        ArgumentNullException.ThrowIfNull(entityPaths);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(slotValues);
        ArgumentNullException.ThrowIfNull(reader);
        if (propertyNames.Count == 0 && entityPaths.Count == 0 && values.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.ProjectionRequiresColumns, nameof(propertyNames));
        }

        var query = ToSqlQueryable(source);
        var projection = new ProjectionNode(query.Tail, propertyNames, entityPaths, values: values, valueSlots: slotValues, members: members);
        return new ProjectedQueryable<TResult>(query.Context, projection, reader);
    }

    /// <summary>
    /// Appends <c>Select</c> with collections, such as <c>x.Posts</c> or <c>x.Posts.Select(p =&gt; p.Title).ToList()</c>:
    /// each is loaded with one more statement after the rows are read, by the keys of their parents. The reader reads a
    /// row and returns what builds the result once the collections are loaded, with each collection's elements, as a
    /// <c>List&lt;TElement&gt;</c>, after the entities.
    /// </summary>
    /// <param name="source">The entity query.</param>
    /// <param name="propertyNames">The property paths the reader reads, in the order of its ordinals.</param>
    /// <param name="entityPaths">The navigation paths of the entities the reader uses, in the order of its entities.</param>
    /// <param name="values">The computed values the reader reads after the properties, in order.</param>
    /// <param name="slotValues">The value slots of <paramref name="values"/>.</param>
    /// <param name="collections">The projected collections, in the order the reader gets them.</param>
    /// <param name="reader">The generated reader.</param>
    /// <exception cref="InvalidOperationException">A navigation path does not end at a collection navigation.</exception>
    /// <exception cref="NotSupportedException">A collection is many-to-many.</exception>
    public static IQueryable<TResult> Select<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TResult>(
        IQueryable<TSource> source,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        IReadOnlyList<ValueTemplate> values,
        object?[] slotValues,
        IReadOnlyList<CollectionProjection> collections,
        ProjectionReader<Func<TResult>> reader)
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(propertyNames);
        ArgumentNullException.ThrowIfNull(entityPaths);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(slotValues);
        ArgumentNullException.ThrowIfNull(collections);
        ArgumentNullException.ThrowIfNull(reader);
        if (collections.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.ProjectionRequiresCollections, nameof(collections));
        }

        var query = ToSqlQueryable(source);
        var bind = QueryRunner.Binder(query.Context);
        var root = QueryRunner.RootEntity(bind, QueryRunner.RootOf(query.Tail));
        var projection = new ProjectionNode(
            query.Tail,
            propertyNames,
            entityPaths,
            values: values,
            valueSlots: slotValues,
            collections: [.. collections.Select(c => Bind(root, c, bind))],
            collectionReader: reader);

        // The results are built by the collection reader once the collections are loaded.
        return new ProjectedQueryable<TResult>(query.Context, projection, static (_, _, _) => throw new UnreachableException());
    }

    // The collection navigation at the end of a path's references, and the parent key its foreign key matches.
    private static ProjectedCollection Bind(BoundEntity root, CollectionProjection collection, Func<Type, BoundEntity> bind)
    {
        // The rows of an entity set matched by key, as through a navigation from the row's keys to theirs.
        if (collection.SetType is { } setType)
        {
            var set = new BoundNavigation(
                CollectionProjection.SetPath,
                setType,
                setType,
                IsCollection: true,
                IsOnDependent: false,
                IsRequired: false,
                InverseName: null,
                [.. collection.OuterKeys.Select(root.GetProperty)],
                collection.InnerKeys);
            return new ProjectedCollection(collection, set, collection.OuterKeys);
        }

        var names = collection.NavigationPath.Split('.');
        var entity = root;
        for (var i = 0; i < names.Length - 1; i++)
        {
            // A collection stored as JSON, such as Visits or Prefs.Alerts: its elements are matched by the owner's key.
            if (JsonCollection(entity, names, i, collection) is { } json)
            {
                return json;
            }

            var reference = entity.GetNavigation(names[i]);
            if (reference.IsCollection)
            {
                throw new NotSupportedException(string.Format(
                    CultureInfo.InvariantCulture, ExceptionMessages.CollectionNavigationInProjection, entity.ClrType, names[i]));
            }

            entity = bind(reference.TargetClrType);
        }

        if (JsonCollection(entity, names, names.Length - 1, collection) is { } lastJson)
        {
            return lastJson;
        }

        var navigation = entity.GetNavigation(names[^1]);
        if (!navigation.IsCollection)
        {
            throw new InvalidOperationException(string.Format(
                CultureInfo.InvariantCulture, ExceptionMessages.NavigationNotCollection, entity.ClrType, names[^1]));
        }

        var prefix = string.Join(".", names[..^1]);
        return new ProjectedCollection(
            collection,
            navigation,
            [.. navigation.SourceKey.Select(key => prefix.Length == 0 ? key.Name : prefix + "." + key.Name)]);
    }

    // The collection stored as JSON the names from index on are the path of in the entity, or null.
    private static ProjectedCollection? JsonCollection(BoundEntity entity, string[] names, int index, CollectionProjection collection)
    {
        if (entity.FindJson(string.Join(".", names[index..])) is not { IsCollection: true } json || entity.PrimaryKey is not { Count: > 0 } key)
        {
            return null;
        }

        var prefix = string.Join(".", names[..index]);
        return new ProjectedCollection(collection, Navigation: null, [.. key.Select(k => prefix.Length == 0 ? k.Name : prefix + "." + k.Name)], entity, json);
    }

    /// <summary>Appends <c>Join</c> with its result selector, which is a projection of both entities.</summary>
    /// <param name="outer">The entity query.</param>
    /// <param name="inner">The joined entity query: a set with filters, of the same context.</param>
    /// <param name="outerKeys">The paths of the outer key parts.</param>
    /// <param name="innerKeys">The inner entity's key properties, one for each outer key part.</param>
    /// <param name="propertyNames">The property paths the reader reads; those of the inner entity start with its join path.</param>
    /// <param name="entityPaths">The paths of the entities the reader uses.</param>
    /// <param name="reader">Builds each result.</param>
    /// <exception cref="InvalidOperationException">The inner query belongs to another context.</exception>
    public static IQueryable<TResult> Join<[DynamicallyAccessedMembers(EntityMembers.Required)] TOuter, [DynamicallyAccessedMembers(EntityMembers.Required)] TInner, TResult>(
        IQueryable<TOuter> outer,
        IEnumerable<TInner> inner,
        IReadOnlyList<string> outerKeys,
        IReadOnlyList<string> innerKeys,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TResult> reader)
        where TOuter : class
        where TInner : class
    {
        var query = ToSqlQueryable(outer);
        return Joined(query.Context, query.Tail, inner, outerKeys, innerKeys, propertyNames, entityPaths, reader);
    }

    /// <summary>
    /// Appends a join of <paramref name="kind"/> with its result selector, which is a projection of both entities:
    /// <c>GroupJoin</c> followed by <c>SelectMany</c>, <c>LeftJoin</c>, or a cross join. A left join's missing inner
    /// entity is <see langword="null"/>, and its non-nullable columns read as EF Core reads them.
    /// </summary>
    /// <param name="outer">The entity query.</param>
    /// <param name="inner">The joined entity query: a set with filters, of the same context.</param>
    /// <param name="kind">How the rows combine.</param>
    /// <param name="outerKeys">The paths of the outer key parts; none for a cross join.</param>
    /// <param name="innerKeys">The inner entity's key properties, one for each outer key part.</param>
    /// <param name="propertyNames">The property paths the reader reads; those of the inner entity start with its join path.</param>
    /// <param name="entityPaths">The paths of the entities the reader uses.</param>
    /// <param name="reader">Builds each result.</param>
    /// <exception cref="InvalidOperationException">The inner query belongs to another context.</exception>
    public static IQueryable<TResult> Join<[DynamicallyAccessedMembers(EntityMembers.Required)] TOuter, [DynamicallyAccessedMembers(EntityMembers.Required)] TInner, TResult>(
        IQueryable<TOuter> outer,
        IEnumerable<TInner> inner,
        JoinKind kind,
        IReadOnlyList<string> outerKeys,
        IReadOnlyList<string> innerKeys,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TResult> reader)
        where TOuter : class
        where TInner : class
    {
        var query = ToSqlQueryable(outer);
        return Joined(query.Context, query.Tail, inner, outerKeys, innerKeys, propertyNames, entityPaths, reader, kind);
    }

    /// <summary>
    /// Appends <c>GroupJoin</c>, which the <c>SelectMany</c> over its groups makes a join: an inner join, or a left join
    /// when the groups are read through <c>DefaultIfEmpty()</c>, as EF Core translates the pair.
    /// </summary>
    /// <param name="outer">The entity query.</param>
    /// <param name="inner">The joined entity query: a set with filters, of the same context.</param>
    /// <param name="outerKeys">The paths of the outer key parts.</param>
    /// <param name="innerKeys">The inner entity's key properties, one for each outer key part.</param>
    /// <exception cref="InvalidOperationException">The inner query belongs to another context.</exception>
    public static IQueryable<TResult> GroupJoin<[DynamicallyAccessedMembers(EntityMembers.Required)] TOuter, [DynamicallyAccessedMembers(EntityMembers.Required)] TInner, TResult>(
        IQueryable<TOuter> outer, IEnumerable<TInner> inner, IReadOnlyList<string> outerKeys, IReadOnlyList<string> innerKeys)
        where TOuter : class
        where TInner : class
    {
        var query = ToSqlQueryable(outer);
        return GroupJoined<TInner, TResult>(query.Context, query.Tail, inner, outerKeys, innerKeys);
    }

    internal static GroupJoinQueryable<TResult> GroupJoined<[DynamicallyAccessedMembers(EntityMembers.Required)] TInner, TResult>(
        DbContext context, QueryNode tail, IEnumerable<TInner> inner, IReadOnlyList<string> outerKeys, IReadOnlyList<string> innerKeys)
        where TInner : class
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(outerKeys);
        ArgumentNullException.ThrowIfNull(innerKeys);
        if (outerKeys.Count == 0 || outerKeys.Count != innerKeys.Count)
        {
            throw new ArgumentException(
                string.Format(CultureInfo.InvariantCulture, ExceptionMessages.JoinKeysMismatch, outerKeys.Count, innerKeys.Count), nameof(innerKeys));
        }

        var innerQuery = inner is IQueryable<TInner> queryable
            ? ToSqlQueryable(queryable)
            : throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.NotAnEntityQuery, inner.GetType()));
        if (!ReferenceEquals(innerQuery.Context, context))
        {
            throw new InvalidOperationException(ExceptionMessages.MultipleContexts);
        }

        return new GroupJoinQueryable<TResult>(context, tail, innerQuery.Tail, outerKeys, innerKeys);
    }

    /// <summary>Whether <paramref name="source"/> is the result of an intercepted <c>GroupJoin</c>.</summary>
    public static bool IsGroupJoin<T>(IQueryable<T> source) => source is GroupJoinQueryable<T>;

    /// <summary>
    /// Appends <c>SelectMany</c> over the groups of a <c>GroupJoin</c>, which joins its inner query: an inner join, or a
    /// left join for <c>DefaultIfEmpty()</c>. The result selector is a projection of both entities.
    /// </summary>
    /// <param name="source">The result of an intercepted <c>GroupJoin</c>.</param>
    /// <param name="kind">How the rows combine.</param>
    /// <param name="propertyNames">The property paths the reader reads; those of the inner entity start with its join path.</param>
    /// <param name="entityPaths">The paths of the entities the reader uses.</param>
    /// <param name="reader">Builds each result.</param>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a <c>GroupJoin</c>.</exception>
    public static IQueryable<TResult> SelectMany<TSource, TResult>(
        IQueryable<TSource> source,
        JoinKind kind,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TResult> reader)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(propertyNames);
        ArgumentNullException.ThrowIfNull(entityPaths);
        ArgumentNullException.ThrowIfNull(reader);
        if (source is not GroupJoinQueryable<TSource> groupJoin)
        {
            throw new InvalidOperationException(ExceptionMessages.GroupJoinWithoutSelectMany);
        }

        if (propertyNames.Count == 0 && entityPaths.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.ProjectionRequiresColumns, nameof(propertyNames));
        }

        var joined = new JoinNode(groupJoin.OuterTail, groupJoin.InnerTail, groupJoin.OuterKeys, groupJoin.InnerKeys, kind);
        return new ProjectedQueryable<TResult>(groupJoin.Context, new ProjectionNode(joined, propertyNames, entityPaths), reader);
    }

    /// <summary>
    /// Appends <c>SelectMany</c> over a collection navigation, which joins its entities on the navigation's keys, as EF
    /// Core does: an inner join, or a left join for <c>DefaultIfEmpty()</c>. A <c>Where</c> on the collection filters the
    /// joined rows.
    /// </summary>
    /// <param name="source">The entity query.</param>
    /// <param name="navigationPath">The collection navigation, such as <c>"Posts"</c>, or one of a joined entity, such as <c>"$0.Posts"</c>.</param>
    /// <param name="kind">How the rows combine.</param>
    /// <param name="predicate">The condition of the <c>Where</c> calls on the collection, or <see langword="null"/>.</param>
    /// <param name="values">The predicate's value slots.</param>
    /// <param name="propertyNames">The property paths the reader reads; those of the joined entity start with its join path.</param>
    /// <param name="entityPaths">The paths of the entities the reader uses.</param>
    /// <param name="reader">Builds each result.</param>
    /// <exception cref="InvalidOperationException">The path is not a collection navigation.</exception>
    /// <exception cref="NotSupportedException">The navigation is many-to-many.</exception>
    public static IQueryable<TResult> SelectMany<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TResult>(
        IQueryable<TSource> source,
        string navigationPath,
        JoinKind kind,
        PredicateTemplate? predicate,
        object?[] values,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TResult> reader)
        where TSource : class
    {
        var query = ToSqlQueryable(source);
        return Navigated(query.Context, query.Tail, navigationPath, kind, predicate, values, propertyNames, entityPaths, reader);
    }

    /// <summary>
    /// Appends <c>SelectMany</c> over a collection navigation with <c>Where</c>, then <c>OrderBy</c> and <c>ThenBy</c>, then
    /// <c>Skip</c> and <c>Take</c> on it: the first rows of each outer row's collection, as EF Core keeps them.
    /// </summary>
    /// <param name="source">The entity query.</param>
    /// <param name="navigationPath">The collection navigation.</param>
    /// <param name="kind">How the rows combine.</param>
    /// <param name="predicate">The condition of the <c>Where</c> calls on the collection, or <see langword="null"/>.</param>
    /// <param name="values">The predicate's value slots.</param>
    /// <param name="orderings">The orderings of the collection, in order.</param>
    /// <param name="skip">The count of <c>Skip</c>, or <see langword="null"/>.</param>
    /// <param name="take">The count of <c>Take</c>, or <see langword="null"/>.</param>
    /// <param name="propertyNames">The property paths the reader reads; those of the joined entity start with its join path.</param>
    /// <param name="entityPaths">The paths of the entities the reader uses.</param>
    /// <param name="reader">Builds each result.</param>
    public static IQueryable<TResult> SelectMany<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TResult>(
        IQueryable<TSource> source,
        string navigationPath,
        JoinKind kind,
        PredicateTemplate? predicate,
        object?[] values,
        IReadOnlyList<CollectionOrdering> orderings,
        int? skip,
        int? take,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TResult> reader)
        where TSource : class
    {
        ArgumentNullException.ThrowIfNull(orderings);

        var query = ToSqlQueryable(source);
        return Navigated(query.Context, query.Tail, navigationPath, kind, predicate, values, propertyNames, entityPaths, reader, orderings, skip, take);
    }

    internal static ProjectedQueryable<TResult> Navigated<TResult>(
        DbContext context,
        QueryNode tail,
        string navigationPath,
        JoinKind kind,
        PredicateTemplate? predicate,
        object?[] values,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TResult> reader,
        IReadOnlyList<CollectionOrdering>? orderings = null,
        int? skip = null,
        int? take = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(navigationPath);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(propertyNames);
        ArgumentNullException.ThrowIfNull(entityPaths);
        ArgumentNullException.ThrowIfNull(reader);
        if (propertyNames.Count == 0 && entityPaths.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.ProjectionRequiresColumns, nameof(propertyNames));
        }

        // The entity that has the navigation: the queried one, a joined one ("$0"), or one through reference navigations.
        var bind = QueryRunner.Binder(context);
        var nodes = new List<QueryNode>();
        for (var node = tail; node is not null; node = node.Parent)
        {
            nodes.Insert(0, node);
        }

        var joins = nodes.OfType<JoinNode>().ToList();
        var names = navigationPath.Split('.');
        var owner = bind(((RootNode)nodes[0]).EntityType);
        for (var i = 0; i < names.Length - 1; i++)
        {
            owner = i == 0 && JoinNode.IsJoinPath(names[0])
                ? bind(((RootNode)Chain(joins[int.Parse(names[0][1..], CultureInfo.InvariantCulture)].Inner)[0]).EntityType)
                : bind(owner.GetNavigation(names[i]).TargetClrType);
        }

        var name = names[^1];
        var prefix = string.Join(".", names[..^1]);
        if (owner.FindSkipNavigation(name) is { } manyToMany)
        {
            var targets = Paged(new RootNode(manyToMany.TargetClrType), predicate, values, orderings, skip, take);
            var sourceKeys = manyToMany.SourceKey.Select(key => prefix.Length == 0 ? key.Name : prefix + "." + key.Name).ToList();
            if (!ReferenceEquals(targets, Unpaged(targets)))
            {
                // Paged, each outer row's targets are numbered among themselves: the join table goes inside the derived
                // table, whose missing rows a left join keeps the outer row for.
                var paged = new JoinNode(tail, targets, sourceKeys, manyToMany.JoinSourceKey, kind, through: manyToMany);
                return new ProjectedQueryable<TResult>(context, new ProjectionNode(paged, propertyNames, entityPaths), reader);
            }

            // A many-to-many navigation joins its join table, then its targets through it, as EF Core does. A left join
            // would keep the join rows whose target a filter hides, which EF Core's nested join drops.
            if (kind == JoinKind.Left)
            {
                throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.ManyToManyLeftSelectMany, owner.ClrType, name));
            }

            var hidden = JoinNode.HiddenPrefix + joins.Count.ToString(CultureInfo.InvariantCulture);
            var toJoin = new JoinNode(
                tail,
                new RootNode(manyToMany.Join.ClrType),
                sourceKeys,
                manyToMany.JoinSourceKey,
                JoinKind.Inner,
                manyToMany.Join,
                hidden);
            var through = new JoinNode(toJoin, targets, [.. manyToMany.JoinTargetKey.Select(key => hidden + "." + key)], manyToMany.TargetKey, JoinKind.Inner);
            return new ProjectedQueryable<TResult>(context, new ProjectionNode(through, propertyNames, entityPaths), reader);
        }

        var navigation = owner.GetNavigation(name);
        if (!navigation.IsCollection)
        {
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.NavigationNotCollection, owner.ClrType, name));
        }

        var outerKeys = navigation.SourceKey.Select(key => prefix.Length == 0 ? key.Name : prefix + "." + key.Name).ToList();
        var inner = Paged(new RootNode(navigation.TargetClrType), predicate, values, orderings, skip, take);
        var joined = new JoinNode(tail, inner, outerKeys, navigation.TargetKey, kind);
        return new ProjectedQueryable<TResult>(context, new ProjectionNode(joined, propertyNames, entityPaths), reader);
    }

    // The node below a collection's orderings and paging.
    private static QueryNode Unpaged(QueryNode node)
    {
        while (node is OrderNode or SkipNode or TakeNode)
        {
            node = node.Parent!;
        }

        return node;
    }

    // The collection's Where, orderings and paging, in that order.
    private static QueryNode Paged(
        QueryNode root, PredicateTemplate? predicate, object?[] values, IReadOnlyList<CollectionOrdering>? orderings, int? skip, int? take)
    {
        var node = predicate is null ? root : new WhereNode(root, predicate, values);
        for (var i = 0; i < (orderings?.Count ?? 0); i++)
        {
            node = new OrderNode(node, orderings![i].PropertyPath, orderings[i].Descending, isThenBy: i > 0);
        }

        if (skip is { } skipCount)
        {
            node = new SkipNode(node, skipCount);
        }

        return take is { } takeCount ? new TakeNode(node, takeCount) : node;
    }

    private static List<QueryNode> Chain(QueryNode tail)
    {
        var nodes = new List<QueryNode>();
        for (var node = tail; node is not null; node = node.Parent)
        {
            nodes.Insert(0, node);
        }

        return nodes;
    }

    internal static ProjectedQueryable<TResult> Joined<[DynamicallyAccessedMembers(EntityMembers.Required)] TInner, TResult>(
        DbContext context,
        QueryNode tail,
        IEnumerable<TInner> inner,
        IReadOnlyList<string> outerKeys,
        IReadOnlyList<string> innerKeys,
        IReadOnlyList<string> propertyNames,
        IReadOnlyList<string> entityPaths,
        ProjectionReader<TResult> reader,
        JoinKind kind = JoinKind.Inner)
        where TInner : class
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(outerKeys);
        ArgumentNullException.ThrowIfNull(innerKeys);
        ArgumentNullException.ThrowIfNull(propertyNames);
        ArgumentNullException.ThrowIfNull(entityPaths);
        ArgumentNullException.ThrowIfNull(reader);
        var keyless = kind == JoinKind.Cross || kind == JoinKind.Left && outerKeys.Count + innerKeys.Count == 0;
        if (keyless ? outerKeys.Count + innerKeys.Count != 0 : outerKeys.Count == 0 || outerKeys.Count != innerKeys.Count)
        {
            throw new ArgumentException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    kind == JoinKind.Cross ? ExceptionMessages.CrossJoinWithKeys : ExceptionMessages.JoinKeysMismatch,
                    outerKeys.Count,
                    innerKeys.Count),
                nameof(innerKeys));
        }

        if (propertyNames.Count == 0 && entityPaths.Count == 0)
        {
            throw new ArgumentException(ExceptionMessages.ProjectionRequiresColumns, nameof(propertyNames));
        }

        var innerQuery = inner is IQueryable<TInner> queryable
            ? ToSqlQueryable(queryable)
            : throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.NotAnEntityQuery, inner.GetType()));
        if (!ReferenceEquals(innerQuery.Context, context))
        {
            throw new InvalidOperationException(ExceptionMessages.MultipleContexts);
        }

        var joined = kind == JoinKind.Right
            ? RightJoined(tail, innerQuery.Tail, outerKeys, innerKeys)
            : new JoinNode(tail, innerQuery.Tail, outerKeys, innerKeys, kind);
        return new ProjectedQueryable<TResult>(context, new ProjectionNode(joined, propertyNames, entityPaths), reader);
    }

    /// <summary>
    /// A right join as the left join of the inner query to the outer one, whose rows are the same: the inner query is the
    /// root, and the outer one is joined at the first join path, filtered in <c>ON</c> as EF Core 11 filters it in a
    /// derived table. Its tracking and query filter operators apply to the whole query, as in EF Core.
    /// </summary>
    private static JoinNode RightJoined(QueryNode outer, QueryNode inner, IReadOnlyList<string> outerKeys, IReadOnlyList<string> innerKeys)
    {
        var root = inner;
        foreach (var node in Chain(outer).Skip(1))
        {
            root = node switch
            {
                WhereNode => root,
                TrackingNode tracking => new TrackingNode(root, tracking.Behavior),
                IgnoreQueryFiltersNode ignore => new IgnoreQueryFiltersNode(root, ignore.FilterKeys),
                IgnoreAutoIncludesNode => new IgnoreAutoIncludesNode(root),
                TagNode tag => new TagNode(root, tag.Tag),
                _ => throw new NotSupportedException(string.Format(CultureInfo.InvariantCulture, ExceptionMessages.RightJoinOuter, node.GetType().Name)),
            };
        }

        return new JoinNode(root, outer, innerKeys, outerKeys, JoinKind.Left);
    }

    /// <summary>Computes <c>Sum</c>, <c>Average</c>, <c>Min</c> or <c>Max</c> of an entity property.</summary>
    /// <param name="source">The entity query.</param>
    /// <param name="function">The aggregate.</param>
    /// <param name="propertyName">
    /// The property path the selector reads, such as <c>"Price"</c> for <c>x =&gt; x.Price</c> or <c>"Blog.Name"</c>
    /// for <c>x =&gt; x.Blog.Name</c>.
    /// </param>
    /// <param name="valueType">The numeric type of the <c>Sum</c> or <c>Average</c> overload; <see cref="AggregateValueType.Column"/> for <c>Min</c> and <c>Max</c>.</param>
    /// <exception cref="InvalidOperationException">There are no rows and <typeparamref name="TResult"/> cannot be null.</exception>
    public static TResult Aggregate<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TResult>(
        IQueryable<TSource> source, AggregateFunction function, string propertyName, AggregateValueType valueType)
        where TSource : class
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);

        var query = ToSqlQueryable(source);
        return AggregateExecutor.Execute<TResult>(query.Context, query.Tail, new SqlAggregate(function, propertyName, valueType));
    }

    /// <summary>Computes <c>SumAsync</c>, <c>AverageAsync</c>, <c>MinAsync</c> or <c>MaxAsync</c> of an entity property.</summary>
    public static Task<TResult> AggregateAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] TSource, TResult>(
        IQueryable<TSource> source, AggregateFunction function, string propertyName, AggregateValueType valueType, CancellationToken cancellationToken = default)
        where TSource : class
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);

        var query = ToSqlQueryable(source);
        return AggregateExecutor.ExecuteAsync<TResult>(query.Context, query.Tail, new SqlAggregate(function, propertyName, valueType), cancellationToken);
    }

    /// <summary>Executes the query and returns the entities: <c>ToList</c>.</summary>
    public static List<T> ToList<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.ToList(ToSqlQueryable(source));

    /// <summary>Executes the query and returns the entities: <c>ToListAsync</c>.</summary>
    public static Task<List<T>> ToListAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.ToListAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Executes the query and returns the entities: <c>ToArray</c>.</summary>
    public static T[] ToArray<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => [.. QueryRunner.ToList(ToSqlQueryable(source))];

    /// <summary>Executes the query and returns the entities: <c>ToArrayAsync</c>.</summary>
    public static async Task<T[]> ToArrayAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => [.. await QueryRunner.ToListAsync(ToSqlQueryable(source), cancellationToken).ConfigureAwait(false)];

    /// <summary>Returns the first entity: <c>First</c>.</summary>
    /// <exception cref="InvalidOperationException">The query returns no rows.</exception>
    public static T First<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.First(ToSqlQueryable(source));

    /// <summary>Returns the first entity: <c>FirstAsync</c>.</summary>
    /// <exception cref="InvalidOperationException">The query returns no rows.</exception>
    public static Task<T> FirstAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.FirstAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Returns the first entity, or <see langword="null"/>: <c>FirstOrDefault</c>.</summary>
    public static T? FirstOrDefault<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.FirstOrDefault(ToSqlQueryable(source));

    /// <summary>Returns the first entity, or <see langword="null"/>: <c>FirstOrDefaultAsync</c>.</summary>
    public static Task<T?> FirstOrDefaultAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.FirstOrDefaultAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Returns the last entity in the query's ordering: <c>Last</c>.</summary>
    /// <exception cref="InvalidOperationException">The query has no ordering, or returns no rows.</exception>
    public static T Last<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.Last(ToSqlQueryable(source));

    /// <summary>Returns the last entity in the query's ordering: <c>LastAsync</c>.</summary>
    /// <exception cref="InvalidOperationException">The query has no ordering, or returns no rows.</exception>
    public static Task<T> LastAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.LastAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Returns the last entity in the query's ordering, or <see langword="null"/>: <c>LastOrDefault</c>.</summary>
    /// <exception cref="InvalidOperationException">The query has no ordering.</exception>
    public static T? LastOrDefault<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.LastOrDefault(ToSqlQueryable(source));

    /// <summary>Returns the last entity in the query's ordering, or <see langword="null"/>: <c>LastOrDefaultAsync</c>.</summary>
    /// <exception cref="InvalidOperationException">The query has no ordering.</exception>
    public static Task<T?> LastOrDefaultAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.LastOrDefaultAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Returns the only entity: <c>Single</c>.</summary>
    /// <exception cref="InvalidOperationException">The query returns no rows, or more than one.</exception>
    public static T Single<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.Single(ToSqlQueryable(source));

    /// <summary>Returns the only entity: <c>SingleAsync</c>.</summary>
    /// <exception cref="InvalidOperationException">The query returns no rows, or more than one.</exception>
    public static Task<T> SingleAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.SingleAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Returns the only entity, or <see langword="null"/>: <c>SingleOrDefault</c>.</summary>
    /// <exception cref="InvalidOperationException">The query returns more than one row.</exception>
    public static T? SingleOrDefault<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.SingleOrDefault(ToSqlQueryable(source));

    /// <summary>Returns the only entity, or <see langword="null"/>: <c>SingleOrDefaultAsync</c>.</summary>
    /// <exception cref="InvalidOperationException">The query returns more than one row.</exception>
    public static Task<T?> SingleOrDefaultAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.SingleOrDefaultAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Counts the rows: <c>Count</c>.</summary>
    public static int Count<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.Count(ToSqlQueryable(source));

    /// <summary>Counts the rows: <c>CountAsync</c>.</summary>
    public static Task<int> CountAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.CountAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Counts the rows: <c>LongCount</c>.</summary>
    public static long LongCount<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.LongCount(ToSqlQueryable(source));

    /// <summary>Counts the rows: <c>LongCountAsync</c>.</summary>
    public static Task<long> LongCountAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.LongCountAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>Returns whether any row exists: <c>Any</c>.</summary>
    public static bool Any<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.Any(ToSqlQueryable(source));

    /// <summary>Returns whether any row exists: <c>AnyAsync</c>.</summary>
    public static Task<bool> AnyAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.AnyAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>
    /// Returns whether every row matches the predicate: <c>All</c>, which is whether no row fails it, as EF Core writes
    /// it with <c>NOT EXISTS</c>.
    /// </summary>
    public static bool All<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, PredicateTemplate predicate, object?[] values)
        where T : class
        => !Any(Where(source, new NotTemplate(predicate), values));

    /// <summary>Returns whether every row matches the predicate: <c>AllAsync</c>.</summary>
    public static async Task<bool> AllAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(
        IQueryable<T> source, PredicateTemplate predicate, object?[] values, CancellationToken cancellationToken = default)
        where T : class
        => !await AnyAsync(Where(source, new NotTemplate(predicate), values), cancellationToken).ConfigureAwait(false);

    /// <summary>Returns whether the query has the entity, compared by key as EF Core compares it: <c>Contains</c>.</summary>
    public static bool Contains<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, T? item)
        where T : class
        => QueryRunner.Contains(ToSqlQueryable(source), item);

    /// <summary>Returns whether the query has the entity: <c>ContainsAsync</c>.</summary>
    public static Task<bool> ContainsAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(
        IQueryable<T> source, T? item, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.ContainsAsync(ToSqlQueryable(source), item, cancellationToken);

    /// <summary>
    /// Starts a query from SQL: <c>FromSql</c> and <c>FromSqlInterpolated</c>. Each interpolated value becomes a
    /// parameter, or is the <see cref="System.Data.Common.DbParameter"/> it is.
    /// </summary>
    public static IQueryable<T> FromSql<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(DbSet<T> set, FormattableString sql)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(sql);

        return new SqlQueryable<T>(set.GetService<ICurrentDbContext>().Context, new RootNode(typeof(T), new RawSql(sql.Format, sql.GetArguments(), alwaysFormat: true)));
    }

    /// <summary>
    /// Starts a query from SQL: <c>FromSqlRaw</c>. Each <c>{0}</c> placeholder becomes a parameter for its value, or the
    /// name of its <see cref="System.Data.Common.DbParameter"/>; parameters the SQL names itself are passed as they are.
    /// </summary>
    public static IQueryable<T> FromSqlRaw<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(DbSet<T> set, string sql, object?[]? parameters)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentException.ThrowIfNullOrEmpty(sql);

        return new SqlQueryable<T>(set.GetService<ICurrentDbContext>().Context, new RootNode(typeof(T), new RawSql(sql, parameters ?? [], alwaysFormat: false)));
    }

    /// <summary>
    /// Starts a query at a table-valued function: the method of the context, named <paramref name="methodName"/>, that
    /// EF Core maps with <c>HasDbFunction</c> and runs through <c>FromExpression</c>. Each argument becomes a parameter.
    /// <see langword="null"/> when the model maps no function to the method, which then runs as it is.
    /// </summary>
    public static IQueryable<T>? FromFunction<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(DbContext context, string methodName, object?[] arguments)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrEmpty(methodName);
        ArgumentNullException.ThrowIfNull(arguments);

        var contextType = context.GetType();
        var function = context.Model.GetDbFunctions().FirstOrDefault(f => !f.IsScalar && f.Parameters.Count == arguments.Length
                && f.MethodInfo is { } method && method.Name == methodName && method.DeclaringType?.IsAssignableFrom(contextType) == true);
        if (function is null)
        {
            return null;
        }

        // The function's name is part of the format, so its braces are escaped; each argument is a placeholder.
        var name = "[" + (function.Schema ?? "dbo").Replace("]", "]]", StringComparison.Ordinal) + "].["
            + function.Name.Replace("]", "]]", StringComparison.Ordinal) + "]";
        name = name.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);
        var placeholders = string.Join(", ", Enumerable.Range(0, arguments.Length).Select(static i => "{" + i.ToString(CultureInfo.InvariantCulture) + "}"));
        return new SqlQueryable<T>(context, new RootNode(typeof(T), new RawSql("SELECT * FROM " + name + "(" + placeholders + ")", arguments, alwaysFormat: true)));
    }

    /// <summary>Deletes the rows the query selects and returns how many were deleted: <c>ExecuteDelete</c>.</summary>
    public static int ExecuteDelete<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
        => QueryRunner.ExecuteDelete(ToSqlQueryable(source));

    /// <summary>Deletes the rows the query selects and returns how many were deleted: <c>ExecuteDeleteAsync</c>.</summary>
    public static Task<int> ExecuteDeleteAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.ExecuteDeleteAsync(ToSqlQueryable(source), cancellationToken);

    /// <summary>
    /// Sets properties on the rows the query selects and returns how many were updated: <c>ExecuteUpdate</c>. Entities the
    /// context already tracks keep their values, as in EF Core.
    /// </summary>
    /// <param name="source">The entity query.</param>
    /// <param name="setters">The properties to set and their values, in order.</param>
    /// <exception cref="InvalidOperationException">There is no setter.</exception>
    public static int ExecuteUpdate<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, IReadOnlyList<UpdateSetter> setters)
        where T : class
        => QueryRunner.ExecuteUpdate(ToSqlQueryable(source), setters);

    /// <summary>Sets properties on the rows the query selects and returns how many were updated: <c>ExecuteUpdateAsync</c>.</summary>
    /// <param name="source">The entity query.</param>
    /// <param name="setters">The properties to set and their values, in order.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <exception cref="InvalidOperationException">There is no setter.</exception>
    public static Task<int> ExecuteUpdateAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(
        IQueryable<T> source, IReadOnlyList<UpdateSetter> setters, CancellationToken cancellationToken = default)
        where T : class
        => QueryRunner.ExecuteUpdateAsync(ToSqlQueryable(source), setters, cancellationToken);

    /// <summary>Finds an entity by its primary key: <c>DbSet.Find</c>.</summary>
    /// <param name="set">The set the entity belongs to.</param>
    /// <param name="keyValues">The key values in key order; with a <see langword="null"/> the result is <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">The number or the types of the key values don't match the key.</exception>
    public static T? Find<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(DbSet<T> set, object?[]? keyValues)
        where T : class
        => EntityFinder.Find(set, keyValues);

    /// <summary>Finds an entity by its primary key: <c>DbSet.FindAsync</c>.</summary>
    /// <param name="set">The set the entity belongs to.</param>
    /// <param name="keyValues">The key values in key order; with a <see langword="null"/> the result is <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">The number or the types of the key values don't match the key.</exception>
    public static ValueTask<T?> FindAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(DbSet<T> set, object?[]? keyValues)
        where T : class
        => EntityFinder.FindAsync(set, keyValues, CancellationToken.None);

    /// <summary>Finds an entity by its primary key: <c>DbSet.FindAsync</c> with a cancellation token.</summary>
    /// <param name="set">The set the entity belongs to.</param>
    /// <param name="keyValues">The key values in key order; with a <see langword="null"/> the result is <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentException">The number or the types of the key values don't match the key.</exception>
    public static ValueTask<T?> FindAsync<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(
        DbSet<T> set, object?[]? keyValues, CancellationToken cancellationToken)
        where T : class
        => EntityFinder.FindAsync(set, keyValues, cancellationToken);

    internal static SqlQueryable<T> ToSqlQueryable<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);

        return source switch
        {
            SqlQueryable<T> query => query,
            DbSet<T> set => new SqlQueryable<T>(set.GetService<ICurrentDbContext>().Context, new RootNode(typeof(T))),
            _ => throw new InvalidOperationException(
                string.Format(CultureInfo.InvariantCulture, ExceptionMessages.NotAnEntityQuery, source.GetType())),
        };
    }

    private static SqlQueryable<T> AppendOrder<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(IQueryable<T> source, string propertyName, bool descending, bool isThenBy)
        where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);

        var query = ToSqlQueryable(source);
        return query.WithTail(new OrderNode(query.Tail, propertyName, descending, isThenBy));
    }

    private static SqlQueryable<T> AppendOrder<[DynamicallyAccessedMembers(EntityMembers.Required)] T>(
        IQueryable<T> source, ValueTemplate key, object?[] values, bool descending, bool isThenBy)
        where T : class
    {
        OrderKey.Validate(key, values);

        var query = ToSqlQueryable(source);
        return query.WithTail(new OrderNode(query.Tail, key, values, descending, isThenBy));
    }
}
