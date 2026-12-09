using System.ComponentModel;

namespace KetPsi.EntityFrameworkCore.Infrastructure.Templates;

/// <summary>
/// <c>x.Visits[i].Pages</c>, <c>x.Visits.ElementAt(i).Pages</c> or <c>x.Labels[i]</c>: a value of an element of a
/// collection stored as JSON, read by its index with <c>JSON_VALUE</c>, as EF Core reads it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class JsonElementValueTemplate : ValueTemplate
{
    /// <summary>Creates the template.</summary>
    /// <param name="collectionPath">The collection's path, such as <c>Visits</c> or <c>Prefs.Alerts</c>.</param>
    /// <param name="index">The element's index.</param>
    /// <param name="memberPath">The member read from the element, such as <c>Pages</c>; empty for the element itself.</param>
    public JsonElementValueTemplate(string collectionPath, ValueTemplate index, string memberPath)
        : base(index?.ValueCount ?? 0)
    {
        ArgumentException.ThrowIfNullOrEmpty(collectionPath);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(memberPath);

        CollectionPath = collectionPath;
        Index = index;
        MemberPath = memberPath;
    }

    // The template the runtime resolves against the model: the document's column and the element's place in it.
    internal JsonElementValueTemplate(string collectionPath, ValueTemplate index, string memberPath, string containerName, string prefix, string suffix, string storeType, Type clrType)
        : this(collectionPath, index, memberPath)
    {
        ContainerName = containerName;
        Prefix = prefix;
        Suffix = suffix;
        StoreType = storeType;
        ClrType = clrType;
    }

    /// <summary>The collection's path.</summary>
    public string CollectionPath { get; }

    /// <summary>The element's index.</summary>
    public ValueTemplate Index { get; }

    /// <summary>The member read from the element; empty for the element itself.</summary>
    public string MemberPath { get; }

    internal string? ContainerName { get; }

    internal string Prefix { get; } = "";

    internal string Suffix { get; } = "";

    internal string StoreType { get; } = "";

    internal Type? ClrType { get; }
}
