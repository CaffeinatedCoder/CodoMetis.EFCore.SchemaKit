using CodoMetis.EFCore.SchemaKit.Tests.Harness;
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

/// <summary>A book of accounts: the base type of <see cref="Daybook" />, which is no entity type of the models here.</summary>
public abstract class Book
{
    public int Id { get; set; }
    public DateOnly? ClosedOn { get; set; }
}

/// <summary>A book with nothing of its own: a lambda over <see cref="Book" /> is one over it.</summary>
public sealed class Daybook : Book;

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
            pg.SpGistExclusion(x => x.Period, name: "ex_typed_sp").AndWhere(x => x.Note != null),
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
            new PgExclusion.SpGist(new ExclusionElement(Col("Period"), ExclusionOperator.Overlaps))
            {
                Name = "ex_typed_sp", Where = new Predicate(SqlTemplate.FromPlaceholders("{Note} IS NOT NULL")),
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

        Assert.AreEqual(8, records.Count);
        CollectionAssert.AreEqual(records, StoredOn<Typed>(typeof(RoleGrant)));

        Assert.AreEqual(0, Contexts.Diff<AsRecords, Typed>().Count);
        Assert.AreEqual(0, Contexts.Diff<Typed, AsRecords>().Count);
        // The diffs are of something: from a table without them, every object is created.
        Assert.AreEqual(8, Contexts.Diff<Models.Bare, Typed>().Sql().Count(sql => sql.StartsWith("CREATE", StringComparison.Ordinal) || sql.Contains("EXCLUDE", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Issue 385: a condition added on the typed path is the one the record's unchecked route
    /// adds, for an index and for an exclusion constraint, written as a lambda, as a value over
    /// the entity type and as one over an interface it implements. The typed condition is a way
    /// to write one and nothing that is stored. Added a second time it changes nothing, as on the
    /// record.
    /// </summary>
    [TestMethod]
    public void A_condition_added_on_the_typed_path_is_the_one_the_record_gets()
    {
        var pg = PgSchema.For<Invoice>();
        var open = PgSchema.Where<Invoice>(x => x.ArchivedOn == null);

        var index = pg.BTree(x => x.Id, where: x => x.Id > 0, name: "ix_live");
        var constraint = pg.Exclusion(pg.WithUncheckedOperator(x => x.Id, "<>"), name: "ex_live");

        // Each form is the record with the stored condition added, and of the type it was.
        PgDeclaration<Invoice, PgIndex.BTree> narrowed = index.AndWhere(NotArchived);
        Assert.AreEqual<PgIndex>(index.Declaration.AndWhereUnchecked(NotArchived.Predicate), narrowed.Declaration);
        Assert.AreEqual<PgIndex>(index.Declaration.AndWhereUnchecked(open.Predicate), index.AndWhere(open).Declaration);
        Assert.AreEqual(index.AndWhere(open), index.AndWhere(x => x.ArchivedOn == null));
        Assert.AreEqual(narrowed, narrowed.AndWhere(NotArchived));
        Assert.AreNotEqual(index, narrowed);

        PgDeclaration<Invoice, PgExclusion.Gist> covered = constraint.AndWhere(NotArchived);
        Assert.AreEqual<PgExclusion>(constraint.Declaration.AndWhereUnchecked(NotArchived.Predicate), covered.Declaration);
        Assert.AreEqual(NotArchived.Predicate, covered.Declaration.Where);
        Assert.AreEqual(constraint.AndWhere(open), constraint.AndWhere(x => x.ArchivedOn == null));
        Assert.AreEqual(covered, covered.AndWhere(NotArchived));

        // The typed condition is a value, and holds what PgSchema.Where made and nothing else.
        Assert.AreEqual(open, PgSchema.Where<Invoice>(x => x.ArchivedOn == null));
        Assert.AreNotEqual(open, PgSchema.Where<Invoice>(x => x.ArchivedOn != null));
        Assert.IsFalse(open.Predicate.Template.IsBound);

        Assert.ThrowsExactly<ArgumentNullException>(() => index.AndWhere((IPgPredicate<Invoice>)null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => constraint.AndWhere((System.Linq.Expressions.Expression<Func<Invoice, bool>>)null!));
    }

    /// <summary>A constraint and an index with a condition of their own, each given one more on the typed path, as a value and as a lambda.</summary>
    private sealed class Joined : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Invoice>().DeclarePostgres(pg =>
        [
            pg.Exclusion(pg.WithUncheckedOperator(x => x.Id, "<>"), where: x => x.Id > 0, name: "ex_value").AndWhere(NotArchived),
            pg.Exclusion(pg.WithUncheckedOperator(x => x.Id, "<>"), where: x => x.Id > 0, name: "ex_lambda").AndWhere(x => x.ArchivedOn == null),
            pg.BTree(x => x.Id, where: x => x.Id > 0, name: "ix_value").AndWhere(NotArchived),
            pg.BTree(x => x.Id, where: x => x.Id > 0, name: "ix_lambda").AndWhere(x => x.ArchivedOn == null),
        ]);
    }

    /// <summary>
    /// Issue 385, from the review of its pull request: the typed <c>AndWhere</c> joins the
    /// condition to the one the declaration has, <c>(its own) AND (the added)</c>, for an
    /// exclusion constraint as for an index. Made to replace the condition, a constraint with a
    /// <c>where:</c> of its own held among the rows its own condition left out, in a migration
    /// that scaffolded and applied; no test noticed, since the constraint the tests added a
    /// condition to had none. The stored text is held, and that <c>Map</c> with the record's
    /// <c>AndWhereUnchecked</c> joins too, where <c>with { Where = … }</c> replaces. A bare
    /// <c>Predicate</c> on what the factory hands out has a method of its own since issue 457
    /// (<see cref="A_bare_predicate_added_to_what_the_factory_hands_out_is_joined_as_the_record_joins_it" />).
    /// </summary>
    [TestMethod]
    public void A_condition_added_on_the_typed_path_is_joined_to_the_one_the_declaration_has()
    {
        var joined = """
            "where":["(",{"col":"Id"}," > 0) AND (",{"col":"ArchivedOn"}," IS NULL)"]
            """.Trim();

        var stored = StoredOn<Joined>(typeof(Invoice));

        Assert.AreEqual(4, stored.Count);
        foreach (var name in new[] { "ex_value", "ex_lambda", "ix_value", "ix_lambda" })
            StringAssert.Contains(stored.Single(s => s.Contains($"\"{name}\"", StringComparison.Ordinal)), joined, name);

        var pg = PgSchema.For<Invoice>();
        var own = PgSchema.Where<Invoice>(x => x.Id > 0).Predicate;
        var constraint = pg.Exclusion(pg.WithUncheckedOperator(x => x.Id, "<>"), where: x => x.Id > 0, name: "ex_value");
        var index = pg.BTree(x => x.Id, where: x => x.Id > 0, name: "ix_value");

        // Both conditions are in the record, the declaration's own first.
        Assert.AreEqual(own.And(NotArchived.Predicate), constraint.AndWhere(NotArchived).Declaration.Where);
        Assert.AreEqual(own.And(NotArchived.Predicate), index.AndWhere(NotArchived).Declaration.Where);
        Assert.AreNotEqual(NotArchived.Predicate, constraint.AndWhere(NotArchived).Declaration.Where);

        // Map with the record's method joins, and is the typed AndWhere.
        Assert.AreEqual(constraint.AndWhere(NotArchived), constraint.Map(d => (PgExclusion.Gist)d.AndWhereUnchecked(NotArchived.Predicate)));
        Assert.AreEqual(index.AndWhere(NotArchived), index.Map(d => (PgIndex.BTree)d.AndWhereUnchecked(NotArchived.Predicate)));
        // Setting the property replaces: the declaration's own condition is gone.
        Assert.AreEqual(NotArchived.Predicate, constraint.Map(d => d with { Where = NotArchived.Predicate }).Declaration.Where);
        Assert.AreNotEqual(constraint.AndWhere(NotArchived), constraint.Map(d => d with { Where = NotArchived.Predicate }));
    }

    private static readonly PgSchema<Invoice> OnInvoices = PgSchema.For<Invoice>();

    private static PgDeclaration<Invoice, PgExclusion.Gist> OwnConstraint => OnInvoices.Exclusion(OnInvoices.WithUncheckedOperator(x => x.Id, "<>"), where: x => x.Id > 0, name: "ex_value");

    private static PgDeclaration<Invoice, PgIndex.BTree> OwnIndex => OnInvoices.BTree(x => x.Id, where: x => x.Id > 0, name: "ix_value");

    /// <summary>A constraint and an index with a condition of their own, each given one more as a bare <c>Predicate</c> on what the factory hands out.</summary>
    private sealed class JoinedUnchecked : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Invoice>().DeclarePostgres(_ =>
        [
            OwnConstraint.AndWhereUnchecked(NotArchived.Predicate),
            OwnIndex.AndWhereUnchecked(NotArchived.Predicate),
        ]);
    }

    /// <summary>The same with the typed <c>AndWhere</c>.</summary>
    private sealed class JoinedTyped : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Invoice>().DeclarePostgres(_ =>
        [
            OwnConstraint.AndWhere(NotArchived),
            OwnIndex.AndWhere(NotArchived),
        ]);
    }

    /// <summary>The same as records, with the record's <c>AndWhereUnchecked</c>.</summary>
    private sealed class JoinedOnRecords : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Invoice>().DeclarePostgresUnchecked(
        [
            OwnConstraint.Declaration.AndWhereUnchecked(NotArchived.Predicate),
            OwnIndex.Declaration.AndWhereUnchecked(NotArchived.Predicate),
        ]);
    }

    /// <summary>
    /// Issue 457: a bare <c>Predicate</c>, as a convention or another package holds one, goes
    /// onto what the factory hands out by <c>AndWhereUnchecked</c>, with no cast and in the
    /// declaration's own type. It joins the condition to the one the declaration has, for an
    /// exclusion constraint as for an index, and the keys and values are those of the typed
    /// <c>AndWhere</c> and of the record's <c>AndWhereUnchecked</c>. The form that needed no
    /// cast before, <c>with { Where = … }</c>, replaces the declaration's own condition: made
    /// to do that, the method fails here.
    /// </summary>
    [TestMethod]
    public void A_bare_predicate_added_to_what_the_factory_hands_out_is_joined_as_the_record_joins_it()
    {
        var joined = """
            "where":["(",{"col":"Id"}," > 0) AND (",{"col":"ArchivedOn"}," IS NULL)"]
            """.Trim();

        var stored = StoredOn<JoinedUnchecked>(typeof(Invoice));

        Assert.AreEqual(2, stored.Count);
        foreach (var name in new[] { "ex_value", "ix_value" })
            StringAssert.Contains(stored.Single(s => s.Contains($"\"{name}\"", StringComparison.Ordinal)), joined, name);
        CollectionAssert.AreEqual(StoredOn<JoinedTyped>(typeof(Invoice)), stored);
        CollectionAssert.AreEqual(StoredOn<JoinedOnRecords>(typeof(Invoice)), stored);

        // In the declaration's own type, with no cast, and the record with the condition joined.
        PgDeclaration<Invoice, PgExclusion.Gist> constraint = OwnConstraint.AndWhereUnchecked(NotArchived.Predicate);
        PgDeclaration<Invoice, PgIndex.BTree> index = OwnIndex.AndWhereUnchecked(NotArchived.Predicate);
        Assert.AreEqual<PgExclusion>(OwnConstraint.Declaration.AndWhereUnchecked(NotArchived.Predicate), constraint.Declaration);
        Assert.AreEqual<PgIndex>(OwnIndex.Declaration.AndWhereUnchecked(NotArchived.Predicate), index.Declaration);
        Assert.AreEqual(OwnConstraint.AndWhere(NotArchived), constraint);
        Assert.AreEqual(OwnIndex.AndWhere(NotArchived), index);

        // Added a second time it changes nothing, and it is not what setting the property makes.
        Assert.AreEqual(constraint, constraint.AndWhereUnchecked(NotArchived.Predicate));
        Assert.AreEqual(index, index.AndWhereUnchecked(NotArchived.Predicate));
        Assert.AreNotEqual(OwnConstraint.Map(d => d with { Where = NotArchived.Predicate }), constraint);
        Assert.AreNotEqual(OwnIndex.Map(d => d with { Where = NotArchived.Predicate }), index);

        // The SP-GiST factory's constraint (#347) takes it in its own type, as the GiST one does.
        var onGrants = PgSchema.For<RoleGrant>();
        var notRevoked = PgSchema.Where<RoleGrant>(x => x.RevokedOn == null);
        PgDeclaration<RoleGrant, PgExclusion.SpGist> spGist = onGrants.SpGistExclusion(x => x.Period).AndWhereUnchecked(notRevoked.Predicate);
        Assert.AreEqual<PgExclusion>(onGrants.SpGistExclusion(x => x.Period).Declaration.AndWhereUnchecked(notRevoked.Predicate), spGist.Declaration);
        Assert.AreEqual(onGrants.SpGistExclusion(x => x.Period).AndWhere(notRevoked), spGist);

        // On a declaration without a condition it is the condition.
        Assert.AreEqual(OnInvoices.BTree(x => x.Id, where: x => x.ArchivedOn == null), OnInvoices.BTree(x => x.Id).AndWhereUnchecked(PgSchema.Where<Invoice>(x => x.ArchivedOn == null).Predicate));

        Assert.ThrowsExactly<ArgumentNullException>(() => OwnIndex.AndWhereUnchecked(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => OwnConstraint.AndWhereUnchecked(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => ((PgDeclaration<Invoice, PgIndex.BTree>)null!).AndWhereUnchecked(NotArchived.Predicate));
    }

    /// <summary>
    /// A condition is added on what the factory hands out where the declaration has one, an
    /// index and an exclusion constraint: as a lambda, as a typed condition (#385) and as a bare
    /// <c>Predicate</c> (#457), each in the declaration's own type and for that kind alone. A
    /// consumer calls them, so none carries the experimental mark, on the method or on its
    /// class (the SQL Server package's are held in
    /// <c>The_public_surface_is_the_registrations_and_the_index_unmarked_and_the_kinds_of_name_marked</c>).
    /// </summary>
    [TestMethod]
    [DataRow(typeof(PgIndexDeclarationExtensions), typeof(PgIndex))]
    [DataRow(typeof(PgExclusionDeclarationExtensions), typeof(PgExclusion))]
    public void A_condition_is_added_on_what_the_factory_hands_out_as_a_lambda_a_typed_condition_and_a_bare_predicate(Type extensions, Type kind)
    {
        static bool Marked(System.Reflection.ICustomAttributeProvider member)
            => member.GetCustomAttributes(typeof(System.Diagnostics.CodeAnalysis.ExperimentalAttribute), inherit: false).Length > 0;

        var methods = extensions.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly);

        CollectionAssert.AreEquivalent(
            new[] { "AndWhere(Expression`1)", "AndWhere(IPgPredicate`1)", "AndWhereUnchecked(Predicate)" },
            methods.Select(method => $"{method.Name}({method.GetParameters()[1].ParameterType.Name})").ToList());
        Assert.IsFalse(Marked(extensions), extensions.Name);
        foreach (var method in methods)
        {
            Assert.IsFalse(Marked(method), method.Name);
            Assert.AreEqual(typeof(PgDeclaration<,>), method.GetParameters()[0].ParameterType.GetGenericTypeDefinition(), method.Name);
            Assert.AreEqual(method.GetParameters()[0].ParameterType, method.ReturnType, method.Name);
            Assert.AreEqual(kind, method.GetGenericArguments()[1].GetGenericParameterConstraints().Single(), method.Name);
        }
    }

    // ---- a declaration over an interface or a base type ----------------------------------------------

    private static readonly PgDeclaration<IArchivable, PgIndex.BTree> Live = PgSchema.For<IArchivable>().BTree(x => x.ArchivedOn, name: "ix_archived");

    private static readonly PgPredicate<IArchivable> NotArchived = PgSchema.Where<IArchivable>(x => x.ArchivedOn == null);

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
            => modelBuilder.Entity<Ledger>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(Col("Id"))]) { Name = "ix_live", Where = NotArchived.Predicate }]);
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

    /// <summary><c>Sql.Unchecked</c> lifts no question of whose member is read (#715): around the entity it hid the member from the check, and the index read the other property's column.</summary>
    [TestMethod]
    public void The_marker_does_not_hide_a_member_the_entity_type_implements_explicitly()
    {
        foreach (var condition in new System.Linq.Expressions.Expression<Func<IArchivable, bool>>[]
                 { x => x.ArchivedOn == null, x => Sql.Unchecked(x).ArchivedOn == null, x => Sql.Unchecked(x.ArchivedOn) == null, x => Sql.Unchecked(Sql.Unchecked(x).ArchivedOn == null) })
        {
            using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()),
                m => m.Entity<Ledger>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = "ix", Where = PgSchema.Where(condition).Predicate }]));
            StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => context.Model, condition.ToString()).Message, "reads IArchivable.ArchivedOn, which Ledger implements otherwise");
        }
    }

    // ---- a lambda written for another entity type (#452) ---------------------------------------------

    /// <summary>A condition written for <see cref="Journal" />, whose <c>ClosedOn</c> <see cref="Ledger" /> has a property of the same name for.</summary>
    private static readonly PgPredicate<Journal> JournalClosed = PgSchema.Where<Journal>(j => j.ClosedOn == null);

    /// <summary>A consumer's own condition type, which can hand back any condition: the interface is public.</summary>
    private sealed class Handed<TEntity>(Predicate predicate) : IPgPredicate<TEntity>
        where TEntity : class
    {
        public Predicate Predicate => predicate;
    }

    private static PgIndex.BTree LedgerIndex => new([new BTreeKey(Col("Id"))]) { Name = "ix_live" };

    /// <summary>The issue's own model: the record's <c>Where</c> set through <c>Map</c>.</summary>
    private sealed class JournalsConditionMapped : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Ledger>().DeclarePostgres(pg =>
            [pg.BTree(x => x.Id, name: "ix_live").Map(d => d with { Where = JournalClosed.Predicate })]);
    }

    private sealed class JournalsConditionOnARecord : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgresUnchecked([LedgerIndex with { Where = JournalClosed.Predicate }]);
    }

    private sealed class JournalsConditionHandedOver : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Ledger>().DeclarePostgres(pg =>
            [pg.BTree(x => x.Id, name: "ix_live").AndWhere(new Handed<Ledger>(JournalClosed.Predicate))]);
    }

    private sealed class JournalsConditionAddedUnchecked : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgresUnchecked([LedgerIndex.AndWhereUnchecked(JournalClosed.Predicate)]);
    }

    private sealed class JournalsConditionJoinedToLedgers : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Ledger>().DeclarePostgres(pg =>
            [pg.BTree(x => x.Id, where: x => x.Id > 0, name: "ix_live").Map(d => (PgIndex.BTree)d.AndWhereUnchecked(JournalClosed.Predicate))]);
    }

    private sealed class JournalsConditionOnAConstraint : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Ledger>().DeclarePostgresUnchecked(
            [new PgExclusion.Gist([new ExclusionElement(Col("Id"), new ExclusionOperator("<>"))]) { Name = "ex_live" }.AndWhereUnchecked(JournalClosed.Predicate)]);
    }

    private sealed class JournalsConditionAddedToTheFactorysIndex : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Ledger>().DeclarePostgres(pg =>
            [pg.BTree(x => x.Id, name: "ix_live").AndWhereUnchecked(JournalClosed.Predicate)]);
    }

    private sealed class JournalsConditionAddedToTheFactorysConstraint : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Ledger>().DeclarePostgres(pg =>
            [pg.Exclusion(pg.WithUncheckedOperator(x => x.Id, "<>"), name: "ex_live").AndWhereUnchecked(JournalClosed.Predicate)]);
    }

    private sealed class JournalsKeyOnLedger : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgresUnchecked([PgSchema.For<Journal>().BTree(j => Sql.Raw<int>("{Id} + 1"), name: "ix_live").Declaration]);
    }

    /// <summary>
    /// Issue 452: a lambda is bound on the entity type its declaration is on, by its members'
    /// names. Written for <see cref="Journal" /> and put on <see cref="Ledger" />, a condition
    /// was bound to <c>Ledger</c>'s own <c>ClosedOn</c>, and the index covered rows nobody
    /// declared, in a migration that scaffolded and applied. Refused when the model is built,
    /// with the lambda and both types named, through every route that takes a condition
    /// without its entity type, the ones named unchecked included (<c>AndWhereUnchecked</c> on
    /// a record and on what the factory hands out, #457), and for a key that is an expression.
    /// </summary>
    [TestMethod]
    public void A_lambda_written_for_another_entity_type_is_refused_on_every_route()
    {
        List<string> bound = [];
        foreach (var (route, design) in new (string, Func<IReadOnlyModel>)[]
        {
            ("Map with Where", Design<JournalsConditionMapped>),
            ("a record's Where", Design<JournalsConditionOnARecord>),
            ("a condition type of the consumer's own", Design<JournalsConditionHandedOver>),
            ("AndWhereUnchecked", Design<JournalsConditionAddedUnchecked>),
            ("AndWhereUnchecked beside a condition of Ledger's", Design<JournalsConditionJoinedToLedgers>),
            ("an exclusion constraint", Design<JournalsConditionOnAConstraint>),
            ("AndWhereUnchecked on the factory's index", Design<JournalsConditionAddedToTheFactorysIndex>),
            ("AndWhereUnchecked on the factory's exclusion constraint", Design<JournalsConditionAddedToTheFactorysConstraint>),
            ("a key", Design<JournalsKeyOnLedger>),
        })
        {
            try
            {
                design();
                bound.Add(route);
            }
            catch (InvalidOperationException refusal)
            {
                StringAssert.Contains(refusal.Message, $"is written for {typeof(Journal).FullName}, and its declaration is on Ledger, which is no {typeof(Journal).FullName}", route);
                StringAssert.Contains(refusal.Message, "j => ", route);
            }
        }

        Assert.AreEqual(0, bound.Count, $"Bound on Ledger without a refusal: {string.Join("; ", bound)}");

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<JournalsConditionMapped>()).Message,
            "The lambda 'j => (j.ClosedOn == null)'");
    }

    private sealed class OverItself : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Daybook>().DeclarePostgresUnchecked([LedgerIndex with { Where = PgSchema.Where<Daybook>(x => x.ClosedOn == null).Predicate }]);
            modelBuilder.Entity<Invoice>().DeclarePostgresUnchecked([LedgerIndex with { Where = PgSchema.Where<Invoice>(x => x.ArchivedOn == null).Predicate }]);
            modelBuilder.Entity<Ledger>().DeclarePostgresUnchecked([LedgerIndex with { Where = PgSchema.Where<Ledger>(x => Sql.Raw<bool>("{ClosedOn} IS NULL")).Predicate }]);
        }
    }

    private sealed class OverWhatItIs : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Daybook>().DeclarePostgresUnchecked([LedgerIndex with { Where = PgSchema.Where<Book>(x => x.ClosedOn == null).Predicate }]);
            modelBuilder.Entity<Invoice>().DeclarePostgresUnchecked([LedgerIndex with { Where = NotArchived.Predicate }]);
            modelBuilder.Entity<Ledger>().DeclarePostgresUnchecked([LedgerIndex with { Where = PgSchema.Where<object>(x => Sql.Raw<bool>("{ClosedOn} IS NULL")).Predicate }]);
        }
    }

    /// <summary>
    /// What the entity type is passes as before: a lambda over a base type, over an interface it
    /// implements and over <see cref="object" />, as a convention's condition is written (#249),
    /// is stored with the key and the value of the same lambda over the entity type itself.
    /// </summary>
    [TestMethod]
    public void A_lambda_over_a_base_type_an_interface_or_object_is_bound_as_over_the_entity_type()
    {
        foreach (var entityType in new[] { typeof(Daybook), typeof(Invoice), typeof(Ledger) })
        {
            var stored = StoredOn<OverWhatItIs>(entityType);
            Assert.AreEqual(1, stored.Count, entityType.Name);
            CollectionAssert.AreEqual(StoredOn<OverItself>(entityType), stored, entityType.Name);
        }

        StringAssert.Contains(StoredOn<OverWhatItIs>(typeof(Daybook)).Single(), "\"where\":[{\"col\":\"ClosedOn\"},\" IS NULL\"]");
    }

    // ---- a declaration of another package (#424) ---------------------------------------------------

    /// <summary>
    /// A declaration of a kind this package does not know, as a satellite's index of an
    /// extension's access method is: it keeps a path, and nothing here knows where.
    /// </summary>
    private sealed record Foreign(string Path) : IPostgresObject
    {
        public string Owner => "Test.Foreign";
        public string Kind => "foreign";
        public string? Name => "fx_foreign";
        public int Epoch => 1;
        public void Write(SchemaJsonWriter writer) => writer.String("path", Path);
    }

    /// <summary>What another package hands out in a type of its own, as a satellite's factory method does.</summary>
    private sealed record Wrapped<TEntity>(IPostgresObject Declaration) : IPgDeclaration<TEntity>
        where TEntity : class;

    private sealed class ForeignOverTheInterfaceOnLedger : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgres(_ => [new Wrapped<IArchivable>(new Foreign("ArchivedOn"))]);
    }

    private sealed class ForeignOverTheInterfaceOnInvoice : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Invoice>().DeclarePostgres(_ => [new Wrapped<IArchivable>(new Foreign("ArchivedOn"))]);
    }

    private sealed class ForeignInTheFactorysTypeOnLedger : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgres(_ => [new PgDeclaration<IArchivable, Foreign>(new Foreign("ArchivedOn"))]);
    }

    private sealed class ForeignForTheEntityType : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgres(_ => [new Wrapped<Ledger>(new Foreign("ArchivedOn"))]);
    }

    private sealed class WrappedOnInvoice : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Invoice>().DeclarePostgres(_ => [new Wrapped<IArchivable>(Live.Declaration)]);
    }

    private sealed class LiveOnInvoice : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Invoice>().DeclarePostgres(_ => [Live]);
    }

    private sealed class WrappedOnLedger : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ledger>().DeclarePostgres(_ => [new Wrapped<IArchivable>(Live.Declaration)]);
    }

    /// <summary>
    /// Issue 424. Which members a declaration reads is known for this package's own kinds
    /// alone, so one of another package made over an interface cannot be checked, and is
    /// refused: passed through, its path was resolved by the member's name, on
    /// <see cref="Ledger" /> to another column, with no error. Refused whether the entity type
    /// implements the member explicitly or not, since nothing says which members are read, and
    /// in the factory's own type as in a type of the other package's.
    /// </summary>
    [TestMethod]
    public void A_declaration_of_another_package_made_over_an_interface_is_refused()
    {
        foreach (var message in new[]
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<ForeignOverTheInterfaceOnLedger>()).Message,
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<ForeignInTheFactorysTypeOnLedger>()).Message,
        })
        {
            StringAssert.Contains(message, "Foreign was made over the interface IArchivable, and it is a declaration of another package");
            StringAssert.Contains(message, "Make it for Ledger itself");
        }

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<ForeignOverTheInterfaceOnInvoice>()).Message,
            "Foreign was made over the interface IArchivable, and it is a declaration of another package");
    }

    /// <summary>
    /// The control: made for the entity type itself, the same declaration is not asked about an
    /// interface. It reaches the store, which refuses it for another reason, its owner, since
    /// these tests register no contributor for it.
    /// </summary>
    [TestMethod]
    public void A_declaration_of_another_package_made_for_the_entity_type_is_not_asked()
    {
        var message = Assert.ThrowsExactly<InvalidOperationException>(() => Design<ForeignForTheEntityType>()).Message;

        StringAssert.Contains(message, "Test.Foreign");
        Assert.IsFalse(message.Contains("was made over the interface", StringComparison.Ordinal), message);
    }

    /// <summary>
    /// This package's own declaration in a type of another package's is checked as the
    /// factory's own result is: what it was made over is read from what the type implements,
    /// and its paths are known. Where the member is the entity type's own property it is stored
    /// as the factory's result is; where it is implemented explicitly it is refused. It went
    /// through unchecked, and landed on <see cref="Ledger" />'s other property.
    /// </summary>
    [TestMethod]
    public void This_packages_declaration_in_another_packages_type_is_checked_as_the_factorys_own()
    {
        CollectionAssert.AreEqual(StoredOn<LiveOnInvoice>(typeof(Invoice)), StoredOn<WrappedOnInvoice>(typeof(Invoice)));
        Assert.AreEqual(1, StoredOn<WrappedOnInvoice>(typeof(Invoice)).Count);

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => Design<WrappedOnLedger>()).Message,
            "reads IArchivable.ArchivedOn, which Ledger implements otherwise than as its own public property of that name");
    }
}
