using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What EF Core's query casts to a text in a concatenation and a key left without one: a number beside a <c>string</c> member that is
/// stated <c>json</c>, which PostgreSQL rejected (issue 747), and what the lambda casts to <c>object</c> itself, which it joined by an operator
/// of the type's own (issue 757). The key has the cast where the server makes something else without it, and nowhere else.
/// <c>ArrayKeyGridLiveTests</c> and <c>CastInTheQueryKeyLiveTests</c> ask the server.
/// </summary>
[TestClass]
public sealed class CastInTheQueryKeyTests
{
    /// <summary>The key inside <c>Sql.Unchecked</c>, outside which a cast to <c>object</c> by hand is refused (#763).</summary>
    private static string Key(Expression<Func<Satchel, string>> key) => Unmarked(key.InMarker());

    private static string Unmarked(Expression<Func<Satchel, string>> key)
    {
        using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix")]);
        return context.Key("ix")[2..^2];
    }

    private static void Hold(params (Expression<Func<Satchel, string>> Key, string Written)[] rows)
    {
        foreach (var (key, written) in rows) Assert.AreEqual(written, Key(key), key.ToString());
    }

    /// <summary>The key's text beside the one the query orders by, whose every operand has its table's alias and which has no parentheses around two joined.</summary>
    private static void HoldAsTheQuery(params (Expression<Func<Satchel, string>> Key, string Written, string Query)[] rows)
    {
        using var context = new SatchelContext(_ => []);
        foreach (var (key, written, query) in rows)
        {
            Assert.AreEqual(written, Key(key), key.ToString());
            StringAssert.EndsWith(context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToQueryString().Replace("s.\"", "\"", StringComparison.Ordinal), "ORDER BY " + query, key.ToString());
        }
    }

    private const string J = "(\"Papers\" -> 'J')", K = "(\"Papers\" -> 'K')";

    [TestMethod]
    public void A_number_beside_a_member_read_as_JSON_has_the_cast_of_the_query()
    {
        const char letter = '9';
        HoldAsTheQuery(
            (x => x.Total + x.Papers.J, $"\"Total\"::text || {J}", $"\"Total\"::text || {J}"),
            (x => x.Papers.J + x.Total, $"{J} || \"Total\"::text", $"{J} || \"Total\"::text"),
            (x => x.Papers.J + x.Total + x.Code, $"({J} || \"Total\"::text) || \"Code\"", $"{J} || \"Total\"::text || \"Code\""),
            (x => x.Total + (x.Papers.K + x.Code), $"(\"Total\"::text || {K}) || \"Code\"", $"\"Total\"::text || {K} || \"Code\""),
            (x => x.Total + x.Papers.Slip.J, "\"Total\"::text || (\"Papers\" #> '{Slip,J}')", "\"Total\"::text || (\"Papers\" #> '{Slip,J}')"),
            (x => x.Papers.J + 7, $"{J} || 7::text", $"{J} || 7::text"),
            (x => x.Papers.J + letter, $"{J} || '9'::text", $"{J} || '9'::text"),
            (x => x.Papers.J + (object)"1", $"{J} || '1'::text", $"{J} || '1'::text"),
            // Two of them, and one and a literal, are merged ahead of the number.
            (x => x.Papers.J + x.Papers.K + x.Total, $"({J} || {K}) || \"Total\"::text", $"{J} || {K} || \"Total\"::text"),
            (x => "1" + (x.Papers.J + x.Total), $"('1' || {J}) || \"Total\"::text", $"'1' || {J} || \"Total\"::text"),
            // And one and a JsonDocument, on either side of it. That the member states no length is what says whose type the two have.
            (x => x.Papers.J + x.Sheet + x.Total, $"({J} || \"Sheet\") || \"Total\"::text", $"{J} || \"Sheet\" || \"Total\"::text"),
            (x => x.Total + (x.Papers.J + x.Sheet), $"(\"Total\"::text || {J}) || \"Sheet\"", $"\"Total\"::text || {J} || \"Sheet\""),
            // The query has the text as an element of the array too (#727), and in front of an ltree with a dot.
            (x => x.Total + x.Papers.J + x.Tags, $"(\"Total\"::text || {J}) || \"Tags\"", $"\"Total\"::text || {J} || \"Tags\""),
            (x => x.Papers.J + x.Total + x.Path, $"({J} || \"Total\"::text) || \"Path\"", $"{J} || \"Total\"::text || \"Path\""));
    }

