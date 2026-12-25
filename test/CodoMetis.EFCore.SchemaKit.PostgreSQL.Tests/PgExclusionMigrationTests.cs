using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What a migration holds for an exclusion constraint, without a server: the statements and their
/// place among EF Core's operations. Whether they do what they say is
/// <see cref="Integration.PgExclusionLiveTests" />'s, which applies each of these pairs.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgExclusionMigrationTests
{
    // Npgsql writes a name bare where PostgreSQL reads it the same either way, and SchemaKit delimits
    // through the provider: a lower-case name has no quotes, one with a capital has.
    private const string Add =
        """ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_active_period EXCLUDE USING gist ("GranteeId" WITH =, "RoleId" WITH =, "Period" WITH &&) WHERE ("RevokedOn" IS NULL) DEFERRABLE INITIALLY DEFERRED;""";

    /// <summary>"=" on an integer under GiST has an operator class through this extension only.</summary>
    private const string Extension = "CREATE EXTENSION IF NOT EXISTS btree_gist;";

    private const string Drop = """ALTER TABLE role_grants DROP CONSTRAINT ex_role_grant_active_period;""";

    /// <summary>5.x's statement, clause for clause, without the <c>DROP CONSTRAINT IF EXISTS</c> it put in front.</summary>
    [TestMethod]
    public void The_create_script_adds_the_constraint_after_its_table()
    {
        using var context = Contexts.Of<Models.Scheduling>();
        var script = context.Database.GenerateCreateScript();

        StringAssert.Contains(script, Add);
        Assert.IsTrue(script.IndexOf(Extension, StringComparison.Ordinal) is >= 0 and var extension && extension < script.IndexOf("CREATE TABLE", StringComparison.Ordinal), script);
        Assert.IsTrue(script.IndexOf("CREATE TABLE role_grants", StringComparison.Ordinal) < script.IndexOf(Add, StringComparison.Ordinal), script);
        Assert.IsFalse(script.Contains("IF EXISTS ex_", StringComparison.Ordinal), script);
    }

    [TestMethod]
    public void A_new_constraint_is_one_statement_after_the_extension_it_needs()
        => CollectionAssert.AreEqual(new[] { Extension, Add }, Contexts.Diff<Models.Bare, Models.Scheduling>().Shape());

    /// <summary>A drop names the constraint and says no <c>IF EXISTS</c>: one that is gone already is a database that differs from the snapshot.</summary>
    [TestMethod]
    public void A_constraint_no_longer_declared_is_dropped_by_name()
        => CollectionAssert.AreEqual(new[] { Drop }, Contexts.Diff<Models.Scheduling, Models.Bare>().Shape());

    [TestMethod]
    public void Another_name_is_a_rename_in_place()
        => CollectionAssert.AreEqual(
            new[] { """ALTER TABLE role_grants RENAME CONSTRAINT ex_role_grant_active_period TO ex_renamed;""" },
            Contexts.Diff<Models.Scheduling, Models.Renamed>().Shape());

    /// <summary>PostgreSQL alters the deferrability of a foreign key only, so here it takes a drop and an add.</summary>
    [TestMethod]
    public void Another_deferral_is_a_rebuild()
        => CollectionAssert.AreEqual(
            new[] { Extension, Drop, Add.Replace(" DEFERRABLE INITIALLY DEFERRED", "") },
            Contexts.Diff<Models.Scheduling, Models.Immediate>().Shape());

    /// <summary>
    /// PostgreSQL changes nothing about an exclusion constraint but its name. So whatever else
    /// differs under one name takes a drop and an add: the condition, an operator, the access method.
    /// </summary>
    [TestMethod]
    public void Another_condition_operator_or_access_method_is_a_rebuild()
    {
        CollectionAssert.AreEqual(
            new[] { Extension, Drop, Add.Replace("""WHERE ("RevokedOn" IS NULL)""", """WHERE (("RevokedOn" IS NULL) AND ("Note" IS NOT NULL))""") },
            Contexts.Diff<Models.Scheduling, Models.SchedulingWithAnotherCondition>().Shape());

        CollectionAssert.AreEqual(
            new[] { Extension, Drop, Add.Replace("""WITH &&""", """WITH -|-""") },
            Contexts.Diff<Models.Scheduling, Models.SchedulingAdjacent>().Shape());

        CollectionAssert.AreEqual(
            new[]
            {
                "ALTER TABLE role_grants DROP CONSTRAINT ex_range;",
                """ALTER TABLE role_grants ADD CONSTRAINT ex_range EXCLUDE USING spgist ("Period" WITH &&);""",
            },
            Contexts.Diff<Models.RangeOnly, Models.RangeOnlySpGist>().Shape());
    }

    /// <summary>
    /// Issue 291: PostgreSQL reads <c>!=</c> as <c>&lt;&gt;</c> and holds the operator under that
    /// name alone, so the statement names the operator as the catalog does, whichever of the two
    /// the declaration was written with.
    /// </summary>
    [TestMethod]
    public void An_operator_written_with_a_bang_is_written_as_the_catalog_names_it()
    {
        const string add = """ALTER TABLE role_grants ADD CONSTRAINT ex_ne EXCLUDE USING gist ("GranteeId" WITH <>);""";

        var written = Contexts.Diff<Models.Bare, Models.GranteesDifferWrittenWithABang>().Shape();
        CollectionAssert.AreEqual(new[] { Extension, add }, written, string.Join("\n", written));
        CollectionAssert.AreEqual(new[] { Extension, add }, Contexts.Diff<Models.Bare, Models.GranteesDiffer>().Shape());
    }

    /// <summary>
    /// The two spellings are one constraint, so a model that changes one for the other changes
    /// nothing: as two operators it was a drop and a create of a constraint that stays the same
    /// (#291). With a name and without one, where the two declarations have two keys, and in
    /// both directions, since EF Core asks for Down with the models the other way round.
    /// </summary>
    [TestMethod]
    public void A_model_that_changes_a_bang_for_the_operators_name_changes_nothing()
    {
        static string Between<TFrom, TTo>() where TFrom : ITestModel where TTo : ITestModel
            => string.Join("\n", Contexts.Diff<TFrom, TTo>().Shape());

        Assert.AreEqual("", Between<Models.GranteesDifferWrittenWithABang, Models.GranteesDiffer>());
        Assert.AreEqual("", Between<Models.GranteesDiffer, Models.GranteesDifferWrittenWithABang>());
        Assert.AreEqual("", Between<Models.GranteesDifferUnnamedWrittenWithABang, Models.GranteesDifferUnnamed>());
        Assert.AreEqual("", Between<Models.GranteesDifferUnnamed, Models.GranteesDifferUnnamedWrittenWithABang>());
    }

    /// <summary>
    /// The default name of 5.x: <c>EX</c>, the table, then a column's name and an expression's
    /// letters and digits. An expression is written in parentheses.
    /// </summary>
    [TestMethod]
    public void A_constraint_without_a_name_gets_the_default_one()
        => CollectionAssert.AreEqual(
            new[] { Extension, """ALTER TABLE role_grants ADD CONSTRAINT "EX_role_grants_GranteeId_lowerNote_Period" EXCLUDE USING gist ("GranteeId" WITH =, (lower("Note")) WITH =, "Period" WITH &&);""" },
            Contexts.Diff<Models.Bare, Models.Unnamed>().Shape());

    // ── A table two types share ──

    /// <summary>
    /// Declared on a stay, the constraint would refuse two overlapping holds as well: it is the
    /// table's, and nothing in it says "stay". So it is refused where the model is diffed, with the
    /// type to declare it on; declared there it says what it does.
    /// </summary>
    [TestMethod]
    public void A_constraint_on_a_derived_type_that_shares_its_table_is_refused()
    {
        using var onStay = Contexts.Of<Models.StaysMayNotOverlap>();
        var refusal = Assert.ThrowsExactly<SchemaValidationException>(() => onStay.Database.GenerateCreateScript());
        StringAssert.Contains(refusal.Message, "CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.Stay declares Pg.Exclusion gist 'ex_stay'");
        StringAssert.Contains(refusal.Message, "Declare it on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.Reservation,");

        using var onReservation = Contexts.Of<Models.ReservationsMayNotOverlap>();
        StringAssert.Contains(
            onReservation.Database.GenerateCreateScript(),
            """ALTER TABLE reservations ADD CONSTRAINT ex_stay EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&);""");

        // A snapshot that still has it on the stay is the same constraint: moving it costs nothing.
        Assert.AreEqual(0, Contexts.Diff<Models.StaysMayNotOverlap, Models.ReservationsMayNotOverlap>().Count);
    }

    // ── btree_gist ──

    private static List<string> Create<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Shape();
    }

    /// <summary>Once for a migration, however many constraints need it, and before anything else of the migration.</summary>
    [TestMethod]
    public void Two_constraints_that_need_the_extension_get_it_once_and_first()
    {
        var operations = Create<Models.TwoSchemas>();

        Assert.AreEqual(Extension, operations[0], string.Join("\n", operations));
        Assert.AreEqual(1, operations.Count(o => o.Contains("EXTENSION", StringComparison.Ordinal)));
        Assert.AreEqual(2, operations.Count(o => o.Contains("EXCLUDE", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The extension is decided for the model the migration leads to. The source here says
    /// nothing about extensions; the target suppresses the injection, or declares the extension
    /// itself.
    /// </summary>
    [TestMethod]
    public void Whether_the_extension_is_installed_is_the_target_models_to_say()
    {
        Assert.IsFalse(Contexts.Diff<Models.Bare, Models.SchedulingSuppressed>().Shape().Contains(Extension));
        Assert.IsFalse(Contexts.Diff<Models.Bare, Models.SchedulingWithTheExtensionDeclared>().Shape().Contains(Extension));
        // And the other way round: from a model that suppresses to one that does not.
        CollectionAssert.Contains(Contexts.Diff<Models.SchedulingSuppressed, Models.Immediate>().Shape(), Extension);
    }

    /// <summary>
    /// What needs it, by 5.x's rule: a column whose type GiST has no operator class for, and an
    /// expression compared by an operator B-tree has. A range needs nothing, and SP-GiST is not GiST.
    /// </summary>
    [TestMethod]
    public void The_extension_is_added_for_what_needs_it_and_for_nothing_else()
    {
        Assert.IsFalse(Create<Models.RangeOnly>().Any(o => o.Contains("EXTENSION", StringComparison.Ordinal)));
        Assert.IsFalse(Create<Models.RangeOnlySpGist>().Any(o => o.Contains("EXTENSION", StringComparison.Ordinal)));
        // A text column needs it under GiST (NoteAsText), and not here: btree_gist is GiST's.
        Assert.IsFalse(Create<Models.TextSpGist>().Any(o => o.Contains("EXTENSION", StringComparison.Ordinal)));
        Assert.AreEqual(Extension, Create<Models.ExpressionCompared>()[0]);
        // Every element counts, wherever it stands, and every operator B-tree has, not "=" alone.
        Assert.AreEqual(Extension, Create<Models.ScalarSecond>()[0]);
        Assert.AreEqual(Extension, Create<Models.ExpressionNotEqual>()[0]);
        Assert.IsFalse(Create<Models.ExpressionOverlapping>().Any(o => o.Contains("EXTENSION", StringComparison.Ordinal)));
        Assert.AreEqual(Extension, Create<Models.Scheduling>()[0]);
    }

    [TestMethod]
    [DataRow("integer", false), DataRow("text", false), DataRow("character varying(50)", false), DataRow("uuid", false)]
    [DataRow("daterange", true), DataRow("int4range", true), DataRow("tstzmultirange", true), DataRow("TSTZRANGE", true)]
    [DataRow("point", true), DataRow("tsvector", true), DataRow("geometry(Point, 4326)", true), DataRow("ltree", true)]
    // No array has a GiST operator class of its own, an array of ranges included.
    [DataRow("integer[]", false), DataRow("daterange[]", false)]
    public void A_store_type_has_a_gist_operator_class_of_its_own_or_not(string storeType, bool has)
        => Assert.AreEqual(has, Internal.PgExclusionContributor.HasGistOperatorClass(storeType));

    /// <summary>Declared with <c>HasPostgresExtension</c>, the extension is Npgsql's to create, and it is created once.</summary>
    [TestMethod]
    public void A_model_that_declares_the_extension_itself_gets_no_second_statement()
    {
        var operations = Create<Models.SchedulingWithTheExtensionDeclared>();

        Assert.IsFalse(operations.Contains(Extension), string.Join("\n", operations));
        CollectionAssert.Contains(operations, "AlterDatabaseOperation");
        CollectionAssert.Contains(operations, Add);
    }

    [TestMethod]
    public void A_model_that_suppresses_the_injection_gets_none()
        => CollectionAssert.AreEqual(new[] { "CreateTableOperation", Add }, Create<Models.SchedulingSuppressed>());

    /// <summary>
    /// The extension says how a constraint comes to be, not what it is: a constraint that is there
    /// is the same constraint whether or not this model would install the extension for it.
    /// </summary>
    [TestMethod]
    public void Whether_the_extension_is_installed_for_it_does_not_change_a_constraint()
    {
        Assert.AreEqual(0, Contexts.Diff<Models.Scheduling, Models.SchedulingSuppressed>().Count);
        CollectionAssert.AreEqual(new[] { "AlterDatabaseOperation" }, Contexts.Diff<Models.Scheduling, Models.SchedulingWithTheExtensionDeclared>().Shape());
    }

    /// <summary>
    /// A column's type moves between one that needs the extension and one that does not. The
    /// constraint is the same by name and definition and PostgreSQL keeps it through the change,
    /// so it is neither dropped nor added: were the need compared, it would be. But PostgreSQL
    /// rebuilds its index under the new type, so where the need begins the extension has to be
    /// there before the column is altered (#81).
    /// </summary>
    [TestMethod]
    public void A_type_change_leaves_the_constraint_alone_and_brings_the_extension_it_begins_to_need()
    {
        Assert.AreEqual(Extension, Create<Models.NoteAsText>()[0]);
        Assert.IsFalse(Create<Models.NoteAsLtree>().Contains(Extension));

        // Npgsql installs and removes ltree for the column by itself (AlterDatabaseOperation).
        var ending = Contexts.Diff<Models.NoteAsText, Models.NoteAsLtree>();
        CollectionAssert.Contains(ending.Shape(), "AlterColumnOperation");
        Assert.AreEqual(0, ending.Sql().Count, string.Join(" | ", ending.Shape()));

        var beginning = Contexts.Diff<Models.NoteAsLtree, Models.NoteAsText>();
        CollectionAssert.AreEqual(new[] { Extension }, beginning.Sql());
        Assert.AreEqual(Extension, beginning.Shape()[0], "Ahead of the column's alteration.");
    }

    /// <summary>
    /// The switch is 5.x's annotation, key and value: a model that carried it there, or a snapshot
    /// that still does, says the same here.
    /// </summary>
    [TestMethod]
    public void The_suppress_switch_is_the_annotation_5x_wrote()
    {
        using var context = Contexts.Of<Models.SchedulingSuppressed>();

        Assert.AreEqual(true, context.GetService<IDesignTimeModel>().Model.FindAnnotation("CustomTemporal:SuppressAutoExtension")?.Value);
    }

    // ── A model against its own snapshot ──

    /// <summary>
    /// The diff a consumer runs after every <c>migrations add</c>: the model against the snapshot
    /// EF Core scaffolded and compiled. Anything but nothing here is a migration nobody asked for,
    /// on every build.
    /// </summary>
    [TestMethod]
    public void A_model_and_its_compiled_snapshot_differ_in_nothing()
    {
        foreach (var context in new DbContext[] { Contexts.Of<Models.Scheduling>(), Contexts.Of<Models.Unnamed>(), Contexts.Of<Models.TwoSchemas>(), Contexts.Of<Models.SchedulingSuppressed>() })
        {
            using var _ = context;
            var differ = context.GetService<IMigrationsModelDiffer>();
            var (snapshot, code) = Snapshots.Of(context);
            var stored = context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();

            Assert.IsTrue(code.Contains("CodoMetis:Pg.Exclusion:", StringComparison.Ordinal), code);
            Assert.AreEqual(0, differ.GetDifferences(stored, context.Relational()).Count, code);
            Assert.AreEqual(0, differ.GetDifferences(context.Relational(), stored).Count, code);
            Assert.IsFalse(differ.HasDifferences(stored, context.Relational()));

            // And the snapshot answers what the model answers about a column's type: from nothing,
            // both lead to the same statements, the extension's among them or not.
            CollectionAssert.AreEqual(differ.GetDifferences(null, context.Relational()).Sql(), differ.GetDifferences(null, stored).Sql(), code);
        }
    }

    [TestMethod]
    public void A_declared_constraint_is_a_pending_change()
    {
        using var bare = Contexts.Of<Models.Bare>();
        using var scheduling = Contexts.Of<Models.Scheduling>();

        Assert.IsTrue(scheduling.GetService<IMigrationsModelDiffer>().HasDifferences(bare.Relational(), scheduling.Relational()));
    }

    // ── Under EF Core's own operations (the plan's section 3.7, as measured on PostgreSQL 16 and 18) ──

    /// <summary>A renamed table and renamed columns take the constraint along: nothing of SchemaKit's is in the migration.</summary>
    [TestMethod]
    public void Renames_of_the_table_and_of_columns_leave_a_named_constraint_alone()
    {
        var operations = Contexts.Diff<Models.Scheduling, Models.SchedulingRenamedAround>();

        Assert.AreEqual(0, operations.Sql().Count, string.Join("\n", operations.Shape()));
        CollectionAssert.IsSubsetOf(new[] { "RenameTableOperation", "RenameColumnOperation" }, operations.Shape());
    }

    /// <summary>
    /// What the condition reads is a dependency like what the elements read. Left out of the
    /// descriptor's list, this rename would not be seen and the constraint would be rebuilt for it.
    /// </summary>
    [TestMethod]
    public void A_renamed_column_of_the_condition_alone_leaves_the_constraint_alone()
        => CollectionAssert.AreEqual(new[] { "RenameColumnOperation" }, Contexts.Diff<Models.Scheduling, Models.SchedulingRevokedRenamed>().Shape());

    /// <summary>
    /// A table moved to another schema takes its constraints along, and a constraint's name has no
    /// schema in it: nothing of SchemaKit's is in the migration, named or not.
    /// </summary>
    [TestMethod]
    public void A_table_moved_to_another_schema_leaves_its_constraint_alone()
    {
        foreach (var operations in new[] { Contexts.Diff<Models.Scheduling, Models.SchedulingMoved>(), Contexts.Diff<Models.Unnamed, Models.UnnamedMoved>() })
        {
            CollectionAssert.Contains(operations.Shape(), "RenameTableOperation");
            Assert.AreEqual(0, operations.Sql().Count, string.Join(" | ", operations.Shape()));
        }
    }

    /// <summary>The default name is built from the columns, so a renamed column is a renamed constraint, in place and after EF Core's rename.</summary>
    [TestMethod]
    public void A_renamed_column_renames_a_constraint_that_is_named_after_it()
        => CollectionAssert.AreEqual(
            new[]
            {
                "RenameColumnOperation",
                """ALTER TABLE role_grants RENAME CONSTRAINT "EX_role_grants_GranteeId_lowerNote_Period" TO "EX_role_grants_grantee_lowerNote_Period";""",
            },
            Contexts.Diff<Models.Unnamed, Models.UnnamedRenamedAround>().Shape());

    [TestMethod]
    public void An_altered_column_leaves_the_constraint_alone()
        => CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Contexts.Diff<Models.Scheduling, Models.SchedulingWithLongGrantee>().Shape());

    /// <summary>
    /// PostgreSQL drops an exclusion constraint with a column that is one of its elements, without
    /// saying so. So there is no drop to write, and one written after the column would fail.
    /// </summary>
    [TestMethod]
    public void A_dropped_element_column_takes_the_constraint_with_it_and_the_new_one_is_added_after()
        => CollectionAssert.AreEqual(
            new[] { Extension, "DropColumnOperation", Add.Replace("\"RoleId\" WITH =, ", "") },
            Contexts.Diff<Models.Scheduling, Models.WithoutRole>().Shape());

    /// <summary>
    /// With the column in its condition only, PostgreSQL refuses to drop the column while the
    /// constraint is there (2BP01). So the constraint goes first.
    /// </summary>
    [TestMethod]
    public void A_dropped_condition_column_needs_the_constraint_out_of_the_way_first()
        => CollectionAssert.AreEqual(
            new[] { Extension, Drop, "DropColumnOperation", Add.Replace(" WHERE (\"RevokedOn\" IS NULL)", "") },
            Contexts.Diff<Models.Scheduling, Models.WithoutRevocation>().Shape());

    /// <summary>
    /// One migration drops an element's column, which takes the constraint with it (<c>Lost</c>),
    /// and the condition's, which PostgreSQL refuses to drop under the constraint (2BP01,
    /// <c>RebuildAround</c>). The answer that asks most decides: the constraint goes first,
    /// whichever column EF Core drops first.
    /// </summary>
    [TestMethod]
    public void The_answer_that_asks_most_decides_RebuildAround_over_Lost()
        => CollectionAssert.AreEqual(
            new[] { Extension, Drop, "DropColumnOperation", "DropColumnOperation", Add.Replace("\"RoleId\" WITH =, ", "").Replace(" WHERE (\"RevokedOn\" IS NULL)", "") },
            Contexts.Diff<Models.Scheduling, Models.WithoutRoleAndRevocation>().Shape());

    private const string DropOverNotes = "ALTER TABLE role_grants DROP CONSTRAINT ex_role_grant_note;";

    private const string NoteElement = """(lower("Note")) WITH =, """;

    private const string AddOverNotes =
        """ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_note EXCLUDE USING gist ("GranteeId" WITH =, (lower("Note")) WITH =, "Period" WITH &&);""";

    /// <summary>
    /// A column an element's expression reads is not an element: PostgreSQL does not take the
    /// constraint with it, it refuses to drop the column while the constraint is there (2BP01), as
    /// for a column of the condition. So the constraint goes first (#102).
    /// </summary>
    [TestMethod]
    public void A_dropped_column_that_an_elements_expression_reads_needs_the_constraint_out_of_the_way_first()
        => CollectionAssert.AreEqual(
            new[] { Extension, DropOverNotes, "DropColumnOperation", AddOverNotes.Replace(NoteElement, "") },
            Contexts.Diff<Models.WithAnExpressionOverTheNote, Models.WithoutTheNote>().Shape());

    /// <summary>The same when Npgsql writes an alteration as a drop and an add (#80): the declaration stays, and the constraint is rebuilt around the column.</summary>
    [TestMethod]
    public void A_column_of_an_expression_that_becomes_computed_needs_the_constraint_out_of_the_way()
        => CollectionAssert.AreEqual(
            new[] { Extension, DropOverNotes, "AlterColumnOperation", AddOverNotes },
            Contexts.Diff<Models.WithAnExpressionOverTheNote, Models.WithAnExpressionOverAComputedNote>().Shape());

    /// <summary>
    /// A column that is an element by itself takes the constraint with it whatever else reads it:
    /// another element's expression, the condition, or SQL that names no column through a
    /// placeholder and so may read any. That is the server's rule, held against it by
    /// <c>PgExclusionLiveTests</c>. So there is no drop to write, as for any element's column.
    /// </summary>
    [TestMethod]
    public void A_dropped_column_that_is_an_element_takes_the_constraint_with_it_whatever_else_reads_it()
    {
        var periodAlone = """ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_note EXCLUDE USING gist ("Period" WITH &&);""";

        CollectionAssert.AreEqual(new[] { "DropColumnOperation", periodAlone }, Contexts.Diff<Models.WithTheNoteBothWays, Models.WithoutTheNoteAtAll>().Shape());
        CollectionAssert.AreEqual(new[] { "DropColumnOperation", periodAlone }, Contexts.Diff<Models.WithTheGranteeInTheConditionToo, Models.WithoutTheGrantee>().Shape());
    }

    /// <summary>
    /// Beside an element written as SQL that names no column through a placeholder, a column that
    /// is an element still takes the constraint with it; the column that SQL does read, which
    /// nothing here can know, is held by the server, so every other column is rebuilt around.
    /// </summary>
    [TestMethod]
    public void Beside_SQL_that_names_no_column_an_elements_column_goes_and_any_other_is_rebuilt_around()
    {
        var periodAlone = """ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_note EXCLUDE USING gist ("Period" WITH &&);""";

        CollectionAssert.AreEqual(
            new[] { "DropColumnOperation", periodAlone },
            Contexts.Diff<Models.WithTheGranteeBesideSqlThatNamesNoColumn, Models.WithoutTheGrantee>().Shape());
        CollectionAssert.AreEqual(
            new[] { Extension, DropOverNotes, "DropColumnOperation", AddOverNotes.Replace(NoteElement, "") },
            Contexts.Diff<Models.WithTheGranteeBesideSqlThatNamesNoColumn, Models.WithoutTheNote>().Shape());
    }

    /// <summary>
    /// A renamed column too: PostgreSQL renames it inside the constraint, and SQL written by hand
    /// goes on saying the old name in the model. The constraint is rebuilt around the rename,
    /// whichever column it is (#209).
    /// </summary>
    [TestMethod]
    public void Beside_SQL_that_names_no_column_a_renamed_column_is_rebuilt_around()
    {
        // The SQL as the model writes it, the old name in it: nothing here reads it.
        const string add = """ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_note EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&, (lower("Note")) WITH =);""";

        CollectionAssert.AreEqual(
            new[] { Extension, DropOverNotes, "RenameColumnOperation", add },
            Contexts.Diff<Models.WithTheGranteeBesideSqlThatNamesNoColumn, Models.WithTheRoleRenamedBesideSqlThatNamesNoColumn>().Shape());
        CollectionAssert.AreEqual(
            new[] { Extension, DropOverNotes, "RenameColumnOperation", add },
            Contexts.Diff<Models.WithTheGranteeBesideSqlThatNamesNoColumn, Models.WithTheNoteRenamedBesideSqlThatNamesNoColumn>().Shape());
    }

    /// <summary>
    /// A rename of a column an expression reads leaves the constraint alone, as it leaves one on
    /// the column itself. Another type does not: the definition PostgreSQL would build it again
    /// by keeps the old one, so the constraint is out of the way (#515).
    /// </summary>
    [TestMethod]
    public void A_renamed_column_of_an_expression_leaves_the_constraint_alone_and_an_altered_one_does_not()
    {
        CollectionAssert.AreEqual(new[] { "RenameColumnOperation" }, Contexts.Diff<Models.WithAnExpressionOverTheNote, Models.WithAnExpressionOverARenamedNote>().Shape());
        CollectionAssert.AreEqual(
            new[] { Extension, DropOverNotes, "AlterColumnOperation", AddOverNotes },
            Contexts.Diff<Models.WithAnExpressionOverTheNote, Models.WithAnExpressionOverAShortNote>().Shape());
        CollectionAssert.AreEqual(
            new[] { Extension, DropOverNotes, "AlterColumnOperation", AddOverNotes },
            Contexts.Diff<Models.WithAnExpressionOverAShortNote, Models.WithAnExpressionOverTheNote>().Shape(),
            "and back");
    }

    /// <summary>The same for the column the condition reads, where its default and whether it can be null leave the constraint alone (#515).</summary>
    [TestMethod]
    public void What_was_altered_of_the_conditions_column_decides_whether_the_constraint_is_rebuilt()
    {
        const string add = """ALTER TABLE memberships ADD CONSTRAINT ob_membership EXCLUDE USING gist ("Handle" WITH =, "Period" WITH &&) WHERE ("Status" = 'Active');""";
        string[] rebuilt = [Extension, "ALTER TABLE memberships DROP CONSTRAINT ob_membership;", "AlterColumnOperation", add];
        string[] stays = ["AlterColumnOperation"];

        void Both<TColumns>(string[] expected, string what) where TColumns : IMembershipColumns
        {
            CollectionAssert.AreEqual(
                expected,
                Contexts.Diff<
                    AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain>,
                    AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriod, TColumns>>().Shape(),
                what);
            CollectionAssert.AreEqual(
                expected,
                Contexts.Diff<
                    AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriod, TColumns>,
                    AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain>>().Shape(),
                what + ", back");
        }

        Both<AlteredColumnModels.StatusWithoutCase>(rebuilt, "the type");
        Both<AlteredColumnModels.StatusWithAComment>(rebuilt, "something the change has no word for");
        Both<AlteredColumnModels.StatusWithADefault>(stays, "the default");
        Both<AlteredColumnModels.OptionalStatus>(stays, "whether it can be null");

        // SQL written by hand that names no column may read it too (#532).
        CollectionAssert.AreEqual(
            rebuilt,
            Contexts.Diff<
                AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriodInSqlThatNamesNoColumn, AlteredColumnModels.Plain>,
                AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriodInSqlThatNamesNoColumn, AlteredColumnModels.StatusWithoutCase>>().Shape());
    }

    /// <summary>
    /// A column's computation changes, and Npgsql writes that as a drop and an add. For a column
    /// that is an element PostgreSQL takes the constraint with it, so it is added again after: left
    /// as an alteration, the migration applied and the constraint was gone for good (#80).
    /// </summary>
    [TestMethod]
    public void An_element_column_that_becomes_computed_is_a_dropped_column_and_the_constraint_is_added_again()
        => CollectionAssert.AreEqual(
            new[] { Extension, "AlterColumnOperation", Add },
            Contexts.Diff<Models.Scheduling, Models.SchedulingWithAComputedGrantee>().Shape());

    /// <summary>
    /// The same beside a rename of the table (#172). EF Core alters the column behind the rename
    /// and names its table as the target has it, and the change is told in the source's names
    /// (#552): not found, the constraint was dropped first, which the server would have done with
    /// the column anyway.
    /// </summary>
    [TestMethod]
    public void An_element_column_that_becomes_computed_beside_a_rename_of_its_table_is_found_by_its_name()
    {
        var shape = Contexts.Diff<Models.Scheduling, Models.SchedulingRenamedWithAComputedGrantee>().Shape();

        CollectionAssert.Contains(shape, "RenameTableOperation");
        Assert.IsFalse(shape.Any(statement => statement.Contains("DROP CONSTRAINT", StringComparison.Ordinal)), string.Join("\n", shape));
        Assert.AreEqual(Add.Replace("role_grants", "grants_renamed"), shape[^1]);
    }

    /// <summary>The same for the column the condition reads: there PostgreSQL refuses the drop while the constraint exists.</summary>
    [TestMethod]
    public void A_condition_column_that_becomes_computed_needs_the_constraint_out_of_the_way()
        => CollectionAssert.AreEqual(
            new[] { Extension, Drop, "AlterColumnOperation", Add },
            Contexts.Diff<Models.Scheduling, Models.SchedulingWithAComputedRevocation>().Shape());

    /// <summary>
    /// Declared on the root of a TPC hierarchy, the constraint reached the root's table alone and
    /// overlapping stays and holds were accepted (#101). It is a constraint in every table of the
    /// hierarchy (#118): the root's keeps the name, and a derived table's has its table's name
    /// behind it, since the index behind a constraint is a relation of the schema. Without a name
    /// each gets the default for its table. On a type without derived types it is in that type's
    /// table alone.
    /// </summary>
    [TestMethod]
    public void A_constraint_on_a_type_of_TPC_is_in_every_table_of_the_hierarchy_below_it()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                Extension,
                """ALTER TABLE reservations ADD CONSTRAINT ex_reservation EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&);""",
                """ALTER TABLE holds ADD CONSTRAINT ex_reservation_holds EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&);""",
                """ALTER TABLE stays ADD CONSTRAINT ex_reservation_stays EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&);""",
            },
            Contexts.Diff<Models.ReservationsInThreeTables, Models.ReservationsInThreeTablesDeclaredOnTheRoot>().Shape());

        CollectionAssert.AreEqual(
            new[]
            {
                Extension,
                """ALTER TABLE reservations ADD CONSTRAINT "EX_reservations_RoomId_Period" EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&);""",
                """ALTER TABLE holds ADD CONSTRAINT "EX_holds_RoomId_Period" EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&);""",
                """ALTER TABLE stays ADD CONSTRAINT "EX_stays_RoomId_Period" EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&);""",
            },
            Contexts.Diff<Models.ReservationsInThreeTables, Models.ReservationsInThreeTablesDeclaredOnTheRootWithoutAName>().Shape());

        // Against itself the model is no migration, and taking the declaration away drops every
        // copy, the last created first.
        Assert.AreEqual(0, Contexts.Diff<Models.ReservationsInThreeTablesDeclaredOnTheRoot, Models.ReservationsInThreeTablesDeclaredOnTheRoot>().Count);
        CollectionAssert.AreEqual(
            new[]
            {
                "ALTER TABLE stays DROP CONSTRAINT ex_reservation_stays;",
                "ALTER TABLE holds DROP CONSTRAINT ex_reservation_holds;",
                "ALTER TABLE reservations DROP CONSTRAINT ex_reservation;",
            },
            Contexts.Diff<Models.ReservationsInThreeTablesDeclaredOnTheRoot, Models.ReservationsInThreeTables>().Shape());

        CollectionAssert.AreEqual(
            new[] { Extension, """ALTER TABLE stays ADD CONSTRAINT ex_stay EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&);""" },
            Contexts.Diff<Models.ReservationsInThreeTables, Models.StaysInTheirOwnTableMayNotOverlap>().Shape());
    }

    /// <summary>
    /// An entity split over two tables (#191): the constraint is in the table that has the column
    /// it reads. One over a column of each table is refused, and so is one of SQL written by hand
    /// over the key alone: both tables have the key, and nothing says which the SQL means.
    /// </summary>
    [TestMethod]
    public void A_constraint_on_a_split_entity_is_in_the_table_that_has_its_columns()
    {
        CollectionAssert.AreEqual(
            new[] { """ALTER TABLE berth_periods ADD CONSTRAINT ex_berth EXCLUDE USING gist ("Period" WITH &&);""" },
            Contexts.Diff<Models.BerthsInTwoTables, Models.BerthPeriodsMayNotOverlap>().Shape());

        var across = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<Models.BerthsInTwoTables, Models.BerthsOfAPierMayNotOverlap>());
        StringAssert.Contains(across.Message, "CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.Berth is split over the tables berths, berth_periods. No one of them has a column for everything");

        var byHand = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<Models.BerthsInTwoTables, Models.BerthsByHandWrittenSql>());
        StringAssert.Contains(byHand.Message, "with SQL written by hand, and CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.Berth is split over the tables berths, berth_periods");
        Assert.AreEqual("berths; berth_periods", ((SchemaDiagnostic.NoSingleTable)byHand.Diagnostics.Single()).Details["tables"]);
    }

    /// <summary>
    /// The package's table itself (#117), row by row for a dropped column: read by itself the
    /// column takes the constraint with it, whatever else reads it; read in an expression or in
    /// the condition alone it has to have the constraint out of its way; and a column no
    /// dependency names, beside SQL written by hand, is answered as the cell nobody measured.
    /// </summary>
    [TestMethod]
    public void The_packages_table_answers_a_dropped_column_by_the_way_it_is_read()
    {
        using var context = Contexts.Of<Models.Scheduling>();
        var dialect = context.GetService<ISchemaDialect>();
        var table = new TableRef(null, dialect.Identifier("role_grants"));
        var column = dialect.Identifier("Period");
        BaseChange dropped = new BaseChange.ColumnDropped(table, column);

        Impact Of(params Dependency[] reads) => PgImpact.Of(PgObjectKind.ExclusionConstraint, reads, dropped);
        Dependency As(ColumnRole role) => new Dependency.Column(table, column, role);

        Assert.AreEqual(new Impact.Lost(), Of(As(ColumnRole.Key)));
        Assert.AreEqual(new Impact.Lost(), Of(As(ColumnRole.Condition), As(ColumnRole.Expression), As(ColumnRole.Key)));
        Assert.AreEqual(new Impact.RebuildAround(), Of(As(ColumnRole.Expression)));
        Assert.AreEqual(new Impact.RebuildAround(), Of(As(ColumnRole.Condition)));
        Assert.AreEqual(new Impact.RebuildAround(), Of(new Dependency.WholeTable(table)));
        Assert.AreEqual(new Impact.RebuildAround(), Of(new Dependency.Column(table, dialect.Identifier("RoleId"), ColumnRole.Key)));

        // A role no row has for this kind: an exclusion constraint carries no included column.
        Assert.AreEqual(new Impact.RebuildAround(), Of(As(ColumnRole.Included)));

        Assert.AreEqual(new Impact.Unaffected(), PgImpact.Of(PgObjectKind.ExclusionConstraint, [As(ColumnRole.Key)], new BaseChange.ColumnAltered(table, column, ColumnAlteration.Type)));
        Assert.AreEqual(new Impact.Follows(), PgImpact.Of(PgObjectKind.ExclusionConstraint, [As(ColumnRole.Condition)], new BaseChange.ColumnRenamed(table, column, dialect.Identifier("During"))));
    }

    /// <summary>A constraint is named within its table, so it is the table that is qualified.</summary>
    [TestMethod]
    public void A_drop_names_the_table_with_its_schema()
        => CollectionAssert.AreEqual(
            new[] { """ALTER TABLE grants.role_grants DROP CONSTRAINT ex_no_overlap;""" },
            Contexts.Diff<Models.TwoSchemas, Models.TwoSchemasOneConstraint>().Shape());

    // ── A name a rename frees or takes in the same migration (#99) ──

    private const string AddRenamed =
        """ALTER TABLE role_grants ADD CONSTRAINT ex_renamed EXCLUDE USING gist ("GranteeId" WITH =, "RoleId" WITH =, "Period" WITH &&) WHERE ("RevokedOn" IS NULL) DEFERRABLE INITIALLY DEFERRED;""";

    /// <summary>
    /// EF Core creates an index under the name the constraint gives up. A rename runs after
    /// EF Core's operations, where the name is still the constraint's; a drop runs before them and
    /// an add after. The add brings its extension like any other.
    /// </summary>
    [TestMethod]
    public void A_rename_whose_old_name_an_index_takes_is_a_rebuild()
        => CollectionAssert.AreEqual(
            new[] { Extension, Drop, "CreateIndexOperation", AddRenamed },
            Contexts.Diff<Models.Scheduling, Models.RenamedAndItsOldNameReused>().Shape());

    /// <summary>The same with a default name that a column rename changes.</summary>
    [TestMethod]
    public void A_default_name_a_column_rename_gives_up_to_an_index_is_a_rebuild()
        => CollectionAssert.AreEqual(
            new[]
            {
                Extension,
                """ALTER TABLE role_grants DROP CONSTRAINT "EX_role_grants_GranteeId_lowerNote_Period";""",
                "RenameColumnOperation",
                "CreateIndexOperation",
                """ALTER TABLE role_grants ADD CONSTRAINT "EX_role_grants_grantee_lowerNote_Period" EXCLUDE USING gist (grantee WITH =, (lower("Note")) WITH =, "Period" WITH &&);""",
            },
            Contexts.Diff<Models.Unnamed, Models.UnnamedRenamedAroundAndItsOldNameReused>().Shape());

    /// <summary>
    /// The other way round: the constraint takes the name of an index EF Core drops or renames.
    /// EF Core's operation runs first, so the name is free and the rename stays one statement.
    /// </summary>
    [TestMethod]
    public void A_rename_into_a_name_an_index_gives_up_stays_a_rename()
    {
        CollectionAssert.AreEqual(
            new[] { "DropIndexOperation", $"ALTER TABLE role_grants RENAME CONSTRAINT ex_renamed TO {Models.Name};" },
            Contexts.Diff<Models.RenamedAndItsOldNameReused, Models.Scheduling>().Shape());
        CollectionAssert.AreEqual(
            new[] { "DropIndexOperation", "RenameColumnOperation", """ALTER TABLE role_grants RENAME CONSTRAINT "EX_role_grants_grantee_lowerNote_Period" TO "EX_role_grants_GranteeId_lowerNote_Period";""" },
            Contexts.Diff<Models.UnnamedRenamedAroundAndItsOldNameReused, Models.Unnamed>().Shape());
        CollectionAssert.AreEqual(
            new[] { "RenameIndexOperation", $"ALTER TABLE role_grants RENAME CONSTRAINT {Models.Name} TO ex_renamed;" },
            Contexts.Diff<Models.SchedulingBesideAnIndexNamedLikeItsNextName, Models.RenamedIntoTheNameAnIndexGaveUp>().Shape());
    }

    /// <summary>EF Core renames an index into the name the constraint gives up: as a create would, it needs the name free.</summary>
    [TestMethod]
    public void A_rename_whose_old_name_an_index_is_renamed_into_is_a_rebuild()
        => CollectionAssert.AreEqual(
            new[] { Extension, "ALTER TABLE role_grants DROP CONSTRAINT ex_renamed;", "RenameIndexOperation", Add },
            Contexts.Diff<Models.RenamedIntoTheNameAnIndexGaveUp, Models.SchedulingBesideAnIndexNamedLikeItsNextName>().Shape());

    /// <summary>Compared as EF Core's table rename leaves them, the index on the renamed table and the constraint's old name collide.</summary>
    [TestMethod]
    public void A_table_rename_does_not_hide_a_collision()
        => CollectionAssert.AreEqual(
            new[]
            {
                Extension, Drop, "DropPrimaryKeyOperation", "RenameTableOperation", "AddPrimaryKeyOperation", "CreateIndexOperation",
                AddRenamed.Replace("ALTER TABLE role_grants", "ALTER TABLE grants"),
            },
            Contexts.Diff<Models.Scheduling, Models.RenamedOnARenamedTableAndItsOldNameReused>().Shape());

    /// <summary>
    /// The table moves to another schema and its constraint's index with it, before EF Core creates
    /// an index under the old name: where the table was, the name is free; where it goes, it is not.
    /// </summary>
    [TestMethod]
    public void A_move_to_another_schema_is_compared_where_the_table_is_by_then()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                "EnsureSchemaOperation", "RenameTableOperation", "CreateTableOperation", "CreateIndexOperation",
                $"ALTER TABLE ops.role_grants RENAME CONSTRAINT {Models.Name} TO ex_renamed;",
            },
            Contexts.Diff<Models.Scheduling, Models.RenamedOnAMovedTableAndItsOldNameReusedWhereItWas>().Shape());
        CollectionAssert.AreEqual(
            new[]
            {
                Extension, Drop, "EnsureSchemaOperation", "RenameTableOperation", "CreateTableOperation", "CreateIndexOperation",
                AddRenamed.Replace("ALTER TABLE role_grants", "ALTER TABLE ops.role_grants"),
            },
            Contexts.Diff<Models.Scheduling, Models.RenamedOnAMovedTableAndItsOldNameReusedWhereItGoes>().Shape());
    }

    /// <summary>
    /// Two constraints on two tables of a schema swap names. Renamed in turn, the first would take
    /// a name the second still holds; so the second is rebuilt around the first's rename.
    /// </summary>
    [TestMethod]
    public void Constraints_on_two_tables_that_swap_names_are_renamed_once_and_rebuilt_once()
        => CollectionAssert.AreEqual(
            new[]
            {
                "ALTER TABLE bookings DROP CONSTRAINT ex_b;",
                "ALTER TABLE role_grants RENAME CONSTRAINT ex_a TO ex_b;",
                """ALTER TABLE bookings ADD CONSTRAINT ex_a EXCLUDE USING gist ("Period" WITH &&);""",
            },
            Contexts.Diff<Models.TwoTables<Models.AB>, Models.TwoTables<Models.BA>>().Shape());

    /// <summary>A rename chain whose renames run in an order that frees each name first stays renames; the other order rebuilds the one that would wait.</summary>
    [TestMethod]
    public void A_rename_chain_over_two_tables_is_renamed_where_the_order_allows()
    {
        CollectionAssert.AreEqual(
            new[] { "ALTER TABLE bookings RENAME CONSTRAINT ex_b TO ex_c;", "ALTER TABLE role_grants RENAME CONSTRAINT ex_a TO ex_b;" },
            Contexts.Diff<Models.TwoTables<Models.AB>, Models.TwoTables<Models.BC>>().Shape());
        CollectionAssert.AreEqual(
            new[]
            {
                "ALTER TABLE bookings DROP CONSTRAINT ex_c;",
                "ALTER TABLE role_grants RENAME CONSTRAINT ex_b TO ex_a;",
                """ALTER TABLE bookings ADD CONSTRAINT ex_b EXCLUDE USING gist ("Period" WITH &&);""",
            },
            Contexts.Diff<Models.TwoTables<Models.BC>, Models.TwoTables<Models.AB>>().Shape());
    }

    /// <summary>On one table a name is matched before a rename is: a swap and a chain are rebuilds already, as before #99.</summary>
    [TestMethod]
    public void Constraints_on_one_table_that_swap_names_or_pass_one_on_are_rebuilt_as_before()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                Extension,
                "ALTER TABLE role_grants DROP CONSTRAINT ex_a;",
                "ALTER TABLE role_grants DROP CONSTRAINT ex_b;",
                """ALTER TABLE role_grants ADD CONSTRAINT ex_b EXCLUDE USING gist ("Period" WITH &&);""",
                """ALTER TABLE role_grants ADD CONSTRAINT ex_a EXCLUDE USING gist ("RoleId" WITH =, "Period" WITH &&);""",
            },
            Contexts.Diff<Models.OneTable<Models.AB>, Models.OneTable<Models.BA>>().Shape());
        CollectionAssert.AreEqual(
            new[]
            {
                Extension,
                "ALTER TABLE role_grants DROP CONSTRAINT ex_a;",
                "ALTER TABLE role_grants DROP CONSTRAINT ex_b;",
                """ALTER TABLE role_grants ADD CONSTRAINT ex_b EXCLUDE USING gist ("Period" WITH &&);""",
                """ALTER TABLE role_grants ADD CONSTRAINT ex_c EXCLUDE USING gist ("RoleId" WITH =, "Period" WITH &&);""",
            },
            Contexts.Diff<Models.OneTable<Models.AB>, Models.OneTable<Models.BC>>().Shape());
    }
}
