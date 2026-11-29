using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

public enum LatchState { Open, Closed }

public enum LatchSize : byte { Small, Large }

public readonly record struct LatchRank(LatchState Value);

public sealed class Latch
{
    public int Id { get; set; }
    public LatchState State { get; set; }
    public LatchSize Size { get; set; }
    public LatchRank Rank { get; set; }
}

public sealed class LatchContext(DbContextOptions<LatchContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Latch>().Property(x => x.Rank).HasConversion(new ValueConverter<LatchRank, LatchState>(rank => rank.Value, state => new LatchRank(state)));
}

/// <summary>
/// What the model says of a value, asked of the facts themselves and on each provider: the
/// translator's own tests reach them only through a lambda it has not refused.
/// </summary>
[TestClass]
public sealed class ModelFactsTests
{
    /// <summary>
    /// A number is made the property's enum before the mapping writes it, and
    /// <c>Enum.ToObject</c> takes any integer and keeps its low bits: 4294967297 came out as the
    /// enum that 1 is, and 300 as the <c>byte</c> 44 (issue 299). The facts have no literal for
    /// a number the enum's type cannot hold. The translator refuses the comparison where it is
    /// written, so this is the second line: a number that arrives all the same is not cut.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_number_the_enums_type_cannot_hold_has_no_literal(Provider provider)
    {
        using var context = new LatchContext(new DbContextOptionsBuilder<LatchContext>().UseProvider(provider).UseSchemaKit().Options);
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Latch))!, mappings: null);

        Assert.IsNull(facts.Literal("State", 4294967297L));
        Assert.IsNull(facts.Literal("State", int.MaxValue + 1L));
        Assert.IsNull(facts.Literal("State", int.MinValue - 1L));
        Assert.IsNull(facts.Literal("Size", 300));
        Assert.IsNull(facts.Literal("Size", 256));
        Assert.IsNull(facts.Literal("Size", -1));
        Assert.IsNull(facts.StoredLiteral("Rank.Value", 4294967297L));

        // A number the type holds is the enum of that number, as before, at both ends of the type.
        Assert.AreEqual(facts.Literal("State", LatchState.Closed), facts.Literal("State", 1L));
        Assert.AreEqual(facts.Literal("State", (LatchState)int.MaxValue), facts.Literal("State", (long)int.MaxValue));
        Assert.AreEqual(facts.Literal("State", (LatchState)int.MinValue), facts.Literal("State", (long)int.MinValue));
        Assert.AreEqual(facts.Literal("Size", (LatchSize)255), facts.Literal("Size", 255));
        Assert.AreEqual(facts.Literal("Size", LatchSize.Small), facts.Literal("Size", 0));
        Assert.AreEqual(facts.StoredLiteral("Rank.Value", LatchState.Closed), facts.StoredLiteral("Rank.Value", 1L));
        Assert.IsNotNull(facts.Literal("State", 1L));
        Assert.IsNotNull(facts.StoredLiteral("Rank.Value", 1L));
        Assert.AreNotEqual(facts.Literal("Size", 44), facts.Literal("Size", (LatchSize)255));
    }
}
