using System.Linq.Expressions;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// The forms of a condition, each with what the package does with it and what SQL Server 2022
/// does with its SQL: one table for the tests without a server, which hold the package's side,
/// and for <c>SqlServerFilterLiveTests</c>, which holds the server's. A form is added with the
/// server's word.
/// </summary>
internal static class SqlServerFilterForms
{
    private static readonly int Limit = 3;

    private static readonly string? NoTag = null;

    private static readonly Slip Blank = new("");

    private static readonly Label? NoLabel = null;

    /// <summary>A condition the package takes, the filter it writes, and what the form shows.</summary>
    public static readonly (Expression<Func<Ticket, bool>> Where, string Sql, string Shows)[] Taken =
    [
        (x => x.Open, "[Open] = CAST(1 AS bit)", "a boolean is compared with what true is"),
        (x => !x.Open, "[Open] = CAST(0 AS bit)", "and its negation with what false is"),
        (x => x.Open == true, "[Open] = CAST(1 AS bit)", "the same, written out"),
        (x => x.Open != true, "[Open] <> CAST(1 AS bit)", "an inequality of a column that cannot be null"),
        (x => x.Escalated == true, "[Escalated] = CAST(1 AS bit)", "an equality of a column that can be null keeps no null row"),
        (x => !x.Escalated!.Value, "[Escalated] = CAST(0 AS bit)", "the value of a nullable flag"),
        (x => x.Tag == null, "[Tag] IS NULL", "a null test"),
        (x => x.Tag != null, "[Tag] IS NOT NULL", "a null test"),
        (x => x.Tag == NoTag, "[Tag] IS NULL", "a captured null is a null test"),
        (x => x.Tag == Blank, "[Tag] IS NULL", "a null an operator of a type makes of a value"),
        (x => Blank == x.Tag, "[Tag] IS NULL", "the same with the value first: a null test has no side (#764)"),
        (x => Blank != x.Tag, "[Tag] IS NOT NULL", "its negation"),
        (x => x.Tag == NoLabel, "[Tag] = N'none'", "a text an operator of a type makes of a null"),
        (x => x.Tag!.Trim() == null, "[Tag] IS NULL", "a null test of something computed is a test of the column it is null through"),
        (x => x.Score.HasValue, "[Score] IS NOT NULL", "HasValue"),
        (x => !x.Score.HasValue, "[Score] IS NULL", "its negation"),
        (x => x.Tag == "urgent", "[Tag] = N'urgent'", "a string"),
        (x => x.Title != "spam", "[Title] <> N'spam'", "an inequality of a column that cannot be null"),
        (x => x.Title == "it's", "[Title] = N'it''s'", "a quote, doubled in the filter and again in the constant around the statement"),
        (x => x.Rank > 1, "[Rank] > 1", "an order"),
        (x => x.Rank >= 1, "[Rank] >= 1", "an order"),
        (x => x.Rank < 1, "[Rank] < 1", "an order"),
        (x => x.Rank <= 1, "[Rank] <= 1", "an order"),
        (x => x.Rank != 1, "[Rank] <> 1", "an inequality"),
        (x => x.Rank == -1, "[Rank] = -1", "a negative number"),
        (x => x.Rank > Limit, "[Rank] > 3", "a captured value is written where the lambda is"),
        (x => x.Score > 5, "[Score] > 5", "an order of a column that can be null keeps no null row"),
        (x => x.Score == 5, "[Score] = 5", "an equality of one"),
        (x => x.Size == 5L, "[Size] = CAST(5 AS bigint)", "a value in a CAST"),
        (x => x.Cost >= 9.5m, "[Cost] >= 9.5", "a decimal"),
        (x => x.ClosedOn > new DateTime(2026, 1, 1), "[ClosedOn] > '2026-01-01T00:00:00.0000000'", "a date, by the column's mapping"),
        (x => x.State == TicketState.Closed, "[State] = N'Closed'", "an enum, as the column stores it"),
        (x => x.State != TicketState.Closed, "[State] <> N'Closed'", "an enum, as the column stores it"),
        (x => x.Owner == new Guid("00000000-0000-0000-0000-000000000005"), "[Owner] = '00000000-0000-0000-0000-000000000005'", "a Guid"),
        (x => x.Open && x.ClosedOn == null, "([Open] = CAST(1 AS bit) AND [ClosedOn] IS NULL)", "two joined by &&"),
        (x => x.Open && x.Rank > 1 && x.Tag != null, "(([Open] = CAST(1 AS bit) AND [Rank] > 1) AND [Tag] IS NOT NULL)", "three, in the parentheses the kernel writes"),
        (x => x.Rank >= 1 && x.Rank <= 5, "([Rank] >= 1 AND [Rank] <= 5)", "one column twice"),
        (x => !(x.Tag == null || x.Score != 5), "([Tag] IS NOT NULL AND [Score] = 5)", "a negation the kernel pushes down to an AND"),

        // The negation of what cannot be null is the condition that holds instead (#412).
        (x => !(x.Rank > 1), "[Rank] <= 1", "the negation of an order"),
        (x => !(x.Rank >= 1), "[Rank] < 1", "the negation of an order"),
        (x => !(x.Rank < 1), "[Rank] >= 1", "the negation of an order"),
        (x => !(x.Rank <= 1), "[Rank] > 1", "the negation of an order"),
        (x => !(x.Rank == 1), "[Rank] <> 1", "the negation of an equality"),
        (x => !(x.Rank != 1), "[Rank] = 1", "the negation of an inequality"),
        (x => !(x.Tag == null), "[Tag] IS NOT NULL", "the negation of a null test"),
        (x => !(x.Tag != null), "[Tag] IS NULL", "the negation of a null test"),
        (x => !(x.Open == true), "[Open] <> CAST(1 AS bit)", "the negation of a flag's comparison"),
        (x => !!x.Open, "[Open] = CAST(1 AS bit)", "a flag negated twice"),
        (x => !(x.State == TicketState.Closed), "[State] <> N'Closed'", "the negation of an enum's comparison"),
        (x => !(x.Size == 5L), "[Size] <> CAST(5 AS bigint)", "the negation of a comparison with a value in a CAST"),
        (x => x.Open && !(x.Rank > 1), "([Open] = CAST(1 AS bit) AND [Rank] <= 1)", "a negation beside an &&"),
        (x => !(x.Open || x.Rank > 1), "([Open] = CAST(0 AS bit) AND [Rank] <= 1)", "the negation of an ||"),
        (x => !(x.Open || !(x.Rank > 1)), "([Open] = CAST(0 AS bit) AND [Rank] > 1)", "a negation inside the negation of an ||"),
        (x => !!(x.Open && x.Rank > 1), "([Open] = CAST(1 AS bit) AND [Rank] > 1)", "an && negated twice"),

        // Behind a null test of the column a comparison has no null rows to keep (#548): the OR or
        // the CASE that kept them is what a filter does not take.
        (x => x.Tag != null && x.Tag != "spam", "([Tag] IS NOT NULL AND [Tag] <> N'spam')", "an inequality behind a null test of its column"),
        (x => x.Score != null && !(x.Score > 5), "([Score] IS NOT NULL AND [Score] <= 5)", "the negation of an order behind a null test of its column"),
        (x => x.Score.HasValue && x.Score != 5, "([Score] IS NOT NULL AND [Score] <> 5)", "the same behind HasValue"),
        (x => !(x.Tag == null || x.Tag == "spam"), "([Tag] IS NOT NULL AND [Tag] <> N'spam')", "the same written as the negation of an ||"),
        (x => x.Tag != null && x.Tag != "spam" && x.Tag != "junk", "(([Tag] IS NOT NULL AND [Tag] <> N'spam') AND [Tag] <> N'junk')", "two values behind a null test, as the message of SK3002 says"),
        (x => x.Tag != "spam" && x.Tag != "junk" && x.Tag != null, "(([Tag] <> N'spam' AND [Tag] <> N'junk') AND [Tag] IS NOT NULL)", "the same with the null test last"),
        (x => x.Open && x.Tag != null && x.Tag != "spam" && x.Tag != "junk", "((([Open] = CAST(1 AS bit) AND [Tag] IS NOT NULL) AND [Tag] <> N'spam') AND [Tag] <> N'junk')", "the same behind another condition"),
        (x => x.Score.HasValue && x.Score != 3 && !(x.Score > 5), "(([Score] IS NOT NULL AND [Score] <> 3) AND [Score] <= 5)", "HasValue, a value and the negation of an order"),
        (x => x.Open && x.Title != null, "[Open] = CAST(1 AS bit)", "a null test of a column that cannot be null is left out"),
    ];

