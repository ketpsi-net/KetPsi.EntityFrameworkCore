namespace KetPsi.EntityFrameworkCore.Differential.Tests;

/// <summary>
/// Rows chosen to separate correct from almost-correct SQL: null and non-null views, repeated ratings, every
/// status, names that differ only in case, deleted rows and another tenant's rows.
/// </summary>
internal static class SeedData
{
    private static readonly DateTime Base = new(2024, 1, 1, 8, 0, 0);

    public static IEnumerable<Blog> Blogs() =>
    [
        Blog(1, "alpha", 5, true, 120, Status.Published, Base, 10.50m),
        Blog(2, "Beta", 3, false, null, Status.Draft, Base.AddDays(1), 0m),
        Blog(3, "gamma", 5, true, 40, Status.Archived, Base.AddDays(2).AddTicks(1234567), 99.99m),
        Blog(4, "delta", 1, false, 0, Status.Published, Base.AddDays(3), 5m),
        Blog(5, "epsilon", 4, true, null, Status.Published, Base.AddDays(4), 12.25m),
        Blog(6, "Alpha", 2, true, 300, Status.Draft, Base.AddDays(5), 7.10m),
        Blog(7, "zeta", 4, false, 40, Status.Archived, Base.AddDays(6), 0.01m),
        Blog(8, "eta", 3, true, 75, Status.Published, Base.AddDays(7), 45m),
        Blog(9, "theta", 5, true, 10, Status.Published, Base.AddDays(8), 3m, isDeleted: true),
        Blog(10, "iota", 4, true, 50, Status.Draft, Base.AddDays(9), 8m, tenantId: 2),
        Blog(11, "kappa", 2, false, null, Status.Archived, Base.AddDays(10), 1m, isDeleted: true, tenantId: 2),
    ];

    // Several blogs share an author, some have none, and author 4 has no blogs.
    private static readonly Dictionary<int, int> BlogAuthors = new() { [1] = 1, [2] = 1, [3] = 2, [5] = 2, [6] = 1, [8] = 3, [9] = 1, [10] = 2 };

    public static IEnumerable<Author> Authors() =>
    [
        new() { Id = 1, Name = "Ann" },
        new() { Id = 2, Name = "Bob" },
        new() { Id = 3, Name = "Cid" },
        new() { Id = 4, Name = "Dee" },
    ];

    // Keys out of insertion order, soft-deleted posts, a post of a soft-deleted blog and one of the other tenant.
    public static IEnumerable<Post> Posts() =>
    [
        Post(103, 1, "p103"),
        Post(101, 1, "p101"),
        Post(102, 1, "p102"),
        Post(104, 1, "p104", isDeleted: true),
        Post(201, 2, "p201"),
        Post(302, 3, "p302"),
        Post(301, 3, "p301"),
        Post(501, 5, "p501"),
        Post(502, 5, "p502", isDeleted: true),
        Post(801, 8, "p801"),
        Post(901, 9, "p901"),
        Post(1001, 10, "p1001"),
    ];

    public static IEnumerable<Comment> Comments() =>
    [
        Comment(2, 101, "c2"),
        Comment(1, 101, "c1"),
        Comment(3, 103, "c3"),
        Comment(4, 301, "c4"),
        Comment(5, 104, "c5"),
        Comment(6, 901, "c6"),
    ];

    // A hidden tag the filter removes, a tag on a soft-deleted post only, and a tag on no post.
    public static IEnumerable<Tag> Tags() =>
    [
        new() { Id = 1, Name = "news" },
        new() { Id = 2, Name = "tech" },
        new() { Id = 3, Name = "secret", IsHidden = true },
        new() { Id = 4, Name = "old" },
        new() { Id = 5, Name = "unused" },
    ];

    public static IEnumerable<PostTag> PostTags() =>
    [
        new() { PostId = 101, TagId = 1 },
        new() { PostId = 101, TagId = 2 },
        new() { PostId = 102, TagId = 2 },
        new() { PostId = 201, TagId = 3 },
        new() { PostId = 104, TagId = 4 },
        new() { PostId = 301, TagId = 1 },
        new() { PostId = 1001, TagId = 2 },
    ];

