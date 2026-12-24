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
public sealed class KindsTests
{
    private static void AssertRight(List<KindsFamily.Answer> answers)
    {
        Console.WriteLine($"{answers.Count} taken, {answers.Count(answer => answer.ComparesReferences)} under object");
        Assert.IsGreaterThan(1500, answers.Count, "Nearly everything is refused.");
        Assert.IsGreaterThan(800, answers.Count(answer => !answer.ComparesReferences && answer.InCSharp is not (null or "")), "Too few of them say something.");

        var wrong = answers.Where(answer => !answer.IsRight).ToList();
        Assert.IsEmpty(wrong, $"{wrong.Count} of {answers.Count}:\n" + string.Join("\n", wrong.Take(15)));
    }

    [TestMethod]
    public void What_is_taken_of_any_two_kinds_is_true_of_the_rows_CSharp_says_on_SQLite()
        => AssertRight(KindsFamily.Ask(KindsFamily.Options().UseSqlite("Data Source=:memory:").Options, sql => !sql.Contains("::", StringComparison.Ordinal)));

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
