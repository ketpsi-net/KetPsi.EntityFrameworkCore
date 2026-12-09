using System.ComponentModel;

namespace KetPsi.EntityFrameworkCore.Infrastructure.Templates;

/// <summary>
/// A method or member of a value, such as <c>x.Name.ToUpper()</c>, <c>x.Name.Length</c> or <c>x.CreatedAt.Year</c>, or a
/// static function, such as <c>Math.Abs(x.Score)</c> or <c>DateTime.Now</c>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class FunctionValueTemplate : ValueTemplate
{
    /// <summary>Creates the template.</summary>
    /// <param name="function">The function.</param>
    /// <param name="arguments">The value the function is called on, then its arguments, as <see cref="ValueFunction"/> lists them.</param>
    public FunctionValueTemplate(ValueFunction function, params ValueTemplate[] arguments)
        : base(MaxValueCount(arguments ?? []))
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!Enum.IsDefined(function))
        {
            throw new ArgumentOutOfRangeException(nameof(function), function, message: null);
        }

        var (min, max) = function switch
        {
            ValueFunction.Substring => (2, 3),
            ValueFunction.Replace => (3, 3),
            ValueFunction.IndexOf => (2, 2),
            ValueFunction.Now or ValueFunction.UtcNow or ValueFunction.Today => (0, 0),
            ValueFunction.Round => (1, 2),
            >= ValueFunction.AddYears and <= ValueFunction.AddMilliseconds => (2, 2),
            >= ValueFunction.DateDiffYear and <= ValueFunction.DateDiffMillisecond => (2, 2),
            ValueFunction.DateDiffMicrosecond or ValueFunction.DateDiffNanosecond or ValueFunction.PatIndex => (2, 2),
            ValueFunction.Pow or ValueFunction.Atan2 => (2, 2),
            ValueFunction.Greatest or ValueFunction.Least => (1, 254),
            ValueFunction.Collate or ValueFunction.AtTimeZone => (2, 2),
            ValueFunction.VectorDistance => (3, 3),
            ValueFunction.DateFromParts => (3, 3),
            ValueFunction.DateTimeFromParts => (7, 7),
            ValueFunction.DateTime2FromParts => (8, 8),
            ValueFunction.DateTimeOffsetFromParts => (10, 10),
            ValueFunction.SmallDateTimeFromParts or ValueFunction.TimeFromParts => (5, 5),
            ValueFunction.Random => (0, 0),
            ValueFunction.FullTextContains or ValueFunction.FreeText => (2, 3),
            _ => (1, 1),
        };

        if (arguments.Length < min || arguments.Length > max)
        {
            throw new ArgumentException(function + " takes " + (min == max ? min.ToString(System.Globalization.CultureInfo.InvariantCulture) : min + " or " + max) + " argument(s).", nameof(arguments));
        }

        foreach (var argument in arguments)
        {
            ArgumentNullException.ThrowIfNull(argument, nameof(arguments));
        }

        Function = function;
        Arguments = arguments;
    }

    /// <summary>The function.</summary>
    public ValueFunction Function { get; }

    /// <summary>The value the function is called on, then its arguments.</summary>
    public IReadOnlyList<ValueTemplate> Arguments { get; }
}
