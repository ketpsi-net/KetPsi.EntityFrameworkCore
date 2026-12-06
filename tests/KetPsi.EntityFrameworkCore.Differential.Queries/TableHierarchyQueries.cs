// Table-per-type (media on shelves) and table-per-concrete-type (payments of invoices) hierarchies: every query shape the
// table-per-hierarchy pets have, read whole, by derived set, by type test and cast, projected, included both ways,
// grouped, paged, batched, and written with ExecuteUpdate and ExecuteDelete where EF Core can write them.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Media> Media(DiffDb db) => db.Media.AsNoTracking().ToList();

    public static List<Media> MediaTracked(DiffDb db) => db.Media.ToList();

    public static List<Media> MediaIgnoringFilters(DiffDb db) => db.Media.IgnoreQueryFilters().AsNoTracking().ToList();

    public static List<Film> Films(DiffDb db) => db.Films.AsNoTracking().ToList();

    public static List<Book> BooksTracked(DiffDb db) => db.Books.ToList();

    public static List<Book> BooksOrderedByPages(DiffDb db) => db.Books.AsNoTracking().OrderBy(b => b.Pages).ToList();

    public static List<Media> MediaThatAreFilms(DiffDb db) => db.Media.AsNoTracking().Where(m => m is Film).ToList();

    public static List<Media> MediaExactlyFilms(DiffDb db) => db.Media.AsNoTracking().Where(m => m.GetType() == typeof(Film)).ToList();

    public static List<Series> MediaOfTypeSeries(DiffDb db) => db.Media.OfType<Series>().AsNoTracking().ToList();

    public static List<Media> MediaLongerThan(DiffDb db, int minutes) => db.Media.AsNoTracking().Where(m => ((Film)m).Minutes > minutes).ToList();

    public static List<int> MediaWithFormat(DiffDb db, string format)
        => db.Media.Where(m => (m as Book)!.Format == format || (m as Film)!.Format == format).Select(m => m.Id).ToList();

    public static List<Book?> MediaAsBooks(DiffDb db) => db.Media.AsNoTracking().Select(m => m as Book).ToList();

    public static object MediaPages(DiffDb db) => db.Media.Select(m => new { m.Id, m.Title, Pages = (int?)((Book)m).Pages, Seasons = (int?)((Series)m).Seasons }).ToList();

    public static List<int> ShelvesWithLongFilms(DiffDb db, int minutes)
        => db.Shelves.Where(s => s.Items.OfType<Film>().Any(f => f.Minutes > minutes)).Select(s => s.Id).ToList();

    public static List<Shelf> ShelvesWithItems(DiffDb db) => db.Shelves.AsNoTracking().Include(s => s.Items).ToList();

    public static List<Shelf> ShelvesWithItemsTracked(DiffDb db) => db.Shelves.Include(s => s.Items).ToList();

    public static List<Shelf> ShelvesWithItemsThenPublisher(DiffDb db) => db.Shelves.Include(s => s.Items).ThenInclude(m => (m as Book)!.Publisher).ToList();

    public static List<Book> BooksWithPublisher(DiffDb db) => db.Books.AsNoTracking().Include(b => b.Publisher).ToList();

    public static List<Media> MediaWithShelf(DiffDb db) => db.Media.AsNoTracking().Include(m => m.Shelf).ToList();

    public static List<int> MediaOnShelf(DiffDb db, string name) => db.Media.Where(m => m.Shelf!.Name == name).Select(m => m.Id).ToList();

    public static object MediaPublishers(DiffDb db) => db.Media.Select(m => new { m.Id, Publisher = (m as Book)!.Publisher!.Name }).ToList();

    public static List<Media> MediaPaged(DiffDb db, int skip, int take) => db.Media.AsNoTracking().OrderBy(m => m.Year).Skip(skip).Take(take).ToList();

    public static object MediaCounts(DiffDb db) => new { All = db.Media.Count(), Films = db.Films.Count(), Books = db.Media.Count(m => m is Book), Any = db.Books.Any(b => b.Pages > 400) };

    public static object MediaPerKind(DiffDb db) => db.Media.GroupBy(m => m is Film).Select(g => new { g.Key, Count = g.Count(), Last = g.Max(m => m.Year) }).ToList();

    public static object PaymentsPerKind(DiffDb db)
        => db.Payments.GroupBy(p => new { Bank = p is BankPayment, Big = p.Amount > 20m }).Select(g => new { g.Key.Bank, g.Key.Big, Total = g.Sum(p => p.Amount) }).ToList();

    public static object MediaKinds(DiffDb db) => db.Media.OrderBy(m => m.Id).Select(m => new { m.Id, IsFilm = m is Film, IsSeries = m is Series }).ToList();

    public static object MediaPerShelf(DiffDb db) => db.Media.GroupBy(m => m.ShelfId).Select(g => new { g.Key, Count = g.Count(), Last = g.Max(m => m.Year) }).ToList();

    public static Film MediaFirstFilm(DiffDb db) => db.Films.OrderBy(f => f.Id).First();

    public static Media? FindMedia(DiffDb db, int id) => db.Media.Find(id);

    public static object MediaPage(DiffDb db, int pageNumber)
    {
        var page = db.Media.AsNoTracking().OrderBy(m => m.Id).ToPage(pageNumber, 2);
        return new { page.Items, page.TotalCount };
    }

    public static object UpdateBookPages(DiffDb db) => UpdatedHierarchies(db, () => db.Books.Where(b => b.Pages > 300).ExecuteUpdate(s => s.SetProperty(b => b.Pages, b => b.Pages + 1)));

    public static object UpdateFilmTitles(DiffDb db) => UpdatedHierarchies(db, () => db.Films.Where(f => f.Minutes < 100).ExecuteUpdate(s => s.SetProperty(f => f.Title, f => f.Title + "!")));

    public static List<Payment> Payments(DiffDb db) => db.Payments.AsNoTracking().ToList();

    public static List<Payment> PaymentsTracked(DiffDb db) => db.Payments.ToList();

    public static List<Payment> PaymentsIgnoringFilters(DiffDb db) => db.Payments.IgnoreQueryFilters().AsNoTracking().ToList();

    public static List<BankPayment> BankPayments(DiffDb db) => db.BankPayments.AsNoTracking().ToList();

    public static List<CardPayment> CardPaymentsTracked(DiffDb db) => db.CardPayments.ToList();

    public static List<Payment> PaymentsThatAreBank(DiffDb db) => db.Payments.AsNoTracking().Where(p => p is BankPayment).ToList();

    public static List<Payment> PaymentsExactlyBank(DiffDb db) => db.Payments.AsNoTracking().Where(p => p.GetType() == typeof(BankPayment)).ToList();

    public static List<WirePayment> PaymentsOfTypeWire(DiffDb db) => db.Payments.OfType<WirePayment>().AsNoTracking().ToList();

    public static List<int> PaymentsWithReference(DiffDb db, string reference)
        => db.Payments.Where(p => (p as CardPayment)!.Reference == reference || (p as BankPayment)!.Reference == reference).Select(p => p.Id).ToList();

    public static List<Payment> PaymentsOrderedByAmount(DiffDb db) => db.Payments.AsNoTracking().OrderByDescending(p => p.Amount).ToList();

    public static object PaymentIbans(DiffDb db) => db.Payments.Select(p => new { p.Id, p.Amount, Iban = (p as BankPayment)!.Iban, Last4 = (p as CardPayment)!.Last4 }).ToList();

    // EF Core doesn't order the rows of an included table-per-concrete-type collection, so the include orders them.
    public static List<Invoice> InvoicesWithPayments(DiffDb db) => db.Invoices.AsNoTracking().Include(i => i.Payments.OrderBy(p => p.Id)).ToList();

    public static List<Invoice> InvoicesWithPaymentsTracked(DiffDb db) => db.Invoices.Include(i => i.Payments.OrderBy(p => p.Id)).ToList();

    public static List<int> InvoicesPaidByWire(DiffDb db) => db.Invoices.Where(i => i.Payments.OfType<WirePayment>().Any()).Select(i => i.Id).ToList();

    public static object InvoiceTotals(DiffDb db) => db.Invoices.Select(i => new { i.Id, Total = i.Payments.Sum(p => p.Amount), Count = i.Payments.Count }).ToList();

    public static decimal PaymentsTotal(DiffDb db) => db.Payments.Sum(p => p.Amount);

    public static List<Payment> PaymentsWithInvoice(DiffDb db) => db.Payments.AsNoTracking().Include(p => p.Invoice).ToList();

    public static object DeleteCardPayments(DiffDb db, decimal amount)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var deleted = db.CardPayments.Where(p => p.Amount > amount).ExecuteDelete();
            return new { Deleted = deleted, Left = db.Payments.IgnoreQueryFilters().Select(p => p.Id).OrderBy(id => id).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }

    public static object UpdateCardReferences(DiffDb db)
        => UpdatedHierarchies(db, () => db.CardPayments.Where(p => p.Reference == null).ExecuteUpdate(s => s.SetProperty(p => p.Reference, p => p.Last4)));

    public static async Task<object> TableHierarchiesInBatch(DiffDb db)
    {
        var batch = db.CreateQueryBatch();
        var payments = batch.Count(db.Payments);
        var films = batch.ToList(db.Media.AsNoTracking().OfType<Film>().OrderBy(f => f.Id));
        var page = await db.Payments.AsNoTracking().OrderBy(p => p.Id).ToPageAsync(2, 2);
        await batch.ExecuteAsync();
        return new { Payments = payments.Value, Films = films.Value, Page = page.Items, page.TotalCount };
    }

    // The media and payments after an update, read back in the transaction it rolls back.
    private static object UpdatedHierarchies(DiffDb db, Func<int> update)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var updated = update();
            return new
            {
                Updated = updated,
                Media = db.Media.AsNoTracking().OrderBy(m => m.Id).ToList(),
                Payments = db.Payments.AsNoTracking().OrderBy(p => p.Id).ToList(),
            };
        }
        finally
        {
            transaction.Rollback();
        }
    }
}
