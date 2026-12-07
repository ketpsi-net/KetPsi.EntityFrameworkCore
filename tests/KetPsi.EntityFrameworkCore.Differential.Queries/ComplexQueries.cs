// Complex types and owned types stored in their owner's row: a complex class with a nested complex class, a complex
// struct, and an optional owned type, read whole, filtered, ordered, grouped and projected, through a navigation too,
// tracked and not, and updated with ExecuteUpdate.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Customer> Customers(DiffDb db) => db.Customers.AsNoTracking().ToList();

    public static List<Customer> CustomersTracked(DiffDb db) => db.Customers.ToList();

    public static List<Customer> CustomersIdentityResolution(DiffDb db) => db.Customers.AsNoTrackingWithIdentityResolution().ToList();

    public static List<int> CustomersInCity(DiffDb db, string city) => db.Customers.Where(c => c.Home.City == city).Select(c => c.Id).ToList();

    public static List<int> CustomersInCountry(DiffDb db, string code) => db.Customers.Where(c => c.Home.Country.Code == code).Select(c => c.Id).ToList();

    public static List<int> CustomersWithBalanceAbove(DiffDb db, decimal amount)
        => db.Customers.Where(c => c.Balance.Amount > amount && c.Balance.Currency == "EUR").Select(c => c.Id).ToList();

    public static List<int> CustomersOrderedByCity(DiffDb db)
        => db.Customers.OrderBy(c => c.Home.City).ThenByDescending(c => c.Balance.Amount).Select(c => c.Id).ToList();

    public static List<Address> CustomerHomes(DiffDb db) => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Home).ToList();

    public static object CustomerCountries(DiffDb db)
        => db.Customers.AsNoTracking().Select(c => new { c.Id, c.Home.City, c.Home.Country }).ToList();

    // A tracking query of complex members tracks nothing on EF Core 10 and later; EF Core 9 tracks the whole customer,
    // which KetPsi doesn't. Projections of them are compared without tracking.
    public static object CustomerBalances(DiffDb db) => db.Customers.AsNoTracking().Select(c => new { c.Id, c.Balance.Amount, c.Balance.Currency }).ToList();

    public static object CustomerComputed(DiffDb db)
        => db.Customers.AsNoTracking().Select(c => new { c.Id, Upper = c.Home.City.ToUpper(), Length = c.Home.Street.Length, Doubled = c.Balance.Amount * 2 }).ToList();

    public static object CustomersPerCity(DiffDb db)
        => db.Customers.GroupBy(c => c.Home.City).Select(g => new { g.Key, Count = g.Count(), Top = g.Max(c => c.Id) }).ToList();

    public static object ShipmentCities(DiffDb db) => db.Shipments.AsNoTracking().Select(s => new { s.Id, s.ShipTo.City, Home = s.Customer.Home.City }).ToList();

    public static List<int> ShipmentsToHomeCountry(DiffDb db)
        => db.Shipments.Where(s => s.ShipTo.Country.Code == s.Customer.Home.Country.Code).Select(s => s.Id).ToList();

    public static List<Shipment> ShipmentsWithCustomer(DiffDb db) => db.Shipments.Include(s => s.Customer).ToList();

    public static List<Shipment> ShipmentsWithCustomerNoTracking(DiffDb db) => db.Shipments.AsNoTracking().Include(s => s.Customer).ToList();

    public static List<int> CustomersWorkingIn(DiffDb db, string city) => db.Customers.Where(c => c.Work!.City == city).Select(c => c.Id).ToList();

    public static List<int> CustomersWithoutWork(DiffDb db) => db.Customers.Where(c => c.Work == null).Select(c => c.Id).ToList();

    public static List<int> CustomersWithWork(DiffDb db) => db.Customers.Where(c => c.Work != null).Select(c => c.Id).ToList();

    public static List<Location?> CustomerWorks(DiffDb db) => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Work).ToList();

    public static List<Location?> CustomerWorksTracked(DiffDb db) => db.Customers.OrderBy(c => c.Id).Select(c => c.Work).ToList();

    public static object CustomerWorkMembers(DiffDb db)
        => db.Customers.Select(c => new { c.Id, City = c.Work!.City, Floor = (int?)c.Work.Floor }).ToList();

    public static List<int> CustomersOrderedByFloor(DiffDb db) => db.Customers.OrderBy(c => c.Work!.Floor).ThenBy(c => c.Id).Select(c => c.Id).ToList();

    public static object CustomerFirstTracked(DiffDb db) => db.Customers.OrderBy(c => c.Id).First(c => c.Work != null);

    public static object UpdateCustomerCities(DiffDb db, string city)
        => UpdatedCustomers(db, () => db.Customers.Where(c => c.Home.Country.Code == "DE").ExecuteUpdate(s => s.SetProperty(c => c.Home.City, city)));

    public static object UpdateCustomerBalances(DiffDb db)
        => UpdatedCustomers(db, () => db.Customers.Where(c => c.Work != null).ExecuteUpdate(s => s.SetProperty(c => c.Balance.Amount, c => c.Balance.Amount + 1)));

    public static object UpdateCustomerFloors(DiffDb db)
        => UpdatedCustomers(db, () => db.Customers.Where(c => c.Work!.City == "Paris").ExecuteUpdate(s => s.SetProperty(c => c.Work!.Floor, 9)));

    public static List<int> CustomersWithPhone(DiffDb db, string kind) => db.Customers.Where(c => c.Phones.Any(p => p.Kind == kind)).Select(c => c.Id).ToList();

    public static List<int> CustomersWithoutPhones(DiffDb db) => db.Customers.Where(c => !c.Phones.Any()).Select(c => c.Id).ToList();

    public static object CustomerPhoneCounts(DiffDb db) => db.Customers.Select(c => new { c.Id, Count = c.Phones.Count }).ToList();

    public static object CustomerHomeNumbers(DiffDb db, string kind)
        => db.Customers.Select(c => new { c.Id, Numbers = c.Phones.Where(p => p.Kind == kind).Select(p => p.Number).ToList() }).ToList();

    public static object CustomerPhones(DiffDb db) => db.Customers.AsNoTracking().Select(c => new { c.Id, c.Phones }).ToList();

    public static object CustomerPhonesTracked(DiffDb db) => db.Customers.Select(c => new { c.Id, c.Phones }).ToList();

    public static object CustomerPhoneNumbers(DiffDb db) => db.Customers.SelectMany(c => c.Phones, (c, p) => new { c.Id, p.Number }).ToList();

    public static List<Customer> CustomersPaged(DiffDb db, int skip, int take) => db.Customers.OrderBy(c => c.Id).Skip(skip).Take(take).ToList();

    public static Customer CustomerSingleTracked(DiffDb db, int id) => db.Customers.Single(c => c.Id == id);

    public static List<Shipment> ShipmentCustomerPhones(DiffDb db) => db.Shipments.Include(s => s.Customer).OrderBy(s => s.Id).ToList();

    public static List<int> CustomersWithTheme(DiffDb db, string theme) => db.Customers.Where(c => c.Prefs!.Theme == theme).Select(c => c.Id).ToList();

    public static List<int> CustomersWithSizeAbove(DiffDb db, int size) => db.Customers.Where(c => c.Prefs!.Size > size).Select(c => c.Id).ToList();

    public static List<int> CustomersWithoutPrefs(DiffDb db) => db.Customers.Where(c => c.Prefs == null).Select(c => c.Id).ToList();

    public static List<int> CustomersWithAlertOn(DiffDb db) => db.Customers.Where(c => c.Prefs!.Alerts.Any(a => a.On)).Select(c => c.Id).ToList();

    public static List<int> CustomersWithLongVisit(DiffDb db, int pages) => db.Customers.Where(c => c.Visits.Any(v => v.Pages > pages)).Select(c => c.Id).ToList();

    public static object CustomerVisitCounts(DiffDb db) => db.Customers.Select(c => new { c.Id, Count = c.Visits.Count }).ToList();

    public static object CustomerThemes(DiffDb db) => db.Customers.Select(c => new { c.Id, Theme = c.Prefs!.Theme, Size = (int?)c.Prefs.Size }).ToList();

    public static List<int> CustomersOrderedBySize(DiffDb db) => db.Customers.OrderBy(c => c.Prefs!.Size).ThenBy(c => c.Id).Select(c => c.Id).ToList();

    public static List<Prefs?> CustomerPrefs(DiffDb db) => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Prefs).ToList();

    public static List<Customer> CustomersWithPrefsTracked(DiffDb db) => db.Customers.Where(c => c.Prefs != null).ToList();

