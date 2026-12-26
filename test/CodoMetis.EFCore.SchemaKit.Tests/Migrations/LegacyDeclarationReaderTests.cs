using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>An earlier package's format, for the tests: the annotation's value is the column of a unique guard named <c>ux_animal</c>.</summary>
public sealed class OldGuardReader : LegacyDeclarationReader<TestGuard>
{
    public const string Name = "Old:Guard";

    public override string Annotation => Name;

    protected override IEnumerable<TestGuard> Read(IReadOnlyEntityType entityType, string value)
        => [new TestGuard.Unique([new GuardKey(value)]) { Name = "ux_animal" }];
}

/// <summary>A second class for the same annotation, as two packages that both took over from one earlier package would bring.</summary>
public sealed class AnotherOldGuardReader : LegacyDeclarationReader<TestGuard>
{
    public override string Annotation => OldGuardReader.Name;

    protected override IEnumerable<TestGuard> Read(IReadOnlyEntityType entityType, string value)
        => [new TestGuard.Unique([new GuardKey(value)]) { Name = "ux_animal" }];
}

public sealed class NullReader : LegacyDeclarationReader<TestGuard>
{
    public override string Annotation => OldGuardReader.Name;

    protected override IEnumerable<TestGuard> Read(IReadOnlyEntityType entityType, string value) => null!;
}

public sealed class ReaderOfNulls : LegacyDeclarationReader<TestGuard>
{
    public override string Annotation => OldGuardReader.Name;

    protected override IEnumerable<TestGuard> Read(IReadOnlyEntityType entityType, string value) => [null!];
}

/// <summary>A declaration no contributor of the tests' contexts renders.</summary>
public sealed record Orphan : ISchemaDeclaration<Orphan>
{
    public static string OwnerId => "Test.Orphan";

    public string Owner => OwnerId;

    public string? Name => "orphan";

    public string Kind => "orphan";

    public int Epoch => 1;

    public void Write(SchemaJsonWriter writer)
    {
    }

    public static Orphan Read(SchemaDeclarationHeader header, SchemaJsonReader reader) => new();
}

public sealed class OrphanReader : LegacyDeclarationReader<Orphan>
{
    public override string Annotation => OldGuardReader.Name;

    protected override IEnumerable<Orphan> Read(IReadOnlyEntityType entityType, string value) => [new Orphan()];
}

public static class LegacyModels
{
    /// <summary>The guard as the earlier package stored it.</summary>
    public sealed class InTheOldFormat : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Animal>().HasAnnotation(OldGuardReader.Name, "Name");
    }

    /// <summary>The same guard, declared.</summary>
    public sealed class Declared : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Animal>().Metadata.Declare([new TestGuard.Unique([new GuardKey("Name")]) { Name = "ux_animal" }]);
    }

    public sealed class Undeclared : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Animal>();
    }

    /// <summary>The same with the guard's drop confirmed (#479).</summary>
    public sealed class LetGo : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Animal>().AcknowledgeLegacyDrop("ux_animal");
    }

    public sealed class WithAValueThatIsNoText : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Animal>().HasAnnotation(OldGuardReader.Name, 3);
    }
}

/// <summary>
/// The seam a package reads an earlier package's annotations through (#92): asked of every model
/// that is not the context's own, refused in that one, and never an object left out.
/// </summary>
[TestClass]
public sealed class LegacyDeclarationReaderTests
{
    private static void WithTheReader(IServiceCollection services) => services.AddLegacyDeclarationReader<OldGuardReader>();

    private static void WithTheNullReader(IServiceCollection services) => services.AddLegacyDeclarationReader<NullReader>();

    private static void WithTheReaderOfNulls(IServiceCollection services) => services.AddLegacyDeclarationReader<ReaderOfNulls>();

    private static void WithTheOrphanReader(IServiceCollection services) => services.AddLegacyDeclarationReader<OrphanReader>();

