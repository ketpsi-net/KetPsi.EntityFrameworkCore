// The EF.Functions EF Core translates that the other query files don't cover: DateDiffMicrosecond and
// DateDiffNanosecond, PatIndex, Greatest and Least (which EF Core 11 translates, as Math.Max and Math.Min), and the
// statistical aggregates of groups.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object GadgetFineDiffs(DiffDb db)
        => db.Gadgets.Where(g => EF.Functions.DateDiffMicrosecond(g.CreatedAt, g.CreatedAt.AddMilliseconds(5)) == 5000)
            .OrderBy(g => g.Id)
            .Select(g => new { g.Id, Nano = EF.Functions.DateDiffNanosecond(g.CreatedAt, g.CreatedAt.AddMilliseconds(1)) }).ToList();

    public static object GadgetPatterns(DiffDb db)
        => db.Gadgets.Where(g => EF.Functions.PatIndex("%a%", g.Name) > 0).OrderBy(g => g.Id)
            .Select(g => new { g.Id, At = EF.Functions.PatIndex("%[0-9]%", g.Name) }).ToList();

#if NET11_0_OR_GREATER
    public static object GadgetExtremes(DiffDb db, int floor)
        => db.Gadgets.Where(g => EF.Functions.Greatest(g.Quantity, floor) > floor).OrderBy(g => g.Id)
            .Select(g => new { g.Id, Most = EF.Functions.Greatest(g.Quantity, g.Stock, 5), Least = EF.Functions.Least(g.Price, g.Cost ?? 0m) }).ToList();
#endif

    public static object GadgetStatistics(DiffDb db)
        => db.Gadgets.GroupBy(g => g.Quantity % 2)
            .Select(g => new
            {
                g.Key,
                Deviation = EF.Functions.StandardDeviationSample(g.Select(x => x.Price)),
                PopulationDeviation = EF.Functions.StandardDeviationPopulation(g.Select(x => (double)x.Quantity)),
                Variance = EF.Functions.VarianceSample(g.Select(x => x.Views)),
                PopulationVariance = EF.Functions.VariancePopulation(g.Select(x => x.Price)),
            })
            .OrderBy(x => x.Key).ToList();
}
