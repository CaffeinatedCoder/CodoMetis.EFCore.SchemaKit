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
    [DataRow("finished-guard", """.DeclarePostgres(_ => [Orders.DeleteGuard("rc", when: x => x.Code != "")]);""", "CS0029,CS1662")]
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
    public void The_unchecked_route_is_the_one_that_takes_what_carries_no_entity_type(string probe, string allowed, string forbidden, string diagnostics)
        => AssertProbe(probe, allowed, forbidden, diagnostics);

    private const string OnAnIndex = "Orders.BTree(x => x.Code)";
    private const string OnAConstraint = "Orders.Exclusion(Orders.Overlaps(x => x.Period))";

    /// <summary>
    /// Issue 385: a condition carries the entity type it was made for, as everything else the
    /// factory hands out does. <c>PgSchema.Where&lt;Person&gt;(…)</c> went onto an index of
    /// <c>Order</c>, and where the two have a property of the same name it was resolved against
    /// <c>Order</c>'s column without an error. Each twin is over <c>Order</c> itself, an interface
    /// it implements, a base type it derives from, or <c>object</c>, and compiles.
    /// </summary>
    [TestMethod]
    // A condition as a value, made for another entity type, on an index and on an exclusion constraint.
    [DataRow("predicate.own-type", """.AndWhere(PgSchema.Where<Order>(x => x.Code != ""))""", """.AndWhere(PgSchema.Where<Person>(x => x.Code != ""))""", "CS1503")]
    [DataRow("predicate.interface", ".AndWhere(PgSchema.Where<IArchivable>(x => x.ArchivedOn == null))", """.AndWhere(PgSchema.Where<Person>(x => x.Name != ""))""", "CS1503")]
    [DataRow("predicate.base-type", ".AndWhere(PgSchema.Where<Entity>(x => x.Id > 0))", ".AndWhere(PgSchema.Where<Person>(x => x.Id > 0))", "CS1503")]
    [DataRow("predicate.object", """.AndWhere(PgSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")))""", """.AndWhere(PgSchema.Where<Person>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")))""", "CS1503")]
    // Kept in a field first, under the type the factory gives it and under the interface.
    [DataRow("predicate.field", "; PgPredicate<IArchivable> shared = PgSchema.Where<IArchivable>(x => x.ArchivedOn == null); var made = {0}.AndWhere(shared);", """; PgPredicate<Person> shared = PgSchema.Where<Person>(x => x.Name != ""); var made = {0}.AndWhere(shared);""", "CS1503")]
    [DataRow("predicate.field-as-interface", "; IPgPredicate<Order> shared = PgSchema.Where<IArchivable>(x => x.ArchivedOn == null); var made = {0}.AndWhere(shared);", """; IPgPredicate<Order> shared = PgSchema.Where<Person>(x => x.Name != ""); var made = {0}.AndWhere(shared);""", "CS0029")]
    // A lambda over another entity type, written in place and kept in a variable.
    [DataRow("lambda", """.AndWhere(x => x.Code != "")""", """.AndWhere((Person x) => x.Name != "")""", "CS1660")]
    [DataRow("lambda.variable", """; Expression<Func<Order, bool>> coded = x => x.Code != ""; var made = {0}.AndWhere(coded);""", """; Expression<Func<Person, bool>> named = x => x.Name != ""; var made = {0}.AndWhere(named);""", "CS1503")]
    public void A_condition_made_for_another_entity_type_does_not_compile(string probe, string allowed, string forbidden, string diagnostics)
    {
        foreach (var declaration in new[] { OnAnIndex, OnAConstraint })
        {
            string Added(string condition) => condition.StartsWith(';')
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, condition[1..], declaration)
                : $"modelBuilder.Entity<Order>().DeclarePostgres(_ => [{declaration}{condition}]);";

            AssertProbe($"{probe} on {declaration}", Added(allowed), Added(forbidden), diagnostics);
        }
    }

    /// <summary>
    /// The untyped <c>Predicate</c> goes in by one name, and the name says that nothing is checked:
    /// <c>AndWhereUnchecked</c>, on a record, which carries no entity type either, and since
    /// issue 457 on what the factory hands out, in its own type. Nothing turns a
    /// <c>Predicate</c> into a typed condition or a typed one into a <c>Predicate</c> without the
    /// property being written, so no route around the entity type is unnamed.
    /// </summary>
    [TestMethod]
    // The typed AndWhere does not take a Predicate; the record's unchecked one does, of any entity type.
    [DataRow("untyped.on-the-typed-path",
        """var made = Orders.BTree(x => x.Code).Declaration.AndWhereUnchecked(PgSchema.Where<Person>(x => x.Name != "").Predicate);""",
        """var made = Orders.BTree(x => x.Code).AndWhere(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS1503")]
    [DataRow("untyped.on-the-typed-path.exclusion",
        """var made = Orders.Exclusion(Orders.Overlaps(x => x.Period)).Declaration.AndWhereUnchecked(PgSchema.Where<Person>(x => x.Name != "").Predicate);""",
        """var made = Orders.Exclusion(Orders.Overlaps(x => x.Period)).AndWhere(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS1503")]
    // On what the factory hands out the unchecked one takes it too (issue 457), in the declaration's own type, and no typed condition.
    [DataRow("untyped.unchecked-on-the-typed-path",
        """PgDeclaration<Order, PgIndex.BTree> made = Orders.BTree(x => x.Code).AndWhereUnchecked(PgSchema.Where<Person>(x => x.Name != "").Predicate);""",
        """PgDeclaration<Order, PgIndex.BTree> made = Orders.BTree(x => x.Code).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != ""));""",
        "CS1503")]
    [DataRow("untyped.unchecked-on-the-typed-path.exclusion",
        """PgDeclaration<Order, PgExclusion.Gist> made = Orders.Exclusion(Orders.Overlaps(x => x.Period)).AndWhereUnchecked(PgSchema.Where<Person>(x => x.Name != "").Predicate);""",
        """PgDeclaration<Order, PgExclusion.Gist> made = Orders.Exclusion(Orders.Overlaps(x => x.Period)).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != ""));""",
        "CS1503")]
    [DataRow("untyped.unchecked-in-its-own-type",
        """PgDeclaration<Order, PgIndex.BTree> made = Orders.BTree(x => x.Code).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """PgDeclaration<Order, PgIndex.Hash> made = Orders.BTree(x => x.Code).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS0029")]
    // The record's method has the name that says so, and the plain name is gone from it.
    [DataRow("untyped.record-by-the-plain-name",
        """var made = new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))]).AndWhereUnchecked(PgSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")).Predicate);""",
        """var made = new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))]).AndWhere(PgSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")).Predicate);""",
        "CS0411")]
    [DataRow("untyped.record-by-the-plain-name.exclusion",
        """var made = new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps)]).AndWhereUnchecked(PgSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")).Predicate);""",
        """var made = new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps)]).AndWhere(PgSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")).Predicate);""",
        "CS0411")]
    [DataRow("untyped.record-by-the-plain-name.exclusion-spgist",
        """var made = new PgExclusion.SpGist(new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps)).AndWhereUnchecked(PgSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")).Predicate);""",
        """var made = new PgExclusion.SpGist(new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps)).AndWhere(PgSchema.Where<object>(x => Sql.Raw<bool>("{ArchivedOn} IS NULL")).Predicate);""",
        "CS0411")]
    [DataRow("untyped.record-takes-no-typed-condition.exclusion",
        """var made = new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps)]).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps)]).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != ""));""",
        "CS1503")]
    [DataRow("untyped.record-takes-no-typed-condition",
        """var made = new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))]).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))]).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != ""));""",
        "CS1503")]
    // No conversion either way, and no constructor: a typed condition comes from PgSchema.Where alone.
    [DataRow("untyped.no-conversion-to-predicate",
        """Predicate stored = PgSchema.Where<Order>(x => x.Code != "").Predicate;""",
        """Predicate stored = PgSchema.Where<Order>(x => x.Code != "");""",
        "CS0029")]
    [DataRow("untyped.no-conversion-from-predicate",
        """PgPredicate<Order> typed = PgSchema.Where<Order>(x => x.Code != "");""",
        """PgPredicate<Order> typed = PgSchema.Where<Person>(x => x.Name != "").Predicate;""",
        "CS0029")]
    [DataRow("untyped.no-constructor",
        """PgPredicate<Order> typed = PgSchema.Where<Order>(x => x.Code != "");""",
        """var typed = new PgPredicate<Order>(PgSchema.Where<Person>(x => x.Name != "").Predicate);""",
        "CS1729")]
    [DataRow("untyped.no-with",
        """var typed = PgSchema.Where<Order>(x => x.Code != "") with { };""",
        """var typed = PgSchema.Where<Order>(x => x.Code != "") with { Predicate = PgSchema.Where<Person>(x => x.Name != "").Predicate };""",
        "CS0200")]
    // The record's own property is the stored form and takes the stored value.
    [DataRow("untyped.record-property",
        """var made = new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))]) { Where = PgSchema.Where<Order>(x => x.Code != "").Predicate };""",
        """var made = new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Code"))]) { Where = PgSchema.Where<Order>(x => x.Code != "") };""",
        "CS0029")]
    // An entity type is a class: a condition over a struct was never one.
    [DataRow("where-over-a-struct",
        """var typed = PgSchema.Where<object>(x => Sql.Raw<bool>("true"));""",
        """var typed = PgSchema.Where<int>(x => x > 0);""",
        "CS0452")]
    public void A_condition_without_an_entity_type_goes_in_by_the_route_that_says_so(string probe, string allowed, string forbidden, string diagnostics)
        => AssertProbe(probe, allowed, forbidden, diagnostics);

    /// <summary>A declaration of another package's kind, as a satellite writes one: a record of its own behind <c>IPostgresObject</c>.</summary>
    private const string AnotherPackagesKind = """
        #pragma warning disable SK9001 // A package that adds a kind opts into the contract.
        using CodoMetis.EFCore.SchemaKit;
        using CodoMetis.EFCore.SchemaKit.PostgreSQL;

        public sealed record Bloom(string Path) : IPostgresObject
        {
            public string Owner => "Probe.Bloom";
            public string Kind => "bloom";
            public string? Name { get; init; }
            public int Epoch => 1;
            public Predicate? Where { get; init; }
            public void Write(SchemaJsonWriter writer) => writer.String("path", Path);
        }
        """;

    /// <summary>
    /// Issue 387: <c>AndWhere</c> is offered where the declaration's type has a condition, an
    /// index and an exclusion constraint of this package, and on a declaration of another
    /// package's kind it does not compile. It was a method of every
    /// <c>PgDeclaration&lt;TEntity, TDeclaration&gt;</c>, compiled for such a kind and threw
    /// <c>NotSupportedException</c> when the model was built. <c>Map</c> is there for every kind.
    /// <c>AndWhereUnchecked</c>, which issue 457 put beside <c>AndWhere</c>, is offered for the
    /// same kinds.
    /// </summary>
    [TestMethod]
    [DataRow("another-kind.lambda",
        """var made = new PgDeclaration<Order, Bloom>(new Bloom("Code")).Map(bloom => bloom with { Where = PgSchema.Where<Order>(x => x.Code != "").Predicate });""",
        """var made = new PgDeclaration<Order, Bloom>(new Bloom("Code")).AndWhere(x => x.Code != "");""",
        "CS0311")]
    [DataRow("another-kind.predicate",
        """var made = Orders.BTree(x => x.Code).AndWhere(PgSchema.Where<Order>(x => x.Code != ""));""",
        """var made = new PgDeclaration<Order, Bloom>(new Bloom("Code")).AndWhere(PgSchema.Where<Order>(x => x.Code != ""));""",
        "CS0311")]
    // Held as the provider's marker, a declaration says nothing of having a condition.
    [DataRow("marker-type",
        """var made = new PgDeclaration<Order, PgIndex>(Orders.BTree(x => x.Code).Declaration).AndWhere(x => x.Code != "");""",
        """var made = new PgDeclaration<Order, IPostgresObject>(Orders.BTree(x => x.Code).Declaration).AndWhere(x => x.Code != "");""",
        "CS0311")]
    // AndWhereUnchecked is offered for the same kinds and no other (issue 457).
    [DataRow("another-kind.unchecked",
        """var made = Orders.BTree(x => x.Code).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new PgDeclaration<Order, Bloom>(new Bloom("Code")).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS0311")]
    [DataRow("another-kind.unchecked.exclusion",
        """var made = Orders.Exclusion(Orders.Overlaps(x => x.Period)).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new PgDeclaration<Order, Bloom>(new Bloom("Code")).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS0311")]
    [DataRow("marker-type.unchecked",
        """var made = new PgDeclaration<Order, PgIndex>(Orders.BTree(x => x.Code).Declaration).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        """var made = new PgDeclaration<Order, IPostgresObject>(Orders.BTree(x => x.Code).Declaration).AndWhereUnchecked(PgSchema.Where<Order>(x => x.Code != "").Predicate);""",
        "CS0311")]
    public void AndWhere_is_not_offered_on_a_declaration_of_another_packages_kind(string probe, string allowed, string forbidden, string diagnostics)
    {
        var compiles = ConsumerCompileTests.Compile(Model, AnotherPackagesKind, Applies(allowed));
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var expected = diagnostics.Split(',');
        var refused = ConsumerCompileTests.Compile(Model, AnotherPackagesKind, Applies(forbidden));
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles: {forbidden}");
        Assert.IsTrue(refused.All(d => expected.Contains(d.Id)), $"{probe}:\n{string.Join("\n", refused)}");
    }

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
