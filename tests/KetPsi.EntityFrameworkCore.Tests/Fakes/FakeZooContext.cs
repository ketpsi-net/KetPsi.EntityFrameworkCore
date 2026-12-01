using System.Data.Common;
using System.Reflection;
using KetPsi.EntityFrameworkCore.Infrastructure;
using KetPsi.EntityFrameworkCore.SqlServer;
using KetPsi.EntityFrameworkCore.TestUtilities;
using KetPsi.EntityFrameworkCore.Tests.TestModel;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Tests.Fakes;

/// <summary>The zoo's table-per-hierarchy model over a fake connection, with a reader for each concrete type.</summary>
public sealed class FakeZooContext(FakeDbConnection connection, QueryTrackingBehavior tracking = QueryTrackingBehavior.TrackAll) : DbContext
{
    private static readonly Type[] EntityTypes = [typeof(Cat), typeof(Dog), typeof(Puppy), typeof(Keeper), typeof(Toy), typeof(Vehicle), typeof(Car)];

    public DbSet<Animal> Animals => Set<Animal>();

    public DbSet<Cat> Cats => Set<Cat>();

    public DbSet<Dog> Dogs => Set<Dog>();

    public DbSet<Keeper> Keepers => Set<Keeper>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public static void EnsureRegistered()
    {
        SqlDialects.Register(SqlServerDialect.Instance);
        EntityReaders.Register(new ReflectionReader<Cat>());
        EntityReaders.Register(new ReflectionReader<Dog>());
        EntityReaders.Register(new ReflectionReader<Puppy>());
        EntityReaders.Register(new ReflectionReader<Keeper>());
        EntityReaders.Register(new ReflectionReader<Toy>());
        EntityReaders.Register(new ReflectionReader<Vehicle>());
        EntityReaders.Register(new ReflectionReader<Car>());
        foreach (var type in EntityTypes.Append(typeof(Animal)))
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (!property.PropertyType.IsValueType && property.PropertyType != typeof(string))
                {
                    EntityNavigations.Register(new ReflectionNavigationAccessor(type, property));
                }
            }
        }
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.UseSqlServer(connection).UseQueryTrackingBehavior(tracking);

    protected override void OnModelCreating(ModelBuilder modelBuilder) => ZooContext.Configure(modelBuilder);

    private sealed class ReflectionReader<T> : IEntityReader<T>
        where T : class, new()
    {
        private readonly PropertyInfo[] _properties =
            [.. typeof(T).GetProperties().Where(p => p.PropertyType.IsValueType || p.PropertyType == typeof(string))];

        public IReadOnlyList<string> PropertyNames => [.. _properties.Select(p => p.Name)];

        public T Read(DbDataReader reader, ReadOnlySpan<int> ordinals)
        {
            var entity = new T();
            for (var i = 0; i < _properties.Length; i++)
            {
                if (ordinals[i] >= 0 && !reader.IsDBNull(ordinals[i]))
                {
                    _properties[i].SetValue(entity, reader.GetValue(ordinals[i]));
                }
            }

            return entity;
        }
    }

    private sealed class ReflectionNavigationAccessor(Type entityType, PropertyInfo property) : INavigationAccessor
    {
        public Type EntityType { get; } = entityType;

        public string NavigationName => property.Name;

        public void SetReference(object entity, object? value) => property.SetValue(entity, value);

        public void EnsureCollection(object entity)
        {
            if (property.GetValue(entity) is null)
            {
                property.SetValue(entity, Activator.CreateInstance(property.PropertyType));
            }
        }

        public void AddToCollection(object entity, object item)
        {
            EnsureCollection(entity);
            ((System.Collections.IList)property.GetValue(entity)!).Add(item);
        }
    }
}
