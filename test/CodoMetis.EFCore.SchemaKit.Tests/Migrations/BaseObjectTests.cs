using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>
/// An object of the model that needs others of EF Core's, each written <c>sequence:name</c>,
/// <c>sequence:schema.name</c> or <c>schema:name</c>; any other word is a kind nobody made known.
/// </summary>
public sealed record TestReport(ValueList<string> Needs) : ISchemaDeclaration<TestReport>, IModelSchemaObject
{
    public static string OwnerId => "Test.Report";

    public string Owner => OwnerId;

    public string Kind => "report";

    public string? Schema => null;

    public string? Name { get; init; }

    public ValueList<string>? Signature => null;

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer) => writer.Strings("needs", Needs);

    public static TestReport Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.Strings("needs")) { Name = header.Name, Epoch = header.Epoch };
}

public sealed record TestReportDescriptor(QualifiedName Name, ValueList<BaseObject> Needs) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    public ValueList<Dependency> Dependencies => [.. Needs.Select(Dependency (needed) => new Dependency.OnBaseObject(needed))];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

public sealed class TestReportContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<TestReport, TestReportDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    public Func<BaseChange, Impact>? ImpactOverride { get; set; }

    /// <summary>Every change <see cref="ImpactOf" /> was asked about, in order.</summary>
    public List<BaseChange> Asked { get; } = [];

    protected override TestReportDescriptor Resolve(TestReport declaration, SchemaResolver resolver) => new(
        new QualifiedName(null, resolver.Dialect.Identifier(declaration.Name!)),
        [.. declaration.Needs.Select(need =>
        {
            var (kind, name) = (need[..need.IndexOf(':')], need[(need.IndexOf(':') + 1)..]);
            return (kind, name.IndexOf('.')) switch
            {
                ("sequence", var dot and >= 0) => new BaseObject(BaseObjectKinds.Sequence, new SchemaScope.Schema(resolver.Dialect.Identifier(name[..dot])), resolver.Dialect.Identifier(name[(dot + 1)..])),

                // A schema the declaration does not say is left unsaid.
                ("sequence", _) => new BaseObject(BaseObjectKinds.Sequence, new SchemaScope.Schema(null), resolver.Dialect.Identifier(name)),
                ("schema", _)   => new BaseObject(BaseObjectKinds.Schema, new SchemaScope.Database(), resolver.Dialect.Identifier(name)),
                _               => new BaseObject(new BaseObjectKind(kind), new SchemaScope.Database(), resolver.Dialect.Identifier(name)),
            };
        })]);

    protected override void Create(TestReportDescriptor descriptor, SchemaSql sql) => sql.Statement($"CREATE REPORT {descriptor.Name}");

    protected override void Drop(TestReportDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP REPORT {descriptor.Name}");

    protected override SchemaChange Plan(TestReportDescriptor from, TestReportDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    /// <summary>As a view on a sequence is treated by a database that tracks what a view reads: a drop is refused, a move is followed.</summary>
    protected override Impact ImpactOf(TestReportDescriptor descriptor, BaseChange change)
    {
        Asked.Add(change);
        return ImpactOverride?.Invoke(change) ?? change switch
        {
            BaseChange.BaseObjectChanged { To: null }                                   => new Impact.RebuildAround(),
            BaseChange.BaseObjectChanged { To: { } to } moved when !to.Equals(moved.From) => new Impact.Follows(),
            _                                                                           => new Impact.Unaffected(),
        };
    }

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestReport, TestReportDescriptor> model) => [];

    protected override IEnumerable<NameClaim> Claims(TestReportDescriptor descriptor) => [];
}

public static class BaseObjectModels
{
    private static void Report(ModelBuilder modelBuilder, params string[] needs)
    {
        modelBuilder.Entity<Thing>();
        if (needs.Length > 0) modelBuilder.Model.Declare([new TestReport([.. needs]) { Name = "report" }]);
    }

