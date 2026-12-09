namespace KetPsi.EntityFrameworkCore;

internal static class ExceptionMessages
{
    public const string OperatorNotIntercepted =
        "The query operator '{0}' was not intercepted by KetPsi.EntityFrameworkCore. Every operator on an entity query " +
        "must be translated at build time; make sure the project containing this call references " +
        "KetPsi.EntityFrameworkCore.Generator and that the build reported no KP diagnostics.";

    public const string UninterceptedEntityFrameworkOperator =
        "The query was composed by an Entity Framework Core operator that KetPsi.EntityFrameworkCore did not intercept, " +
        "so it would run through EF Core's runtime query pipeline. Remove the operator or replace it with a supported one.";

    public const string NotAnEntityQuery =
        "KetPsi.EntityFrameworkCore can only compose queries rooted at a DbSet, but the source is of type '{0}'.";

    public const string ValueCountMismatch =
        "The predicate reads {0} value(s), but {1} were supplied.";

    public const string ToStringNotSupported =
        "ToString of '{0}' cannot be translated: only strings and integers are, as C# and SQL format other types differently.";

    public const string KeyValueCountMismatch =
        "The order key reads {0} value(s), but {1} were supplied.";

    public const string EntityNotInModel =
        "The type '{0}' is not an entity type in the EF Core model.";

    public const string EntityNotMappedToTable =
        "The entity type '{0}' is not mapped to a table, a view, SQL or a table-valued function, so there is nothing to query, as in EF Core.";

    public const string FunctionWithParameters =
        "The entity type '{0}' is mapped to the table-valued function '{1}', which takes parameters: start the query at the function's method on the context, which returns FromExpression of a call to itself.";

    public const string QueryFilterCycle =
        "The query filters read each other through navigations without end; EF Core rejects such a cycle too. Remove the navigation from one of the filters.";

    public const string WriteOfView =
        "'ExecuteUpdate' or 'ExecuteDelete' was called on entity type '{0}', but that entity type is not mapped to a table.";

    public const string WriteOfQueryMappedEntity =
        "ExecuteUpdate and ExecuteDelete can't write '{0}', which is mapped to SQL or a table-valued function rather than a table, as EF Core can't either.";

    public const string DiscriminatorNotMatched =
        "Unable to materialize entity instance of type '{0}'. No discriminators matched the discriminator value '{1}'.";

    public const string EntityInheritanceNotSupported =
        "The entity type '{0}' is part of an inheritance hierarchy without a discriminator, which KetPsi.EntityFrameworkCore does not support.";

    public const string HierarchyNestedNameAmbiguous =
        "Types of the hierarchy of '{0}' each have a complex or owned property '{1}', which KetPsi.EntityFrameworkCore can't tell apart yet. Give them different names.";

    public const string HierarchyNestedNotSupported =
        "The entity type '{0}' is part of a hierarchy mapped table-per-type or table-per-concrete-type whose tables have JSON columns of the same name, which KetPsi.EntityFrameworkCore can't tell apart yet. Give them different names.";

    public const string FromSqlOnHierarchy =
        "Using '{0}' on DbSet of '{1}' is not supported since '{1}' is part of hierarchy and does not contain a discriminator property.";

    public const string HierarchyDeleteNotSupported =
        "ExecuteDelete can't delete rows of '{0}', which is part of a hierarchy mapped {1}: EF Core deletes only the rows of a leaf type of a table-per-concrete-type mapping, whose rows are in one table, and KetPsi.EntityFrameworkCore does the same. Load the entities and remove them, or delete from that table with SQL.";

    public const string HierarchyUpdateNotSupported =
        "ExecuteUpdate can't set properties of '{0}' in more than one table of its hierarchy, mapped {1}: EF Core updates one table in a statement, and KetPsi.EntityFrameworkCore does the same. Set the properties of each table in an ExecuteUpdate of its own, or of a leaf type for table-per-concrete-type.";

    public const string OwnedEntityNotSupported =
        "The entity type '{0}' is owned, or owns other entity types, which KetPsi.EntityFrameworkCore does not support yet.";

    public const string ComplexPropertyNotSupported =
        "The complex property '{0}.{1}' is a collection or stored as JSON, which KetPsi.EntityFrameworkCore does not support yet.";

    public const string SetKeysMismatch = "A projected collection of an entity set needs as many keys of its rows as of the row they match, and at least one.";

    public const string OwnedTypeInSeveralTables =
        "The owned type '{0}' is mapped to a table of its own by several owners ({1}), which KetPsi.EntityFrameworkCore can't tell apart yet; give each owner a type of its own.";

    public const string OwnedNavigationNotSupported =
        "The owned navigation '{0}.{1}' is a collection, stored as JSON or in another table, which KetPsi.EntityFrameworkCore does not support yet.";

