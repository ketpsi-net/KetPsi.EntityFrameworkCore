// Table-per-hierarchy queries: the root's set reads each row as its type, derived sets and type tests read the
// discriminator, a derived type's property is read through a cast, and the root's query filter applies to them all.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Pet> Pets(DiffDb db) => db.Pets.AsNoTracking().ToList();

    public static List<Pet> PetsTracked(DiffDb db) => db.Pets.ToList();

    public static List<Dog> Dogs(DiffDb db) => db.Dogs.AsNoTracking().ToList();

    public static List<Cat> CatsOrderedByLives(DiffDb db) => db.Cats.AsNoTracking().OrderBy(c => c.Lives).ThenBy(c => c.Id).ToList();

    public static List<Pet> PetsIgnoringFilters(DiffDb db) => db.Pets.IgnoreQueryFilters().AsNoTracking().ToList();

    public static List<Pet> PetsThatAreCats(DiffDb db) => db.Pets.AsNoTracking().Where(p => p is Cat).ToList();

    public static List<Pet> PetsThatAreNotDogs(DiffDb db) => db.Pets.AsNoTracking().Where(p => !(p is Dog)).ToList();

    public static List<Pet> PetsThatAreCatsOrPuppies(DiffDb db) => db.Pets.AsNoTracking().Where(p => p is Cat || p is Puppy).ToList();

    public static List<Pet> PetsExactlyDogs(DiffDb db) => db.Pets.AsNoTracking().Where(p => p.GetType() == typeof(Dog)).ToList();

    public static List<Pet> PetsNotExactlyDogs(DiffDb db) => db.Pets.AsNoTracking().Where(p => p.GetType() != typeof(Dog)).ToList();

    public static List<Dog> PetsOfTypeDog(DiffDb db) => db.Pets.OfType<Dog>().AsNoTracking().ToList();

    public static List<Cat> PetsNotNamedOfTypeCat(DiffDb db, string name)
        => db.Pets.Where(p => p.Name != name).OfType<Cat>().AsNoTracking().ToList();

    public static List<Puppy> PetsOfTypePuppyYoungerThan(DiffDb db, int weeks)
        => db.Pets.OfType<Puppy>().Where(p => p.AgeWeeks < weeks).AsNoTracking().ToList();

    public static List<Pet> PetsWithMoreLivesThan(DiffDb db, int lives) => db.Pets.AsNoTracking().Where(p => ((Cat)p).Lives > lives).ToList();

    public static List<Pet> PetsWithDogColor(DiffDb db, string color) => db.Pets.AsNoTracking().Where(p => (p as Dog)!.Color == color).ToList();

    public static List<Pet> PetsWithCatColor(DiffDb db, string color) => db.Pets.AsNoTracking().Where(p => ((Cat)p).Color == color).ToList();

    public static List<Dog> DogsWithColor(DiffDb db, string color) => db.Dogs.AsNoTracking().Where(d => d.Color == color).ToList();

    public static List<Pet> PetsOrderedByLives(DiffDb db) => db.Pets.AsNoTracking().OrderBy(p => ((Cat)p).Lives).ThenBy(p => p.Id).ToList();

    public static List<Pet> PetsByDiscriminator(DiffDb db, string kind)
        => db.Pets.AsNoTracking().Where(p => EF.Property<string>(p, "Discriminator") == kind).ToList();

    public static List<Cat?> PetsAsCats(DiffDb db) => db.Pets.AsNoTracking().Select(p => p as Cat).ToList();

    public static List<Cat?> PetsAsCatsTracked(DiffDb db) => db.Pets.Select(p => p as Cat).ToList();

    public static object PetLives(DiffDb db) => db.Pets.Select(p => new { p.Id, Lives = (int?)((Cat)p).Lives }).ToList();

    public static List<int> PetLivesNotNullable(DiffDb db) => db.Pets.Select(p => ((Cat)p).Lives).ToList();

    public static List<Shelter> SheltersWithCatsOfLives(DiffDb db, int lives)
        => db.Shelters.AsNoTracking().Where(s => s.Pets.OfType<Cat>().Any(c => c.Lives > lives)).ToList();

    public static List<Shelter> SheltersWithDogs(DiffDb db) => db.Shelters.AsNoTracking().Where(s => s.Pets.Any(p => p is Dog)).ToList();

    public static List<Shelter> SheltersWithPets(DiffDb db) => db.Shelters.AsNoTracking().Include(s => s.Pets).ToList();

    public static List<Shelter> SheltersWithPetsTracked(DiffDb db) => db.Shelters.Include(s => s.Pets).ToList();

    public static List<Pet> PetsWithShelter(DiffDb db) => db.Pets.AsNoTracking().Include(p => p.Shelter).ToList();

    public static object PetsPerKind(DiffDb db) => db.Pets.GroupBy(p => p is Dog).Select(g => new { g.Key, Count = g.Count() }).ToList();

    // Including back the navigation just included is EF Core's NavigationBaseIncludeIgnored warning, an error by default.
    public static List<Blog> IncludePostsThenBlog(DiffDb db) => db.Blogs.Include(b => b.Posts).ThenInclude(p => p.Blog).ToList();

    public static List<Blog> IncludePostsThenBlogIdentityResolution(DiffDb db)
        => db.Blogs.AsNoTrackingWithIdentityResolution().Include(b => b.Posts).ThenInclude(p => p.Blog).ToList();

    public static object SelectBlogWithPostsThenBlog(DiffDb db) => db.Blogs.Include(b => b.Posts).ThenInclude(p => p.Blog).Select(b => new { b.Id, Blog = b }).ToList();

    public static List<Post> IncludeBlogThenPostsThenBlog(DiffDb db) => db.Posts.AsNoTracking().Include(p => p.Blog).ThenInclude(b => b.Posts).ThenInclude(p => p.Blog).ToList();

    public static int CountDogs(DiffDb db) => db.Dogs.Count();

    public static object DeletePuppies(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var deleted = db.Pets.OfType<Puppy>().ExecuteDelete();
            return new { Deleted = deleted, Pets = db.Pets.IgnoreQueryFilters().AsNoTracking().OrderBy(p => p.Id).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }

    public static object DeleteDogs(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var deleted = db.Dogs.ExecuteDelete();
            return new { Deleted = deleted, Pets = db.Pets.IgnoreQueryFilters().AsNoTracking().OrderBy(p => p.Id).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }
}
