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
using Microsoft.EntityFrameworkCore.Update;
using Microsoft.EntityFrameworkCore.Update.Internal;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>An operation of a package SchemaKit has never heard of.</summary>
public sealed class StrangeOperation : MigrationOperation;

/// <summary>Another package's differ, which has an operation of its own for a mark that comes or goes.</summary>
public sealed class StrangeForACommentDiffer(
    IRelationalTypeMappingSource typeMappingSource,
    IMigrationsAnnotationProvider migrationsAnnotationProvider,
    IRelationalAnnotationProvider relationalAnnotationProvider,
    IRowIdentityMapFactory rowIdentityMapFactory,
    CommandBatchPreparerDependencies commandBatchPreparerDependencies)
    : MigrationsModelDiffer(typeMappingSource, migrationsAnnotationProvider, relationalAnnotationProvider, rowIdentityMapFactory, commandBatchPreparerDependencies)
{
    public const string Mark = "Test:Strange";

    private static bool Marked(IRelationalModel? model) => model?.Model.GetEntityTypes().Any(type => type.FindAnnotation(Mark) is not null) ?? false;

    public override IReadOnlyList<MigrationOperation> GetDifferences(IRelationalModel? source, IRelationalModel? target)
        => Marked(source) == Marked(target) ? base.GetDifferences(source, target) : [.. base.GetDifferences(source, target), new StrangeOperation()];
}

/// <summary>Another package's differ, which adds its own operation to every diff.</summary>
public sealed class StrangeDiffer(
    IRelationalTypeMappingSource typeMappingSource,
    IMigrationsAnnotationProvider migrationsAnnotationProvider,
    IRelationalAnnotationProvider relationalAnnotationProvider,
    IRowIdentityMapFactory rowIdentityMapFactory,
    CommandBatchPreparerDependencies commandBatchPreparerDependencies)
    : MigrationsModelDiffer(typeMappingSource, migrationsAnnotationProvider, relationalAnnotationProvider, rowIdentityMapFactory, commandBatchPreparerDependencies)
{
    public override IReadOnlyList<MigrationOperation> GetDifferences(IRelationalModel? source, IRelationalModel? target)
        => [.. base.GetDifferences(source, target), new StrangeOperation()];
}

