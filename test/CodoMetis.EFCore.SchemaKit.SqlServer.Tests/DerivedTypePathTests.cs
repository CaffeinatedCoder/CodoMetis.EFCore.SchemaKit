using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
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

    /// <summary>
    /// The column of a derived type is NULL in its siblings' rows whatever its property's type
    /// says, so the negation of a comparison with it is not the complement (#412), which would
    /// leave those rows out: it keeps them, as EF Core's query does, with a <c>CASE</c> for an
    /// order and an <c>OR</c> for an equality. SQL Server takes neither in a filter.
    /// </summary>
    [TestMethod]
    public void A_negation_over_a_derived_types_property_keeps_the_siblings_rows_and_is_no_filter()
    {
        (Expression<Func<Berth, bool>> Where, string Query, string Reason)[] rows =
        [
            (x => !(((BerthStay)x).GuestId > 0), "CASE", "it has a CASE (Msg 10735)"),
            (x => !(((BerthStay)x).GuestId == 5), "OR [b].[BerthStay_GuestId] IS NULL", "it has an OR (Msg 156)"),
        ];

        foreach (var (where, query, reason) in rows)
        {
            using var context = Tickets.Of(modelBuilder =>
            {
                modelBuilder.Entity<Berth>().ToTable("Berths").DeclareSqlServer(ss => [ss.Nonclustered(x => x.DockId, where: where, name: "IX_filtered")]);
                modelBuilder.Entity<BerthStay>();
                modelBuilder.Entity<BerthHold>();
            });

            StringAssert.Contains(context.Set<Berth>().Where(where).ToQueryString(), query);
            StringAssert.Contains(context.RefusedBothWays().Message, reason);
        }
    }
}
