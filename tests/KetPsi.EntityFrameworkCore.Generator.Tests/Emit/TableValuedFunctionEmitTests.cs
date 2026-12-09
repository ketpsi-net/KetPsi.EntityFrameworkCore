using KetPsi.EntityFrameworkCore.Generator.Emit;
using KetPsi.EntityFrameworkCore.Generator.Tests.Infrastructure;

namespace KetPsi.EntityFrameworkCore.Generator.Tests.Emit;

/// <summary>
/// Table-valued functions with parameters: the context's method that returns <c>FromExpression</c> of a call to itself
/// starts a query at the function.
/// </summary>
public sealed class TableValuedFunctionEmitTests
{
    private const string Context = """
        public sealed class Gadget
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
            public int Quantity { get; set; }
        }

        public sealed class ShopDb : DbContext
        {
            public DbSet<Gadget> Gadgets => Set<Gadget>();

            public IQueryable<Gadget> GadgetsOver(int min, string prefix) => FromExpression(() => GadgetsOver(min, prefix));

            public IQueryable<Gadget> Cheap() => Gadgets.Where(g => g.Quantity > 0);
        }

        """;

    private const string Queries = """
        public static class Queries
        {
            public static object Run(ShopDb db, int min)
            {
                var gadgets = db.GadgetsOver(min, "a");
                return (db.GadgetsOver(min, "b").Where(g => g.Quantity > 1).ToList(), gadgets.Count(), db.Cheap().ToList());
            }
        }
        """;

    [Fact]
    public void FunctionInSource_StartsTheQueryAtTheFunction()
    {
        var run = GeneratorHost.Run(TestSources.Usings + "namespace Shop;\n\n" + Context + Queries);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());
        var generated = run.Generated(InterceptorEmitter.HintName);
        Assert.Equal(2, CountOf(generated, ".FromFunction<global::Shop.Gadget>(@this, \"GadgetsOver\", new object?[] { @min, @prefix })"));

        // A method whose body is anything else is the method's own query.
        Assert.DoesNotContain("\"Cheap\"", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void FunctionInReferencedAssembly_FallsBackToTheMethod()
    {
        var model = GeneratorHost.CompileReference("ShopModel", TestSources.Usings + "namespace Shop;\n\n" + Context);
        var run = GeneratorHost.Run(TestSources.Usings + "namespace Shop;\n\n" + Queries, extraReferences: model);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.OutputProblems());

        // The body can't be read: the method runs as it is when the model maps no function to it.
        var generated = run.Generated(InterceptorEmitter.HintName);
        Assert.Contains("?? @this.GadgetsOver(@min, @prefix);", generated, StringComparison.Ordinal);
        Assert.Contains("?? @this.Cheap();", generated, StringComparison.Ordinal);
    }

    private static int CountOf(string text, string value)
        => (text.Length - text.Replace(value, "", StringComparison.Ordinal).Length) / value.Length;
}
