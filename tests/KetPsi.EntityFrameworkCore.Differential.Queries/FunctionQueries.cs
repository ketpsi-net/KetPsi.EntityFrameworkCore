// The SQL Server functions of EF.Functions, and Math.Max and Math.Min, which EF Core 11 translates to GREATEST and LEAST.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object GadgetsByDateParts(DiffDb db)
        => db.Gadgets.Where(g => EF.Functions.DateFromParts(g.CreatedAt.Year, 1, g.Quantity % 28 + 1) > new DateTime(2026, 1, 3))
            .OrderBy(g => g.Id).Select(g => g.Id).ToList();

    public static object GadgetDateTimesFromParts(DiffDb db, int hour)
        => db.Gadgets.Where(g => EF.Functions.DateTimeFromParts(2026, 1, 2, hour, 0, 0, 0) < g.CreatedAt
                && EF.Functions.DateTime2FromParts(2026, 1, 2, hour, 4, 5, 0, 0) < g.CreatedAt
                && EF.Functions.SmallDateTimeFromParts(2026, 1, 2, hour, 4) < g.CreatedAt)
            .OrderBy(g => g.Id).Select(g => new { g.Id, Day = EF.Functions.DateFromParts(g.CreatedAt.Year, g.CreatedAt.Month, 1) }).ToList();

    public static object GadgetTimesFromParts(DiffDb db)
        => db.Gadgets.Where(g => EF.Functions.TimeFromParts(g.Quantity % 24, 0, 0, 0, 0) > new TimeSpan(5, 0, 0))
            .OrderBy(g => g.Id).Select(g => new { g.Id, Time = EF.Functions.TimeFromParts(g.Stock, 30, 0, 0, 0) }).ToList();

    public static object GadgetOffsetsFromParts(DiffDb db)
        => db.Gadgets.Where(g => EF.Functions.DateTimeOffsetFromParts(2026, 1, g.Quantity % 28 + 1, 3, 4, 5, 0, 1, 0, 0) > new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero))
            .OrderBy(g => g.Id).Select(g => g.Id).ToList();

    public static object GadgetDataLengths(DiffDb db)
        => db.Gadgets.Where(g => EF.Functions.DataLength(g.Name) > 8).OrderBy(g => g.Id)
            .Select(g => new { g.Id, Name = EF.Functions.DataLength(g.Name), Note = EF.Functions.DataLength(g.Note) }).ToList();

    public static object GadgetDateAndNumberTests(DiffDb db)
        => db.Gadgets.OrderBy(g => g.Id)
            .Select(g => new { g.Id, Numeric = EF.Functions.IsNumeric(g.Code!), Date = EF.Functions.IsDate(g.Note!) }).ToList();

    public static object GadgetsNotNumeric(DiffDb db)
        => db.Gadgets.Where(g => !EF.Functions.IsNumeric(g.Code!) && !EF.Functions.IsDate(g.Name)).OrderBy(g => g.Id).Select(g => g.Id).ToList();

    public static object GadgetsCollated(DiffDb db, string name)
        => db.Gadgets.Where(g => EF.Functions.Collate(g.Name, "Latin1_General_CS_AS") == name).Select(g => g.Id).ToList();

    public static object GadgetsCollatedOrder(DiffDb db)
        => db.Gadgets.OrderBy(g => g.Id).Select(g => new { g.Id, Same = EF.Functions.Collate(g.Name, "Latin1_General_CI_AS") == "DOOM" }).ToList();

    public static object GadgetsRandom(DiffDb db)
        => db.Gadgets.Count(g => EF.Functions.Random() >= 0 && EF.Functions.Random() < 1);

    public static object GadgetsAtTimeZone(DiffDb db)
        => db.Gadgets.Where(g => EF.Functions.AtTimeZone(g.CreatedAt, "UTC") > new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero))
            .OrderBy(g => g.Id).Select(g => new { g.Id, Pacific = EF.Functions.AtTimeZone(g.CreatedAt, "Pacific Standard Time") }).ToList();

#if NET11_0_OR_GREATER
    public static object GadgetsGreatest(DiffDb db, int floor)
        => db.Gadgets.Where(g => Math.Max(g.Quantity, floor) > 4).OrderBy(g => g.Id)
            .Select(g => new { g.Id, Most = Math.Max(g.Discount ?? 0, g.Stock), Least = Math.Min(g.Price, g.Cost ?? 0m) }).ToList();

    public static object GadgetsLeastOrdered(DiffDb db)
        => db.Gadgets.OrderBy(g => Math.Min(g.Quantity, g.Stock)).ThenBy(g => g.Id).Select(g => g.Id).ToList();
#endif
}
