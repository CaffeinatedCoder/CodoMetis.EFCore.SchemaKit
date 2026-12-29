using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// The store type a spelling is told of an operand and whether it is a value (issue 673), on another provider than the one it was added for
/// and through the public contract: what the model has for a column, and null for whatever has no column's type.
/// </summary>
[TestClass]
public sealed class SpelledOperandTests
{
    public sealed class Paper
    {
        public int Id { get; set; }
        public string Doc { get; set; } = "";
        public string? Other { get; set; }
        public string? Maybe { get; set; }
        public string Code { get; set; } = "";
        public string? Short { get; set; }
        public int Total { get; set; }
        public int? Count { get; set; }
        public Tag Tag { get; set; } = new("");
        public Extra Extra { get; set; } = new();
    }

    public sealed record Tag(string Value);

    public sealed class Extra
    {
        public string Note { get; set; } = "";
        public string Stated { get; set; } = "";
        public string? Maybe { get; set; }
        public int? Pages { get; set; }
    }

    private static void Configure(EntityTypeBuilder<Paper> paper)
    {
        paper.Property(x => x.Doc).HasColumnType("xml");
        paper.Property(x => x.Other).HasColumnType("XML");
        paper.Property(x => x.Maybe).HasColumnType("xml");
        paper.Property(x => x.Short).HasMaxLength(20);
        paper.Property(x => x.Tag).HasConversion(v => v.Value, v => new Tag(v)).HasColumnType("xml");
        paper.ComplexProperty(x => x.Extra, extra => { extra.ToJson(); extra.Property(x => x.Stated).HasColumnType("xml"); extra.Property(x => x.Maybe).HasColumnType("xml"); });
    }

    /// <summary>The store types of the operands of the concatenation, as the spelling is handed them when the model is finalized.</summary>
    private static string Told(Expression<Func<Paper, bool>> condition)
    {
        var spelling = new Listening();
        _ = Bound.Where(condition, Configure, spelling);
        return Words(spelling.Told);
    }

    private static string Words(IReadOnlyList<SpelledOperand> operands) => string.Join(", ", operands.Select(operand => operand.IsValue ? "a value" : operand.MemberStoreType is { } stated ? $"a member stated {stated}" : operand.StoreType ?? "null"));

    [TestMethod]
    public void An_operand_says_the_store_type_of_its_column_and_nothing_where_it_is_none()
    {
        var value = "v";
        string? none = null;
        (Expression<Func<Paper, bool>> Condition, string Told)[] rows =
        [
            (x => x.Code + x.Doc + x.Total == "a", "nvarchar(max), xml, int"),
            (x => x.Short + x.Maybe + x.Count == "a", "nvarchar(20), xml, int"),
            (x => x.Code + (object)x.Doc == "a", "nvarchar(max), xml"),
            // The member a converter stores is the column.
            (x => x.Code + x.Tag.Value == "a", "nvarchar(max), xml"),

            // A ?? has the type all of its columns have, and a value in it takes that. A column behind one that cannot be null is not written.
            (x => x.Code + (x.Maybe ?? x.Other ?? x.Doc) == "a", "nvarchar(max), xml"),
            (x => x.Code + (x.Maybe ?? value) == "a", "nvarchar(max), xml"),
            (x => x.Code + (x.Doc ?? x.Code) == "a", "nvarchar(max), xml"),
            (x => x.Code + (x.Maybe ?? x.Code) == "a", "nvarchar(max), null"),
            // Under a nullable's Value it is the ?? it is without (#754).
            (x => x.Code + (x.Count ?? (int?)x.Total)!.Value == "a", "nvarchar(max), int"),
            (x => x.Code + (x.Extra.Pages ?? x.Extra.Pages)!.Value == "a", "nvarchar(max), a member stated int"),

            // What has no column's type: a value, a function, SQL written by hand.
            (x => x.Code + value + x.Doc == "a", "nvarchar(max), a value, xml"),
            (x => "a" + (x.Doc + x.Code) == "a", "a value, xml, nvarchar(max)"),
            (x => x.Doc + none + 5 == "a", "xml, a value, a value"),
            (x => x.Code + x.Code.ToLower() == "a", "nvarchar(max), null"),
            (x => x.Code + x.Code.Length == "a", "nvarchar(max), null"),
            (x => x.Code + Sql.Raw<string>("{Doc}") == "a", "nvarchar(max), null"),
            (x => x.Code + ((long?)x.Count ?? (long)x.Total) == "a", "nvarchar(max), null"),
            // A member of a document, whose type is that of the SQL it is read by: JSON_VALUE here, whatever it states.
            // What it states is beside it (#693), of a ?? what the first member in it does.
            (x => x.Code + x.Extra.Note + x.Extra.Stated == "a", "nvarchar(max), a member stated nvarchar(max), a member stated xml"),
            (x => x.Code + (x.Maybe ?? x.Extra.Stated) == "a", "nvarchar(max), a member stated xml"),
            (x => x.Code + (x.Extra.Maybe ?? x.Extra.Note) == "a", "nvarchar(max), a member stated xml"),
            (x => x.Code + x.Extra.Stated.ToLower() == "a", "nvarchar(max), null"),
            // In a ?? a wider type is a cast in the SQL, which is no member any more.
            (x => x.Code + (x.Extra.Pages ?? 5) == "a", "nvarchar(max), a member stated int"),
            (x => x.Code + ((long?)x.Extra.Pages ?? (long)x.Total) == "a", "nvarchar(max), null"),
        ];

        foreach (var (condition, told) in rows)
            Assert.AreEqual(told, Told(condition), condition.ToString());
    }

