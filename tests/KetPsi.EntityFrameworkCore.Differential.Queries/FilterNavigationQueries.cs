// Query filters that read through navigations, which EF Core expands: a required navigation as an inner join, an optional
// one as a left join, each with its target's own filters.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object AccessoriesFiltered(DiffDb db)
        => db.Accessories.OrderBy(a => a.Id).ToList();

    public static object AccessoriesFilteredCount(DiffDb db)
        => new { Filtered = db.Accessories.Count(), All = db.Accessories.IgnoreQueryFilters().Count() };

    public static object AccessoriesWithGadgets(DiffDb db)
        => db.Accessories.AsNoTracking().Include(a => a.Gadget).Include(a => a.Category).OrderBy(a => a.Id).ToList();

    public static object GadgetsJoinedToAccessories(DiffDb db)
        => db.Gadgets.Join(db.Accessories, g => g.Id, a => a.GadgetId, (g, a) => new { g.Name, Accessory = a.Name }).OrderBy(x => x.Accessory).ToList();

    public static object AccessoryNamesWhere(DiffDb db, string prefix)
        => db.Accessories.Where(a => a.Name.StartsWith(prefix)).Select(a => new { a.Id, Gadget = a.Gadget.Name }).ToList();

    public static object AccessoriesDeleted(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var deleted = db.Accessories.ExecuteDelete();
            return new { Deleted = deleted, Left = db.Accessories.IgnoreQueryFilters().Count() };
        }
        finally
        {
            transaction.Rollback();
        }
    }
}
