using System.Globalization;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using ConversionRules = CodoMetis.EFCore.SchemaKit.Translation.Internal.Conversions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

public enum DocStatus { Draft, Final }

/// <summary>An enum over a number wider than an int, and one over a narrower one: a cast of each to an int is another conversion.</summary>
public enum DocSpan : long { Near, Far }

public enum DocSize : byte { Small, Large }

/// <summary>An enum over an unsigned number: no negative number is a value of it.</summary>
public enum DocBits : uint { None, One }

public sealed class DocAddress
{
    public string City { get; set; } = "";
    public string? Zip { get; set; }
}

/// <summary>A value object over a string, and one over an enum: a struct, so that a property of it can be a <c>Nullable&lt;T&gt;</c>.</summary>
public readonly record struct DocTag(string Value);

public readonly record struct DocLevel(DocStatus Value);

public readonly record struct DocReach(DocSpan Value);

public readonly record struct DocFit(DocSize Value);

public struct DocSpot
{
    public string City { get; set; }
}

public struct DocInner
{
    public string Code { get; set; }
}

/// <summary>A struct with a member of its own that is named as <c>Nullable&lt;T&gt;</c> names its value.</summary>
public struct DocCrate
{
    public DocInner Value { get; set; }
    public string Code { get; set; }
}

/// <summary>One property of each shape the translator tells apart: nullable or not, by annotation and by type.</summary>
public sealed class Doc
{
    public string Code { get; set; } = "";
    public string? Name { get; set; }
    public int Rank { get; set; }
    public int? Score { get; set; }
    public decimal Price { get; set; }
    public bool Active { get; set; }
    public bool? Flag { get; set; }
    public char Grade { get; set; }
    public DocStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DocAddress Address { get; set; } = new();

    // A struct that can be null is read through Nullable<T>.Value, which is no property of a model.
    public DocTag Label { get; set; }
    public DocTag? Nick { get; set; }
    public DocLevel? Level { get; set; }
    public DocSpot? Spot { get; set; }
    public DocCrate? Crate { get; set; }
    public DateTime? ClosedAt { get; set; }

    // An enum that can be null, one over a long and one over a byte, and each behind a value object.
    public DocStatus? Stage { get; set; }
    public DocSpan Span { get; set; }
    public DocSize Size { get; set; }
    public DocReach Reach { get; set; }
    public DocFit Fit { get; set; }
    public DocBits Bits { get; set; }

    // One of each numeric type, for the conversions: C# promotes the operands of a comparison.
    public sbyte Signed { get; set; }
    public byte Tiny { get; set; }
    public short Small { get; set; }
    public ushort Port { get; set; }
    public uint Count { get; set; }
    public long Big { get; set; }
    public ulong Huge { get; set; }
    public float Ratio { get; set; }
    public double Weight { get; set; }
    public decimal? Discount { get; set; }

    // More that can be null, for a ?? inside a ??.
    public string? Alias { get; set; }
    public string? Title { get; set; }
    public int? Bonus { get; set; }
    public long? Total { get; set; }
}

/// <summary>
/// The lambda translator, rule by rule. The rules are 5.x's, and each was written after a failure:
/// an index no query used, a unique index that let duplicates in, a migration that failed at apply.
/// What these tests hold is the template; that the template is what EF Core's own queries write is
/// the parity sweep's to hold (issue 26).
/// </summary>
[TestClass]
public sealed class LambdaTranslatorTests
{
    private const string Whitespace = @"E' \t\n\r'";

    private static string E<T>(Expression<Func<Doc, T>> lambda) => LambdaTranslator.Expression(lambda, Shipped.Spelling);

    private static string P(Expression<Func<Doc, bool>> lambda) => LambdaTranslator.Predicate(lambda, Shipped.Spelling);

    private static string Refused(Func<string> translate) => Assert.ThrowsExactly<NotSupportedException>(() => translate()).Message;

    // ---- expressions ------------------------------------------------------------------------------------

    [TestMethod]
    public void A_property_path_stays_a_placeholder_for_the_resolver()
    {
        Assert.AreEqual("{Code}", E(x => x.Code));
        Assert.AreEqual("{Address.City}", E(x => x.Address.City));
        Assert.AreEqual("{Score}", E(x => x.Score!.Value), "Nullable<T>.Value is the column itself, as in EF Core's queries.");
    }

    /// <summary>
    /// <c>Value</c> of a <c>Nullable&lt;T&gt;</c> is C#'s way to the value and no property of a
    /// model: the column itself at the end of a path, and no segment inside one. It was a
    /// segment, and <c>x.Nick.Value.Value</c> over a <c>DocTag?</c> was the path
    /// <c>Nick.Value.Value</c>, which no resolver takes (issue 261). Over a struct mapped as a
    /// complex property the path named no property either, and where the struct has a member of
    /// its own that is named <c>Value</c>, it named that member: <c>x.Crate.Value.Code</c> was
    /// <c>Crate.Value.Code</c>, the code of another object (issue 270).
    /// </summary>
    [TestMethod]
    public void The_value_of_a_nullable_is_no_segment_of_a_path()
    {
        Assert.AreEqual("{Nick.Value}", E(x => x.Nick!.Value.Value));
        Assert.AreEqual("{Label.Value}", E(x => x.Label.Value), "The same member of a property that cannot be null: one path for both.");
        Assert.AreEqual("lower({Nick.Value})", E(x => x.Nick!.Value.Value.ToLower()));

        Assert.AreEqual("{Spot.City}", E(x => x.Spot!.Value.City));
        Assert.AreEqual("{Crate.Code}", E(x => x.Crate!.Value.Code));
        Assert.AreEqual("{Crate.Value.Code}", E(x => x.Crate!.Value.Value.Code), "The struct's own member is a segment like any other.");

        // A member of a scalar is refused as before, also below a nullable's value.
        StringAssert.Contains(Refused(() => E(x => x.ClosedAt!.Value.Year)), "reads Year of a DateTime");
    }

    /// <summary>
    /// The member of a struct that can be null is null when the property is, whatever the
    /// member's own type says: <c>DocTag.Value</c> is a string that is never null, and the column
    /// of a <c>DocTag?</c> is. Compared, it is written with the null test EF Core's query has for
    /// the same comparison on the property, which keeps the rows where the property is null. (C#
    /// itself has no answer for such a row: <c>Nullable&lt;T&gt;.Value</c> throws.)
    /// </summary>
    [TestMethod]
    public void A_member_of_a_struct_that_can_be_null_is_null_with_it()
    {
        Assert.AreEqual("({Nick.Value} <> 'none' OR {Nick.Value} IS NULL)", P(x => x.Nick!.Value.Value != "none"));
        Assert.AreEqual("{Label.Value} <> 'none'", P(x => x.Label.Value != "none"), "The control: the same member of a property that cannot be null.");
        Assert.AreEqual("({Nick} IS NOT NULL AND {Nick.Value} <> 'none')", P(x => x.Nick != null && x.Nick.Value.Value != "none"));
        Assert.AreEqual("{Nick.Value} = 'none'", P(x => x.Nick!.Value.Value == "none"));
        Assert.AreEqual("(lower({Nick.Value}) <> 'none' OR {Nick.Value} IS NULL)", P(x => x.Nick!.Value.Value.ToLower() != "none"));
        Assert.AreEqual("{Nick} IS NOT NULL", P(x => x.Nick.HasValue));

        // An enum behind it is the model's to write, like any enum compared with a value (issue 180).
        Assert.AreEqual($"({{Level.Value}} <> {LambdaTranslator.BoundLater} OR {{Level.Value}} IS NULL)", P(x => x.Level!.Value.Value != DocStatus.Final));
    }

    /// <summary>
    /// Spelled as Npgsql's query translation spells them, character for character. <c>btrim(x)</c>
    /// alone trims spaces: a unique index on it let 'Y\t' and 'Y' coexist where Trim() says equal.
    /// And <c>substring</c>, not <c>substr</c>: they are different functions to the planner.
    /// </summary>
    [TestMethod]
    public void String_methods_are_written_as_the_providers_queries_write_them()
    {
        Assert.AreEqual("lower({Code})", E(x => x.Code.ToLower()));
        Assert.AreEqual("upper({Code})", E(x => x.Code.ToUpper()));
        Assert.AreEqual($"btrim({{Code}}, {Whitespace})", E(x => x.Code.Trim()));
        Assert.AreEqual($"ltrim({{Code}}, {Whitespace})", E(x => x.Code.TrimStart()));
        Assert.AreEqual($"rtrim({{Code}}, {Whitespace})", E(x => x.Code.TrimEnd()));
        Assert.AreEqual("replace({Code}, 'a', 'b')", E(x => x.Code.Replace("a", "b")));
        Assert.AreEqual("length({Code})", E(x => x.Code.Length));
        Assert.AreEqual("lower(replace({Address.City}, ' ', ''))", E(x => x.Address.City.Replace(" ", "").ToLower()));
    }

    /// <summary>.NET counts from 0 and SQL from 1. A start known at the declaration is folded, as EF Core folds it.</summary>
    [TestMethod]
    public void A_substring_starts_one_later()
    {
        var start = 2;

        Assert.AreEqual("substring({Code}, 2)", E(x => x.Code.Substring(1)));
        Assert.AreEqual("substring({Code}, 3, 4)", E(x => x.Code.Substring(start, 4)));
        Assert.AreEqual("substring({Code}, ({Rank} + 1))", E(x => x.Code.Substring(x.Rank)));
    }