    /// <summary>
    /// Beside a text the server makes one of the number by itself. A member that can be null is rejected, in the query too, and one
    /// that states another type is read as a text.
    /// </summary>
    [TestMethod]
    public void A_number_beside_anything_else_is_written_as_it_was()
        => Hold(
            (x => x.Code + x.Papers.J + x.Total, $"(\"Code\" || {J}) || \"Total\""),
            (x => x.Papers.J + (x.Code + x.Total), $"({J} || \"Code\") || \"Total\""),
            (x => x.Total + x.Papers.Plain, "\"Total\" || (\"Papers\" ->> 'Plain')"),
            (x => x.Total + x.Papers.Xml, "\"Total\" || (\"Papers\" ->> 'Xml')"),
            (x => x.Count + x.Papers.J, $"coalesce(\"Count\"::text, '') || {J}"),
            (x => x.Total + x.Papers.Nj, "\"Total\" || coalesce((\"Papers\" -> 'Nj'), '')"),
            (x => x.Papers.Nj + x.Total, "coalesce((\"Papers\" -> 'Nj'), '') || \"Total\""),
            (x => x.Papers.Nj + x.Sheet + x.Total, "(coalesce((\"Papers\" -> 'Nj'), '') || \"Sheet\") || \"Total\""),
            (x => x.Total + x.Doc, "\"Total\"::text || \"Doc\""),
            (x => x.Doc + x.Total, "\"Doc\"::text || \"Total\""));

    /// <summary>A string in a <c>jsonb</c>, wherever it stands in the chain, and beside a literal, which took its type.</summary>
    [TestMethod]
    public void A_string_the_lambda_casts_to_object_is_the_text_the_query_joins()
        => HoldAsTheQuery(
            (x => x.Doc + (object)x.Doc, "\"Doc\" || \"Doc\"::text", "\"Doc\" || \"Doc\"::text"),
            (x => (object)x.Doc + x.Doc, "\"Doc\"::text || \"Doc\"", "\"Doc\"::text || \"Doc\""),
            (x => (object)x.Doc + "1", "\"Doc\"::text || '1'", "\"Doc\"::text || '1'"),
            (x => "1" + (object)x.Doc, "'1' || \"Doc\"::text", "'1' || \"Doc\"::text"),
            (x => "1" + (object)x.Doc + x.Code, "('1' || \"Doc\"::text) || \"Code\"", "'1' || \"Doc\"::text || \"Code\""),
            (x => x.Doc + x.Doc + (object)x.Doc, "(\"Doc\" || \"Doc\") || \"Doc\"::text", "\"Doc\" || \"Doc\" || \"Doc\"::text"),
            (x => x.Doc + "1" + (object)x.Doc + x.Code, "((\"Doc\" || '1') || \"Doc\"::text) || \"Code\"", "\"Doc\" || '1' || \"Doc\"::text || \"Code\""),
            // A member read as JSON, and one beside a string in another type.
            (x => (object)x.Papers.J + "1", $"{J}::text || '1'", "CAST(\"Papers\" -> 'J' AS text) || '1'"),
            (x => x.Papers.J + (object)x.Papers.K, $"{J} || {K}::text", $"{J} || CAST(\"Papers\" -> 'K' AS text)"),
            (x => x.Papers.J + (object)x.Page, $"{J} || \"Page\"::text", $"{J} || \"Page\"::text"),
            (x => (object)x.Page + x.Papers.J, $"\"Page\"::text || {J}", $"\"Page\"::text || {J}"),
            // Of a ??, the whole.
            (x => (object)(x.MaybeDoc ?? x.Doc) + "1", "coalesce(\"MaybeDoc\", \"Doc\")::text || '1'", "COALESCE(\"MaybeDoc\", \"Doc\")::text || '1'"));

