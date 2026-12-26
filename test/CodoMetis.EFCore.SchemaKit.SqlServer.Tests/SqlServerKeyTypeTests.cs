using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// A key of a type SQL Server takes for none (#405), without a server: refused at the diff as
/// <see cref="KeyNotTaken" />, from the column the index landed on. The server's word for each
/// type is <see cref="Integration.SqlServerKeyTypeLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerKeyTypeTests
{
    private const string CreateByName = "CREATE NONCLUSTERED INDEX [IX_Customers_Name] ON [Customers] ([Name]);";

    /// <summary>Customers with what <paramref name="configure" /> says, and an index on their name, a string that states no length.</summary>
    private static TicketDb ByName(Action<EntityTypeBuilder<Customer>>? configure = null)
        => Tickets.Of(modelBuilder =>
        {
            var customers = modelBuilder.Entity<Customer>().ToTable("Customers");
            configure?.Invoke(customers);
            customers.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name)]);
        });

    private static List<KeyNotTaken> Refused(DbContext context) => [.. context.RefusedBothWays().Diagnostics.Cast<KeyNotTaken>()];

    private static List<string> Creates(DbContext context) => context.First().Sql();

    // ── The refusal ──

    /// <summary>
    /// EF Core gives a string under an index of its own the type <c>nvarchar(450)</c>. A declared
    /// index is none of EF Core's, so the column keeps <c>nvarchar(max)</c>, which the server
    /// takes as no key (Msg 1919). The model is refused at the diff, on either side of it, with
    /// the property named and both ways out, and each way out is taken.
    /// </summary>
    [TestMethod]
    public void A_string_key_without_a_length_is_refused_at_the_diff_both_ways()
    {
        static string TypeOfTheName<TModel>() where TModel : ITestModel
        {
            using var context = Contexts.Of<TModel>();
            return context.Relational().Tables.Single().Columns.Single(column => column.Name == "Name").StoreType;
        }

        Assert.AreEqual("nvarchar(450)", TypeOfTheName<IndexModels.ByAStringWithoutALengthNatively>());
        Assert.AreEqual("nvarchar(max)", TypeOfTheName<IndexModels.ByAStringWithoutALength>());

        using var declared = Contexts.Of<IndexModels.ByAStringWithoutALength>();
        var finding = Refused(declared).Single();

        Assert.AreEqual("SK3003", finding.Id);
        Assert.AreEqual("Customers", finding.Table);
        Assert.AreEqual("SqlServer.Index nonclustered 'IX_Customers_Name' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Customer", finding.Object);
        Assert.AreEqual("Name", finding.Property);
        Assert.AreEqual("nvarchar(max)", finding.StoreType);
        StringAssert.Contains(finding.WayOut, "HasMaxLength(…)");
        StringAssert.Contains(finding.WayOut, "include: of ss.Nonclustered(…)");
        Assert.AreEqual(
            "SK3003: 'Name' is a key of SqlServer.Index nonclustered 'IX_Customers_Name' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Customer on the table 'Customers', and its column has the type " +
            $"'nvarchar(max)', which SQL Server does not take as the key of an index. {finding.WayOut}",
            finding.Message);
        CollectionAssert.AreEquivalent(
            new[] { "table=Customers", $"object={finding.Object}", "property=Name", "storeType=nvarchar(max)", "sparse=false", $"wayOut={finding.WayOut}" },
            finding.Details.Select(detail => $"{detail.Key}={detail.Value}").ToList());

        // The two ways out the message names.
        using var withALength = ByName(customers => customers.Property(x => x.Name).HasMaxLength(100));
        CollectionAssert.AreEqual(new[] { CreateByName }, Creates(withALength));
        using var carried = Contexts.Of<IndexModels.CarryingAStringWithoutALength>();
        CollectionAssert.AreEqual(new[] { "CREATE NONCLUSTERED INDEX [IX_customers_named] ON [Customers] ([Id]) INCLUDE ([Name]);" }, Creates(carried));
    }

    /// <summary>
    /// Every type of <see cref="SqlServerKeyTypeRows" />, by its name alone: the package refuses
    /// what the server refuses, and nothing the server takes. The types a carried column cannot
    /// have either are not sent to <c>include:</c>.
    /// </summary>
    [TestMethod]
    public void The_package_refuses_the_types_the_server_does()
    {
        foreach (var row in SqlServerKeyTypeRows.All)
        {
            var wayOut = SqlServerKeyTypes.WayOut(row.Type);
            Assert.AreEqual(row.AsAKey is not null && !row.LeftToTheServer, wayOut is not null, row.Type);
            if (wayOut is null) continue;

            StringAssert.Contains(wayOut, $"(Msg {row.AsAKey})", row.Type);
            Assert.AreEqual(row.Carried is null, wayOut.Contains("carry its column in the include:", StringComparison.Ordinal), row.Type);
        }

        // Types nobody could ask: SQL Server 2022 has neither.
        Assert.IsNull(SqlServerKeyTypes.WayOut("json"));
        Assert.IsNull(SqlServerKeyTypes.WayOut("vector(3)"));
    }

    /// <summary>Of a clustered index as of a nonclustered one, each key by itself: two keys without a length are two findings.</summary>
    [TestMethod]
    public void Each_key_of_either_kind_of_index_is_a_finding()
    {
        using var context = Tickets.Of(modelBuilder =>
        {
            var tickets = Tickets.Table(modelBuilder);
            tickets.HasKey(x => x.Id).IsClustered(false);
            tickets.Property(x => x.Title).Metadata.SetMaxLength(null);
            tickets.Property(x => x.Tag).Metadata.SetMaxLength(null);
            tickets.DeclareSqlServer(ss => [ss.Clustered([ss.Key(x => x.Title), ss.Key(x => x.QueueId), ss.Key(x => x.Tag).Desc()], name: "CX_tickets")]);
        });

        var findings = Refused(context);
        CollectionAssert.AreEqual(new[] { "Title", "Tag" }, findings.Select(finding => finding.Property).ToList());
        Assert.IsTrue(findings.TrueForAll(finding => finding.Object == "SqlServer.Index clustered 'CX_tickets' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket"));
    }

    /// <summary>
    /// A sparse column is no key of a clustered index, whatever its type (Msg 1919, #559), and a key
    /// of a nonclustered one. The type is given with the word the column's definition has, the
    /// message says which index it is about, and each way out it names is taken. A type
    /// that is no key of either index is that finding, sparse or not.
    /// </summary>
    [TestMethod]
    public void A_sparse_column_is_no_key_of_a_clustered_index()
    {
        static TicketDb ByTag(bool sparse, int? length, Func<SqlServerSchema<Ticket>, ISqlServerDeclaration<Ticket>> declare, bool excluded = false) => Tickets.Of(modelBuilder =>
        {
            var tickets = Tickets.Table(modelBuilder);
            if (excluded) tickets.ToTable("Tickets", table => table.ExcludeFromMigrations());
            tickets.HasKey(x => x.Id).IsClustered(false);
            tickets.Property(x => x.Tag).IsRequired(false).IsSparse(sparse).Metadata.SetMaxLength(length);
            tickets.DeclareSqlServer(ss => [declare(ss)]);
        });

        using var refused = ByTag(sparse: true, 50, ss => ss.Clustered(x => x.Tag, name: "CX_tag"));
        var finding = Refused(refused).Single();
        Assert.AreEqual(("nvarchar(50)", true, "true"), (finding.StoreType, finding.Sparse, finding.Details["sparse"]));
        Assert.AreEqual(
            "SK3003: 'Tag' is a key of SqlServer.Index clustered 'CX_tag' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket on the table 'Tickets', and its column of the type " +
            $"'nvarchar(50)' is sparse, which the key of a clustered index cannot be on SQL Server. {finding.WayOut}",
            finding.Message);
        StringAssert.Contains(finding.WayOut, "take IsSparse() off the property");
        StringAssert.Contains(finding.WayOut, "ss.Nonclustered(…)");

        using var notSparse = ByTag(sparse: false, 50, ss => ss.Clustered(x => x.Tag, name: "CX_tag"));
        CollectionAssert.AreEqual(new[] { "CREATE CLUSTERED INDEX [CX_tag] ON [Tickets] ([Tag]) WITH (DATA_COMPRESSION = NONE);" }, Creates(notSparse));
        using var nonclustered = ByTag(sparse: true, 50, ss => ss.Nonclustered(x => x.Tag, name: "IX_tag"));
        CollectionAssert.AreEqual(new[] { "CREATE NONCLUSTERED INDEX [IX_tag] ON [Tickets] ([Tag]);" }, Creates(nonclustered));

        using var withoutALength = ByTag(sparse: true, null, ss => ss.Clustered(x => x.Tag, name: "CX_tag"));
        var both = Refused(withoutALength).Single();
        Assert.AreEqual("nvarchar(max)", both.StoreType);
        StringAssert.Contains(both.WayOut, "HasMaxLength(…)");
        StringAssert.Contains(both.WayOut, "take IsSparse() off the property as well");

        using var excluded = ByTag(sparse: true, 50, ss => ss.Clustered(x => x.Tag, name: "CX_tag"), excluded: true);
        Assert.HasCount(1, Creates(excluded));
    }

    // ── Where the type comes from ──

    /// <summary>
    /// The type is the column's, whoever gave it: a length from a convention is one, a converter
    /// makes a string of an enum and an <c>int</c> of a string, and a length SQL Server has no
    /// <c>nvarchar</c> for is <c>nvarchar(max)</c> again, as is a stated type beside a length.
    /// </summary>
    [TestMethod]
    public void The_type_is_the_columns_and_not_the_propertys()
    {
        using var byAConvention = Tickets.Of(modelBuilder =>
        {
            modelBuilder.Entity<Customer>().ToTable("Customers").DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name)]);
            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(type => type.GetProperties()).Where(property => property.ClrType == typeof(string)))
                property.SetMaxLength(100);
        });
        CollectionAssert.AreEqual(new[] { CreateByName }, Creates(byAConvention));

        using var asANumber = ByName(customers => customers.Property(x => x.Name).HasConversion(name => name.Length, length => new string('x', length)));
        CollectionAssert.AreEqual(new[] { CreateByName }, Creates(asANumber));

        using var anEnumAsText = Tickets.Of(modelBuilder =>
        {
            var tickets = Tickets.Table(modelBuilder);
            tickets.Property(x => x.State).HasConversion<string>().Metadata.SetMaxLength(null);
            tickets.DeclareSqlServer(ss => [ss.Nonclustered(x => x.State)]);
        });
        Assert.AreEqual("State nvarchar(max)", Refused(anEnumAsText).Select(finding => $"{finding.Property} {finding.StoreType}").Single());

        using var tooLong = ByName(customers => customers.Property(x => x.Name).HasMaxLength(4001));
        Assert.AreEqual("nvarchar(max)", Refused(tooLong).Single().StoreType);
        using var longest = ByName(customers => customers.Property(x => x.Name).HasMaxLength(4000));
        CollectionAssert.AreEqual(new[] { CreateByName }, Creates(longest));

        using var stated = ByName(customers => customers.Property(x => x.Name).HasColumnType("VARCHAR(MAX)").HasMaxLength(100));
        Assert.AreEqual("VARCHAR(MAX)", Refused(stated).Single().StoreType);
    }

    /// <summary>
    /// The finding names the property as the declaration has it, and the column is found under its
    /// own name: through a complex property, under a stated column name, and for a JSON
    /// document, whose column is <c>nvarchar(max)</c> until the model states its type.
    /// </summary>
    [TestMethod]
    public void The_property_is_named_by_its_path_whatever_its_column_is_called()
    {
        static TicketDb ByCity(int? length) => Tickets.Of(modelBuilder =>
        {
            var invoices = IndexModels.Invoices(modelBuilder);
            invoices.ComplexProperty(x => x.Billing, billing => billing.Property(x => x.City).HasColumnName("Town").Metadata.SetMaxLength(length));
            invoices.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Billing.City, name: "IX_town")]);
        });

        using var city = ByCity(null);
        Assert.AreEqual("Billing.City", Refused(city).Single().Property);
        using var withALength = ByCity(80);
        CollectionAssert.AreEqual(new[] { "CREATE NONCLUSTERED INDEX [IX_town] ON [Invoices] ([Town]);" }, Creates(withALength));

        static TicketDb ByTheDocument(string? type) => Tickets.Of(modelBuilder =>
        {
            var tickets = Tickets.Table(modelBuilder, document: true);
            if (type is not null) tickets.ComplexProperty(x => x.Settings, settings => settings.ToJson().HasColumnType(type));
            tickets.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Settings, name: "IX_settings")]);
        });

        using var document = ByTheDocument(null);
        Assert.AreEqual("Settings", Refused(document).Single().Property);
        using var typed = ByTheDocument("nvarchar(400)");
        CollectionAssert.AreEqual(new[] { "CREATE NONCLUSTERED INDEX [IX_settings] ON [Tickets] ([Settings]);" }, Creates(typed));
    }

    /// <summary>
    /// EF Core has <c>nvarchar(max)</c> for a computed string without a length and writes no type
    /// into the column's statement, so the server gives the column its expression's type: this one
    /// is <c>nvarchar(81)</c> there, and a key it takes
    /// (<c>A_computed_key_is_the_type_of_its_expression_to_the_server</c>). It is the way the
    /// package itself names for a key that is an expression, so it is not refused.
    /// </summary>
    [TestMethod]
    public void A_computed_key_is_not_judged_by_the_type_the_model_has_for_it()
    {
        using var context = Contexts.Of<KeyTypeModels.ByAComputedColumn>();

        Assert.AreEqual("nvarchar(max)", context.Relational().Tables.Single().FindColumn("Tag")!.StoreType);
        CollectionAssert.AreEqual(new[] { "CREATE NONCLUSTERED INDEX [IX_tagged] ON [Tickets] ([Tag]);" }, Creates(context));
    }

    /// <summary>
    /// The model does not create a table that is excluded from migrations, so the column may have
    /// a length the model does not know of (decided by the maintainer on 2026-12-22 with #405):
    /// the index is the server's to judge.
    /// </summary>
    [TestMethod]
    public void A_key_on_a_table_excluded_from_migrations_is_not_judged()
    {
        using var context = Contexts.Of<KeyTypeModels.OnAnExcludedTable>();

        CollectionAssert.AreEqual(new[] { CreateByName }, context.First().Shape());
    }

    // ── Where the index lands ──

    /// <summary>The check reads each table the index lands on: on the root of a TPC hierarchy one finding for each table.</summary>
    [TestMethod]
    public void A_key_is_checked_in_each_table_the_index_lands_on()
    {
        static TicketDb ByCode(int? length) => Tickets.Of(modelBuilder =>
        {
            modelBuilder.Entity<Document>(document =>
            {
                document.UseTpcMappingStrategy();
                document.Property(x => x.Code).Metadata.SetMaxLength(length);
                document.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Code, name: "IX_documents_code")]);
            });
            modelBuilder.Entity<Letter>().ToTable("Letters", "post");
            modelBuilder.Entity<Memo>().ToTable("Memos");
        });

        using var without = ByCode(null);
        CollectionAssert.AreEquivalent(new[] { "post.Letters", "Memos" }, Refused(without).Select(finding => finding.Table).ToList());
        using var withALength = ByCode(20);
        Assert.HasCount(2, Creates(withALength));
    }

    // ── Beside the other findings, a snapshot, the verifier ──

    /// <summary>
    /// Every finding at once: the package's three, of three indexes on one table, and the
    /// kernel's collision arrive in one exception.
    /// </summary>
    [TestMethod]
    public void Findings_of_every_kind_arrive_in_one_exception()
    {
        using var context = Tickets.Of(modelBuilder =>
        {
            var tickets = Tickets.Table(modelBuilder);
            tickets.Property(x => x.Title).Metadata.SetMaxLength(null);
            tickets.HasIndex(x => x.Rank, "IX_ranked");
            tickets.DeclareSqlServer(ss =>
            [
                ss.Clustered(x => x.Rank, name: "CX_tickets"),
                ss.Nonclustered(x => x.Title, name: "IX_titled"),
                ss.Nonclustered(x => x.QueueId, where: x => x.Tag != "spam", name: "IX_filtered"),
                ss.Nonclustered(x => x.QueueId, name: "IX_ranked"),
            ]);
        });

        CollectionAssert.AreEquivalent(
            new[] { "SK1001", "SK3001", "SK3002", "SK3003" },
            context.RefusedBothWays().Diagnostics.Select(finding => finding.Id).ToList());
    }

    /// <summary>
    /// A snapshot that holds such an index, as one scaffolded before the check, is read on either
    /// side of a diff: only the context's own model is checked. The way off it alters the column
    /// and leaves nothing of the old index.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_a_key_the_server_does_not_take_is_read_both_ways()
    {
        using var before = ByName();
        _ = before.RefusedBothWays();
        using var now = ByName(customers => customers.Property(x => x.Name).HasMaxLength(100));

        // Written by EF Core's snapshot generator alone: scaffolded as a migration, the model is
        // refused first, as it is now.
        var snapshot = before.WrittenSnapshot();

        string[] shape = ["DROP INDEX [IX_Customers_Name] ON [Customers];", "AlterColumnOperation", CreateByName];
        var differ = now.GetService<IMigrationsModelDiffer>();
        CollectionAssert.AreEqual(shape, differ.GetDifferences(snapshot, now.Relational()).Shape());
        CollectionAssert.AreEqual(shape, differ.GetDifferences(now.Relational(), snapshot).Shape());
    }

    /// <summary>The verifier refuses the model as the planner does, before it opens a connection: the server of this context's connection string is not there.</summary>
    [TestMethod]
    public async Task The_verifier_refuses_the_model_as_the_diff_does()
    {
        using var context = ByName();

        var refusal = await Assert.ThrowsExactlyAsync<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync());

        Assert.AreEqual(context.RefusedBothWays().Message, refusal.Message);
        Assert.AreEqual(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }
}
