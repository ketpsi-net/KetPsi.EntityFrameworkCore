// Table-per-type and table-per-concrete-type hierarchies with complex, owned and primitive collection members.
#if NET11_0_OR_GREATER
using Microsoft.EntityFrameworkCore;
#endif

namespace KetPsi.EntityFrameworkCore.Differential;

#if NET11_0_OR_GREATER
public static partial class Queries
{
    public static object AssetsOfHierarchy(DiffDb db)
        => db.Assets.AsNoTracking().OrderBy(a => a.Id).ToList();

    public static object AssetsTracked(DiffDb db)
        => db.Assets.Where(a => a.Spot.City == "Oslo" || a.Tags.Count > 1).OrderBy(a => a.Id).ToList();

    public static object MachinesWithWarranty(DiffDb db, int years)
        => db.Machines.AsNoTracking().Where(m => m.Warranty!.Years >= years).OrderBy(m => m.Id).ToList();

    public static object AssetSpots(DiffDb db)
        => db.Assets.OrderBy(a => a.Spot.Zone).ThenBy(a => a.Id).Select(a => new { a.Id, a.Spot.City, Tags = a.Tags.Count }).ToList();

    public static object ToolsBySize(DiffDb db)
        => db.Assets.OfType<Tool>().AsNoTracking().Where(t => t.Size.Height > 10).OrderBy(t => t.Id).ToList();

    public static object AssetsWithTag(DiffDb db, string tag)
        => db.Assets.AsNoTracking().Where(a => a.Tags.Contains(tag)).OrderBy(a => a.Id).Select(a => a.Name).ToList();

    public static object PassesOfHierarchy(DiffDb db)
        => db.Passes.AsNoTracking().OrderBy(p => p.Id).ToList();

    public static object PassesTracked(DiffDb db)
        => db.Passes.Where(p => p.Seat.Row > 1).OrderBy(p => p.Id).ToList();

    public static object RailPassRoutes(DiffDb db)
        => db.RailPasses.AsNoTracking().Where(r => r.Route.From != "x").OrderBy(r => r.Id).Select(r => new { r.Id, r.Route.To, r.Seat.Number, Codes = r.Codes.Count }).ToList();

    public static object PassesWithCode(DiffDb db, int code)
        => db.Passes.AsNoTracking().Where(p => p.Codes.Contains(code)).OrderBy(p => p.Id).Select(p => p.Id).ToList();
}
#endif