    /// <summary>
    /// The compiler writes no conversion of a class that the lambda does not state, so <c>x.Doc + x.Sheet</c> is merged in the query (#688)
    /// and <c>x.Doc + (object)x.Sheet</c> is not.
    /// </summary>
    [TestMethod]
    public void A_class_the_lambda_casts_to_object_is_the_text_the_query_joins()
        => HoldAsTheQuery(
            (x => x.Doc + (object)x.Sheet, "\"Doc\" || \"Sheet\"::text", "\"Doc\" || \"Sheet\"::text"),
            (x => (object)x.Sheet + x.Doc, "\"Sheet\"::text || \"Doc\"", "\"Sheet\"::text || \"Doc\""),
            (x => x.Doc + x.Sheet, "\"Doc\" || \"Sheet\"", "\"Doc\" || \"Sheet\""),
            (x => x.Papers.J + (object)x.Data, $"{J} || \"Data\"::text", $"{J} || \"Data\"::text"),
            (x => x.Papers.J + (object)x.Pairs, $"{J} || \"Pairs\"::text", $"{J} || \"Pairs\"::text"),
            (x => (object)x.Data + x.Doc + x.Tags, "(\"Data\"::text || \"Doc\") || \"Tags\"", "\"Data\"::text || \"Doc\" || \"Tags\""));

    /// <summary>A text beside an <c>ltree</c> is joined with a dot, so the cast is there beside a text too, and what stands beside it is cast as beside any text.</summary>
    [TestMethod]
    public void An_ltree_the_lambda_casts_to_object_is_the_text_the_query_joins()
        => HoldAsTheQuery(
            (x => x.Code + (object)x.Path, "\"Code\" || \"Path\"::text", "\"Code\" || \"Path\"::text"),
            (x => (object)x.Path + x.Code, "\"Path\"::text || \"Code\"", "\"Path\"::text || \"Code\""),
            (x => (object)x.Path + "1", "\"Path\"::text || '1'", "\"Path\"::text || '1'"),
            (x => x.Path + (object)x.Path, "\"Path\" || \"Path\"::text", "\"Path\" || \"Path\"::text"),
            (x => x.Path + x.Code + (object)x.Doc, "(\"Path\" || \"Code\") || \"Doc\"::text", "\"Path\" || \"Code\" || \"Doc\"::text"),
            (x => x.Total + ((object)x.Path + x.Code), "(\"Total\" || \"Path\"::text) || \"Code\"", "\"Total\"::text || \"Path\"::text || \"Code\""),
            (x => x.Page + x.Total + (object)x.Path, "(\"Page\"::text || \"Total\") || \"Path\"::text", "\"Page\" || \"Total\"::text || \"Path\"::text"));

