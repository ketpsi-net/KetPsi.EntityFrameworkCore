// Owned types in a table of their own (OwnsOne with ToTable), joined by the owner's key as EF Core joins them, and an
// owned type its owners' rows share.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object Stores(DiffDb db) => db.Stores.AsNoTracking().OrderBy(s => s.Id).ToList();

    public static object StoresTracked(DiffDb db) => db.Stores.OrderBy(s => s.Id).ToList();

    public static List<int> StoresAbove(DiffDb db, int floor) => db.Stores.Where(s => s.Office!.Floor > floor).Select(s => s.Id).ToList();

    public static List<int> StoresWithoutOffice(DiffDb db) => db.Stores.Where(s => s.Office == null).Select(s => s.Id).ToList();

    public static List<int> StoresWithOffice(DiffDb db) => db.Stores.Where(s => s.Office != null).OrderBy(s => s.Id).Select(s => s.Id).ToList();

    public static object StoreOfficeCities(DiffDb db) => db.Stores.OrderBy(s => s.Id).Select(s => new { s.Id, s.Office!.City, Phone = s.Office.Phone }).ToList();

    public static object StoreOffices(DiffDb db) => db.Stores.AsNoTracking().OrderBy(s => s.Id).Select(s => new { s.Id, s.Office }).ToList();

    public static List<int> StoresByOfficeFloor(DiffDb db) => db.Stores.OrderByDescending(s => s.Office!.Floor).ThenBy(s => s.Id).Select(s => s.Id).ToList();

    public static object StoreDocks(DiffDb db) => db.Stores.AsNoTracking().OrderBy(s => s.Id).Select(s => new { s.Id, s.Dock }).ToList();

    public static object UpdateStoreOfficeFloor(DiffDb db, int floor)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var updated = db.Stores.Where(s => s.Office != null).ExecuteUpdate(s => s.SetProperty(x => x.Office!.Floor, floor));
            return new { Updated = updated, Stores = db.Stores.AsNoTracking().OrderBy(s => s.Id).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }
}
