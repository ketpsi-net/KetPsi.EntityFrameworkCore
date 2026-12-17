extern alias Intercepted;
extern alias Stock;

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential.Tests;

/// <summary>
/// Runs every query shape through stock EF Core and through KetPsi.EntityFrameworkCore against the same database,
/// and requires identical results: the same rows in the same order, the same scalars, the same exceptions.
/// </summary>
public sealed class DifferentialTests(SqlServerFixture fixture)
{
    private static readonly Type StockQueries = typeof(Stock::KetPsi.EntityFrameworkCore.Differential.Queries);
    private static readonly Type InterceptedQueries = typeof(Intercepted::KetPsi.EntityFrameworkCore.Differential.Queries);

    public static TheoryData<string, object?[]> Cases()
    {
        var cases = new TheoryData<string, object?[]>
        {
            { "RatingEquals", [5] },
            { "RatingNotEquals", [5] },
            { "RatingBelow", [3] },
            { "RatingAtMost", [3] },
            { "RatingAbove", [3] },
            { "RatingAtLeast", [4] },
            { "RatingAboveConstant", [] },
            { "ConstantOnLeft", [] },
            { "NotRatingBelow", [4] },
            { "NameEquals", ["alpha"] },
            { "NameEquals", [null] },
            { "NameNotEquals", ["alpha"] },
            { "NameNotEquals", [null] },
            { "NameEqualsMethod", ["gamma"] },
            { "CreatedAfter", [new DateTime(2024, 1, 3, 8, 0, 0).AddTicks(1234566)] },
            { "CreatedAfter", [new DateTime(2024, 1, 3, 8, 0, 0).AddTicks(1234567)] },
            { "PriceAtLeast", [10.50m] },
            { "ByExternalId", [SeedData.ExternalId(3)] },
            { "ViewsEquals", [40] },
            { "ViewsEquals", [null] },
            { "ViewsNotEquals", [40] },
            { "ViewsNotEquals", [null] },
            { "ViewsAbove", [40] },
            { "ViewsAbove", [null] },
            { "NotViewsAbove", [40] },
            { "NotViewsAbove", [null] },
            { "NotViewsEquals", [40] },
            { "NotViewsEquals", [null] },
            { "Active", [] },
            { "Inactive", [] },
            { "ActiveEquals", [false] },
            { "ViewsNull", [] },
            { "ViewsNotNull", [] },
            { "ViewsHasValue", [] },
            { "ViewsHasNoValue", [] },
            { "AndOr", [4] },
            { "NotAnd", [50] },
            { "NotOr", [3] },
            { "StatusIs", [Status.Archived] },
            { "NotDraft", [] },
            { "IdsIn", [new List<int> { 1, 3, 9, 10 }] },
            { "IdsIn", [new List<int>()] },
            { "IdsNotIn", [new[] { 2, 4 }] },
            { "IdsNotIn", [Array.Empty<int>()] },
            { "ViewsIn", [new List<int?> { 40, 120 }] },
            { "ViewsIn", [new List<int?> { 40, null }] },
            { "ViewsNotIn", [new List<int?> { 40, 120 }] },
            { "ViewsNotIn", [new List<int?> { 40, null }] },
            { "NamesIn", [new[] { "alpha", "eta" }] },
            { "StatusesIn", [new List<Status> { Status.Draft, Status.Archived }] },
            { "StaticField", [] },
            { "StaticArray", [] },
            { "PropertyChain", [4] },
            { "WhereIfName", ["Beta"] },
            { "WhereIfName", [null] },
            { "SeveralWheres", [4] },
            { "Composed", [4, true] },
            { "Composed", [null, false] },
            { "Composed", [null, true] },
            { "OrderByName", [] },
            { "OrderByRatingDescending", [] },
            { "OrderByNullableViews", [] },
            { "OrderByStatusThenNameDescending", [] },
            { "SecondOrderByReplaces", [] },
            { "Page", [2, 3] },
            { "Page", [0, 1] },
            { "Page", [20, 5] },
            { "SkipOnly", [5] },
            { "TakeOnly", [3] },
            { "TakeThenWhere", [] },
            { "TakeThenTake", [] },
            { "SkipThenSkip", [] },
            { "TakeThenOrderBy", [] },
            { "TakeThenSkip", [] },
            { "AllAsArray", [] },
            { "First", [] },
            { "FirstWhere", [4] },
            { "FirstNone", [] },
            { "FirstOrDefaultNone", [] },
            { "Single", [3] },
            { "SingleTooMany", [] },
            { "SingleNone", [] },
            { "SingleOrDefaultNone", [] },
            { "SingleOrDefaultTooMany", [] },
            { "Count", [] },
            { "CountWhere", [4] },
            { "LongCount", [] },
            { "CountAfterTake", [] },
            { "Any", [] },
            { "AnyWhere", [5] },
            { "AnyWhere", [4] },
            { "AnyAfterSkip", [3] },
            { "AnyAfterSkip", [30] },
            { "ToListAsync", [] },
            { "ToArrayAsync", [] },
            { "FirstAsync", [5] },
            { "FirstOrDefaultAsyncNone", [] },
            { "FirstAsyncNone", [] },
            { "SingleAsyncNone", [] },
            { "SingleAsync", [8] },
            { "SingleOrDefaultAsyncTooMany", [] },
            { "CountAsync", [3] },
            { "LongCountAsync", [] },
            { "AnyAsync", [4] },
            { "IgnoringFilters", [] },
            { "DeletedIgnoringFilters", [] },
            { "CountIgnoringFilters", [] },
            { "Tracked", [4] },
            { "AsTrackingAfterAsNoTracking", [] },
            { "AsTrackingWithBehavior", [QueryTrackingBehavior.TrackAll] },
            { "AsTrackingWithBehavior", [QueryTrackingBehavior.NoTracking] },
            { "AsTrackingWithBehavior", [QueryTrackingBehavior.NoTrackingWithIdentityResolution] },
            { "IdentityResolution", [] },
            { "ContextDefaultNoTracking", [] },
            { "TrackedFirst", [] },
            { "TrackedToListAsync", [] },
            { "TrackedSingleOrDefaultAsync", [5] },
            { "TrackedSingleOrDefaultAsync", [10] },
            { "RequeryKeepsTrackedValues", [] },
            { "LoadModifySave", [2] },
            { "LoadModifyShadowSaveAsync", [7] },
            { "LoadDeleteSave", [] },
            { "IncludePosts", [] },
            { "IncludePostsNoTracking", [] },
            { "IncludePostsIdentityResolution", [] },
            { "IncludeAuthor", [] },
            { "IncludeAuthorNoTracking", [] },
            { "IncludeAuthorIdentityResolution", [] },
            { "IncludeRequiredBlog", [] },
            { "IncludeRequiredBlogNoTracking", [] },
            { "IncludePostsThenComments", [] },
            { "IncludePostsThenCommentsNoTracking", [] },
            { "IncludeBlogThenPosts", [] },
            { "IncludeBlogThenPostsNoTracking", [] },
            { "IncludeBlogThenPostsIdentityResolution", [] },
            { "IncludeAuthorBlogsThenPosts", [] },
            { "IncludePostsPaged", [1, 3] },
            { "IncludePostsPaged", [0, 2] },
            { "IncludePostsUnordered", [] },
            { "IncludeFirst", [] },
            { "IncludeSingleAsync", [1] },
            { "IncludeSingleAsync", [2] },
            { "IncludeWhereToListAsync", [4] },
            { "IncludeIgnoringFilters", [] },
            { "IncludeCount", [] },
            { "IncludeEnumerated", [] },
            { "IncludeAfterTrackingBlog", [] },
            { "LoadGraphModifySave", [] },
            { "SelectAnonymous", [] },
            { "SelectRecord", [] },
            { "SelectInitializer", [] },
            { "SelectName", [] },
            { "SelectViews", [] },
            { "SelectTuple", [] },
            { "SelectNested", [] },
            { "SelectAuthorName", [] },
            { "SelectAuthorIdNullable", [] },
            { "SelectAuthorIdMissing", [] },
            { "SelectPostBlogName", [] },
            { "SelectTwoLevels", [] },
            { "SelectIgnoringFilters", [] },
            { "SelectPaged", [] },
            { "SelectTakeAfterSelect", [] },
            { "SelectFirst", [] },
            { "SelectFirstOrDefaultNone", [] },
            { "SelectSingleTooMany", [] },
            { "SelectSingleAsync", [3] },
            { "SelectToArrayAsync", [] },
            { "SelectCount", [] },
            { "SelectLongCountAsync", [] },
            { "SelectAny", [4] },
            { "SelectAny", [5] },
            { "SelectEnumerated", [] },
            { "SelectEntityAndColumn", [] },
            { "SelectEntityAndColumnNoTracking", [] },
            { "SelectAuthors", [] },
            { "SelectAuthorsNoTracking", [] },
            { "SelectAuthorsIdentityResolution", [] },
            { "SelectBlogAndAuthor", [] },
            { "SelectBlogAndAuthorNoTracking", [] },
            { "SelectBlogAndAuthorIdentityResolution", [] },
            { "SelectPostAndBlog", [] },
            { "SelectAuthorTwiceNoTracking", [] },
            { "SelectEntityWithInclude", [] },
            { "SelectNavigationWithInclude", [] },
            { "SelectEntityPaged", [] },
            { "SelectEntityFirst", [] },
            { "SelectComputed", ["!"] },
            { "SelectComputedCaptured", [10] },
            { "SelectComputedThroughMissingNavigation", [] },
            { "DistinctBlogs", [] },
            { "DistinctRatings", [] },
            { "DistinctAuthorNames", [] },
            { "DistinctCount", [] },
            { "DistinctAuthorsNoTracking", [] },
            { "DistinctAfterTake", [] },
            { "SumRating", [] },
            { "SumViews", [] },
            { "SumPrice", [] },
            { "AverageRating", [] },
            { "AverageViews", [] },
            { "AveragePrice", [] },
            { "MinName", [] },
            { "MaxCreatedAt", [] },
            { "MaxStatus", [] },
            { "MinViews", [] },
            { "MaxAuthorName", [] },
            { "MaxPostBlogRating", [] },
            { "SumNone", [] },
            { "MaxNone", [] },
            { "MaxNoneNullable", [] },
            { "AverageNone", [] },
            { "SelectSum", [] },
            { "SelectMaxAsync", [] },
            { "DistinctSum", [] },
            { "TakeThenSum", [] },
            { "SumAsync", [4] },
            { "MinAsyncNone", [] },
            { "GroupKeyAndCount", [] },
            { "GroupKeyOnly", [] },
            { "GroupAggregates", [] },
            { "GroupNullableKey", [] },
            { "GroupCompositeKey", [] },
            { "GroupCompositeKeyWhole", [] },
            { "GroupKeyThroughOptionalNavigation", [] },
            { "GroupKeyThroughRequiredNavigation", [] },
            { "GroupCountWithPredicate", [4] },
            { "GroupDistinctCount", [] },
            { "GroupComputed", ["!"] },
            { "GroupHaving", [2] },
            { "GroupHaving", [3] },
            { "GroupHavingOnKey", [] },
            { "GroupWhereAfterSelect", [2] },
            { "GroupOrderByKey", [] },
            { "GroupOrderByAggregate", [] },
            { "GroupOrderAfterSelect", [] },
            { "GroupPaged", [1, 2] },
            { "GroupPaged", [0, 10] },
            { "GroupFirst", [] },
            { "GroupCount", [] },
            { "GroupLongCountAsync", [] },
            { "GroupAny", [2] },
            { "GroupAny", [5] },
            { "GroupCountAfterSelect", [] },
            { "GroupDistinctAfterSelect", [] },
            { "GroupMaxOfCounts", [] },
            { "GroupWhereBefore", [] },
            { "GroupTakeBefore", [] },
            { "GroupIgnoringFilters", [] },
            { "GroupElementSelector", [] },
            { "GroupResultSelector", [] },
            { "GroupElementAndResultSelector", [] },
            { "GroupRecord", [] },
            { "GroupEmpty", [] },
            { "GroupToListAsync", [] },
            { "Groups", [] },
            { "GroupsNoTracking", [] },
            { "GroupsIdentityResolution", [] },
            { "GroupsNullableKey", [] },
            { "GroupsNullableReferenceKey", [] },
            { "GroupsNullableKeyElement", [] },
            { "GroupsElementSelector", [] },
            { "GroupsAsync", [] },
            { "GroupsCompositeKey", [] },
            { "GroupsAfterOrderBy", [] },
            { "GroupsWithInclude", [] },
            { "GroupsEnumerated", [] },

            // Last.
            { "LastByName", [] },
            { "LastOrDefaultBelow", [4] },
            { "LastOrDefaultBelow", [0] },
            { "LastOfPage", [] },
            { "LastAsyncAfterSkip", [] },
            { "LastProjected", [] },
            { "LastOrDefaultAsyncNone", [] },
            { "LastWithoutOrdering", [] },
            { "LastAfterDistinct", [] },

            // Reference navigations in predicates and orderings.
            { "PostsOfBlogNamed", ["alpha"] },
            { "PostsOfBlogNamed", ["theta"] },
            { "PostsOrderedByBlog", [3] },
            { "BlogsByAuthor", ["Ann"] },
            { "BlogsByAuthor", [null] },
            { "BlogsNotByAuthor", ["Ann"] },
            { "BlogsNotByAuthor", [null] },
            { "BlogsWithoutAuthor", [] },
            { "BlogsWithAuthor", [] },
            { "PostsWithBlog", [] },
            { "PostsOfBlogId", [1] },
            { "PostsOfBlogId", [9] },
            { "CountPostsOfActiveBlogs", [] },
            { "AnyCommentOnRatedBlog", [5] },
            { "AnyCommentOnRatedBlog", [6] },
            { "BlogsOrderedByAuthor", [] },
            { "PostsOfBlogNamedWithInclude", ["alpha"] },

            // Find.
            { "FindBlog", [1] },
            { "FindBlog", [9] },
            { "FindBlog", [999] },
            { "FindPostAsync", [101] },
            { "FindPostAsync", [104] },
            { "FindTrackedTwice", [3] },
            { "FindNull", [] },
            { "FindWrongType", [] },
            { "FindTwoValues", [] },

            // ExecuteDelete.
            { "DeleteCommentsOfPost", [101] },
            { "DeleteCommentsOfPost", [104] },
            { "DeleteCommentsThroughNavigation", ["alpha"] },
            { "DeleteCommentsThroughNavigation", ["theta"] },
            { "DeleteCommentsPaged", [] },
            { "DeleteFilteredPosts", [] },
            { "DeleteBlogsWithPosts", [] },
            { "DeleteTrackedComment", [] },

            // Join.
            { "JoinColumns", [] },
            { "JoinEntities", [] },
            { "JoinInnerFiltered", [4] },
            { "JoinThroughThePair", [3] },
            { "JoinTwice", [] },
            { "JoinCompositeKey", [] },
            { "JoinNullableKey", [] },
            { "JoinOuterKeyThroughNavigation", [] },
            { "JoinAfterPaging", [] },
            { "JoinPagedAfter", ["!"] },
            { "JoinCount", [] },
            { "JoinFirstAsync", [] },
            { "JoinIgnoringInnerFilters", [] },
            { "SelectEntitiesThenWhere", [2] },
            { "SelectColumnThenWhere", [3] },
            { "JoinCountThroughThePair", [4] },
            { "JoinCountThroughThePair", [9] },
            { "JoinAnyAsync", ["alpha"] },
            { "JoinAnyAsync", ["nobody"] },
            { "JoinFirstOrDefault", [3] },
            { "JoinFirstOrDefault", [10] },
            { "JoinFirstWithoutMatch", [] },
            { "SelectColumnSingle", [3] },
            { "SelectColumnSingleOfMany", [] },
            { "SelectColumnLongCount", [40] },
            { "SelectEntitiesLastAsync", [5] },
            { "SqlQueryRecordFirstOrDefault", [] },

            // FromSql.
            { "FromSqlUnderFilters", [4] },
            { "FromSqlReorderedColumns", [] },
            { "FromSqlTracked", [] },
            { "FromSqlMissingColumn", [] },
            { "FromSqlRunsAsWritten", [1] },
            { "FromSqlStoredProcedure", [] },
            { "FromSqlAsWrittenMissingColumn", [] },
            { "FromSqlAsWrittenTracked", [] },
            { "FromSqlComposed", [3] },
            { "FromSqlIgnoringFilters", [5] },
            { "FromSqlRawArguments", ["Beta", 100] },
            { "FromSqlDbParameter", [5, 20] },
            { "FromSqlInterpolatedWithComment", [3] },
            { "FromSqlNonComposable", [] },
            { "FromSqlInclude", [5] },
            { "FromSqlSelect", [] },
            { "FromSqlCount", [4] },
            { "FromSqlFirstAsync", [] },
            { "FromSqlGroupBy", [] },
            { "FromSqlJoinInner", [4] },
            { "FromSqlExecuteDelete", [101] },

            // Database.SqlQuery.
            { "SqlQueryFirstColumn", [] },
            { "SqlQueryDefaultTypeMapping", [] },
            { "SqlQueryDefaultTypeMappingComposed", [] },
            { "SqlQueryComposed", [3] },
            { "SqlQueryWithoutValue", [] },
            { "SqlQueryNullable", [] },
            { "SqlQueryNullableCount", [40] },
            { "SqlQueryNullIntoInt", [] },
            { "SqlQueryRawAsync", [2] },
            { "SqlQueryFirstAsync", [] },
            { "SqlQueryEnumDistinct", [] },
            { "SqlQueryNonComposable", [] },
            { "SqlQueryRecord", [] },
            { "SqlQueryRecordComposed", [2] },
            { "SqlQueryClass", [4] },
            { "SqlQueryMissingColumn", [] },
            { "SqlQueryNullIntoProperty", [] },
            { "TicketsAll", [] },
            { "TicketsTracked", [] },
            { "TicketsIgnoringFilters", [] },
            { "TicketById", [2] },
            { "TicketById", [5] },
            { "TicketsAfterId", [3] },
            { "TicketsByPriority", [Priority.High] },
            { "TicketsNotHigh", [] },
            { "TicketsPriorityAbove", [Priority.Low] },
            { "TicketsEscalated", [Priority.High] },
            { "TicketsEscalated", [null] },
            { "TicketsOpen", [] },
            { "TicketsClosedOrHigh", [] },
            { "TicketsOpenIs", [true] },
            { "TicketsOpenIs", [false] },
            { "TicketsPointsAbove", [9] },
            { "TicketsWithoutPoints", [] },
            { "TicketsByCode", ["abc"] },
            { "TicketsByCode", ["ABC"] },
            { "TicketsByIds", [1, 6] },
            { "TicketsByPriorities", [] },
            { "TicketsOrderedByPriority", [] },
            { "TicketsOrderedByPoints", [] },
            { "TicketFirstById", [] },
            { "FindTicket", [2] },
            { "FindTicket", [5] },
            { "FindTicketTwice", [3] },
            { "TicketsWithNotes", [] },
            { "TicketsWithNotesTracked", [] },
            { "NotesWithTicket", [] },
            { "NotesOfOpenTickets", [] },
            { "NotesOfTicket", [1] },
            { "SelectTicketIds", [] },
            { "SelectTicketValues", [] },
            { "SelectNotePriorities", [] },
            { "DistinctPriorities", [] },
            { "GroupTicketsByPriority", [] },
            { "GroupNotesByTicket", [] },
            { "GroupTicketsHavingHigh", [] },
            { "MaxPoints", [] },
            { "MinPriority", [] },
            { "MaxTicketIdAsync", [] },
            { "CountOpen", [] },
            { "AnyEscalatedLow", [] },
            { "JoinNotesTickets", [] },
            { "TicketsFromSql", [7] },
            { "NotesFromSqlAsWritten", [] },
            { "DeleteNotesOfTicket", [1] },
            { "DeleteNotesOfHighTickets", [] },
            { "LoadModifySaveTicket", [3] },
            { "GadgetsPriceAboveCost", [] },
            { "GadgetsNotPriceAboveCost", [] },
            { "GadgetsQuantityEqualsDiscount", [] },
            { "GadgetsQuantityNotDiscount", [] },
            { "GadgetsCodeEqualsNote", [] },
            { "GadgetsCodeNotNote", [] },
            { "GadgetsNameEqualsCode", [] },
            { "GadgetsShippedAfterCreated", [] },
            { "GadgetsMixedWidths", [] },
            { "GadgetsCodeIsCategoryPrefix", [] },
            { "GadgetsFeaturedIsActive", [] },
            { "GadgetsTotalAbove", [100m] },
            { "GadgetsQuantityMinusAbove", [5] },
            { "GadgetsIntegerOperators", [] },
            { "GadgetsDecimalThird", [] },
            { "GadgetsNegatedQuantity", [] },
            { "GadgetsDiscountPlusOneIs", [3] },
            { "GadgetsDiscountPlusOneIs", [null] },
            { "GadgetsDiscountPlusOneIsNot", [3] },
            { "GadgetsDiscountPlusOneIsNot", [null] },
            { "GadgetsMarginAbove", [] },
            { "GadgetsNotMarginAbove", [] },
            { "GadgetsSquaredAboveViews", [] },
            { "GadgetsDividedByDiscount", [] },
            { "GadgetsCasts", [] },
            { "GadgetsNamePlusCode", ["DuneDU"] },
            { "GadgetsNamePlusCode", ["Emma"] },
            { "GadgetsNamePlusQuantity", [] },
            { "GadgetsCodePlusNoteIsNull", [] },
            { "GadgetsQuantityIsComputed", [5] },
            { "GadgetsCreatedAfterNextDay", [SeedData.GadgetDay(2)] },
            { "GadgetsQuantityInArray", [] },
            { "GadgetsBeforeNow", [] },
            { "GadgetsWhenFlag", [true] },
            { "GadgetsWhenFlag", [false] },
            { "GadgetsAlways", [] },
            { "GadgetsActivePriceAbove", [] },
            { "GadgetsDiscountOrZero", [] },
            { "GadgetsCodeOrName", ["Emma"] },
            { "GadgetsCodeOrNoteOrX", [] },
            { "GadgetsFeaturedOrFalse", [] },
            { "GadgetsNotFeaturedOrFalse", [] },
            { "GadgetsDiscountOrDefault", [] },
            { "GadgetsTernaryCondition", [] },
            { "GadgetsConditionIsActive", [] },
            { "GadgetsActiveIsNoDiscount", [] },
            { "GadgetsActiveXor", [] },
            { "GadgetsNonShortCircuit", [] },
            { "GadgetsNestedTernary", [] },
            { "GadgetsCategoryNameLength", [] },
            { "GadgetsNameContains", ["o"] },
            { "GadgetsNameContains", ["O"] },
            { "GadgetsNameContains", [""] },
            { "GadgetsNoteContains", ["%"] },
            { "GadgetsNoteContains", ["_"] },
            { "GadgetsNoteContains", ["["] },
            { "GadgetsNoteNotContains", [] },
            { "GadgetsNameContainsCode", [] },
            { "GadgetsNoteNotContainsCode", [] },
            { "GadgetsNameStartsWith", ["D"] },
            { "GadgetsNameStartsWith", ["%"] },
            { "GadgetsNoteNotStartsWith", ["D"] },
            { "GadgetsNameEndsWith", ["e"] },
            { "GadgetsNameEndsWith", ["o"] },
            { "GadgetsNameStartsOrEndsWithCode", [] },
            { "GadgetsCaseFunctions", ["DUNE"] },
            { "GadgetsCaseFunctions", ["doom"] },
            { "GadgetsTrimmed", [] },
            { "GadgetsNameLengthAbove", [4] },
            { "GadgetsShortTexts", [] },
            { "GadgetsNoteNullOrEmpty", [] },
            { "GadgetsNoteNotNullOrEmpty", [] },
            { "GadgetsNoteNullOrWhiteSpace", [] },
            { "GadgetsSubstrings", [] },
            { "GadgetsReplaced", [] },
            { "GadgetsIndexOf", ["o", 1] },
            { "GadgetsIndexOf", ["", 0] },
            { "GadgetsComparedNames", ["E"] },
            { "GadgetsNameIs", ["DOOM"] },
            { "GadgetsNumbersAsText", [] },
            { "GadgetsNameEqualsItsUpper", [] },
            { "GadgetsConcatenated", [] },
            { "GadgetsLike", ["D%"] },
            { "GadgetsLike", ["_o%"] },
            { "GadgetsLikeEscaped", [] },
            { "GadgetsNotLike", [] },
            { "GadgetsLikeCode", [] },
            { "GadgetsOfCategoryStartingWith", ["G"] },
            { "GadgetCategoriesAll", [] },
            { "GadgetsOrderedByNameLength", [] },
            { "GadgetsOrderedByTotal", [] },
            { "GadgetsOrderedByCodeOrName", [] },
            { "GadgetsOrderedByActive", [] },
            { "GadgetsOrderedByLowerName", [] },
            { "GadgetsOrderedByDiscount", [] },
            { "GadgetsOrderedByCategoryAndName", [] },
            { "GadgetsOrderedByVariable", [3] },
            { "GadgetsPagedByTotal", [] },
            { "CountGadgetsTotalAbove", [50m] },
            { "AnyGadgetBelowCostAsync", [] },
            { "FirstGadgetStartingWith", ["Z"] },
            { "SumQuantityOfShortNames", [] },
            { "GadgetsAfterSelect", [] },
            { "GadgetsJoinedWithCategories", [] },
            { "GroupGadgetsWithShortNames", [] },
            { "DeleteGadgetsComputed", [] },
            { "GadgetsTrackedByUpperName", ["DUNE"] },
            { "BlogsWithPosts", [] },
            { "BlogsWithoutPosts", [] },
            { "BlogsWithPostTitled", ["p101"] },
            { "BlogsWithPostTitled", ["p104"] },
            { "BlogsWithAllPostsAbove", [101] },
            { "BlogsWithAllPostsAbove", [0] },
            { "BlogsWithFilteredPosts", [] },
            { "BlogsWithCommentedPosts", [] },
            { "BlogsWithPostsAboveRating", [] },
            { "BlogsWithPostsIsActive", [] },
            { "BlogsWithPostsIf", [true] },
            { "BlogsWithPostsIf", [false] },
            { "PostsWithSiblings", [] },
            { "PostsOfAuthorsWithOtherBlogs", [] },
            { "AuthorsWithBlogs", [] },
            { "AuthorsWithActiveBlogsOnly", [] },
            { "AuthorsWithBlogsWithPosts", [] },
            { "BlogsWithPostCount", [0] },
            { "BlogsWithPostCount", [3] },
            { "BlogsWithMorePostsThan", [1] },
            { "BlogsWithCommentedPostCount", [] },
            { "BlogsWithLongPostCount", [] },
            { "BlogsWithFilteredPostCount", [] },
            { "BlogsWithPostCountAboveRating", [] },
            { "TicketsWithNoteCount", [0] },
            { "TicketsWithNoteCount", [2] },
            { "AuthorsOrderedByBlogCount", [] },
            { "BlogsOrderedByPostCount", [] },
            { "BlogsPagedByPostCount", [] },
            { "CountBlogsWithPosts", [] },
            { "AnyBlogWithPostCountAsync", [2] },
            { "AnyBlogWithPostCountAsync", [3] },
            { "BlogsWithPostsTracked", [] },
            { "BlogsJoinedWithAuthorsOfManyBlogs", [] },
            { "DeletePostsWithoutComments", [] },
            { "CategoriesWithQuantityAbove", [10] },
            { "CategoriesWithQuantityAbove", [-1] },
            { "CategoriesWithDiscountSum", [2] },
            { "CategoriesWithDiscountSum", [0] },
            { "CategoriesWithAveragePriceAbove", [9m] },
            { "CategoriesWithAverageQuantityAbove", [2.5] },
            { "CategoriesWithMaxRating", [5.0] },
            { "CategoriesWithMaxQuantityNot", [12] },
            { "CategoriesWithMinCostBelow", [6m] },
            { "CategoriesWithSelectedMaxViews", [1000L] },
            { "CategoriesWithViewSumAbove", [5_000_000_000L] },
            { "CategoriesWithTotalAbove", [100m] },
            { "CategoriesWithActiveStock", [5] },
            { "CategoriesWithActiveStock", [0] },
            { "CategoriesWithLongNamedGadgets", [] },
            { "CategoriesOrderedByAverageRating", [] },
            { "BlogsWithMaxPostIdAbove", [] },
            { "BlogsWithAveragePostIdAbove", [200.0] },
            { "PostsTagged", ["news"] },
            { "PostsTagged", ["secret"] },
            { "PostsTagged", ["old"] },
            { "PostsWithTagCount", [0] },
            { "PostsWithTagCount", [2] },
            { "TagsOnPosts", [1] },
            { "TagsOnPosts", [0] },
            { "BlogsWithTaggedPosts", [] },
            { "BlogPostCounts", [] },
            { "BlogPostTests", [] },
            { "BlogMaxPostId", [] },
            { "BlogNullableAggregates", [] },
            { "CategoryAggregates", [] },
            { "BlogComputedFromCounts", [3] },
            { "PostSiblingCounts", [] },
            { "BlogCountsPaged", [] },
            { "DistinctPostCounts", [] },
            { "FirstBlogWithCount", [] },
            { "CountBlogsProjectedWithCounts", [] },
            { "BlogsWithCounts", [] },
            { "PostTagCounts", [] },
            { "TicketNoteCounts", [] },
            { "BlogsWithPostLists", [] },
            { "BlogPostTitles", [] },
            { "BlogPostIdArrays", [] },
            { "BlogPostIdSequences", [] },
            { "BlogPostSummaries", [] },
            { "AuthorsWithBlogSets", [] },
            { "BlogsAndPostsTracked", [] },
            { "BlogsAndPostsIdentityResolved", [] },
            { "BlogPostsWithCaptures", [101, 1000] },
            { "BlogPostsWithCaptures", [0, 0] },
            { "BlogPostsPaged", [] },
            { "FirstBlogWithTitles", [] },
            { "BlogTitlesAsync", [] },
            { "PostSiblingIds", [] },
            { "TicketNoteTexts", [] },
            { "CountBlogsProjectedWithPosts", [] },
            { "BlogCommentedPostIds", [] },
            { "CategoryGadgetNames", [] },
            { "UpdateGadgetNames", [] },
            { "UpdateGadgetNotes", ["set"] },
            { "UpdateGadgetNotes", [null] },
            { "UpdateGadgetsComputed", [] },
            { "UpdateGadgetsWithCaptures", [3] },
            { "UpdateGadgetsCoalesceAndConditional", [] },
            { "UpdateGadgetsStringMethods", [] },
            { "UpdateGadgetsDates", [3] },
            { "UpdateGadgetsMath", [] },
            { "UpdateGadgetsOfCategory", [] },
            { "UpdateGadgetsPaged", [] },
            { "UpdateGadgetsTopByPrice", [] },
            { "UpdateGadgetShades", [] },
            { "UpdateGadgetsNoRows", [] },
            { "UpdateGadgetsSameColumnTwice", [] },
            { "UpdateGadgetsAsync", [] },
            { "UpdateTrackedGadget", [] },
            { "UpdateTicketsConverted", [] },
            { "UpdateGadgetsThroughProjection", [] },
            { "UpdateCategoriesThroughProjection", ["!"] },
            { "UpdateCategoriesFromGadgets", [] },
            { "UpdateGadgetsThroughJoin", [] },
            { "UpdateCategoriesThroughJoin", [] },
            { "UpdateGadgetsThroughJoinAsync", [] },
            { "DeleteCategoriesThroughProjection", [] },
            { "DeleteCategoriesThroughProjectionAsync", [] },
            { "GadgetNamesOfView", [2] },
            { "GadgetNamesOfViewProjected", [] },
            { "ExpensiveGadgetsOfSql", [] },
            { "ExpensiveGadgetCount", [15m] },
            { "ActiveGadgetsOfFunction", [] },
            { "GadgetsOfFunction", [2, ""] },
            { "GadgetsOfFunction", [0, "D"] },
            { "GadgetsOfFunctionTracked", [] },
            { "GadgetsOfFunctionProjected", [1] },
            { "GadgetsOfFunctionCount", [0] },
            { "GadgetsOfFunctionInVariable", [] },
            { "GadgetStatsOfKeylessView", [] },
            { "GadgetsJoinedToSql", [] },
            { "AccessoriesFiltered", [] },
            { "AccessoriesFilteredCount", [] },
            { "AccessoriesWithGadgets", [] },
            { "GadgetsJoinedToAccessories", [] },
            { "AccessoryNamesWhere", ["s"] },
            { "AccessoriesDeleted", [] },
            { "GadgetsByDateParts", [] },
            { "GadgetDateTimesFromParts", [3] },
            { "GadgetTimesFromParts", [] },
            { "GadgetOffsetsFromParts", [] },
            { "GadgetDataLengths", [] },
            { "GadgetDateAndNumberTests", [] },
            { "GadgetsNotNumeric", [] },
            { "GadgetsCollated", ["doom"] },
            { "GadgetsCollated", ["DOOM"] },
            { "GadgetsCollatedOrder", [] },
            { "GadgetsRandom", [] },
            { "GadgetsAtTimeZone", [] },
            { "GroupFirstGadgets", [] },
            { "GroupFirstGadgetsNoTracking", [] },
            { "GroupFirstNames", [] },
            { "GroupGadgetLists", [] },
            { "GroupNameArrays", [] },
            { "GroupFilteredIds", [2] },
            { "GroupNullableKeyIds", [] },
            { "GroupFirstEmptyAfterWhere", [] },
            { "GadgetComputedAggregates", [3] },
            { "GadgetComputedAggregateHaving", [] },
            { "PostBlogRatings", [] },
            { "PostBlogNames", [] },
            { "CommentPostBlogRatings", [] },
            { "GroupsOfComputedKey", [] },
            { "GroupsOfComputedCompositeKey", [] },
            { "GroupsOfCollectionKey", [] },
            { "GroupsOfConstantKey", [] },
            { "GroupByAfterSelect", [] },
            { "GroupByAfterSelectThroughNavigation", [] },
            { "GroupByAfterSelectOfOneColumn", [] },
            { "GroupsAfterSelect", [] },
            { "GroupByAfterSelectWithResult", [] },
            { "GadgetsByConstant", [] },
            { "GadgetsByConstantNoRows", [] },
            { "GadgetsByConstantAndCategory", ["all"] },
            { "CustomersByLabelCount", [] },
            { "BlogsByPostCount", [] },
            { "BlogsByPostCountHaving", [] },
            { "BlogsByAuthorAndPostCount", [] },
            { "GadgetsByCreatedYear", [] },
            { "GadgetsByYearAndMonth", [] },
            { "GadgetsByExpensive", [] },
            { "GadgetsByQuantityBucket", [] },
            { "GadgetsByFirstLetter", [] },
            { "GadgetsByShippedYear", [] },
            { "GadgetsByNullableShippedYear", [] },
            { "GadgetsByScaledQuantity", [3] },
            { "YearsWithManyGadgets", [] },
            { "GadgetMonthsPaged", [] },
            { "CountGadgetDays", [] },
            { "GadgetsByCategoryAndStocked", [] },
            { "GadgetPricesByDiscount", [] },
            { "GadgetsByRoundedPrice", [] },
            { "GadgetsByCreatedDate", [] },
            { "GadgetsByCategoryName", [] },
            { "GadgetsCreatedIn", [2026, 1] },
            { "GadgetsCreatedIn", [2026, 2] },
            { "GadgetsCreatedAfterHour", [1] },
            { "GadgetsCreatedOn", [new DateTime(2026, 1, 2, 15, 0, 0)] },
            { "GadgetsShippedWithinDays", [2] },
            { "GadgetsShippedInYear", [2026] },
            { "GadgetsShippedWithinFractionalDays", [] },
            { "GadgetsCreatedBeforeNow", [] },
            { "GadgetsShippedDaysLater", [2] },
            { "GadgetsOrderedByMonthAndDay", [] },
            { "GadgetsWithAbsoluteRating", [1.0] },
            { "GadgetsRoundedTo", [3m] },
            { "GadgetsFloorAndCeiling", [] },
            { "GadgetsWithPowerAndRoot", [] },
            { "GadgetsWithSign", [1] },
            { "GadgetsWithSign", [-1] },
            { "GadgetsWithSign", [0] },
            { "GadgetsOrderedByDistanceFromTen", [] },
            { "GadgetDateParts", [] },
            { "GadgetDatesAdded", [3] },
            { "GadgetShippedParts", [] },
            { "GadgetDaysSinceCaptured", [5] },
            { "GadgetShippedYearsNonNullable", [] },
            { "GadgetMath", [] },
            { "GadgetRoundingHalves", [] },
            { "GadgetComputedMembersInSql", ["!"] },
            { "DistinctGadgetYears", [] },
            { "Pets", [] },
            { "PetsTracked", [] },
            { "Dogs", [] },
            { "CatsOrderedByLives", [] },
            { "PetsIgnoringFilters", [] },
            { "PetsThatAreCats", [] },
            { "PetsThatAreNotDogs", [] },
            { "PetsThatAreCatsOrPuppies", [] },
            { "PetsExactlyDogs", [] },
            { "PetsNotExactlyDogs", [] },
            { "PetsOfTypeDog", [] },
            { "PetsNotNamedOfTypeCat", ["Tom"] },
            { "PetsOfTypePuppyYoungerThan", [10] },
            { "PetsWithMoreLivesThan", [5] },
            { "PetsWithDogColor", ["black"] },
            { "PetsWithCatColor", ["black"] },
            { "DogsWithColor", ["brown"] },
            { "PetsOrderedByLives", [] },
            { "PetsByDiscriminator", ["Puppy"] },
            { "PetsByDiscriminator", ["Cat"] },
            { "PetsAsCats", [] },
            { "PetsAsCatsTracked", [] },
            { "PetLives", [] },
            { "PetLivesNotNullable", [] },
            { "SheltersWithCatsOfLives", [5] },
            { "SheltersWithCatsOfLives", [1] },
            { "SheltersWithDogs", [] },
            { "SheltersWithPets", [] },
            { "SheltersWithPetsTracked", [] },
            { "PetsWithShelter", [] },
            { "CountDogs", [] },
            { "DeletePuppies", [] },
            { "DeleteDogs", [] },
            { "LeftJoinBlogPosts", [] },
            { "InnerGroupJoinBlogPosts", [] },
            { "LeftJoinEntities", [] },
            { "LeftJoinEntitiesTracked", [] },
            { "LeftJoinBlogsWithoutPosts", [] },
            { "LeftJoinFilteredInner", ["p101"] },
            { "LeftJoinNonNullableOfMissing", [] },
            { "LeftJoinPaged", [] },
            { "LeftJoinCount", [] },
            { "LeftJoinAuthorBlogs", [] },
            { "LeftJoinTwice", [] },
            { "SelectManyPostIds", [] },
            { "SelectManyPosts", [] },
            { "SelectManyWithResult", [] },
            { "SelectManyLeft", [] },
            { "SelectManyFiltered", ["p101"] },
            { "SelectManyFilteredLeft", ["p201"] },
            { "SelectManyThenOrder", [] },
            { "SelectManyCount", [] },
            { "SelectManyTwoLevels", [] },
            { "SelectManyTracked", [] },
            { "CrossJoinTags", [] },
            { "CrossJoinMatchingNames", ["zeta"] },
            { "TaggedGadgetIds", [] },
            { "TaggedTwice", [] },
            { "TaggedProjection", [] },
            { "TaggedCallSite", [] },
            { "TaggedEntities", [] },
            { "TaggedIncludeAsync", [] },
            { "TaggedDelete", [] },
            { "GadgetsAsAsyncEnumerable", [] },
            { "SetAsAsyncEnumerable", [] },
            { "ProjectionAsAsyncEnumerable", [] },
            { "IncludeChain", [] },
            { "IncludeChainNoTracking", [] },
            { "IncludeChainThenInclude", [] },
            { "IncludeChainToCollection", [] },
            { "IncludeChainFiltered", [101] },
            { "IncludeChainThroughCast", [] },
            { "IncludeString", [] },
            { "IncludeStringChain", [] },
            { "IncludeStringReferences", [] },
            { "IncludeStringPath", ["Author"] },
            { "IncludeStringPath", ["Posts.Tags"] },
            { "IncludeStringPath", ["Nothing"] },
            { "IncludeStringPath", ["Posts.Nothing"] },
            { "IncludeStringOfDerivedType", [] },
            { "IncludeStringThroughDerivedType", [] },
            { "IncludeStringManyToMany", [] },
        };

#if NET10_0_OR_GREATER
        // EF Core 9 cannot translate the char overloads; EF Core 10 and later can.
        cases.Add("GadgetsNameContainsChar", []);
#endif

#if NET10_0_OR_GREATER
        cases.Add("IgnoringTenantFilter", []);
#endif

#if NET10_0_OR_GREATER
        // EF Core 10 and later take the setters as a delegate, which can set properties conditionally.
        cases.Add("UpdateGadgetsConditionally", [true]);
        cases.Add("UpdateGadgetsConditionally", [false]);

        // EF Core 9 can't set a property through a navigation; EF Core 10 and later can.
        cases.Add("UpdateCategoriesThroughNavigation", []);
        cases.Add("UpdateAuthorsThroughNavigation", []);
#else
        // EF Core 9 writes through a view; EF Core 10 and later reject it, which KetPsi follows on each.
        cases.Add("GadgetNamesOfViewDeleted", []);
#endif

        cases.Add("IncludePostTags", []);
        cases.Add("IncludePostTagsNoTracking", []);
        cases.Add("IncludePostTagsIdentityResolution", []);
        cases.Add("IncludeTagPosts", []);
        cases.Add("IncludeBlogPostsThenTags", []);
        cases.Add("IncludePostTagsPaged", []);
        cases.Add("IncludePostLabels", []);
        cases.Add("IncludePostLabelsNoTracking", []);
        cases.Add("IncludeLabelPosts", []);
        cases.Add("SelectPostTagNames", []);
        cases.Add("SelectPostTagsFiltered", ["news"]);
        cases.Add("SelectPostTagEntities", []);
        cases.Add("SelectPostLabelNames", []);
        cases.Add("SelectManyPostTags", []);
        cases.Add("SelectManyPostTagsFiltered", ["news"]);
        cases.Add("SelectManyPostLabelIds", []);
        cases.Add("PostsWithLabel", ["featured"]);
        cases.Add("IncludeFilteredPosts", ["p101"]);
        cases.Add("IncludeFilteredPostsNoTracking", ["p101"]);
        cases.Add("IncludeLastPost", []);
        cases.Add("IncludeSecondPost", []);
        cases.Add("IncludePostsAfterFirst", [1]);
        cases.Add("IncludeFilteredPostsThenComments", [101]);
        cases.Add("IncludePostsThenFilteredComments", ["c1"]);
        cases.Add("IncludeFilteredTags", ["news"]);
        cases.Add("IncludeSameFilterTwice", []);
        cases.Add("IncludeFilterAfterTracking", []);
        cases.Add("IncludeCatToy", []);
        cases.Add("IncludeCatToyNoTracking", []);
        cases.Add("IncludeDogCollars", []);
        cases.Add("IncludeDogCollarsNoTracking", []);
        cases.Add("IncludeDogCollarsIdentityResolution", []);
        cases.Add("IncludePuppyCollars", []);
        cases.Add("IncludeShelterPetsThenToy", []);
        cases.Add("IncludeShelterPetsThenCollars", []);
        cases.Add("IncludeFilteredDogCollars", ["red"]);
        cases.Add("CollarsIncludeDogThenShelter", []);
        cases.Add("DogsIncludeCollars", []);
        cases.Add("CatsOfTypeIncludeToy", []);
        cases.Add("CollarsIncludeDog", []);
        cases.Add("PetsWithToyNamed", ["ball"]);
        cases.Add("PetsWithToyAs", ["ball"]);
        cases.Add("PetsWithoutToy", []);
        cases.Add("PetsOrderedByToy", []);
        cases.Add("PetToyNames", []);
        cases.Add("PetsWithCollar", ["red"]);
        cases.Add("PuppiesWithCollars", []);
        cases.Add("PetCollarCounts", []);
        cases.Add("CollarsOfDogsNamed", ["Rex"]);
        cases.Add("PetToys", []);
        cases.Add("PetCollarColors", []);
        cases.Add("SelectManyDogCollars", []);
        cases.Add("Customers", []);
        cases.Add("CustomersTracked", []);
        cases.Add("CustomersIdentityResolution", []);
        cases.Add("CustomersInCity", ["Paris"]);
        cases.Add("CustomersInCountry", ["DE"]);
        cases.Add("CustomersWithBalanceAbove", [1m]);
        cases.Add("CustomersOrderedByCity", []);
        cases.Add("CustomerHomes", []);
        cases.Add("CustomerCountries", []);
        cases.Add("CustomerBalances", []);
        cases.Add("CustomerComputed", []);
        cases.Add("CustomersPerCity", []);
        cases.Add("ShipmentCities", []);
        cases.Add("ShipmentsToHomeCountry", []);
        cases.Add("ShipmentsWithCustomer", []);
        cases.Add("ShipmentsWithCustomerNoTracking", []);
        cases.Add("CustomersWorkingIn", ["Lyon"]);
        cases.Add("CustomersWithoutWork", []);
        cases.Add("CustomersWithWork", []);
        cases.Add("CustomerWorks", []);
        cases.Add("CustomerWorksTracked", []);
        cases.Add("CustomerWorkMembers", []);
        cases.Add("CustomersOrderedByFloor", []);
        cases.Add("CustomerFirstTracked", []);
        cases.Add("UpdateCustomerCities", ["Hamburg"]);
        cases.Add("UpdateCustomerBalances", []);
        cases.Add("UpdateCustomerFloors", []);
        cases.Add("CustomersWithPhone", ["home"]);
        cases.Add("CustomersWithoutPhones", []);
        cases.Add("CustomerPhoneCounts", []);
        cases.Add("CustomerHomeNumbers", ["home"]);
        cases.Add("CustomerPhones", []);
        cases.Add("CustomerPhonesTracked", []);
        cases.Add("CustomerPhoneNumbers", []);
        cases.Add("CustomersPaged", [1, 2]);
        cases.Add("CustomerSingleTracked", [3]);
        cases.Add("ShipmentCustomerPhones", []);
        cases.Add("CustomersWithTheme", ["dark"]);
        cases.Add("CustomersWithSizeAbove", [9]);
        cases.Add("CustomersWithoutPrefs", []);
        cases.Add("CustomersWithAlertOn", []);
        cases.Add("CustomersWithLongVisit", [3]);
        cases.Add("CustomerVisitCounts", []);
        cases.Add("CustomerThemes", []);
        cases.Add("CustomersOrderedBySize", []);
        cases.Add("CustomerPrefs", []);
        cases.Add("CustomersWithPrefsTracked", []);
        cases.Add("CustomersLabelled", ["vip"]);
        cases.Add("CustomersLabelled", ["none"]);
        cases.Add("CustomersWithScoreAbove", [6]);
        cases.Add("CustomersWithAnyLabel", []);
        cases.Add("CustomerLabelCounts", []);
        cases.Add("CustomersWithoutLabels", []);
        cases.Add("CustomerScoreTotals", []);
        cases.Add("CustomerScoreStats", []);
        cases.Add("CustomersWithLabelsMoreThan", [1]);
        cases.Add("CustomersScored", [9]);
        cases.Add("CustomersWithTopScoreAbove", [6]);
        cases.Add("CustomerScoreAverages", []);
        cases.Add("CustomerMoney", []);
        cases.Add("CustomerIdsAndMoney", []);
        cases.Add("CustomersAtHome", ["Rue 1", "Paris", "FR", "France"]);
        cases.Add("CustomersAtHome", ["Rue 1", "Paris", "FR", "Germany"]);
        cases.Add("CustomersNotAtHome", ["Rue 1", "Paris", "FR", "France"]);
        cases.Add("CustomersWithMoney", [12.5m, "EUR"]);
        cases.Add("CustomersWithMoney", [12.5m, "USD"]);
        cases.Add("CustomersInCountryOf", ["DE", "Germany"]);
        cases.Add("CustomersInFrance", []);
        cases.Add("CustomerBalancesPerCity", []);
        cases.Add("Vehicles", []);
        cases.Add("VehiclesTracked", []);
        cases.Add("CarsTracked", []);
        cases.Add("CarsWithPower", [60]);
        cases.Add("VehiclesWithPower", [60]);
        cases.Add("VehiclesOrderedByPower", []);
        cases.Add("CarEngines", []);
        cases.Add("CarsWithEngine", [50, "ev"]);
        cases.Add("CarsWithEngine", [50, "gas"]);
        cases.Add("CarPowerPerFuel", []);
        cases.Add("UpdateCarPower", []);
        cases.Add("CustomersWithFirstVisitAbove", [3]);
        cases.Add("CustomersWithVisitAtAbove", [1, 1]);
        cases.Add("CustomersWithVisitAtAbove", [0, 4]);
        cases.Add("CustomersWithFirstVisitElementAt", []);
        cases.Add("CustomersWithFirstAlertOn", []);
        cases.Add("CustomersWithFirstLabel", ["vip"]);
        cases.Add("CustomersWithFirstScoreAbove", [3]);
        cases.Add("CustomerSecondScores", []);
        cases.Add("CustomerSecondScoresNullable", []);
        cases.Add("CustomerFirstLabels", []);
        cases.Add("CustomerFirstVisitPages", []);
        cases.Add("CustomerLongVisitPages", [1]);
        cases.Add("CustomerLongVisits", []);
        cases.Add("CustomerVisitsByPages", []);
        cases.Add("CustomerScoresSorted", []);
        cases.Add("CustomerLabelsBut", ["vip"]);
        cases.Add("GroupJoinCounts", []);
        cases.Add("GroupJoinFiltered", ["p101"]);
        cases.Add("GroupJoinMax", []);
        cases.Add("GroupJoinTitles", []);
        cases.Add("GroupJoinPosts", []);
        cases.Add("SelectManyAfterSelect", []);
        cases.Add("SelectManyAfterSelectRange", []);
        cases.Add("SelectManyAfterJoin", []);
        cases.Add("CarDriverCounts", []);
        cases.Add("CarsWithDrivers", []);
        cases.Add("CarsWithDriversTracked", []);
        cases.Add("DriversWithCars", []);
        cases.Add("DriversOfPowerfulCars", [60]);
        cases.Add("CarDriverNames", []);
        cases.Add("VehicleDriverCounts", []);
        cases.Add("DriverCars", []);
        cases.Add("SetCounts", []);
        cases.Add("SetTitles", []);
        cases.Add("BlogsWithSetPost", ["p102"]);
        cases.Add("SelectManyOfSet", []);
        cases.Add("SelectManyOfSetOrdered", []);
        cases.Add("GroupJoinPostsTracked", []);
        cases.Add("GroupJoinOfFilteredSet", []);
        cases.Add("GroupAfterProjectedWhere", [1]);
        cases.Add("GroupAfterProjectedOrder", []);
        cases.Add("GroupProjectedElements", []);
        cases.Add("GroupLastTitles", []);
        cases.Add("GroupLastOrDefault", []);
        cases.Add("GroupTopTwo", []);
        cases.Add("GroupElementAt", []);
        cases.Add("GroupSelectedRows", []);
        cases.Add("GroupsByBlog", []);

        // ElementAt on a query.
        cases.Add("ElementAtByName", [2]);
        cases.Add("ElementAtByName", [40]);
        cases.Add("ElementAtOrDefaultById", [1]);
        cases.Add("ElementAtOrDefaultById", [40]);
        cases.Add("ElementAtTracked", []);
        cases.Add("ElementAtProjectedAsync", [1]);
        cases.Add("ElementAtProjectedAsync", [40]);

        // Classes stored through value converters.
        cases.Add("TicketsByContact", ["abc@t1.example"]);
        cases.Add("TicketsByContact", ["nobody@t.example"]);
        cases.Add("TicketsWithLink", []);
        cases.Add("TicketsWithContactTracked", []);
        cases.Add("TicketContacts", []);
        cases.Add("TicketContactsOnly", []);

        // Navigations the model auto-includes, and IgnoreAutoIncludes.
        cases.Add("AutoIncludedShipments", []);
        cases.Add("AutoIncludedShipmentsTracked", []);
        cases.Add("AutoIncludedShipmentsAsync", []);
        cases.Add("AutoIncludedFirstShipment", []);
        cases.Add("AutoIncludedFindShipment", [1]);
        cases.Add("AutoIncludedFindClubAsync", [1]);
        cases.Add("ShipmentsIgnoringAutoIncludes", []);
        cases.Add("AutoIncludedShipmentPairs", []);
        cases.Add("AutoIncludedClubs", []);
        cases.Add("AutoIncludedClubsTracked", []);
        cases.Add("ClubsIgnoringAutoIncludes", []);
        cases.Add("AutoIncludedMemberClubs", []);
        cases.Add("AutoIncludedMembersAndClubs", []);
        cases.Add("MemberClubsIgnoringAutoIncludes", []);
        cases.Add("AutoIncludedMembersWithClubsTracked", []);
        cases.Add("ElementAtOrDefaultProjectedAsync", [3]);
        cases.Add("ElementAtOrDefaultProjectedAsync", [400]);
        cases.Add("ElementAtOfPage", []);

        cases.Add("AllRated", [1]);
        cases.Add("AllRated", [2]);
        cases.Add("AllViewsAbove", [5]);
        cases.Add("AllViewsAbove", [-1]);
        cases.Add("AllActiveAsync", [4]);
        cases.Add("AllActiveAsync", [5]);
        cases.Add("AllOfProjection", [1]);
        cases.Add("AllOfProjection", [3]);
        cases.Add("AllOfPage", []);
        cases.Add("AllOfPosts", ["nope"]);
        cases.Add("AllOfPosts", ["alpha"]);
        cases.Add("ContainsBlog", [1]);
        cases.Add("ContainsBlog", [4]);
        cases.Add("ContainsBlog", [9]);
        cases.Add("ContainsBlogAsync", [4]);
        cases.Add("ContainsBlogAsync", [1]);
        cases.Add("ContainsName", ["Beta"]);
        cases.Add("ContainsName", ["beta"]);
        cases.Add("ContainsName", ["theta"]);
        cases.Add("ContainsViews", [40]);
        cases.Add("ContainsViews", [null]);
        cases.Add("ContainsViews", [300]);
        cases.Add("ContainsIdOfPageAsync", [3]);
        cases.Add("ContainsIdOfPageAsync", [1]);
        cases.Add("ContainsDistinctBlog", [1]);
        cases.Add("ContainsDistinctBlog", [99]);
        cases.Add("ContainsComputed", [51]);
        cases.Add("ContainsComputed", [50]);
        cases.Add("ContainsNavigationName", ["alpha"]);
        cases.Add("ContainsNavigationName", ["zz"]);
        cases.Add("ContainsPriority", [Priority.Low]);
        cases.Add("ContainsPriority", [Priority.Normal]);
        cases.Add("ContainsTicketId", [4]);
        cases.Add("ContainsTicketId", [40]);
        cases.Add("ReverseOrdered", []);
        cases.Add("ReversePage", []);
        cases.Add("ReverseThenTake", []);
        cases.Add("ReverseProjectedAsync", []);
        cases.Add("ReverseFirstTracked", []);
        cases.Add("ReverseLast", []);
        cases.Add("DefaultIfEmptyBlogs", [4]);
        cases.Add("DefaultIfEmptyBlogs", [9]);
        cases.Add("DefaultIfEmptyIds", [4]);
        cases.Add("DefaultIfEmptyIds", [9]);
        cases.Add("DefaultIfEmptyViews", [9]);
        cases.Add("DefaultIfEmptyCount", [4]);
        cases.Add("DefaultIfEmptyCount", [9]);
        cases.Add("DefaultIfEmptyNames", [3]);
        cases.Add("DefaultIfEmptyNames", [9]);
        cases.Add("DefaultIfEmptyTracked", [4]);
        cases.Add("DefaultIfEmptyTracked", [9]);
        cases.Add("DefaultIfEmptyIncluded", ["p101"]);
        cases.Add("DefaultIfEmptyIncluded", ["nope"]);
        cases.Add("DefaultIfEmptyFirst", [4]);
        cases.Add("UnionNamesThenWhere", [2]);
        cases.Add("ConcatValuesThenOrdered", [new List<int> { 100, 3, 7 }]);
        cases.Add("UnionAnonymousThenWhere", [1]);
        cases.Add("ExceptIdsCountWhere", [2]);
        cases.Add("IntersectThenPaged", []);
        cases.Add("UnionNamesAny", ["Beta"]);
        cases.Add("ComputedThenWhere", [4]);
        cases.Add("ComputedMembersThenWhere", [2, 4]);
        cases.Add("ComputedThenReselect", [10]);
        cases.Add("CountedThenWhere", [1]);
        cases.Add("EntityAndComputedThenWhere", [6]);
        cases.Add("ComputedThenCount", [3]);
        cases.Add("ComputedThenAny", ["!"]);
        cases.Add("ComputedThenAny", ["?"]);
        cases.Add("ComputedThenFirst", [4]);
        cases.Add("ComputedThenJoin", [1]);
        cases.Add("ConcatComputedThenWhere", [4]);
        cases.Add("NullForgivingSelect", []);
        cases.Add("NullForgivingMembers", []);
        cases.Add("NullForgivingGroups", []);
        cases.Add("NullForgivingMax", []);
        cases.Add("CapturedLocalAndParametersAsync", ["e", "epsilon", Status.Published]);
        cases.Add("CapturedLocalAndParametersAsync", ["e", "epsilon", null]);
        cases.Add("CapturedLocalAndParametersAsync", ["", "Alpha", Status.Draft]);
        cases.Add("CapturedLocalInBlockAsync", ["e", "epsilon", Status.Published]);
        cases.Add("CapturedLocalInBlockAsync", ["e", "epsilon", null]);
        cases.Add("UpdateNullForgiving", ["!"]);
        cases.Add("UnionComputedMembers", [2]);
        cases.Add("ConcatComputedEachSide", []);
        cases.Add("IntersectComputedCount", []);
        cases.Add("UpdateGadgetsFromComputedMember", [2]);
        cases.Add("UnionTwiceThenWhere", [3]);
        cases.Add("UnionNavigationThenWhere", []);
        cases.Add("UnionThenReselect", [1]);
        cases.Add("UnionNamesAny", ["nope"]);
        cases.Add("DefaultIfEmptyThenNames", [4]);
        cases.Add("DefaultIfEmptyThenNames", [9]);
        cases.Add("DefaultIfEmptyThenRatings", [4]);
        cases.Add("DefaultIfEmptyThenRatings", [9]);
        cases.Add("DefaultIfEmptyThenWhere", [4]);
        cases.Add("DefaultIfEmptyThenWhere", [9]);
        cases.Add("DefaultIfEmptyThenOrdered", [4]);
        cases.Add("DefaultIfEmptyThenOrdered", [9]);
        cases.Add("DefaultIfEmptyThenMissing", [4]);
        cases.Add("DefaultIfEmptyThenMissing", [9]);
        cases.Add("DefaultIfEmptyThenNullCount", [4]);
        cases.Add("DefaultIfEmptyThenNullCount", [9]);
        cases.Add("DefaultIfEmptyThenAnonymous", [4]);
        cases.Add("DefaultIfEmptyThenAnonymous", [9]);
        cases.Add("DefaultIfEmptyThenComputed", [4]);
        cases.Add("DefaultIfEmptyThenComputed", [9]);
        cases.Add("DefaultIfEmptyThenZeroCount", [4]);
        cases.Add("DefaultIfEmptyThenZeroCount", [9]);
        cases.Add("DefaultIfEmptyThenSum", [4]);
        cases.Add("DefaultIfEmptyThenSum", [9]);
        cases.Add("DefaultIfEmptyThenMax", [4]);
        cases.Add("DefaultIfEmptyThenMax", [9]);
        cases.Add("DefaultIfEmptyThenDistinct", [4]);
        cases.Add("DefaultIfEmptyThenDistinct", [9]);
        cases.Add("DefaultIfEmptyThenViews", [4]);
        cases.Add("DefaultIfEmptyThenViews", [9]);
        cases.Add("ConvertedCollectionTickets", []);
        cases.Add("ConvertedCollectionTracked", [5]);
        cases.Add("ConvertedCollectionProjected", []);
        cases.Add("ConvertedCollectionAnonymous", []);
        cases.Add("ConvertedTypeWideCollection", []);
        cases.Add("ConvertedUntypedBuilder", ["o1"]);
        cases.Add("ConvertedUntypedBuilderTracked", [2]);
        cases.Add("GroupComputedElementRows", [6]);
        cases.Add("GroupComputedElementCount", [5]);
        cases.Add("GroupComputedElementCaptured", [300]);
        cases.Add("GroupColumnElementCount", [3]);
        cases.Add("GroupComputedElementSelect", []);
        cases.Add("GroupComputedElementSelectOrdered", [6]);
        cases.Add("GroupCapturedElement", [3]);
        cases.Add("GroupCapturedElement", [100]);
        cases.Add("GroupCapturedElementFirst", [10]);
        cases.Add("GroupComputedElementAggregates", []);
        cases.Add("GroupCapturedNavigationElement", [2]);
        cases.Add("GroupCapturedNavigationElement", [100]);
        cases.Add("GroupCapturedNavigationElementFirst", ["!"]);
        cases.Add("GroupCapturedOptionalNavigationElement", [10]);
        cases.Add("GroupCapturedKeyCount", [0]);
        cases.Add("GroupCapturedKeyCount", [3]);
        cases.Add("GroupCapturedKeyAnonymous", [2]);
        cases.Add("GroupCapturedKeyDerived", [2]);
        cases.Add("ConcatValues", [3, new List<int> { 1, 2, 99 }]);
        cases.Add("ConcatValues", [100, new List<int>()]);
        cases.Add("UnionValues", [3, new List<int> { 1, 2, 99 }]);
        cases.Add("IntersectValues", [3, new[] { 1, 2, 99 }]);
        cases.Add("IntersectValues", [3, Array.Empty<int>()]);
        cases.Add("ExceptValues", [3, new[] { 1, 2, 99 }]);
        cases.Add("ExceptValues", [3, Array.Empty<int>()]);
        cases.Add("UnionNamesCount", [new List<string?> { "x", "alpha", null }]);
        cases.Add("ConcatValuesDistinct", [new List<int> { 9, 4, 1 }]);
        cases.Add("UnionConvertedValues", [new List<TicketId> { new(1), new(42) }]);
        cases.Add("UnionBlogs", [4]);
        cases.Add("UnionTracked", [4]);
        cases.Add("UnionWhereCount", [3]);
        cases.Add("UnionIgnoringFilters", []);
        cases.Add("ConcatIds", []);
        cases.Add("ConcatCount", [3]);
        cases.Add("ConcatPages", []);
        cases.Add("UnionNamesAsync", []);
        cases.Add("UnionAnonymousCount", []);
        cases.Add("IntersectNames", [2]);
        cases.Add("ExceptBlogs", [3]);
        cases.Add("ExceptContains", [2]);
        cases.Add("ExceptContains", [5]);
        cases.Add("DefaultIfEmptyFirst", [9]);

        // Where and Select on the rows of a group with an element selector.
        cases.Add("GroupElementsFiltered", [102]);
        cases.Add("GroupElementsSelected", []);
        cases.Add("GroupElementsFirstSelected", []);
        cases.Add("GroupElementsOfNavigation", ["alpha"]);

        // Count predicates that compare with a computed key.
        cases.Add("GroupCountsOfComputedKey", []);
        cases.Add("GroupCountsOfComputedKeyPart", []);

        // A member of a group's first row, read as its column, without tracking the entity.
        cases.Add("GroupFirstAndLastTitles", []);
        cases.Add("GroupFirstBlogNames", []);
        cases.Add("GroupFirstOrDefaultTitles", [102]);
        cases.Add("GroupFirstOrDefaultIds", [102]);
        cases.Add("GroupFirstOrDefaultIds", [1000]);
        cases.Add("GroupSecondIds", [2]);
        cases.Add("GroupSecondIds", [1]);

        // Groups of an entity or complex key, returned.
        cases.Add("GroupsOfBlogEntities", []);
        cases.Add("GroupsOfBlogEntitiesTracked", []);
        cases.Add("GroupsOfCountries", []);
        cases.Add("GroupsOfBalancesAsync", []);
        cases.Add("GroupsOfComputedParts", []);
        cases.Add("GroupsByCountry", []);
        cases.Add("GroupsByBalance", []);
        cases.Add("GroupsByComputedEnum", []);
        cases.Add("GroupsByConvertedPriority", []);
        cases.Add("GroupCommentCounts", []);
        cases.Add("GroupCountsOfActiveBlogs", []);
        cases.Add("GroupCountsAboveKey", []);
        cases.Add("GadgetFineDiffs", []);
        cases.Add("GadgetPatterns", []);
        cases.Add("GadgetStatistics", []);
        cases.Add("VisibleClubs", []);
        cases.Add("VisibleClubsTracked", []);
        cases.Add("VisibleClubCount", []);
        cases.Add("AllClubNames", []);
        cases.Add("MembersOfVisibleClubs", []);
        cases.Add("MembersWithClubs", []);
        cases.Add("Stores", []);
        cases.Add("StoresTracked", []);
        cases.Add("StoresAbove", [1]);
        cases.Add("StoresWithoutOffice", []);
        cases.Add("StoresWithOffice", []);
        cases.Add("StoreOfficeCities", []);
        cases.Add("StoreOffices", []);
        cases.Add("StoresByOfficeFloor", []);
        cases.Add("StoreDocks", []);
        cases.Add("UpdateStoreOfficeFloor", [7]);
        cases.Add("CustomersWithVisitOn", ["phone"]);
        cases.Add("CustomersWithVisitOn", ["laptop"]);
        cases.Add("CustomersWithFirstVisitOn", ["phone"]);
        cases.Add("CustomerVisitSystems", []);
        cases.Add("CustomerVisitsWithDevices", []);
        cases.Add("CustomerAlertNames", []);
#if NET10_0_OR_GREATER
        // Complex types stored as JSON are EF Core 10's; EF Core 9 words the tracked JSON projection's error its own way.
        cases.Add("CustomerPrefsTracked", []);
        cases.Add("CustomersNorthOf", [50.0]);
        cases.Add("CustomersWithGoodNote", [3]);
        cases.Add("CustomerNoteCounts", []);
        cases.Add("CustomerGeos", []);
        cases.Add("UpdateCustomerGeo", [1.5]);
        cases.Add("UpdateCustomerGeoComputed", []);
#endif
        cases.Add("PageOfBlogs", [1, 2]);
        cases.Add("PageOfBlogs", [2, 2]);
        cases.Add("PageOfBlogs", [50, 3]);
        cases.Add("PageOfBlogsAsync", [1, 3]);
        cases.Add("PageOfBlogsAsync", [2, 3]);
        cases.Add("PageOfProjectedPosts", [2]);
        cases.Add("PageTracked", []);
        cases.Add("BatchOfTerminals", [3]);
        cases.Add("BatchOfTerminals", [100]);
        cases.Add("BatchTracked", [2]);
        cases.Add("BatchWithCollections", []);
        cases.Add("BatchFirstOfNone", []);
        cases.Add("BatchSingleOfMany", []);
        cases.Add("BatchAverageOfNone", []);
        cases.Add("BatchOfNullableAggregates", [1]);
        cases.Add("BatchOfNullableAggregates", [100]);
        cases.Add("FallbackUnincluded", [3]);
        cases.Add("FallbackUnincludedAsync", []);
        cases.Add("FallbackAll", [1]);
        cases.Add("FallbackAll", [0]);
        cases.Add("FallbackConcatSingle", []);
        cases.Add("FallbackQuerySyntax", [2]);
        cases.Add("FallbackAcrossStatements", [3]);
        cases.Add("FallbackInBatch", [3]);
        cases.Add("FallbackPage", [2]);
        cases.Add("Media", []);
        cases.Add("MediaTracked", []);
        cases.Add("MediaIgnoringFilters", []);
        cases.Add("Films", []);
        cases.Add("BooksTracked", []);
        cases.Add("BooksOrderedByPages", []);
        cases.Add("MediaThatAreFilms", []);
        cases.Add("MediaExactlyFilms", []);
        cases.Add("MediaOfTypeSeries", []);
        cases.Add("MediaLongerThan", [60]);
        cases.Add("MediaWithFormat", ["dvd"]);
        cases.Add("MediaAsBooks", []);
        cases.Add("MediaPages", []);
        cases.Add("ShelvesWithLongFilms", [100]);
        cases.Add("ShelvesWithItems", []);
        cases.Add("ShelvesWithItemsTracked", []);
        cases.Add("ShelvesWithItemsThenPublisher", []);
        cases.Add("BooksWithPublisher", []);
        cases.Add("MediaWithShelf", []);
        cases.Add("MediaOnShelf", ["Back"]);
        cases.Add("MediaPublishers", []);
        cases.Add("MediaPaged", [1, 2]);
        cases.Add("MediaCounts", []);
        cases.Add("MediaPerShelf", []);
        cases.Add("MediaPerKind", []);
        cases.Add("PaymentsPerKind", []);
        cases.Add("MediaKinds", []);
        cases.Add("PetsPerKind", []);
        cases.Add("IncludePostsThenBlog", []);
        cases.Add("IncludeBlogThenPostsThenBlog", []);
        cases.Add("IncludePostsThenBlogIdentityResolution", []);
        cases.Add("SelectBlogWithPostsThenBlog", []);
        cases.Add("MediaFirstFilm", []);
        cases.Add("FindMedia", [4]);
        cases.Add("MediaPage", [2]);
        cases.Add("UpdateBookPages", []);
        cases.Add("UpdateFilmTitles", []);
        cases.Add("Payments", []);
        cases.Add("PaymentsTracked", []);
        cases.Add("PaymentsIgnoringFilters", []);
        cases.Add("BankPayments", []);
        cases.Add("CardPaymentsTracked", []);
        cases.Add("PaymentsThatAreBank", []);
        cases.Add("PaymentsExactlyBank", []);
        cases.Add("PaymentsOfTypeWire", []);
        cases.Add("PaymentsWithReference", ["b2"]);
        cases.Add("PaymentsOrderedByAmount", []);
        cases.Add("PaymentIbans", []);
        cases.Add("InvoicesWithPayments", []);
        cases.Add("InvoicesWithPaymentsTracked", []);
        cases.Add("InvoicesPaidByWire", []);
        cases.Add("InvoiceTotals", []);
        cases.Add("PaymentsTotal", []);
        cases.Add("PaymentsWithInvoice", []);
        cases.Add("DeleteCardPayments", [5m]);
        cases.Add("UpdateCardReferences", []);
        cases.Add("TableHierarchiesInBatch", []);
        cases.Add("CorrelatedPosts", []);
        cases.Add("CorrelatedPostsDefault", []);
        cases.Add("CorrelatedBelowRating", []);
        cases.Add("CorrelatedBelowRatingDefault", []);
        cases.Add("CorrelatedCaptured", [101]);
        cases.Add("CorrelatedEntities", []);
        cases.Add("CorrelatedWithoutResultSelector", []);
        cases.Add("CorrelatedReadsOuterNavigation", []);
        cases.Add("UncorrelatedDefault", ["news"]);
        cases.Add("UncorrelatedDefault", ["none"]);
        cases.Add("NavigationReadsOuter", []);
        cases.Add("NavigationReadsOuterDefault", []);
        cases.Add("NavigationLastPost", []);
        cases.Add("NavigationLastPostDefault", []);
        cases.Add("NavigationSkipTake", [1, 2]);
        cases.Add("NavigationFilteredSkip", ["p102"]);
        cases.Add("NavigationFirstPosts", []);
        cases.Add("SetFirstPostPerBlog", []);
        cases.Add("ManyToManyFirstTag", []);
        cases.Add("ManyToManyFirstTagDefault", []);

#if NET10_0_OR_GREATER
        // .NET 10 added LeftJoin.
        cases.Add("LeftJoinOperator", []);
        cases.Add("LeftJoinOperatorMissing", []);
#endif

#if NET11_0_OR_GREATER
        // RightJoin follows EF Core 11, which filters the outer side before the join; EF Core 10 filters after it.
        cases.Add("RightJoinPosts", []);
        cases.Add("RightJoinEntities", []);
        cases.Add("RightJoinEntitiesNoTracking", []);
        cases.Add("RightJoinMissing", []);
        cases.Add("RightJoinFilteredOuter", ["p101"]);
        cases.Add("RightJoinFilteredInner", [3]);
        cases.Add("RightJoinNonNullable", []);
        cases.Add("GadgetSigns", []);
        cases.Add("GadgetsGreatest", [3]);
        cases.Add("GadgetsLeastOrdered", []);
        cases.Add("GadgetExtremes", [3]);

        // EF Core 9 and 10 can't query complex and owned members of a table-per-type or table-per-concrete-type
        // hierarchy; EF Core 11 can.
        cases.Add("AssetsOfHierarchy", []);
        cases.Add("AssetsTracked", []);
        cases.Add("MachinesWithWarranty", [1]);
        cases.Add("AssetSpots", []);
        cases.Add("ToolsBySize", []);
        cases.Add("AssetsWithTag", ["metal"]);
        cases.Add("PassesOfHierarchy", []);
        cases.Add("PassesTracked", []);
        cases.Add("RailPassRoutes", []);
        cases.Add("PassesWithCode", [7]);
#endif
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Query_MatchesEfCore(string query, object?[] arguments)
    {
        var (stock, stockTracking, stockReads) = await RunAsync(StockQueries, query, arguments);
        var (intercepted, interceptedTracking, interceptedReads) = await RunAsync(InterceptedQueries, query, arguments);

        Assert.Equal(stock, intercepted);
        Assert.Equal(stockTracking, interceptedTracking);

        // Guards against comparing two empty trackers: these cases must track entities, and the saves must write.
        var key = Key(query, arguments);
        Assert.Equal(TrackingCases.Contains(key), !stockTracking.StartsWith("tracked:\n\nwritten:", StringComparison.Ordinal));
        Assert.Equal(query.StartsWith("Load", StringComparison.Ordinal), !stockTracking.EndsWith("written:\n", StringComparison.Ordinal));

        // EF Core ran the stock query; the intercepted one never reached EF Core's query pipeline, unless EF Core runs it in its place.
        // A query EF Core rejects while compiling it, such as an include cycle without tracking, sends nothing.
        Assert.True(stockReads > 0 || stock.StartsWith("throws ", StringComparison.Ordinal), "Stock EF Core executed no query.");
        // A query KetPsi can't translate runs through EF Core in the intercepted build too, with the EF Core fallback.
        Assert.Equal(query.StartsWith("Fallback", StringComparison.Ordinal), interceptedReads > 0);
    }

    // The cases that leave entities in the change tracker; every other case must leave it empty.
    private static readonly HashSet<string> TrackingCases = new(StringComparer.Ordinal)
    {
        "ReverseFirstTracked()", "DefaultIfEmptyTracked(4)", "UnionTracked(4)", "ConvertedCollectionTracked(5)", "ConvertedUntypedBuilderTracked(2)",
        "Tracked(4)", "AsTrackingAfterAsNoTracking()", "AsTrackingWithBehavior(TrackAll)", "TrackedFirst()",
        "TrackedToListAsync()", "GadgetsTrackedByUpperName(DUNE)", "TrackedSingleOrDefaultAsync(5)", "RequeryKeepsTrackedValues()", "LoadModifySave(2)",
        "LoadModifyShadowSaveAsync(7)", "IncludePosts()", "IncludeAuthor()", "IncludeRequiredBlog()", "IncludePostsThenComments()",
        "IncludeBlogThenPosts()", "IncludeFirst()", "IncludeSingleAsync(1)", "IncludeSingleAsync(2)", "IncludeAfterTrackingBlog()",
        "LoadGraphModifySave()", "SelectEntityAndColumn()", "SelectAuthors()", "SelectBlogAndAuthor()", "SelectPostAndBlog()",
        "SelectNavigationWithInclude()", "SelectEntityFirst()", "Groups()", "GroupsOfComputedKey()", "GroupFirstGadgets()", "GadgetNamesOfView(2)", "ActiveGadgetsOfFunction()", "AccessoriesFiltered()",
        "FindBlog(1)", "FindPostAsync(101)", "FindTrackedTwice(3)", "DeleteTrackedComment()", "JoinEntities()",
        "FromSqlTracked()", "FromSqlAsWrittenTracked()",
        "TicketsTracked()", "FindTicket(2)", "FindTicketTwice(3)", "TicketsWithNotesTracked()", "LoadModifySaveTicket(3)",
        "BlogsWithPostsTracked()", "BlogsAndPostsTracked()", "UpdateTrackedGadget()",
        "PetsTracked()", "PetsAsCatsTracked()", "SheltersWithPetsTracked()", "LeftJoinEntitiesTracked()", "SelectManyPosts()", "SelectManyTracked()",
        "IncludePostTags()", "IncludeTagPosts()", "IncludeBlogPostsThenTags()", "IncludePostTagsPaged()", "IncludePostLabels()",
        "IncludeLabelPosts()", "SelectPostTagEntities()", "IncludeFilteredPosts(p101)", "IncludeSecondPost()", "IncludeFilteredTags(news)",
        "IncludeFilterAfterTracking()", "IncludeCatToy()", "IncludeDogCollars()", "IncludeShelterPetsThenToy()", "CollarsIncludeDogThenShelter()",
        "CatsOfTypeIncludeToy()", "PetToys()", "CorrelatedEntities()", "NavigationFirstPosts()", "RightJoinEntities()", "CustomersTracked()", "ShipmentsWithCustomer()", "CustomerFirstTracked()", "CustomersPaged(1, 2)", "CustomerSingleTracked(3)",
        "ShipmentCustomerPhones()", "CustomersWithPrefsTracked()", "PageTracked()", "BatchTracked(2)", "FallbackUnincluded(3)",
        "MediaTracked()", "BooksTracked()", "ShelvesWithItemsTracked()", "ShelvesWithItemsThenPublisher()", "MediaFirstFilm()", "FindMedia(4)",
        "PaymentsTracked()", "ElementAtTracked()", "GroupsOfBlogEntitiesTracked()", "VisibleClubsTracked()", "AssetsTracked()", "PassesTracked()", "GadgetsOfFunctionTracked()", "CardPaymentsTracked()", "InvoicesWithPaymentsTracked()", "StoresTracked()", "GroupJoinPostsTracked()", "GroupLastOrDefault()", "CarsWithDriversTracked()",
        "TaggedEntities()", "IncludeChain()", "IncludeString()", "SetAsAsyncEnumerable()",
        "VehiclesTracked()", "CarsTracked()",
        "TicketsWithContactTracked()", "AutoIncludedShipmentsTracked()", "AutoIncludedFindShipment(1)", "AutoIncludedFindClubAsync(1)", "AutoIncludedClubsTracked()", "AutoIncludedMembersWithClubsTracked()",
    };

    // Queries whose results have a defined order; other results are compared sorted by Id.
    private static readonly HashSet<string> OrderedQueries = new(StringComparer.Ordinal)
    {
        "Composed", "PetsOrderedByToy", "CustomersOrderedByCity", "CustomersOrderedByFloor", "CustomerHomes", "CustomerWorks", "CustomersOrderedBySize", "CustomerPrefs", "OrderByName", "OrderByRatingDescending", "OrderByNullableViews", "OrderByStatusThenNameDescending",
        "SecondOrderByReplaces", "Page", "SkipOnly", "TakeOnly", "TakeThenWhere", "TakeThenTake", "SkipThenSkip",
        "TakeThenOrderBy", "TakeThenSkip", "AllAsArray", "ToListAsync", "ToArrayAsync", "IgnoringFilters",
        "DeletedIgnoringFilters", "IgnoringTenantFilter", "IncludePostsPaged", "IncludePostsUnordered",
        "SelectAnonymous", "SelectPaged", "SelectTakeAfterSelect", "SelectToArrayAsync", "SelectAuthors", "SelectAuthorsNoTracking",
        "SelectAuthorsIdentityResolution", "SelectAuthorTwiceNoTracking", "SelectNavigationWithInclude", "SelectEntityPaged",
        "GroupOrderByKey", "GroupOrderByAggregate", "GroupOrderAfterSelect", "GroupPaged", "GroupElementAndResultSelector",
        "PostsOrderedByBlog", "BlogsOrderedByAuthor", "JoinThroughThePair", "JoinAfterPaging", "JoinPagedAfter", "SelectEntitiesThenWhere",
        "FromSqlComposed", "SqlQueryRawAsync", "SqlQueryRecordComposed",
        "TicketsOrderedByPriority", "TicketsOrderedByPoints", "SelectNotePriorities",
        "GadgetsOrderedByNameLength", "GadgetsOrderedByTotal", "GadgetsOrderedByCodeOrName", "GadgetsOrderedByActive",
        "GadgetsOrderedByLowerName", "GadgetsOrderedByDiscount", "GadgetsOrderedByCategoryAndName", "GadgetsOrderedByVariable",
        "GadgetsPagedByTotal", "AuthorsOrderedByBlogCount", "BlogsOrderedByPostCount", "BlogsPagedByPostCount",
        "CategoriesOrderedByAverageRating", "BlogCountsPaged", "BlogPostsPaged", "GadgetMonthsPaged", "GadgetsOrderedByMonthAndDay", "GadgetsOrderedByDistanceFromTen",
        "CatsOrderedByLives", "PetsOrderedByLives", "LeftJoinPaged", "SelectManyThenOrder", "IncludePostTagsPaged",
        "FallbackQuerySyntax", "TicketsWithLink", "TicketContacts", "TicketContactsOnly", "AutoIncludedShipmentPairs", "AutoIncludedMemberClubs", "AutoIncludedMembersAndClubs", "MemberClubsIgnoringAutoIncludes",
        "BooksOrderedByPages", "MediaPaged", "PaymentsOrderedByAmount",
        "TaggedProjection", "GadgetsAsAsyncEnumerable", "ProjectionAsAsyncEnumerable",
    };

    private static string Key(string query, object?[] arguments)
        => query + "(" + string.Join(", ", arguments.Select(a => Convert.ToString(a, CultureInfo.InvariantCulture) ?? "null")) + ")";

    // Results are compared by their descriptions, so the description must show every projected member and instance.
    [Fact]
    public void Description_ShowsProjectedMembersAndSharedEntities()
    {
        var author = new Author { Id = 4, Name = "Dee" };
        var rows = new object?[]
        {
            new { Id = 1, Price = 2.50m, Author = author, Inner = new { Twice = author } },
            new Stock::KetPsi.EntityFrameworkCore.Differential.BlogSummary(2, "b", 3m),
            (3, (string?)null),
        };

        Assert.Equal(
            "roots {Id=1,Price=2.5,Author=@1,Inner={Twice=@1}},BlogSummary{Id=2,Name=b,Price=3},(3,null)\n@1 Author 4|Dee|blogs=null",
            Describe(rows));
    }

    [Fact]
    public void EveryCatalogQuery_HasACase()
    {
        var covered = Cases().Select(row => (string)row.Data.Item1).ToHashSet(StringComparer.Ordinal);
        var uncovered = StockQueries.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(m => m.Name)
            .Where(q => !covered.Contains(q))
#if !NET11_0_OR_GREATER
            // RightJoin follows EF Core 11, which EF Core 10 differs from; the generator still translates it here.
            .Where(static q => !q.StartsWith("RightJoin", StringComparison.Ordinal))
#endif
            .ToList();

        Assert.True(uncovered.Count == 0, "Queries without a differential case: " + string.Join(", ", uncovered));
    }

    private async Task<(string Result, string Tracking, int Reads)> RunAsync(Type queries, string query, object?[] arguments)
    {
        var counter = new CommandCounter();
        await using var db = new DiffDb(fixture.ConnectionString, SqlServerFixture.Tenant, counter);

        // Only the query's own exceptions are results; describing the value runs outside, so a harness failure fails the
        // test instead of matching on both sides.
        object? value;
        try
        {
            value = queries.GetMethod(query)!.Invoke(null, [db, .. arguments]);
            if (value is Task task)
            {
                await task;
                value = task.GetType().GetProperty("Result")!.GetValue(task);
            }
        }
        catch (Exception exception) when (Unwrap(exception) is { } inner)
        {
            return ($"throws {inner.GetType().Name}: {inner.Message}", DescribeTracking(db, counter), counter.Reads);
        }

        if (value is IEnumerable rows and not string && !OrderedQueries.Contains(query))
        {
            var items = rows.Cast<object?>().ToList();
            value = items.TrueForAll(static r => r is Blog or Author or Post or Comment or Ticket or TicketNote or Gadget or GadgetCategory or Shelter or Pet or Tag or Label or Toy or Collar or Customer or Shipment or Shelf or Publisher or Media or Invoice or Payment)
                ? items.OrderBy(r => KeyOf(r!)).ToList()
                : items.OrderBy(SortKey, StringComparer.Ordinal).ToList();
        }

        return (Describe(value), DescribeTracking(db, counter), counter.Reads);
    }

    // The change tracker after the query: every entry by type and key, with its state, modified properties, loaded
    // navigations, shadow value and values, then the commands SaveChanges sent. Stock EF Core and KetPsi must leave
    // the context alike.
    private static string DescribeTracking(DiffDb db, CommandCounter counter)
    {
        var entries = db.ChangeTracker.Entries()
            .OrderBy(e => e.Metadata.Name, StringComparer.Ordinal)
            .ThenBy(e => TrackedKey(e), StringComparer.Ordinal)
            .Select(e =>
            {
                var modified = string.Join(",", e.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).Order(StringComparer.Ordinal));
                var loaded = string.Join(",", e.Navigations.Where(n => n.IsLoaded).Select(n => n.Metadata.Name).Order(StringComparer.Ordinal));
                var revision = e.Entity is Blog
                    ? string.Create(CultureInfo.InvariantCulture, $"|revision {e.Property(DiffDb.Revision).OriginalValue}->{e.Property(DiffDb.Revision).CurrentValue}")
                    : "";
                return $"{e.Metadata.Name.Split('.')[^1]}|{e.State}{revision}|modified {modified}|loaded {loaded}|{Values(e.Entity)}";
            });

        return "tracked:\n" + string.Join("\n", entries) + "\nwritten:\n" + string.Join("\n", counter.Writes);
    }

