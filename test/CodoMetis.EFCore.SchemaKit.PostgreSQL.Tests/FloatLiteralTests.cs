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
    public double? Share { get; set; }
}

public readonly record struct Speed(float Value);

/// <summary>Floats a converter writes: the member of a value object, and ten times the value.</summary>
public sealed class Gauge
{
    public int Id { get; set; }
    public int Code { get; set; }
    public Speed Speed { get; set; }
    public float Tens { get; set; }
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

    internal sealed class UniqueBehindAConverter : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Gauge>(gauge =>
            {
                gauge.ToTable("gauges");
                gauge.Property(x => x.Speed).HasConversion(v => v.Value, v => new Speed(v));
                gauge.Property(x => x.Tens).HasConversion(v => v * 10, v => v / 10);
                gauge.DeclarePostgres(pg =>
                [
                    pg.Unique(x => x.Code, where: x => x.Speed == new Speed(0.1f), name: "ux_gauge_speed"),
                    pg.Unique(x => x.Code, where: x => x.Tens == 0.33f, name: "ux_gauge_tens"),
                ]);
            });
    }

    internal sealed class NotFinite : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Measure>().ToTable("measures").DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Code, where: x => (x.Share ?? double.PositiveInfinity) > 1, name: "ix_unbounded"),
                pg.BTree(x => x.Code, where: x => (x.Share ?? double.NaN) > 1, name: "ix_not_a_number"),
                pg.BTree(x => x.Code, where: x => (x.Maybe ?? float.NegativeInfinity) < 1f, name: "ix_float_below"),
            ]);
    }

    internal sealed class UniqueWhereTheShareIsUnbounded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Measure>().ToTable("measures")
                .DeclarePostgres(pg => [pg.Unique(x => x.Code, where: x => (x.Share ?? double.PositiveInfinity) > 1, name: "ux_measure_unbounded")]);
    }

    /// <summary>
    /// NaN and the infinities in a coalesce are written quoted, as EF Core's query writes them
    /// (#339): bare, PostgreSQL read <c>Infinity</c> as a column.
    /// </summary>
    [TestMethod]
    public void A_value_that_is_not_finite_is_written_as_EF_Core_writes_it()
    {
        using var context = Contexts.Of<NotFinite>();
        var measure = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Measure))!;

        string Where(string name) => measure.FindDeclaration<PgIndex>(name)!.Where!.Template.ToString();

        Assert.AreEqual("coalesce({Share}, 'Infinity') > 1", Where("ix_unbounded"));
        Assert.AreEqual("coalesce({Share}, 'NaN') > 1", Where("ix_not_a_number"));
        Assert.AreEqual("coalesce({Maybe}, '-Infinity') < 1", Where("ix_float_below"));

        // The oracle for the literal: EF Core's query has the same text for the fallback.
        StringAssert.Contains(context.Set<Measure>().Where(x => (x.Share ?? double.PositiveInfinity) > 1).ToQueryString(), "COALESCE(m.\"Share\", 'Infinity')");
        StringAssert.Contains(context.Set<Measure>().Where(x => (x.Share ?? double.NaN) > 1).ToQueryString(), "COALESCE(m.\"Share\", 'NaN')");
        StringAssert.Contains(context.Set<Measure>().Where(x => (x.Maybe ?? float.NegativeInfinity) < 1f).ToQueryString(), "COALESCE(m.\"Maybe\", '-Infinity')");
    }

    /// <summary>The index applies, and holds rows whose share is null as the lambda does: two of one code are one too many.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void A_unique_index_with_an_infinite_fallback_applies_and_holds_the_rows_the_lambda_keeps()
    {
        using var database = new LiveDatabase();
        database.Create<UniqueWhereTheShareIsUnbounded>();

        using var context = Contexts.Of<UniqueWhereTheShareIsUnbounded>(database.ConnectionString);
        context.Add(new Measure { Code = 7, Share = null });
        context.SaveChanges();

        context.Add(new Measure { Code = 7, Share = null });
        var refusal = Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges());
        Assert.AreEqual("ux_measure_unbounded", ((PostgresException)refusal.InnerException!).ConstraintName);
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

    /// <summary>What the page says of the query: with the constant EF Core finds no row that holds 0.1f, a record, and with the value in a variable it does.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void EF_Cores_query_finds_a_tenth_as_a_parameter_and_not_as_a_constant()
    {
        using var database = new LiveDatabase();
        database.Create<UniqueWhereTheRatioIsATenth>();
        using var context = Contexts.Of<UniqueWhereTheRatioIsATenth>(database.ConnectionString);
        context.Add(new Measure { Code = 7, Ratio = 0.1f });
        context.SaveChanges();

        var tenth = 0.1f;
        Assert.AreEqual(1, context.Set<Measure>().Count(x => x.Ratio == tenth));
        Assert.AreEqual(0, context.Set<Measure>().Count(x => x.Ratio == 0.1f));
    }

    /// <summary>
    /// The same where a converter writes the float (#664): the condition was true of no row that holds the
    /// value, and the index took the second.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    [DataRow(0.1f, 1f, "ux_gauge_speed")]
    [DataRow(1f, 0.33f, "ux_gauge_tens")]
    public void A_unique_index_on_rows_whose_float_a_converter_writes_refuses_the_second(float speed, float tens, string index)
    {
        using var database = new LiveDatabase();
        database.Create<UniqueBehindAConverter>();

        using var context = Contexts.Of<UniqueBehindAConverter>(database.ConnectionString);
        context.Add(new Gauge { Code = 7, Speed = new Speed(speed), Tens = tens });
        context.SaveChanges();

        context.Add(new Gauge { Code = 7, Speed = new Speed(speed), Tens = tens });
        var refusal = Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges());
        Assert.AreEqual(index, ((PostgresException)refusal.InnerException!).ConstraintName);
    }
}
