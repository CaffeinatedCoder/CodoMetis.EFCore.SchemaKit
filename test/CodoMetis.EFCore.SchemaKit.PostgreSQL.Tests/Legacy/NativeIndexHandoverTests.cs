using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Legacy5x.Indexes;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>
/// A project that comes from 5.x and declares some of its indexes with EF Core's and Npgsql's
/// own <c>HasIndex</c> instead of SchemaKit (#346): the snapshot the published 5.6.0 scaffolded,
/// against a model that moves six of its indexes to the native API and keeps the rest.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class NativeIndexHandoverTests
{
    /// <summary>The names of the six indexes the native model declares, as the database has them from 5.x.</summary>
    internal static readonly string[] Moved =
        ["ux_account_email_active", "ix_account_email_all", "IX_accounts_GranteeId_Kind", "IX_accounts_Kind_Rank_Score", "ux_account_nick", "ix_account_kind_hash"];

    public sealed class Native : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var account = MovedIndexes.Tables(modelBuilder);
            account.DeclarePostgres(pg => [.. MovedIndexes.OfAccounts(pg).Where(made => made.Declaration is PgIndex index && !Moved.Contains(index.Name ?? Default(index)))]);
            account.HasIndex(x => x.Email, "ux_account_email_active").IsUnique().HasFilter("\"DeletedOn\" IS NULL");
            account.HasIndex(x => x.Email, "ix_account_email_all");
            account.HasIndex(x => new { x.GranteeId, x.Kind }).IsUnique();
            account.HasIndex(x => new { x.Kind, x.Rank, x.Score }).IsDescending(false, true, false).HasNullSortOrder(NullSortOrder.NullsLast, NullSortOrder.NullsFirst, NullSortOrder.NullsFirst);
            account.HasIndex(x => x.Nick, "ux_account_nick").IsUnique().HasOperators("text_pattern_ops").AreNullsDistinct(false);
            account.HasIndex(x => x.Kind, "ix_account_kind_hash").HasMethod("hash");
            modelBuilder.Entity<Vehicle>().DeclarePostgres(pg => [pg.Unique(x => x.Plate, name: "ux_vehicle_plate"), pg.BTree(x => x.OwnerId)]);
        }

        private static string Default(PgIndex index) => index switch
        {
            PgIndex.BTree { Keys: [{ Target: KeyTarget.Column { Path: "GranteeId" } }, { Target: KeyTarget.Column { Path: "Kind" } }] } => "IX_accounts_GranteeId_Kind",
            PgIndex.BTree { Keys: [{ Target: KeyTarget.Column { Path: "Kind" } }, { Target: KeyTarget.Column { Path: "Rank" } }, { Target: KeyTarget.Column { Path: "Score" } }] } => "IX_accounts_Kind_Rank_Score",
            _ => "",
        };
    }

    /// <summary>
    /// What EF Core writes for the native indexes, statement for statement: the DDL of 5.x's
    /// indexes, under the same names, a default name included. An ascending key with its nulls
    /// last and a descending one with its nulls first are written out, and are PostgreSQL's
    /// order anyway.
    /// </summary>
    internal static readonly string[] NativeDdl =
    [
        "CREATE INDEX ix_account_email_all ON accounts (\"Email\");",
        "CREATE INDEX ix_account_kind_hash ON accounts USING hash (\"Kind\");",
        "CREATE UNIQUE INDEX \"IX_accounts_GranteeId_Kind\" ON accounts (\"GranteeId\", \"Kind\");",
        "CREATE INDEX \"IX_accounts_Kind_Rank_Score\" ON accounts (\"Kind\" NULLS LAST, \"Rank\" DESC NULLS FIRST, \"Score\" NULLS FIRST);",
        "CREATE UNIQUE INDEX ux_account_email_active ON accounts (\"Email\") WHERE \"DeletedOn\" IS NULL;",
        "CREATE UNIQUE INDEX ux_account_nick ON accounts (\"Nick\" text_pattern_ops) NULLS NOT DISTINCT;",
    ];

    /// <summary>
    /// The first migration after the move drops each moved index and creates it again: SchemaKit
    /// reads 5.x's index out of the snapshot and drops it, and EF Core creates its own, which it
    /// does not know is there. The two are one index in the database, so the migration rebuilds it
    /// (without <c>CONCURRENTLY</c>, so the table is locked against writes while it is built). Down
    /// is the same the other way. Nothing else of the snapshot moves.
    /// </summary>
    [TestMethod]
    public void Moving_an_index_to_native_HasIndex_drops_and_creates_it_under_the_same_name()
    {
        using var context = LegacyFixture.Context<Native>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var (snapshot, model) = (LegacyFixture.IndexesSnapshot(context), context.Relational());

        var up = differ.GetDifferences(snapshot, model);
        CollectionAssert.AreEquivalent(Moved.Select(name => $"DROP INDEX {Quoted(name)};").ToList(), up.OfType<SqlOperation>().Select(o => o.Sql).ToList(), "Up drops each moved index");
        CollectionAssert.AreEquivalent(Moved, up.OfType<CreateIndexOperation>().Select(o => o.Name).ToList(), "and EF Core creates it under its name");
        Assert.HasCount(2 * Moved.Length, up);

        var generator = context.GetService<IMigrationsSqlGenerator>();
        CollectionAssert.AreEquivalent(
            NativeDdl,
            generator.Generate([.. up.OfType<CreateIndexOperation>()], context.GetService<IDesignTimeModel>().Model).Select(c => c.CommandText.Trim()).ToList());

        var down = differ.GetDifferences(model, snapshot);
        CollectionAssert.AreEquivalent(Moved, down.OfType<DropIndexOperation>().Select(o => o.Name).ToList(), "Down drops EF Core's index");
        Assert.HasCount(Moved.Length, down.OfType<SqlOperation>().Where(o => o.Sql.StartsWith("CREATE", StringComparison.Ordinal)));
        Assert.HasCount(2 * Moved.Length, down);

        static string Quoted(string name) => name.Any(char.IsUpper) ? $"\"{name}\"" : name;
    }
}
