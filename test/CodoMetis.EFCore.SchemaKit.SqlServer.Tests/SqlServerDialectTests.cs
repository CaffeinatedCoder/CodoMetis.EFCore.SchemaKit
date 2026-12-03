using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// What SQL Server's dialect says, without a server (#377). Each answer is a claim about the
/// server, and <c>Integration/SqlServerDialectLiveTests</c> asks SQL Server 2022 the same.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerDialectTests
{
    private static ISchemaDialect Dialect<TModel>(out Db<TModel> context)
        where TModel : ITestModel
    {
        context = Contexts.Of<TModel>();
        return context.Dialect();
    }

    [TestMethod]
    public void A_table_without_a_schema_is_in_dbo()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
            Assert.AreEqual("dbo", dialect.DefaultSchema?.Name);
    }

    /// <summary>An identifier is written in brackets by the provider's helper, which doubles a closing one.</summary>
    [TestMethod]
    public void An_identifier_is_written_in_brackets()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            Assert.AreEqual("[Orders]", dialect.Delimit(dialect.Identifier("Orders")));
            Assert.AreEqual("[select]", dialect.Delimit(dialect.Identifier("select")));
            Assert.AreEqual("[a]]b]", dialect.Delimit(dialect.Identifier("a]b")));
            Assert.AreEqual(";", dialect.StatementTerminator);
        }
    }

    /// <summary>
    /// SQL Server keeps 128 of a name, counted as .NET counts a string's length. A model can
    /// state a shorter limit for its own names and not a longer one: what the server keeps is not
    /// the model's to say.
    /// </summary>
    [TestMethod]
    public void A_name_is_at_most_128_long_whatever_the_model_states()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            Assert.AreEqual(128, dialect.Identifier(new string('a', 128)).Name.Length);
            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Identifier(new string('a', 129)));
            StringAssert.Contains(refused.Message, "is 129 long and this database keeps 128");

            // A character outside the Basic Multilingual Plane is two of the 128, here and on the server.
            Assert.AreEqual(128, dialect.Identifier(string.Concat(Enumerable.Repeat("😀", 64))).Name.Length);
            Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Identifier(string.Concat(Enumerable.Repeat("😀", 64)) + "a"));
        }

        var longer = Dialect<Models.ALongerLimitOfItsOwn>(out var stated);
        using (stated)
        {
            Assert.AreEqual(200, stated.DesignTimeModel().GetMaxIdentifierLength());
            Assert.ThrowsExactly<InvalidOperationException>(() => longer.Identifier(new string('a', 129)));
        }

        var shorter = Dialect<Models.AShorterLimitOfItsOwn>(out var kept);
        using (kept)
        {
            Assert.AreEqual(30, shorter.Identifier(new string('a', 30)).Name.Length);
            Assert.ThrowsExactly<InvalidOperationException>(() => shorter.Identifier(new string('a', 31)));

            // A name the database defines is held to the server's limit, not to the model's.
            Assert.AreEqual(128, shorter.Name(new string('c', 128)).Name.Length);
            var named = Assert.ThrowsExactly<InvalidOperationException>(() => shorter.Name(new string('c', 129)));
            StringAssert.Contains(named.Message, "is 129 long and SQL Server keeps 128");
        }
    }

    /// <summary>
    /// A name the database defines is written in brackets, in any case: the kernel writes a
    /// lower-case one bare, and <c>primary</c>, the filegroup every database has, is then the
    /// keyword (Msg 156, <c>A_name_the_database_defines_is_taken_in_brackets_unless_it_is_a_collation</c>).
    /// </summary>
    [TestMethod]
    public void A_name_the_database_defines_is_written_in_brackets()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            Assert.AreEqual("[primary]", dialect.Delimit(dialect.Name("primary")));
            Assert.AreEqual("[PRIMARY]", dialect.Delimit(dialect.Name("PRIMARY")));
            Assert.AreEqual("[archive_2026]", dialect.Delimit(dialect.Name("archive_2026")));
            Assert.AreEqual("[a]]b]", dialect.Delimit(dialect.Name("a]b")));
        }

        // The control: the kernel's own rule, which the package's dialect replaces.
        using var alone = Contexts.KernelAlone<Models.Bare>();
        Assert.AreEqual("primary", alone.Dialect().Delimit(alone.Dialect().Name("primary")));
    }

    private static readonly SchemaModelObject[] Kinds = Enum.GetValues<SchemaModelObject>();

    /// <summary>
    /// Where SQL Server keeps the name of each kind of object EF Core creates: an index within
    /// its table, everything else in the schema, and a key in both, since it is built on an index
    /// of its name. The rows are held on the server by
    /// <c>Each_claim_is_refused_or_taken_by_the_server_as_the_dialect_says</c>.
    /// </summary>
    [TestMethod]
    public void The_dialect_says_where_SQL_Server_keeps_each_name()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            var orders = new TableRef(dialect.Identifier("sales"), dialect.Identifier("Orders"));
            var name = dialect.Identifier("N");

            string Claimed(SchemaModelObject kind) => string.Join(" + ", dialect.Claims(kind, orders, name).Select(claim => claim switch
            {
                NameClaim.Relation relation => $"schema {relation.Schema}: {relation.Name}",
                NameClaim.TableIndex index  => $"indexes of {index.Table}: {index.Name}",
                _                           => claim.ToString(),
            }));

            CollectionAssert.AreEqual(
                new[]
                {
                    "Table: schema sales: N",
                    "Index: indexes of sales.Orders: N",
                    "PrimaryKey: schema sales: N + indexes of sales.Orders: N",
                    "UniqueConstraint: schema sales: N + indexes of sales.Orders: N",
                    "ForeignKey: schema sales: N",
                    "CheckConstraint: schema sales: N",
                    "Sequence: schema sales: N",
                },
                Kinds.Select(kind => $"{kind}: {Claimed(kind)}").ToList());
        }
    }

    private const string Stamp = "CodoMetis:SchemaKit:Object";

    private static SqlOperation OutsideATransaction()
    {
        var operation = new SqlOperation { Sql = "ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;", SuppressTransaction = true };
        operation.AddAnnotation(Stamp, "the index 'IX_Orders_Number' on Order");
        return operation;
    }

    /// <summary>
    /// A statement that runs outside a transaction is carried by every way of applying a
    /// migration, the idempotent script among them (spike D, and
    /// <c>An_idempotent_script_carries_a_statement_outside_a_transaction</c> on the server). The
    /// kernel's own dialect refuses that script, since it does not know (#214): the control.
    /// </summary>
    [TestMethod]
    public void A_statement_outside_a_transaction_is_carried_on_every_path()
    {
        MigrationsSqlGenerationOptions[] ways =
        [
            MigrationsSqlGenerationOptions.Default,
            MigrationsSqlGenerationOptions.Script,
            MigrationsSqlGenerationOptions.Idempotent,
            MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent,
            MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent | MigrationsSqlGenerationOptions.NoTransactions,
        ];

        using (var context = Contexts.Of<Models.Bare>())
        {
            foreach (var way in ways)
            {
                Assert.IsNull(context.Dialect().WhyNotOutsideTransaction(way), way.ToString());

                var command = context.GetService<IMigrationsSqlGenerator>().Generate([OutsideATransaction()], context.DesignTimeModel(), way).Single();
                Assert.IsTrue(command.TransactionSuppressed, way.ToString());
                StringAssert.Contains(command.CommandText, "ALLOW_SNAPSHOT_ISOLATION ON");
            }
        }

        using var alone = Contexts.KernelAlone<Models.Bare>();
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => alone.GetService<IMigrationsSqlGenerator>().Generate(
            [OutsideATransaction()], alone.DesignTimeModel(), MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent));
        StringAssert.Contains(refused.Message, "the index 'IX_Orders_Number' on Order");
    }

    /// <summary>
    /// What the package does not say, and the kernel's dialect refuses for it: SQL Server has no
    /// extension, and an index of SQL Server takes no expression, so no member of a JSON document.
    /// </summary>
    [TestMethod]
    public void No_extension_is_installed_and_no_member_of_a_json_document_is_written()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        Assert.ThrowsExactly<InvalidOperationException>(() => dialect.EnsureExtension(dialect.Name("btree_gist"), context.DesignTimeModel(), null!));
        Assert.ThrowsExactly<InvalidOperationException>(() => dialect.JsonMember(
            new JsonMember(dialect.Identifier("Prefs"), ["Rank"], JsonMemberKind.Scalar, "int", null), null!));
    }
}
