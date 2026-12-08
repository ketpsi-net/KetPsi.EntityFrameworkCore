using System.ComponentModel;

namespace KetPsi.EntityFrameworkCore.Infrastructure;

/// <summary>
/// Names a class a value converter of the assembly's model stores in a column, such as a value object converted to a
/// string: the generator of a project that queries the model reads properties of that type as columns, not as
/// navigations. The generator writes it; it is not meant to be used directly.
/// </summary>
/// <param name="type">The converted class.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class KetPsiConvertedTypeAttribute(Type type) : Attribute
{
    /// <summary>The converted class.</summary>
    public Type Type { get; } = type;
}
