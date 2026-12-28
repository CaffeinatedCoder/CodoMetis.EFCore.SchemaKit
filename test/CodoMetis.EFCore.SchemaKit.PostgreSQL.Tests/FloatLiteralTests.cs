using System.Globalization;
using System.Linq.Expressions;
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

public readonly record struct Weight(double Value);
public readonly record struct Mass(decimal Value);

/// <summary>A class without an Equals: two of one value are not equal, so nothing says whether one reads back as it was.</summary>
public sealed class Pace(float value)
{
    public float Value { get; } = value;
}

/// <summary>Numbers that are no float in C#, in columns of floats: by the provider's converter, by one the model states, and by a value object's.</summary>
public sealed class Scale
{
    public int Id { get; set; }

    /// <summary>In a <c>real</c>, which nobody has measured beside a double.</summary>
    public double Plain { get; set; }
    public double Stated { get; set; }
    public decimal Amount { get; set; }
    public double Tens { get; set; }

    /// <summary>A float, which ten times and back may be another.</summary>
    public float Factor { get; set; }
    public Weight Weight { get; set; }

    /// <summary>In a <c>real</c>, which the model states beside a converter to a decimal.</summary>
    public Mass Mass { get; set; }
    public Pace Pace { get; set; } = new(0);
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
    public TestContext TestContext { get; set; } = null!;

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

    private static void Scales(ModelBuilder modelBuilder) => modelBuilder.Entity<Scale>(scale =>
    {
        scale.ToTable("scales").Property(x => x.Id).ValueGeneratedNever();
        scale.Property(x => x.Plain).HasColumnType("real");
        scale.Property(x => x.Stated).HasConversion<float>();
        scale.Property(x => x.Amount).HasConversion<float>();
        scale.Property(x => x.Tens).HasConversion(v => (float)(v * 10), v => v / 10.0);
        scale.Property(x => x.Factor).HasConversion(v => v * 10, v => v / 10);
        scale.Property(x => x.Weight).HasConversion(v => (float)v.Value, v => new Weight(v));
        scale.Property(x => x.Mass).HasConversion(v => v.Value, v => new Mass(v)).HasColumnType("real");
        scale.Property(x => x.Pace).HasConversion(v => v.Value, v => new Pace(v));
    });

    /// <summary>
    /// What no float holds is another value once it is read back (#761): 0.1 saved in a <c>real</c> comes back as 0.10000000149011612,
    /// which C# says is not 0.1. The condition with the float's digits was true of that row, where C# and EF Core's
    /// query with the constant say it is not. A value the column gives back as it was is written with the float's digits.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void A_condition_over_a_column_of_floats_is_true_of_the_rows_that_read_back_as_the_value()
    {
        double[] values = [0.1, 0.1f, 0.5, 0.3, 1.23, 0.47];
        using var database = new LiveDatabase();
        using (var context = Leaving.Context(options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()), Scales))
        {
            context.Database.EnsureCreated();
            context.AddRange(values.Select((value, at) => new Scale { Id = at, Plain = value, Stated = value, Amount = (decimal)value, Tens = value, Factor = (float)value, Weight = new Weight(value), Mass = new Mass((decimal)value) }));
            context.SaveChanges();
        }

