using CodoMetis.EFCore.SchemaKit.SqlServer;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The design's probe <c>P4.postgres-declaration-on-sqlserver</c> (<c>design/schemakit-api.md</c>)
/// and its mirror, compiled against both shipped packages with nothing suppressed: each
/// provider's apply call takes its own declarations, so one made for the other provider does not
/// go into its list. Here, and not in the SQL Server package's tests, since this is the project
/// that references both.
/// </summary>
[TestClass]
public sealed class CrossProviderProbeTests
{
    private const string Model = """
        public sealed class Person
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
            public string[] Tags { get; set; } = [];
        }
        """;

    private static string Applies(string statement) => $$"""
        using Microsoft.EntityFrameworkCore;
        using CodoMetis.EFCore.SchemaKit;
        using CodoMetis.EFCore.SchemaKit.PostgreSQL;
        using CodoMetis.EFCore.SchemaKit.SqlServer;

        public static class Probe
        {
            public static void Apply(ModelBuilder modelBuilder)
            {
                var people = modelBuilder.Entity<Person>();
                {{statement}}
            }
        }
        """;

    private static List<Microsoft.CodeAnalysis.Diagnostic> Compile(string statement)
        => ConsumerCompileTests.CompileBeside([typeof(SqlServerIndex).Assembly.Location], [], Model, Applies(statement));

    [TestMethod]
    // What the factory hands out: a declaration of the other provider's, typed for the same entity type.
    [DataRow("P4.postgres-declaration-on-sqlserver",
        "people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name)]);",
        "people.DeclareSqlServer(ss => [PgSchema.For<Person>().Gin(x => x.Tags)]);",
        "CS0029,CS1662")]
    [DataRow("P4.sqlserver-declaration-on-postgres",
        "people.DeclarePostgres(pg => [pg.Gin(x => x.Tags)]);",
        "people.DeclarePostgres(pg => [SqlServerSchema.For<Person>().Nonclustered(x => x.Name)]);",
        "CS0029,CS1662")]
    // And a record through the unchecked route, which checks no entity type and still its provider.
    [DataRow("P4.postgres-record-on-sqlserver",
        """people.DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Name")])]);""",
        """people.DeclareSqlServerUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Name"))])]);""",
        "CS0029,CS1503")]
    [DataRow("P4.sqlserver-record-on-postgres",
        """people.DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Name"))])]);""",
        """people.DeclarePostgresUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Name")])]);""",
        "CS0029,CS1503")]
    // A condition is typed by its provider too (issue 385): one spelled for the other provider is not added.
    [DataRow("postgres-condition-on-sqlserver",
        """people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name).AndWhere(SqlServerSchema.Where<Person>(x => x.Name != ""))]);""",
        """people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name).AndWhere(PgSchema.Where<Person>(x => x.Name != ""))]);""",
        "CS1503")]
    [DataRow("sqlserver-condition-on-postgres",
        """people.DeclarePostgres(pg => [pg.BTree(x => x.Name).AndWhere(PgSchema.Where<Person>(x => x.Name != ""))]);""",
        """people.DeclarePostgres(pg => [pg.BTree(x => x.Name).AndWhere(SqlServerSchema.Where<Person>(x => x.Name != ""))]);""",
        "CS1503")]
    public void A_declaration_of_one_provider_does_not_go_into_the_others_list(string probe, string allowed, string forbidden, string diagnostics)
    {
        var compiles = Compile(allowed);
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var expected = diagnostics.Split(',');
        var refused = Compile(forbidden);
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles: {forbidden}");
        Assert.IsTrue(refused.All(d => expected.Contains(d.Id)), $"{probe}:\n{string.Join("\n", refused)}");
    }
}