    public const string UpdateOfOwnedJson =
        "ExecuteUpdate can't set '{0}', a property of an owned type stored as JSON, which EF Core can't update either; load the entities and save them, or map the type as a complex type.";

    public const string BatchMissingResult =
        "A batched statement returned no result set; the statements of a query batch must each return one.";

    public const string BatchNotExecuted =
        "The query batch hasn't run yet; call Execute or ExecuteAsync on it before reading its results.";

    public const string BatchOtherContext =
        "The query belongs to another DbContext than the query batch; a batch runs the queries of the context it was created from.";

    public const string PageOutOfRange =
        "The page starts after the last row a query can skip to; pageNumber times pageSize must fit in an int.";

    public const string BatchAlreadyExecuted =
        "The query batch has already run; create another batch to run more queries.";

    public const string OwnedProjectedWhenTracking =
        "A tracking query is attempting to project an owned entity without a corresponding owner in its result, but owned entities cannot be tracked without their owner. Either include the owner entity in the result or make the query non-tracking using 'AsNoTracking'.";

    public const string PropertyColumnMissing =
        "The property '{0}.{1}' has no column in table '{2}'.";

    public const string PropertyAmbiguousInHierarchy =
        "The types derived from '{0}' have several properties named '{1}'. Read it through a cast, such as ((Derived)x).{1}, or query the derived type's set.";

    public const string PropertyNotMapped =
        "The entity type '{0}' has no mapped property '{1}'. The property may be ignored in the EF Core model.";

    public const string NavigationNotFound =
        "The entity type '{0}' has no navigation '{1}'.";

    public const string CollectionLoadRequiresCollection =
        "Only a collection navigation is loaded with its own statement; references are joined.";

    public const string CollectionLoadRequiresKeys =
        "A collection is only loaded for at least one parent key.";

    public const string PropertyNotBoolean =
        "The property '{0}.{1}' is used as a boolean predicate, but its type is '{2}'.";

    public const string RowLimitRequiresRows =
        "A row limit only applies to statements that return entity rows.";

    public const string RootEntityMismatch =
        "The query reads '{0}', but the statement is being built for '{1}'.";

    public const string ContainsListNotEnumerable =
        "The list passed to Contains for property '{0}' must be a collection, but it was '{1}'.";

    public const string NotADbContextType =
        "The type '{0}' does not derive from DbContext.";

    public const string QueryFilterAlreadyRegistered =
        "A different translation of the query filter '{1}' on '{0}' is already registered for '{2}'.";

    public const string QueryFilterNotTranslated =
        "The EF Core model declares the query filter '{1}' on '{0}', but KetPsi.EntityFrameworkCore has no build-time " +
        "translation of it for '{2}'. Configure the filter with HasQueryFilter in code KetPsi.EntityFrameworkCore.Generator " +
        "can see, or use IgnoreQueryFilters.";

    public const string QueryFilterValueCountMismatch =
        "The query filter '{1}' on '{0}' reads {2} value(s), but its value reader returned {3}.";

    public const string EntityReaderNotRegistered =
        "No generated reader is registered for the entity type '{0}'. Make sure the project that declares the query " +
        "references KetPsi.EntityFrameworkCore.Generator.";

    public const string AggregateNeedsOneColumn =
        "An aggregate without a selector works on a query projected to one property, such as Select(x => x.Price).Sum().";

    public const string AggregateOfSubquery =
        "An aggregate cannot work on a value computed by a subquery, such as Select(x => x.Posts.Count()).Sum().";

    public const string ProjectionRequiresCollections =
        "A projection with a collection reader selects at least one collection.";

    public const string DistinctWithCollections =
        "Distinct cannot follow a projection that selects a collection, as in EF Core.";

    public const string ProjectionRequiresColumns =
        "A projection reads at least one entity property, computed value or entity.";

    public const string CollectionNavigationInProjection =
        "KetPsi.EntityFrameworkCore cannot project the collection navigation '{1}' of '{0}' yet; include it on a projected entity instead.";

    public const string CollectionQueryNotSupportedHere =
        "KetPsi.EntityFrameworkCore queries a related collection, such as x.Posts.Any(), only in a predicate or an " +
        "ordering of the queried entity.";

    public const string NavigationNotCollection =
        "The navigation '{0}.{1}' is not a collection.";

    public const string OuterNameWithoutCollection =
        "'{0}' reads the row a collection navigation starts from, which only a name inside the collection's condition can.";

    public const string AggregateNeedsColumnOnly =
        "An aggregate works on one column, but the projection selects an entity.";

    public const string NotAProjectedQuery =
        "KetPsi.EntityFrameworkCore can only continue a query projected by an intercepted Select, but the source is of type '{0}'.";