    /// <summary>
    /// A character beside a string in a <c>jsonb</c> took the column's type, and a value behind two that are merged was merged with them or rejected (issue 768).
    /// </summary>
    [TestMethod]
    public void A_value_beside_merged_jsonb_has_the_cast_of_the_query()
    {
        const char letter = '9';
        HoldAsTheQuery(
            (x => x.Doc + letter, "\"Doc\" || '9'::text", "\"Doc\" || '9'::text"),
            (x => letter + x.Doc, "'9'::text || \"Doc\"", "'9'::text || \"Doc\""),
            (x => x.Doc + letter + x.Code, "(\"Doc\" || '9'::text) || \"Code\"", "\"Doc\" || '9'::text || \"Code\""),
            (x => (x.MaybeDoc ?? x.Doc) + letter, "coalesce(\"MaybeDoc\", \"Doc\") || '9'::text", "COALESCE(\"MaybeDoc\", \"Doc\") || '9'::text"),
            (x => x.Doc + x.Doc + x.Body, "(\"Doc\" || \"Doc\") || \"Body\"::text", "\"Doc\" || \"Doc\" || \"Body\"::text"),
            (x => x.Doc + x.Doc + x.Total, "(\"Doc\" || \"Doc\") || \"Total\"::text", "\"Doc\" || \"Doc\" || \"Total\"::text"),
            (x => "1" + x.Doc + x.Total, "('1' || \"Doc\") || \"Total\"::text", "'1' || \"Doc\" || \"Total\"::text"),
            // Whatever stands between them.
            (x => x.Doc + x.Sheet + x.Total, "(\"Doc\" || \"Sheet\") || \"Total\"::text", "\"Doc\" || \"Sheet\" || \"Total\"::text"),
            (x => x.Doc + "1" + x.Total, "(\"Doc\" || '1') || \"Total\"::text", "\"Doc\" || '1' || \"Total\"::text"),
            // A text the lambda casts to object, which had no cast while what stands behind it got one: [1, 1]5 for 1 and for [1].
            (x => x.Doc + (object)"1", "\"Doc\" || '1'::text", "\"Doc\" || '1'::text"),
            (x => (object)"1" + x.Doc, "'1'::text || \"Doc\"", "'1'::text || \"Doc\""),
            (x => x.Doc + (object)"1" + x.Total, "(\"Doc\" || '1'::text) || \"Total\"", "\"Doc\" || '1'::text || \"Total\"::text"),
            (x => x.Doc + (object)"1" + letter, "(\"Doc\" || '1'::text) || '9'", "\"Doc\" || '1'::text || '9'::text"),
            (x => x.Doc + (object)"1" + (object)x.Path, "(\"Doc\" || '1'::text) || \"Path\"::text", "\"Doc\" || '1'::text || \"Path\"::text"));

        // The same as the object it is held in, which the query sends as a text.
        object one = "1";
        Hold(
            (x => x.Doc + one, "\"Doc\" || '1'::text"),
            (x => x.Doc + one + x.Total, "(\"Doc\" || '1'::text) || \"Total\""),
            (x => x.Doc + one + (object)x.Path, "(\"Doc\" || '1'::text) || \"Path\"::text"),
            (x => x.Papers.J + one, $"{J} || '1'::text"),
            (x => x.Code + one, "\"Code\" || '1'"));

        // Beside a text, and where an older rule has cast one of the two. With an ltree or an array in the key it is left as it was.
        Hold(
            (x => x.Code + letter + x.Doc, "(\"Code\" || '9') || \"Doc\""),
            (x => x.Code + x.Doc + letter, "(\"Code\" || \"Doc\") || '9'"),
            (x => x.Doc + (x.Total + x.Code), "(\"Doc\"::text || \"Total\") || \"Code\""),
            (x => x.Page + letter, "\"Page\" || '9'"),
            (x => x.Doc + x.Doc + x.Total + x.Path, "((\"Doc\" || \"Doc\") || \"Total\") || \"Path\""),
            (x => x.Doc + letter + x.Tags, "(\"Doc\" || '9') || \"Tags\""),
            (x => x.Code + x.Path + x.Total, "(\"Code\" || \"Path\") || \"Total\""));
    }

