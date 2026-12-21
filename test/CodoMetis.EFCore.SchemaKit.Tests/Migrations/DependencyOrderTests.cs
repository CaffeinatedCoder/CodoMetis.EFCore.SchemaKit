using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

public sealed class Workshop
{
    public int Id { get; set; }
}

public sealed class Shed
{
    public int Id { get; set; }

    public string Lock { get; set; } = "";
}

public static class NeedyModels
{
    /// <summary>A trigger on the workshop that calls a routine of the model (#445): an object of a table that needs one of the model.</summary>
    public sealed class ATriggerThatCallsARoutine : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Workshop>().Metadata.Declare([(TestGuard)new TestGuard.Trigger("Id") { Name = "tr_lock", Calls = "saw" }]);
            modelBuilder.Model.Declare([new TestRoutine([]) { Name = "saw" }]);
        }
    }

    /// <summary>The control: the same two, and the trigger calls nothing.</summary>
    public sealed class ATriggerAndARoutine : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Workshop>().Metadata.Declare([(TestGuard)new TestGuard.Trigger("Id") { Name = "tr_lock" }]);
            modelBuilder.Model.Declare([new TestRoutine([]) { Name = "saw" }]);
        }
    }

    /// <summary>The trigger calls a routine of that name in another schema, which the model does not declare.</summary>
    public sealed class CallsARoutineOfAnotherSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Workshop>().Metadata.Declare([(TestGuard)new TestGuard.Trigger("Id") { Name = "tr_lock", Calls = "billing.saw" }]);
            modelBuilder.Model.Declare([new TestRoutine([]) { Name = "saw" }]);
        }
    }

    /// <summary>The trigger calls a routine the model does not declare.</summary>
    public sealed class CallsWhatIsNotDeclared : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Workshop>().Metadata.Declare([(TestGuard)new TestGuard.Trigger("Id") { Name = "tr_lock", Calls = "saw" }]);
    }

    private static TestRoutine Routine(string name, params string[] needs) => new([.. needs.Select(need => $"Test.Routine:{need}")]) { Name = name };

    private static TestType Type(string name, params string[] needs) => new([.. needs]) { Name = name };

    /// <summary>Routines and types are objects of the model (#445), declared beside a workshop.</summary>
    private static void Declare(ModelBuilder modelBuilder, params IModelSchemaObject[] declarations)
    {
        modelBuilder.Entity<Workshop>();
        modelBuilder.Model.Declare(declarations);
    }

    public sealed class Bare : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Workshop>();
    }

    /// <summary>A chain of three, written with the one that needs the most first: saw needs vise, vise needs floor.</summary>
    public sealed class AChainWrittenBackwards : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Routine("saw", "vise"), Routine("vise", "floor"), Routine("floor"));
    }

    /// <summary>Three that need nothing, in the order written.</summary>
    public sealed class ThreeThatNeedNothing : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Routine("saw"), Routine("vise"), Routine("floor"));
    }

    /// <summary>Two that need each other.</summary>
    public sealed class ACircle : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Routine("saw", "vise"), Routine("vise", "saw"));
    }

    /// <summary>One that needs what the model does not declare.</summary>
    public sealed class NeedsWhatIsNotDeclared : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Routine("saw", "vise"));
    }

    /// <summary>A routine, created after the tables, that needs a type, created before them.</summary>
    public sealed class ARoutineThatNeedsAType : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, new TestRoutine(["Test.Type:plank"]) { Name = "saw" }, Type("plank"));
    }

    /// <summary>A type, created before the tables, that says it needs a routine, created after them.</summary>
    public sealed class ATypeThatNeedsARoutine : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Type("plank", "Test.Routine:saw"), Routine("saw"));
    }

    /// <summary>A chain of three types: beam needs board, board needs plank.</summary>
    public sealed class AChainOfTypes : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, Type("beam", "Test.Type:board"), Type("board", "Test.Type:plank"), Type("plank"));
    }

    /// <summary>The same three, needing nothing.</summary>
    public sealed class ThreeTypesThatNeedNothing : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Type("beam"), Type("board"), Type("plank"));
    }

    /// <summary>A type that needs the type plank, in a model whose only plank is a routine.</summary>
    public sealed class NeedsATypeWhereARoutineHasTheName : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Type("board", "Test.Type:plank"), Routine("plank"));
    }
}

