using System.Security.Cryptography;
using System.Text;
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
/// The row guard's function, the first kind of the model a package ships (#446, slice D of
/// #382): what is stored of it, the statements a migration holds for it, and how it diffs.
/// Whether the statements do what they say is <see cref="Integration.PgRowConstraintFunctionLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgRowConstraintFunctionTests
{
    // ---- the declaration and its stored form ---------------------------------------------------

    [TestMethod]
    public void The_factory_makes_the_record_with_its_schema_and_nothing_else()
    {
        var function = default(PgModelSchema).RowConstraintFunction("audit");

        Assert.AreEqual(new PgRowConstraintFunction { Schema = "audit" }, function);
        Assert.AreEqual("codometis_row_constraint", function.Name);
        Assert.AreEqual("function", function.Kind);
        Assert.AreEqual("Pg.RowConstraintFunction", function.Owner);
        Assert.IsEmpty(function.Signature);
        Assert.IsNull(default(PgModelSchema).RowConstraintFunction().Schema);
        Assert.ThrowsExactly<ArgumentException>(() => new PgRowConstraintFunction { Schema = "" });
    }

    private static IModel Model<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.GetService<IDesignTimeModel>().Model;
    }

    private static IAnnotation Stored<TModel>() where TModel : ITestModel
        => Model<TModel>().GetAnnotations().Single(a => a.Name.StartsWith("CodoMetis:Pg.RowConstraintFunction:", StringComparison.Ordinal));

    private static string Hash(string identity) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16];

    /// <summary>
    /// The key and the value are in consumers' snapshots from <c>preview.7</c>: the owner, the
    /// kind, the name and the empty signature, and the schema where one is written. The function
    /// writes nothing of its own, since its body is the package's.
    /// </summary>
    [TestMethod]
    public void The_function_without_a_schema_is_stored_as_this()
    {
        var annotation = Stored<RowConstraintModels.InTheDefaultSchema>();

        Assert.AreEqual("CodoMetis:Pg.RowConstraintFunction:0ae29ffbf967ea4d", annotation.Name);
        Assert.AreEqual($"CodoMetis:Pg.RowConstraintFunction:{Hash("model\nname\nfunction\n{\"name\":\"codometis_row_constraint\",\"signature\":[]}")}", annotation.Name);
        Assert.AreEqual("""{"$kind":"function","v":3,"r":1,"name":"codometis_row_constraint","signature":[]}""", annotation.Value);
    }

    [TestMethod]
    public void The_function_in_a_schema_is_stored_as_this()
    {
        var annotation = Stored<RowConstraintModels.InPublicNamed>();

        Assert.AreEqual("CodoMetis:Pg.RowConstraintFunction:f39e99ff4c8da72e", annotation.Name);
        Assert.AreEqual($"CodoMetis:Pg.RowConstraintFunction:{Hash("model\nname\nfunction\n{\"schema\":\"public\",\"name\":\"codometis_row_constraint\",\"signature\":[]}")}", annotation.Name);
        Assert.AreEqual("""{"$kind":"function","v":3,"r":1,"schema":"public","name":"codometis_row_constraint","signature":[]}""", annotation.Value);
    }

    [TestMethod]
    public void The_stored_function_is_read_back_as_the_one_declared()
    {
        Assert.AreEqual(new PgRowConstraintFunction(), Model<RowConstraintModels.InTheDefaultSchema>().GetDeclarations<PgRowConstraintFunction>().Single());
        Assert.AreEqual(new PgRowConstraintFunction { Schema = "public" }, Model<RowConstraintModels.InPublicNamed>().FindDeclaration<PgRowConstraintFunction>("public", "codometis_row_constraint"));
    }

    /// <summary>
    /// The name and the signature are the package's: a stored value that says another of either
    /// is another function, which this version has no body for. Read as this one, it would be
    /// created where the model meant the other.
    /// </summary>
    [TestMethod]
    [DataRow("""{"$kind":"function","v":3,"r":1,"name":"touch","signature":[]}""", "names 'touch'")]
    [DataRow("""{"$kind":"function","v":3,"r":1,"signature":[]}""", "names '(none)'")]
    [DataRow("""{"$kind":"function","v":3,"r":1,"name":"codometis_row_constraint"}""", "says no signature")]
    [DataRow("""{"$kind":"function","v":3,"r":1,"name":"codometis_row_constraint","signature":["text"]}""", "the arguments (text)")]
    [DataRow("""{"$kind":"procedure","v":3,"r":1,"name":"codometis_row_constraint","signature":[]}""", "has no kind 'procedure'")]
    // A body, or anything else a later version might write, is a property nothing here reads.
    [DataRow("""{"$kind":"function","v":3,"r":1,"name":"codometis_row_constraint","signature":[],"body":"BEGIN END"}""", "body")]
    public void A_stored_value_of_another_name_signature_or_kind_is_refused(string value, string expected)
    {
        using var context = Contexts.Of<RowConstraintModels.Bare>();
        var model = new ModelBuilder().Model;
        model.SetAnnotation("CodoMetis:Pg.RowConstraintFunction:0000000000000000", value);

        var refusal = Assert.Throws<Exception>(() => model.GetDeclarations<PgRowConstraintFunction>());
        StringAssert.Contains(refusal.Message, expected);
    }

    /// <summary>
    /// A declaration of the model does not go onto an entity type: the kernel refuses it where it
    /// is written, by the route that takes a record.
    /// </summary>
    [TestMethod]
    public void The_function_on_an_entity_type_is_refused_where_it_is_written()
    {
        var message = Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            using var context = Contexts.Of<OnAnEntityType>();
            _ = context.Model;
        }).Message;

        StringAssert.Contains(message, "PgRowConstraintFunction");
    }

    private sealed class OnAnEntityType : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Pass>().ToTable("tickets").DeclarePostgresUnchecked([new PgRowConstraintFunction()]);
    }

    // ---- the statements ------------------------------------------------------------------------

    /// <summary>
    /// The statement is permanent from <c>preview.7</c>, its body above all: held to the
    /// character. The body is one line, so that no script indents it (spike D), and it is the
    /// text the probe compares <c>prosrc</c> with.
    /// </summary>
    [TestMethod]
    public void The_function_is_created_by_this_statement_and_dropped_by_this_one()
    {
        CollectionAssert.AreEqual(new[] { RowConstraintModels.CreateInPublic }, Contexts.Diff<RowConstraintModels.Bare, RowConstraintModels.InTheDefaultSchema>().Shape());
        CollectionAssert.AreEqual(new[] { RowConstraintModels.DropInPublic }, Contexts.Diff<RowConstraintModels.InTheDefaultSchema, RowConstraintModels.Bare>().Shape());

        // The probe's text and the statement's are one: the statement writes the body as a
        // literal of its own, since a statement has no hole for a string.
        var written = Contexts.Diff<RowConstraintModels.Bare, RowConstraintModels.InTheDefaultSchema>().Sql().Single();
        Assert.AreEqual($"CREATE FUNCTION public.codometis_row_constraint() RETURNS trigger LANGUAGE plpgsql AS $${PgRowConstraintFunctionContributor.Body}$$;", written);
        Assert.IsFalse(written.Contains('\n', StringComparison.Ordinal));
        Assert.IsFalse(written.Contains("OR REPLACE", StringComparison.Ordinal));
    }

    [TestMethod]
    public void The_create_script_creates_the_function_after_the_tables()
    {
        using var context = Contexts.Of<RowConstraintModels.InTheDefaultSchema>();
        var script = context.Database.GenerateCreateScript();

        StringAssert.Contains(script, RowConstraintModels.CreateInPublic);
        Assert.IsTrue(script.IndexOf("CREATE TABLE tickets", StringComparison.Ordinal) < script.IndexOf("CREATE FUNCTION", StringComparison.Ordinal), script);
    }

    /// <summary>
    /// EF Core's idempotent script indents every line of a statement to stand inside its
    /// <c>IF</c>, and PostgreSQL keeps a body as it was sent (spike D). The body is one line, so
    /// the indentation stands ahead of <c>CREATE</c> and the body is the same text in both
    /// scripts. On the server <c>PgRowConstraintFunctionLiveTests</c> holds <c>prosrc</c> to it.
    /// </summary>
    [TestMethod]
    public void Both_scripts_hold_the_body_as_the_statement_writes_it()
    {
        using var context = GuardedSteps.Of();
        var migrator = context.GetService<IMigrator>();
        var body = $"AS $${PgRowConstraintFunctionContributor.Body}$$;";

        foreach (var options in new[] { MigrationsSqlGenerationOptions.Default, MigrationsSqlGenerationOptions.Idempotent })
        {
            var script = migrator.GenerateScript(options: options);
            var line = script.Split('\n').Single(l => l.Contains("CREATE FUNCTION", StringComparison.Ordinal)).TrimEnd('\r');

            Assert.IsTrue(line.EndsWith(body, StringComparison.Ordinal), $"{options}:\n{line}");
            Assert.AreEqual(RowConstraintModels.CreateInPublic, line.Trim(), options.ToString());
        }
    }

    // ---- one object ----------------------------------------------------------------------------

    private static IRelationalModel Own(DbContext context) => context.Relational();

    private static IRelationalModel Scaffolded(DbContext context)
        => context.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null).GetRelationalModel();

    private static IMigrationsModelDiffer Differ(DbContext context) => context.GetService<IMigrationsModelDiffer>();

    /// <summary>
    /// Against the snapshot <c>migrations add</c> scaffolded for it, the model is no migration, Up
    /// and Down, and <c>migrations remove</c> finds no change.
    /// </summary>
    [TestMethod]
    public void The_function_is_no_migration_against_its_own_snapshot()
    {
        // The default schema the snapshot states is the one a function without a schema is in there.
        foreach (var context in new DbContext[] { Contexts.Of<RowConstraintModels.InTheDefaultSchema>(), Contexts.Of<RowConstraintModels.DefaultLedger>(), Contexts.Of<RowConstraintModels.TwoSchemas>(), Contexts.Of<RowConstraintModels.Guarded>() })
        {
            using (context)
            {
                var snapshot = Scaffolded(context);
                Assert.IsEmpty(Differ(context).GetDifferences(snapshot, Own(context)), $"Up, {context.GetType().Name}");
                Assert.IsEmpty(Differ(context).GetDifferences(Own(context), snapshot), $"Down, {context.GetType().Name}");
                Assert.IsFalse(Differ(context).HasDifferences(snapshot, Own(context)));
            }
        }
    }

    /// <summary>
    /// The runtime model a compiled model is made from holds the declaration as the design-time
    /// model does. The compiled model itself is the consumer smoke test's (<c>dbcontext optimize</c>).
    /// </summary>
    [TestMethod]
    public void The_runtime_model_holds_the_function_as_declared()
    {
        using var context = Contexts.Of<RowConstraintModels.InPublicNamed>();
        Assert.AreEqual(new PgRowConstraintFunction { Schema = "public" }, context.Model.GetDeclarations<PgRowConstraintFunction>().Single());
    }

    /// <summary>
    /// A schema left unsaid is the one an object without one is in, <c>public</c> here: the two
    /// declarations are two keys and one function. A model that changes one for the other changes
    /// nothing, both ways, and a model that holds both declares the function twice.
    /// </summary>
    [TestMethod]
    public void A_schema_left_unsaid_and_public_named_are_one_function()
    {
        Assert.IsEmpty(Contexts.Diff<RowConstraintModels.InTheDefaultSchema, RowConstraintModels.InPublicNamed>());
        Assert.IsEmpty(Contexts.Diff<RowConstraintModels.InPublicNamed, RowConstraintModels.InTheDefaultSchema>());

        var message = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<RowConstraintModels.Bare, RowConstraintModels.UnsaidAndNamed>()).Message;
        StringAssert.Contains(message, "codometis_row_constraint");
    }

    /// <summary>
    /// A function without a schema is in the model's default schema, so it moves when that moves,
    /// as EF Core moves the tables: in place, after EF Core's operations, so the schema EF Core
    /// ensures in the same migration is there. Both ways.
    /// </summary>
    [TestMethod]
    public void A_model_whose_default_schema_changes_moves_the_function_in_place()
    {
        var up = Contexts.Diff<RowConstraintModels.DefaultPublic, RowConstraintModels.DefaultLedger>();
        CollectionAssert.AreEqual(new[] { "ALTER FUNCTION public.codometis_row_constraint() SET SCHEMA ledger;" }, up.Sql());
        Assert.IsInstanceOfType<EnsureSchemaOperation>(up[0]);
        Assert.IsInstanceOfType<SqlOperation>(up[^1], "after EF Core's operations, which ensure the schema");

        var down = Contexts.Diff<RowConstraintModels.DefaultLedger, RowConstraintModels.DefaultPublic>();
        CollectionAssert.AreEqual(new[] { "ALTER FUNCTION ledger.codometis_row_constraint() SET SCHEMA public;" }, down.Sql());
        Assert.IsInstanceOfType<SqlOperation>(down[^1]);
    }

    /// <summary>
    /// Declared in two schemas, the function is two objects, one in each, beside a TPC hierarchy
    /// whose tables are in those schemas: a declaration of the model is on no table, and is not
    /// copied into a derived type's table as an object of the root is. Created after EF Core's
    /// operations, which ensure both schemas.
    /// </summary>
    [TestMethod]
    public void In_two_schemas_beside_a_TPC_hierarchy_the_function_is_one_object_in_each()
    {
        var created = Contexts.Diff<RowConstraintModels.ChargesAlone, RowConstraintModels.TwoSchemas>().Sql();
        CollectionAssert.AreEquivalent(new[] { RowConstraintModels.CreateIn("billing"), RowConstraintModels.CreateIn("audit") }, created);

        var dropped = Contexts.Diff<RowConstraintModels.TwoSchemas, RowConstraintModels.ChargesAlone>().Sql();
        CollectionAssert.AreEquivalent(new[] { RowConstraintModels.DropIn("billing"), RowConstraintModels.DropIn("audit") }, dropped);

        var fromNothing = Contexts.Diff<RowConstraintModels.Nothing, RowConstraintModels.TwoSchemas>().Shape();
        Assert.IsTrue(fromNothing.LastIndexOf(nameof(EnsureSchemaOperation)) < fromNothing.IndexOf(RowConstraintModels.CreateIn("billing")), string.Join("\n", fromNothing));
    }

    /// <summary>
    /// The function in a schema no table of EF Core's is in: EF Core ensures the schemas of its
    /// own objects alone, and the migration ensures this one with EF Core's own operation (#115).
    /// Until then the create failed at apply (3F000). Down leaves the schema, as EF Core does.
    /// </summary>
    [TestMethod]
    public void A_function_in_a_schema_no_table_is_in_gets_its_EnsureSchema()
    {
        var up = Contexts.Diff<RowConstraintModels.Bare, RowConstraintModels.InASchemaOfItsOwn>();
        CollectionAssert.AreEqual(new[] { nameof(EnsureSchemaOperation), RowConstraintModels.CreateIn("guards") }, up.Shape(), string.Join("\n", up.Shape()));
        Assert.AreEqual("guards", ((EnsureSchemaOperation)up[0]).Name);

        CollectionAssert.AreEqual(new[] { RowConstraintModels.DropIn("guards") }, Contexts.Diff<RowConstraintModels.InASchemaOfItsOwn, RowConstraintModels.Bare>().Shape());
    }

    // ---- what needs it -------------------------------------------------------------------------

    /// <summary>
    /// The contract's other half: an object of a table that needs the function, written against
    /// the public contract, is created after it and dropped before it, whatever the placements say.
    /// </summary>
    [TestMethod]
    public void A_trigger_that_calls_the_function_is_created_after_it_and_dropped_before_it()
    {
        const string trigger = "CREATE TRIGGER rc_tickets BEFORE DELETE ON tickets FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint();";
        const string dropTrigger = "DROP TRIGGER rc_tickets ON tickets;";

        CollectionAssert.AreEqual(new[] { RowConstraintModels.CreateInPublic, trigger }, Contexts.Diff<RowConstraintModels.GuardedBare, RowConstraintModels.Guarded>().Shape());
        CollectionAssert.AreEqual(new[] { dropTrigger, RowConstraintModels.DropInPublic }, Contexts.Diff<RowConstraintModels.Guarded, RowConstraintModels.GuardedBare>().Shape());
    }

    /// <summary>One trigger in each table of the hierarchy, each calling the function of its own schema.</summary>
    [TestMethod]
    public void Under_TPC_each_tables_trigger_calls_the_function_of_its_schema()
    {
        var created = Contexts.Diff<RowConstraintModels.ChargesAlone, RowConstraintModels.GuardedTwoSchemas>().Sql();

        CollectionAssert.AreEquivalent(
            new[]
            {
                RowConstraintModels.CreateIn("billing"),
                RowConstraintModels.CreateIn("audit"),
                "CREATE TRIGGER rc_fees BEFORE DELETE ON billing.fees FOR EACH ROW EXECUTE FUNCTION billing.codometis_row_constraint();",
                "CREATE TRIGGER rc_fines BEFORE DELETE ON audit.fines FOR EACH ROW EXECUTE FUNCTION audit.codometis_row_constraint();",
            },
            created,
            string.Join("\n", created));
        // Each trigger after the function it calls, which the trigger's placement ahead of the
        // function's does not say: the dependency alone does.
        Assert.IsTrue(created.IndexOf(RowConstraintModels.CreateIn("billing")) < created.FindIndex(s => s.StartsWith("CREATE TRIGGER rc_fees", StringComparison.Ordinal)), string.Join("\n", created));
        Assert.IsTrue(created.IndexOf(RowConstraintModels.CreateIn("audit")) < created.FindIndex(s => s.StartsWith("CREATE TRIGGER rc_fines", StringComparison.Ordinal)), string.Join("\n", created));

        var dropped = Contexts.Diff<RowConstraintModels.GuardedTwoSchemas, RowConstraintModels.GuardedChargesAlone>().Sql();
        Assert.IsTrue(dropped.IndexOf("DROP TRIGGER rc_fees ON billing.fees;") < dropped.IndexOf(RowConstraintModels.DropIn("billing")), string.Join("\n", dropped));
        Assert.IsTrue(dropped.IndexOf("DROP TRIGGER rc_fines ON audit.fines;") < dropped.IndexOf(RowConstraintModels.DropIn("audit")), string.Join("\n", dropped));
    }

    /// <summary>A model that declares what needs the function and not the function is refused, and told to declare it.</summary>
    [TestMethod]
    public void A_trigger_without_the_function_it_calls_is_refused_and_told_to_declare_it()
    {
        using var bare = Contexts.Of<RowConstraintModels.GuardedBare>();
        using var unsound = Contexts.Of<RowConstraintModels.GuardedWithoutTheFunction>();

        // The consumer's own model, as the target of Up and as the source of Down, which EF Core's
        // scaffolder asks of the same context.
        foreach (var diff in new Action[]
                 {
                     () => Differ(unsound).GetDifferences(bare.Relational(), Own(unsound)),
                     () => Differ(unsound).GetDifferences(Own(unsound), bare.Relational()),
                 })
        {
            var message = Assert.ThrowsExactly<SchemaValidationException>(diff).Message;
            StringAssert.Contains(message, "public.codometis_row_constraint");
            StringAssert.Contains(message, "Pg.RowConstraintFunction");
            StringAssert.Contains(message, "Declare what is needed in the model.");
        }
    }

    // ---- what the contributor answers ----------------------------------------------------------

    private static ISchemaContributor Contributor()
    {
        using var context = Contexts.Of<RowConstraintModels.Bare>();
        return context.GetService<IEnumerable<ISchemaContributor>>().Single(c => c.Owner == PgRowConstraintFunction.OwnerId);
    }

    private static Identifier Id(string name)
    {
        using var context = Contexts.Of<RowConstraintModels.Bare>();
        return context.GetService<ISchemaDialect>().Identifier(name);
    }

    private static readonly PgRowConstraintFunctionDescriptor InPublic = new(new QualifiedName(Id("public"), Id("codometis_row_constraint")));

    /// <summary>
    /// The function reads no table and no column and needs no other object, so the planner asks
    /// about no change of EF Core's for it; asked all the same, every change leaves it alone.
    /// </summary>
    [TestMethod]
    public void The_function_depends_on_nothing_and_no_change_of_EF_Cores_touches_it()
    {
        Assert.IsEmpty(InPublic.Dependencies);

        var table = new TableRef(Id("public"), Id("tickets"));
        BaseChange[] changes =
        [
            new BaseChange.TableRenamed(table, table with { Name = Id("passes") }),
            new BaseChange.TableMoved(table, table with { Schema = Id("ledger") }),
            new BaseChange.TableDropped(table),
            new BaseChange.TableRebuilt(table),
            new BaseChange.ColumnRenamed(table, Id("Status"), Id("State")),
            new BaseChange.ColumnDropped(table, Id("Status")),
        ];

        foreach (var change in changes)
            Assert.IsInstanceOfType<Impact.Unaffected>(Contributor().ImpactOf(InPublic, change), change.ToString());
    }

    [TestMethod]
    public void The_function_claims_its_name_among_the_routines_of_its_schema()
    {
        var claim = Contributor().Claims(InPublic).Single();

        Assert.AreSame(PgNameKinds.Routine, claim.Kind);
        Assert.AreEqual(new SchemaScope.Schema(Id("public")), claim.Scope);
        Assert.AreEqual(Id("codometis_row_constraint"), claim.Name);
        Assert.AreEqual("routines", PgNameKinds.Routine.Names);

        using var context = Contexts.Of<RowConstraintModels.Bare>();
        Assert.AreEqual("the routines of schema 'public' (functions, procedures and aggregates)", context.GetService<ISchemaDialect>().Describe(claim));
    }

    // ---- the probe's comparison ----------------------------------------------------------------

    private static readonly PgCatalogFunction Created = new("f", "trigger", "plpgsql", PgRowConstraintFunctionContributor.Body, false, false, false, "v", null);

    [TestMethod]
    public void The_function_the_package_creates_is_present_and_none_is_missing()
    {
        Assert.IsInstanceOfType<CatalogFinding.Present>(PgFunctionCatalog.Compare(Created));
        Assert.IsInstanceOfType<CatalogFinding.Missing>(PgFunctionCatalog.Compare(null));
    }

    /// <summary>
    /// A function of the name with anything else that changes what it does is another function,
    /// and the probe says which facet differs: another body above all, which is how a function
    /// another package or a hand created under this name would look.
    /// </summary>
    [TestMethod]
    [DataRow("kind", "procedure")]
    [DataRow("returns", "void")]
    [DataRow("language", "sql")]
    [DataRow("body", "BEGIN RETURN OLD; END")]
    [DataRow("returns a set", "yes")]
    [DataRow("strict", "yes")]
    [DataRow("security", "definer")]
    [DataRow("volatility", "stable")]
    [DataRow("settings", "search_path=public")]
    public void A_function_of_the_name_that_differs_in_one_facet_is_different_with_the_facet_named(string facet, string found)
    {
        var held = facet switch
        {
            "kind"          => Created with { Kind = "p" },
            "returns"       => Created with { Returns = "void" },
            "language"      => Created with { Language = "sql" },
            "body"          => Created with { Body = "BEGIN RETURN OLD; END" },
            "returns a set" => Created with { ReturnsASet = true },
            "strict"        => Created with { Strict = true },
            "security"      => Created with { SecurityDefiner = true },
            "volatility"    => Created with { Volatility = "s" },
            "settings"      => Created with { Settings = "search_path=public" },
            _               => throw new ArgumentOutOfRangeException(nameof(facet)),
        };

        var different = (CatalogFinding.Different)PgFunctionCatalog.Compare(held);
        Assert.AreEqual(facet, different.Facets.Single().Facet);
        Assert.AreEqual(found, different.Facets.Single().Found);
    }
}