    /// <summary>
    /// Two joined that the lambda converts as one have a cast in the query that no key has a place for (issue 781). Such a key is written as it was: with
    /// the query's cast of the number alone, one the server had rejected was an index over <c>[1, 1, 1]5</c> for <c>1</c> and for <c>[1]</c>.
    /// </summary>
    [TestMethod]
    public void Two_the_lambda_converts_as_one_leave_the_key_as_it_was()
    {
        const char letter = '9';
        Hold(
            (x => "1" + (object)(x.Doc + x.Doc) + x.Total, "(('1' || \"Doc\") || \"Doc\") || \"Total\""),
            (x => (object)(x.Doc + x.Doc) + x.Doc + letter, "((\"Doc\" || \"Doc\") || \"Doc\") || '9'"),
            (x => (object)(x.Doc + x.Doc) + "1", "(\"Doc\" || \"Doc\") || '1'"),
            (x => (object)(x.Path + x.Code) + "a" + (object)x.Path, "((\"Path\" || \"Code\") || 'a') || \"Path\""),
            // Two that are a text to the query have no cast there.
            (x => (object)(x.Code + x.Doc) + "a" + (object)x.Path, "((\"Code\" || \"Doc\") || 'a') || \"Path\"::text"));
    }

    /// <summary>
    /// A record. With a captured null the query has the cast, <c>"Path"::text || ''</c>, and with the null written into the lambda it has none, where
    /// C# and the value are the same. Both are one lambda here, whose captured values are constants, so the index of the second serves no query. Accepted by the maintainer on 2026-12-28.
    /// </summary>
    [TestMethod]
    public void A_null_written_into_the_lambda_is_the_one_it_captured()
    {
        string? none = null;
        HoldAsTheQuery((x => (object)x.Path + none, "\"Path\"::text || ''", "\"Path\"::text || ''"), (x => (object)x.Path + null, "\"Path\"::text || ''", "\"Path\" || ''"));
    }

