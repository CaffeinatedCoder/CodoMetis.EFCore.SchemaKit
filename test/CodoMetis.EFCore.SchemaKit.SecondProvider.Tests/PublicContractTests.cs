using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Sqlite;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// The audit of #119, where a row of it is a fact about the contract's types and needs no server:
/// what a package outside the repository is handed, and what it is not.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PublicContractTests
{
    private static readonly Assembly Kernel = typeof(ISchemaDialect).Assembly;

    /// <summary>
    /// The premise of the whole project: what compiles here compiles against the public contract.
    /// The kernel grants its own tests its internals and nobody else, the PostgreSQL package and
    /// this assembly included.
    /// </summary>
    [TestMethod]
    public void The_kernel_grants_this_assembly_no_internals()
        => CollectionAssert.AreEqual(
            new[] { "CodoMetis.EFCore.SchemaKit.Tests" },
            Kernel.GetCustomAttributes<InternalsVisibleToAttribute>().Select(grant => grant.AssemblyName).ToList());

    // ── Identifier, SqlName, SqlOperator, SqlFragment ──

    /// <summary>
    /// None of the values a dialect returns can be made outside the kernel. So a dialect is a
    /// class derived from <see cref="SchemaDialect" /> that calls its base for every value: one
    /// that implements <see cref="ISchemaDialect" /> itself has nothing to return.
    /// </summary>
    [TestMethod]
    [DataRow(typeof(Identifier))]
    [DataRow(typeof(SqlName))]
    [DataRow(typeof(SqlOperator))]
    [DataRow(typeof(SqlFragment))]
    public void A_value_of_a_statement_has_no_public_constructor(Type value)
        => Assert.AreEqual(0, value.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length);

    /// <summary>
    /// A dialect outside the repository says how its server writes a collation, through the
    /// contract alone (issue 397): the probe's makes a bare name of it, by the method only a
    /// class derived from the kernel's dialect can call, and every other name is delimited.
    /// The control is the kernel's own dialect on the same provider, whose collation is a name
    /// like any other. What the server says of the two is
    /// <c>A_name_the_database_defines_is_taken_as_a_dialect_can_say_it</c>.
    /// </summary>
    [TestMethod]
    public void A_dialect_of_ones_own_says_that_a_collation_is_written_bare()
    {
        using var context = Contexts.SqlServer<Sales.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        Assert.AreEqual(nameof(ProbeSqlServerDialect), dialect.GetType().Name);

        Assert.IsTrue(dialect.Collation("Latin1_General_100_CI_AS").IsBare);
        Assert.AreEqual("Latin1_General_100_CI_AS", dialect.Delimit(dialect.Collation("Latin1_General_100_CI_AS")));
        Assert.AreEqual("[primary]", dialect.Delimit(dialect.Name("primary")));
        Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Collation("[Latin1_General_100_CI_AS]"));

        using var kernel = Contexts.SqlServer<Sales.Bare>(dialect: false);
        var kernels = kernel.GetService<ISchemaDialect>();
        Assert.AreEqual("[Latin1_General_100_CI_AS]", kernels.Delimit(kernels.Collation("Latin1_General_100_CI_AS")));
    }

    /// <summary>
    /// The operator grammar of every dialect is the base's, which is PostgreSQL's: neither probe
    /// overrides it, and on both providers PostgreSQL's operators get through and the operators
    /// that are words do not. An override could refuse more. It could accept nothing the base
    /// refuses, since only the base can make the value
    /// (<see cref="A_value_of_a_statement_has_no_public_constructor" />).
    /// </summary>
    [TestMethod]
    public void The_operator_grammar_of_both_providers_is_PostgreSQLs()
    {
        using var sqlServer = Contexts.SqlServer<Sales.Bare>();
        using var sqlite = Contexts.Sqlite<People.Bare>();

        foreach (var dialect in new[] { sqlServer.GetService<ISchemaDialect>(), sqlite.GetService<ISchemaDialect>() })
        {
            Assert.AreEqual("&&", dialect.Operator("&&").Token, "PostgreSQL's overlap, which neither database has.");
            Assert.AreEqual("-|-", dialect.Operator("-|-").Token);

            Assert.ThrowsExactly<ArgumentException>(() => dialect.Operator("LIKE"));
            Assert.ThrowsExactly<ArgumentException>(() => dialect.Operator("IS NOT"));
            Assert.ThrowsExactly<ArgumentException>(() => dialect.Operator("GLOB"));
        }
    }

    // ── KeyTarget.Of, Predicate.Of ──

    private sealed class Flagged
    {
        public string Name { get; set; } = "";
        public bool Active { get; set; }
    }

    /// <summary>
    /// A lambda is translated for one provider, and the factories take that provider's spelling
    /// (#132). The kernel has none: a package derives its own from <see cref="SqlSpelling" />
    /// (#184), as the two of this project do, and what a lambda becomes is that database's SQL.
    /// </summary>
    [TestMethod]
    public void A_package_spells_a_lambda_with_a_spelling_of_its_own()
    {
        Assert.IsTrue(typeof(SqlSpelling).IsAbstract);
        Assert.AreEqual(0, typeof(SqlSpelling).GetProperties(BindingFlags.Public | BindingFlags.Static).Length);

        // SQL Server has no boolean expression that is a column (SqlServerSpellingLiveTests): its
        // spelling compares the bit. A value compared with a property is the mapping's to write.
        Assert.AreEqual("{Active} = CAST(1 AS bit)", Bound.Where<Flagged>(x => x.Active));
        Assert.AreEqual("{Active} = CAST(0 AS bit)", Bound.Where<Flagged>(x => !x.Active));
        Assert.AreEqual("{Active} = CAST(1 AS bit)", Bound.Where<Flagged>(x => x.Active == true));

        Assert.AreEqual(new KeyTarget.Template(SqlTemplate.FromPlaceholders("trim({Name})")), Bound.Key((Flagged x) => x.Name.Trim()));

        // A method the spelling has no entry for is refused where the lambda is written.
        Assert.ThrowsExactly<NotSupportedException>(() => KeyTarget.Of((Expression<Func<Flagged, string>>)(x => x.Name.TrimEnd()), ProbeSqliteSpelling.Instance));
    }

    /// <summary>
    /// SQLite takes what its spelling writes for <c>Trim</c>. What PostgreSQL's queries write for
    /// it, it refuses twice over: the string that begins with <c>E</c> is a syntax error, and
    /// with a string of its own SQLite has no function called <c>btrim</c>.
    /// </summary>
    [TestMethod]
    public void SQLite_takes_what_its_spelling_writes_for_Trim()
    {
        var trimmed = ((KeyTarget.Template)Bound.Key((Person x) => x.Name.Trim())).Sql.ToString().Replace("{Name}", "\"Name\"");
        Assert.AreEqual("""trim("Name")""", trimmed);

        using var database = new SqliteDatabase();
        database.Execute("""CREATE TABLE "People" ("Id" INTEGER PRIMARY KEY, "Name" TEXT)""");
        string Refused(string key) => Assert.ThrowsExactly<SqliteException>(() => database.Execute($"""CREATE INDEX "IX_trimmed" ON "People" ({key})""")).Message;

        StringAssert.Contains(Refused("""btrim("Name", E' \t\n\r')"""), """near "' \t\n\r'": syntax error""");
        StringAssert.Contains(Refused("""btrim("Name", ' ')"""), "no such function: btrim");

        database.Execute($"""CREATE INDEX "IX_trimmed" ON "People" ({trimmed})""");
    }

    // ── Dependency.SchemaObject, QualifiedName, SchemaScope ──

    /// <summary>
    /// An index of SQL Server is named within its table, so its descriptor's name has no schema
    /// and its scope is the table: the two together are its identity, and the planner tells two
    /// indexes of one name apart by them. A dependency on a schema object holds the scope beside
    /// the owner and the name (#195), so it says which of the two it means.
    /// </summary>
    [TestMethod]
    public void A_dependency_on_an_index_says_which_tables_index_it_means()
    {
        using var context = Contexts.SqlServer<Sales.TwoTables>();
        _ = context.FirstMigration();
        var resolved = context.Contributor<ProbeIndexContributor>().Resolved;
        var (onOrders, onInvoices) = (resolved.First(index => index.Table.Name.Name == "Orders"), resolved.First(index => index.Table.Name.Name == "Invoices"));

        Assert.AreNotEqual(onOrders.Scope, onInvoices.Scope);
        Assert.AreEqual(onOrders.Name, onInvoices.Name);
        Assert.AreNotEqual(
            new Dependency.SchemaObject(ProbeIndex.OwnerId, onOrders.Scope, onOrders.Name),
            new Dependency.SchemaObject(ProbeIndex.OwnerId, onInvoices.Scope, onInvoices.Name));
        Assert.AreEqual(
            new Dependency.SchemaObject(ProbeIndex.OwnerId, onOrders.Scope, onOrders.Name),
            new Dependency.SchemaObject(ProbeIndex.OwnerId, onOrders.Scope, onOrders.Name));
    }

    // ── NameClaim, SchemaDialect.Claims ──

    /// <summary>
    /// The dialect is asked where the names of EF Core's objects are taken, for the kinds of a
    /// closed list, and says itself what its provider's model takes beyond them (#392): a default
    /// of SQL Server is a constraint with a name of its own in the schema, which the list has no
    /// kind for. The audit of #119 found that an object of the schema that takes the name could
    /// not be seen colliding.
    /// </summary>
    [TestMethod]
    public void A_dialect_of_ones_own_says_the_name_of_a_default()
    {
        using var context = Contexts.SqlServer<Sales.WithANamedDefault>();
        var probe = context.Contributor<ProbeIndexContributor>();
        var dialect = (ProbeSqlServerDialect)context.GetService<ISchemaDialect>();

        // The control: an index is no object of the schema, and the kernel asks about no default.
        Assert.IsNull(context.Collisions());
        CollectionAssert.Contains(dialect.Asked, (SchemaModelObject.PrimaryKey, "PK_Orders"));
        Assert.IsFalse(dialect.Asked.Any(question => question.Name == "DF_Orders_Total"), string.Join(", ", dialect.Asked));

        probe.ClaimedAs = index => [new NameClaim(ProbeSqlServerDialect.SchemaObjects, new SchemaScope.Schema(index.Table.Schema), dialect.Identifier("DF_Orders_Total"))];
        var collision = (SchemaDiagnostic.NameCollision)context.Collisions()!.Diagnostics.Single();
        Assert.AreEqual("the default 'DF_Orders_Total' of 'Orders'", collision.Second);
    }
}
