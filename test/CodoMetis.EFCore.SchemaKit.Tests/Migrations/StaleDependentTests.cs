using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>
/// The models of <see cref="StaleDependentTests" />: a trigger on the shed that calls the routine
/// bench, which needs the routine saw. Saw is changed by needing the type plank, which its
/// contributor answers with a rebuild; the trigger and bench are what stay.
/// </summary>
public static class StaleModels
{
    private static TestRoutine Routine(string name, params string[] needs) => new([.. needs]) { Name = name };

    private static TestGuard Trigger(string column, string? calls) => new TestGuard.Trigger(column) { Name = "tr_lock", Calls = calls };

    private static void Declare(ModelBuilder modelBuilder, TestGuard? trigger, params IModelSchemaObject[] declarations)
    {
        var shed = modelBuilder.Entity<Shed>();
        if (trigger is not null) shed.Metadata.Declare([trigger]);
        modelBuilder.Model.Declare([new TestType([]) { Name = "plank" }, .. declarations]);
    }

    /// <summary>The trigger calls saw, which needs nothing.</summary>
    public sealed class CallsSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Trigger("Id", "saw"), Routine("saw"));
    }

    /// <summary>The same trigger, and saw needs plank: saw is rebuilt, the trigger stays.</summary>
    public sealed class CallsAChangedSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Trigger("Id", "saw"), Routine("saw", "Test.Type:plank"));
    }

    /// <summary>Saw needs plank, and the trigger is on another column: both are rebuilt.</summary>
    public sealed class ChangedTriggerCallsAChangedSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Trigger("Lock", "saw"), Routine("saw", "Test.Type:plank"));
    }

    /// <summary>The trigger calls bench, bench needs saw, saw needs nothing.</summary>
    public sealed class AChain : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, Trigger("Id", "bench"), Routine("bench", "Test.Routine:saw"), Routine("saw"));
    }

    /// <summary>The same chain, and saw needs plank: saw is rebuilt, bench and the trigger stay.</summary>
    public sealed class AChainOnAChangedSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, Trigger("Id", "bench"), Routine("bench", "Test.Routine:saw"), Routine("saw", "Test.Type:plank"));
    }

    /// <summary>The way out, its first step: what stays is taken out, and saw is changed.</summary>
    public sealed class AChangedSawAlone : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("saw", "Test.Type:plank"));
    }

    /// <summary>Bench needs saw, nothing else needs bench.</summary>
    public sealed class BenchNeedsSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench", "Test.Routine:saw"), Routine("saw"));
    }

    /// <summary>Bench needs saw, and saw needs plank.</summary>
    public sealed class BenchNeedsAChangedSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench", "Test.Routine:saw"), Routine("saw", "Test.Type:plank"));
    }

    /// <summary>The trigger calls nothing, and there is no saw.</summary>
    public sealed class CallsNothing : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Trigger("Id", null));
    }

    /// <summary>The trigger calls saw, renamed sander.</summary>
    public sealed class CallsSander : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Trigger("Id", "sander"), Routine("sander"));
    }

    /// <summary>Bench and saw, needing nothing.</summary>
    public sealed class BenchAlone : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench"), Routine("saw"));
    }

    /// <summary>Bench comes to need the type plank, which is there in every model.</summary>
    public sealed class BenchNeedsPlank : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench", "Test.Type:plank"), Routine("saw"));
    }

    /// <summary>Bench alone, and a type it does not need yet.</summary>
    public sealed class BenchBesideBoard : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench"), new TestType([]) { Name = "board" });
    }

    /// <summary>Bench alone, and no type board.</summary>
    public sealed class BenchWithoutBoard : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench"));
    }

    /// <summary>Bench comes to need the type board, which the same migration creates before the tables.</summary>
    public sealed class BenchNeedsANewBoard : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench", "Test.Type:board"), new TestType([]) { Name = "board" });
    }

    /// <summary>Bench alone, and no routine saw.</summary>
    public sealed class BenchWithoutSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench"));
    }

    /// <summary>Bench comes to need the routine saw, which the same migration creates after the tables.</summary>
    public sealed class BenchNeedsANewSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench", "Test.Routine:saw"), Routine("saw"));
    }

    /// <summary>Bench needs the domain dom, which reads the shed.</summary>
    public sealed class BenchNeedsADomain : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, null, Routine("bench", "Test.Domain:dom"), new TestDomain("text") { Name = "dom", Reads = "Shed" });
    }

    /// <summary>The same, and the shed's lock is renamed: an operation of EF Core's on the table dom reads.</summary>
    public sealed class BenchNeedsADomainOnAnAlteredShed : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            BenchNeedsADomain.Build(modelBuilder);
            modelBuilder.Entity<Shed>().Property(shed => shed.Lock).HasColumnName("Latch");
        }
    }

    /// <summary>Bench, needing nothing, beside the domain dom it no longer needs.</summary>
    public sealed class BenchBesideADomain : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, null, Routine("bench"), new TestDomain("text") { Name = "dom", Reads = "Shed" });
    }

    /// <summary>Bench, needing nothing, and no domain: a need given up in the migration that drops what it named.</summary>
    public sealed class BenchWithoutADomain : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench"));
    }

    /// <summary>Bench needs a code, and the code a sequence of EF Core's.</summary>
    public sealed class BenchNeedsACode : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers");
            Declare(modelBuilder, null, Routine("bench", "Test.Code:code"), new TestCode("numbers") { Name = "code" });
        }
    }

    /// <summary>The sequence stays, and the code goes.</summary>
    public sealed class BenchBesideTheSequence : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers");
            Declare(modelBuilder, null, Routine("bench"));
        }
    }

    /// <summary>The same, and the shed's lock is renamed, which loses dom where its contributor says so.</summary>
    public sealed class BenchWithoutADomainOnAnAlteredShed : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            BenchWithoutADomain.Build(modelBuilder);
            modelBuilder.Entity<Shed>().Property(shed => shed.Lock).HasColumnName("Latch");
        }
    }

    /// <summary>Bench still needs dom, and dom is gone: a model only a snapshot can be.</summary>
    public sealed class BenchNeedsAMissingDomain : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, null, Routine("bench", "Test.Domain:dom"));
    }

    /// <summary>The trigger calls saw on a TPC root, so it is one in each table of the hierarchy.</summary>
    public sealed class OnTpcCallsSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Tpc(modelBuilder, Routine("saw"));
    }

    /// <summary>The same, and saw needs plank.</summary>
    public sealed class OnTpcCallsAChangedSaw : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => Tpc(modelBuilder, Routine("saw", "Test.Type:plank"));
    }

    private static void Tpc(ModelBuilder modelBuilder, TestRoutine saw)
    {
        modelBuilder.Entity<Vehicle>().UseTpcMappingStrategy().Property(v => v.Id).ValueGeneratedNever();
        modelBuilder.Entity<Car>().ToTable("Cars");
        modelBuilder.Entity<Roadster>().ToTable("Roadsters");
        modelBuilder.Entity<Truck>().ToTable("Trucks");
        modelBuilder.Entity<Vehicle>().Metadata.Declare([Trigger("Plate", "saw")]);
        modelBuilder.Model.Declare([new TestType([]) { Name = "plank" }, saw]);
    }
}

