using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The declaration as a value: what the factory builds from lambdas, what it refuses, and what is
/// stored of it. The stored form is in consumers' snapshots, so it is held here to the character.
/// </summary>
[TestClass]
public sealed class PgExclusionDeclarationTests
{
    private static readonly PgSchema<RoleGrant> Pg = PgSchema.For<RoleGrant>();

    private static ExclusionElement Column(string path, ExclusionOperator op) => new(new KeyTarget.Column(path), op);

    [TestMethod]
    public void The_chain_keeps_the_elements_in_the_order_they_are_written()
    {
        var constraint = Pg.Exclusion(Pg.Equal(x => x.GranteeId).Overlaps(x => x.Period).Equal(x => x.RoleId)).Declaration;

        CollectionAssert.AreEqual(
            new[] { Column("GranteeId", ExclusionOperator.Equal), Column("Period", ExclusionOperator.Overlaps), Column("RoleId", ExclusionOperator.Equal) },
            constraint.Elements.ToList());
        Assert.IsNull(constraint.Name);
        Assert.IsNull(constraint.Where);
        Assert.AreEqual(Deferral.NotDeferrable, constraint.Deferral);
    }

    [TestMethod]
    public void A_lambda_that_is_more_than_a_property_is_an_expression()
    {
        var constraint = Pg.Exclusion(Pg.Equal(x => x.Note!.ToLower()).Overlaps(x => x.Period)).Declaration;

        // An expression, and not SQL yet: it is bound when its model is finalized. What it is stored
        // as is held by An_unnamed_constraint_with_an_expression_is_stored_as_this.
        var expression = (KeyTarget.Template)constraint.Elements[0].Target;
        Assert.IsFalse(expression.Sql.IsBound);
        Assert.AreEqual("x => x.Note.ToLower()", expression.Sql.ToString());
        Assert.AreEqual(new KeyTarget.Column("Period"), constraint.Elements[1].Target);
    }

    [TestMethod]
    public void The_filter_is_sql_in_the_finalized_model_and_not_before()
    {
        Assert.IsFalse(Models.ActivePeriod.Declaration.Where!.Template.IsBound);
        Assert.AreEqual("x => (x.RevokedOn == null)", Models.ActivePeriod.Declaration.Where.Template.ToString());

        var declared = Entity<EveryCase>().FindDeclaration<PgExclusion>(Models.Name)!;
        Assert.IsTrue(declared.Where!.Template.IsBound);
        Assert.AreEqual("{RevokedOn} IS NULL", declared.Where.Template.ToString());
    }

    /// <summary>The translator's refusal reaches the declaration: nothing is stored that no SQL was written for.</summary>
    [TestMethod]
    public void A_lambda_the_translator_has_no_sql_for_fails_at_the_declaration()
        => Assert.ThrowsExactly<NotSupportedException>(() => Pg.Exclusion(Pg.Overlaps(x => x.Period), where: x => x.Note!.Normalize() == "a"));

    /// <summary>
    /// Issue 103: a cast that can change the value was left out, and the constraint was created
    /// over other rows than the lambda names. In an element as in the condition.
    /// </summary>
    [TestMethod]
    public void A_cast_that_can_change_the_value_fails_at_the_declaration()
    {
        var message = Assert.ThrowsExactly<NotSupportedException>(
            () => Pg.Exclusion(Pg.Overlaps(x => x.Period), where: x => (short)x.GranteeId == 2)).Message;

        StringAssert.Contains(message, "converts Int32 to Int16.");
        Assert.ThrowsExactly<NotSupportedException>(() => Pg.Exclusion(Pg.Overlaps(x => x.Period).Equal(x => (short)x.GranteeId)));
    }

    [TestMethod]
    public void An_unchecked_operator_is_any_operator_but_equality()
    {
        var adjacent = Pg.Exclusion(Pg.Equal(x => x.GranteeId).WithUncheckedOperator(x => x.Period, "-|-")).Declaration;

        Assert.AreEqual(Column("Period", new ExclusionOperator("-|-")), adjacent.Elements[1]);
        // With "=" the draft of equality elements would have become a constraint's elements.
        Assert.ThrowsExactly<ArgumentException>(() => Pg.Equal(x => x.GranteeId).WithUncheckedOperator(x => x.RoleId, "="));
        Assert.ThrowsExactly<ArgumentException>(() => Pg.Equal(x => x.GranteeId).WithUncheckedOperator(x => x.RoleId, " "));
        Assert.ThrowsExactly<ArgumentException>(() => ExclusionOperator.Overlaps with { Token = "" });
    }

