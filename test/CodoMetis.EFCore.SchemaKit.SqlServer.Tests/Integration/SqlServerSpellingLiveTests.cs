using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// The spelling's sweep on SQL Server 2022 (#379): every row of
/// <c>SqlServerSpellingParityTests</c> that both sides write is run on a table of rows, as the
/// package wrote it and as EF Core's query has it. The server takes each, and the two select the
/// same rows, or the same values. The rows the comparison of texts waives are among them: what
/// is written differently has to answer alike.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerSpellingLiveTests
{
    private static LiveDatabase Seeded()
    {
        var database = new LiveDatabase();
        using var context = SpellingSweep.Context(database.ConnectionString);
        context.Database.EnsureCreated();

        string?[] texts = ["a", "A", " a ", "abc", "", "-b-", "it's {x}", null, "ab", "none", "\ta", "x"];
        for (var i = 0; i < texts.Length; i++)
        {
            var some = i % 3 != 0;
            context.Add(new SweptRow
            {
                Str = texts[i] ?? "a-b",
                NStr = texts[(i + 5) % texts.Length],
                Str2 = i % 2 == 0 ? "b" : "",
                NStr2 = i % 4 == 0 ? null : texts[(i + 1) % texts.Length],
                Short20 = some ? "short" : null,
                Stated = some ? null : "stated",
                Precise = i % 2 == 0 ? 5.1234m : null,
                Bool = i % 2 == 0,
                NBool = i % 3 == 0 ? null : i % 2 == 0,
                Chr = (char)('A' + i % 2),
                NChr = some ? 'B' : null,
                Int = i,
                NInt = some ? i : null,
                Long = i % 3 == 0 ? 5_000_000_000L + i : i * 2L,
                NLong = some ? 6 : null,
                Short = (short)(i % 7),
                NShort = some ? (short)6 : null,
                Byte = (byte)(i * 20),
                NByte = some ? (byte)6 : null,
                Decimal = 5.5m + i % 2,
                NDecimal = some ? 6.5m : null,
                Double = i % 2 == 0 ? 5.5 : 1e30,
                NDouble = some ? 6.5 : null,
                Float = i % 2 == 0 ? 5.5f : 6.5f,
                NFloat = some ? 6.5f : null,
                Guid = new Guid($"00000000-0000-0000-0000-00000000000{i % 2 * 5}"),
                Date = new DateTime(2025, 12, 1).AddMonths(i),
                NDate = some ? new DateTime(2026, 1, 1) : null,
                Day = new DateOnly(2026, 1, 1).AddDays(i % 2),
                Time = new TimeOnly(11, 0).AddHours(i % 3),
                Moment = new DateTimeOffset(2025, 12, 31, 0, 0, 0, TimeSpan.Zero).AddDays(i),
                State = (SweptState)(i % 2),
                Stage = (SweptState)(i % 2),
            });
        }

        context.SaveChanges();
        return database;
    }

    [TestMethod]
    public void Every_row_of_the_sweep_selects_on_the_server_what_EF_Cores_query_selects()
    {
        using var database = Seeded();
        var all = database.Column("SELECT [Id] FROM [Rows] ORDER BY [Id]");
        Assert.HasCount(12, all);

        var written = SpellingSweep.Results.Where(result => result.Package is not null && result.EfCore is not null).ToList();
        Assert.IsGreaterThan(140, written.Count);

        // The premise of the whole comparison: the conditions tell rows apart on this data.
        var discerning = 0;

        foreach (var result in written)
        {
            var (ours, theirs) = result.Case.IsCondition
                ? (Selected(result.Package!), Selected(result.EfCore!))
                : (Values(result.Package!), Values(result.EfCore!));

            CollectionAssert.AreEqual(theirs, ours, result.ToString());
            if (result.Case.IsCondition && ours.Count > 0 && ours.Count < all.Count) discerning++;
        }

        Assert.IsGreaterThan(written.Count / 2, discerning, "Too few conditions select some rows and not others.");

        List<string> Selected(string condition) => database.Column($"SELECT [Id] FROM [Rows] WHERE {condition} ORDER BY [Id]");

        List<string> Values(string value) => database.Column($"SELECT CONCAT([Id], N'=', {value}, N'|') FROM [Rows] ORDER BY [Id]");
    }

    /// <summary>
    /// Why the form of a <c>??</c> is asked of what its operands are stored as (#535): <c>ISNULL</c>
    /// has the type of its first operand, cuts a longer text off, rounds a decimal and fails for a
    /// number that type does not hold. <c>COALESCE</c> has the widest of its operands' types.
    /// </summary>
    [TestMethod]
    public void ISNULL_makes_every_operand_what_the_first_is_and_COALESCE_does_not()
    {
        using var server = SqlServerInstance.Open();
        string One(string value) => server.Column($"SELECT CAST({value} AS nvarchar(100))").Single();

        Assert.AreEqual("ab", One("ISNULL(CAST(NULL AS nvarchar(2)), N'abcdef')"));
        Assert.AreEqual("abcdef", One("COALESCE(CAST(NULL AS nvarchar(2)), N'abcdef')"));
        Assert.AreEqual("5.12", One("ISNULL(CAST(NULL AS decimal(18,2)), CAST(5.1234 AS decimal(18,4)))"));
        Assert.AreEqual("5.1234", One("COALESCE(CAST(NULL AS decimal(18,2)), CAST(5.1234 AS decimal(18,4)))"));
        Assert.AreEqual(8115, Assert.ThrowsExactly<Microsoft.Data.SqlClient.SqlException>(() => One("ISNULL(CAST(NULL AS int), CAST(5000000000 AS bigint))")).Number);
        Assert.AreEqual("5000000000", One("COALESCE(CAST(NULL AS int), CAST(5000000000 AS bigint))"));

        // And a condition is no value (#565).
        Assert.AreEqual(156, Assert.ThrowsExactly<Microsoft.Data.SqlClient.SqlException>(() => One("CASE WHEN CAST(1 AS bit) = (DB_NAME() IS NOT NULL) THEN 1 ELSE 0 END")).Number);
    }

    /// <summary>
    /// The record beside <c>A_text_with_a_line_break_is_a_CONCAT_to_the_mapping_and_one_constant_to_the_spelling</c>:
    /// the two texts are one value to the server.
    /// </summary>
    [TestMethod]
    public void A_text_with_a_line_break_is_one_value_however_it_is_written()
    {
        using var server = SqlServerInstance.Open();

        CollectionAssert.AreEqual(
            new[] { "1" },
            server.Column($"SELECT CASE WHEN {SqlServerSchema.Spelling.Literal("a\nb")} = CONCAT(CAST(N'a' AS nvarchar(max)), nchar(10), N'b') THEN 1 ELSE 0 END"));
    }

    /// <summary>
    /// The premise of <c>A_null_handed_to_a_function_of_the_spelling_is_refused</c> (#228): the
    /// server's <c>REPLACE</c> is NULL when either value it is handed is, where C# answers "aa"
    /// for the first and throws for the second.
    /// </summary>
    [TestMethod]
    public void REPLACE_is_null_when_a_value_it_is_handed_is()
    {
        using var server = SqlServerInstance.Open();

        CollectionAssert.AreEqual(
            new[] { "1" },
            server.Column("SELECT CASE WHEN REPLACE(N'axa', N'x', NULL) IS NULL AND REPLACE(N'axa', NULL, N'b') IS NULL THEN 1 ELSE 0 END"));
    }
}

