using System.ComponentModel;

namespace KetPsi.EntityFrameworkCore.Infrastructure.Templates;

/// <summary>
/// The element of a group whose element selector computes one value, such as <c>x.Rating * factor</c>, in a condition,
/// ordering or aggregate over the group's rows: the value the <c>GroupBy</c> computes, with the variables it captured.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class GroupElementValueTemplate : ValueTemplate
{
    /// <summary>Creates the template.</summary>
    public GroupElementValueTemplate()
        : base(valueCount: 0)
    {
    }
}
