using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

public interface IDated
{
    DateTime IssuedOn { get; }
}

public interface INoted
{
    int Id { get; }

    string? Note { get; }
}

public sealed class Invoice : IDated, INoted
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string Number { get; set; } = "";
    public decimal Total { get; set; }
    public DateTime IssuedOn { get; set; }
    public string? Note { get; set; }
    public Address Billing { get; set; } = new();

    /// <summary>Not the column <c>Note</c>: a declaration over <see cref="INoted" /> that named it by its name would read that column.</summary>
    string? INoted.Note => null;
}

public sealed class Address
{
    public string City { get; set; } = "";
    public string Zip { get; set; } = "";
}

/// <summary>An entity with a document: SQL Server has no index on a member of one.</summary>
public sealed class Profile
{
    public int Id { get; set; }
    public Preferences Preferences { get; set; } = new();
}

public sealed class Preferences
{
    public int Rank { get; set; }
}

public abstract class Document
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
}

public sealed class Letter : Document;

public sealed class Memo : Document;

/// <summary>The models of the index's tests: one table of invoices, in every state a test migrates from or to.</summary>
public static class IndexModels
{
    public static readonly SqlServerSchema<Invoice> Ss = SqlServerSchema.For<Invoice>();

    public const string ByNumberName = "IX_invoices_number";

    /// <summary>A nonclustered index that carries a column: what a table with a clustered primary key takes.</summary>
    public static readonly SqlServerDeclaration<Invoice, SqlServerIndex.Nonclustered> ByNumber =
        Ss.Nonclustered(x => x.Number, include: [x => x.Total], name: ByNumberName);

    public const string ByIssuedName = "CX_invoices_issued";

    /// <summary>The design's first SQL Server declaration: the table kept in the order of a date.</summary>
    public static readonly SqlServerDeclaration<Invoice, SqlServerIndex.Clustered> ByIssued =
        Ss.Clustered([Ss.Key(x => x.IssuedOn).Desc(), Ss.Key(x => x.Id)], name: ByIssuedName);

    public const string OneNumberName = "UX_invoices_customer_number";

    /// <summary>Every option at once.</summary>
    public static readonly SqlServerDeclaration<Invoice, SqlServerIndex.Nonclustered> OneNumber = Ss.Nonclustered(
        [Ss.Key(x => x.CustomerId), Ss.Key(x => x.Number).Desc()],
        unique: true,
        include: [x => x.Total, x => x.Note],
        fillFactor: 80,
        online: true,
        sortInTempDb: true,
        compression: Compression.Page,
        name: OneNumberName);

    /// <summary>The table every model has, with the lengths SQL Server needs for a column to be a key.</summary>
    /// <param name="modelBuilder">The model's builder.</param>
    /// <param name="heap">True for a primary key that is not the clustered index, which leaves that place to a declared one.</param>
    /// <param name="table">The table's name.</param>
    /// <param name="schema">The table's schema, or null for none.</param>
    public static EntityTypeBuilder<Invoice> Invoices(ModelBuilder modelBuilder, bool heap = false, string table = "Invoices", string? schema = null)
    {
        var invoices = modelBuilder.Entity<Invoice>();
        invoices.ToTable(table, schema);
        invoices.Property(x => x.Number).HasMaxLength(20);
        invoices.Property(x => x.Note).HasMaxLength(200);
        invoices.Property(x => x.Total).HasPrecision(18, 2);
        invoices.ComplexProperty(x => x.Billing, billing =>
        {
            billing.Property(x => x.City).HasMaxLength(80);
            billing.Property(x => x.Zip).HasMaxLength(10);
        });
        if (heap) invoices.HasKey(x => x.Id).IsClustered(false);
        return invoices;
    }

    /// <summary>
    /// The sample of the package's README, to the character: the page's statements are this
    /// model's (<c>The_readmes_sample_is_these_two_statements</c>).
    /// </summary>
    public sealed class AsInTheReadme : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = modelBuilder.Entity<Invoice>().ToTable("Invoices");
            invoices.HasKey(x => x.Id).IsClustered(false);
            invoices.Property(x => x.Number).HasMaxLength(20);
            invoices.ComplexProperty(x => x.Billing, billing =>
            {
                billing.Property(x => x.City).HasMaxLength(80);
                billing.Property(x => x.Zip).HasMaxLength(10);
            });

