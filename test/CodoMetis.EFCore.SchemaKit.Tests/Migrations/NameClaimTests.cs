using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

public static class ClaimModels
{
    /// <summary>A table <c>dom</c> in the model's default schema <c>app</c>, and a domain <c>dom</c> whose claim names no schema.</summary>
    public sealed class ADomainBesideATableOfTheDefaultSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare([new TestDomain("integer") { Name = "dom" }]);
            modelBuilder.Entity<Gadget>().ToTable("dom");
        }
    }

    private static TestGuard.Unique Unique(string name) => new([new GuardKey("Name")]) { Name = name };

    /// <summary>The sample guard is an index whose name is taken in the schema, as PostgreSQL's is.</summary>
    public sealed class OneNameOnTwoTables : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("ux_shared")]);
            modelBuilder.Entity<Thing>().Metadata.Declare([Unique("ux_shared")]);
        }
    }

    public sealed class TwoNamesThatDifferInCase : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("ux_shared")]);
            modelBuilder.Entity<Thing>().Metadata.Declare([Unique("UX_SHARED")]);
        }
    }

    /// <summary>A declared object and a table of EF Core's own whose names differ in case alone.</summary>
    public sealed class LikeATableButForItsCase : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("THING")]);
            modelBuilder.Entity<Thing>();
        }
    }

    /// <summary>One name taken twice, and a third that differs from it in case alone.</summary>
    public sealed class OneNameTwiceAndOneThatMayBeIt : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("ux_shared")]);
            modelBuilder.Entity<Thing>().Metadata.Declare([Unique("ux_shared")]);
            modelBuilder.Entity<Gadget>().Metadata.Declare([new TestGuard.Unique([new GuardKey("Label")]) { Name = "UX_SHARED" }]);
        }
    }

    /// <summary>A trigger is named within its table, and the two tables' names differ in case alone.</summary>
    public sealed class OneTriggerNameOnTablesThatDifferInCase : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().ToTable("beasts").Metadata.Declare([new TestGuard.Trigger("Name") { Name = "shared" }]);
            modelBuilder.Entity<Thing>().ToTable("BEASTS").Metadata.Declare([new TestGuard.Trigger("Name") { Name = "shared" }]);
        }
    }

    /// <summary>The sample guard is named within its schema, and the two schemas' names differ in case alone.</summary>
    public sealed class OneNameInSchemasThatDifferInCase : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().ToTable("animals", "app").Metadata.Declare([Unique("ux_shared")]);
            modelBuilder.Entity<Thing>().ToTable("things", "APP").Metadata.Declare([Unique("ux_shared")]);
        }
    }

    /// <summary>Two tables of EF Core's own whose names differ in case alone, beside a declared object neither of them meets.</summary>
    public sealed class TwoTablesOfEFCoresThatDifferInCase : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().ToTable("beasts").Metadata.Declare([Unique("ux_shared")]);
            modelBuilder.Entity<Thing>().ToTable("BEASTS");
        }
    }

    /// <summary>A domain beside the table <c>Gadget</c>. What the domain claims is the test's to say.</summary>
    public sealed class ADomainBesideATable : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare([new TestDomain("integer") { Name = "dom" }]);
            modelBuilder.Entity<Gadget>();
        }
    }

    /// <summary>Two contributors' objects in one namespace, as <see cref="TwoContributorsNamesThatDifferInCase" /> has them, under one name.</summary>
    public sealed class TwoContributorsOfOneName : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("ux_shared")]);
            modelBuilder.Entity<Thing>().Metadata.Declare([new LooseGuard("Name") { Name = "ux_shared" }]);
        }
    }

    public sealed class TwoContributorsNamesThatDifferInCase : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("ux_shared")]);
            modelBuilder.Entity<Thing>().Metadata.Declare([new LooseGuard("Name") { Name = "UX_SHARED" }]);
        }
    }

    public sealed class LikeATable : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("Thing")]);
            modelBuilder.Entity<Thing>();
        }
    }

    /// <summary>Without a provider's package an index of EF Core's is named within its table.</summary>
    public sealed class LikeAnIndexOfAnotherTable : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("ix_shared")]);
            modelBuilder.Entity<Thing>().HasIndex(x => x.Name).HasDatabaseName("ix_shared");
        }
    }

    /// <summary>
    /// A table without a schema, in a model without a default schema, and one in a schema that
    /// one database or another puts such a table in. Only a provider's dialect knows which (#100).
    /// </summary>
    public sealed class WithoutASchemaAndInOne : IPlanModel
    {
        public const string Schema = "public";

        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([Unique("Thing")]);
            modelBuilder.Entity<Thing>().ToTable("Thing", Schema);
        }
    }

    /// <summary>A trigger and an index are named in two namespaces.</summary>
    public sealed class ATriggerAndAnIndexOfOneName : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Animal>().Metadata.Declare([Unique("shared"), new TestGuard.Trigger("Name") { Name = "shared" }]);
    }

    /// <summary>A trigger named like an index and like the key of its own table: three kinds of name in one scope.</summary>
    public sealed class ATriggerNamedLikeAnIndexAndTheKeyOfItsTable : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var animal = modelBuilder.Entity<Animal>();
            animal.HasKey(x => x.Id).HasName("pk_shared");
            animal.HasIndex(x => x.Name).HasDatabaseName("ix_shared");
            animal.Metadata.Declare([new TestGuard.Trigger("Name") { Name = "ix_shared" }, new TestGuard.Trigger("Id") { Name = "pk_shared" }]);
        }
    }

    /// <summary>A trigger is named within its table. Two of one name on one table are one declaration key, which the store refuses.</summary>
    public sealed class TwoTriggersOfOneNameOnTwoTables : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Animal>().Metadata.Declare([new TestGuard.Trigger("Name") { Name = "shared" }]);
            modelBuilder.Entity<Thing>().Metadata.Declare([new TestGuard.Trigger("Name") { Name = "shared" }]);
        }
    }
}

