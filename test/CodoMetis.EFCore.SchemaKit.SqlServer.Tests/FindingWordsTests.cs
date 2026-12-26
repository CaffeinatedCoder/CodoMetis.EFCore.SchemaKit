using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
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
    /// <remarks>
    /// Every way out tells its reader to do something but one: where the form of a condition is the
    /// reason and nothing is to say about that form, the way out is the forms a filter takes.
    /// </remarks>
    [TestMethod]
    public void Every_finding_names_a_thing_by_one_word_and_in_one_format()
        => FindingWords.Hold(typeof(SqlServerIndex).Assembly, [.. RefusalTableTests.RefusedModels, .. WaysOutTests.Out.RefusedModels], SqlServerStrings.WhatAFilterTakes);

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
            SK3004 table=s.Party, object=SqlServer.Index nonclustered 'ix_customers_city' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.FindingCustomer, column=Address, member=City
            SK3004 table=t.Party, object=SqlServer.Index nonclustered 'ix_suppliers_city' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.FindingSupplier, column=Address, member=City
            """,
            Found((ss, name) => ss.Nonclustered(x => x.Address.City, name: name), "ix_customers_city", "ix_suppliers_city"));

    /// <summary>A statement that is not carried is said of its index too, which was named in the statement's text alone.</summary>
    [TestMethod]
    public void A_line_that_is_GO_in_two_indexes_is_two_findings()
        => Assert.AreEqual(
            """
            SK3005 table=s.Party, object=SqlServer.Index nonclustered 'ix' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.FindingCustomer, statement=CREATE NONCLUSTERED INDEX [ix] ON [s].[Party] ([Rank]) WHERE [Rank] > 1 /*
            GO
            */
            SK3005 table=t.Party, object=SqlServer.Index nonclustered 'ix' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.FindingSupplier, statement=CREATE NONCLUSTERED INDEX [ix] ON [t].[Party] ([Rank]) WHERE [Rank] > 1 /*
            GO
            */
            """,
            Found((ss, name) => ss.Nonclustered(x => x.Rank, where: x => Sql.Raw<bool>("[Rank] > 1 /*\nGO\n*/"), name: name), "ix", "ix"));

    /// <summary>
    /// The message of <c>SK3005</c>, whole: what is true of each of the three texts, the reason, the way
    /// out, and the statement at its end, which is where a reader finds the text that is meant. Each
    /// reason is written out, since it says what a test shows and no more (#677): of a line that is
    /// GO, <c>A_line_that_is_GO_inside_a_constant_is_not_cut_by_EF_Cores_commands</c>; of a backslash,
    /// <c>A_backslash_at_the_end_of_a_line_is_taken_out_of_a_constant</c>; of a line break in a quote,
    /// <c>A_line_break_is_written_anew_by_EF_Cores_commands</c> and
    /// <c>A_line_break_in_a_name_is_another_name_on_another_way</c>.
    /// </summary>
    [TestMethod]
    [DataRow("[Rank] > 1 /*\nGO\n*/",
        "The statement has a line that begins with GO. EF Core runs the statement whole when it applies the migration itself, but a tool that cuts a script " +
        "into batches at such a line may cut inside the statement too, and it is not known of every tool whether it does.",
        "Put something in front of GO on its line.")]
    [DataRow("[Rank] > 1 /* \\\n */",
        "The statement has a backslash at the end of a line. SQL Server reads a backslash before a line break in a constant as a line that goes on, " +
        "and takes both out, so it would run another text than the one the model has.",
        "Put something after the backslash on its line, or end the line elsewhere.")]
    [DataRow("[Rank] <> N'a\nb'",
        "The statement has a line break inside a string or a delimited name. EF Core writes the line breaks of a migration anew when it runs it by commands, " +
        "as the machine's own, and an idempotent script indents every line, so the value or the name would not be the same on every way.",
        "Keep the string or the name on one line.")]
    public void The_message_of_a_text_that_is_not_carried_says_why_what_to_do_and_the_statement(string where, string reason, string wayOut)
    {
        using var context = Leaving.Context(SqlServer, modelBuilder => modelBuilder.Entity<FindingCustomer>().ToTable("Party", "s").Ignore(x => x.Address)
            .DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Rank")]) { Name = "ix", Where = new Predicate(SqlTemplate.Raw(where)) }]));

        var finding = (TextNotCarried)FindingWords.Findings(context).Single();
        Assert.AreEqual(reason, finding.Reason);
        StringAssert.StartsWith(finding.WayOut, wayOut);
        Assert.AreEqual(
            "SK3005: the statement that creates SqlServer.Index nonclustered 'ix' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.FindingCustomer on the table 's.Party' holds text that is not carried as it is " +
            $"on every way a migration is applied. {finding.Reason} {finding.WayOut} The statement: 'CREATE NONCLUSTERED INDEX [ix] ON [s].[Party] ([Rank]) WHERE {where}'.",
            finding.Message);
    }

    /// <summary>The line the root README prints of a finding, as its sample writes one.</summary>
    [TestMethod]
    public void The_README_shows_the_details_as_its_sample_prints_them()
    {
        using var context = Leaving.Context(SqlServer, modelBuilder => modelBuilder.Entity<FindingOrder>().ToTable("Orders", "dbo")
            .DeclareSqlServer(ss => [ss.Clustered(x => x.PlacedAt, name: "CX_orders_placed")]));

        var finding = FindingWords.Findings(context).Single();
        var printed = $"{finding.Id}: {string.Join(", ", finding.Details)}".Replace(typeof(FindingOrder).FullName!, "Shop.Order", StringComparison.Ordinal);
        var shown = File.ReadAllLines(Path.Combine(RepositoryLayout.Root, "README.md")).Single(line => line.StartsWith("SK3001: ", StringComparison.Ordinal));
        StringAssert.StartsWith(printed, shown);
    }

    /// <summary>
    /// The type of a sparse key is the type alone, and that the column is sparse is said beside it. It
    /// is said of a nonclustered index too, where the type is what is not taken. Where the type is one
    /// a key has, the message says that the column is sparse and does not say that the type is refused.
    /// </summary>
    [TestMethod]
    [DataRow(true, 50, "nvarchar(50)", "and its column of the type 'nvarchar(50)' is sparse, which the key of a clustered index cannot be on SQL Server.")]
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
