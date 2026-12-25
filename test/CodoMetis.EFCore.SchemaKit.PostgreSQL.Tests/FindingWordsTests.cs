using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public sealed class FindingAddress
{
    public string City { get; set; } = "";
    public DateOnly Since { get; set; }
    public FindingInner Inner { get; set; } = new();
}

public sealed class FindingInner
{
    public string Deeper { get; set; } = "";
}

public abstract class FindingParty
{
    public int Id { get; set; }
    public int Rank { get; set; }
    public FindingAddress Address { get; set; } = new();
}

public sealed class FindingCustomer : FindingParty;

public sealed class FindingSupplier : FindingParty;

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
        => FindingWords.Hold(typeof(PgIndex).Assembly, [.. RefusalTableTests.RefusedModels, .. WaysOutTests.Out.RefusedModels]);

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    /// <summary>One declaration on each of two tables of one name in two schemas: what is refused of the one is refused of the other.</summary>
    private static string Found(Func<PgSchema<FindingParty>, string, IPgDeclaration<FindingParty>> declare, string first = "ix", string second = "ix")
    {
        using var context = Leaving.Context(Npgsql, modelBuilder =>
        {
            On<FindingCustomer>("s", first);
            On<FindingSupplier>("t", second);

            void On<TParty>(string schema, string name) where TParty : FindingParty
                => modelBuilder.Entity<TParty>().ToTable("Party", schema)
                    .DeclarePostgres(_ => [declare(PgSchema.For<FindingParty>(), name)])
                    .ComplexProperty(x => x.Address, address =>
                    {
                        address.ToJson();
                        address.ComplexProperty(x => x.Inner).Property(x => x.Deeper).HasJsonPropertyName("null");
                    });
        });

        return string.Join("\n", FindingWords.Findings(context).Select(finding => $"{finding.Id} " + string.Join(", ", finding.Details.Where(detail => detail.Key != "wayOut").Select(detail => $"{detail.Key}={detail.Value}"))));
    }

    [TestMethod]
    public void A_member_that_is_a_cast_in_two_indexes_is_two_findings()
        => Assert.AreEqual(
            """
            SK4002 table=s.Party, object=Pg.Index btree 's.ix' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.FindingCustomer, property=Address.Since, storeType=date
            SK4002 table=t.Party, object=Pg.Index btree 't.ix' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.FindingSupplier, property=Address.Since, storeType=date
            """,
            Found((pg, name) => pg.BTree(x => x.Address.Since, name: name)));

    [TestMethod]
    public void A_name_read_as_null_in_two_indexes_is_two_findings()
        => Assert.AreEqual(
            """
            SK4003 table=s.Party, object=Pg.Index btree 's.ix_deeper' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.FindingCustomer, column=Address, member=Inner.null, name=null
            SK4003 table=t.Party, object=Pg.Index btree 't.ix_deeper2' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.FindingSupplier, column=Address, member=Inner.null, name=null
            """,
            Found((pg, name) => pg.BTree(x => x.Address.Inner.Deeper, name: name), "ix_deeper", "ix_deeper2"));

    [TestMethod]
    public void An_operator_class_of_another_type_in_two_indexes_is_two_findings()
        => Assert.AreEqual(
            """
            SK4004 table=s.Party, object=Pg.Index btree 's.ix' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.FindingCustomer, property=Rank, operatorClass=text_pattern_ops, method=btree, storeType=integer
            SK4004 table=t.Party, object=Pg.Index btree 't.ix' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.FindingSupplier, property=Rank, operatorClass=text_pattern_ops, method=btree, storeType=integer
            """,
            Found((pg, name) => pg.BTree([pg.Key(x => x.Rank).Ops(new BTreeOpClass("text_pattern_ops"))], name: name)));

    [TestMethod]
    public void An_included_member_in_two_indexes_is_two_findings()
        => Assert.AreEqual(
            """
            SK4005 table=s.Party, object=Pg.Index btree 's.ix' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.FindingCustomer, property=Address.City
            SK4005 table=t.Party, object=Pg.Index btree 't.ix' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.FindingSupplier, property=Address.City
            """,
            Found((pg, name) => pg.BTree(x => x.Rank, include: [x => x.Address.City], name: name)));

    /// <summary>Within one index it is one finding, however often the index reads the member.</summary>
    [TestMethod]
    public void A_name_read_as_null_twice_in_one_index_is_one_finding_of_it()
        => Assert.HasCount(2, Found((pg, name) => pg.BTree(x => x.Address.Inner.Deeper, where: x => x.Address.Inner.Deeper != "a", name: name)).Split('\n'));
}
