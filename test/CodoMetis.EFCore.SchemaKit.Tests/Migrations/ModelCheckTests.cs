using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>A finding of a package's own, as a package derives one: an id of its own range, and its details by name.</summary>
internal sealed record TableFinding(string Table, string Object) : SchemaDiagnostic(TableFinding.DiagnosticId)
{
    public const string DiagnosticId = "TEST1001";

    public override string Message => $"{Id}: {Object} is not wanted on '{Table}'.";

    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
    };
}

/// <summary>A finding that has a place for the object and the table it is said of: null in place of itself where <paramref name="Lost" /> says so.</summary>
internal sealed record SaidFinding(string Table, string Object, string Under = SaidFinding.DiagnosticId, bool Lost = false) : SchemaDiagnostic(DiagnosticId)
{
    public const string DiagnosticId = "TEST1002";

    public override string Message => $"{Id}: {Object} is not wanted on '{Table}'.";

    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
    };

    protected internal override SchemaDiagnostic SaidOf(string declaredObject, string table)
        => Lost ? null! : Under == Id ? this with { Object = declaredObject, Table = table } : new FindingUnder(Under);
}

/// <summary>Two types on two tables of one name in two schemas, each with an object of one name over two columns, and a third without a schema.</summary>
internal sealed class OneNameInTwoSchemas : IPlanModel
{
    public static void Build(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Animal>().ToTable("Cust", "s").Metadata.Declare([Over("ux")]);
        modelBuilder.Entity<Thing>().ToTable("Cust", "t").Metadata.Declare([Over("ux")]);
        modelBuilder.Entity<Dog>().HasBaseType((Type?)null).ToTable("Dogs").Metadata.Declare([Over("ux_dog")]);
    }

    private static TestGuard Over(string name) => new TestGuard.Unique([new GuardKey("Id"), new GuardKey("Name")]) { Name = name };
}

/// <summary>A finding under an id it should not have, for the refusal of the base class.</summary>
internal sealed record FindingUnder(string Under) : SchemaDiagnostic(Under)
{
    public override string Message => $"{Id}: a finding.";

    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// A contributor's check of the context's own model as a whole (#400, #411): asked once, with
/// every object of its owner as the planner lands it and the relational model, where the kernel
/// holds that model to its own rules (<c>DeclaredObjects.RequireSound</c>), so by the planner on
/// either side of a diff and by the verifier; never of a snapshot. Its findings arrive in the one
/// <see cref="SchemaValidationException" /> beside the kernel's. With the sample contract, which
/// is written against the public contract alone, on every provider.
/// </summary>
[TestClass]
public sealed class ModelCheckTests
{
    private static TestGuardContributor Guards(DbContext context)
        => (TestGuardContributor)context.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;

    private static IRelationalModel Model(DbContext context) => SchemaOperationPlannerTests.Model(context);

    /// <summary>A finding for each object on its table: what a check that refuses everything answers.</summary>
    private static IEnumerable<SchemaDiagnostic> EveryObject(SchemaCheck<TestGuard, TestGuardDescriptor> model)
        => model.Objects.Select(item => new TableFinding(item.Table!.Name, item.Description));

    /// <summary>
    /// What a contributor finds is refused at the diff, on either side of it, in the one exception
    /// beside the kernel's findings: behind a name taken twice (<c>SK1001</c>), in the order of the
    /// model, every finding at once.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_contributors_findings_are_refused_beside_the_kernels_on_either_side_of_a_diff(Provider provider)
    {
        using var context = SchemaOperationPlannerTests.Context<ClaimModels.OneNameOnTwoTables>(provider);
        Guards(context).CheckOverride = EveryObject;
        var differ = context.GetService<IMigrationsModelDiffer>();

        var up = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(null, Model(context)));
        var down = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(Model(context), null));

