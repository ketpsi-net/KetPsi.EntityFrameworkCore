using System.Globalization;
using KetPsi.EntityFrameworkCore.Generator.Diagnostics;
using KetPsi.EntityFrameworkCore.Generator.Model;
using Microsoft.CodeAnalysis.Diagnostics;

namespace KetPsi.EntityFrameworkCore.Generator.Discovery;

/// <summary>
/// The opt-in EF Core fallback: with <c>KetPsiEfCoreFallback</c> set, a query the generator can't translate runs
/// through EF Core's runtime pipeline as a whole, none of its calls intercepted, with a warning instead of an error.
/// Native AOT builds ignore it, as EF Core's pipeline needs dynamic code.
/// </summary>
internal static class EfCoreFallback
{
    internal const string SettingsProperty = "build_property.KetPsiEfCoreFallbackSettings";

    // Set by the package's targets as "settings:fallback=<KetPsiEfCoreFallback>,aot=<PublishAot>": the analyzer config
    // drops everything from a ';' or '#' as a comment, so the parts are separated by ',' and prefixed.
    private const string SettingsPrefix = "settings:";

    /// <summary>Reads the fallback switch and whether the project publishes with Native AOT.</summary>
    public static FallbackOptions ReadOptions(AnalyzerConfigOptions options)
    {
        if (!options.TryGetValue(SettingsProperty, out var value) || !value.StartsWith(SettingsPrefix, StringComparison.Ordinal))
        {
            return new FallbackOptions(Requested: false, PublishAot: false);
        }

        var requested = false;
        var publishAot = false;
        foreach (var part in value.Substring(SettingsPrefix.Length).Split(','))
        {
            var separator = part.IndexOf('=');
            if (separator < 0)
            {
                continue;
            }

            var isTrue = string.Equals(part.Substring(separator + 1).Trim(), "true", StringComparison.OrdinalIgnoreCase);
            switch (part.Substring(0, separator).Trim())
            {
                case "fallback":
                    requested = isTrue;
                    break;
                case "aot":
                    publishAot = isTrue;
                    break;
            }
        }

        return new FallbackOptions(requested, publishAot);
    }

    /// <summary>
    /// Leaves each query that has a translation diagnostic to EF Core when the fallback is on: every call of a query
    /// that starts at a <c>DbSet</c> is left as it is, and the diagnostic becomes KP0010; a query that doesn't start at
    /// one reports KP0011 instead. Without the fallback the sites are returned as they are.
    /// </summary>
    public static EquatableArray<CallSite> Apply(EquatableArray<CallSite> sites, FallbackOptions options)
    {
        if (!options.Enabled)
        {
            return sites;
        }

        var fallingBack = new HashSet<LocationInfo>(sites
            .Where(static s => IsTranslationDiagnostic(s.Diagnostic) && s.Chain is { IsRooted: true })
            .Select(static s => s.Chain!.Top));

        return sites.Select(site => site switch
        {
            { Chain: { } chain } when fallingBack.Contains(chain.Top) => site with
            {
                Operator = null,
                Diagnostic = IsTranslationDiagnostic(site.Diagnostic)
                    ? DiagnosticInfo.Create(DiagnosticDescriptors.QueryRunsThroughEfCore, site.Diagnostic!.Location, site.Diagnostic.Descriptor.Id, Message(site.Diagnostic))
                    : site.Diagnostic,
            },
            { Diagnostic: { } diagnostic } when IsTranslationDiagnostic(diagnostic) => site with
            {
                Diagnostic = DiagnosticInfo.Create(DiagnosticDescriptors.QueryCannotFallBack, diagnostic.Location, diagnostic.Descriptor.Id, Message(diagnostic)),
            },
            _ => site,
        }).ToEquatableArray();
    }

    // Diagnostics about the query itself, KP1xxx and KP2xxx, which EF Core can run instead; KP0xxx are about the
    // build and KP3xxx about the model, which every query needs.
    private static bool IsTranslationDiagnostic(DiagnosticInfo? diagnostic)
        => diagnostic?.Descriptor.Id is { Length: 6 } id
            && (id.StartsWith("KP1", StringComparison.Ordinal) || id.StartsWith("KP2", StringComparison.Ordinal));

    private static string Message(DiagnosticInfo diagnostic)
        => string.Format(CultureInfo.InvariantCulture, diagnostic.Descriptor.MessageFormat.ToString(CultureInfo.InvariantCulture), [.. diagnostic.MessageArgs]);
}

/// <summary>The EF Core fallback's settings.</summary>
/// <param name="Requested">Whether the project sets <c>KetPsiEfCoreFallback</c>.</param>
/// <param name="PublishAot">Whether the project publishes with Native AOT, which turns the fallback off.</param>
internal sealed record FallbackOptions(bool Requested, bool PublishAot)
{
    public bool Enabled => Requested && !PublishAot;

    /// <summary>Whether the switch is set but ignored, which KP0012 reports.</summary>
    public bool IgnoredForAot => Requested && PublishAot;
}