    /// <summary>
    /// A condition refused where it is written, a part of the message, and the number of the
    /// message SQL Server refuses its SQL with.
    /// </summary>
    public static readonly (Expression<Func<Ticket, bool>> Where, string Expected, int Message, string Shows)[] RefusedWhereWritten =
    [
        (x => x.Open || x.Rank > 1, "is an OR, and SQL Server takes none in the filter of an index (Msg 156)", 156, "an OR"),
        (x => x.Rank > 1 && (x.Open || x.Tag == null), "is an OR", 156, "an OR inside an AND"),
        (x => !(x.Open && x.Rank > 1), "is an OR", 156, "the negation of an AND"),
        (x => !!(x.Open || x.Rank > 1), "is an OR", 156, "an OR negated twice"),
        (x => !(5 < x.Rank), "has the value first", 10735, "the negation of a comparison with the value on the left"),
        (x => !(x.Title.Length > 3), "compares something computed from a property", 10735, "the negation of a comparison of something computed"),
        (x => x.Title.ToLower() == "a", "compares something computed from a property", 10735, "a function of a column"),
        (x => x.Title.Trim() != "", "compares something computed from a property", 10735, "a function of a column"),
        (x => x.Title.Length > 3, "compares something computed from a property", 10735, "a member the spelling writes from a column"),
        (x => x.Title + x.Tag == "ab", "compares something computed from a property", 10735, "a concatenation"),
        (x => (x.Tag ?? "none") == "none", "compares something computed from a property", 10735, "a ??"),
        (x => x.Rank > x.Score, "compares two properties", 10735, "two columns"),
        (x => x.Title == x.Tag, "compares two properties", 10735, "two columns"),
        (x => 5 < x.Rank, "has the value first", 10735, "a value on the left"),
        (x => "urgent" == x.Tag, "has the value first", 10735, "a value on the left"),
        (x => NoLabel == x.Tag, "has the value first", 10735, "a text on the left that an operator of a type makes of a null (#764)"),
    ];

