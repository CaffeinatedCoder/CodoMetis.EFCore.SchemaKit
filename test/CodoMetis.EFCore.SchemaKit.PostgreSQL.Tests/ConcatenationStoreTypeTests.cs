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

    [TestMethod]
    [DataRow("jsonb")]
    [DataRow("json")]
    [DataRow("JSON")]
    [DataRow("xml")]
    [DataRow("jsonpath")]
    [DataRow("ltree")]
    [DataRow("lquery")]
    [DataRow("ltxtquery")]
    [DataRow("seg")]
    [DataRow("int4multirange")]
    public void A_string_that_is_no_text_to_the_server_is_cast_beside_what_is_none_either(string storeType)
    {
        Assert.AreEqual("(({Total} || {Doc}::text) || {Code})", Stored(storeType, x => x.Total + (x.Doc + x.Code)));
        Assert.AreEqual("(({Doc}::text || {Total}) || {Code})", Stored(storeType, x => x.Doc + (x.Total + x.Code)));
        Assert.AreEqual("(({Doc}::text || {Total}) || {Code})", Stored(storeType, x => (object)x.Doc + (x.Total + x.Code)));
        Assert.AreEqual("((7 || {Doc}::text) || {Code})", Stored(storeType, x => 7 + (x.Doc + x.Code)));
        Assert.AreEqual("((coalesce({Maybe}, {Doc})::text || {Total}) || {Code})", Stored(storeType, x => (x.Maybe ?? x.Doc) + (x.Total + x.Code)));
        Assert.AreEqual("(({Total} || coalesce({Maybe}::text, '')) || {Code})", Stored(storeType, x => x.Total + (x.Maybe + x.Code)));

        // Behind a text there is an operator for anything, and the number in front of a number is #656's to cast.
        Assert.AreEqual("({Code} || {Doc})", Stored(storeType, x => x.Code + x.Doc));
        Assert.AreEqual("({Doc} || {Code})", Stored(storeType, x => x.Doc + x.Code));
        Assert.AreEqual("((({Total}::text || {Total}) || {Doc}) || {Code})", Stored(storeType, x => x.Total + (x.Total + (x.Doc + x.Code))));
    }

    /// <summary>What each type does by itself: the empty text, a literal beside it, and two of one type.</summary>
    [TestMethod]
    [DataRow("jsonb", "({Code} || coalesce({Maybe}::text, ''))", "('a' || {Doc}::text)", "({Doc} || {Other})")]
    [DataRow("json", "({Code} || coalesce({Maybe}::text, ''))", "('a' || {Doc})", "({Doc}::text || {Other}::text)")]
    [DataRow("seg", "({Code} || coalesce({Maybe}::text, ''))", "('a' || {Doc})", "({Doc}::text || {Other}::text)")]
    [DataRow("xml", "({Code} || coalesce({Maybe}, ''))", "('a' || {Doc})", "({Doc}::text || {Other}::text)")]
    [DataRow("ltree", "({Code} || coalesce({Maybe}, ''))", "('a' || {Doc})", "({Doc} || {Other})")]
    public void What_the_server_takes_is_written_as_before(string storeType, string empty, string literal, string two)
    {
        Assert.AreEqual(empty, Stored(storeType, x => x.Code + x.Maybe));
        Assert.AreEqual(literal, Stored(storeType, x => "a" + x.Doc));
        Assert.AreEqual(two, Stored(storeType, x => x.Doc + x.Other));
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