    // An entry's key values, padded so they sort as numbers; owned entries have no key of their own on the CLR type.
    private static string TrackedKey(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
        => string.Join("|", entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p.Name).CurrentValue switch
        {
            int number => number.ToString("D9", CultureInfo.InvariantCulture),
            var other => Convert.ToString(other, CultureInfo.InvariantCulture),
        }));

    private static Exception? Unwrap(Exception exception)
        => exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;

    // Orders projected rows the same way on both sides: entities by type and key, every other value by its members.
    private static string SortKey(object? value) => value switch
    {
        null => "",
        Blog or Author or Post or Comment or Ticket or TicketNote or Gadget or GadgetCategory or Shelter or Pet or Tag or Label or Toy or Collar or Customer or Shipment or Shelf or Publisher or Media or Invoice or Payment or Vehicle or Driver or Store or Club or Member or Asset or Pass => value.GetType().Name + "#" + KeyOf(value).ToString("D6", CultureInfo.InvariantCulture),
        _ when IsScalar(value) => Scalar(value),
        System.Runtime.CompilerServices.ITuple tuple => string.Join("|", Enumerable.Range(0, tuple.Length).Select(i => SortKey(tuple[i]))),
        _ when GroupingKey(value) is { } grouping => "group|" + SortKey(grouping.Key),
        IEnumerable items => "[" + string.Join(",", items.Cast<object?>().Select(SortKey)) + "]",
        _ => string.Join("|", Members(value).Select(m => SortKey(m.Value))),
    };

    // An IGrouping's key and elements; the elements in a stable order, since the order within a group is undefined.
    private static (object? Key, List<object?> Elements)? GroupingKey(object value)
    {
        var grouping = value.GetType().GetInterfaces()
            .FirstOrDefault(static i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IGrouping<,>));
        if (grouping is null)
        {
            return null;
        }

        var key = grouping.GetProperty(nameof(IGrouping<object, object>.Key))!.GetValue(value);
        return (key, [.. ((IEnumerable)value).Cast<object?>().OrderBy(SortKey, StringComparer.Ordinal)]);
    }

    private static bool IsScalar(object value)
        => value is string or bool or char or Enum or DateTime or DateTimeOffset or Guid or decimal || value.GetType().IsPrimitive;

    // Decimals are compared by value: the scale SQL Server returns depends on the expression that computed them.
    private static string Scalar(object value) => value switch
    {
        decimal d => d.ToString("0.############################", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("O", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    private static IEnumerable<(string Name, object? Value)> Members(object value)
        => value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static p => p.GetIndexParameters().Length == 0)
            .Select(p => (p.Name, p.GetValue(value)));

    private static int KeyOf(object entity) => entity switch
    {
        Blog blog => blog.Id,
        Author author => author.Id,
        Post post => post.Id,
        Comment comment => comment.Id,
        Ticket ticket => ticket.Id.Value,
        TicketNote note => note.Id,
        Gadget gadget => gadget.Id,
        GadgetCategory category => category.Id,
        Shelter shelter => shelter.Id,
        Tag tag => tag.Id,
        Label label => label.Id,
        PostTag join => join.PostId * 1000 + join.TagId,
        Dictionary<string, object> bag => string.Join("|", bag.OrderBy(static p => p.Key, StringComparer.Ordinal).Select(static p => p.Value)).GetHashCode(StringComparison.Ordinal),
        Pet pet => pet.Id,
        Toy toy => toy.Id,
        Collar collar => collar.Id,
        Customer customer => customer.Id,
        Shipment shipment => shipment.Id,
        Shelf shelf => shelf.Id,
        Publisher publisher => publisher.Id,
        Media media => media.Id,
        Invoice invoice => invoice.Id,
        Payment payment => payment.Id,
        Vehicle vehicle => vehicle.Id,
        Driver driver => driver.Id,
        Store store => store.Id,
        Club club => club.Id,
        Member member => member.Id,
        Asset asset => asset.Id,
        Pass pass => pass.Id,
        _ => throw new ArgumentException(entity.GetType().Name, nameof(entity)),
    };

    // A readable form of the result, so a mismatch shows exactly which rows or values differ. Entities are numbered
    // in the order they are reached, so the description also shows which instances are shared, how navigations
    // point at each other, which collection types hold them, and in what order.
    private static string Describe(object? value)
    {
        if (value is null or Blog or Author or Post or Comment or Ticket or TicketNote or Gadget or GadgetCategory or Shelter or Pet or Tag or Label or Toy or Collar or Customer or Shipment or Shelf or Publisher or Media or Invoice or Payment)
        {
            return value is null ? "null" : new Graph().Describe([value]);
        }

        if (value is IEnumerable rows and not string)
        {
            return new Graph().Describe([.. rows.Cast<object?>()]);
        }

        return IsScalar(value) ? Scalar(value) + " (" + value.GetType().Name + ")" : new Graph().Describe([value]);
    }

    private static string Values(object entity) => entity switch
    {
        Blog blog => new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"{blog.Id}|{blog.Name}|{blog.Rating}|{blog.IsActive}|{blog.Views?.ToString(CultureInfo.InvariantCulture) ?? "null"}")
            .Append(CultureInfo.InvariantCulture, $"|{blog.Status}|{blog.CreatedAt:O}|{blog.Price:0.00}|{blog.ExternalId}|{blog.IsDeleted}|{blog.TenantId}")
            .Append(CultureInfo.InvariantCulture, $"|{blog.AuthorId?.ToString(CultureInfo.InvariantCulture) ?? "null"}")
            .ToString(),
        Author author => string.Create(CultureInfo.InvariantCulture, $"{author.Id}|{author.Name}"),
        Post post => string.Create(CultureInfo.InvariantCulture, $"{post.Id}|{post.BlogId}|{post.Title}|{post.IsDeleted}"),
        Comment comment => string.Create(CultureInfo.InvariantCulture, $"{comment.Id}|{comment.PostId}|{comment.Text}"),
        Ticket t => string.Create(
            CultureInfo.InvariantCulture,
            $"{t.Id.Value}|{t.Code}|{t.Priority}|{t.Escalated?.ToString() ?? "null"}|{t.IsOpen}|{t.IsArchived}|{t.Points?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{t.DueAt:O}|{string.Join(",", t.Watchers.Order())}|{t.Owner?.Name ?? "null"}|{string.Join(";", t.Steps)}"),
        TicketNote note => string.Create(CultureInfo.InvariantCulture, $"{note.Id}|{note.TicketId.Value}|{note.Text}"),
        Gadget g => string.Create(
            CultureInfo.InvariantCulture,
            $"{g.Id}|{g.Name}|{g.Code ?? "null"}|{g.Note ?? "null"}|{g.Price:0.00}|{g.Cost?.ToString("0.00", CultureInfo.InvariantCulture) ?? "null"}|{g.Quantity}|{g.Discount?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{g.Stock}|{g.Views}|{g.Rating:R}|{g.CreatedAt:O}|{g.ShippedAt?.ToString("O", CultureInfo.InvariantCulture) ?? "null"}|{g.IsActive}|{g.IsFeatured?.ToString() ?? "null"}|{g.Shade}|{g.CategoryId}"),
        GadgetCategory c => string.Create(CultureInfo.InvariantCulture, $"{c.Id}|{c.Name}|{c.Prefix ?? "null"}"),
        Shelter s => string.Create(CultureInfo.InvariantCulture, $"{s.Id}|{s.Name}"),
        Tag t => string.Create(CultureInfo.InvariantCulture, $"{t.Id}|{t.Name}|{t.IsHidden}"),
        Label l => string.Create(CultureInfo.InvariantCulture, $"{l.Id}|{l.Name}"),
        PostTag j => string.Create(CultureInfo.InvariantCulture, $"{j.PostId}|{j.TagId}"),
        Dictionary<string, object> bag => string.Join("|", bag.OrderBy(static p => p.Key, StringComparer.Ordinal).Select(static p => p.Key + "=" + Convert.ToString(p.Value, CultureInfo.InvariantCulture))),
        Cat c => string.Create(CultureInfo.InvariantCulture, $"{c.Id}|{c.Name}|{c.ShelterId?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{c.Lives}|{c.Color ?? "null"}|{c.ToyId?.ToString(CultureInfo.InvariantCulture) ?? "null"}"),
        Puppy p => string.Create(CultureInfo.InvariantCulture, $"{p.Id}|{p.Name}|{p.ShelterId?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{p.Breed}|{p.Color ?? "null"}|{p.AgeWeeks}"),
        Dog d => string.Create(CultureInfo.InvariantCulture, $"{d.Id}|{d.Name}|{d.ShelterId?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{d.Breed}|{d.Color ?? "null"}"),
        Toy t => string.Create(CultureInfo.InvariantCulture, $"{t.Id}|{t.Name}"),
        Collar c => string.Create(CultureInfo.InvariantCulture, $"{c.Id}|{c.DogId}|{c.Color}"),
        Customer c => string.Create(
            CultureInfo.InvariantCulture,
            $"{c.Id}|{c.Name}|{AddressValues(c.Home)}|{c.Balance.Amount:0.00} {c.Balance.Currency}|{(c.Work is { } w ? LocationValues(w) : "no work")}|phones {(c.Phones is null ? "null" : c.Phones.GetType().Name + "[" + string.Join(",", c.Phones.Select(PhoneValues)) + "]")}|{PrefsValues(c.Prefs)}|visits {(c.Visits is null ? "null" : c.Visits.GetType().Name + "[" + string.Join(",", c.Visits.Select(VisitValues)) + "]")}|labels {(c.Labels is null ? "null" : string.Join(",", c.Labels))}|scores {(c.Scores is null ? "null" : string.Join(",", c.Scores))}{ComplexJsonValues(c)}"),
        Shipment s => string.Create(CultureInfo.InvariantCulture, $"{s.Id}|{s.CustomerId}|{AddressValues(s.ShipTo)}"),
        Shelf s => string.Create(CultureInfo.InvariantCulture, $"{s.Id}|{s.Name}"),
        Publisher p => string.Create(CultureInfo.InvariantCulture, $"{p.Id}|{p.Name}"),
        Book b => string.Create(CultureInfo.InvariantCulture, $"{MediaValues(b)}|{b.Pages}|{b.Format ?? "null"}|{b.PublisherId?.ToString(CultureInfo.InvariantCulture) ?? "null"}"),
        Series s => string.Create(CultureInfo.InvariantCulture, $"{MediaValues(s)}|{s.Minutes}|{s.Format ?? "null"}|{s.Seasons}"),
        Film f => string.Create(CultureInfo.InvariantCulture, $"{MediaValues(f)}|{f.Minutes}|{f.Format ?? "null"}"),
        Invoice i => string.Create(CultureInfo.InvariantCulture, $"{i.Id}|{i.Number}"),
        CardPayment c => string.Create(CultureInfo.InvariantCulture, $"{PaymentValues(c)}|{c.Last4}|{c.Reference ?? "null"}"),
        WirePayment w => string.Create(CultureInfo.InvariantCulture, $"{PaymentValues(w)}|{w.Iban}|{w.Reference ?? "null"}|{w.Swift}"),
        BankPayment b => string.Create(CultureInfo.InvariantCulture, $"{PaymentValues(b)}|{b.Iban}|{b.Reference ?? "null"}"),
        Location l => LocationValues(l),
        Phone p => PhoneValues(p),
        Prefs p => PrefsValues(p),
        Alert a => AlertValues(a),
        Visit v => VisitValues(v),
        Device d => d.Name + " " + (d.Os ?? "null"),
        GadgetName n => string.Create(CultureInfo.InvariantCulture, $"{n.Id}|{n.Name}|{n.Quantity}"),
        ExpensiveGadget e => string.Create(CultureInfo.InvariantCulture, $"{e.Id}|{e.Name}|{e.Price:0.00}"),
        ActiveGadget a => string.Create(CultureInfo.InvariantCulture, $"{a.Id}|{a.Name}"),
        GadgetStat s => string.Create(CultureInfo.InvariantCulture, $"{s.Name}|{s.Quantity}"),
        Accessory a => string.Create(CultureInfo.InvariantCulture, $"{a.Id}|{a.Name}|{a.GadgetId}|{a.CategoryId?.ToString(CultureInfo.InvariantCulture) ?? "null"}"),
        Car c => string.Create(CultureInfo.InvariantCulture, $"{c.Id}|{c.Name}|{c.Engine?.Power}|{c.Engine?.Fuel}"),
        Bike b => string.Create(CultureInfo.InvariantCulture, $"{b.Id}|{b.Name}|{b.Gears}"),
        Driver d => string.Create(CultureInfo.InvariantCulture, $"{d.Id}|{d.Name}"),
        Store s => string.Create(CultureInfo.InvariantCulture, $"{s.Id}|{s.Name}|{(s.Office is { } o ? OfficeValues(o) : "no office")}|{(s.Dock is { } k ? LocationValues(k) : "no dock")}"),
        Office o => OfficeValues(o),
        Warranty w => string.Create(CultureInfo.InvariantCulture, $"{w.Years} {w.Vendor}"),
        Club c => string.Create(CultureInfo.InvariantCulture, $"{c.Id}|{c.Name}"),
        Member m => string.Create(CultureInfo.InvariantCulture, $"{m.Id}|{m.ClubId}|{m.Name}|{m.IsActive}"),
        Asset a => AssetValues(a),
        Pass p => PassValues(p),
        _ => throw new ArgumentException(entity.GetType().Name, nameof(entity)),
    };

    private static string AddressValues(Address? a) => a is null ? "null" : $"{a.Street}, {a.City}, {(a.Country is null ? "null" : a.Country.Code + " " + a.Country.Name)}";

    private static string MediaValues(Media m)
        => string.Create(CultureInfo.InvariantCulture, $"{m.Id}|{m.Title}|{m.Year}|{m.IsArchived}|{m.ShelfId?.ToString(CultureInfo.InvariantCulture) ?? "null"}");

    private static string PaymentValues(Payment p) => string.Create(CultureInfo.InvariantCulture, $"{p.Id}|{p.Amount:0.00}|{p.IsVoid}|{p.InvoiceId}");

    private static string LocationValues(Location l) => string.Create(CultureInfo.InvariantCulture, $"{l.City} floor {l.Floor}");

    private static string PhoneValues(Phone p) => p.Number + " " + p.Kind;

    private static string PrefsValues(Prefs? p)
        => p is null
            ? "no prefs"
            : string.Create(CultureInfo.InvariantCulture, $"prefs {p.Theme} {p.Size} alerts {(p.Alerts is null ? "null" : p.Alerts.GetType().Name + "[" + string.Join(",", p.Alerts.Select(AlertValues)) + "]")}");

    private static string AlertValues(Alert a) => a.Name + " " + a.On;

    private static string AssetValues(Asset a)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{a.GetType().Name}|{a.Id}|{a.Name}|{a.Spot.City} {a.Spot.Zone}|{string.Join(",", a.Tags)}")
            + a switch
            {
                Machine machine => string.Create(CultureInfo.InvariantCulture, $"|{machine.Power}|{(machine.Warranty is { } w ? w.Years + " " + w.Vendor : "no warranty")}"),
                Tool tool => string.Create(CultureInfo.InvariantCulture, $"|{tool.Size.Width}x{tool.Size.Height}"),
                _ => "",
            };

    private static string PassValues(Pass p)
        => string.Create(CultureInfo.InvariantCulture, $"{p.GetType().Name}|{p.Id}|{p.Price}|{p.Seat.Row}-{p.Seat.Number}|{string.Join(",", p.Codes)}")
            + p switch
            {
                RailPass rail => $"|{rail.Coach}|{rail.Route.From}>{rail.Route.To}",
                BusPass bus => string.Create(CultureInfo.InvariantCulture, $"|{bus.Line}"),
                _ => "",
            };

    private static string OfficeValues(Office o) => string.Create(CultureInfo.InvariantCulture, $"{o.City} floor {o.Floor} phone {o.Phone ?? "null"}");

    private static string VisitValues(Visit v) => string.Create(CultureInfo.InvariantCulture, $"{v.At:O} {v.Pages}{(v.Device is { } d ? " on " + d.Name + " " + (d.Os ?? "null") : "")}");

#if NET10_0_OR_GREATER
    private static string ComplexJsonValues(Customer c)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"|geo {(c.Geo is null ? "null" : $"{c.Geo.Lat:R} {c.Geo.Lng:R}")}|notes {(c.Notes is null ? "null" : string.Join(",", c.Notes.Select(static n => n.Text + " " + n.Stars)))}");