    public const string NotAGroupedQuery =
        "KetPsi.EntityFrameworkCore can only continue a query grouped by an intercepted GroupBy, but the source is of type '{0}'.";

    public const string GroupEnumerationNotSupported =
        "The groups of a GroupBy are read through their key and element readers; a statement for grouped rows needs a Select.";

    public const string GroupRowsAfterGroupOperators =
        "KetPsi.EntityFrameworkCore can only return the groups of a GroupBy directly; after Where or OrderBy on the " +
        "groups, select their keys and aggregates with Select.";

    public const string GroupAggregateThroughNavigation =
        "An aggregate of a group must read a property of the grouped entity itself, not one through a navigation.";

    public const string GroupAggregateNeedsNumericType =
        "Sum and Average of a group need the numeric type of their overload.";

    public const string GroupKeyRequired =
        "A GroupBy needs at least one key path.";

    public const string GroupKeyIndexOutOfRange =
        "The group value reads key part {0}, but the GroupBy has {1} key part(s).";

    public const string GroupValuesRequired =
        "A Select on groups needs at least one value.";

    public const string HavingOperandOutOfRange =
        "The group predicate reads operand '{0}', but there are {1} operand(s).";

    // EF Core's own message, so no-tracking queries with a cycle fail the same way.
    public const string MultipleIncludeFilters =
        "The filters '{0}' and '{1}' have both been configured on the same included navigation. Only one unique filter per navigation is allowed. For more information on including related data, see https://go.microsoft.com/fwlink/?LinkID=746393.";

    public const string IncludeFilterOnReference = "The navigation '{0}.{1}' is a reference; only a collection navigation can be filtered in an include.";

    /// <summary>EF Core's message for navigations that auto-include each other in a cycle.</summary>
    public const string AutoIncludeNavigationCycle =
        "Cycle detected while auto-including navigations: {0}. To fix this issue, either don't configure at least one " +
        "navigation in the cycle as auto included in `OnModelCreating` or call 'IgnoreAutoIncludes' method on the query.";

    public const string IncludeWithCycle =
        "The Include path '{0}->{1}' results in a cycle. Cycles are not allowed in no-tracking queries; either use a " +
        "tracking query or remove the cycle.";

    /// <summary>EF Core's message for a name of a string include path that is no navigation.</summary>
    public const string IncludeStringPathNotFound =
        "Unable to find navigation '{0}' specified in string based include path '{1}'.";

    public const string ThenIncludeRequiresInclude =
        "ThenInclude continues the path of the Include or ThenInclude right before it.";

    public const string KeyReaderRequiresKey =
        "The entity type has no primary key to read.";

    public const string NavigationAccessorNotRegistered =
        "No generated accessor is registered for the navigation '{0}.{1}'. Make sure the project that declares the query " +
        "references KetPsi.EntityFrameworkCore.Generator.";

    // Same messages as LINQ and EF Core, so callers see the same exceptions.
    public const string SequenceContainsNoElements = "Sequence contains no elements";

    public const string SequenceContainsMoreThanOneElement = "Sequence contains more than one element";

    // EF Core's messages for Find, with its parameter names in order.
    public const string FindKeyless =
        "The invoked method cannot be used for the entity type '{0}' because it does not have a primary key. For more information on keyless entity types, see https://go.microsoft.com/fwlink/?linkid=2141943.";

    public const string FindNotCompositeKey =
        "Entity type '{0}' is defined with a single key property, but {1} values were passed to the 'Find' method.";

    public const string FindValueCountMismatch =
        "Entity type '{0}' is defined with a {1}-part composite key, but {2} values were passed to the 'Find' method.";

    public const string FindValueTypeMismatch =
        "The key value at position {0} of the call to 'DbSet<{1}>.Find' was of type '{2}', which does not match the property type of '{3}'.";

    public const string SetOperationShapes =
        "KetPsi runs Union, Concat, Intersect and Except on queries of one entity type, or on projections of one value or of members read straight from columns, so the queries' columns line up. Select the same columns in both.";

    public const string OperatorAfterDefaultIfEmpty =
        "KetPsi runs DefaultIfEmpty() followed only by Reverse and a terminal, such as ToList, First or Count. Apply the other operators before DefaultIfEmpty().";

    public const string VectorMetricNotConstant =
        "EF.Functions.VectorDistance needs the distance metric 'cosine', 'euclidean' or 'dot', as SQL Server takes it as a name rather than a value.";

    public const string CollationNotConstant =
        "EF.Functions.Collate needs a collation name, such as \"Latin1_General_CS_AS\", as SQL Server takes it as a name rather than a value.";

