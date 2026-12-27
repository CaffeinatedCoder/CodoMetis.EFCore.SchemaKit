using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A key that joins what is no string to C# and has a <c>||</c> of its own on the server (issue 705, decided by the
/// maintainer on 2026-12-26): it is cast to a text where the server would join it by that operator, and written as before
/// everywhere else. <c>ValueGridTests</c> holds one operand of every type, and <c>OwnOperatorKeyLiveTests</c> asks the server.
/// </summary>
[TestClass]
public sealed class OwnOperatorKeyTests
{
    private static string Key(Expression<Func<Satchel, string>> key)
    {
        using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix")]);
        return context.Key("ix")[2..^2];
    }

    private static void Hold(params (Expression<Func<Satchel, string>> Key, string Written)[] rows)
    {
        foreach (var (key, written) in rows) Assert.AreEqual(written, Key(key), key.ToString());
    }

    [TestMethod]
    public void Beside_a_literal_it_is_a_text()
    {
        var sign = 'x';
        string? none = null;
        Hold(
            (x => x.Body + "1", "\"Body\"::text || '1'"),
            (x => "1" + (x.Body + x.Code), "('1' || \"Body\"::text) || \"Code\""),
            (x => x.Data + "a", "\"Data\"::text || 'a'"),
            (x => "a" + x.Data, "'a' || \"Data\"::text"),
            (x => x.Data + (sign + x.Code), "(\"Data\"::text || 'x') || \"Code\""),
            // The empty string C# makes of a null is a literal too.
            (x => x.Data + none, "\"Data\"::text || ''"),
            (x => x.Bits + "1", "\"Bits\"::text || '1'"),
            (x => x.Words + "a", "\"Words\"::text || 'a'"),
            (x => x.Asked + "a", "\"Asked\"::text || 'a'"),
            (x => x.Pairs + "a", "\"Pairs\"::text || 'a'"),
            (x => (x.MaybeData ?? x.Data) + "a", "coalesce(\"MaybeData\", \"Data\")::text || 'a'"),
            // One that can be null is one already.
            (x => x.MaybeData + "a", "coalesce(\"MaybeData\"::text, '') || 'a'"));
    }

    /// <summary>A <c>jsonb</c> merges a string stored as one, and a member read as one; EF Core's query casts the <c>JsonElement</c> there as well.</summary>
    [TestMethod]
    public void Beside_a_string_that_is_stored_as_its_type_it_is_a_text()
        => Hold(
            (x => x.Body + x.Doc, "\"Body\"::text || \"Doc\""),
            (x => x.Doc + x.Body, "\"Doc\" || \"Body\"::text"),
            (x => x.Body + (x.Doc + x.Code), "(\"Body\"::text || \"Doc\") || \"Code\""),
            (x => x.Body + x.Papers.J, "\"Body\"::text || (\"Papers\" -> 'J')"),
            (x => x.Papers.K + x.Body, "(\"Papers\" -> 'K') || \"Body\"::text"),
            // Which the server takes for a text by itself, once that is one.
            (x => x.Body + x.MaybeDoc, "\"Body\" || coalesce(\"MaybeDoc\"::text, '')"),
            (x => x.Body + x.Papers.Plain, "\"Body\" || (\"Papers\" ->> 'Plain')"),
            (x => x.Body + x.Papers.Xml, "\"Body\" || (\"Papers\" ->> 'Xml')"));

    /// <summary>The four over a <c>byte[]</c> beside a text column serve EF Core's query, and what they are written as is what a snapshot has.</summary>
    [TestMethod]
    public void Beside_a_text_column_it_is_written_as_it_was()
        => Hold(
            (x => x.Data + x.Code, "\"Data\" || \"Code\""),
            (x => x.Code + x.Data, "\"Code\" || \"Data\""),
            (x => x.Data + (x.Total + x.Code), "(\"Data\"::text || \"Total\") || \"Code\""),
            (x => x.Code + x.Total + x.Data, "(\"Code\" || \"Total\") || \"Data\""),
            (x => x.Total + (x.Data + x.Code), "(\"Total\"::text || \"Data\") || \"Code\""),
            (x => x.Data + (x.Data + x.Code), "(\"Data\"::text || \"Data\") || \"Code\""),
            (x => x.Code + "a" + x.Data, "(\"Code\" || 'a') || \"Data\""),
            (x => x.Data + x.Nick, "\"Data\" || coalesce(\"Nick\", '')"),
            (x => x.Body + x.Code, "\"Body\" || \"Code\""),
            (x => x.Bits + x.Code, "\"Bits\" || \"Code\""),
            // SQL written by hand is whatever it says.
            (x => x.Data + Sql.Raw<string>("'\\x00'::bytea"), "\"Data\" || coalesce(('\\x00'::bytea), '')"));

    /// <summary>
    /// Bits joined to a literal of their two digits are the digits of the two texts, and a text behind them makes a text of
    /// that. Such a key held the lambda's text and served the query, so it is written as it was.
    /// </summary>
    [TestMethod]
    public void Bits_beside_a_literal_of_their_digits_are_left_where_a_text_column_stands_behind()
        => Hold(
            (x => "1" + (x.Bits + x.Code), "('1' || \"Bits\") || \"Code\""),
            (x => x.Bits + "01" + x.Nick, "(\"Bits\" || '01') || coalesce(\"Nick\", '')"),
            (x => x.Bits + "1" + x.Bits + x.Code, "((\"Bits\" || '1') || \"Bits\") || \"Code\""),
            // No text behind, another literal, a digit that is none, or a member with its quotes.
            (x => x.Bits + "1" + x.Bits, "(\"Bits\"::text || '1') || \"Bits\""),
            (x => x.Bits + "1" + "a", "(\"Bits\"::text || '1') || 'a'"),
            (x => "2" + (x.Bits + x.Code), "('2' || \"Bits\"::text) || \"Code\""),
            (x => x.Bits + "1" + x.Papers.J, "(\"Bits\"::text || '1') || (\"Papers\" -> 'J')"),
            // The bytes are none.
            (x => x.Data + "1" + x.Code, "(\"Data\"::text || '1') || \"Code\""));

    /// <summary>
    /// The query over an array and a text column has the array too. Behind a number no query runs, and the number is a text
    /// already, so the array took it as an element: it is cast, and the server takes no such text into an index.
    /// </summary>
    [TestMethod]
    public void An_array_is_a_text_beside_a_literal_and_behind_a_number()
        => Hold(
            (x => x.Tags + "a", "\"Tags\"::text || 'a'"),
            (x => "a" + (x.Tags + x.Code), "('a' || \"Tags\"::text) || \"Code\""),
            (x => x.Total + (x.Tags + x.Code), "(\"Total\"::text || \"Tags\"::text) || \"Code\""),
            (x => x.Count + (x.Tags + x.Code), "(coalesce(\"Count\"::text, '') || \"Tags\"::text) || \"Code\""),
            (x => x.Tags + x.Code, "\"Tags\" || \"Code\""),
            (x => x.Code + x.Tags, "\"Code\" || \"Tags\""),
            (x => x.Code + x.Total + x.Tags, "(\"Code\" || \"Total\") || \"Tags\""));

    /// <summary>The server rejects these, and would take the text with a dot in it.</summary>
    [TestMethod]
    public void Nothing_is_cast_in_front_of_an_ltree()
        => Hold(
            (x => x.Data + "a" + x.Path, "(\"Data\" || 'a') || \"Path\""),
            (x => x.Data + x.Path, "\"Data\" || \"Path\""));
}