#else
    private static string ComplexJsonValues(Customer c) => "";
#endif

    /// <summary>Describes the entities reachable from the results, each once, numbered in the order they are reached.</summary>
    private sealed class Graph
    {
        private readonly Dictionary<object, int> _ids = new(ReferenceEqualityComparer.Instance);
        private readonly Queue<object> _pending = new();

        public string Describe(IReadOnlyList<object?> roots)
        {
            var lines = new List<string> { "roots " + string.Join(",", roots.Select(Value)) };
            while (_pending.TryDequeue(out var entity))
            {
                lines.Add($"{Ref(entity)} {entity.GetType().Name} {Values(entity)}{Navigations(entity)}");
            }

            return string.Join("\n", lines);
        }

        private string Navigations(object entity) => entity switch
        {
            Blog blog => $"|author={Ref(blog.Author)}|posts={Collection(blog.Posts)}",
            Author author => $"|blogs={Collection(author.Blogs)}",
            Post post => $"|blog={Ref(post.Blog)}|comments={Collection(post.Comments)}|tags={Collection(post.Tags)}|labels={Collection(post.Labels)}",
            Tag tag => $"|posts={Collection(tag.Posts)}",
            Label label => $"|posts={Collection(label.Posts)}",
            Comment comment => $"|post={Ref(comment.Post)}",
            Ticket ticket => $"|notes={Collection(ticket.Notes)}",
            TicketNote note => $"|ticket={Ref(note.Ticket)}",
            Gadget gadget => $"|category={Ref(gadget.Category)}",
            GadgetCategory category => $"|gadgets={Collection(category.Gadgets)}",
            Shelter shelter => $"|pets={Collection(shelter.Pets)}",
            Cat cat => $"|shelter={Ref(cat.Shelter)}|toy={Ref(cat.Toy)}",
            Dog dog => $"|shelter={Ref(dog.Shelter)}|collars={Collection(dog.Collars)}",
            Pet pet => $"|shelter={Ref(pet.Shelter)}",
            Collar collar => $"|dog={Ref(collar.Dog)}",
            Shipment shipment => $"|customer={Ref(shipment.Customer)}",
            Shelf shelf => $"|items={Collection(shelf.Items)}",
            Book book => $"|shelf={Ref(book.Shelf)}|publisher={Ref(book.Publisher)}",
            Media media => $"|shelf={Ref(media.Shelf)}",
            Invoice invoice => $"|payments={Collection(invoice.Payments)}",
            Payment payment => $"|invoice={Ref(payment.Invoice)}",
            Car car => $"|drivers={Collection(car.Drivers)}",
            Driver driver => $"|cars={Collection(driver.Cars)}",
            Club club => $"|members={Collection(club.Members)}",
            Member member => $"|club={Ref(member.Club)}",
            _ => "",
        };

        // A projected value: entities by reference, so shared instances show; anything else by its members. Anonymous
        // types are named by neither side, since each assembly has its own.
        private string Value(object? value) => value switch
        {
            null => "null",
            Blog or Author or Post or Comment or Ticket or TicketNote or Gadget or GadgetCategory or Shelter or Pet or Tag or Label or Toy or Collar or Customer or Shipment or Shelf or Publisher or Media or Invoice or Payment or Vehicle or Driver or Store or Club or Member or Asset or Pass => Ref(value),
            _ when IsScalar(value) => Scalar(value),
            System.Runtime.CompilerServices.ITuple tuple => "(" + string.Join(",", Enumerable.Range(0, tuple.Length).Select(i => Value(tuple[i]))) + ")",
            _ when GroupingKey(value) is { } grouping => "group " + Value(grouping.Key) + "[" + string.Join(",", grouping.Elements.Select(Value)) + "]",

            // A projected collection: its type and its elements in order.
            IEnumerable items => items.GetType().Name + "[" + string.Join(",", items.Cast<object?>().Select(Value)) + "]",
            _ => (value.GetType().Name.Contains("AnonymousType", StringComparison.Ordinal) ? "" : value.GetType().Name)
                + "{" + string.Join(",", Members(value).Select(m => m.Name + "=" + Value(m.Value))) + "}",
        };

        private string Ref(object? entity)
        {
            if (entity is null)
            {
                return "null";
            }

            if (!_ids.TryGetValue(entity, out var id))
            {
                _ids.Add(entity, id = _ids.Count + 1);
                _pending.Enqueue(entity);
            }

            return "@" + id.ToString(CultureInfo.InvariantCulture);
        }

        private string Collection<T>(IEnumerable<T>? items)
            where T : class
            => items is null ? "null" : items.GetType().Name + "[" + string.Join(",", items.Select(Ref)) + "]";
    }
}
