// ExecuteUpdate, run in a transaction that is rolled back: the rows updated and the table after the update. The same
// source compiles against EF Core 9, which takes the setters as an expression, and EF Core 10 and 11, which take a
// delegate; KetPsi translates the first at build time and records the second's SetProperty calls when it runs.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object UpdateGadgetNames(DiffDb db)
        => Updated(db, () => db.Gadgets.Where(g => g.Quantity > 2).ExecuteUpdate(s => s.SetProperty(g => g.Name, "x")));

    public static object UpdateGadgetNotes(DiffDb db, string? note)
        => Updated(db, () => db.Gadgets.Where(g => g.Id <= 2).ExecuteUpdate(s => s.SetProperty(g => g.Note, note)));

    public static object UpdateGadgetsComputed(DiffDb db)
        => Updated(db, () => db.Gadgets.ExecuteUpdate(s => s.SetProperty(g => g.Quantity, g => g.Quantity + 1).SetProperty(g => g.Price, g => g.Price * 2)));

    public static object UpdateGadgetsWithCaptures(DiffDb db, int bonus)
        => Updated(db, () => db.Gadgets.Where(g => g.Quantity >= bonus).ExecuteUpdate(s => s.SetProperty(g => g.Stock, g => (short)(g.Stock + bonus))));

    public static object UpdateGadgetsCoalesceAndConditional(DiffDb db)
        => Updated(db, () => db.Gadgets.ExecuteUpdate(s => s
            .SetProperty(g => g.Note, g => g.Note ?? "none")
            .SetProperty(g => g.Code, g => g.Quantity > 5 ? "big" : "small")));

    public static object UpdateGadgetsStringMethods(DiffDb db)
        => Updated(db, () => db.Gadgets.ExecuteUpdate(s => s.SetProperty(g => g.Name, g => g.Name.Trim().ToUpper() + "!")));

    public static object UpdateGadgetsDates(DiffDb db, int days)
        => Updated(db, () => db.Gadgets.ExecuteUpdate(s => s
            .SetProperty(g => g.CreatedAt, g => g.CreatedAt.AddDays(days))
            .SetProperty(g => g.ShippedAt, g => g.ShippedAt!.Value.AddHours(1.5))));

    public static object UpdateGadgetsMath(DiffDb db)
        => Updated(db, () => db.Gadgets.ExecuteUpdate(s => s
            .SetProperty(g => g.Price, g => Math.Round(g.Price * 1.15m, 1))
            .SetProperty(g => g.Rating, g => Math.Floor(g.Rating) + Math.Abs(g.Rating - 3))));

    public static object UpdateGadgetsOfCategory(DiffDb db)
        => Updated(db, () => db.Gadgets.Where(g => g.Category.Name.StartsWith("B")).ExecuteUpdate(s => s.SetProperty(g => g.Quantity, 0)));

    public static object UpdateGadgetsPaged(DiffDb db)
        => Updated(db, () => db.Gadgets.OrderBy(g => g.Id).Skip(1).Take(2).ExecuteUpdate(s => s.SetProperty(g => g.Discount, g => g.Quantity)));

    public static object UpdateGadgetsTopByPrice(DiffDb db)
        => Updated(db, () => db.Gadgets.OrderByDescending(g => g.Price).ThenBy(g => g.Id).Take(2).ExecuteUpdate(s => s.SetProperty(g => g.Discount, (int?)null)));

    public static object UpdateGadgetShades(DiffDb db)
        => Updated(db, () => db.Gadgets.ExecuteUpdate(s => s.SetProperty(g => g.Shade, g => g.IsActive ? Shade.Retired : Shade.Draft).SetProperty(g => g.IsActive, g => !g.IsActive)));

    public static object UpdateGadgetsNoRows(DiffDb db)
        => Updated(db, () => db.Gadgets.Where(g => g.Id > 1000).ExecuteUpdate(s => s.SetProperty(g => g.Name, "none")));

    public static object UpdateGadgetsSameColumnTwice(DiffDb db)
        => Updated(db, () => db.Gadgets.ExecuteUpdate(s => s.SetProperty(g => g.Quantity, 1).SetProperty(g => g.Quantity, 2)));

    public static Task<object> UpdateGadgetsAsync(DiffDb db)
        => UpdatedAsync(db, () => db.Gadgets.Where(g => g.Id == 2).ExecuteUpdateAsync(s => s.SetProperty(g => g.Name, "async")));

    public static object UpdateTrackedGadget(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var tracked = db.Gadgets.Single(g => g.Id == 1);
            var updated = db.Gadgets.ExecuteUpdate(s => s.SetProperty(g => g.Quantity, 99));
            return new { Updated = updated, Tracked = tracked.Quantity, Stored = db.Gadgets.AsNoTracking().Where(g => g.Id == 1).Select(g => g.Quantity).Single() };
        }
        finally
        {
            transaction.Rollback();
        }
    }

    public static object UpdateTicketsConverted(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var updated = db.Tickets.Where(t => t.Priority != Priority.High).ExecuteUpdate(s => s
                .SetProperty(t => t.Priority, Priority.High)
                .SetProperty(t => t.IsOpen, false)
                .SetProperty(t => t.Code, "upd"));
            return new { Updated = updated, Tickets = db.Tickets.IgnoreQueryFilters().AsNoTracking().OrderBy(t => t.Code).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }

    // ExecuteUpdate after Select and Join sets the entities the projection selects, through its members, as EF Core does;
    // a setter of a referenced entity updates that entity's table.
    public static object UpdateGadgetsThroughProjection(DiffDb db)
        => UpdatedWithCategories(db, () => db.Gadgets.Select(g => new { g, g.Category })
            .Where(x => x.Category.Name.StartsWith("G"))
            .ExecuteUpdate(s => s.SetProperty(x => x.g.Note, x => x.Category.Name).SetProperty(x => x.g.Quantity, x => x.g.Quantity + 1)));

    // A member the projection computes is read by the setters and the filter, computed again where they read it.
    public static object UpdateGadgetsFromComputedMember(DiffDb db, int factor)
        => UpdatedWithCategories(db, () => db.Gadgets.Select(g => new { g, Doubled = g.Quantity * factor })
            .Where(x => x.Doubled > 4)
            .ExecuteUpdate(s => s.SetProperty(x => x.g.Quantity, x => x.Doubled)));

    public static object UpdateNullForgiving(DiffDb db, string suffix)
        => Updated(db, () => db.Gadgets.Where(g => g.Code != null).ExecuteUpdate(s => s.SetProperty(g => g.Note!, g => g.Code! + suffix)));

    public static object UpdateCategoriesThroughProjection(DiffDb db, string suffix)
        => UpdatedWithCategories(db, () => db.Gadgets.Where(g => g.Quantity > 2).Select(g => g.Category).ExecuteUpdate(s => s.SetProperty(c => c.Name, c => c.Name + suffix)));

    public static object UpdateCategoriesFromGadgets(DiffDb db)
        => UpdatedWithCategories(db, () => db.Gadgets.Select(g => new { g, g.Category }).Where(x => x.g.Id == 3)
            .ExecuteUpdate(s => s.SetProperty(x => x.Category.Prefix, x => x.g.Code)));

    public static object UpdateGadgetsThroughJoin(DiffDb db)
        => UpdatedWithCategories(db, () => db.Gadgets.Join(db.GadgetCategories, g => g.CategoryId, c => c.Id, (g, c) => new { g, c })
            .ExecuteUpdate(s => s.SetProperty(x => x.g.Code, x => x.c.Prefix)));

    public static object UpdateCategoriesThroughJoin(DiffDb db)
        => UpdatedWithCategories(db, () => db.Gadgets.Join(db.GadgetCategories, g => g.CategoryId, c => c.Id, (g, c) => new { g, c })
            .Where(x => x.g.Quantity > 5)
            .ExecuteUpdate(s => s.SetProperty(x => x.c.Prefix, "J")));

    public static Task<object> UpdateGadgetsThroughJoinAsync(DiffDb db)
        => UpdatedWithCategoriesAsync(db, () => db.Gadgets.Join(db.GadgetCategories, g => g.CategoryId, c => c.Id, (g, c) => new { g, c })
            .Where(x => x.c.Name == "Books")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.g.Name, "joined")));

    // ExecuteDelete after Select of an entity deletes that entity's rows; the gadgets of a deleted category cascade.
    public static object DeleteCategoriesThroughProjection(DiffDb db)
        => UpdatedWithCategories(db, () => db.Gadgets.Where(g => g.Quantity > 10).Select(g => g.Category).ExecuteDelete());

    public static Task<object> DeleteCategoriesThroughProjectionAsync(DiffDb db)
        => UpdatedWithCategoriesAsync(db, () => db.Gadgets.Where(g => g.Name == "Zork").Select(g => g.Category).ExecuteDeleteAsync());

