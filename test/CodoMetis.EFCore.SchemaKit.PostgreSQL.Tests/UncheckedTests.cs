using System.Collections.Immutable;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public enum ParcelUrgency { Low, Medium, High }

/// <summary>A row with columns nobody has measured: a domain, an amount of money that is an integer, a type of NodaTime's, and an enum type.</summary>
public sealed class ParcelRow
{
    public int Id { get; set; }

    /// <summary>In a domain over a text.</summary>
    public string Zone { get; set; } = "";
    public string? Former { get; set; }
    public string Code { get; set; } = "";

    /// <summary>In a <c>money</c>.</summary>
    public int Fee { get; set; }
    public Instant Due { get; set; }
    public ParcelUrgency Urgency { get; set; }

    /// <summary>In a <c>real</c>, by the provider's own converter (#713).</summary>
    public double Ratio { get; set; }

    /// <summary>In a <c>time</c>.</summary>
    public TimeSpan Opens { get; set; }

    public ParcelSlip Slip { get; set; } = new();
}

/// <summary>Two columns of pairs that have another order in each process.</summary>
public sealed class ParcelBag
{
    public int Id { get; set; }
    public ImmutableDictionary<string, string> Pairs { get; set; } = ImmutableDictionary<string, string>.Empty;
    public ImmutableDictionary<string, string> Others { get; set; } = ImmutableDictionary<string, string>.Empty;
}

/// <summary>A JSON document.</summary>
public sealed class ParcelSlip
{
    public string Note { get; set; } = "";
    public ParcelUrgency Urgency { get; set; }
}

/// <summary>
/// A value, or a second operand, beside a column of a store type and a C# type nobody has measured is refused, and taken inside
/// <c>Sql.Unchecked</c> (#715); and so is an order over an enum type, whose order only the database says (#720).
/// </summary>
[TestClass]
public sealed class UncheckedTests
{
    private static void Wired(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => { o.UseSchemaKit(); o.UseNodaTime(); o.MapEnum<ParcelUrgency>("urgency"); });

    private static void Columns(ModelBuilder modelBuilder)
    {
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<ParcelRow>(parcel =>
        {
            parcel.ToTable("parcels").Property(x => x.Id).ValueGeneratedNever();
            parcel.Property(x => x.Zone).HasColumnType("zone_name");
            parcel.Property(x => x.Former).HasColumnType("zone_name");
            parcel.Property(x => x.Fee).HasColumnType("money");
            parcel.Property(x => x.Ratio).HasColumnType("real");
            parcel.Property(x => x.Opens).HasColumnType("time");
            parcel.ComplexProperty(x => x.Slip, slip => { slip.ToJson(); slip.Property(x => x.Note).HasColumnType("zone_name"); });
        });
    }

    private static Action<ModelBuilder> Declared(Func<PgSchema<ParcelRow>, IPgDeclaration<ParcelRow>> declare) => m =>
    {
        Columns(m);
        m.Entity<ParcelRow>().DeclarePostgres(pg => [declare(pg)]);
    };

    private static string Create(Action<ModelBuilder> build)
    {
        using var context = Leaving.Context(Wired, build);
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single(sql => !sql.Contains("CREATE FUNCTION", StringComparison.Ordinal));
    }

    private static string Guard(Expression<Func<ParcelRow, bool>> when) => Create(Declared(pg => pg.DeleteGuard("rc", when: when)));

    private static string Index<T>(Expression<Func<ParcelRow, T>> key) => Create(Declared(pg => pg.BTree(key, name: "ix")));

    private static string Refused(Action act) => Assert.ThrowsExactly<NotSupportedException>(act).Message;

    // ── What is refused, and what is not asked ──

