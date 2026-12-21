using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The design's probes for SQL Server's index (<c>design/schemakit-api.md</c>, P4, with P5, P6, P8
/// and P9 for its shapes and the typed declarations of issue 316), compiled against the shipped
/// assembly with nothing suppressed: what SQL Server has no statement for does not compile, and
/// its twin, which differs in the one thing, does. The prototype in
/// <c>test/SchemaKit.ApiProbes</c> holds P4 against itself; these hold it against what a consumer
/// references.
/// </summary>
/// <remarks>
/// One of the design's four P4 probes is elsewhere: <c>P4.postgres-declaration-on-sqlserver</c>
/// needs both packages, and is in the PostgreSQL package's tests, which reference both
/// (<c>CrossProviderProbeTests</c>).
/// </remarks>
[TestClass]
public sealed class SqlServerIndexProbeTests
{
    private const string Model = """
        using System;

        public interface IArchivable
        {
            DateTime? ArchivedOn { get; }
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
            public int Rank { get; set; }
        }

        public sealed class Order : Entity, IArchivable
        {
            public string Code { get; set; } = "";
            public DateTime? ArchivedOn { get; set; }
        }
        """;

    private const string Usings =
        "using System; using System.Linq; using Microsoft.EntityFrameworkCore; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.SqlServer;\n";

    private static string Applies(string statements) => Usings + $$"""
        public static class Probe
        {
            private static readonly SqlServerSchema<Order> Orders = SqlServerSchema.For<Order>();

            public static void Apply(ModelBuilder modelBuilder)
            {
                var people = modelBuilder.Entity<Person>();
                var orders = modelBuilder.Entity<Order>();
                {{statements}}
            }
        }
        """;

    private static void AssertProbe(string probe, string allowed, string forbidden, string diagnostics)
    {
        var compiles = Consumer.Compile(Model, allowed);
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var expected = diagnostics.Split(',');
        var refused = Consumer.Compile(Model, forbidden);
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles: {forbidden}");
        Assert.IsTrue(refused.All(d => expected.Contains(d.Id)), $"{probe}:\n{string.Join("\n", refused)}");
    }

    [TestMethod]
    // P4: SQL Server's key has an order and no order of nulls, and only a nonclustered index carries columns.
    [DataRow("P4.sqlserver-nulls-order",
        "people.DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Name).Desc()])]);",
        "people.DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Name).NullsLast()])]);",
        "CS1061")]
    [DataRow("P4.sqlserver-nulls-order.record",
        """people.DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Name").Desc()])]);""",
        """people.DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Name").NullsFirst()])]);""",
        "CS1061")]
    [DataRow("P4.sqlserver-clustered-include",
        "people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name, include: [x => x.Rank])]);",
        "people.DeclareSqlServer(ss => [ss.Clustered(x => x.Name, include: [x => x.Rank])]);",
        "CS1739")]
    [DataRow("P4.sqlserver-clustered-include.keys",
        "people.DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Name)], include: [x => x.Rank])]);",
        "people.DeclareSqlServer(ss => [ss.Clustered([ss.Key(x => x.Name)], include: [x => x.Rank])]);",
        "CS1739")]
    [DataRow("P4.sqlserver-clustered-include.record",
        """people.DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Name")]) { Include = ["Rank"] }]);""",
        """people.DeclareSqlServerUnchecked([new SqlServerIndex.Clustered([new SqlServerKey("Name")]) { Include = ["Rank"] }]);""",
        "CS0117")]
    // P4: a clustered index is the table's rows and has no condition; a nonclustered one has (issue 379).
    [DataRow("P4.sqlserver-clustered-filter",
        "orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Code, where: x => x.ArchivedOn == null)]);",
        "orders.DeclareSqlServer(ss => [ss.Clustered(x => x.Code, where: x => x.ArchivedOn == null)]);",
        "CS1739")]
    [DataRow("P4.sqlserver-clustered-filter.keys",
        "orders.DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Code)], where: x => x.ArchivedOn == null)]);",
        "orders.DeclareSqlServer(ss => [ss.Clustered([ss.Key(x => x.Code)], where: x => x.ArchivedOn == null)]);",
        "CS1739")]
    [DataRow("P4.sqlserver-clustered-filter.record",
        """orders.DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Code")]) { Where = SqlServerSchema.Where<Order>(x => x.ArchivedOn == null).Predicate }]);""",
        """orders.DeclareSqlServerUnchecked([new SqlServerIndex.Clustered([new SqlServerKey("Code")]) { Where = SqlServerSchema.Where<Order>(x => x.ArchivedOn == null).Predicate }]);""",
        "CS0117")]
    // The record has no such method; since issue 457 the compiler weighs the one on what the
    // factory hands out too, finds no type to infer from a record, and says that instead.
    [DataRow("P4.sqlserver-clustered-filter.added",
        """var filtered = new SqlServerIndex.Nonclustered([new SqlServerKey("Code")]).AndWhereUnchecked(SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null).Predicate);""",
        """var filtered = new SqlServerIndex.Clustered([new SqlServerKey("Code")]).AndWhereUnchecked(SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null).Predicate);""",
        "CS1061,CS0411")]
    // And on what the factory hands out, where AndWhere is offered on a nonclustered index alone (issue 385).
    [DataRow("P4.sqlserver-clustered-filter.added-typed",
        "orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Code).AndWhere(x => x.ArchivedOn == null)]);",
        "orders.DeclareSqlServer(ss => [ss.Clustered(x => x.Code).AndWhere(x => x.ArchivedOn == null)]);",
        "CS1929")]
    [DataRow("P4.sqlserver-clustered-filter.added-typed.predicate",
        "orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Code).AndWhere(SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null))]);",
        "orders.DeclareSqlServer(ss => [ss.Clustered(x => x.Code).AndWhere(SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null))]);",
        "CS1929")]
    // And a bare Predicate on what the factory hands out (issue 457).
    [DataRow("P4.sqlserver-clustered-filter.added-unchecked",
        "orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Code).AndWhereUnchecked(SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null).Predicate)]);",
        "orders.DeclareSqlServer(ss => [ss.Clustered(x => x.Code).AndWhereUnchecked(SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null).Predicate)]);",
        "CS1929")]
    // A condition is a lambda or a predicate made of one, never a string passed in its place.
    [DataRow("P5.string-filter",
        "orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Code, where: x => Sql.Raw<bool>(\"[ArchivedOn] IS NULL\"))]);",
        "orders.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Code, where: \"[ArchivedOn] IS NULL\")]);",
        "CS1503")]
    // What PostgreSQL's index has and SQL Server's has not: no parameter of that name.
    [DataRow("no-nulls-distinct",
        "people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name, unique: true)]);",
        "people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name, unique: true, nullsDistinct: false)]);",
        "CS1739")]
    [DataRow("no-concurrently",
        "people.DeclareSqlServer(ss => [ss.Clustered(x => x.Name, online: true)]);",
        "people.DeclareSqlServer(ss => [ss.Clustered(x => x.Name, concurrently: true)]);",
        "CS1739")]
    // P5: a key is a lambda, never a string passed in its place.
    [DataRow("P5.string-key",
        "people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name)]);",
        """people.DeclareSqlServer(ss => [ss.Nonclustered("Name")]);""",
        "CS1503")]
    // P6: a compression is one of three values, and no number is one of them.
    [DataRow("P6.compression-out-of-range",
        "people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name, compression: Compression.Page)]);",
        "people.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name, compression: (Compression)2)]);",
        "CS0030")]
    // P8: a declaration is a value, changed by `with` into another one, never in place.
    [DataRow("P8.no-mutation",
        """var index = SqlServerSchema.For<Person>().Nonclustered(x => x.Name).Declaration; var named = index with { Name = "IX_people_name" };""",
        """var index = SqlServerSchema.For<Person>().Nonclustered(x => x.Name).Declaration; index.Name = "IX_people_name";""",
        "CS8852")]
    public void What_SQL_Server_has_no_statement_for_does_not_compile(string probe, string allowed, string forbidden, string diagnostics)
        => AssertProbe(probe, Applies(allowed), Applies(forbidden), diagnostics);

    /// <summary>P9: the cases of an index are the package's; a record of one's own is no case.</summary>
    [TestMethod]
    public void A_case_of_ones_own_does_not_compile()
        => AssertProbe(
            "P9.no-foreign-case",
            Usings + "public sealed record Columnstore(string Path);",
            Usings + "public sealed record Columnstore(ValueList<SqlServerKey> Keys) : SqlServerIndex;",
            "CS9382");

    [TestMethod]
    // A key of Order in Person's list, and a list typed for Order.
    [DataRow("key",
        "orders.DeclareSqlServer(ss => [ss.Nonclustered([Orders.Key(x => x.Code)])]);",
        "people.DeclareSqlServer(ss => [ss.Nonclustered([Orders.Key(x => x.Code)])]);",
        "CS0029")]
    [DataRow("key-desc",
        "orders.DeclareSqlServer(ss => [ss.Clustered([Orders.Key(x => x.Code).Desc()])]);",
        "people.DeclareSqlServer(ss => [ss.Clustered([Orders.Key(x => x.Code).Desc()])]);",
        "CS0029")]
    [DataRow("key-list-typed",
        "ValueList<ISqlServerKey<Order>> keys = [Orders.Key(x => x.Code)]; orders.DeclareSqlServer(ss => [ss.Nonclustered(keys)]);",
        "ValueList<ISqlServerKey<Order>> keys = [Orders.Key(x => x.Code)]; people.DeclareSqlServer(ss => [ss.Nonclustered(keys)]);",
        "CS1503")]
    // A finished index of Order in Person's DeclareSqlServer.
    [DataRow("finished-index",
        "orders.DeclareSqlServer(_ => [Orders.Nonclustered(x => x.Code)]);",
        "people.DeclareSqlServer(_ => [Orders.Nonclustered(x => x.Code)]);",
        "CS0029,CS1662")]
    [DataRow("finished-index-mapped",
        """orders.DeclareSqlServer(_ => [Orders.Clustered(x => x.Code).Map(d => d with { Name = "ix" })]);""",
        """people.DeclareSqlServer(_ => [Orders.Clustered(x => x.Code).Map(d => d with { Name = "ix" })]);""",
        "CS0029,CS1662")]
    // Over an interface or a base type: on a type that implements it or derives from it, and on one that does not.
    [DataRow("over-an-interface",
        "orders.DeclareSqlServer(_ => [SqlServerSchema.For<IArchivable>().Nonclustered(x => x.ArchivedOn)]);",
        "people.DeclareSqlServer(_ => [SqlServerSchema.For<IArchivable>().Nonclustered(x => x.ArchivedOn)]);",
        "CS0029,CS1662")]
    [DataRow("over-a-base-type",
        "orders.DeclareSqlServer(_ => [SqlServerSchema.For<Entity>().Nonclustered(x => x.Id)]);",
        "people.DeclareSqlServer(_ => [SqlServerSchema.For<Entity>().Nonclustered(x => x.Id)]);",
        "CS0029,CS1662")]
    // A record carries no entity type: the typed route does not take it, the unchecked route does.
    [DataRow("record",
        """people.DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Code")])]);""",
        """people.DeclareSqlServer(_ => [new SqlServerIndex.Nonclustered([new SqlServerKey("Code")])]);""",
        "CS0029,CS1662")]
    [DataRow("record-key",
        """people.DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Code")])]);""",
        """people.DeclareSqlServer(ss => [ss.Nonclustered([new SqlServerKey("Code")])]);""",
        "CS0029")]
    public void What_was_made_for_another_entity_type_does_not_compile(string probe, string allowed, string forbidden, string diagnostics)
        => AssertProbe(probe, Applies(allowed), Applies(forbidden), diagnostics);

    private const string OnAnIndex = "Orders.Nonclustered(x => x.Code)";

    /// <summary>
    /// Issue 385: a condition carries the entity type it was made for, as everything else the
    /// factory hands out does. Each twin is over <c>Order</c> itself, an interface it implements,
    /// a base type it derives from, or <c>object</c>, and compiles.
    /// </summary>
    [TestMethod]
    // A condition as a value, made for another entity type.
    [DataRow("predicate.own-type", """.AndWhere(SqlServerSchema.Where<Order>(x => x.Code != ""))""", """.AndWhere(SqlServerSchema.Where<Person>(x => x.Code != ""))""", "CS1503")]
    [DataRow("predicate.interface", ".AndWhere(SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null))", """.AndWhere(SqlServerSchema.Where<Person>(x => x.Name != ""))""", "CS1503")]
    [DataRow("predicate.base-type", ".AndWhere(SqlServerSchema.Where<Entity>(x => x.Id > 0))", ".AndWhere(SqlServerSchema.Where<Person>(x => x.Id > 0))", "CS1503")]
    [DataRow("predicate.object", """.AndWhere(SqlServerSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")))""", """.AndWhere(SqlServerSchema.Where<Person>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")))""", "CS1503")]
    // Kept in a field first, under the type the factory gives it and under the interface.
    [DataRow("predicate.field", "; SqlServerPredicate<IArchivable> shared = SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null); var made = {0}.AndWhere(shared);", """; SqlServerPredicate<Person> shared = SqlServerSchema.Where<Person>(x => x.Name != ""); var made = {0}.AndWhere(shared);""", "CS1503")]
    [DataRow("predicate.field-as-interface", "; ISqlServerPredicate<Order> shared = SqlServerSchema.Where<IArchivable>(x => x.ArchivedOn == null); var made = {0}.AndWhere(shared);", """; ISqlServerPredicate<Order> shared = SqlServerSchema.Where<Person>(x => x.Name != ""); var made = {0}.AndWhere(shared);""", "CS0029")]
    // A lambda over another entity type, written in place and kept in a variable.
    [DataRow("lambda", """.AndWhere(x => x.Code != "")""", """.AndWhere((Person x) => x.Name != "")""", "CS1660")]
    [DataRow("lambda.variable", """; System.Linq.Expressions.Expression<Func<Order, bool>> coded = x => x.Code != ""; var made = {0}.AndWhere(coded);""", """; System.Linq.Expressions.Expression<Func<Person, bool>> named = x => x.Name != ""; var made = {0}.AndWhere(named);""", "CS1503")]
    public void A_condition_made_for_another_entity_type_does_not_compile(string probe, string allowed, string forbidden, string diagnostics)
    {
        string Added(string condition) => condition.StartsWith(';')
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, condition[1..], OnAnIndex)
            : $"orders.DeclareSqlServer(_ => [{OnAnIndex}{condition}]);";

        AssertProbe(probe, Applies(Added(allowed)), Applies(Added(forbidden)), diagnostics);
    }

    /// <summary>
    /// The untyped <c>Predicate</c> goes in by one name, and the name says that nothing is checked:
    /// <c>AndWhereUnchecked</c>, on the record, which carries no entity type either, and since
    /// issue 457 on what the factory hands out, in its own type. Nothing turns a
    /// <c>Predicate</c> into a typed condition or a typed one into a <c>Predicate</c> without
    /// the property being written, so no route around the entity type is unnamed.
    /// </summary>
    [TestMethod]
    // The typed AndWhere does not take a Predicate; the record's unchecked one does, of any entity type.
    [DataRow("untyped.on-the-typed-path",
        """var made = Orders.Nonclustered(x => x.Code).Declaration.AndWhereUnchecked(SqlServerSchema.Where<Person>(x => x.Name != "").Predicate);""",
        """var made = Orders.Nonclustered(x => x.Code).AndWhere(SqlServerSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS1503")]
    // On what the factory hands out the unchecked one takes it too (issue 457), in the declaration's own type, and no typed condition.
    [DataRow("untyped.unchecked-on-the-typed-path",
        """SqlServerDeclaration<Order, SqlServerIndex.Nonclustered> made = Orders.Nonclustered(x => x.Code).AndWhereUnchecked(SqlServerSchema.Where<Person>(x => x.Name != "").Predicate);""",
        """SqlServerDeclaration<Order, SqlServerIndex.Nonclustered> made = Orders.Nonclustered(x => x.Code).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != ""));""",
        "CS1503")]
    // The record's method has the name that says so, and the plain name is gone from it.
    [DataRow("untyped.record-by-the-plain-name",
        """var made = new SqlServerIndex.Nonclustered([new SqlServerKey("Code")]).AndWhereUnchecked(SqlServerSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")).Predicate);""",
        """var made = new SqlServerIndex.Nonclustered([new SqlServerKey("Code")]).AndWhere(SqlServerSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")).Predicate);""",
        "CS0411")]
    [DataRow("untyped.record-takes-no-typed-condition",
        """var made = new SqlServerIndex.Nonclustered([new SqlServerKey("Code")]).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new SqlServerIndex.Nonclustered([new SqlServerKey("Code")]).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != ""));""",
        "CS1503")]
    // No conversion either way, and no constructor: a typed condition comes from SqlServerSchema.Where alone.
    [DataRow("untyped.no-conversion-to-predicate",
        """Predicate stored = SqlServerSchema.Where<Order>(x => x.Code != "").Predicate;""",
        """Predicate stored = SqlServerSchema.Where<Order>(x => x.Code != "");""",
        "CS0029")]
    [DataRow("untyped.no-conversion-from-predicate",
        """SqlServerPredicate<Order> typed = SqlServerSchema.Where<Order>(x => x.Code != "");""",
        """SqlServerPredicate<Order> typed = SqlServerSchema.Where<Person>(x => x.Name != "").Predicate;""",
        "CS0029")]
    [DataRow("untyped.no-constructor",
        """SqlServerPredicate<Order> typed = SqlServerSchema.Where<Order>(x => x.Code != "");""",
        """var typed = new SqlServerPredicate<Order>(SqlServerSchema.Where<Person>(x => x.Name != "").Predicate);""",
        "CS1729")]
    [DataRow("untyped.no-with",
        """var typed = SqlServerSchema.Where<Order>(x => x.Code != "") with { };""",
        """var typed = SqlServerSchema.Where<Order>(x => x.Code != "") with { Predicate = SqlServerSchema.Where<Person>(x => x.Name != "").Predicate };""",
        "CS0200")]
    // An entity type is a class: a condition over a struct was never one.
    [DataRow("where-over-a-struct",
        """var typed = SqlServerSchema.Where<object>(x => Sql.Raw<bool>("1 = 1"));""",
        """var typed = SqlServerSchema.Where<int>(x => x > 0);""",
        "CS0452")]
    public void A_condition_without_an_entity_type_goes_in_by_the_route_that_says_so(string probe, string allowed, string forbidden, string diagnostics)
        => AssertProbe(probe, Applies(allowed), Applies(forbidden), diagnostics);

    /// <summary>A declaration of another package's kind, as a satellite writes one: a record of its own behind <c>ISqlServerObject</c>.</summary>
    private const string AnotherPackagesKind = """
        #pragma warning disable SK9001 // A package that adds a kind opts into the contract.
        using CodoMetis.EFCore.SchemaKit;
        using CodoMetis.EFCore.SchemaKit.SqlServer;

        public sealed record Columnstore(string Path) : ISqlServerObject
        {
            public string Owner => "Probe.Columnstore";
            public string Kind => "columnstore";
            public string? Name { get; init; }
            public int Epoch => 1;
            public Predicate? Where { get; init; }
            public void Write(SchemaJsonWriter writer) => writer.String("path", Path);
        }
        """;

    /// <summary>
    /// Issues 387 and 457: <c>AndWhere</c> and <c>AndWhereUnchecked</c> are offered on a
    /// nonclustered index of this package alone, and on a declaration of another package's kind
    /// they do not compile, also where that kind has a condition of its own. <c>Map</c> is there
    /// for every kind.
    /// </summary>
    [TestMethod]
    [DataRow("another-kind.lambda",
        """var made = new SqlServerDeclaration<Order, Columnstore>(new Columnstore("Code")).Map(index => index with { Where = SqlServerSchema.Where<Order>(x => x.Code != "").Predicate });""",
        """var made = new SqlServerDeclaration<Order, Columnstore>(new Columnstore("Code")).AndWhere(x => x.Code != "");""",
        "CS1929")]
    [DataRow("another-kind.unchecked",
        """var made = Orders.Nonclustered(x => x.Code).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new SqlServerDeclaration<Order, Columnstore>(new Columnstore("Code")).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS1929")]
    // Held as the union or as the provider's marker, a declaration says nothing of having a condition.
    [DataRow("union-type.unchecked",
        """var made = new SqlServerDeclaration<Order, SqlServerIndex.Nonclustered>(Orders.Nonclustered(x => x.Code).Declaration).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new SqlServerDeclaration<Order, SqlServerIndex>(Orders.Nonclustered(x => x.Code).Declaration).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS1929")]
    [DataRow("marker-type.unchecked",
        """var made = new SqlServerDeclaration<Order, SqlServerIndex.Nonclustered>(Orders.Nonclustered(x => x.Code).Declaration).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new SqlServerDeclaration<Order, ISqlServerObject>(Orders.Nonclustered(x => x.Code).Declaration).AndWhereUnchecked(SqlServerSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS1929")]
    public void AndWhere_is_not_offered_on_a_declaration_of_another_packages_kind(string probe, string allowed, string forbidden, string diagnostics)
    {
        var compiles = Consumer.Compile(Model, AnotherPackagesKind, Applies(allowed));
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var expected = diagnostics.Split(',');
        var refused = Consumer.Compile(Model, AnotherPackagesKind, Applies(forbidden));
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles: {forbidden}");
        Assert.IsTrue(refused.All(d => expected.Contains(d.Id)), $"{probe}:\n{string.Join("\n", refused)}");
    }

    /// <summary>The design's fifth example and what a consumer does with a declaration: declare, read, amend, tell the cases apart.</summary>
    private const string AConsumer = """
        public sealed class Context(DbContextOptions<Context> options) : DbContext(options)
        {
            public static DbContextOptions<Context> Options(string connection)
                => new DbContextOptionsBuilder<Context>().UseSqlServer(connection, o => o.UseSchemaKit()).Options;

            // A condition as a convention or another package holds it, with no entity type.
            private static readonly Predicate Named = SqlServerSchema.Where<Person>(x => x.Code != "").Predicate;

            private static readonly SqlServerDeclaration<Person, SqlServerIndex.Nonclustered> ByCode =
                SqlServerSchema.For<Person>().Nonclustered(x => x.Code, unique: true, name: "UX_people_code");

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Person>().HasKey(x => x.Id).IsClustered(false);
                modelBuilder.Entity<Person>().DeclareSqlServer(ss =>
                [
                    ByCode,
                    ss.Clustered(x => x.Name),
                    ss.Nonclustered([ss.Key(x => x.Rank).Desc(), ss.Key(x => x.Name)], include: [x => x.Code],
                        fillFactor: 80, online: true, sortInTempDb: true, compression: Compression.Page),

                    // A condition added on what the factory hands out: a lambda, a typed one (#385), and a bare Predicate (#457).
                    ss.Nonclustered(x => x.Rank, name: "IX_people_rank").AndWhere(x => x.Rank > 0),
                    ss.Nonclustered(x => x.Code, name: "IX_people_code").AndWhere(SqlServerSchema.Where<Person>(x => x.Code != "")),
                    ss.Nonclustered(x => x.Name, where: x => x.Rank > 0, name: "IX_people_name").AndWhereUnchecked(Named),
                ]);

                foreach (var entity in modelBuilder.Model.GetEntityTypes())
                {
                    var changed = entity.Redeclare<SqlServerIndex>(index => index with { FillFactor = index.FillFactor ?? 90 });

                    foreach (var index in entity.GetDeclarations<SqlServerIndex>())
                    {
                        var keys = string.Join(", ", index.KeyList.Select(key => key.Descending ? key.Path + " DESC" : key.Path));
                        var carried = index is SqlServerIndex.Nonclustered nonclustered ? nonclustered.Include.Count : 0;
                        var compressed = index.Compression == Compression.Page;
                    }

                    var found = entity.FindDeclaration<SqlServerIndex>("UX_people_code");
                }
            }
        }
        """;

    /// <summary>
    /// Features ship without the experimental mark (decided 2026-11-12): what a consumer calls to
    /// declare, read and amend an index asks for no opt-in.
    /// </summary>
    [TestMethod]
    public void A_consumers_declarations_and_read_model_compile_without_an_opt_in()
    {
        var diagnostics = Consumer.Compile(Model, Usings + AConsumer);

        Assert.AreEqual(0, diagnostics.Count, string.Join("\n", diagnostics));
    }

    /// <summary>
    /// The premise of the test above: the compilation does report the mark where it is. The
    /// kernel's own <c>Declare</c> is the contract's, which only a contributor's package calls.
    /// </summary>
    [TestMethod]
    public void The_kernels_own_Declare_asks_for_the_opt_in()
    {
        var diagnostics = Consumer.Compile(Model, Applies("people.Metadata.Declare([new SqlServerIndex.Nonclustered([new SqlServerKey(\"Code\")])]);"));

        Assert.AreEqual(1, diagnostics.Count, string.Join("\n", diagnostics));
        Assert.AreEqual("SK9001", diagnostics[0].Id);
    }
}
