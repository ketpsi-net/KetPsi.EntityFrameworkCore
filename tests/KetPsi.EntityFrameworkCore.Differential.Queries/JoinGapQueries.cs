// GroupJoin groups read through aggregates and collections, entity sets correlated with the row, correlated SelectMany
// after a Select or a join, and many-to-many navigations of a derived type of a hierarchy.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static object GroupJoinCounts(DiffDb db)
        => db.Blogs.GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, ps) => new { b.Id, Count = ps.Count() }).OrderBy(x => x.Id).ToList();

    public static object GroupJoinFiltered(DiffDb db, string title)
        => db.Blogs.GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, ps) => new { b.Id, Count = ps.Where(p => p.Title != title).Count(), Any = ps.Any() })
            .OrderBy(x => x.Id).ToList();

    public static object GroupJoinMax(DiffDb db)
        => db.Blogs.GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, ps) => new { b.Id, Max = ps.Max(p => (int?)p.Id) }).OrderBy(x => x.Id).ToList();

    public static object GroupJoinTitles(DiffDb db)
        => db.Blogs.AsNoTracking().GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, ps) => new { b.Id, Titles = ps.Select(p => p.Title).ToList() })
            .OrderBy(x => x.Id).ToList();

    public static object GroupJoinPosts(DiffDb db)
        => db.Blogs.AsNoTracking().GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, ps) => new { b.Id, Posts = ps.ToList() }).OrderBy(x => x.Id).ToList();

    public static object SelectManyAfterSelect(DiffDb db)
        => db.Blogs.Select(b => new { b.Id, b.Name }).SelectMany(x => db.Posts.Where(p => p.BlogId == x.Id), (x, p) => new { x.Name, p.Title })
            .OrderBy(x => x.Title).ToList();

    public static object SelectManyAfterSelectRange(DiffDb db)
        => db.Blogs.Select(b => new { b.Id, b.Name }).SelectMany(x => db.Posts.Where(p => p.BlogId > x.Id), (x, p) => new { x.Name, p.Title })
            .OrderBy(x => x.Name).ThenBy(x => x.Title).ToList();

    public static object SelectManyAfterJoin(DiffDb db)
        => db.Posts.Join(db.Blogs, p => p.BlogId, b => b.Id, (p, b) => new { p, b })
            .SelectMany(x => db.Comments.Where(c => c.PostId == x.p.Id), (x, c) => new { x.b.Name, c.Text })
            .OrderBy(x => x.Text).ToList();

    public static object CarDriverCounts(DiffDb db) => db.Cars.OrderBy(c => c.Id).Select(c => new { c.Id, Drivers = c.Drivers.Count }).ToList();

    public static object CarsWithDrivers(DiffDb db) => db.Cars.AsNoTracking().Include(c => c.Drivers).OrderBy(c => c.Id).ToList();

    public static object CarsWithDriversTracked(DiffDb db) => db.Cars.Include(c => c.Drivers).OrderBy(c => c.Id).ToList();

    public static object DriversWithCars(DiffDb db) => db.Drivers.AsNoTracking().Include(d => d.Cars).OrderBy(d => d.Id).ToList();

    public static List<int> DriversOfPowerfulCars(DiffDb db, int power) => db.Drivers.Where(d => d.Cars.Any(c => c.Engine.Power > power)).Select(d => d.Id).ToList();

    public static object CarDriverNames(DiffDb db)
        => db.Cars.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, Names = c.Drivers.OrderBy(d => d.Name).Select(d => d.Name).ToList() }).ToList();

    public static object VehicleDriverCounts(DiffDb db)
        => db.Vehicles.OrderBy(v => v.Id).Select(v => new { v.Id, Drivers = v is Car ? ((Car)v).Drivers.Count : 0 }).ToList();

    public static object DriverCars(DiffDb db) => db.Drivers.SelectMany(d => d.Cars, (d, c) => new { Driver = d.Name, Car = c.Name }).OrderBy(x => x.Driver).ThenBy(x => x.Car).ToList();

    public static object SetCounts(DiffDb db) => db.Blogs.Select(b => new { b.Id, Count = db.Posts.Count(p => p.BlogId == b.Id) }).ToList();

    public static object SetTitles(DiffDb db)
        => db.Blogs.AsNoTracking().Select(b => new { b.Id, Titles = db.Posts.Where(p => p.BlogId == b.Id).OrderBy(p => p.Title).Select(p => p.Title).ToList() }).ToList();

    public static List<int> BlogsWithSetPost(DiffDb db, string title)
        => db.Blogs.Where(b => db.Posts.Any(p => p.BlogId == b.Id && p.Title == title)).Select(b => b.Id).ToList();

    public static object SelectManyOfSet(DiffDb db) => db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id), (b, p) => new { b.Name, p.Title }).ToList();

    public static object SelectManyOfSetOrdered(DiffDb db)
        => db.Blogs.SelectMany(b => db.Posts.Where(p => p.BlogId == b.Id), (b, p) => new { b.Name, p.Title }).OrderBy(x => x.Title).ToList();

    public static object GroupJoinPostsTracked(DiffDb db)
        => db.Blogs.GroupJoin(db.Posts, b => b.Id, p => p.BlogId, (b, ps) => new { b.Id, Posts = ps.ToList() }).OrderBy(x => x.Id).ToList();

    public static object GroupJoinOfFilteredSet(DiffDb db)
        => db.Blogs.GroupJoin(db.Posts.Where(p => p.Id > 101), b => b.Id, p => p.BlogId, (b, ps) => new { b.Id, Count = ps.Count(), Max = ps.Max(p => (int?)p.Id) })
            .OrderBy(x => x.Id).ToList();
}
