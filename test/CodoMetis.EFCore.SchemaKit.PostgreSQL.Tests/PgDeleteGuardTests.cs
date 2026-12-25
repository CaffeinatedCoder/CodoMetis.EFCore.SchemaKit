using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The declared delete guard (#47): what is stored of it, the statements a migration holds for it,
/// what EF Core's operations do to it, and what is refused. Whether the server enforces it is
/// <see cref="Integration.PgDeleteGuardLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgDeleteGuardTests
{
    private const string CreateFunction = RowConstraintModels.CreateInPublic;

    private static readonly PgSchema<Dossier> Pg = PgSchema.For<Dossier>();

    private static string Final(string column = "\"Status\"", string table = "dossiers")
        => $"CREATE TRIGGER rc_final BEFORE DELETE ON {table} FOR EACH ROW WHEN (OLD.{column} = 'Final') EXECUTE FUNCTION public.codometis_row_constraint();";

    private const string DropFinal = "DROP TRIGGER rc_final ON dossiers;";

    /// <summary>
    /// The condition is written anew of the old row's columns, and keeps what the resolver knew of
    /// it: the comment SQL by hand ends with, which would take in the rest of the statement, and what
    /// is said against a column it names (#545, #546).
    /// </summary>
    [TestMethod]
    public void A_condition_written_anew_keeps_its_comment_and_the_finding_of_a_column_it_names()
    {
        static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());
        static void Bare(ModelBuilder m)
        {
            m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            m.Entity<Dossier>().ToTable("dossiers").Property(x => x.Pages).HasColumnName(new string('p', 64));
        }

        static void Guarded(ModelBuilder m)
        {
            Bare(m);
            m.Entity<Dossier>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: x => Sql.Raw<bool>("{Pages} > 1 -- c"))]);
        }

        using var own = Leaving.Context(Npgsql, Guarded);
        var finding = Assert.ThrowsExactly<SchemaValidationException>(() => own.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(own))).Diagnostics.Single();
        Assert.AreEqual("SK1010", finding.Id);

        using var left = Leaving.Context(Npgsql, Bare);
        var back = Leaving.Ask(left, Leaving.Written(Npgsql, Guarded)).Single(answer => answer.Way == "Down");
        Assert.IsNull(back.Refusal);
        CollectionAssert.AreEqual(
            new[] { $"CREATE TRIGGER rc BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD.{new string('p', 64)} > 1 -- c \n) EXECUTE FUNCTION public.codometis_row_constraint();" },
            back.Shape.ToArray());
    }

    /// <summary>
    /// A column named in SQL by hand is a part of that SQL, also where it is the first thing in it:
    /// written as the package's own text, the terminator behind it is no end of anything and stays,
    /// and <c>WHEN (OLD."Locked";)</c> is a syntax error (#663).
    /// </summary>
    [TestMethod]
    [DataRow("{Locked};", "OLD.\"Locked\"")]
    [DataRow("{Locked} ; ", "OLD.\"Locked\" ")]
    [DataRow("{Locked} ; -- done", "OLD.\"Locked\"  -- done \n")]
    public void A_terminator_behind_a_column_named_in_SQL_by_hand_is_taken_off(string condition, string written)
    {
        static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

        using var context = Leaving.Context(Npgsql, m =>
        {
            m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            m.Entity<Dossier>().ToTable("dossiers").DeclarePostgres(pg => [pg.DeleteGuard("rc", when: x => Sql.Raw<bool>(condition))]);
        });

        StringAssert.Contains(
            context.Database.GenerateCreateScript(),
            $"CREATE TRIGGER rc BEFORE DELETE ON dossiers FOR EACH ROW WHEN ({written}) EXECUTE FUNCTION public.codometis_row_constraint();");
    }

    // ---- the declaration and its stored form ---------------------------------------------------

    [TestMethod]
    public void The_factory_makes_the_record_from_its_name_its_condition_and_the_functions_schema()
    {
        var guard = Pg.DeleteGuard("rc", when: x => x.Locked, functionSchema: "audit").Declaration;

        Assert.AreEqual("rc", guard.Name);
        Assert.AreEqual("x => x.Locked", guard.When!.Template.ToString());
        Assert.AreEqual("audit", guard.FunctionSchema);
        Assert.AreEqual("delete", guard.Kind);
        Assert.AreEqual("Pg.RowConstraint", guard.Owner);
        Assert.AreEqual(1, guard.Epoch);

        Assert.AreEqual(new PgRowConstraint.DeleteGuard("rc"), Pg.DeleteGuard("rc").Declaration);
        Assert.AreEqual(new PgRowConstraint.DeleteGuard("rc") { FunctionSchema = "audit" }, Pg.DeleteGuard("rc", functionSchema: "audit").Declaration);
    }

    /// <summary>There is no default name, and none can be left out by a constructor, a <c>with</c> or an empty string.</summary>
    [TestMethod]
    public void A_guard_without_a_name_is_refused_where_it_is_written()
    {
        foreach (var name in new[] { null, "", "  " })
        {
            StringAssert.Contains(Assert.ThrowsExactly<ArgumentException>(() => Pg.DeleteGuard(name!)).Message, "A row guard needs its name");
            Assert.ThrowsExactly<ArgumentException>(() => new PgRowConstraint.DeleteGuard(name!));
            Assert.ThrowsExactly<ArgumentException>(() => new PgRowConstraint.DeleteGuard("rc") with { Name = name! });
        }

        StringAssert.Contains(Assert.ThrowsExactly<ArgumentException>(() => Pg.DeleteGuard("rc", functionSchema: "")).Message, "The schema of codometis_row_constraint is a name");
    }

    private static IModel Model<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.GetService<IDesignTimeModel>().Model;
    }

    private static IAnnotation Stored<TModel>() where TModel : ITestModel
        => Model<TModel>().FindEntityType(typeof(Dossier))!.GetAnnotations().Single(a => a.Name.StartsWith("CodoMetis:Pg.RowConstraint:", StringComparison.Ordinal));

    /// <summary>The key and the value are in consumers' snapshots from <c>preview.7</c>: a file format.</summary>
    [TestMethod]
    public void A_guard_is_stored_as_this()
    {
        var conditional = Stored<DeleteGuardModels.OnClosedDossiers>();
        Assert.AreEqual("CodoMetis:Pg.RowConstraint:01ff5da6d3873cc1", conditional.Name);
        Assert.AreEqual("""{"$kind":"delete","v":3,"r":1,"name":"rc_dossiers_closed","when":[{"col":"ClosedOn"}," IS NOT NULL"]}""", conditional.Value);

        var always = Stored<DeleteGuardModels.Always>();
        Assert.AreEqual("CodoMetis:Pg.RowConstraint:60db8906c93a996f", always.Name);
        Assert.AreEqual("""{"$kind":"delete","v":3,"r":1,"name":"rc_dossiers"}""", always.Value);

        // One name, so one key, whatever else the declaration says: the guard on the model is
        // found by its name.
        var elsewhere = Stored<DeleteGuardModels.FunctionElsewhere>();
        Assert.AreEqual(conditional.Name, elsewhere.Name);
        Assert.AreEqual("""{"$kind":"delete","v":3,"r":1,"name":"rc_dossiers_closed","when":[{"col":"ClosedOn"}," IS NOT NULL"],"functionSchema":"audit"}""", elsewhere.Value);
    }

    [TestMethod]
    public void The_stored_guard_is_read_back_as_the_one_declared()
    {
        var guard = Model<DeleteGuardModels.FunctionElsewhere>().FindEntityType(typeof(Dossier))!.FindDeclaration<PgRowConstraint>("rc_dossiers_closed");

        Assert.AreEqual(
            new PgRowConstraint.DeleteGuard("rc_dossiers_closed") { When = new Predicate(SqlTemplate.FromPlaceholders("{ClosedOn} IS NOT NULL")), FunctionSchema = "audit" },
            guard);
    }

    /// <summary>
    /// A kind a later version adds, a guard without its name and a property nothing reads: each is
    /// a guard this version cannot write, and read as another it would hold for other rows.
    /// </summary>
    [TestMethod]
    [DataRow("""{"$kind":"truncate","v":3,"r":1,"name":"rc"}""", "Pg.RowConstraint has no kind 'truncate'")]
    [DataRow("""{"$kind":"delete","v":3,"r":1}""", "has to hold its name")]
    [DataRow("""{"$kind":"delete","v":3,"r":1,"name":"rc","message":"Kept."}""", "message")]
    [DataRow("""{"$kind":"delete","v":3,"r":1,"name":"rc","functionSchema":""}""", "an empty one is neither")]
    public void A_stored_value_this_version_does_not_know_is_refused(string value, string expected)
    {
        var entityType = new ModelBuilder().Entity<Dossier>().Metadata;
        entityType.SetAnnotation("CodoMetis:Pg.RowConstraint:0000000000000000", value);

        var refusal = Assert.Throws<Exception>(() => entityType.GetDeclarations<PgRowConstraint>());
        StringAssert.Contains(refusal.ToString(), expected);
    }

    // ---- the statements ------------------------------------------------------------------------

    [TestMethod]
    public void A_guard_is_created_by_this_statement_and_dropped_by_this_one()
    {
        CollectionAssert.AreEqual(new[] { DeleteGuardModels.OnClosed }, Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OnClosedDossiers>().Shape());
        CollectionAssert.AreEqual(new[] { DeleteGuardModels.DropOnClosed }, Contexts.Diff<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.Bare>().Shape());

        CollectionAssert.AreEqual(
            new[] { "CREATE TRIGGER rc_dossiers BEFORE DELETE ON dossiers FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint();" },
            Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.Always>().Shape());
    }

    /// <summary>The function first and the guard after it, and the other way round when both go, whatever the placements say.</summary>
    [TestMethod]
    public void A_guard_is_created_after_its_function_and_dropped_before_it()
    {
        CollectionAssert.AreEqual(new[] { CreateFunction, DeleteGuardModels.OnClosed }, Contexts.Diff<DeleteGuardModels.Plain, DeleteGuardModels.OnClosedDossiers>().Shape());
        CollectionAssert.AreEqual(new[] { DeleteGuardModels.DropOnClosed, RowConstraintModels.DropInPublic }, Contexts.Diff<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.Plain>().Shape());
    }

    private static string Statement<TModel>() where TModel : ITestModel
        => Contexts.Diff<DeleteGuardModels.Bare, TModel>().Sql().Single();

    /// <summary>
    /// Every column is <c>OLD</c>'s, wherever it stands, and nothing else is touched: a literal
    /// that holds the words and a brace stays as it is. Written as <c>"Status" &lt;&gt; 'Draft'</c>
    /// the second would let a row without a status go.
    /// </summary>
    [TestMethod]
    public void A_condition_reads_every_column_of_the_old_row_with_CSharps_null_semantics()
    {
        StringAssert.Contains(
            Statement<DeleteGuardModels.Composed>(),
            """ WHEN (((OLD."Pages" > 3 OR NOT (OLD."Locked")) AND lower(OLD."Status") = 'OLD {final}')) EXECUTE""");
        StringAssert.Contains(
            Statement<DeleteGuardModels.UnlessDraft>(),
            """ WHEN ((OLD."Status" <> 'Draft' OR OLD."Status" IS NULL)) EXECUTE""");
        StringAssert.Contains(
            Statement<DeleteGuardModels.ByHand>(),
            """ WHEN (OLD."Status" IN ('final', 'archived')) EXECUTE""");
    }

    /// <summary>
    /// A member of a JSON document is qualified at the document's column, whatever stands around
    /// it: each kind the dialect writes, with the text it is a key of an index by as the oracle.
    /// </summary>
    [TestMethod]
    public void A_member_of_a_document_is_read_of_the_old_row_in_every_form_the_dialect_writes()
    {
        var keys = Contexts.Diff<JsonModels.Bare, JsonModels.EveryMember>().Sql()
            .ToDictionary(sql => sql.Split(' ')[2].Replace("ix_", "rc_", StringComparison.Ordinal), sql => Between(sql, "((", "))"), StringComparer.Ordinal);
        var guards = Contexts.Diff<JsonModels.Bare, DeleteGuardModels.OnEveryMember>().Sql().Where(sql => sql.StartsWith("CREATE TRIGGER", StringComparison.Ordinal))
            .ToDictionary(sql => sql.Split(' ')[2], sql => Between(sql, " WHEN (", " IS NOT NULL) EXECUTE"), StringComparer.Ordinal);

        Assert.HasCount(DeleteGuardModels.OnEveryMember.Members.Count, guards);
        HashSet<string> openings = [];
        foreach (var (name, key) in keys)
        {
            var container = key.Contains("\"Extra\"", StringComparison.Ordinal) ? "\"Extra\"" : "prefs";
            var at = key.IndexOf(container, StringComparison.Ordinal);
            openings.Add(key[..at]);
            Assert.AreEqual($"({key.Insert(at, "OLD.")})", guards[name], name);
        }

        // The premise: the three forms a member takes are all there.
        CollectionAssert.AreEquivalent(new[] { "", "CAST(", "decode(" }, openings.ToList());

        Assert.AreEqual("(CAST(OLD.prefs ->> 'Seen' AS timestamp with time zone))", guards["rc_seen"]);
        Assert.AreEqual("OLD.prefs", guards["rc_doc"]);
        Assert.AreEqual("(OLD.prefs -> 'addr')", guards["rc_addr"]);

        static string Between(string sql, string from, string to)
        {
            var start = sql.IndexOf(from, StringComparison.Ordinal) + from.Length;
            return sql[start..sql.LastIndexOf(to, StringComparison.Ordinal)];
        }
    }

    [TestMethod]
    public void The_create_script_creates_the_table_the_function_and_the_guard_in_that_order()
    {
        using var context = Contexts.Of<DeleteGuardModels.OnClosedDossiers>();
        var script = context.Database.GenerateCreateScript();

        var (table, function, guard) = (script.IndexOf("CREATE TABLE dossiers", StringComparison.Ordinal), script.IndexOf(CreateFunction, StringComparison.Ordinal), script.IndexOf(DeleteGuardModels.OnClosed, StringComparison.Ordinal));
        Assert.IsTrue(table >= 0 && table < function && function < guard, script);
    }

    // ---- one object ----------------------------------------------------------------------------

    private static IRelationalModel Scaffolded(DbContext context) => Scaffolded(context, Snapshots.Of(context).Model);

    private static IRelationalModel Scaffolded(DbContext context, IModel snapshot)
        => context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();

    private static IMigrationsModelDiffer Differ(DbContext context) => context.GetService<IMigrationsModelDiffer>();

    /// <summary>
    /// Against the snapshot <c>migrations add</c> scaffolded for it, a model with a guard is no
    /// migration, Up and Down, and from nothing the two create the same.
    /// </summary>
    [TestMethod]
    public void A_guard_is_no_migration_against_its_own_snapshot()
    {
        foreach (var context in new DbContext[]
                 {
                     Contexts.Of<DeleteGuardModels.OnClosedDossiers>(), Contexts.Of<DeleteGuardModels.Always>(), Contexts.Of<DeleteGuardModels.Composed>(),
                     Contexts.Of<DeleteGuardModels.ByHand>(), Contexts.Of<DeleteGuardModels.FunctionElsewhere>(), Contexts.Of<DeleteGuardModels.DefaultLedger>(),
                     Contexts.Of<DeleteGuardModels.OnATpcRoot>(), Contexts.Of<DeleteGuardModels.OnEveryMember>(), Contexts.Of<DeleteGuardModels.OnMembers>(),
                     Contexts.Of<DeleteGuardModels.OnADerivedTypesColumn>(),
                 })
        {
            using (context)
            {
                var snapshot = Scaffolded(context);
                var named = context.GetType().ToString();
                Assert.IsEmpty(Differ(context).GetDifferences(snapshot, context.Relational()), $"Up, {named}");
                Assert.IsEmpty(Differ(context).GetDifferences(context.Relational(), snapshot), $"Down, {named}");
                Assert.IsFalse(Differ(context).HasDifferences(snapshot, context.Relational()));
                CollectionAssert.AreEqual(Differ(context).GetDifferences(null, context.Relational()).Sql(), Differ(context).GetDifferences(null, snapshot).Sql(), named);
            }
        }
    }

    /// <summary>A lambda and SQL written by hand that become one statement are one guard, and so is a function's schema said and left unsaid.</summary>
    [TestMethod]
    public void What_is_one_trigger_is_no_migration()
    {
        Assert.IsEmpty(Contexts.Diff<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.ClosedByHand>());
        Assert.IsEmpty(Contexts.Diff<DeleteGuardModels.ClosedByHand, DeleteGuardModels.OnClosedDossiers>());
        Assert.IsEmpty(Contexts.Diff<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.FunctionSchemaSaid>());
        Assert.IsEmpty(Contexts.Diff<DeleteGuardModels.FunctionSchemaSaid, DeleteGuardModels.OnClosedDossiers>());
    }

    // ---- a change ------------------------------------------------------------------------------

    [TestMethod]
    public void A_guard_that_changes_its_name_alone_is_renamed_in_place()
    {
        CollectionAssert.AreEqual(
            new[] { "ALTER TRIGGER rc_dossiers_closed ON dossiers RENAME TO rc_dossiers_kept;" },
            Contexts.Diff<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.Renamed>().Shape());
        CollectionAssert.AreEqual(
            new[] { "ALTER TRIGGER rc_dossiers_kept ON dossiers RENAME TO rc_dossiers_closed;" },
            Contexts.Diff<DeleteGuardModels.Renamed, DeleteGuardModels.OnClosedDossiers>().Shape());
    }

    [TestMethod]
    public void A_guard_that_changes_its_condition_is_dropped_and_created()
        => CollectionAssert.AreEqual(
            new[] { DeleteGuardModels.DropOnClosed, DeleteGuardModels.OnClosed.Replace("OLD.\"ClosedOn\" IS NOT NULL", "OLD.\"Locked\"", StringComparison.Ordinal) },
            Contexts.Diff<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.OnLockedDossiers>().Shape());

    /// <summary>
    /// The function goes to another schema and the guard's call with it: the guard is dropped
    /// before the function moves or goes and created after, so it is never one that stays while
    /// what it needs does not (#384). Both ways.
    /// </summary>
    [TestMethod]
    public void A_guard_whose_function_is_in_another_schema_is_built_again_around_it()
    {
        var there = DeleteGuardModels.OnClosed.Replace("public.", "audit.", StringComparison.Ordinal);
        foreach (var (diff, create) in new[]
                 {
                     (Contexts.Diff<DeleteGuardModels.FunctionInPublic, DeleteGuardModels.FunctionElsewhere>(), there),
                     (Contexts.Diff<DeleteGuardModels.FunctionElsewhere, DeleteGuardModels.FunctionInPublic>(), DeleteGuardModels.OnClosed),
                 })
        {
            var shape = diff.Shape();
            Assert.AreEqual(DeleteGuardModels.DropOnClosed, shape[0], string.Join("\n", shape));
            Assert.AreEqual(create, shape[^1], string.Join("\n", shape));
            Assert.IsTrue(shape.Skip(1).SkipLast(1).All(sql => sql.Contains("codometis_row_constraint", StringComparison.Ordinal)), string.Join("\n", shape));
        }

        // The model's default schema moves, and the table, the function and the call with it.
        var moved = Contexts.Diff<DeleteGuardModels.DefaultPublic, DeleteGuardModels.DefaultLedger>().Shape();
        CollectionAssert.AreEqual(
            new[] { "ALTER FUNCTION public.codometis_row_constraint() SET SCHEMA ledger;", DeleteGuardModels.OnClosed.Replace("public.", "ledger.", StringComparison.Ordinal).Replace("ON dossiers", "ON ledger.dossiers", StringComparison.Ordinal) },
            moved.Where(sql => sql.EndsWith(';')).Skip(1).ToList(),
            string.Join("\n", moved));
        Assert.AreEqual("DROP TRIGGER rc_dossiers_closed ON public.dossiers;", moved[0]);
    }

    /// <summary>
    /// What EF Core does under a guard: a renamed column, a renamed table and a moved one are the
    /// trigger's to follow; a change of a column the condition reads has the guard out of its
    /// way, dropped before EF Core's operation and created after; a change of any other column
    /// leaves it alone. Both ways.
    /// </summary>
    [TestMethod]
    public void A_guard_follows_a_rename_and_is_built_around_a_change_of_a_column_it_reads()
    {
        AssertShape<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnRenamed>([nameof(RenameColumnOperation)], [nameof(RenameColumnOperation)]);
        AssertShape<DeleteGuardModels.OnStatus, DeleteGuardModels.OtherColumnWidened>([nameof(AlterColumnOperation)], [nameof(AlterColumnOperation)]);

        string[] around = [DropFinal, nameof(AlterColumnOperation), Final()];
        AssertShape<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnShortened>(around, around);
        AssertShape<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnCollated>(around, around);
        AssertShape<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnRequired>(around, around);

        var onLocked = """CREATE TRIGGER rc_final BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD."Locked") EXECUTE FUNCTION public.codometis_row_constraint();""";
        AssertShape<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnGone>([DropFinal, nameof(DropColumnOperation), onLocked], [DropFinal, nameof(AddColumnOperation), Final()]);

        // No statement of SchemaKit's for a table that is renamed or moved.
        Assert.IsEmpty(Contexts.Diff<DeleteGuardModels.OnStatus, DeleteGuardModels.TableRenamed>().Sql());
        Assert.IsEmpty(Contexts.Diff<DeleteGuardModels.TableRenamed, DeleteGuardModels.OnStatus>().Sql());
        Assert.IsEmpty(Contexts.Diff<DeleteGuardModels.OnStatus, DeleteGuardModels.TableMoved>().Sql());

        static void AssertShape<TFrom, TTo>(string[] up, string[] down) where TFrom : ITestModel where TTo : ITestModel
        {
            CollectionAssert.AreEqual(up, Contexts.Diff<TFrom, TTo>().Shape(), $"to {typeof(TTo).Name}: {string.Join("\n", Contexts.Diff<TFrom, TTo>().Shape())}");
            CollectionAssert.AreEqual(down, Contexts.Diff<TTo, TFrom>().Shape(), $"back from {typeof(TTo).Name}: {string.Join("\n", Contexts.Diff<TTo, TFrom>().Shape())}");
        }
    }

    /// <summary>SQL written by hand may name the column itself, so the guard is built again around a rename (#209).</summary>
    [TestMethod]
    public void A_guard_with_a_condition_by_hand_is_built_around_a_rename()
    {
        var shape = Contexts.Diff<DeleteGuardModels.ByHand, DeleteGuardModels.ByHandColumnRenamed>().Shape();

        Assert.HasCount(3, shape, string.Join("\n", shape));
        Assert.AreEqual(DeleteGuardModels.DropOnClosed, shape[0]);
        Assert.AreEqual(nameof(RenameColumnOperation), shape[1]);
        StringAssert.Contains(shape[2], "WHEN (OLD.state IN ('final', 'archived'))");
    }

    // ---- where a guard lands -------------------------------------------------------------------

    /// <summary>
    /// On the root of a TPC hierarchy a guard is one trigger in each table under the one name, and
    /// both call the one function in the model's default schema: neither table's schema has one.
    /// </summary>
    [TestMethod]
    public void On_a_TPC_root_a_guard_is_one_in_each_table_and_all_call_one_function()
    {
        CollectionAssert.AreEquivalent(
            new[]
            {
                """CREATE TRIGGER rc_paid BEFORE DELETE ON billing.fees FOR EACH ROW WHEN (OLD."Cents" > 0) EXECUTE FUNCTION public.codometis_row_constraint();""",
                """CREATE TRIGGER rc_paid BEFORE DELETE ON audit.fines FOR EACH ROW WHEN (OLD."Cents" > 0) EXECUTE FUNCTION public.codometis_row_constraint();""",
            },
            Contexts.Diff<DeleteGuardModels.TpcAlone, DeleteGuardModels.OnATpcRoot>().Shape());
        CollectionAssert.AreEquivalent(
            new[] { "DROP TRIGGER rc_paid ON billing.fees;", "DROP TRIGGER rc_paid ON audit.fines;" },
            Contexts.Diff<DeleteGuardModels.OnATpcRoot, DeleteGuardModels.TpcAlone>().Shape());
    }

    /// <summary>
    /// A guard is its table's: on a type that shares its table with another it would hold among the
    /// other's rows, and is refused with the base type to declare it on.
    /// </summary>
    [TestMethod]
    public void On_a_type_that_shares_its_table_a_guard_is_refused_and_on_the_base_type_it_is_the_tables()
    {
        var message = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OnATypeOfASharedTable>()).Message;
        StringAssert.Contains(message, "Stay");
        StringAssert.Contains(message, "Reservation");

        Assert.IsTrue(Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OnTheBaseOfASharedTable>().Sql()
            .Contains("""CREATE TRIGGER rc_reservations BEFORE DELETE ON reservations FOR EACH ROW WHEN (OLD."RoomId" > 0) EXECUTE FUNCTION public.codometis_row_constraint();"""));
    }

    /// <summary>
    /// A column only a derived type has is read through that type from the base type, which owns
    /// the table (#85), and is <c>OLD</c>'s like any other. The sibling's column of the same
    /// property is another one.
    /// </summary>
    [TestMethod]
    public void A_condition_reads_a_derived_types_column_of_the_old_row()
        => StringAssert.Contains(
            string.Join("\n", Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OnADerivedTypesColumn>().Sql()),
            """CREATE TRIGGER rc_crafts BEFORE DELETE ON crafts FOR EACH ROW WHEN (OLD."Kite_Rating" = 5) EXECUTE""");

    /// <summary>A trigger's condition reads the row of its own table: a column of another is refused, under TPT and for a split entity.</summary>
    [TestMethod]
    public void A_condition_over_another_tables_column_is_refused_and_a_split_entitys_guard_is_where_its_column_is()
    {
        Assert.IsTrue(Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OnATptRoot>().Sql()
            .Contains("""CREATE TRIGGER rc_moored BEFORE DELETE ON vessels FOR EACH ROW WHEN (OLD."Moored") EXECUTE FUNCTION public.codometis_row_constraint();"""));

        var message = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OnATptTypeReadingTheRoot>()).Message;
        StringAssert.Contains(message, "Moored");
        StringAssert.Contains(message, "Vessel");

        var split = Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OnASplitEntity>().Sql();
        Assert.IsTrue(split.Contains("CREATE TRIGGER rc_berths BEFORE DELETE ON berths FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint();"), string.Join("\n", split));
        Assert.IsTrue(split.Contains("""CREATE TRIGGER rc_periods BEFORE DELETE ON berth_periods FOR EACH ROW WHEN (upper_inf(OLD."Period")) EXECUTE FUNCTION public.codometis_row_constraint();"""), string.Join("\n", split));
    }

    /// <summary>
    /// Made over an interface, a guard goes onto a type that implements it. A condition that reads a
    /// member the type implements otherwise than as its own property of that name is refused, as
    /// for an index (#316); a guard without a condition reads none.
    /// </summary>
    [TestMethod]
    public void A_guard_made_over_an_interface_goes_onto_what_implements_it_and_not_onto_another_column()
    {
        Assert.IsTrue(Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OverAnInterface>().Sql()
            .Contains("""CREATE TRIGGER rc_closed BEFORE DELETE ON contracts FOR EACH ROW WHEN (OLD."ClosedOn" IS NOT NULL) EXECUTE FUNCTION public.codometis_row_constraint();"""));
        Assert.IsTrue(Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OverAnInterfaceWithoutACondition>().Sql()
            .Contains("CREATE TRIGGER rc_leases BEFORE DELETE ON leases FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint();"));

        var message = Assert.Throws<Exception>(() => Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OverAnInterfaceImplementedOtherwise>()).Message;
        StringAssert.Contains(message, "IClosable.ClosedOn");
        StringAssert.Contains(message, "Lease");
    }

    // ---- a row of HasData ----------------------------------------------------------------------

    private static void AssertDeletesTheRow<TWith, TWithout>()
        where TWith : ITestModel
        where TWithout : ITestModel
    {
        using var with = Contexts.Of<TWith>();
        using var without = Contexts.Of<TWithout>();

        foreach (var guarded in new DbContext[] { with, without })
            Assert.HasCount(1, guarded.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Dossier))!.GetDeclarations<PgRowConstraint>());

        foreach (var (path, operations) in new[]
                 {
                     ("Up of the migration that takes the row out", Differ(without).GetDifferences(Scaffolded(without, Snapshots.Of(with).Model), without.Relational())),
                     ("Down of the migration that adds the row", Differ(with).GetDifferences(with.Relational(), Scaffolded(with, Snapshots.Of(without).Model))),
                 })
        {
            Assert.HasCount(1, operations, $"{path}, {typeof(TWith).Name}: {string.Join("\n", operations.Shape())}");
            var delete = Assert.IsInstanceOfType<DeleteDataOperation>(operations[0], path);
            Assert.AreEqual(("dossiers", 1), (delete.Table, delete.KeyValues[0, 0]), path);
        }
    }

    /// <summary>
    /// A record of what was decided with #517: EF Core's delete of a <c>HasData</c> row in a guarded
    /// table is scaffolded as it is, Up and Down, and nothing is refused. Whether the condition
    /// holds for the row, only the server can say, and a delete the guard lets through has to stay
    /// possible. What the server says of each is <see cref="Integration.PgDeleteGuardLiveTests" />'s.
    /// </summary>
    [TestMethod]
    public void The_delete_of_a_seeded_row_in_a_guarded_table_is_scaffolded_as_it_is()
    {
        AssertDeletesTheRow<DeleteGuardModels.WithAnOpenRow, DeleteGuardModels.OnClosedDossiers>();
        AssertDeletesTheRow<DeleteGuardModels.WithAClosedRow, DeleteGuardModels.OnClosedDossiers>();
        AssertDeletesTheRow<DeleteGuardModels.AlwaysWithARow, DeleteGuardModels.Always>();
    }

    // ---- what is refused -----------------------------------------------------------------------

    /// <summary>
    /// A guard brings no function: a model that does not declare the one a guard calls is refused
    /// with each guard, the function it calls and the line to write, as the target of Up and as
    /// the source of Down. The line is the package's own API: <see cref="WithTheLineWritten" /> is
    /// the model with it, and passes. The finding is the kernel's (<c>SK1005</c>, #44): the package has
    /// no id of its own for it.
    /// </summary>
    [TestMethod]
    public void A_guard_whose_function_the_model_does_not_declare_is_refused_with_the_line_to_write()
    {
        using var bare = Contexts.Of<DeleteGuardModels.Plain>();
        using var unsound = Contexts.Of<DeleteGuardModels.WithoutTheFunction>();

        foreach (var diff in new Action[]
                 {
                     () => Differ(unsound).GetDifferences(bare.Relational(), unsound.Relational()),
                     () => Differ(unsound).GetDifferences(unsound.Relational(), bare.Relational()),
                 })
        {
            var refused = Assert.ThrowsExactly<SchemaValidationException>(diff);

            // One finding for each function that is missing, with every guard that calls it.
            var missing = refused.Diagnostics.Cast<SchemaDiagnostic.MissingDependency>().OrderByDescending(finding => finding.Name).ToList();
            CollectionAssert.AreEqual(new[] { "public.codometis_row_constraint", "audit.codometis_row_constraint" }, missing.Select(finding => finding.Name).ToList());
            Assert.IsTrue(missing.TrueForAll(finding => finding.Kind == "Pg.RowConstraintFunction"));
            CollectionAssert.Contains(missing[0].NeededBy.ToList(), "Pg.RowConstraint delete 'rc_dossiers_closed' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.Dossier");
            CollectionAssert.Contains(missing[1].NeededBy.ToList(), "Pg.RowConstraint delete 'rc_entries' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.Entry");
            StringAssert.EndsWith(missing[0].Message, "in OnModelCreating: modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);");
            StringAssert.EndsWith(missing[1].Message, """in OnModelCreating: modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction("audit")]);""");
        }

        Assert.HasCount(4, Contexts.Diff<DeleteGuardModels.Plain, WithTheLineWritten>().Sql());

        var elsewhere = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<DeleteGuardModels.Plain, DeleteGuardModels.FunctionInTheWrongSchema>()).Message;
        StringAssert.EndsWith(elsewhere, "modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);");
    }

    private sealed class WithTheLineWritten : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            DeleteGuardModels.WithoutTheFunction.Build(modelBuilder);
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction(), pg.RowConstraintFunction("audit")]);
        }
    }

    /// <summary>
    /// A snapshot that holds a guard without its function, which an edit by hand leaves, describes
    /// a database and is read on either side.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_a_guard_and_no_function_is_read()
    {
        using var context = Contexts.Of<DeleteGuardModels.Plain>();
        using var unsound = Contexts.Of<DeleteGuardModels.WithoutTheFunction>();

        // Written without the diff that refuses the model it is written from.
        var snapshot = Scaffolded(context, Snapshots.Written(unsound).Model);

        CollectionAssert.AreEqual(new[] { "DROP TRIGGER rc_entries ON entries;", DeleteGuardModels.DropOnClosed }, Differ(context).GetDifferences(snapshot, context.Relational()).Shape().Order(StringComparer.Ordinal).Reverse().ToList());
        Assert.HasCount(2, Differ(context).GetDifferences(context.Relational(), snapshot).Sql());
    }

    /// <summary>
    /// A guard and a check constraint of its table under one name: the server takes both, and both
    /// raise 23514 under that name. On two tables, and beside an index, a name is free.
    /// </summary>
    [TestMethod]
    public void A_guard_named_like_a_check_constraint_of_its_table_is_refused_and_elsewhere_the_name_is_free()
    {
        var collision = (SchemaDiagnostic.NameCollision)Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.NamedLikeACheck>()).Diagnostics.Single();
        Assert.AreEqual("the constraints of table 'dossiers'", collision.Namespace);

        Assert.IsNotEmpty(Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.NamedLikeACheckOfAnotherTable>());
        Assert.IsNotEmpty(Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OneNameOnTwoTables>());
        Assert.IsNotEmpty(Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.NamedLikeAnIndex>());
    }

    /// <summary>PostgreSQL keeps 63 bytes of a trigger's name and cuts the rest with a notice, and the error carries what it kept.</summary>
    [TestMethod]
    public void A_name_longer_than_the_server_keeps_is_refused()
    {
        Assert.IsNotEmpty(Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.NameOfTheLongest>());
        StringAssert.Contains(Assert.Throws<Exception>(() => Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.NameTooLong>()).Message, "63");
    }

    // ---- what the contributor answers ----------------------------------------------------------

    private static ISchemaContributor Contributor(DbContext context)
        => context.GetService<IEnumerable<ISchemaContributor>>().Single(c => c.Owner == PgRowConstraint.OwnerId);

    [TestMethod]
    public void A_guard_claims_its_name_among_the_triggers_and_the_constraints_of_its_table()
    {
        using var context = Contexts.Of<DeleteGuardModels.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        TableRef table = new(null, dialect.Identifier("dossiers"));
        QualifiedName function = new(dialect.Identifier("public"), dialect.Identifier("codometis_row_constraint"));
        PgRowConstraintDescriptor guard = new(table, new QualifiedName(null, dialect.Identifier("rc")), SqlFragment.Empty, function, new Operational<string>("the line"), new Operational<ValueList<Dependency>>([]));

        var claims = Contributor(context).Claims(guard).ToList();

        CollectionAssert.AreEqual(new[] { PgNameKinds.Trigger, PgNameKinds.Constraint }, claims.Select(claim => claim.Kind).ToList());
        Assert.IsTrue(claims.All(claim => claim.Scope == new SchemaScope.Table(table) && claim.Name == guard.Name.Name));
        Assert.AreEqual("the triggers of table 'dossiers'", dialect.Describe(claims[0]));

        // The function, and nothing else, is what a guard without a condition needs.
        CollectionAssert.AreEqual(
            new Dependency[] { new Dependency.SchemaObject("Pg.RowConstraintFunction", new SchemaScope.Schema(function.Schema), function) },
            guard.Dependencies.ToList());
        Assert.AreEqual("the line", ((Dependency.SchemaObject)guard.Dependencies.Single()).DeclaredWith.Value);
    }
}