    /// <summary>
    /// A condition refused at the diff, of the context's own model (#411), a part of the reason,
    /// and the number of the message SQL Server refuses its SQL with.
    /// </summary>
    public static readonly (Expression<Func<Ticket, bool>> Where, string Expected, int Message, string Shows)[] RefusedAtTheDiff =
    [
        (x => x.Tag != "spam", "it has an OR (Msg 156)", 156, "an inequality of a column that can be null keeps its null rows"),
        (x => x.Score != 5, "it has an OR (Msg 156)", 156, "the same for a number"),
        (x => x.Escalated != true, "it has an OR (Msg 156)", 156, "the same for a flag"),
        (x => !(x.Score > 5), "it has a CASE (Msg 10735)", 10735, "the negation of an order that can be null"),
        (x => x.Tag != null && x.Tag != "spam" && x.Open && x.Tag != "junk", "it has an OR (Msg 156)", 156, "another condition between two values: the query keeps the null rows of the second"),
        (x => x.Score != null && x.Score != 3 && !(x.Score > 5), "it has a CASE (Msg 10735)", 10735, "a null test that is one of a list of values settles nothing behind the list"),
        (x => !(x.Tag == "spam"), "it has an OR (Msg 156)", 156, "the negation of an equality that can be null keeps its null rows"),
        (x => !(x.Open || x.Tag == "spam"), "it has an OR (Msg 156)", 156, "the same inside the negation of an ||"),
        (x => !(x.Open || x.Score > 5), "it has a CASE (Msg 10735)", 10735, "an order that can be null inside the negation of an ||"),
        (x => !Sql.Raw<bool>("{Rank} > 1"), "it has a NOT (Msg 156)", 156, "the negation of SQL written by hand"),
        (x => !(x.Open || Sql.Raw<bool>("{Rank} > 1")), "it has a NOT (Msg 156)", 156, "the same inside the negation of an ||"),
        (x => !(x.Rank == 5L), "it casts where a column has to stand as it is (Msg 10735)", 10735, "the negation of a comparison that widens the column"),
        (x => x.Rank == 5L, "it casts where a column has to stand as it is (Msg 10735)", 10735, "a column the compiler widened"),
    ];