    /// <summary>
    /// A null handed to a function the spelling writes is refused where the lambda is written
    /// (#228). The function is NULL when an input is, so <c>x.Code.Replace("x", null)</c> was
    /// <c>replace("Code", 'x', NULL)</c>, NULL for every row, and a condition over it held for
    /// none; C# takes a null newValue for an empty string and throws for a null oldValue. EF
    /// Core's query writes the same SQL, so the sweep cannot see it. Each input that reads nothing
    /// from the entity is asked, in every form that says null: the literal, <c>default</c>, a
    /// cast, a captured variable, and under a null test, where the call itself never reached the
    /// dispatch and the condition was <c>NULL IS NULL</c>. Under both shipped spellings.
    /// </summary>
    [TestMethod]
    public void A_null_handed_to_a_method_of_the_spelling_is_refused()
    {
        // The premise, in C#: a null newValue is an empty one, and a null oldValue throws, for every row.
        var row = new Doc { Code = "axa" };
        Assert.AreEqual("aa", ((Expression<Func<Doc, string>>)(x => x.Code.Replace("x", null))).Compile()(row));
        Assert.ThrowsExactly<ArgumentNullException>(() => ((Expression<Func<Doc, string>>)(x => x.Code.Replace(null!, "b"))).Compile()(row));

        // And in SQL: replace is NULL when an input is, for the row C# answers "aa" for. SQLite
        // stands for the servers here, which say the same of their replace: a statement of the
        // spelling with the column put in.
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT replace('axa', 'x', NULL) IS NULL AND replace('axa', NULL, 'b') IS NULL";
            Assert.AreEqual(1L, command.ExecuteScalar());
        }

        string? none = null;
        const string? Nothing = null;
        (string Label, LambdaExpression Lambda, string Parameter)[] rows =
        [
            ("the newValue", (Expression<Func<Doc, string>>)(x => x.Code.Replace("x", null)), "its argument 'newValue'"),
            ("the oldValue", (Expression<Func<Doc, string>>)(x => x.Code.Replace(null!, "b")), "its argument 'oldValue'"),
            ("default", (Expression<Func<Doc, string>>)(x => x.Code.Replace("x", default(string))), "its argument 'newValue'"),
            ("a cast", (Expression<Func<Doc, string>>)(x => x.Code.Replace("x", (string?)null)), "its argument 'newValue'"),
            ("a constant", (Expression<Func<Doc, string>>)(x => x.Code.Replace("x", Nothing)), "its argument 'newValue'"),
            ("a captured variable", (Expression<Func<Doc, string>>)(x => x.Code.Replace("x", none)), "its argument 'newValue'"),
            ("under another method", (Expression<Func<Doc, string>>)(x => x.Code.Replace("x", null).ToLower()), "its argument 'newValue'"),
            ("a column that can be null", (Expression<Func<Doc, string>>)(x => x.Name!.Replace("x", null)), "its argument 'newValue'"),
            ("the value it is called on", (Expression<Func<Doc, string>>)(x => none!.Replace(x.Code, "b")), "the value it is called on"),
            ("compared", (Expression<Func<Doc, bool>>)(x => x.Code.Replace("x", null) == "aa"), "its argument 'newValue'"),
            ("compared with null", (Expression<Func<Doc, bool>>)(x => x.Code.Replace("x", null) == null), "its argument 'newValue'"),
            ("negated", (Expression<Func<Doc, bool>>)(x => !(x.Name!.Replace("x", null) != "aa")), "its argument 'newValue'"),
        ];

        foreach (var spelling in new[] { Shipped.Spelling, CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling })
        foreach (var (label, lambda, parameter) in rows)
        {
            var refused = Refused(() => lambda.ReturnType == typeof(bool) ? LambdaTranslator.Predicate(lambda, spelling) : LambdaTranslator.Expression(lambda, spelling));
            StringAssert.Contains(refused, "hands null to String.Replace as " + parameter, $"{label} under {spelling.Provider}'s spelling");
            StringAssert.Contains(refused, "an empty string (\"\")", $"{label}: the message says what to write.");
        }

