using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Update.Internal;
using Microsoft.EntityFrameworkCore.Update;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>What a table is made of, that needs a sequence of EF Core's: created before the tables, in a schema.</summary>
public sealed record TestCode(string Sequence) : ISchemaDeclaration<TestCode>, IModelSchemaObject
{
    public static string OwnerId => "Test.Code";

    public string Owner => OwnerId;

    public string Kind => "code";

    public string? Schema { get; init; }

    public string? Name { get; init; }

    public ValueList<string>? Signature => null;

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer) => writer.String("sequence", Sequence);

    public static TestCode Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.String("sequence")) { Schema = header.Schema, Name = header.Name, Epoch = header.Epoch };
}

public sealed record TestCodeDescriptor(QualifiedName Name, BaseObject Sequence) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    public ValueList<Dependency> Dependencies => [new Dependency.OnBaseObject(Sequence)];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

public sealed class TestCodeContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<TestCode, TestCodeDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.BeforeTables;

    protected override TestCodeDescriptor Resolve(TestCode declaration, SchemaResolver resolver) => new(
        SampleNames.Of(declaration.Schema, declaration.Name!, resolver),
        new BaseObject(BaseObjectKinds.Sequence, new SchemaScope.Schema(null), resolver.Dialect.Identifier(declaration.Sequence)));

    protected override void Create(TestCodeDescriptor descriptor, SchemaSql sql) => sql.Statement($"CREATE CODE {descriptor.Name}");

    protected override void Drop(TestCodeDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP CODE {descriptor.Name}");

    protected override SchemaChange Plan(TestCodeDescriptor from, TestCodeDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(TestCodeDescriptor descriptor, BaseChange change) => new Impact.Unaffected();

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestCode, TestCodeDescriptor> model) => [];

    protected override IEnumerable<NameClaim> Claims(TestCodeDescriptor descriptor) => [];
}

public static class OrderedModels
{
    private static void Routine(ModelBuilder modelBuilder, string? schema, string name = "saw") => modelBuilder.Model.Declare([new TestRoutine([]) { Schema = schema, Name = name }]);

    private static void Domain(ModelBuilder modelBuilder, string name) => modelBuilder.Model.Declare([new TestDomain("integer") { Name = name }]);

    public sealed class Bare : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    // ---- what tables are made of ----

