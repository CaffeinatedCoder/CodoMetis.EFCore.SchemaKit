namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// Issue 316: a key or a declaration the factory made for one entity type does not compile in
/// another's <c>DeclarePostgres</c>. Before, <c>Person</c>'s index took a key of <c>Order</c>,
/// and with a property of the same name it landed on <c>Person</c>'s column without an error.
/// Each probe is compiled against the shipped assembly beside a twin that differs in the entity
/// type alone, and compiles.
/// </summary>
[TestClass]
public sealed class TypedDeclarationProbeTests
{
    private const string Model = """
        using System;
        using NpgsqlTypes;

        public interface IArchivable
        {
            DateOnly? ArchivedOn { get; }
        }

        public abstract class Entity
        {
            public int Id { get; set; }
        }

        public sealed class Person
        {
            public int Id { get; set; }
            public string Code { get; set; } = "";
            public string Name { get; set; } = "";
            public string[] Tags { get; set; } = [];
            public NpgsqlRange<DateOnly> Period { get; set; }
        }

        public sealed class Order : Entity, IArchivable
        {
            public string Code { get; set; } = "";
            public string[] Tags { get; set; } = [];
            public NpgsqlRange<DateOnly> Period { get; set; }
            public DateOnly? ArchivedOn { get; set; }
        }
        """;

    private static string Applies(string statement) => $$"""
        using System;
        using System.Linq.Expressions;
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

    private const string OnOrder = "modelBuilder.Entity<Order>()";
    private const string OnPerson = "modelBuilder.Entity<Person>()";

    [TestMethod]
    // A key of Order in Person's list, for each access method, and with an order or a class.
    [DataRow("btree-key", ".DeclarePostgres(pg => [pg.BTree([Orders.Key(x => x.Code)])]);", "CS0029")]
    [DataRow("btree-key-desc", ".DeclarePostgres(pg => [pg.BTree([Orders.Key(x => x.Code).Desc()])]);", "CS0029")]
    [DataRow("unique-key", ".DeclarePostgres(pg => [pg.Unique([Orders.Key(x => x.Code)])]);", "CS0029")]
    [DataRow("hash-key", ".DeclarePostgres(pg => [pg.Hash(Orders.Key(x => x.Code))]);", "CS1503")]
    [DataRow("gist-key", ".DeclarePostgres(pg => [pg.Gist([Orders.Key(x => x.Period)])]);", "CS0029")]
    [DataRow("gist-key-ops", ".DeclarePostgres(pg => [pg.Gist([Orders.Key(x => x.Period).Ops(GistOpClass.RangeOps)])]);", "CS0029")]
    [DataRow("spgist-key", ".DeclarePostgres(pg => [pg.SpGist(Orders.Key(x => x.Code))]);", "CS1503")]
    [DataRow("gin-key", ".DeclarePostgres(pg => [pg.Gin([Orders.Key(x => x.Tags)])]);", "CS0029")]
    [DataRow("brin-key", ".DeclarePostgres(pg => [pg.Brin([Orders.Key(x => x.Code)])]);", "CS0029")]
    [DataRow("key-list-typed", "ValueList<IBTreeKey<Order>> keys = [Orders.Key(x => x.Code)]; {0}.DeclarePostgres(pg => [pg.BTree(keys)]);", "CS1503")]
    // A finished index and a finished exclusion constraint of Order in Person's DeclarePostgres.
    [DataRow("finished-index", ".DeclarePostgres(_ => [Orders.BTree(x => x.Code)]);", "CS0029,CS1662")]
    [DataRow("finished-index-mapped", """.DeclarePostgres(_ => [Orders.BTree(x => x.Code).Map(d => d with { Name = "ix" })]);""", "CS0029,CS1662")]
    [DataRow("finished-exclusion", ".DeclarePostgres(_ => [Orders.Exclusion(Orders.Overlaps(x => x.Period))]);", "CS0029,CS1662")]
    // Over an interface or a base type: on a type that implements it or derives from it, and on one that does not.
    [DataRow("over-an-interface", ".DeclarePostgres(_ => [PgSchema.For<IArchivable>().BTree(x => x.ArchivedOn)]);", "CS0029,CS1662")]
    [DataRow("over-a-base-type", ".DeclarePostgres(_ => [PgSchema.For<Entity>().BTree(x => x.Id)]);", "CS0029,CS1662")]
    public void What_was_made_for_another_entity_type_does_not_compile(string probe, string declaration, string diagnostics)
    {
        string On(string entity) => declaration.Contains("{0}", StringComparison.Ordinal)
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, declaration, entity)
            : entity + declaration;

        AssertProbe(probe, On(OnOrder), On(OnPerson), diagnostics);
    }

    [TestMethod]
    // A record carries no entity type: the typed route does not take it, the unchecked route does.
    [DataRow("record",
        """modelBuilder.Entity<Person>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))])]);""",
        """modelBuilder.Entity<Person>().DeclarePostgres(_ => [new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))])]);""",
        "CS0029,CS1662")]
    [DataRow("record-key",
        """modelBuilder.Entity<Person>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))])]);""",
        """modelBuilder.Entity<Person>().DeclarePostgres(pg => [pg.BTree([new BTreeKey(new KeyTarget.Column("Code"))])]);""",
        "CS0029")]
    // A condition added to a finished declaration is over its entity type, or is a value.
    [DataRow("and-where-lambda",
        """modelBuilder.Entity<Order>().DeclarePostgres(_ => [Orders.BTree(x => x.Code).AndWhere(x => x.Code != "")]);""",
        """Expression<Func<Person, bool>> named = x => x.Name != ""; modelBuilder.Entity<Order>().DeclarePostgres(_ => [Orders.BTree(x => x.Code).AndWhere(named)]);""",
        "CS1503")]
    [DataRow("and-where-predicate",
        """modelBuilder.Entity<Order>().DeclarePostgres(_ => [Orders.Exclusion(Orders.Overlaps(x => x.Period)).AndWhere(PgSchema.Where<IArchivable>(x => x.ArchivedOn == null))]);""",
        """modelBuilder.Entity<Order>().DeclarePostgres(_ => [Orders.Exclusion(Orders.Overlaps(x => x.Period)).AndWhere((Person x) => x.Name != "")]);""",
        "CS1661,CS1678")]
    public void The_unchecked_route_is_the_one_that_takes_what_carries_no_entity_type(string probe, string allowed, string forbidden, string diagnostics)
        => AssertProbe(probe, allowed, forbidden, diagnostics);

    private static void AssertProbe(string probe, string allowed, string forbidden, string diagnostics)
    {
        var compiles = ConsumerCompileTests.Compile(Model, Applies(allowed));
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var expected = diagnostics.Split(',');
        var refused = ConsumerCompileTests.Compile(Model, Applies(forbidden));
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles: {forbidden}");
        Assert.IsTrue(refused.All(d => expected.Contains(d.Id)), $"{probe}:\n{string.Join("\n", refused)}");
    }
}
