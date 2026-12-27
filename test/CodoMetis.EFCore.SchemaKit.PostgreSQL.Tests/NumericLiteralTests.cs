using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public readonly record struct Share(double Value);

public sealed class Density
{
    public int Id { get; set; }
    public double Ratio { get; set; }
    public double? Maybe { get; set; }
    public float Single { get; set; }
    public double Cents { get; set; }
    public double Fine { get; set; }
    public double Whole { get; set; }
    public Share Share { get; set; }
    public double Wide { get; set; }
    public decimal Exact { get; set; }
    public int Count { get; set; }
    public int? Many { get; set; }
    public string Code { get; set; } = "";
    public double[] Series { get; set; } = [];
    public float?[] Rounded { get; set; } = [];
}

/// <summary>
/// A <c>double</c> or a <c>float</c> compared with a <c>numeric</c> column (issue 697). The column holds the number
/// it exactly is, to 28 digits behind the point, and the condition named its shortest digits: it was true of no row,
/// also not of the one the value was saved into. EF Core's query with the value as a constant has the same
/// literal, so the rows C# says are the oracle.
/// </summary>
[TestClass]
public sealed class NumericLiteralTests
{
    private static ModelOf Context(Action<ModelBuilder>? declare = null, string? connection = null)
        => Leaving.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Density>(readings =>
            {
                readings.ToTable("readings").Property(x => x.Id).ValueGeneratedNever();
                readings.Property(x => x.Ratio).HasColumnType("numeric");
                readings.Property(x => x.Maybe).HasColumnType("decimal");
                readings.Property(x => x.Single).HasColumnType("numeric");
                readings.Property(x => x.Cents).HasColumnType("numeric(10,2)");
                readings.Property(x => x.Fine).HasColumnType("numeric(30,15)");
                readings.Property(x => x.Whole).HasColumnType("numeric(10)");
                readings.Property(x => x.Share).HasConversion(v => v.Value, v => new Share(v)).HasColumnType("numeric");
                readings.Property(x => x.Many).HasColumnType("numeric");
                readings.Property(x => x.Series).HasColumnType("numeric[]");
                readings.Property(x => x.Rounded).HasColumnType("numeric(10,2)[]");
            });
            declare?.Invoke(modelBuilder);
        });

    private static string Create(Func<PgSchema<Density>, IPgDeclaration<Density>> declare)
    {
        using var context = Context(modelBuilder => modelBuilder.Entity<Density>().DeclarePostgres(pg => [declare(pg)]));
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql()
            .Single(sql => sql.Contains(" probe ", StringComparison.Ordinal));
    }

    private static string Index(Expression<Func<Density, bool>> condition) => Create(pg => pg.BTree(x => x.Id, where: condition, name: "probe"));

    private static string Where(Expression<Func<Density, bool>> condition) => Index(condition)["CREATE INDEX probe ON readings (\"Id\") WHERE ".Length..^1];

    private static string Key<TValue>(Expression<Func<Density, TValue>> key) => Create(pg => pg.BTree(key, name: "probe"))["CREATE INDEX probe ON readings (".Length..^2];

    [TestMethod]
    public void A_number_is_written_as_the_one_it_exactly_is()
    {
        Assert.AreEqual("\"Ratio\" = 0.1000000000000000055511151231", Where(x => x.Ratio == 0.1));
        Assert.AreEqual("\"Ratio\" < 0.3333333333333333148296162562", Where(x => x.Ratio < 1.0 / 3));
        Assert.AreEqual("\"Ratio\" > -0.1000000000000000055511151231", Where(x => x.Ratio > -0.1));
        Assert.AreEqual("(\"Maybe\" <> 0.1000000000000000055511151231 OR \"Maybe\" IS NULL)", Where(x => x.Maybe != 0.1));
        Assert.AreEqual("\"Single\" = 0.100000001490116119384765625", Where(x => x.Single == 0.1f));
        // As a double it has more digits than a decimal: the server reads each of them, and the row has 28 behind the point.
        Assert.AreEqual("\"Single\" = 0.0000000000000000000099999997", Where(x => x.Single == 1e-20f));
        Assert.AreEqual("\"Share\" = 0.1000000000000000055511151231", Where(x => x.Share == new Share(0.1)));
        Assert.AreEqual("\"Share\" = 0.1000000000000000055511151231", Where(x => x.Share.Value == 0.1));
        Assert.AreEqual("coalesce(\"Maybe\", 0.1000000000000000055511151231) = 0.1000000000000000055511151231", Where(x => (x.Maybe ?? 0.1) == 0.1));
        Assert.AreEqual("(coalesce(\"Maybe\", 0.1000000000000000055511151231))", Key(x => x.Maybe ?? 0.1));

        // Npgsql's mapping writes fifteen digits of a double.
        Assert.AreEqual("\"Ratio\" = 12345678901234567168.0", Where(x => x.Ratio == 12345678901234567890d));
    }

    /// <summary>A column with a scale holds the number rounded to it, and a row that gives the value back is one with it. The literal of before says that already where it is as short.</summary>
    [TestMethod]
    public void Under_a_scale_it_is_the_number_the_column_holds_for_it()
    {
        Assert.AreEqual("\"Cents\" = 0.1", Where(x => x.Cents == 0.1));
        Assert.AreEqual("\"Whole\" = 7.0", Where(x => x.Whole == 7));
        Assert.AreEqual("\"Whole\" > 2.1", Where(x => x.Whole > 2.1), "No whole number is between it and the digits.");

        // Npgsql makes a property's numeric(10) a numeric(10,0). By itself it is one without a digit behind the point too.
        Assert.AreEqual("2.1", PgSchema.Spelling.ColumnLiteral(2.1, "numeric(10)", "2.1"));

        // Fifteen digits of the sixteen: the column holds 0.123456789012346 for this one and for others, and gives none of them back.
        Assert.AreEqual("\"Fine\" = 0.1234567890123456773698862321", Where(x => x.Fine == 0.12345678901234568));
        Assert.AreEqual("\"Fine\" = 0.123456789012346", Where(x => x.Fine == 0.123456789012346));
    }

    [TestMethod]
    public void An_array_is_written_by_its_elements()
    {
        Assert.AreEqual("\"Series\" = ARRAY[0.1000000000000000055511151231,5.0,-0.1000000000000000055511151231]::numeric[]", Where(x => x.Series == new[] { 0.1, 5, -0.1 }));
        Assert.AreEqual("\"Rounded\" = ARRAY[0.1,NULL]::numeric(10,2)[]", Where(x => x.Rounded == new float?[] { 0.1f, null }));
        Assert.AreEqual("\"Series\" = ARRAY[0.5]::numeric[]", Where(x => x.Series == new[] { 0.5 }));
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Where(x => x.Series == new[] { 1, double.NaN })).Message, "'Series' on Density cannot be written as that column stores it: Npgsql saves no NaN");
    }

    /// <summary>What was right keeps its text, or its index is built again for nothing.</summary>
    [TestMethod]
    public void Every_literal_that_was_right_is_untouched()
    {
        Assert.AreEqual("\"Ratio\" = 0.0", Where(x => x.Ratio == 0));
        Assert.AreEqual("\"Ratio\" > -5.5", Where(x => x.Ratio > -5.5));
        Assert.AreEqual("\"Single\" = 5.5", Where(x => x.Single == 5.5f));
        Assert.AreEqual("\"Share\" = 5", Where(x => x.Share.Value == 5));
        Assert.AreEqual("coalesce(\"Maybe\", 5) = 5", Where(x => (x.Maybe ?? 5) == 5));

        // No row of a scale of two is between the two texts, and none is either.
        Assert.AreEqual("\"Cents\" = 2.675", Where(x => x.Cents == 2.675));

        // Another type than a double's, on either side.
        Assert.AreEqual("\"Exact\" = 0.1", Where(x => x.Exact == 0.1m));
        Assert.AreEqual("\"Wide\" = 0.10000000000000001", Where(x => x.Wide == 0.1));
        Assert.AreEqual("\"Wide\" = 'NaN'", Where(x => x.Wide == double.NaN));
    }

    /// <summary>0.1 is no value an int's column stores: the ?? is a double in C# alone, and the text stays.</summary>
    [TestMethod]
    public void A_double_behind_an_integer_is_untouched()
        => Assert.AreEqual("coalesce(\"Many\", 0.1) = 0.1", Where(x => (x.Many ?? 0.1) == 0.1));

    /// <summary>A concatenation in a key is there for EF Core's query, whose literal is the shortest (#518): the text of the value is not C#'s either way.</summary>
    [TestMethod]
    public void In_a_joined_key_the_fallback_is_the_querys()
        => Assert.AreEqual("((\"Code\" || coalesce(\"Maybe\", 0.1)))", Key(x => x.Code + (x.Maybe ?? 0.1)));

    /// <summary>What Npgsql does not save into a numeric, or saves as another number, is refused when the model is built, on every route.</summary>
    [TestMethod]
    public void A_number_no_row_holds_is_refused_with_what_to_write()
    {
        foreach (var (value, said) in new[] { (double.NaN, "NaN"), (double.PositiveInfinity, "Infinity"), (double.NegativeInfinity, "-Infinity"), (1e300, "1E+300"), (-1e29, "-1E+29") })
            foreach (var (condition, path, type) in Beside(value))
                Assert.AreEqual(
                    $"A value compared with '{path}' on Density cannot be written as that column stores it: Npgsql saves no {said} into a column of the type '{type}', so no row holds it. "
                    + "Compare it with a number the column holds, or store the property as a floating-point number, with HasColumnType(\"double precision\").",
                    Assert.ThrowsExactly<NotSupportedException>(() => Where(condition), condition.ToString()).Message);

        foreach (var (value, said, held) in new[] { (double.Epsilon, "5E-324", "0"), (1.23456789012345E-20, "1.23456789012345E-20", "0.0000000000000000000123456789") })
            foreach (var (condition, path, type) in Beside(value))
                Assert.AreEqual(
                    $"A value compared with '{path}' on Density cannot be written as that column stores it: Npgsql saves {said} into a column of the type '{type}' as {held}, which is another number. "
                    + $"Compare it with {held}, or store the property as a floating-point number, with HasColumnType(\"double precision\").",
                    Assert.ThrowsExactly<NotSupportedException>(() => Where(condition), condition.ToString()).Message);

        foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.MaxValue, float.Epsilon })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Where(x => x.Single == value)).Message, "'Single' on Density");

        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Key(x => x.Maybe ?? double.NaN)).Message, "Npgsql saves no NaN");

        static (Expression<Func<Density, bool>>, string, string)[] Beside(double value) =>
        [
            (x => x.Ratio == value, "Ratio", "numeric"), (x => x.Ratio != value, "Ratio", "numeric"), (x => x.Ratio > value, "Ratio", "numeric"), (x => x.Maybe == value, "Maybe", "decimal"),
            (x => x.Cents == value, "Cents", "numeric(10,2)"), (x => x.Share == new Share(value), "Share", "numeric"), (x => x.Share.Value < value, "Share.Value", "numeric"),
            (x => (x.Maybe ?? value) > 5, "Maybe", "decimal"), (x => (x.Maybe ?? 5) == value, "Maybe", "decimal"),
        ];
    }

    /// <summary>A record: when it fails, Npgsql writes the number the column holds, and nothing is left to write here.</summary>
    [TestMethod]
    public void EF_Cores_query_has_the_shortest_digits_and_a_bare_NaN()
    {
        using var context = Context();
        StringAssert.EndsWith(context.Set<Density>().Where(x => x.Ratio == 0.1).ToQueryString(), "\"Ratio\" = 0.1");
        StringAssert.EndsWith(context.Set<Density>().Where(x => x.Ratio == double.NaN).ToQueryString(), "\"Ratio\" = NaN");
    }

    /// <summary>
    /// What the published <c>11.0.0-preview.7</c>, restored from nuget.org, wrote into a snapshot on
    /// 2026-12-26 for a model with 0.1 in an index, a guard and a fallback, 0.5 in an index and 5E-324 in one. The
    /// declarations are as it wrote them; the names of the context and of the namespace are this test's.
    /// </summary>
    private const string Preview7 = """"
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Infrastructure;
        using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

        #nullable disable

        namespace Scaffolded;

        [DbContext(typeof(DbContext))]
        partial class Preview7Snapshot : ModelSnapshot
        {
            protected override void BuildModel(ModelBuilder modelBuilder)
            {
                modelBuilder
                    .HasAnnotation("CodoMetis:Pg.RowConstraintFunction:0ae29ffbf967ea4d", "{\"$kind\":\"function\",\"v\":3,\"r\":1,\"name\":\"codometis_row_constraint\",\"signature\":[]}")
                    .HasAnnotation("CodoMetis:SchemaKit", "1")
                    .HasAnnotation("ProductVersion", "11.0.0")
                    .HasAnnotation("Relational:MaxIdentifierLength", 63);

                NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

                modelBuilder.Entity("Density", b =>
                    {
                        b.Property<int>("Id")
                            .HasColumnType("integer");

                        b.Property<double?>("Maybe")
                            .HasColumnType("numeric");

                        b.Property<double>("Ratio")
                            .HasColumnType("numeric");

                        b.HasKey("Id");

                        b.ToTable("readings");

                        b
                            .HasAnnotation("CodoMetis:Pg.Index:0be9bd0cad7cbb2f", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ux_maybe\",\"keys\":[{\"sql\":[\"coalesce(\",{\"col\":\"Maybe\"},\", 0.1)\"],\"desc\":false}],\"unique\":{\"nullsDistinct\":true},\"include\":[],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:1ebc82dbf6f2605f", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_least\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Ratio\"},\" = 0.0\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:6c54d640b135d2e1", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_tenth\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Ratio\"},\" = 0.1\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:c83143a96852313a", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_half\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Ratio\"},\" > 0.5\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.RowConstraint:b26e039468e3d24e", "{\"$kind\":\"delete\",\"v\":3,\"r\":1,\"name\":\"rc_tenth\",\"when\":[{\"col\":\"Ratio\"},\" = 0.1\"]}");
                    });
            }
        }
        """";

    private static Action<ModelBuilder> Now(params Func<PgSchema<Density>, IPgDeclaration<Density>>[] more) => modelBuilder =>
    {
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Density>(readings =>
        {
            readings.ToTable("readings").Property(x => x.Id).ValueGeneratedNever();
            readings.Property(x => x.Ratio).HasColumnType("numeric");
            readings.Property(x => x.Maybe).HasColumnType("numeric");
            foreach (var other in typeof(Density).GetProperties().Select(property => property.Name).Except(["Id", "Ratio", "Maybe"])) readings.Ignore(other);
            readings.DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Id, where: x => x.Ratio == 0.1, name: "ix_tenth"),
                pg.DeleteGuard("rc_tenth", when: x => x.Ratio == 0.1),
                pg.Unique(x => x.Maybe ?? 0.1, name: "ux_maybe"),
                pg.BTree(x => x.Id, where: x => x.Ratio > 0.5, name: "ix_half"),
                .. more.Select(declare => declare(pg)),
            ]);
        });
    };

    /// <summary>
    /// The snapshot is read, with the number that is refused now too, since it holds a text and no lambda: what named the
    /// shortest digits is a drop and a create, once, and the index over a half stays. The model that still has the refused
    /// number is not built, and the one its message leads to is an ordinary migration, there and back.
    /// </summary>
    [TestMethod]
    public void The_objects_a_preview_stored_with_the_other_number_are_rebuilt_once()
    {
        static void Provider(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

        Assert.ThrowsExactly<NotSupportedException>(() =>
        {
            using var still = Leaving.Context(Provider, Now(pg => pg.BTree(x => x.Id, where: x => x.Ratio == 5E-324, name: "ix_least")));
            _ = Leaving.Own(still);
        });

        // Compared with 0, as the message says, the index is the one there is.
        foreach (var (model, isThere) in new[] { (Now(), false), (Now(pg => pg.BTree(x => x.Id, where: x => x.Ratio == 0, name: "ix_least")), true) })
        {
            using var context = Leaving.Context(Provider, model);
            var answers = Leaving.Ask(context, Snapshots.Compile(Preview7));
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

            string[] dropped = ["DROP INDEX ix_tenth;", "DROP TRIGGER rc_tenth ON readings;", "DROP INDEX ux_maybe;"];
            CollectionAssert.AreEquivalent(
                (string[])[.. dropped, .. isThere ? [] : new[] { "DROP INDEX ix_least;" }, .. Tenth("0.1000000000000000055511151231")], answers[0].Shape.ToList(), string.Join("\n", answers[0].Shape));
            CollectionAssert.AreEquivalent(
                (string[])[.. dropped, .. Tenth("0.1"), .. isThere ? [] : new[] { "CREATE INDEX ix_least ON readings (\"Id\") WHERE \"Ratio\" = 0.0;" }], answers[1].Shape.ToList(), string.Join("\n", answers[1].Shape));

            foreach (var answer in Leaving.Ask(context, Snapshots.Written(context).Model))
                Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {string.Join(" ", answer.Shape)}");
        }

        static string[] Tenth(string number) =>
        [
            $"CREATE INDEX ix_tenth ON readings (\"Id\") WHERE \"Ratio\" = {number};",
            $"CREATE TRIGGER rc_tenth BEFORE DELETE ON readings FOR EACH ROW WHEN (OLD.\"Ratio\" = {number}) EXECUTE FUNCTION public.codometis_row_constraint();",
            $"CREATE UNIQUE INDEX ux_maybe ON readings ((coalesce(\"Maybe\", {number})));",
        ];
    }

    /// <summary>
    /// Over the rows EF Core saved, a condition is true of those its lambda is, for each number beside each column: many more
    /// than the grid has, since what the column holds is the rule. And what is refused is no value of the column's.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_condition_over_a_numeric_is_true_of_the_rows_its_lambda_is_true_of()
    {
        var random = new Random(697);
        List<double> numbers = [0, -0.0, 0.1, -0.1, 1.0 / 3, 2.675, 1234567.1, 0.12345678901234568, 0.123456789012346, 0.005, 1e-10, 1e-20, 12345678.91, 99999999.99];
        for (var i = 0; i < 40; i++) numbers.Add(Math.Round((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-3, 8)), random.Next(0, 17) % 16));
        for (var i = 0; i < 40; i++) numbers.Add((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-6, 8)));

        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        List<Density> rows;
        using (var context = Context(connection: database.ConnectionString))
        {
            context.AddRange(numbers.Select((number, at) => new Density { Id = at + 1, Ratio = number, Maybe = at % 7 == 0 ? null : number, Single = (float)number, Cents = number, Fine = number, Whole = number, Share = new Share(number) }));
            context.SaveChanges();
            context.ChangeTracker.Clear();
            rows = [.. context.Set<Density>().OrderBy(x => x.Id)];
        }

        using var connection = database.Open();
        List<string> differ = [];
        var held = 0;
        foreach (var value in numbers)
        foreach (var condition in new Expression<Func<Density, bool>>[]
                 {
                     x => x.Ratio == value, x => x.Ratio < value, x => x.Maybe != value, x => (x.Maybe ?? value) == value, x => x.Single == (float)value, x => x.Single > (float)value,
                     x => x.Cents == value, x => x.Cents < value, x => x.Cents > value, x => x.Fine == value, x => x.Fine < value, x => x.Whole == value, x => x.Whole > value, x => x.Share.Value == value, x => x.Share == new Share(value),
                 })
        {
            var inCSharp = string.Join(",", rows.Where(condition.Compile()).Select(row => row.Id));
            var where    = Where(condition);
            var covered  = string.Join(",", connection.Column($"SELECT \"Id\"::text FROM readings WHERE {where} ORDER BY readings.\"Id\""));
            if (covered != inCSharp) differ.Add($"{value:R}: {where} is true of {covered}, and the lambda of {inCSharp}");
            if (inCSharp.Length > 0) held++;
        }

        Assert.IsEmpty(differ, $"{differ.Count}\n" + string.Join("\n", differ.Take(20)));
        Assert.IsGreaterThan(numbers.Count * 8, held, "The premise: most conditions are true of a row.");

        // An array by its elements: C# compares two of them by reference.
        using (var context = Context(connection: database.ConnectionString))
        {
            context.AddRange(new Density { Id = 900, Series = [0.1, 1.0 / 3], Rounded = [0.1f, null] }, new Density { Id = 901, Series = [0.1], Rounded = [0.2f] });
            context.SaveChanges();
        }

        Assert.AreEqual("900", string.Join(",", connection.Column($"SELECT \"Id\"::text FROM readings WHERE {Where(x => x.Series == new[] { 0.1, 1.0 / 3 })}")));
        Assert.AreEqual("900", string.Join(",", connection.Column($"SELECT \"Id\"::text FROM readings WHERE {Where(x => x.Rounded == new float?[] { 0.1f, null })}")));

        // The digits are those the column holds, by the server's own text.
        Assert.AreEqual("0.1000000000000000055511151231", connection.Column("SELECT \"Ratio\"::text FROM readings WHERE \"Id\" = 3").Single());

        foreach (var none in new[] { double.NaN, double.PositiveInfinity, 1e29 })
        {
            using var context = Context(connection: database.ConnectionString);
            context.Add(new Density { Id = 1000, Ratio = none });
            Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges(), none.ToString("R"));
        }

        using (var context = Context(connection: database.ConnectionString))
        {
            context.Add(new Density { Id = 1001, Ratio = double.Epsilon });
            context.SaveChanges();
        }

        Assert.AreEqual("t", connection.Column("SELECT CASE WHEN \"Ratio\" = 0 THEN 't' ELSE 'f' END FROM readings WHERE \"Id\" = 1001").Single());
    }

    /// <summary>The unique index the lambda declares refuses a second row with 0.1, beside a null whose fallback it is.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_fallback_is_the_number_a_row_holds()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(modelBuilder => modelBuilder.Entity<Density>().DeclarePostgres(pg => [pg.Unique(x => x.Maybe ?? 0.1, name: "ux_maybe")]), database.ConnectionString)) tables.Database.EnsureCreated();
        using var context = Context(connection: database.ConnectionString);
        context.Add(new Density { Id = 1, Maybe = 0.1 });
        context.SaveChanges();
        context.Add(new Density { Id = 2, Maybe = null });
        Assert.AreEqual("ux_maybe", ((Npgsql.PostgresException)Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges()).InnerException!).ConstraintName);
    }
}
