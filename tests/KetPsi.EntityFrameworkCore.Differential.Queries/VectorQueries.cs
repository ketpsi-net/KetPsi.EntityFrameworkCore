#if NET10_0_OR_GREATER
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;

namespace KetPsi.EntityFrameworkCore.Differential;

// EF.Functions.VectorDistance of SQL Server 2025, run by VectorDistanceTests against a SQL Server 2025 container.
public static class VectorQueries
{
    public static List<int> NearestByCosine(VectorDb db, SqlVector<float> probe)
        => db.Docs.OrderBy(d => EF.Functions.VectorDistance("cosine", d.Embedding, probe)).ThenBy(d => d.Id).Take(3).Select(d => d.Id).ToList();

    public static List<Doc> NearestDocs(VectorDb db, SqlVector<float> probe, int count)
        => db.Docs.AsNoTracking().OrderBy(d => EF.Functions.VectorDistance("euclidean", d.Embedding, probe)).ThenBy(d => d.Id).Take(count).ToList();

    public static object EuclideanDistances(VectorDb db, SqlVector<float> probe)
        => db.Docs.OrderBy(d => d.Id).Select(d => new { d.Id, Distance = EF.Functions.VectorDistance("euclidean", d.Embedding, probe) }).ToList();

    public static List<int> WithinDot(VectorDb db, SqlVector<float> probe, double limit)
        => db.Docs.Where(d => EF.Functions.VectorDistance("dot", d.Embedding, probe) < limit).OrderBy(d => d.Id).Select(d => d.Id).ToList();

    public static int CountWithinCosine(VectorDb db, SqlVector<float> probe, double limit)
        => db.Docs.Count(d => EF.Functions.VectorDistance("cosine", d.Embedding, probe) <= limit);

    // From EF Core 11 on, a vector isn't loaded with its entity, but it is when projected.
    public static List<SqlVector<float>> Embeddings(VectorDb db) => db.Docs.OrderBy(d => d.Id).Select(d => d.Embedding).ToList();

    public static object TitlesAndEmbeddings(VectorDb db, int id) => db.Docs.Where(d => d.Id > id).OrderBy(d => d.Id).Select(d => new { d.Title, d.Embedding }).ToList();

    public static List<Doc> Docs(VectorDb db) => db.Docs.AsNoTracking().OrderBy(d => d.Id).ToList();

    public static List<Doc> Tracked(VectorDb db, int id) => db.Docs.Where(d => d.Id == id).ToList();
}
#endif