    public sealed class Bare : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Report(modelBuilder);
    }

    /// <summary>The report needs the sequence, and there is a second one it does not need.</summary>
    public sealed class OnASequence : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "a");
            modelBuilder.HasSequence<int>("others", "a");
            Report(modelBuilder, "sequence:a.numbers");
        }
    }

    /// <summary>The sequence under its name and of another type: EF Core drops one and creates the other.</summary>
    public sealed class OfAnotherType : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<long>("numbers", "a");
            modelBuilder.HasSequence<int>("others", "a");
            Report(modelBuilder, "sequence:a.numbers");
        }
    }

    public sealed class Altered : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "a").IncrementsBy(5);
            modelBuilder.HasSequence<int>("others", "a");
            Report(modelBuilder, "sequence:a.numbers");
        }
    }

    public sealed class Restarted : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "a").StartsAt(5);
            modelBuilder.HasSequence<int>("others", "a");
            Report(modelBuilder, "sequence:a.numbers");
        }
    }

    /// <summary>In another schema, and altered with the move.</summary>
    public sealed class MovedAndAltered : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "b").IncrementsBy(5);
            modelBuilder.HasSequence<int>("others", "a");
            Report(modelBuilder, "sequence:b.numbers");
        }
    }

    /// <summary>The other sequence is dropped, which the report does not need.</summary>
    public sealed class WithoutTheOther : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "a");
            Report(modelBuilder, "sequence:a.numbers");
        }
    }

    /// <summary>The sequence and the report are both gone.</summary>
    public sealed class WithoutTheReport : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("others", "a");
            Report(modelBuilder);
        }
    }

    /// <summary>The report leaves the schema unsaid: the sequence is in the model's default schema.</summary>
    public sealed class InTheDefaultSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("a").HasSequence<int>("numbers");
            Report(modelBuilder, "sequence:numbers");
        }
    }

    public sealed class InTheDefaultSchemaOfAnotherType : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("a").HasSequence<long>("numbers");
            Report(modelBuilder, "sequence:numbers");
        }
    }

    /// <summary>Two schemas, one with the table in it and one with a sequence alone.</summary>
    public sealed class OnTwoSchemas : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Report(modelBuilder, "schema:depot", "schema:a");
            modelBuilder.Entity<Thing>().ToTable("Thing", "depot");
            modelBuilder.HasSequence<int>("numbers", "a");
        }
    }

    /// <summary>The schema has a view in it and nothing else: the model says it is there.</summary>
    public sealed class OnTheSchemaOfAView : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Report(modelBuilder, "schema:depot");
            modelBuilder.Entity<Shed>().ToView("Sheds", "depot");
        }
    }

    public sealed class OnAMissingSequence : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            // One of that name in another schema, and one of another name in that schema.
            modelBuilder.HasSequence<int>("numbers", "b");
            modelBuilder.HasSequence<int>("others", "a");
            Report(modelBuilder, "sequence:a.numbers");
        }
    }

    public sealed class OnAMissingSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Report(modelBuilder, "schema:depot");
    }

    /// <summary>A kind of another package, named like one the kernel knows.</summary>
    public sealed class OnAnUnknownKind : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Report(modelBuilder, "collation:nocase");
    }
}