    /// <summary>
    /// A key that moves for one of these has every cast it needs to be the query's, with an <c>ltree</c> in it too, and of a domain, whose type is not
    /// known. A domain the lambda converts moves a key by itself (issue 769), and is cast beside a text too, which one over an <c>ltree</c> is joined to with a dot.
    /// </summary>
    [TestMethod]
    public void A_key_that_moves_has_every_cast_of_the_query()
    {
        HoldAsTheQuery(
            (x => x.Doc + x.Doc + x.Body + (object)x.Doc, "((\"Doc\" || \"Doc\") || \"Body\"::text) || \"Doc\"", "\"Doc\" || \"Doc\" || \"Body\"::text || \"Doc\"::text"),
            (x => x.Path + (object)x.Path + x.Total, "(\"Path\" || \"Path\"::text) || \"Total\"::text", "\"Path\" || \"Path\"::text || \"Total\"::text"));

        foreach (var (doc, key, written) in new (string, Expression<Func<Paper, string>>, string)[]
                 {
                     ("jsonb", x => x.Code + (object)x.Other, "({Code} || {Other}::text)"), ("jsonb", x => (object)x.Other + x.Code, "({Other}::text || {Code})"), ("jsonb", x => (object)x.Other + "1", "({Other}::text || '1')"), ("jsonb", x => x.Code + (object)x.Other + (object)x.Doc, "(({Code} || {Other}::text) || {Doc})"),
                     // One that can be null is a text already, an ltree as well.
                     ("jsonb", x => x.Code + (object?)x.Maybe + (object)x.Other, "(({Code} || coalesce({Maybe}::text, '')) || {Other}::text)"),
                     ("jsonb", x => x.Doc + (object)x.Doc + (object)x.Other, "(({Doc} || {Doc}::text) || {Other}::text)"), ("jsonb", x => (object)x.Other + (x.Doc + (object)x.Doc), "(({Other}::text || {Doc}) || {Doc})"),
                     ("jsonb", x => (object)x.Other + ("1" + (object)x.Doc) + x.Code, "((({Other}::text || '1') || {Doc}) || {Code})"), ("jsonb", x => "1" + (object)x.Doc + (object)x.Other, "(('1' || {Doc}::text) || {Other}::text)"),
                     // One nobody converted has no cast in the query, and none here.
                     ("jsonb", x => x.Code + x.Other, "({Code} || {Other})"), ("jsonb", x => x.Other + "1", "({Other} || '1')"),
                     // Of what stands beside one of no known type as well, which may be a jsonb and merge it.
                     ("ltree", x => x.Other + x.Total + (object)x.Doc, "(({Other} || {Total}::text) || {Doc}::text)"), ("ltree", x => x.Total + x.Other + (object)x.Doc, "(({Total}::text || {Other}) || {Doc}::text)"),
                     ("ltree", x => (object)x.Other + (x.Code + (object)x.Doc), "(({Other}::text || {Code}) || {Doc}::text)"),
                 })
        {
            using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), m => m.Entity<Paper>(paper =>
            {
                paper.Property(x => x.Doc).HasColumnType(doc);
                paper.Property(x => x.Other).HasColumnType("ext.branch");
                paper.Property(x => x.Maybe).HasColumnType("ltree");
                paper.DeclarePostgres(pg => [pg.BTree(key.InMarker(), name: "ix")]);
            }));
            Assert.AreEqual(written, ((KeyTarget.Template)((PgIndex.BTree)context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Paper))!.FindDeclaration<PgIndex>("ix")!).Keys[0].Target).Sql.ToString(), key.ToString());
        }
    }

    public enum Mood
    {
        Calm,
        Loud,
    }

    public sealed class Letter
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public Mood Mood { get; set; }
    }

    /// <summary>An enum's type is not known either, and is taken outside <c>Sql.Unchecked</c>: beside a text it has no cast, as before.</summary>
    [TestMethod]
    public void An_enum_beside_a_text_is_written_as_it_was()
    {
        using var context = Leaving.Context(
            options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit().MapEnum<Mood>("mood")),
            m => m.Entity<Letter>().DeclarePostgres(pg => [pg.BTree(x => x.Code + x.Mood, name: "ix")]));
        Assert.AreEqual("({Code} || {Mood})", ((KeyTarget.Template)((PgIndex.BTree)context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Letter))!.FindDeclaration<PgIndex>("ix")!).Keys[0].Target).Sql.ToString());
    }

    /// <summary>
    /// <c>Sql.Unchecked</c> is taken out of a lambda ahead of every rule that writes something, so a key has the casts of the query wherever the marker
    /// stands (#715). What it is around is what may be converted to <c>object</c> by hand (#763).
    /// </summary>
    [TestMethod]
    public void A_key_has_the_casts_it_has_wherever_the_marker_stands()
    {
        foreach (var (key, written) in new (Expression<Func<Satchel, string>>, string)[]
                 {
                     (x => Sql.Unchecked(x.Doc + (object)x.Doc), "\"Doc\" || \"Doc\"::text"),
                     (x => x.Doc + Sql.Unchecked((object)x.Doc), "\"Doc\" || \"Doc\"::text"),
                     (x => Sql.Unchecked(x.Total) + x.Papers.J, $"\"Total\"::text || {J}"),
                     (x => x.Total + x.Papers.J, $"\"Total\"::text || {J}"),
                     (x => x.Doc + x.Sheet, "\"Doc\" || \"Sheet\""),
                     (x => Sql.Unchecked(x.Doc) + Sql.Unchecked(x.Sheet), "\"Doc\" || \"Sheet\""),
                 })
            Assert.AreEqual(written, Unmarked(key), key.ToString());

        foreach (var key in new Expression<Func<Satchel, string>>[] { x => x.Doc + (object)x.Doc, x => x.Doc + (object)Sql.Unchecked(x.Doc), x => (object)(x.Doc + x.Doc) + "1", x => (object)Sql.Unchecked(x.Doc + x.Doc) + "1", x => x.Code + (object)x.Code })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Unmarked(key), key.ToString()).Message, "converts what a + joins to object. ");
    }

    /// <summary>
    /// PostgreSQL's planner takes these for the query's expression, so none is written otherwise than it was: beside a text, beside what has
    /// a cast itself, and an <c>xml</c> beside a literal, which has no <c>||</c> of its own.
    /// </summary>
    [TestMethod]
    public void Where_the_server_makes_the_same_of_it_there_is_no_cast()
        => Hold(
            (x => x.Code + (object)x.Doc, "\"Code\" || \"Doc\""),
            (x => (object)x.Doc + x.Code, "\"Doc\" || \"Code\""),
            (x => (object)x.Doc + ((object)x.Doc + x.Code), "(\"Doc\"::text || \"Doc\") || \"Code\""),
            (x => (object)x.Doc + x.MaybeDoc, "\"Doc\" || coalesce(\"MaybeDoc\"::text, '')"),
            (x => x.Data + ((object)x.Doc + x.Code), "(\"Data\"::text || \"Doc\") || \"Code\""),
            (x => (object)x.Doc + (x.Total + x.Code), "(\"Doc\"::text || \"Total\") || \"Code\""),
            (x => (object)x.Page + "1", "\"Page\" || '1'"),
            (x => "1" + (object)x.Page + (object)x.Doc, "('1' || \"Page\") || \"Doc\""),
            (x => (object)x.Data + x.Code, "\"Data\" || \"Code\""),
            // One read as a text is the element of an array, and is joined with a dot, as it is.
            (x => x.Code + x.Tags + (object)x.Papers.Xml, "(\"Code\" || \"Tags\") || (\"Papers\" ->> 'Xml')"),
            (x => (object)x.Papers.Xml + x.Path, "(\"Papers\" ->> 'Xml') || \"Path\""));

    /// <summary>
    /// Behind an array the query has the text as one element more. The text of an array itself is no key (42P17), so one the lambda casts
    /// leaves the whole as it was: with a cast behind it the server took an array the query does not have.
    /// </summary>
    [TestMethod]
    public void An_array_the_lambda_casts_to_object_leaves_the_key_as_it_was()
        => Hold(
            (x => x.Code + x.Tags + (object)x.Doc, "(\"Code\" || \"Tags\") || \"Doc\"::text"),
            // The query over an hstore joins no text to it, and the server rejects the key as before (#727).
            (x => x.Pairs + ((object)x.Page + x.Code) + x.Tags, "((\"Pairs\" || \"Page\") || \"Code\") || \"Tags\""),
            (x => x.Code + (object)x.Tags, "\"Code\" || \"Tags\""),
            (x => x.Code + (object)x.Tags + (object)x.Doc, "(\"Code\" || \"Tags\") || \"Doc\""),
            (x => x.Code + (object)x.Path + (object)x.Tags, "(\"Code\" || \"Path\") || \"Tags\""));

    /// <summary>A condition is refused or cast by rules of its own, and no text of one moved (#688).</summary>
    [TestMethod]
    public void A_condition_is_written_as_it_was()
    {
        foreach (var (where, written) in new (Expression<Func<Satchel, bool>>, string)[]
                 {
                     (x => x.Total + ((object)x.Path + x.Code) == "a", "((\"Total\" || \"Path\") || \"Code\") = 'a'"),
                     (x => x.Code + (object)x.Doc == "a", "(\"Code\" || \"Doc\") = 'a'"),
                     (x => (object)x.Page + x.Page + x.Code == "a", "((\"Page\"::text || \"Page\") || \"Code\") = 'a'"),
                 })
        {
            using var context = new SatchelContext(pg => [pg.BTree(x => x.Id, where: where.InMarker(), name: "ix")]);
            StringAssert.EndsWith(context.Statements().Single(sql => sql.Contains("INDEX ix ", StringComparison.Ordinal)), $" WHERE {written};", where.ToString());
        }

        foreach (var where in new Expression<Func<Satchel, bool>>[] { x => (object)x.Doc + "1" == "a", x => x.Doc + (object)x.Doc == "a", x => x.Total + x.Papers.J == "a", x => x.Code + (object)x.Path == "a" })
        {
            using var context = new SatchelContext(pg => [pg.BTree(x => x.Id, where: where.InMarker(), name: "ix")]);
            Assert.ThrowsExactly<NotSupportedException>(() => _ = context.Model, where.ToString());
        }
    }

    /// <summary>
    /// A snapshot holds the text of a former version. It is read, and the next migration drops the index and creates it, once; the way
    /// back creates what was there.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_the_text_as_it_was_is_rebuilt_once()
    {
        static PgIndex As(PgIndex.BTree index, string stored) => index with { Keys = [new BTreeKey(new KeyTarget.Template(SqlTemplate.FromPlaceholders(stored)))] };

        using var before = new SatchelContext(pg => [pg.Unique(x => x.Id, name: "ix_doc").Map(index => (PgIndex.BTree)As(index, "({Doc} || {Doc})")), pg.BTree(x => x.Id, name: "ix_sum").Map(index => (PgIndex.BTree)As(index, "({Total} || {Papers.J})"))]);
        using var now = new SatchelContext(pg => [pg.Unique(x => Sql.Unchecked(x.Doc + (object)x.Doc), name: "ix_doc"), pg.BTree(x => x.Total + x.Papers.J, name: "ix_sum")]);

        static IRelationalModel Snapshot(DbContext context)
            => context.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Written(context).Model, designTime: true, validationLogger: null).GetRelationalModel();

        var differ = now.GetService<IMigrationsModelDiffer>();
        CollectionAssert.AreEquivalent(
            new[] { "DROP INDEX ix_doc;", "DROP INDEX ix_sum;", "CREATE UNIQUE INDEX ix_doc ON satchels (((\"Doc\" || \"Doc\"::text)));", $"CREATE INDEX ix_sum ON satchels (((\"Total\"::text || {J})));" },
            differ.GetDifferences(Snapshot(before), now.Relational()).Sql());
        CollectionAssert.AreEquivalent(
            new[] { "DROP INDEX ix_doc;", "DROP INDEX ix_sum;", "CREATE UNIQUE INDEX ix_doc ON satchels (((\"Doc\" || \"Doc\")));", $"CREATE INDEX ix_sum ON satchels (((\"Total\" || {J})));" },
            differ.GetDifferences(now.Relational(), Snapshot(before)).Sql());

        Assert.IsEmpty(differ.GetDifferences(Snapshot(now), now.Relational()));
        Assert.IsEmpty(differ.GetDifferences(now.Relational(), Snapshot(now)));

        // A ?? over such a pair is dropped and created too, and PostgreSQL rejects the create, as it does the query: a jsonb and a text have no type
        // in common (CastInTheQueryKeyLiveTests). The snapshot's index was one over merged JSON.
        const char letter = '9';
        using var merged = new SatchelContext(pg => [pg.BTree(x => x.Id, name: "ix_either").Map(index => (PgIndex.BTree)As(index, "coalesce({MaybeDoc}, ({Doc} || '9'))"))]);
        using var either = new SatchelContext(pg => [pg.BTree(x => x.MaybeDoc ?? (x.Doc + letter), name: "ix_either")]);
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_either;", "CREATE INDEX ix_either ON satchels ((coalesce(\"MaybeDoc\", (\"Doc\" || '9'::text))));" },
            either.GetService<IMigrationsModelDiffer>().GetDifferences(Snapshot(merged), either.Relational()).Sql());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_either;", "CREATE INDEX ix_either ON satchels ((coalesce(\"MaybeDoc\", (\"Doc\" || '9'))));" },
            either.GetService<IMigrationsModelDiffer>().GetDifferences(either.Relational(), Snapshot(merged)).Sql());
    }
}
