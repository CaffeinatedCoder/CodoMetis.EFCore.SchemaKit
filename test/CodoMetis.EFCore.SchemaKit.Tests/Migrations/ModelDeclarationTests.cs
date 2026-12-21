using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

public static class ModelDeclarationModels
{
    public static readonly TestModelObject.Function Touch = new(["integer"], "text") { Schema = "audit", Name = "touch" };

    private static void Declare(ModelBuilder modelBuilder, params IModelSchemaObject[] declarations)
    {
        modelBuilder.Entity<Thing>();
        modelBuilder.Model.Declare(declarations);
    }

    public sealed class Bare : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    /// <summary>A model with one declaration of its own and nothing declared on an entity type.</summary>
    public sealed class OnTheModelAlone : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Touch);
    }

    /// <summary>The same beside a declaration on an entity type.</summary>
    public sealed class BesideAnEntityTypes : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Metadata.Declare([(TestGuard)new TestGuard.Trigger("Name") { Name = "tr_name" }]);
            modelBuilder.Model.Declare([Touch]);
        }
    }

    /// <summary>The function under another name: a change in place.</summary>
    public sealed class Renamed : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Touch with { Name = "touched" });
    }

    /// <summary>The function with another type to return: another object.</summary>
    public sealed class ReturnsAnInteger : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Touch with { Returns = "integer" });
    }

    /// <summary>A table for each concrete type of a TPC hierarchy, as the planner's tests have it.</summary>
    private static void Vehicles(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Vehicle>().UseTpcMappingStrategy().Property(v => v.Id).ValueGeneratedNever();
        modelBuilder.Entity<Car>().ToTable("Cars");
        modelBuilder.Entity<Roadster>().ToTable("Roadsters");
        modelBuilder.Entity<Truck>().ToTable("Trucks");
    }

    /// <summary>A function of the model beside a TPC hierarchy of three tables.</summary>
    public sealed class BesideTpc : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Vehicles(modelBuilder);
            modelBuilder.Model.Declare([Touch]);
        }
    }

    /// <summary>
    /// The control: an index whose name is taken in its schema, hung on the root of the same
    /// hierarchy: one in each table, its name suffixed.
    /// </summary>
    public sealed class OnTheRootOfTpc : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Vehicles(modelBuilder);
            modelBuilder.Entity<Vehicle>().Metadata.Declare([new LooseGuard("Plate") { Name = "touch" }]);
        }
    }

    /// <summary>The function in the model's default schema, with the schema left unsaid.</summary>
    public sealed class InTheDefaultSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");
            Declare(modelBuilder, Touch with { Schema = null });
        }
    }

    /// <summary>The bare model with the same default schema.</summary>
    public sealed class BareInTheDefaultSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");
            modelBuilder.Entity<Thing>();
        }
    }

    /// <summary>
    /// The same function twice: once with its schema left unsaid, once with the schema it is then
    /// in named. Two keys for the store, one object for the database.
    /// </summary>
    public sealed class TwiceBySchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");
            Declare(modelBuilder, Touch with { Schema = null }, Touch with { Schema = "app" });
        }
    }

    /// <summary>The same with no default schema of the model's: the schema the provider's package says, <c>public</c>.</summary>
    public sealed class TwiceInPublic : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Touch with { Schema = null }, Touch with { Schema = "public" });
    }

    /// <summary>The same in <c>dbo</c>.</summary>
    public sealed class TwiceInDbo : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Touch with { Schema = null }, Touch with { Schema = "dbo" });
    }

    /// <summary>The control of the two above: the function once, with its schema left unsaid.</summary>
    public sealed class OnceUnsaid : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Touch with { Schema = null });
    }

    /// <summary>Two overloads of one function: one scope and one name, two signatures.</summary>
    public sealed class Overloads : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Touch, Touch with { Arguments = ["text"] });
    }

    /// <summary>Two functions whose schemas differ in case alone.</summary>
    public sealed class SchemaInTwoCases : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Touch, Touch with { Schema = "Audit" });
    }

    /// <summary>
    /// The function with a body whose stored value was edited by hand to name a column by a
    /// property path: what <c>Declare</c> refuses where it is written.
    /// </summary>
    public sealed class AColumnByHand : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Declare(modelBuilder, Touch with { Body = SqlTemplate.Raw("SELECT 1") });
            var stored = modelBuilder.Model.GetAnnotations().Single(a => a.Name.StartsWith("CodoMetis:Test.Model:", StringComparison.Ordinal));
            modelBuilder.Model.SetAnnotation(stored.Name, ((string)stored.Value!).Replace("""{"raw":"SELECT 1"}""", """{"col":"Name"}""", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// An annotation of the model under a name of a declaration's form, which no declaration API
    /// wrote: its owner has no contributor, and its value is no declaration.
    /// </summary>
    public sealed class NamedLikeADeclaration : IPlanModel
    {
        public const string Annotation = "CodoMetis:Elsewhere:Setting";

        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.SetAnnotation(Annotation, "a setting of another package");
        }
    }

    /// <summary>The control: names that are near the form and not of it, and the form itself where nothing reads it, on a property.</summary>
    public sealed class NamedOtherwise : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Property(x => x.Name).Metadata.SetAnnotation(NamedLikeADeclaration.Annotation, "a setting of another package");
            modelBuilder.Model.SetAnnotation("CodoMetis:Elsewhere", "two parts, as the stamp has");
            modelBuilder.Model.SetAnnotation("CodoMetis:Elsewhere:Setting:More", "four parts");
            modelBuilder.Model.SetAnnotation("CodoMetis:Elsewhere:", "no third part");
            modelBuilder.Model.SetAnnotation("Other:Elsewhere:Setting", "another prefix");
        }
    }
}

