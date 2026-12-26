using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

public static class FindingModels
{
    private static TestRoutine Routine(string name, params string[] needs) => new([.. needs]) { Name = name };

    private static TestGuard Name(string name) => new TestGuard.Unique([new GuardKey("Name")]) { Name = name };

    /// <summary>One mistake of each kind there is a finding for, none of which has to do with another.</summary>
    public sealed class OneOfEach : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");

            // SK1009, SK1007, SK1008: read, and no objects.
            modelBuilder.Entity<Parcel>().HasAnnotation(OldGuardReader.Name, "Code");
            modelBuilder.Entity<Animal>();
            modelBuilder.Entity<Dog>().Metadata.Declare([new LooseGuard("Name") { Name = "lx_dog" }]);
            modelBuilder.Entity<Workshop>().ToView("Workshops").Metadata.Declare([new LooseGuard("Id") { Name = "lx_workshop" }]);

            // SK1003 and SK1004.
            modelBuilder.Model.Declare([ModelDeclarationModels.Touch with { Schema = null }, ModelDeclarationModels.Touch with { Schema = "app" }]);
            modelBuilder.Model.Declare([ModelDeclarationModels.Touch with { Name = "over" }, ModelDeclarationModels.Touch with { Name = "over", Arguments = ["text"] }]);

            // SK1001, between two objects of the model under two owners' statements for one relation.
            modelBuilder.Entity<Thing>().ToTable("Thing");
            modelBuilder.Model.Declare([ModelDeclarationModels.Touch with { Schema = null, Name = "Thing" }]);

            // SK1005 and SK1006.
            modelBuilder.Model.Declare([Routine("saw", "Test.Routine:vise"), Routine("left", "Test.Routine:right"), Routine("right", "Test.Routine:left")]);
        }
    }

    /// <summary>Two unnamed declarations that differ in what the object does not have: two keys and one object, in each table of the hierarchy.</summary>
    public sealed class TwiceOnTheRootOfTpc : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Vehicle>().UseTpcMappingStrategy().Property(v => v.Id).ValueGeneratedNever();
            modelBuilder.Entity<Car>().ToTable("Cars");
            modelBuilder.Entity<Roadster>().ToTable("Roadsters");
            modelBuilder.Entity<Truck>().ToTable("Trucks");
            modelBuilder.Entity<Vehicle>().Metadata.Declare(
                [new TestGuard.Unique([new GuardKey("Plate")]), (TestGuard)new TestGuard.Unique([new GuardKey("Plate")]) { FillFactor = 70 }]);
        }
    }

    /// <summary>The same on one type, whose name the two claim in one schema.</summary>
    public sealed class TwiceOnOneType : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Thing>().Metadata.Declare(
                [new TestGuard.Unique([new GuardKey("Name")]), (TestGuard)new TestGuard.Unique([new GuardKey("Name")]) { FillFactor = 70 }]);
    }

    /// <summary>The same pair on two types.</summary>
    public sealed class TwiceOnEachOfTwoTypes : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            TwiceOnOneType.Build(modelBuilder);
            modelBuilder.Entity<Animal>().Metadata.Declare(
                [new TestGuard.Unique([new GuardKey("Name")]), (TestGuard)new TestGuard.Unique([new GuardKey("Name")]) { FillFactor = 70 }]);
        }
    }

    public sealed class ThreeOverloads : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare([ModelDeclarationModels.Touch, ModelDeclarationModels.Touch with { Arguments = ["text"] }, ModelDeclarationModels.Touch with { Arguments = [] }]);
        }
    }

    /// <summary>Two routines of one name in one schema that each call themselves, and differ in what else they need.</summary>
    public sealed class TwoOfOneNameThatCallThemselves : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare(
            [
                new TestType([]) { Name = "plank" },
                Routine("saw", "Test.Routine:saw"),
                Routine("saw", "Test.Routine:saw", "Test.Type:plank") with { Schema = "app" },
            ]);
        }
    }

    /// <summary>Two circles, and a routine that needs a member of the first and is in none.</summary>
    public sealed class TwoCirclesAndOneThatWaits : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare(
            [
                Routine("a", "Test.Routine:b"), Routine("b", "Test.Routine:c"), Routine("c", "Test.Routine:a"),
                Routine("x", "Test.Routine:y"), Routine("y", "Test.Routine:x"),
                Routine("waits", "Test.Routine:a"),
            ]);
        }
    }

    /// <summary>Two routines that need one that is not declared, and one of them a second.</summary>
    public sealed class TwoThatNeedOne : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare([Routine("saw", "Test.Routine:vise", "Test.Type:plank"), Routine("drill", "Test.Routine:vise")]);
        }
    }

    /// <summary>
    /// A guard refused in reading beside a sound one of its owner, a routine that needs an object
    /// of that owner and one of another, and a report in a schema nothing is in.
    /// </summary>
    public sealed class BesideWhatWasRefused : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>();
            modelBuilder.Entity<Dog>().Metadata.Declare([Name("ux_dog")]);
            Rest(modelBuilder);
        }

        public static void Rest(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Metadata.Declare([Name("ux_name")]);
            modelBuilder.Model.Declare([Routine("saw", "Test.Guard:ux_dog", "Test.Routine:vise")]);
            modelBuilder.Model.Declare([new TestReport(["schema:depot"]) { Name = "report" }]);
        }
    }

    /// <summary>The control: the same without the guard that is refused.</summary>
    public sealed class BesideNothingRefused : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => BesideWhatWasRefused.Rest(modelBuilder);
    }

    /// <summary>Two objects that read one column whose name is longer than the model says the database keeps.</summary>
    public sealed class ALongColumn : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Model.SetMaxIdentifierLength(30);
            modelBuilder.Entity<Thing>().Property(x => x.Name).HasColumnName("a_column_of_31_letters_with_bits");
            modelBuilder.Entity<Thing>().Metadata.Declare([Name("ux_a"), Name("ux_b")]);
        }
    }

    /// <summary>An entity split over two tables of one name in two schemas, and a third in the default one, with an object over a column of each.</summary>
    public sealed class AcrossTwoSchemas : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");
            modelBuilder.Entity<Parcel>(parcel =>
            {
                parcel.ToTable("a", "s");
                parcel.SplitToTable("a", "t", rest => rest.Property(x => x.Weight));
                parcel.SplitToTable("Rest", rest => rest.Property(x => x.Note));
            });
            modelBuilder.Entity<Parcel>().Metadata.Declare([(TestGuard)new TestGuard.Unique([new GuardKey("Code"), new GuardKey("Weight")]) { Name = "ux_code_weight" }]);
        }
    }

    public sealed class Shelf
    {
        public int Id { get; set; }
    }

    public sealed class Boxed<T>
    {
        public int Id { get; set; }
    }

    public sealed class Address
    {
        public string City { get; set; } = "";
    }

    public sealed class Seal
    {
        public string Text { get; set; } = "";
    }

    public sealed class Depot
    {
        public int Id { get; set; }
        public Address Home { get; set; } = new();
        public Address Yard { get; set; } = new();
        public Seal Seal { get; set; } = new();
    }

    /// <summary>
    /// An entity type of every shape EF Core has a name for, each with an earlier package's
    /// annotation: a nested class and a generic one, two of one shared class, one without a class of
    /// its own, and owned types, one of its class and two of one.
    /// </summary>
    public sealed class EveryShape : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            foreach (var type in Shapes(modelBuilder)) type.SetAnnotation(OldGuardReader.Name, "Id");
        }

        public static List<IMutableEntityType> Shapes(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Entity<Shelf>();
            modelBuilder.Entity<Boxed<int>>().ToTable("boxed");
            modelBuilder.SharedTypeEntity<Animal>("Shop.Lost");
            modelBuilder.SharedTypeEntity<Animal>("Shop.Found");
            modelBuilder.Entity("Shop.Ghost", ghost => { ghost.Property<int>("Id"); ghost.HasKey("Id"); });
            modelBuilder.Entity<Depot>(depot =>
            {
                depot.OwnsOne(x => x.Home);
                depot.OwnsOne(x => x.Yard);
                depot.OwnsOne(x => x.Seal);
            });
            return [.. modelBuilder.Model.GetEntityTypes()];
        }
    }

    /// <summary>The same entity types, each with a declared object that needs one the model does not have. Two owned types share their owner's table, so each has a name of its own.</summary>
    public sealed class AnObjectOnEveryShape : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            foreach (var (number, type) in EveryShape.Shapes(modelBuilder).Index())
                type.Declare([(TestGuard)new TestGuard.Trigger(new[] { "Id", "City", "Text" }.First(name => type.FindProperty(name) is not null)) { Name = $"tr_{number}", Calls = "gone" }]);
        }
    }

    /// <summary>Two annotations of 5.x on one type and one on another.</summary>
    public sealed class ThreeOldAnnotations : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>()
                .HasAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["Name"],"unique":true}]""")
                .HasAnnotation("CustomExclusion:Constraints", """[{"elements":[]}]""");
            modelBuilder.Entity<Thing>().HasAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["Name"],"unique":true}]""");
        }
    }
}

