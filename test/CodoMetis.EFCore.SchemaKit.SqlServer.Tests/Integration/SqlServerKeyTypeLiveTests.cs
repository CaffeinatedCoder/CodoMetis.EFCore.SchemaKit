using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// SQL Server 2022's word for what <see cref="KeyNotTaken" /> refuses and for what it leaves
/// (#405): each type as a key of either kind of index, a computed column, a table the model does
/// not create, and how wide a key may be.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerKeyTypeLiveTests
{
    /// <summary>
    /// The premise of the list, type by type: the server refuses each as the key of a
    /// nonclustered index and of a clustered one with the message the row has, or takes it as
    /// both, and refuses or takes it as an included column as the row says. A type the package
    /// refuses is one of the refused. <c>The_package_refuses_the_types_the_server_does</c> holds
    /// the package to the same rows.
    /// </summary>
    [TestMethod]
    public void What_the_server_takes_for_a_key_is_what_the_package_does_not_refuse()
    {
        using var database = new LiveDatabase();
        database.Execute(SqlServerKeyTypeRows.Aliases);

        foreach (var row in SqlServerKeyTypeRows.All)
        {
            database.Execute($"DROP TABLE IF EXISTS dbo.Typed; CREATE TABLE dbo.Typed (Id int NOT NULL, Of_ {row.Type} NOT NULL);");

            Assert.AreEqual(row.AsAKey, database.Refused("CREATE NONCLUSTERED INDEX IX_key ON dbo.Typed (Of_)"), $"{row.Type}, a key of a nonclustered index");
            Assert.AreEqual(row.Carried, database.Refused("CREATE NONCLUSTERED INDEX IX_carried ON dbo.Typed (Id) INCLUDE (Of_)"), $"{row.Type}, carried");
            Assert.AreEqual(row.AsAKey, database.Refused("CREATE CLUSTERED INDEX CX_key ON dbo.Typed (Of_)"), $"{row.Type}, the key of a clustered index");
        }

        // SQL Server 2022 has neither type (Msg 2715), so nothing here says what it does with one as a key.
        Assert.AreEqual(2715, database.Refused("CREATE TABLE dbo.Later (Of_ json NOT NULL)"));
        Assert.AreEqual(2715, database.Refused("CREATE TABLE dbo.Later (Of_ vector(3) NOT NULL)"));
    }

    /// <summary>
    /// The refusal comes before anything reaches the server: <c>EnsureCreated()</c> creates no
    /// table. The statement the refused index would have been is refused by the server
    /// (Msg 1919), and the same column as one the index carries is created.
    /// </summary>
    [TestMethod]
    public void A_key_without_a_length_is_refused_before_the_server_is_asked()
    {
        using var database = new LiveDatabase();
        using (var context = Contexts.Of<IndexModels.ByAStringWithoutALength>(database.ConnectionString))
            Assert.AreEqual("SK3003", Assert.ThrowsExactly<SchemaValidationException>(() => context.Database.EnsureCreated()).Diagnostics.Single().Id);
        Assert.IsEmpty(database.Indexes());

        using var carried = new LiveDatabase();
        carried.Create<IndexModels.CarryingAStringWithoutALength>();
        CollectionAssert.AreEqual(new[] { "dbo.Customers | IX_customers_named | NONCLUSTERED (Id) INCLUDE (Name)" }, carried.Declared());
        Assert.AreEqual(1919, carried.Refused("CREATE NONCLUSTERED INDEX [IX_Customers_Name] ON [Customers] ([Name]);"));
    }

    /// <summary>
    /// A computed column has the type of its expression, <c>nvarchar(81)</c> for one EF Core has
    /// as <c>nvarchar(max)</c>, and the server takes it as a key. One whose expression is
    /// <c>nvarchar(max)</c> it refuses, and the package does not: a record, since no model says
    /// what an expression's type is.
    /// </summary>
    [TestMethod]
    public void A_computed_key_is_the_type_of_its_expression_to_the_server()
    {
        using var database = new LiveDatabase();
        database.Create<KeyTypeModels.ByAComputedColumn>();
        CollectionAssert.AreEqual(new[] { "dbo.Tickets | IX_tagged | NONCLUSTERED (Tag)" }, database.Declared());
        Assert.AreEqual("162", database.Column("SELECT max_length FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Tickets') AND name = N'Tag'").Single(), "In bytes, two for a character.");

        using var endless = new LiveDatabase();
        Assert.AreEqual(1919, Assert.ThrowsExactly<SqlException>(() => endless.Create<KeyTypeModels.ByAComputedColumnWithoutALength>()).Number);
    }

    /// <summary>
    /// On a table the model does not create, the column is what whoever created it made it: with a
    /// length the index is created, though the model has the column as <c>nvarchar(max)</c>, and
    /// without one the server refuses it, as before.
    /// </summary>
    [TestMethod]
    public void A_key_of_a_table_excluded_from_migrations_is_the_servers_to_judge()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE dbo.Customers (Id int NOT NULL CONSTRAINT PK_Customers PRIMARY KEY, Name nvarchar(50) NOT NULL)");
        database.Create<KeyTypeModels.OnAnExcludedTable>();
        CollectionAssert.AreEqual(new[] { "dbo.Customers | IX_Customers_Name | NONCLUSTERED (Name)" }, database.Declared());

        using var endless = new LiveDatabase();
        endless.Execute("CREATE TABLE dbo.Customers (Id int NOT NULL CONSTRAINT PK_Customers PRIMARY KEY, Name nvarchar(max) NOT NULL)");
        Assert.AreEqual(1919, Assert.ThrowsExactly<SqlException>(() => endless.Create<KeyTypeModels.OnAnExcludedTable>()).Number);
    }

    /// <summary>
    /// A record: how wide the keys are together is another rule of the server's, and nothing here
    /// checks it (#405). Up to 1700 bytes for a nonclustered index and 900 for a clustered one.
    /// Columns that always fill more are refused with the index (Msg 1944). Columns that may be
    /// longer are taken, with a warning, and a row that is longer is refused (Msg 1946).
    /// </summary>
    [TestMethod]
    public void A_key_that_may_be_too_wide_is_taken_and_a_row_that_is_too_wide_is_refused()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE dbo.Wide (Name nvarchar(4000) NOT NULL, Fixed char(901) NOT NULL DEFAULT '', Wider char(1701) NOT NULL DEFAULT '')");

        Assert.AreEqual(1944, database.Refused("CREATE CLUSTERED INDEX CX_fixed ON dbo.Wide (Fixed)"));
        Assert.IsNull(database.Refused("CREATE NONCLUSTERED INDEX IX_fixed ON dbo.Wide (Fixed)"));
        Assert.AreEqual(1944, database.Refused("CREATE NONCLUSTERED INDEX IX_wider ON dbo.Wide (Wider)"));

        Assert.IsNull(database.Refused("CREATE NONCLUSTERED INDEX IX_name ON dbo.Wide (Name)"));
        Assert.IsNull(database.Refused("INSERT dbo.Wide (Name) VALUES (REPLICATE(N'a', 850))"));
        Assert.AreEqual(1946, database.Refused("INSERT dbo.Wide (Name) VALUES (REPLICATE(N'a', 851))"));

        database.Execute("TRUNCATE TABLE dbo.Wide; DROP INDEX IX_name ON dbo.Wide; CREATE CLUSTERED INDEX CX_name ON dbo.Wide (Name);");
        Assert.IsNull(database.Refused("INSERT dbo.Wide (Name) VALUES (REPLICATE(N'a', 450))"));
        Assert.AreEqual(1946, database.Refused("INSERT dbo.Wide (Name) VALUES (REPLICATE(N'a', 451))"));
    }
}
