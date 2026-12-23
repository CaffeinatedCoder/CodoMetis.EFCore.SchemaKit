using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The verifier against the catalog's own list of what it holds (#593): each column of the tables
/// the probes read is in <see cref="CatalogColumns" />, and what the table says of it is so.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class CatalogColumnsLiveTests
{
    /// <summary>A column a new major brings is one nobody has said anything of, and one that is gone is a row about nothing.</summary>
    [TestMethod]
    public void Each_column_the_server_has_is_in_the_table()
    {
        using var database = new LiveDatabase();
        using var connection = database.Open();
        var major = connection.PostgreSqlVersion.Major;
        var tables = CatalogColumns.All.Select(column => column.Table).Distinct().ToArray();

        var held = connection.Column(
            $"""
            SELECT c.relname || '.' || a.attname FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid
            WHERE c.relnamespace = 'pg_catalog'::regnamespace AND c.relname IN ({string.Join(", ", tables.Select(table => $"'{table}'"))}) AND a.attnum > 0 AND NOT a.attisdropped
            """);
        var said = CatalogColumns.All.Where(column => column.Since <= major).Select(column => column.ToString()).ToList();

        Assert.AreEqual("", string.Join(", ", held.Except(said)), $"PostgreSQL {major} has columns the verifier's table says nothing of: is each compared, or without effect, and why?");
        Assert.AreEqual("", string.Join(", ", said.Except(held)), $"PostgreSQL {major} has no such column.");
        Assert.AreEqual(said.Count, said.Distinct().Count(), "A column has two rows.");
        CollectionAssert.AreEquivalent(new[] { "pg_class", "pg_constraint", "pg_index", "pg_proc", "pg_trigger" }, tables);
    }

    /// <summary>
    /// Each column changed by hand, in a transaction that is rolled back. One that is compared is
    /// reported, by the finding its row states. One without effect leaves the report clean, and
    /// every statement the objects are there to refuse is refused as before.
    /// </summary>
    [TestMethod]
    public void Each_column_changed_by_hand_is_what_the_table_says()
    {
        using var database = new LiveDatabase();
        using var context = TakenGrid.Context.With(CatalogColumns.Model);
        context.Database.SetConnectionString(database.ConnectionString);
        context.Database.EnsureCreated();
        context.Database.OpenConnection();
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();

        Assert.AreEqual("", NotPresent(), "The control: as created.");
        Assert.AreEqual("", NotRefused(), "The control: as created.");

        List<string> wrong = [];
        var (compared, without) = (0, 0);
        foreach (var column in CatalogColumns.All.Where(column => column.Since <= connection.PostgreSqlVersion.Major))
        {
            if (column.ByHand is null)
            {
                if (column.Finding is not null) wrong.Add($"{column}: it is compared, and no change by hand shows it");
                continue;
            }

            using var transaction = context.Database.BeginTransaction();
            connection.Execute(column.ByHand);
            var found = NotPresent();
            if (column.Finding is { } finding)
            {
                compared++;
                if (!found.StartsWith(finding, StringComparison.Ordinal)) wrong.Add($"{column}: expected '{finding}', found '{found}'");
            }
            else
            {
                without++;
                if (found.Length > 0) wrong.Add($"{column}: said to be without effect, found '{found}'");
                if (NotRefused() is { Length: > 0 } taken) wrong.Add($"{column}: said to be without effect, and {taken}");
            }
        }

        Assert.AreEqual("", string.Join("\n", wrong));
        Assert.IsTrue(compared >= 45 && without >= 25, $"{compared} columns compared and {without} without effect were changed.");

        string NotPresent()
            => string.Join("; ", context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().NotPresent.OrderBy(o => o.Owner == PgRowConstraint.OwnerId).ThenBy(o => o.Name, StringComparer.Ordinal).Select(o => $"{o.Name}: " + o.Finding switch
            {
                CatalogFinding.Different different => string.Join(" | ", different.Facets),
                CatalogFinding.Missing             => "missing",
                var other                          => other.ToString(),
            }));

        // Each in a transaction, or a savepoint, of its own, which the refusal ends.
        string NotRefused()
        {
            List<string> taken = [];
            foreach (var (statement, state) in CatalogColumns.Refused)
            {
                using var own = context.Database.CurrentTransaction is null ? context.Database.BeginTransaction() : null;
                connection.Execute("SAVEPOINT s");
                try
                {
                    connection.Execute(statement);
                    taken.Add($"taken: {statement}");
                }
                catch (PostgresException refused)
                {
                    if (refused.SqlState != state) taken.Add($"{refused.SqlState} ({refused.MessageText}) and not {state}: {statement}");
                }

                connection.Execute("ROLLBACK TO SAVEPOINT s");
            }

            return string.Join("\n", taken);
        }
    }
}
