using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>A row with a list in each kind of column one can be in.</summary>
public sealed class Shelf
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string? Nick { get; set; }

    /// <summary>In a <c>varchar(20)</c>.</summary>
    public string Place { get; set; } = "";
    public int Number { get; set; }
    public string[] Tags { get; set; } = [];
    public string[]? MaybeTags { get; set; }

    /// <summary>In a <c>varchar[]</c>, another name of an array than the one of <see cref="Tags" />.</summary>
    public string[] Short { get; set; } = [];
    public List<int> Counts { get; set; } = [];

    /// <summary>In a <c>smallint[]</c>.</summary>
    public byte[] Grades { get; set; } = [];

    /// <summary>In a <c>bytea</c>.</summary>
    public byte[] Data { get; set; } = [];

    /// <summary>In a <c>pg_catalog.bytea</c>.</summary>
    public byte[]? Named { get; set; }

    /// <summary>In an <c>int4multirange</c>.</summary>
    public NpgsqlRange<int>[] Spans { get; set; } = [];

    /// <summary>In a <c>jsonb</c>.</summary>
    public List<ShelfPoint>? Points { get; set; }

    /// <summary>In a <c>jsonb</c>.</summary>
    public ShelfPoint[]? Corners { get; set; }
    public ShelfPaper Paper { get; set; } = new();
}

/// <summary>What only JSON holds a list of.</summary>
public sealed record ShelfPoint(int X, int Y);

/// <summary>A JSON document.</summary>
public sealed class ShelfPaper
{
    public List<string> Marks { get; set; } = [];
}