#if NET10_0_OR_GREATER
    public static List<Prefs?> CustomerPrefsTracked(DiffDb db) => db.Customers.OrderBy(c => c.Id).Select(c => c.Prefs).ToList();

    public static List<int> CustomersNorthOf(DiffDb db, double lat) => db.Customers.Where(c => c.Geo.Lat > lat).Select(c => c.Id).ToList();

    public static List<int> CustomersWithGoodNote(DiffDb db, int stars) => db.Customers.Where(c => c.Notes.Any(n => n.Stars > stars)).Select(c => c.Id).ToList();

    public static object CustomerNoteCounts(DiffDb db) => db.Customers.Select(c => new { c.Id, Count = c.Notes.Count }).ToList();

    public static object CustomerGeos(DiffDb db) => db.Customers.AsNoTracking().Select(c => new { c.Id, c.Geo }).ToList();

    public static object UpdateCustomerGeo(DiffDb db, double lat)
        => UpdatedCustomers(db, () => db.Customers.Where(c => c.Id <= 2).ExecuteUpdate(s => s.SetProperty(c => c.Geo.Lat, lat)));

    public static object UpdateCustomerGeoComputed(DiffDb db)
        => UpdatedCustomers(db, () => db.Customers.Where(c => c.Geo.Lat > 45).ExecuteUpdate(s => s
            .SetProperty(c => c.Geo.Lat, c => c.Geo.Lat + 1)
            .SetProperty(c => c.Geo.Lng, 0.5)
            .SetProperty(c => c.Name, "moved")));