/// <summary>
/// What the planner does about EF Core's own operations: which contributor it asks about which
/// change, and what each answer turns into. The failure these exist for is an object both models
/// declare, which a migration removes or cannot get past, while the diff says nothing changed.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SchemaImpactTests
{
    private const string CreateIndex = """CREATE UNIQUE INDEX ux_name ON "Thing" ("Name");""";
    private const string DropIndex = "DROP INDEX ux_name;";

    private static (List<string> Operations, List<BaseChange> Asked) Diff<TFrom, TTo>(Func<BaseChange, Impact>? impact = null, Provider provider = Provider.Npgsql, bool planIsNotAsked = false)
        where TFrom : IPlanModel
        where TTo : IPlanModel
    {
        using var from = SchemaOperationPlannerTests.Context<TFrom>(provider);
        using var to = SchemaOperationPlannerTests.Context<TTo>(provider);
        var guard = (TestGuardContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;
        guard.ImpactOverride = impact;
        if (planIsNotAsked) guard.PlanOverride = _ => throw new InvalidOperationException("Plan was asked.");

        var operations = to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to));
        return (SchemaOperationPlannerTests.Describe(operations), guard.Asked);
    }

    private static TableRef Table(ISchemaDialect dialect, string name) => new(null, dialect.Identifier(name));

    private static ISchemaDialect Dialect()
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Bare>();
        return context.GetService<ISchemaDialect>();
    }

    // ---- who is asked about what ------------------------------------------------------------------------

    /// <summary>
    /// An altered column says what was altered (#117), read from the operation's two sides: a
    /// database may take one alteration under an object and refuse another. A length is part of
    /// the type, and the nullability says which way it went (#402). What the list does not know is
    /// something else, never nothing.
    /// </summary>
    [TestMethod]
    public void An_altered_column_says_what_was_altered()
    {
        static AlterColumnOperation Alter(Action<AlterColumnOperation> change) => Text(change);

        Assert.AreEqual(ColumnAlteration.Type, BaseChanges.Altered(Alter(a => a.ColumnType = "varchar(50)")));
        Assert.AreEqual(ColumnAlteration.Type, BaseChanges.Altered(Alter(a => a.ClrType = typeof(int))));
        Assert.AreEqual(ColumnAlteration.Type, BaseChanges.Altered(Alter(a => a.MaxLength = 50)));
        Assert.AreEqual(ColumnAlteration.Type, BaseChanges.Altered(Alter(a => a.Precision = 9)));
        Assert.AreEqual(ColumnAlteration.Type, BaseChanges.Altered(Alter(a => a.Scale = 2)));
        Assert.AreEqual(ColumnAlteration.Type, BaseChanges.Altered(Alter(a => a.IsUnicode = false)));
        Assert.AreEqual(ColumnAlteration.Type, BaseChanges.Altered(Alter(a => a.IsFixedLength = true)));
        Assert.AreEqual(ColumnAlteration.BecomesNullable, BaseChanges.Altered(Alter(a => a.IsNullable = true)));
        Assert.AreEqual(ColumnAlteration.BecomesRequired, BaseChanges.Altered(Text(_ => { }, old => old.IsNullable = true)));
        Assert.AreEqual(ColumnAlteration.Default, BaseChanges.Altered(Alter(a => a.DefaultValue = "none")));
        Assert.AreEqual(ColumnAlteration.Default, BaseChanges.Altered(Alter(a => a.DefaultValueSql = "'none'")));
        Assert.AreEqual(ColumnAlteration.Collation, BaseChanges.Altered(Alter(a => a.Collation = "C")));
        Assert.AreEqual(ColumnAlteration.Other, BaseChanges.Altered(Alter(a => a.Comment = "the name")));
        Assert.AreEqual(ColumnAlteration.Other, BaseChanges.Altered(Alter(_ => { })));
        Assert.AreEqual(
            ColumnAlteration.Type | ColumnAlteration.BecomesNullable,
            BaseChanges.Altered(Alter(a => (a.ColumnType, a.IsNullable) = ("varchar(50)", true))));

        // And from a diff: a column that becomes optional, and one that becomes required, to
        // which EF Core gives a default for the rows that hold NULL.
        var dialect = Dialect();
        var (_, asked) = Diff<PlanModels.Guarded, PlanModels.GuardedOptional>();
        CollectionAssert.AreEqual(
            new BaseChange[] { new BaseChange.ColumnAltered(Table(dialect, "Thing"), dialect.Identifier("Name"), ColumnAlteration.BecomesNullable) }, asked);

        (_, asked) = Diff<PlanModels.GuardedOptional, PlanModels.Guarded>();
        CollectionAssert.AreEqual(
            new BaseChange[] { new BaseChange.ColumnAltered(Table(dialect, "Thing"), dialect.Identifier("Name"), ColumnAlteration.BecomesRequired | ColumnAlteration.Default) }, asked);
    }

    /// <summary>A text column that is required on both sides, but for what the two changes say.</summary>
    private static AlterColumnOperation Text(Action<AlterColumnOperation> now, Action<ColumnOperation>? before = null)
    {
        AlterColumnOperation alter = new()
        {
            Table = "Thing", Name = "Name", ClrType = typeof(string), ColumnType = "text", IsNullable = false,
            OldColumn = new AddColumnOperation { Table = "Thing", Name = "Name", ClrType = typeof(string), ColumnType = "text", IsNullable = false },
        };
        now(alter);
        before?.Invoke(alter.OldColumn);
        return alter;
    }

    /// <summary>
    /// What has no flag of its own is said beside what has one (#408). Said as a default alone,
    /// a change of SQL Server's SPARSE with a default was answered by the row for a default, and
    /// the server refused the migration.
    /// </summary>
    [TestMethod]
    public void What_the_list_has_no_flag_for_is_said_beside_what_it_has_one_for()
    {
        const ColumnAlteration Both = ColumnAlteration.Default | ColumnAlteration.Other;

        // An annotation of the provider's that comes, that goes, and that has another value.
        Assert.AreEqual(Both, BaseChanges.Altered(Text(a => { a.DefaultValue = "x"; a.AddAnnotation("SqlServer:Sparse", true); })));
        Assert.AreEqual(Both, BaseChanges.Altered(Text(a => a.DefaultValue = "x", old => old.AddAnnotation("SqlServer:Sparse", true))));
        Assert.AreEqual(Both, BaseChanges.Altered(Text(a => { a.DefaultValue = "x"; a.AddAnnotation("Some:Thing", 1); }, old => old.AddAnnotation("Some:Thing", 2))));

        // The name of the default's constraint, for which SQL Server's provider writes an ALTER COLUMN.
        Assert.AreEqual(Both, BaseChanges.Altered(Text(a => { a.DefaultValue = "x"; a.AddAnnotation("Relational:DefaultConstraintName", "DF_x"); })));

        // The rest an operation holds, and beside the other flags.
        Assert.AreEqual(Both, BaseChanges.Altered(Text(a => (a.DefaultValue, a.Comment) = ("x", "the name"))));
        Assert.AreEqual(Both, BaseChanges.Altered(Text(a => (a.DefaultValue, a.IsRowVersion) = ("x", true))));
        Assert.AreEqual(ColumnAlteration.BecomesNullable | ColumnAlteration.Other, BaseChanges.Altered(Text(a => (a.IsNullable, a.Comment) = (true, "the name"))));
        Assert.AreEqual(ColumnAlteration.Type | ColumnAlteration.Other, BaseChanges.Altered(Text(a => (a.ColumnType, a.Comment) = ("varchar(50)", "the name"))));
    }

    /// <summary>What is the same on both sides is no change: an annotation, in whatever order, and an array, which equals another by what it holds.</summary>
    [TestMethod]
    public void What_both_sides_hold_is_not_said_to_be_altered()
    {
        Assert.AreEqual(ColumnAlteration.Default, BaseChanges.Altered(Text(
            a => { a.DefaultValue = "x"; a.AddAnnotation("Some:Thing", new[] { "a", "b" }); a.AddAnnotation("Some:Other", 1); a.Comment = "c"; },
            old => { old.AddAnnotation("Some:Other", 1); old.AddAnnotation("Some:Thing", new[] { "a", "b" }); old.Comment = "c"; })));

        Assert.AreEqual(ColumnAlteration.BecomesNullable, BaseChanges.Altered(Text(
            a => (a.IsNullable, a.DefaultValue) = (true, new byte[] { 1, 2 }),
            old => old.DefaultValue = new byte[] { 1, 2 })));
        Assert.AreEqual(ColumnAlteration.Default, BaseChanges.Altered(Text(
            a => a.DefaultValue = new byte[] { 1, 2 },
            old => old.DefaultValue = new byte[] { 1, 3 })));
    }

    /// <summary>
    /// Everything EF Core's operation says of a column is compared: each property changed beside
    /// one that has a flag, and the answer is not that flag alone. A property EF Core adds to the
    /// type fails here until <c>BaseChanges.Altered</c> compares it.
    /// </summary>
    [TestMethod]
    public void Nothing_an_operation_says_of_a_column_is_passed_over()
    {
        // Which column it is, and no property of the column.
        string[] names = [nameof(ColumnOperation.Name), nameof(ColumnOperation.Table), nameof(ColumnOperation.Schema)];

        var properties = typeof(ColumnOperation).GetProperties()
            .Where(property => property.DeclaringType == typeof(ColumnOperation) && !names.Contains(property.Name))
            .ToList();
        Assert.IsTrue(properties.Count >= 15, string.Join(", ", properties.Select(property => property.Name)));

        foreach (var property in properties)
        {
            object another = (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType) switch
            {
                var type when type == typeof(bool)                             => true,
                var type when type == typeof(int)                              => 7,
                var type when type == typeof(Type)                             => typeof(int),
                var type when type == typeof(string) || type == typeof(object) => "another",
                var type => throw new AssertFailedException($"{property.Name} is a {type}: give it a value here and compare it in BaseChanges.Altered."),
            };

            var beside = property.Name == nameof(ColumnOperation.Collation) ? ColumnAlteration.BecomesRequired : ColumnAlteration.Collation;
            var altered = BaseChanges.Altered(Text(
                a =>
                {
                    if (beside == ColumnAlteration.Collation) a.Collation = "C";
                    property.SetValue(a, another);
                },
                old => old.IsNullable = beside == ColumnAlteration.BecomesRequired));

            Assert.IsTrue(altered.HasFlag(beside) && altered != beside, $"{property.Name} changed too, and the change says {altered}.");
        }

        // The other type the operation is: its old side, and nothing more about the column.
        CollectionAssert.AreEqual(
            new[] { nameof(AlterColumnOperation.OldColumn) },
            typeof(AlterColumnOperation).GetProperties().Where(property => property.DeclaringType == typeof(AlterColumnOperation)).Select(property => property.Name).ToList());
    }

    [TestMethod]
    public void A_contributor_is_asked_about_a_change_to_a_column_its_object_reads()
    {
        var dialect = Dialect();

        var (operations, asked) = Diff<PlanModels.Guarded, PlanModels.GuardedLonger>();

        CollectionAssert.AreEqual(new BaseChange[] { new BaseChange.ColumnAltered(Table(dialect, "Thing"), dialect.Identifier("Name"), ColumnAlteration.Type) }, asked);
        CollectionAssert.AreEqual(new[] { nameof(AlterColumnOperation) }, operations, "The sample answers Unaffected: nothing is added.");
    }

    [TestMethod]
    public void A_contributor_is_not_asked_about_a_column_its_object_does_not_read()
    {
        var (operations, asked) = Diff<PlanModels.OnId, PlanModels.OnIdLonger>(impact: _ => new Impact.RebuildAround());

        Assert.AreEqual(0, asked.Count);
        CollectionAssert.AreEqual(new[] { nameof(AlterColumnOperation) }, operations);
    }

    [TestMethod]
    public void A_renamed_column_is_asked_about_as_ef_core_names_it()
    {
        var dialect = Dialect();

        var (_, asked) = Diff<PlanModels.Guarded, PlanModels.GuardedTitle>();

        CollectionAssert.AreEqual(
            new BaseChange[] { new BaseChange.ColumnRenamed(Table(dialect, "Thing"), dialect.Identifier("Name"), dialect.Identifier("Title")) },
            asked);
    }

    /// <summary>
    /// EF Core renames a column first and names it as the target has it in what follows. The
    /// descriptor of the source side says "Name", and so does every change it is asked about
    /// (#552): told as "Title", the alteration was looked up under a name the descriptor does
    /// not have, and a contributor's table found nothing.
    /// </summary>
    [TestMethod]
    public void A_change_to_a_renamed_column_reaches_the_object_that_names_the_old_one()
    {
        var dialect = Dialect();

        var (_, asked) = Diff<PlanModels.Guarded, PlanModels.GuardedTitleLonger>();

        CollectionAssert.AreEqual(
            new BaseChange[]
            {
                new BaseChange.ColumnRenamed(Table(dialect, "Thing"), dialect.Identifier("Name"), dialect.Identifier("Title")),
                new BaseChange.ColumnAltered(Table(dialect, "Thing"), dialect.Identifier("Name"), ColumnAlteration.Type),
            },
            asked);
    }

    /// <summary>
    /// The same for a table: EF Core renames it first and names it as the target has it in every
    /// operation after. An object that depends on "Thing" is asked about "Thing".
    /// </summary>
    [TestMethod]
    public void A_change_on_a_renamed_table_reaches_the_object_that_names_the_old_one()
    {
        var dialect = Dialect();
        List<BaseChange> asked = [];
        using var from = SchemaOperationPlannerTests.Context<PlanModels.DomainReadingThing>();
        using var to = SchemaOperationPlannerTests.Context<PlanModels.DomainThingsTitle>();
        ((TestDomainContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Domain")!).ImpactOverride = change =>
        {
            asked.Add(change);
            return new Impact.Lost();
        };

        to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to));

        CollectionAssert.AreEqual(
            new BaseChange[]
            {
                new BaseChange.TableRenamed(Table(dialect, "Thing"), Table(dialect, "Things")),
                new BaseChange.ColumnRenamed(Table(dialect, "Thing"), dialect.Identifier("Name"), dialect.Identifier("Title")),
            },
            asked);
    }

    // ---- what stands ahead of the rename of its table ----------------------------------------------------

    private static string Named(string? schema, string name) => schema is null ? name : $"{schema}.{name}";

    /// <summary>
    /// The premise, of EF Core's own differ on each provider: a column it drops stands ahead of
    /// the rename and the move of its table and names the table as the source has it, and a
    /// column it adds, renames or alters stands behind and names it as the target has it. The
    /// kernel does not rest on that order: it reads the names in whatever order the operations
    /// come (#552). It is why one name is not enough, and this fails when that is no longer so.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void EF_Cores_differ_drops_a_column_ahead_of_its_tables_rename_and_changes_the_others_behind_it(Provider provider)
    {
        using var from = SchemaOperationPlannerTests.Context<PlanModels.BeforeEveryColumnChange>(provider);
        using var to = SchemaOperationPlannerTests.Context<PlanModels.EveryColumnChangeInClub>(provider);
        var operations = ((SchemaKitModelDiffer)to.GetService<IMigrationsModelDiffer>()).Inner
            .GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)).ToList();
        var shape = string.Join(", ", operations.Select(operation => operation.GetType().Name));

        var rename = operations.OfType<RenameTableOperation>().Single();
        var renamed = operations.IndexOf(rename);
        Assert.AreEqual("Thing -> club.Things", $"{Named(rename.Schema, rename.Name)} -> {Named(rename.NewSchema, rename.NewName!)}");

        var dropped = operations.OfType<DropColumnOperation>().Single();
        Assert.AreEqual("Thing.Alias", $"{Named(dropped.Schema, dropped.Table)}.{dropped.Name}");
        Assert.IsTrue(operations.IndexOf(dropped) < renamed, shape);

        // Each of the others once, behind the rename, on the table as the target names it; the
        // alter of the renamed column's neighbour names its own column, which was not renamed.
        var behind = operations.Where(operation => operation is AddColumnOperation or RenameColumnOperation or AlterColumnOperation).ToList();
        CollectionAssert.AreEquivalent(
            new[] { "AddColumnOperation club.Things.Extra", "RenameColumnOperation club.Things.Note", "AlterColumnOperation club.Things.Name" },
            behind.Select(operation => $"{operation.GetType().Name} {Named(((ITableMigrationOperation)operation).Schema, ((ITableMigrationOperation)operation).Table)}.{(operation as ColumnOperation)?.Name ?? ((RenameColumnOperation)operation).Name}").ToList(),
            shape);
        Assert.IsTrue(behind.All(operation => operations.IndexOf(operation) > renamed), shape);
    }

    /// <summary>
    /// A record of EF Core's own differ on each provider: it gives no table a name another table
    /// gives up in the same migration. It pairs two tables by their name first, so a type that
    /// takes another's table is that table with other columns, and no rename. So in its list the
    /// name of a renamed table is one table's from the first operation to the last.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void EF_Cores_differ_gives_no_table_a_name_another_table_gives_up(Provider provider)
    {
        using var from = SchemaOperationPlannerTests.Context<PlanModels.ThingInAGadgetInB>(provider);
        using var chained = SchemaOperationPlannerTests.Context<PlanModels.ThingInBGadgetInC>(provider);
        using var swapped = SchemaOperationPlannerTests.Context<PlanModels.ThingInBGadgetInA>(provider);

        foreach (var to in new DbContext[] { chained, swapped })
        {
            var operations = ((SchemaKitModelDiffer)to.GetService<IMigrationsModelDiffer>()).Inner
                .GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to));

            Assert.IsTrue(operations.Count > 0);
            Assert.IsFalse(operations.Any(operation => operation is RenameTableOperation), string.Join(", ", operations.Select(operation => operation.GetType().Name)));
        }
    }

    /// <summary>
    /// The same of a column. Two properties that swap their columns are two columns that stay, and
    /// one that takes the column another gives up leaves that column and renames its own.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void EF_Cores_differ_gives_no_column_a_name_another_column_gives_up(Provider provider)
    {
        using var from = SchemaOperationPlannerTests.Context<PlanModels.FirstAndSecond>(provider);
        using var swapped = SchemaOperationPlannerTests.Context<PlanModels.SecondAndFirst>(provider);
        using var passed = SchemaOperationPlannerTests.Context<PlanModels.SecondAndThird>(provider);

        List<string> Renames(DbContext to) => [.. ((SchemaKitModelDiffer)to.GetService<IMigrationsModelDiffer>()).Inner
            .GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to))
            .OfType<RenameColumnOperation>().Select(rename => $"{rename.Name} -> {rename.NewName}")];

        CollectionAssert.AreEqual(Array.Empty<string>(), Renames(swapped));
        CollectionAssert.AreEqual(new[] { "first -> third" }, Renames(passed));
    }

    /// <summary>
    /// EF Core drops a column ahead of the rename of its table and names the table as the source
    /// has it. An object that reads the column was not asked about the drop then (#516): its own
    /// table was carried forward before it was compared, and the dropped column's was not. Where
    /// the database drops the object with the column, the plan went on to drop an object that
    /// was gone. It is asked in the source's names, as about every change (#552).
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "the control"), DataRow(Provider.SqlServer, "the control"), DataRow(Provider.Sqlite, "the control")]
    [DataRow(Provider.Npgsql, "renamed"), DataRow(Provider.SqlServer, "renamed"), DataRow(Provider.Sqlite, "renamed")]
    [DataRow(Provider.Npgsql, "moved"), DataRow(Provider.SqlServer, "moved"), DataRow(Provider.Sqlite, "moved")]
    [DataRow(Provider.Npgsql, "renamed and moved"), DataRow(Provider.SqlServer, "renamed and moved"), DataRow(Provider.Sqlite, "renamed and moved")]
    public void A_dropped_column_reaches_the_object_that_reads_it_also_when_its_table_is_renamed_or_moved(Provider provider, string what)
    {
        using var from = SchemaOperationPlannerTests.Context<PlanModels.GuardedWithAnAlias>(provider);
        using DbContext to = what switch
        {
            "renamed"           => SchemaOperationPlannerTests.Context<PlanModels.GuardedThings>(provider),
            "moved"             => SchemaOperationPlannerTests.Context<PlanModels.GuardedInClub>(provider),
            "renamed and moved" => SchemaOperationPlannerTests.Context<PlanModels.GuardedThingsInClub>(provider),
            _                   => SchemaOperationPlannerTests.Context<PlanModels.Guarded>(provider),
        };
        var dialect = to.GetService<ISchemaDialect>();
        var guard = (TestGuardContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;
        var table = Table(dialect, "Thing");

        List<string> operations = [];
        var diff = () => operations = SchemaOperationPlannerTests.Describe(
            to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));

        // SQLite's provider rebuilds the table for the dropped column, and a create on a table
        // that is rebuilt is refused there (#145). The contributor is asked before that.
        if (provider == Provider.Sqlite) Assert.ThrowsExactly<InvalidOperationException>(diff);
        else diff();

        CollectionAssert.Contains(guard.Asked, new BaseChange.ColumnDropped(table, dialect.Identifier("Alias")), string.Join(", ", guard.Asked));
        Assert.AreEqual(1, guard.Asked.OfType<BaseChange.ColumnDropped>().Count(), string.Join(", ", guard.Asked));
        if (provider == Provider.Sqlite) return;

        // The sample answers that the index went with the column: no drop of it, and the create.
        CollectionAssert.Contains(operations, nameof(DropColumnOperation));
        Assert.IsFalse(operations.Any(operation => operation.StartsWith("DROP INDEX", StringComparison.Ordinal)), string.Join(" | ", operations));
        StringAssert.StartsWith(operations[^1], "CREATE UNIQUE INDEX ", string.Join(" | ", operations));
        StringAssert.Contains(operations[^1], what.Contains("renamed", StringComparison.Ordinal) ? "Things" : "Thing", string.Join(" | ", operations));
    }

    /// <summary>The same for an object that reads the whole table: asked about the dropped column under the name it has for the table.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_dropped_column_of_a_renamed_table_reaches_the_object_that_reads_the_whole_table(Provider provider)
    {
        List<BaseChange> asked = [];
        using var from = SchemaOperationPlannerTests.Context<PlanModels.DomainReadingThingWithAnAlias>(provider);
        using var to = SchemaOperationPlannerTests.Context<PlanModels.DomainReadingThings>(provider);
        var dialect = to.GetService<ISchemaDialect>();
        ((TestDomainContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Domain")!).ImpactOverride = change =>
        {
            asked.Add(change);
            return new Impact.Lost();
        };

        to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to));

        CollectionAssert.Contains(asked, new BaseChange.ColumnDropped(Table(dialect, "Thing"), dialect.Identifier("Alias")), string.Join(", ", asked));
        CollectionAssert.Contains(asked, new BaseChange.TableRenamed(Table(dialect, "Thing"), Table(dialect, "Things")), string.Join(", ", asked));
    }

    /// <summary>
    /// An operation names its table as it is where the operation stands. EF Core's own differ gives
    /// a table no name another table gives up in the same migration; another package's may, and the
    /// list here is written by hand. The first drop is of the source's <c>b</c>, which is <c>c</c>
    /// in the end; the second names the <c>b</c> the target has, which the source calls <c>a</c>.
    /// </summary>
    [TestMethod, DataRow(false), DataRow(true)]
    public void A_name_stands_for_what_is_under_it_when_the_operation_runs(bool sqlite)
    {
        var dialect = Dialect();
        var (a, b, c) = (Table(dialect, "a"), Table(dialect, "b"), Table(dialect, "c"));

        var changes = BaseChanges.Of(
            [
                new DropColumnOperation { Table = "b", Name = "x" },
                new RenameTableOperation { Name = "b", NewName = "c" },
                new RenameTableOperation { Name = "a", NewName = "b" },
                new DropColumnOperation { Table = "b", Name = "y" },
            ],
            dialect,
            sqlite);

        CollectionAssert.AreEqual(
            new BaseChange[] { new BaseChange.ColumnDropped(b, dialect.Identifier("x")), new BaseChange.ColumnDropped(a, dialect.Identifier("y")) },
            changes.Changes.OfType<BaseChange.ColumnDropped>().ToList<BaseChange>());

        // SQLite's provider rebuilds the table for each drop: two tables. A create is compared
        // with the names they end with.
        CollectionAssert.AreEqual(
            sqlite ? [new BaseChange.TableRebuilt(b), new BaseChange.TableRebuilt(a)] : Array.Empty<BaseChange>(),
            changes.Changes.OfType<BaseChange.TableRebuilt>().ToList<BaseChange>());
        CollectionAssert.AreEquivalent(sqlite ? [c, b] : Array.Empty<TableRef>(), changes.Rebuilt.ToList());
    }

    /// <summary>
    /// The same for a column, through every step of a table and a column that are both renamed:
    /// one that goes out of the way and comes back is the one it was, and one that is new under a
    /// name the source's gave up is nothing the source has, so no change of it is handed over. That
    /// one gets a default here and no other column does: told as the source's column, a change that
    /// is expected of that column anyway would not be seen, since each change is listed once.
    /// </summary>
    [TestMethod]
    public void Every_change_of_a_column_is_told_in_the_sources_names()
    {
        var dialect = Dialect();
        var table = Table(dialect, "t");

        var changes = BaseChanges.Of(
            [
                new RenameTableOperation { Name = "t", NewName = "u" },
                new RenameColumnOperation { Table = "u", Name = "a", NewName = "b" },
                Optional("u", "b"),
                new RenameTableOperation { Name = "u", NewName = "t" },
                new RenameColumnOperation { Table = "t", Name = "b", NewName = "c" },
                new AddColumnOperation { Table = "t", Name = "a" },
                Defaulted("t", "a"),
                new DropColumnOperation { Table = "t", Name = "c" },
                Optional("t", "d"),
            ],
            dialect,
            sqlite: false);

        BaseChange Altered(string name) => new BaseChange.ColumnAltered(table, dialect.Identifier(name), ColumnAlteration.BecomesNullable);

        CollectionAssert.AreEqual(
            new[]
            {
                new BaseChange.TableRenamed(table, Table(dialect, "u")),
                new BaseChange.ColumnRenamed(table, dialect.Identifier("a"), dialect.Identifier("b")),
                Altered("a"),
                new BaseChange.TableRenamed(table, table),
                new BaseChange.ColumnRenamed(table, dialect.Identifier("a"), dialect.Identifier("c")),
                new BaseChange.ColumnDropped(table, dialect.Identifier("a")),
                Altered("d"),
            },
            changes.Changes.ToList());
        Assert.AreEqual(table, changes.Forward(table));
    }

    /// <summary>
    /// A name that was given up is not the source's any more, however it was given up: a column or
    /// a table that is new under the name of one that was dropped is nobody's, and so is what is
    /// new under a name the source's column had only for a while.
    /// </summary>
    [TestMethod]
    public void What_is_new_under_a_name_that_was_given_up_is_not_told_as_the_sources()
    {
        var dialect = Dialect();
        var (t, dropped) = (Table(dialect, "t"), Table(dialect, "dropped"));

        // The column is dropped, and a new one has its name.
        CollectionAssert.AreEqual(
            new BaseChange[] { new BaseChange.ColumnDropped(t, dialect.Identifier("a")) },
            Told(new DropColumnOperation { Table = "t", Name = "a" }, new AddColumnOperation { Table = "t", Name = "a" }, Defaulted("t", "a")));

        // The table is dropped, and a new one has its name.
        CollectionAssert.AreEqual(
            new BaseChange[] { new BaseChange.TableDropped(dropped) },
            Told(new DropTableOperation { Name = "dropped" }, new CreateTableOperation { Name = "dropped" }, Defaulted("dropped", "a")));

        // The source's a was called b for a while, and a new column is called so now. No column of
        // the source is, so the change keeps the name it came with, and is none of a.
        CollectionAssert.AreEqual(
            new BaseChange[]
            {
                new BaseChange.ColumnRenamed(t, dialect.Identifier("a"), dialect.Identifier("b")),
                new BaseChange.ColumnRenamed(t, dialect.Identifier("a"), dialect.Identifier("c")),
                new BaseChange.ColumnAltered(t, dialect.Identifier("b"), ColumnAlteration.Default),
            },
            Told(
                new RenameColumnOperation { Table = "t", Name = "a", NewName = "b" },
                new RenameColumnOperation { Table = "t", Name = "b", NewName = "c" },
                new AddColumnOperation { Table = "t", Name = "b" },
                Defaulted("t", "b")));

        List<BaseChange> Told(params MigrationOperation[] operations) => [.. BaseChanges.Of(operations, dialect, sqlite: false).Changes];
    }

    /// <summary>
    /// EF Core renames a table and moves it in one operation, which is two changes, each with the
    /// table as it was before the operation. A contributor may follow the one and not the other.
    /// </summary>
    [TestMethod]
    public void A_table_renamed_and_moved_in_one_operation_is_told_of_both()
    {
        var dialect = Dialect();
        var (was, now) = (Table(dialect, "t"), new TableRef(dialect.Identifier("s"), dialect.Identifier("u")));

        var changes = BaseChanges.Of([new RenameTableOperation { Name = "t", NewName = "u", NewSchema = "s" }], dialect, sqlite: false);

        CollectionAssert.AreEqual(new BaseChange[] { new BaseChange.TableRenamed(was, now), new BaseChange.TableMoved(was, now) }, changes.Changes.ToList());
        Assert.AreEqual(now, changes.Forward(was));
    }

    private static AlterColumnOperation Optional(string table, string name)
        => new() { Table = table, Name = name, IsNullable = true, OldColumn = new AddColumnOperation { IsNullable = false } };

    private static AlterColumnOperation Defaulted(string table, string name)
        => new() { Table = table, Name = name, DefaultValue = 1, OldColumn = new AddColumnOperation() };

    // ---- renames: an object that follows is compared under the new names ---------------------------------

    /// <summary>
    /// The database renames the column under an index and moves the index with its table. The
    /// object the snapshot describes is, after EF Core's operations, the one the model declares:
    /// there is nothing to do, and rebuilding it would be a lock on the table for nothing.
    /// </summary>
    [TestMethod]
    public void An_object_that_follows_a_rename_is_not_touched()
    {
        var dialect = Dialect();

        var (column, _) = Diff<PlanModels.Guarded, PlanModels.GuardedTitle>(planIsNotAsked: true);
        var (table, asked) = Diff<PlanModels.Guarded, PlanModels.GuardedThings>(planIsNotAsked: true);
        var (both, _) = Diff<PlanModels.Guarded, PlanModels.ThingsTitle>(planIsNotAsked: true);

        CollectionAssert.AreEqual(new[] { nameof(RenameColumnOperation) }, column);
        CollectionAssert.AreEqual(new[] { nameof(DropPrimaryKeyOperation), nameof(RenameTableOperation), nameof(AddPrimaryKeyOperation) }, table);
        CollectionAssert.AreEqual(new BaseChange[] { new BaseChange.TableRenamed(Table(dialect, "Thing"), Table(dialect, "Things")) }, asked);
        Assert.IsFalse(both.Any(o => o.Contains("INDEX", StringComparison.Ordinal)), string.Join(" | ", both));
        CollectionAssert.Contains(both, nameof(RenameTableOperation));
        CollectionAssert.Contains(both, nameof(RenameColumnOperation));
    }

    /// <summary>
    /// A default name is built from the source's own table and column. After the rename the object
    /// differs from the target's in its name alone, which is a rename of the object: one statement,
    /// after EF Core's operations, as EF Core renames its own indexes.
    /// </summary>
    [TestMethod]
    public void An_object_with_a_default_name_is_renamed_after_what_it_was_named_for()
    {
        using var from = SchemaOperationPlannerTests.Context<PlanModels.Unnamed>();
        using var to = SchemaOperationPlannerTests.Context<PlanModels.ThingsTitleUnnamed>();

        var operations = SchemaOperationPlannerTests.Describe(
            to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));

        Assert.AreEqual("""ALTER INDEX "lx_Thing_Name" RENAME TO "lx_Things_Title";""", operations[^1]);
        Assert.AreEqual(1, operations.Count(o => o.EndsWith(';')), string.Join(" | ", operations));
    }

    /// <summary>
    /// An answer other than Follows says the object stays as it was. It is then compared as it
    /// was, differs from the target's, and is the contributor's to plan, here a rebuild.
    /// </summary>
    [TestMethod]
    public void An_object_that_does_not_follow_a_rename_is_compared_as_it_was()
    {
        var (operations, _) = Diff<PlanModels.Guarded, PlanModels.GuardedTitle>(impact: _ => new Impact.Unaffected());

        CollectionAssert.AreEqual(
            new[] { DropIndex, nameof(RenameColumnOperation), """CREATE UNIQUE INDEX ux_name ON "Thing" ("Title");""" },
            operations);
    }

    /// <summary>
    /// A drop runs before EF Core's operations, so it names the object as it is then: under the
    /// table's old name, although the object was compared under the new one.
    /// </summary>
    [TestMethod]
    public void A_drop_names_the_object_as_it_is_before_ef_cores_operations()
    {
        var (operations, _) = Diff<PlanModels.Triggered, PlanModels.ThingsTriggeredOnId>();

        Assert.AreEqual("""DROP TRIGGER tr ON "Thing";""", operations[0]);
        Assert.AreEqual("""CREATE TRIGGER tr ON "Things" ("Id");""", operations[^1]);
        CollectionAssert.Contains(operations, nameof(RenameTableOperation));
    }

    // ---- what an answer turns into ------------------------------------------------------------------------

    /// <summary>SQL Server's ALTER COLUMN under an index: the diff of the declarations is empty, and the migration cannot run.</summary>
    [TestMethod]
    public void An_unchanged_object_is_rebuilt_around_an_operation_that_cannot_run_while_it_exists()
    {
        var (operations, _) = Diff<PlanModels.Guarded, PlanModels.GuardedLonger>(impact: _ => new Impact.RebuildAround());

        CollectionAssert.AreEqual(new[] { DropIndex, nameof(AlterColumnOperation), CreateIndex }, operations);
    }

    /// <summary>The database drops it with the operation: nothing to drop, and it is declared, so it is created again.</summary>
    [TestMethod]
    public void An_unchanged_object_the_operation_takes_away_is_created_again()
    {
        var (operations, _) = Diff<PlanModels.Guarded, PlanModels.GuardedLonger>(impact: _ => new Impact.Lost());

        CollectionAssert.AreEqual(new[] { nameof(AlterColumnOperation), CreateIndex }, operations);
    }

    /// <summary>
    /// For a pair that changed, the operation decides before the contributor plans: statements in
    /// place would be written for an object that is gone when they run.
    /// </summary>
    [TestMethod]
    public void A_changed_object_is_not_planned_when_the_operation_decides()
    {
        const string CreateOnTitle = """CREATE UNIQUE INDEX ux_name ON "Thing" ("Title");""";

        var (rebuilt, _) = Diff<PlanModels.Guarded, PlanModels.GuardedTitle>(impact: _ => new Impact.RebuildAround(), planIsNotAsked: true);
        var (lost, _) = Diff<PlanModels.Guarded, PlanModels.GuardedTitle>(impact: _ => new Impact.Lost(), planIsNotAsked: true);
        var (follows, _) = Diff<PlanModels.Guarded, PlanModels.GuardedTitle>();

        CollectionAssert.AreEqual(new[] { DropIndex, nameof(RenameColumnOperation), CreateOnTitle }, rebuilt);
        CollectionAssert.AreEqual(new[] { nameof(RenameColumnOperation), CreateOnTitle }, lost);
        CollectionAssert.AreEqual(new[] { nameof(RenameColumnOperation) }, follows, "The sample's own answer is Follows: nothing is done.");
    }

    /// <summary>Of several answers the one that asks most decides.</summary>
    [TestMethod]
    public void The_answer_that_asks_most_decides()
    {
        var (operations, asked) = Diff<PlanModels.Guarded, PlanModels.GuardedTitleLonger>(
            impact: change => change is BaseChange.ColumnRenamed ? new Impact.Follows() : new Impact.Lost(), planIsNotAsked: true);

        Assert.AreEqual(2, asked.Count);
        CollectionAssert.AreEqual(
            new[] { nameof(RenameColumnOperation), nameof(AlterColumnOperation), """CREATE UNIQUE INDEX ux_name ON "Thing" ("Title");""" },
            operations);
    }

    [TestMethod]
    public void What_tables_are_made_of_cannot_be_rebuilt_around_an_operation()
    {
        using var from = SchemaOperationPlannerTests.Context<PlanModels.DomainReadingThing>();
        using var to = SchemaOperationPlannerTests.Context<PlanModels.DomainLonger>();
        ((TestDomainContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Domain")!).ImpactOverride = _ => new Impact.RebuildAround();

        var error = Assert.ThrowsExactly<InvalidOperationException>(
            () => to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));

        StringAssert.Contains(error.Message, "TestDomainContributor'.ImpactOf answered RebuildAround for 'dom', and its placement is BeforeTables");
    }

    // ---- an operation nobody has looked at -----------------------------------------------------------------

    [TestMethod]
    public void An_operation_of_an_unknown_type_is_refused_when_the_model_declares_an_object()
    {
        static void Strange(IServiceCollection services) => services.AddScoped<IMigrationsModelDiffer, StrangeDiffer>();

        using var guarded = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(more: Strange);
        var error = Assert.ThrowsExactly<InvalidOperationException>(
            () => guarded.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(guarded)));
        StringAssert.Contains(error.Message, $"an operation of type '{typeof(StrangeOperation).FullName}', which SchemaKit does not know");

        // With nothing declared there is nothing it could harm, and the other package's migration is its own.
        using var bare = SchemaOperationPlannerTests.Context<PlanModels.Bare>(more: Strange);
        CollectionAssert.AreEqual(
            new[] { nameof(CreateTableOperation), nameof(StrangeOperation) },
            SchemaOperationPlannerTests.Describe(bare.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(bare))));
    }

    // ---- the dialect says what an operation does (#116) ----------------------------------------------------

    /// <summary>A dialect as a provider's package brings it: it says what its provider does otherwise, and what another package's operation does.</summary>
    private sealed class DescribingDialect(SchemaDialectDependencies dependencies) : SchemaDialect(dependencies)
    {
        public static Func<SchemaDialect, MigrationOperation, OperationEffect?>? Answer { get; set; }

        public TableRef Thing => TableOf(null, "Thing");

        public override OperationEffect EffectOf(MigrationOperation operation) => Answer?.Invoke(this, operation) ?? base.EffectOf(operation);
    }

    private static void Describing(IServiceCollection services)
        => services.AddScoped<ISchemaDialect>(provider => new DescribingDialect(new SchemaDialectDependencies(
            provider.GetRequiredService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>(),
            provider.GetRequiredService<Microsoft.EntityFrameworkCore.Storage.IRelationalTypeMappingSource>())));

    private static (List<string>? Operations, string? Refusal, List<BaseChange> Asked) Described(Func<SchemaDialect, MigrationOperation, OperationEffect?> answer)
    {
        DescribingDialect.Answer = answer;
        try
        {
            using var from = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(more: Describing);
            using var to = SchemaOperationPlannerTests.Context<PlanModels.GuardedOptional>(more: Describing);
            var guard = (TestGuardContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;
            try
            {
                var operations = to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to));
                return (SchemaOperationPlannerTests.Describe(operations), null, guard.Asked);
            }
            catch (InvalidOperationException refused)
            {
                return (null, refused.Message, guard.Asked);
            }
        }
        finally
        {
            DescribingDialect.Answer = null;
        }
    }

    /// <summary>
    /// What an operation does is the dialect's answer, and the planner acts on it: the changes it
    /// names are the ones a contributor is asked about, an operation it says nothing is written
    /// for is refused under an object of its table, with the dialect's way out, and one it does
    /// not know is refused as before.
    /// </summary>
    [TestMethod]
    public void The_dialect_says_what_an_operation_does()
    {
        // The kernel's own answer: the column was altered.
        var own = Described((_, _) => null);
        Assert.AreEqual(1, own.Asked.Count);
        Assert.IsInstanceOfType<BaseChange.ColumnAltered>(own.Asked[0]);

        // A provider that writes this alteration as a drop and an add says so, and the index is created again.
        var dropped = Described((dialect, operation) => operation is AlterColumnOperation alter
            ? new OperationEffect.Changes([new BaseChange.ColumnDropped(((DescribingDialect)dialect).Thing, dialect.Identifier(alter.Name))])
            : null);
        Assert.IsInstanceOfType<BaseChange.ColumnDropped>(dropped.Asked.Single());
        CollectionAssert.AreEqual(new[] { nameof(AlterColumnOperation), """CREATE UNIQUE INDEX ux_name ON "Thing" ("Name");""" }, dropped.Operations);

        // One that says the operation touches nothing: nobody is asked.
        var nothing = Described((_, operation) => operation is AlterColumnOperation ? new OperationEffect.Changes([]) : null);
        Assert.AreEqual(0, nothing.Asked.Count);
        CollectionAssert.AreEqual(new[] { nameof(AlterColumnOperation) }, nothing.Operations);

        var notWritten = Described((dialect, operation) => operation is AlterColumnOperation
            ? new OperationEffect.NotWritten([((DescribingDialect)dialect).Thing], [], "Write it another way.")
            : null);
        StringAssert.Contains(notWritten.Refusal, "Test.Guard unique 'ux_name' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing is on the table 'Thing', and this migration holds a AlterColumnOperation");
        StringAssert.Contains(notWritten.Refusal, "Write it another way.");

        // Another table's: nothing declared is on it.
        var elsewhere = Described((dialect, operation) => operation is AlterColumnOperation
            ? new OperationEffect.NotWritten([new TableRef(null, dialect.Identifier("Other"))], [], "Write it another way.")
            : null);
        Assert.IsNull(elsewhere.Refusal);

        var unknown = Described((_, operation) => operation is AlterColumnOperation ? new OperationEffect.Unknown() : null);
        StringAssert.Contains(unknown.Refusal, $"an operation of type '{typeof(AlterColumnOperation).FullName}', which SchemaKit does not know");
    }

    /// <summary>Another package's operation, which the kernel refuses, is taken once a dialect says what it does.</summary>
    [TestMethod]
    public void An_operation_of_another_package_is_taken_when_the_dialect_describes_it()
    {
        static void Both(IServiceCollection services)
        {
            services.AddScoped<IMigrationsModelDiffer, StrangeDiffer>();
            Describing(services);
        }

        DescribingDialect.Answer = (_, operation) => operation is StrangeOperation ? new OperationEffect.Changes([]) : null;
        try
        {
            using var guarded = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(more: Both);
            var operations = SchemaOperationPlannerTests.Describe(guarded.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(guarded)));
            CollectionAssert.Contains(operations, nameof(StrangeOperation));
            CollectionAssert.Contains(operations, """CREATE UNIQUE INDEX ux_name ON "Thing" ("Name");""");
        }
        finally
        {
            DescribingDialect.Answer = null;
        }
    }

    /// <summary>
    /// The table of operation types is complete, and holds nothing that is not there: an
    /// assembly that gains an operation type fails this before a consumer's migration meets it.
    /// </summary>
    [TestMethod]
    public void Every_operation_type_of_ef_core_and_sqlite_is_known()
    {
        var found = new[]
            {
                // Npgsql's and SQL Server's own types are their packages' dialects' to know
                // (#116), and held there. SQLite has no package, and no type of its own.
                typeof(MigrationOperation).Assembly,
                typeof(SqliteDbContextOptionsBuilder).Assembly,
            }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsAbstract && typeof(MigrationOperation).IsAssignableFrom(type))
            .Select(type => type.FullName!)
            .Order(StringComparer.Ordinal)
            .ToList();

        var known = BaseChanges.Known.Order(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(
            found, known,
            $"Not in the table: {string.Join(", ", found.Except(known))}. In the table and in no assembly: {string.Join(", ", known.Except(found))}.");
    }

    // ---- an alter that is written as a drop and an add ------------------------------------------------------

    private static AlterColumnOperation Alter(Action<AlterColumnOperation>? now = null, Action<AddColumnOperation>? before = null, string column = "Name")
    {
        var old = new AddColumnOperation { ClrType = typeof(string), IsNullable = false };
        before?.Invoke(old);
        var alter = new AlterColumnOperation { Table = "Thing", Name = column, ClrType = typeof(string), IsNullable = false, OldColumn = old };
        now?.Invoke(alter);
        return alter;
    }

    public static IEnumerable<object?[]> Alterations =>
    [
        [Provider.Npgsql, "becomes computed", Alter(now: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; }), null],
        [Provider.Npgsql, "stops being computed", Alter(before: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; }), null],
        [Provider.Npgsql, "computed otherwise", Alter(now: a => { a.ComputedColumnSql = "'y'"; a.IsStored = true; }, before: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; }), null],
        [Provider.Npgsql, "computed the same", Alter(now: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; a.IsNullable = true; }, before: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; }), ColumnAlteration.BecomesNullable],
        [Provider.Npgsql, "another type", Alter(now: a => a.ColumnType = "character varying(50)"), ColumnAlteration.Type],
        [Provider.Npgsql, "nullable", Alter(now: a => a.IsNullable = true), ColumnAlteration.BecomesNullable],
        [Provider.Npgsql, "required", Alter(before: a => a.IsNullable = true), ColumnAlteration.BecomesRequired],
        [Provider.Npgsql, "a default and a comment", Alter(now: a => { a.DefaultValue = "x"; a.Comment = "c"; }), ColumnAlteration.Default | ColumnAlteration.Other],
        [Provider.Npgsql, "a default", Alter(now: a => a.DefaultValue = "x"), ColumnAlteration.Default],
        [Provider.Npgsql, "a default by SQL", Alter(now: a => a.DefaultValueSql = "'x'"), ColumnAlteration.Default],
        [Provider.Npgsql, "a comment", Alter(now: a => a.Comment = "c"), ColumnAlteration.Other],
        [Provider.Npgsql, "a collation", Alter(now: a => a.Collation = "C"), ColumnAlteration.Collation],

        [Provider.SqlServer, "becomes computed", Alter(now: a => a.ComputedColumnSql = "'x'"), null],
        [Provider.SqlServer, "stops being computed", Alter(before: a => a.ComputedColumnSql = "'x'"), null],
        [Provider.SqlServer, "computed otherwise", Alter(now: a => a.ComputedColumnSql = "'y'", before: a => a.ComputedColumnSql = "'x'"), null],
        [Provider.SqlServer, "persisted", Alter(now: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; }, before: a => a.ComputedColumnSql = "'x'"), null],
        [Provider.SqlServer, "no longer persisted", Alter(now: a => a.ComputedColumnSql = "'x'", before: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; }), null],
        [Provider.SqlServer, "another type", Alter(now: a => a.ColumnType = "nvarchar(50)"), ColumnAlteration.Type],
        [Provider.SqlServer, "nullable", Alter(now: a => a.IsNullable = true), ColumnAlteration.BecomesNullable],
        [Provider.SqlServer, "required", Alter(before: a => a.IsNullable = true), ColumnAlteration.BecomesRequired],
        [Provider.SqlServer, "a default and a comment", Alter(now: a => { a.DefaultValue = "x"; a.Comment = "c"; }), ColumnAlteration.Default | ColumnAlteration.Other],
        [Provider.SqlServer, "a default", Alter(now: a => a.DefaultValue = "x"), ColumnAlteration.Default],
        [Provider.SqlServer, "a comment", Alter(now: a => a.Comment = "c"), ColumnAlteration.Other],
        [Provider.SqlServer, "a collation", Alter(now: a => a.Collation = "Latin1_General_CI_AS"), ColumnAlteration.Collation],
    ];

    /// <summary>
    /// The kernel's own dialect, which a context wired with the kernel alone has, reads a change
    /// of a column's computation, and of whether a computed column is stored, as a dropped
    /// column. That is a default and no provider's rule (decided 2026-12-04 with #377): the
    /// cautious reading for a provider nobody measured, since a column said to be dropped where
    /// the provider alters it in place costs a migration that fails or a rebuild, and a column
    /// said to be altered where the provider drops it can cost the object without an error.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What it is measured against: the generators of Npgsql and SQL Server, each on a context
    /// wired with the kernel alone. For these rows the reading is a dropped column exactly where
    /// the generator writes <c>DROP COLUMN</c>, and every other alter is an altered column that
    /// says what was altered. The third provider the tests have, SQLite, replaces the column
    /// too, by rebuilding the table (<see cref="The_kernel_takes_for_a_rebuild_what_sqlites_generator_rebuilds_for" />).
    /// </para>
    /// <para>
    /// It is not those providers' whole rule. Npgsql drops the column for a generated
    /// <c>tsvector</c> as well and SQL Server for a <c>json</c> column that becomes another
    /// type, which no row here has: each package's dialect says its generator's rule itself and
    /// is held against it by itself (<c>NpgsqlOperationEffectTests</c>,
    /// <c>SqlServerOperationEffectTests</c>).
    /// </para>
    /// </remarks>
    [TestMethod, DynamicData(nameof(Alterations))]
    public void The_kernels_reading_of_a_changed_computation_is_what_the_measured_generators_write(Provider provider, string what, AlterColumnOperation operation, ColumnAlteration? altered)
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Bare>(provider);

        // Asked first, as the planner asks at diff time: Npgsql's generator rewrites the operation
        // it is handed (it turns the tsvector annotations into a computation), and asked afterwards
        // the kernel would be reading the generator's answer.
        var change = ((OperationEffect.Changes)context.GetService<ISchemaDialect>().EffectOf(operation)).List.Single();

        var sql = string.Join("\n", context.GetService<IMigrationsSqlGenerator>()
            .Generate([operation], context.GetService<IDesignTimeModel>().Model)
            .Select(command => command.CommandText));

        Assert.AreEqual(sql.Contains("DROP COLUMN", StringComparison.Ordinal), change is BaseChange.ColumnDropped, $"{what}:\n{sql}");
        Assert.AreEqual(altered, (change as BaseChange.ColumnAltered)?.What, what);
    }

    /// <summary>The premise of the rows above: the generators do write a drop for some, and for others not.</summary>
    [TestMethod]
    public void Some_of_the_rows_are_written_as_a_dropped_column_and_some_are_not()
    {
        var dropped = Alterations.Count(row => row[3] is null);

        Assert.AreEqual(8, dropped);
        Assert.AreEqual(16, Alterations.Count() - dropped);
    }

    /// <summary>
    /// The same through the planner, on a context wired with the kernel alone: a contributor for
    /// a database whose package the context does not have. Both models declare the index and
    /// neither changes it. EF Core makes its column a computed one, which Npgsql and SQL Server
    /// write as a drop and an add, and PostgreSQL drops the index with the column without a
    /// word. The contributor hears of a drop, answers that the index is lost, and it is created
    /// again after the column is back. Heard as an alteration, which this contributor answers as
    /// leaving the index alone, the migration ended with the alter and the index was gone.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void An_alter_written_as_drop_and_add_is_a_dropped_column_to_what_reads_it(Provider provider)
    {
        using var from = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(provider);
        using var to = SchemaOperationPlannerTests.Context<PlanModels.GuardedComputed>(provider);
        var guard = (TestGuardContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;

        var operations = SchemaOperationPlannerTests.Describe(
            to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));

        Assert.AreEqual(nameof(AlterColumnOperation), operations[0]);
        Assert.AreEqual(2, operations.Count, string.Join(" | ", operations));
        StringAssert.StartsWith(operations[1], "CREATE UNIQUE INDEX");
        Assert.IsInstanceOfType<BaseChange.ColumnDropped>(guard.Asked.Single());
    }

    // ---- SQLite, where a table is rebuilt -------------------------------------------------------------------

    public static IEnumerable<object[]> SqliteOperations =>
    [
        [new AlterColumnOperation { Table = "Thing", Name = "Name", ClrType = typeof(string), MaxLength = 50, OldColumn = new AddColumnOperation { ClrType = typeof(string) } }],
        [new DropColumnOperation { Table = "Thing", Name = "Name" }],
        [new AddColumnOperation { Table = "Thing", Name = "Extra", ClrType = typeof(int) }],
        [new AddColumnOperation { Table = "Thing", Name = "Extra", ClrType = typeof(int), ComputedColumnSql = "Id + 1", IsStored = true }],
        [new AddColumnOperation { Table = "Thing", Name = "Extra", ClrType = typeof(int), ComputedColumnSql = "Id + 1", IsStored = false }],
        [new CreateTableOperation { Name = "Other", Columns = { new AddColumnOperation { Table = "Other", Name = "Id", ClrType = typeof(int) } } }],
        [new RenameColumnOperation { Table = "Thing", Name = "Name", NewName = "Title" }],
        [new RenameTableOperation { Name = "Thing", NewName = "Things" }],
        [new AddForeignKeyOperation { Table = "Thing", Name = "FK", Columns = ["Id"], PrincipalTable = "Thing", PrincipalColumns = ["Id"] }],
        [new DropForeignKeyOperation { Table = "Thing", Name = "FK" }],
        [new AddPrimaryKeyOperation { Table = "Thing", Name = "PK", Columns = ["Id"] }],
        [new DropPrimaryKeyOperation { Table = "Thing", Name = "PK" }],
        [new AddUniqueConstraintOperation { Table = "Thing", Name = "AK", Columns = ["Name"] }],
        [new DropUniqueConstraintOperation { Table = "Thing", Name = "AK" }],
        [new AddCheckConstraintOperation { Table = "Thing", Name = "CK", Sql = "Id > 0" }],
        [new DropCheckConstraintOperation { Table = "Thing", Name = "CK" }],
        [new CreateIndexOperation { Table = "Thing", Name = "IX", Columns = ["Name"] }],
        [new DropIndexOperation { Table = "Thing", Name = "IX" }],
        [new AlterTableOperation { Name = "Thing", Comment = "c" }],
    ];

    /// <summary>
    /// Which operations SQLite rebuilds a table for is the provider's rule, and the kernel keeps a
    /// copy of it. Here the provider's own generator is asked: it writes the rebuild through a
    /// table named <c>ef_temp_…</c>.
    /// </summary>
    [TestMethod, DynamicData(nameof(SqliteOperations))]
    public void The_kernel_takes_for_a_rebuild_what_sqlites_generator_rebuilds_for(MigrationOperation operation)
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Bare>(Provider.Sqlite);
        var sql = string.Join("\n", context.GetService<IMigrationsSqlGenerator>()
            .Generate([operation], context.GetService<IDesignTimeModel>().Model)
            .Select(command => command.CommandText));

        Assert.AreEqual(sql.Contains("ef_temp_", StringComparison.Ordinal), BaseChanges.RebuiltOnSqlite(operation) is not null, $"{operation.GetType().Name}:\n{sql}");
    }

    /// <summary>
    /// The failure itself, on a live database. Both models declare the index and neither changes
    /// it. EF Core alters a column, and SQLite's provider creates the table again without the
    /// index.
    /// </summary>
    /// <remarks>
    /// The planner sees it: the contributor is asked about the rebuild and answers that the index
    /// is lost, so it has to be created again. But SQLite's generator moves a rebuild to the end
    /// of the migration, behind every statement that follows the operation, so the create would
    /// run while the index is still there, or, under a name that is free, on the table the rebuild
    /// drops (#145). The diff is refused, with the declaration and the table named, and nothing
    /// reaches the database. Placing the create after the rebuild is the generator decorator's
    /// work (plan, section 3.12; #115), and this test changes with it: the index is then there
    /// afterwards.
    /// </remarks>
    [TestMethod]
    public void On_sqlite_an_index_lost_to_a_rebuild_is_refused_at_the_diff()
    {
        var file = Path.Combine(Path.GetTempPath(), $"schemakit-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={file};Pooling=False";
        try
        {
            using (var before = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(Provider.Sqlite, connection: connection))
            {
                before.Database.EnsureCreated();
                CollectionAssert.Contains(Indexes(before), "ux_name", "EnsureCreated() creates the declared index.");
            }

            using var from = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(Provider.Sqlite, connection: connection);
            using var to = SchemaOperationPlannerTests.Context<PlanModels.GuardedOptional>(Provider.Sqlite, connection: connection);
            var guard = (TestGuardContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;
            var differ = to.GetService<IMigrationsModelDiffer>();

            var refused = Assert.ThrowsExactly<InvalidOperationException>(
                () => differ.GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));

            StringAssert.Contains(refused.Message, "Thing declares Test.Guard unique 'ux_name', which this migration has to create on the table");
            StringAssert.Contains(refused.Message, "SQLite's provider writes as a rebuild");
            Assert.IsTrue(guard.Asked.OfType<BaseChange.TableRebuilt>().Any(), "The contributor is asked about the rebuild.");
            Assert.ThrowsExactly<InvalidOperationException>(() => differ.HasDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));
            CollectionAssert.Contains(Indexes(to), "ux_name", "Nothing reached the database.");

            // The same two models on a provider that alters the column in place: no rebuild, and
            // nothing to refuse.
            using var onPostgres = SchemaOperationPlannerTests.Context<PlanModels.GuardedOptional>();
            using var fromPostgres = SchemaOperationPlannerTests.Context<PlanModels.Guarded>();
            CollectionAssert.AreEqual(
                new[] { nameof(AlterColumnOperation) },
                SchemaOperationPlannerTests.Describe(onPostgres.GetService<IMigrationsModelDiffer>().GetDifferences(
                    SchemaOperationPlannerTests.Model(fromPostgres), SchemaOperationPlannerTests.Model(onPostgres))));
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static List<string> Indexes(DbContext context)
        => [.. context.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'index' AND tbl_name = 'Thing'")];
}

/// <summary>Which tables an object is on, one answer for every rule that asks (#341).</summary>
[TestClass]
public sealed class TablesOfTests
{
    private sealed record OnATable(TableRef Table, ValueList<Dependency> Dependencies) : ISchemaDescriptor
    {
        public SchemaScope Scope => new SchemaScope.Table(Table);

        public QualifiedName Name => new(null, Table.Name);

        public ISchemaDescriptor WithName(QualifiedName name) => this;
    }

    /// <summary>
    /// An object scoped to a table that reads no column of it, a trigger that calls a function and
    /// nothing else, is on that table: the planner read the dependencies alone for the refusals of
    /// #105 and #145, and such an object escaped both.
    /// </summary>
    [TestMethod]
    public void An_object_is_on_the_table_it_is_scoped_to_and_on_every_table_it_reads()
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>();
        var dialect = context.GetService<ISchemaDialect>();
        var thing = new TableRef(null, dialect.Identifier("Thing"));
        var other = new TableRef(null, dialect.Identifier("Other"));

        CollectionAssert.AreEqual(new[] { thing }, BaseChanges.TablesOf(new OnATable(thing, [])).ToList(), "the scope alone");
        CollectionAssert.AreEqual(new[] { thing, other }, BaseChanges.TablesOf(new OnATable(thing, [new Dependency.Column(thing, dialect.Identifier("Name")), new Dependency.WholeTable(other)])).ToList(), "the scope and what it reads, each once");
    }
}