/// <summary>
/// A key that joins an array with <c>+</c> (issue 756, decided by the maintainer on 2026-12-27): it is refused when the model is built, and taken
/// inside <c>Sql.Unchecked</c>. PostgreSQL takes what stands beside an array as one element more, and C# has <c>System.String[]</c> there.
/// </summary>
[TestClass]
public sealed class ArrayKeyTests
{
    private static void Wired(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static Action<ModelBuilder> Declared(Func<PgSchema<Shelf>, IPgDeclaration<Shelf>> declare) => m =>
    {
        m.HasPostgresExtension("btree_gist");
        m.Entity<Shelf>(shelf =>
        {
            shelf.ToTable("shelves").Property(x => x.Short).HasColumnType("character varying[]");
            shelf.Property(x => x.Place).HasColumnType("character varying(20)");
            shelf.Property(x => x.Grades).HasColumnType("smallint[]");
            shelf.Property(x => x.Named).HasColumnType("pg_catalog.bytea");
            shelf.Property(x => x.Points).HasColumnType("jsonb");
            shelf.Property(x => x.Corners).HasColumnType("jsonb");
            shelf.ComplexProperty(x => x.Paper, paper => paper.ToJson());
            shelf.DeclarePostgres(pg => [declare(pg)]);
        });
    };

    private static string Create(Func<PgSchema<Shelf>, IPgDeclaration<Shelf>> declare)
    {
        using var context = Leaving.Context(Wired, Declared(declare));
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Last();
    }

    private static string Refused(Func<PgSchema<Shelf>, IPgDeclaration<Shelf>> declare, string of)
        => Assert.ThrowsExactly<NotSupportedException>(() => Create(declare), $"{of} is taken").Message;

    private static string Refused(Expression<Func<Shelf, string>> key) => Refused(pg => pg.BTree(key, name: "ix"), key.ToString());

    /// <summary>Wherever the array stands, whatever it holds, and whatever stands beside it. No rule asks what stands where in the chain.</summary>
    [TestMethod]
    public void A_key_that_joins_an_array_is_refused_wherever_the_array_stands()
    {
        foreach (var (key, array) in new (Expression<Func<Shelf, string>>, string)[]
                 {
                     (x => x.Title + x.Tags, "{Tags} is an array, text[],"),
                     (x => x.Tags + x.Title, "{Tags} is an array, text[],"),
                     (x => x.Tags + "a", "{Tags} is an array, text[],"),
                     (x => x.Tags + x.Nick, "{Tags} is an array, text[],"),
                     (x => x.Title + x.MaybeTags, "{MaybeTags} is an array, text[],"),
                     (x => x.Title + x.Short, "{Short} is an array, character varying[],"),
                     (x => x.Title + x.Counts, "{Counts} is an array, integer[],"),
                     (x => x.Title + x.Grades, "{Grades} is an array, smallint[],"),
                     (x => x.Title + (object)x.Tags, "{Tags} is an array, text[],"),
                     (x => x.Title + (x.MaybeTags ?? x.Tags), "coalesce({MaybeTags}, {Tags}) is an array, text[],"),
                     // Two names of one type have no store type together, nor has a column beside SQL written by hand: each column is asked about.
                     (x => x.Title + (x.MaybeTags ?? x.Short), "coalesce({MaybeTags}, {Short}) is an array, text[],"),
                     (x => x.Title + (x.MaybeTags ?? Sql.Raw<string[]>("'{}'::text[]")), "coalesce({MaybeTags}, ('{}'::text[])) is an array, text[],"),
                     (x => x.Title + (Sql.Raw<string[]>("'{}'::text[]") ?? x.MaybeTags), "coalesce(('{}'::text[]), {MaybeTags}) is an array, text[],"),
                     (x => x.Title + ((x.MaybeTags ?? Sql.Raw<string[]>("'{}'::text[]")) ?? x.Short), "is an array, text[],"),
                     (x => x.Number + (x.Tags + x.Title), "{Tags} is an array, text[],"),
                     (x => x.Data + (x.Number + (x.Tags + x.Title)), "{Tags} is an array, text[],"),
                     (x => x.Title + x.Number + x.Nick + x.Tags, "{Tags} is an array, text[],"),
                     // Inside something else too.
                     (x => (x.Title + x.Tags).ToLower(), "{Tags} is an array, text[],"),
                     (x => x.Nick ?? x.Title + x.Tags, "{Tags} is an array, text[],"),
                 })
            StringAssert.Contains(Refused(key), array, key.ToString());
    }

    [TestMethod]
    public void The_message_names_the_lambda_the_array_and_the_ways_out()
        => Assert.AreEqual(
            "A key over Shelf reads '(x.Title + x.Tags)'. {Tags} is an array, text[], and PostgreSQL makes no text of one there: what you join to it becomes one more element, or the " +
            "migration fails. Make each property a key of its own, pg.BTree([pg.Key(x => x.Title), pg.Key(x => x.Tags)]). Or put Sql.Unchecked(…) around the key: it then is what the same lambda is in an EF " +
            "Core query, and the database can use the index for that query. If that query fails on your database, write the key as SQL with the properties' paths, Sql.Raw<string>(\"… {Name} …\").",
            Refused(x => x.Title + x.Tags));

    /// <summary>Every declaration that takes a key asks, and an element of an exclusion constraint is one.</summary>
    [TestMethod]
    public void An_element_of_an_exclusion_constraint_is_refused_as_a_key_is()
        => StringAssert.Contains(Refused(pg => pg.Exclusion(pg.WithUncheckedOperator(x => x.Title + x.Tags, "&&"), name: "ex"), "the element"), "{Tags} is an array");

    /// <summary>The array alone has to stand in the marker, as a column of a type nobody has measured does (#715).</summary>
    [TestMethod]
    public void The_marker_takes_the_array_that_stands_in_it_and_no_other()
    {
        foreach (var key in new Expression<Func<Shelf, string>>[] { x => Sql.Unchecked(x.Title + x.Tags), x => x.Title + Sql.Unchecked(x.Tags), x => Sql.Unchecked(x.Title + x.Tags).ToLower() })
            StringAssert.Contains(Create(pg => pg.BTree(key, name: "ix")), "(\"Title\" || \"Tags\")", key.ToString());

        StringAssert.Contains(Refused(x => Sql.Unchecked(x.Title) + x.Tags), "{Tags} is an array");
        StringAssert.Contains(Refused(x => Sql.Unchecked(x.Title + x.Tags) + x.Short), "{Short} is an array");
        StringAssert.Contains(Refused(x => x.Title + (Sql.Unchecked(x.MaybeTags) ?? x.Tags)), "is an array");
    }

    /// <summary>
    /// A cast to a base class is no way round the refusal (issue 805): the column is the array it is, and nothing is written for the cast.
    /// </summary>
    [TestMethod]
    public void A_cast_to_a_base_class_takes_no_array_past_the_refusal()
    {
        foreach (var (key, array) in new (Expression<Func<Shelf, string>>, string)[]
                 {
                     (x => x.Title + (Array)x.Tags, "{Tags} is an array, text[],"),
                     (x => (Array)x.Tags + x.Title, "{Tags} is an array, text[],"),
                     (x => x.Title + (Array?)x.MaybeTags, "{MaybeTags} is an array, text[],"),
                     (x => x.Title + (Array)x.Short, "{Short} is an array, character varying[],"),
                     (x => x.Title + (Array)x.Grades, "{Grades} is an array, smallint[],"),
                     (x => x.Title + x.Number + x.Nick + (Array)x.Tags, "{Tags} is an array, text[],"),
                     // In a ??, around one operand, around the whole, and around one inside another.
                     (x => x.Title + ((Array?)x.MaybeTags ?? x.Tags), "is an array, text[],"),
                     (x => x.Title + (Array)(x.MaybeTags ?? x.Tags), "is an array, text[],"),
                     (x => x.Title + ((Array?)x.MaybeTags ?? Sql.Raw<Array>("'{}'::text[]")), "is an array, text[],"),
                     (x => x.Title + ((Array?)(x.MaybeTags ?? x.Short) ?? Sql.Raw<Array>("'{}'::text[]")), "is an array, text[],"),
                     // Inside something else too.
                     (x => (x.Title + (Array)x.Tags).ToLower(), "{Tags} is an array, text[],"),
                     (x => x.Nick ?? x.Title + (Array)x.Tags, "{Tags} is an array, text[],"),
                     // Beside the marker.
                     (x => Sql.Unchecked(x.Title) + (Array)x.Tags, "{Tags} is an array, text[],"),
                     (x => Sql.Unchecked(x.Title + x.Tags) + (Array)x.Short, "{Short} is an array, character varying[],"),
                 })
            StringAssert.Contains(Refused(key), array, key.ToString());

        StringAssert.Contains(Refused(pg => pg.Exclusion(pg.WithUncheckedOperator(x => x.Title + (Array)x.Tags, "&&"), name: "ex"), "the element"), "{Tags} is an array");
    }

    /// <summary>Nor is a cast to an interface.</summary>
    [TestMethod]
    public void A_cast_to_an_interface_takes_no_array_past_the_refusal()
    {
        foreach (var key in new Expression<Func<Shelf, string>>[]
                 {
                     x => x.Title + (System.Collections.IEnumerable)x.Tags, x => x.Title + (IEnumerable<string>)x.Tags, x => (IEnumerable<string>?)x.MaybeTags + x.Title, x => x.Title + (IReadOnlyList<int>)x.Counts,
                     x => x.Title + ((IEnumerable<string>?)x.MaybeTags ?? Sql.Raw<IEnumerable<string>>("'{}'::text[]")),
                 })
            Refused(key);
    }

    /// <summary>EF Core has no query for the lambda with the cast, which the message says to leave out. Without one the message is the one it was.</summary>
    [TestMethod]
    public void The_message_says_to_leave_the_cast_out()
    {
        using var context = Leaving.Context(Wired, Declared(pg => pg.BTree(x => x.Id, name: "ix")));
        foreach (var key in new Expression<Func<Shelf, string>>[] { x => x.Title + (Array)x.Tags, x => (Array)x.Tags + x.Nick, x => x.Title + ((Array?)x.MaybeTags ?? x.Tags), x => x.Title + (Array)(x.MaybeTags ?? x.Tags), x => x.Title + (Array)x.Data + x.Tags,
                     x => x.Title + (Sql.Raw<Array>("'{}'::text[]") ?? (Array)x.Tags) })
        {
            StringAssert.Contains(Refused(key), "Or leave the cast out and put Sql.Unchecked(…) around the key: it then is what that lambda is in an EF Core query", key.ToString());
            Assert.IsNull(JoinedKeys.InTheQuery(context, key), key.ToString());
        }

        foreach (var key in new Expression<Func<Shelf, string>>[] { x => x.Title + (object)x.Tags, x => x.Title + x.Number + x.Tags, x => x.Title + (long)x.Number + x.Tags })
            Assert.DoesNotContain("the cast", Refused(key), key.ToString());
    }

    /// <summary>In the marker the key is the one without the cast, and is refused where that is.</summary>
    [TestMethod]
    public void In_the_marker_an_array_cast_to_a_base_class_is_the_array()
    {
        foreach (var (cast, without) in new (Expression<Func<Shelf, string>>, Expression<Func<Shelf, string>>)[]
                 {
                     (x => Sql.Unchecked(x.Title + (Array)x.Tags), x => Sql.Unchecked(x.Title + x.Tags)),
                     (x => x.Title + Sql.Unchecked((Array)x.Tags), x => x.Title + Sql.Unchecked(x.Tags)),
                     (x => x.Title + (Array)Sql.Unchecked(x.Tags), x => x.Title + Sql.Unchecked(x.Tags)),
                     (x => Sql.Unchecked((Array)x.Tags + x.Nick), x => Sql.Unchecked(x.Tags + x.Nick)),
                     (x => Sql.Unchecked(x.Title + x.Number + (Array)x.Tags), x => Sql.Unchecked(x.Title + x.Number + x.Tags)),
                     (x => Sql.Unchecked(x.Title + ((Array?)x.MaybeTags ?? x.Tags)), x => Sql.Unchecked(x.Title + (x.MaybeTags ?? x.Tags))),
                 })
            Assert.AreEqual(Create(pg => pg.BTree(without, name: "ix")), Create(pg => pg.BTree(cast, name: "ix")), cast.ToString());

        foreach (var key in new Expression<Func<Shelf, string>>[] { x => (Array)x.Tags + "a", x => x.Number + ((Array)x.Tags + x.Title), x => (Array)x.Tags + x.Title + x.Short })
            StringAssert.Contains(Refused(key.InMarker()), "SchemaKit knows of no such query for this one", key.ToString());
    }

    /// <summary>What is no array in its column is none under the cast either, and is written as it was.</summary>
    [TestMethod]
    public void What_is_no_array_in_its_column_is_taken_under_a_cast_to_a_base_class()
    {
        foreach (var (key, written) in new (Expression<Func<Shelf, string>>, string)[]
                 {
                     (x => x.Title + (Array)x.Data, "((\"Title\" || \"Data\"))"),
                     (x => x.Title + (Array)x.Spans, "((\"Title\" || \"Spans\"))"),
                     (x => x.Title + ((Array?)x.Corners ?? Sql.Raw<Array>("'[]'::jsonb")), "((\"Title\" || coalesce(coalesce(\"Corners\", ('[]'::jsonb))::text, '')))"),
                 })
            StringAssert.Contains(Create(pg => pg.BTree(key, name: "ix")), written, key.ToString());
    }

    /// <summary>
    /// The key is EF Core's own text: what C# boxes is cast, and a null has the empty text where the lambda joins it to a text, and none where it joins
    /// it to the array. <c>ArrayKeyTextTests</c> of the kernel's tests holds every group of every kind of operand.
    /// </summary>
    [TestMethod]
    public void In_the_marker_the_key_is_the_text_of_the_query()
    {
        using var context = Leaving.Context(Wired, Declared(pg => pg.BTree(x => x.Id, name: "ix")));
        foreach (var (key, written, query) in new (Expression<Func<Shelf, string>>, string, string)[]
                 {
                     (x => x.Title + x.Tags, "(\"Title\" || \"Tags\")", "\"Title\" || \"Tags\""),
                     (x => x.Tags + x.Nick, "(\"Tags\" || \"Nick\")", "\"Tags\" || \"Nick\""),
                     (x => x.Tags + x.Place, "(\"Tags\" || \"Place\")", "\"Tags\" || \"Place\""),
                     (x => x.Title + x.Nick + x.Tags, "((\"Title\" || coalesce(\"Nick\", '')) || \"Tags\")", "\"Title\" || COALESCE(\"Nick\", '') || \"Tags\""),
                     (x => x.Title + x.Tags + x.Nick, "((\"Title\" || \"Tags\") || coalesce(\"Nick\", ''))", "\"Title\" || \"Tags\" || COALESCE(\"Nick\", '')"),
                     (x => x.Tags + x.Title + x.Nick, "((\"Tags\" || \"Title\") || \"Nick\")", "\"Tags\" || \"Title\" || \"Nick\""),
                     (x => x.Title + x.Tags + x.Number, "((\"Title\" || \"Tags\") || \"Number\"::text)", "\"Title\" || \"Tags\" || \"Number\"::text"),
                     (x => x.Tags + (x.Number + x.Title), "((\"Tags\" || \"Number\"::text) || \"Title\")", "\"Tags\" || \"Number\"::text || \"Title\""),
                     (x => x.Title + x.Tags + x.Short, "((\"Title\" || \"Tags\") || \"Short\")", "\"Title\" || \"Tags\" || \"Short\""),
                     (x => x.Tags + (x.Title + x.Short), "((\"Tags\" || \"Title\") || \"Short\")", "\"Tags\" || \"Title\" || \"Short\""),
                     (x => x.Title + (x.MaybeTags ?? x.Tags), "(\"Title\" || coalesce(\"MaybeTags\", \"Tags\"))", "\"Title\" || COALESCE(\"MaybeTags\", \"Tags\")"),
                     // A cast to an interface is one to a text in the query, and in the key where the column can be null (#805).
                     (x => (IEnumerable<string>?)x.MaybeTags + x.Title, "(coalesce(\"MaybeTags\"::text, '') || \"Title\")", "COALESCE(\"MaybeTags\"::text, '') || \"Title\""),
                     (x => (IList<string>?)x.MaybeTags + x.Nick, "(coalesce(\"MaybeTags\"::text, '') || coalesce(\"Nick\", ''))", "COALESCE(\"MaybeTags\"::text, '') || COALESCE(\"Nick\", '')"),
                     (x => x.Title + (IEnumerable<string>?)x.MaybeTags, "(\"Title\" || coalesce(\"MaybeTags\"::text, ''))", "\"Title\" || COALESCE(\"MaybeTags\"::text, '')"),
                     (x => "a" + (IEnumerable<string>?)x.MaybeTags, "('a' || coalesce(\"MaybeTags\"::text, ''))", "'a' || COALESCE(\"MaybeTags\"::text, '')"),
                 })
        {
            StringAssert.Contains(Create(pg => pg.BTree(key.InMarker(), name: "ix")), $"({written}));", key.ToString());
            StringAssert.EndsWith(context.Set<Shelf>().OrderBy(key).Select(x => x.Id).ToQueryString().Replace("s.", "", StringComparison.Ordinal), "ORDER BY " + query, key.ToString());
        }
    }

    /// <summary>
    /// EF Core has no query for these, or one whose operator is its provider's to pick, and the marker makes none. What is in SQL by hand is taken.
    /// </summary>
    [TestMethod]
    public void Where_no_query_is_known_the_marker_takes_no_key()
    {
        string? none = null;
        foreach (var key in new Expression<Func<Shelf, string>>[]
                 {
                     x => x.Tags + "a", x => "a" + (x.Tags + x.Title), x => x.Tags + none, x => x.Number + (x.Tags + x.Title), x => x.Title + (x.Tags + x.Nick), x => x.Data + x.Title + x.Tags, x => x.Tags + x.Title + x.Short,
                     x => (object)(x.Tags + x.Title) + x.Title, x => x.Title + (object)(x.Title + x.Tags), x => x.Title + (object?)none + x.Tags, x => x.Number + none + x.Title + x.Tags,
                 })
        {
            StringAssert.EndsWith(Refused(key.InMarker()),
                "Sql.Unchecked(…) makes a key what the same lambda is in an EF Core query, and SchemaKit knows of no such query for this one. Write the key as SQL with the properties' paths, Sql.Raw<string>(\"… {Name} …\").");
            // It is no way out there, and is not named.
            Assert.DoesNotContain("Or put Sql.Unchecked", Refused(key), key.ToString());
        }

        StringAssert.Contains(Create(pg => pg.BTree(x => Sql.Raw<string>("{Tags} || {Title} || {Short}"), name: "ix")), "(\"Tags\" || \"Title\" || \"Short\")");
    }

    /// <summary>
    /// What <c>preview.7</c> built stays where the query has the same text, and is dropped and created once where it had another. EF Core's query was served by
    /// none of those.
    /// </summary>
    [TestMethod]
    public void The_key_preview_7_stored_is_kept_in_the_marker_where_the_query_has_its_text()
    {
        CollectionAssert.AreEqual(Array.Empty<string>(), From("({Title} || {Tags})", x => Sql.Unchecked(x.Title + x.Tags)));
        CollectionAssert.AreEqual(Array.Empty<string>(), From("(({Tags} || {Title}) || {Short})", x => Sql.Raw<string>("(({Tags} || {Title}) || {Short})")));
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix;", "CREATE INDEX ix ON shelves (((\"Tags\" || \"Nick\")));", "back", "DROP INDEX ix;", "CREATE INDEX ix ON shelves (((\"Tags\" || coalesce(\"Nick\", ''))));" },
            From("({Tags} || coalesce({Nick}, ''))", x => Sql.Unchecked(x.Tags + x.Nick)));
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix;", "CREATE INDEX ix ON shelves ((((\"Title\" || \"Number\"::text) || \"Tags\")));", "back", "DROP INDEX ix;", "CREATE INDEX ix ON shelves ((((\"Title\" || \"Number\") || \"Tags\")));" },
            From("(({Title} || {Number}) || {Tags})", x => Sql.Unchecked(x.Title + x.Number + x.Tags)));

        static string[] From(string stored, Expression<Func<Shelf, string>> key)
        {
            using var before = Leaving.Context(Wired, _ => { });
            var snapshot = before.GetServiceOf<IModelRuntimeInitializer>().Initialize(Leaving.Written(Wired, Declared(pg => pg.BTree(x => x.Id, name: "ix").Map(index => index with { Keys = [new BTreeKey(new KeyTarget.Template(SqlTemplate.FromPlaceholders(stored)))] }))), designTime: true, validationLogger: null).GetRelationalModel();
            using var now = Leaving.Context(Wired, Declared(pg => pg.BTree(key, name: "ix")));
            var (up, down) = (now.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(snapshot, Leaving.Own(now)).Sql(), now.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(Leaving.Own(now), snapshot).Sql());
            return [.. up, .. down.Count == 0 ? (string[])[] : ["back", .. down]];
        }
    }

    /// <summary>By the column and not by the C# type: these are no array to PostgreSQL. A <c>byte[]</c> stays as #705 decided.</summary>
    [TestMethod]
    public void What_is_no_array_in_its_column_is_taken()
    {
        foreach (var key in new Expression<Func<Shelf, string>>[] { x => x.Title + x.Data, x => x.Data + "a", x => x.Title + (x.Named ?? x.Data), x => x.Title + x.Spans, x => x.Title + Sql.Raw<string[]>("{Tags}"), x => x.Title + (Sql.Unchecked(x.MaybeTags) ?? Sql.Raw<string[]>("{Tags}")) })
            StringAssert.StartsWith(Create(pg => pg.BTree(key, name: "ix")), "CREATE INDEX ix ON shelves", key.ToString());

        // A list in a jsonb beside SQL written by hand is as little one, in the marker and outside it.
        foreach (var (key, written) in new (Expression<Func<Shelf, string>>, string)[]
                 {
                     (x => x.Title + (x.Points ?? Sql.Raw<List<ShelfPoint>>("'[]'::jsonb")), "(\"Title\" || coalesce(coalesce(\"Points\", ('[]'::jsonb))::text, ''))"),
                     (x => x.Title + (x.Corners ?? Sql.Raw<ShelfPoint[]>("'[]'::jsonb")), "(\"Title\" || coalesce(coalesce(\"Corners\", ('[]'::jsonb))::text, ''))"),
                 })
        foreach (var each in new[] { key, key.InMarker() })
            StringAssert.Contains(Create(pg => pg.BTree(each, name: "ix")), written, each.ToString());

        // SQL by hand is whatever it says, whichever type the lambda gives it, and is written as it was.
        StringAssert.Contains(Create(pg => pg.BTree(x => x.Title + Sql.Raw<string[]>("to_jsonb({Tags})"), name: "ix")), "(\"Title\" || coalesce((to_jsonb(\"Tags\"))::text, ''))");
    }

    /// <summary>A list in a document is JSON to PostgreSQL. It is stored through a converter, which no key joins, and the marker does not lift that.</summary>
    [TestMethod]
    public void A_list_of_a_document_is_refused_for_its_converter()
        => StringAssert.Contains(Refused(x => Sql.Unchecked(x.Title + x.Paper.Marks)), "'Paper.Marks' is stored through a value converter");

    /// <summary>A condition is refused for its text where it is written (#518), and the marker does not lift that.</summary>
    [TestMethod]
    public void A_condition_that_joins_an_array_is_refused_in_the_marker_too()
    {
        StringAssert.Contains(Refused(pg => pg.BTree(x => x.Id, where: x => Sql.Unchecked(x.Title + x.Tags) == "a", name: "ix"), "the condition"), "Tags");
        StringAssert.Contains(Refused(pg => pg.BTree(x => x.Id, where: x => Sql.Unchecked(x.Title + (Array)x.Tags) == "a", name: "ix"), "the condition"), "Tags");
    }
}
