using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Tests.Declarations;

public sealed class SnapshotContext(DbContextOptions<SnapshotContext> options) : DbContext(options)
{
    public static readonly TestGuard[] Declared =
    [
        new TestGuard.Unique([new GuardKey("Name", Descending: true)])
        {
            Name = "ux \"quoted\" \\ name",
            NullsDistinct = false,
            Include = ["Id"],
            // With what the runtime's own encoders escape and the stored form writes as itself: a
            // control character on each side of U+0020, a line separator, a code point no Unicode version has
            // assigned, one that .NET 10 was the first to know, and one outside the BMP.
            Where = new GuardFilter("{Name} <> 'it''s' AND {Id} > 0\n-- a second line \u0001\u007F\u2028\u0378\uA7DB\U0001F600"),
            Concurrently = true,
        },
        new TestGuard.Unique([new GuardKey("Id")]) { FillFactor = 0 },
        // Epoch 1, the one this version resolves: scaffolding the snapshot runs the planner, which
        // refuses any other. That another epoch survives the stored form is DeclarationCodecTests'.
        new TestGuard.Trigger("Name"),
    ];

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Thing>().Metadata.Declare(Declared);
}

/// <summary>A model with declarations of its own (#443) beside one on an entity type.</summary>
public sealed class ModelSnapshotContext(DbContextOptions<ModelSnapshotContext> options) : DbContext(options)
{
    public static readonly TestModelObject[] Declared =
    [
        new TestModelObject.Function(["integer", "text"], "text")
        {
            Schema = "audit \"quoted\" \\ schema",
            Name = "touch",
            // With what the runtime's own encoders escape and the stored form writes as itself, as above.
            Body = SqlTemplate.Raw("SELECT 'it''s'\n-- a second line \u0001\u007F\u2028\u0378\uA7DB\U0001F600"),
            Replace = true,
        },
        // The same name in another schema, in none, and with another signature: four declarations.
        new TestModelObject.Function(["integer", "text"], "text") { Schema = "billing", Name = "touch" },
        new TestModelObject.Function(["integer", "text"], "text") { Name = "touch" },
        new TestModelObject.Function([], "text") { Name = "touch" },
        new TestModelObject.Collation("de-u-co-phonebk") { Schema = "audit", Name = "german" },
        // Without a name: under the key of what it says.
        new TestModelObject.Collation("und-u-ks-level2"),
    ];

    public static readonly TestGuard OnTheEntityType = new TestGuard.Trigger("Name") { Name = "touch" };

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Thing>().Metadata.Declare([OnTheEntityType]);
        modelBuilder.Model.Declare(Declared);
    }
}

public sealed class SequenceSnapshotContext(DbContextOptions<SequenceSnapshotContext> options) : DbContext(options)
{
    /// <summary>Each end of a <c>long</c>, zero, the first number past each end of an <c>int</c>, and bounds that are not said.</summary>
    public static readonly TestSequence[] Declared =
    [
        new(long.MinValue, long.MaxValue) { Name = "seq_ends", MinValue = long.MinValue, MaxValue = long.MaxValue },
        new(0, 0) { Name = "seq_zero", MinValue = 0, MaxValue = 0 },
        new(int.MaxValue + 1L, int.MinValue - 1L) { Name = "seq_past_int", MinValue = int.MinValue - 1L, MaxValue = int.MaxValue + 1L },
        new(1, 1) { Name = "seq_unbounded" },
    ];

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Thing>().Metadata.Declare(Declared);
}

