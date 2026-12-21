using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Integration;

/// <summary>
/// Where SQL Server keeps a name once, and how it compares two, as the server says it. The rows
/// are what the probe's dialect and contributor claim (<c>SqlServerIndexMigrationTests</c>): what
/// is refused here is what the check refuses, and what is taken here the check lets through. Where
/// the two disagree the test says so, and that is a finding of #119.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerNameLiveTests
{
    private const string Tables =
        """
        CREATE TABLE Invoices (Id int NOT NULL CONSTRAINT PK_Invoices PRIMARY KEY, CustomerId int NOT NULL CONSTRAINT CK_other CHECK (CustomerId > 0));
        CREATE TABLE Orders (
            Id int NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
            CustomerId int NOT NULL CONSTRAINT CK_own CHECK (CustomerId > 0) CONSTRAINT FK_own REFERENCES Invoices (Id),
            Number nvarchar(40) NOT NULL CONSTRAINT AK_own UNIQUE,
            Total decimal(18,2) NOT NULL CONSTRAINT DF_own DEFAULT 0,
            ShippedAt datetime2 NULL);
        CREATE INDEX IX_own ON Orders (Number);
        CREATE INDEX IX_other ON Invoices (CustomerId);
        CREATE SEQUENCE Numbers;
        """;

    private static string Add(string name) => $"CREATE NONCLUSTERED INDEX [{name}] ON Orders (CustomerId) INCLUDE (Total) WHERE ShippedAt IS NULL";

    /// <summary>Msg 1913: an index or statistics of that name is on the table already. A key is one: it is built on an index of its name.</summary>
    [TestMethod]
    [DataRow("PK_Orders", DisplayName = "its table's primary key")]
    [DataRow("AK_own", DisplayName = "a unique constraint of its table")]
    [DataRow("IX_own", DisplayName = "an index of its table")]
    [DataRow("pk_orders", DisplayName = "its primary key in another case")]
    public void The_server_refuses_an_index_named_like(string name)
    {
        using var database = new SqlServerDatabase();
        database.Execute(Tables);

        var refused = Assert.ThrowsExactly<SqlException>(() => database.Execute(Add(name)));

        Assert.AreEqual(1913, refused.Number, refused.Message);
    }

    /// <summary>An index is named within its table, and among indexes alone: no object of the schema holds its name.</summary>
    [TestMethod]
    [DataRow("IX_other", DisplayName = "an index of another table")]
    [DataRow("PK_Invoices", DisplayName = "the primary key of another table")]
    [DataRow("CK_own", DisplayName = "a check constraint of its table")]
    [DataRow("FK_own", DisplayName = "a foreign key of its table")]
    [DataRow("DF_own", DisplayName = "a default of its table")]
    [DataRow("Orders", DisplayName = "its table")]
    [DataRow("Numbers", DisplayName = "a sequence")]
    public void The_server_takes_an_index_named_like(string name)
    {
        using var database = new SqlServerDatabase();
        database.Execute(Tables);

        database.Execute(Add(name));

        Assert.AreEqual(1, database.Column($"SELECT COUNT(*) FROM sys.indexes WHERE name = N'{name}' AND object_id = OBJECT_ID(N'Orders') AND has_filter = 1").Select(int.Parse).Single());
    }

    /// <summary>
    /// What the dialect says of EF Core's own objects
    /// (<c>SqlServerIndexMigrationTests.The_dialect_says_where_SQL_Server_keeps_each_name</c>), and
    /// why a constraint and a trigger named within their table have no reading on SQL Server:
    /// both are objects of the schema, as a table and a sequence are. One name, one object,
    /// whatever table it is on (Msg 2714). The union's cases for the two went with #396.
    /// </summary>
    [TestMethod]
    [DataRow("ALTER TABLE Orders ADD CONSTRAINT CK_other CHECK (Total >= 0)", DisplayName = "a check constraint named like one of another table")]
    [DataRow("ALTER TABLE Orders ADD CONSTRAINT PK_Invoices UNIQUE (Total)", DisplayName = "a unique constraint named like the key of another table")]
    [DataRow("ALTER TABLE Orders ADD CONSTRAINT Numbers CHECK (Total >= 0)", DisplayName = "a check constraint named like a sequence")]
    [DataRow("ALTER TABLE Orders ADD CONSTRAINT Invoices CHECK (Total >= 0)", DisplayName = "a check constraint named like a table")]
    [DataRow("ALTER TABLE Invoices ADD CONSTRAINT FK_own CHECK (CustomerId > 0)", DisplayName = "a check constraint named like a foreign key of another table")]
    [DataRow("ALTER TABLE Invoices ADD CONSTRAINT AK_own CHECK (CustomerId > 0)", DisplayName = "a check constraint named like a unique constraint of another table")]
    [DataRow("CREATE TABLE CK_own (Id int)", DisplayName = "a table named like a check constraint")]
    [DataRow("CREATE TRIGGER TR_other ON Orders AFTER INSERT AS RETURN", DisplayName = "a trigger named like one of another table")]
    [DataRow("CREATE TRIGGER Invoices ON Orders AFTER INSERT AS RETURN", DisplayName = "a trigger named like a table")]
    public void The_server_refuses_an_object_of_the_schema_named_like_another(string statement)
    {
        using var database = new SqlServerDatabase();
        database.Execute(Tables);
        database.Execute("CREATE TRIGGER TR_other ON Invoices AFTER INSERT AS RETURN");

        var refused = Assert.ThrowsExactly<SqlException>(() => database.Execute(statement));

        Assert.AreEqual(2714, refused.Number, refused.Message);
    }

    /// <summary>
    /// The kernel's own dialect knows of no index behind a key, so the name passes the diff
    /// (<c>The_kernels_own_scopes_let_a_key_named_index_through</c>) and the server refuses the
    /// migration. The kernel's own dialect writes no statement as a constant (issue 156), so the
    /// filtered index is written as the statement it is, which commands apply.
    /// </summary>
    [TestMethod]
    public void Under_the_kernels_own_scopes_a_key_named_index_fails_at_the_server()
    {
        using var database = new SqlServerDatabase();

        var refused = Assert.ThrowsExactly<SqlException>(() =>
            database.Create<Sales.NamedLikeThePrimaryKey>(dialect: false, arrange: contributor => contributor.CreateAsAPlainStatement = true));

        Assert.AreEqual(1913, refused.Number, refused.Message);
    }

    // ── How two names compare: by the database's collation ──

    /// <summary>
    /// Under the server's default collation <c>ß</c> and <c>ss</c> are one, and so are two names
    /// that differ in case: the server refuses the second index, and replaces nothing. The
    /// dialect cannot know the collation, so each model is refused at the diff as two names that
    /// may be one (#396). Until the dialect compared, each passed the diff and failed here.
    /// </summary>
    [TestMethod]
    public void Two_names_the_collation_takes_for_one_are_refused_at_the_diff_and_by_the_server()
    {
        RefusedAtTheDiffAndByTheServer<Sales.TwoIndexesTheCollationTakesForOne>("IX_Straße", "IX_Strasse");
        RefusedAtTheDiffAndByTheServer<Sales.TwoIndexesThatDifferInCase>("IX_orders", "IX_ORDERS");

        static void RefusedAtTheDiffAndByTheServer<TModel>(string first, string second) where TModel : ITestModel
        {
            using (var offline = Contexts.SqlServer<TModel>())
                Assert.AreEqual("SK1002", offline.Collisions()?.Diagnostics.Single().Id, typeof(TModel).Name);

            using var database = new SqlServerDatabase();
            database.Execute(Tables);
            database.Execute(Add(first));
            var refused = Assert.ThrowsExactly<SqlException>(() => database.Execute(Add(second)), typeof(TModel).Name);

            Assert.AreEqual(1913, refused.Number, refused.Message);
        }
    }

    /// <summary>
    /// And the other way, which is why the finding is not a collision: in a database whose
    /// collation tells the cases apart, the two names are two indexes. The model is refused at
    /// the diff all the same, as names that may be one, since nothing offline says which
    /// database a migration is applied to; the way out is a name that differs in more. While a
    /// declaration said how its names compare, this one said "without regard to case" for every
    /// database, and the two were refused where they were written, as one declaration (#395).
    /// </summary>
    [TestMethod]
    public void Two_names_that_differ_in_case_are_two_in_a_case_sensitive_database_and_not_decided_at_the_diff()
    {
        using var database = new SqlServerDatabase(collation: "Latin1_General_100_CS_AS");
        database.Execute(Tables);
        database.Execute(Add("IX_orders"));
        database.Execute(Add("IX_ORDERS"));
        database.Execute(Add("pk_orders"));

        using var context = Contexts.SqlServer<Sales.TwoIndexesThatDifferInCase>();
        Assert.AreEqual(2, context.Model.GetEntityTypes().Single(e => e.ClrType == typeof(Order)).GetDeclarations<ProbeIndex>().Count);
        Assert.IsInstanceOfType<SchemaDiagnostic.PossibleNameCollision>(context.Collisions()?.Diagnostics.Single());

        using var named = Contexts.SqlServer<Sales.NamedLikeThePrimaryKeyInAnotherCase>();
        Assert.IsInstanceOfType<SchemaDiagnostic.PossibleNameCollision>(named.Collisions()?.Diagnostics.Single());
    }

    // ── A table without a schema ──

    /// <summary>
    /// The premise of <c>DefaultSchema</c>: for the owner of a database, an object created without
    /// a schema is in <c>dbo</c>, and the name of a table there is taken whether the statement
    /// says the schema or not.
    /// </summary>
    [TestMethod]
    public void A_table_created_without_a_schema_is_in_dbo()
    {
        using var database = new SqlServerDatabase();
        database.Execute(Tables);

        CollectionAssert.AreEqual(new[] { "dbo" }, database.Column("SELECT SCHEMA_NAME(schema_id) FROM sys.tables WHERE name = N'Orders'"));
        var refused = Assert.ThrowsExactly<SqlException>(() => database.Execute("CREATE TABLE dbo.Orders (Id int)"));
        Assert.AreEqual(2714, refused.Number, refused.Message);
    }

    // ── Names the database defines ──

    /// <summary>
    /// SQL Server writes a name the database defines in two ways. A filegroup called
    /// <c>primary</c> is a reserved word in any case: written bare it is refused (Msg 156), and
    /// in brackets it is taken. A collation is no identifier: in brackets it is refused
    /// (Msg 102), and bare it is taken. A name says which of the two it is (issue 397): the
    /// kernel's dialect delimits a name as the provider delimits an identifier, and the probe's
    /// makes a collation a bare name, through the public contract alone.
    /// </summary>
    /// <remarks>
    /// The finding of #119 this test first held: the kernel had one rule for both, PostgreSQL's,
    /// bare when the name is lower case and delimited otherwise, and <c>Delimit(SqlName)</c> was
    /// asked without being told which of the two the name is. No one rule serves both. The
    /// control is the kernel's own dialect, which makes a collation a name like any other, as
    /// EF Core Relational's generator writes one.
    /// </remarks>
    [TestMethod]
    public void A_name_the_database_defines_is_taken_as_a_dialect_can_say_it()
    {
        using var context = Contexts.SqlServer<Sales.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        var (lower, upper) = (dialect.Delimit(dialect.Name("primary")), dialect.Delimit(dialect.Name("PRIMARY")));
        var collation = dialect.Delimit(dialect.Collation("Latin1_General_100_CI_AS"));
        Assert.AreEqual("[primary]", lower);
        Assert.AreEqual("[PRIMARY]", upper);
        Assert.AreEqual("Latin1_General_100_CI_AS", collation);

        using var kernel = Contexts.SqlServer<Sales.Bare>(dialect: false);
        var kernels = kernel.GetService<ISchemaDialect>();
        Assert.AreEqual(lower, kernels.Delimit(kernels.Name("primary")));
        var delimited = kernels.Delimit(kernels.Collation("Latin1_General_100_CI_AS"));
        Assert.AreEqual("[Latin1_General_100_CI_AS]", delimited);

        using var database = new SqlServerDatabase();
        database.Execute(Tables);

        database.Execute($"CREATE INDEX IX_lower ON Orders (CustomerId) ON {lower}");
        database.Execute($"CREATE INDEX IX_upper ON Orders (CustomerId) ON {upper}");
        Assert.AreEqual(156, Assert.ThrowsExactly<SqlException>(() => database.Execute("CREATE INDEX IX_bare ON Orders (CustomerId) ON primary")).Number);

        database.Execute($"SELECT Id FROM Orders WHERE Number = N'a' COLLATE {collation}");
        Assert.AreEqual(102, Assert.ThrowsExactly<SqlException>(() => database.Execute($"SELECT Id FROM Orders WHERE Number = N'a' COLLATE {delimited}")).Number);
    }
}
