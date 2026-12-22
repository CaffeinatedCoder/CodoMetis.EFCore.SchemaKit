using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What a migration holds for an index, without a server: the statements and their place among
/// EF Core's operations. Whether they do what they say is
/// <see cref="Integration.PgIndexLiveTests" />'s, which applies each of these pairs.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgIndexMigrationTests
{
    private const string CreateActive =
        """CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE "RevokedOn" IS NULL;""";

    private const string DropActive = "DROP INDEX ux_role_grant_active;";

    /// <summary>An expression is written in parentheses of its own, and an order only where it is not the direction's own.</summary>
    private const string CreateByNote =
        """CREATE INDEX ix_role_grant_note ON role_grants ((lower("Note")), "RevokedOn" DESC NULLS LAST);""";

    private const string DropByNote = "DROP INDEX ix_role_grant_note;";

    [TestMethod]
    public void The_create_script_creates_the_indexes_after_their_table()
    {
        using var context = Contexts.Of<IndexModels.WithBoth>();
        var script = context.Database.GenerateCreateScript();

        StringAssert.Contains(script, CreateActive);
        StringAssert.Contains(script, CreateByNote);
        Assert.IsTrue(script.IndexOf("CREATE TABLE role_grants", StringComparison.Ordinal) < script.IndexOf(CreateActive, StringComparison.Ordinal), script);
        Assert.IsFalse(script.Contains("IF NOT EXISTS", StringComparison.Ordinal), script);
    }

    /// <summary>One statement each, and nothing in EF Core's own index metadata: no <c>CreateIndexOperation</c>.</summary>
    [TestMethod]
    public void A_new_index_is_one_statement()
        => CollectionAssert.AreEqual(new[] { CreateActive, CreateByNote }, Contexts.Diff<Models.Bare, IndexModels.WithBoth>().Shape());

    /// <summary>A drop names the index and says no <c>IF EXISTS</c>: one that is gone already is a database that differs from the snapshot.</summary>
    [TestMethod]
    public void An_index_no_longer_declared_is_dropped_by_name()
        => CollectionAssert.AreEqual(new[] { DropActive }, Contexts.Diff<IndexModels.WithBoth, IndexModels.WithByNote>().Shape());

    // ── CONCURRENTLY ──

    /// <summary>The annotation's name, written down a second time: it is in consumers' migrations.</summary>
    private const string Stamp = "CodoMetis:SchemaKit:Object";

    private static readonly string CreateActiveConcurrently = CreateActive.Replace("INDEX ux_", "INDEX CONCURRENTLY ux_");

    private static List<string> WithItsTransaction(IEnumerable<MigrationOperation> operations)
        => [.. operations.Select(o => o is SqlOperation sql
            ? $"{sql.Sql} | {(sql.SuppressTransaction ? "outside" : "inside")} | {sql.FindAnnotation(Stamp)?.Value ?? "-"}"
            : o.GetType().Name)];

    /// <summary>
    /// <c>CONCURRENTLY</c> stands behind <c>INDEX</c>, the statement runs outside the migration's
    /// transaction, and it says which index it is for. The index's other statements, and the
    /// statement of an index that is built in the transaction, say nothing.
    /// </summary>
    [TestMethod]
    public void An_index_built_concurrently_is_created_outside_the_transaction()
    {
        CollectionAssert.AreEqual(
            new[] { $"{CreateActiveConcurrently} | outside | Pg.Index 'ux_role_grant_active' on RoleGrant", $"{CreateByNote} | inside | -" },
            WithItsTransaction(Contexts.Diff<Models.Bare, IndexModels.ByNoteAndActiveConcurrently>()));

        // For the create alone: a drop and a rename are written as for any index.
        CollectionAssert.AreEqual(
            new[] { $"{DropActive} | inside | -" },
            WithItsTransaction(Contexts.Diff<IndexModels.WithActiveConcurrently, Models.Bare>()));
        CollectionAssert.AreEqual(
            new[] { "ALTER INDEX ux_role_grant_active RENAME TO ux_renamed; | inside | -" },
            WithItsTransaction(Contexts.Diff<IndexModels.WithActiveConcurrently, IndexModels.ActiveConcurrentlyRenamed>()));

    }

    /// <summary>
    /// A changed index that is built concurrently is built beside the one that is there, under
    /// the name PostgreSQL itself gives such an index, and takes its place in one transaction
    /// (issue 213). A drop ahead of the build is committed before the build begins.
    /// </summary>
    [TestMethod]
    public void A_changed_index_built_concurrently_is_built_beside_the_old_one()
    {
        var changed = CreateActiveConcurrently.Replace("UNIQUE ", "").Replace(" NULLS NOT DISTINCT", "");

        CollectionAssert.AreEqual(
            new[]
            {
                $"{changed.Replace("ux_role_grant_active ON", "ux_role_grant_active_ccnew ON")} | outside | Pg.Index 'ux_role_grant_active' on RoleGrant",
                $"{DropActive} | inside | -",
                "ALTER INDEX ux_role_grant_active_ccnew RENAME TO ux_role_grant_active; | inside | -",
            },
            WithItsTransaction(Contexts.Diff<IndexModels.WithActiveConcurrently, IndexModels.ActiveConcurrentlyNotUnique>()));

        // Under another name as well it is no change of one index: one index goes and another
        // comes, in that order, and the table is without either while the second is built.
        CollectionAssert.AreEqual(
            new[]
            {
                $"{DropActive} | inside | -",
                $"{changed.Replace("ux_role_grant_active ON", "ux_renamed ON")} | outside | Pg.Index 'ux_renamed' on RoleGrant",
            },
            WithItsTransaction(Contexts.Diff<IndexModels.WithActiveConcurrently, IndexModels.ActiveConcurrentlyRenamedAndNotUnique>()));

        // It is the index as it is going to be that says how it is built: one that was built
        // concurrently and no longer is, is dropped and created in the transaction.
        CollectionAssert.AreEqual(
            new[] { $"{DropActive} | inside | -", $"{changed.Replace("CONCURRENTLY ", "")} | inside | -" },
            WithItsTransaction(Contexts.Diff<IndexModels.WithActiveConcurrently, IndexModels.ActiveNotUnique>()));
    }

    /// <summary>A name that cannot take the suffix is cut at a character, to the 63 bytes PostgreSQL keeps.</summary>
    [TestMethod]
    public void The_name_beside_a_long_name_is_cut_to_what_PostgreSQL_keeps()
    {
        var beside = Contexts.Diff<IndexModels.LongNamedConcurrently, IndexModels.LongNamedConcurrentlyOnTheGrantee>().Shape();

        Assert.HasCount(3, beside);
        StringAssert.StartsWith(beside[0], "CREATE INDEX CONCURRENTLY ix_role_grant_0123456789_0123456789_0123456789_012345678_ccnew ON");
        Assert.AreEqual($"""ALTER INDEX ix_role_grant_0123456789_0123456789_0123456789_012345678_ccnew RENAME TO {IndexModels.LongName};""", beside[2]);
    }

    /// <summary>Every access method takes it, in the same place.</summary>
    [TestMethod]
    public void An_index_of_any_method_is_built_concurrently()
    {
        var plain = Contexts.Diff<IndexModels.DocumentsBare, IndexModels.EveryMethod>().OfType<SqlOperation>().ToList();
        var concurrently = Contexts.Diff<IndexModels.DocumentsBare, IndexModels.EveryMethodConcurrently>().OfType<SqlOperation>().ToList();

        // The extension a GiST key needs is ensured in the transaction, as before.
        Assert.AreEqual("CREATE EXTENSION IF NOT EXISTS btree_gist;", concurrently[0].Sql);
        Assert.IsFalse(concurrently[0].SuppressTransaction);

        Assert.AreEqual(8, concurrently.Count);
        CollectionAssert.AreEqual(
            plain.Skip(1).Select(o => o.Sql.Replace("CREATE INDEX ", "CREATE INDEX CONCURRENTLY ")).ToList(),
            concurrently.Skip(1).Select(o => o.Sql).ToList());
        Assert.IsTrue(concurrently.Skip(1).All(o => o.SuppressTransaction && o.FindAnnotation(Stamp) is not null));
        Assert.IsFalse(plain.Any(o => o.SuppressTransaction || o.GetAnnotations().Any()));
    }

    /// <summary>
    /// How an index is built says nothing about the index: a model that only adds or takes away
    /// <c>concurrently:</c> is no migration, either way, and no pending change.
    /// </summary>
    [TestMethod]
    public void Concurrently_alone_is_no_migration()
    {
        Assert.AreEqual(0, Contexts.Diff<IndexModels.WithActive, IndexModels.WithActiveConcurrently>().Count);
        Assert.AreEqual(0, Contexts.Diff<IndexModels.WithActiveConcurrently, IndexModels.WithActive>().Count);
        Assert.AreEqual(0, Contexts.Diff<IndexModels.Unnamed, IndexModels.UnnamedConcurrently>().Count);
        Assert.AreEqual(0, Contexts.Diff<IndexModels.UnnamedConcurrently, IndexModels.Unnamed>().Count);

        using var from = Contexts.Of<IndexModels.WithActive>();
        using var to = Contexts.Of<IndexModels.WithActiveConcurrently>();
        Assert.IsFalse(to.GetService<IMigrationsModelDiffer>().HasDifferences(from.Relational(), to.Relational()));
    }

    /// <summary>The create script holds the statement too: <c>EnsureCreated()</c> runs it outside a transaction.</summary>
    [TestMethod]
    public void The_create_script_builds_it_concurrently()
    {
        using var context = Contexts.Of<IndexModels.WithActiveConcurrently>();

        StringAssert.Contains(context.Database.GenerateCreateScript(), CreateActiveConcurrently);
    }

    /// <summary>
    /// An idempotent script puts every statement into a <c>DO</c> block, where PostgreSQL refuses
    /// this one (25001) while psql goes on and records the migration (#155). So the script is not
    /// written: the refusal names the index and the ways that carry the statement. Those ways
    /// write it as it is, outside a transaction.
    /// </summary>
    [TestMethod]
    public void An_idempotent_script_is_refused_and_no_other_way()
    {
        var operations = Contexts.Diff<Models.Bare, IndexModels.WithActiveConcurrently>();
        using var context = Contexts.Of<IndexModels.WithActiveConcurrently>();
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var model = context.GetService<IDesignTimeModel>().Model;

        foreach (var carried in new[] { MigrationsSqlGenerationOptions.Default, MigrationsSqlGenerationOptions.Script })
        {
            var command = generator.Generate(operations, model, carried).Single();
            Assert.IsTrue(command.TransactionSuppressed, carried.ToString());
            StringAssert.Contains(command.CommandText, CreateActiveConcurrently);
        }

        foreach (var refused in new[] { MigrationsSqlGenerationOptions.Idempotent, MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent })
        {
            var error = Assert.ThrowsExactly<InvalidOperationException>(() => generator.Generate(operations, model, refused), refused.ToString());
            StringAssert.Contains(error.Message, "Pg.Index 'ux_role_grant_active' on RoleGrant");
            StringAssert.Contains(error.Message, CreateActiveConcurrently);
            StringAssert.Contains(error.Message, "25001");
            StringAssert.Contains(error.Message, "without --idempotent");
        }

        // The same index built in the transaction is carried by an idempotent script.
        var plain = Contexts.Diff<Models.Bare, IndexModels.WithActive>();
        Assert.IsFalse(generator.Generate(plain, model, MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent).Single().TransactionSuppressed);
    }

    [TestMethod]
    public void A_model_against_itself_is_no_operation()
        => Assert.AreEqual(0, Contexts.Diff<IndexModels.WithBoth, IndexModels.WithBoth>().Count);

    [TestMethod]
    public void Another_name_is_a_rename_in_place()
        => CollectionAssert.AreEqual(
            new[] { "ALTER INDEX ux_role_grant_active RENAME TO ux_renamed;" },
            Contexts.Diff<IndexModels.WithActive, IndexModels.ActiveRenamed>().Shape());

    /// <summary>The index is found by its schema, and the new name has none: a rename leaves an index in the schema it is in.</summary>
    [TestMethod]
    public void A_rename_in_a_schema_names_the_schema_once()
        => CollectionAssert.AreEqual(
            new[] { "ALTER INDEX grants.ux_role_grant_active RENAME TO ux_renamed;" },
            Contexts.Diff<IndexModels.ActiveInASchema, IndexModels.ActiveRenamedInASchema>().Shape());

    /// <summary>
    /// PostgreSQL changes nothing about an index that is declared here but its name. Whatever
    /// else differs under one name takes a drop and a create.
    /// </summary>
    [TestMethod]
    public void Anything_else_that_differs_is_a_rebuild()
    {
        static void Rebuilt<TTo>(string create) where TTo : ITestModel
            => CollectionAssert.AreEqual(new[] { DropActive, create }, Contexts.Diff<IndexModels.WithActive, TTo>().Shape(), typeof(TTo).Name);

        Rebuilt<IndexModels.ActiveNotUnique>(CreateActive.Replace("UNIQUE ", "").Replace(" NULLS NOT DISTINCT", ""));
        Rebuilt<IndexModels.ActiveWithDistinctNulls>(CreateActive.Replace(" NULLS NOT DISTINCT", ""));
        Rebuilt<IndexModels.ActiveWithoutTheNote>(CreateActive.Replace(""" INCLUDE ("Note")""", ""));
        Rebuilt<IndexModels.ActiveWithoutACondition>(CreateActive.Replace(""" WHERE "RevokedOn" IS NULL""", ""));
        Rebuilt<IndexModels.ActiveTheOtherWayRound>(CreateActive.Replace("""("GranteeId", "RoleId")""", """("RoleId", "GranteeId")"""));
        Rebuilt<IndexModels.ActiveDescending>(CreateActive.Replace("""("GranteeId", "RoleId")""", """("GranteeId" DESC, "RoleId")"""));
    }

    /// <summary>
    /// An ascending key has its nulls last and a descending one first, and the catalog says
    /// neither. A key that says so is the same index: no statement, either way.
    /// </summary>
    [TestMethod]
    public void An_order_PostgreSQL_has_anyway_is_not_another_index()
    {
        Assert.AreEqual(0, Contexts.Diff<IndexModels.WithByNote, IndexModels.ByNoteWithItsDefaultsWritten>().Count);
        Assert.AreEqual(0, Contexts.Diff<IndexModels.ByNoteWithItsDefaultsWritten, IndexModels.WithByNote>().Count);
        Assert.AreEqual(0, Contexts.Diff<IndexModels.Descending, IndexModels.DescendingNullsFirst>().Count);

        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_revoked ON role_grants ("RevokedOn" DESC);""" },
            Contexts.Diff<Models.Bare, IndexModels.DescendingNullsFirst>().Shape());

        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_revoked;", """CREATE INDEX ix_revoked ON role_grants ("RevokedOn" NULLS FIRST);""" },
            Contexts.Diff<IndexModels.Descending, IndexModels.AscendingNullsFirst>().Shape());
    }

    /// <summary>
    /// The default name is EF Core's for an index, and 5.x's: <c>IX</c>, the table, then a
    /// column's name and an expression's letters and digits. That an index is unique is not in it.
    /// </summary>
    [TestMethod]
    public void An_index_without_a_name_gets_the_default_one()
    {
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX "IX_role_grants_GranteeId" ON role_grants ("GranteeId");""" },
            Contexts.Diff<Models.Bare, IndexModels.OnGrantee>().Shape());

        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX "IX_role_grants_GranteeId_lowerNote" ON role_grants ("GranteeId", (lower("Note")));""" },
            Contexts.Diff<Models.Bare, IndexModels.Unnamed>().Shape());
    }

    // ── EF Core changes what the indexes read ──

    /// <summary>A rename of the table and of a column of every kind leaves both indexes alone: PostgreSQL rewrites what reads them.</summary>
    [TestMethod]
    public void Renames_under_an_index_are_followed()
    {
        var shape = Contexts.Diff<IndexModels.WithBoth, IndexModels.BothRenamedAround>().Shape();

        Assert.IsFalse(shape.Any(operation => operation.Contains("INDEX", StringComparison.Ordinal)), string.Join("\n", shape));
        Assert.AreEqual(3, shape.Count(operation => operation == "RenameColumnOperation"), string.Join("\n", shape));
    }

    /// <summary>The default name is built from the column's name, so a renamed column is one rename of the index, in place.</summary>
    [TestMethod]
    public void A_renamed_column_renames_a_default_named_index()
        => CollectionAssert.AreEqual(
            new[] { "RenameColumnOperation", """ALTER INDEX "IX_role_grants_GranteeId_lowerNote" RENAME TO "IX_role_grants_grantee_lowerNote";""" },
            Contexts.Diff<IndexModels.Unnamed, IndexModels.UnnamedRenamedAround>().Shape());

    /// <summary>An index moves with its table, and is named in the schema it is in by then.</summary>
    [TestMethod]
    public void A_table_that_moves_takes_its_indexes_along()
    {
        CollectionAssert.AreEqual(
            new[] { "EnsureSchemaOperation", "RenameTableOperation" },
            Contexts.Diff<IndexModels.WithBoth, IndexModels.BothMoved>().Shape());

        CollectionAssert.AreEqual(
            new[] { "DROP INDEX grants.ix_role_grant_note;", "DROP INDEX grants.ux_role_grant_active;" },
            Contexts.Diff<IndexModels.BothMoved, Models.GrantsMovedUndeclared>().Shape());
    }

    /// <summary>
    /// A column of another type under a key, or carried, leaves the index alone: PostgreSQL builds
    /// it again by a definition that holds nothing of the type. One an expression or the condition
    /// reads has the index out of its way (#515): there the definition keeps the old type.
    /// </summary>
    [TestMethod]
    public void An_altered_column_leaves_the_indexes_alone_unless_an_expression_or_the_condition_reads_it()
    {
        CollectionAssert.AreEqual(
            new[] { "AlterColumnOperation" },
            Contexts.Diff<IndexModels.WithBoth, IndexModels.BothWithALongGrantee>().Shape(),
            "a key");
        CollectionAssert.AreEqual(
            new[] { DropByNote, "AlterColumnOperation", CreateByNote },
            Contexts.Diff<IndexModels.WithBoth, IndexModels.BothWithAShortNote>().Shape(),
            "carried by the one index, which stays, and in a key's expression of the other");
        CollectionAssert.AreEqual(
            new[]
            {
                "DROP INDEX ix_role_for_grantees;",
                "AlterColumnOperation",
                """CREATE INDEX ix_role_for_grantees ON role_grants ("RoleId") WHERE "GranteeId" > 0;""",
            },
            Contexts.Diff<IndexModels.ForGrantees, IndexModels.ForLongGrantees>().Shape(),
            "the condition's");
    }

    private static List<string> Altered<TObject, TFrom, TTo>()
        where TObject : IMembershipObject
        where TFrom : IMembershipColumns
        where TTo : IMembershipColumns
        => Contexts.Diff<AlteredColumnModels.On<TObject, TFrom>, AlteredColumnModels.On<TObject, TTo>>().Shape();

    /// <summary>What of the column is altered decides, both ways: its default and whether it can be null leave an index alone that reads it in its condition.</summary>
    [TestMethod]
    public void What_was_altered_of_the_conditions_column_decides_whether_the_index_is_rebuilt()
    {
        const string drop = "DROP INDEX ob_membership;";
        const string create = """CREATE UNIQUE INDEX ob_membership ON memberships ("Handle") WHERE "Status" = 'Active';""";
        string[] rebuilt = [drop, "AlterColumnOperation", create];
        string[] stays = ["AlterColumnOperation"];

        void Both<TColumns>(string[] expected, string what) where TColumns : IMembershipColumns
        {
            CollectionAssert.AreEqual(expected, Altered<AlteredColumnModels.ActiveHandle, AlteredColumnModels.Plain, TColumns>(), what);
            CollectionAssert.AreEqual(expected, Altered<AlteredColumnModels.ActiveHandle, TColumns, AlteredColumnModels.Plain>(), what + ", back");
        }

        Both<AlteredColumnModels.StatusWithoutCase>(rebuilt, "the type");
        Both<AlteredColumnModels.ShortStatus>(rebuilt, "its length");
        Both<AlteredColumnModels.StatusWithAComment>(rebuilt, "something the change has no word for");
        Both<AlteredColumnModels.StatusWithADefault>(stays, "the default");
        Both<AlteredColumnModels.OptionalStatus>(stays, "whether it can be null");

        // Another name for the column in the same migration (#552): EF Core alters it under the new
        // one, which the index's own dependency does not have.
        CollectionAssert.AreEqual(
            new[] { drop, "RenameColumnOperation", "AlterColumnOperation", create.Replace("Status", "State") },
            Altered<AlteredColumnModels.ActiveHandle, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCaseRenamed>());
        CollectionAssert.AreEqual(
            new[] { drop, "RenameColumnOperation", "AlterColumnOperation", create },
            Altered<AlteredColumnModels.ActiveHandle, AlteredColumnModels.StatusWithoutCaseRenamed, AlteredColumnModels.Plain>());

        // SQL written by hand reads the column it names by a placeholder, and may read any other (#532).
        CollectionAssert.AreEqual(rebuilt, Altered<AlteredColumnModels.ActiveHandleInSql, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCase>());
        CollectionAssert.AreEqual(rebuilt, Altered<AlteredColumnModels.ActiveHandleInSqlThatNamesNoColumn, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCase>());
        CollectionAssert.AreEqual(stays, Altered<AlteredColumnModels.ActiveHandleInSqlThatNamesNoColumn, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithADefault>());
        CollectionAssert.AreEqual(stays, Altered<AlteredColumnModels.ActiveHandleInSqlThatNamesNoColumn, AlteredColumnModels.OptionalStatus, AlteredColumnModels.Plain>());

        // Two columns are altered, and the index is out of the way of both.
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ob_membership;", "AlterColumnOperation", "AlterColumnOperation", """CREATE INDEX ob_membership ON memberships ("Handle") WHERE "StartsAt" < "EndsAt";""" },
            Altered<AlteredColumnModels.StartingBeforeTheEnd, AlteredColumnModels.Plain, AlteredColumnModels.InTimeZones>());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ob_membership;", "AlterColumnOperation", "AlterColumnOperation", """CREATE INDEX ob_membership ON memberships ((("Status" || "Region")));""" },
            Altered<AlteredColumnModels.ByStatusAndRegion, AlteredColumnModels.CollatedC, AlteredColumnModels.CollatedPosix>());
    }

    /// <summary>
    /// An index built concurrently whose condition changes with the column's type: dropped before,
    /// and built after, still outside the transaction. Built beside the old one, the old one was
    /// under the column's change, which it does not stand (#515).
    /// </summary>
    [TestMethod]
    public void A_concurrent_index_is_out_of_the_way_of_a_type_change_of_the_conditions_column()
    {
        var operations = Contexts.Diff<
            AlteredColumnModels.On<AlteredColumnModels.OfOneKindConcurrently, AlteredColumnModels.Plain>,
            AlteredColumnModels.On<AlteredColumnModels.OfOneKindConcurrently, AlteredColumnModels.KindAsText>>();

        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ob_membership;", "AlterColumnOperation", """CREATE INDEX CONCURRENTLY ob_membership ON memberships ("Handle") WHERE "Kind" = '1';""" },
            operations.Shape());
        CollectionAssert.AreEqual(new[] { false, true }, operations.OfType<SqlOperation>().Select(operation => operation.SuppressTransaction).ToArray());
    }

    /// <summary>
    /// The package's table for an altered column, cell by cell (#515): the way the column is read,
    /// and what was altered. A column read in two ways is answered as the expression's or the
    /// condition's, and one alteration that is read again decides beside others that are not.
    /// </summary>
    [TestMethod]
    [DataRow(nameof(PgObjectKind.Index))]
    [DataRow(nameof(PgObjectKind.ExclusionConstraint))]
    public void The_packages_table_answers_an_altered_column_by_the_way_it_is_read_and_what_was_altered(string kindName)
    {
        var kind = Enum.Parse<PgObjectKind>(kindName);
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        var table = new TableRef(null, dialect.Identifier("role_grants"));
        var column = dialect.Identifier("Note");

        Impact Of(ColumnAlteration what, params ColumnRole[] roles)
            => PgImpact.Of(kind, roles.Select(role => (Dependency)new Dependency.Column(table, column, role)), new BaseChange.ColumnAltered(table, column, what));

        const ColumnAlteration nothingRead = ColumnAlteration.Default | ColumnAlteration.BecomesNullable | ColumnAlteration.BecomesRequired;

        foreach (var what in Enum.GetValues<ColumnAlteration>())
        {
            Impact read = (what & nothingRead) != 0 ? new Impact.Unaffected() : new Impact.RebuildAround();
            foreach (var role in new[] { ColumnRole.Expression, ColumnRole.Condition })
            {
                Assert.AreEqual(read, Of(what, role), $"{what}, {role}");
                Assert.AreEqual(read, Of(what, ColumnRole.Key, role), $"{what}, {role} and a key");
                Assert.AreEqual(new Impact.RebuildAround(), Of(what | ColumnAlteration.Type, role), $"{what} with the type, {role}");
            }

            Assert.AreEqual(new Impact.Unaffected(), Of(what, ColumnRole.Key), $"{what}, a key");

            // SQL written by hand may read any column of the table: this one as a key beside it, or one nothing names (#532).
            var altered = new BaseChange.ColumnAltered(table, column, what);
            Assert.AreEqual(read, PgImpact.Of(kind, [new Dependency.Column(table, column, ColumnRole.Key), new Dependency.WholeTable(table)], altered), $"{what}, a key beside SQL written by hand");
            Assert.AreEqual(read, PgImpact.Of(kind, [new Dependency.WholeTable(table)], altered), $"{what}, SQL written by hand");
        }

        Assert.AreEqual(new Impact.Unaffected(), Of(nothingRead, ColumnRole.Condition));
    }

    /// <summary>
    /// PostgreSQL drops an index with any column it reads. So no drop is written, which would
    /// fail on an index that is gone, and what the model still declares is created again.
    /// </summary>
    [TestMethod]
    public void A_dropped_column_takes_the_index_with_it_and_what_is_still_declared_is_created_again()
    {
        CollectionAssert.AreEqual(
            new[] { "DropColumnOperation", """CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE "RevokedOn" IS NULL;""" },
            Contexts.Diff<IndexModels.WithActive, IndexModels.ActiveWithoutTheRole>().Shape(),
            "a key");

        CollectionAssert.AreEqual(
            new[] { "DropColumnOperation", CreateActive.Replace(""" WHERE "RevokedOn" IS NULL""", "") },
            Contexts.Diff<IndexModels.WithActive, IndexModels.ActiveWithoutRevocation>().Shape(),
            "the condition's");

        CollectionAssert.AreEqual(
            new[] { "DropColumnOperation", CreateActive.Replace(""" INCLUDE ("Note")""", "") },
            Contexts.Diff<IndexModels.WithActive, IndexModels.ActiveAndNoNote>().Shape(),
            "an included one");

        CollectionAssert.AreEqual(
            new[] { "DropColumnOperation", """CREATE INDEX ix_role_grant_note ON role_grants ("RevokedOn" DESC NULLS LAST);""" },
            Contexts.Diff<IndexModels.WithByNote, IndexModels.ByNoteAndNoNote>().Shape(),
            "an expression's");

        CollectionAssert.AreEqual(
            new[] { DropByNote, "DropColumnOperation" },
            Contexts.Diff<IndexModels.WithByNote, IndexModels.NoNoteAndNothingDeclared>().Shape(),
            "and an index nothing declares any more is dropped first, as any other");
    }

    /// <summary>
    /// The same when the table is renamed or moved in the migration that drops the column (#516).
    /// EF Core drops the column first, from the table as the source names it, and the index was
    /// not told: a changed index that is built concurrently is changed in place (#213), so the
    /// plan built the new one beside an index the server had dropped with the column, and its
    /// <c>DROP INDEX</c> failed after the build was committed. Told, the index is lost: no drop,
    /// and one build under its own name.
    /// </summary>
    [TestMethod]
    public void A_dropped_column_takes_the_index_with_it_also_when_its_table_is_renamed_or_moved()
    {
        CollectionAssert.AreEqual(
            new[] { "DropColumnOperation", """CREATE INDEX CONCURRENTLY ix_role_grant_grantee ON role_grants ("GranteeId");""" },
            Contexts.Diff<IndexModels.ByGranteeAndRoleConcurrently, IndexModels.ByGranteeConcurrentlyWithoutTheRole>().Shape(),
            "the control: the table keeps its name");

        CollectionAssert.AreEqual(
            new[]
            {
                "DropPrimaryKeyOperation", "DropColumnOperation", "RenameTableOperation", "AddPrimaryKeyOperation",
                """CREATE INDEX CONCURRENTLY ix_role_grant_grantee ON role_holdings ("GranteeId");""",
            },
            Contexts.Diff<IndexModels.ByGranteeAndRoleConcurrently, IndexModels.ByGranteeConcurrentlyWithoutTheRoleRenamed>().Shape(),
            "renamed");

        CollectionAssert.AreEqual(
            new[]
            {
                "DropColumnOperation", "EnsureSchemaOperation", "RenameTableOperation",
                """CREATE INDEX CONCURRENTLY ix_role_grant_grantee ON grants.role_grants ("GranteeId");""",
            },
            Contexts.Diff<IndexModels.ByGranteeAndRoleConcurrently, IndexModels.ByGranteeConcurrentlyWithoutTheRoleMoved>().Shape(),
            "moved");
    }

    /// <summary>
    /// SQL written by hand names its columns in its own text, which nothing here reads. PostgreSQL
    /// renames a column inside the index, and the SQL in the model still says the old name: left
    /// to follow, the database would hold an index on the renamed column while the model
    /// describes one on a column that is gone, or on another column that took the name. So the
    /// index is rebuilt around a column's rename, whichever column it is: the create then fails
    /// on SQL that names the old column, or builds what the SQL says.
    /// </summary>
    [TestMethod]
    public void A_renamed_column_under_SQL_written_by_hand_is_rebuilt_around()
    {
        const string create = """CREATE INDEX ix_by_hand ON role_grants ((upper("Note")));""";

        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_by_hand;", "RenameColumnOperation", create },
            Contexts.Diff<IndexModels.ByHandWrittenSql, IndexModels.ByHandWrittenSqlWithTheNoteRenamed>().Shape());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_by_hand;", "RenameColumnOperation", "CREATE INDEX ix_by_hand ON role_grants ((upper(memo)));" },
            Contexts.Diff<IndexModels.ByHandWrittenSql, IndexModels.ByHandWrittenSqlForTheMemo>().Shape());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_by_hand;", "RenameColumnOperation", create },
            Contexts.Diff<IndexModels.ByHandWrittenSql, IndexModels.ByHandWrittenSqlWithTheRoleRenamed>().Shape());

        // The table's own name can stand in such SQL too, so its rename and its move are the same.
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_by_hand;", "RenameTableOperation", """CREATE INDEX ix_by_hand ON grants ((upper("Note")));""" },
            Contexts.Diff<IndexModels.ByHandWrittenSql, IndexModels.ByHandWrittenSqlOnARenamedTable>().Shape().Where(o => o is not ("DropPrimaryKeyOperation" or "AddPrimaryKeyOperation")).ToArray());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_by_hand;", "EnsureSchemaOperation", "RenameTableOperation", """CREATE INDEX ix_by_hand ON grants.role_grants ((upper("Note")));""" },
            Contexts.Diff<IndexModels.ByHandWrittenSql, IndexModels.ByHandWrittenSqlInASchema>().Shape());
    }

    /// <summary>
    /// SQL written by hand names no column, so nothing says whether it reads the one that goes.
    /// The index is taken out of the way and created again: were it read, the create fails.
    /// </summary>
    [TestMethod]
    public void A_dropped_column_under_SQL_written_by_hand_is_rebuilt_around()
        => CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_by_hand;", "DropColumnOperation", """CREATE INDEX ix_by_hand ON role_grants ((upper("Note")));""" },
            Contexts.Diff<IndexModels.ByHandWrittenSql, IndexModels.ByHandWrittenSqlWithoutTheRole>().Shape());

    // ── Names ──

    /// <summary>
    /// An index is a relation of its schema, as EF Core's own indexes are, and the default name
    /// is the one EF Core gives its own: declared both ways, one index is refused as two.
    /// </summary>
    [TestMethod]
    public void An_index_under_the_name_of_one_of_EF_Cores_is_a_collision()
    {
        using var context = Contexts.Of<IndexModels.OnGranteeBesideEfCoresOwn>();

        var refusal = Assert.ThrowsExactly<SchemaValidationException>(() => context.Database.GenerateCreateScript());

        Assert.AreEqual("SK1001", refusal.Diagnostics.Single().Id);
        StringAssert.Contains(refusal.Message, "IX_role_grants_GranteeId");
    }

    /// <summary>A rename in place runs after EF Core's operations, where the old name is taken by then: a drop before and a create after.</summary>
    [TestMethod]
    public void A_rename_whose_old_name_EF_Core_takes_is_a_rebuild()
        => CollectionAssert.AreEqual(
            new[] { DropActive, "CreateIndexOperation", CreateActive.Replace(IndexModels.ActiveName, "ux_renamed") },
            Contexts.Diff<IndexModels.WithActive, IndexModels.ActiveRenamedAndItsOldNameReused>().Shape());

    /// <summary>One name in two schemas is two indexes, and each is dropped by its schema.</summary>
    [TestMethod]
    public void A_drop_names_the_schema()
        => CollectionAssert.AreEqual(
            new[] { "DROP INDEX grants.ix_period;" },
            Contexts.Diff<IndexModels.TwoSchemas, IndexModels.TwoSchemasOneIndex>().Shape());

    // ── A table per type ──

    /// <summary>
    /// Declared on the root of a TPC hierarchy, the index is in every table of it: a unique index
    /// of one table says nothing about another's rows. A stated name is a relation's, taken in
    /// the whole schema, so a derived type's copy has its table behind it.
    /// </summary>
    [TestMethod]
    public void On_the_root_of_TPC_every_table_gets_its_index()
    {
        CollectionAssert.AreEquivalent(
            new[]
            {
                """CREATE UNIQUE INDEX ux_reservation_room ON reservations ("RoomId");""",
                """CREATE UNIQUE INDEX ux_reservation_room_stays ON stays ("RoomId");""",
                """CREATE UNIQUE INDEX ux_reservation_room_holds ON holds ("RoomId");""",
            },
            Contexts.Diff<Models.ReservationsInThreeTables, IndexModels.OneReservationPerRoom>().Shape());

        CollectionAssert.AreEquivalent(
            new[]
            {
                """CREATE UNIQUE INDEX "IX_reservations_RoomId" ON reservations ("RoomId");""",
                """CREATE UNIQUE INDEX "IX_stays_RoomId" ON stays ("RoomId");""",
                """CREATE UNIQUE INDEX "IX_holds_RoomId" ON holds ("RoomId");""",
            },
            Contexts.Diff<Models.ReservationsInThreeTables, IndexModels.OneReservationPerRoomWithoutAName>().Shape());
    }

    // ── The other access methods ──

    private const string Hash = """CREATE INDEX ix_doc_title_hash ON documents USING hash ("Title") WITH (fillfactor = 80);""";

    private const string GinOnTheDocument = """CREATE INDEX ix_doc_payload ON documents USING gin ("Payload" jsonb_path_ops) WITH (fastupdate = off, gin_pending_list_limit = 128);""";

    private const string GinOnTheTags = """CREATE INDEX ix_doc_tags ON documents USING gin ("Tags");""";

    private const string Gist = """CREATE INDEX ix_doc_rank_period ON documents USING gist ("Rank", "Period") INCLUDE ("Title") WITH (fillfactor = 90, buffering = off);""";

    private const string SpGist = """CREATE INDEX ix_doc_title_sp ON documents USING spgist ("Title" text_ops) INCLUDE ("Rank") WITH (fillfactor = 70);""";

    private const string Brin = """CREATE INDEX ix_doc_rank_brin ON documents USING brin ("Rank") WITH (pages_per_range = 16, autosummarize = on) WHERE "Rank" > 0;""";

    /// <summary>A key's parts in PostgreSQL's order: the expression, its collation, its operator class, its direction.</summary>
    private const string BTree = """CREATE INDEX ix_doc_title ON documents ((lower("Title")) COLLATE "C" text_pattern_ops DESC) WITH (fillfactor = 70, deduplicate_items = off);""";

    /// <summary>
    /// One statement for each index, with the method named for every one but B-tree, and ahead of
    /// them the extension an integer needs under GiST, as for an exclusion constraint.
    /// </summary>
    [TestMethod]
    public void Each_method_is_one_statement_with_its_options()
    {
        var statements = Contexts.Diff<IndexModels.DocumentsBare, IndexModels.EveryMethod>().Shape();

        Assert.AreEqual("CREATE EXTENSION IF NOT EXISTS btree_gist;", statements[0]);
        CollectionAssert.AreEquivalent(new[] { Hash, GinOnTheDocument, GinOnTheTags, Gist, SpGist, Brin, BTree }, statements.Skip(1).ToList());
    }

    /// <summary>A class and a collation on a key of every method, and no extension for a GiST key that names its class.</summary>
    [TestMethod]
    public void A_key_of_any_method_takes_a_class_and_a_collation()
        => CollectionAssert.AreEquivalent(
            new[]
            {
                """CREATE INDEX ix_doc_title_hash ON documents USING hash ("Title" COLLATE "C" text_ops);""",
                """CREATE INDEX ix_doc_rank_brin ON documents USING brin ("Rank" int4_minmax_multi_ops, "Title" COLLATE "C");""",
                """CREATE INDEX ix_doc_period ON documents USING gist ("Period" range_ops);""",
                """CREATE INDEX ix_doc_tags ON documents USING gin ("Tags" array_ops);""",
            },
            Contexts.Diff<IndexModels.DocumentsBare, IndexModels.KeysWithClasses>().Shape());

    /// <summary>
    /// Issue 284: a collation and an operator class are names the database defines, written bare
    /// where they are lower case. A word PostgreSQL reserves is such a name and was written bare:
    /// <c>COLLATE default</c> is a syntax error, and a class named <c>desc</c> was no class to
    /// the server but the key's order. Delimited, each is the name it was declared as. The
    /// column states <c>C</c>, so <c>default</c> is not its own, which the key would not state
    /// apart from none (#285).
    /// </summary>
    [TestMethod]
    public void A_name_that_is_a_reserved_word_is_written_delimited()
    {
        var collated = Contexts.Diff<IndexModels.CollatedNote, IndexModels.CollatedByNoteInTheDefaultCollation>().Shape();
        Assert.AreEqual("""CREATE INDEX ix_n ON role_grants ("Note" COLLATE "default");""", string.Join("\n", collated));

        var classed = Contexts.Diff<Models.Bare, IndexModels.ByNoteUnderAClassNamedLikeAnOrder>().Shape();
        Assert.AreEqual("""CREATE INDEX ix_n ON role_grants ("Note" "desc");""", string.Join("\n", classed));
    }

    /// <summary>
    /// Issue 304: an object's own name is an identifier, which the provider's helper delimits.
    /// Npgsql's helper knows three words PostgreSQL reserves as none, <c>collation</c>,
    /// <c>system_user</c> and <c>tablesample</c>, and wrote them bare:
    /// <c>CREATE INDEX collation ON …</c> is a syntax error. Each is delimited wherever it is
    /// a name: in a create, a rename from it and to it, a drop, and as a column.
    /// </summary>
    [TestMethod]
    public void An_identifier_that_is_a_reserved_word_is_written_delimited()
    {
        static string Between<TFrom, TTo>() where TFrom : ITestModel where TTo : ITestModel
            => string.Join("\n", Contexts.Diff<TFrom, TTo>().Shape());

        Assert.AreEqual(
            """
            CREATE INDEX "collation" ON role_grants ("RoleId");
            CREATE INDEX ix_grantee ON role_grants ("GranteeId");
            ALTER TABLE role_grants ADD CONSTRAINT "system_user" EXCLUDE USING gist ("Period" WITH &&);
            """,
            Between<Models.Bare, IndexModels.NamedLikeReservedWords>());

        Assert.AreEqual(
            """
            ALTER TABLE role_grants DROP CONSTRAINT "system_user";
            DROP INDEX ix_grantee;
            DROP INDEX "collation";
            """,
            Between<IndexModels.NamedLikeReservedWords, Models.Bare>());

        // A rename from each word, and one to the third.
        Assert.AreEqual(
            """
            ALTER TABLE role_grants RENAME CONSTRAINT "system_user" TO ex_plain;
            ALTER INDEX "collation" RENAME TO ix_plain;
            ALTER INDEX ix_grantee RENAME TO "tablesample";
            """,
            Between<IndexModels.NamedLikeReservedWords, IndexModels.NamedLikeReservedWordsRenamed>());

        Assert.AreEqual(
            """CREATE INDEX ix_note ON role_grants ("collation");""",
            Between<IndexModels.WithAColumnNamedLikeAReservedWord, IndexModels.WithAnIndexOnAColumnNamedLikeAReservedWord>());
    }

    /// <summary>The statements the README shows for its sample, to the character.</summary>
    [TestMethod]
    public void The_READMEs_sample_scaffolds_what_the_README_shows()
        => CollectionAssert.AreEquivalent(
            new[]
            {
                "CREATE EXTENSION IF NOT EXISTS btree_gist;",
                """CREATE INDEX ix_doc_tags ON documents USING gin ("Tags");""",
                """CREATE INDEX ix_doc_rank_period ON documents USING gist ("Rank", "Period") INCLUDE ("Title");""",
                """CREATE INDEX ix_doc_title_hash ON documents USING hash ("Title") WITH (fillfactor = 80);""",
                """CREATE INDEX ix_doc_rank_brin ON documents USING brin ("Rank") WITH (pages_per_range = 16);""",
                """CREATE INDEX ix_doc_title ON documents ("Title" COLLATE "C" text_pattern_ops);""",
            },
            Contexts.Diff<IndexModels.DocumentsBare, IndexModels.AsInTheReadme>().Shape());

    [TestMethod]
    public void A_range_under_GiST_needs_no_extension()
        => CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_doc_period ON documents USING gist ("Period");""" },
            Contexts.Diff<IndexModels.DocumentsBare, IndexModels.GistOnTheRangeAlone>().Shape());

    /// <summary>
    /// A storage parameter, an operator class, a collation and the access method are each what the
    /// index is: another one under the same name is a drop and a create, as decided with issue 27.
    /// </summary>
    [TestMethod]
    public void Another_parameter_class_collation_or_method_is_a_rebuild()
    {
        var statements = Contexts.Diff<IndexModels.EveryMethod, IndexModels.EveryMethodChanged>().Shape();

        CollectionAssert.AreEquivalent(
            new[]
            {
                // The GiST index is created again, and what it needs is ensured again: it costs nothing where it is there.
                "CREATE EXTENSION IF NOT EXISTS btree_gist;",
                "DROP INDEX ix_doc_title_hash;", "DROP INDEX ix_doc_payload;", "DROP INDEX ix_doc_tags;", "DROP INDEX ix_doc_rank_period;",
                "DROP INDEX ix_doc_title_sp;", "DROP INDEX ix_doc_rank_brin;", "DROP INDEX ix_doc_title;",
                Hash.Replace("fillfactor = 80", "fillfactor = 60"),
                GinOnTheDocument.Replace("jsonb_path_ops", "jsonb_ops"),
                """CREATE INDEX ix_doc_tags ON documents ("Tags");""",
                Gist.Replace("buffering = off", "buffering = on"),
                SpGist.Replace(" text_ops", ""),
                Brin.Replace("autosummarize = on", "autosummarize = off"),
                BTree.Replace("\"C\"", "\"POSIX\""),
            },
            statements);
    }

    [TestMethod]
    public void Every_method_against_itself_is_no_operation()
        => Assert.AreEqual(0, Contexts.Diff<IndexModels.EveryMethod, IndexModels.EveryMethod>().Count);

    /// <summary>
    /// PostgreSQL refuses <c>jsonb_path_ops</c> on an array when the migration is applied. Both
    /// are PostgreSQL's own and known here, so it is refused where the migration is scaffolded,
    /// with the index, the class and the column's type named.
    /// </summary>
    [TestMethod]
    public void An_operator_class_the_columns_type_does_not_take_is_refused_at_the_diff()
    {
        using var context = Contexts.Of<IndexModels.ADocumentsClassOnAnArray>();

        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => context.Database.GenerateCreateScript());

        StringAssert.Contains(refusal.Message, "'ix_doc_tags'");
        StringAssert.Contains(refusal.Message, "'jsonb_path_ops'");
        StringAssert.Contains(refusal.Message, "'text[]'");
    }

    /// <summary>A class an extension brings is not on the list, and is written as it is given.</summary>
    [TestMethod]
    public void An_operator_class_this_package_does_not_know_is_the_servers_to_judge()
        => CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_doc_title_trgm ON documents USING gin ("Title" gin_trgm_ops);""" },
            Contexts.Diff<IndexModels.DocumentsBare, IndexModels.AClassOfAnExtension>().Shape());

    /// <summary>The table's own answers, for the store types as a model spells them.</summary>
    [TestMethod]
    [DataRow("gin", "jsonb_path_ops", "jsonb", false)]
    [DataRow("gin", "jsonb_path_ops", "JSONB", false)]
    [DataRow("gin", "jsonb_path_ops", "TEXT", true)]
    [DataRow("gin", "jsonb_path_ops", "text", true)]
    [DataRow("gin", "jsonb_path_ops", "integer[]", true)]
    [DataRow("gin", "array_ops", "integer[]", false)]
    [DataRow("gin", "array_ops", "character varying(40)[]", false)]
    [DataRow("gin", "array_ops", "jsonb", true)]
    [DataRow("btree", "text_pattern_ops", "character varying(40)", false)]
    [DataRow("btree", "text_pattern_ops", "numeric(18,2)", true)]
    [DataRow("btree", "text_pattern_ops", "timestamp(3) with time zone", true)]
    [DataRow("btree", "bpchar_pattern_ops", "character(3)", false)]
    [DataRow("btree", "bpchar_pattern_ops", "text", false)]
    [DataRow("btree", "bpchar_pattern_ops", "integer", true)]
    [DataRow("btree", "text_pattern_ops", "character(3)", true)]
    [DataRow("gist", "range_ops", "daterange", false)]
    [DataRow("gist", "range_ops", "datemultirange", true)]
    // Neither known: a class of an extension, a type of the model's own, a class of another method.
    [DataRow("gin", "gin_trgm_ops", "integer", false)]
    [DataRow("gin", "jsonb_path_ops", "document_domain", false)]
    [DataRow("gist", "range_ops", "floatrange", false)]
    [DataRow("btree", "jsonb_path_ops", "integer", false)]
    public void The_table_of_operator_classes_answers_only_what_it_knows(string method, string opClass, string storeType, bool refused)
        => Assert.AreEqual(refused, CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal.PgOperatorClasses.Refuses(method, opClass, schema: null, storeType));
}