    /// <summary>One table, and nothing of the second or of the two sequences of <see cref="Everything" />.</summary>
    public sealed class Little : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("moved");
            modelBuilder.Entity<Shed>().Ignore(shed => shed.Lock);
            modelBuilder.Entity<Thing>();
        }
    }

    /// <summary>
    /// From <see cref="Little" />: a new schema, a moved and a new sequence, a change of the
    /// database, an added and an altered column and a new table, and a domain and a code.
    /// </summary>
    public sealed class Everything : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.UseCollation("other");
            modelBuilder.HasSequence<int>("moved", "yard");
            modelBuilder.HasSequence<int>("numbers");
            modelBuilder.Entity<Shed>();
            modelBuilder.Entity<Thing>().Property(thing => thing.Name).HasMaxLength(50);
            modelBuilder.Entity<Animal>().ToTable("Animals", "yard");
            Domain(modelBuilder, "dom");
            modelBuilder.Model.Declare([new TestCode("numbers") { Schema = "yard", Name = "code" }]);
        }
    }

    public sealed class Domained : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            Domain(modelBuilder, "dom");
        }
    }

    /// <summary>The domain under another name, and a new table that can name it by that.</summary>
    public sealed class DomainRenamedBesideANewTable : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Entity<Shed>();
            Domain(modelBuilder, "dom2");
        }
    }

    public sealed class Coded : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.HasSequence<int>("numbers");
            modelBuilder.Model.Declare([new TestCode("numbers") { Name = "code" }]);
        }
    }

    /// <summary>And a type that needs the code.</summary>
    public sealed class CodedAndATypeOfIt : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Coded.Build(modelBuilder);
            modelBuilder.Model.Declare([new TestType(["Test.Code:code"]) { Name = "plank" }]);
        }
    }

    /// <summary>The sequence without the code.</summary>
    public sealed class NumbersAlone : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.HasSequence<int>("numbers");
        }
    }

    // ---- the schema of a declared object ----

    public sealed class RoutineInGuards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            Routine(modelBuilder, "guards");
        }
    }

    public sealed class TwoRoutinesInGuards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            Routine(modelBuilder, "guards");
            Routine(modelBuilder, "guards", "axe");
        }
    }

    public sealed class RoutineWithoutASchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            Routine(modelBuilder, null);
        }
    }

    /// <summary>The routine in the model's default schema, which nothing of EF Core's is in: its table names another.</summary>
    public sealed class RoutineInTheModelsDefaultSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("guards");
            modelBuilder.Entity<Thing>().ToTable("Thing", "yard");
            Routine(modelBuilder, null);
        }
    }

    public sealed class ThingInYard : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>().ToTable("Thing", "yard");
    }

    public sealed class TableInGuards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>().ToTable("Thing", "guards");
    }

    /// <summary>EF Core ensures the schema for its table, and the routine is in it.</summary>
    public sealed class TableAndRoutineInGuards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().ToTable("Thing", "guards");
            Routine(modelBuilder, "guards");
        }
    }

    public sealed class SequenceInGuards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.HasSequence<int>("numbers", "guards");
        }
    }

    public sealed class SequenceAndRoutineInGuards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.HasSequence<int>("numbers", "guards");
            Routine(modelBuilder, "guards");
        }
    }

    /// <summary>A report that needs the schema the routine alone is in.</summary>
    public sealed class ReportOnTheRoutinesSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            Routine(modelBuilder, "guards");
            modelBuilder.Model.Declare([new TestReport(["schema:guards"]) { Name = "report" }]);
        }
    }

    /// <summary>A table EF Core does not create in this migration, which another context's does.</summary>
    public sealed class ExcludedTableInGuards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>().ToTable("Thing", "guards", table => table.ExcludeFromMigrations());
    }

    public sealed class ExcludedTableAndRoutineInGuards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            ExcludedTableInGuards.Build(modelBuilder);
            Routine(modelBuilder, "guards");
        }
    }

    // ---- a contributor's own order ----

    /// <summary>Two indexes and a trigger of one contributor, and an index of another that comes before them.</summary>
    public sealed class ThreeGuardsAndALooseOne : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>().Metadata.Declare(
        [
            new TestGuard.Unique([new GuardKey("Id")]) { Name = "ux_a" },
            new TestGuard.Unique([new GuardKey("Name")]) { Name = "ux_b" },
            new TestGuard.Trigger("Id") { Name = "tr_c" },
            new LooseGuard("Name") { Name = "lx_d" },
        ]);
    }
}

/// <summary>Another package's differ, which puts EF Core's <c>EnsureSchema</c> behind the tables.</summary>
#pragma warning disable EF1001
public sealed class SchemasLastDiffer(
    IRelationalTypeMappingSource typeMappingSource,
    IMigrationsAnnotationProvider migrationsAnnotationProvider,
    IRelationalAnnotationProvider relationalAnnotationProvider,
    IRowIdentityMapFactory rowIdentityMapFactory,
    CommandBatchPreparerDependencies commandBatchPreparerDependencies)
    : MigrationsModelDiffer(typeMappingSource, migrationsAnnotationProvider, relationalAnnotationProvider, rowIdentityMapFactory, commandBatchPreparerDependencies)
{
    public override IReadOnlyList<MigrationOperation> GetDifferences(IRelationalModel? source, IRelationalModel? target)
    {
        var operations = base.GetDifferences(source, target);
        return [.. operations.Where(operation => operation is not EnsureSchemaOperation), .. operations.OfType<EnsureSchemaOperation>()];
    }
}
#pragma warning restore EF1001