    // Every priority and none escalated, open and closed, points that order differently as text than as numbers, an
    // archived ticket the filter hides, and a ticket without notes.
    public static IEnumerable<Ticket> Tickets() =>
    [
        Ticket(1, "abc", Priority.High, Priority.High, true, false, 10),
        Ticket(2, "bcd", Priority.Low, null, false, false, 9),
        Ticket(3, "cde", Priority.Normal, Priority.High, true, false, null),
        Ticket(4, "def", Priority.High, null, false, false, 100),
        Ticket(5, "efg", Priority.Normal, Priority.Low, true, true, 7),
        Ticket(6, "fgh", Priority.Low, null, true, false, 2),
    ];

    public static IEnumerable<TicketNote> TicketNotes() =>
    [
        new() { Id = 12, TicketId = new(1), Text = "n12" },
        new() { Id = 11, TicketId = new(1), Text = "n11" },
        new() { Id = 31, TicketId = new(3), Text = "n31" },
        new() { Id = 41, TicketId = new(4), Text = "n41" },
        new() { Id = 51, TicketId = new(5), Text = "n51" },
    ];

    // A hidden category the filter removes, a category without a prefix, and one without gadgets.
    public static IEnumerable<GadgetCategory> GadgetCategories() =>
    [
        new() { Id = 1, Name = "Books", Prefix = "BK" },
        new() { Id = 2, Name = "Games", Prefix = null },
        new() { Id = 3, Name = "_Hidden", Prefix = "H" },
        new() { Id = 4, Name = "Toys", Prefix = "TY" },
    ];

    // Nulls in every nullable column, a price below its cost, a zero discount that divides by zero, wildcards in notes,
    // names with spaces and in another case, a shipping date before the creation date, and a long beyond int.
    // A gadget out of stock, one in the Toys category, one in the hidden category, and one without a category.
    public static IEnumerable<Accessory> Accessories() =>
    [
        new() { Id = 1, Name = "case", GadgetId = 1, CategoryId = 1 },
        new() { Id = 2, Name = "cable", GadgetId = 4, CategoryId = 1 },
        new() { Id = 3, Name = "stand", GadgetId = 3, CategoryId = 4 },
        new() { Id = 4, Name = "sleeve", GadgetId = 2, CategoryId = 3 },
        new() { Id = 5, Name = "strap", GadgetId = 5, CategoryId = null },
    ];

    public static IEnumerable<Gadget> Gadgets() =>
    [
        new() { Id = 1, Name = "Dune", Code = "DU", Note = "50%_off", Price = 10m, Cost = 6m, Quantity = 12, Discount = 2, Stock = 5, Views = 100, Rating = 4.5, CreatedAt = GadgetDay(1), ShippedAt = GadgetDay(3), IsActive = true, IsFeatured = true, Shade = Shade.Active, CategoryId = 1 },
        new() { Id = 2, Name = "Emma", Code = null, Note = "a[b]", Price = 8.5m, Cost = null, Quantity = 3, Discount = null, Stock = 0, Views = 0, Rating = 3.0, CreatedAt = GadgetDay(2), ShippedAt = null, IsActive = false, IsFeatured = null, Shade = Shade.Draft, CategoryId = 1 },
        new() { Id = 3, Name = "  Halo ", Code = "HA", Note = null, Price = 60m, Cost = 70m, Quantity = 1, Discount = 1, Stock = 1, Views = 5_000_000_000, Rating = 2.25, CreatedAt = GadgetDay(3), ShippedAt = new DateTime(2025, 12, 31), IsActive = true, IsFeatured = false, Shade = Shade.Retired, CategoryId = 2 },
        new() { Id = 4, Name = "Zork", Code = "ZORK", Note = "", Price = 0m, Cost = 0m, Quantity = 0, Discount = 0, Stock = 3, Views = 7, Rating = 0, CreatedAt = GadgetDay(4), ShippedAt = null, IsActive = true, IsFeatured = null, Shade = Shade.Active, CategoryId = 2 },
        new() { Id = 5, Name = "doom", Code = "do", Note = "Doom_2", Price = 20m, Cost = 5m, Quantity = 7, Discount = null, Stock = 7, Views = 3, Rating = 5, CreatedAt = GadgetDay(5), ShippedAt = new DateTime(2026, 2, 1), IsActive = false, IsFeatured = true, Shade = Shade.Active, CategoryId = 2 },
    ];

    public static DateTime GadgetDay(int day) => new(2026, 1, day);

    // Labels of posts through a join without a class: one on several posts, one on a soft-deleted post only, one on none.
    public static IEnumerable<Label> Labels() =>
    [
        new() { Id = 1, Name = "draft" },
        new() { Id = 2, Name = "featured" },
        new() { Id = 3, Name = "archived" },
        new() { Id = 4, Name = "spare" },
    ];