/// <summary>
/// What a declared object needs of EF Core's own objects (#383): the operations on a sequence are
/// changes it is asked about, by the sequence and not by the name alone, and what nothing brings
/// is refused in the context's own model, wherever it stands in the diff.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class BaseObjectTests
{
    private const string Create = "CREATE REPORT report";
    private const string Drop = "DROP REPORT report";

    private static void Reports(IServiceCollection services) => services.AddSchemaContributor<TestReportContributor>();

    private static Planned<TModel> Context<TModel>(Provider provider) where TModel : IPlanModel
        => SchemaOperationPlannerTests.Context<TModel>(provider, more: Reports);

    private static List<string> Shape(IEnumerable<MigrationOperation> operations) => [.. SchemaOperationPlannerTests.Describe(operations)
        .Select(statement => statement.Trim(' ', ';', '\n', '\r').Replace("[", "").Replace("]", "").Replace("\"", ""))];

    /// <summary>
    /// The migration from one model to another, which is the same from the first model's snapshot,
    /// and what the contributor was asked. <paramref name="down" /> asks the other context for it,
    /// with the snapshot where the diff ends, as EF Core asks for a migration's Down.
    /// </summary>
    private static (List<string> Shape, List<string> Asked) Diff<TFrom, TTo>(Provider provider, Func<BaseChange, Impact>? impact = null, bool down = false)
        where TFrom : IPlanModel
        where TTo : IPlanModel
    {
        using var from = Context<TFrom>(provider);
        using var to = Context<TTo>(provider);

        (List<string>, List<string>) Asked(DbContext own, IRelationalModel source, IRelationalModel target)
        {
            var contributor = (TestReportContributor)own.GetService<SchemaContributorRegistry>().Find(TestReport.OwnerId)!;
            contributor.ImpactOverride = impact;
            contributor.Asked.Clear();
            var shape = Shape(own.GetService<IMigrationsModelDiffer>().GetDifferences(source, target));
            return (shape, [.. contributor.Asked.Cast<BaseChange.BaseObjectChanged>().Select(change => $"{change.From} -> {change.To?.ToString() ?? "nothing"}")]);
        }

        if (down) return Asked(from, SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Snapshot(to));

        var up = Asked(to, SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to));
        var (shape, asked) = Asked(to, SchemaOperationPlannerTests.Snapshot(from), SchemaOperationPlannerTests.Model(to));
        CollectionAssert.AreEqual(up.Item1, shape, "From the snapshot of the first model.");
        CollectionAssert.AreEqual(up.Item2, asked, "From the snapshot of the first model.");
        return up;
    }

    // ---- what an operation on a sequence is ------------------------------------------------------------

    /// <summary>
    /// A sequence whose type changes is dropped and created under one name. The object that needs
    /// it hears of the drop, though the name is there again, and is out of the way: taken for
    /// unchanged, it would hold on to a sequence that goes, or to none.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_sequence_that_is_dropped_and_created_under_its_name_is_a_dropped_one(Provider provider)
    {
        foreach (var down in new[] { false, true })
        {
            var (shape, asked) = Diff<BaseObjectModels.OnASequence, BaseObjectModels.OfAnotherType>(provider, down: down);

            CollectionAssert.AreEqual(new[] { "the sequence 'a.numbers' -> nothing" }, asked);
            CollectionAssert.AreEquivalent(new[] { Drop, nameof(DropSequenceOperation), nameof(CreateSequenceOperation), Create }, shape);
            Assert.AreEqual(Drop, shape[0]);
            Assert.AreEqual(Create, shape[^1]);
        }
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_sequence_altered_or_restarted_is_asked_about_and_stays_the_contributors_to_answer(Provider provider)
    {
        foreach (var down in new[] { false, true })
        {
            var (shape, asked) = Diff<BaseObjectModels.OnASequence, BaseObjectModels.Altered>(provider, down: down);
            CollectionAssert.AreEqual(new[] { "the sequence 'a.numbers' -> the sequence 'a.numbers'" }, asked);
            CollectionAssert.AreEqual(new[] { nameof(AlterSequenceOperation) }, shape);

            (shape, asked) = Diff<BaseObjectModels.OnASequence, BaseObjectModels.Restarted>(provider, down: down);
            CollectionAssert.AreEqual(new[] { "the sequence 'a.numbers' -> the sequence 'a.numbers'" }, asked);
            CollectionAssert.AreEqual(new[] { nameof(RestartSequenceOperation) }, shape);

            (shape, _) = Diff<BaseObjectModels.OnASequence, BaseObjectModels.Altered>(provider, _ => new Impact.RebuildAround(), down);
            CollectionAssert.AreEqual(new[] { Drop, nameof(AlterSequenceOperation), Create }, shape);
        }
    }

    /// <summary>
    /// EF Core moves the sequence first and alters it under its new schema: the object of the
    /// source, which names it in the old one, is asked about both under the name it has for it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_sequence_moved_and_altered_reaches_the_object_that_names_it_where_it_was(Provider provider)
    {
        var (shape, asked) = Diff<BaseObjectModels.OnASequence, BaseObjectModels.MovedAndAltered>(provider);

        CollectionAssert.AreEqual(
            new[] { "the sequence 'a.numbers' -> the sequence 'b.numbers'", "the sequence 'a.numbers' -> the sequence 'a.numbers'" }, asked);

        // The report says another sequence now, so its contributor is asked how it gets there: it rebuilds.
        CollectionAssert.AreEqual(
            new[] { Drop, nameof(EnsureSchemaOperation), nameof(RenameSequenceOperation), nameof(AlterSequenceOperation), Create }, shape);

        (_, asked) = Diff<BaseObjectModels.MovedAndAltered, BaseObjectModels.OnASequence>(provider);
        CollectionAssert.AreEqual(
            new[] { "the sequence 'b.numbers' -> the sequence 'a.numbers'", "the sequence 'b.numbers' -> the sequence 'b.numbers'" }, asked);
    }

    /// <summary>The controls: a sequence the object does not need, and one that goes with the object.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_is_not_asked_about_a_sequence_it_does_not_need(Provider provider)
    {
        var (shape, asked) = Diff<BaseObjectModels.OnASequence, BaseObjectModels.WithoutTheOther>(provider);
        Assert.AreEqual(0, asked.Count);
        CollectionAssert.AreEqual(new[] { nameof(DropSequenceOperation) }, shape);

        (shape, _) = Diff<BaseObjectModels.OnASequence, BaseObjectModels.WithoutTheReport>(provider);
        CollectionAssert.AreEqual(new[] { Drop, nameof(DropSequenceOperation) }, shape);

        (shape, _) = Diff<BaseObjectModels.WithoutTheReport, BaseObjectModels.OnASequence>(provider);
        CollectionAssert.AreEqual(new[] { nameof(CreateSequenceOperation), Create }, shape);
    }

    /// <summary>A schema the object leaves unsaid is the model's default one, which EF Core's operation names.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_sequence_whose_schema_is_left_unsaid_is_the_one_in_the_models_default_schema(Provider provider)
    {
        var (shape, asked) = Diff<BaseObjectModels.InTheDefaultSchema, BaseObjectModels.InTheDefaultSchemaOfAnotherType>(provider);

        CollectionAssert.AreEqual(new[] { "the sequence 'a.numbers' -> nothing" }, asked);
        Assert.AreEqual(Drop, shape[0]);
        Assert.AreEqual(Create, shape[^1]);
    }

    // ---- where it comes from --------------------------------------------------------------------------

    /// <summary>A schema the model puts a table or a sequence in is there, and nothing is written for it.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_schema_something_of_the_model_is_in_comes_from_the_model(Provider provider)
    {
        var (shape, _) = Diff<BaseObjectModels.Bare, BaseObjectModels.OnTwoSchemas>(provider);
        Assert.AreEqual(Create, shape[^1]);
        Assert.AreEqual(1, shape.Count(statement => statement.Contains("REPORT")));

        (shape, _) = Diff<BaseObjectModels.Bare, BaseObjectModels.OnTheSchemaOfAView>(provider);
        CollectionAssert.AreEqual(new[] { Create }, shape);
    }

    /// <summary>EF Core's differ drops no schema; another package's may, and an object that needs the schema hears of it.</summary>
    [TestMethod]
    public void A_dropped_schema_is_a_change()
    {
        using var context = Context<BaseObjectModels.Bare>(Provider.Npgsql);

        var effect = context.GetService<ISchemaDialect>().EffectOf(new DropSchemaOperation { Name = "depot" });

        var change = (BaseChange.BaseObjectChanged)((OperationEffect.Changes)effect).List.Single();
        Assert.AreEqual("the schema 'depot'", change.From.ToString());
        Assert.IsNull(change.To);
        Assert.AreEqual(new BaseObject(BaseObjectKinds.Schema, new SchemaScope.Database(), change.From.Name), change.From);
    }

    /// <summary>
    /// What nothing brings is refused with the object and what it needs named: a sequence the model
    /// has in another schema or under another name alone, a schema nothing is in, and a kind the
    /// dialect does not know. In the context's own model, as the target of Up and the source of Down.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void What_nothing_brings_is_refused_in_the_contexts_own_model_on_either_side(Provider provider)
    {
        Refused<BaseObjectModels.OnAMissingSequence>("the sequence 'a.numbers'");
        Refused<BaseObjectModels.OnAMissingSchema>("the schema 'depot'");
        Refused<BaseObjectModels.OnAnUnknownKind>("the collation 'nocase'");

        void Refused<TModel>(string needed) where TModel : IPlanModel
        {
            using var own = Context<TModel>(provider);
            using var bare = Context<BaseObjectModels.Bare>(provider);
            var differ = own.GetService<IMigrationsModelDiffer>();
            var (model, snapshot) = (SchemaOperationPlannerTests.Model(own), SchemaOperationPlannerTests.Snapshot(bare));

            foreach (var refused in new[]
                     {
                         Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(snapshot, model)),
                         Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(model, snapshot)),
                     })
                StringAssert.Contains(refused.Message, $"of the model needs {needed}, and nothing brings it");
        }
    }

    /// <summary>
    /// A model that is not the context's own, as a snapshot is, describes a database, and the way
    /// off it is a diff: it is read on either side.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_that_needs_what_nothing_brings_is_read(Provider provider)
    {
        using var held = Context<BaseObjectModels.OnAnUnknownKind>(provider);
        using var bare = Context<BaseObjectModels.Bare>(provider);
        var differ = bare.GetService<IMigrationsModelDiffer>();

        CollectionAssert.AreEqual(new[] { Drop }, Shape(differ.GetDifferences(SchemaOperationPlannerTests.Model(held), SchemaOperationPlannerTests.Model(bare))));
        CollectionAssert.AreEqual(new[] { Create }, Shape(differ.GetDifferences(SchemaOperationPlannerTests.Model(bare), SchemaOperationPlannerTests.Model(held))));
    }

    /// <summary>The verifier asks the planner's question of the same model, before it opens a connection.</summary>
    [TestMethod]
    public async Task The_verifier_refuses_such_a_model_as_the_planner_does()
    {
        using var context = Context<BaseObjectModels.OnAMissingSequence>(Provider.Sqlite);

        var refused = await Assert.ThrowsExactlyAsync<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync());
        StringAssert.Contains(refused.Message, "needs the sequence 'a.numbers', and nothing brings it");
    }

    /// <summary>A kind is the value a package hands out: one made anew under the same word is another kind.</summary>
    [TestMethod]
    public void A_kind_is_the_value_it_was_made_as()
    {
        using var context = Context<BaseObjectModels.OnASequence>(Provider.Npgsql);
        var dialect = context.GetService<ISchemaDialect>();
        var model = SchemaOperationPlannerTests.Model(context);
        BaseObject sequence = new(BaseObjectKinds.Sequence, new SchemaScope.Schema(dialect.Identifier("a")), dialect.Identifier("numbers"));

        Assert.AreEqual(BaseObjectSource.Model, dialect.SourceOf(sequence, model));
        Assert.AreEqual(BaseObjectSource.None, dialect.SourceOf(sequence with { Kind = new BaseObjectKind("sequence") }, model));
        Assert.AreNotEqual(sequence, sequence with { Kind = new BaseObjectKind("sequence") });
    }
}