/// <summary>
/// What the kernel refuses of the context's own model is a finding with an id (#44): each arrives
/// in the one <see cref="SchemaValidationException" />, with every other, on either side of a diff
/// and through the verifier, and none is a consequence of another. The ids and the names of the
/// details are permanent once they ship, so they are written out here.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ModelFindingTests
{
    private const string Nowhere = "Host=127.0.0.1;Port=1;Database=nowhere;Timeout=1";

    private static Planned<TModel> Context<TModel>(Provider provider = Provider.Npgsql, Action<IServiceCollection>? more = null) where TModel : IPlanModel
        => SchemaOperationPlannerTests.Context<TModel>(provider, more ?? Everything, provider == Provider.Npgsql ? Nowhere : null);

    private static void Everything(IServiceCollection services) => services
        .AddSchemaContributor<TestRoutineContributor>().AddSchemaContributor<TestTypeContributor>()
        .AddSchemaContributor<TestModelObjectContributor>().AddSchemaContributor<TestReportContributor>()
        .AddLegacyDeclarationReader<OldGuardReader>();

    private static IRelationalModel Own(DbContext context) => SchemaOperationPlannerTests.Model(context);

    /// <summary>The findings of the context's own model, which are the same on either side of a diff and to the verifier, before a connection is opened.</summary>
    private static async Task<IReadOnlyList<SchemaDiagnostic>> Findings(DbContext context)
    {
        using var bare = Context<ModelDeclarationModels.Bare>();
        var differ = context.GetService<IMigrationsModelDiffer>();

        var up = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(Own(bare), Own(context))).Diagnostics;
        foreach (var (diff, side) in new (Action, string)[]
                 {
                     (() => differ.GetDifferences(null, Own(context)), "from nothing"),
                     (() => differ.GetDifferences(Own(context), Own(bare)), "Down"),
                     (() => differ.HasDifferences(Own(bare), Own(context)), "asked whether it differs"),
                 })
            CollectionAssert.AreEqual(up.ToList(), Assert.ThrowsExactly<SchemaValidationException>(diff, side).Diagnostics.ToList(), side);

        CollectionAssert.AreEqual(
            up.ToList(), (await Assert.ThrowsExactlyAsync<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync())).Diagnostics.ToList(), "the verifier");
        Assert.AreEqual(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);

        // What a consumer catches today goes on being caught.
        Assert.IsInstanceOfType<InvalidOperationException>(Assert.Throws<InvalidOperationException>(() => differ.GetDifferences(null, Own(context))));
        return up;
    }

    private static async Task Is<TKind>(DbContext context, string id, params (string Name, string Value)[] details) where TKind : SchemaDiagnostic
    {
        using (context)
        {
            var finding = (await Findings(context)).Single();
            Assert.IsInstanceOfType<TKind>(finding);
            Assert.AreEqual(id, finding.Id);
            Assert.AreEqual(id, typeof(TKind).GetField("DiagnosticId")!.GetValue(null));
            StringAssert.StartsWith(finding.Message, $"{id}: ");
            Assert.AreEqual(
                string.Join("\n", details.Select(d => $"{d.Name} = {d.Value}")),
                string.Join("\n", finding.Details.Select(d => $"{d.Key} = {d.Value}")));
        }
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public Task An_object_declared_twice_is_SK1003(Provider provider)
        => Is<SchemaDiagnostic.DeclaredTwice>(Context<ModelDeclarationModels.TwiceBySchema>(provider), "SK1003",
            ("name", "app.touch"),
            ("first", """Test.Model function {"schema":"app","name":"touch","signature":["integer"]} of the model"""),
            ("second", """Test.Model function {"name":"touch","signature":["integer"]} of the model"""));

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public Task Two_objects_of_the_model_under_one_name_are_SK1004(Provider provider)
        => Is<SchemaDiagnostic.OneNameForTwoObjects>(Context<ModelDeclarationModels.Overloads>(provider), "SK1004",
            ("name", "audit.touch"),
            ("owner", "Test.Model"),
            ("first", """Test.Model function {"schema":"audit","name":"touch","signature":["text"]} of the model"""),
            ("second", """Test.Model function {"schema":"audit","name":"touch","signature":["integer"]} of the model"""));

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task What_the_model_does_not_have_is_SK1005(Provider provider)
    {
        await Is<SchemaDiagnostic.MissingDependency>(Context<NeedyModels.CallsARoutineOfAnotherSchema>(provider), "SK1005",
            ("kind", "Test.Routine"), ("name", "billing.saw"), ("neededBy", "Test.Guard trigger 'tr_lock' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Workshop"));
        await Is<SchemaDiagnostic.MissingDependency>(Context<BaseObjectModels.OnAMissingSequence>(provider), "SK1005",
            ("kind", "sequence"), ("name", "a.numbers"), ("neededBy", "Test.Report report 'report' of the model"));
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task What_no_order_creates_is_SK1006(Provider provider)
    {
        await Is<SchemaDiagnostic.NoCreationOrder>(Context<NeedyModels.ATypeThatNeedsARoutine>(provider), "SK1006",
            ("objects", "Test.Type type 'plank' of the model; Test.Routine routine 'saw' of the model"));

        using var circle = Context<NeedyModels.ACircle>(provider);
        var finding = (SchemaDiagnostic.NoCreationOrder)(await Findings(circle)).Single();
        CollectionAssert.AreEquivalent(new[] { "Test.Routine routine 'saw' of the model", "Test.Routine routine 'vise' of the model" }, finding.Objects.ToList());
        StringAssert.Contains(finding.Message, "need each other in a circle");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task What_belongs_on_the_base_type_is_SK1007(Provider provider)
    {
        await Is<SchemaDiagnostic.BelongsToBaseType>(Context<PlanModels.OnADerivedTypeOfASharedTable>(provider), "SK1007",
            ("entityType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Dog"), ("declaration", "Test.Guard unique 'ux_animal'"), ("baseType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal"));
        await Is<SchemaDiagnostic.BelongsToBaseType>(Context<PlanModels.OnAnInheritedColumnOfATypeWithItsOwnTable>(provider), "SK1007",
            ("entityType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Dog"), ("declaration", "Test.Guard unique 'ux_dog_name'"), ("baseType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal"));
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task A_declaration_without_one_table_is_SK1008(Provider provider)
    {
        await Is<SchemaDiagnostic.NoSingleTable>(Context<PlanModels.OnATypeWithoutATable>(provider), "SK1008",
            ("entityType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal"), ("declaration", "Test.Guard unique 'ux_animal'"), ("tables", ""));
        await Is<SchemaDiagnostic.NoSingleTable>(Context<PlanModels.AcrossTheTablesOfASplitEntity>(provider), "SK1008",
            ("entityType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Parcel"), ("declaration", "Test.Guard unique 'ux_code_weight'"), ("tables", "Parcels; ParcelDetails"));

        // Two tables of one name are told apart by their schema, and one that is in the model's default schema has it (#653).
        await Is<SchemaDiagnostic.NoSingleTable>(Context<FindingModels.AcrossTwoSchemas>(provider), "SK1008",
            ("entityType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Parcel"), ("declaration", "Test.Guard unique 'ux_code_weight'"), ("tables", "s.a; app.Rest; t.a"));
        using var context = Context<FindingModels.AcrossTwoSchemas>(provider);
        var message = (await Findings(context)).Single().Message;
        StringAssert.Contains(message, " and CodoMetis.EFCore.SchemaKit.Tests.Migrations.Parcel is split over the tables s.a, app.Rest, t.a");
        StringAssert.EndsWith(message, " The path 'Weight' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Parcel has no column in the table 's.a'.");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public Task An_earlier_packages_annotation_is_SK1009(Provider provider)
        => Is<SchemaDiagnostic.LegacyAnnotation>(Context<LegacyModels.InTheOldFormat>(provider), "SK1009", ("entityType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal"), ("annotation", "Old:Guard"));

    /// <summary>One name in two objects' statements is one finding with both, and it is counted against the limit the model states.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public Task A_name_the_database_does_not_keep_is_SK1010(Provider provider)
        => Is<SchemaDiagnostic.NameTooLong>(Context<FindingModels.ALongColumn>(provider), "SK1010",
            ("name", "a_column_of_31_letters_with_bits"), ("length", "32"), ("limit", "30"), ("usedBy", "Test.Guard unique 'ux_a' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing; Test.Guard unique 'ux_b' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing"));

    /// <summary>
    /// A long in a document that is stored as a numeric: the query casts to <c>numeric(20,0)</c> and
    /// the snapshot keeps <c>numeric</c>, so each migration dropped the index and created it again (#553).
    /// The member's type is the one thing to fix, so it is one finding with every object that reads it.
    /// </summary>
    [TestMethod]
    public Task A_member_whose_type_the_snapshot_does_not_keep_is_SK1011()
        => Is<SchemaDiagnostic.JsonMemberTypeNotKept>(Leaving.Context(RefusalTableTests.Npgsql, m =>
            {
                m.Entity<Sheet>().ComplexProperty(x => x.Papers, p => { p.ToJson(); p.Ignore(x => x.Pages); p.Property(x => x.Count).HasColumnType("numeric"); });
                m.Entity<Sheet>().DeclarePostgres(pg => [pg.BTree(x => x.Papers.Count, name: "ix")]);
                m.Entity<Sheet>().DeclarePostgres(pg => [pg.BTree(x => x.A, where: x => x.Papers.Count > 1 && x.Papers.Count < 9, name: "ix_where")]);
            }), "SK1011",
            ("entityType", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sheet"), ("property", "Papers.Count"), ("storeType", "numeric(20,0)"), ("snapshotType", "numeric"), ("usedBy", "Pg.Index btree 'ix_where' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sheet; Pg.Index btree 'ix' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sheet"));

    /// <summary>The message names the objects that read the member, as <c>usedBy</c> does: they are where the type has to be the query's.</summary>
    [TestMethod]
    public async Task The_message_of_SK1011_names_the_objects_that_read_the_member()
    {
        using var context = Leaving.Context(RefusalTableTests.Npgsql, m =>
        {
            m.Entity<Sheet>().ComplexProperty(x => x.Papers, p => { p.ToJson(); p.Ignore(x => x.Pages); p.Property(x => x.Count).HasColumnType("numeric"); });
            m.Entity<Sheet>().DeclarePostgres(pg => [pg.BTree(x => x.Papers.Count, name: "ix")]);
            m.Entity<Sheet>().DeclarePostgres(pg => [pg.BTree(x => x.A, where: x => x.Papers.Count > 1 && x.Papers.Count < 9, name: "ix_where")]);
        });

        StringAssert.EndsWith(
            (await Findings(context)).Single().Message,
            " State the type on the member, HasColumnType(\"numeric(20,0)\"). It is read by Pg.Index btree 'ix_where' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sheet; Pg.Index btree 'ix' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sheet.");
    }

    /// <summary>
    /// Two entity types of one short name, each with such a member, are two members to fix, and two
    /// findings: named and told apart by the short name, the two were one, and the second member was
    /// met in the next <c>migrations add</c>. The full name says which is whose (#675), also for two
    /// constraints of one name, which have no schema in it.
    /// </summary>
    [TestMethod]
    public async Task A_member_of_each_of_two_entity_types_of_one_short_name_is_two_findings_of_SK1011()
    {
        static string Said(IEnumerable<SchemaDiagnostic> findings)
            => string.Join("\n", findings.Select(finding => $"{finding.Id} " + string.Join(", ", finding.Details.Select(detail => $"{detail.Key}={detail.Value}"))));

        static void Accounts(ModelBuilder m)
        {
            m.Entity<Sales.Account>().ToTable("Account", "s").ComplexProperty(x => x.Terms, terms => { terms.ToJson(); terms.Property(x => x.Limit).HasPrecision(12, 0); });
            m.Entity<Purchasing.Account>().ToTable("Account", "t").ComplexProperty(x => x.Terms, terms => { terms.ToJson(); terms.Property(x => x.Limit).HasPrecision(12, 0); });
        }

        using var indexes = Leaving.Context(RefusalTableTests.Npgsql, m =>
        {
            Accounts(m);
            m.Entity<Sales.Account>().DeclarePostgres(pg => [pg.BTree(x => x.Terms.Limit, name: "ix")]);
            m.Entity<Purchasing.Account>().DeclarePostgres(pg => [pg.BTree(x => x.Terms.Limit, name: "ix")]);
        });
        Assert.AreEqual(
            """
            SK1011 entityType=CodoMetis.EFCore.SchemaKit.Tests.Migrations.Purchasing.Account, property=Terms.Limit, storeType=numeric(12,0), snapshotType=numeric(12), usedBy=Pg.Index btree 't.ix' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Purchasing.Account
            SK1011 entityType=CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales.Account, property=Terms.Limit, storeType=numeric(12,0), snapshotType=numeric(12), usedBy=Pg.Index btree 's.ix' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales.Account
            """,
            Said(await Findings(indexes)));

        using var constraints = Leaving.Context(RefusalTableTests.Npgsql, m =>
        {
            Accounts(m);
            m.Entity<Sales.Account>().DeclarePostgres(pg => [pg.Exclusion(pg.WithUncheckedOperator(x => x.Terms.Limit, "&&"), name: "ex")]);
            m.Entity<Purchasing.Account>().DeclarePostgres(pg => [pg.Exclusion(pg.WithUncheckedOperator(x => x.Terms.Limit, "&&"), name: "ex")]);
        });
        Assert.AreEqual(
            """
            SK1011 entityType=CodoMetis.EFCore.SchemaKit.Tests.Migrations.Purchasing.Account, property=Terms.Limit, storeType=numeric(12,0), snapshotType=numeric(12), usedBy=Pg.Exclusion gist 'ex' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Purchasing.Account
            SK1011 entityType=CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales.Account, property=Terms.Limit, storeType=numeric(12,0), snapshotType=numeric(12), usedBy=Pg.Exclusion gist 'ex' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales.Account
            """,
            Said(await Findings(constraints)));

        var messages = (await Findings(constraints)).Select(finding => finding.Message).ToList();
        StringAssert.Contains(messages[0], $" on {typeof(Purchasing.Account).FullName} names a member");
        StringAssert.Contains(messages[1], $" on {typeof(Sales.Account).FullName} names a member");
    }

    /// <summary>
    /// Every way to one of the four kinds that name an entity type, on two entity types of one short
    /// name (#675): the build of it on an account and on the type derived from it, and the type the
    /// finding is about.
    /// </summary>
    private static readonly Dictionary<string, (bool OnTheDerived, Action<EntityTypeBuilder, Func<EntityTypeBuilder>> Build)> OnEachAccount = new()
    {
        ["SK1007 DeclaredOnDerivedTypeOfSharedTable"] = (true, (_, savings) => savings().Metadata.Declare([On("Rate")])),
        ["SK1007 ReadsAnInheritedColumn"] = (true, (account, savings) =>
        {
            account.UseTptMappingStrategy();
            savings().ToTable("rates", account.Metadata.GetSchema()).Metadata.Declare([On("Holder")]);
        }),
        ["SK1008 DeclaredOnUnmappedType"] = (false, (account, _) =>
        {
            var schema = account.Metadata.GetSchema();
            account.ToTable((string?)null).ToView("ledger", schema).Metadata.Declare([On("Holder")]);
        }),
        ["SK1008 ReadsColumnsOfSeveralFragments"] = (false, (account, _) => Split(account).Metadata.Declare([On("Holder", "Limit")])),
        ["SK1008 HandWrittenSqlOnASplitEntity"] = (false, (account, _) => Split(account).DeclarePostgresUnchecked(
            [new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = "ix", Where = new Predicate(SqlTemplate.Raw("\"Id\" > 1")) }])),
        ["SK1009 LegacyAnnotationInTheModel"] = (false, (account, _) => account.HasAnnotation(OldGuardReader.Name, "Holder")),
        ["SK1011 JsonMemberTypeNotKept"] = (false, (account, _) => account.DeclarePostgresUnchecked(
            [new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Terms.Limit"))]) { Name = "ix" }])),
    };

    private static TestGuard On(params string[] columns) => new TestGuard.Unique([.. columns.Select(column => new GuardKey(column))]) { Name = "ux" };

    private static EntityTypeBuilder Split(EntityTypeBuilder account)
    {
        account.Property<int>("Limit");
        return account.SplitToTable("rest", account.Metadata.GetSchema(), rest => rest.Property("Limit"));
    }

    public static IEnumerable<object[]> WaysToAnEntityType => OnEachAccount.Keys.Select(way => new object[] { way });

    /// <summary>
    /// Each of them on both accounts is two findings, and each names its own by the full name, in its
    /// details and wherever its message names it, a description among them (#676).
    /// </summary>
    [TestMethod, DynamicData(nameof(WaysToAnEntityType))]
    public async Task A_finding_names_an_entity_type_by_its_full_name(string way)
    {
        var (onTheDerived, build) = OnEachAccount[way];
        using var context = Leaving.Context(RefusalTableTests.Npgsql, m =>
        {
            foreach (var (account, terms, savings, schema) in new[]
                     {
                         (typeof(Sales.Account), typeof(Sales.AccountTerms), typeof(Sales.Savings), "s"),
                         (typeof(Purchasing.Account), typeof(Purchasing.AccountTerms), typeof(Purchasing.Savings), "t"),
                     })
            {
                var entity = m.Entity(account).ToTable("ledger", schema);
                entity.ComplexProperty(terms, "Terms", document => { document.ToJson(); document.Property("Limit").HasPrecision(12, 0); });
                build(entity, () => m.Entity(savings));
            }
        });

        var findings = await Findings(context);
        string[] bases = [typeof(Purchasing.Account).FullName!, typeof(Sales.Account).FullName!];
        string[] abouts = onTheDerived ? [typeof(Purchasing.Savings).FullName!, typeof(Sales.Savings).FullName!] : bases;

        CollectionAssert.AreEqual(new[] { way[..6], way[..6] }, findings.Select(finding => finding.Id).ToList());
        CollectionAssert.AreEqual(abouts, findings.Select(finding => finding.Details["entityType"]).ToList());
        CollectionAssert.AreEqual(abouts, findings.Select(finding => (string)finding.GetType().GetProperty("EntityType")!.GetValue(finding)!).ToList());
        if (onTheDerived) CollectionAssert.AreEqual(bases, findings.Select(finding => finding.Details["baseType"]).ToList());

        foreach (var (finding, about, @base) in findings.Zip(abouts, bases))
        {
            StringAssert.Contains(finding.Message, about);
            if (onTheDerived) StringAssert.Contains(finding.Message, @base);

            var rest = finding.Message.Replace(about, "", StringComparison.Ordinal).Replace(@base, "", StringComparison.Ordinal);
            Assert.IsFalse(rest.Contains("Account", StringComparison.Ordinal) || rest.Contains("Savings", StringComparison.Ordinal), finding.Message);
        }
    }

    /// <summary>
    /// Two objects of one kind and one name on two entity types of one short name are two entries in
    /// each list of a finding (#676), where the second was not said: <c>usedBy</c> of <c>SK1010</c>,
    /// <c>neededBy</c> of <c>SK1005</c> and <c>objects</c> of <c>SK1006</c>, and the two of an <c>SK1001</c>
    /// tell the reader which is which.
    /// </summary>
    [TestMethod, DataRow("SK1010"), DataRow("SK1005"), DataRow("SK1006"), DataRow("SK1001")]
    public async Task Two_entity_types_of_one_short_name_are_two_in_every_list_of_objects(string id)
    {
        const string sales = "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales.Account", purchasing = "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Purchasing.Account";
        var name = new string('x', 70);

        var (list, expected) = id switch
        {
            "SK1010" => (
                ((SchemaDiagnostic.NameTooLong)await OnBoth("t", account => account.DeclarePostgresUnchecked(
                    [new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("Holder"), new ExclusionOperator("&&"))]) { Name = name }]))).UsedBy,
                new[] { $"Pg.Exclusion gist '{name}' on {purchasing}", $"Pg.Exclusion gist '{name}' on {sales}" }),
            "SK1005" => (
                ((SchemaDiagnostic.MissingDependency)await OnBoth("t", account => account.Metadata.Declare([Calls("vise")]))).NeededBy,
                [$"Test.Guard trigger 'tr' on {purchasing}", $"Test.Guard trigger 'tr' on {sales}"]),
            "SK1006" => (
                ((SchemaDiagnostic.NoCreationOrder)await OnBoth("t", account => account.Metadata.Declare([Calls("saw")]),
                    m => m.Model.Declare([new TestRoutine(["Test.Guard:s.ledger/tr", "Test.Guard:t.ledger/tr"]) { Name = "saw" }]))).Objects,
                ["Test.Routine routine 'public.saw' of the model", $"Test.Guard trigger 'tr' on {purchasing}", $"Test.Guard trigger 'tr' on {sales}"]),
            _ => (
                await OnBoth("s", account => account.Metadata.Declare([On("Holder")])) is SchemaDiagnostic.NameCollision collision ? (ValueList<string>)[collision.First, collision.Second] : [],
                [$"Test.Guard unique 's.ux' on {purchasing}", $"Test.Guard unique 's.ux' on {sales}"]),
        };
        CollectionAssert.AreEquivalent(expected, list.ToList(), string.Join("; ", list));

        static TestGuard Calls(string routine) => new TestGuard.Trigger("Holder") { Name = "tr", Calls = routine };

        async Task<SchemaDiagnostic> OnBoth(string schema, Action<EntityTypeBuilder> declare, Action<ModelBuilder>? more = null)
        {
            using var context = Leaving.Context(RefusalTableTests.Npgsql, m =>
            {
                declare(m.Entity(typeof(Sales.Account)).ToTable("ledger", "s").Ignore("Terms"));
                declare(m.Entity(typeof(Purchasing.Account)).ToTable(schema == "s" ? "accounts" : "ledger", schema).Ignore("Terms"));
                more?.Invoke(m);
            });
            return (await Findings(context)).Single();
        }
    }

    /// <summary>A declaration that lands in each table of a hierarchy is one line of the consumer's code, and is named once.</summary>
    [TestMethod]
    public async Task A_declaration_in_several_tables_is_one_in_a_list_of_objects()
    {
        using var context = Leaving.Context(RefusalTableTests.Npgsql, m =>
        {
            m.Entity<Vehicle>().UseTpcMappingStrategy();
            m.Entity<Car>().ToTable("Cars");
            m.Entity<Truck>().ToTable("Trucks");
            m.Entity<Vehicle>().Metadata.Declare([(TestGuard)new TestGuard.Trigger("Plate") { Name = "tr", Calls = "gone" }]);
        });

        var missing = (SchemaDiagnostic.MissingDependency)(await Findings(context)).Single();
        CollectionAssert.AreEqual(new[] { "Test.Guard trigger 'tr' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Vehicle" }, missing.NeededBy.ToList());
    }

    /// <summary>
    /// The full name is EF Core's own, <c>IReadOnlyTypeBase.Name</c>, and no other format, for each
    /// shape an entity type has, written out here, on the three providers. A finding is of the
    /// context's own model, so it is that model's name; the compiled snapshot has the same for each
    /// but an owned type.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task The_full_name_is_EF_Cores_for_every_shape_of_an_entity_type(Provider provider)
    {
        using var context = Context<FindingModels.EveryShape>(provider);
        var names = (await Findings(context)).Cast<SchemaDiagnostic.LegacyAnnotation>().Select(found => found.EntityType).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(
            """
            CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Boxed<int>
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Depot
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Depot.Home#Address
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Depot.Yard#Address
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Seal
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Shelf
            Shop.Found
            Shop.Ghost
            Shop.Lost
            """,
            string.Join("\n", names));
        CollectionAssert.AreEqual(names, Own(context).Model.GetEntityTypes().Select(type => type.Name).Order(StringComparer.Ordinal).ToList(), "the model");

        // What a declared object is called ends in the same name, whatever the shape (#676).
        using var declared = Context<FindingModels.AnObjectOnEveryShape>(provider);
        var needing = ((SchemaDiagnostic.MissingDependency)(await Findings(declared)).Single()).NeededBy;
        Assert.IsTrue(needing.All(described => described.StartsWith("Test.Guard trigger 'tr_", StringComparison.Ordinal)), string.Join("\n", needing));
        CollectionAssert.AreEqual(names, needing.Select(described => described[(described.IndexOf("' on ", StringComparison.Ordinal) + 5)..]).Order(StringComparer.Ordinal).ToList(), "the descriptions");

        // The snapshot names an owned type by its owner and its class in full, and the model by less:
        // a finding is of the model, and has the model's name. Every other entity type has one name.
        var snapshot = Snapshots.Written(context).Model.GetEntityTypes().ToList();
        var owned = Own(context).Model.GetEntityTypes().Where(type => type.IsOwned()).Select(type => type.Name).ToList();
        CollectionAssert.AreEquivalent(names.Except(owned).ToList(), snapshot.Where(type => !type.IsOwned()).Select(type => type.Name).ToList(), "its snapshot");
        Assert.AreEqual(
            """
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Depot.Home#CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Address
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Depot.Seal#CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Seal
            CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Depot.Yard#CodoMetis.EFCore.SchemaKit.Tests.Migrations.FindingModels+Address
            """,
            string.Join("\n", snapshot.Where(type => type.IsOwned()).Select(type => type.Name).Order(StringComparer.Ordinal)));
    }

    /// <summary>One for each annotation of each entity type, where the first was refused and the rest found one at a time.</summary>
    [TestMethod]
    public async Task Each_annotation_of_each_type_is_a_finding()
    {
        using var context = Context<FindingModels.ThreeOldAnnotations>();
        CollectionAssert.AreEquivalent(
            new[]
            {
                "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal CustomIndex:CompositeIndexes", "CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal CustomExclusion:Constraints",
                "CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing CustomIndex:CompositeIndexes",
            },
            (await Findings(context)).Cast<SchemaDiagnostic.LegacyAnnotation>().Select(found => $"{found.EntityType} {found.Annotation}").ToList());
    }

    /// <summary>
    /// A model with one mistake of each kind is refused once, with all of them: what was found in
    /// reading it in the model's order, then the rest in the order the checks are made in. Each
    /// stood in the way of the next when every one was thrown where it was met.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task Every_finding_of_a_model_arrives_at_once(Provider provider)
    {
        using var context = Context<FindingModels.OneOfEach>(provider);
        var findings = await Findings(context);

        CollectionAssert.AreEqual(new[] { "SK1007", "SK1009", "SK1008" }, findings.Take(3).Select(finding => finding.Id).ToList(), "In the model's order: Dog, Parcel, Workshop.");
        CollectionAssert.AreEqual(new[] { "SK1003", "SK1004", "SK1001", "SK1005", "SK1006" }, findings.Skip(3).Select(finding => finding.Id).ToList());
    }

    // ---- none is a consequence of another ----------------------------------------------------------

    /// <summary>The second declaration of one object claims the first one's name and lands in the first one's tables, and neither is a second finding.</summary>
    [TestMethod]
    public async Task One_object_declared_twice_is_one_finding()
    {
        using (var one = Context<FindingModels.TwiceOnOneType>()) Assert.AreEqual("SK1003", (await Findings(one)).Single().Id);

        // In each table of a hierarchy the copies are of one name, which is the sample's own
        // rule: without its claims the pair is what is left.
        using var tpc = Context<FindingModels.TwiceOnTheRootOfTpc>();
        ((TestGuardContributor)tpc.GetService<SchemaContributorRegistry>().Find("Test.Guard")!).ClaimsOverride = _ => [];
        Assert.AreEqual("SK1003", (await Findings(tpc)).Single().Id);

        // The same pair on another type is another mistake.
        using var two = Context<FindingModels.TwiceOnEachOfTwoTypes>();
        ((TestGuardContributor)two.GetService<SchemaContributorRegistry>().Find("Test.Guard")!).ClaimsOverride = _ => [];
        Assert.AreEqual(2, (await Findings(two)).Cast<SchemaDiagnostic.DeclaredTwice>().Count());
    }

    /// <summary>The sample claims a function's name in its schema, so two overloads would be a name taken twice as well.</summary>
    [TestMethod]
    public async Task Overloads_are_one_finding_for_each_beyond_the_first()
    {
        using var context = Context<FindingModels.ThreeOverloads>();
        var findings = await Findings(context);

        CollectionAssert.AreEqual(new[] { "SK1004", "SK1004" }, findings.Select(finding => finding.Id).ToList());
        Assert.HasCount(1, findings.Cast<SchemaDiagnostic.OneNameForTwoObjects>().Select(finding => finding.First).Distinct());
    }

    /// <summary>A routine that calls itself needs its name, and so does the other of that name: which one is meant nobody knows, and it is no circle.</summary>
    [TestMethod]
    public async Task Two_of_one_name_that_call_themselves_are_no_circle()
    {
        using var context = Context<FindingModels.TwoOfOneNameThatCallThemselves>(more: Recursive);
        Assert.AreEqual("SK1004", (await Findings(context)).Single().Id);
    }

    private sealed class RecursiveRoutineContributor(SchemaContributorDependencies dependencies) : TestRoutineContributor(dependencies)
    {
        protected override bool MayNeedItself => true;
    }

    private static void Recursive(IServiceCollection services) => services.AddSchemaContributor<RecursiveRoutineContributor>().AddSchemaContributor<TestTypeContributor>();

    /// <summary>Each circle is a finding with its members, and what only waits for one is in none.</summary>
    [TestMethod]
    public async Task Each_circle_is_a_finding_with_its_members_alone()
    {
        using var context = Context<FindingModels.TwoCirclesAndOneThatWaits>();
        CollectionAssert.AreEquivalent(
            new[] { "a b c", "x y" },
            (await Findings(context)).Cast<SchemaDiagnostic.NoCreationOrder>()
                .Select(circle => string.Join(" ", circle.Objects.Select(member => member.Split('\'')[1]).Order(StringComparer.Ordinal))).ToList());
    }

    /// <summary>What is missing is one finding, however many need it.</summary>
    [TestMethod]
    public async Task A_missing_object_is_one_finding_with_everything_that_needs_it()
    {
        using var context = Context<FindingModels.TwoThatNeedOne>();
        var findings = (await Findings(context)).Cast<SchemaDiagnostic.MissingDependency>().ToDictionary(finding => finding.Name);

        Assert.HasCount(2, findings);
        CollectionAssert.AreEquivalent(new[] { "Test.Routine routine 'saw' of the model", "Test.Routine routine 'drill' of the model" }, findings["vise"].NeededBy.ToList());
        CollectionAssert.AreEqual(new[] { "Test.Routine routine 'saw' of the model" }, findings["plank"].NeededBy.ToList());
        StringAssert.Contains(findings["vise"].Message, " need the object 'vise' of Test.Routine");
        StringAssert.Contains(findings["plank"].Message, " needs the object 'plank' of Test.Type");
    }

    /// <summary>
    /// A declaration refused in reading has no object: that something needs one of its owner, or
    /// the schema it may be in, says nothing then, and its contributor would check a part of what
    /// it is promised. What has nothing to do with it is found all the same. The control is the
    /// same model without it, where each of the three is asked.
    /// </summary>
    [TestMethod]
    public async Task What_was_refused_in_reading_is_not_missed_a_second_time()
    {
        using var context = Context<FindingModels.BesideWhatWasRefused>();
        var guards = (TestGuardContributor)context.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;
        CollectionAssert.AreEqual(new[] { "SK1007 CodoMetis.EFCore.SchemaKit.Tests.Migrations.Dog", "SK1005 vise" }, (await Findings(context)).Select(Short).ToList());
        Assert.IsEmpty(guards.Checked);

        using var control = Context<FindingModels.BesideNothingRefused>();
        var asked = (TestGuardContributor)control.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;
        CollectionAssert.AreEquivalent(new[] { "SK1005 ux_dog", "SK1005 vise", "SK1005 depot" }, (await Findings(control)).Select(Short).ToList());
        Assert.IsNotEmpty(asked.Checked);

        static string Short(SchemaDiagnostic finding) => $"{finding.Id} {finding switch
        {
            SchemaDiagnostic.BelongsToBaseType derived => derived.EntityType,
            SchemaDiagnostic.MissingDependency missing => missing.Name,
            _                                          => finding.Message,
        }}";
    }

    // ---- a snapshot --------------------------------------------------------------------------------

    /// <summary>
    /// A model that is not the context's own and holds what is refused there is read on either
    /// side of a diff: it describes a database that exists, and the way off it is a diff.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_that_holds_what_is_refused_is_read_both_ways(Provider provider)
    {
        Reads<ModelDeclarationModels.TwiceBySchema>();
        Reads<ModelDeclarationModels.Overloads>();
        Reads<NeedyModels.CallsWhatIsNotDeclared>();
        Reads<BaseObjectModels.OnAMissingSequence>();
        Reads<PlanModels.OnADerivedTypeOfASharedTable>();
        Reads<LegacyModels.InTheOldFormat>();

        void Reads<TModel>() where TModel : IPlanModel
        {
            using var held = Context<TModel>(provider);
            using var bare = Context<ModelDeclarationModels.Bare>(provider);
            var snapshot = held.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Written(held).Model, designTime: true, validationLogger: null).GetRelationalModel();
            var differ = bare.GetService<IMigrationsModelDiffer>();

            Assert.IsNotEmpty(differ.GetDifferences(snapshot, Own(bare)), typeof(TModel).Name);
            Assert.IsNotEmpty(differ.GetDifferences(Own(bare), snapshot), typeof(TModel).Name);
        }
    }

    /// <summary>
    /// What cannot be read in a model that is not the context's own, or is in no order there, is
    /// refused as before: an exception without an id, since it is no finding of the model a
    /// consumer writes.
    /// </summary>
    [TestMethod]
    public void What_cannot_be_read_in_a_snapshot_is_no_finding()
    {
        Refuses<PlanModels.OnAnInheritedColumnOfATypeWithItsOwnTable>("declare it on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal.");
        Refuses<PlanModels.OnATypeWithoutATable>("CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal declares Test.Guard unique 'ux_animal', but is not mapped to a table");
        Refuses<PlanModels.AcrossTheTablesOfASplitEntity>("CodoMetis.EFCore.SchemaKit.Tests.Migrations.Parcel is split over the tables Parcels, ParcelDetails");
        Refuses<NeedyModels.ACircle>("need each other in a circle");
        Refuses<FindingModels.TwiceOnOneType>("delete one of the two annotations from the snapshot", " on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing and as Test.Guard unique ", " on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing: one object under two annotations.");

        static void Refuses<TModel>(params string[] expected) where TModel : IPlanModel
        {
            using var held = Context<TModel>();
            using var bare = Context<ModelDeclarationModels.Bare>();
            var differ = bare.GetService<IMigrationsModelDiffer>();

            foreach (var refused in new[]
                     {
                         Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(Own(held), Own(bare))),
                         Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(Own(bare), Own(held))),
                     })
            {
                foreach (var words in expected) StringAssert.Contains(refused.Message, words);
                Assert.IsFalse(refused.Message.Contains("SK1", StringComparison.Ordinal), refused.Message);
            }
        }
    }
}
