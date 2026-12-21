using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// A key, a carried column and a filter on a derived type's property, declared on the type that
/// owns the table (#85). A key and a carried column are one property each, by <c>(Stay)x</c> or
/// <c>x as Stay</c>, and a filter on such a property is one of the forms SQL Server takes.
/// </summary>
[TestClass]
public sealed class DerivedTypePathTests
{
    [TestMethod]
    public void An_index_on_a_derived_types_property_reads_that_types_column_on_the_model_and_on_its_snapshot()
    {
        using var context = Contexts.Of<DerivedTypeModels.Declared>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        string[] created = ["EXEC(N'CREATE NONCLUSTERED INDEX [IX_stay_guest] ON [Berths] ([BerthStay_GuestId]) INCLUDE ([GuestId]) WHERE [GuestId] > 0');"];

        CollectionAssert.AreEqual(created, differ.GetDifferences(null, context.Relational()).Sql(), "the configured model");
        CollectionAssert.AreEqual(created, differ.GetDifferences(null, context.Snapshot()).Sql(), "its snapshot");
        Assert.IsEmpty(differ.GetDifferences(context.Snapshot(), context.Relational()).Shape(), "up");
        Assert.IsEmpty(differ.GetDifferences(context.Relational(), context.Snapshot()).Shape(), "down");
    }
}
