using System.Reflection;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// <c>dotnet ef migrations add</c> for a table that leaves the default schema (#544), through EF
/// Core's own scaffolder. It writes Down with Up, and the Down of such a move is the move back,
/// which Npgsql writes no statement for. Until #544 it was refused under a declared object, so no
/// migration that moved one into a schema could be scaffolded, while every test asked for Up alone.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SchemaMoveScaffoldingTests
{
    private const string Back = "ALTER TABLE IF EXISTS app.role_grants SET SCHEMA public;";

    /// <summary>A consumer's project that holds one migration: what the scaffolder diffs the model with.</summary>
    private sealed class HeldAssembly(IModel snapshot) : IMigrationsAssembly
    {
        private sealed class Held(IModel model) : ModelSnapshot
        {
            public override IModel Model => model;

            protected override void BuildModel(ModelBuilder modelBuilder) => throw new NotSupportedException();
        }

        public IReadOnlyDictionary<string, TypeInfo> Migrations { get; } = new Dictionary<string, TypeInfo>();

        public ModelSnapshot? ModelSnapshot { get; } = new Held(snapshot);

        public Assembly Assembly => typeof(HeldAssembly).Assembly;

        public void AddMigrations(Assembly additionalMigrationsAssembly) => throw new NotSupportedException();

        public string? FindMigrationId(string nameOrId) => null;

        public Migration CreateMigration(TypeInfo migrationClass, string activeProvider) => throw new NotSupportedException();
    }

    private static (string Up, string Down) Scaffolded<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Contexts.Of<TFrom>();
        using var to = Contexts.Of<TTo>();
        var services = new DesignTimeServicesBuilder(typeof(SchemaMoveScaffoldingTests).Assembly, typeof(SchemaMoveScaffoldingTests).Assembly, new OperationReporter(handler: null), []).Build(to);
        var dependencies = services.GetRequiredService<MigrationsScaffolderDependencies>() with { MigrationsAssembly = new HeldAssembly(Snapshots.Of(from).Model) };

        var code = new MigrationsScaffolder(dependencies).ScaffoldMigration("Moved", rootNamespace: "Scaffolded").MigrationCode;
        var down = code.IndexOf("protected override void Down", StringComparison.Ordinal);
        Assert.IsTrue(down > 0, code);
        return (code[..down], code[down..]);
    }

    [TestMethod]
    public void A_table_that_gets_a_schema_is_scaffolded_with_its_way_back()
    {
        var (up, down) = Scaffolded<SchemaMoveModels.Indexed, SchemaMoveModels.IndexedInASchema>();

        StringAssert.Contains(up, "newSchema: \"grants\"");
        Assert.IsFalse(up.Contains("migrationBuilder.Sql", StringComparison.Ordinal), up);
        Assert.AreEqual(1, down.Split("migrationBuilder.Sql").Length - 1, down);
        AssertInOrder(down, "RenameTable", Back.Replace("app.", "grants."));
    }

    /// <summary><c>HasDefaultSchema</c> moves every table that names no schema.</summary>
    [TestMethod]
    public void A_model_that_gets_a_default_schema_is_scaffolded_with_its_way_back()
    {
        var (up, down) = Scaffolded<SchemaMoveModels.Indexed, SchemaMoveModels.IndexedUnderADefaultSchema>();

        Assert.IsFalse(up.Contains("migrationBuilder.Sql", StringComparison.Ordinal), up);
        AssertInOrder(down, "RenameTable", Back);
    }

    /// <summary>The first declaration comes in the migration that brings the default schema, so Down drops it where the table is and then moves the table.</summary>
    [TestMethod]
    public void A_first_declaration_beside_a_default_schema_is_scaffolded_with_its_way_back()
    {
        var (up, down) = Scaffolded<SchemaMoveModels.Plain, SchemaMoveModels.IndexedUnderADefaultSchema>();

        AssertInOrder(up, "RenameTable", "CREATE INDEX ix_grantee ON app.role_grants");
        AssertInOrder(down, "DROP INDEX app.ix_grantee;", "RenameTable", Back);
    }

    /// <summary>A guard's function has the model's default schema and moves with it; the guard, which calls another function then, is created again.</summary>
    [TestMethod]
    public void A_guard_and_its_function_are_scaffolded_with_their_way_back()
    {
        var (up, down) = Scaffolded<SchemaMoveModels.Guarded, SchemaMoveModels.GuardedUnderADefaultSchema>();

        AssertInOrder(up, "RenameTable", "ALTER FUNCTION public.codometis_row_constraint() SET SCHEMA app;", "CREATE TRIGGER rc_revoked");
        AssertInOrder(down, "DROP TRIGGER rc_revoked ON app.role_grants;", "RenameTable", Back, "ALTER FUNCTION app.codometis_row_constraint() SET SCHEMA public;", "CREATE TRIGGER rc_revoked");
    }

    /// <summary>The control: a table nothing is declared on is EF Core's and Npgsql's, and no statement is written for it.</summary>
    [TestMethod]
    public void A_table_nothing_is_declared_on_is_scaffolded_as_without_SchemaKit()
    {
        var (up, down) = Scaffolded<SchemaMoveModels.Plain, SchemaMoveModels.PlainUnderADefaultSchema>();

        StringAssert.Contains(up, "RenameTable");
        StringAssert.Contains(down, "RenameTable");
        Assert.IsFalse((up + down).Contains("migrationBuilder.Sql", StringComparison.Ordinal), up + down);
    }

    private static void AssertInOrder(string code, params string[] parts)
    {
        // As the migration's C# has them, a statement in a string literal.
        var places = parts.Select(part => code.IndexOf(part.Replace("\"", "\\\""), StringComparison.Ordinal)).ToList();
        CollectionAssert.DoesNotContain(places, -1, $"{string.Join(", ", places)}\n{code}");
        CollectionAssert.AreEqual(places.Order().ToList(), places, code);
    }
}
