// Navigations of derived types: a cat's toy and a dog's collars, included through a cast or as from a query of pets,
// after a collection of pets, with a filter, and read through a cast in conditions and projections.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Pet> IncludeCatToy(DiffDb db) => db.Pets.Include(p => (p as Cat)!.Toy).ToList();

    public static List<Pet> IncludeCatToyNoTracking(DiffDb db) => db.Pets.AsNoTracking().Include(p => ((Cat)p).Toy).ToList();

    public static List<Pet> IncludeDogCollars(DiffDb db) => db.Pets.Include(p => ((Dog)p).Collars).ToList();

    public static List<Pet> IncludeDogCollarsNoTracking(DiffDb db) => db.Pets.AsNoTracking().Include(p => (p as Dog)!.Collars).ToList();

    public static List<Pet> IncludeDogCollarsIdentityResolution(DiffDb db)
        => db.Pets.AsNoTrackingWithIdentityResolution().Include(p => ((Dog)p).Collars).Include(p => ((Cat)p).Toy).ToList();

    public static List<Pet> IncludePuppyCollars(DiffDb db) => db.Pets.AsNoTracking().Include(p => ((Puppy)p).Collars).ToList();

    public static List<Shelter> IncludeShelterPetsThenToy(DiffDb db)
        => db.Shelters.Include(s => s.Pets).ThenInclude(p => (p as Cat)!.Toy).ToList();

    public static List<Shelter> IncludeShelterPetsThenCollars(DiffDb db)
        => db.Shelters.AsNoTracking().Include(s => s.Pets).ThenInclude(p => (p as Dog)!.Collars).ToList();

    public static List<Pet> IncludeFilteredDogCollars(DiffDb db, string color)
        => db.Pets.AsNoTracking().Include(p => ((Dog)p).Collars.Where(c => c.Color != color)).ToList();

    public static List<Collar> CollarsIncludeDogThenShelter(DiffDb db) => db.Collars.Include(c => c.Dog).ThenInclude(d => d!.Shelter).ToList();

    public static List<Dog> DogsIncludeCollars(DiffDb db) => db.Dogs.AsNoTracking().Include(d => d.Collars).ToList();

    public static List<Cat> CatsOfTypeIncludeToy(DiffDb db) => db.Pets.OfType<Cat>().Include(c => c.Toy).ToList();

    public static List<Collar> CollarsIncludeDog(DiffDb db) => db.Collars.AsNoTracking().Include(c => c.Dog).ToList();

    public static List<int> PetsWithToyNamed(DiffDb db, string name) => db.Pets.Where(p => ((Cat)p).Toy!.Name == name).Select(p => p.Id).ToList();

    public static List<Pet> PetsWithToyAs(DiffDb db, string name) => db.Pets.AsNoTracking().Where(p => (p as Cat)!.Toy!.Name != name).ToList();

    public static List<int> PetsWithoutToy(DiffDb db) => db.Pets.Where(p => ((Cat)p).Toy == null).Select(p => p.Id).ToList();

    public static List<int> PetsOrderedByToy(DiffDb db) => db.Pets.OrderBy(p => ((Cat)p).Toy!.Name).ThenBy(p => p.Id).Select(p => p.Id).ToList();

    public static object PetToyNames(DiffDb db) => db.Pets.Select(p => new { p.Id, Toy = (p as Cat)!.Toy!.Name }).ToList();

    public static List<int> PetsWithCollar(DiffDb db, string color)
        => db.Pets.Where(p => ((Dog)p).Collars.Any(c => c.Color == color)).Select(p => p.Id).ToList();

    public static List<int> PuppiesWithCollars(DiffDb db) => db.Pets.Where(p => ((Puppy)p).Collars.Any()).Select(p => p.Id).ToList();

    public static object PetCollarCounts(DiffDb db) => db.Pets.Select(p => new { p.Id, Count = ((Dog)p).Collars.Count() }).ToList();

    public static List<int> CollarsOfDogsNamed(DiffDb db, string name) => db.Collars.Where(c => c.Dog!.Name != name).Select(c => c.Id).ToList();

    public static List<Toy?> PetToys(DiffDb db) => db.Pets.Select(p => (p as Cat)!.Toy).ToList();

    public static object PetCollarColors(DiffDb db) => db.Pets.Select(p => new { p.Id, Colors = ((Dog)p).Collars.Select(c => c.Color).ToList() }).ToList();

    public static object SelectManyDogCollars(DiffDb db) => db.Pets.SelectMany(p => ((Dog)p).Collars, (p, c) => new { p.Name, c.Color }).ToList();
}
