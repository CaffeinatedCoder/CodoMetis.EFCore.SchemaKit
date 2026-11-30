using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>Something that can be archived: what a declaration shared by several entity types is made over.</summary>
public interface IArchivable
{
    DateOnly? ArchivedOn { get; }
}

/// <summary>Archivable, with the member as its own public property.</summary>
public sealed class Invoice : IArchivable
{
    public int Id { get; set; }
    public DateOnly? ArchivedOn { get; set; }
}

/// <summary>Archivable through the date it was closed on, beside a property of its own named like the member.</summary>
public sealed class Ledger : IArchivable
{
    public int Id { get; set; }
    public DateOnly? ArchivedOn { get; set; }
    public DateOnly? ClosedOn { get; set; }

    DateOnly? IArchivable.ArchivedOn => ClosedOn;
}

/// <summary>Archivable through the date it was closed on, with nothing of its own named like the member.</summary>
public sealed class Journal : IArchivable
{
    public int Id { get; set; }
    public DateOnly? ClosedOn { get; set; }

    DateOnly? IArchivable.ArchivedOn => ClosedOn;
}

/// <summary>
/// Issue 316: what the factory hands out carries its entity type until <c>DeclarePostgres</c>
/// takes it, and a record goes in by <c>DeclarePostgresUnchecked</c>. Neither route changes what
/// is stored. What the compiler refuses is in <see cref="TypedDeclarationProbeTests" />; what is
/// refused when the model is built is here.
/// </summary>
[TestClass]
public sealed class TypedDeclarationTests
{
    private static KeyTarget Col(string path) => new KeyTarget.Column(path);

