#if NET10_0_OR_GREATER
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

/// <summary>A document with an embedding in a <c>vector</c> column, which only SQL Server 2025 has.</summary>
public sealed class Doc
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    [Column(TypeName = "vector(3)")]
    public SqlVector<float> Embedding { get; set; }
}

/// <summary>The model of the vector tests, created in a SQL Server 2025 database of its own.</summary>
public sealed class VectorDb(string connectionString, CommandCounter? counter = null) : DbContext
{
    public DbSet<Doc> Docs => Set<Doc>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("vec");
        modelBuilder.Entity<Doc>().Property(d => d.Id).ValueGeneratedNever();
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlServer(connectionString);
        if (counter is not null)
        {
            optionsBuilder.AddInterceptors(counter);
        }
    }
}
#endif