    public sealed class Note
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";

        [System.ComponentModel.DataAnnotations.Schema.Column(TypeName = "json")]
        public string Doc { get; set; } = "";

        [System.ComponentModel.DataAnnotations.Schema.Column(TypeName = "varchar(20)")]
        public string Short { get; set; } = "";
        public byte[] Blob { get; set; } = [];

        [System.ComponentModel.DataAnnotations.Schema.Column(TypeName = "varbinary(4)")]
        public byte[] Four { get; set; } = [];
        public int Total { get; set; }
        public int? Count { get; set; }
        public char Letter { get; set; }
        public string? Maybe { get; set; }
        public byte[]? NoBlob { get; set; }
    }

    /// <summary>
    /// Of a key, which operands EF Core's query casts to a text (issue 757): what C# boxes and what the lambda converts to <c>object</c> itself. A class
    /// in front gives what is joined to it its own type, in the lambda's groups, and a condition is told of none.
    /// </summary>
    [TestMethod]
    public void An_operand_of_a_key_says_whether_the_query_casts_it_to_a_text()
    {
        static string Cast(Expression<Func<Note, string>> key)
        {
            var spelling = new Listening();
            _ = Bound.KeyOn<Note, Note, string>(key, spelling);
            return string.Join(" ", spelling.Told.Select(operand => operand.IsCastInTheQuery ? "cast" : "-"));
        }

        object text = "a";
        (Expression<Func<Note, string>> Key, string Told)[] rows =
        [
            (x => x.Code + x.Total, "- cast"),
            (x => x.Count + x.Doc + x.Letter, "cast - cast"),
            (x => x.Code + 5, "- cast"),
            (x => x.Code + "a" + x.Doc, "- - -"),
            // Converted by hand: a string but for one stored as the provider stores one, and a class.
            (x => x.Code + (object)x.Doc, "- cast"),
            (x => (object)x.Short + x.Code, "cast -"),
            (x => x.Code + (object)x.Code, "- -"),
            (x => x.Code + (object)x.Blob, "- cast"),
            (x => x.Code + x.Blob, "- -"),
            (x => (object)x.Doc + "1", "cast -"),
            (x => "1" + (object)x.Doc + x.Total, "- cast cast"),
            // A value too: one the lambda converts, and an object that holds a text.
            (x => x.Code + (object)"a", "- cast"),
            (x => text + x.Code + x.Total, "cast - cast"),
            (x => x.Code + "a", "- -"),
            // Behind a class, and in the group of a string.
            (x => x.Blob + x.Code + (object)x.Doc, "- - -"),
            (x => x.Blob + x.Code + x.Total, "- - -"),
            (x => x.Blob + ((object)x.Doc + x.Code), "- cast -"),
            (x => (object)x.Doc + (x.Blob + x.Code), "- - -"),
            (x => "1" + (object)x.Doc + x.Blob, "- - -"),
            (x => x.Blob + ((object)x.Doc + "1"), "- - -"),
            // A string and a literal are a text, which two strings are not behind a class.
            (x => x.Blob + ("1" + x.Code) + (object)x.Doc, "- - - cast"),
            (x => x.Blob + (x.Total + x.Code) + (object)x.Doc, "- cast - cast"),
            (x => x.Blob + (x.Code + x.Code) + (object)x.Doc, "- - - -"),
            // A string in front, but for one of a stated length and what is made of it.
            (x => x.Code + x.Blob + (object)x.Doc, "- - cast"),
            (x => x.Doc + x.Blob + (object)x.Doc, "- - cast"),
            (x => x.Short + x.Blob + (object)x.Doc, "- - -"),
            (x => x.Short.ToLower() + x.Blob + (object)x.Doc, "- - -"),
            (x => x.Short + (object)x.Doc + x.Blob, "- cast -"),
            // A class of a stated length has the type of the string beside it, but for one that has a length too.
            (x => (object)x.Doc + (x.Four + x.Code), "cast - -"),
            (x => x.Four + x.Code + (object)x.Doc, "- - cast"),
            (x => x.Four + x.Short + (object)x.Doc, "- - -"),
            (x => x.Short + x.Four + (object)x.Doc, "- - cast"),
            // Two joined that the lambda converts as one: the query casts them as one, and nobody is told of a cast, further in too (#781).
            (x => (object)(x.Doc + x.Doc) + x.Code + x.Total, "- - - -"),
            (x => x.Total + ("a" + (object)(x.Doc + x.Code)), "- - - -"),
            (x => (object)(x.Blob + x.Code) + "a" + x.Total, "- - - -"),
            // They are a text already.
            (x => (object)(x.Code + x.Doc) + "a" + x.Total, "- - - cast"),
            (x => (object)(x.Doc + "a") + x.Code + x.Total, "- - - cast"),
            (x => (object)("a" + x.Doc) + x.Code + x.Total, "- - - cast"),
            (x => (object)(x.Doc + x.Total) + "a" + (object)x.Doc, "- cast - cast"),
            // And beside a string make a text of the two, whatever is in them.
            (x => x.Blob + (x.Code + (object)(x.Code + x.Code)) + (object)x.Doc, "- - - - cast"),
            // And not converted by the lambda.
            (x => x.Doc + x.Doc + x.Total, "- - cast"),
        ];

        foreach (var (key, told) in rows)
            Assert.AreEqual(told, Cast(key), key.ToString());

        var inACondition = new Listening();
        _ = Bound.Where<Paper>(x => x.Code + (object)x.Doc + x.Total == "a", Configure, inACondition);
        Assert.IsFalse(inACondition.Told.Any(operand => operand.IsCastInTheQuery));
    }

    /// <summary>
    /// Of a key, which operands that can be null EF Core's query puts the empty text for (issue 756): those the lambda joins to a text, and none it joins to a
    /// class. A condition is told of none.
    /// </summary>
    [TestMethod]
    public void An_operand_of_a_key_says_whether_the_query_has_the_empty_text_for_its_null()
    {
        static string Coalesced(Expression<Func<Note, string>> key)
        {
            var spelling = new Listening();
            _ = Bound.KeyOn<Note, Note, string>(key, spelling);
            return string.Join(" ", spelling.Told.Select(operand => operand.IsCoalescedInTheQuery ? "empty" : "-"));
        }

        (Expression<Func<Note, string>> Key, string Told)[] rows =
        [
            (x => x.Code + x.Maybe, "- empty"),
            (x => x.Count + x.Code, "empty -"),
            (x => x.Code + x.NoBlob, "- empty"),
            // One that cannot be null has none.
            (x => x.Code + x.Total + x.Blob, "- - -"),
            // Behind a class, and in the group of a string.
            (x => x.Blob + x.Maybe, "- -"),
            (x => x.Blob + x.Code + x.Maybe, "- - -"),
            (x => x.Blob + (x.Code + x.Maybe), "- - empty"),
            (x => x.Code + x.Blob + x.Maybe, "- - empty"),
            (x => x.Code + (x.Blob + x.Maybe), "- - -"),
        ];

        foreach (var (key, told) in rows)
            Assert.AreEqual(told, Coalesced(key), key.ToString());

        var inACondition = new Listening();
        _ = Bound.Where<Paper>(x => x.Code + x.Short == "a", Configure, inACondition);
        Assert.IsFalse(inACondition.Told.Any(operand => operand.IsCoalescedInTheQuery));
    }

    /// <summary>
    /// A group that has a class's type and holds what can be null, joined to a text, is one operand of a key with its own operands in it (issue 782): EF
    /// Core's query has the empty text for the whole of it. Of a key without one and of one EF Core has no query for the spelling is not asked,
    /// and one that says nothing writes the key as it wrote it: SQLite's query joins the two in the group by a <c>+</c>, which adds numbers.
    /// </summary>
    [TestMethod]
    public void A_group_the_query_coalesces_as_one_is_one_operand_of_a_key()
    {
        static string Told(IEnumerable<SpelledOperand> operands) => string.Join(" ", operands.Select(operand => operand.Group is { } group ? $"({Told(group)})" : operand.Sql));

        static string Grouped(Expression<Func<Note, string>> key)
        {
            var spelling = new Listening();
            var written = Bound.KeyOn<Note, Note, string>(key, spelling);
            Assert.AreEqual(spelling.Told.Select(spelling.ConcatenationOperand).Aggregate(spelling.Concatenation), ((KeyTarget.Template)written).Sql.ToString(), key.ToString());
            return Told(spelling.ToldOfGroups).Replace("{", "").Replace("}", "");
        }

        string? none = null;
        (Expression<Func<Note, string>> Key, string Told)[] rows =
        [
            (x => x.Code + (x.Blob + x.Maybe), "Code (Blob Maybe)"),
            (x => x.Code + (x.NoBlob + x.Code), "Code (NoBlob Code)"),
            (x => x.Code + (x.Code + x.NoBlob), ""),
            (x => x.Code + (x.Blob + x.Maybe) + x.Total, "Code (Blob Maybe) Total"),
            (x => x.Code + (x.Code + (x.Blob + x.Maybe)), "Code Code (Blob Maybe)"),
            (x => x.Code + (x.Blob + x.Code + x.Maybe), "Code (Blob Code Maybe)"),
            (x => (x.Blob + x.Maybe) + (x.Total + x.Code), "(Blob Maybe) Total Code"),
            (x => x.Code + (x.NoBlob + (x.Code + (x.Blob + x.Maybe))), "Code (NoBlob Code (Blob Maybe))"),
            // Nothing in it is null where the query has no empty text for it.
            (x => x.Code + (x.Blob + x.Code), ""),
            (x => x.Code + (x.Blob + (x.Code + x.Maybe)), ""),
            (x => x.Code + (x.Blob + (x.Code + (x.Blob + x.Maybe))), "Code Blob Code (Blob Maybe)"),
            // In front it gives the whole its type, and so does a class in front of it.
            (x => (x.Blob + x.Maybe) + x.Code, ""),
            (x => x.Blob + x.Maybe, ""),
            (x => "a" + (x.Blob + x.Maybe), ""),
            // No query: a value or a second class beside a class, two joined that the lambda converts as one, and a value that is null.
            (x => x.Code + (x.Blob + "a" + x.Maybe), ""),
            (x => x.Code + (x.Blob + (x.Blob + x.Maybe)), ""),
            (x => x.Code + (object)(x.Blob + x.Maybe), ""),
            (x => x.Code + (x.Blob + none), ""),
        ];

        foreach (var (key, told) in rows)
            Assert.AreEqual(told, Grouped(key), key.ToString());

        // What the group is, and its own operands as they are told anywhere.
        var listening = new Listening();
        _ = Bound.KeyOn<Note, Note, string>(x => x.Code + (x.Blob + x.Maybe), listening);
        var one = listening.ToldOfGroups[1];
        Assert.AreEqual((typeof(string), true, true, false, "{Blob} + {Maybe}"), (one.Type, one.CanBeNull, one.IsCoalescedInTheQuery, one.IsCastInTheQuery, one.Sql));
        Assert.AreEqual((typeof(byte[]), "BLOB", true, false), (one.Group![0].Type, one.Group[0].StoreType, one.Group[1].CanBeNull, one.Group[1].IsCoalescedInTheQuery));
    }

    /// <summary>
    /// A spelling says why a key does not join a column (issue 756), and the kernel refuses the key outside <c>Sql.Unchecked</c>, with the lambda and the
    /// reason named, and in it where EF Core has no query it knows of. Of a condition it is not asked.
    /// </summary>
    [TestMethod]
    public void A_key_is_refused_for_what_its_spelling_does_not_join()
    {
        static string? Refused(Expression<Func<Note, string>> key, Listening? spelling = null)
        {
            try { _ = Bound.KeyOn<Note, Note, string>(key, spelling ?? new Listening { DoesNotJoin = "varbinary(4)" }); return null; }
            catch (NotSupportedException refused) { return refused.Message; }
        }

        var message = Refused(x => x.Code + x.Four);
        StringAssert.StartsWith(message, "A key over Note reads '(x.Code + x.Four)'. {Four} is not joined.");
        StringAssert.Contains(message, "put Sql.Unchecked(…) around the key");

        // The column in the marker is not handed over at first, and another beside it is.
        var asked = new Listening { DoesNotJoin = "varbinary(4)" };
        Assert.IsNull(Refused(x => x.Code + Sql.Unchecked(x.Four), asked));
        Assert.AreEqual("1, 2", string.Join(", ", asked.AskedOf.Take(2)));
        Assert.IsNotNull(Refused(x => Sql.Unchecked(x.Code) + x.Four));
        Assert.IsNull(Refused(x => x.Code + x.Blob));

        // No query of EF Core's: a literal beside a class, and two classes.
        foreach (var key in new Expression<Func<Note, string>>[] { x => Sql.Unchecked(x.Four + "a"), x => Sql.Unchecked(x.Blob + x.Code + x.Four), x => Sql.Unchecked(x.Total + (x.Four + x.Short)) })
            StringAssert.Contains(Refused(key), "SchemaKit knows of no such query", key.ToString());

        Assert.IsNull(Refused(x => x.Code + x.Four, new Listening()));

        var inACondition = new Listening { DoesNotJoin = "xml" };
        _ = Bound.Where<Paper>(x => x.Code + x.Doc == "a", Configure, inACondition);
        Assert.IsEmpty(inACondition.AskedOf);
    }

    /// <summary>
    /// A spelling that never heard of <c>WhyNotJoined</c> (issue 756) joins every key it joined: null is the answer it inherits, for each store type of the
    /// model and a member of a document, and the key is the text it was, in the marker and without it.
    /// </summary>
    [TestMethod]
    public void A_spelling_that_does_not_say_what_it_joins_joins_every_key()
    {
        var silent = ProbeSqlServerSpelling.Instance;
        Assert.AreEqual(typeof(SqlSpelling), silent.GetType().GetMethod(nameof(SqlSpelling.WhyNotJoined))!.DeclaringType);
        foreach (var operand in new SpelledOperand[] { new("{Four}", typeof(byte[]), true, false, StoreType: "varbinary(4)"), new("{Doc}", typeof(string), false, false, StoreType: "xml"), new("{Extra.Stated}", typeof(string), false, false, MemberStoreType: "json") })
            Assert.IsNull(silent.WhyNotJoined([operand]));

        (Expression<Func<Note, string>> Key, Expression<Func<Note, string>> Marked, string Text)[] rows =
        [
            (x => x.Code + x.Four, x => Sql.Unchecked(x.Code + x.Four), "Template { Sql = {Code} + {Four} }"),
            (x => x.Blob + x.Code, x => Sql.Unchecked(x.Blob + x.Code), "Template { Sql = {Blob} + {Code} }"),
            (x => x.Total + x.Code + x.Blob, x => Sql.Unchecked(x.Total + x.Code + x.Blob), "Template { Sql = {Total} + {Code} + {Blob} }"),
        ];

        foreach (var (key, marked, text) in rows)
        {
            Assert.AreEqual(text, Bound.KeyOn<Note, Note, string>(key, silent).ToString(), key.ToString());
            Assert.AreEqual(text, Bound.KeyOn<Note, Note, string>(marked, silent).ToString(), marked.ToString());
        }
    }

    /// <summary>A spelling that says nothing of a member refuses none in a condition, whatever type it states: both of these write what they wrote (#693).</summary>
    [TestMethod]
    public void A_spelling_that_says_nothing_of_a_member_refuses_none()
    {
        Assert.IsEmpty(ProbeSqlServerSpelling.Instance.JoinedAsNoText(
            [new SpelledOperand("{Extra.Stated}", typeof(string), false, false, MemberStoreType: "json"), new SpelledOperand("{Doc}", typeof(string), false, false, StoreType: "json")]));
        Assert.IsNotNull(Bound.Where<Paper>(x => x.Code + x.Extra.Stated == "a", Configure, ProbeSqlServerSpelling.Instance));
    }

    /// <summary>The operands of a <c>??</c> say the same, which nothing that ships reads.</summary>
    [TestMethod]
    public void An_operand_of_a_coalesce_says_the_same()
    {
        (Expression<Func<Paper, bool>> Condition, string Told)[] rows =
        [
            (x => (x.Maybe ?? "v") == "a", "xml, a value"),
            (x => (x.Short ?? x.Maybe ?? x.Extra.Note) == "a", "nvarchar(20), xml, a member stated nvarchar(max)"),
            (x => x.Code + ((long?)x.Count ?? (long)x.Total) == "a", "null, null"),
        ];

        foreach (var (condition, told) in rows)
        {
            var spelling = new Listening();
            _ = Bound.Where(condition, Configure, spelling);
            Assert.AreEqual(told, Words(spelling.ToldOfACoalesce), condition.ToString());
        }
    }

    /// <summary>A spelling that was written before the operand said either makes its operands as it did.</summary>
    [TestMethod]
    public void An_operand_made_without_a_store_type_says_none()
        => Assert.AreEqual(new SpelledOperand("N''", typeof(string), false, true, StoreType: null, IsValue: false, MemberStoreType: null, IsCastInTheQuery: false, IsCoalescedInTheQuery: false, Group: null), new SpelledOperand("N''", typeof(string), CanBeNull: false, HasDefaultStoreType: true));

    /// <summary>The probe's own spelling, which remembers what it was handed last: the model is bound after the lambda was checked.</summary>
    private sealed class Listening() : SqlSpelling("SQL Server")
    {
        private static ProbeSqlServerSpelling Probe => ProbeSqlServerSpelling.Instance;

        public IReadOnlyList<SpelledOperand> Told { get; private set; } = [];

        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => Probe.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => Probe.Members;
        public override IReadOnlySet<Type> LiteralTypes => Probe.LiteralTypes;
        public override string Literal(object value) => Probe.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => Probe.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => Probe.Concatenation(left, right);

        public override string Concatenation(IReadOnlyList<SpelledOperand> operands)
        {
            Told = operands;
            return base.Concatenation(operands);
        }

        public IReadOnlyList<SpelledOperand> ToldOfGroups { get; private set; } = [];

        public override string? ConcatenationWithGroups(IReadOnlyList<SpelledOperand> operands)
        {
            ToldOfGroups = operands;
            return base.ConcatenationWithGroups(operands);
        }

        /// <summary>The store type of a column this one does not join in a key.</summary>
        public string? DoesNotJoin { get; init; }

        /// <summary>How many operands it was asked about, each time.</summary>
        public List<int> AskedOf { get; } = [];

        public override string? WhyNotJoined(IReadOnlyList<SpelledOperand> operands)
        {
            AskedOf.Add(operands.Count);
            return DoesNotJoin is not null && operands.FirstOrDefault(operand => operand.StoreType == DoesNotJoin) is { Sql: { } column } ? $"{column} is not joined." : null;
        }

        public IReadOnlyList<SpelledOperand> ToldOfACoalesce { get; private set; } = [];

        public override string Coalesce(IReadOnlyList<SpelledOperand> operands)
        {
            ToldOfACoalesce = operands;
            return Probe.Coalesce(operands);
        }

        public override string Condition(string value, bool negated) => Probe.Condition(value, negated);
        public override string UnlessTrue(string comparison) => Probe.UnlessTrue(comparison);
    }
}