    /// <summary>One declaration of each kind, written through the typed factory, with <c>Map</c> and both <c>AndWhere</c>s.</summary>
    private sealed class Typed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
        [
            pg.Unique([pg.Key(x => x.GranteeId), pg.Key(x => x.RoleId).Desc()], include: [x => x.Note], name: "ux_typed"),
            pg.BTree(x => x.Note).AndWhere(x => x.RevokedOn == null).Map(index => index with { Name = "ix_typed_note" }),
            pg.Hash(pg.Key(x => x.Note!).Collate("C"), name: "hx_typed"),
            pg.Gist([pg.Key(x => x.Period).Ops(GistOpClass.RangeOps)], name: "gx_typed"),
            pg.SpGist(pg.Key(x => x.Period), name: "sx_typed"),
            pg.Brin([pg.Key(x => x.GranteeId)], name: "bx_typed"),
            pg.Exclusion(pg.Overlaps(x => x.Period), name: "ex_typed").AndWhere(PgSchema.Where<RoleGrant>(x => x.Note != null)),
        ]);
    }

    /// <summary><see cref="Typed" /> as records, each property by its name.</summary>
    private sealed class AsRecords : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgresUnchecked(
        [
            new PgIndex.BTree([new BTreeKey(Col("GranteeId")), new BTreeKey(Col("RoleId")) { Descending = true }])
            {
                Unique = new Uniqueness(), Include = ["Note"], Name = "ux_typed",
            },
            new PgIndex.BTree([new BTreeKey(Col("Note"))]) { Where = new Predicate(SqlTemplate.FromPlaceholders("{RevokedOn} IS NULL")), Name = "ix_typed_note" },
            new PgIndex.Hash(new HashKey(Col("Note")) { Collation = "C" }) { Name = "hx_typed" },
            new PgIndex.Gist([new GistKey(Col("Period")) { OpClass = GistOpClass.RangeOps }]) { Name = "gx_typed" },
            new PgIndex.SpGist(new SpGistKey(Col("Period"))) { Name = "sx_typed" },
            new PgIndex.Brin([new BrinKey(Col("GranteeId"))]) { Name = "bx_typed" },
            new PgExclusion.Gist([new ExclusionElement(Col("Period"), ExclusionOperator.Overlaps)])
            {
                Name = "ex_typed", Where = new Predicate(SqlTemplate.FromPlaceholders("{Note} IS NOT NULL")),
            },
        ]);
    }

    private static IReadOnlyModel Design<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.GetService<IDesignTimeModel>().Model;
    }

    private static List<string> StoredOn<TModel>(Type entityType) where TModel : ITestModel
        => [.. Design<TModel>().FindEntityType(entityType)!.GetAnnotations()
            .Where(a => a.Name.StartsWith("CodoMetis:Pg.", StringComparison.Ordinal))
            .Select(a => $"{a.Name} {a.Value}")
            .Order(StringComparer.Ordinal)];

    /// <summary>
    /// The typed route is a way to write a declaration and no declaration: the keys and values
    /// are the records', so a project that wrote records has the same snapshot, and the
    /// migration between the two is empty, both ways.
    /// </summary>
    [TestMethod]
    public void A_model_written_with_the_typed_factory_is_the_model_written_as_records()
    {
        var records = StoredOn<AsRecords>(typeof(RoleGrant));

        Assert.AreEqual(7, records.Count);
        CollectionAssert.AreEqual(records, StoredOn<Typed>(typeof(RoleGrant)));

        Assert.AreEqual(0, Contexts.Diff<AsRecords, Typed>().Count);
        Assert.AreEqual(0, Contexts.Diff<Typed, AsRecords>().Count);
        // The diffs are of something: from a table without them, every object is created.
        Assert.AreEqual(7, Contexts.Diff<Models.Bare, Typed>().Sql().Count(sql => sql.StartsWith("CREATE", StringComparison.Ordinal) || sql.Contains("EXCLUDE", StringComparison.Ordinal)));
    }

    // ---- a declaration over an interface or a base type ----------------------------------------------

    private static readonly PgDeclaration<IArchivable, PgIndex.BTree> Live = PgSchema.For<IArchivable>().BTree(x => x.ArchivedOn, name: "ix_archived");

    private static readonly Predicate NotArchived = PgSchema.Where<IArchivable>(x => x.ArchivedOn == null);

    private sealed class OnInvoice : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Invoice>().DeclarePostgres(pg => [Live, pg.BTree(x => x.Id, name: "ix_live").AndWhere(NotArchived)]);
    }

    private sealed class KeyOnLedger : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Ledger>().DeclarePostgres(_ => [Live]);
    }

    private sealed class KeyOnJournal : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Journal>().DeclarePostgres(_ => [Live]);
    }

    private sealed class ConditionOnLedger : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgres(pg => [pg.BTree(x => x.Id, name: "ix_live").AndWhere(NotArchived)]);
    }

    private sealed class ConditionOnLedgerUnchecked : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(Col("Id"))]) { Name = "ix_live", Where = NotArchived }]);
    }

    /// <summary>
    /// A declaration over an interface goes onto an entity type that implements it, and reads
    /// that type's own properties of the interface's names.
    /// </summary>
    [TestMethod]
    public void A_declaration_over_an_interface_reads_the_implementing_types_own_property()
    {
        var stored = StoredOn<OnInvoice>(typeof(Invoice));

        Assert.AreEqual(2, stored.Count);
        StringAssert.Contains(stored.Single(s => s.Contains("ix_archived", StringComparison.Ordinal)), "\"keys\":[{\"column\":\"ArchivedOn\"");
        StringAssert.Contains(stored.Single(s => s.Contains("ix_live", StringComparison.Ordinal)), "\"where\":[{\"col\":\"ArchivedOn\"},\" IS NULL\"]");
    }

    /// <summary>
    /// The name of an interface's member is not the member where the entity type implements it
    /// explicitly: on <see cref="Ledger" /> it is another property, which the declaration would
    /// read without a word, and on <see cref="Journal" /> it is none. Refused for a key, where
    /// <c>DeclarePostgres</c> is called, and for a condition, where the lambda is bound, by either
    /// route.
    /// </summary>
    [TestMethod]
    public void A_member_the_entity_type_implements_explicitly_is_refused()
    {
        foreach (var message in new[]
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<KeyOnLedger>()).Message,
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<ConditionOnLedger>()).Message,
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<ConditionOnLedgerUnchecked>()).Message,
        })
        {
            StringAssert.Contains(message, "reads IArchivable.ArchivedOn, which Ledger implements otherwise than as its own public property of that name");
            StringAssert.Contains(message, "Declare it on Ledger itself");
        }

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<KeyOnJournal>()).Message,
            "reads IArchivable.ArchivedOn, which Journal implements otherwise than as its own public property of that name");
    }
}
