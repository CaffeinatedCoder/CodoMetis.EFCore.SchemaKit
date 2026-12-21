using System.Data;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Verification;

/// <summary>An index on one column, of a contributor that can read the catalog for it.</summary>
public sealed record ProbedIndex(string Column) : ISchemaDeclaration<ProbedIndex>
{
    public static string OwnerId => "Test.Probed";

    public string Owner => OwnerId;

    public string Kind => "index";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer) => writer.String("column", Column);

    public static ProbedIndex Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.String("column")) { Name = header.Name, Epoch = header.Epoch };
}

/// <summary>
/// A contributor with a probe, written against the public contract alone, for SQLite: the one
/// database a unit run always has, and one that is not PostgreSQL.
/// </summary>
public sealed class ProbedIndexContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<ProbedIndex, TestGuardDescriptor>(dependencies), ICatalogProbe
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    /// <summary>What the next <see cref="ProbeAsync" /> answers in place of what it read, for the tests of what the kernel does with an answer.</summary>
    public Func<IReadOnlyList<ISchemaDescriptor>, IReadOnlyList<CatalogFinding>>? AnswerOverride { get; set; }

    /// <summary>The transaction each probe was handed.</summary>
    public List<System.Data.Common.DbTransaction?> Transactions { get; } = [];

    /// <summary>Whether each probe was told it may write.</summary>
    public List<bool> MayWrite { get; } = [];

    /// <summary>What the context hands out as the statements this contributor's create writes, for each object of the last probe.</summary>
    public List<string> Statements { get; } = [];

    protected override TestGuardDescriptor Resolve(ProbedIndex declaration, TableResolver resolver) => new(
        resolver.Table,
        resolver.Table.Qualify(resolver.Name(declaration.Name, "px", [resolver.Column(declaration.Column)])),
        [SampleColumns.Of(resolver, declaration.Column)],
        IsTrigger: false,
        new Operational<bool>(false));

    protected override void Create(TestGuardDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"CREATE INDEX {descriptor.Name.Name} ON {descriptor.Table} ({sql.List(descriptor.Columns)})");

    protected override void Drop(TestGuardDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP INDEX {descriptor.Name}");

    protected override SchemaChange Plan(TestGuardDescriptor from, TestGuardDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(TestGuardDescriptor descriptor, BaseChange change) => new Impact.Unaffected();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<ProbedIndex, TestGuardDescriptor> model) => [];
    // SQLite names an index within the database, so a copy in another table needs a name of its own.
    protected override IEnumerable<NameClaim> Claims(TestGuardDescriptor descriptor) => [SampleClaims.Relation(descriptor.Name.Schema, descriptor.Name.Name)];

    public async Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        Transactions.Add(context.Transaction);
        MayWrite.Add(context.MayWrite);
        Statements.Clear();
        foreach (var index in objects.Cast<TestGuardDescriptor>())
            Statements.AddRange(context.Statements(sql => Create(index, sql)));
        if (AnswerOverride is not null) return AnswerOverride(objects);

        List<CatalogFinding> findings = [];
        foreach (var index in objects.Cast<TestGuardDescriptor>())
        {
            await using var command = context.Connection.CreateCommand();
            command.Transaction = context.Transaction;
            command.CommandText =
                """
                SELECT group_concat(c.name, ',')
                FROM sqlite_master m, pragma_index_info(m.name) c
                WHERE m.type = 'index' AND m.name = @name AND m.tbl_name = @table
                """;
            Add(command, "@name", index.Name.Name.Name);
            Add(command, "@table", index.Table.Name.Name);

            var declared = string.Join(",", index.Columns.Select(column => column.Name));
            findings.Add(await command.ExecuteScalarAsync(cancellationToken) switch
            {
                string found when found == declared => new CatalogFinding.Present(),
                string found                        => new CatalogFinding.Different([new CatalogDifference("keys", declared, found)]),
                _                                   => new CatalogFinding.Missing(),
            });
        }

        return findings;

        static void Add(System.Data.Common.DbCommand command, string name, string value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }
}