/// <summary>
/// The planner asks every contributor what names its objects take and refuses a model in which
/// one is taken twice (#96, #44), on every provider. What EF Core's own objects take is the
/// dialect's answer, and so is whether two names are one (#396); these are the kernel's
/// defaults, for a provider without a package: two names that differ in nothing a collation may
/// pass over are refused as names that may be one (<c>SK1002</c>).
/// </summary>
[TestClass]
public sealed class NameClaimTests
{
    private static List<string> Create<TModel>(Provider provider) where TModel : IPlanModel
    {
        using var context = SchemaOperationPlannerTests.Context<TModel>(provider);
        return SchemaOperationPlannerTests.Describe(
            context.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(context)));
    }

    private static SchemaDiagnostic.NameCollision TheCollision<TModel>(Provider provider) where TModel : IPlanModel
    {
        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => Create<TModel>(provider));
        Assert.HasCount(1, refused.Diagnostics, refused.Message);
        return (SchemaDiagnostic.NameCollision)refused.Diagnostics[0];
    }

    private static SchemaDiagnostic.PossibleNameCollision ThePossibleCollision<TModel>(Provider provider) where TModel : IPlanModel
    {
        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => Create<TModel>(provider));
        Assert.HasCount(1, refused.Diagnostics, refused.Message);
        return (SchemaDiagnostic.PossibleNameCollision)refused.Diagnostics[0];
    }

    /// <summary>
    /// A claim that names no schema is in the model's default schema, and failing that the
    /// dialect's, as #318's refusal has it (#341): the claims took the dialect's alone, so a domain
    /// in no schema beside a table <c>dom</c> of the model's default schema <c>app</c> was compared in
    /// <c>public</c> and passed, and #318 put it in <c>app</c>.
    /// </summary>
    [TestMethod]
    public void A_claim_without_a_schema_is_in_the_models_default_schema()
    {
        using var context = SchemaOperationPlannerTests.Context<ClaimModels.ADomainBesideATableOfTheDefaultSchema>(Provider.Npgsql);
        ((TestDomainContributor)context.GetService<SchemaContributorRegistry>().Find("Test.Domain")!).ClaimsOverride =
            descriptor => [SampleClaims.Relation(null, descriptor.Name.Name)];

        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(context)));
        var collision = (SchemaDiagnostic.NameCollision)refused.Diagnostics.Single();
        Assert.AreEqual("dom", collision.Name);
        StringAssert.Contains(collision.Second, "the table 'app.dom'");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Two_objects_that_claim_one_name_in_one_namespace_are_refused(Provider provider)
    {
        var collision = TheCollision<ClaimModels.OneNameOnTwoTables>(provider);

        Assert.AreEqual("ux_shared", collision.Name);
        // In the order of the model's entity types.
        Assert.AreEqual("Test.Guard unique 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing", collision.First);
        Assert.AreEqual("Test.Guard unique 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal", collision.Second);
    }

    /// <summary>
    /// Only the context's own model is held to its names. A snapshot that holds a collision is
    /// read on either side of a diff: where one starts, and where EF Core's Down ends (#98).
    /// </summary>
    [TestMethod]
    public void A_snapshot_that_holds_a_collision_is_read_on_either_side_of_a_diff()
    {
        using var colliding = SchemaOperationPlannerTests.Context<ClaimModels.OneNameOnTwoTables>();
        using var bare = SchemaOperationPlannerTests.Context<PlanModels.Bare>();
        var differ = bare.GetService<IMigrationsModelDiffer>();
        var snapshot = SchemaOperationPlannerTests.Model(colliding);

        CollectionAssert.Contains(SchemaOperationPlannerTests.Describe(differ.GetDifferences(snapshot, SchemaOperationPlannerTests.Model(bare))), "DROP INDEX ux_shared;");
        Assert.AreEqual(2, SchemaOperationPlannerTests.Describe(differ.GetDifferences(SchemaOperationPlannerTests.Model(bare), snapshot)).Count(statement => statement.Contains("ux_shared")));
    }

    /// <summary>The context's own model is held to its names where it stands first as well: Down of a first migration starts from it.</summary>
    [TestMethod]
    public void The_contexts_own_model_is_held_to_its_names_where_a_diff_starts_too()
    {
        using var colliding = SchemaOperationPlannerTests.Context<ClaimModels.OneNameOnTwoTables>();

        Assert.ThrowsExactly<SchemaValidationException>(() => colliding.GetService<IMigrationsModelDiffer>()
            .GetDifferences(SchemaOperationPlannerTests.Model(colliding), null));
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_named_like_a_table_of_EF_Cores_is_refused(Provider provider)
        => Assert.AreEqual("the table 'Thing'", TheCollision<ClaimModels.LikeATable>(provider).Second);

    /// <summary>
    /// Which schema a table without one is in is the database's, and a provider without a package
    /// has no dialect to say it: the kernel does not guess (#100). The same name in a named schema
    /// and in none is two names here, and a provider's package says otherwise where it knows.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Without_a_providers_rule_a_table_without_a_schema_is_in_no_named_one(Provider provider)
        => Assert.AreEqual(1, Create<ClaimModels.WithoutASchemaAndInOne>(provider).Count(statement => statement.Contains("UNIQUE INDEX")));

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_kernels_dialect_knows_no_default_schema(Provider provider)
    {
        using var context = SchemaOperationPlannerTests.Context<LegacyModels.Undeclared>(provider);

        Assert.IsNull(context.GetService<ISchemaDialect>().DefaultSchema);
    }

    /// <summary>
    /// Whether two names that differ in case are one is the database's rule, and the kernel's
    /// own dialect, for a provider nobody measured, does not know it: the pair is refused as two
    /// names that may be one, and not as a collision, which it may not be (#396).
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Without_a_providers_rule_names_that_differ_in_case_may_be_one_name(Provider provider)
    {
        var possible = ThePossibleCollision<ClaimModels.TwoNamesThatDifferInCase>(provider);

        Assert.AreEqual(SchemaDiagnostic.PossibleNameCollision.DiagnosticId, possible.Id);
        // In the order of the model's entity types.
        Assert.AreEqual(("UX_SHARED", "Test.Guard unique 'UX_SHARED' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing"), (possible.FirstName, possible.First));
        Assert.AreEqual(("ux_shared", "Test.Guard unique 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal"), (possible.SecondName, possible.Second));
        Assert.AreEqual("the tables and sequences of the default schema", possible.FirstNamespace);
        Assert.AreEqual(possible.FirstNamespace, possible.SecondNamespace);
        StringAssert.StartsWith(possible.Message, "SK1002: Test.Guard unique 'UX_SHARED' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing claims the name 'UX_SHARED' among the tables and sequences of the default schema, and Test.Guard unique 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal the name 'ux_shared' among ");
    }

    /// <summary>
    /// No declaration says how its names compare (issue 395): two contributors' objects that
    /// share a namespace collide under one name, which is the control, and may be one name under
    /// names that differ in case, on every provider.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Names_that_differ_in_case_may_be_one_name_whichever_contributors_claim_them(Provider provider)
    {
        Assert.AreEqual("Test.Loose loose 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing", TheCollision<ClaimModels.TwoContributorsOfOneName>(provider).First);

        var possible = ThePossibleCollision<ClaimModels.TwoContributorsNamesThatDifferInCase>(provider);
        Assert.AreEqual(("Test.Loose loose 'UX_SHARED' on CodoMetis.EFCore.SchemaKit.Tests.Harness.Thing", "Test.Guard unique 'ux_shared' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Animal"), (possible.First, possible.Second));
    }

    /// <summary>
    /// The refusal is held to what <c>SK1001</c> is held to (#200, decided 2026-12-04): the
    /// context's own model, wherever it stands in a diff. Down of a first migration starts
    /// from it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Two_names_that_may_be_one_are_refused_in_the_contexts_own_model_on_either_side_of_a_diff(Provider provider)
    {
        using var own = SchemaOperationPlannerTests.Context<ClaimModels.TwoNamesThatDifferInCase>(provider);
        var differ = own.GetService<IMigrationsModelDiffer>();

        var up = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(null, SchemaOperationPlannerTests.Model(own)));
        var down = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(SchemaOperationPlannerTests.Model(own), null));

        Assert.IsInstanceOfType<SchemaDiagnostic.PossibleNameCollision>(up.Diagnostics.Single());
        Assert.IsInstanceOfType<SchemaDiagnostic.PossibleNameCollision>(down.Diagnostics.Single());
    }

    /// <summary>
    /// A snapshot that holds two such names describes a database that took them, or one that
    /// never did, and the way off it is a diff: it is read on either side, by a context whose
    /// own model declares nothing and is not asked.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_that_holds_two_names_that_may_be_one_is_read_on_either_side_of_a_diff(Provider provider)
    {
        using var holding = SchemaOperationPlannerTests.Context<ClaimModels.TwoNamesThatDifferInCase>(provider);
        using var bare = SchemaOperationPlannerTests.Context<PlanModels.Bare>(provider);
        var differ = bare.GetService<IMigrationsModelDiffer>();
        var snapshot = SchemaOperationPlannerTests.Model(holding);

        var down = SchemaOperationPlannerTests.Describe(differ.GetDifferences(snapshot, SchemaOperationPlannerTests.Model(bare)));
        var up = SchemaOperationPlannerTests.Describe(differ.GetDifferences(SchemaOperationPlannerTests.Model(bare), snapshot));

        Assert.AreEqual(2, down.Count(statement => statement.StartsWith("DROP INDEX", StringComparison.Ordinal)), string.Join("\n", down));
        Assert.AreEqual(2, up.Count(statement => statement.Contains("UNIQUE INDEX", StringComparison.Ordinal)), string.Join("\n", up));
    }

    /// <summary>At least one of the two is a declared object, and the other may be EF Core's own.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_named_like_a_table_of_EF_Cores_but_for_its_case_may_be_one_name_with_it(Provider provider)
    {
        var possible = ThePossibleCollision<ClaimModels.LikeATableButForItsCase>(provider);

        Assert.AreEqual(("THING", "Thing", "the table 'Thing'"), (possible.FirstName, possible.SecondName, possible.Second));
    }

    /// <summary>
    /// Two of EF Core's own objects are EF Core's to judge, as two that collide are: a model
    /// whose two tables differ in case alone is diffed, with a declared object beside them.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Two_objects_of_EF_Cores_own_whose_names_may_be_one_are_not_reported(Provider provider)
    {
        var created = Create<ClaimModels.TwoTablesOfEFCoresThatDifferInCase>(provider);

        Assert.AreEqual(2, created.Count(statement => statement == "CreateTableOperation"), string.Join("\n", created));
        Assert.AreEqual(1, created.Count(statement => statement.Contains("UNIQUE INDEX", StringComparison.Ordinal)), string.Join("\n", created));
    }

    /// <summary>
    /// A collision that is certain and names that may be one arrive together, each as what it
    /// is: every finding of the model at once.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_collision_and_two_names_that_may_be_one_arrive_in_one_exception(Provider provider)
    {
        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => Create<ClaimModels.OneNameTwiceAndOneThatMayBeIt>(provider));

        CollectionAssert.AreEquivalent(
            new[] { "SK1001 ux_shared", "SK1002 UX_SHARED/ux_shared", "SK1002 UX_SHARED/ux_shared" },
            refused.Diagnostics.Select(diagnostic => diagnostic switch
            {
                SchemaDiagnostic.NameCollision collision        => $"{collision.Id} {collision.Name}",
                SchemaDiagnostic.PossibleNameCollision possible => $"{possible.Id} {string.Join('/', new[] { possible.FirstName, possible.SecondName }.Order(StringComparer.Ordinal))}",
                _                                               => diagnostic.Message,
            }).ToList(),
            refused.Message);
        StringAssert.StartsWith(refused.Message, "The model declares 3 things that are refused:");
    }

    /// <summary>
    /// Two objects that meet in two namespaces are one finding, and where they are one name in
    /// the one and may be one in the other, the finding is the collision, in whichever order the
    /// claims are made: what is certain is not reported as what may be.
    /// </summary>
    [TestMethod, DataRow(true), DataRow(false)]
    public void Two_objects_that_collide_in_one_namespace_and_may_in_another_are_one_collision(bool theCertainOneFirst)
    {
        using var context = SchemaOperationPlannerTests.Context<ClaimModels.ADomainBesideATable>();
        var dialect = context.GetService<ISchemaDialect>();
        string[] names = theCertainOneFirst ? ["Gadget", "GADGET"] : ["GADGET", "Gadget"];
        ((TestDomainContributor)context.GetService<SchemaContributorRegistry>().Find("Test.Domain")!).ClaimsOverride =
            _ => names.Select(name => SampleClaims.Relation(null, dialect.Identifier(name)));

        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(context)));

        var collision = (SchemaDiagnostic.NameCollision)refused.Diagnostics.Single();
        Assert.AreEqual(("Gadget", "the table 'Gadget'"), (collision.Name, collision.Second));
    }

    /// <summary>
    /// The dialect is asked about the tables and the schemas the claims are scoped to as well: a
    /// name taken within a table is free in another, unless the two tables may be one.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void One_name_in_two_tables_that_may_be_one_table_may_be_one_name(Provider provider)
    {
        var possible = ThePossibleCollision<ClaimModels.OneTriggerNameOnTablesThatDifferInCase>(provider);

        Assert.AreEqual(("shared", "shared"), (possible.FirstName, possible.SecondName));
        // The kind is the samples' own, which no dialect knows: it is described in its own words.
        CollectionAssert.AreEquivalent(
            new[] { "the triggers of table 'BEASTS'", "the triggers of table 'beasts'" },
            new[] { possible.FirstNamespace, possible.SecondNamespace });

        // Each object is named with its own namespace, in the message as in the properties.
        Assert.AreNotEqual(possible.FirstNamespace, possible.SecondNamespace);
        StringAssert.Contains(possible.Message, $"{possible.First} claims the name 'shared' among {possible.FirstNamespace}, and {possible.Second} the name 'shared' among {possible.SecondNamespace}. ");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void One_name_in_two_schemas_that_may_be_one_schema_may_be_one_name(Provider provider)
    {
        var possible = ThePossibleCollision<ClaimModels.OneNameInSchemasThatDifferInCase>(provider);

        CollectionAssert.AreEquivalent(
            new[] { "the tables and sequences of schema 'APP'", "the tables and sequences of schema 'app'" },
            new[] { possible.FirstNamespace, possible.SecondNamespace });
    }

    [TestMethod]
    public void Without_a_providers_rule_an_index_of_EF_Cores_is_named_within_its_table()
        => CollectionAssert.Contains(Create<ClaimModels.LikeAnIndexOfAnotherTable>(Provider.Npgsql), "CreateIndexOperation");

    [TestMethod]
    public void One_name_in_two_namespaces_is_taken_once_in_each()
        => Assert.AreEqual(2, Create<ClaimModels.ATriggerAndAnIndexOfOneName>(Provider.Npgsql).Count(statement => statement.Contains("shared")));

    /// <summary>
    /// Two claims are in one namespace when their kinds are the same value, and not when their
    /// scopes alone are: a trigger, an index and a key of one table are each named within it,
    /// under three kinds, and one name among two of them is two names. The trigger's kind is
    /// the samples' own, the other two the kernel's dialect's.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void One_name_under_two_kinds_in_one_table_is_taken_once_under_each(Provider provider)
    {
        var created = Create<ClaimModels.ATriggerNamedLikeAnIndexAndTheKeyOfItsTable>(provider);

        Assert.AreEqual(2, created.Count(statement => statement.StartsWith("CREATE TRIGGER", StringComparison.Ordinal)), string.Join("\n", created));
    }

    [TestMethod]
    public void A_name_taken_within_a_table_is_free_in_another()
        => Assert.AreEqual(2, Create<ClaimModels.TwoTriggersOfOneNameOnTwoTables>(Provider.Npgsql).Count(statement => statement.Contains("shared")));

    /// <summary>The kernel's dialect, for a provider without a package: every kind of EF Core's objects and the namespace its name is in.</summary>
    [TestMethod]
    [DataRow(SchemaModelObject.Table, "the tables and sequences of schema 'app'")]
    [DataRow(SchemaModelObject.Sequence, "the tables and sequences of schema 'app'")]
    [DataRow(SchemaModelObject.Index, "the indexes of table 'app.things'")]
    [DataRow(SchemaModelObject.PrimaryKey, "the constraints of table 'app.things'")]
    [DataRow(SchemaModelObject.UniqueConstraint, "the constraints of table 'app.things'")]
    [DataRow(SchemaModelObject.ForeignKey, "the constraints of table 'app.things'")]
    [DataRow(SchemaModelObject.CheckConstraint, "the constraints of table 'app.things'")]
    public void The_default_scopes(SchemaModelObject kind, string expected)
    {
        using var context = SchemaOperationPlannerTests.Context<LegacyModels.Undeclared>();
        var dialect = context.GetService<ISchemaDialect>();
        var table = new TableRef(dialect.Identifier("app"), dialect.Identifier("things"));

        var claims = dialect.Claims(kind, table, dialect.Identifier("named")).ToList();

        Assert.HasCount(1, claims);
        Assert.AreEqual(expected, dialect.Describe(claims[0]));
    }

    /// <summary>
    /// The kinds are the ones the kernel hands out, each with its scope: a contributor for a
    /// provider without a package claims under them, and collides with what is claimed here.
    /// </summary>
    [TestMethod]
    public void The_default_scopes_are_claimed_under_the_kinds_the_kernel_hands_out()
    {
        using var context = SchemaOperationPlannerTests.Context<LegacyModels.Undeclared>();
        var dialect = context.GetService<ISchemaDialect>();
        var table = new TableRef(dialect.Identifier("app"), dialect.Identifier("things"));
        var name = dialect.Identifier("named");

        Assert.AreEqual(new NameClaim(DefaultNameKinds.Relation, new SchemaScope.Schema(table.Schema), name), dialect.Claims(SchemaModelObject.Table, table, name).Single());
        Assert.AreEqual(new NameClaim(DefaultNameKinds.Index, new SchemaScope.Table(table), name), dialect.Claims(SchemaModelObject.Index, table, name).Single());
        Assert.AreEqual(new NameClaim(DefaultNameKinds.Constraint, new SchemaScope.Table(table), name), dialect.Claims(SchemaModelObject.ForeignKey, table, name).Single());

        // A scope in words, for each case there is.
        Assert.AreEqual("the tables and sequences of the default schema", dialect.Describe(new NameClaim(DefaultNameKinds.Relation, new SchemaScope.Schema(null), name)));
        Assert.AreEqual("the indexes of the database", dialect.Describe(new NameClaim(DefaultNameKinds.Index, new SchemaScope.Database(), name)));
    }

    /// <summary>
    /// Asked of the dialect, for every kind there is: an object that claims no name is one nothing
    /// can collide with, and a kind added later has to be answered for (#107).
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Every_kind_of_object_has_a_scope(Provider provider)
    {
        using var context = SchemaOperationPlannerTests.Context<LegacyModels.Undeclared>(provider);
        var dialect = context.GetService<ISchemaDialect>();
        var table = new TableRef(dialect.Identifier("app"), dialect.Identifier("things"));
        var name = dialect.Identifier("named");

        foreach (var kind in Enum.GetValues<SchemaModelObject>())
        {
            var claims = dialect.Claims(kind, table, name).ToList();

            Assert.IsTrue(claims.Count > 0, $"{kind} claims no name.");
            foreach (var claim in claims)
                Assert.AreEqual(name, claim.Name, $"{kind} claims another name than its own.");
        }
    }

    /// <summary>The rows of <see cref="The_default_scopes" /> are every kind: one added to the enum needs its row.</summary>
    [TestMethod]
    public void The_default_scopes_are_stated_for_every_kind()
        => CollectionAssert.AreEquivalent(
            Enum.GetValues<SchemaModelObject>(),
            typeof(NameClaimTests).GetMethod(nameof(The_default_scopes))!
                .GetCustomAttributes(typeof(DataRowAttribute), inherit: false)
                .Select(row => (SchemaModelObject)((DataRowAttribute)row).Data![0]!)
                .ToList());
}