            invoices.DeclareSqlServer(ss =>
            [
                ss.Clustered([ss.Key(x => x.IssuedOn).Desc(), ss.Key(x => x.Id)], name: "CX_invoices_issued"),
                ss.Nonclustered(x => x.Number, unique: true, include: [x => x.Total], name: "UX_invoices_number"),
            ]);
        }
    }

    // ── The table and what is declared on it ──

    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder);
    }

    /// <summary>The table with a primary key that is not clustered, and nothing declared.</summary>
    public sealed class BareHeap : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true);
    }

    public sealed class Indexed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber]);
    }

    public sealed class Clustered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).DeclareSqlServer(_ => [ByIssued]);
    }

    /// <summary>The design's pair: a clustered index and a nonclustered one that carries columns.</summary>
    public sealed class Both : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).DeclareSqlServer(_ => [ByIssued, OneNumber]);
    }

    /// <summary>
    /// <see cref="Both" /> with the number's column renamed and the nonclustered index changed:
    /// what a migration has to create on a column it renamed itself.
    /// </summary>
    public sealed class Renumbered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.Property(x => x.Number).HasColumnName("No");
            invoices.DeclareSqlServer(_ => [ByIssued, OneNumber.Map(index => index with { Include = ["Total"] })]);
        }
    }

    /// <summary>
    /// What <c>SqlServerImpactLiveTests</c> measures on: a clustered index, and a nonclustered one
    /// that carries a column that is there and one that may be null.
    /// </summary>
    public sealed class Measured : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss =>
            [ByIssued, ss.Nonclustered(x => x.Number, include: [x => x.Total, x => x.Note], name: ByNumberName)]);
    }

    public sealed class WithEveryOption : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(_ => [OneNumber]);
    }

    /// <summary>Neither index has a name: each gets EF Core's own for an index on its columns.</summary>
    public sealed class Unnamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss =>
        [
            ss.Clustered(x => x.IssuedOn),
            ss.Nonclustered([ss.Key(x => x.CustomerId), ss.Key(x => x.Number)]),
        ]);
    }

    /// <summary>The same two indexes as records, which is what a reader or a convention's loop builds.</summary>
    public sealed class UnnamedAsRecords : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).DeclareSqlServerUnchecked(
        [
            new SqlServerIndex.Clustered([new SqlServerKey("IssuedOn")]),
            new SqlServerIndex.Nonclustered([new SqlServerKey("CustomerId"), new SqlServerKey("Number")]),
        ]);
    }

    /// <summary>Keys through a complex property: the path is the property's, the key its column.</summary>
    public sealed class ByCityAndZip : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss =>
            [ss.Nonclustered([ss.Key(x => x.Billing.City), ss.Key(x => x.Billing.Zip).Desc()], include: [x => x.Number])]);
    }

    /// <summary>Over an interface the entity type implements with a public property.</summary>
    public sealed class ByIssuedThroughAnInterface : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(_ =>
            [SqlServerSchema.For<IDated>().Nonclustered(x => x.IssuedOn, name: "IX_invoices_issued")]);
    }

    // ── The index changes ──

    public sealed class Renamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber.Map(index => index with { Name = "IX_invoices_no" })]);
    }

    /// <summary>A name with what a delimiter and a literal each have to double.</summary>
    public sealed class OddlyNamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, name: "IX_it's [odd]")]);
    }

    public sealed class OddlyRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, name: "IX_it's.plain]")]);
    }

    public sealed class ClusteredRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(_ => [ByIssued.Map(index => index with { Name = "CX_invoices_date" })]);
    }

    public sealed class IndexedWithTheNoteIncluded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber.Map(index => index with { Include = ["Total", "Note"] })]);
    }

    public sealed class IndexedUniquely : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber.Map(index => index with { Unique = true })]);
    }

    public sealed class IndexedDescending : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber.Map(index => index with { Keys = [new SqlServerKey("Number").Desc()] })]);
    }

    public sealed class IndexedWithAFillFactor : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber.Map(index => index with { FillFactor = 70 })]);
    }

    public sealed class IndexedCompressed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber.Map(index => index with { Compression = Compression.Row })]);
    }

    /// <summary><see cref="Indexed" /> with the compression said that the server takes when none is said.</summary>
    public sealed class IndexedUncompressed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber.Map(index => index with { Compression = Compression.None })]);
    }

    /// <summary><see cref="Indexed" /> built another way: online, and sorted in tempdb. The same index.</summary>
    public sealed class IndexedBuiltOnline : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber.Map(index => index with { Online = true, SortInTempDb = true })]);
    }

    /// <summary>The index of <see cref="Indexed" /> under its name, as the clustered one.</summary>
    public sealed class IndexedAsTheClusteredOne : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.Number, name: ByNumberName)]);
    }

    /// <summary><see cref="Indexed" /> on a table whose primary key is not clustered, for the test above to start from.</summary>
    public sealed class IndexedOnAHeap : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).DeclareSqlServer(_ => [ByNumber]);
    }

    // ── EF Core changes what the index reads ──

    public sealed class KeyColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).HasColumnName("No");
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    public sealed class IncludedColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Total).HasColumnName("Amount");
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    public sealed class ClusteredKeyColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.Property(x => x.IssuedOn).HasColumnName("Issued");
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    public sealed class UnnamedKeyColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.Property(x => x.Number).HasColumnName("No");
            invoices.DeclareSqlServer(ss =>
            [
                ss.Clustered(x => x.IssuedOn),
                ss.Nonclustered([ss.Key(x => x.CustomerId), ss.Key(x => x.Number)]),
            ]);
        }
    }

    public sealed class TableRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, table: "Bills").DeclareSqlServer(_ => [ByNumber]);
    }

    /// <summary>
    /// <see cref="IndexedOnAHeap" /> with its table and the key's column both renamed, in one
    /// migration: the change of the column names the table as it is afterwards, and the index
    /// names it as it was.
    /// </summary>
    public sealed class TableAndKeyColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true, table: "Bills");
            invoices.Property(x => x.Number).HasColumnName("No");
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    public sealed class TableMoved : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, schema: "billing").DeclareSqlServer(_ => [ByNumber]);
    }

    public sealed class TableMovedAndIndexRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, schema: "billing").DeclareSqlServer(_ => [ByNumber.Map(index => index with { Name = "IX_invoices_no" })]);
    }

    public sealed class MovedBare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, schema: "billing");
    }

    public sealed class ClusteredTableRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true, table: "Bills").DeclareSqlServer(_ => [ByIssued]);
    }

    public sealed class KeyColumnWidened : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).HasMaxLength(40);
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    public sealed class IncludedColumnRetyped : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Total).HasPrecision(19, 4);
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    public sealed class ClusteredKeyColumnRetyped : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.Property(x => x.IssuedOn).HasColumnType("datetime2(3)");
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    /// <summary>The key may be null now, and nothing else about its column changed.</summary>
    public sealed class KeyColumnOptional : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).IsRequired(false);
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    /// <summary><see cref="KeyColumnOptional" />, and EF Core renames the column in the same migration (#533).</summary>
    public sealed class KeyColumnRenamedAndOptional : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).HasColumnName("No").IsRequired(false);
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    /// <summary>The note is carried by the index, for <see cref="IncludedColumnRequired" /> to start from.</summary>
    public sealed class WithTheNoteIncluded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, include: [x => x.Note], name: ByNumberName)]);
    }

    /// <summary>The column the index carries has to be there now, and nothing else about it changed.</summary>
    public sealed class IncludedColumnRequired : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Note).IsRequired();
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, include: [x => x.Note], name: ByNumberName)]);
        }
    }

    /// <summary>The note has to be there. Declared on a model whose note is a key, by <see cref="ByNote" />.</summary>
    public sealed class ByNoteRequired : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.Property(x => x.Note).IsRequired();
            invoices.DeclareSqlServer(ss => [ss.Clustered(x => x.Note, name: "CX_invoices_note")]);
        }
    }

    /// <summary>A clustered index on a column that may be null.</summary>
    public sealed class ByNote : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.Note, name: "CX_invoices_note")]);
    }

    /// <summary>A clustered index that is unique, on a column that may be null.</summary>
    public sealed class OneNote : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.Note, unique: true, name: "UX_invoices_note")]);
    }

    public sealed class KeyColumnWithADefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).HasDefaultValue("none");
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    /// <summary>The key may be null now and has a default: from <see cref="Indexed" /> to this is one alteration.</summary>
    public sealed class KeyColumnOptionalWithADefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).IsRequired(false).HasDefaultValue("none");
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    /// <summary>The key has a comment and a default: of the two, the change says the comment is something else.</summary>
    public sealed class KeyColumnWithACommentAndADefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).HasComment("The number on the paper.").HasDefaultValue("none");
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    /// <summary>The key has a default whose constraint has a name, which the provider writes an ALTER COLUMN for.</summary>
    public sealed class KeyColumnWithANamedDefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).HasDefaultValue("none", "DF_invoices_number");
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    /// <summary>A column the index carries gets a default.</summary>
    public sealed class IncludedColumnWithADefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Note).HasDefaultValue("none");
            invoices.DeclareSqlServer(_ => [ByNumber.Map(index => index with { Include = ["Total", "Note"] })]);
        }
    }

    /// <summary>The total is gone, and the index carries nothing.</summary>
    public sealed class WithoutTheTotal : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Ignore(x => x.Total);
            invoices.DeclareSqlServer(_ => [ByNumber.Map(index => index with { Include = [] })]);
        }
    }

    /// <summary>The number is gone, and the index is on the customer.</summary>
    public sealed class WithoutTheNumber : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Ignore(x => x.Number);
            invoices.DeclareSqlServer(_ => [ByNumber.Map(index => index with { Keys = [new SqlServerKey("CustomerId")] })]);
        }
    }

    private static void ByCustomerWithoutTheNumber(EntityTypeBuilder<Invoice> invoices)
    {
        invoices.Ignore(x => x.Number);
        invoices.DeclareSqlServer(_ => [ByNumber.Map(index => index with { Keys = [new SqlServerKey("CustomerId")] })]);
    }

    /// <summary><see cref="WithoutTheNumber" />, and the table renamed: EF Core drops the column ahead of the rename, from the table under its old name (#516).</summary>
    public sealed class WithoutTheNumberRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => ByCustomerWithoutTheNumber(Invoices(modelBuilder, table: "Bills"));
    }

    /// <summary><see cref="WithoutTheNumber" />, and the table moved to another schema.</summary>
    public sealed class WithoutTheNumberMoved : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => ByCustomerWithoutTheNumber(Invoices(modelBuilder, schema: "billing"));
    }

    /// <summary>The date is gone, and the clustered index is on the customer.</summary>
    public sealed class ClusteredWithoutTheDate : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.Ignore(x => x.IssuedOn);
            invoices.DeclareSqlServer(ss => [ss.Clustered([ss.Key(x => x.CustomerId), ss.Key(x => x.Id)], name: ByIssuedName)]);
        }
    }

    /// <summary>A column the index does not read is gone.</summary>
    public sealed class WithoutTheNote : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Ignore(x => x.Note);
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    /// <summary>The key becomes a computed column, which the provider writes as a dropped column and an added one.</summary>
    public sealed class KeyColumnComputed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Number).HasComputedColumnSql("CONVERT(nvarchar(20), [CustomerId])", stored: true);
            invoices.DeclareSqlServer(_ => [ByNumber]);
        }
    }

    // ── More than one table ──

    public sealed class TwoTables : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber]);
            var orders = modelBuilder.Entity<Order>().ToTable("Orders");
            orders.Property(x => x.Number).HasMaxLength(20);
            orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, name: ByNumberName)]);
        }
    }

    public sealed class TwoTablesOneIndex : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Invoices(modelBuilder);
            var orders = modelBuilder.Entity<Order>().ToTable("Orders");
            orders.Property(x => x.Number).HasMaxLength(20);
            orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, name: ByNumberName)]);
        }
    }

    public sealed class InvoicesAlone : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber]);
    }

    /// <summary>Two TPC types, each with a table: an index declared on their root is one in each table, under one name.</summary>
    public sealed class Tpc : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Document>(document =>
            {
                document.UseTpcMappingStrategy();
                document.Property(x => x.Code).HasMaxLength(20);
                document.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Code, unique: true, name: "UX_documents_code")]);
            });
            modelBuilder.Entity<Letter>().ToTable("Letters");
            modelBuilder.Entity<Memo>().ToTable("Memos");
        }
    }

    public sealed class TpcBare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Document>(document =>
            {
                document.UseTpcMappingStrategy();
                document.Property(x => x.Code).HasMaxLength(20);
            });
            modelBuilder.Entity<Letter>().ToTable("Letters");
            modelBuilder.Entity<Memo>().ToTable("Memos");
        }
    }

    // ── What is refused ──

    /// <summary>EF Core's own index under the name the declared one gets by default.</summary>
    public sealed class BesideANativeIndexOfTheSameName : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.HasIndex(x => x.Number);
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number)]);
        }
    }

    /// <summary>The same in a schema of the table's own.</summary>
    public sealed class MovedBesideANativeIndexOfTheSameName : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, schema: "billing");
            invoices.HasIndex(x => x.Number);
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number)]);
        }
    }

    /// <summary>A declared index under the name of its table's primary key, whose index has that name.</summary>
    public sealed class UnderThePrimaryKeysName : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, name: "PK_Invoices")]);
    }

    /// <summary>Two declared indexes on one table whose names differ in their case alone.</summary>
    public sealed class TwoThatDifferInCase : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss =>
            [ss.Nonclustered(x => x.Number, name: "IX_one"), ss.Nonclustered(x => x.CustomerId, name: "IX_ONE")]);
    }

    /// <summary>A declared index whose name is a native index's default name in another case.</summary>
    public sealed class BesideANativeIndexThatDiffersInCase : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.HasIndex(x => x.Number);
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.CustomerId, name: "ix_invoices_number")]);
        }
    }

    /// <summary>A declared index whose name is the primary key's in another case.</summary>
    public sealed class UnderThePrimaryKeysNameInAnotherCase : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, name: "pk_invoices")]);
    }

    /// <summary><see cref="TwoTables" /> with the second table's index named in another case: two tables, so two namespaces.</summary>
    public sealed class TwoTablesThatDifferInCase : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Invoices(modelBuilder).DeclareSqlServer(_ => [ByNumber]);
            var orders = modelBuilder.Entity<Order>().ToTable("Orders");
            orders.Property(x => x.Number).HasMaxLength(20);
            orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, name: ByNumberName.ToUpperInvariant())]);
        }
    }

    /// <summary>Two declared indexes of one name on one table.</summary>
    public sealed class TwoOfOneName : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss =>
            [ss.Nonclustered(x => x.Number, name: "IX_one"), ss.Nonclustered(x => x.CustomerId, name: "IX_one")]);
    }

    /// <summary>A key that is a member of a JSON document.</summary>
    public sealed class ByAMemberOfADocument : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var profiles = modelBuilder.Entity<Profile>().ToTable("Profiles");
            profiles.ComplexProperty(x => x.Preferences, preferences => preferences.ToJson());
            profiles.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Preferences.Rank)]);
        }
    }

    /// <summary>A path that names no property of the entity type, which only a record can hold.</summary>
    public sealed class ByAPropertyThatIsNotThere : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Paid")])]);
    }

    /// <summary>
    /// A key on a string that states no length. EF Core gives the column of an index of its own
    /// a length; a declared index is none of EF Core's, and the column stays <c>nvarchar(max)</c>.
    /// </summary>
    public sealed class ByAStringWithoutALength : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Customer>().ToTable("Customers").DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name)]);
    }

    /// <summary>The same string under an index of EF Core's own.</summary>
    public sealed class ByAStringWithoutALengthNatively : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Customer>().ToTable("Customers").HasIndex(x => x.Name);
    }

    /// <summary>The same string as a column the index carries, which the server takes.</summary>
    public sealed class CarryingAStringWithoutALength : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Customer>().ToTable("Customers").DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, include: [x => x.Name], name: "IX_customers_named")]);
    }

    // ── What the review of the slice asked the server (pull request 407) ──

    /// <summary>A clustered index that is compressed, on a table whose primary key is not clustered.</summary>
    public sealed class ClusteredWithPages : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.IssuedOn, compression: Compression.Page, name: "CX")]);
    }

    /// <summary>The same index with no compression said.</summary>
    public sealed class ClusteredWithNoCompressionSaid : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.IssuedOn, name: "CX")]);
    }

    /// <summary>The same index with "none" said, which is what the server takes for a new index of a table that has none.</summary>
    public sealed class ClusteredWithNoneSaid : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.IssuedOn, compression: Compression.None, name: "CX")]);
    }

    /// <summary>The clustered index without a name and with no compression said.</summary>
    public sealed class ClusteredWithoutANameOrACompression : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.IssuedOn)]);
    }

    /// <summary>The same with "none" said: another stored key, and the same index.</summary>
    public sealed class ClusteredWithoutANameAndNoneSaid : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Clustered(x => x.IssuedOn, compression: Compression.None)]);
    }

    /// <summary>A nonclustered index without a name and with no compression said.</summary>
    public sealed class NonclusteredWithoutANameOrACompression : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number)]);
    }

    /// <summary>The same with "none" said: another stored key, and the same index.</summary>
    public sealed class NonclusteredWithoutANameAndNoneSaid : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, compression: Compression.None)]);
    }

    /// <summary><see cref="ClusteredWithPages" /> and a nonclustered index that says no compression, on rows that are compressed.</summary>
    public sealed class ANonclusteredIndexOnCompressedRows : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss =>
        [
            ss.Clustered(x => x.IssuedOn, compression: Compression.Page, name: "CX"),
            ss.Nonclustered(x => x.Number, name: "IX"),
        ]);
    }

    /// <summary>A nonclustered index in the clustered one's place, under its name.</summary>
    public sealed class NonclusteredInItsPlace : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss => [ss.Nonclustered(x => x.IssuedOn, name: "CX")]);
    }

    /// <summary>The note as a key of a nonclustered index, for <see cref="KeyColumnSparse" /> to start from.</summary>
    public sealed class ByNoteNonclustered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Note, name: "IX_invoices_note")]);
    }

    public sealed class KeyColumnSparse : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Note).IsSparse();
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Note, name: "IX_invoices_note")]);
        }
    }

    /// <summary>The column the index carries becomes sparse, and nothing else about it changes.</summary>
    public sealed class IncludedColumnSparse : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Note).IsSparse();
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, include: [x => x.Note], name: ByNumberName)]);
        }
    }

    /// <summary>The column the index carries becomes sparse and gets a default, in one migration.</summary>
    public sealed class IncludedColumnSparseWithADefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Note).IsSparse().HasDefaultValue("n");
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, include: [x => x.Note], name: ByNumberName)]);
        }
    }

    /// <summary>The column the index carries has a default and is not sparse: what <see cref="IncludedColumnSparse" /> can become in one migration.</summary>
    public sealed class WithTheNoteIncludedAndADefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Note).HasDefaultValue("n");
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Number, include: [x => x.Note], name: ByNumberName)]);
        }
    }

    // ── What the server refuses, and nothing here does (issue 400) ──

    /// <summary>A clustered index on a table whose primary key is the clustered one, as it is unless the model says otherwise.</summary>
    public sealed class ClusteredBesideAClusteredPrimaryKey : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(_ => [ByIssued]);
    }

    /// <summary>The table without a primary key, and the clustered index declared on it.</summary>
    public sealed class ClusteredWithoutAKey : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.HasNoKey();
            invoices.Property(x => x.Id).ValueGeneratedNever();
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    /// <summary>
    /// The same table with a primary key that says nothing of whether it is clustered, which is
    /// what a key is by convention, beside the same declared clustered index.
    /// </summary>
    public sealed class ClusteredAndAKeyThatSaysNothing : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.Property(x => x.Id).ValueGeneratedNever();
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    /// <summary>The same with the key said to be nonclustered: the model SQL Server can build from nothing.</summary>
    public sealed class ClusteredAndAKeyThatSaysNonclustered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.Property(x => x.Id).ValueGeneratedNever();
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    /// <summary>A clustered index of EF Core's own beside a declared one, on a table whose primary key is neither.</summary>
    public sealed class ClusteredBesideAClusteredNativeIndex : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.HasIndex(x => x.Number).IsClustered();
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    public sealed class TwoClustered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).DeclareSqlServer(ss =>
            [ByIssued, ss.Clustered(x => x.Number, name: "CX_invoices_number")]);
    }

    /// <summary>The same two beside a primary key that says nothing: two findings at once, each naming the key.</summary>
    public sealed class TwoClusteredBesideAClusteredPrimaryKey : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).DeclareSqlServer(ss =>
            [ByIssued, ss.Clustered(x => x.Number, name: "CX_invoices_number")]);
    }

    /// <summary>A primary key the model says is clustered, beside a declared clustered index.</summary>
    public sealed class ClusteredBesideAKeySaidClustered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.HasKey(x => x.Id).IsClustered();
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    /// <summary>The table with a primary key the model says is clustered, and nothing declared.</summary>
    public sealed class BareKeySaidClustered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder).HasKey(x => x.Id).IsClustered();
    }

    /// <summary>A clustered index of EF Core's own on a table whose primary key is not, and nothing declared.</summary>
    public sealed class ClusteredNativeIndex : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).HasIndex(x => x.Number).IsClustered();
    }

    /// <summary>A unique constraint of EF Core's said to be clustered, on a table whose primary key is not.</summary>
    public sealed class ClusteredAlternateKey : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Invoices(modelBuilder, heap: true).HasAlternateKey(x => x.Number).IsClustered();
    }

    /// <summary>The same constraint beside a declared clustered index.</summary>
    public sealed class ClusteredBesideAClusteredAlternateKey : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.HasAlternateKey(x => x.Number).IsClustered();
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    /// <summary>The same constraint, not said to be clustered, beside a declared clustered index: a unique constraint is nonclustered unless said.</summary>
    public sealed class ClusteredBesideAnAlternateKey : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder, heap: true);
            invoices.HasAlternateKey(x => x.Number);
            invoices.DeclareSqlServer(_ => [ByIssued]);
        }
    }

    /// <summary>A clustered index declared on the root of two TPC types, each with a table whose primary key says nothing.</summary>
    public sealed class TpcClustered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Document>(document =>
            {
                document.UseTpcMappingStrategy();
                document.Property(x => x.Code).HasMaxLength(20);
                document.DeclareSqlServer(ss => [ss.Clustered(x => x.Code, name: "CX_documents_code")]);
            });
            modelBuilder.Entity<Letter>().ToTable("Letters");
            modelBuilder.Entity<Memo>().ToTable("Memos");
        }
    }

    /// <summary>The same with the key said to be nonclustered, in both tables.</summary>
    public sealed class TpcClusteredOnHeaps : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Document>(document =>
            {
                document.UseTpcMappingStrategy();
                document.HasKey(x => x.Id).IsClustered(false);
                document.Property(x => x.Code).HasMaxLength(20);
                document.DeclareSqlServer(ss => [ss.Clustered(x => x.Code, name: "CX_documents_code")]);
            });
            modelBuilder.Entity<Letter>().ToTable("Letters");
            modelBuilder.Entity<Memo>().ToTable("Memos");
        }
    }

    /// <summary>
    /// Invoices split over two tables, the note in a table of its own, and a clustered index on
    /// the note: it lands on the table that has the note's column, whose primary key says nothing.
    /// </summary>
    public sealed class SplitClustered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = Invoices(modelBuilder);
            invoices.SplitToTable("InvoiceNotes", table => table.Property(x => x.Note));
            invoices.DeclareSqlServer(ss => [ss.Clustered(x => x.Note, name: "CX_invoice_notes")]);
        }
    }

    // ── On a table the model does not create (issue 513) ──

    /// <summary>
    /// A model of the invoices on a table that is excluded from migrations: created by hand or by
    /// another tool, whose primary key may be nonclustered where the model says nothing of it.
    /// </summary>
    public sealed class Excluded<TModel> : ITestModel
        where TModel : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            TModel.Build(modelBuilder);
            modelBuilder.Entity<Invoice>().ToTable("Invoices", table => table.ExcludeFromMigrations());
        }
    }

    /// <summary><see cref="TpcClustered" /> with the letters' table excluded from migrations, and the memos' not.</summary>
    public sealed class TpcClusteredWithTheLettersExcluded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            TpcClustered.Build(modelBuilder);
            modelBuilder.Entity<Letter>().ToTable("Letters", table => table.ExcludeFromMigrations());
        }
    }

    /// <summary>The invoices split over two tables, and nothing declared; the notes' table is excluded from migrations.</summary>
    public sealed class SplitWithTheNotesExcluded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Split(modelBuilder);

        internal static EntityTypeBuilder<Invoice> Split(ModelBuilder modelBuilder)
            => Invoices(modelBuilder).SplitToTable("InvoiceNotes", table =>
            {
                table.Property(x => x.Note);
                table.ExcludeFromMigrations();
            });
    }

    /// <summary>The same with the clustered index of <see cref="SplitClustered" />, which lands on the notes' table.</summary>
    public sealed class SplitClusteredWithTheNotesExcluded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => SplitWithTheNotesExcluded.Split(modelBuilder).DeclareSqlServer(ss => [ss.Clustered(x => x.Note, name: "CX_invoice_notes")]);
    }
}
