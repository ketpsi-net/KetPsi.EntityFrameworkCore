// Elements of JSON and primitive collections read by index, and filtered or ordered projections of those collections.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<int> CustomersWithFirstVisitAbove(DiffDb db, int pages) => db.Customers.Where(c => c.Visits[0].Pages > pages).Select(c => c.Id).ToList();

    public static List<int> CustomersWithVisitAtAbove(DiffDb db, int index, int pages) => db.Customers.Where(c => c.Visits[index].Pages > pages).Select(c => c.Id).ToList();

    public static List<int> CustomersWithFirstVisitElementAt(DiffDb db) => db.Customers.Where(c => c.Visits.ElementAt(0).Pages > 1).Select(c => c.Id).ToList();

    public static List<int> CustomersWithFirstAlertOn(DiffDb db) => db.Customers.Where(c => c.Prefs!.Alerts[0].On).Select(c => c.Id).ToList();

    public static List<int> CustomersWithFirstLabel(DiffDb db, string label) => db.Customers.Where(c => c.Labels[0] == label).Select(c => c.Id).ToList();

    public static List<int> CustomersWithFirstScoreAbove(DiffDb db, int score) => db.Customers.Where(c => c.Scores[0] > score).Select(c => c.Id).ToList();

    public static object CustomerSecondScores(DiffDb db) => db.Customers.OrderBy(c => c.Id).Select(c => new { c.Id, Second = c.Scores[1] }).ToList();

    public static object CustomerSecondScoresNullable(DiffDb db) => db.Customers.OrderBy(c => c.Id).Select(c => new { c.Id, Second = (int?)c.Scores[1] }).ToList();

    public static object CustomerFirstLabels(DiffDb db) => db.Customers.OrderBy(c => c.Id).Select(c => new { c.Id, First = c.Labels[0] }).ToList();

    public static object CustomerFirstVisitPages(DiffDb db) => db.Customers.OrderBy(c => c.Id).Select(c => new { c.Id, Pages = (int?)c.Visits[0].Pages }).ToList();

    public static object CustomerLongVisitPages(DiffDb db, int pages)
        => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, Pages = c.Visits.Where(v => v.Pages > pages).Select(v => v.Pages).ToList() }).ToList();

    public static object CustomerLongVisits(DiffDb db)
        => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, Visits = c.Visits.Where(v => v.Pages > 1).ToList() }).ToList();

    public static object CustomerVisitsByPages(DiffDb db)
        => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, At = c.Visits.OrderByDescending(v => v.Pages).Select(v => v.At).ToList() }).ToList();

    public static object CustomerLabelsBut(DiffDb db, string label)
        => db.Customers.OrderBy(c => c.Id).Select(c => new { c.Id, Labels = c.Labels.Where(l => l != label).ToList() }).ToList();

    public static object CustomerScoresSorted(DiffDb db) => db.Customers.OrderBy(c => c.Id).Select(c => new { c.Id, Scores = c.Scores.OrderBy(s => s).ToArray() }).ToList();

    public static object CustomerAlertNames(DiffDb db)
        => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, Names = c.Prefs!.Alerts.Where(a => a.On).Select(a => a.Name).ToList() }).ToList();

    public static List<int> CustomersWithVisitOn(DiffDb db, string device) => db.Customers.Where(c => c.Visits.Any(v => v.Device!.Name == device)).Select(c => c.Id).ToList();

    public static List<int> CustomersWithFirstVisitOn(DiffDb db, string device) => db.Customers.Where(c => c.Visits[0].Device!.Name == device).Select(c => c.Id).ToList();

    public static object CustomerVisitSystems(DiffDb db)
        => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, Systems = c.Visits.Where(v => v.Device!.Os != null).Select(v => v.Device!.Os).ToList() }).ToList();

    public static object CustomerVisitsWithDevices(DiffDb db) => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, c.Visits }).ToList();
}
