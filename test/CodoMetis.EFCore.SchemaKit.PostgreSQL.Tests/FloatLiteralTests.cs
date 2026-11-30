using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public sealed class Measure
{
    public int Id { get; set; }
    public int Code { get; set; }
    public float Ratio { get; set; }
    public float? Maybe { get; set; }
}

/// <summary>
/// A float compared with a <c>real</c> column (issue 127). Its shortest digits, <c>0.1</c> for
/// <c>0.1f</c>, are a numeric to PostgreSQL, which compares it with a real as double precision,
/// where the column holds 0.100000001490116: the condition was true of no row that holds
/// <c>0.1f</c>. EF Core's own query for the lambda writes the same <c>0.1</c> and selects no
/// such row either, so it is no oracle here; the rows a unique index refuses are.
/// </summary>
[TestClass]
public sealed class FloatLiteralTests
{
    private static float Captured = 0.1f;

    internal sealed class Conditions : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Measure>().ToTable("measures").DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Code, where: x => x.Ratio == 0.1f, name: "ix_written"),
                pg.BTree(x => x.Code, where: x => x.Ratio > Captured, name: "ix_captured"),
                pg.BTree(x => x.Code, where: x => x.Maybe == 0.1f, name: "ix_nullable"),
                pg.BTree(x => x.Code, where: x => x.Ratio == 5.5f, name: "ix_exact"),
            ]);
    }

    internal sealed class UniqueWhereTheRatioIsATenth : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Measure>().ToTable("measures")
                .DeclarePostgres(pg => [pg.Unique(x => x.Code, where: x => x.Ratio == 0.1f, name: "ux_measure_tenth")]);
    }

    [TestMethod]
    public void A_float_is_written_as_the_double_it_is()
    {
        using var context = Contexts.Of<Conditions>();
        var measure = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Measure))!;

        string Where(string name) => measure.FindDeclaration<PgIndex>(name)!.Where!.Template.ToString();

        Assert.AreEqual("{Ratio} = 0.10000000149011612", Where("ix_written"));
        Assert.AreEqual("{Ratio} > 0.10000000149011612", Where("ix_captured"));
        Assert.AreEqual("{Maybe} = 0.10000000149011612", Where("ix_nullable"));

        // A float its shortest digits hold exactly is written as before, and as EF Core's query has it.
        Assert.AreEqual("{Ratio} = 5.5", Where("ix_exact"));
        StringAssert.EndsWith(context.Set<Measure>().Where(x => x.Ratio == 5.5f).ToQueryString(), "WHERE m.\"Ratio\" = 5.5");
    }

    /// <summary>The unique index the lambda declares refuses a second row of one code whose ratio is 0.1f.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void A_unique_index_on_rows_that_hold_a_tenth_refuses_the_second()
    {
        using var database = new LiveDatabase();
        database.Create<UniqueWhereTheRatioIsATenth>();

        using var context = Contexts.Of<UniqueWhereTheRatioIsATenth>(database.ConnectionString);
        context.Add(new Measure { Code = 7, Ratio = 0.1f });
        context.SaveChanges();

        context.Add(new Measure { Code = 7, Ratio = 0.1f });
        var refusal = Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges());
        Assert.AreEqual(PostgresErrorCodes.UniqueViolation, ((PostgresException)refusal.InnerException!).SqlState);
        Assert.AreEqual("ux_measure_tenth", ((PostgresException)refusal.InnerException!).ConstraintName);
    }
}