/// <summary>Another package's differ, which drops EF Core's sequences ahead of everything.</summary>
#pragma warning disable EF1001
public sealed class SequencesFirstDiffer(
    IRelationalTypeMappingSource typeMappingSource,
    IMigrationsAnnotationProvider migrationsAnnotationProvider,
    IRelationalAnnotationProvider relationalAnnotationProvider,
    IRowIdentityMapFactory rowIdentityMapFactory,
    CommandBatchPreparerDependencies commandBatchPreparerDependencies)
    : MigrationsModelDiffer(typeMappingSource, migrationsAnnotationProvider, relationalAnnotationProvider, rowIdentityMapFactory, commandBatchPreparerDependencies)
{
    public override IReadOnlyList<MigrationOperation> GetDifferences(IRelationalModel? source, IRelationalModel? target)
    {
        var operations = base.GetDifferences(source, target);
        return [.. operations.OfType<DropSequenceOperation>(), .. operations.Where(operation => operation is not DropSequenceOperation)];
    }
}
#pragma warning restore EF1001

/// <summary>
/// One migration as one list (#115): EF Core's operations as they were, SchemaKit's where they
/// belong among them, the schema of a declared object ensured, and a contributor's own order (#406).
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class OrderedPlanTests
{
    private static void More(IServiceCollection services)
        => services.AddSchemaContributor<TestRoutineContributor>().AddSchemaContributor<TestCodeContributor>().AddSchemaContributor<TestTypeContributor>().AddSchemaContributor<TestReportContributor>();

    internal static void MoreAndSchemasLast(IServiceCollection services)
    {
        More(services);
        services.AddScoped<IMigrationsModelDiffer, SchemasLastDiffer>();
    }

    internal static void MoreAndSequencesFirst(IServiceCollection services)
    {
        More(services);
        services.AddScoped<IMigrationsModelDiffer, SequencesFirstDiffer>();
    }

    private static Planned<TModel> Context<TModel>(Provider provider = Provider.Npgsql) where TModel : IPlanModel
        => SchemaOperationPlannerTests.Context<TModel>(provider, more: More);

    private static List<string> Shape(IEnumerable<MigrationOperation> operations) => [.. operations.Select(operation => operation switch
    {
        SqlOperation sql           => sql.Sql.Trim(' ', ';', '\n', '\r').Replace("[", "").Replace("]", "").Replace("\"", ""),
        EnsureSchemaOperation made => $"EnsureSchema {made.Name}",
        _                          => operation.GetType().Name,
    })];

    /// <summary>The migration, which has to be the same from the first model's snapshot, and with <paramref name="down" /> the one back to a snapshot, as EF Core asks for a migration's Down.</summary>
    private static List<string> Diff<TFrom, TTo>(Provider provider = Provider.Npgsql, bool down = false, Action<TestGuardContributor>? arrange = null)
        where TFrom : IPlanModel
        where TTo : IPlanModel
    {
        using var from = Context<TFrom>(provider);
        using var to = Context<TTo>(provider);
        var own = down ? (DbContext)from : to;
        arrange?.Invoke((TestGuardContributor)own.GetService<SchemaContributorRegistry>().Find("Test.Guard")!);
        var differ = own.GetService<IMigrationsModelDiffer>();

        if (down) return Shape(differ.GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Snapshot(to)));

        var shape = Shape(differ.GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));
        CollectionAssert.AreEqual(shape, Shape(differ.GetDifferences(SchemaOperationPlannerTests.Snapshot(from), SchemaOperationPlannerTests.Model(to))), "From the snapshot of the first model.");
        return shape;
    }

    // ---- one list ----------------------------------------------------------------------------------------

    /// <summary>
    /// The inner differ's operations are in the migration as the objects they were and in their
    /// order, whatever stands among them, up and down.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void EF_Cores_operations_are_the_same_objects_in_the_same_order(Provider provider)
    {
        using var little = Context<OrderedModels.Little>(provider);
        using var everything = Context<OrderedModels.Everything>(provider);
        var differ = (SchemaKitModelDiffer)everything.GetService<IMigrationsModelDiffer>();
        var planner = everything.GetService<ISchemaOperationPlanner>();
        var (from, to) = (SchemaOperationPlannerTests.Model(little), SchemaOperationPlannerTests.Model(everything));

        foreach (var (source, target) in new[] { (from, to), (to, from) })
        {
            var inner = differ.Inner.GetDifferences(source, target);
            Assert.IsTrue(inner.Count >= 5, string.Join(", ", Shape(inner)));

            var all = planner.Plan(source, target, inner).Operations;
            var kept = all.Where(operation => inner.Contains(operation, ReferenceEqualityComparer.Instance)).ToList();

            Assert.IsTrue(all.Count > inner.Count, "SchemaKit's are among them.");
            Assert.IsTrue(kept.SequenceEqual(inner, ReferenceEqualityComparer.Instance));
        }
    }

    /// <summary>A plan that adds nothing is the inner differ's own list: for a context that declares nothing, and for a model that changes nothing.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_plan_that_adds_nothing_is_the_inner_list_itself(Provider provider)
    {
        using var bare = Context<OrderedModels.Bare>(provider);
        using var routine = Context<OrderedModels.RoutineInGuards>(provider);

        foreach (var context in new DbContext[] { bare, routine })
        {
            var differ = (SchemaKitModelDiffer)context.GetService<IMigrationsModelDiffer>();
            var model = SchemaOperationPlannerTests.Model(context);
            var inner = differ.Inner.GetDifferences(model, model);

            Assert.AreSame(inner, context.GetService<ISchemaOperationPlanner>().Plan(model, model, inner).Operations);
            Assert.IsFalse(differ.HasDifferences(model, model));
            Assert.IsFalse(differ.HasDifferences(SchemaOperationPlannerTests.Snapshot(context), model));
        }

        var first = ((SchemaKitModelDiffer)bare.GetService<IMigrationsModelDiffer>()).Inner.GetDifferences(null, SchemaOperationPlannerTests.Model(bare));
        Assert.AreSame(first, bare.GetService<ISchemaOperationPlanner>().Plan(null, SchemaOperationPlannerTests.Model(bare), first).Operations);

        Assert.IsTrue(routine.GetService<IMigrationsModelDiffer>().HasDifferences(SchemaOperationPlannerTests.Model(bare), SchemaOperationPlannerTests.Model(routine)));
    }

    // ---- what tables are made of -------------------------------------------------------------------------

    /// <summary>
    /// The premise, of EF Core's own differ: whatever a type can need, a schema, a sequence, one
    /// that moves and what a change of the database brings, stands ahead of the first operation
    /// that can use the type. When EF Core sorts otherwise, the planner refuses such a migration.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void EF_Cores_differ_puts_what_a_type_can_need_ahead_of_what_uses_it(Provider provider)
    {
        using var little = Context<OrderedModels.Little>(provider);
        using var everything = Context<OrderedModels.Everything>(provider);
        var operations = ((SchemaKitModelDiffer)everything.GetService<IMigrationsModelDiffer>()).Inner
            .GetDifferences(SchemaOperationPlannerTests.Model(little), SchemaOperationPlannerTests.Model(everything)).ToList();

        Type[] needed = [typeof(EnsureSchemaOperation), typeof(RenameSequenceOperation), typeof(AlterDatabaseOperation), typeof(CreateSequenceOperation)];
        Type[] users = [typeof(AddColumnOperation), typeof(AlterColumnOperation), typeof(CreateTableOperation)];
        foreach (var type in needed.Concat(users)) Assert.IsTrue(operations.Any(type.IsInstanceOfType), $"No {type.Name}.");

        Assert.IsTrue(
            operations.FindLastIndex(operation => needed.Any(type => type.IsInstanceOfType(operation))) < operations.FindIndex(operation => users.Any(type => type.IsInstanceOfType(operation))),
            string.Join(", ", Shape(operations)));
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void What_tables_are_made_of_is_created_behind_what_it_needs_and_ahead_of_what_uses_it(Provider provider)
    {
        var shape = Diff<OrderedModels.Little, OrderedModels.Everything>(provider);

        var (domain, code) = (shape.IndexOf("CREATE DOMAIN dom AS integer"), shape.IndexOf("CREATE CODE yard.code"));
        Assert.IsTrue(domain >= 0 && code >= 0, string.Join(", ", shape));
        foreach (var needed in new[] { "EnsureSchema yard", nameof(RenameSequenceOperation), nameof(CreateSequenceOperation) })
            Assert.IsTrue(shape.IndexOf(needed) >= 0 && shape.IndexOf(needed) < Math.Min(domain, code), $"{needed}: {string.Join(", ", shape)}");

        // SQLite's differ alters no column for a length.
        string[] users = [nameof(AddColumnOperation), nameof(CreateTableOperation), .. provider == Provider.Sqlite ? Array.Empty<string>() : [nameof(AlterColumnOperation)]];
        foreach (var user in users)
            Assert.IsTrue(shape.IndexOf(user) > Math.Max(domain, code), $"{user}: {string.Join(", ", shape)}");
        Assert.AreEqual(1, shape.Count(operation => operation == "EnsureSchema yard"), "EF Core ensures it for its table.");
    }

    /// <summary>It is changed at the same place: a table created behind it can name it by its new name.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void What_tables_are_made_of_is_changed_ahead_of_the_tables(Provider provider)
        => CollectionAssert.AreEqual(
            new[] { "ALTER DOMAIN dom RENAME TO dom2", nameof(CreateTableOperation) },
            Diff<OrderedModels.Domained, OrderedModels.DomainRenamedBesideANewTable>(provider));

    /// <summary>A differ that writes the schema behind the tables leaves no place between: refused, and not created in a schema that is not there.</summary>
    [TestMethod]
    public void Where_what_it_can_need_stands_behind_what_uses_it_the_migration_is_refused()
    {
        using var everything = SchemaOperationPlannerTests.Context<OrderedModels.Everything>(more: MoreAndSchemasLast);
        using var routine = SchemaOperationPlannerTests.Context<OrderedModels.TableAndRoutineInGuards>(more: MoreAndSchemasLast);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(
            () => everything.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(everything)));
        StringAssert.Contains(refused.Message, "is created or changed before the tables, so ahead of the CreateTableOperation of this migration");
        StringAssert.Contains(refused.Message, "holds a EnsureSchemaOperation behind that operation");

        // The control: what is created after the tables is behind it anyway.
        var shape = Shape(routine.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(routine)));
        CollectionAssert.AreEqual(new[] { nameof(CreateTableOperation), "EnsureSchema guards", "CREATE ROUTINE guards.saw" }, shape);
    }

    /// <summary>
    /// What tables are made of is dropped last, and ahead of the sequence it needs where EF Core
    /// drops that: behind the tables and columns that used it. Up and down, or a migration that
    /// brings the two together could not be scaffolded, whose Down this is.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void One_that_needs_a_sequence_is_dropped_ahead_of_it(Provider provider)
    {
        foreach (var down in new[] { false, true })
            CollectionAssert.AreEqual(new[] { "DROP CODE code", nameof(DropSequenceOperation) }, Diff<OrderedModels.Coded, OrderedModels.Bare>(provider, down));

        var everything = Diff<OrderedModels.Everything, OrderedModels.Little>(provider);
        var (code, sequence) = (everything.IndexOf("DROP CODE yard.code"), everything.IndexOf(nameof(DropSequenceOperation)));
        Assert.AreEqual(sequence - 1, code, string.Join(", ", everything));
        foreach (var user in new[] { nameof(DropTableOperation), nameof(DropColumnOperation) })
            Assert.IsTrue(everything.IndexOf(user) >= 0 && everything.LastIndexOf(user) < code, $"{user}: {string.Join(", ", everything)}");
        Assert.IsTrue(everything.LastIndexOf(nameof(AlterColumnOperation)) < code, string.Join(", ", everything));

        // Nothing of EF Core's holds this one, and it goes last.
        Assert.AreEqual("DROP DOMAIN dom", everything[^1]);

        CollectionAssert.AreEqual(new[] { "DROP CODE code" }, Diff<OrderedModels.Coded, OrderedModels.NumbersAlone>(provider));
        CollectionAssert.AreEqual(new[] { nameof(CreateSequenceOperation), "CREATE CODE code" }, Diff<OrderedModels.Bare, OrderedModels.Coded>(provider));
    }

    /// <summary>
    /// A differ that drops the sequence ahead of the tables leaves no place for it: refused by
    /// name, and not dropped under a table that uses it. Where no table goes, there is a place.
    /// </summary>
    [TestMethod]
    public void Where_what_uses_it_goes_behind_its_sequence_the_migration_is_refused()
    {
        using var coded = SchemaOperationPlannerTests.Context<OrderedModels.Coded>(more: MoreAndSequencesFirst);
        using var bare = SchemaOperationPlannerTests.Context<OrderedModels.Bare>(more: MoreAndSequencesFirst);
        var differ = bare.GetService<IMigrationsModelDiffer>();

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(SchemaOperationPlannerTests.Model(coded), null));
        StringAssert.Contains(refused.Message, "needs what the DropSequenceOperation of this migration drops");
        StringAssert.Contains(refused.Message, "holds a DropTableOperation behind that operation");

        CollectionAssert.AreEqual(
            new[] { "DROP CODE code", nameof(DropSequenceOperation) },
            Shape(differ.GetDifferences(SchemaOperationPlannerTests.Model(coded), SchemaOperationPlannerTests.Model(bare))));
    }

    /// <summary>One that is made of it goes ahead of it, though nothing of its own is dropped by EF Core.</summary>
    [TestMethod]
    public void What_needs_one_that_goes_early_goes_ahead_of_it()
        => CollectionAssert.AreEqual(
            new[] { "DROP TYPE plank", "DROP CODE code", nameof(DropSequenceOperation) },
            Diff<OrderedModels.CodedAndATypeOfIt, OrderedModels.Bare>());

    // ---- the schema of a declared object -----------------------------------------------------------------

    /// <summary>
    /// A schema that holds a declared object from now on and held nothing is ensured by EF Core's
    /// own operation, once. Down it is not dropped, as EF Core drops none, and back up from there
    /// it is ensured again, since the model it comes from has nothing in it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_schema_of_a_declared_object_is_ensured_where_nothing_was_in_it(Provider provider)
    {
        CollectionAssert.AreEqual(new[] { "EnsureSchema guards", "CREATE ROUTINE guards.saw" }, Diff<OrderedModels.Bare, OrderedModels.RoutineInGuards>(provider));
        CollectionAssert.AreEqual(new[] { "DROP ROUTINE guards.saw" }, Diff<OrderedModels.RoutineInGuards, OrderedModels.Bare>(provider));
        CollectionAssert.AreEqual(new[] { "DROP ROUTINE guards.saw" }, Diff<OrderedModels.RoutineInGuards, OrderedModels.Bare>(provider, down: true));
        CollectionAssert.AreEqual(new[] { "EnsureSchema guards", "CREATE ROUTINE guards.saw" }, Diff<OrderedModels.Bare, OrderedModels.RoutineInGuards>(provider, down: true));

        var two = Diff<OrderedModels.Bare, OrderedModels.TwoRoutinesInGuards>(provider);
        Assert.AreEqual("EnsureSchema guards", two[0]);
        Assert.AreEqual(3, two.Count, string.Join(", ", two));

        // A table that is excluded from migrations does not say that anybody has made the schema.
        CollectionAssert.AreEqual(
            new[] { "EnsureSchema guards", "CREATE ROUTINE guards.saw" }, Diff<OrderedModels.ExcludedTableInGuards, OrderedModels.ExcludedTableAndRoutineInGuards>(provider));

        // The model's own default schema is a schema like any other to the database.
        CollectionAssert.AreEqual(
            new[] { "EnsureSchema guards", "CREATE ROUTINE guards.saw" }, Diff<OrderedModels.ThingInYard, OrderedModels.RoutineInTheModelsDefaultSchema>(provider));
    }

    /// <summary>
    /// None is written for the schema an object without one is in; none where a table, a sequence
    /// or another declared object was in it before; and none beside the one EF Core writes.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void No_schema_is_ensured_that_is_there(Provider provider)
    {
        CollectionAssert.AreEqual(new[] { "CREATE ROUTINE saw" }, Diff<OrderedModels.Bare, OrderedModels.RoutineWithoutASchema>(provider));
        CollectionAssert.AreEqual(new[] { "CREATE ROUTINE guards.saw" }, Diff<OrderedModels.TableInGuards, OrderedModels.TableAndRoutineInGuards>(provider));
        CollectionAssert.AreEqual(new[] { "CREATE ROUTINE guards.saw" }, Diff<OrderedModels.SequenceInGuards, OrderedModels.SequenceAndRoutineInGuards>(provider));
        CollectionAssert.AreEqual(new[] { "CREATE ROUTINE guards.axe" }, Diff<OrderedModels.RoutineInGuards, OrderedModels.TwoRoutinesInGuards>(provider));

        var beside = Diff<OrderedModels.Bare, OrderedModels.SequenceAndRoutineInGuards>(provider);
        CollectionAssert.AreEqual(new[] { "EnsureSchema guards", nameof(CreateSequenceOperation), "CREATE ROUTINE guards.saw" }, beside);
    }

    /// <summary>An object that needs a schema a declared object alone is in has it: the migration ensures it.</summary>
    [TestMethod]
    public void A_schema_a_declared_object_is_in_is_there_for_what_needs_it()
    {
        var shape = Diff<OrderedModels.Bare, OrderedModels.ReportOnTheRoutinesSchema>();
        CollectionAssert.AreEqual(new[] { "EnsureSchema guards", "CREATE ROUTINE guards.saw", "CREATE REPORT report" }, shape);
    }

    // ---- a contributor's own order -----------------------------------------------------------------------

    private static List<string> Names(IEnumerable<string> shape)
        => [.. shape.Select(statement => new[] { "ux_a", "ux_b", "tr_c", "lx_d" }.Single(name => statement.Contains(name)))];

    /// <summary>
    /// Lower is created earlier and dropped later, among the contributor's own objects: the other
    /// contributor's stays in its place, and without an answer the order is the model's.
    /// </summary>
    [TestMethod]
    public void A_contributor_orders_its_own_objects_and_no_others()
    {
        static void First(TestGuardContributor guard, string name, int order) => guard.OrderOverride = descriptor => descriptor.Name.Name.Name == name ? order : 0;

        var created = Names(Diff<OrderedModels.Bare, OrderedModels.ThreeGuardsAndALooseOne>());
        Assert.AreEqual("lx_d", created[0], "Its placement is ahead.");

        foreach (var name in new[] { "ux_a", "ux_b", "tr_c" })
        {
            foreach (var (order, at) in new[] { (-1, 1), (int.MinValue, 1), (1, 3), (int.MaxValue, 3) })
            {
                var ordered = Names(Diff<OrderedModels.Bare, OrderedModels.ThreeGuardsAndALooseOne>(arrange: guard => First(guard, name, order)));
                Assert.AreEqual(name, ordered[at], $"{name} at {order}: {string.Join(", ", ordered)}");
                Assert.AreEqual("lx_d", ordered[0]);
                CollectionAssert.AreEqual(created.Where(other => other != name).ToList(), ordered.Where(other => other != name).ToList(), "The rest is as it was.");

                var dropped = Names(Diff<OrderedModels.ThreeGuardsAndALooseOne, OrderedModels.Bare>(arrange: guard => First(guard, name, order)));
                CollectionAssert.AreEqual(ordered, dropped.AsEnumerable().Reverse().ToList(), $"{name} at {order}: the other way round.");
            }
        }
    }
}