/// <summary>
/// What a consumer's next diff reads is not the model but the model snapshot. So the round trip
/// that counts goes through one (<see cref="Snapshots" />), and the declarations are read from the
/// model it builds.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SnapshotRoundTripTests
{
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Declarations_read_from_a_compiled_snapshot_are_the_values_that_were_declared(Provider provider)
    {
        // The contributor is what a package that declares brings: scaffolding runs the planner, and a
        // declaration nothing renders is refused there.
        var builder = new DbContextOptionsBuilder<SnapshotContext>().UseProvider(provider);
        ServicesExtension.Add(builder, "guards", services => services.AddSchemaContributor<TestGuardContributor>());
        using var context = new SnapshotContext(builder.UseSchemaKit().Options);
        var declared = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Thing))!;

        var (model, code) = Snapshots.Of(context);
        var snapshot = model.FindEntityType(typeof(Thing).FullName!)!;

        CollectionAssert.AreEquivalent(SnapshotContext.Declared, declared.GetDeclarations<TestGuard>().ToList());
        CollectionAssert.AreEqual(declared.GetDeclarations<TestGuard>().ToList(), snapshot.GetDeclarations<TestGuard>().ToList(), code);

        // One HasAnnotation per declaration, under the key the model has.
        foreach (var annotation in declared.GetAnnotations().Where(a => a.Name.StartsWith("CodoMetis:Test.Guard:", StringComparison.Ordinal)))
        {
            StringAssert.Contains(code, $"HasAnnotation(\"{annotation.Name}\"", code);
            Assert.AreEqual(annotation.Value, snapshot.FindAnnotation(annotation.Name)?.Value);
        }
        Assert.AreEqual(3, snapshot.GetAnnotations().Count(a => a.Name.StartsWith("CodoMetis:Test.Guard:", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The same for the model's own declarations (#443): a snapshot carries a model's annotations
    /// as it carries an entity type's, on every provider. The snapshot is written by the code
    /// generator alone: the model declares two overloads of one function, which the diff refuses
    /// (#445), and the stored form of each is still what a snapshot has to carry.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Declarations_of_the_model_read_from_a_compiled_snapshot_are_the_values_that_were_declared(Provider provider)
    {
        var builder = new DbContextOptionsBuilder<ModelSnapshotContext>().UseProvider(provider);
        ServicesExtension.Add(builder, "model", services => services.AddSchemaContributor<TestGuardContributor>().AddSchemaContributor<TestModelObjectContributor>());
        using var context = new ModelSnapshotContext(builder.UseSchemaKit().Options);
        var declared = context.GetService<IDesignTimeModel>().Model;

        var (snapshot, code) = Snapshots.Written(context);

        CollectionAssert.AreEquivalent(ModelSnapshotContext.Declared, declared.GetDeclarations<TestModelObject>().ToList());
        CollectionAssert.AreEqual(declared.GetDeclarations<TestModelObject>().ToList(), snapshot.GetDeclarations<TestModelObject>().ToList(), code);

        // One HasAnnotation per declaration, on the model builder and under the key the model has.
        var stored = declared.GetAnnotations().Where(a => a.Name.StartsWith("CodoMetis:Test.Model:", StringComparison.Ordinal)).ToList();
        Assert.AreEqual(6, stored.Count);
        var onTheModel = code[..code.IndexOf("modelBuilder.Entity(", StringComparison.Ordinal)];
        foreach (var annotation in stored)
        {
            StringAssert.Contains(onTheModel, $".HasAnnotation(\"{annotation.Name}\"", code);
            Assert.AreEqual(annotation.Value, snapshot.FindAnnotation(annotation.Name)?.Value);
        }
        Assert.AreEqual(6, snapshot.GetAnnotations().Count(a => a.Name.StartsWith("CodoMetis:Test.Model:", StringComparison.Ordinal)));

        // And the declaration on the entity type is where it was, under the key it had before the model had any.
        var thing = snapshot.FindEntityType(typeof(Thing).FullName!)!;
        Assert.AreEqual(ModelSnapshotContext.OnTheEntityType, thing.GetDeclarations<TestGuard>().Single());
        Assert.AreEqual("CodoMetis:Test.Guard:be58e9655e135471", thing.GetAnnotations().Single(a => a.Name.StartsWith("CodoMetis:Test.", StringComparison.Ordinal)).Name);
        Assert.AreEqual(0, thing.GetAnnotations().Count(a => a.Name.StartsWith("CodoMetis:Test.Model:", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A whole number of 64 bits goes into the snapshot's C# inside a string literal and comes
    /// out of the compiled snapshot as the number it was, at each end of the type too.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Numbers_of_64_bits_read_from_a_compiled_snapshot_are_the_numbers_that_were_declared(Provider provider)
    {
        var builder = new DbContextOptionsBuilder<SequenceSnapshotContext>().UseProvider(provider);
        ServicesExtension.Add(builder, "sequences", services => services.AddSchemaContributor<TestSequenceContributor>());
        using var context = new SequenceSnapshotContext(builder.UseSchemaKit().Options);
        var declared = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Thing))!;

        var (model, code) = Snapshots.Of(context);
        var snapshot = model.FindEntityType(typeof(Thing).FullName!)!;

        CollectionAssert.AreEquivalent(SequenceSnapshotContext.Declared, declared.GetDeclarations<TestSequence>().ToList());
        CollectionAssert.AreEqual(declared.GetDeclarations<TestSequence>().ToList(), snapshot.GetDeclarations<TestSequence>().ToList(), code);

        var ends = snapshot.FindDeclaration<TestSequence>("seq_ends")!;
        Assert.AreEqual(long.MinValue, ends.Start);
        Assert.AreEqual(long.MaxValue, ends.Increment);
        Assert.AreEqual(long.MinValue, ends.MinValue);
        Assert.AreEqual(long.MaxValue, ends.MaxValue);
        Assert.IsNull(snapshot.FindDeclaration<TestSequence>("seq_unbounded")!.MaxValue);

        // The digits are in the snapshot's code as they are in the stored value.
        StringAssert.Contains(code, "-9223372036854775808", code);
        StringAssert.Contains(code, "9223372036854775807", code);
        StringAssert.Contains(code, "-2147483649", code);

        foreach (var annotation in declared.GetAnnotations().Where(a => a.Name.StartsWith("CodoMetis:Test.Sequence:", StringComparison.Ordinal)))
        {
            StringAssert.Contains(code, $"HasAnnotation(\"{annotation.Name}\"", code);
            Assert.AreEqual(annotation.Value, snapshot.FindAnnotation(annotation.Name)?.Value);
        }
        Assert.AreEqual(4, snapshot.GetAnnotations().Count(a => a.Name.StartsWith("CodoMetis:Test.Sequence:", StringComparison.Ordinal)));
    }
}
