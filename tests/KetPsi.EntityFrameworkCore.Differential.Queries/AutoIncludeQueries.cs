// Navigations the model configures with AutoInclude(): Shipment.Customer, a reference, and Club.Members, a
// collection. Every query of the entity loads them, wherever the entity is read, unless it calls IgnoreAutoIncludes.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Shipment> AutoIncludedShipments(DiffDb db) => db.Shipments.AsNoTracking().OrderBy(s => s.Id).ToList();

    public static List<Shipment> AutoIncludedShipmentsTracked(DiffDb db) => db.Shipments.OrderBy(s => s.Id).ToList();

    public static Task<List<Shipment>> AutoIncludedShipmentsAsync(DiffDb db) => db.Shipments.AsNoTracking().OrderBy(s => s.Id).ToListAsync();

    public static Shipment? AutoIncludedFirstShipment(DiffDb db) => db.Shipments.AsNoTracking().OrderBy(s => s.Id).FirstOrDefault();

    public static Shipment? AutoIncludedFindShipment(DiffDb db, int id) => db.Shipments.Find(id);

    public static async Task<Club?> AutoIncludedFindClubAsync(DiffDb db, int id) => await db.Clubs.FindAsync(id);

    public static List<Shipment> ShipmentsIgnoringAutoIncludes(DiffDb db)
        => db.Shipments.AsNoTracking().IgnoreAutoIncludes().OrderBy(s => s.Id).ToList();

    public static object AutoIncludedShipmentPairs(DiffDb db)
        => db.Shipments.AsNoTracking().OrderBy(s => s.Id).Select(s => new { s.Id, Shipment = s }).ToList();

    public static List<Club> AutoIncludedClubs(DiffDb db) => db.Clubs.AsNoTracking().IgnoreQueryFilters().OrderBy(c => c.Id).ToList();

    public static List<Club> AutoIncludedClubsTracked(DiffDb db) => db.Clubs.OrderBy(c => c.Id).ToList();

    public static List<Club> ClubsIgnoringAutoIncludes(DiffDb db)
        => db.Clubs.AsNoTracking().IgnoreAutoIncludes().IgnoreQueryFilters().OrderBy(c => c.Id).ToList();

    // An entity a projection reads gets its auto-includes too.
    public static List<Club> AutoIncludedMemberClubs(DiffDb db) => db.Members.AsNoTracking().OrderBy(m => m.Id).Select(m => m.Club).ToList();

    public static object AutoIncludedMembersAndClubs(DiffDb db)
        => db.Members.AsNoTracking().OrderBy(m => m.Id).Select(m => new { m.Name, m.Club }).ToList();

    public static List<Club> MemberClubsIgnoringAutoIncludes(DiffDb db)
        => db.Members.AsNoTracking().IgnoreAutoIncludes().OrderBy(m => m.Id).Select(m => m.Club).ToList();

    // The members' club includes the members again, which tracking fixes up.
    public static List<Member> AutoIncludedMembersWithClubsTracked(DiffDb db) => db.Members.Include(m => m.Club).OrderBy(m => m.Id).ToList();
}