/// <summary>
/// A declaration of the model's own (#443) is landed (#445): one object, in no table, planned
/// and verified by the rules every object has, on every provider. And the two rules the model's
/// objects add, decided by the maintainer on 2026-12-21: two declarations that are one object to
/// the database, by a schema left unsaid, are one object declared twice; two that resolve to one
/// scope and name and are not one object, two overloads, are refused. Both in the context's own
/// model on either side of a diff, and read in a snapshot.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ModelDeclarationTests
{
    private const string Create = "CREATE FUNCTION audit.touch(integer) RETURNS text;";
    private const string Drop = "DROP FUNCTION audit.touch(integer);";

    private const string Nowhere = "Host=127.0.0.1;Port=1;Database=nowhere;Timeout=1";

    private static Planned<TModel> Context<TModel>(Provider provider, string? connection = null) where TModel : IPlanModel
        => SchemaOperationPlannerTests.Context<TModel>(provider, Model, connection);

    private static void Model(IServiceCollection services) => services.AddSchemaContributor<TestModelObjectContributor>().AddSchemaContributor<LooseGuardContributor>();

    /// <summary>A context wired through the provider's SchemaKit package, whose dialect knows the provider's default schema.</summary>
    private static Planned<TModel> Packaged<TModel>(Provider provider) where TModel : IPlanModel
    {
        var builder = new DbContextOptionsBuilder<Planned<TModel>>();
        builder.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning));
        _ = provider switch
        {
            Provider.Npgsql    => builder.UseNpgsql("Host=localhost;Database=schemakit_tests", o => PostgreSQL.SchemaKitNpgsqlDbContextOptionsBuilderExtensions.UseSchemaKit(o)),
            Provider.SqlServer => builder.UseSqlServer("Server=localhost;Database=schemakit_tests;TrustServerCertificate=true", o => SqlServer.SchemaKitSqlServerDbContextOptionsBuilderExtensions.UseSchemaKit(o)),
            _                  => throw new ArgumentOutOfRangeException(nameof(provider)),
        };
        ServicesExtension.Add(builder, "model", Model);
        return new Planned<TModel>(builder.Options);
    }

    private static IRelationalModel Own(DbContext context) => SchemaOperationPlannerTests.Model(context);

    private static IMigrationsModelDiffer Differ(DbContext context) => context.GetService<IMigrationsModelDiffer>();

    /// <summary>The snapshot <c>migrations add</c> scaffolds for the context's model, compiled, as a later diff reads it.</summary>
    private static IRelationalModel Scaffolded(DbContext context) => Initialized(context, Snapshots.Of(context).Model);

    /// <summary>The snapshot the code generator writes for a model no migration can be made of: what a merge can leave.</summary>
    private static IRelationalModel Written(DbContext context) => Initialized(context, Snapshots.Written(context).Model);

    private static IRelationalModel Initialized(DbContext context, IModel snapshot)
        => context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();

    /// <summary>The statements of a diff, without the delimiters each provider writes; an operation of EF Core's as its type.</summary>
    private static List<string> Statements(IEnumerable<MigrationOperation> operations)
        => [.. SchemaOperationPlannerTests.Describe(operations).Select(s => s.Replace("\"", "").Replace("[", "").Replace("]", ""))];

    private static List<string> Sql(IEnumerable<MigrationOperation> operations) => [.. Statements(operations.OfType<SqlOperation>())];

    // ---- landed ------------------------------------------------------------------------------------

    /// <summary>
    /// A declaration of the model is created, changed and dropped, and against the snapshot
    /// <c>migrations add</c> scaffolded for it the model is no migration, Up and Down. Created
    /// after the tables, as its placement says, and on the same terms beside a declaration of an
    /// entity type. Its schema, which no table is in, is ensured ahead of the table (#115).
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_declaration_of_the_model_is_created_changed_and_dropped_and_is_no_migration_against_its_own_snapshot(Provider provider)
    {
        using var bare = Context<ModelDeclarationModels.Bare>(provider);
        using var touched = Context<ModelDeclarationModels.OnTheModelAlone>(provider);
        using var beside = Context<ModelDeclarationModels.BesideAnEntityTypes>(provider);
        using var renamed = Context<ModelDeclarationModels.Renamed>(provider);
        using var rebuilt = Context<ModelDeclarationModels.ReturnsAnInteger>(provider);

        CollectionAssert.AreEqual(new[] { nameof(EnsureSchemaOperation), nameof(CreateTableOperation), Create }, Statements(Differ(touched).GetDifferences(null, Own(touched))));
        CollectionAssert.AreEqual(new[] { Drop, nameof(DropTableOperation) }, Statements(Differ(touched).GetDifferences(Own(touched), null)));
        CollectionAssert.AreEqual(new[] { nameof(EnsureSchemaOperation), Create }, Statements(Differ(touched).GetDifferences(Own(bare), Own(touched))));
        CollectionAssert.AreEqual(new[] { Drop }, Statements(Differ(touched).GetDifferences(Own(touched), Own(bare))));
        CollectionAssert.AreEqual(
            new[] { nameof(EnsureSchemaOperation), nameof(CreateTableOperation), Create, "CREATE TRIGGER tr_name ON Thing (Name);" },
            Statements(Differ(beside).GetDifferences(null, Own(beside))));

        foreach (var context in new DbContext[] { touched, beside })
        {
            var snapshot = Scaffolded(context);
            Assert.AreEqual(0, Differ(context).GetDifferences(snapshot, Own(context)).Count, "Up");
            Assert.AreEqual(0, Differ(context).GetDifferences(Own(context), snapshot).Count, "Down");
            Assert.IsFalse(Differ(context).HasDifferences(snapshot, Own(context)));
        }

        var scaffolded = Scaffolded(touched);
        CollectionAssert.AreEqual(new[] { "ALTER ROUTINE audit.touch RENAME TO touched;" }, Statements(Differ(renamed).GetDifferences(scaffolded, Own(renamed))));
        CollectionAssert.AreEqual(new[] { "ALTER ROUTINE audit.touched RENAME TO touch;" }, Statements(Differ(renamed).GetDifferences(Own(renamed), scaffolded)));
        CollectionAssert.AreEqual(new[] { Drop, "CREATE FUNCTION audit.touch(integer) RETURNS integer;" }, Statements(Differ(rebuilt).GetDifferences(scaffolded, Own(rebuilt))));
        CollectionAssert.AreEqual(new[] { Drop, Create }, Statements(Differ(rebuilt).GetDifferences(Own(rebuilt), scaffolded)));
    }

    /// <summary>
    /// A declaration of the model is one object, where an object of a schema hung on the root of
    /// a TPC hierarchy is one in each of its tables (#118): it is in no table.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void With_TPC_a_declaration_of_the_model_is_one_object_where_one_on_the_root_is_one_in_each_table(Provider provider)
    {
        using var model = Context<ModelDeclarationModels.BesideTpc>(provider);
        using var root = Context<ModelDeclarationModels.OnTheRootOfTpc>(provider);

        CollectionAssert.AreEqual(new[] { Create }, Sql(Differ(model).GetDifferences(null, Own(model))));
        CollectionAssert.AreEqual(new[] { Drop }, Sql(Differ(model).GetDifferences(Own(model), null)));
        Assert.AreEqual(0, Differ(model).GetDifferences(Scaffolded(model), Own(model)).Count);

        Assert.AreEqual(3, Sql(Differ(root).GetDifferences(null, Own(root))).Count(statement => statement.StartsWith("CREATE INDEX touch_", StringComparison.Ordinal)));
    }

    // ---- one object declared twice --------------------------------------------------------------------

    private static void IsRefused(Action diff, string expected, string because)
        => StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(diff, because).Message, expected, because);

    private static void IsAFinding(Action diff, string expected, string because)
        => StringAssert.Contains(Assert.ThrowsExactly<SchemaValidationException>(diff, because).Diagnostics.Single().Message, expected, because);

    /// <summary>Refused in the context's own model, wherever it stands in a diff, and by the verifier before a connection is opened.</summary>
    private static async Task RefusedOnEitherSide(DbContext context, DbContext bare, string expected)
    {
        var differ = Differ(context);
        IsAFinding(() => differ.GetDifferences(null, Own(context)), expected, "from nothing");
        IsAFinding(() => differ.GetDifferences(Own(context), null), expected, "to nothing");
        IsAFinding(() => differ.GetDifferences(Own(bare), Own(context)), expected, "as the target");
        IsAFinding(() => differ.GetDifferences(Own(context), Own(bare)), expected, "as the source");
        IsAFinding(() => differ.HasDifferences(Own(context), Own(bare)), expected, "asked whether it differs");

        StringAssert.Contains((await Assert.ThrowsExactlyAsync<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync())).Message, expected, "the verifier");
        Assert.AreEqual(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }

    /// <summary>
    /// A declaration that leaves its schema unsaid and one that names the schema it is then in
    /// are two keys to the store and one object to the database. They are refused as one object
    /// declared twice (#337), not as a name taken twice: the way out is to take one out. In the
    /// model's default schema on every provider, and in the dialect's where a provider's package
    /// says one.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true)]
    public async Task A_schema_left_unsaid_and_the_same_schema_named_are_one_object_declared_twice(Provider provider, bool packaged)
    {
        using var twice = (packaged, provider) switch
        {
            (false, _)                => (DbContext)Context<ModelDeclarationModels.TwiceBySchema>(provider, NoServer(provider)),
            (true, Provider.Npgsql)   => Packaged<ModelDeclarationModels.TwiceInPublic>(provider),
            _                         => Packaged<ModelDeclarationModels.TwiceInDbo>(provider),
        };
        using var bare = packaged ? (DbContext)Packaged<ModelDeclarationModels.Bare>(provider) : Context<ModelDeclarationModels.BareInTheDefaultSchema>(provider);
        var schema = (packaged, provider) switch { (false, _) => "app", (true, Provider.Npgsql) => "public", _ => "dbo" };

        await RefusedOnEitherSide(twice, bare, $"The model declares the object '{schema}.touch' twice, as Test.Model function");
        StringAssert.Contains(
            Assert.ThrowsExactly<SchemaValidationException>(() => Differ(twice).GetDifferences(null, Own(twice))).Message,
            "as when one leaves its schema unsaid and the other names the schema it is then in");
    }

    private static string? NoServer(Provider provider) => provider == Provider.Npgsql ? Nowhere : null;

    /// <summary>
    /// A snapshot that holds the pair is read, as the one object it describes: against the model
    /// that declares the function once it is no migration, either way, and without the function
    /// it is one drop, not two. Read as two objects, the one left over after the pairing was
    /// dropped while the model still declared it.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_that_holds_one_object_of_the_model_twice_is_read_as_that_object(Provider provider)
    {
        using var twice = Context<ModelDeclarationModels.TwiceBySchema>(provider);
        using var once = Context<ModelDeclarationModels.InTheDefaultSchema>(provider);
        using var bare = Context<ModelDeclarationModels.BareInTheDefaultSchema>(provider);
        var snapshot = Written(twice);
        Assert.AreEqual(2, snapshot.Model.GetDeclarations<TestModelObject>().Count, "The premise: the snapshot holds two declarations.");

        Assert.AreEqual(0, Differ(once).GetDifferences(snapshot, Own(once)).Count, "Up");
        Assert.AreEqual(0, Differ(once).GetDifferences(Own(once), snapshot).Count, "Down");
        Assert.IsFalse(Differ(once).HasDifferences(snapshot, Own(once)));

        CollectionAssert.AreEqual(new[] { "DROP FUNCTION app.touch(integer);" }, Statements(Differ(bare).GetDifferences(snapshot, Own(bare))));
        CollectionAssert.AreEqual(new[] { "CREATE FUNCTION app.touch(integer) RETURNS text;" }, Statements(Differ(bare).GetDifferences(Own(bare), snapshot)));
    }

    // ---- two objects under one name ------------------------------------------------------------------------

    /// <summary>
    /// Two overloads of one function resolve to one scope and one name, and the planner and a
    /// dependency tell objects apart by those two alone: refused at the diff, in the context's own
    /// model on either side, and by the verifier.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task Two_overloads_of_a_function_are_refused_in_the_contexts_own_model(Provider provider)
    {
        using var overloads = Context<ModelDeclarationModels.Overloads>(provider, NoServer(provider));
        using var bare = Context<ModelDeclarationModels.Bare>(provider);

        await RefusedOnEitherSide(overloads, bare, "The model declares two objects of 'Test.Model' under the one name 'audit.touch'");
    }

    /// <summary>
    /// A snapshot that holds two overloads is read: each is dropped by its own statement, and the
    /// one the model still declares pairs with it and stays.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_that_holds_two_overloads_is_read(Provider provider)
    {
        using var overloads = Context<ModelDeclarationModels.Overloads>(provider);
        using var touched = Context<ModelDeclarationModels.OnTheModelAlone>(provider);
        using var bare = Context<ModelDeclarationModels.Bare>(provider);
        var snapshot = Written(overloads);

        CollectionAssert.AreEquivalent(new[] { Drop, "DROP FUNCTION audit.touch(text);" }, Statements(Differ(bare).GetDifferences(snapshot, Own(bare))));
        CollectionAssert.AreEqual(new[] { "DROP FUNCTION audit.touch(text);" }, Statements(Differ(touched).GetDifferences(snapshot, Own(touched))));
        CollectionAssert.AreEqual(new[] { "CREATE FUNCTION audit.touch(text) RETURNS text;" }, Statements(Differ(touched).GetDifferences(Own(touched), snapshot)));
    }

    // ---- two spellings the dialect does not keep apart ----------------------------------------------------

    /// <summary>
    /// Two schemas that differ in case alone are two scopes to the kernel and may be one to the
    /// database: the kernel's own dialect does not decide such a pair, so it is <c>SK1002</c>
    /// once an object of the model claims its name there, in the context's own model on either
    /// side. PostgreSQL's dialect decides it, and with it the two are two functions.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Two_schemas_that_differ_in_case_alone_are_SK1002_on_a_dialect_that_does_not_decide(Provider provider)
    {
        using var cases = Context<ModelDeclarationModels.SchemaInTwoCases>(provider);
        using var bare = Context<ModelDeclarationModels.Bare>(provider);
        var differ = Differ(cases);

        foreach (var (diff, because) in new (Action, string)[]
                 {
                     (() => differ.GetDifferences(null, Own(cases)), "from nothing"),
                     (() => differ.GetDifferences(Own(cases), Own(bare)), "as the source"),
                 })
        {
            var refused = Assert.ThrowsExactly<SchemaValidationException>(diff, because);
            var possible = (SchemaDiagnostic.PossibleNameCollision)refused.Diagnostics.Single();
            Assert.AreEqual("SK1002", possible.Id, because);
            StringAssert.Contains(possible.First + possible.Second, "of the model", because);
        }

        // A snapshot that holds them is read: two objects, two drops.
        Assert.AreEqual(2, Statements(Differ(bare).GetDifferences(Written(cases), Own(bare))).Count);

        // The control: PostgreSQL's dialect compares names by code point, and creates both.
        if (provider != Provider.Npgsql) return;
        using var decided = Packaged<ModelDeclarationModels.SchemaInTwoCases>(provider);
        Assert.AreEqual(2, Sql(Differ(decided).GetDifferences(null, Own(decided))).Count(statement => statement.StartsWith("CREATE FUNCTION", StringComparison.Ordinal)));
    }

    // ---- what only a hand edit puts on the model ---------------------------------------------------------

    /// <summary>
    /// A column by a property path is resolved in an entity type's table, and a declaration of the
    /// model is on none. <c>Declare</c> refuses one where it is written; a value edited by hand
    /// is refused at the diff before anything resolves it, on either side and in a snapshot.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_stored_value_of_the_model_that_names_a_column_is_refused_at_the_diff(Provider provider)
    {
        using var edited = Context<ModelDeclarationModels.AColumnByHand>(provider);
        using var bare = Context<ModelDeclarationModels.Bare>(provider);
        const string expected = "whose SQL names a column by the property path 'Name'";
        var snapshot = Written(edited);

        IsRefused(() => Differ(edited).GetDifferences(null, Own(edited)), expected, "as the target");
        IsRefused(() => Differ(edited).GetDifferences(Own(edited), null), expected, "as the source");
        IsRefused(() => Differ(bare).GetDifferences(snapshot, Own(bare)), expected, "a snapshot as the source");
        IsRefused(() => Differ(bare).GetDifferences(Own(bare), snapshot), expected, "a snapshot as the target");
        Assert.AreEqual(0, edited.GetService<IEnumerable<ISchemaContributor>>().OfType<TestModelObjectContributor>().Single().Resolved, "Nothing resolved it.");
    }

    /// <summary>
    /// The name is reserved on the model, as it is on an entity type (decided 2026-12-21, #443):
    /// an annotation of the model named <c>CodoMetis:{X}:{Y}</c> is a declaration, whoever wrote
    /// it and whatever it holds. One whose owner has no contributor is refused as a declaration
    /// on an entity type is, on either side of a diff.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_annotation_of_the_model_named_like_a_declaration_is_one_whoever_wrote_it(Provider provider)
    {
        using var context = Context<ModelDeclarationModels.NamedLikeADeclaration>(provider);
        using var otherwise = Context<ModelDeclarationModels.NamedOtherwise>(provider);
        var differ = Differ(context);
        const string expected = "The model carries a declaration of 'Elsewhere', and no contributor with that owner is registered";

        IsRefused(() => differ.GetDifferences(null, Own(context)), expected, "from nothing");
        IsRefused(() => differ.GetDifferences(Own(context), null), expected, "to nothing");
        IsRefused(() => differ.GetDifferences(Own(otherwise), Own(context)), expected, "as the target");
        IsRefused(() => differ.GetDifferences(Own(context), Own(otherwise)), expected, "as the source");
        IsRefused(() => differ.HasDifferences(Own(context), Own(context)), expected, "against itself");

        // And it is the name's form that decides: two parts, four, an empty third, another prefix,
        // and the form itself on a property, where nothing reads it, are no declaration.
        var control = Differ(otherwise);
        Assert.AreEqual(0, control.GetDifferences(null, Own(otherwise)).OfType<SqlOperation>().Count());
        Assert.IsFalse(control.HasDifferences(Own(otherwise), Own(otherwise)));
    }

    // ---- the verifier ---------------------------------------------------------------------------------------

    /// <summary>
    /// The verifier reports a declaration of the model as one row, with no entity type and no
    /// table. The sample contributor has no probe, so the row is unverifiable and no connection
    /// is opened.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task The_verifier_reports_a_declaration_of_the_model_with_no_entity_type(Provider provider)
    {
        using var context = Context<ModelDeclarationModels.BesideAnEntityTypes>(provider, NoServer(provider));

        var report = await context.Database.VerifySchemaKitAsync();

        Assert.AreEqual(2, report.Objects.Count, report.ToString());
        var function = report.Objects[0];
        Assert.AreEqual((null, "Test.Model", "function", "audit.touch", null), (function.EntityType, function.Owner, function.Kind, function.Name, function.Table));
        Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(function.Finding);
        StringAssert.StartsWith(function.ToString(), "Test.Model 'audit.touch' of the model: unverifiable");
        Assert.AreEqual("Thing", report.Objects[1].EntityType);
        Assert.AreEqual(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }
}
