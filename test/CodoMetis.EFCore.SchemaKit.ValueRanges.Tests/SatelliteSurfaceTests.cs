using System.Reflection;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.ValueRanges.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.ValueRanges.Tests;

/// <summary>
/// What SchemaKit's public surface gives a package that adds a typed <c>Overlaps</c> for another
/// library's ranges, and what it does not (#4, #257). Evidence for ValueRanges' satellite
/// (CaffeinatedCoder/CodoMetis.ValueRanges#540), measured from a project that has no more access
/// than that package will have.
/// </summary>
[TestClass]
public sealed class SatelliteSurfaceTests
{
    private static readonly PgSchema<Booking> Bookings = PgSchema.For<Booking>();

    private static readonly PgSchema<Closure> Closures = PgSchema.For<Closure>();

    /// <summary>
    /// After another element, a typed <c>Overlaps</c> is an extension method over the unchecked
    /// operator, and the declaration is the one a consumer writes with that operator: the same value,
    /// so the same key in a snapshot and no operation when a model moves from one form to the other.
    /// </summary>
    [TestMethod]
    public void A_typed_Overlaps_after_another_element_is_the_declaration_written_with_the_unchecked_operator()
    {
        Assert.AreEqual(
            Bookings.Exclusion(Bookings.Equal(x => x.RoomId).WithUncheckedOperator(x => x.During, "&&"), name: "ex"),
            Bookings.Exclusion(Bookings.Equal(x => x.RoomId).Overlaps(x => x.During), name: "ex"));

        Assert.AreEqual(
            Closures.Exclusion(Closures.Equal(x => x.RoomId).WithUncheckedOperator(x => x.Days, "&&"), name: "ex"),
            Closures.Exclusion(Closures.Equal(x => x.RoomId).Overlaps(x => x.Days), name: "ex"));

        // And it is the element SchemaKit's own typed form makes for a range of Npgsql's.
        var twin = PgSchema.For<NpgsqlBooking>();
        CollectionAssert.AreEqual(
            twin.Equal(x => x.RoomId).Overlaps(x => x.During).Elements.ToList(),
            Bookings.Equal(x => x.RoomId).Overlaps(x => x.During).Elements.ToList());
    }

    private static PgExclusion.Gist Records(string? name, params ExclusionElement[] elements) => new([.. elements]) { Name = name };

    private static ExclusionElement Column(string path, ExclusionOperator @operator) => new(new KeyTarget.Column(path), @operator);

    /// <summary>
    /// The elements begin with it too (#257): the factory has the unchecked operator, so a typed
    /// <c>Overlaps</c> that starts them is an extension method of the factory. The declaration
    /// is the one the records say, which is what a consumer wrote before the form existed: the
    /// same value, so the same key in a snapshot. The range alone and the range first.
    /// </summary>
    [TestMethod]
    public void A_typed_Overlaps_that_starts_the_elements_is_the_declaration_written_as_records()
    {
        var during = Column(nameof(Booking.During), ExclusionOperator.Overlaps);
        var days = Column(nameof(Closure.Days), ExclusionOperator.Overlaps);

        Assert.AreEqual(Records("ex", during), Bookings.Exclusion(Bookings.Overlaps(x => x.During), name: "ex"));
        Assert.AreEqual(Records("ex", days), Closures.Exclusion(Closures.Overlaps(x => x.Days), name: "ex"));
        Assert.AreEqual(
            Records(null, during, Column(nameof(Booking.RoomId), ExclusionOperator.Equal)),
            Bookings.Exclusion(Bookings.Overlaps(x => x.During).Equal(x => x.RoomId)));

        // The typed form is the unchecked operator, and nothing beside it.
        Assert.AreEqual(
            Bookings.Exclusion(Bookings.WithUncheckedOperator(x => x.During, "&&"), name: "ex"),
            Bookings.Exclusion(Bookings.Overlaps(x => x.During), name: "ex"));

        // And it is the element SchemaKit's own typed form makes for a range of Npgsql's.
        var twin = PgSchema.For<NpgsqlBooking>();
        CollectionAssert.AreEqual(
            twin.Overlaps(x => x.During).Equal(x => x.RoomId).Elements.ToList(),
            Bookings.Overlaps(x => x.During).Equal(x => x.RoomId).Elements.ToList());
    }

    /// <summary>
    /// What the factory gives a package for the start of the elements, and what it does not
    /// (decided with #257). It has one unchecked operator, a consumer's to call: no mark on it.
    /// Its typed <c>Overlaps</c> still takes Npgsql's ranges alone, so another library's range
    /// starts the elements through the unchecked operator and nothing else. And nothing outside
    /// SchemaKit makes the type the factory's <c>Exclusion</c> takes, or a draft: a package that
    /// could would pass the stages.
    /// </summary>
    [TestMethod]
    public void The_factory_starts_the_elements_with_an_operator_of_ones_own_and_hands_out_no_other_way()
    {
        var factory = typeof(PgSchema<>).GetMethods(BindingFlags.Public | BindingFlags.Instance);

        Assert.AreEqual(4, factory.Count(method => method.Name == "Overlaps"));
        Assert.IsTrue(factory.Where(method => method.Name == "Overlaps").All(method => method.GetParameters().Single().ParameterType.ToString().Contains("NpgsqlRange", StringComparison.Ordinal)));

        var starting = factory.Single(method => method.Name == "WithUncheckedOperator");
        var chained = typeof(ExclusionDraft<>).GetMethod("WithUncheckedOperator")!;

        Assert.AreEqual(typeof(ExclusionElements<>), starting.ReturnType.GetGenericTypeDefinition());
        CollectionAssert.AreEqual(
            chained.GetParameters().Select(parameter => $"{parameter.ParameterType.Name} {parameter.Name}").ToList(),
            starting.GetParameters().Select(parameter => $"{parameter.ParameterType.Name} {parameter.Name}").ToList());
        Assert.IsFalse(
            starting.GetCustomAttributesData().Concat(typeof(PgSchema<>).GetCustomAttributesData())
                .Any(attribute => attribute.AttributeType == typeof(System.Diagnostics.CodeAnalysis.ExperimentalAttribute)));

        Assert.AreEqual(0, typeof(ExclusionElements<>).GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length);
        Assert.AreEqual(0, typeof(ExclusionDraft<>).GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length);
    }

    /// <summary>
    /// A typed <c>Overlaps</c> cannot be handed "=", and the unchecked operator it is written
    /// over refuses it: a package gets no way from the factory to elements that are all
    /// compared by "=".
    /// </summary>
    [TestMethod]
    public void Started_with_equality_the_unchecked_operator_is_refused()
    {
        var refusal = Assert.ThrowsExactly<ArgumentException>(() => Bookings.WithUncheckedOperator(x => x.During, "="));

        StringAssert.Contains(refusal.Message, "any operator but '='");
    }
}
