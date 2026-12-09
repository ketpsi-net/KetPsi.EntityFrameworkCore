// A query filter that reads a collection: Club shows only when one of its members is active.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object VisibleClubs(DiffDb db)
        => db.Clubs.AsNoTracking().OrderBy(c => c.Id).ToList();

    public static object VisibleClubsTracked(DiffDb db)
        => db.Clubs.Where(c => c.Name != "c9").OrderBy(c => c.Id).ToList();

    public static object VisibleClubCount(DiffDb db)
        => db.Clubs.Count();

    public static object AllClubNames(DiffDb db)
        => db.Clubs.IgnoreQueryFilters().OrderBy(c => c.Id).Select(c => c.Name).ToList();

    public static object MembersOfVisibleClubs(DiffDb db)
        => db.Members.AsNoTracking().Where(m => m.Club.Name != "").OrderBy(m => m.Id).Select(m => new { m.Id, Club = m.Club.Name }).ToList();

    public static object MembersWithClubs(DiffDb db)
        => db.Members.AsNoTracking().Include(m => m.Club).OrderBy(m => m.Id).ToList();
}
