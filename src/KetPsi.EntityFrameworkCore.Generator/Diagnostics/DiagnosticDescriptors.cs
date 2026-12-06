using Microsoft.CodeAnalysis;

namespace KetPsi.EntityFrameworkCore.Generator.Diagnostics;

/// <summary>
/// Every diagnostic the generator reports. All are errors, so a query the generator cannot translate never falls back
/// to EF Core's runtime pipeline unnoticed; with the opt-in EF Core fallback, such a query is a KP0010 warning.
/// </summary>
internal static class DiagnosticDescriptors
{
    private const string Category = "KetPsi.EntityFrameworkCore";

    public static readonly DiagnosticDescriptor InternalError = Error(
        "KP0001",
        "Generator failure",
        "KetPsi.EntityFrameworkCore.Generator failed while analyzing this call: {0}");

    public static readonly DiagnosticDescriptor InterceptorsNotEnabled = Error(
        "KP0002",
        "Interceptors are not enabled",
        "Interceptors are not enabled for the namespace '{0}'. Add it to the InterceptorsNamespaces MSBuild property, " +
        "which the KetPsi.EntityFrameworkCore.Generator package does when it is referenced as a package.");

    public static readonly DiagnosticDescriptor QueryRunsThroughEfCore = Warning(
        "KP0010",
        "Query runs through EF Core",
        "This query runs through EF Core's runtime query pipeline, as KetPsiEfCoreFallback is on and KetPsi.EntityFrameworkCore " +
        "can't translate it: {0}: {1}");

    public static readonly DiagnosticDescriptor QueryCannotFallBack = Error(
        "KP0011",
        "Query can't fall back to EF Core",
        "KetPsi.EntityFrameworkCore can't translate this query ({0}: {1}), and EF Core runs a query in its place only when " +
        "the query is written as one expression that starts at a DbSet or Database");

    public static readonly DiagnosticDescriptor FallbackIgnoredForAot = Warning(
        "KP0012",
        "EF Core fallback ignored under Native AOT",
        "KetPsiEfCoreFallback is ignored because PublishAot is true: EF Core's runtime query pipeline needs dynamic code, " +
        "so queries KetPsi.EntityFrameworkCore can't translate stay errors");

    public static readonly DiagnosticDescriptor UnsupportedOperator = Error(
        "KP1001",
        "Query operator not supported",
        "The query operator '{0}' is not supported by KetPsi.EntityFrameworkCore");

    public static readonly DiagnosticDescriptor IncludePathNotSupported = Error(
        "KP1002",
        "Include path not supported",
        "The include path '{0}' is not supported: {1}");

    public static readonly DiagnosticDescriptor RawSqlNotSupported = Error(
        "KP1004",
        "Raw SQL result type not supported",
        "The result type '{0}' of '{1}' cannot be read: {2}");

    public static readonly DiagnosticDescriptor LambdaRequired = Error(
        "KP1005",
        "Lambda expression required",
        "The '{0}' argument of '{1}' must be a lambda expression written at the call site, not a variable or a method");

    public static readonly DiagnosticDescriptor UnsupportedOverload = Error(
        "KP1006",
        "Operator overload not supported",
        "This overload of '{0}' is not supported: {1}");

    public static readonly DiagnosticDescriptor OperatorAfterSelectNotSupported = Error(
        "KP1007",
        "Operator not supported after Select",
        "'{0}' after Select is not supported yet: {1}");

    public static readonly DiagnosticDescriptor OperatorOnGroupsNotSupported = Error(
        "KP1008",
        "Operator not supported on groups",
        "'{0}' on the groups of GroupBy is not supported yet: {1}");

    public static readonly DiagnosticDescriptor QuerySyntaxNotSupported = Error(
        "KP1009",
        "Query syntax not supported",
        "Query syntax over an entity query cannot be intercepted, so it would run through EF Core's own pipeline; write it with method syntax, such as db.Posts.Join(...).Where(...).Select(...)");

    public static readonly DiagnosticDescriptor ExpressionNotSupported = Error(
        "KP2001",
        "Expression not supported",
        "The expression '{0}' cannot be translated to SQL by KetPsi.EntityFrameworkCore. Predicates compare entity " +
        "properties, values and arithmetic on them, and combine the comparisons with !, && and ||.");

