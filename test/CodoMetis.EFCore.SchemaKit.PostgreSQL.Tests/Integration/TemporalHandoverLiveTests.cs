using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// A temporal constraint of 5.x moved to Npgsql's <c>WithoutOverlaps()</c> on a live server (#18).
/// The database is built by the migration the published 5.6.0 scaffolded, statement for
/// statement, and the first migration after the move is applied to it. The catalog decides
/// whether that leaves what <c>EnsureCreated()</c> builds, and the server whether the table still
/// refuses an overlap.
/// </summary>
/// <remarks>
/// <c>WITHOUT OVERLAPS</c> is PostgreSQL 18's. On 16 the database 5.x's migration builds cannot
/// exist, which the server's refusal of 5.x's own statement shows.
/// </remarks>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class TemporalHandoverLiveTests
{
    private static void Apply(DbContext context, IReadOnlyList<MigrationOperation> operations)
    {
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model);
        context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());
    }

    /// <summary>Every primary key, unique constraint and exclusion constraint, and every index, as the server writes each. No OID.</summary>
    private static List<string> Catalog(LiveDatabase database)
    {
        using var connection = database.Open();
        return
        [
            .. connection.Column("""
                SELECT c.conrelid::pg_catalog.regclass::pg_catalog.text || ' ' || c.conname::pg_catalog.text || ' '
                       || c.contype::pg_catalog.text || ' ' || pg_catalog.pg_get_constraintdef(c.oid)
                FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_namespace n ON n.oid = c.connamespace
                WHERE n.nspname = 'public' AND c.contype IN ('p', 'u', 'x')
                ORDER BY 1
                """),
            .. database.Indexes(),
        ];
    }

    private static int Major(LiveDatabase database)
    {
        using var connection = database.Open();
        return int.Parse(connection.Column("SELECT pg_catalog.current_setting('server_version_num')")[0]) / 10000;
    }

    /// <summary>Refuses a second period of product 7 that overlaps the first, under the constraint's name.</summary>
    private static void OverlapIsRefused(LiveDatabase database)
    {
        database.Execute("""DELETE FROM "Tariff"; INSERT INTO "Tariff" ("ProductId", "Valid") VALUES (7, '[2026-01-01,2026-02-01)'), (8, '[2026-01-01,2026-02-01)')""");

        var refused = Assert.ThrowsExactly<PostgresException>(
            () => database.Execute("""INSERT INTO "Tariff" ("ProductId", "Valid") VALUES (7, '[2026-01-15,2026-03-01)')"""));
        Assert.AreEqual("AK_Tariff_ProductId_Valid", refused.ConstraintName, refused.MessageText);

        // And a period of the same product that does not overlap is taken.
        database.Execute("""INSERT INTO "Tariff" ("ProductId", "Valid") VALUES (7, '[2026-02-01,2026-03-01)')""");
    }

    /// <summary>
    /// False on a server before 18, after holding that it refuses 5.x's own migration there: the
    /// record of the remarks, so that the lane on 16 asks the server something too.
    /// </summary>
    private static bool Takes5xsMigration(LiveDatabase database)
    {
        if (Major(database) >= 18) return true;

        using var context = TemporalHandoverTests.Context<TemporalHandoverTests.Native>(database.ConnectionString);
        var refused = Assert.ThrowsExactly<PostgresException>(() => Apply(context, LegacyFixture.OtherKindsMigration.Up));
        Assert.AreEqual(PostgresErrorCodes.SyntaxError, refused.SqlState, refused.MessageText);
        return false;
    }

    [TestMethod]
    public void The_database_5x_built_and_the_first_migration_leave_what_EnsureCreated_builds_and_back()
    {
        using var built = new LiveDatabase();
        if (!Takes5xsMigration(built)) return;

        var (up, down) = TemporalHandoverTests.Operations<TemporalHandoverTests.Native>();

        using var context = TemporalHandoverTests.Context<TemporalHandoverTests.Native>(built.ConnectionString);
        Apply(context, LegacyFixture.OtherKindsMigration.Up);
        var as5xBuiltIt = Catalog(built);
        OverlapIsRefused(built);

        Apply(context, up);

        using var created = new LiveDatabase();
        using (var fresh = TemporalHandoverTests.Context<TemporalHandoverTests.Native>(created.ConnectionString))
            fresh.Database.EnsureCreated();

        CollectionAssert.AreEqual(Catalog(created), Catalog(built));
        OverlapIsRefused(built);

        // Down creates 5.x's constraint again as 5.x wrote it.
        Apply(context, down);
        CollectionAssert.AreEqual(as5xBuiltIt, Catalog(built));
        OverlapIsRefused(built);
    }

    /// <summary>A period that has to change, moved to an exclusion constraint declared here: the table refuses the same overlap.</summary>
    [TestMethod]
    public void Moved_to_an_exclusion_constraint_the_table_refuses_the_same_overlap()
    {
        using var built = new LiveDatabase();
        if (!Takes5xsMigration(built)) return;

        using var context = TemporalHandoverTests.Context<TemporalHandoverTests.AsExclusion>(built.ConnectionString);
        Apply(context, LegacyFixture.OtherKindsMigration.Up);
        Apply(context, TemporalHandoverTests.Operations<TemporalHandoverTests.AsExclusion>().Up);

        using var created = new LiveDatabase();
        using (var fresh = TemporalHandoverTests.Context<TemporalHandoverTests.AsExclusion>(created.ConnectionString))
            fresh.Database.EnsureCreated();

        CollectionAssert.AreEqual(Catalog(created), Catalog(built));
        OverlapIsRefused(built);
    }
}