    /// <summary>Compared, in a <c>??</c> and joined; in a condition and in a key; with a value and with another column.</summary>
    [TestMethod]
    public void Something_beside_a_column_nobody_measured_is_refused_with_both_ways_out()
    {
        var home = "home";
        foreach (var (condition, path, type) in new (Expression<Func<ParcelRow, bool>>, string, string)[]
                 {
                     (x => x.Zone == "home", "Zone", "zone_name"), (x => "home" != x.Zone, "Zone", "zone_name"), (x => x.Zone == home && x.Id > 1, "Zone", "zone_name"), (x => !(x.Zone == home), "Zone", "zone_name"),
                     (x => (x.Former ?? "none") == home, "Former", "zone_name"), (x => x.Zone == x.Former, "Zone", "zone_name"), (x => x.Code == x.Zone, "Zone", "zone_name"),
                     (x => x.Zone + x.Code == home, "Zone", "zone_name"), (x => x.Code + x.Fee == "a5", "Fee", "money"), (x => x.Fee == 5, "Fee", "money"), (x => x.Ratio == 0.1, "Ratio", "real"),
                     (x => x.Due == Instant.FromUtc(2026, 1, 2, 3, 4), "Due", "timestamp with time zone"), (x => x.Due > Instant.FromUtc(2026, 1, 2, 3, 4), "Due", "timestamp with time zone"),
                 })
        {
            var message = Refused(() => Guard(condition));
            StringAssert.Contains(message, $"on ParcelRow puts something beside '{path}', which is stored as '{type}'", condition.ToString());
            StringAssert.Contains(message, "Put Sql.Unchecked(…) around that part of the lambda");
            StringAssert.Contains(message, $"Sql.Raw<T>(\"… {{{path}}} …\")");
        }

        StringAssert.Contains(Refused(() => Index(x => x.Former ?? x.Code)), "beside 'Former'");
        StringAssert.Contains(Refused(() => Index(x => x.Zone + "a")), "beside 'Zone'");
    }