    public static readonly DiagnosticDescriptor NavigationNotSupported = Error(
        "KP2002",
        "Navigation not supported",
        "'{0}' uses a navigation, which is not supported yet");

    public static readonly DiagnosticDescriptor MethodNotSupported = Error(
        "KP2003",
        "Method or member not supported",
        "'{0}' calls a method or member that cannot be translated to SQL yet");

    public static readonly DiagnosticDescriptor DbFunctionsNotSupported = Error(
        "KP2004",
        "EF.Functions not supported",
        "'{0}' uses EF.Functions, which is not supported yet");

    public static readonly DiagnosticDescriptor CollectionNotSupported = Error(
        "KP2005",
        "Collection query not supported",
        "'{0}' queries a related collection in a way that is not supported yet: Any, All, Count, LongCount, Sum, " +
        "Average, Min and Max of a collection of the queried entity are translated");

    public static readonly DiagnosticDescriptor MemberComparisonNotSupported = Error(
        "KP2006",
        "Property comparison not supported",
        "'{0}' compares two entity properties, which is not supported yet");

    public static readonly DiagnosticDescriptor ValueNotSupported = Error(
        "KP2007",
        "Value not supported",
        "The value '{0}' cannot be computed by generated code: it can use constants, variables and the members, methods " +
        "and types the same assembly can access, but not lambdas, anonymous types or the enclosing instance's methods. " +
        "Compute it into a local variable before the query.");

    public static readonly DiagnosticDescriptor OrderKeyNotSupported = Error(
        "KP2008",
        "Order key not supported",
        "The order key '{0}' must be a property of the entity or of a reference navigation, or a value computed from them, " +
        "such as x => x.Name, x => x.Blog.Name or x => x.Price * x.Quantity");

    public static readonly DiagnosticDescriptor ProjectionNotSupported = Error(
        "KP2009",
        "Projection not supported",
        "The projection '{0}' is not supported yet: {1}");

    public static readonly DiagnosticDescriptor GroupKeyNotSupported = Error(
        "KP2010",
        "GroupBy key not supported",
        "The GroupBy key '{0}' is not supported yet: {1}");

    public static readonly DiagnosticDescriptor GroupExpressionNotSupported = Error(
        "KP2011",
        "Group expression not supported",
        "'{0}' cannot be translated from the groups yet: {1}");

    public static readonly DiagnosticDescriptor JoinNotSupported = Error(
        "KP2012",
        "Join not supported",
        "'{0}' cannot be joined yet: {1}");

    public static readonly DiagnosticDescriptor SetterNotSupported = Error(
        "KP2013",
        "ExecuteUpdate setter not supported",
        "'{0}' cannot be translated as a setter of ExecuteUpdate yet: {1}");

    public static readonly DiagnosticDescriptor PropertyTypeNotSupported = Error(
        "KP3001",
        "Property type not supported",
        "The property '{0}.{1}' has the type '{2}', which KetPsi.EntityFrameworkCore cannot read yet. " +
        "Mark it [NotMapped] if EF Core does not map it.");

    public static readonly DiagnosticDescriptor ValueConverterNotSupported = Error(
        "KP3002",
        "Value converter not supported",
        "'{0}' configures a value converter KetPsi.EntityFrameworkCore cannot read yet: {1}");

    public static readonly DiagnosticDescriptor OwnedOrComplexNotSupported = Error(
        "KP3003",
        "Owned, complex or JSON mapping not supported",
        "'{0}' configures an owned type, a complex type or a JSON column that KetPsi.EntityFrameworkCore does not support yet");

    public static readonly DiagnosticDescriptor QueryFilterNotTranslatable = Error(
        "KP3005",
        "Query filter not translatable",
        "The query filter cannot be translated at build time: {0}");

    public static readonly DiagnosticDescriptor EntityNotConstructible = Error(
        "KP3004",
        "Entity cannot be constructed",
        "The entity type '{0}' needs a non-abstract class with a parameterless constructor, accessible to the generated " +
        "code when the entity has init-only properties");

    private static DiagnosticDescriptor Error(string id, string title, string messageFormat)
        => new(id, title, messageFormat, Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static DiagnosticDescriptor Warning(string id, string title, string messageFormat)
        => new(id, title, messageFormat, Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);
}