#if NET10_0_OR_GREATER
    // EF Core 10 and later set a property through a reference navigation, which EF Core 9 can't translate.
    public static object UpdateCategoriesThroughNavigation(DiffDb db)
        => UpdatedWithCategories(db, () => db.Gadgets.Where(g => g.Quantity > 2).ExecuteUpdate(s => s.SetProperty(g => g.Category.Prefix, g => g.Name)));

    public static object UpdateAuthorsThroughNavigation(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var updated = db.Blogs.Where(b => b.Rating > 1).ExecuteUpdate(s => s.SetProperty(b => b.Author!.Name, b => b.Name));
            return new { Updated = updated, Authors = db.Authors.AsNoTracking().OrderBy(a => a.Id).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }

    public static object UpdateGadgetsConditionally(DiffDb db, bool flag)
        => Updated(db, () => db.Gadgets.ExecuteUpdate(s =>
        {
            s.SetProperty(g => g.Stock, (short)7);
            if (flag)
            {
                s.SetProperty(g => g.Note, g => g.Name);
            }
        }));
#endif

    // The rows written, then every gadget and category, the hidden one included, as the statement left them.
    private static object UpdatedWithCategories(DiffDb db, Func<int> write)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var written = write();
            return new
            {
                Written = written,
                Gadgets = db.Gadgets.AsNoTracking().OrderBy(g => g.Id).ToList(),
                Categories = db.GadgetCategories.IgnoreQueryFilters().AsNoTracking().OrderBy(c => c.Id).ToList(),
            };
        }
        finally
        {
            transaction.Rollback();
        }
    }

    private static async Task<object> UpdatedWithCategoriesAsync(DiffDb db, Func<Task<int>> write)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var written = await write();
            return new
            {
                Written = written,
                Gadgets = await db.Gadgets.AsNoTracking().OrderBy(g => g.Id).ToListAsync(),
                Categories = await db.GadgetCategories.IgnoreQueryFilters().AsNoTracking().OrderBy(c => c.Id).ToListAsync(),
            };
        }
        finally
        {
            await transaction.RollbackAsync();
        }
    }

    // The rows updated, then every gadget as the update left it.
    private static object Updated(DiffDb db, Func<int> update)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var updated = update();
            return new { Updated = updated, Gadgets = db.Gadgets.AsNoTracking().OrderBy(g => g.Id).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }

    private static async Task<object> UpdatedAsync(DiffDb db, Func<Task<int>> update)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var updated = await update();
            return new { Updated = updated, Gadgets = await db.Gadgets.AsNoTracking().OrderBy(g => g.Id).ToListAsync() };
        }
        finally
        {
            await transaction.RollbackAsync();
        }
    }
}
