using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

using Sql = CodoMetis.EFCore.SchemaKit.Sql;

/// <summary>
/// The steps between a lambda and its SQL that EF Core takes and the translator mirrors (issue
/// 548), each by itself and with the model's word. That the text is what a query has is the
/// depth-two sweep's to hold; what these hold is where each step begins and ends, and the ones
/// that are not taken.
/// </summary>
[TestClass]
public sealed class NormalizingTests
{
    public sealed class Parcel
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string? Nick { get; set; }
        public string? Note { get; set; }
        public int Count { get; set; }
        public int? Rank { get; set; }
        public long? Total { get; set; }
        public short Small { get; set; }
        public short? Narrow { get; set; }
        public decimal? Price { get; set; }
        public ulong? Weighed { get; set; }
        public uint Pieces { get; set; }
        public float? Ratio { get; set; }
        public bool Active { get; set; }
        public bool? Checked { get; set; }
        public Weight Weight { get; set; }
        public Weight? Tare { get; set; }
        public bool? Fragile { get; set; }
        public Extra Extra { get; set; } = new();
        public Label? Label { get; set; }
        public Extra? Spare { get; set; }
        public int Floated { get; set; }
        public Handle? Handle { get; set; }
        public Guid? Seal { get; set; }

        // The model says otherwise than C# of both: see Parcels.
        public string? Always { get; set; }
        public string Sometimes { get; set; } = "";
    }

    public readonly record struct Weight(decimal Value);

    public readonly record struct Handle(string Value);

    public sealed class Extra
    {
        public int? Rank { get; set; }
        public string Name { get; set; } = "";
        public string? Note { get; set; }
    }

    // Shares the parcel's table and may be missing: a required property of it is NULL in the rows
    // of a parcel without a label.
    public sealed class Label
    {
        public int Id { get; set; }
        public string Text { get; set; } = "";
        public string? Hint { get; set; }
        public bool Large { get; set; }
    }

    private sealed class Parcels(DbContextOptions<Parcels> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Parcel>(parcel =>
            {
                parcel.ToTable("parcels");
                parcel.Property(x => x.Always).IsRequired();
                parcel.Property(x => x.Sometimes).IsRequired(false);
                parcel.Property(x => x.Weight).HasConversion(w => w.Value, v => new Weight(v));
                parcel.Property(x => x.Tare).HasConversion(new ValueConverter<Weight, decimal>(w => w.Value, v => new Weight(v)));
                parcel.Property(x => x.Fragile).HasConversion(new ValueConverter<bool, string>(v => v ? "Y" : "N", v => v == "Y"));
                parcel.ComplexProperty(x => x.Extra, extra => extra.ToJson());
                parcel.Property(x => x.Floated).HasConversion<double>();
                parcel.ComplexProperty(x => x.Spare, spare => spare.ToJson());
                parcel.Property(x => x.Handle).HasConversion(new ValueConverter<Handle, string>(h => h.Value, v => new Handle(v)));
                parcel.HasOne(x => x.Label).WithOne().HasForeignKey<Label>(x => x.Id);
            });
            modelBuilder.Entity<Label>().ToTable("parcels");
        }
    }

    // Two types in one table: a column of the one is NULL in the rows of the other.
    public class Visit
    {
        public int Id { get; set; }
        public bool Active { get; set; }
    }

    public sealed class Stay : Visit
    {
        public string Guest { get; set; } = "";
    }

    private sealed class Visits(DbContextOptions<Visits> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Visit>().ToTable("visits");
            modelBuilder.Entity<Stay>().Property(x => x.Guest).IsRequired();
        }
    }

    private static string Translated(LambdaExpression lambda, bool condition, Provider provider = Provider.Npgsql)
    {
        using var context = new Parcels(new DbContextOptionsBuilder<Parcels>().UseProvider(provider).UseSchemaKit().Options);
        var facts = new ModelFacts(
            context.GetService<IDesignTimeModel>().Model.FindEntityType(lambda.Parameters[0].Type)!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        // PostgreSQL's spelling has measured none of another provider's columns.
        if (provider != Provider.Npgsql) lambda = lambda.InMarker();
        return condition ? LambdaTranslator.Predicate(lambda, Shipped.Spelling, facts) : LambdaTranslator.Expression(lambda, Shipped.Spelling, facts);
    }

    private static string Key<T>(Expression<Func<Parcel, T>> key) => Translated(key, condition: false);

    private static string Where(Expression<Func<Parcel, bool>> condition) => Translated(condition, condition: true);

    private static string WhereLabel(Expression<Func<Label, bool>> condition) => Translated(condition, condition: true);

    // ── ?? ──

    [TestMethod]
    public void A_coalesce_ends_at_its_first_operand_that_cannot_be_null()
    {
        Assert.AreEqual("coalesce({Nick}, {Code})", Key(x => x.Nick ?? x.Code ?? x.Note));
        Assert.AreEqual("coalesce({Nick}, {Code})", Key(x => (x.Nick ?? x.Code) ?? "none"));
        Assert.AreEqual("coalesce({Nick}, 'none')", Key(x => x.Nick ?? "none" ?? x.Note));

        // A computed one ends it too: a concatenation is never null, and lower() of a column is
        // null where the column is.
        Assert.AreEqual("coalesce({Nick}, ({Code} || coalesce({Note}, '')))", Key(x => x.Nick ?? (x.Code + x.Note) ?? "none"));
        Assert.AreEqual("coalesce({Nick}, lower({Code}))", Key(x => x.Nick ?? x.Code.ToLower() ?? x.Note));
        Assert.AreEqual("coalesce(lower({Nick}), {Note})", Key(x => x.Nick!.ToLower() ?? x.Note));

        // The model's word and not the annotation's.
        Assert.AreEqual("coalesce({Nick}, {Always})", Key(x => x.Nick ?? x.Always ?? x.Note));
        Assert.AreEqual("coalesce({Nick}, {Sometimes}, {Note})", Key(x => x.Nick ?? x.Sometimes ?? x.Note));
    }

    [TestMethod]
    public void One_operand_of_a_coalesce_stands_alone()
    {
        Assert.AreEqual("{Code}", Key(x => x.Code ?? "none"));
        Assert.AreEqual("({Code} || coalesce({Nick}, ''))", Key(x => (x.Code + x.Nick) ?? x.Note));
        Assert.AreEqual("lower({Code})", Key(x => (x.Code ?? "none").ToLower()));
        Assert.AreEqual("{Nick}", Key(x => x.Nick ?? x.Nick), "None twice.");
        Assert.AreEqual("coalesce({Nick}, {Note})", Key(x => x.Nick ?? x.Note ?? x.Nick));

        // The narrower column has the cast that the other operand gave it, and none that a query leaves out.
        Assert.AreEqual("CAST({Count} AS bigint)", Key(x => (long?)x.Count ?? 5L));
        Assert.AreEqual("{Small}", Key(x => (int?)x.Small ?? 5));

        // Beside a value too, whose literal says no type, and beside columns that are as narrow:
        // the whole would be an int. Beside a wider column it needs none, and is written as it was.
        Assert.AreEqual("coalesce(CAST({Rank} AS bigint), 5)", Key(x => (long?)x.Rank ?? 5L));
        Assert.AreEqual("coalesce(CAST({Rank} AS bigint), CAST({Small} AS bigint))", Key(x => (long?)x.Rank ?? x.Small));
        Assert.AreEqual("coalesce(CAST({Narrow} AS bigint), CAST({Rank} AS bigint), 5)", Key(x => (long?)x.Narrow ?? (long?)x.Rank ?? 5L));
        Assert.AreEqual("coalesce({Total}, {Count})", Key(x => x.Total ?? x.Count));

        // But for a type with facets: a database makes a numeric of it by itself, and no numeric(20,0).
        Assert.AreEqual("coalesce({Weighed}, CAST({Pieces} AS numeric(20,0)))", Key(x => x.Weighed ?? x.Pieces));
    }

    /// <summary>A null in front of a <c>??</c> is dropped, and one at the end is kept, each as the query has it.</summary>
    [TestMethod]
    public void A_captured_null_is_left_out_in_front_and_kept_at_the_end()
    {
        string? none = null;
        Assert.AreEqual("{Nick}", Key(x => none ?? x.Nick));
        Assert.AreEqual("coalesce({Nick}, {Note})", Key(x => x.Nick ?? (none ?? x.Note)));
        Assert.AreEqual("coalesce({Nick}, NULL)", Key(x => x.Nick ?? none));
    }

    /// <summary>
    /// A value in front of a <c>??</c> is the whole of it, so a key made of one has one value for every row (#662):
    /// PostgreSQL rejected a text (42704) and took anything else, and EF Core's query leaves such an ORDER BY out.
    /// Refused where it is written, as every factory asks, and by the model alike.
    /// </summary>
    [TestMethod]
    public void A_key_that_reads_nothing_of_the_row_is_refused_where_it_is_written()
    {
        string name = "s", other = "t";
        string? none = null;
        int? seven = 7;
        long? wide = 7;
        Guid? guid = Guid.Empty;

        Refused<string?>(x => name ?? x.Nick);
        Refused<int?>(x => seven ?? x.Rank);
        Refused<int>(x => seven ?? x.Count);
        Refused<long?>(x => wide ?? x.Rank);
        Refused<Guid?>(x => guid ?? x.Seal);
        Refused<string?>(x => "s" ?? x.Nick);

        // Behind nulls, and behind what is a value itself.
        Refused<string?>(x => none ?? name ?? x.Nick);
        Refused<string?>(x => none ?? (name ?? x.Nick));
        Refused<string?>(x => (name ?? x.Nick) ?? x.Code);
        Refused<string?>(x => (name ?? x.Nick)!.ToLower() ?? x.Code);

        // Whatever is made of it.
        Refused<string>(x => other + (name ?? x.Nick));
        Refused<string>(x => (name ?? x.Nick)!.ToLower().Replace("a", other));
        Refused<int>(x => (name ?? x.Nick)!.Length);
        Refused<bool>(x => (seven ?? x.Rank).HasValue);
        Refused<int>(x => (seven ?? x.Rank)!.Value);
        Refused<object?>(x => (object?)(seven ?? x.Rank));

        // Of a key among several it would not be true that one row is let in, so it is said of the key by itself (#755).
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => KeyTarget.Of((Expression<Func<Parcel, string?>>)(x => name ?? x.Nick), Shipped.Spelling)).Message,
            "By itself such a key serves no query, and under a unique index it lets one row into the table.");

        // Named is the value that ended the ??, and not a null in front of it.
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => KeyTarget.Of((Expression<Func<Parcel, string>>)(x => other + (none ?? name ?? x.Nick)), Shipped.Spelling)).Message, "which is \"s\",");
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => KeyTarget.Of((Expression<Func<Parcel, long?>>)(x => wide ?? x.Rank), Shipped.Spelling)).Message, "which is 7,");

        static void Refused<T>(Expression<Func<Parcel, T>> key)
        {
            const string says = "has one value for every row";
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => KeyTarget.Of(key, Shipped.Spelling), $"{key}").Message, says);
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Key(key), $"{key}, by the model").Message, says);
        }
    }

    /// <summary>What an index over such a key would be there for: EF Core's query has no word of it, on any provider.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql)]
    [DataRow(Provider.SqlServer)]
    [DataRow(Provider.Sqlite)]
    public void EF_Cores_query_leaves_out_an_order_by_what_reads_nothing_of_the_row(Provider provider)
    {
        string name = "s";
        string? none = null;
        int? seven = 7;
        Guid? guid = Guid.Empty;
        using var context = new Parcels(new DbContextOptionsBuilder<Parcels>().UseProvider(provider).UseSchemaKit().Options);

        Assert.DoesNotContain("ORDER BY", Ordered(x => name ?? x.Nick));
        Assert.DoesNotContain("ORDER BY", Ordered(x => "s" ?? x.Nick));
        Assert.DoesNotContain("ORDER BY", Ordered(x => seven ?? x.Rank));
        Assert.DoesNotContain("ORDER BY", Ordered(x => (int?)7 ?? x.Rank));
        Assert.DoesNotContain("ORDER BY", Ordered(x => guid ?? x.Seal));
        Assert.DoesNotContain("ORDER BY", Ordered(x => 1));
        Assert.Contains("ORDER BY", Ordered(x => none ?? x.Nick));

        string Ordered<T>(Expression<Func<Parcel, T>> key) => context.Set<Parcel>().OrderBy(key).ToQueryString();
    }

    /// <summary>One operand of it reads the row, or may, or nobody but its writer knows.</summary>
    [TestMethod]
    public void A_key_with_a_value_in_it_that_reads_the_row_is_taken()
    {
        string name = "s";
        string? none = null;
        int? seven = 7;

        Taken("{Nick}", x => none ?? x.Nick);
        Taken("coalesce({Nick}, 's')", x => none ?? x.Nick ?? name);
        Taken("coalesce({Nick}, 's')", x => x.Nick ?? name ?? x.Note);
        Taken("('s' || {Code})", x => name + x.Code);
        Taken("('s' || {Code})", x => (name ?? x.Nick) + x.Code);
        Taken("replace({Code}, 'a', 's')", x => x.Code.Replace("a", name ?? x.Code));
        Taken("replace('s', 'a', {Code})", x => name.Replace("a", x.Code));
        Taken("replace('s', 'a', {Code})", x => (name ?? x.Nick)!.Replace("a", x.Code));
        Taken("({Count} || 7)", x => x.Count + "" + (seven ?? x.Rank), exact: false);
        Taken("{Rank} IS NOT NULL", x => x.Rank.HasValue, exact: false);
        Taken("1", x => Sql.Raw<int>("1"), exact: false);
        Taken("{Code}", x => Sql.Raw<string>("{Code}"), exact: false);

        // A value that names no entity is meant as one: one row under a unique index with a condition.
        Taken("1", x => 1);
        Taken("TRUE", x => true);
        Taken("'s'", x => name);
        Taken("('s' || 'a')", x => name + "a", exact: false);
        Taken("NULL", x => none);

        // A condition may be the same for every row, and is none of a key's.
        Assert.AreEqual("TRUE", Where(x => true));
        Assert.AreEqual("'s' = 's'", Where(x => (name ?? x.Nick) == name));

        static void Taken<T>(string sql, Expression<Func<Parcel, T>> key, bool exact = true)
        {
            KeyTarget.Of(key, Shipped.Spelling);
            var written = RawSql.Template(Key(key)).ToString();
            if (exact) Assert.AreEqual(sql, written, $"{key}");
        }
    }

    /// <summary>
    /// What a declaration is, a column or an expression, is told where the lambda is written, and
    /// no annotation makes a property of a <c>??</c>: the model may say that the column is null.
    /// </summary>
    [TestMethod]
    public void A_pointless_coalesce_is_no_property_where_it_is_written()
    {
        Expression<Func<Parcel, string>> pointless = x => x.Code ?? "none";
        Assert.IsInstanceOfType<KeyTarget.Template>(KeyTarget.Of(pointless, Shipped.Spelling));
        Assert.AreEqual("coalesce({Code}, 'none')", LambdaTranslator.Expression(pointless, Shipped.Spelling));

        Expression<Func<Parcel, string>> property = x => x.Code;
        Assert.IsInstanceOfType<KeyTarget.Column>(KeyTarget.Of(property, Shipped.Spelling));
    }

    [TestMethod]
    public void What_is_left_out_of_the_SQL_is_refused_all_the_same()
    {
        Assert.ThrowsExactly<NotSupportedException>(() => Key(x => x.Code ?? x.Nick!.Normalize()));
        Assert.ThrowsExactly<NotSupportedException>(() => Where(x => x.Active && x.Code.Normalize() != null));
        Assert.ThrowsExactly<NotSupportedException>(() => Where(x => (x.Code ?? x.Nick!.Normalize()) == "a"));
    }

    // ── What a null test settles ──

    [TestMethod]
    public void A_null_test_settles_its_column_for_what_is_behind_it()
    {
        Assert.AreEqual("({Rank} IS NOT NULL AND {Rank} <= 5)", Where(x => x.Rank != null && !(x.Rank > 5)));
        Assert.AreEqual("({Rank} IS NULL OR {Rank} <= 5)", Where(x => x.Rank == null || !(x.Rank > 5)));
        Assert.AreEqual("({Rank} IS NOT NULL AND {Rank} <> 5)", Where(x => x.Rank.HasValue && x.Rank != 5));
        Assert.AreEqual("({Nick} IS NOT NULL AND {Nick} <> {Code})", Where(x => null != x.Nick && x.Nick != x.Code));
        Assert.AreEqual("({Nick} IS NOT NULL AND ({Nick} || 'a') = 'ba')", Where(x => x.Nick != null && x.Nick + "a" == "ba"));
        Assert.AreEqual("({Nick} IS NOT NULL AND {Nick} = 'a')", Where(x => x.Nick != null && (x.Nick ?? x.Note) == "a"));

        // A function's null test is its input's, and settles it.
        Assert.AreEqual("({Nick} IS NOT NULL AND {Nick} <> 'a')", Where(x => x.Nick!.ToLower() != null && x.Nick != "a"));

        // A member that is its property's whole column is settled with the property, and a flag
        // stored as a letter is compared as the query compares it, without the null rows.
        Assert.AreEqual("({Tare} IS NOT NULL AND {Tare.Value} <> 5)", Where(x => x.Tare != null && x.Tare.Value.Value != 5m));
        Assert.AreEqual("({Fragile} IS NOT NULL AND {Fragile} <> 'Y')", Where(x => x.Fragile != null && !x.Fragile.Value));
        Assert.AreEqual("({Fragile} <> 'Y' OR {Fragile} IS NULL)", Where(x => !x.Fragile!.Value), "As before.");

        // Through a negation, which turns an AND into an OR.
        Assert.AreEqual("({Rank} IS NULL OR {Rank} <= 5)", Where(x => !(x.Rank != null && x.Rank > 5)));

        // Of the other column nothing is said, and nothing of what stands in front.
        Assert.AreEqual("({Nick} IS NOT NULL AND ({Note} <> 'a' OR {Note} IS NULL))", Where(x => x.Nick != null && x.Note != "a"));
        Assert.AreEqual("(({Note} <> {Code} OR {Note} IS NULL) AND {Note} IS NOT NULL)", Where(x => x.Note != x.Code && x.Note != null));
        Assert.AreEqual("({Rank} IS NOT NULL OR CASE WHEN {Rank} > 5 THEN FALSE ELSE TRUE END)", Where(x => x.Rank != null || !(x.Rank > 5)));
    }

    /// <summary>A null test over two columns says of neither that it is not null: one of the two is.</summary>
    [TestMethod]
    public void A_null_test_over_two_columns_settles_neither()
    {
        Assert.AreEqual("(({Nick} IS NOT NULL OR {Note} IS NOT NULL) AND ({Nick} <> 'a' OR {Nick} IS NULL))", Where(x => (x.Nick ?? x.Note) != null && x.Nick != "a"));
        Assert.AreEqual("(({Nick} IS NOT NULL OR {Note} IS NOT NULL) AND ({Note} <> 'a' OR {Note} IS NULL))", Where(x => (x.Nick ?? x.Note) != null && x.Note != "a"));
    }

    /// <summary>An OR says of a column what both its sides say, and an AND what either does.</summary>
    [TestMethod]
    public void A_group_settles_what_it_holds_for_every_row()
    {
        Assert.AreEqual("((({Rank} IS NOT NULL AND {Active}) OR ({Rank} IS NOT NULL AND {Count} = 1)) AND {Rank} <= 5)",
            Where(x => (x.Rank != null && x.Active || x.Rank != null && x.Count == 1) && !(x.Rank > 5)));
        Assert.AreEqual("(({Rank} IS NOT NULL OR {Active}) AND CASE WHEN {Rank} > 5 THEN FALSE ELSE TRUE END)",
            Where(x => (x.Rank != null || x.Active) && !(x.Rank > 5)));
        Assert.AreEqual("(({Rank} IS NULL OR {Nick} IS NULL) OR ({Rank} <= 5 AND {Nick} <> 'a'))",
            Where(x => (x.Rank == null || x.Nick == null) || !(x.Rank > 5) && x.Nick != "a"));
    }

    /// <summary>
    /// Two comparisons of one column with values are one list to EF Core, a null among them, and
    /// the query keeps the CASE behind it: the text the index has to have.
    /// </summary>
    [TestMethod]
    public void A_null_test_that_is_one_of_a_list_of_values_settles_nothing()
    {
        Assert.AreEqual("(({Rank} IS NOT NULL AND {Rank} <> 0) AND CASE WHEN {Rank} > 5 THEN FALSE ELSE TRUE END)", Where(x => x.Rank != null && x.Rank != 0 && !(x.Rank > 5)));

        // HasValue is no comparison with a value, and a list of nulls alone is the null test.
        Assert.AreEqual("(({Rank} IS NOT NULL AND {Rank} <> 0) AND {Rank} <= 5)", Where(x => x.Rank.HasValue && x.Rank != 0 && !(x.Rank > 5)));
        Assert.AreEqual("({Rank} IS NOT NULL AND {Rank} <= 5)", Where(x => x.Rank != null && x.Rank != null && !(x.Rank > 5)));
    }

    /// <summary>
    /// In the list itself no value keeps the null rows, wherever the null stands in it: the query is
    /// <c>NOT IN ('a', 'b') AND "Nick" IS NOT NULL</c>.
    /// </summary>
    [TestMethod]
    public void A_null_test_settles_every_value_of_its_list()
    {
        Assert.AreEqual("(({Nick} IS NOT NULL AND {Nick} <> 'a') AND {Nick} <> 'b')", Where(x => x.Nick != null && x.Nick != "a" && x.Nick != "b"));
        Assert.AreEqual("(({Nick} <> 'a' AND {Nick} IS NOT NULL) AND {Nick} <> 'b')", Where(x => x.Nick != "a" && x.Nick != null && x.Nick != "b"));
        Assert.AreEqual("(({Nick} <> 'a' AND {Nick} <> 'b') AND {Nick} IS NOT NULL)", Where(x => x.Nick != "a" && x.Nick != "b" && x.Nick != null));
        Assert.AreEqual("(({Nick} IS NOT NULL AND {Nick} <> 'a') AND ({Nick} <> 'b' AND {Nick} <> 'c'))", Where(x => (x.Nick != null && x.Nick != "a") && (x.Nick != "b" && x.Nick != "c")));
        Assert.AreEqual("(({Nick} IS NOT NULL AND {Nick} <> 'a') AND {Nick} <> 'b')", Where(x => !(x.Nick == null || x.Nick == "a" || x.Nick == "b")));

        // With something else between the values they are no one list, and the query keeps the null rows of the last.
        Assert.AreEqual("((({Nick} IS NOT NULL AND {Nick} <> 'a') AND {Active}) AND ({Nick} <> 'b' OR {Nick} IS NULL))",
            Where(x => x.Nick != null && x.Nick != "a" && x.Active && x.Nick != "b"));
        Assert.AreEqual("(({Nick} <> 'a' OR {Nick} IS NULL) AND ({Nick} <> 'b' OR {Nick} IS NULL))", Where(x => x.Nick != "a" && x.Nick != "b"), "No null among them.");
    }

    /// <summary>
    /// A widened column is a cast in the query and no column, so its comparison is in no list (#663).
    /// It takes three conditions to see it: the null test, the widened comparison, and one behind
    /// both whose text the null test shortens. Read as one list the first two settle nothing for the
    /// third, and the index serves no query.
    /// </summary>
    [TestMethod]
    public void A_widened_column_is_in_no_list_of_values()
    {
        Assert.AreEqual("(({Rank} IS NOT NULL AND CAST({Rank} AS bigint) <> 5) AND {Rank} = {Count})",
            Where(x => x.Rank != null && (long?)x.Rank != 5L && (x.Rank ?? 7) == x.Count));
        Assert.AreEqual("(({Rank} IS NOT NULL AND CAST({Rank} AS bigint) <> 5) AND {Rank} <= {Count})",
            Where(x => (x.Rank != null && (long?)x.Rank != 5L) && !(x.Rank > x.Count)));

        // The same without the widening is the list, and the third keeps what a query keeps there.
        Assert.AreEqual("(({Rank} IS NOT NULL AND {Rank} <> 5) AND coalesce({Rank}, 7) = {Count})",
            Where(x => x.Rank != null && x.Rank != 5 && (x.Rank ?? 7) == x.Count));
    }

    /// <summary>EF Core settles a column of the table, and a member of a document is none to it.</summary>
    [TestMethod]
    public void A_member_of_a_document_is_not_settled()
        => Assert.AreEqual("({Extra.Rank} IS NOT NULL AND ({Extra.Rank} <> 5 OR {Extra.Rank} IS NULL))", Where(x => x.Extra.Rank != null && x.Extra.Rank != 5));

    /// <summary>
    /// A document that is there may hold no note, and <c>replace("Code", '-', NULL)</c> is NULL where
    /// C# takes an empty string (#550). The member that is its property's whole column is there with
    /// the property.
    /// </summary>
    [TestMethod]
    public void A_null_test_of_a_document_says_nothing_of_its_members()
    {
        Expression<Func<Parcel, bool>> note = x => x.Spare != null && x.Code.Replace("-", x.Spare.Note) == x.Code;
        Assert.ThrowsExactly<NotSupportedException>(() => LambdaTranslator.Predicate(note, Shipped.Spelling), "Where it is written.");
        Assert.ThrowsExactly<NotSupportedException>(() => Where(note));

        // Required of the class, and in no document written before the class got it: the model says so alone.
        Expression<Func<Parcel, bool>> name = x => x.Spare != null && x.Code.Replace("-", x.Spare.Name) == x.Code;
        Assert.IsNotNull(LambdaTranslator.Predicate(name, Shipped.Spelling));
        Assert.ThrowsExactly<NotSupportedException>(() => Where(name));

        Assert.AreEqual("({Spare} IS NOT NULL AND replace({Code}, '-', coalesce({Spare.Note}, '')) = {Code})", Where(x => x.Spare != null && x.Code.Replace("-", x.Spare.Note ?? "") == x.Code));
        Assert.AreEqual("({Spare.Note} IS NOT NULL AND replace({Code}, '-', {Spare.Note}) = {Code})", Where(x => x.Spare!.Note != null && x.Code.Replace("-", x.Spare.Note) == x.Code));

        Expression<Func<Parcel, bool>> handle = x => x.Handle != null && x.Code.Replace("-", x.Handle.Value.Value) == x.Code;
        Assert.IsNotNull(LambdaTranslator.Predicate(handle, Shipped.Spelling));
        Assert.AreEqual("({Handle} IS NOT NULL AND replace({Code}, '-', {Handle.Value}) = {Code})", Where(handle));
    }

    /// <summary>
    /// What the left side of a group settles is asked at every level of it. Asked twice at each,
    /// forty conditions in a row would take 2⁴⁰ steps, and this test would not end.
    /// </summary>
    [TestMethod]
    public void A_condition_of_many_parts_is_read_once_for_each()
    {
        var row = Expression.Parameter(typeof(Parcel), "x");
        var rank = Expression.Property(row, nameof(Parcel.Rank));
        Expression condition = Expression.NotEqual(rank, Expression.Constant(null, typeof(int?)));
        for (var i = 0; i < 40; i++)
            condition = Expression.AndAlso(condition, Expression.Not(Expression.GreaterThan(rank, Expression.Constant(i, typeof(int?)))));

        var sql = Where(Expression.Lambda<Func<Parcel, bool>>(condition, row));
        Assert.Contains("{Rank} <= 39", sql);
        Assert.DoesNotContain("CASE", sql);
    }

    // ── A null test of what cannot be null ──

    [TestMethod]
    public void A_null_test_of_what_cannot_be_null_is_dropped()
    {
        Assert.AreEqual("{Active}", Where(x => x.Active && x.Code != null));
        Assert.AreEqual("{Active}", Where(x => x.Code != null && x.Active));
        Assert.AreEqual("{Active}", Where(x => x.Active || x.Code == null));
        Assert.AreEqual("{Active}", Where(x => x.Active && (x.Code != null || x.Count == 1)), "What is true of every row says nothing, however it is made.");
        Assert.AreEqual("{Active}", Where(x => x.Active && x.Always != null));
        Assert.AreEqual("({Active} AND {Sometimes} IS NOT NULL)", Where(x => x.Active && x.Sometimes != null));
        Assert.AreEqual("({Rank} IS NOT NULL AND {Active})", Where(x => x.Rank != null && (x.Rank != null && x.Active)), "And of what is settled.");
    }

    /// <summary>
    /// Where the test decides the whole condition there is nothing else to write, and it stays as
    /// it was: SQL Server takes <c>[Code] IS NOT NULL</c> in the filter of an index and no constant.
    /// </summary>
    [TestMethod]
    public void A_null_test_that_decides_the_condition_stays()
    {
        Assert.AreEqual("{Code} IS NOT NULL", Where(x => x.Code != null));
        Assert.AreEqual("{Code} IS NULL", Where(x => x.Code == null));
        Assert.AreEqual("({Active} OR {Code} IS NOT NULL)", Where(x => x.Active || x.Code != null));
        Assert.AreEqual("({Active} AND {Code} IS NULL)", Where(x => x.Active && x.Code == null));
        Assert.AreEqual("({Code} IS NULL AND {Active})", Where(x => x.Code == null && x.Active));
        Assert.AreEqual("({Code} IS NOT NULL OR {Active})", Where(x => x.Code != null || x.Active));

        // One of a settled column too, and over the column, as a null test is.
        Assert.AreEqual("({Nick} IS NULL OR {Nick} IS NOT NULL)", Where(x => x.Nick == null || x.Nick.ToLower() != null));
    }

    /// <summary>
    /// A label shares the parcels' table and may be missing. Its text is required, and NULL in the
    /// row of a parcel without one: left out, the test would let those rows into the index.
    /// </summary>
    [TestMethod]
    public void A_required_column_that_a_row_of_the_table_may_lack_is_not_taken_for_one_that_cannot_be_null()
    {
        Assert.AreEqual("({Text} IS NOT NULL AND {Hint} IS NULL)", WhereLabel(x => x.Text != null && x.Hint == null));
        Assert.AreEqual("coalesce({Text}, 'none') = 'none'", WhereLabel(x => (x.Text ?? "none") == "none"));
    }

    /// <summary>
    /// The same for a derived type in its base type's table: a guest is required of every stay, and
    /// NULL in the row of every other visit.
    /// </summary>
    [TestMethod]
    public void A_required_column_of_a_derived_type_is_not_taken_for_one_that_cannot_be_null()
    {
        using var context = new Visits(new DbContextOptionsBuilder<Visits>().UseProvider(Provider.Npgsql).UseSchemaKit().Options);
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Visit))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());

        Expression<Func<Visit, bool>> hasAGuest = x => x.Active && ((Stay)x).Guest != null;
        Expression<Func<Visit, string>> guest = x => ((Stay)x).Guest ?? "none";
        StringAssert.EndsWith(LambdaTranslator.Predicate(hasAGuest, Shipped.Spelling, facts), ".Guest} IS NOT NULL)");
        StringAssert.StartsWith(LambdaTranslator.Expression(guest, Shipped.Spelling, facts), "coalesce({");
    }

    /// <summary>
    /// Nothing is left out beside SQL written by hand, whatever its type says: the type decides
    /// the null compensation alone, and a fallback or a null test beside it was written on purpose.
    /// </summary>
    [TestMethod]
    public void Nothing_is_left_out_beside_SQL_written_by_hand()
    {
        Assert.AreEqual("coalesce(({Count} + 1), 5)", ByHand(Key(x => (int?)Sql.Raw<int>("{Count} + 1") ?? 5)));
        Assert.AreEqual("coalesce(({Rank} + 1), 5)", ByHand(Key(x => Sql.Raw<int?>("{Rank} + 1") ?? 5)));
        Assert.AreEqual("({Active} AND ({Count} + 1) IS NOT NULL)", ByHand(Where(x => x.Active && ((int?)Sql.Raw<int>("{Count} + 1")).HasValue)));
        Assert.AreEqual("({Active} AND ({Rank} + 1) IS NOT NULL)", ByHand(Where(x => x.Active && Sql.Raw<int?>("{Rank} + 1") != null)));

        // An order beside it, where the converter keeps the order.
        Assert.AreEqual("{Floated} > ({Count} + 1)", ByHand(Where(x => x.Floated > Sql.Raw<int>("{Count} + 1"))));

        // Without the marks that tell it from what the translator wrote.
        static string ByHand(string translated) => RawSql.Template(translated).ToString();
    }

    /// <summary>
    /// The key of a property the class got later is in no document written before it, and no table
    /// promises that it is: the test and the fallback stay, though the query drops both.
    /// </summary>
    [TestMethod]
    public void A_required_member_of_a_document_may_be_missing_from_it()
    {
        Assert.AreEqual("({Active} AND {Extra.Name} IS NOT NULL)", Where(x => x.Active && x.Extra.Name != null));
        Assert.AreEqual("coalesce({Extra.Name}, 'none')", Key(x => x.Extra.Name ?? "none"));
    }

    // ── A computed operand, and a decimal ──

    [TestMethod]
    public void A_computed_operand_compared_with_a_wider_integer_is_cast()
    {
        Assert.AreEqual("CAST(length({Code}) AS bigint) > 5", Where(x => x.Code.Length > 5L));
        Assert.AreEqual("CAST(coalesce({Rank}, 0) AS bigint) > 5", Where(x => (x.Rank ?? 0) > 5L));
        Assert.AreEqual("{Total} = CAST(length({Code}) AS bigint)", Where(x => x.Total == x.Code.Length));

        // By the store types: no cast where C# promotes a short to an int, as a query has none.
        Assert.AreEqual("length({Code}) > 5", Where(x => x.Code.Length > 5));
        Assert.AreEqual("coalesce({Narrow}, 0) = {Count}", Where(x => (x.Narrow ?? 0) == x.Count));

        // A ?? of an int and a long is an int to the query, which writes no cast beside it.
        Assert.AreEqual("coalesce({Rank}, {Total}) = length({Code})", Where(x => (x.Rank ?? x.Total) == x.Code.Length));
    }

    /// <summary>The store type is asked of the provider: SQLite has one for every integer, and no cast.</summary>
    [TestMethod]
    public void The_cast_is_the_providers_store_type()
    {
        Expression<Func<Parcel, bool>> longer = x => x.Code.Length > 5L;
        Assert.AreEqual("CAST(length({Code}) AS bigint) > 5", Translated(longer, condition: true, Provider.Npgsql));
        StringAssert.StartsWith(Translated(longer, condition: true, Provider.SqlServer), "CAST(length({Code}) AS bigint) > ");
        Assert.AreEqual("length({Code}) > 5", Translated(longer, condition: true, Provider.Sqlite));
    }

    [TestMethod]
    public void A_decimal_inside_an_expression_is_written_by_its_mapping()
    {
        Assert.AreEqual("coalesce({Price}, 5.0)", Key(x => x.Price ?? 5m));
        Assert.AreEqual("coalesce({Price}, 5.5)", Key(x => x.Price ?? 5.50m));
        Assert.AreEqual("coalesce({Price}, 5.0) > 6.0", Where(x => (x.Price ?? 5m) > 6m));

        // PostgreSQL keeps an unsigned long as a numeric too.
        Assert.AreEqual("coalesce({Weighed}, 5.0)", Key(x => x.Weighed ?? 5ul));

        // SQLite keeps a decimal as text, and its query has one.
        Expression<Func<Parcel, decimal>> price = x => x.Price ?? 5m;
        Assert.AreEqual("coalesce({Price}, '5.0')", Translated(price, condition: false, Provider.Sqlite));

        // Beside a column: through the member a converter stores the value is written as it was
        // (#272), and with the property itself by the property's mapping, as before.
        Assert.AreEqual("{Weight.Value} = 5", Where(x => x.Weight.Value == 5m));
        Assert.AreEqual("{Price} = 5.0", Where(x => x.Price == 5m));

        // To a concatenation it is the text C# makes of it. The fallback of an operand is that in a
        // condition, which answers as C# does, and the query's in a key, which the query has to find.
        var price5 = 5m;
        Assert.AreEqual("({Code} || 5)", Key(x => x.Code + price5));
        Assert.AreEqual("({Code} || coalesce({Price}, 5.0))", Key(x => x.Code + (x.Price ?? 5m)));
        Assert.AreEqual("({Code} || coalesce({Weighed}, 5.0))", Key(x => x.Code + (x.Weighed ?? 5ul)));
        Assert.AreEqual("({Code} || coalesce({Weighed}, 5)) = 'a5'", Where(x => x.Code + (x.Weighed ?? 5ul) == "a5"));
    }

    // ── Not copied ──

    /// <summary>
    /// Three things EF Core does that are not done here, each decided with issue 548. It reads a
    /// length by the mapping of the <c>short</c> it is compared with, a cast that fails for a longer
    /// text; it writes 0.1f as 0.1, which no <c>real</c> is equal to (#127); and it folds what it
    /// knows, which would take apart the group a stored condition has.
    /// </summary>
    [TestMethod]
    public void The_narrowing_a_floats_literal_and_the_folding_of_a_constant_are_not_copied()
    {
        Assert.AreEqual("{Small} > length({Code})", Where(x => x.Small > x.Code.Length));
        Assert.AreEqual("coalesce({Ratio}, 0.10000000149011612) > 0.5", Where(x => (x.Ratio ?? 0.1f) > 0.5f));

        var on = true;
        Assert.AreEqual("(TRUE AND {Active})", Where(x => on && x.Active));
        Assert.AreEqual("({Active} OR TRUE)", Where(x => x.Active || on));
    }
}
