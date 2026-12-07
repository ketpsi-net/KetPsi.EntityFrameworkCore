// Complex values read whole, compared whole, and aggregated in groups.
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

public static partial class Queries
{
    public static List<Money> CustomerMoney(DiffDb db) => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Balance).ToList();

    public static object CustomerIdsAndMoney(DiffDb db) => db.Customers.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, c.Balance }).ToList();

    public static List<int> CustomersAtHome(DiffDb db, string street, string city, string code, string country)
    {
        var home = new Address { Street = street, City = city, Country = new Country { Code = code, Name = country } };
        return db.Customers.Where(c => c.Home == home).Select(c => c.Id).ToList();
    }

    public static List<int> CustomersNotAtHome(DiffDb db, string street, string city, string code, string country)
    {
        var home = new Address { Street = street, City = city, Country = new Country { Code = code, Name = country } };
        return db.Customers.Where(c => c.Home != home).Select(c => c.Id).ToList();
    }

    public static List<int> CustomersWithMoney(DiffDb db, decimal amount, string currency)
    {
        var money = new Money { Amount = amount, Currency = currency };
        return db.Customers.Where(c => c.Balance.Equals(money)).Select(c => c.Id).ToList();
    }

    public static List<int> CustomersInCountryOf(DiffDb db, string code, string name)
    {
        var country = new Country { Code = code, Name = name };
        return db.Customers.Where(c => c.Home.Country == country).Select(c => c.Id).ToList();
    }

    public static List<int> CustomersInFrance(DiffDb db)
        => db.Customers.Where(c => c.Home.Country == new Country { Code = "FR", Name = "France" }).Select(c => c.Id).ToList();

    public static object CustomerBalancesPerCity(DiffDb db)
        => db.Customers.GroupBy(c => c.Home.City).Select(g => new { g.Key, Sum = g.Sum(c => c.Balance.Amount), Code = g.Max(c => c.Home.Country.Code) }).ToList();

    public static List<Vehicle> Vehicles(DiffDb db) => db.Vehicles.AsNoTracking().OrderBy(v => v.Id).ToList();

    public static List<Vehicle> VehiclesTracked(DiffDb db) => db.Vehicles.OrderBy(v => v.Id).ToList();

    public static List<Car> CarsTracked(DiffDb db) => db.Cars.OrderBy(c => c.Id).ToList();

    public static List<int> CarsWithPower(DiffDb db, int power) => db.Cars.Where(c => c.Engine.Power > power).Select(c => c.Id).ToList();

    public static List<int> VehiclesWithPower(DiffDb db, int power) => db.Vehicles.Where(v => ((Car)v).Engine.Power > power).OrderBy(v => v.Id).Select(v => v.Id).ToList();

    public static List<int> VehiclesOrderedByPower(DiffDb db) => db.Vehicles.OrderBy(v => ((Car)v).Engine.Power).ThenBy(v => v.Id).Select(v => v.Id).ToList();

    public static object CarEngines(DiffDb db) => db.Cars.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, c.Engine, c.Engine.Fuel }).ToList();

    public static List<int> CarsWithEngine(DiffDb db, int power, string fuel)
    {
        var engine = new Engine { Power = power, Fuel = fuel };
        return db.Cars.Where(c => c.Engine == engine).Select(c => c.Id).ToList();
    }

    public static object CarPowerPerFuel(DiffDb db)
        => db.Cars.GroupBy(c => c.Engine.Fuel).Select(g => new { g.Key, Power = g.Sum(c => c.Engine.Power), Count = g.Count() }).ToList();

    public static object UpdateCarPower(DiffDb db)
    {
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var updated = db.Cars.Where(c => c.Engine.Fuel == "ev").ExecuteUpdate(s => s.SetProperty(c => c.Engine.Power, c => c.Engine.Power + 5));
            return new { Updated = updated, Vehicles = db.Vehicles.AsNoTracking().OrderBy(v => v.Id).ToList() };
        }
        finally
        {
            transaction.Rollback();
        }
    }
}
