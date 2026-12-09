using System.ComponentModel;

namespace KetPsi.EntityFrameworkCore.Infrastructure.Templates;

/// <summary>
/// A part of the group's key in a count predicate over its rows, written as the query groups by it: a computed key that
/// reads a variable, such as <c>x.Rating + offset</c>, whose value only the interceptor of the GroupBy captures.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class GroupKeyValueTemplate : ValueTemplate
{
    /// <summary>Creates the template.</summary>
    public GroupKeyValueTemplate(int keyIndex)
        : base(valueCount: 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(keyIndex);

        KeyIndex = keyIndex;
    }

    /// <summary>The part of the key, in the order of the key's members.</summary>
    public int KeyIndex { get; }
}
