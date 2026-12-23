using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Legacy5x.Leaving;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The database the published 5.6.0 built with what a declaration here is refused for (#545): the
/// migration that takes an object out drops the one the database has, and the way back builds it
/// again, by the catalog's own text. <c>RefusalTableTests</c> holds that both scaffold.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class LeavingLiveTests
{
    private static LiveDatabase BuiltBy5x()
    {
        var database = new LiveDatabase();
        using var connection = database.Open();

        // The server keeps 63 bytes of the collation's name, here and in 5.x's statement.
        connection.Execute($"CREATE COLLATION {LeavingTables.LongCollation[..63]} FROM \"C\"");
        foreach (var statement in LegacyFixture.LeavingScript) connection.Execute(statement);
        return database;
    }

    private static void Apply(LiveDatabase database, IReadOnlyList<MigrationOperation> operations)
    {
        using var context = Leaving.Context(options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()), LeavingTables.Build);
        foreach (var command in context.GetServiceOf<IMigrationsSqlGenerator>().Generate(operations, model: null))
            database.Execute(command.CommandText);
    }

    [TestMethod]
    [DataRow(nameof(Crate), DisplayName = "indexes on a TPC root whose copies have shortened names")]
    [DataRow(nameof(Rental), DisplayName = "a constraint on a TPC root whose copy has a shortened name")]
    [DataRow(nameof(Pallet), DisplayName = "an index on an abstract TPC root with one table below it")]
    [DataRow(nameof(Loan), DisplayName = "a constraint on an abstract TPC root with one table below it")]
    [DataRow(nameof(Reading), DisplayName = "a short name on a column of 66 bytes")]
    [DataRow(nameof(Order), DisplayName = "a filter that ends with a terminator")]
    [DataRow(nameof(Memo), DisplayName = "a collation of 64 letters")]
    [DataRow(nameof(Sheet), DisplayName = "a member of a document named Null")]
    [DataRow(nameof(Parcel), DisplayName = "the key of a split entity with a filter by hand")]
    [DataRow(nameof(Legacy5x.Leaving.Booking), DisplayName = "an operator with its schema")]
    [DataRow(nameof(Slot), DisplayName = "an operator with a blank in front of it")]
    public void What_5x_built_is_dropped_and_built_again(string entityType)
    {
        using var database = BuiltBy5x();
        var built = database.Indexes();
        using var without = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            LeavingTables.Build(modelBuilder);
            modelBuilder.Entity($"Legacy5x.Leaving.{entityType}").AcknowledgeLegacyDrop(LegacyFixture.LeavingNames(entityType));
        });
        var answers = Leaving.Ask(without, LegacyFixture.LeavingSnapshot(entityType));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

        Apply(database, answers[0].Operations);
        var left = database.Indexes();

        var names = LegacyFixture.LeavingNames(entityType);
        Assert.HasCount(built.Count - names.Length, left, string.Join("\n", left));
        foreach (var name in names) Assert.IsFalse(left.Any(index => index.Contains(name, StringComparison.Ordinal)), name);

        Apply(database, answers[1].Operations);
        CollectionAssert.AreEqual(built, database.Indexes());
    }
}