#endif

    public static List<int> CustomersLabelled(DiffDb db, string label) => db.Customers.Where(c => c.Labels.Contains(label)).Select(c => c.Id).ToList();

    public static List<int> CustomersWithScoreAbove(DiffDb db, int score) => db.Customers.Where(c => c.Scores.Any(s => s > score)).Select(c => c.Id).ToList();

    public static List<int> CustomersWithAnyLabel(DiffDb db)
    {
        var wanted = new[] { "gold", "old" };
        return db.Customers.Where(c => c.Labels.Any(l => wanted.Contains(l))).Select(c => c.Id).ToList();
    }

    public static object CustomerLabelCounts(DiffDb db) => db.Customers.Select(c => new { c.Id, Labels = c.Labels.Count, Scores = c.Scores.Length }).ToList();

    public static List<int> CustomersWithoutLabels(DiffDb db) => db.Customers.Where(c => !c.Labels.Any()).Select(c => c.Id).ToList();

    public static List<int> CustomersWithLabelsMoreThan(DiffDb db, int count) => db.Customers.Where(c => c.Labels.Count > count).OrderBy(c => c.Labels.Count).ThenBy(c => c.Id).Select(c => c.Id).ToList();

    public static List<int> CustomersScored(DiffDb db, int score) => db.Customers.Where(c => c.Scores.Contains(score)).Select(c => c.Id).ToList();

    public static object CustomerScoreStats(DiffDb db)
        => db.Customers.Select(c => new { c.Id, Sum = c.Scores.Sum(), Top = (int?)c.Scores.Max(), Low = (int?)c.Scores.Min(), Last = c.Labels.Max() }).ToList();

    public static List<int> CustomersWithTopScoreAbove(DiffDb db, int score) => db.Customers.Where(c => c.Scores.Max() > score).Select(c => c.Id).ToList();

    public static object CustomerScoreAverages(DiffDb db)
        => db.Customers.Where(c => c.Scores.Length > 0).OrderBy(c => c.Id).Select(c => new { c.Id, Average = c.Scores.Average(), High = c.Scores.Where(s => s > 3).Sum() }).ToList();

    public static object CustomerScoreTotals(DiffDb db) => db.Customers.Where(c => c.Scores.Count(s => s > 3) >= 2).Select(c => c.Id).ToList();

    private static object UpdatedCustomers(DiffDb db, Func<int> update)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var updated = update();
            return new { Updated = updated, Customers = db.Customers.AsNoTracking().OrderBy(c => c.Id).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }
}
