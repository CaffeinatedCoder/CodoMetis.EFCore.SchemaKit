using System.Globalization;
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
    public double? Other { get; set; }
    public float Single { get; set; }
    public double Cents { get; set; }
    public double Fine { get; set; }
    public double Whole { get; set; }
    public Share Share { get; set; }
    public double Wide { get; set; }
    public decimal Exact { get; set; }
    public double[] Series { get; set; } = [];
    public float?[] Rounded { get; set; } = [];
}

/// <summary>
/// A <c>double</c> or a <c>float</c> compared with a <c>numeric</c> column (issue 697). A value no row holds is refused, and
/// so is one for which two rows hold two numbers that C# reads as it, by what saved them: no literal is equal to both.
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
                readings.Property(x => x.Other).HasColumnType("decimal");
                readings.Property(x => x.Single).HasColumnType("numeric");
                readings.Property(x => x.Cents).HasColumnType("numeric(10,2)");
                readings.Property(x => x.Fine).HasColumnType("numeric(30,15)");
                readings.Property(x => x.Whole).HasColumnType("numeric(10)");
                readings.Property(x => x.Share).HasConversion(v => v.Value, v => new Share(v)).HasColumnType("numeric");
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

    /// <summary>0.1 is one number to C# and two to the column, on every route. One that has no more digits than a double's is exact, and keeps the text it had.</summary>
    [TestMethod]
    public void A_number_two_rows_hold_otherwise_is_refused_with_what_to_write()
    {
        foreach (var (value, said, brief, exact) in new[]
                 {
                     (0.1, "0.1", "0.1", "0.1000000000000000055511151231"), (-0.1, "-0.1", "-0.1", "-0.1000000000000000055511151231"),
                     (1234567.1, "1234567.1", "1234567.1", "1234567.1000000000931322574615"), (0.123456789012345, "0.123456789012345", "0.123456789012345", "0.1234567890123449973582836492"),
                 })
            foreach (var (condition, path, type) in Beside(value).Where(row => row.Type != "numeric(10,2)"))
                Assert.AreEqual(
                    $"A value compared with '{path}' on Density cannot be written as that column stores it: A row of a column of the type '{type}' holds {brief} or {exact} for {said}, and no one literal is "
                    + "equal to both. HasData, a default and Npgsql before .NET 11 save the first, Npgsql on .NET 11 the second, and C# reads both as the same value. Make the property a decimal in C#: a "
                    + "conversion to decimal is not enough. Or read the column as a floating-point number in SQL written by hand, the column by its property's path: "
                    + $"Sql.Raw<bool>(\"{{Property}}::double precision = {said}\") for a comparison, and Sql.Raw<double>(\"coalesce({{Property}}::double precision, {said})\") for a key with a fallback.",
                    Assert.ThrowsExactly<NotSupportedException>(() => Where(condition), condition.ToString()).Message);

        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Key(x => x.Maybe ?? 0.1)).Message, "holds 0.1 or 0.1000000000000000055511151231 for 0.1");
        var single = Assert.ThrowsExactly<NotSupportedException>(() => Where(x => x.Single == 0.1f)).Message;
        StringAssert.Contains(single, "holds 0.1 or 0.100000001490116119384765625 for 0.1,");
        StringAssert.EndsWith(single, "Sql.Raw<bool>(\"{Property}::real = 0.1::real\") for a comparison, and Sql.Raw<float>(\"coalesce({Property}::real, 0.1::real)\") for a key with a fallback.");
    }

    /// <summary>
    /// Fifteen digits of 1.0 / 3 are another double, and a row that holds them is no row of the lambda's. So the exact number is right for
    /// every row, where the fifteen digits of before were right for none.
    /// </summary>
    [TestMethod]
    public void A_number_only_one_of_the_two_is_read_as_is_written_as_that_one()
    {
        Assert.AreEqual("\"Ratio\" = 0.3333333333333333148296162562", Where(x => x.Ratio == 1.0 / 3));
        Assert.AreEqual("\"Ratio\" = 1766836800000001", Where(x => x.Ratio == 1766836800000001d));
        Assert.AreEqual("\"Ratio\" < 9007199254740992", Where(x => x.Ratio < 9007199254740992d));
        Assert.AreEqual("\"Ratio\" = 12345678901234567168", Where(x => x.Ratio == 12345678901234567890d));
        Assert.AreEqual("(coalesce(\"Maybe\", 0.3333333333333333148296162562))", Key(x => x.Maybe ?? 1.0 / 3));

        // A half behind the 28th digit, which .NET 11 rounds to the even one.
        Assert.AreEqual("\"Ratio\" = 0.0000000018626451492309570312", Where(x => x.Ratio == 1.862645149230957E-09));

        // Right before: the digits of a double that is a whole number are all of it, also beside a float and a value object's member.
        Assert.AreEqual("\"Single\" = 16777216", Where(x => x.Single == 16777216f));
        Assert.AreEqual("\"Share\" = 1766836800000001", Where(x => x.Share.Value == 1766836800000001d));
        Assert.AreEqual("1766836800000001", PgSchema.Spelling.ColumnLiteral(1766836800000001d, "numeric(20,0)", "1766836800000000.0"));

        // Rounded to hundreds the column has no number for it, and the literal has to be behind the one below.
        Assert.AreEqual("1766836800000001", PgSchema.Spelling.ColumnLiteral(1766836800000001d, "numeric(20,-2)", "1766836800000000.0"));

        // 11000000000 and 11000000512 are one float, and one number to a column of ten thousands. One that keeps four digits holds both.
        Assert.AreEqual("11000000000", PgSchema.Spelling.ColumnLiteral(1.1e10f, "numeric(20,-4)", "11000000512"));
        Assert.ThrowsExactly<NotSupportedException>(() => PgSchema.Spelling.ColumnLiteral(1.1e10f, "numeric(20,4)", "11000000512"));
    }

    [TestMethod]
    public void A_number_every_row_holds_alike_keeps_its_literal()
    {
        Assert.AreEqual("\"Ratio\" = 0.0", Where(x => x.Ratio == 0));
        Assert.AreEqual("\"Ratio\" > -5.5", Where(x => x.Ratio > -5.5));
        Assert.AreEqual("(\"Maybe\" <> 0.5 OR \"Maybe\" IS NULL)", Where(x => x.Maybe != 0.5));
        Assert.AreEqual("\"Ratio\" < 2.25", Where(x => x.Ratio < 2.25));
        Assert.AreEqual("\"Ratio\" < 1000000.0", Where(x => x.Ratio < 1e6));
        Assert.AreEqual("\"Single\" = 5.5", Where(x => x.Single == 5.5f));
        Assert.AreEqual("\"Share\" = 2.0", Where(x => x.Share == new Share(2)));
        Assert.AreEqual("\"Share\" = 5", Where(x => x.Share.Value == 5));
        Assert.AreEqual("coalesce(\"Maybe\", 0.5) = 0.5", Where(x => (x.Maybe ?? 0.5) == 0.5));
        Assert.AreEqual("(coalesce(\"Maybe\", 0.5))", Key(x => x.Maybe ?? 0.5));

        // Another type than a double's, on either side.
        Assert.AreEqual("\"Exact\" = 0.1", Where(x => x.Exact == 0.1m));
        Assert.AreEqual("\"Wide\" = 0.10000000000000001", Where(x => x.Wide == 0.1));
        Assert.AreEqual("\"Wide\" = 'NaN'", Where(x => x.Wide == double.NaN));
    }

    /// <summary>
    /// A column with a scale rounds what is saved, and 0.1 and its exact number are one 0.10 there. The literal is that number
    /// where the column has one for the value, and where it has none any number between the same two of the column is right.
    /// </summary>
    [TestMethod]
    public void Under_a_scale_the_two_are_one_number_mostly()
    {
        Assert.AreEqual("\"Cents\" = 0.1", Where(x => x.Cents == 0.1));
        Assert.AreEqual("\"Cents\" = 2.675", Where(x => x.Cents == 2.675));
        Assert.AreEqual("-2.6750", PgSchema.Spelling.ColumnLiteral(-2.675, "numeric(10,2)", "-2.6750"), "As it was written.");
        Assert.AreEqual("\"Whole\" = 7.0", Where(x => x.Whole == 7));
        Assert.AreEqual("\"Whole\" > 2.1", Where(x => x.Whole > 2.1));
        Assert.AreEqual("\"Fine\" = 0.123456789012346", Where(x => x.Fine == 0.123456789012346));

        // The literal of before was another number: a double's digits of a float, and fifteen of the seventeen of a double.
        Assert.AreEqual("0.1", PgSchema.Spelling.ColumnLiteral(0.1f, "numeric(10,2)", "0.10000000149011612"));
        Assert.AreEqual("\"Fine\" = 0.12345678901234568", Where(x => x.Fine == 0.12345678901234568));

        // A scale that keeps more digits than a double has.
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => PgSchema.Spelling.ColumnLiteral(0.1, "numeric(30,20)", "0.1")).Message, "holds 0.1 or 0.10000000000000000555 for 0.1");
        Assert.AreEqual("2.1", PgSchema.Spelling.ColumnLiteral(2.1, "numeric(10)", "2.1"));
        Assert.AreEqual("150.0", PgSchema.Spelling.ColumnLiteral(150d, "numeric(5,-2)", "150.0"));
    }

    /// <summary>
    /// The rule itself, over many values and scales: a literal that is written compares with each number the column has near the
    /// value as C# compares what it reads of it, and one is refused only where the forms the column holds are two.
    /// </summary>
    [TestMethod]
    public void Every_literal_compares_as_CSharp_does_with_the_numbers_a_column_holds()
    {
        var random = new Random(697);
        var (taken, moved, refused, floats) = (0, 0, 0, 0);
        for (var i = 0; i < 60000; i++)
        {
            var scale  = random.Next(0, 16);
            var wide   = Math.Round((random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-3, 9)), random.Next(0, 16));
            object value = i % 3 == 0 ? (object)(float)wide : i % 3 == 1 ? wide : BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(wide) + random.Next(-2, 3));
            if (Convert.ToDouble(value) is var number && !(Math.Abs(number) >= 1e-9)) continue;

            // As main writes it: a float with the digits of a double, a double with fifteen.
            var literal = number.ToString(value is float ? "R" : "0.0##############", CultureInfo.InvariantCulture);
            if (literal.Contains('E')) continue;
            var unit = 1m;
            for (var digit = 0; digit < scale; digit++) unit /= 10;
            if (value is float) floats++;

            // What a row holds for it: saved on .NET 11, and by HasData, a default and an earlier runtime.
            var nearest = Held(number.ToString("F28", CultureInfo.InvariantCulture));
            var brief   = Held(number.ToString(value is float ? "E6" : "E14", CultureInfo.InvariantCulture));
            try
            {
                var written = decimal.Parse(PgSchema.Spelling.ColumnLiteral(value, $"numeric(30,{scale})", literal), CultureInfo.InvariantCulture);
                foreach (var held in Enumerable.Range(-3, 7).Select(step => nearest + step * unit).Append(brief))
                {
                    var read = ReadBeside(held);
                    // Beside those two, another number may be read as the value where the scale has more digits than it.
                    if (read == 0 && held != nearest && held != brief) continue;
                    Assert.AreEqual(Math.Sign(read), Math.Sign(held.CompareTo(written)), $"{value:R} as {written} beside {held} in a numeric(30,{scale})");
                }

                taken++;
                if (written != decimal.Parse(literal, CultureInfo.InvariantCulture)) moved++;
            }
            catch (NotSupportedException)
            {
                Assert.IsTrue(nearest != brief && ReadBeside(nearest) == 0 && ReadBeside(brief) == 0, $"{value:R} in a numeric(30,{scale})");
                refused++;
            }

            decimal Held(string text) => decimal.Round(decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture), scale, MidpointRounding.AwayFromZero);

            int ReadBeside(decimal held)
            {
                var text = held.ToString(CultureInfo.InvariantCulture);
                return value is float single ? float.Parse(text, CultureInfo.InvariantCulture).CompareTo(single) : double.Parse(text, CultureInfo.InvariantCulture).CompareTo(number);
            }
        }

        Assert.IsTrue(taken > 20000 && moved > 5000 && refused > 500 && floats > 10000, $"The premise: {taken} taken, {moved} with another literal, {refused} refused, {floats} floats.");
    }

    [TestMethod]
    public void An_array_is_refused_by_its_elements()
    {
        Assert.AreEqual("\"Series\" = ARRAY[0.5,5.0,-2.25]::numeric[]", Where(x => Sql.Unchecked(x.Series == new[] { 0.5, 5, -2.25 })));
        Assert.AreEqual("\"Rounded\" = ARRAY[0.1,NULL]::numeric(10,2)[]", Where(x => Sql.Unchecked(x.Rounded == new float?[] { 0.1f, null })));
        var none = Assert.ThrowsExactly<NotSupportedException>(() => Where(x => Sql.Unchecked(x.Series == new[] { 1, double.NaN }))).Message;
        StringAssert.Contains(none, "'Series' on Density cannot be written as that column stores it: Npgsql saves no NaN");
        StringAssert.EndsWith(none, "or store the property as a floating-point number, with HasColumnType(\"double precision[]\").");
        StringAssert.EndsWith(Assert.ThrowsExactly<NotSupportedException>(() => Where(x => Sql.Unchecked(x.Series == new[] { 1, double.Epsilon }))).Message, "with HasColumnType(\"double precision[]\").");
        var two = Assert.ThrowsExactly<NotSupportedException>(() => Where(x => Sql.Unchecked(x.Series == new[] { 1, 0.1 }))).Message;
        StringAssert.Contains(two, "'Series' on Density cannot be written as that column stores it: A row of a column of the type 'numeric' holds 0.1 or");
        StringAssert.EndsWith(two, "and C# reads both as the same value. Make the property an array of decimal in C#: a conversion to decimal is not enough.");
    }

    /// <summary>A record of why: HasData and a default write the short digits on every runtime, in the script that creates the table.</summary>
    [TestMethod]
    public void The_create_script_saves_the_short_digits()
    {
        using var context = Context(modelBuilder => modelBuilder.Entity<Density>(readings =>
        {
            readings.Property(x => x.Maybe).HasDefaultValue(0.1);
            readings.HasData(new Density { Id = 1, Ratio = 0.1, Single = 0.1f, Maybe = 0.5 });
        }));
        var script = context.Database.GenerateCreateScript();
        StringAssert.Contains(script, "\"Maybe\" decimal DEFAULT 0.1,");
        StringAssert.Matches(script, new(@"INSERT INTO readings \([^)]*""Ratio""[^)]*\)\s*VALUES \([^)]*\b0\.1\b"));
        Assert.IsFalse(script.Contains("0.1000", StringComparison.Ordinal), script);
    }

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
    }

    private static (Expression<Func<Density, bool>> Condition, string Path, string Type)[] Beside(double value, double? none = null) =>
    [
        (x => x.Ratio == value, "Ratio", "numeric"), (x => x.Ratio != value, "Ratio", "numeric"), (x => x.Ratio > value, "Ratio", "numeric"), (x => x.Maybe == value, "Maybe", "decimal"),
        (x => x.Cents == value, "Cents", "numeric(10,2)"), (x => x.Share == new Share(value), "Share", "numeric"), (x => x.Share.Value < value, "Share.Value", "numeric"),
        (x => (x.Maybe ?? value) > 5, "Maybe", "decimal"), (x => (x.Maybe ?? 5) == value, "Maybe", "decimal"),
        // Under a nullable's Value, which hid the two columns (#754).
        (x => (x.Maybe ?? x.Other)!.Value == value, "Maybe", "decimal"), (x => value < (x.Maybe ?? x.Other)!.Value, "Maybe", "decimal"),
        // Behind a null, which is left out of the SQL.
        (x => (none ?? (x.Maybe ?? x.Other)!.Value) == value, "Maybe", "decimal"),
    ];

    /// <summary>A record: when it fails, Npgsql writes another literal, and #697 is to be read again.</summary>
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
            readings.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Ratio > 0.5, name: "ix_half"), .. more.Select(declare => declare(pg))]);
        });
    };

    /// <summary>
    /// The snapshot is read, with the numbers that are refused now too, since it holds a text and no lambda, and the index
    /// over a half stays. A model that still has such a number is not built. One without the objects drops them, and one with
    /// what the messages say replaces them, there and back.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_a_number_that_is_refused_now_is_read_and_left()
    {
        static void Provider(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

        foreach (var still in new Func<PgSchema<Density>, IPgDeclaration<Density>>[]
                 {
                     pg => pg.BTree(x => x.Id, where: x => x.Ratio == 0.1, name: "ix_tenth"), pg => pg.DeleteGuard("rc_tenth", when: x => x.Ratio == 0.1),
                     pg => pg.Unique(x => x.Maybe ?? 0.1, name: "ux_maybe"), pg => pg.BTree(x => x.Id, where: x => x.Ratio == 5E-324, name: "ix_least"),
                 })
            Assert.ThrowsExactly<NotSupportedException>(() =>
            {
                using var context = Leaving.Context(Provider, Now(still));
                _ = Leaving.Own(context);
            });

        string[] dropped = ["DROP TRIGGER rc_tenth ON readings;", "DROP INDEX ix_tenth;", "DROP INDEX ux_maybe;"];
        string[] before  =
        [
            "CREATE INDEX ix_tenth ON readings (\"Id\") WHERE \"Ratio\" = 0.1;",
            "CREATE TRIGGER rc_tenth BEFORE DELETE ON readings FOR EACH ROW WHEN (OLD.\"Ratio\" = 0.1) EXECUTE FUNCTION public.codometis_row_constraint();",
            "CREATE UNIQUE INDEX ux_maybe ON readings ((coalesce(\"Maybe\", 0.1)));",
        ];
        string[] after =
        [
            "CREATE INDEX ix_tenth ON readings (\"Id\") WHERE \"Ratio\"::double precision = 0.1;",
            "CREATE TRIGGER rc_tenth BEFORE DELETE ON readings FOR EACH ROW WHEN (OLD.\"Ratio\"::double precision = 0.1) EXECUTE FUNCTION public.codometis_row_constraint();",
            "CREATE UNIQUE INDEX ux_maybe ON readings ((coalesce(\"Maybe\"::double precision, 0.1)));",
        ];

        foreach (var (model, up, down) in new (Action<ModelBuilder>, string[], string[])[]
                 {
                     (Now(), [.. dropped, "DROP INDEX ix_least;"], [.. before, "CREATE INDEX ix_least ON readings (\"Id\") WHERE \"Ratio\" = 0.0;"]),
                     (Now(pg => pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("{Ratio}::double precision = 0.1"), name: "ix_tenth"),
                          pg => pg.DeleteGuard("rc_tenth", when: x => Sql.Raw<bool>("{Ratio}::double precision = 0.1")),
                          pg => pg.Unique(x => Sql.Raw<double>("coalesce({Maybe}::double precision, 0.1)"), name: "ux_maybe"),
                          pg => pg.BTree(x => x.Id, where: x => x.Ratio == 0, name: "ix_least")),
                      [.. dropped, .. after], [.. dropped, .. before]),
                 })
        {
            using var context = Leaving.Context(Provider, model);
            var answers = Leaving.Ask(context, Snapshots.Compile(Preview7));
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
            CollectionAssert.AreEquivalent(up, answers[0].Shape.ToList(), string.Join("\n", answers[0].Shape));
            CollectionAssert.AreEquivalent(down, answers[1].Shape.ToList(), string.Join("\n", answers[1].Shape));

            foreach (var answer in Leaving.Ask(context, Snapshots.Written(context).Model))
                Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {string.Join(" ", answer.Shape)}");
        }
    }

    /// <summary>
    /// The server's word for the refusal: the row EF Core saves on .NET 11 and those HasData and the default write hold two
    /// numbers for 0.1, C# reads all of them as 0.1, and either literal misses one. The comparison the message says is
    /// true of each, a guard with it keeps each, and EF Core saves no row with a number that has none.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void Rows_hold_two_numbers_for_one_and_the_comparison_by_hand_finds_both()
    {
        static void Seeded(ModelBuilder modelBuilder) => modelBuilder.Entity<Density>(readings =>
        {
            readings.Property(x => x.Maybe).HasDefaultValue(0.1);
            readings.HasData(new Density { Id = 1, Ratio = 0.1, Single = 0.1f, Cents = 0.1, Maybe = 0.1 });
            readings.DeclarePostgres(pg => [pg.DeleteGuard("rc_tenth", when: x => Sql.Raw<bool>("{Ratio}::double precision = 0.1"))]);
        });

        using var database = new LiveDatabase();
        using (var tables = Context(Seeded, database.ConnectionString)) tables.Database.EnsureCreated();
        foreach (var none in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 8e28, 1e300 })
        {
            using var context = Context(Seeded, database.ConnectionString);
            context.Add(new Density { Id = 9, Ratio = none });
            Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges(), none.ToString("R"));
        }

        using (var context = Context(Seeded, database.ConnectionString))
        {
            context.AddRange(new Density { Id = 2, Ratio = 0.1, Single = 0.1f, Cents = 0.1 }, new Density { Id = 3, Ratio = double.Epsilon, Single = 0.2f, Cents = 0.2, Maybe = 0.2 });
            context.SaveChanges();
        }

        using var connection = database.Open();
        CollectionAssert.AreEqual(new[] { "0.1", "0.1000000000000000055511151231", "0" }, connection.Column("SELECT \"Ratio\"::text FROM readings ORDER BY \"Id\"").ToArray());
        CollectionAssert.AreEqual(new[] { "0.1", "0.1" }, connection.Column("SELECT \"Maybe\"::text FROM readings WHERE \"Id\" < 3 ORDER BY \"Id\"").ToArray(), "HasData and the default.");
        CollectionAssert.AreEqual(new[] { "0.1", "0.100000001490116119384765625" }, connection.Column("SELECT \"Single\"::text FROM readings WHERE \"Id\" < 3 ORDER BY \"Id\"").ToArray());
        using (var context = Context(Seeded, database.ConnectionString))
        {
            CollectionAssert.AreEqual(new[] { 1, 2 }, context.Set<Density>().AsEnumerable().Where(x => x.Ratio == 0.1).Select(x => x.Id).Order().ToArray());
            CollectionAssert.AreEqual(new[] { 1, 2 }, context.Set<Density>().AsEnumerable().Where(x => x.Single == 0.1f).Select(x => x.Id).Order().ToArray());
        }

        foreach (var (where, ids) in new[]
                 {
                     ("\"Ratio\" = 0.1", "1"), ("\"Ratio\" = 0.1000000000000000055511151231", "2"), ("\"Ratio\"::double precision = 0.1", "1 2"),
                     ("\"Single\"::real = 0.1::real", "1 2"), (Where(x => x.Cents == 0.1), "1 2"), (Where(x => x.Cents > 0.1), "3"), (Where(x => x.Cents < 0.105), "1 2"),
                 })
            Assert.AreEqual(ids, string.Join(" ", connection.Column($"SELECT \"Id\"::text FROM readings WHERE {where} ORDER BY readings.\"Id\"")), where);

        connection.Execute("CREATE INDEX by_hand ON readings (\"Id\") WHERE \"Ratio\"::double precision = 0.1; CREATE INDEX by_hand_single ON readings (\"Id\") WHERE \"Single\"::real = 0.1::real");
        foreach (var id in new[] { 1, 2 })
            Assert.AreEqual("23514", Assert.ThrowsExactly<Npgsql.PostgresException>(() => connection.Execute($"DELETE FROM readings WHERE \"Id\" = {id}")).SqlState);
        connection.Execute("DELETE FROM readings WHERE \"Id\" = 3");
    }

    /// <summary>
    /// Where only the exact number is read as the value, it is the one the lambda is true of: a row HasData wrote fifteen digits
    /// into, or seven of a float, is no such row to C# either.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_row_with_fifteen_digits_of_another_number_is_no_row_of_the_lambda()
    {
        const double third = 1.0 / 3, whole = 1766836800000001;
        static void Seeded(ModelBuilder modelBuilder) => modelBuilder.Entity<Density>().HasData(new Density { Id = 1, Ratio = third, Maybe = whole, Single = 16777216f });

        using var database = new LiveDatabase();
        using (var tables = Context(Seeded, database.ConnectionString)) tables.Database.EnsureCreated();
        using (var context = Context(Seeded, database.ConnectionString))
        {
            context.Add(new Density { Id = 2, Ratio = third, Maybe = whole, Single = 16777216f });
            context.SaveChanges();
        }

        using var connection = database.Open();
        CollectionAssert.AreEqual(new[] { "0.333333333333333 1766836800000000.0 16777220.0", "0.3333333333333333148296162562 1766836800000001 16777216" },
            connection.Column("SELECT concat_ws(' ', \"Ratio\", \"Maybe\", \"Single\") FROM readings ORDER BY \"Id\"").ToArray());

        List<Density> rows;
        using (var context = Context(Seeded, database.ConnectionString)) rows = [.. context.Set<Density>().OrderBy(x => x.Id)];
        foreach (var condition in new Expression<Func<Density, bool>>[]
                 {
                     x => x.Ratio == third, x => x.Ratio < third, x => x.Ratio > third, x => x.Maybe == whole, x => x.Maybe < whole, x => (x.Maybe ?? whole) == whole, x => x.Single == 16777216f, x => x.Single > 16777216f,
                 })
            Assert.AreEqual(string.Join(" ", rows.Where(condition.Compile()).Select(row => row.Id)),
                string.Join(" ", connection.Column($"SELECT \"Id\"::text FROM readings WHERE {Where(condition)} ORDER BY readings.\"Id\"")), condition.ToString());
    }
}