    public static IEnumerable<(int PostId, int LabelId)> LabelPosts() => [(101, 1), (101, 2), (102, 2), (104, 3), (301, 1)];

    // A shelter without pets.
    public static IEnumerable<Shelter> Shelters() =>
    [
        new() { Id = 1, Name = "North" },
        new() { Id = 2, Name = "South" },
        new() { Id = 3, Name = "Empty" },
    ];

    // Each type of the hierarchy, a dog and a cat of the same color (stored in different columns), a pet without a
    // shelter, null colors, and a pet the root's filter hides. A cat with a toy and one without, two dogs with collars
    // and one without.
    public static IEnumerable<Shelf> Shelves() =>
    [
        new() { Id = 1, Name = "Front" },
        new() { Id = 2, Name = "Back" },
        new() { Id = 3, Name = "Empty" },
    ];

    public static IEnumerable<Publisher> Publishers() =>
    [
        new() { Id = 1, Name = "Ace" },
        new() { Id = 2, Name = "Orbit" },
    ];

    // Media of every type, one archived, which the root's filter hides, and one on no shelf.
    public static IEnumerable<Media> Media() =>
    [
        new Book { Id = 1, Title = "Dune", Year = 1965, Pages = 412, Format = "paper", PublisherId = 1, ShelfId = 1 },
        new Book { Id = 2, Title = "Emma", Year = 1815, Pages = 300, ShelfId = 2 },
        new Film { Id = 3, Title = "Alien", Year = 1979, Minutes = 117, Format = "dvd", ShelfId = 1 },
        new Series { Id = 4, Title = "Lost", Year = 2004, Minutes = 45, Format = "dvd", Seasons = 6, ShelfId = 2 },
        new Book { Id = 5, Title = "Old", Year = 1900, Pages = 10, IsArchived = true, PublisherId = 2, ShelfId = 1 },
        new Film { Id = 6, Title = "Up", Year = 2009, Minutes = 96, Format = "stream" },
    ];

    public static IEnumerable<Invoice> Invoices() =>
    [
        new() { Id = 1, Number = "INV-1" },
        new() { Id = 2, Number = "INV-2" },
        new() { Id = 3, Number = "INV-3" },
    ];

    // Payments of every type, keys unique across their tables, one void, which the root's filter hides.
    public static IEnumerable<Payment> Payments() =>
    [
        new CardPayment { Id = 1, Amount = 10.50m, InvoiceId = 1, Last4 = "4242", Reference = "c1" },
        new BankPayment { Id = 2, Amount = 25.00m, InvoiceId = 1, Iban = "DE00", Reference = "b2" },
        new WirePayment { Id = 3, Amount = 100.00m, InvoiceId = 2, Iban = "FR11", Swift = "ABCD" },
        new CardPayment { Id = 4, Amount = 5.25m, InvoiceId = 2, Last4 = "1111" },
        new BankPayment { Id = 5, Amount = 7.00m, InvoiceId = 3, Iban = "NL22", Reference = "b5" },
        new CardPayment { Id = 6, Amount = 1.00m, InvoiceId = 3, Last4 = "0000", IsVoid = true },
    ];

    public static IEnumerable<Pet> Pets() =>
    [
        new Cat { Id = 1, Name = "Tom", Lives = 9, Color = "black", ShelterId = 1, ToyId = 1 },
        new Dog { Id = 2, Name = "Rex", Breed = "Lab", Color = "brown", ShelterId = 1 },
        new Puppy { Id = 3, Name = "Bit", Breed = "Pug", Color = "black", AgeWeeks = 8, ShelterId = 2 },
        new Cat { Id = 4, Name = "Kit", Lives = 3, Color = null, ShelterId = 2 },
        new Dog { Id = 5, Name = "Ace", Breed = "Pug", Color = null, ShelterId = null },
        new Cat { Id = 6, Name = "_Ghost", Lives = 7, Color = "white", ShelterId = 1, ToyId = 2 },
    ];

    // A toy no cat has.
    public static IEnumerable<Toy> Toys() =>
    [
        new() { Id = 1, Name = "ball" },
        new() { Id = 2, Name = "mouse" },
        new() { Id = 3, Name = "bell" },
    ];

    public static IEnumerable<Collar> Collars() =>
    [
        new() { Id = 1, DogId = 2, Color = "red" },
        new() { Id = 2, DogId = 2, Color = "blue" },
        new() { Id = 3, DogId = 3, Color = "red" },
    ];