/// <summary>
/// An object that stays while a declared object it needs is dropped, created again or taken away
/// is refused (#384): nothing orders it around what it needs, since it is neither dropped nor
/// created. The way out is two migrations, and an object rebuilt anyway is ordered as before.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class StaleDependentTests
{
    private const string Saw = "Test.Routine routine {\"name\":\"saw\"} of the model";
    private const string Bench = "Test.Routine routine {\"name\":\"bench\"} of the model";
    private const string Domain = "Test.Domain domain {\"name\":\"dom\"} of the model";
    private const string TheTrigger = "Test.Guard trigger 'tr_lock' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Shed";

    private static Planned<TModel> Context<TModel>(Provider provider, Action<IServiceCollection>? more = null)
        where TModel : IPlanModel
        => SchemaOperationPlannerTests.Context<TModel>(provider, more ?? Needing);

    private static void Needing(IServiceCollection services)
        => services.AddSchemaContributor<TestRoutineContributor>().AddSchemaContributor<TestTypeContributor>();

    private static List<string> Diff<TFrom, TTo>(Provider provider, Action<IServiceCollection>? more = null)
        where TFrom : IPlanModel
        where TTo : IPlanModel
    {
        using var from = Context<TFrom>(provider, more);
        using var to = Context<TTo>(provider, more);
        return [.. SchemaOperationPlannerTests.Describe(
                to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)))
            .Where(statement => statement.Contains(' '))
            .Select(statement => statement.Replace("\"", "").Replace("[", "").Replace("]", ""))];
    }

    private static string Refused<TFrom, TTo>(Provider provider, Action<IServiceCollection>? more = null)
        where TFrom : IPlanModel
        where TTo : IPlanModel
        => Assert.ThrowsExactly<InvalidOperationException>(() => Diff<TFrom, TTo>(provider, more)).Message;

    /// <summary>
    /// The trigger stays while saw, which it calls, is dropped and created again: refused, Up and
    /// Down, with both named and the way out said. Without the refusal the migration dropped saw
    /// under the trigger and created it again, and the trigger was left on the routine that went.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_that_stays_while_what_it_needs_is_rebuilt_is_refused_both_ways(Provider provider)
    {
        foreach (var refused in new[] { Refused<StaleModels.CallsSaw, StaleModels.CallsAChangedSaw>(provider), Refused<StaleModels.CallsAChangedSaw, StaleModels.CallsSaw>(provider) })
        {
            StringAssert.Contains(refused, $"{TheTrigger} stays and needs {Saw}, which the migration drops");
            StringAssert.Contains(refused, "Make it two migrations");
        }
    }

    /// <summary>A routine that stays while the routine it needs is rebuilt: a declaration of the model, which is on no table, is held to it too.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_of_the_model_that_stays_while_what_it_needs_is_rebuilt_is_refused_both_ways(Provider provider)
    {
        StringAssert.Contains(Refused<StaleModels.BenchNeedsSaw, StaleModels.BenchNeedsAChangedSaw>(provider), $"{Bench} stays and needs {Saw}, which the migration drops");
        StringAssert.Contains(Refused<StaleModels.BenchNeedsAChangedSaw, StaleModels.BenchNeedsSaw>(provider), $"{Bench} stays and needs {Saw}, which the migration drops");
    }

    /// <summary>
    /// Over two levels: the trigger needs bench, which stays, and bench needs saw, which is
    /// rebuilt. Both are refused, bench for saw and the trigger for bench: the way out takes
    /// bench out of the model, and the trigger with it, and the planner that rebuilds bench later
    /// has to rebuild the trigger around it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void What_needs_an_object_that_stays_over_one_that_is_rebuilt_is_refused_with_it(Provider provider)
    {
        foreach (var refused in new[] { Refused<StaleModels.AChain, StaleModels.AChainOnAChangedSaw>(provider), Refused<StaleModels.AChainOnAChangedSaw, StaleModels.AChain>(provider) })
        {
            StringAssert.Contains(refused, $"{Bench} stays and needs {Saw}, which the migration drops");
            StringAssert.Contains(refused, $"{TheTrigger} stays and needs {Bench}, which stays too and is named here");
        }
    }

    /// <summary>
    /// The way out the message names: the objects that stay taken out with the change, then
    /// declared again. Each migration is planned, Up and Down, and each orders what needs
    /// another around it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_way_out_is_two_migrations(Provider provider)
    {
        const string trigger = "CREATE TRIGGER tr_lock ON Shed (Id);";
        const string dropTrigger = "DROP TRIGGER tr_lock ON Shed;";

        CollectionAssert.AreEqual(
            new[] { dropTrigger, "DROP ROUTINE bench;", "DROP ROUTINE saw;", "CREATE ROUTINE saw;" },
            Diff<StaleModels.AChain, StaleModels.AChangedSawAlone>(provider));
        CollectionAssert.AreEqual(
            new[] { "CREATE ROUTINE bench;", trigger },
            Diff<StaleModels.AChangedSawAlone, StaleModels.AChainOnAChangedSaw>(provider));

        // Down, the same two the other way round.
        CollectionAssert.AreEqual(
            new[] { dropTrigger, "DROP ROUTINE bench;" },
            Diff<StaleModels.AChainOnAChangedSaw, StaleModels.AChangedSawAlone>(provider));
        CollectionAssert.AreEqual(
            new[] { "DROP ROUTINE saw;", "CREATE ROUTINE saw;", "CREATE ROUTINE bench;", trigger },
            Diff<StaleModels.AChangedSawAlone, StaleModels.AChain>(provider));
    }

    /// <summary>
    /// The control: the trigger is changed too, so it is rebuilt anyway, dropped before saw and
    /// created after it. Nothing stays, and nothing is refused.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Where_every_object_that_needs_it_is_rebuilt_anyway_nothing_is_refused(Provider provider)
    {
        CollectionAssert.AreEqual(
            new[] { "DROP TRIGGER tr_lock ON Shed;", "DROP ROUTINE saw;", "CREATE ROUTINE saw;", "CREATE TRIGGER tr_lock ON Shed (Lock);" },
            Diff<StaleModels.CallsSaw, StaleModels.ChangedTriggerCallsAChangedSaw>(provider));
        CollectionAssert.AreEqual(
            new[] { "DROP TRIGGER tr_lock ON Shed;", "DROP ROUTINE saw;", "CREATE ROUTINE saw;", "CREATE TRIGGER tr_lock ON Shed (Id);" },
            Diff<StaleModels.ChangedTriggerCallsAChangedSaw, StaleModels.CallsSaw>(provider));
    }

    /// <summary>The control the other way: nothing the trigger needs is touched, so a model against its own snapshot is still no migration.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_model_against_its_own_snapshot_is_still_no_migration(Provider provider)
    {
        using var context = Context<StaleModels.AChainOnAChangedSaw>(provider);
        var differ = context.GetService<IMigrationsModelDiffer>();

        Assert.AreEqual(0, differ.GetDifferences(SchemaOperationPlannerTests.Snapshot(context), SchemaOperationPlannerTests.Model(context)).Count);
        Assert.AreEqual(0, differ.GetDifferences(SchemaOperationPlannerTests.Model(context), SchemaOperationPlannerTests.Snapshot(context)).Count);
    }

    /// <summary>On a TPC root the trigger is one in each table, and every copy stays: refused as the one declaration it is, both ways.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Copies_of_a_TPC_root_that_stay_are_refused(Provider provider)
    {
        const string stale = $"Test.Guard trigger 'tr_lock' on CodoMetis.EFCore.SchemaKit.Tests.Migrations.Vehicle stays and needs {Saw}, which the migration drops";
        StringAssert.Contains(Refused<StaleModels.OnTpcCallsSaw, StaleModels.OnTpcCallsAChangedSaw>(provider), stale);
        StringAssert.Contains(Refused<StaleModels.OnTpcCallsAChangedSaw, StaleModels.OnTpcCallsSaw>(provider), stale);
    }

    /// <summary>
    /// What is needed is taken away by an operation of EF Core's, and created again: the domain
    /// reads the shed, and its contributor says the rename of a column loses it. Bench stays on
    /// the domain that went: refused. A domain is created before the tables, so nothing but its
    /// loss says it is gone.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_that_stays_while_what_it_needs_is_lost_is_refused(Provider provider)
    {
        using var from = Context<StaleModels.BenchNeedsADomain>(provider, DomainLost);
        using var to = Context<StaleModels.BenchNeedsADomainOnAnAlteredShed>(provider, DomainLost);
        var domain = (TestDomainContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Domain")!;
        domain.ImpactOverride = change => change is BaseChange.ColumnRenamed ? new Impact.Lost() : new Impact.Unaffected();

        try
        {
            StringAssert.Contains(
                Assert.ThrowsExactly<InvalidOperationException>(() => to.GetService<IMigrationsModelDiffer>()
                    .GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to))).Message,
                $"{Bench} stays and needs Test.Domain domain {{\"name\":\"dom\"}} of the model, which an operation of EF Core's in the migration takes away");
        }
        finally
        {
            domain.ImpactOverride = null;
        }
    }

    private static void DomainLost(IServiceCollection services) => Needing(services);

    /// <summary>
    /// The mirror of the need that appears: what tables are made of is dropped after the changes
    /// in place, so bench, changed in place to need nothing, has given up the domain before its
    /// drop runs, and nothing is refused. Its neighbour is refused: bench still needs the domain
    /// that is dropped, which only a model that is not the context's own, a snapshot, can say.
    /// And a domain lost by an operation of EF Core's, which runs before the change, is refused
    /// also where the target no longer declares it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_need_given_up_on_what_is_dropped_after_the_tables_is_refused_only_where_the_target_still_names_it(Provider provider)
    {
        CollectionAssert.AreEqual(
            new[] { "ALTER ROUTINE bench;", "DROP DOMAIN dom;" },
            Diff<StaleModels.BenchNeedsADomain, StaleModels.BenchWithoutADomain>(provider, InPlace));

        using (var own = Context<StaleModels.BenchNeedsADomain>(provider, InPlace))
        using (var snapshot = Context<StaleModels.BenchNeedsAMissingDomain>(provider, InPlace))
        {
            StringAssert.Contains(
                Assert.ThrowsExactly<InvalidOperationException>(() => own.GetService<IMigrationsModelDiffer>()
                    .GetDifferences(SchemaOperationPlannerTests.Model(own), SchemaOperationPlannerTests.Model(snapshot))).Message,
                $"{Bench} stays and needs {Domain}, which the migration drops");
        }

        using var from = Context<StaleModels.BenchNeedsADomain>(provider, InPlaceDomainLost);
        using var to = Context<StaleModels.BenchWithoutADomainOnAnAlteredShed>(provider, InPlaceDomainLost);
        var domain = (TestDomainContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Domain")!;
        domain.ImpactOverride = change => change is BaseChange.ColumnRenamed ? new Impact.Lost() : new Impact.Unaffected();

        try
        {
            StringAssert.Contains(
                Assert.ThrowsExactly<InvalidOperationException>(() => to.GetService<IMigrationsModelDiffer>()
                    .GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to))).Message,
                $"{Bench} stays and needs {Domain}, which an operation of EF Core's in the migration takes away");
        }
        finally
        {
            domain.ImpactOverride = null;
        }
    }

    private static void InPlaceDomainLost(IServiceCollection services) => InPlace(services);

    /// <summary>
    /// A rename in place of what is needed keeps it: the contributor says it is the object it
    /// was. The trigger names it by its name, so it differs with it, and its own contributor is
    /// asked: a rebuild, around the rename. Nothing is refused.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_rename_in_place_of_what_is_needed_is_not_refused(Provider provider)
        => CollectionAssert.AreEqual(
            new[] { "DROP TRIGGER tr_lock ON Shed;", "ALTER ROUTINE saw RENAME TO sander;", "CREATE TRIGGER tr_lock ON Shed (Id);" },
            Diff<StaleModels.CallsSaw, StaleModels.CallsSander>(provider, InPlace));

    /// <summary>
    /// A need that disappears in the same diff: the trigger is changed in place to call nothing,
    /// and saw goes. Saw is dropped before EF Core's operations and the trigger changed after
    /// them, so the drop runs while the trigger still calls it: refused. Down is the need that
    /// appears: the trigger is changed in place to call saw, which is created after it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_need_that_disappears_or_appears_while_the_object_stays_is_refused(Provider provider)
    {
        StringAssert.Contains(
            RefusedWithTheTriggerInPlace<StaleModels.CallsSaw, StaleModels.CallsNothing>(provider),
            $"{TheTrigger} stays and needs {Saw}, which the migration drops");
        StringAssert.Contains(
            RefusedWithTheTriggerInPlace<StaleModels.CallsNothing, StaleModels.CallsSaw>(provider),
            $"{TheTrigger} stays and needs {Saw}, which the migration creates after the tables");
    }

    /// <summary>
    /// A routine that comes to need what the same migration creates after the tables is refused,
    /// since its change in place runs first; and one that comes to need what is created before
    /// the tables is not: it is there when the change runs. Nor is one that comes to need what
    /// was there all along.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_need_that_appears_is_refused_only_on_what_is_created_after_the_tables(Provider provider)
    {
        StringAssert.Contains(
            Refused<StaleModels.BenchWithoutSaw, StaleModels.BenchNeedsANewSaw>(provider, InPlace),
            $"{Bench} stays and needs {Saw}, which the migration creates after the tables");

        CollectionAssert.AreEqual(
            new[] { "CREATE TYPE board;", "ALTER ROUTINE bench;" },
            Diff<StaleModels.BenchWithoutBoard, StaleModels.BenchNeedsANewBoard>(provider, InPlace));
        CollectionAssert.AreEqual(
            new[] { "ALTER ROUTINE bench;" },
            Diff<StaleModels.BenchAlone, StaleModels.BenchNeedsPlank>(provider, InPlace));
    }

    private static string RefusedWithTheTriggerInPlace<TFrom, TTo>(Provider provider)
        where TFrom : IPlanModel
        where TTo : IPlanModel
    {
        using var from = Context<TFrom>(provider, TriggerInPlace);
        using var to = Context<TTo>(provider, TriggerInPlace);
        var guard = (TestGuardContributor)to.GetService<SchemaContributorRegistry>().Find("Test.Guard")!;
        guard.PlanOverride = sql =>
        {
            sql.Statement($"ALTER TRIGGER tr_lock");
            return new SchemaChange.InPlace();
        };

        try
        {
            return Assert.ThrowsExactly<InvalidOperationException>(() => to.GetService<IMigrationsModelDiffer>()
                .GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to))).Message;
        }
        finally
        {
            guard.PlanOverride = null;
        }
    }

    // A configuration of its own, since a contributor's override lives as long as the service provider the configuration shares.
    private static void TriggerInPlace(IServiceCollection services) => Needing(services);

    private static void InPlace(IServiceCollection services)
        => services.AddSchemaContributor<InPlaceRoutineContributor>().AddSchemaContributor<TestTypeContributor>();

    /// <summary>A routine changed in place: renamed, or altered for what else changed.</summary>
    /// <summary>
    /// The exemption ends where the drop goes early (#115): a code whose sequence the same
    /// migration drops is dropped ahead of that, and so ahead of the change that gives it up.
    /// With the sequence staying, the code goes last, and nothing is refused.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_need_given_up_on_what_goes_ahead_of_its_sequence_is_refused(Provider provider)
    {
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => Diff<StaleModels.BenchNeedsACode, StaleModels.BenchWithoutADomain>(provider, InPlaceWithCodes)).Message,
            $"{Bench} stays and needs Test.Code code");

        CollectionAssert.AreEqual(
            new[] { "ALTER ROUTINE bench;", "DROP CODE code;" },
            Diff<StaleModels.BenchNeedsACode, StaleModels.BenchBesideTheSequence>(provider, InPlaceWithCodes));
    }

    private static void InPlaceWithCodes(IServiceCollection services)
    {
        InPlace(services);
        services.AddSchemaContributor<TestCodeContributor>();
    }

    private sealed class InPlaceRoutineContributor(SchemaContributorDependencies dependencies) : TestRoutineContributor(dependencies)
    {
        protected override SchemaChange Plan(TestNeedyDescriptor from, TestNeedyDescriptor to, SchemaSql sql)
        {
            if (!from.Name.Equals(to.Name))
                sql.Statement($"ALTER ROUTINE {from.Name} RENAME TO {to.Name.Name}");
            else
                sql.Statement($"ALTER ROUTINE {to.Name}");
            return new SchemaChange.InPlace();
        }
    }
}
