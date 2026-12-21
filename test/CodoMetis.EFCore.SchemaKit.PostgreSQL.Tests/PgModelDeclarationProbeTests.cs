namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// Issue 446: <c>DeclarePostgres</c> on the model's builder takes what is the model's, and the one
/// on an entity type's builder takes what is a table's. An index does not compile on the model and
/// the row guard's function does not compile on an entity type, by the factory and as a record.
/// Each probe is compiled against the shipped assembly, with nothing suppressed, beside a twin
/// that puts the same thing where it belongs and compiles.
/// </summary>
[TestClass]
public sealed class PgModelDeclarationProbeTests
{
    private const string Model = """
        public sealed class Order
        {
            public int Id { get; set; }
            public string Code { get; set; } = "";
        }
        """;

    private static string Applies(string statement) => $$"""
        using Microsoft.EntityFrameworkCore;
        using CodoMetis.EFCore.SchemaKit;
        using CodoMetis.EFCore.SchemaKit.PostgreSQL;

        public static class Probe
        {
            private static readonly PgSchema<Order> Orders = PgSchema.For<Order>();

            public static void Apply(ModelBuilder modelBuilder)
            {
                {{statement}}
            }
        }
        """;

    [TestMethod]
    // An index, by the entity type's factory and as a record, on the model.
    [DataRow("index-on-the-model",
        "modelBuilder.Entity<Order>().DeclarePostgres(pg => [pg.BTree(x => x.Code)]);",
        "modelBuilder.DeclarePostgres(_ => [Orders.BTree(x => x.Code)]);",
        "CS0029,CS1662")]
    [DataRow("index-record-on-the-model",
        """modelBuilder.Entity<Order>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))])]);""",
        """modelBuilder.DeclarePostgres(_ => [new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))])]);""",
        "CS0029,CS1662")]
    // The function, by the model's factory and as a record, on an entity type.
    [DataRow("function-on-an-entity-type",
        "modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);",
        "modelBuilder.Entity<Order>().DeclarePostgres(_ => [default(PgModelSchema).RowConstraintFunction()]);",
        "CS0029,CS1662")]
    [DataRow("function-record-on-an-entity-type",
        """modelBuilder.DeclarePostgres(_ => [new PgRowConstraintFunction { Schema = "audit" }]);""",
        """modelBuilder.Entity<Order>().DeclarePostgres(_ => [new PgRowConstraintFunction { Schema = "audit" }]);""",
        "CS0029,CS1662")]
    // The entity type's factory has no function, and the model's has no index.
    [DataRow("function-from-the-entity-types-factory",
        "modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction(\"audit\")]);",
        "modelBuilder.Entity<Order>().DeclarePostgres(pg => [pg.RowConstraintFunction(\"audit\")]);",
        "CS1061")]
    [DataRow("index-from-the-models-factory",
        "modelBuilder.Entity<Order>().DeclarePostgres(pg => [pg.BTree(x => x.Code)]);",
        "modelBuilder.DeclarePostgres(pg => [pg.BTree((Order x) => x.Code)]);",
        "CS1061")]
    // The name is the package's: the record has no setter for it.
    [DataRow("function-named",
        """var function = new PgRowConstraintFunction { Schema = "audit" };""",
        """var function = new PgRowConstraintFunction { Schema = "audit", Name = "touch" };""",
        "CS0200")]
    public void What_is_a_tables_does_not_compile_on_the_model_and_the_other_way_round(string probe, string allowed, string forbidden, string diagnostics)
    {
        var compiles = ConsumerCompileTests.Compile(Model, Applies(allowed));
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var expected = diagnostics.Split(',');
        var refused = ConsumerCompileTests.Compile(Model, Applies(forbidden));
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles: {forbidden}");
        Assert.IsTrue(refused.All(d => expected.Contains(d.Id)), $"{probe}:\n{string.Join("\n", refused)}");
    }
}
