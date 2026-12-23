using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Legacy5xSqlServer.Leaving;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// The database the published 5.6.0 built with filters a declaration here is refused for (#540,
/// #545), on a live SQL Server 2022: the migration that takes an index out drops the one the
/// database has, and the way back builds it again, by the catalog's own text of the filter.
/// <c>RefusalTableTests</c> holds that both scaffold.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class LeavingLiveTests
{
    // The tables and the indexes of 5.x's script as one batch. The tools that run a script would
    // look for GO in the comment of one of them; the server does not.
    private static LiveDatabase BuiltBy5x()
    {
        const string begin = "BEGIN TRANSACTION;", end = "INSERT INTO [__EFMigrationsHistory]";
        var script = File.ReadAllText(Path.Combine(Path.GetDirectoryName(LegacyFixture.Folder)!, "ScaffoldedLeaving", "Initial.sql"));
        var from = script.IndexOf(begin, StringComparison.Ordinal);
        var to = script.IndexOf(end, StringComparison.Ordinal);
        Assert.IsTrue(from >= 0 && to > from, "The script is not the one the fixture had.");

        var database = new LiveDatabase();
        database.Execute(script[(from + begin.Length)..to]);
        return database;
    }

    private static void Apply(LiveDatabase database, IReadOnlyList<MigrationOperation> operations)
    {
        using var context = Leaving.Context(options => options.UseSqlServer(database.ConnectionString, o => o.UseSchemaKit()), LeavingTables.Build);
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model);
        context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());
    }

    [TestMethod]
    [DataRow(nameof(BrokenString), "ix_broken_string", DisplayName = "a filter with a line break in a string")]
    [DataRow(nameof(BatchLine), "ix_batch_line", DisplayName = "a filter with a line that is GO")]
    [DataRow(nameof(ContinuedLine), "ix_continued_line", DisplayName = "a filter with a backslash at a line's end")]
    [DataRow(nameof(WordsOfADrop), "ix_words_of_a_drop", DisplayName = "a filter with the words of a drop in a comment")]
    [DataRow(nameof(Terminated), "ix_terminated", DisplayName = "a filter that ends with a terminator")]
    public void What_5x_built_is_dropped_and_built_again(string entityType, string name)
    {
        using var database = BuiltBy5x();
        var built = database.Declared();
        Assert.HasCount(5, built, string.Join("\n", built));

        using var without = Leaving.Context(options => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            LeavingTables.Build(modelBuilder);
            modelBuilder.Entity($"Legacy5xSqlServer.Leaving.{entityType}").AcknowledgeLegacyDrop(name);
        });
        var answers = Leaving.Ask(without, LegacyFixture.LeavingSnapshot(entityType));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

        Apply(database, answers[0].Operations);
        CollectionAssert.AreEqual(built.Where(index => !index.Contains(name, StringComparison.Ordinal)).ToList(), database.Declared());

        Apply(database, answers[1].Operations);
        CollectionAssert.AreEqual(built, database.Declared());
    }
}