    private static List<string> Diff<TFrom, TTo>(Action<IServiceCollection>? more)
        where TFrom : IPlanModel
        where TTo : IPlanModel
    {
        using var from = SchemaOperationPlannerTests.Context<TFrom>(more: more);
        using var to = SchemaOperationPlannerTests.Context<TTo>(more: more);
        return SchemaOperationPlannerTests.Describe(
            to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));
    }

    [TestMethod]
    public void What_the_old_format_holds_and_the_model_declares_is_the_same_object()
        => CollectionAssert.AreEqual(Array.Empty<string>(), Diff<LegacyModels.InTheOldFormat, LegacyModels.Declared>(WithTheReader));

    /// <summary>The control: without the reader the annotation is nobody's, and the object is created as if it were not there.</summary>
    [TestMethod]
    public void Without_its_reader_the_old_format_is_not_seen()
        => Assert.HasCount(1, Diff<LegacyModels.InTheOldFormat, LegacyModels.Declared>(more: null));

    [TestMethod]
    public void What_the_old_format_holds_and_the_model_lets_go_is_dropped()
    {
        var statements = Diff<LegacyModels.InTheOldFormat, LegacyModels.LetGo>(WithTheReader);

        Assert.HasCount(1, statements);
        StringAssert.Contains(statements[0], "DROP");
        StringAssert.Contains(statements[0], "ux_animal");
    }

    [TestMethod]
    public void The_old_format_in_the_contexts_own_model_is_refused()
    {
        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => Diff<LegacyModels.Undeclared, LegacyModels.InTheOldFormat>(WithTheReader));

        StringAssert.Contains(refused.Message, "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal carries the annotation 'Old:Guard' in the context's own model");
    }

    /// <summary>
    /// Where a model stands in a diff does not say whose it is. EF Core asks for Down as the diff
    /// from the model to the snapshot whenever Up holds anything, and <c>migrations remove</c>
    /// compares two snapshots (#98). The old format where a diff ends is then a snapshot's, and is
    /// read like the one a diff starts from.
    /// </summary>
    [TestMethod]
    public void The_old_format_in_a_snapshot_is_read_wherever_the_snapshot_stands()
    {
        using var snapshot = SchemaOperationPlannerTests.Context<LegacyModels.InTheOldFormat>(more: WithTheReader);
        using var declared = SchemaOperationPlannerTests.Context<LegacyModels.Declared>(more: WithTheReader);
        using var undeclared = SchemaOperationPlannerTests.Context<LegacyModels.Undeclared>(more: WithTheReader);
        var old = SchemaOperationPlannerTests.Model(snapshot);

        // Down of the move itself: the model declares what the snapshot holds.
        var differ = declared.GetService<IMigrationsModelDiffer>();
        Assert.AreEqual(0, differ.GetDifferences(SchemaOperationPlannerTests.Model(declared), old).Count);

        // Down of a migration that dropped the object: it is created again, from the old format.
        var down = SchemaOperationPlannerTests.Describe(
            undeclared.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(undeclared), old));
        Assert.HasCount(1, down);
        StringAssert.Contains(down[0], "CREATE UNIQUE INDEX ux_animal");

        // migrations remove: neither model is the context's.
        Assert.IsFalse(differ.HasDifferences(old, old));
    }

    [TestMethod]
    public void A_value_that_is_no_text_is_refused_and_not_skipped()
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<LegacyModels.WithAValueThatIsNoText, LegacyModels.Undeclared>(WithTheReader));

        StringAssert.Contains(refused.Message, "with a value of type Int32");
    }

    [TestMethod]
    public void A_reader_that_returns_null_is_refused()
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<LegacyModels.InTheOldFormat, LegacyModels.Undeclared>(WithTheNullReader));
        StringAssert.Contains(refused.Message, "NullReader'.Read returned null");

        refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<LegacyModels.InTheOldFormat, LegacyModels.Undeclared>(WithTheReaderOfNulls));
        StringAssert.Contains(refused.Message, "ReaderOfNulls'.Read returned null");
    }

    [TestMethod]
    public void A_reader_whose_declaration_has_no_contributor_is_refused()
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<LegacyModels.InTheOldFormat, LegacyModels.Undeclared>(WithTheOrphanReader));

        StringAssert.Contains(refused.Message, "Animal carries a declaration of 'Test.Orphan', and no contributor with that owner is registered");
    }

    [TestMethod]
    public void A_class_that_is_no_reader_is_refused_where_it_is_added()
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => new ServiceCollection().AddLegacyDeclarationReader<Animal>());

        StringAssert.Contains(refused.Message, "does not derive from LegacyDeclarationReader<TDeclaration>");
    }

    [TestMethod]
    public void A_reader_added_twice_is_asked_once()
    {
        // Asked twice, the object would be in the source twice and dropped twice.
        static void Twice(IServiceCollection services) => services.AddLegacyDeclarationReader<OldGuardReader>().AddLegacyDeclarationReader<OldGuardReader>();

        Assert.HasCount(1, Diff<LegacyModels.InTheOldFormat, LegacyModels.LetGo>(Twice));
    }

    /// <summary>
    /// Two classes for one annotation are both kept, and each reads the object out of the
    /// snapshot. One copy pairs with the model's declaration; the other was dropped, by a migration
    /// to the model that declares it, and the diff after that was empty (#108).
    /// </summary>
    [TestMethod]
    public void Two_readers_of_one_annotation_are_refused()
    {
        static void Both(IServiceCollection services) => services.AddLegacyDeclarationReader<OldGuardReader>().AddLegacyDeclarationReader<AnotherOldGuardReader>();

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<LegacyModels.InTheOldFormat, LegacyModels.Declared>(Both));

        StringAssert.Contains(refused.Message, "Two readers read the annotation 'Old:Guard'");
        StringAssert.Contains(refused.Message, typeof(OldGuardReader).FullName!);
        StringAssert.Contains(refused.Message, typeof(AnotherOldGuardReader).FullName!);
    }

    /// <summary>The registration is wrong whatever the models hold: it is refused before a snapshot with the annotation comes along.</summary>
    [TestMethod]
    public void Two_readers_of_one_annotation_are_refused_where_no_model_holds_it()
    {
        static void Both(IServiceCollection services) => services.AddLegacyDeclarationReader<OldGuardReader>().AddLegacyDeclarationReader<AnotherOldGuardReader>();

        Assert.ThrowsExactly<InvalidOperationException>(() => Diff<LegacyModels.Undeclared, LegacyModels.Undeclared>(Both));
    }
}
