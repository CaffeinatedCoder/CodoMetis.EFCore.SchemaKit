using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

// The consumer's own namespace, as in LegacyFixture.cs: the scaffolded migrations name its context.
namespace Legacy5x
{
    /// <summary>The context of <c>test/Fixtures/ComplexIndexes5x/Generator/ForeignKey.cs</c>, which the migrations name in an attribute.</summary>
    public sealed class ForeignKeyContext(DbContextOptions<ForeignKeyContext> options) : DbContext(options);
}

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy
{
    using Legacy5x;

    /// <summary>
    /// The way over 5.6.0 for a project with a temporal foreign key (#478): 5.6.0 scaffolds the
    /// migration that takes the foreign key out, and from its snapshot the project moves here, with
    /// Npgsql's own <c>WithPeriod()</c> in its first migration. Everything of 5.x's is what the
    /// published 5.6.0 scaffolded (<c>ScaffoldedForeignKey</c>).
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public sealed class TemporalForeignKeyTests
    {
        private const string Annotation = "CustomTemporal:ForeignKeys";

        /// <summary>The tables alone.</summary>
        internal static void Tables(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Opening>().ToTable("Opening");
            modelBuilder.Entity<Visit>().ToTable("Visit");
        }

        /// <summary>The model after the move: Npgsql's key in the place of the constraint, and its foreign key.</summary>
        private static Action<ModelBuilder> Moved(string? name = null) => modelBuilder =>
        {
            Tables(modelBuilder);
            modelBuilder.Entity<Opening>().HasAlternateKey(x => new { x.RoomId, x.Open }).WithoutOverlaps();
            var foreignKey = modelBuilder.Entity<Visit>().HasOne<Opening>().WithMany()
                .HasForeignKey(x => new { x.RoomId, x.During })
                .HasPrincipalKey(x => new { x.RoomId, x.Open })
                .WithPeriod();
            if (name is not null) foreignKey.HasConstraintName(name);
        };

        private static ModelOf Context(string? connection = null, string? name = null)
            => Leaving.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit().SetPostgresVersion(18, 0)), Moved(name));

        /// <summary>The model a migration of 5.6.0 left: its designer file's, which the snapshot after it is too.</summary>
        private static IModel After(int migration) => LegacyFixture.ForeignKey[migration].TargetModel;

        [TestMethod]
        public void A_snapshot_with_the_foreign_key_is_refused_with_the_way_over_5_6_0()
        {
            using var context = Context();
            Assert.IsNotNull(After(0).FindEntityType(typeof(Visit).FullName!)!.FindAnnotation(Annotation), "the premise");

            foreach (var answer in Leaving.Ask(context, After(0)))
            {
                Assert.IsInstanceOfType<InvalidOperationException>(answer.Refusal, answer.Way);
                StringAssert.Contains(answer.Refusal!.Message, "remove HasTemporalForeignKey and scaffold a migration with 5.6.0");
                StringAssert.Contains(answer.Refusal.Message, "WithPeriod()");
            }
        }

        [TestMethod]
        public void Taken_out_with_5_6_0_the_project_moves_and_gets_Npgsqls_foreign_key()
        {
            // 5.6.0's migration is a plain drop, which any later version applies.
            var removed = Assert.IsInstanceOfType<DropForeignKeyOperation>(LegacyFixture.ForeignKey[1].UpOperations.Single());
            Assert.AreEqual("FK_Visit_Opening_RoomId_During", removed.Name);
            Assert.IsNull(After(1).FindEntityType(typeof(Visit).FullName!)!.FindAnnotation(Annotation), "the premise");

            using var context = Context();
            var answers = Leaving.Ask(context, After(1));
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

            CollectionAssert.AreEqual(
                new[]
                {
                    """ALTER TABLE "Opening" DROP CONSTRAINT "AK_Opening_RoomId_Open";""",
                    "CREATE EXTENSION IF NOT EXISTS btree_gist CASCADE;",
                    """ALTER TABLE "Opening" ADD CONSTRAINT "AK_Opening_RoomId_Open" UNIQUE ("RoomId", "Open" WITHOUT OVERLAPS);""",
                    """CREATE INDEX "IX_Visit_RoomId_During" ON "Visit" ("RoomId", "During");""",
                    // The statement 5.6.0 wrote for its own, under the same name.
                    Assert.IsInstanceOfType<SqlOperation>(LegacyFixture.ForeignKey[0].UpOperations[^1]).Sql,
                },
                Sql(context, answers[0].Operations));

            using var named = Context(name: "fk_visit_opening");
            StringAssert.StartsWith(Sql(named, Leaving.Ask(named, After(1))[0].Operations)[^1], "ALTER TABLE \"Visit\" ADD CONSTRAINT fk_visit_opening FOREIGN KEY (\"RoomId\", PERIOD \"During\")");
        }

        /// <summary>
        /// Both migrations of 5.6.0 and the first one after the move, on a database of 5.6.0's, leave what
        /// <c>EnsureCreated()</c> builds; the server refuses a visit outside the room's openings before,
        /// and afterwards, and the way back is the database 5.6.0 left.
        /// </summary>
        [TestMethod, TestCategory("Integration")]
        public void On_a_server_the_way_leaves_what_EnsureCreated_builds_and_the_foreign_key_holds()
        {
            using LiveDatabase built = new(), created = new();
            using var context = Context(built.ConnectionString);
            if (Major(built) < 18) return;

            Apply(context, LegacyFixture.ForeignKey[0].UpOperations);
            built.Execute("""INSERT INTO "Opening" ("RoomId", "Open") VALUES (1, '[2026-01-01,2026-02-01)'); INSERT INTO "Visit" ("RoomId", "During") VALUES (1, '[2026-01-10,2026-01-12)')""");
            VisitOutsideIsRefused(built);

            Apply(context, LegacyFixture.ForeignKey[1].UpOperations);
            var as5xLeftIt = Catalog(built);
            var answers = Leaving.Ask(context, After(1));

            // Nothing holds it in between, and a row that breaks it fails the migration, which leaves nothing behind.
            built.Execute(Outside);
            Assert.AreEqual(PostgresErrorCodes.ForeignKeyViolation, Assert.ThrowsExactly<PostgresException>(() => Apply(context, answers[0].Operations)).SqlState);
            CollectionAssert.AreEqual(as5xLeftIt, Catalog(built));
            built.Execute("DELETE FROM \"Visit\" WHERE upper(\"During\") > '2026-02-01'");

            Apply(context, answers[0].Operations);
            using (var fresh = Context(created.ConnectionString)) fresh.Database.EnsureCreated();
            CollectionAssert.AreEqual(Catalog(created), Catalog(built));
            VisitOutsideIsRefused(built);

            Apply(context, answers[1].Operations);
            CollectionAssert.AreEqual(as5xLeftIt, Catalog(built));
            Apply(context, LegacyFixture.ForeignKey[1].DownOperations);
            VisitOutsideIsRefused(built);
        }

        private const string Outside = """INSERT INTO "Visit" ("RoomId", "During") VALUES (1, '[2026-01-20,2026-02-10)')""";

        private static void VisitOutsideIsRefused(LiveDatabase database)
        {
            var refused = Assert.ThrowsExactly<PostgresException>(() => database.Execute(Outside));
            Assert.AreEqual((PostgresErrorCodes.ForeignKeyViolation, "FK_Visit_Opening_RoomId_During"), (refused.SqlState, refused.ConstraintName), refused.MessageText);
        }

        private static List<string> Sql(DbContext context, IReadOnlyList<MigrationOperation> operations)
            => [.. context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model).Select(command => command.CommandText.Trim())];

        private static void Apply(DbContext context, IReadOnlyList<MigrationOperation> operations)
        {
            var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model);
            context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());
        }

        private static List<string> Catalog(LiveDatabase database)
        {
            using var connection = database.Open();
            return
            [
                .. connection.Column("""
                    SELECT c.conrelid::pg_catalog.regclass::pg_catalog.text || ' ' || c.conname::pg_catalog.text || ' ' || pg_catalog.pg_get_constraintdef(c.oid)
                    FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_namespace n ON n.oid = c.connamespace
                    WHERE n.nspname = 'public' AND c.contype IN ('p', 'u', 'x', 'f')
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
    }
}
