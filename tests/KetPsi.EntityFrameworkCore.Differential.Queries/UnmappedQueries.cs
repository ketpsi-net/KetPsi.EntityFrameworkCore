// Entities not mapped to a table: read from a view, SQL or a table-valued function, as EF Core reads them.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object GadgetNamesOfView(DiffDb db, int min)
        => db.GadgetNames.Where(v => v.Quantity > min).OrderBy(v => v.Id).ToList();

    public static object GadgetNamesOfViewProjected(DiffDb db)
        => db.GadgetNames.OrderByDescending(v => v.Quantity).Select(v => new { v.Name, Big = v.Quantity > 5 }).ToList();

    public static object ExpensiveGadgetsOfSql(DiffDb db)
        => db.ExpensiveGadgets.AsNoTracking().OrderBy(g => g.Name).ToList();

    public static object ExpensiveGadgetCount(DiffDb db, decimal price)
        => db.ExpensiveGadgets.Count(g => g.Price > price);

    public static object ActiveGadgetsOfFunction(DiffDb db)
        => db.ActiveGadgets.OrderBy(a => a.Id).ToList();

    public static object GadgetsOfFunction(DiffDb db, int min, string prefix)
        => db.GadgetsOver(min, prefix).AsNoTracking().OrderBy(g => g.Id).ToList();

    public static object GadgetsOfFunctionTracked(DiffDb db)
        => db.GadgetsOver(0, "").Where(g => g.Price > 5m).OrderByDescending(g => g.Price).ToList();

    public static object GadgetsOfFunctionProjected(DiffDb db, int min)
        => db.GadgetsOver(min, "").Where(g => g.Category.Name != "x").OrderBy(g => g.Name).Select(g => new { g.Id, g.Name, Category = g.Category.Name }).ToList();

    public static object GadgetsOfFunctionCount(DiffDb db, int min)
        => db.GadgetsOver(min, "D").Count();

    public static object GadgetsOfFunctionInVariable(DiffDb db)
    {
        var gadgets = db.GadgetsOver(2, "");
        return gadgets.AsNoTracking().OrderBy(g => g.Id).Select(g => g.Name).ToList();
    }

    public static object GadgetStatsOfKeylessView(DiffDb db)
        => db.GadgetStats.Where(s => s.Quantity > 1).OrderBy(s => s.Name).ToList();

    public static object GadgetsJoinedToSql(DiffDb db)
        => db.Gadgets.Join(db.ExpensiveGadgets, g => g.Id, e => e.Id, (g, e) => new { g.Id, e.Name, e.Price }).OrderBy(x => x.Id).ToList();

#if !NET10_0_OR_GREATER
    // EF Core 9 writes through a view; EF Core 10 and later reject it.
    public static object GadgetNamesOfViewDeleted(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var deleted = db.GadgetNames.Where(v => v.Quantity == 0).ExecuteDelete();
            return new { Deleted = deleted, Left = db.Gadgets.AsNoTracking().Count() };
        }
        finally
        {
            transaction.Rollback();
        }
    }
#endif
}
