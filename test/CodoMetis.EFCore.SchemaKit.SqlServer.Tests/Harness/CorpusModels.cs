using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Legacy;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// What the golden corpus holds and no other test's model has (#633): each option of an index by
/// itself, an index on a split entity, and a condition of each form a filter has. A model of the corpus's own, so that a row
/// added to <see cref="SqlServerFilterForms" /> is no changed epoch.
/// </summary>
public static class CorpusModels
{
    /// <summary>
    /// The 29 indexes 5.x built, as <see cref="MovedIndexes.Declared" /> declares them. A model of
    /// this namespace: EF Core writes the context's type into a snapshot with the namespace of the
    /// context alone, so the code of one whose type argument is in another does not compile.
    /// </summary>
    public sealed class IndexesOf5x : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Declared.Build(modelBuilder);
    }

    /// <summary>A nonclustered index for each option, and one that has none.</summary>
    public sealed class NonclusteredOptions : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => IndexModels.Invoices(modelBuilder).DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.Number, name: "IX_plain"),
            ss.Nonclustered([ss.Key(x => x.Number).Desc()], name: "IX_descending"),
            ss.Nonclustered(x => x.Number, unique: true, name: "IX_unique"),
            ss.Nonclustered(x => x.Number, include: [x => x.Total, x => x.Billing.City], name: "IX_include"),
            ss.Nonclustered(x => x.Number, fillFactor: 70, name: "IX_fill_factor"),
            ss.Nonclustered(x => x.Number, compression: Compression.None, name: "IX_none"),
            ss.Nonclustered(x => x.Number, compression: Compression.Row, name: "IX_row"),
            ss.Nonclustered(x => x.Number, compression: Compression.Page, name: "IX_page"),
            ss.Nonclustered(x => x.Number, online: true, name: "IX_online"),
            ss.Nonclustered(x => x.Number, sortInTempDb: true, name: "IX_sorted"),
        ]);
    }

    /// <summary>The same of a clustered index, a table for each, since a table has one.</summary>
    public sealed class ClusteredOptions : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            IndexModels.Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.IssuedOn, fillFactor: 90)]);

            var customers = modelBuilder.Entity<Customer>().ToTable("Customers");
            customers.HasKey(x => x.Id).IsClustered(false);
            customers.Property(x => x.Name).HasMaxLength(80);
            customers.DeclareSqlServer(ss => [ss.Clustered(x => x.Name, compression: Compression.Row)]);

            var orders = modelBuilder.Entity<Order>().ToTable("Orders", "sales");
            orders.HasKey(x => x.Id).IsClustered(false);
            orders.Property(x => x.Number).HasMaxLength(20);
            orders.Property(x => x.Total).HasPrecision(18, 2);
            orders.DeclareSqlServer(ss => [ss.Clustered(x => x.Number, unique: true, online: true)]);

            var tickets = Tickets.Table(modelBuilder);
            tickets.HasKey(x => x.Id).IsClustered(false);
            tickets.DeclareSqlServer(ss => [ss.Clustered(x => x.QueueId, sortInTempDb: true, name: "CX_sorted")]);
        }
    }

    /// <summary>Invoices split over two tables, and an index without a name on the note, which is in the second.</summary>
    public sealed class SplitNotes : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = IndexModels.Invoices(modelBuilder);
            invoices.SplitToTable("InvoiceNotes", table => table.Property(x => x.Note));
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Note)]);
        }
    }

    /// <summary>A condition of each form the package makes a filter of, by a lambda, by hand and by both.</summary>
    public sealed class Conditions : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Tickets.Table(modelBuilder).DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.QueueId, where: x => x.Open),
            ss.Nonclustered(x => x.QueueId, where: x => x.Open, name: "IX_it's [open]"),
            ss.Nonclustered(x => x.QueueId, where: x => !x.Open, name: "IX_flag_negated"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Escalated == true, name: "IX_flag_that_can_be_null"),
            ss.Nonclustered(x => x.QueueId, where: x => !x.Escalated!.Value, name: "IX_flag_value_negated"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Tag == null, name: "IX_null"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Score.HasValue, name: "IX_has_value"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Title == "it's", name: "IX_text"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Title != "spam", name: "IX_text_not"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank == -1, name: "IX_negative"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Score > 5, name: "IX_order_that_can_be_null"),
            ss.Nonclustered(x => x.QueueId, where: x => !(x.Rank > 1), name: "IX_order_negated"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Size == 5L, name: "IX_bigint"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Cost >= 9.5m, name: "IX_decimal"),
            ss.Nonclustered(x => x.QueueId, where: x => x.ClosedOn > new DateTime(2026, 1, 1), name: "IX_date"),
            ss.Nonclustered(x => x.QueueId, where: x => x.State == TicketState.Closed, name: "IX_enum"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Owner == new Guid("00000000-0000-0000-0000-000000000005"), name: "IX_guid"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Open && x.Rank > 1 && x.Tag != null, name: "IX_and"),
            ss.Nonclustered(x => x.QueueId, where: x => !(x.Open || x.Rank > 1), name: "IX_or_negated"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null && x.Tag != "spam" && x.Tag != "junk", name: "IX_behind_a_null_test"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} IN (1, 2)"), name: "IX_by_hand"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("[Rank] > 1\nAND [Tag] = N'it''s'"), name: "IX_by_hand_on_two_lines"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Open && Sql.Raw<bool>("{Rank} IN (1, 2)"), name: "IX_by_both"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Open && Sql.Raw<bool>("{Rank} > 1 -- urgent"), name: "IX_by_both_with_a_comment"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("[Tag] <> N'c:\\'; -- it's the root"), name: "IX_by_hand_with_a_terminator"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("[Tag] <> N'c:\\'; -- it's the root"), fillFactor: 80, name: "IX_by_hand_with_a_terminator_and_an_option"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Open && Sql.Raw<bool>("[Tag] <> N'c:\\'; -- it's the root"), name: "IX_by_both_with_a_terminator"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Open, name: "IX_added").AndWhere(x => x.DeletedOn == null),
        ]);
    }
}
