using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>
/// One model on two databases (#22): the way is EF Core's own check of the provider around the
/// declarations, and there is no option that ignores one provider's. Without the check the model
/// fails where it declares, whatever is registered, and the message says the check.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TwoProvidersTests
{
    private const string Index = "ix_thing_name";

    public sealed class Checked(DbContextOptions<Checked> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();

            if (Database.IsNpgsql())
                modelBuilder.Entity<Thing>().DeclarePostgres(pg => [pg.BTree(thing => thing.Name, name: Index)]);
        }
    }

    private sealed class Unchecked(DbContextOptions<Unchecked> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Thing>().DeclarePostgres(pg => [pg.BTree(thing => thing.Name, name: Index)]);
    }

    private static DbContextOptionsBuilder<TContext> Options<TContext>() where TContext : DbContext
        => new DbContextOptionsBuilder<TContext>().ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

    private static Checked OnNpgsql()
        => new(Options<Checked>().UseNpgsql("Host=localhost;Database=schemakit_tests", o => SchemaKitNpgsqlDbContextOptionsBuilderExtensions.UseSchemaKit(o)).Options);

    [TestMethod]
    public void One_model_with_a_check_of_the_provider_works_on_both()
    {
        using (var npgsql = OnNpgsql())
            StringAssert.Contains(npgsql.Database.GenerateCreateScript(), $"CREATE INDEX {Index}");

        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var sqlite = new Checked(Options<Checked>().UseSqlite(connection).Options))
        {
            Assert.IsTrue(sqlite.Database.EnsureCreated());
            sqlite.Add(new Thing { Name = "a" });
            Assert.AreEqual(1, sqlite.SaveChanges());
        }

        // And the model of the one is not the other's: EF Core keeps one for each provider.
        using var again = OnNpgsql();
        StringAssert.Contains(again.Database.GenerateCreateScript(), $"CREATE INDEX {Index}");
    }

    /// <summary>On SQLite without SchemaKit, with the kernel's registration, and on Npgsql with the kernel's alone.</summary>
    [TestMethod]
    public void Without_the_check_the_model_fails_and_the_message_says_it()
    {
        foreach (var options in new[]
                 {
                     Options<Unchecked>().UseSqlite("Data Source=:memory:").Options,
                     Options<Unchecked>().UseSqlite("Data Source=:memory:").UseSchemaKit().Options,
                     Options<Unchecked>().UseNpgsql("Host=localhost").UseSchemaKit().Options,
                 })
        {
            using var context = new Unchecked(options);
            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
            StringAssert.Contains(refused.Message, "Thing declares a");
            StringAssert.Contains(refused.Message, "declare them inside a check of the context's provider in OnModelCreating");
        }
    }

    /// <summary>
    /// The silent failure of a model used with the wrong options: PostgreSQL's snapshot diffed on
    /// SQLite. Passed over, its declarations would leave the snapshot with no drop, and nobody
    /// would track the objects again. It is refused, on either side.
    /// </summary>
    [TestMethod]
    public void The_other_providers_snapshot_is_refused()
    {
        using var npgsql = OnNpgsql();
        using var sqlite = new Checked(Options<Checked>().UseSqlite("Data Source=:memory:").UseSchemaKit().Options);
        var snapshot = SchemaOperationPlannerTests.Snapshot(npgsql);
        var differ = sqlite.GetService<IMigrationsModelDiffer>();

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(snapshot, SchemaOperationPlannerTests.Model(sqlite))).Message,
            "Thing carries a declaration of 'Pg.Index', and no contributor with that owner is registered");
        Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(SchemaOperationPlannerTests.Model(sqlite), snapshot));
        Assert.ThrowsExactly<InvalidOperationException>(() => differ.HasDifferences(snapshot, SchemaOperationPlannerTests.Model(sqlite)));
    }

    /// <summary>
    /// The record beside it: without <c>UseSchemaKit()</c> on SQLite's options nothing of
    /// SchemaKit's is asked, so EF Core scaffolds a migration from PostgreSQL's snapshot, drops
    /// nothing for the index, and the next snapshot holds no declaration. It is why the README
    /// says to register it where migrations could be scaffolded with the wrong options.
    /// </summary>
    [TestMethod]
    public void Without_SchemaKit_on_the_other_provider_its_snapshot_is_diffed_and_the_declarations_leave_it()
    {
        using var npgsql = OnNpgsql();
        using var sqlite = new Checked(Options<Checked>().UseSqlite("Data Source=:memory:").Options);
        var snapshot = SchemaOperationPlannerTests.Snapshot(npgsql);
        var model    = SchemaOperationPlannerTests.Model(sqlite);

        Assert.IsTrue(snapshot.Model.GetEntityTypes().Single().GetAnnotations().Any(annotation => annotation.Name.StartsWith("CodoMetis:Pg.Index:", StringComparison.Ordinal)));

        var operations = sqlite.GetService<IMigrationsModelDiffer>().GetDifferences(snapshot, model);
        Assert.IsFalse(operations.Any(operation => operation is SqlOperation or DropIndexOperation));
        Assert.IsFalse(model.Model.GetEntityTypes().Single().GetAnnotations().Any(annotation => annotation.Name.StartsWith("CodoMetis:", StringComparison.Ordinal)));
    }

    // ---- an owner without a prefix ------------------------------------------------------------------------

    private abstract record Prefixless<TSelf> where TSelf : Prefixless<TSelf>
    {
        public string Kind => "kind";

        public string? Name => "name";

        public int Epoch => 1;

        public void Write(SchemaJsonWriter writer)
        {
        }
    }

    private sealed record NoPrefix : Prefixless<NoPrefix>, ISchemaDeclaration<NoPrefix>
    {
        public static string OwnerId => "RowConstraint";

        public string Owner => OwnerId;

        public static NoPrefix Read(SchemaDeclarationHeader header, SchemaJsonReader reader) => new();
    }

    private sealed class NoPrefixContributor(SchemaContributorDependencies dependencies) : SchemaContributor<NoPrefix, TestGuardDescriptor>(dependencies)
    {
        public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 1);
        protected override TestGuardDescriptor Resolve(NoPrefix declaration, TableResolver resolver) => throw new NotSupportedException();
        protected override void Create(TestGuardDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
        protected override void Drop(TestGuardDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
        protected override SchemaChange Plan(TestGuardDescriptor from, TestGuardDescriptor to, SchemaSql sql) => throw new NotSupportedException();
        protected override Impact ImpactOf(TestGuardDescriptor descriptor, BaseChange change) => throw new NotSupportedException();
        protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<NoPrefix, TestGuardDescriptor> model) => [];
        protected override IEnumerable<NameClaim> Claims(TestGuardDescriptor descriptor) => [];
    }

    private sealed class Reserving(DbContextOptions<Reserving> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>().Metadata.Declare([new NoPrefix()]);
    }

    /// <summary>
    /// A name without a prefix is kept for a declaration every provider's package can render: a
    /// package that takes one is refused where it declares and at the first diff.
    /// </summary>
    [TestMethod]
    public void An_owner_without_a_prefix_is_reserved()
    {
        var builder = Options<Reserving>().UseProvider(Provider.Npgsql);
        ServicesExtension.Add(builder, "reserved", services => services.AddSchemaContributor<NoPrefixContributor>());
        using var context = new Reserving(builder.UseSchemaKit().Options);
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model).Message, "has the owner 'RowConstraint', without a prefix");

        using var bare = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(more: services => services.AddSchemaContributor<NoPrefixContributor>());
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => bare.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(bare))).Message,
            "has the owner 'RowConstraint', without a prefix");
    }

    [TestMethod]
    [DataRow("RowConstraint", true), DataRow(".View", true), DataRow("Acme.", true), DataRow("Acme.View", false), DataRow("Pg.ComplexIndexes5x.Temporal", false)]
    public void An_owner_is_a_prefix_and_a_name(string owner, bool reserved)
        => Assert.AreEqual(reserved, DeclarationCodec.IsReserved(owner));
}