    /// <summary>
    /// Issue 257: the elements begin with an operator of one's own, for an operand the typed
    /// <c>Overlaps</c> does not take. What the factory builds from it is value for value what the
    /// records say, and what the typed form builds for the same operator: the form a declaration
    /// was written in is not part of it.
    /// </summary>
    [TestMethod]
    public void Started_with_an_unchecked_operator_the_declaration_is_the_one_the_records_say()
    {
        Assert.AreEqual(
            new PgExclusion.Gist([Column("Period", ExclusionOperator.Overlaps)]),
            Pg.Exclusion(Pg.WithUncheckedOperator(x => x.Period, "&&")).Declaration);
        Assert.AreEqual(
            new PgExclusion.Gist([Column("Period", ExclusionOperator.Overlaps), Column("GranteeId", ExclusionOperator.Equal)]) { Name = "ex" },
            Pg.Exclusion(Pg.WithUncheckedOperator(x => x.Period, "&&").Equal(x => x.GranteeId), name: "ex").Declaration);
        Assert.AreEqual(Pg.Exclusion(Pg.Overlaps(x => x.Period)), Pg.Exclusion(Pg.WithUncheckedOperator(x => x.Period, "&&")));

        // Any other operator, and a key that is more than a property.
        var adjacent = Pg.WithUncheckedOperator(x => x.Period, "-|-").WithUncheckedOperator(x => x.Note!.ToLower(), "<>");

        Assert.AreEqual(Column("Period", new ExclusionOperator("-|-")), adjacent.Elements[0]);
        Assert.AreEqual("x => x.Note.ToLower()", ((KeyTarget.Template)adjacent.Elements[1].Target).Sql.ToString());
        Assert.AreEqual(new ExclusionOperator("<>"), adjacent.Elements[1].Operator);
    }

    /// <summary>
    /// The starting form is the one place where a single call makes a constraint's elements from
    /// any operator. With "=" it would make them of an equality element alone, and after it
    /// <c>Equal</c> adds only more of the same: the stages would be passed in one step. It is
    /// refused with the chained form's words, since it is the chained form's rule.
    /// </summary>
    [TestMethod]
    public void Started_with_equality_the_unchecked_operator_is_refused_as_the_chained_form_refuses_it()
    {
        var chained = Assert.ThrowsExactly<ArgumentException>(() => Pg.Equal(x => x.GranteeId).WithUncheckedOperator(x => x.RoleId, "=")).Message;
        var starting = Assert.ThrowsExactly<ArgumentException>(() => Pg.WithUncheckedOperator(x => x.RoleId, "=")).Message;

        Assert.AreEqual(chained, starting);
        StringAssert.Contains(starting, "WithUncheckedOperator takes any operator but '='. For an element compared by '=', call Equal.");
        Assert.ThrowsExactly<ArgumentException>(() => Pg.WithUncheckedOperator(x => x.RoleId, " "));
    }

    /// <summary>
    /// The stage types keep the factory from building a constraint of equality elements only. What
    /// goes around the factory meets the same rule at run time.
    /// </summary>
    [TestMethod]
    public void No_way_around_the_factory_builds_a_constraint_of_equality_elements_only()
    {
        var equality = Column("GranteeId", ExclusionOperator.Equal);

        Assert.ThrowsExactly<ArgumentException>(() => new PgExclusion.Gist([equality]));
        Assert.ThrowsExactly<ArgumentException>(() => new PgExclusion.Gist([]));
        Assert.ThrowsExactly<ArgumentException>(() => Models.ActivePeriod.Map(d => d with { Elements = [equality] }));
        Assert.ThrowsExactly<ArgumentException>(() => new PgExclusion.SpGist(equality));
        Assert.ThrowsExactly<ArgumentException>(() => new PgExclusion.SpGist(Column("Period", ExclusionOperator.Overlaps)) with { Element = equality });
    }

    [TestMethod]
    public void A_declaration_compares_by_value()
    {
        var again = Pg.Exclusion(
            Pg.Equal(x => x.GranteeId).Equal(x => x.RoleId).Overlaps(x => x.Period),
            where: x => x.RevokedOn == null, deferral: Deferral.InitiallyDeferred, name: Models.Name).Declaration;

        Assert.AreEqual(Models.ActivePeriod.Declaration, again);
        Assert.AreNotEqual(Models.ActivePeriod.Declaration, again with { Deferral = Deferral.InitiallyImmediate });
        Assert.AreNotEqual<PgExclusion>(new PgExclusion.Gist([Column("Period", ExclusionOperator.Overlaps)]), new PgExclusion.SpGist(Column("Period", ExclusionOperator.Overlaps)));
    }