    /// <summary>
    /// Whether the text of a value is the same in the next process is no question of a pair, so the marker lifts nothing (#771). Beside another column there is no
    /// value, and the marker lifts the refusal of the pair as it does any other.
    /// </summary>
    [TestMethod]
    public void The_marker_takes_no_value_that_has_another_order_in_each_process()
    {
        var pairs = ImmutableDictionary<string, string>.Empty.Add("a", "1").Add("b", "2");
        foreach (var when in new Expression<Func<ParcelBag, bool>>[] { x => x.Pairs == pairs, x => Sql.Unchecked(x.Pairs == pairs), x => Sql.Unchecked(x.Pairs) != pairs })
        {
            var message = Refused(() => Create(Bags(when)));
            StringAssert.Contains(message, "'Pairs' on ParcelBag is compared with an ImmutableDictionary<String, String>, which hands out what it holds by hash codes", when.ToString());
            StringAssert.Contains(message, "Sql.Unchecked changes nothing about that.");
        }

        StringAssert.Contains(Refused(() => Create(Bags(x => x.Pairs == x.Others))), "beside 'Pairs', which is stored as 'hstore'");
        StringAssert.Contains(Create(Bags(x => Sql.Unchecked(x.Pairs == x.Others))), "WHEN (OLD.\"Pairs\" = OLD.\"Others\")");

        static Action<ModelBuilder> Bags(Expression<Func<ParcelBag, bool>> when) => m =>
        {
            m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            m.Entity<ParcelBag>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: when)]);
        };
    }

    [TestMethod]
    public void What_puts_nothing_beside_the_column_is_not_asked()
    {
        StringAssert.Contains(Guard(x => x.Former != null), "WHEN (OLD.\"Former\" IS NOT NULL)");
        StringAssert.Contains(Guard(x => x.Zone.Length > 5), "WHEN (length(OLD.\"Zone\") > 5)");
        StringAssert.Contains(Guard(x => x.Zone == Sql.Raw<string>("current_user")), "WHEN (OLD.\"Zone\" = (current_user))");
        StringAssert.Contains(Index(x => x.Due), "(\"Due\")");

        // One that cannot be null has nothing behind it.
        StringAssert.Contains(Index(x => x.Zone ?? "none"), "(\"Zone\")");

        // A member of a document has no column, and is not under this rule in 11.0.0 (#726, #732).
        StringAssert.Contains(Guard(x => x.Slip.Note == "a"), "WHEN ((OLD.\"Slip\" ->> 'Note') = 'a')");
        Assert.IsNotNull(Create(Declared(pg => pg.BTree(x => x.Id, include: [x => x.Zone], name: "ix"))));
    }

    public sealed class Typed<T>
    {
        public int Id { get; set; }
        public T C { get; set; } = default!;
    }

    private static string? RefusedAs<T>(string storeType, Expression<Func<Typed<T>, bool>> where)
    {
        try
        {
            using var context = Leaving.Context(Wired, m => m.Entity<Typed<T>>(typed =>
            {
                typed.Property(x => x.C).HasColumnType(storeType);
                typed.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: where, name: "ix")]);
            }));
            _ = Leaving.Own(context);
            return null;
        }
        catch (NotSupportedException refused)
        {
            return refused.Message;
        }
    }

    /// <summary>
    /// A type is known by PostgreSQL's names for it, with any length, precision and scale. With a schema or in quotes it may be another type, and an array
    /// with a facet is not measured, since Npgsql's literal of one is cast to it and cut.
    /// </summary>
    [TestMethod]
    public void A_type_is_known_by_its_own_names_with_any_facets()
    {
        foreach (var taken in new[] { "text", "varchar(7)", "character varying(200)", "VARCHAR (7)", "bpchar", "citext", "pg_catalog.text", "\"text\"", "public.citext", "\"citext\"", "ext.ltree", "\"ext\".\"ltree\"", "\"jsonb\"", "pg_catalog.varchar(7)" }) Assert.IsNull(RefusedAs<string>(taken, x => x.C == "a"), taken);
        foreach (var taken in new[] { "numeric", "numeric(12,3)", "decimal(5)" }) Assert.IsNull(RefusedAs<decimal>(taken, x => x.C == 5m), taken);
        Assert.IsNull(RefusedAs<TimeOnly>("time(6)", x => x.C == TimeOnly.MinValue));
        Assert.IsNull(RefusedAs<string[]>("varchar[]", x => x.C == new[] { "a" }));

        foreach (var refused in new[] { "mood", "ext.mood", "refcursor", "pg_catalog.refcursor", "\"char\"", "\"Text\"", "pg_catalog.char", "vector", "public.halfvec(2)" }) StringAssert.Contains(RefusedAs<string>(refused, x => x.C == "a"), $"which is stored as '{refused}' and is a String", refused);
        StringAssert.Contains(RefusedAs<string[]>("character varying(5)[]", x => x.C == new[] { "a" }), "has not measured");
        StringAssert.Contains(RefusedAs<decimal[]>("numeric(10,2)[]", x => x.C == new[] { 5m }), "has not measured");

        // The provider's own converter for the store type cuts what does not fit; one that keeps every value is in the grid.
        StringAssert.Contains(RefusedAs<int>("smallint", x => x.C == 5), "which is stored as 'smallint' and is an Int32");
        StringAssert.Contains(RefusedAs<decimal>("integer", x => x.C == 5m), "which is stored as 'integer' and is a Decimal");
        Assert.IsNull(RefusedAs<int>("bigint", x => x.C == 5));
        Assert.IsNull(RefusedAs<Guid>("varchar(36)", x => x.C == Guid.Empty));

        // Npgsql knows a type by its bare name alone, and writes a DateTime beside this one as a TIMESTAMPTZ.
        var (day, inUtc) = (new DateTime(2026, 1, 2), new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.IsNull(RefusedAs<DateTime>("timestamp", x => x.C == day));
        StringAssert.Contains(RefusedAs<DateTime>("pg_catalog.timestamp", x => x.C == inUtc), "which is stored as 'pg_catalog.timestamp' and is a DateTime");

        // An enum in an enum type is known by its C# type, and one that is a JSON document by nothing.
        StringAssert.Contains(RefusedAs<ParcelUrgency>("jsonb", x => x.C == ParcelUrgency.Low), "which is stored as 'jsonb' and is a ParcelUrgency");
    }

    // ── The marker ──

    /// <summary>What a column cuts is refused under every name of its type, by the reason and not for the pair (#696).</summary>
    [TestMethod]
    [DataRow("money"), DataRow("pg_catalog.money"), DataRow("\"money\"")]
    public void An_amount_with_a_third_decimal_is_refused_under_every_name_of_money(string storeType)
        => StringAssert.Contains(RefusedAs<decimal>(storeType, x => x.C == 1.234m), $"a column of the type '{storeType}' does not hold 1.234");

    /// <summary>
    /// A value that is cut has its own reason, which says what to write, also where the pair is not measured: Npgsql writes a <c>pg_catalog.date</c>
    /// in another way than a <c>date</c>, and neither holds a time of day.
    /// </summary>
    [TestMethod]
    public void What_the_column_cuts_is_said_ahead_of_a_pair_nobody_measured()
    {
        var (noon, midnight) = (new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc), new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        StringAssert.Contains(RefusedAs<DateTime>("pg_catalog.date", x => x.C == noon), "a column of the type 'pg_catalog.date' does not hold");
        StringAssert.Contains(RefusedAs<DateTime>("pg_catalog.date", x => x.C == midnight), "has not measured");
    }

    /// <summary>A list is the array to Npgsql, by whichever of its types a model has it, and an array's elements are the ones the column holds.</summary>
    [TestMethod]
    public void A_list_is_taken_as_its_array_is()
    {
        var texts = new List<string> { "a" };
        Assert.IsNull(RefusedAs<List<string>>("text[]", x => x.C == texts));
        Assert.IsNull(RefusedAs<IReadOnlyList<string>>("varchar[]", x => x.C == texts));
        Assert.IsNull(RefusedAs<ICollection<int>>("integer[]", x => x.C != null && x.C == new List<int> { 1 }));
        Assert.IsNull(RefusedAs<List<ParcelUrgency>>("urgency[]", x => x.C == new List<ParcelUrgency> { ParcelUrgency.Low }));
        StringAssert.Contains(RefusedAs<List<string>>("character varying(5)[]", x => x.C == texts), "which is stored as 'character varying(5)[]' and is a List<String> in C#");
        StringAssert.Contains(RefusedAs<List<int>>("smallint[]", x => x.C == new List<int> { 1 }), "which is stored as 'smallint[]' and is a List<Int32> in C#");
        // Any class that is a list, and none that is a set, a sorted one of which is an IList<T> too: it has an order of its own.
        Assert.IsNull(RefusedAs<System.Collections.ObjectModel.ObservableCollection<int>>("integer[]", x => x.C == new System.Collections.ObjectModel.ObservableCollection<int> { 1 }));
        Assert.IsNull(RefusedAs<System.Collections.ObjectModel.ReadOnlyCollection<int>>("integer[]", x => x.C == new List<int> { 1 }.AsReadOnly()));
        var (sorted, once) = (System.Collections.Immutable.ImmutableSortedSet.Create(1), new HashSet<int> { 1 });
        StringAssert.Contains(RefusedAs<System.Collections.Immutable.ImmutableSortedSet<int>>("integer[]", x => x.C == sorted), "is an ImmutableSortedSet<Int32> in C#");
        StringAssert.Contains(RefusedAs<HashSet<int>>("integer[]", x => x.C == once), "is a HashSet<Int32> in C#");
        // A ulong[] is in one of these, and a decimal[] is cut there.
        StringAssert.Contains(RefusedAs<decimal[]>("numeric(20,0)[]", x => x.C == new[] { 5m }), "has not measured");
        Assert.IsNull(RefusedAs<ulong[]>("numeric(20,0)[]", x => x.C == new[] { 5ul }));
    }

    /// <summary>Around the comparison, around the property alone, and around more than it has to be: one text, which is the lambda's without it.</summary>
    [TestMethod]
    public void The_marker_is_translated_as_if_it_were_not_there()
    {
        var home = "home";
        StringAssert.Contains(Guard(x => Sql.Unchecked(x.Zone == home)), "WHEN (OLD.\"Zone\" = 'home')");
        StringAssert.Contains(Guard(x => Sql.Unchecked(x.Zone) == home), "WHEN (OLD.\"Zone\" = 'home')");
        StringAssert.Contains(Guard(x => Sql.Unchecked(Sql.Unchecked(x.Zone) == home) && x.Id > 1), "WHEN ((OLD.\"Zone\" = 'home' AND OLD.\"Id\" > 1))");
        StringAssert.Contains(Guard(x => !Sql.Unchecked(x.Zone == home)), "WHEN (NOT (OLD.\"Zone\" = 'home'))");
        StringAssert.Contains(Guard(x => Sql.Unchecked(x.Former != home)), "WHEN ((OLD.\"Former\" <> 'home' OR OLD.\"Former\" IS NULL))");
        StringAssert.Contains(Guard(x => Sql.Unchecked(x.Code + x.Fee == "a5")), "WHEN ((OLD.\"Code\" || OLD.\"Fee\") = 'a5')");
        StringAssert.Contains(Index(x => Sql.Unchecked(x.Former ?? "none")), "((coalesce(\"Former\", 'none')))");
        StringAssert.Contains(Index(x => Sql.Unchecked(x.Former) ?? x.Code), "((coalesce(\"Former\", \"Code\")))");

        // A key that is one property is its column, inside the marker too.
        StringAssert.Contains(Index(x => Sql.Unchecked(x.Zone)), "(\"Zone\")");
        // And where every pair is measured it does nothing.
        StringAssert.Contains(Guard(x => Sql.Unchecked(x.Code == home)), Guard(x => x.Code == home)[..^1]);
    }

    /// <summary>What it is not around is asked, and a value inside it says nothing of the column beside it.</summary>
    [TestMethod]
    public void The_marker_takes_what_it_is_around_and_nothing_more()
    {
        StringAssert.Contains(Refused(() => Guard(x => Sql.Unchecked(x.Zone == "home") && x.Former == "home")), "beside 'Former'");
        StringAssert.Contains(Refused(() => Guard(x => Sql.Unchecked(x.Zone) == x.Former)), "beside 'Former'");
        StringAssert.Contains(Refused(() => Guard(x => x.Zone == Sql.Unchecked("home"))), "beside 'Zone'");
    }

    /// <summary>It lifts one refusal: a value the column does not hold, what is stored through a converter and what has no translation stay refused.</summary>
    [TestMethod]
    public void Every_other_refusal_stands_inside_the_marker()
    {
        foreach (var condition in new Expression<Func<ParcelRow, bool>>[]
                 {
                     x => x.Opens == TimeSpan.FromDays(2), x => x.Opens == TimeSpan.FromTicks(1), x => x.Ratio > 0.1, x => (x.Zone + x.Ratio) == "a", x => x.Zone.Contains("a"), x => x.Zone.Substring(x.Id, 1) == "a" || x.Due.ToString() == "a",
                 })
        {
            var (without, inside) = (Refused(() => Guard(condition)), Refused(() => Guard(condition.InMarker())));
            Assert.AreEqual(without, inside, condition.ToString());
            Assert.IsFalse(inside.Contains("has not measured", StringComparison.Ordinal), inside);
        }
    }

    [TestMethod]
    public void The_marker_is_read_and_never_called()
        => StringAssert.StartsWith(Assert.ThrowsExactly<InvalidOperationException>(() => Sql.Unchecked(5)).Message, "Sql.Unchecked stands around a part of the lambda");

    /// <summary>A variable inside it is read where the declaration is written.</summary>
    [TestMethod]
    public void A_variable_inside_the_marker_is_read_at_the_declaration()
    {
        var written = Create(m =>
        {
            // In here, since EF Core may build the model a second time.
            var zone = "home";
            Columns(m);
            m.Entity<ParcelRow>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: x => Sql.Unchecked(x.Zone == zone))]);
            zone = "away";
        });
        StringAssert.Contains(written, "'home'");
    }

    // ── What is stored ──

    /// <summary>
    /// What the published <c>11.0.0-preview.7</c>, restored from nuget.org, wrote into a snapshot on 2026-12-27, when every one of these lambdas was taken:
    /// over a domain in a condition and in a key, an integer joined out of a <c>money</c>, an <c>Instant</c> and an order over an enum. The
    /// declarations are as it wrote them; the names of the context, of the namespace and of the classes are this test's.
    /// </summary>
    private const string Preview7 = """"
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Infrastructure;
        using NodaTime;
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

                NpgsqlModelBuilderExtensions.HasPostgresEnum(modelBuilder, "urgency", new[] { "high", "low", "medium" });
                NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

                modelBuilder.Entity("CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.ParcelRow", b =>
                    {
                        b.Property<int>("Id")
                            .HasColumnType("integer");

                        b.Property<string>("Code")
                            .IsRequired()
                            .HasColumnType("text");

                        b.Property<Instant>("Due")
                            .HasColumnType("timestamp with time zone");

                        b.Property<decimal>("Fee")
                            .HasColumnType("money");

                        b.Property<CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.ParcelUrgency>("Urgency")
                            .HasColumnType("urgency");

                        b.Property<string>("Zone")
                            .IsRequired()
                            .HasColumnType("zone_name");

                        b.HasKey("Id");

                        b.ToTable("parcels");

                        b
                            .HasAnnotation("CodoMetis:Pg.Index:3f80517eaa0bbb0d", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ux_zone_code\",\"keys\":[{\"sql\":[\"(\",{\"col\":\"Zone\"},\" || \",{\"col\":\"Code\"},\")\"],\"desc\":false}],\"unique\":{\"nullsDistinct\":true},\"include\":[],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:baf02cc25f2e537d", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_zone\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Zone\"},\" = 'home'\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:ec03478e588cdcbc", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_urgent\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Urgency\"},\" > 'low'::urgency\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.RowConstraint:41ae2d7cb76b2bcb", "{\"$kind\":\"delete\",\"v\":3,\"r\":1,\"name\":\"rc_fee\",\"when\":[\"(\",{\"col\":\"Code\"},\" || \",{\"col\":\"Fee\"},\") = 'a5'\"]}")
                            .HasAnnotation("CodoMetis:Pg.RowConstraint:637266e38fa2e583", "{\"$kind\":\"delete\",\"v\":3,\"r\":1,\"name\":\"rc_due\",\"when\":[{\"col\":\"Due\"},\" = TIMESTAMPTZ '2026-01-02T03:04:00Z'\"]}");
                    });
            }
        }
        """";

    private static Action<ModelBuilder> Now(Func<PgSchema<ParcelRow>, IReadOnlyList<IPgDeclaration<ParcelRow>>> declare) => modelBuilder =>
    {
        Columns(modelBuilder);
        modelBuilder.Entity<ParcelRow>(parcel =>
        {
            foreach (var other in new[] { "Former", "Ratio", "Opens" }) parcel.Ignore(other);
            parcel.Metadata.RemoveComplexProperty("Slip");
            parcel.Ignore("Slip");
            parcel.DeclarePostgres(pg => [.. declare(pg)]);
        });
    };

    /// <summary>
    /// The key and the value of each declaration are the ones preview.7 stored without the marker, character for character, so a project
    /// that puts it around the lambda has no migration, there and back.
    /// </summary>
    [TestMethod]
    public void Inside_the_marker_each_declaration_is_the_one_preview_7_stored_without_it()
    {
        using var context = Leaving.Context(Wired, Now(pg =>
        [
            pg.BTree(x => x.Id, where: x => Sql.Unchecked(x.Zone == "home"), name: "ix_zone"), pg.Unique(x => Sql.Unchecked(x.Zone + x.Code), name: "ux_zone_code"),
            pg.DeleteGuard("rc_fee", when: x => Sql.Unchecked(x.Code + x.Fee == "a5")), pg.DeleteGuard("rc_due", when: x => Sql.Unchecked(x.Due == Instant.FromUtc(2026, 1, 2, 3, 4))),
            pg.BTree(x => x.Id, where: x => Sql.Unchecked(x.Urgency > ParcelUrgency.Low), name: "ix_urgent"),
        ]));

        foreach (var answer in Leaving.Ask(context, Snapshots.Compile(Preview7)))
            Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {answer.Refusal} {string.Join("\n", answer.Shape)}");

        // Verbatim, as the store has them.
        var stored = Leaving.Own(context).Model.FindEntityType(typeof(ParcelRow))!.GetAnnotations().Where(annotation => annotation.Name.StartsWith("CodoMetis:Pg.", StringComparison.Ordinal)).ToList();
        Assert.HasCount(5, stored);
        foreach (var annotation in stored)
            StringAssert.Contains(Preview7, $"\"{annotation.Name}\", \"{((string)annotation.Value!).Replace("\"", "\\\"", StringComparison.Ordinal)}\"");
    }

    /// <summary>
    /// A snapshot holds a text and no lambda, so it is read: without the objects each is dropped, and created as it was by the way back. The model that
    /// still has a lambda without the marker is not built.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_objects_over_such_columns_is_read_and_can_be_left()
    {
        using var context = Leaving.Context(Wired, Now(_ => []));
        var answers = Leaving.Ask(context, Snapshots.Compile(Preview7));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
        Assert.AreEqual(5, answers[0].Shape.Count(statement => statement.StartsWith("DROP", StringComparison.Ordinal)), string.Join("\n", answers[0].Shape));
        StringAssert.Contains(string.Join("\n", answers[1].Shape), "WHERE \"Urgency\" > 'low'::urgency;");
        StringAssert.Contains(string.Join("\n", answers[1].Shape), "WHEN ((OLD.\"Code\" || OLD.\"Fee\") = 'a5')");

        StringAssert.Contains(Refused(() =>
        {
            using var still = Leaving.Context(Wired, Now(pg => [pg.BTree(x => x.Id, where: x => x.Zone == "home", name: "ix_zone")]));
            _ = Leaving.Own(still);
        }), "has not measured");
    }

    // ── The order of an enum type (#720) ──

    private static string Urgent(Expression<Func<ParcelRow, bool>> when, params string[] labels) => Create(m =>
    {
        Declared(pg => pg.DeleteGuard("rc", when: when))(m);
        if (labels.Length > 0) m.HasPostgresEnum("urgency", labels);
    });

    /// <summary>
    /// PostgreSQL orders an enum type by the order its labels were created in, which no model says: labels declared in the order of the values are
    /// no exception. Equality has no order.
    /// </summary>
    [TestMethod]
    public void An_order_over_an_enum_type_is_refused_whatever_order_the_model_has_the_labels_in()
    {
        foreach (var condition in new Expression<Func<ParcelRow, bool>>[]
                 {
                     x => x.Urgency > ParcelUrgency.Low, x => x.Urgency >= ParcelUrgency.Medium, x => x.Urgency < ParcelUrgency.High, x => ParcelUrgency.High <= x.Urgency, x => !(x.Urgency > ParcelUrgency.Low),
                     x => x.Slip.Urgency > ParcelUrgency.Low,
                 })
        foreach (var labels in new string[][] { [], ["low", "medium", "high"] })
        {
            var message = Refused(() => Urgent(condition, labels));
            StringAssert.Contains(message, "PostgreSQL orders the enum 'urgency' by its labels in the order they were created", condition.ToString());
            StringAssert.Contains(message, "SELECT enum_range(NULL::urgency) shows the order your database has. Compare the property with each value you mean by ==. Or put Sql.Unchecked(…) around the comparison");
            Assert.IsFalse(message.Contains("HasPostgresEnum", StringComparison.Ordinal), "Nobody is told to declare the labels: the database would keep its order.");
            StringAssert.Contains(Urgent(condition.InMarker(), labels), "'::urgency");
        }

        StringAssert.Contains(Urgent(x => Sql.Unchecked(x.Urgency > ParcelUrgency.Low)), "WHEN (OLD.\"Urgency\" > 'low'::urgency)");
        StringAssert.Contains(Urgent(x => x.Urgency == ParcelUrgency.High), "WHEN (OLD.\"Urgency\" = 'high'::urgency)");
        StringAssert.Contains(Urgent(x => x.Urgency != ParcelUrgency.High), "WHEN (OLD.\"Urgency\" <> 'high'::urgency)");
    }

    /// <summary>
    /// A record, and why no order over an enum type is taken from the model's word: the provider writes nothing for labels in another order, so the
    /// migration is empty and the database keeps the order it had, while the model says the new one.
    /// </summary>
    [TestMethod]
    public void Npgsql_writes_nothing_that_puts_the_labels_of_a_type_in_another_order()
    {
        using var context = Leaving.Context(Wired, m => { Columns(m); m.HasPostgresEnum("urgency", ["low", "medium", "high"]); });
        var up = Leaving.Ask(context, Leaving.Written(Wired, Columns))[0];
        Assert.HasCount(1, up.Operations, "The premise: the two models differ.");
        Assert.IsEmpty(context.GetServiceOf<IMigrationsSqlGenerator>().Generate(up.Operations, context.GetServiceOf<IDesignTimeModel>().Model));
    }
}