    public const string UpdateOfSeveralTables =
        "ExecuteUpdate can't set properties of more than one table in a statement, as in EF Core: set the properties of each entity, such as p => p.Title and p => p.Blog.Name, in an ExecuteUpdate of its own.";

    public const string UpdateThroughNavigationOfJson =
        "ExecuteUpdate can't set '{0}' of '{1}' through a navigation or a join, as it is stored as JSON: query '{1}' and set it there.";

    public const string WriteThroughNavigationNotSupported =
        "ExecuteUpdate and ExecuteDelete can't write '{0}' through a navigation, a join or a projection, as it is keyless or mapped to several tables: query '{0}' and write it there.";

    public const string UpdateWithoutSetters =
        "An ExecuteUpdate call must set at least one property, as in EF Core.";

    public const string UpdatePagedKeyless =
        "ExecuteUpdate after Skip, Take or another operator that pages '{0}' needs a primary key, which the entity type doesn't have.";

    public const string DeletePagedKeyless =
        "ExecuteDelete after Skip, Take or another operator that pages '{0}' needs a primary key, which the entity type doesn't have.";

    // EF Core's message for a query that uses two contexts.
    public const string MultipleContexts =
        "Cannot use multiple context instances within a single query execution. Ensure the query uses a single context instance.";

    public const string JoinKeysMismatch = "A Join needs the same number of outer and inner key parts, at least one; there are {0} and {1}.";

    public const string GroupJoinWithoutSelectMany =
        "A GroupJoin runs as a join only when SelectMany over its groups follows it, optionally with DefaultIfEmpty() for a left join.";

    public const string ManyToManyLeftSelectMany =
        "SelectMany over the many-to-many navigation '{0}.{1}' with DefaultIfEmpty() is not supported yet; use it without DefaultIfEmpty(), or include the navigation.";

    public const string RightJoinOuter =
        "The outer query of a RightJoin is joined to the inner one, so it can only be a set with Where, the tracking operators and IgnoreQueryFilters; it has '{0}'.";

    public const string CrossJoinWithKeys = "A cross join has no keys; there are {0} outer and {1} inner key parts.";

    public const string LeftJoinInnerNavigation =
        "The inner query of a left join filters through a navigation of '{0}', which KetPsi.EntityFrameworkCore does not support yet. Filter on the inner entity's own properties.";

    public const string JsonElementNotSupported =
        "'{0}' is read by index, which KetPsi.EntityFrameworkCore supports for collections stored as JSON and primitive collections, read directly in a condition, an ordering or a projection.";

    public const string EntityEqualityNotSupported =
        "'{0}' is compared as a whole, but it is a navigation to an entity, which EF Core compares by key and KetPsi.EntityFrameworkCore does not support yet. Compare the keys instead.";

    public const string LeftJoinKeyless =
        "The entity type '{0}' has no key, so a left join can't tell whether it is missing.";

    // EF Core's messages for raw SQL.
    public const string NonComposableSql =
        "'FromSql' or 'SqlQuery' was called with non-composable SQL and with a query composing over it. Consider calling 'AsEnumerable' after the method to perform the composition on the client side.";

    public const string SqlQueryColumnsMismatch = "SqlQuery needs one CLR type per result column; there are {0} columns and {1} types.";

    public const string FromSqlMissingColumn = "The required column '{0}' was not present in the results of a 'FromSql' operation.";

    public const string LastWithoutOrdering =
        "Queries performing '{0}' operation must have a deterministic sort order. Rewrite the query to apply an 'OrderBy' operation on the sequence before calling '{0}'.";

    // EF Core's async terminals throw their own messages, which end with a period.
    public const string SequenceContainsNoElementsAsync = "Sequence contains no elements.";

    public const string SequenceContainsMoreThanOneElementAsync = "Sequence contains more than one element.";

    // What Nullable<T>.Value throws without a value, as EF Core's materializers do, and EF Core 10 and later for Min,
    // Max or Average of no rows into a non-nullable type. Read from the runtime, since .NET 11 words it differently.
    public static readonly string NullableObjectMustHaveAValue = ReadNullableValueMessage(null);

    public const string CapturedValueNotSupported =
        "The predicate value '{1}' ({0}) cannot be read. The generated interceptor does not match the expression tree " +
        "the compiler built; please report this with the query.";

    public const string DialectAlreadyRegistered =
        "The EF Core provider '{0}' already has the SQL dialect '{1}' registered; '{2}' cannot replace it.";

    public const string DialectNotRegistered =
        "No KetPsi.EntityFrameworkCore SQL dialect is registered for the EF Core provider '{0}'. " +
        "Reference the dialect package for your database, such as KetPsi.EntityFrameworkCore.SqlServer.";

    private static string ReadNullableValueMessage(int? none)
    {
        try
        {
            return none!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
    }
}
