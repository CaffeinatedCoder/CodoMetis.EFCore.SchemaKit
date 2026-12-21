namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>
/// The snapshot the published 5.6.0 scaffolded for an index on a property, an index on an entity
/// type and a temporal constraint (#93): where 5.x put each declaration. The kernel's guard looks
/// in those places; were one of them wrong, a real snapshot would pass it. The indexes are read
/// since #218 and the temporal constraint since #18 (<c>TemporalHandoverTests</c>); on a context
/// without this package the kernel's <c>UnreadLegacyAnnotationTests</c> hold the refusal.
/// </summary>
[TestClass]
public sealed class UnreadLegacyFixtureTests
{
    [TestMethod]
    public void An_index_on_a_property_of_a_complex_type_is_marked_on_that_property()
    {
        var city = LegacyFixture.OtherKinds.FindEntityType("Legacy5x.Customer")!.FindComplexProperty("Address")!.ComplexType.FindProperty("City")!;

        Assert.AreEqual(true, city.FindAnnotation("CustomIndex:IsIndexed")?.Value);
    }

    [TestMethod]
    [DataRow("Legacy5x.Supplier", "CustomIndex:CompositeIndexes", """[{"paths":["Address.Zip"],"unique":true}]""")]
    [DataRow("Legacy5x.Tariff", "CustomTemporal:Constraints", """[{"keys":["ProductId"],"period":"Valid"}]""")]
    public void A_declaration_on_an_entity_type_is_an_annotation_of_it(string entityType, string annotation, string value)
        => Assert.AreEqual(value, LegacyFixture.OtherKinds.FindEntityType(entityType)!.FindAnnotation(annotation)?.Value);
}