        // Without a null, each is written as before.
        var empty = "";
        Assert.AreEqual("replace({Code}, 'x', '')", E(x => x.Code.Replace("x", "")));
        Assert.AreEqual("replace({Code}, 'x', '')", E(x => x.Code.Replace("x", empty)));
        Assert.AreEqual("replace({Code}, 'x', '')", E(x => x.Code.Replace("x", null + "")), "A concatenation with null is C#'s, and an empty string.");
        Assert.AreEqual("replace({Code}, 'x', coalesce({Name}, ''))", E(x => x.Code.Replace("x", x.Name ?? "")), "A column that can be null is refused by itself (#550).");
        Assert.AreEqual("replace({Code}, 'x', '') = 'aa'", P(x => x.Code.Replace("x", "") == "aa"));
        Assert.AreEqual("REPLACE({Code}, N'x', N'')", LambdaTranslator.Expression((Expression<Func<Doc, string>>)(x => x.Code.Replace("x", "")), CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling));
    }

    /// <summary>
    /// Which inputs a null can reach: of the methods the shipped spellings translate, the two
    /// arguments of <c>Replace</c> alone take a type that holds null. <c>Substring</c> takes an
    /// int: a <c>Nullable&lt;int&gt;</c> needs a cast there, which throws in C# where the lambda
    /// is written. A method added to a table with such a parameter fails here until it has its
    /// row in the test above.
    /// </summary>
    [TestMethod]
    public void The_inputs_a_null_can_reach_are_Replaces_two()
    {
        foreach (var spelling in new[] { Shipped.Spelling, CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling })
        {
            var nullable = spelling.Methods.Keys
                .SelectMany(method => method.GetParameters().Select(parameter => (method, parameter)))
                .Where(pair => !pair.parameter.ParameterType.IsValueType || Nullable.GetUnderlyingType(pair.parameter.ParameterType) is not null)
                .Select(pair => $"{pair.method.Name}.{pair.parameter.Name}")
                .Order(StringComparer.Ordinal)
                .ToList();

            CollectionAssert.AreEqual(new[] { "Replace.newValue", "Replace.oldValue" }, nullable, spelling.Provider);
        }
    }

    /// <summary>
    /// C# concatenates null as an empty string and PostgreSQL's <c>||</c> returns NULL. An index on
    /// <c>"Code" || "Name"</c> held NULL for every row without a name: it served no EF Core query
    /// and, unique, checked none of those rows.
    /// </summary>
    [TestMethod]
    public void A_concatenation_coalesces_what_can_be_null()
    {
        string? none = null;
        var prefix = "p-";

        Assert.AreEqual("({Code} || {Address.City})", E(x => x.Code + x.Address.City));
        Assert.AreEqual("({Code} || coalesce({Name}, ''))", E(x => x.Code + x.Name));
        Assert.AreEqual("({Code} || {Rank})", E(x => x.Code + x.Rank));
        Assert.AreEqual("({Code} || coalesce({Score}::text, ''))", E(x => x.Code + x.Score), "COALESCE needs one type.");
        Assert.AreEqual("('p-' || {Code})", E(x => prefix + x.Code));
        Assert.AreEqual("({Code} || '')", E(x => x.Code + none));
    }

    [TestMethod]
    public void A_null_coalescing_is_a_coalesce()
        => Assert.AreEqual("coalesce({Name}, 'none')", E(x => x.Name ?? "none"));

    /// <summary>
    /// A chain of <c>??</c> is one <c>coalesce</c> of its operands, however the lambda groups it,
    /// which is how EF Core's query writes it. It was written operand by operand,
    /// <c>coalesce(a, coalesce(b, c))</c>, another expression to PostgreSQL's planner than the
    /// query's <c>COALESCE(a, b, c)</c>: the index was built and kept up to date, and no query
    /// written with the same lambda used it (#519).
    /// </summary>
    [TestMethod]
    public void A_chain_of_null_coalescing_is_one_coalesce_however_it_is_grouped()
    {
        Assert.AreEqual("coalesce({Name}, {Alias}, {Code})", E(x => x.Name ?? x.Alias ?? x.Code), "On the right, as C# reads a ?? b ?? c.");
        Assert.AreEqual("coalesce({Name}, {Alias}, {Code})", E(x => (x.Name ?? x.Alias) ?? x.Code), "On the left.");
        Assert.AreEqual("coalesce({Name}, {Alias}, {Title}, 'none')", E(x => (x.Name ?? x.Alias) ?? (x.Title ?? "none")), "On both sides.");
        Assert.AreEqual("coalesce({Name}, {Alias}, {Title}, {Code})", E(x => x.Name ?? x.Alias ?? x.Title ?? x.Code));
        Assert.AreEqual("coalesce({Score}, {Bonus}, 5)", E(x => x.Score ?? x.Bonus ?? 5));

        // Under a conversion to Nullable<T>, for which a query writes nothing.
        Assert.AreEqual("coalesce({Score}, {Bonus}, 5)", E(x => x.Score ?? (int?)(x.Bonus ?? 5)));

        // A chain that is an operand of something else is one operand there, and what is an
        // operand of the chain is one operand of it.
        Assert.AreEqual("lower(coalesce({Name}, {Alias}, {Code}))", E(x => (x.Name ?? x.Alias ?? x.Code).ToLower()));
        Assert.AreEqual("coalesce(lower({Name}), {Alias}, {Code})", E(x => x.Name!.ToLower() ?? x.Alias ?? x.Code));
        Assert.AreEqual("coalesce({Name}, ({Code} || {Address.City}), {Alias})", E(x => x.Name ?? (x.Code + x.Address.City) ?? x.Alias));

        // The coalesce a concatenation puts around an operand that can be null stays around
        // the chain: COALESCE(COALESCE(a, b, c), '') in the query too.
        Assert.AreEqual("({Code} || coalesce(coalesce({Name}, {Alias}, {Title}), ''))", E(x => x.Code + (x.Name ?? x.Alias ?? x.Title)));

        // Two operands are what they were.
        Assert.AreEqual("coalesce({Name}, {Alias})", E(x => x.Name ?? x.Alias));
    }

    /// <summary>
    /// Under a widening a query writes a cast, <c>COALESCE("Total", COALESCE("Score", "Bonus")::bigint)</c>,
    /// and what is under the cast is one operand of the outer chain. The widening itself is
    /// left out of a template, as everywhere, and PostgreSQL puts the same cast there unasked.
    /// </summary>
    [TestMethod]
    public void A_chain_under_a_widening_is_one_operand_of_the_chain_around_it()
    {
        Assert.AreEqual("coalesce({Total}, coalesce({Score}, {Bonus}))", E(x => x.Total ?? (x.Score ?? x.Bonus)));
        Assert.AreEqual("coalesce({Total}, coalesce({Score}, {Bonus}, 5))", E(x => x.Total ?? (long)(x.Score ?? x.Bonus ?? 5)));
    }

    /// <summary>
    /// The null test of a chain is over the inputs of the whole chain in one group, as EF Core
    /// writes it, and there is none where the last input cannot be null.
    /// </summary>
    [TestMethod]
    public void The_null_test_of_a_chain_is_one_group_of_its_inputs()
    {
        Assert.AreEqual("(coalesce({Name}, {Alias}, {Title}) <> 'a' OR ({Name} IS NULL AND {Alias} IS NULL AND {Title} IS NULL))",
            P(x => (x.Name ?? x.Alias ?? x.Title) != "a"));
        Assert.AreEqual("(coalesce({Name}, {Alias}, {Title}) <> 'a' OR ({Name} IS NULL AND {Alias} IS NULL AND {Title} IS NULL))",
            P(x => ((x.Name ?? x.Alias) ?? x.Title) != "a"));
        Assert.AreEqual("({Name} IS NULL AND {Alias} IS NULL AND {Title} IS NULL)", P(x => (x.Name ?? x.Alias ?? x.Title) == null));
        Assert.AreEqual("({Name} IS NOT NULL OR {Alias} IS NOT NULL OR {Title} IS NOT NULL)", P(x => (x.Name ?? x.Alias ?? x.Title) != null));
        Assert.AreEqual("coalesce({Name}, {Alias}, {Code}) <> 'a'", P(x => (x.Name ?? x.Alias ?? x.Code) != "a"), "The last input cannot be null.");

        // A cast is null when what it casts is: the inputs under a widening are the chain's too.
        Assert.AreEqual("({Total} IS NULL AND {Score} IS NULL AND {Bonus} IS NULL)", P(x => (x.Total ?? (x.Score ?? x.Bonus)) == null));

        // Two inputs are what they were.
        Assert.AreEqual("(coalesce({Name}, {Alias}) <> 'a' OR ({Name} IS NULL AND {Alias} IS NULL))", P(x => (x.Name ?? x.Alias) != "a"));
    }

    /// <summary>
    /// A concatenation is joined from left to right, however the lambda groups it, which is how
    /// EF Core's query writes it: <c>a || b || c</c> for <c>a + (b + c)</c> too. Joined as it was
    /// grouped, <c>a || (b || c)</c> was another expression to PostgreSQL's planner, and the
    /// index served no query written with the same lambda (#519).
    /// </summary>
    [TestMethod]
    public void A_concatenation_is_joined_from_left_to_right_however_it_is_grouped()
    {
        const string three = "(({Code} || {Address.City}) || coalesce({Name}, ''))";
        const string four  = "((({Code} || {Address.City}) || coalesce({Name}, '')) || 'x')";

        Assert.AreEqual(three, E(x => x.Code + x.Address.City + x.Name), "From the left, as C# reads a + b + c, and as before.");
        Assert.AreEqual(three, E(x => x.Code + (x.Address.City + x.Name)), "On the right.");
        Assert.AreEqual(four, E(x => (x.Code + x.Address.City) + (x.Name + "x")), "On both sides.");
        Assert.AreEqual(four, E(x => x.Code + (x.Address.City + (x.Name + "x"))));
        Assert.AreEqual("(({Code} || {Address.City}) || coalesce({Score}::text, ''))", E(x => x.Code + (x.Address.City + x.Score)), "An operand that is no string is cast as before.");
        Assert.AreEqual(three, E(x => CodoMetis.EFCore.SchemaKit.Sql.Unchecked(x.Code + (object)(x.Address.City + x.Name))), "Under a conversion to what a string already is.");

        // A concatenation that is an operand of something else is one operand there.
        Assert.AreEqual("({Code} || lower(({Address.City} || coalesce({Name}, ''))))", E(x => x.Code + (x.Address.City + x.Name).ToLower()));
        Assert.AreEqual("coalesce({Name}, (({Code} || {Address.City}) || coalesce({Alias}, '')))", E(x => x.Name ?? (x.Code + (x.Address.City + x.Alias))));

        // Two operands are what they were.
        Assert.AreEqual("({Code} || coalesce({Name}, ''))", E(x => x.Code + x.Name));
    }

    /// <summary>
    /// An operand that reads nothing from the entity is a value, and stays the one operand it
    /// was, also where it is a <c>??</c> or a concatenation of values itself: PostgreSQL folds
    /// <c>'a' || 'b'</c> to the one constant EF Core's query has there before it compares an
    /// index with a query, and could not fold it once its parts were operands of the chain.
    /// </summary>
    [TestMethod]
    public void A_value_that_is_a_chain_itself_stays_one_operand()
    {
        string? none = null;
        var (a, b) = ("a", "b");

        Assert.AreEqual("({Code} || ('a' || 'b'))", E(x => x.Code + (a + b)));
        Assert.AreEqual("coalesce({Name}, coalesce(NULL, 'a'))", E(x => x.Name ?? (none ?? a)));
    }

    /// <summary>A captured value is known where the lambda is written: it is evaluated and written as a literal.</summary>
    [TestMethod]
    public void A_literal_is_written_so_that_it_is_the_same_everywhere()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            // A German thread must never turn 1.5 into 1,5.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var rate = 1.5m;
            var holder = new Doc { Code = "it's" };

            Assert.AreEqual("{Price} > 1.5", P(x => x.Price > rate));
            Assert.AreEqual("coalesce({Name}, 'it''s')", E(x => x.Name ?? holder.Code), "A member of a captured object is a value, not a path.");
            Assert.AreEqual("coalesce({Name}, '{draft}')", E(x => x.Name ?? "{draft}"), "Inside quotes a brace is no placeholder and needs no escape.");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [TestMethod]
    public void What_has_no_translation_is_refused_where_the_lambda_is_written()
    {
        var id = Guid.NewGuid();
        var at = new DateTime(2026, 1, 1);
        Expression<Func<Doc, Doc, string>> two = (a, b) => a.Code;

        // A member of a scalar is no property the model maps: it passed as a path once and failed at `migrations add`.
        StringAssert.Contains(Refused(() => E(x => x.CreatedAt.Year)), "reads Year of a DateTime");
        StringAssert.Contains(Refused(() => E(x => x.Code.PadLeft(3))), "has no translation in a declaration");
        StringAssert.Contains(Refused(() => E(x => x.Code.Trim('x'))), "has no translation in a declaration");
        StringAssert.Contains(Refused(() => E(x => x.Rank + 1)), "has no translation in a declaration");

        // A DateTime or a Guid is IFormattable too, and came out as bare text that is not SQL.
        StringAssert.Contains(Refused(() => E(x => id)), "A value of type 'Guid' cannot be written as a SQL literal");
        StringAssert.Contains(Refused(() => E(x => x.Code + at)), "A value of type 'DateTime' cannot be written as a SQL literal");

        // Compared with a property, such a value is the property's mapping's to write, which only
        // the model has (issue 180). Where the lambda is written it is a mark, and not refused.
        Assert.AreEqual($"{{CreatedAt}} > {LambdaTranslator.BoundLater}", P(x => x.CreatedAt > at));

        StringAssert.Contains(Refused(() => LambdaTranslator.Expression(two, Shipped.Spelling)), "takes 2 parameters");
        StringAssert.Contains(Refused(() => LambdaTranslator.Predicate(two, Shipped.Spelling)), "takes 2 parameters");
    }

    // ---- predicates: comparisons and null ------------------------------------------------------------------

    [TestMethod]
    public void A_comparison_of_what_cannot_be_null_is_written_plainly()
    {
        Assert.AreEqual("{Rank} > 5", P(x => x.Rank > 5));
        Assert.AreEqual("{Rank} >= 5", P(x => x.Rank >= 5));
        Assert.AreEqual("{Rank} < 5", P(x => x.Rank < 5));
        Assert.AreEqual("{Rank} <= 5", P(x => x.Rank <= 5));
        Assert.AreEqual("{Code} = 'a'", P(x => x.Code == "a"));
        Assert.AreEqual("{Code} <> 'a'", P(x => x.Code != "a"));
        Assert.AreEqual("{Score} > 5", P(x => x.Score > 5));
        Assert.AreEqual("length({Code}) > 3", P(x => x.Code.Length > 3));
    }

    /// <summary>
    /// C# compares with two-valued logic: <c>x.Name != "a"</c> is true for a null name. SQL's
    /// <c>&lt;&gt;</c> is NULL there, and a partial index or a constraint whose predicate is NULL
    /// leaves the row out. A unique index "among rows that are not blocked" stopped covering the
    /// rows whose tag is null. So the comparison is written as EF Core writes the same lambda.
    /// </summary>
    [TestMethod]
    public void A_comparison_of_what_can_be_null_keeps_the_rows_csharp_keeps()
    {
        Assert.AreEqual("({Name} <> 'a' OR {Name} IS NULL)", P(x => x.Name != "a"));
        Assert.AreEqual("{Name} = 'a'", P(x => x.Name == "a"), "An equality with a value that is not null is false for null on both sides.");
        Assert.AreEqual("({Name} = {Address.Zip} OR ({Name} IS NULL AND {Address.Zip} IS NULL))", P(x => x.Name == x.Address.Zip));
        Assert.AreEqual(
            "(({Name} <> {Address.Zip} OR {Name} IS NULL OR {Address.Zip} IS NULL) AND ({Name} IS NOT NULL OR {Address.Zip} IS NOT NULL))",
            P(x => x.Name != x.Address.Zip));

        // A function the translator accepts is strict: lower(x) is null exactly when x is, so the test is on the column.
        Assert.AreEqual("(lower({Name}) <> 'a' OR {Name} IS NULL)", P(x => x.Name!.ToLower() != "a"));
        Assert.AreEqual("({Name} <> {Code} OR {Name} IS NULL)", P(x => x.Name != x.Code));
    }

    [TestMethod]
    public void A_comparison_with_null_is_a_null_test()
    {
        string? none = null;

        Assert.AreEqual("{Name} IS NULL", P(x => x.Name == null));
        Assert.AreEqual("{Name} IS NOT NULL", P(x => x.Name != null));
        Assert.AreEqual("{Name} IS NULL", P(x => null == x.Name));
        Assert.AreEqual("{Name} IS NULL", P(x => x.Name == none), "A captured variable that holds null read `= NULL` once.");
        Assert.AreEqual("{Score} IS NOT NULL", P(x => x.Score != null));
        Assert.AreEqual("{Name} IS NULL", P(x => x.Name!.ToLower() == null), "Over the column the operand is null through.");
        Assert.AreEqual("{Flag} IS NOT NULL", P(x => x.Flag.HasValue));
        Assert.AreEqual("{Flag} IS NULL", P(x => !x.Flag.HasValue));
    }

    // ---- predicates: boolean structure -------------------------------------------------------------------

    [TestMethod]
    public void Boolean_structure_is_kept_with_its_grouping()
    {
        var on = true;

        Assert.AreEqual("({Rank} > 5 AND {Active})", P(x => x.Rank > 5 && x.Active));
        Assert.AreEqual("({Rank} > 5 OR ({Active} AND {Code} = 'a'))", P(x => x.Rank > 5 || x.Active && x.Code == "a"));
        Assert.AreEqual("{Active}", P(x => x.Active));
        Assert.AreEqual("{Flag}", P(x => x.Flag!.Value));
        Assert.AreEqual("NOT ({Active})", P(x => !x.Active));
        Assert.AreEqual("TRUE", P(x => on), "A captured flag is baked in.");
        Assert.AreEqual("({Active} AND NOT (TRUE))", P(x => x.Active && !on), "A negated flag is not folded: 5.x wrote it so, and a stored template must not change.");
    }

    /// <summary>
    /// A negation over a comparison that can be NULL is pushed down to it: wrapped around it,
    /// <c>NOT (NULL)</c> is NULL where C# has true. Over what cannot be null it stays a NOT.
    /// </summary>
    [TestMethod]
    public void A_negation_is_pushed_down_to_a_comparison_that_can_be_null()
    {
        Assert.AreEqual("NOT ({Rank} > 5)", P(x => !(x.Rank > 5)));
        Assert.AreEqual("({Name} <> 'a' OR {Name} IS NULL)", P(x => !(x.Name == "a")));
        Assert.AreEqual("{Name} = 'a'", P(x => !(x.Name != "a")));

        // PostgreSQL's spelling keeps the NOT over everything that cannot be null (#412): a stored
        // condition does not move.
        Assert.AreEqual("NOT ({Code} = 'a')", P(x => !(x.Code == "a")));
        Assert.AreEqual("NOT ({Name} IS NULL)", P(x => !(x.Name == null)));
        Assert.AreEqual("NOT (({Rank} > 5 AND {Active}))", P(x => !(x.Rank > 5 && x.Active)));
        Assert.AreEqual("NOT (({Rank} > 5 OR {Active}))", P(x => !(x.Rank > 5 || x.Active)));
        Assert.AreEqual("NOT (NOT ({Rank} > 5))", P(x => !!(x.Rank > 5)));
        Assert.AreEqual("({Active} AND NOT ({Rank} > 5))", P(x => x.Active && !(x.Rank > 5)));

        // De Morgan on the way down, and the complement for a comparison that cannot be null.
        Assert.AreEqual("(({Name} <> 'a' OR {Name} IS NULL) OR {Rank} <= 5)", P(x => !(x.Name == "a" && x.Rank > 5)));
        Assert.AreEqual("(({Name} <> 'a' OR {Name} IS NULL) AND {Rank} < 5)", P(x => !(x.Name == "a" || x.Rank >= 5)));

        // C#'s lifted comparison is false for a null, so its negation is true there. EF Core writes that as a CASE.
        Assert.AreEqual("CASE WHEN {Score} > 5 THEN FALSE ELSE TRUE END", P(x => !(x.Score > 5)));
    }

    /// <summary>
    /// C# compares chars as ints: <c>x.Grade == 'A'</c> arrives as <c>Convert(x.Grade) == 65</c>,
    /// and 65 met a character column, which PostgreSQL refuses at apply.
    /// </summary>
    [TestMethod]
    public void A_char_is_compared_as_the_char_it_was_written_as()
    {
        Assert.AreEqual("{Grade} = 'A'", P(x => x.Grade == 'A'));
        Assert.AreEqual("'A' <> {Grade}", P(x => 'A' != x.Grade));
        Assert.AreEqual("{Grade} = 'A'", P(x => x.Grade == 65));
    }

    /// <summary>
    /// A number no char has wrapped round to another char: <c>x.Grade == 65601</c>, which C# never
    /// holds, was stored as <c>{Grade} = 'A'</c>, and <c>x.Grade &gt; -1</c>, which it always holds,
    /// as a comparison with U+FFFF (#168). Refused on either side, written or captured.
    /// </summary>
    [TestMethod]
    public void A_char_compared_with_a_number_no_char_has_is_refused()
    {
        var captured = 65601;

        foreach (var translate in new Func<string>[]
                 {
                     () => P(x => x.Grade == 65601),
                     () => P(x => x.Grade < 70000),
                     () => P(x => x.Grade > -1),
                     () => P(x => 65536 != x.Grade),
                     () => P(x => x.Grade == captured),
                 })
            StringAssert.Contains(Refused(translate), "which no char has");
    }

    /// <summary>
    /// How an enum is stored depends on the property's value conversion, which is not known here:
    /// <c>Status == Status.Final</c> would compare a text column against 1 and fail at apply.
    /// </summary>
    [TestMethod]
    public void What_a_predicate_cannot_say_is_refused()
    {
        // An enum against an enum: how each is stored is not the lambda's to know, and two columns
        // have two mappings. Against a value it is the model's to write (issue 180).
        StringAssert.Contains(Refused(() => P(x => x.Status == x.Status)), "compares an enum");
        Assert.AreEqual($"{{Status}} = {LambdaTranslator.BoundLater}", P(x => x.Status == DocStatus.Final));
        Assert.AreEqual($"({{Status}} <> {LambdaTranslator.BoundLater} AND {{Active}})", P(x => x.Status != DocStatus.Draft && x.Active));
        StringAssert.Contains(Refused(() => P(x => x.Code.Contains("a"))), "has no translation in a declaration's predicate");
        StringAssert.Contains(Refused(() => P(x => x.Code.PadLeft(3) == "a")), "has no translation in a declaration");
    }

    /// <summary>Facts that say a boolean is stored as something else, and have nothing to say what that is.</summary>
    private sealed class AFlagStoredAsNobodyKnowsWhat : TranslationFacts
    {
        public override bool OfTheModel => true;
        public override bool? CanBeNull(string path) => false;
        public override MappedLiteral? Literal(string path, object value) => null;
        public override MappedLiteral? StoredLiteral(string path, object value) => null;
        public override bool KeepsOrder(string path) => true;
        public override bool IsBooleanColumn(string path) => false;
    }

    /// <summary>
    /// A boolean that is stored as something else is compared with what true is stored as. Where
    /// nothing says what that is, there is no condition: <c>{Active} = </c> with nothing behind
    /// the sign was stored, and scaffolded into a migration that is no SQL (issue 271).
    /// </summary>
    [TestMethod]
    public void A_stored_flag_without_a_value_to_compare_with_is_refused()
    {
        Expression<Func<Doc, bool>> flag = x => x.Active;
        Expression<Func<Doc, bool>> negated = x => !x.Active;

        foreach (var lambda in new[] { flag, negated })
            StringAssert.Contains(
                Assert.ThrowsExactly<NotSupportedException>(() => LambdaTranslator.Predicate(lambda, Shipped.Spelling, new AFlagStoredAsNobodyKnowsWhat())).Message,
                "has no translation in a declaration's predicate");
    }

    // ---- conversions ---------------------------------------------------------------------------------------

    // The conversions of what the lambda reads from the entity, as the compiler wrote them: a row
    // below states them, so that it tests the tree it says it tests.
    private static string Conversions(LambdaExpression lambda)
    {
        var found = new ConversionFinder(lambda.Parameters[0]);
        found.Visit(lambda.Body);
        return string.Join(", ", found.Found);
    }

    private sealed class ConversionFinder(ParameterExpression root) : ExpressionVisitor
    {
        public List<string> Found { get; } = [];

        protected override Expression VisitUnary(UnaryExpression node)
        {
            // The node the compiler wrote is part of what a row states: ConvertChecked in a checked context.
            if (node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked && new ParameterSeeker(root).Sees(node))
                Found.Add($"{(node.NodeType == ExpressionType.ConvertChecked ? "checked " : "")}{Name(node.Operand.Type)}->{Name(node.Type)}");
            return base.VisitUnary(node);
        }

        private static string Name(Type type) => Nullable.GetUnderlyingType(type) is { } underlying ? underlying.Name + "?" : type.Name;
    }

    private sealed class ParameterSeeker(ParameterExpression root) : ExpressionVisitor
    {
        private bool _seen;

        public bool Sees(Expression node)
        {
            Visit(node);
            return _seen;
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            _seen |= node == root;
            return node;
        }
    }

    private static void Silent(string template, string conversions, Expression<Func<Doc, bool>> lambda)
    {
        Assert.AreEqual(conversions, Conversions(lambda), $"What the compiler wrote for {lambda}");
        Assert.AreEqual(template, LambdaTranslator.Predicate(lambda, Shipped.Spelling), lambda.ToString());
    }

    private static void RefusedConversion(string conversion, Expression<Func<Doc, bool>> lambda)
    {
        StringAssert.Contains(Conversions(lambda), conversion.Replace(" to ", "->"), $"What the compiler wrote for {lambda}");
        StringAssert.Contains(Refused(() => LambdaTranslator.Predicate(lambda, Shipped.Spelling)), $"converts {conversion}.", lambda.ToString());
    }

    /// <summary>
    /// Issue 103: every conversion was left out of the template, so <c>(int)x.Price == 2</c> was
    /// stored as <c>{Price} = 2</c>. For a price of 2.5 the lambda holds and the predicate does not:
    /// the row is outside the constraint, and nothing said so.
    /// </summary>
    [TestMethod]
    public void A_cast_that_can_change_the_value_is_refused_where_it_is_written()
    {
        var message = Refused(() => P(x => (int)x.Price == 2));

        StringAssert.Contains(message, "Convert(x.Price, Int32)");
        StringAssert.Contains(message, "converts Decimal to Int32.");
        StringAssert.Contains(message, "x.Amount == 2m");
        StringAssert.Contains(message, "as SQL");

        // In an expression, and where the dispatch takes a conversion off without writing its
        // operand through the same path: a null test, a concatenation of a value that can be null.
        StringAssert.Contains(Refused(() => E(x => (int)x.Price)), "converts Decimal to Int32.");
        StringAssert.Contains(Refused(() => P(x => (int?)x.Discount == null)), "converts Decimal? to Int32?.");
        StringAssert.Contains(Refused(() => P(x => (int?)x.Discount != x.Score)), "converts Decimal? to Int32?.");
        StringAssert.Contains(Refused(() => E(x => x.Code + (int?)x.Discount)), "converts Decimal? to Int32?.");
        StringAssert.Contains(Refused(() => E(x => (x.Score ?? (int)x.Price))), "converts Decimal to Int32.");
        StringAssert.Contains(Refused(() => E(x => x.Code.Substring((int)x.Price))), "converts Decimal to Int32.");

        // A ?? converts its left side in a lambda of its own, which is no Convert under the entity.
        Expression<Func<Doc, decimal>> coalesced = x => x.Score ?? x.Price;
        Assert.IsNotNull(((BinaryExpression)coalesced.Body).Conversion, coalesced.ToString());
        StringAssert.Contains(Refused(() => LambdaTranslator.Expression(coalesced, Shipped.Spelling)), "converts Int32 to Decimal.");
        Assert.AreEqual("coalesce({Score}, {Big})", E(x => x.Score ?? x.Big));
        StringAssert.Contains(Refused(() => P(x => !(x.Active && (int)x.Price > 2))), "converts Decimal to Int32.");
    }

    /// <summary>
    /// What the compiler writes without being asked stays out of the template, as before: each row
    /// states the conversions in its tree and the template it had before the table existed.
    /// </summary>
    [TestMethod]
    public void A_conversion_that_keeps_every_value_is_left_out_as_before()
    {
        // To Nullable<T>, and back, which is .Value.
        Silent("{Score} = {Rank}", "Int32->Int32?", x => x.Score == x.Rank);
        Silent("{Flag} = {Active}", "Boolean->Boolean?", x => x.Flag == x.Active);
        Silent("{Score} > 5", "Int32?->Int32", x => (int)x.Score! > 5);
        Assert.AreEqual(P(x => x.Score!.Value > 5), P(x => (int)x.Score! > 5));

        // Between integer types: C# compares nothing narrower than an int, and widens to the wider side.
        Silent("{Small} = 5", "Int16->Int32", x => x.Small == 5);
        Silent("{Tiny} > 5", "Byte->Int32", x => x.Tiny > 5);
        Silent("{Signed} < 5", "SByte->Int32", x => x.Signed < 5);
        Silent("{Port} = 5", "UInt16->Int32", x => x.Port == 5);
        Silent("{Tiny} = {Small}", "Byte->Int32, Int16->Int32", x => x.Tiny == x.Small);
        Silent("{Rank} = 5", "Int32->Int64", x => x.Rank == 5L);
        Silent("{Rank} < {Big}", "Int32->Int64", x => x.Rank < x.Big);
        Silent("{Small} < {Big}", "Int16->Int64", x => x.Small < x.Big);
        Silent("{Count} = {Rank}", "UInt32->Int64, Int32->Int64", x => x.Count == x.Rank);
        Silent("{Tiny} = {Count}", "Byte->UInt32", x => x.Tiny == x.Count);
        Silent("{Count} <= {Huge}", "UInt32->UInt64", x => x.Count <= x.Huge);
        Silent("{Port} <= {Huge}", "UInt16->UInt64", x => x.Port <= x.Huge);
        Silent("{Score} = {Small}", "Int32->Int32?, Int16->Int32", x => x.Score == x.Small);

        // A char is compared as an int, and the constant goes back to the char it was written as.
        Silent("{Grade} = 'A'", "Char->Int32", x => x.Grade == 'A');

        // To object: C# concatenates through string.Concat(object, object).
        Expression<Func<Doc, string>> concat = x => x.Code + x.Rank;
        Assert.AreEqual("Int32->Object", Conversions(concat));
        Assert.AreEqual("({Code} || {Rank})", LambdaTranslator.Expression(concat, Shipped.Spelling));
    }

    /// <summary>
    /// Issue 126: in a checked context, which a project sets for all of its code with
    /// <c>CheckForOverflowUnderflow</c>, the compiler writes a numeric conversion as another node,
    /// <c>ConvertChecked</c>, and every promoted comparison was refused. Each row is a row of the
    /// test above inside <c>checked(…)</c>: its tree says which node the compiler wrote, and its
    /// template is the one it has unchecked.
    /// </summary>
    [TestMethod]
    public void In_a_checked_context_the_same_conversions_are_left_out()
    {
        // To Nullable<T> of the same type the compiler writes Convert in either context; back, it does not.
        Silent("{Score} = {Rank}", "Int32->Int32?", x => checked(x.Score == x.Rank));
        Silent("{Flag} = {Active}", "Boolean->Boolean?", x => checked(x.Flag == x.Active));
        Silent("{Score} > 5", "checked Int32?->Int32", x => checked((int)x.Score! > 5));

        // Between integer types.
        Silent("{Small} = 5", "checked Int16->Int32", x => checked(x.Small == 5));
        Silent("{Tiny} > 5", "checked Byte->Int32", x => checked(x.Tiny > 5));
        Silent("{Signed} < 5", "checked SByte->Int32", x => checked(x.Signed < 5));
        Silent("{Port} = 5", "checked UInt16->Int32", x => checked(x.Port == 5));
        Silent("{Tiny} = {Small}", "checked Byte->Int32, checked Int16->Int32", x => checked(x.Tiny == x.Small));
        Silent("{Rank} = 5", "checked Int32->Int64", x => checked(x.Rank == 5L));
        Silent("{Rank} < {Big}", "checked Int32->Int64", x => checked(x.Rank < x.Big));
        Silent("{Small} < {Big}", "checked Int16->Int64", x => checked(x.Small < x.Big));
        Silent("{Count} = {Rank}", "checked UInt32->Int64, checked Int32->Int64", x => checked(x.Count == x.Rank));
        Silent("{Tiny} = {Count}", "checked Byte->UInt32", x => checked(x.Tiny == x.Count));
        Silent("{Count} <= {Huge}", "checked UInt32->UInt64", x => checked(x.Count <= x.Huge));
        Silent("{Port} <= {Huge}", "checked UInt16->UInt64", x => checked(x.Port <= x.Huge));
        Silent("{Score} = {Small}", "checked Int32->Int32?, checked Int16->Int32", x => checked(x.Score == x.Small));

        // A char is compared as an int, and the constant goes back to the char it was written as.
        Silent("{Grade} = 'A'", "checked Char->Int32", x => checked(x.Grade == 'A'));

        // To object, for string.Concat, the compiler writes Convert in either context.
        Expression<Func<Doc, string>> concat = x => checked(x.Code + x.Rank);
        Assert.AreEqual("Int32->Object", Conversions(concat));
        Assert.AreEqual("({Code} || {Rank})", LambdaTranslator.Expression(concat, Shipped.Spelling));
    }

    /// <summary>
    /// The places that take a conversion off besides the operand of a plain comparison: a
    /// comparison that can be NULL, a negation pushed down to one, a null test, a concatenation
    /// with an operand that can be null, the refusal of an enum. Each gives what it gives
    /// unchecked (#126).
    /// </summary>
    [TestMethod]
    public void In_a_checked_context_every_rule_reads_through_the_conversion()
    {
        // Null compensation: the operand under the conversion is what can be NULL.
        Assert.AreEqual(P(x => x.Score != x.Small), P(x => checked(x.Score != x.Small)));
        Assert.AreEqual(P(x => !(x.Small < x.Score)), P(x => checked(!(x.Small < x.Score))));
        Assert.AreEqual(P(x => !(x.Small < x.Rank)), P(x => checked(!(x.Small < x.Rank))));
        Assert.AreEqual(P(x => (long?)x.Score == null), P(x => checked((long?)x.Score == null)));
        Assert.AreEqual(P(x => (long?)x.Score != x.Big), P(x => checked((long?)x.Score != x.Big)));
        StringAssert.Contains(Conversions((Expression<Func<Doc, bool>>)(x => checked((long?)x.Score == null))), "checked Int32?->Int64?");

        // A concatenation coalesces the operand under the conversion, and casts it by its own type.
        Assert.AreEqual(E(x => x.Code + (long?)x.Score), E(x => checked(x.Code + (long?)x.Score)));
        Assert.AreEqual(E(x => x.Code + (long)x.Small), E(x => checked(x.Code + (long)x.Small)));

        // An enum compared with a value is the model's to write, checked or not; two enum columns
        // keep their own refusal, which is not a conversion's.
        Assert.AreEqual(P(x => x.Status == DocStatus.Final), P(x => checked(x.Status == DocStatus.Final)));
        Assert.AreEqual(P(x => (int)x.Status == 1), P(x => checked((int)x.Status == 1)));
        StringAssert.Contains(Refused(() => P(x => checked(x.Status == x.Status))), "compares an enum");

        // And a conversion that can change the value is refused as it is unchecked (#103).
        StringAssert.Contains(Refused(() => P(x => checked((int)x.Big == 2))), "converts Int64 to Int32.");
        StringAssert.Contains(Refused(() => P(x => checked(x.Rank > 2.5))), "converts Int32 to Double.");
    }

    /// <summary>
    /// A conversion of a value alone is C#'s to do, and what it returns is written: the value was
    /// written unconverted, <c>2.5</c> for <c>(int)limit</c>.
    /// </summary>
    [TestMethod]
    public void A_conversion_of_a_captured_value_is_done_before_the_value_is_written()
    {
        var limit = 2.5m;
        var grade = 'A';
        char? noGrade = null;
        var third = 1f / 3;

        Assert.AreEqual("{Rank} = 2", P(x => x.Rank == (int)limit));
        Assert.AreEqual("{Price} > 2.5", P(x => x.Price > limit));
        Assert.AreEqual("{Grade} = 'A'", P(x => x.Grade == grade));
        Assert.AreEqual("{Grade} IS NULL", P(x => x.Grade == noGrade));

        // A float met a double column as its own digits, which are another double.
        Assert.AreEqual("{Weight} > " + ((double)third).ToString(CultureInfo.InvariantCulture), P(x => x.Weight > third));
    }

    /// <summary>Each kind of conversion that is not in the table, as the compiler writes it.</summary>
    [TestMethod]
    public void Every_other_conversion_between_numbers_is_refused()
    {
        // To an integer: the fraction goes.
        RefusedConversion("Decimal to Int32", x => (int)x.Price == 2);
        RefusedConversion("Double to Int64", x => (long)x.Weight == 2);
        RefusedConversion("Single to Int32", x => (int)x.Ratio == 2);

        // To a narrower integer, or to one of the other sign: the high bits go.
        RefusedConversion("Int64 to Int32", x => (int)x.Big == 5);
        RefusedConversion("Int32 to Byte", x => (byte)x.Rank == 5);
        RefusedConversion("Int32 to UInt32", x => (uint)x.Rank == 5u);
        RefusedConversion("UInt64 to Int64", x => (long)x.Huge == 5L);

        // To a floating point: (float)16777217 is 16777216f. The compiler writes these unasked,
        // for a constant or a column of the wider type.
        RefusedConversion("Int32 to Single", x => (float)x.Rank == 16777216f);
        RefusedConversion("Int32 to Double", x => x.Rank > 2.5);
        RefusedConversion("Int64 to Double", x => x.Big > x.Weight);
        RefusedConversion("Single to Double", x => x.Ratio > 0.5);
        RefusedConversion("Decimal to Double", x => (double)x.Price > 0.5);

        // To a decimal: every integer is one, but how a database types the comparison is its own rule.
        RefusedConversion("Int32 to Decimal", x => x.Rank > 2.5m);
        RefusedConversion("Int32 to Decimal", x => x.Rank > x.Price);
        RefusedConversion("Double to Decimal", x => (decimal)x.Weight > 2.5m);

        // A char is an int to a comparison only.
        RefusedConversion("Char to Int64", x => (long)x.Grade == 65L);

        // An enum outside a comparison; in one it keeps its own reason.
        StringAssert.Contains(Refused(() => E(x => (int)x.Status)), "converts DocStatus to Int32.");
        Assert.AreEqual($"{{Status}} = {LambdaTranslator.BoundLater}", P(x => (int)x.Status == 1));

        // In a checked context the compiler writes another node, ConvertChecked, held to the same table.
        StringAssert.Contains(Refused(() => P(x => checked((int)x.Big) == 2)), "converts Int64 to Int32.");
    }

    private static void Kept(string path, string conversions, Expression<Func<Doc, bool>> lambda)
    {
        Assert.AreEqual(conversions, Conversions(lambda), $"What the compiler wrote for {lambda}");
        StringAssert.StartsWith(LambdaTranslator.Predicate(lambda, Shipped.Spelling), $"{{{path}}} ", lambda.ToString());
        StringAssert.EndsWith(LambdaTranslator.Predicate(lambda, Shipped.Spelling), $" {LambdaTranslator.BoundLater}", lambda.ToString());
    }

    /// <summary>
    /// Issue 287: the enum's side of a comparison with a value was not asked about at all, since
    /// the compiler's conversion of an enum to its number is no conversion of a column. A cast
    /// written by hand went unasked with it, and <c>unchecked((byte)x.Status) == 1</c> was stored
    /// as <c>{Status} = 1</c>. For a status of 257 the lambda holds and the condition does not:
    /// the row is outside a partial unique index or a constraint the lambda puts it in. Each row
    /// states the conversions in its tree; the first of a refusal is the one refused.
    /// </summary>
    [TestMethod]
    public void A_cast_around_an_enum_that_can_change_its_value_is_refused()
    {
        // The issue's rows: an enum over an int, by itself and as the member of a value object.
        RefusedConversion("DocStatus to Byte", x => unchecked((byte)x.Status) == 1);
        RefusedConversion("DocStatus to Byte", x => unchecked((byte)x.Status) > 0);
        RefusedConversion("DocStatus to Byte", x => unchecked((byte)x.Level!.Value.Value) == 1);
        RefusedConversion("DocStatus to Byte", x => 1 == unchecked((byte)x.Status));

        var message = Refused(() => P(x => unchecked((byte)x.Status) == 1));
        StringAssert.Contains(message, "Convert(x.Status, Byte)");
        StringAssert.Contains(message, "as SQL");

        // To a narrower number, to one of the other sign, to one that is no integer, and through
        // a number the enum is, on to a narrower one.
        RefusedConversion("DocStatus to Int16", x => unchecked((short)x.Status) == 1);
        RefusedConversion("DocStatus to UInt32", x => unchecked((uint)x.Status) == 1u);
        RefusedConversion("DocStatus to Double", x => (double)x.Status > 0.5);
        RefusedConversion("Int32 to Decimal", x => (decimal)x.Status == 1m);
        RefusedConversion("Int64 to Byte", x => unchecked((byte)(long)x.Status) == 1);
        RefusedConversion("DocStatus? to Byte?", x => unchecked((byte?)x.Stage) == 1);

        // An enum over a long: an int does not hold it.
        RefusedConversion("DocSpan to Int32", x => unchecked((int)x.Span) == 1);
        RefusedConversion("DocSpan to UInt64", x => unchecked((ulong)x.Span) == 1ul);
        RefusedConversion("DocSpan to Int32", x => unchecked((int)x.Reach.Value) == 1);

        // An enum over a byte: an sbyte does not hold it.
        RefusedConversion("DocSize to SByte", x => unchecked((sbyte)x.Size) == 1);
        RefusedConversion("DocSize to SByte", x => unchecked((sbyte)x.Fit.Value) == 1);

        // To another enum, and to object, which compares two boxes: neither is the enum's value.
        RefusedConversion("DocStatus to DocSize", x => (DocSize)x.Status == DocSize.Large);
        StringAssert.Contains(Refused(() => P(x => (object)x.Status == (object)DocStatus.Final)), "converts DocStatus to Object.");

        // In a checked context the compiler writes another node, held to the same rule (#126).
        StringAssert.Contains(Conversions((Expression<Func<Doc, bool>>)(x => checked((byte)x.Status) == 1)), "checked DocStatus->Byte");
        StringAssert.Contains(Refused(() => P(x => checked((byte)x.Status) == 1)), "converts DocStatus to Byte.");
        StringAssert.Contains(Refused(() => P(x => checked((int)x.Span) == 1)), "converts DocSpan to Int32.");
    }

    /// <summary>
    /// What stays taken: the conversions that keep an enum's value, which are the ones the
    /// compiler writes unasked for a comparison with a value of the enum, and a cast to the
    /// enum's own number or a wider one. The value is the model's to write, as before.
    /// </summary>
    [TestMethod]
    public void A_conversion_that_keeps_an_enums_value_is_left_out_as_before()
    {
        // What the compiler writes for the enum itself: to its number, and no narrower than an int.
        Kept("Status", "DocStatus->Int32", x => x.Status == DocStatus.Final);
        Kept("Stage", "DocStatus?->Int32?", x => x.Stage == DocStatus.Final);
        Kept("Span", "DocSpan->Int64", x => x.Span == DocSpan.Far);
        Kept("Size", "DocSize->Int32", x => x.Size == DocSize.Large);
        Kept("Level.Value", "DocStatus->Int32", x => x.Level!.Value.Value == DocStatus.Final);
        Kept("Reach.Value", "DocSpan->Int64", x => x.Reach.Value > DocSpan.Near);
        Kept("Fit.Value", "DocSize->Int32", x => x.Fit.Value == DocSize.Large);

        // Written by hand: the enum's own number, a wider one, and its Nullable<T>.
        Kept("Status", "DocStatus->Int32", x => (int)x.Status == 1);
        Kept("Status", "DocStatus->Int64", x => (long)x.Status == 1L);
        Kept("Status", "DocStatus->Int32?", x => (int?)x.Status == 1);
        Kept("Stage", "DocStatus?->Int32", x => (int)x.Stage! == 1);
        Kept("Span", "DocSpan->Int64", x => (long)x.Span == 1L);
        Kept("Size", "Byte->Int32, DocSize->Byte", x => (byte)x.Size == 1);
        Kept("Size", "Int16->Int32, DocSize->Int16", x => (short)x.Size == 1);
        Kept("Size", "DocSize->Int64", x => (long)x.Size == 1L);
        Kept("Level.Value", "DocStatus->Int64", x => (long)x.Level!.Value.Value == 1L);

        // In a checked context too.
        Assert.AreEqual(P(x => (long)x.Status == 1L), P(x => checked((long)x.Status == 1L)));
        Assert.AreEqual(P(x => (byte)x.Size == 1), P(x => checked((byte)x.Size == 1)));
    }

    // A row of each enum's values, from the ends of the widest type inwards: what C# says of a
    // comparison for every row is asked of these.
    private static readonly Doc[] RowsOfEveryEnumValue =
    [
        .. new[] { long.MinValue, int.MinValue, -129L, -1L, 0L, 1L, 127L, 255L, 256L, int.MaxValue, uint.MaxValue, long.MaxValue }.Select(n => new Doc
        {
            Status = unchecked((DocStatus)n), Stage = unchecked((DocStatus)n), Span = (DocSpan)n, Size = unchecked((DocSize)n), Bits = unchecked((DocBits)n),
            Level = new DocLevel(unchecked((DocStatus)n)), Reach = new DocReach((DocSpan)n), Fit = new DocFit(unchecked((DocSize)n)),
        }),
    ];

    private static int Answers(Expression<Func<Doc, bool>> lambda)
    {
        var answer = lambda.Compile();
        return RowsOfEveryEnumValue.Select(answer).Distinct().Count();
    }

    private static void NoSuchValue(string enumType, string number, Expression<Func<Doc, bool>> lambda)
    {
        Assert.AreEqual(1, Answers(lambda), $"The premise: C# has one answer for every row for {lambda}");

        var message = Refused(() => LambdaTranslator.Predicate(lambda, Shipped.Spelling));
        StringAssert.Contains(message, $"compares the enum {enumType} with {number}, which no {enumType} is", lambda.ToString());
        StringAssert.Contains(message, "has one answer for every row", lambda.ToString());
    }

    private static void AValueOfTheEnum(string path, Expression<Func<Doc, bool>> lambda)
    {
        Assert.AreEqual(2, Answers(lambda), $"The premise: a row has the value in {lambda}");
        Assert.AreEqual($"{{{path}}} = {LambdaTranslator.BoundLater}", LambdaTranslator.Predicate(lambda, Shipped.Spelling), lambda.ToString());
    }

    /// <summary>
    /// Issue 299: a cast that keeps an enum's value widens it, and the number it is then
    /// compared with can be one the enum's own type does not hold. C# answers such a comparison
    /// alike for every row: no <c>int</c> is 4294967297. The model was handed the number to
    /// write as the column stores the enum, and made the enum of its low bits:
    /// <c>(long)x.Status == 4294967297L</c> was stored as <c>{Status} = 1</c>, and
    /// <c>(int)x.Size > -1</c>, true of every row, as <c>{Size} > 255</c>, true of none. Each
    /// row holds its premise first, by running the lambda over a row of every enum value.
    /// </summary>
    [TestMethod]
    public void An_enum_compared_with_a_number_its_type_cannot_hold_is_refused()
    {
        var captured = 4294967297L;

        // An enum over an int, compared as a long: one past either end, and far past.
        NoSuchValue("DocStatus", "4294967297", x => (long)x.Status == 4294967297L);
        NoSuchValue("DocStatus", "2147483648", x => (long)x.Status == 2147483648L);
        NoSuchValue("DocStatus", "-2147483649", x => (long)x.Status == -2147483649L);

        // Every comparison has one answer: == and > are false of every row, != and < true.
        NoSuchValue("DocStatus", "4294967297", x => (long)x.Status != 4294967297L);
        NoSuchValue("DocStatus", "4294967297", x => (long)x.Status < 4294967297L);
        NoSuchValue("DocStatus", "4294967297", x => (long)x.Status <= 4294967297L);
        NoSuchValue("DocStatus", "4294967297", x => (long)x.Status > 4294967297L);
        NoSuchValue("DocStatus", "4294967297", x => (long)x.Status >= 4294967297L);

        // The value on the left, a captured one, in a checked context, and inside a condition.
        NoSuchValue("DocStatus", "4294967297", x => 4294967297L == (long)x.Status);
        NoSuchValue("DocStatus", "4294967297", x => (long)x.Status == captured);
        NoSuchValue("DocStatus", "4294967297", x => checked((long)x.Status == 4294967297L));
        StringAssert.Contains(Refused(() => P(x => x.Active && !((long)x.Status == 4294967297L))), "which no DocStatus is");

        // An enum that can be null, and the member of a value object.
        NoSuchValue("DocStatus", "4294967297", x => (long?)x.Stage == 4294967297L);
        NoSuchValue("DocStatus", "4294967297", x => (long)x.Level!.Value.Value == 4294967297L);

        // An enum over a byte, compared as the int the compiler makes of it, and as a long.
        NoSuchValue("DocSize", "256", x => (int)x.Size == 256);
        NoSuchValue("DocSize", "300", x => (int)x.Size == 300);
        NoSuchValue("DocSize", "300", x => (long)x.Size == 300L);
        NoSuchValue("DocSize", "300", x => (int)x.Fit.Value == 300);

        // No negative number is a value of an enum over an unsigned type.
        NoSuchValue("DocSize", "-1", x => (int)x.Size == -1);
        NoSuchValue("DocSize", "-1", x => (int)x.Size > -1);
        NoSuchValue("DocBits", "-1", x => (long)x.Bits == -1L);
        NoSuchValue("DocBits", "4294967296", x => (long)x.Bits == 4294967296L);
        NoSuchValue("DocBits", "4294967296", x => (ulong)x.Bits == 4294967296ul);

        var message = Refused(() => P(x => (long)x.Status == 4294967297L));
        StringAssert.Contains(message, "(Convert(x.Status, Int64) == 4294967297)");
        StringAssert.Contains(message, "its type is Int32.");
        StringAssert.Contains(message, "Compare the property with a value of the enum.");
    }

    /// <summary>
    /// What stays taken: the value at each end of the enum's own type, and the enum's values
    /// themselves. The value is the model's to write, as before; what it writes for each is held
    /// on a model.
    /// </summary>
    [TestMethod]
    public void An_enum_compared_with_a_number_at_the_end_of_its_type_is_taken_as_before()
    {
        AValueOfTheEnum("Status", x => (long)x.Status == 2147483647L);
        AValueOfTheEnum("Status", x => (long)x.Status == -2147483648L);
        AValueOfTheEnum("Stage", x => (long?)x.Stage == 2147483647L);
        AValueOfTheEnum("Level.Value", x => (long)x.Level!.Value.Value == -2147483648L);

        AValueOfTheEnum("Size", x => (int)x.Size == 0);
        AValueOfTheEnum("Size", x => (int)x.Size == 255);
        AValueOfTheEnum("Fit.Value", x => (int)x.Fit.Value == 255);

        AValueOfTheEnum("Bits", x => (long)x.Bits == 0L);
        AValueOfTheEnum("Bits", x => (long)x.Bits == 4294967295L);
        AValueOfTheEnum("Bits", x => (ulong)x.Bits == 4294967295ul);

        // An enum over a long has no wider type to be compared as: its ends are its own values.
        AValueOfTheEnum("Span", x => x.Span == (DocSpan)long.MaxValue);
        AValueOfTheEnum("Span", x => x.Span == (DocSpan)long.MinValue);
        AValueOfTheEnum("Reach.Value", x => x.Reach.Value == (DocSpan)long.MinValue);

        // The enum's own values, and a number that names none of them: both are values of its type.
        AValueOfTheEnum("Status", x => x.Status == DocStatus.Final);
        AValueOfTheEnum("Status", x => (int)x.Status == 255);
    }

    /// <summary>The rule itself, at both ends of every type an enum can be over, with the number in the type a comparison hands it over as.</summary>
    [TestMethod]
    public void An_enum_holds_the_numbers_of_its_underlying_type_and_no_other()
    {
        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocStatus), (long)int.MinValue));
        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocStatus), (long)int.MaxValue));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocStatus), int.MinValue - 1L));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocStatus), int.MaxValue + 1L));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocStatus), (ulong)int.MaxValue + 1));

        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocSize), 0));
        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocSize), 255));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocSize), -1));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocSize), 256));

        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocBits), 0L));
        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocBits), (long)uint.MaxValue));
        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocBits), (ulong)uint.MaxValue));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocBits), -1L));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocBits), uint.MaxValue + 1L));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocBits), uint.MaxValue + 1ul));

        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocSpan), long.MinValue));
        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocSpan), long.MaxValue));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocSpan), long.MaxValue + 1ul));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocSpan), ulong.MaxValue));

        // A value of the enum is one, whatever its number; a value of another enum is judged by its number.
        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocSize), (DocSize)255));
        Assert.IsTrue(ConversionRules.EnumHolds(typeof(DocSize), DocStatus.Final));
        Assert.IsFalse(ConversionRules.EnumHolds(typeof(DocSize), (DocStatus)256));
    }

    /// <summary>The rule over the pairs of types, as <see cref="A_pair_of_numeric_types_is_silent_exactly_when_the_table_has_it" /> holds the table's.</summary>
    [TestMethod]
    public void An_enums_value_is_kept_by_its_own_number_and_the_tables_widenings_of_it()
    {
        Type[] numbers = [typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal), typeof(char)];

        foreach (var (enumType, own) in new[] { (typeof(DocStatus), typeof(int)), (typeof(DocSpan), typeof(long)), (typeof(DocSize), typeof(byte)) })
        foreach (var to in numbers)
        {
            var kept = to == own || ConversionRules.SilentConversions.Contains((own, to));

            Assert.AreEqual(kept, ConversionRules.KeepsEnum(enumType, to), $"{enumType.Name} to {to.Name}");
            Assert.AreEqual(kept, ConversionRules.KeepsEnum(typeof(Nullable<>).MakeGenericType(enumType), typeof(Nullable<>).MakeGenericType(to)), $"{enumType.Name}? to {to.Name}?");
        }

        Assert.IsTrue(ConversionRules.KeepsEnum(typeof(DocStatus), typeof(DocStatus?)));
        Assert.IsTrue(ConversionRules.KeepsEnum(typeof(DocStatus?), typeof(DocStatus)));
        Assert.IsFalse(ConversionRules.KeepsEnum(typeof(DocStatus), typeof(DocSize)));
        Assert.IsFalse(ConversionRules.KeepsEnum(typeof(DocStatus), typeof(Enum)));
        Assert.IsFalse(ConversionRules.KeepsEnum(typeof(DocStatus), typeof(object)));
        Assert.IsFalse(ConversionRules.KeepsEnum(typeof(int), typeof(DocStatus)));
    }

    /// <summary>
    /// The rule over every pair of the types a comparison promotes, built by hand since the
    /// compiler writes only some of them: a pair is silent exactly when the table has it, and a
    /// pair with a <c>Nullable&lt;T&gt;</c> on either side is its underlying pair.
    /// </summary>
    [TestMethod]
    public void A_pair_of_numeric_types_is_silent_exactly_when_the_table_has_it()
    {
        Type[] numeric =
        [
            typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
            typeof(float), typeof(double), typeof(decimal), typeof(char),
        ];

        var x = Expression.Parameter(typeof(Doc), "x");
        var properties = typeof(Doc).GetProperties().Where(p => numeric.Contains(p.PropertyType)).ToLookup(p => p.PropertyType);
        var silent = 0;

        foreach (var from in numeric)
        foreach (var to in numeric.Where(t => t != from))
        foreach (var target in new[] { to, typeof(Nullable<>).MakeGenericType(to) })
        {
            var column = Expression.Property(x, properties[from].First());
            var lambda = Expression.Lambda<Func<Doc, bool>>(
                Expression.Equal(Expression.Convert(column, target), Expression.Convert(column, target)), x);

            if (ConversionRules.SilentConversions.Contains((from, to)))
            {
                Assert.AreEqual($"{{{column.Member.Name}}} = {{{column.Member.Name}}}", LambdaTranslator.Predicate(lambda, Shipped.Spelling), lambda.ToString());
                silent++;
            }
            else
                StringAssert.Contains(Refused(() => LambdaTranslator.Predicate(lambda, Shipped.Spelling)), $"converts {from.Name} to ", lambda.ToString());
        }

        Assert.AreEqual(2 * ConversionRules.SilentConversions.Count, silent, "A pair of the table is between types this test does not have.");

        // What needs no entry: the type itself, its Nullable<T> both ways, and a type the source already is.
        Assert.IsTrue(ConversionRules.IsSilentConversion(typeof(int), typeof(int)));
        Assert.IsTrue(ConversionRules.IsSilentConversion(typeof(int), typeof(int?)));
        Assert.IsTrue(ConversionRules.IsSilentConversion(typeof(int?), typeof(int)));
        Assert.IsTrue(ConversionRules.IsSilentConversion(typeof(int), typeof(object)));
        Assert.IsTrue(ConversionRules.IsSilentConversion(typeof(int?), typeof(IComparable)));
        Assert.IsTrue(ConversionRules.IsSilentConversion(typeof(string), typeof(object)));
        Assert.IsTrue(ConversionRules.IsSilentConversion(typeof(DocStatus), typeof(Enum)));
        Assert.IsFalse(ConversionRules.IsSilentConversion(typeof(object), typeof(string)));
        Assert.IsFalse(ConversionRules.IsSilentConversion(typeof(DocStatus), typeof(int)));
        Assert.IsFalse(ConversionRules.IsSilentConversion(typeof(int), typeof(DocStatus)));
    }

    // ---- the tables ----------------------------------------------------------------------------------------

    /// <summary>
    /// The accepted constructs are data, read by the dispatch, the parity sweep and the analyzer. A
    /// construct in the dispatch and not in a table would be translated and never swept.
    /// </summary>
    [TestMethod]
    public void The_accepted_constructs_are_in_the_tables()
    {
        CollectionAssert.AreEquivalent(
            new[] { "ToLower()", "ToUpper()", "Trim()", "TrimStart()", "TrimEnd()", "Replace(String, String)", "Substring(Int32)", "Substring(Int32, Int32)" },
            Shipped.Spelling.Methods.Keys.Select(m => $"{m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})").ToList());
        CollectionAssert.AreEquivalent(
            new[] { "String.Length", "Nullable`1.Value", "Nullable`1.HasValue" },
            Shipped.ValueMembers.Select(k => $"{k.DeclaringType.Name}.{k.Name}").ToList());
        CollectionAssert.AreEquivalent(new[] { ExpressionType.Add, ExpressionType.Coalesce }, LambdaTranslator.ValueOperators.ToList());
        CollectionAssert.AreEquivalent(
            new[] { "=", "<>", "<", "<=", ">", ">=" },
            LambdaTranslator.ComparisonOperators.Values.ToList());
        CollectionAssert.AreEquivalent(
            new[] { ExpressionType.AndAlso, ExpressionType.OrElse, ExpressionType.Not },
            LambdaTranslator.LogicalOperators.ToList());
        Assert.IsFalse(Shipped.Spelling.LiteralTypes.Any(t => t == typeof(DateTime) || t == typeof(Guid) || t.IsEnum));
        Assert.AreEqual(14, Shipped.Spelling.LiteralTypes.Count);

        // Widenings between integer types, and the char a comparison promotes. Nothing with a
        // fraction on either side: adding a row is a decision about every database, not a convenience.
        CollectionAssert.AreEquivalent(
            new[]
            {
                "SByte->Int16", "SByte->Int32", "SByte->Int64", "Int16->Int32", "Int16->Int64", "Int32->Int64",
                "Byte->Int16", "Byte->UInt16", "Byte->Int32", "Byte->UInt32", "Byte->Int64", "Byte->UInt64",
                "UInt16->Int32", "UInt16->UInt32", "UInt16->Int64", "UInt16->UInt64", "UInt32->Int64", "UInt32->UInt64",
                "Char->Int32",
            },
            ConversionRules.SilentConversions.Select(c => $"{c.From.Name}->{c.To.Name}").ToList());
    }
}