/// <summary>The routines of <see cref="NeedyModels" />, with a probe that finds every one: what a database that holds them would answer.</summary>
public sealed class PresentRoutineContributor(SchemaContributorDependencies dependencies) : TestRoutineContributor(dependencies), ICatalogProbe
{
    public Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<CatalogFinding>>([.. objects.Select(_ => new CatalogFinding.Present())]);
}

/// <summary>The types of <see cref="NeedyModels" />, likewise.</summary>
public sealed class PresentTypeContributor(SchemaContributorDependencies dependencies) : TestTypeContributor(dependencies), ICatalogProbe
{
    public Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<CatalogFinding>>([.. objects.Select(_ => new CatalogFinding.Present())]);
}

public static class VerifiedModels
{
    /// <summary>A routine of the model of one name in each of the schemas of two tables, and one in the default schema.</summary>
    public sealed class OneNameInTwoSchemas : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Workshop>().ToTable("Workshop", "billing");
            modelBuilder.Entity<Shed>().ToTable("Shed", "stock");
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare([
                new TestRoutine([]) { Schema = "billing", Name = "saw" },
                new TestRoutine([]) { Schema = "stock", Name = "saw" },
                new TestRoutine([]) { Name = "saw" },
            ]);
        }
    }

    public sealed class Nothing : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    /// <summary>One index of the contributor with a probe, one of a contributor without.</summary>
    public sealed class Indexed : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Metadata.Declare([new ProbedIndex("Name") { Name = "px_thing_name" }]);
            modelBuilder.Entity<Gadget>().Metadata.Declare([new LooseGuard("Label") { Name = "lx_gadget_label" }]);
        }
    }

    /// <summary>
    /// Three indexes of the contributor with a probe on two types, and one of a contributor
    /// without a probe among them: the batch a probe is handed has an order that can be wrong.
    /// </summary>
    public sealed class ProbedThrice : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Metadata.Declare([new ProbedIndex("Name") { Name = "px_thing_name" }, new ProbedIndex("Id") { Name = "px_thing_id" }]);
            modelBuilder.Entity<Gadget>().Metadata.Declare([new LooseGuard("Label") { Name = "lx_gadget_label" }, new ProbedIndex("Label") { Name = "px_gadget_label" }]);
        }
    }

    public sealed class Probed : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Thing>().Metadata.Declare([new ProbedIndex("Name") { Name = "px_thing_name" }, new ProbedIndex("Id")]);
    }

    /// <summary>A declaration on the root of a TPC hierarchy, which has no table of its own: an object in each of three tables.</summary>
    public sealed class OnATpcRoot : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Vehicle>().UseTpcMappingStrategy().Property(v => v.Id).ValueGeneratedNever();
            modelBuilder.Entity<Vehicle>().Metadata.Declare([new ProbedIndex("Plate") { Name = "px_plate" }]);
            modelBuilder.Entity<Car>().ToTable("Cars");
            modelBuilder.Entity<Roadster>().ToTable("Roadsters");
            modelBuilder.Entity<Truck>().ToTable("Trucks");
        }
    }

    /// <summary>Two declarations under one name, each on a table of its own: <c>SK1001</c> to the planner.</summary>
    public sealed class TwiceNamed : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Metadata.Declare([new ProbedIndex("Name") { Name = "px_dup" }]);
            modelBuilder.Entity<Gadget>().Metadata.Declare([new ProbedIndex("Label") { Name = "px_dup" }]);
        }
    }

    /// <summary>Two declarations whose names differ in case alone, each on a table of its own: <c>SK1002</c> to the planner.</summary>
    public sealed class TwiceNamedButForTheCase : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Metadata.Declare([new ProbedIndex("Name") { Name = "px_dup" }]);
            modelBuilder.Entity<Gadget>().Metadata.Declare([new ProbedIndex("Label") { Name = "PX_DUP" }]);
        }
    }

    /// <summary>The two tables, with nothing declared.</summary>
    public sealed class TwoTables : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Entity<Gadget>();
        }
    }

    /// <summary>A model no migration can be made of: the object is declared on a derived type of a shared table.</summary>
    public sealed class Refused : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>();
            modelBuilder.Entity<Dog>().Metadata.Declare([new ProbedIndex("Trick") { Name = "px_trick" }]);
        }
    }
}

