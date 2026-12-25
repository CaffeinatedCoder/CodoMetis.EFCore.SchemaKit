using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// Every lambda of <see cref="KindsFamily" /> that is taken is one the database takes, and is true of the
/// rows C# says (#623). SQLite compares and joins any two things without an error, so it shows without
/// a server what is answered otherwise; PostgreSQL has the word on what is no SQL at all.
/// </summary>
[TestClass]
public sealed partial class KindsTests
{
    // SQLite stores a decimal, a date and a time as text, so one beside another type of its kind is another text.
    [GeneratedRegex(@"x\.(?<Name>\w+)")]
    private static partial Regex Property();

    // PostgreSQL's cast, and a NaN or an infinity, which SQLite has no literal for.
    [GeneratedRegex("::|NaN|Infinity")]
    private static partial Regex NotForSqlite();

    // Its mapping writes a decimal as a text too, '5.0', beside whatever is no decimal.
    [GeneratedRegex(@"'\d+\.\d+'")]
    private static partial Regex DecimalAsText();

    private static bool IsBesideWhatSqliteStoresAsText(KindsFamily.Answer answer)
        => answer.ComparesReferences && Property().Matches(answer.Lambda).Select(match => match.Groups["Name"].Value).Distinct().ToList() is var names
           && ((names.Count > 1 && names.Exists(name => name is nameof(KindRow.Dec) or nameof(KindRow.Date) or nameof(KindRow.Day) or nameof(KindRow.At)))
               || (names is not [nameof(KindRow.Dec)] && DecimalAsText().IsMatch(answer.Sql)));

    private static void AssertRight(List<KindsFamily.Answer> answers)
    {
        Console.WriteLine($"{answers.Count} taken, {answers.Count(answer => answer.ComparesReferences)} under object");
        Assert.IsGreaterThan(1500, answers.Count, "Nearly everything is refused.");
        Assert.IsGreaterThan(800, answers.Count(answer => !answer.ComparesReferences && answer.InCSharp is not (null or "")), "Too few of them say something.");
        Assert.IsGreaterThan(100, answers.Count(answer => answer.ComparesReferences && answer.InCSharp is not (null or "")), "Too few of those under object say something.");

        // A text of two characters is no char, and beside one stored as its number it would be read as the number (#626).
        foreach (var refused in new[] { "x => (object)x.ChN == (object)\"65\"", "x => (object)\"65\" != (object)x.ChN" })
        {
            Assert.IsTrue(KindsFamily.Holds(refused), refused);
            Assert.IsFalse(answers.Exists(answer => answer.Lambda == refused), refused);
        }

        var wrong = answers.Where(answer => !answer.IsRight).ToList();
        Assert.IsEmpty(wrong, $"{wrong.Count} of {answers.Count}:\n" + string.Join("\n", wrong.Take(15)));
    }

    [TestMethod]
    public void What_is_taken_of_any_two_kinds_is_true_of_the_rows_CSharp_says_on_SQLite()
        => AssertRight([.. KindsFamily.Ask(KindsFamily.Options().UseSqlite("Data Source=:memory:").Options, sql => !NotForSqlite().IsMatch(sql))
            .Where(answer => !IsBesideWhatSqliteStoresAsText(answer))]);

    /// <summary>
    /// Which types a database keeps apart, each beside each under <c>object</c>: two of one kind are
    /// taken, and two of different kinds are refused, whatever SQLite would make of the pair.
    /// </summary>
    [TestMethod]
    public void Two_types_stand_beside_each_other_under_object_when_they_are_of_one_kind()
    {
        string[][] kinds =
        [
            [nameof(KindRow.Str), nameof(KindRow.Chr)], [nameof(KindRow.Int), nameof(KindRow.Short), nameof(KindRow.Long), nameof(KindRow.NUint), nameof(KindRow.Dec), nameof(KindRow.Dbl)], [nameof(KindRow.Bool)], [nameof(KindRow.Guid)],
            [nameof(KindRow.Date), nameof(KindRow.Day), nameof(KindRow.At)], [nameof(KindRow.Clock)], [nameof(KindRow.Span)],
        ];
        var row = Expression.Parameter(typeof(KindRow), "x");
        var names = kinds.SelectMany((kind, i) => kind.Select(name => (Name: name, Kind: i))).ToList();
        List<string> wrong = [];
        foreach (var (left, kind) in names)
        foreach (var (right, other) in names)
        foreach (var body in new[] { Expression.Equal(Boxed(left), Boxed(right)), Expression.Equal(Expression.Coalesce(Boxed(left), Boxed(right)), Boxed(left)) })
        {
            var refused = false;
            try
            {
                Predicate.Of(Expression.Lambda<Func<KindRow, bool>>(body, row), Shipped.Spelling);
            }
            catch (NotSupportedException)
            {
                refused = true;
            }

            if (refused != (kind != other)) wrong.Add($"{body} is {(refused ? "refused" : "taken")}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong.Take(20)));

        Expression Boxed(string name) => Expression.Convert(Expression.Property(row, name), typeof(object));
    }

    [TestMethod]
    [TestCategory("Integration")]
    public void What_is_taken_of_any_two_kinds_is_true_of_the_rows_CSharp_says_on_PostgreSQL()
    {
        using var server = PostgresServer.Open();
        var name = $"sk_{Guid.NewGuid():N}";
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString();
            AssertRight(KindsFamily.Ask(KindsFamily.Options().UseNpgsql(connection).Options, _ => true));
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }
}
