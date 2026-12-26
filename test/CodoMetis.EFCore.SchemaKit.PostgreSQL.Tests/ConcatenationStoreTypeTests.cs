using System.Linq.Expressions;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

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
    [DataRow("jsonpath", "({Code} || coalesce({Maybe}::text, ''))", "(({Total} || coalesce({Maybe}::text, '')) || {Code})")]
    [DataRow("lquery", "({Code} || coalesce({Maybe}::text, ''))", "(({Total} || coalesce({Maybe}::text, '')) || {Code})")]
    [DataRow("seg", "({Code} || coalesce({Maybe}::text, ''))", "(({Total} || coalesce({Maybe}::text, '')) || {Code})")]
    [DataRow("xml", "({Code} || coalesce({Maybe}, ''))", "(({Total}::text || coalesce({Maybe}, '')) || {Code})")]
    [DataRow("ltree", "({Code} || coalesce({Maybe}, ''))", "(({Total} || coalesce({Maybe}, '')) || {Code})")]
    public void A_string_that_can_be_null_is_cast_where_the_empty_text_is_no_value_of_its_type(string storeType, string behindAText, string behindANumber)
    {
        Assert.AreEqual(behindAText, Stored(storeType, x => x.Code + x.Maybe));
        Assert.AreEqual(behindANumber, Stored(storeType, x => x.Total + (x.Maybe + x.Code)));
    }

    public sealed class Letter
    {
        public int Id { get; set; }
        public int Total { get; set; }
        public string Code { get; set; } = "";
        public string Doc { get; set; } = "";
        public string Json { get; set; } = "";
        public string? Maybe { get; set; }
        public JsonElement Body { get; set; }
        public string Path { get; set; } = "";
        public string Leaf { get; set; } = "";
        public string Label { get; set; } = "";
        public string Tags { get; set; } = "";
        public LetterExtra Extra { get; set; } = new();
    }

    public sealed class LetterExtra
    {
        public string Note { get; set; } = "";
        public string? Hint { get; set; }
        public string Raw { get; set; } = "";
        public string Raw2 { get; set; } = "";
    }

    private static string Stored(Expression<Func<Letter, string>> key)
    {
        using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), m => m.Entity<Letter>(letter =>
        {
            foreach (var property in new[] { "Doc", "Maybe" }) letter.Property(property).HasColumnType("jsonb");
            foreach (var property in new[] { "Path", "Leaf" }) letter.Property(property).HasColumnType("ltree");
            letter.Property(x => x.Json).HasColumnType("json");
            letter.Property(x => x.Label).HasColumnType("ext.ltree");
            letter.Property(x => x.Tags).HasColumnType("jsonb[]");
            letter.ComplexProperty(x => x.Extra, extra =>
            {
                extra.ToJson();
                extra.Property(x => x.Note).HasColumnType("xml");
                extra.Property(x => x.Hint).HasColumnType("jsonpath");
                extra.Property(x => x.Raw).HasColumnType("json");
                extra.Property(x => x.Raw2).HasColumnType("json");
            });
            letter.DeclarePostgres(pg => [pg.BTree(key, name: "ix")]);
        }));
        return ((KeyTarget.Template)((PgIndex.BTree)context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Letter))!.FindDeclaration<PgIndex>("ix")!).Keys[0].Target).Sql.ToString();
    }

    /// <summary>
    /// What the server takes for its types is written as it was, whatever is beside the string. <c>ConcatenationGridLiveTests</c>
    /// of the kernel's tests holds it for every operand beside every other.
    /// </summary>
    [TestMethod]
    public void What_the_server_takes_is_not_moved()
    {
        (Expression<Func<Letter, string>> Key, string Written)[] rows =
        [
            // Two jsonb are one type, also where one is a JsonElement to C#.
            (x => x.Doc + x.Body, "({Doc} || {Body})"),
            (x => x.Doc + (x.Body + x.Code), "(({Doc} || {Body}) || {Code})"),
            (x => x.Body + (x.Doc + x.Code), "(({Body} || {Doc}) || {Code})"),

            // A member of a document is read as a text, whatever type it states.
            (x => x.Extra.Note + x.Total, "({Extra.Note} || {Total})"),
            (x => x.Total + (x.Extra.Note + x.Code), "(({Total} || {Extra.Note}) || {Code})"),
            (x => x.Code + x.Extra.Hint, "({Code} || coalesce({Extra.Hint}, ''))"),
            (x => x.Extra.Raw + x.Extra.Raw2, "({Extra.Raw} || {Extra.Raw2})"),
            (x => x.Path + x.Extra.Note, "({Path} || {Extra.Note})"),

            // An array is joined with another.
            (x => x.Tags + x.Tags, "({Tags} || {Tags})"),
        ];

        foreach (var (key, written) in rows) Assert.AreEqual(written, Stored(key), key.ToString());
    }

    /// <summary>
    /// And what it rejects stays rejected where a cast would have it take another value than the lambda's: with an
    /// <c>ltree</c> further back, by any name of the type, and behind two <c>jsonb</c>, which it merges.
    /// </summary>
    [TestMethod]
    public void No_cast_has_the_server_take_another_value()
    {
        (Expression<Func<Letter, string>> Key, string Written)[] rows =
        [
            (x => x.Path + (x.Total + x.Leaf), "(({Path} || {Total}) || {Leaf})"),
            (x => x.Total + (x.Doc + x.Path), "(({Total} || {Doc}) || {Path})"),
            (x => x.Total + (x.Doc + x.Label), "(({Total} || {Doc}) || {Label})"),
            (x => x.Maybe + x.Path, "(coalesce({Maybe}, '') || {Path})"),
            (x => x.Path + x.Maybe, "({Path} || coalesce({Maybe}, ''))"),
            (x => x.Doc + (x.Doc + x.Maybe), "(({Doc} || {Doc}) || coalesce({Maybe}, ''))"),
            (x => x.Doc + (x.Extra.Raw + x.Maybe), "(({Doc} || {Extra.Raw}) || coalesce({Maybe}, ''))"),
            (x => "1" + (x.Doc + x.Maybe), "(('1' || {Doc}) || coalesce({Maybe}, ''))"),
        ];

        foreach (var (key, written) in rows) Assert.AreEqual(written, Stored(key), key.ToString());

        // The controls: a json and a jsonb have no operator, and neither has a JsonElement and a number (#656).
        Assert.AreEqual("({Doc}::text || {Json})", Stored(x => x.Doc + x.Json));
        Assert.AreEqual("({Body}::text || {Json})", Stored(x => x.Body + x.Json));
        Assert.AreEqual("(({Total}::text || {Total}) || coalesce({Maybe}::text, ''))", Stored(x => x.Total + (x.Total + x.Maybe)));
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
    // By another name than PostgreSQL's own a type is not known, and the server's to reject beside a number.
    [DataRow("pg_catalog.jsonb")]
    [DataRow("\"jsonb\"")]
    [DataRow("jsonb[]")]
    public void A_string_that_is_a_text_to_the_server_has_no_cast(string storeType)
    {
        Assert.AreEqual("(({Total} || {Doc}) || {Code})", Stored(storeType, x => x.Total + (x.Doc + x.Code)));
        Assert.AreEqual("(({Doc} || {Total}) || {Code})", Stored(storeType, x => x.Doc + (x.Total + x.Code)));
        Assert.AreEqual("({Doc} || {Other})", Stored(storeType, x => x.Doc + x.Other));
        Assert.AreEqual("({Total} || coalesce({Maybe}, ''))", Stored(storeType, x => x.Total + x.Maybe));
    }
}