/// <summary>
/// The kernel's part of the verifier (#256): which objects it asks about, whom it asks, and what
/// it makes of the answer. The catalog is SQLite's, read by a sample probe; what PostgreSQL's
/// catalog says is the PostgreSQL package's tests'.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SchemaVerifierTests
{
    private sealed class Database : IDisposable
    {
        private readonly string _file = Path.Combine(Path.GetTempPath(), $"schemakit-verify-{Guid.NewGuid():N}.db");

        public string ConnectionString => $"Data Source={_file};Pooling=False";

        public Planned<TModel> Context<TModel>() where TModel : IPlanModel
            => SchemaOperationPlannerTests.Context<TModel>(Provider.Sqlite, Probed, ConnectionString);

        public void Execute(string sql)
        {
            using var context = Context<VerifiedModels.Nothing>();
            context.Database.ExecuteSqlRaw(sql);
        }

        public void Dispose() => File.Delete(_file);
    }

    private static void Probed(IServiceCollection services) => services.AddSchemaContributor<ProbedIndexContributor>();

    private static ProbedIndexContributor Probe(DbContext context)
        => context.GetService<IEnumerable<ISchemaContributor>>().OfType<ProbedIndexContributor>().Single();

    private static List<string> Lines(SchemaVerificationReport report) => [.. report.Objects.Select(o => o.ToString())];

    // ── What is asked about ──

    [TestMethod]
    public async Task What_EnsureCreated_built_is_present()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();

        var report = await context.Database.VerifySchemaKitAsync();

        CollectionAssert.AreEqual(
            new[]
            {
                "Test.Probed 'px_thing_name' on Thing of Thing: present",
                "Test.Probed 'px_Thing_Id' on Thing of Thing: present",
            },
            Lines(report));
        Assert.IsTrue(report.IsClean);
        Assert.AreEqual(0, report.NotPresent.Count());
    }

    /// <summary>
    /// The verifier's reason to exist: the tables are there, the migrations history would say
    /// the model was applied, and nothing SchemaKit declares was created.
    /// </summary>
    [TestMethod]
    public async Task A_database_built_without_the_declarations_reports_each_object_as_missing()
    {
        using var database = new Database();
        using (var bare = database.Context<VerifiedModels.Nothing>())
            bare.Database.EnsureCreated();

        using var context = database.Context<VerifiedModels.Probed>();
        var report = await context.Database.VerifySchemaKitAsync();

        CollectionAssert.AreEqual(
            new[]
            {
                "Test.Probed 'px_thing_name' on Thing of Thing: missing",
                "Test.Probed 'px_Thing_Id' on Thing of Thing: missing",
            },
            Lines(report));
        Assert.IsFalse(report.IsClean);
    }

    [TestMethod]
    public async Task An_object_changed_by_hand_is_different_with_the_facet_named()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();
        database.Execute("""DROP INDEX px_thing_name; CREATE INDEX px_thing_name ON "Thing" ("Id");""");

        var report = await context.Database.VerifySchemaKitAsync();

        var different = (CatalogFinding.Different)report.Objects[0].Finding;
        CollectionAssert.AreEqual(new[] { new CatalogDifference("keys", "Name", "Id") }, different.Facets.ToList());
        Assert.AreEqual("Test.Probed 'px_thing_name' on Thing of Thing: different: keys is Id, declared Name", report.Objects[0].ToString());
        Assert.IsInstanceOfType<CatalogFinding.Present>(report.Objects[1].Finding);
        Assert.IsFalse(report.IsClean);
        CollectionAssert.AreEqual(new[] { report.Objects[0] }, report.NotPresent.ToList());
    }

    /// <summary>A declaration is an object in each table it lands on, as it is to a migration: a copy that is missing is a row of its own.</summary>
    [TestMethod]
    public async Task A_declaration_on_a_TPC_type_is_an_object_in_each_table()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.OnATpcRoot>();
        context.Database.EnsureCreated();
        database.Execute("DROP INDEX px_plate_Roadsters");

        var report = await context.Database.VerifySchemaKitAsync();

        CollectionAssert.AreEqual(
            new[]
            {
                "Test.Probed 'px_plate_Cars' on Cars of Vehicle: present",
                "Test.Probed 'px_plate_Roadsters' on Roadsters of Vehicle: missing",
                "Test.Probed 'px_plate_Trucks' on Trucks of Vehicle: present",
            },
            Lines(report));
    }

    [TestMethod]
    public async Task What_a_row_says_of_its_object()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();

        var report = await context.Database.VerifySchemaKitAsync();

        Assert.AreEqual(new VerifiedObject("Thing", "Test.Probed", "index", "px_thing_name", "Thing", new CatalogFinding.Present()), report.Objects[0]);
    }

    // ── Whom it asks ──

    /// <summary>
    /// An object nobody read is no object that is there. The contributor without a probe is
    /// reported for each of its objects, and the report is not clean, beside one that was read
    /// and found.
    /// </summary>
    [TestMethod]
    public async Task A_contributor_without_a_probe_is_unverifiable_and_the_report_is_not_clean()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Indexed>();
        context.Database.EnsureCreated();

        var report = await context.Database.VerifySchemaKitAsync();

        // In the order of the model's entity types.
        Assert.AreEqual("Test.Loose 'lx_gadget_label' on Gadget of Gadget", report.Objects[0].ToString().Split(':')[0]);
        var unverifiable = (CatalogFinding.Unverifiable)report.Objects[0].Finding;
        StringAssert.Contains(unverifiable.Reason, nameof(LooseGuardContributor));
        StringAssert.Contains(unverifiable.Reason, "no catalog probe");
        Assert.IsInstanceOfType<CatalogFinding.Present>(report.Objects[1].Finding);
        Assert.IsFalse(report.IsClean);
    }

    /// <summary>With no probe to ask, no connection is opened: the server named here does not exist.</summary>
    [TestMethod]
    public async Task Without_a_probe_to_ask_the_database_is_not_reached()
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(Provider.Npgsql, connection: "Host=127.0.0.1;Port=1;Database=nowhere;Timeout=1");

        var report = await context.Database.VerifySchemaKitAsync();

        Assert.IsTrue(report.Objects.Count > 0);
        Assert.IsTrue(report.Objects.All(o => o.Finding is CatalogFinding.Unverifiable));
        Assert.IsFalse(report.IsClean);
    }

    [TestMethod]
    public async Task A_model_that_declares_nothing_is_an_empty_report_and_reaches_no_database()
    {
        using var context = SchemaOperationPlannerTests.Context<VerifiedModels.Nothing>(Provider.Npgsql, Probed, "Host=127.0.0.1;Port=1;Database=nowhere;Timeout=1");

        var report = await context.Database.VerifySchemaKitAsync();

        Assert.AreEqual(0, report.Objects.Count);
        Assert.IsTrue(report.IsClean);
    }

    [TestMethod]
    public async Task A_context_without_UseSchemaKit_is_refused()
    {
        using var context = new Planned<VerifiedModels.Nothing>(new DbContextOptionsBuilder<Planned<VerifiedModels.Nothing>>().UseProvider(Provider.Sqlite).Options);

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => context.Database.VerifySchemaKitAsync());

        StringAssert.Contains(error.Message, "no UseSchemaKit()");
    }

    /// <summary>The model is read as the planner reads it, so what no migration could be made of is refused with the planner's words.</summary>
    [TestMethod]
    public async Task A_model_no_migration_could_be_made_of_is_refused_as_the_planner_refuses_it()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Refused>();

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => context.Database.VerifySchemaKitAsync());

        StringAssert.Contains(error.Message, "Dog");
        StringAssert.Contains(error.Message, "Animal");
    }

    /// <summary>
    /// A name the model takes twice (<c>SK1001</c>) is the planner's refusal for the consumer's
    /// own model, and <c>EnsureCreated()</c> throws it. The verifier reads that model and has to
    /// throw the same: here the database holds one index of the name, which the first
    /// declaration would be found in, and the report would say so of a model nothing can build.
    /// </summary>
    [TestMethod]
    public async Task A_model_that_takes_a_name_twice_is_refused_as_the_planner_refuses_it()
    {
        using var database = new Database();
        using (var refused = database.Context<VerifiedModels.TwiceNamed>())
            StringAssert.Contains(Assert.ThrowsExactly<SchemaValidationException>(() => refused.Database.EnsureCreated()).Message, "SK1001");

        using (var bare = database.Context<VerifiedModels.TwoTables>())
            bare.Database.EnsureCreated();
        database.Execute("""CREATE INDEX px_dup ON "Thing" ("Name")""");

        using var context = database.Context<VerifiedModels.TwiceNamed>();
        var error = await Assert.ThrowsExactlyAsync<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync());

        Assert.AreEqual("SK1001", error.Diagnostics.Single().Id);
        StringAssert.Contains(error.Message, "px_dup");
    }

    /// <summary>
    /// Two names the database may take for one (<c>SK1002</c>, #396) are the planner's refusal
    /// for the consumer's own model too, so the verifier throws it, by the same rule: it reports
    /// on the objects a migration of that model leaves, and no migration can be made of this
    /// one. SQLite shows why the pair is no model to report on: it takes the two names for one,
    /// so the second index cannot exist beside the first, and a report would call the one found
    /// and the other missing in a database that is as right as it can be.
    /// </summary>
    [TestMethod]
    public async Task A_model_with_two_names_that_may_be_one_is_refused_as_the_planner_refuses_it()
    {
        using var database = new Database();
        using (var refused = database.Context<VerifiedModels.TwiceNamedButForTheCase>())
            StringAssert.Contains(Assert.ThrowsExactly<SchemaValidationException>(() => refused.Database.EnsureCreated()).Message, "SK1002");

        using (var bare = database.Context<VerifiedModels.TwoTables>())
            bare.Database.EnsureCreated();
        database.Execute("""CREATE INDEX px_dup ON "Thing" ("Name")""");

        // The premise: to this database the two names are one.
        var taken = Assert.ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>(() => database.Execute("""CREATE INDEX PX_DUP ON "Gadget" ("Label")"""));
        StringAssert.Contains(taken.Message, "already exists");

        using var context = database.Context<VerifiedModels.TwiceNamedButForTheCase>();
        var error = await Assert.ThrowsExactlyAsync<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync());

        var possible = (SchemaDiagnostic.PossibleNameCollision)error.Diagnostics.Single();
        Assert.AreEqual("SK1002", possible.Id);
        CollectionAssert.AreEquivalent(new[] { "px_dup", "PX_DUP" }, new[] { possible.FirstName, possible.SecondName });
    }

    /// <summary>The planner's other refusal for the consumer's own model: an object that needs one the model does not declare.</summary>
    [TestMethod]
    public async Task A_model_that_needs_what_it_does_not_declare_is_refused_as_the_planner_refuses_it()
    {
        using var context = SchemaOperationPlannerTests.Context<NeedyModels.NeedsWhatIsNotDeclared>(
            more: services => services.AddSchemaContributor<TestRoutineContributor>().AddSchemaContributor<TestTypeContributor>(),
            connection: "Host=127.0.0.1;Port=1;Database=nowhere;Timeout=1");

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => context.Database.VerifySchemaKitAsync());

        StringAssert.Contains(error.Message, "needs the object 'vise' of Test.Routine, and the model declares no such object");
    }

    private static void PresentNeedy(IServiceCollection services)
        => services.AddSchemaContributor<PresentRoutineContributor>().AddSchemaContributor<PresentTypeContributor>();

    // The planner's refusals while it orders the creates of the consumer's own model (#289): a
    // circle, and an object created before the tables that needs one created after them. Asked
    // of a database whose probe finds every object, the report was clean for a model no
    // migration can be made of.

    [TestMethod]
    public async Task A_model_whose_objects_need_each_other_in_a_circle_is_refused_as_the_planner_refuses_it()
    {
        var planner = PlannerRefuses<NeedyModels.ACircle>();
        StringAssert.Contains(planner, "need each other in a circle");

        Assert.AreEqual(planner, await VerifierRefuses<NeedyModels.ACircle>());
    }

    [TestMethod]
    public async Task A_model_whose_type_needs_a_routine_is_refused_as_the_planner_refuses_it()
    {
        var planner = PlannerRefuses<NeedyModels.ATypeThatNeedsARoutine>();
        StringAssert.Contains(planner,
            "Test.Type type {\"name\":\"plank\"} of the model is created before the tables and needs Test.Routine routine {\"name\":\"saw\"} of the model, which is created after them");

        Assert.AreEqual(planner, await VerifierRefuses<NeedyModels.ATypeThatNeedsARoutine>());
    }

    private static string PlannerRefuses<TModel>() where TModel : IPlanModel
    {
        using var context = SchemaOperationPlannerTests.Context<TModel>(Provider.Sqlite, PresentNeedy);
        return Assert.ThrowsExactly<InvalidOperationException>(
            () => context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(context))).Message;
    }

    private static async Task<string> VerifierRefuses<TModel>() where TModel : IPlanModel
    {
        using var database = new Database();
        using var context = SchemaOperationPlannerTests.Context<TModel>(Provider.Sqlite, PresentNeedy, database.ConnectionString);
        return (await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => context.Database.VerifySchemaKitAsync())).Message;
    }

    /// <summary>The control: models of the same objects that the planner orders are verified, and clean.</summary>
    [TestMethod]
    public async Task A_model_whose_objects_need_others_in_an_order_is_verified()
    {
        using var database = new Database();
        using var chain = SchemaOperationPlannerTests.Context<NeedyModels.AChainWrittenBackwards>(Provider.Sqlite, PresentNeedy, database.ConnectionString);
        using var phases = SchemaOperationPlannerTests.Context<NeedyModels.ARoutineThatNeedsAType>(Provider.Sqlite, PresentNeedy, database.ConnectionString);

        Assert.IsTrue((await chain.Database.VerifySchemaKitAsync()).IsClean);
        Assert.IsTrue((await phases.Database.VerifySchemaKitAsync()).IsClean);
    }

    /// <summary>
    /// A row names an object of a schema with its schema, as its descriptor's name has it: two
    /// objects of one name in two schemas are two lines. A record (#289): it held before, since a
    /// descriptor's name carries the schema for a kind the database names within a schema. The
    /// contributors have no probe, so no database is reached. The routines are declarations of the
    /// model (#445), and a row of one names no entity type.
    /// </summary>
    [TestMethod]
    public async Task Two_objects_of_one_name_in_two_schemas_are_two_lines()
    {
        using var context = SchemaOperationPlannerTests.Context<VerifiedModels.OneNameInTwoSchemas>(
            Provider.Npgsql,
            services => services.AddSchemaContributor<TestRoutineContributor>(),
            "Host=127.0.0.1;Port=1;Database=nowhere;Timeout=1");

        var report = await context.Database.VerifySchemaKitAsync();

        CollectionAssert.AreEquivalent(
            new[] { "Test.Routine 'billing.saw' of the model", "Test.Routine 'stock.saw' of the model", "Test.Routine 'saw' of the model" },
            report.Objects.Select(o => o.ToString().Split(':')[0]).ToList());
        CollectionAssert.AreEquivalent(new[] { "billing.saw", "stock.saw", "saw" }, report.Objects.Select(o => o.Name).ToList());
        Assert.IsTrue(report.Objects.All(o => o.Table is null));
        Assert.IsTrue(report.Objects.All(o => o.EntityType is null));
    }

    /// <summary>
    /// With a compiled model the context's own model is a runtime model, and the declarations
    /// are read from the design-time model EF Core builds from <c>OnModelCreating</c> beside it:
    /// the model a migration is made of.
    /// </summary>
    [TestMethod]
    public async Task Beside_a_runtime_model_the_design_time_model_is_read()
    {
        using var database = new Database();
        IModel runtime;
        using (var first = database.Context<VerifiedModels.Probed>())
        {
            first.Database.EnsureCreated();
            runtime = first.Model;
        }

        var builder = new DbContextOptionsBuilder<Planned<VerifiedModels.Probed>>().UseProvider(Provider.Sqlite, database.ConnectionString).UseModel(runtime);
        ServicesExtension.Add(builder, "probed", Probed);
        using var context = new Planned<VerifiedModels.Probed>(builder.UseSchemaKit().Options);
        Assert.AreSame(runtime, context.Model);

        var report = await context.Database.VerifySchemaKitAsync();

        Assert.AreEqual(2, report.Objects.Count);
        Assert.IsTrue(report.IsClean);
    }

    // ── The connection ──

    [TestMethod]
    public async Task The_connection_is_closed_again_and_one_that_was_open_stays_open()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();
        var connection = context.Database.GetDbConnection();

        await context.Database.VerifySchemaKitAsync();
        Assert.AreEqual(ConnectionState.Closed, connection.State);

        await context.Database.OpenConnectionAsync();
        await context.Database.VerifySchemaKitAsync();
        Assert.AreEqual(ConnectionState.Open, connection.State);
    }

    /// <summary>SQLite refuses a command without the connection's transaction, so a probe has to be handed it.</summary>
    [TestMethod]
    public async Task Inside_a_transaction_the_probe_reads_through_it()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();

        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlRawAsync("DROP INDEX px_thing_name");
        var report = await context.Database.VerifySchemaKitAsync();

        Assert.IsInstanceOfType<CatalogFinding.Missing>(report.Objects[0].Finding);
        Assert.AreSame(transaction.GetDbTransaction(), Probe(context).Transactions.Single());
    }

    /// <summary>
    /// A record of what the context tells a probe: the transaction EF Core holds, and null says
    /// no more than that EF Core holds none. Here one was begun on the connection itself. The
    /// probe is handed none, and what follows is the provider's: SQLite refuses a command
    /// without the connection's transaction, EF Core's own too, where Npgsql runs it inside
    /// that transaction. So a probe that begins a transaction, or has to leave the caller's
    /// usable, asks its provider whether the connection is in one.
    /// </summary>
    [TestMethod]
    public async Task A_transaction_EF_Core_holds_no_object_for_is_not_handed_to_the_probe()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();
        await context.Database.OpenConnectionAsync();
        await using var onTheConnection = await context.Database.GetDbConnection().BeginTransactionAsync();

        var refused = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => context.Database.VerifySchemaKitAsync());

        StringAssert.Contains(refused.Message, "pending local transaction");
        Assert.IsNull(Probe(context).Transactions.Single());
        Assert.IsNull(context.Database.CurrentTransaction);
    }

    [TestMethod]
    public async Task The_connection_is_closed_when_a_probe_throws()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();
        Probe(context).AnswerOverride = _ => throw new NotSupportedException("the probe");

        await Assert.ThrowsExactlyAsync<NotSupportedException>(() => context.Database.VerifySchemaKitAsync());

        Assert.AreEqual(ConnectionState.Closed, context.Database.GetDbConnection().State);
    }

    // ── What a probe is handed besides ──

    /// <summary>A probe may write what it rolls back, unless the caller says otherwise; then it is told so, and the answer is its own.</summary>
    [TestMethod]
    public async Task The_option_that_forbids_a_write_reaches_the_probe()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();

        await context.Database.VerifySchemaKitAsync();
        await context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions());
        await context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = true });

        CollectionAssert.AreEqual(new[] { true, true, false }, Probe(context).MayWrite);
    }

    /// <summary>
    /// A contributor can make no <c>SchemaSql</c> and read none. A probe that has the database
    /// describe a declared object gets the statements from the context: the ones the
    /// contributor's own create writes, as a migration holds them.
    /// </summary>
    [TestMethod]
    public async Task A_probe_gets_the_statements_its_contributors_create_writes()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();

        await context.Database.VerifySchemaKitAsync();

        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX "px_thing_name" ON "Thing" ("Name");""", """CREATE INDEX "px_Thing_Id" ON "Thing" ("Id");""" },
            Probe(context).Statements);
    }

    // ── What it makes of an answer ──

    /// <summary>One finding for each object: with fewer, an object would be reported with nothing, and with more or a null, with someone else's.</summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(3)]
    [DataRow(-1)]
    [DataRow(-2)]
    public async Task An_answer_that_is_not_one_finding_for_each_object_is_refused(int answers)
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Probed>();
        context.Database.EnsureCreated();
        Probe(context).AnswerOverride = objects => answers switch
        {
            -1 => null!,
            -2 => [new CatalogFinding.Present(), null!],
            _  => [.. Enumerable.Repeat<CatalogFinding>(new CatalogFinding.Present(), answers)],
        };

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => context.Database.VerifySchemaKitAsync());

        StringAssert.Contains(error.Message, nameof(ProbedIndexContributor));
        StringAssert.Contains(error.Message, "asked about 2 object(s)");
    }

    [TestMethod]
    public async Task A_probe_is_asked_once_about_its_own_objects_in_the_order_of_the_model()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.Indexed>();
        context.Database.EnsureCreated();
        List<string> asked = [];
        Probe(context).AnswerOverride = objects =>
        {
            asked.Add(string.Join(",", objects.Select(o => o.Name.Name.Name)));
            return [.. objects.Select(_ => new CatalogFinding.Unverifiable("asked"))];
        };

        var report = await context.Database.VerifySchemaKitAsync();

        CollectionAssert.AreEqual(new[] { "px_thing_name" }, asked);
        Assert.AreEqual("asked", ((CatalogFinding.Unverifiable)report.Objects[1].Finding).Reason);
    }

    [TestMethod]
    public async Task A_probe_is_asked_about_several_objects_in_the_order_of_the_model_and_each_gets_its_own_answer()
    {
        using var database = new Database();
        using var context = database.Context<VerifiedModels.ProbedThrice>();
        context.Database.EnsureCreated();
        List<IReadOnlyList<string>> asked = [];
        Probe(context).AnswerOverride = objects =>
        {
            asked.Add([.. objects.Select(o => o.Name.Name.Name)]);
            return [.. objects.Select(o => new CatalogFinding.Unverifiable($"answer for {o.Name.Name.Name}"))];
        };

        var report = await context.Database.VerifySchemaKitAsync();

        // The model's order is the report's: one row for each declared object, as declared.
        var probed = report.Objects.Where(row => row.Name.StartsWith("px_", StringComparison.Ordinal)).Select(row => row.Name).ToList();
        Assert.HasCount(3, probed);
        Assert.HasCount(1, asked, "one call for the contributor's objects");
        CollectionAssert.AreEqual(probed, asked[0].ToList(), "the batch is in the order of the model");

        // Each row has the answer the probe gave for its own object, not a neighbour's.
        foreach (var row in report.Objects.Where(row => row.Name.StartsWith("px_", StringComparison.Ordinal)))
            Assert.AreEqual($"answer for {row.Name}", ((CatalogFinding.Unverifiable)row.Finding).Reason, row.Name);
        Assert.AreNotEqual("answer for lx_gadget_label", ((CatalogFinding.Unverifiable)report.Objects.Single(row => row.Name == "lx_gadget_label").Finding).Reason);
    }

    // ── The findings ──

    [TestMethod]
    public void A_report_is_clean_only_when_every_object_is_present()
    {
        static SchemaVerificationReport Of(params CatalogFinding[] findings)
            => new([.. findings.Select(finding => new VerifiedObject("T", "O", "k", "n", "t", finding))]);

        Assert.IsTrue(Of(new CatalogFinding.Present(), new CatalogFinding.Present()).IsClean);
        Assert.IsFalse(Of(new CatalogFinding.Present(), new CatalogFinding.Missing()).IsClean);
        Assert.IsFalse(Of(new CatalogFinding.Present(), new CatalogFinding.Unverifiable("why")).IsClean);
        Assert.IsFalse(Of(new CatalogFinding.Different([new CatalogDifference("f", "a", "b")])).IsClean);
    }

    [TestMethod]
    public void A_difference_names_a_facet_and_an_unverifiable_finding_its_reason()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new CatalogFinding.Different([]));
        Assert.ThrowsExactly<ArgumentException>(() => new CatalogFinding.Unverifiable(" "));
        Assert.AreEqual(new CatalogFinding.Different([new CatalogDifference("f", "a", "b")]), new CatalogFinding.Different([new CatalogDifference("f", "a", "b")]));
    }
}