        CollectionAssert.AreEqual(
            new[] { "SK1001", "TEST1001 Thing Test.Guard unique 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing", "TEST1001 Animal Test.Guard unique 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal" },
            up.Diagnostics.Select(finding => finding is TableFinding own ? $"{own.Id} {own.Table} {own.Object}" : finding.Id).ToList(),
            up.Message);
        Assert.AreEqual(up.Message, down.Message);
        StringAssert.StartsWith(up.Message, "The model declares 3 things that are refused:");
    }

    /// <summary>
    /// The check is asked once for a contributor, with every object of its owner in the order of
    /// the model, each with its declaration as stored, its descriptor, the relational table it
    /// landed on and the words a finding names it by; and with the context's own relational
    /// model, the one that holds EF Core's keys and indexes of those tables.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_check_is_handed_every_object_of_its_owner_and_the_relational_model(Provider provider)
    {
        using var context = SchemaOperationPlannerTests.Context<ClaimModels.TwoNamesThatDifferInCase>(provider);
        var guards = Guards(context);
        guards.CheckOverride = _ => [];
        var model = Model(context);

        // Two names that differ in case are refused as names that may be one where the dialect
        // does not decide them, and taken where it does: either way the check is asked.
        try
        {
            _ = context.GetService<IMigrationsModelDiffer>().GetDifferences(null, model);
        }
        catch (SchemaValidationException)
        {
        }

        var check = guards.Checked.Single();
        Assert.AreSame(model, check.Model);
        CollectionAssert.AreEqual(
            new[] { "Test.Guard unique 'UX_SHARED' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing", "Test.Guard unique 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal" },
            check.Objects.Select(item => item.Description).ToList());

        foreach (var item in check.Objects)
        {
            Assert.AreSame(model.FindTable(item.Table!.Name, item.Table.Schema), item.Table, "The table is the relational model's own.");
            Assert.AreEqual(item.Descriptor.Table.Name.Name, item.Table.Name, "The table is the one the object was resolved in.");
            Assert.IsInstanceOfType<TestGuard.Unique>(item.Declaration);
            Assert.AreEqual(item.Description, item.ToString());
        }

        // A contributor with no object in the model is not asked.
        Assert.IsEmpty(((TestDomainContributor)context.GetService<SchemaContributorRegistry>().Find("Test.Domain")!).Checked);
    }

    /// <summary>A declaration on the root of a TPC hierarchy is one object in each table it lands on, and the check is handed each.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_check_is_handed_an_object_for_each_table_a_declaration_lands_on(Provider provider)
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.OnTheRootOfTpc>(provider);
        var guards = Guards(context);

        _ = context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Model(context));

        CollectionAssert.AreEquivalent(
            new[] { "Cars", "Roadsters", "Trucks" },
            guards.Checked.Single().Objects.Select(item => item.Table!.Name).ToList());
    }

    /// <summary>A contributor of the model is handed its objects in no table.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_contributor_of_the_model_is_handed_its_objects_in_no_table(Provider provider)
    {
        using var context = SchemaOperationPlannerTests.Context<ClaimModels.ADomainBesideATable>(provider);
        var domains = (TestDomainContributor)context.GetService<SchemaContributorRegistry>().Find("Test.Domain")!;

        _ = context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Model(context));

        var item = domains.Checked.Single().Objects.Single();
        Assert.IsNull(item.Table);
        StringAssert.EndsWith(item.Description, " of the model");
    }

    /// <summary>
    /// Only the context's own model is checked. A snapshot that holds what the check refuses is
    /// read on either side of a diff, and the check is asked of the context's own model alone,
    /// with its objects and not the snapshot's.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_is_never_checked(Provider provider)
    {
        using var before = SchemaOperationPlannerTests.Context<ClaimModels.TwoNamesThatDifferInCase>(provider);
        using var now = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(provider);
        var guards = Guards(now);
        guards.CheckOverride = model => model.Objects.Where(item => item.Declaration is TestGuard { Name: "ux_shared" or "UX_SHARED" }).Select(item => new TableFinding(item.Table!.Name, item.Description));
        var differ = now.GetService<IMigrationsModelDiffer>();
        var snapshot = Model(before);

        _ = differ.GetDifferences(snapshot, Model(now));
        _ = differ.GetDifferences(Model(now), snapshot);

        Assert.HasCount(2, guards.Checked);
        Assert.IsTrue(guards.Checked.TrueForAll(check => ReferenceEquals(check.Model, Model(now))));
        Assert.IsFalse(guards.Checked.SelectMany(check => check.Objects).Any(item => item.Declaration is TestGuard { Name: "ux_shared" or "UX_SHARED" }));
    }

    /// <summary>The verifier asks the check before it reads a database, as the planner does.</summary>
    [TestMethod]
    public void The_verifier_refuses_what_the_check_finds_before_it_reads_a_database()
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(Provider.Sqlite);
        Guards(context).CheckOverride = EveryObject;

        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult());
        Assert.IsTrue(refused.Diagnostics.All(finding => finding is TableFinding));
        Assert.AreEqual(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }

    /// <summary>
    /// What the base class holds an answer to: a list, of findings, none with an id of the
    /// kernel's blocks, <c>SK1xxx</c>, <c>SK2xxx</c> and <c>SK9xxx</c>, in any case, with the
    /// contributor named. A reader that routes by id would take such a finding for the kernel's.
    /// </summary>
    [TestMethod]
    [DataRow("SK1001")]
    [DataRow("SK1003")]
    [DataRow("SK2001")]
    [DataRow("SK9001")]
    [DataRow("sk1001")]
    [DataRow("Sk2016")]
    public void A_finding_under_an_id_of_SchemaKits_own_is_refused(string id)
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>();
        Guards(context).CheckOverride = _ => [new FindingUnder(id)];

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Model(context)));
        StringAssert.Contains(refused.Message, $"'{typeof(TestGuardContributor).FullName}' answered a finding with the id '{id}', which is in a range of SchemaKit's own");
    }

    /// <summary>
    /// The other way a contributor says what is against an object: attached to a part of its
    /// statement (#545). Of the own model it is one finding, on either side of a diff, however many
    /// parts carry it; of a snapshot it is none, so the migration that takes the object out is
    /// scaffolded with its way back.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_finding_attached_to_a_statement_is_of_the_own_model_alone(Provider provider)
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>(provider);
        var snapshot = SchemaOperationPlannerTests.Snapshot(context);
        Guards(context).AgainstAColumn = new TableFinding("t", "o");
        var differ = context.GetService<IMigrationsModelDiffer>();
        foreach (var diff in new Func<object>[] { () => differ.GetDifferences(null, Model(context)), () => differ.GetDifferences(Model(context), null) })
            Assert.AreEqual("TEST1001", Assert.ThrowsExactly<SchemaValidationException>(diff).Diagnostics.Single().Id);

        using var bare = SchemaOperationPlannerTests.Context<PlanModels.Bare>(provider);
        Guards(bare).AgainstAColumn = new TableFinding("t", "o");
        Assert.HasCount(1, bare.GetService<IMigrationsModelDiffer>().GetDifferences(snapshot, Model(bare)));
        Assert.HasCount(1, bare.GetService<IMigrationsModelDiffer>().GetDifferences(Model(bare), snapshot));
    }

    private static IReadOnlyList<SchemaDiagnostic> Findings<TModel>(Provider provider, Action<DbContext> attach, Action<IServiceCollection>? more = null) where TModel : IPlanModel
    {
        using var context = SchemaOperationPlannerTests.Context<TModel>(provider, more);
        attach(context);
        return Assert.ThrowsExactly<SchemaValidationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Model(context))).Diagnostics;
    }

    /// <summary>
    /// A finding on a part of a statement is made where nobody knows whose the part is, and is said
    /// of each object whose statement has it (#652): once for each, however often its statements write
    /// the part, with the object as every finding calls one and its table with the schema the model
    /// states. Two objects with one mistake were one finding, of no object.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_finding_is_said_of_each_object_whose_statement_carries_it(Provider provider)
        => CollectionAssert.AreEquivalent(
            new[]
            {
                "s.Cust: Test.Guard unique 's.ux' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal",
                "t.Cust: Test.Guard unique 't.ux' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing",
                "Dogs: Test.Guard unique 'ux_dog' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Dog",
            },
            Findings<OneNameInTwoSchemas>(provider, context => (Guards(context).AgainstAColumn, Guards(context).InTwoStatements) = (new SaidFinding("", ""), true))
                .Select(finding => $"{finding.Details["table"]}: {finding.Details["object"]}").ToList());

    /// <summary>One declaration that lands in three tables of a hierarchy is three objects, each on its own table.</summary>
    [TestMethod]
    public void A_finding_of_a_declaration_on_a_hierarchy_is_said_of_each_table()
    {
        var findings = Findings<PlanModels.OnTheRootOfTpc>(Provider.Npgsql, context => Guards(context).AgainstAColumn = new SaidFinding("", ""));

        CollectionAssert.AreEquivalent(
            new[]
            {
                "Cars: Test.Guard unique 'ux_plate_Cars' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Vehicle",
                "Roadsters: Test.Guard unique 'ux_plate_Roadsters' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Vehicle",
                "Trucks: Test.Guard unique 'ux_plate_Trucks' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Vehicle",
            },
            findings.Select(finding => $"{finding.Details["table"]}: {finding.Details["object"]}").ToList());
    }

    /// <summary>A kind that does not take the object is reported as it was made, once for each object: a package that never heard of the member loses no finding.</summary>
    [TestMethod]
    public void A_finding_that_takes_no_object_is_reported_unchanged_once_for_each()
    {
        var made = new TableFinding("t", "o");
        CollectionAssert.AreEqual(new[] { made, made, made }, Findings<OneNameInTwoSchemas>(Provider.Npgsql, context => Guards(context).AgainstAColumn = made).ToList());
    }

    /// <summary>An object of the model is on no table, and the table said is empty.</summary>
    [TestMethod]
    public void A_finding_of_an_object_of_the_model_is_said_of_no_table()
    {
        var finding = Findings<FrenchCollation>(
            Provider.Npgsql,
            context => ((TestModelObjectContributor)context.GetService<SchemaContributorRegistry>().Find("Test.Model")!).AgainstALocale = new SaidFinding("nowhere", ""),
            services => services.AddSchemaContributor<TestModelObjectContributor>()).Single();

        Assert.AreEqual(("", "Test.Model collation 'fr' of the model"), (finding.Details["table"], finding.Details["object"]));
    }

    private sealed class FrenchCollation : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare([new TestModelObject.Collation("fr-FR") { Name = "fr" }]);
        }
    }

    /// <summary>What a finding answers for itself is held to what every finding is held to: there is one, and its id is no one of SchemaKit's own.</summary>
    [TestMethod]
    public void A_finding_that_answers_nothing_or_an_id_of_SchemaKits_own_is_refused()
    {
        foreach (var (made, says) in new[] { (new SaidFinding("", "", Lost: true), "SaidFinding'.SaidOf returned null"), (new SaidFinding("", "", Under: "SK1001"), "answered a finding with the id 'SK1001'") })
        {
            using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>();
            Guards(context).AgainstAColumn = made;
            StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Model(context))).Message, says);
        }
    }

    /// <summary>
    /// A finding is found in the statement (<c>DeclaredObjects.Written</c>), so one on a fragment the
    /// create leaves out is heard by nobody: whoever leaves a value out hands its finding on. A
    /// record of what the guide warns of (#628); the control is the same finding on a column.
    /// </summary>
    [TestMethod]
    public void A_finding_on_a_part_the_create_leaves_out_is_not_reported()
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>();
        var differ = context.GetService<IMigrationsModelDiffer>();

        Guards(context).AgainstWhatIsLeftOut = new TableFinding("t", "o");
        Assert.HasCount(2, differ.GetDifferences(null, Model(context)));

        Guards(context).AgainstAColumn = new TableFinding("t", "o");
        Assert.HasCount(1, Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(null, Model(context))).Diagnostics);
    }

    /// <summary>An id of SchemaKit's own is no package's to use on that way either.</summary>
    [TestMethod, DataRow("SK1010"), DataRow("sk2001"), DataRow("SK9001")]
    public void A_finding_attached_under_an_id_of_SchemaKits_own_is_refused(string id)
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>();
        Guards(context).AgainstAColumn = new FindingUnder(id);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Model(context)));
        StringAssert.Contains(refused.Message, $"'{typeof(TestGuardContributor).FullName}' answered a finding with the id '{id}', which is in a range of SchemaKit's own");
    }

    /// <summary>
    /// An id of a package's own block, or of a prefix of its own, is taken: the kernel does not
    /// say which package has which block, since it names no provider. An empty or blank id cannot
    /// be made at all.
    /// </summary>
    [TestMethod]
    [DataRow("SK3001")]
    [DataRow("SK4999")]
    [DataRow("SK8999")]
    [DataRow("PROBE1001")]
    [DataRow("SKX1001")]
    public void A_finding_under_an_id_of_a_package_block_or_prefix_is_taken(string id)
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>();
        Guards(context).CheckOverride = _ => [new FindingUnder(id)];

        Assert.AreEqual(id, Assert.ThrowsExactly<SchemaValidationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Model(context))).Diagnostics.Single().Id);

        Assert.ThrowsExactly<ArgumentException>(() => new FindingUnder(""));
        Assert.ThrowsExactly<ArgumentException>(() => new FindingUnder("  "));
    }

    [TestMethod]
    public void An_answer_that_is_null_or_holds_a_null_is_refused_and_an_empty_one_is_taken()
    {
        using var context = SchemaOperationPlannerTests.Context<PlanModels.Guarded>();
        var guards = Guards(context);
        var differ = context.GetService<IMigrationsModelDiffer>();

        guards.CheckOverride = _ => null!;
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(null, Model(context))).Message, ".Check returned null");

        guards.CheckOverride = _ => [null!];
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(null, Model(context))).Message, "answered a null among its findings");

        guards.CheckOverride = _ => [];
        Assert.IsNotEmpty(differ.GetDifferences(null, Model(context)));
    }
}