/// <summary>
/// What an object says it needs decides when it is created and dropped (#115, #195): after what
/// it needs and before it, whatever the model's order says. The sample objects are routines,
/// created after the tables, and types, created before them.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class DependencyOrderTests
{
    private static Planned<TModel> Context<TModel>(Provider provider = Provider.Npgsql, Action<IServiceCollection>? more = null)
        where TModel : IPlanModel
        => SchemaOperationPlannerTests.Context<TModel>(provider, more ?? Needy);

    private static void Needy(IServiceCollection services)
        => services.AddSchemaContributor<TestRoutineContributor>().AddSchemaContributor<TestTypeContributor>();

    private static List<string> Statements<TFrom, TTo>(Provider provider = Provider.Npgsql, Action<IServiceCollection>? more = null)
        where TFrom : IPlanModel
        where TTo : IPlanModel
    {
        using var from = Context<TFrom>(provider, more);
        using var to = Context<TTo>(provider, more);
        return [.. SchemaOperationPlannerTests.Describe(
                to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)))
            .Select(statement => statement.Replace("\"", ""))];
    }

    private static string Refused<TModel>(Provider provider = Provider.Npgsql)
        where TModel : IPlanModel
    {
        using var context = Context<TModel>(provider);
        return Assert.ThrowsExactly<InvalidOperationException>(
            () => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, SchemaOperationPlannerTests.Model(context))).Message;
    }

    /// <summary>Created from what needs nothing up, and dropped from what nothing needs down, though the model wrote them the other way round.</summary>
    [TestMethod]
    public void A_chain_is_created_from_its_foot_and_dropped_from_its_head()
    {
        CollectionAssert.AreEqual(
            new[] { "CREATE ROUTINE floor;", "CREATE ROUTINE vise;", "CREATE ROUTINE saw;" },
            Statements<NeedyModels.Bare, NeedyModels.AChainWrittenBackwards>());

        CollectionAssert.AreEqual(
            new[] { "DROP ROUTINE saw;", "DROP ROUTINE vise;", "DROP ROUTINE floor;" },
            Statements<NeedyModels.AChainWrittenBackwards, NeedyModels.Bare>());
    }

    /// <summary>
    /// The control: what needs nothing keeps the model's order, which is the order of the stored
    /// keys and not the one written, created that way and dropped the other way round. That order
    /// is not the chain's, so the test above is held by the dependencies and by nothing else.
    /// </summary>
    [TestMethod]
    public void Objects_that_need_nothing_keep_the_order_they_had()
    {
        var creates = Statements<NeedyModels.Bare, NeedyModels.ThreeThatNeedNothing>();
        var drops = Statements<NeedyModels.ThreeThatNeedNothing, NeedyModels.Bare>();

        CollectionAssert.AreEquivalent(new[] { "CREATE ROUTINE floor;", "CREATE ROUTINE vise;", "CREATE ROUTINE saw;" }, creates);
        CollectionAssert.AreNotEqual(new[] { "CREATE ROUTINE floor;", "CREATE ROUTINE vise;", "CREATE ROUTINE saw;" }, creates);
        CollectionAssert.AreEqual(creates.Select(create => create.Replace("CREATE", "DROP")).Reverse().ToList(), drops);
    }

    /// <summary>Among what is created before the tables the same holds, and what is dropped after them.</summary>
    [TestMethod]
    public void What_tables_are_made_of_is_ordered_among_itself()
    {
        CollectionAssert.AreEqual(
            new[] { "CREATE TYPE plank;", "CREATE TYPE board;", "CREATE TYPE beam;" },
            Statements<NeedyModels.Bare, NeedyModels.AChainOfTypes>());

        CollectionAssert.AreEqual(
            new[] { "DROP TYPE beam;", "DROP TYPE board;", "DROP TYPE plank;" },
            Statements<NeedyModels.AChainOfTypes, NeedyModels.Bare>());

        // The control: without the dependencies neither order is the chain's.
        CollectionAssert.AreNotEqual(
            new[] { "CREATE TYPE plank;", "CREATE TYPE board;", "CREATE TYPE beam;" },
            Statements<NeedyModels.Bare, NeedyModels.ThreeTypesThatNeedNothing>());
        CollectionAssert.AreNotEqual(
            new[] { "DROP TYPE beam;", "DROP TYPE board;", "DROP TYPE plank;" },
            Statements<NeedyModels.ThreeTypesThatNeedNothing, NeedyModels.Bare>());
    }

    /// <summary>
    /// A routine needs a type: the type is created before the tables and the routine after them,
    /// and the routine is dropped before them and the type after. The phases give that order
    /// already. The other way round no order does, and it is refused.
    /// </summary>
    [TestMethod]
    public void What_is_created_before_the_tables_cannot_need_what_is_created_after_them()
    {
        CollectionAssert.AreEqual(
            new[] { "CREATE TYPE plank;", "CREATE ROUTINE saw;" },
            Statements<NeedyModels.Bare, NeedyModels.ARoutineThatNeedsAType>());
        CollectionAssert.AreEqual(
            new[] { "DROP ROUTINE saw;", "DROP TYPE plank;" },
            Statements<NeedyModels.ARoutineThatNeedsAType, NeedyModels.Bare>());

        StringAssert.Contains(
            Refused<NeedyModels.ATypeThatNeedsARoutine>(),
            "Test.Type type {\"name\":\"plank\"} of the model is created before the tables and needs Test.Routine routine {\"name\":\"saw\"} of the model, which is created after them");
    }

    /// <summary>
    /// An object of a table that needs one of the model (#445): the trigger calls the routine, so
    /// the routine is created before it and dropped after it, though the routine's placement puts
    /// it behind every trigger. The control is the same two with nothing needed, in the order the
    /// placements give.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_of_a_table_that_needs_one_of_the_model_is_created_after_it_and_dropped_before_it(Provider provider)
    {
        const string trigger = "CREATE TRIGGER tr_lock ON Workshop (Id);";
        const string dropTrigger = "DROP TRIGGER tr_lock ON Workshop;";

        CollectionAssert.AreEqual(
            new[] { "CREATE ROUTINE saw;", trigger },
            Statements<NeedyModels.Bare, NeedyModels.ATriggerThatCallsARoutine>(provider, Late).Where(IsStatement).Select(Bare).ToList());
        CollectionAssert.AreEqual(
            new[] { dropTrigger, "DROP ROUTINE saw;" },
            Statements<NeedyModels.ATriggerThatCallsARoutine, NeedyModels.Bare>(provider, Late).Where(IsStatement).Select(Bare).ToList());

        CollectionAssert.AreEqual(
            new[] { trigger, "CREATE ROUTINE saw;" },
            Statements<NeedyModels.Bare, NeedyModels.ATriggerAndARoutine>(provider, Late).Where(IsStatement).Select(Bare).ToList());
        CollectionAssert.AreEqual(
            new[] { "DROP ROUTINE saw;", dropTrigger },
            Statements<NeedyModels.ATriggerAndARoutine, NeedyModels.Bare>(provider, Late).Where(IsStatement).Select(Bare).ToList());

        static bool IsStatement(string operation) => operation.Contains(' ');

        // SQL Server's delimiters, as the quotes are taken off for the others.
        static string Bare(string statement) => statement.Replace("[", "").Replace("]", "");
    }

    /// <summary>A routine placed behind every trigger, so that only what the trigger needs puts it first.</summary>
    private sealed class LateRoutineContributor(SchemaContributorDependencies dependencies) : TestRoutineContributor(dependencies)
    {
        public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 20);
    }

    private static void Late(IServiceCollection services) => services.AddSchemaContributor<LateRoutineContributor>().AddSchemaContributor<TestTypeContributor>();

    /// <summary>
    /// Which object is needed is its owner, its scope and its name together. A routine of the
    /// name in another schema is another object, and does not stand for the one that is needed;
    /// and one the model does not declare at all is refused on either side of a diff.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_of_the_same_name_in_another_scope_is_not_the_one_that_is_needed(Provider provider)
    {
        StringAssert.Contains(
            Refused<NeedyModels.CallsARoutineOfAnotherSchema>(provider),
            "Test.Guard trigger 'tr_lock' on Workshop needs the object 'billing.saw' of Test.Routine, and the model declares no such object");

        const string undeclared = "Test.Guard trigger 'tr_lock' on Workshop needs the object 'saw' of Test.Routine, and the model declares no such object";
        StringAssert.Contains(Refused<NeedyModels.CallsWhatIsNotDeclared>(provider), undeclared);
        StringAssert.Contains(RefusedAsTheSource<NeedyModels.CallsWhatIsNotDeclared>(provider), undeclared);
    }

    /// <summary>And its owner counts: a routine of the name a type is needed under is not that type.</summary>
    [TestMethod]
    public void An_object_of_the_same_name_of_another_owner_is_not_the_one_that_is_needed()
        => StringAssert.Contains(
            Refused<NeedyModels.NeedsATypeWhereARoutineHasTheName>(),
            "Test.Type type {\"name\":\"board\"} of the model needs the object 'plank' of Test.Type, and the model declares no such object");

    [TestMethod]
    public void Objects_that_need_each_other_in_a_circle_are_refused_with_their_names()
    {
        var refused = Refused<NeedyModels.ACircle>();

        StringAssert.Contains(refused, "need each other in a circle");
        StringAssert.Contains(refused, "Test.Routine routine {\"name\":\"saw\"} of the model");
        StringAssert.Contains(refused, "Test.Routine routine {\"name\":\"vise\"} of the model");
    }

    /// <summary>
    /// In the consumer's own model only: a snapshot that holds such a dependency describes a
    /// database that exists, and is read, so that the way off it is a diff.
    /// </summary>
    [TestMethod]
    public void A_dependency_on_an_object_the_model_does_not_declare_is_refused_in_the_contexts_own_model()
    {
        StringAssert.Contains(
            Refused<NeedyModels.NeedsWhatIsNotDeclared>(),
            "Test.Routine routine {\"name\":\"saw\"} of the model needs the object 'vise' of Test.Routine, and the model declares no such object");

        CollectionAssert.AreEqual(new[] { "DROP ROUTINE saw;" }, Statements<NeedyModels.NeedsWhatIsNotDeclared, NeedyModels.Bare>());

        // And as the end of a diff another context asks for, which is how EF Core asks for Down.
        using var bare = Context<NeedyModels.Bare>();
        using var needy = Context<NeedyModels.NeedsWhatIsNotDeclared>();
        CollectionAssert.AreEqual(
            new[] { "CREATE ROUTINE saw;" },
            SchemaOperationPlannerTests.Describe(bare.GetService<IMigrationsModelDiffer>().GetDifferences(
                SchemaOperationPlannerTests.Model(bare), SchemaOperationPlannerTests.Model(needy))));
    }

    /// <summary>
    /// A rule for the consumer's model is asked of that model on either side (#98, #289). EF Core
    /// asks for Down as <c>GetDifferences(model, snapshot)</c>: the dependency was asked of the
    /// target alone, and Down dropped the object where Up refused the model.
    /// </summary>
    [TestMethod]
    public void A_dependency_on_an_object_the_model_does_not_declare_is_refused_whichever_side_the_model_is_on()
    {
        using var bare = Context<NeedyModels.Bare>();
        using var needy = Context<NeedyModels.NeedsWhatIsNotDeclared>();
        var differ = needy.GetService<IMigrationsModelDiffer>();
        const string refusal = "Test.Routine routine {\"name\":\"saw\"} of the model needs the object 'vise' of Test.Routine, and the model declares no such object";

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(SchemaOperationPlannerTests.Model(bare), SchemaOperationPlannerTests.Model(needy))).Message,
            refusal);
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(SchemaOperationPlannerTests.Model(needy), SchemaOperationPlannerTests.Model(bare))).Message,
            refusal);
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => differ.HasDifferences(SchemaOperationPlannerTests.Model(needy), SchemaOperationPlannerTests.Model(bare))).Message,
            refusal);
    }

    /// <summary>
    /// The same holds for an object created before the tables that needs one created after them:
    /// the consumer's model is held to it as the source of a diff too (#289).
    /// </summary>
    [TestMethod]
    public void A_type_that_needs_a_routine_is_refused_as_the_source_of_a_diff_too()
        => StringAssert.Contains(
            RefusedAsTheSource<NeedyModels.ATypeThatNeedsARoutine>(),
            "Test.Type type {\"name\":\"plank\"} of the model is created before the tables and needs Test.Routine routine {\"name\":\"saw\"} of the model, which is created after them");

    /// <summary>A record: a circle was refused as the source already, by the order of the drops, and is refused with the same words.</summary>
    [TestMethod]
    public void A_circle_is_refused_as_the_source_of_a_diff_too()
        => StringAssert.Contains(RefusedAsTheSource<NeedyModels.ACircle>(), "need each other in a circle");

    private static string RefusedAsTheSource<TModel>(Provider provider = Provider.Npgsql)
        where TModel : IPlanModel
    {
        using var bare = Context<NeedyModels.Bare>(provider);
        using var context = Context<TModel>(provider);
        return Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(
            SchemaOperationPlannerTests.Model(context), SchemaOperationPlannerTests.Model(bare))).Message;
    }
}