    // Assets of a table per type: a machine with a warranty and one without, a tool, and a plain asset.
    public static IEnumerable<Asset> Assets() =>
    [
        new Asset { Id = 1, Name = "desk", Spot = new() { City = "Oslo", Zone = 1 }, Tags = ["wood"] },
        new Machine { Id = 2, Name = "lathe", Spot = new() { City = "Rome", Zone = 2 }, Tags = ["metal", "big"], Power = 5, Warranty = new() { Years = 3, Vendor = "Acme" } },
        new Machine { Id = 3, Name = "drill", Spot = new() { City = "Oslo", Zone = 3 }, Power = 2 },
        new Tool { Id = 4, Name = "saw", Spot = new() { City = "Lima", Zone = 1 }, Size = new() { Width = 3, Height = 40 } },
    ];

    // Passes of a table per concrete type, each with a seat and codes.
    public static IEnumerable<Pass> Passes() =>
    [
        new RailPass { Id = 1, Price = 12.5m, Seat = new() { Row = 4, Number = 2 }, Codes = [7, 9], Coach = "B", Route = new() { From = "Oslo", To = "Bergen" } },
        new RailPass { Id = 2, Price = 30m, Seat = new() { Row = 1, Number = 1 }, Coach = "A", Route = new() { From = "Rome", To = "Pisa" } },
        new BusPass { Id = 3, Price = 2m, Seat = new() { Row = 9, Number = 3 }, Codes = [1], Line = 42 },
    ];

    // A club with an active member, one with only inactive ones and one without members, which its filter hides.
    public static IEnumerable<Club> Clubs() =>
    [
        new Club { Id = 1, Name = "c1", Members = [new Member { Id = 1, Name = "m1", IsActive = true }, new Member { Id = 2, Name = "m2" }] },
        new Club { Id = 2, Name = "c2", Members = [new Member { Id = 3, Name = "m3" }] },
        new Club { Id = 3, Name = "c3" },
        new Club { Id = 4, Name = "c4", Members = [new Member { Id = 4, Name = "m4", IsActive = true }] },
    ];

    // Stores with an office in a table of its own or none, and a dock of a type customers own too.
    public static IEnumerable<Store> Stores() =>
    [
        new Store { Id = 1, Name = "s1", Office = new Office { City = "Lyon", Floor = 1, Phone = "11" }, Dock = new Location { City = "Lyon", Floor = 0 } },
        new Store { Id = 2, Name = "s2" },
        new Store { Id = 3, Name = "s3", Office = new Office { City = "Nice", Floor = 2 } },
    ];

    // Two cars with engines and drivers, one shared, and a bike, which has no engine.
    public static IEnumerable<Vehicle> Vehicles()
    {
        var al = new Driver { Id = 1, Name = "Al" };
        var bo = new Driver { Id = 2, Name = "Bo" };
        return
        [
            new Car { Id = 1, Name = "c1", Engine = new Engine { Power = 100, Fuel = "gas" }, Drivers = [al, bo] },
            new Car { Id = 2, Name = "c2", Engine = new Engine { Power = 50, Fuel = "ev" }, Drivers = [bo] },
            new Bike { Id = 3, Name = "b3", Gears = 7 },
            new Car { Id = 4, Name = "c4", Engine = new Engine { Power = 70, Fuel = "ev" } },
            new Bike { Id = 5, Name = "b5", Gears = 21 },
        ];
    }

    // Two customers in one city, a nested country shared by two, an optional owned work place missing for one.
    public static IEnumerable<Customer> Customers() =>
    [
        Customer(1, "Ann", "Rue 1", "Paris", "FR", "France", 12.5m, "EUR", new Location { City = "Lyon", Floor = 3 }),
        Customer(2, "Bob", "Main 2", "Berlin", "DE", "Germany", 3m, "EUR", null),
        Customer(3, "Cid", "Rue 3", "Paris", "FR", "France", 30m, "USD", new Location { City = "Paris", Floor = 1 }),
        Customer(4, "Dee", "Elm 4", "Bonn", "DE", "Germany", 0m, "EUR", new Location { City = "Bonn", Floor = 0 }),
    ];

    public static IEnumerable<Shipment> Shipments() =>
    [
        new() { Id = 1, CustomerId = 1, ShipTo = Address("Rue 1", "Paris", "FR", "France") },
        new() { Id = 2, CustomerId = 2, ShipTo = Address("Elm 9", "Bonn", "DE", "Germany") },
        new() { Id = 3, CustomerId = 1, ShipTo = Address("Quai 5", "Lyon", "FR", "France") },
    ];