        var (found, asked, refused) = (0, 0, 0);
        List<string> wrong = [];
        foreach (var value in values)
        {
            var (amount, weight, factor, mass) = ((decimal)value, new Weight(value), (float)value, new Mass((decimal)value));
            Expression<Func<Scale, bool>>[] conditions =
            [
                x => x.Plain == value, x => x.Plain != value, x => x.Stated == value, x => x.Stated != value, x => x.Amount == amount, x => x.Amount != amount,
                x => x.Weight == weight, x => x.Weight != weight, x => x.Factor == factor, x => x.Factor != factor, x => x.Mass == mass, x => x.Mass != mass,
                // Ten times 0.1f is 1 to a float, which is the next test's.
                .. value == 0.1f ? Array.Empty<Expression<Func<Scale, bool>>>() : [x => x.Tens == value],
            ];
            // By HasConversion<float>(), and by the provider behind a value object, a value that does not come back is refused (#766): what no float is, and for a decimal what no
            // float has the digits of or is read back as.
            var isFloat = value == (float)value;
            var comesBack = decimal.Parse(((float)value).ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture) == amount || (decimal)(float)amount == amount;
            foreach (var (condition, at) in conditions.Select((condition, at) => (condition, at)))
            {
                DbContext Declared(Expression<Func<Scale, bool>> where) => Leaving.Context(options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()), modelBuilder =>
                {
                    Scales(modelBuilder);
                    modelBuilder.Entity<Scale>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: where, name: "ix_scale")]);
                });

                var isRefused = at is 2 or 3 && !isFloat || at is 4 or 5 or 10 or 11 && !comesBack;
                if (isRefused)
                {
                    StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => _ = Declared(condition).Model, $"{condition} for {value}").Message, "with a value that does not come back from its column, a 'real'");
                    refused++;
                }

                asked++;
                using var context = Declared(at < 2 || isRefused ? condition.InMarker() : condition);
                var where = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Scale))!.FindDeclaration<PgIndex>("ix_scale")!.Where!.Template.ToString();
                using var connection = new NpgsqlConnection(database.ConnectionString);
                connection.Open();
                var server = string.Join(",", connection.Column($"SELECT \"Id\"::text FROM scales WHERE {where.Replace("{", "\"").Replace("}", "\"")} ORDER BY 1"));
                var csharp = string.Join(",", context.Set<Scale>().AsNoTracking().ToList().Where(condition.Compile()).Select(x => x.Id).Order());
                if (server.Length > 0) found++;
                if (server != csharp) wrong.Add($"{condition} for {value}, {where}: true of {server}, and C# says {csharp}");
            }
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
        Assert.IsGreaterThan(values.Length * 4, found, "The premise: rows are found.");
        TestContext.WriteLine($"{refused} of {asked} conditions are refused without the marker.");
    }

    [TestMethod]
    public void A_float_in_an_object_without_an_Equals_keeps_the_digits_the_column_holds()
    {
        var tenth = new Pace(0.1f);
        using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            Scales(modelBuilder);
            modelBuilder.Entity<Scale>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Pace == tenth, name: "ix_scale")]);
        });
        Assert.AreEqual("{Pace} = 0.10000000149011612", context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Scale))!.FindDeclaration<PgIndex>("ix_scale")!.Where!.Template.ToString());
    }

    /// <summary>
    /// A record of the page (#761): a converter somebody wrote that rounds a value leaves nothing to tell the two
    /// apart by. 16777217 is saved as 16777216, and the condition and EF Core's query are true of the row where C# is not.
    /// By <c>HasConversion&lt;float&gt;()</c> the same condition is refused (#766).
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void A_value_a_converter_rounds_finds_the_row_as_EF_Cores_query_does()
    {
        Expression<Func<Scale, bool>> condition = x => x.Stated == 16777217;
        StringAssert.Contains(
            Assert.ThrowsExactly<NotSupportedException>(() => _ = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), Unique).Model).Message,
            "Its converter makes a Single of 16777217, and a row saved with it is read back with 16777216.");

        FindsItsRowAndCSharpDoesNot(condition, new Scale { Id = 1, Stated = 16777217 }, new Scale { Id = 2, Stated = 16777217 }, modelBuilder =>
        {
            Unique(modelBuilder);
            modelBuilder.Entity<Scale>().Property(x => x.Stated).HasConversion(v => (float)v, v => v);
        });

        void Unique(ModelBuilder modelBuilder)
        {
            Scales(modelBuilder);
            modelBuilder.Entity<Scale>().DeclarePostgres(pg => [pg.Unique(x => x.Tens, where: condition, name: "ux_scale")]);
        }
    }

    /// <summary>
    /// A record of the page (#766): a decimal by <c>HasConversion&lt;double&gt;()</c> is read back by .NET 11 with the digits the double has behind the ones that were saved, so 0.1 is
    /// 0.1000000000000000055511151231. The condition and EF Core's query are true of the row, and C# is not. It is an everyday
    /// mapping, and is taken.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void A_decimal_saved_as_a_double_finds_its_row_as_EF_Cores_query_does()
    {
        Expression<Func<Scale, bool>> condition = x => x.Amount == 0.1m;
        var read = FindsItsRowAndCSharpDoesNot(condition, new Scale { Id = 1, Amount = 0.1m }, new Scale { Id = 2, Amount = 0.1m }, modelBuilder =>
        {
            Scales(modelBuilder);
            modelBuilder.Entity<Scale>().Property(x => x.Amount).HasConversion<double>();
            modelBuilder.Entity<Scale>().DeclarePostgres(pg => [pg.Unique(x => x.Tens, where: condition, name: "ux_scale")]);
        });
        Assert.AreEqual(0.1000000000000000055511151231m, read.Amount);
    }

    public sealed class Filed
    {
        public int Id { get; set; }
        public Page Doc { get; set; } = new();
    }

    public sealed class Page
    {
        public int Rank { get; set; }
    }

    /// <summary>A record of the page: of a member of a JSON document a value its converter cuts is taken (#726), and finds the row that holds what is left of it, as EF Core's query does.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void A_value_a_members_converter_cuts_finds_the_row_with_what_is_left_as_EF_Cores_query_does()
    {
        Expression<Func<Filed, bool>> condition = x => x.Doc.Rank == 70000;
        using var database = new LiveDatabase();
        using var context = Leaving.Context(options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()), modelBuilder => modelBuilder.Entity<Filed>(filed =>
        {
            filed.ToTable("filed").ComplexProperty(x => x.Doc, doc => { doc.ToJson(); doc.Property(x => x.Rank).HasConversion<short>(); });
            filed.DeclarePostgres(pg => [pg.Unique(x => x.Doc.Rank, where: condition, name: "ux_filed")]);
        }));
        context.Database.EnsureCreated();
        context.AddRange(new Filed { Doc = new Page { Rank = 4464 } }, new Filed { Doc = new Page { Rank = 5 } }, new Filed { Doc = new Page { Rank = 5 } });
        context.SaveChanges();
        context.ChangeTracker.Clear();

        var rank = 70000;
        Assert.AreEqual((1, 1), (context.Set<Filed>().Count(condition), context.Set<Filed>().Count(x => x.Doc.Rank == rank)));
        Assert.AreEqual(0, context.Set<Filed>().AsNoTracking().ToList().Count(condition.Compile()));
        context.Add(new Filed { Doc = new Page { Rank = 4464 } });
        Assert.AreEqual("ux_filed", ((PostgresException)Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges()).InnerException!).ConstraintName);
    }

    private static Scale FindsItsRowAndCSharpDoesNot(Expression<Func<Scale, bool>> condition, Scale first, Scale second, Action<ModelBuilder> model)
    {
        using var database = new LiveDatabase();
        using var context = Leaving.Context(options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()), model);
        context.Database.EnsureCreated();
        context.Add(first);
        context.SaveChanges();
        context.ChangeTracker.Clear();

        Assert.AreEqual(1, context.Set<Scale>().Count(condition));
        var read = context.Set<Scale>().AsNoTracking().Single();
        Assert.IsFalse(condition.Compile()(read));
        context.Add(second);
        Assert.AreEqual("ux_scale", ((PostgresException)Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges()).InnerException!).ConstraintName);
        return read;
    }
}