    /// <summary>
    /// The server's grammar, form by form: a filter with each column as <c>{Path}</c>, the
    /// number of the message SQL Server 2022 refuses it with, 0 where it takes it, whether the
    /// package reads it as a filter, and what the form is.
    /// </summary>
    public static readonly (string Filter, int Message, bool Taken, string Shows)[] Grammar =
    [
        ("{Open} = CAST(1 AS bit)", 0, true, "a column and a constant in a CAST"),
        ("{Rank} > 1", 0, true, "a column and a constant"),
        ("{Rank} = -1", 0, true, "a negative constant"),
        ("{Tag} IS NULL", 0, true, "IS NULL"),
        ("{Tag} IS NOT NULL", 0, true, "IS NOT NULL"),
        ("{Rank} > 1 AND {Open} = CAST(1 AS bit)", 0, true, "AND"),
        ("(({Rank} > 1 AND {Open} = CAST(1 AS bit)) AND {Tag} IS NOT NULL)", 0, true, "parentheses around a group"),
        ("({Rank} > 1) AND ({Tag} IS NOT NULL)", 0, true, "parentheses around each, as a condition added to a record is written"),
        ("({Rank}) > 1", 0, true, "parentheses around the column"),
        ("{ClosedOn} > '2026-01-01T00:00:00.0000000'", 0, true, "a quoted constant"),
        ("{Title} = N'a AND b OR c'", 0, true, "words inside a literal are not read"),
        ("{Rank} = CAST(5 AS bigint)", 0, true, "a constant of a wider integer type"),
        ("{Rank} > 1 OR {Open} = CAST(1 AS bit)", 156, false, "OR"),
        ("({Tag} <> N'a' OR {Tag} IS NULL)", 156, false, "the null compensation of an inequality"),
        ("NOT ({Rank} > 1)", 156, false, "NOT"),
        ("{Rank} > 1 AND NOT ({Tag} IS NULL)", 156, false, "NOT behind an AND"),
        ("1 < {Rank}", 10735, false, "the constant first"),
        ("{Rank} = {Score}", 10735, false, "two columns"),
        ("LOWER({Title}) = N'a'", 10735, false, "a function of a column"),
        ("CAST(LEN({Title}) AS int) > 3", 10735, false, "a cast of a function of a column"),
        ("CAST({Rank} AS bigint) = CAST(5 AS bigint)", 10735, false, "a cast of a column"),
        ("{Title} + ISNULL({Tag}, N'') = N'ab'", 10735, false, "a concatenation"),
        ("ISNULL({Tag}, N'none') = N'none'", 10735, false, "ISNULL"),
        ("CASE WHEN {Score} > 5 THEN CAST(0 AS bit) ELSE CAST(1 AS bit) END = CAST(1 AS bit)", 10735, false, "CASE"),
        ("{Rank} > 1 + 1", 10735, false, "an expression of constants"),
        ("{Tag} = NULL", 10620, false, "a comparison with NULL"),
        ("{Title} = CAST(N'a' AS nvarchar(max))", 10612, false, "a constant of a type with max"),
        ("{Title} = CONCAT(N'a', NCHAR(10), N'b')", 10735, false, "a text with a line break, as the provider's mapping writes one"),
        ("{Rank} IN (1, 2)", 0, false, "IN: taken by the server, and written by hand"),
        ("{Rank} = 5.0", 0, true, "a constant of another type that the server converts"),
        ("{Rank} BETWEEN 1 AND 5", 156, false, "BETWEEN"),
        ("{Title} LIKE N'a%'", 156, false, "LIKE"),
        ("{Rank} NOT IN (1, 2)", 102, false, "NOT IN"),
    ];

    public static IEnumerable<object[]> GrammarRows => Grammar.Select(row => new object[] { row.Filter, row.Message, row.Taken });

    public static string GrammarName(System.Reflection.MethodInfo method, object[] data)
        => Grammar.Single(row => row.Filter == (string)data[0]).Shows;
}
