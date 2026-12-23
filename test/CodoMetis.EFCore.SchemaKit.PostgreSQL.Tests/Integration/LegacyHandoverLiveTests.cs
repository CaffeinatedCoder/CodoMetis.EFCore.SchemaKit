using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using Booking = Legacy5x.Booking;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// Coming from 5.x on a live server (#92, #18). The database is built by the migration 5.x
/// scaffolded, statement for statement. "No operations" is right only when that database holds
/// what the model declared with SchemaKit says, and the catalog decides that, not the differ.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class LegacyHandoverLiveTests
{
    /// <summary>Runs operations through the provider's generator, as <c>database update</c> does.</summary>
    private static void Apply(DbContext context, IReadOnlyList<Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation> operations)
    {
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model);
        context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());
    }

    [TestMethod]
    public void A_database_built_by_5x_holds_what_the_model_declared_here_creates()
    {
        using var built = new LiveDatabase();
        using (var context = LegacyFixture.Context<MovedModels.Declared>(built.ConnectionString))
            Apply(context, LegacyFixture.Up);

        using var created = new LiveDatabase();
        using (var context = LegacyFixture.Context<MovedModels.Declared>(created.ConnectionString))
            context.Database.EnsureCreated();

        var expected = created.Exclusions();
        Assert.HasCount(5, expected);
        CollectionAssert.AreEqual(expected, built.Exclusions());

        // And the first migration after the move has nothing to do there.
        CollectionAssert.AreEqual(Array.Empty<string>(), LegacyFixture.DiffTo<MovedModels.Declared>().Shape());
    }

    /// <summary>
    /// The same for two TPC hierarchies (#189): 5.x's migration leaves a copy of each constraint
    /// in every table, under the names a declaration here gives its copies, and a copy 5.x built
    /// refuses its table's overlapping rows under SchemaKit's model.
    /// </summary>
    [TestMethod]
    public void A_TPC_hierarchy_built_by_5x_holds_what_the_model_declared_here_creates()
    {
        using var built = new LiveDatabase();
        using var context = LegacyFixture.Context<MovedModels.TpcDeclared>(built.ConnectionString);
        Apply(context, LegacyFixture.TpcUp);

        using var created = new LiveDatabase();
        using (var fresh = LegacyFixture.Context<MovedModels.TpcDeclared>(created.ConnectionString))
            fresh.Database.EnsureCreated();

        var expected = created.Exclusions();
        Assert.HasCount(8, expected);
        CollectionAssert.AreEqual(expected, built.Exclusions());

        context.AddRange(
            new Legacy5x.CarRental { UnitId = 1, During = Days(1, 10) },
            new Legacy5x.BoatRental { UnitId = 1, During = Days(20, 30) });
        context.SaveChanges();

        context.Add(new Legacy5x.CarRental { UnitId = 2, During = Days(5, 15) });
        var refusal = (PostgresException)Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges()).InnerException!;
        Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, refusal.SqlState);
        Assert.AreEqual("EX_car_rentals_During", refusal.ConstraintName);
    }

    /// <summary>What the handover is for: the constraints 5.x built keep refusing what they refused, under SchemaKit's model.</summary>
    [TestMethod]
    public void The_constraints_5x_built_still_refuse_an_overlap()
    {
        using var database = new LiveDatabase();
        using var context = LegacyFixture.Context<MovedModels.Declared>(database.ConnectionString);
        Apply(context, LegacyFixture.Up);

        context.AddRange(
            new Booking { RoomId = 1, During = Days(1, 10) },
            new Booking { RoomId = 2, During = Days(1, 10) });
        context.SaveChanges();

        context.Add(new Booking { RoomId = 1, During = Days(5, 15) });
        var refused = Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges());
        Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, ((PostgresException)refused.InnerException!).SqlState);
    }

    /// <summary>A rename and a rebuild written against the snapshot run on the database 5.x built, and leave what the model says.</summary>
    [TestMethod]
    public void A_change_made_with_the_move_applies_to_the_database_5x_built()
    {
        using var built = new LiveDatabase();
        using (var context = LegacyFixture.Context<MovedModels.OneRenamed>(built.ConnectionString))
        {
            Apply(context, LegacyFixture.Up);
            Apply(context, LegacyFixture.DiffTo<MovedModels.OneRenamed>());
        }

        using var created = new LiveDatabase();
        using (var context = LegacyFixture.Context<MovedModels.OneRenamed>(created.ConnectionString))
            context.Database.EnsureCreated();

        CollectionAssert.AreEqual(created.Exclusions(), built.Exclusions());
    }

    [TestMethod]
    public void A_constraint_the_model_no_longer_declares_is_dropped_from_the_database_5x_built()
    {
        using var database = new LiveDatabase();
        using var context = LegacyFixture.Context<MovedModels.NothingDeclared>(database.ConnectionString);
        Apply(context, LegacyFixture.Up);
        Assert.HasCount(5, database.Exclusions());

        Apply(context, LegacyFixture.ConfirmedDiffTo<MovedModels.NothingDeclared>());

        CollectionAssert.AreEqual(Array.Empty<string>(), database.Exclusions());
    }

    /// <summary>
    /// An application that calls <c>Migrate()</c> when it starts, with a constraint forgotten: EF Core
    /// asks whether the model has changes, which is the refusal, and the database stays as it was.
    /// </summary>
    [TestMethod]
    public void An_application_that_migrates_at_its_start_stops_at_a_forgotten_constraint()
    {
        using var database = new LiveDatabase();
        using (var context = LegacyFixture.Context<MovedModels.NothingDeclared>(database.ConnectionString)) Apply(context, LegacyFixture.Up);
        var built = database.Exclusions();
        Assert.HasCount(5, built);

        using var starting = Leaving.Context(
            options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()), MovedModels.NothingDeclared.Build, LegacyFixture.SnapshotOf(LegacyFixture.Folder).Model);
        var refused = Assert.ThrowsExactly<InvalidOperationException>(starting.Database.Migrate);

        Assert.HasCount(5, ConfirmedDrops.Objects(refused.Message));
        CollectionAssert.AreEqual(built, database.Exclusions());
    }

    /// <summary>
    /// A table another context's migrations create, excluded from this context's, with an index 5.x
    /// built on it (#479): the published 5.6.0 writes such an index into the migration and this
    /// annotation into the snapshot. EF Core drops no such table when its entity type is taken out,
    /// so the drop of the index would leave the table there without it.
    /// </summary>
    [TestMethod]
    public void An_index_on_a_table_excluded_from_migrations_is_not_lost_with_its_entity_type()
    {
        using var database = new LiveDatabase();
        void Provider(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit());
        static void Pets(ModelBuilder modelBuilder) => modelBuilder.Entity<Pet>(pet =>
        {
            pet.ToTable("pets", table => table.ExcludeFromMigrations());
            pet.Property(x => x.Name).HasMaxLength(50);
        });
        static void Built(ModelBuilder modelBuilder)
        {
            Pets(modelBuilder);
            modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
            modelBuilder.Entity<Pet>().HasAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["Name"],"unique":true,"name":"ux_pet_name"}]""");
        }
        void Step(IModel from, Action<ModelBuilder> to)
        {
            using var context = Leaving.Context(Provider, to);
            var up = Leaving.Ask(context, from)[0];
            Assert.IsNull(up.Refusal, up.Refusal?.ToString());
            Apply(context, up.Operations);
        }

        // The other context's table, and 5.6.0's own statement.
        database.Execute("""CREATE TABLE pets ("Id" integer PRIMARY KEY, "Name" character varying(50) NOT NULL)""");
        database.Execute("""CREATE UNIQUE INDEX ux_pet_name ON pets ("Name");""");
        var built = database.Indexes();
        Assert.IsTrue(built.Any(index => index.Contains("ux_pet_name", StringComparison.Ordinal)), string.Join("\n", built));

        // The entity type is gone, or has an index of EF Core's under the name: the application stops and the index is there.
        foreach (var now in new Action<ModelBuilder>[] { _ => { }, modelBuilder => { Pets(modelBuilder); modelBuilder.Entity<Pet>().HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_pet_name"); } })
        {
            using var starting = Leaving.Context(Provider, now, Leaving.Written(Provider, Built));
            Assert.AreEqual(("ux_pet_name", "pets"), ConfirmedDrops.Objects(Assert.ThrowsExactly<InvalidOperationException>(starting.Database.Migrate).Message).Single());
            CollectionAssert.AreEqual(built, database.Indexes());
        }

        // Confirmed while the table is still mapped, the index goes, and the table outlives the entity type.
        Step(Leaving.Written(Provider, Built), modelBuilder => { Pets(modelBuilder); modelBuilder.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name"); });
        Step(Leaving.Written(Provider, Pets), _ => { });
        Assert.IsFalse(database.Indexes().Any(index => index.Contains("ux_pet_name", StringComparison.Ordinal)));
        database.Execute("""INSERT INTO pets VALUES (1, 'Rex'), (2, 'Rex')""");
    }

    private sealed class Pet
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private static NpgsqlRange<DateOnly> Days(int from, int to)
        => new(new DateOnly(2026, 1, from), lowerBoundIsInclusive: true, new DateOnly(2026, 1, to), upperBoundIsInclusive: false);
}
