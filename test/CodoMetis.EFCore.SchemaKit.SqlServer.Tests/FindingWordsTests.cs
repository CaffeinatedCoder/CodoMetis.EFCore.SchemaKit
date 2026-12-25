using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

public sealed class FindingAddress
{
    public string City { get; set; } = "";
}

public abstract class FindingParty
{
    public int Id { get; set; }
    public int Rank { get; set; }
    public FindingAddress Address { get; set; } = new();
}

public sealed class FindingCustomer : FindingParty;

public sealed class FindingSupplier : FindingParty;

public sealed class FindingOrder
{
    public int Id { get; set; }
    public DateTime PlacedAt { get; set; }
}

/// <summary>
/// The words of the package's findings (#653), and that two objects with one mistake are two
/// findings, each with its object and its table (#652).
/// </summary>
[TestClass]
public sealed class FindingWordsTests
{
    /// <summary>
    /// One thing has one name and one format in the details of every kind the package has, on a real
    /// finding of each. A kind that is added needs a model here.
    /// </summary>
    [TestMethod]
    public void Every_finding_names_a_thing_by_one_word_and_in_one_format()
        => FindingWords.Hold(typeof(SqlServerIndex).Assembly, [.. RefusalTableTests.RefusedModels, .. WaysOutTests.Out.RefusedModels]);

    private static void SqlServer(DbContextOptionsBuilder<ModelOf> options) => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit());

    /// <summary>One declaration on each of two tables of one name in two schemas: what is refused of the one is refused of the other.</summary>
    private static string Found(Func<SqlServerSchema<FindingParty>, string, ISqlServerDeclaration<FindingParty>> declare, string first, string second)
    {
        using var context = Leaving.Context(SqlServer, modelBuilder =>
        {
            On<FindingCustomer>("s", first);
            On<FindingSupplier>("t", second);

            void On<TParty>(string schema, string name) where TParty : FindingParty
                => modelBuilder.Entity<TParty>().ToTable("Party", schema)
                    .DeclareSqlServer(_ => [declare(SqlServerSchema.For<FindingParty>(), name)])
                    .ComplexProperty(x => x.Address, address => address.ToJson());
        });

        return string.Join("\n", FindingWords.Findings(context).Select(finding => $"{finding.Id} " + string.Join(", ", finding.Details.Where(detail => detail.Key is not ("wayOut" or "reason")).Select(detail => $"{detail.Key}={detail.Value}"))));
    }

    [TestMethod]
    public void A_member_as_a_key_of_two_indexes_is_two_findings()
        => Assert.AreEqual(
            """
            SK3004 table=s.Party, object=SqlServer.Index nonclustered 'ix_customers_city' on FindingCustomer, column=Address, member=City
            SK3004 table=t.Party, object=SqlServer.Index nonclustered 'ix_suppliers_city' on FindingSupplier, column=Address, member=City
            """,
            Found((ss, name) => ss.Nonclustered(x => x.Address.City, name: name), "ix_customers_city", "ix_suppliers_city"));

    /// <summary>A statement that is not carried is said of its index too, which was named in the statement's text alone.</summary>
    [TestMethod]
    public void A_line_that_is_GO_in_two_indexes_is_two_findings()
        => Assert.AreEqual(
            """
            SK3005 table=s.Party, object=SqlServer.Index nonclustered 'ix' on FindingCustomer, statement=CREATE NONCLUSTERED INDEX [ix] ON [s].[Party] ([Rank]) WHERE [Rank] > 1 /*
            GO
            */
            SK3005 table=t.Party, object=SqlServer.Index nonclustered 'ix' on FindingSupplier, statement=CREATE NONCLUSTERED INDEX [ix] ON [t].[Party] ([Rank]) WHERE [Rank] > 1 /*
            GO
            */
            """,
            Found((ss, name) => ss.Nonclustered(x => x.Rank, where: x => Sql.Raw<bool>("[Rank] > 1 /*\nGO\n*/"), name: name), "ix", "ix"));

    /// <summary>The line the root README prints of a finding, as its sample writes one.</summary>
    [TestMethod]
    public void The_README_shows_the_details_as_its_sample_prints_them()
    {
        using var context = Leaving.Context(SqlServer, modelBuilder => modelBuilder.Entity<FindingOrder>().ToTable("Orders", "dbo")
            .DeclareSqlServer(ss => [ss.Clustered(x => x.PlacedAt, name: "CX_orders_placed")]));

        var finding = FindingWords.Findings(context).Single();
        var printed = $"{finding.Id}: {string.Join(", ", finding.Details)}".Replace("FindingOrder", "Order", StringComparison.Ordinal);
        var shown = File.ReadAllLines(Path.Combine(RepositoryLayout.Root, "README.md")).Single(line => line.StartsWith("SK3001: ", StringComparison.Ordinal));
        StringAssert.StartsWith(printed, shown);
    }

    /// <summary>
    /// The type of a sparse key is the type alone, and that the column is sparse is said beside it. It
    /// is said of a nonclustered index too, where the type is what is not taken.
    /// </summary>
    [TestMethod]
    [DataRow(true, 50, "nvarchar(50)", "is sparse and has the type 'nvarchar(50)', which SQL Server does not take as the key of a clustered index.")]
    [DataRow(true, null, "nvarchar(max)", "is sparse and has the type 'nvarchar(max)', which SQL Server does not take as the key of an index.")]
    [DataRow(false, null, "nvarchar(max)", "is sparse and has the type 'nvarchar(max)', which SQL Server does not take as the key of an index.")]
    public void A_sparse_key_says_its_type_and_that_it_is_sparse(bool clustered, int? length, string storeType, string says)
    {
        using var context = Tickets.Of(modelBuilder =>
        {
            var tickets = Tickets.Table(modelBuilder);
            tickets.HasKey(x => x.Id).IsClustered(false);
            tickets.Property(x => x.Tag).IsRequired(false).IsSparse().Metadata.SetMaxLength(length);
            tickets.DeclareSqlServer(ss => [clustered ? ss.Clustered(x => x.Tag, name: "ix") : ss.Nonclustered(x => x.Tag, name: "ix")]);
        });

        var finding = (KeyNotTaken)FindingWords.Findings(context).Single();
        Assert.AreEqual((storeType, true, storeType, "true"), (finding.StoreType, finding.Sparse, finding.Details["storeType"], finding.Details["sparse"]));
        StringAssert.Contains(finding.Message, says);
        Assert.AreEqual(clustered, finding.WayOut.Contains("IsSparse()", StringComparison.Ordinal));
    }
}
