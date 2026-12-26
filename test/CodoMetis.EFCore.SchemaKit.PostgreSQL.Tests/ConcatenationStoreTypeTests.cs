using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What a concatenation is written as over a string in each type of column (issue 673). <c>ConcatenationStoreTypeLiveTests</c>
/// asks the server about each.
/// </summary>
[TestClass]
public sealed class ConcatenationStoreTypeTests
{
    private static string Stored(string storeType, Expression<Func<Paper, string>> key)
    {
        using var context = new PaperContext(storeType, key);
        return context.Stored();
    }

    /// <summary>The first operand alone, and only where the second is no text either.</summary>
    [TestMethod]
    [DataRow("jsonb")]
    [DataRow("json")]
    [DataRow("JSON")]
    [DataRow("xml")]
    [DataRow("jsonpath")]
    [DataRow("lquery")]
    [DataRow("ltxtquery")]
    [DataRow("seg")]
    [DataRow("int4multirange")]
    public void What_is_in_front_of_a_string_that_is_no_text_to_the_server_is_cast(string storeType)
    {
        Assert.AreEqual("(({Total}::text || {Doc}) || {Code})", Stored(storeType, x => x.Total + (x.Doc + x.Code)));
        Assert.AreEqual("((7::text || {Doc}) || {Code})", Stored(storeType, x => 7 + (x.Doc + x.Code)));
        // Two jsonb the server merges, by an operator of the type's own (#688).
        var cast = storeType == "jsonb" ? "" : "::text";
        Assert.AreEqual($"({{Doc}}{cast} || {{Other}})", Stored(storeType, x => x.Doc + x.Other));
        Assert.AreEqual($"(({{Doc}}{cast} || {{Other}}) || {{Code}})", Stored(storeType, x => x.Doc + (x.Other + x.Code)));
        IsCastInFrontOfANumber(storeType);
        HasNoCastBesideAText(storeType);
    }

    private static void IsCastInFrontOfANumber(string storeType)
    {
        Assert.AreEqual("(({Doc}::text || {Total}) || {Code})", Stored(storeType, x => x.Doc + (x.Total + x.Code)));
        Assert.AreEqual("(({Doc}::text || {Total}) || {Code})", Stored(storeType, x => (object)x.Doc + (x.Total + x.Code)));
        Assert.AreEqual("((coalesce({Maybe}, {Doc})::text || {Total}) || {Code})", Stored(storeType, x => (x.Maybe ?? x.Doc) + (x.Total + x.Code)));
        Assert.AreEqual("((coalesce({Maybe}::text, '') || {Total}) || {Code})", Stored(storeType, x => x.Maybe + (x.Total + x.Code)));
    }

    // Behind a text there is an operator for anything, and a literal is a text to C# (#688).
    private static void HasNoCastBesideAText(string storeType)
    {
        Assert.AreEqual("({Code} || {Doc})", Stored(storeType, x => x.Code + x.Doc));
        Assert.AreEqual("({Doc} || {Code})", Stored(storeType, x => x.Doc + x.Code));
        Assert.AreEqual("({Doc} || '1')", Stored(storeType, x => x.Doc + "1"));
        Assert.AreEqual("('a' || {Doc})", Stored(storeType, x => "a" + x.Doc));
        Assert.AreEqual("((({Total}::text || {Total}) || {Doc}) || {Code})", Stored(storeType, x => x.Total + (x.Total + (x.Doc + x.Code))));
    }

    /// <summary>
    /// A text in front of an <c>ltree</c> is joined with a dot (#688), so what the server rejects gets no cast there
    /// that would have it take another value. In front of a number an <c>ltree</c> is cast like any other.
    /// </summary>
    [TestMethod]
    public void Nothing_is_cast_in_front_of_an_ltree()
    {
        Assert.AreEqual("(({Total} || {Doc}) || {Code})", Stored("ltree", x => x.Total + (x.Doc + x.Code)));
        Assert.AreEqual("({Doc} || {Other})", Stored("ltree", x => x.Doc + x.Other));
        IsCastInFrontOfANumber("ltree");
        HasNoCastBesideAText("ltree");
    }

    /// <summary>One that can be null is coalesced with the empty text, which is a value of two of the types and of no other.</summary>
    [TestMethod]
    [DataRow("jsonb", "({Code} || coalesce({Maybe}::text, ''))", "(({Total} || coalesce({Maybe}::text, '')) || {Code})")]
    [DataRow("json", "({Code} || coalesce({Maybe}::text, ''))", "(({Total} || coalesce({Maybe}::text, '')) || {Code})")]
    [DataRow("seg", "({Code} || coalesce({Maybe}::text, ''))", "(({Total} || coalesce({Maybe}::text, '')) || {Code})")]
    [DataRow("xml", "({Code} || coalesce({Maybe}, ''))", "(({Total}::text || coalesce({Maybe}, '')) || {Code})")]
    [DataRow("ltree", "({Code} || coalesce({Maybe}, ''))", "(({Total} || coalesce({Maybe}, '')) || {Code})")]
    public void A_string_that_can_be_null_is_cast_where_the_empty_text_is_no_value_of_its_type(string storeType, string behindAText, string behindANumber)
    {
        Assert.AreEqual(behindAText, Stored(storeType, x => x.Code + x.Maybe));
        Assert.AreEqual(behindANumber, Stored(storeType, x => x.Total + (x.Maybe + x.Code)));
    }

    /// <summary>A text by any name, and a type the package does not know, which may be a domain over one: no cast, as before.</summary>
    [TestMethod]
    [DataRow("text")]
    [DataRow("varchar(10)")]
    [DataRow("character varying")]
    [DataRow("character(3)")]
    [DataRow("citext")]
    [DataRow("name")]
    [DataRow("email")]
    [DataRow("ext.mood")]
    public void A_string_that_is_a_text_to_the_server_has_no_cast(string storeType)
    {
        Assert.AreEqual("(({Total} || {Doc}) || {Code})", Stored(storeType, x => x.Total + (x.Doc + x.Code)));
        Assert.AreEqual("(({Doc} || {Total}) || {Code})", Stored(storeType, x => x.Doc + (x.Total + x.Code)));
        Assert.AreEqual("({Doc} || {Other})", Stored(storeType, x => x.Doc + x.Other));
        Assert.AreEqual("({Total} || coalesce({Maybe}, ''))", Stored(storeType, x => x.Total + x.Maybe));
    }
}