    /// <summary>5.x's rule for a convention that may run twice.</summary>
    [TestMethod]
    public void A_condition_is_added_once()
    {
        var active = new Predicate(SqlTemplate.FromPlaceholders("{Note} IS NOT NULL"));
        var unfiltered = Models.ActivePeriod.Declaration with { Where = null };

        Assert.AreEqual(active, unfiltered.AndWhereUnchecked(active).Where);
        Assert.AreEqual(unfiltered.AndWhereUnchecked(active), unfiltered.AndWhereUnchecked(active).AndWhereUnchecked(active));

        var both = Models.ActivePeriod.Declaration.AndWhereUnchecked(active);
        // The first condition is a lambda that is not bound yet, and is added to all the same.
        Assert.AreEqual("(x => (x.RevokedOn == null)) AND ({Note} IS NOT NULL)", both.Where!.Template.ToString());
        Assert.AreEqual(both, both.AndWhereUnchecked(active));
    }

    // ── What is stored ──

    private static IEntityType Entity<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(RoleGrant))!;
    }

    private static List<IAnnotation> Stored(IEntityType entity)
        => [.. entity.GetAnnotations().Where(a => a.Name.StartsWith("CodoMetis:Pg.Exclusion:", StringComparison.Ordinal))];

    /// <summary>
    /// The key and the value as they are written into a snapshot. A change that moves either is a
    /// change of the format: every consumer's next diff would see another declaration.
    /// </summary>
    [TestMethod]
    public void A_named_gist_constraint_is_stored_as_this()
    {
        var annotation = Stored(Entity<Models.Scheduling>()).Single();

        Assert.AreEqual("CodoMetis:Pg.Exclusion:6c399f7765274bfa", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"gist","v":3,"r":1,"name":"ex_role_grant_active_period","elements":[{"column":"GranteeId","op":"="},{"column":"RoleId","op":"="},{"column":"Period","op":"&&"}],"where":[{"col":"RevokedOn"}," IS NULL"],"deferral":"initiallyDeferred"}""",
            annotation.Value);
    }

    [TestMethod]
    public void An_unnamed_constraint_with_an_expression_is_stored_as_this()
    {
        var annotation = Stored(Entity<Models.Unnamed>()).Single();

        Assert.AreEqual("CodoMetis:Pg.Exclusion:4dad9b7fc86bbbb2", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"gist","v":3,"r":1,"elements":[{"column":"GranteeId","op":"="},{"sql":["lower(",{"col":"Note"},")"],"op":"="},{"column":"Period","op":"&&"}],"deferral":"notDeferrable"}""",
            annotation.Value);
    }

    /// <summary>
    /// The condition is part of what an unnamed constraint is. Two that differ in it alone are two
    /// declarations under two keys; were it left out of the key, the second would be refused as
    /// the first declared again, or one would replace the other in a snapshot.
    /// </summary>
    [TestMethod]
    public void The_condition_is_in_an_unnamed_constraints_key()
    {
        var stored = Stored(Entity<Models.TwoUnnamedThatDifferInTheCondition>()).Select(a => a.Name).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual("CodoMetis:Pg.Exclusion:0a13ef47017ef78b, CodoMetis:Pg.Exclusion:a689767db5f37c5e", string.Join(", ", stored));
    }

    /// <summary>
    /// Issue 291: PostgreSQL holds <c>!=</c> as <c>&lt;&gt;</c>, and the database's object is
    /// made with that operator. The declaration is not touched: the token a consumer wrote is
    /// what a snapshot holds, under the key it had, and what is read back. With a name the two
    /// spellings share a key, which is over the kind and the name; without one each has its own.
    /// </summary>
    [TestMethod]
    public void An_operator_written_with_a_bang_is_stored_as_it_was_written()
    {
        var named = Stored(Entity<Models.GranteesDifferWrittenWithABang>()).Single();
        Assert.AreEqual("CodoMetis:Pg.Exclusion:032ac0d5a7e4822c", named.Name);
        Assert.AreEqual("""{"$kind":"gist","v":3,"r":1,"name":"ex_ne","elements":[{"column":"GranteeId","op":"!="}],"deferral":"notDeferrable"}""", named.Value);

        var unnamed = Stored(Entity<Models.GranteesDifferUnnamedWrittenWithABang>()).Single();
        Assert.AreEqual("CodoMetis:Pg.Exclusion:4b87bf6714c9318b", unnamed.Name);
        Assert.AreEqual("""{"$kind":"gist","v":3,"r":1,"elements":[{"column":"GranteeId","op":"!="}],"deferral":"notDeferrable"}""", unnamed.Value);

        Assert.AreEqual("CodoMetis:Pg.Exclusion:032ac0d5a7e4822c", Stored(Entity<Models.GranteesDiffer>()).Single().Name);
        Assert.AreEqual("CodoMetis:Pg.Exclusion:ea8a031009b0bb7a", Stored(Entity<Models.GranteesDifferUnnamed>()).Single().Name);

        Assert.AreEqual(new ExclusionOperator("!="), Entity<Models.GranteesDifferWrittenWithABang>().FindDeclaration<PgExclusion>("ex_ne")!.ElementList.Single().Operator);
    }

    private const string RangeFirst = "ex_range_first";

    /// <summary>The range alone, without a name, and the range first, with one: as records, the property by its name.</summary>
    private sealed class WrittenAsRecords : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgresUnchecked(
        [
            new PgExclusion.Gist([Column("Period", ExclusionOperator.Overlaps)]),
            new PgExclusion.Gist([Column("Period", ExclusionOperator.Overlaps), Column("GranteeId", ExclusionOperator.Equal)]) { Name = RangeFirst },
        ]);
    }

    /// <summary><see cref="WrittenAsRecords" /> through the factory's starting form.</summary>
    private sealed class StartedByTheFactory : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
        [
            pg.Exclusion(pg.WithUncheckedOperator(x => x.Period, "&&")),
            pg.Exclusion(pg.WithUncheckedOperator(x => x.Period, "&&").Equal(x => x.GranteeId), name: RangeFirst),
        ]);
    }

    /// <summary>
    /// Issue 257: the starting form adds a way to write a declaration and no declaration. A
    /// project that wrote the records before the form existed has their keys and values in its
    /// snapshot; written with the factory, the model has the same ones, and the migration
    /// between the two is empty, both ways. The key of the one without a name is over all it says.
    /// </summary>
    [TestMethod]
    public void Started_by_the_factory_a_constraint_is_stored_as_the_records_are()
    {
        static List<string> StoredAs<TModel>() where TModel : ITestModel
            => [.. Stored(Entity<TModel>()).Select(a => $"{a.Name} {a.Value}").Order(StringComparer.Ordinal)];

        var records = StoredAs<WrittenAsRecords>();

        Assert.AreEqual(2, records.Count);
        CollectionAssert.AreEqual(records, StoredAs<StartedByTheFactory>());

        Assert.AreEqual(0, Contexts.Diff<WrittenAsRecords, StartedByTheFactory>().Count);
        Assert.AreEqual(0, Contexts.Diff<StartedByTheFactory, WrittenAsRecords>().Count);
        // The diffs are of something: from a table without them, both constraints are created.
        Assert.AreEqual(2, Contexts.Diff<Models.Bare, StartedByTheFactory>().Sql().Count(sql => sql.Contains("EXCLUDE USING gist", StringComparison.Ordinal)));
    }

    private static PgExclusion.SpGist SpGistPeriod => new(Column("Period", ExclusionOperator.Overlaps));

    private static Predicate NotRevoked => new(SqlTemplate.FromPlaceholders("{RevokedOn} IS NULL"));

    /// <summary>
    /// SP-GiST constraints as records, each property by its name: one with nothing but its
    /// element, one with a condition and a name, one with a deferral and a name, one with all
    /// three. Two without a name would both be <c>EX_role_grants_Period</c>.
    /// </summary>
    private sealed class SpGistAsRecords : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgresUnchecked(
        [
            SpGistPeriod,
            SpGistPeriod with { Name = "ex_sp_covered", Where = NotRevoked },
            SpGistPeriod with { Name = "ex_sp_deferred", Deferral = Deferral.InitiallyDeferred },
            SpGistPeriod with { Name = "ex_sp_all", Where = NotRevoked, Deferral = Deferral.InitiallyImmediate },
        ]);
    }

    /// <summary><see cref="SpGistAsRecords" /> through the factory.</summary>
    private sealed class SpGistByTheFactory : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
        [
            pg.SpGistExclusion(x => x.Period),
            pg.SpGistExclusion(x => x.Period, where: x => x.RevokedOn == null, name: "ex_sp_covered"),
            pg.SpGistExclusion(x => x.Period, deferral: Deferral.InitiallyDeferred, name: "ex_sp_deferred"),
            pg.SpGistExclusion(x => x.Period, where: x => x.RevokedOn == null, deferral: Deferral.InitiallyImmediate, name: "ex_sp_all"),
        ]);
    }

    /// <summary>A condition without a name, whose key is over the condition too: as a record.</summary>
    private sealed class SpGistCoveredUnnamedAsRecord : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgresUnchecked(
            [SpGistPeriod with { Where = NotRevoked }]);
    }

    /// <summary><see cref="SpGistCoveredUnnamedAsRecord" /> through the factory.</summary>
    private sealed class SpGistCoveredUnnamedByTheFactory : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
            [pg.SpGistExclusion(x => x.Period, where: x => x.RevokedOn == null)]);
    }

    /// <summary>
    /// Issue 347: the SP-GiST factory adds a way to write a declaration and no declaration. A
    /// project that wrote the record before the factory existed has its key and value in its
    /// snapshot; written with the factory, the model has the same ones, and the migration
    /// between the two is empty, both ways.
    /// </summary>
    [TestMethod]
    public void The_SP_GiST_factory_stores_the_constraint_the_records_say()
    {
        static List<string> StoredAs<TModel>() where TModel : ITestModel
            => [.. Stored(Entity<TModel>()).Select(a => $"{a.Name} {a.Value}").Order(StringComparer.Ordinal)];

        var records = StoredAs<SpGistAsRecords>();

        Assert.AreEqual(4, records.Count);
        CollectionAssert.AreEqual(records, StoredAs<SpGistByTheFactory>());
        Assert.IsTrue(
            records.Contains(
                """CodoMetis:Pg.Exclusion:5a6aaec8080e85ff {"$kind":"spgist","v":3,"r":1,"name":"ex_sp_all","element":{"column":"Period","op":"&&"},"where":[{"col":"RevokedOn"}," IS NULL"],"deferral":"initiallyImmediate"}"""),
            string.Join("\n", records));

        Assert.AreEqual(0, Contexts.Diff<SpGistAsRecords, SpGistByTheFactory>().Count);
        Assert.AreEqual(0, Contexts.Diff<SpGistByTheFactory, SpGistAsRecords>().Count);
        // The diffs are of something: from a table without them, every constraint is created.
        Assert.AreEqual(4, Contexts.Diff<Models.Bare, SpGistByTheFactory>().Sql().Count(sql => sql.Contains("EXCLUDE USING spgist", StringComparison.Ordinal)));

        var unnamed = StoredAs<SpGistCoveredUnnamedAsRecord>();
        CollectionAssert.AreEqual(unnamed, StoredAs<SpGistCoveredUnnamedByTheFactory>());
        Assert.AreEqual(0, Contexts.Diff<SpGistCoveredUnnamedAsRecord, SpGistCoveredUnnamedByTheFactory>().Count);
        Assert.AreEqual(0, Contexts.Diff<SpGistCoveredUnnamedByTheFactory, SpGistCoveredUnnamedAsRecord>().Count);
        // Its key is not the bare one's: the condition is in it.
        CollectionAssert.DoesNotContain(records, unnamed.Single());
    }

    /// <summary>The factory's range is a lambda like any other: one the translator refuses fails where it is written.</summary>
    [TestMethod]
    public void The_SP_GiST_factory_refuses_what_the_translator_refuses_where_it_is_written()
    {
        Assert.ThrowsExactly<NotSupportedException>(() => Pg.SpGistExclusion(x => x.Period, where: x => x.Note!.Normalize() == "a"));
        Assert.ThrowsExactly<ArgumentNullException>(() => Pg.SpGistExclusion((System.Linq.Expressions.Expression<Func<RoleGrant, NpgsqlTypes.NpgsqlRange<DateOnly>>>)null!));
    }

    private sealed class EveryCase : ITestModel
    {
        public static readonly PgExclusion[] Declared =
        [
            Models.ActivePeriod.Declaration,
            Models.ActivePeriod.Map(d => d with { Name = null, Deferral = Deferral.InitiallyImmediate, Where = null }).Declaration,
            new PgExclusion.SpGist(new ExclusionElement(new KeyTarget.Template(SqlTemplate.FromPlaceholders("({Period})")), new ExclusionOperator("-|-"))) { Name = "ex_adjacent", Where = new Predicate(SqlTemplate.FromPlaceholders("{Note} = 'it''s'")) },
        ];

        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().DeclarePostgresUnchecked(Declared);
    }

    /// <summary>
    /// Every case and every option comes back from the read model as the value that was declared,
    /// with a lambda as the SQL it was bound to.
    /// </summary>
    [TestMethod]
    public void The_read_model_returns_the_values_that_were_declared()
        => CollectionAssert.AreEquivalent(
            new[]
            {
                EveryCase.Declared[0] with { Where = new Predicate(SqlTemplate.FromPlaceholders("{RevokedOn} IS NULL")) },
                EveryCase.Declared[1],
                EveryCase.Declared[2],
            },
            Entity<EveryCase>().GetDeclarations<PgExclusion>().ToList());

    private static PgExclusion ReadBack(string value)
    {
        using var context = Contexts.Of<Models.Bare>();
        var entity = (IMutableEntityType)new ModelBuilder().Entity<RoleGrant>().Metadata;
        entity.SetAnnotation("CodoMetis:Pg.Exclusion:0000000000000000", value);
        return entity.GetDeclarations<PgExclusion>().Single();
    }

    /// <summary>
    /// What a newer version wrote and this one does not know is refused, never read as something
    /// else: a declaration that comes out of a snapshot as another one is a migration nobody asked for.
    /// </summary>
    [TestMethod]
    [DataRow("""{"$kind":"brin","v":3,"r":1,"elements":[{"column":"Period","op":"&&"}],"deferral":"notDeferrable"}""", "kind 'brin'")]
    [DataRow("""{"$kind":"gist","v":3,"r":1,"elements":[{"column":"Period","op":"&&"}],"deferral":"sometimes"}""", "'sometimes'")]
    [DataRow("""{"$kind":"gist","v":3,"r":1,"elements":[{"column":"Period","op":"&&"}]}""", "deferral")]
    [DataRow("""{"$kind":"gist","v":3,"r":1,"elements":[{"column":"Period","sql":[{"col":"Period"}],"op":"&&"}],"deferral":"notDeferrable"}""", "exactly one")]
    // The preview's form of SQL, one string, and text in two pieces where the writer writes one.
    [DataRow("""{"$kind":"gist","v":3,"r":1,"elements":[{"column":"Period","op":"&&"}],"where":"{RevokedOn} IS NULL","deferral":"notDeferrable"}""", "'where' that is not a list")]
    [DataRow("""{"$kind":"gist","v":3,"r":1,"elements":[{"column":"Period","op":"&&"}],"where":[{"col":"RevokedOn"}," IS"," NULL"],"deferral":"notDeferrable"}""", "that is not the one that was stored")]
    [DataRow("""{"$kind":"gist","v":3,"r":1,"elements":[{"op":"&&"}],"deferral":"notDeferrable"}""", "exactly one")]
    [DataRow("""{"$kind":"gist","v":3,"r":1,"elements":[{"column":"Period","op":"&&","ops":"range_ops"}],"deferral":"notDeferrable"}""", "ops")]
    public void A_stored_form_this_version_does_not_know_is_refused(string value, string expected)
    {
        var refusal = Assert.Throws<Exception>(() => ReadBack(value));
        StringAssert.Contains(refusal.Message, expected);
    }

    private sealed class Unwired(DbContextOptions<Unwired> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().DeclarePostgres(_ => [Models.ActivePeriod]);
    }

    /// <summary>The first of the three guards, through this package's entry point: no wiring, no declaration.</summary>
    [TestMethod]
    public void Without_UseSchemaKit_the_declaration_fails_where_it_is_written()
    {
        using var context = new Unwired(new DbContextOptionsBuilder<Unwired>().UseNpgsql(Contexts.Offline).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options);

        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
        StringAssert.Contains(refusal.Message, "UseSchemaKit");
    }

    private sealed class Twice : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>()
            .DeclarePostgres(_ => [Models.ActivePeriod])
            .DeclarePostgres(_ => [Models.ActivePeriod.Map(d => d with { Where = null })]);
    }

    /// <summary>The kernel's rule holds through <c>DeclarePostgres</c>: a second declaration under a name is no update.</summary>
    [TestMethod]
    public void A_name_declared_twice_is_refused()
    {
        using var context = Contexts.Of<Twice>();
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
    }
}