    private static Customer Customer(int id, string name, string street, string city, string code, string country, decimal amount, string currency, Location? work)
        => new()
        {
            Id = id,
            Name = name,
            Home = Address(street, city, code, country),
            Balance = new Money { Amount = amount, Currency = currency },
            Work = work,
            Phones = id switch
            {
                1 => [new Phone { Number = "111", Kind = "mobile" }, new Phone { Number = "222", Kind = "home" }],
                2 => [new Phone { Number = "333", Kind = "home" }],
                3 => [new Phone { Number = "444", Kind = "home" }, new Phone { Number = "555", Kind = "work" }, new Phone { Number = "666", Kind = "mobile" }],
                _ => [],
            },
            Prefs = id switch
            {
                1 => new Prefs { Theme = "dark", Size = 12, Alerts = [new Alert { Name = "mail", On = true }, new Alert { Name = "sms", On = false }] },
                2 => new Prefs { Theme = "light", Size = 10 },
                4 => new Prefs { Theme = "dark", Size = 9, Alerts = [new Alert { Name = "push", On = false }] },
                _ => null,
            },
            Visits = id switch
            {
                1 => [new Visit { At = new DateTime(2025, 1, 1, 8, 30, 0), Pages = 5, Device = new Device { Name = "phone", Os = "ios" } }, new Visit { At = new DateTime(2025, 1, 2), Pages = 2 }],
                2 => [new Visit { At = new DateTime(2025, 2, 1), Pages = 1, Device = new Device { Name = "laptop" } }],
                4 => [new Visit { At = new DateTime(2025, 3, 1), Pages = 7 }],
                _ => [],
            },
            Labels = id switch
            {
                1 => ["vip", "new"],
                2 => ["new"],
                3 => ["vip", "gold", "old"],
                _ => [],
            },
            Scores = id switch
            {
                1 => [1, 9],
                2 => [4],
                3 => [7, 2, 5],
                _ => [],
            },
#if NET10_0_OR_GREATER
            Geo = new Geo { Lat = 40 + (id * 3.5), Lng = id * 1.25 },
            Notes = id switch
            {
                1 => [new Note { Text = "good", Stars = 5 }, new Note { Text = "late", Stars = 2 }],
                3 => [new Note { Text = "ok", Stars = 3 }],
                _ => [],
            },
#endif
        };

    private static Address Address(string street, string city, string code, string country)
        => new() { Street = street, City = city, Country = new Country { Code = code, Name = country } };

    public static Guid ExternalId(int id) => new($"00000000-0000-0000-0000-{id:D12}");

    public static int Revision(int id) => id * 10;

    private static Blog Blog(
        int id,
        string name,
        int rating,
        bool isActive,
        int? views,
        Status status,
        DateTime createdAt,
        decimal price,
        bool isDeleted = false,
        int tenantId = SqlServerFixture.Tenant)
        => new()
        {
            Id = id,
            Name = name,
            Rating = rating,
            IsActive = isActive,
            Views = views,
            Status = status,
            CreatedAt = createdAt,
            Price = price,
            ExternalId = ExternalId(id),
            IsDeleted = isDeleted,
            TenantId = tenantId,
            AuthorId = BlogAuthors.TryGetValue(id, out var authorId) ? authorId : null,
        };

    private static Post Post(int id, int blogId, string title, bool isDeleted = false)
        => new() { Id = id, BlogId = blogId, Title = title, IsDeleted = isDeleted };

    private static Comment Comment(int id, int postId, string text) => new() { Id = id, PostId = postId, Text = text };

    private static Ticket Ticket(int id, string code, Priority priority, Priority? escalated, bool isOpen, bool isArchived, int? points)
        => new()
        {
            Id = new(id),
            Code = code,
            Priority = priority,
            Escalated = escalated,
            IsOpen = isOpen,
            IsArchived = isArchived,
            Points = points,
            DueAt = new DateTime(2024, 2, id, 9, 30, 0, DateTimeKind.Utc),
            Link = id % 3 == 0 ? null : new Uri($"https://t.example/{code}"),
            Contact = id % 2 == 0 ? null : new Email($"{code}@t{id % 3}.example"),
            Labels = id % 2 == 0 ? [] : [code, "l" + id],
            Watchers = id % 3 == 0 ? [] : [id, id * 10],
            Owner = id % 4 == 0 ? null : new Handle("o" + (id % 3)),
            Steps = id % 2 == 1 ? [] : [id, 1, id + 2],
        };
}
