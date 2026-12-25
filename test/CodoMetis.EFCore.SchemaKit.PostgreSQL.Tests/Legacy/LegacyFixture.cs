using System.Runtime.Loader;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using NpgsqlTypes;

// The consumer's own namespace: its types are the same before and after the move, and the
// scaffolded files name its context.
namespace Legacy5x
{
    public sealed class Booking
    {
        public int Id { get; set; }
        public int RoomId { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
    }

    public sealed class Shift
    {
        public int Id { get; set; }
        public int WorkerId { get; set; }
        public int SiteId { get; set; }
        public string Kind { get; set; } = "";
        public NpgsqlRange<DateOnly> During { get; set; }
        public DateOnly? CancelledOn { get; set; }
    }

    public sealed class Term
    {
        public NpgsqlRange<DateOnly> Span { get; set; }
    }

    public sealed class Lease
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public Term Term { get; set; } = new();
    }

    public sealed class Slot
    {
        public int Id { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
    }

    public abstract class Vehicle
    {
        public int Id { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
    }

    public sealed class Car : Vehicle;

    public sealed class Truck : Vehicle;

    public class Rental
    {
        public int Id { get; set; }
        public int UnitId { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
    }

    public sealed class CarRental : Rental;

    public sealed class BoatRental : Rental;

    public abstract class Permit
    {
        public int Id { get; set; }
        public int HolderId { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
    }

    public sealed class ParkingPermit : Permit;

    public sealed class FishingPermit : Permit;

    /// <summary>The same for the snapshot of the two TPC hierarchies.</summary>
    public abstract class TpcContext : DbContext;

    /// <summary>What the scaffolded files' <c>[DbContext]</c> names. Nothing is made of it.</summary>
    public abstract class LegacyContext : DbContext;

    /// <summary>The same for the snapshot of the kinds nothing reads yet.</summary>
    public abstract class OtherKindsContext : DbContext;
}

// The entity types of this one are the generator's own file (Generator/LeavingTypes.cs).
namespace Legacy5x.Leaving
{
    /// <summary>The same for the snapshot of what a declaration here is refused for (#545).</summary>
    public abstract class LeavingContext : DbContext;
}

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy
{
    using Legacy5x;

    /// <summary>A context of the consumer's entity types alone, with SchemaKit wired.</summary>
    public sealed class Moved<TModel>(DbContextOptions<Moved<TModel>> options) : DbContext(options)
        where TModel : ITestModel
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => TModel.Build(modelBuilder);
    }

    /// <summary>
    /// The model of <c>test/Fixtures/ComplexIndexes5x/Generator/Model.cs</c> as it is written after
    /// the move, and what is varied about it.
    /// </summary>
    public static class MovedModels
    {
        private static void Tables(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Booking>();
            modelBuilder.Entity<Shift>(shift =>
            {
                shift.ToTable("shifts", "ops");
                shift.Property(x => x.WorkerId).HasColumnName("worker_id");
                shift.Property(x => x.SiteId).HasColumnName("site_id");
                shift.Property(x => x.Kind).HasColumnName("kind");
                shift.Property(x => x.During).HasColumnName("during");
                shift.Property(x => x.CancelledOn).HasColumnName("cancelled_on");
            });
            modelBuilder.Entity<Lease>().ComplexProperty(x => x.Term);
            modelBuilder.Entity<Slot>();
        }

        private static void Bookings(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Booking>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.During))]);

        private static void Leases(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Lease>().DeclarePostgres(pg =>
                [pg.Exclusion(pg.Equal(x => x.Code.ToLower()).Overlaps(x => x.Term.Span), deferral: Deferral.InitiallyImmediate)]);

        private static void Slots(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Slot>().DeclarePostgres(pg => [pg.SpGistExclusion(x => x.During)]);

        private static PgDeclaration<Shift, PgExclusion.Gist> Active(PgSchema<Shift> pg) => pg.Exclusion(
            pg.Equal(x => x.WorkerId).Overlaps(x => x.During),
            where: x => x.CancelledOn == null,
            deferral: Deferral.InitiallyDeferred,
            name: "ex_shift_active");

        private static PgDeclaration<Shift, PgExclusion.Gist> Site(PgSchema<Shift> pg, string name = "ex_shift_site") => pg.Exclusion(
            pg.Equal(x => x.WorkerId).Equal(x => x.SiteId).Overlaps(x => x.During),
            where: x => x.Kind != "draft",
            name: name);

        /// <summary>Every constraint of the 5.x model, declared with SchemaKit.</summary>
        public sealed class Declared : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Tables(modelBuilder);
                Bookings(modelBuilder);
                modelBuilder.Entity<Shift>().DeclarePostgres(pg => [Active(pg), Site(pg)]);
                Leases(modelBuilder);
                Slots(modelBuilder);
            }
        }

        /// <summary>
        /// <see cref="Declared" /> with the one expression 5.x took as SQL kept as SQL, in the text
        /// it had there (issue 220).
        /// </summary>
        public sealed class DeclaredWithTheSqlOf5x : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Tables(modelBuilder);
                Bookings(modelBuilder);
                modelBuilder.Entity<Shift>().DeclarePostgres(pg => [Active(pg), Site(pg)]);
                modelBuilder.Entity<Lease>().DeclarePostgres(pg =>
                    [pg.Exclusion(pg.Equal(x => Sql.Raw<string>("lower(\"Code\")")).Overlaps(x => x.Term.Span), deferral: Deferral.InitiallyImmediate)]);
                Slots(modelBuilder);
            }
        }

        private static void Hierarchies(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Rental>().UseTpcMappingStrategy().ToTable("rentals");
            modelBuilder.Entity<CarRental>().ToTable("car_rentals");
            modelBuilder.Entity<BoatRental>().ToTable("boat_rentals");
            modelBuilder.Entity<Permit>().UseTpcMappingStrategy();
            modelBuilder.Entity<ParkingPermit>().ToTable("parking_permits");
            modelBuilder.Entity<FishingPermit>().ToTable("fishing_permits");
        }

        /// <summary>
        /// The model of <c>Generator/Tpc.cs</c> after the move: each constraint declared once, on
        /// the type 5.x had it on, and a copy of it in every table of the hierarchy below.
        /// </summary>
        public sealed class TpcDeclared : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Hierarchies(modelBuilder);
                modelBuilder.Entity<Rental>().DeclarePostgres(pg =>
                [
                    pg.Exclusion(pg.Equal(x => x.UnitId).Overlaps(x => x.During), name: "ex_rental"),
                    pg.Exclusion(pg.Overlaps(x => x.During)),
                ]);
                modelBuilder.Entity<Permit>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.HolderId).Overlaps(x => x.During), name: "ex_permit")]);
            }
        }

        /// <summary>The two hierarchies with nothing declared.</summary>
        public sealed class TpcNothingDeclared : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Hierarchies(modelBuilder);
        }

        /// <summary>The tables alone: what a consumer has who swapped the packages and declared nothing yet.</summary>
        public sealed class NothingDeclared : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Tables(modelBuilder);
        }

        /// <summary><see cref="Declared" /> with one constraint under another name.</summary>
        public sealed class OneRenamed : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Tables(modelBuilder);
                Bookings(modelBuilder);
                modelBuilder.Entity<Shift>().DeclarePostgres(pg => [Active(pg), Site(pg, "ex_shift_per_site")]);
                Leases(modelBuilder);
                Slots(modelBuilder);
            }
        }

        /// <summary><see cref="Declared" /> with one constraint's condition widened: drafts count too.</summary>
        public sealed class OneWithoutItsCondition : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Tables(modelBuilder);
                Bookings(modelBuilder);
                modelBuilder.Entity<Shift>().DeclarePostgres(pg =>
                    [Active(pg), pg.Exclusion(pg.Equal(x => x.WorkerId).Equal(x => x.SiteId).Overlaps(x => x.During), name: "ex_shift_site")]);
                Leases(modelBuilder);
                Slots(modelBuilder);
            }
        }

        /// <summary>One table and one constraint: the range alone, under GiST.</summary>
        public sealed class SlotUnderGist : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => modelBuilder.Entity<Slot>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During))]);
        }

        /// <summary><see cref="SlotUnderGist" />, deferrable and checked at once.</summary>
        public sealed class SlotUnderGistDeferrable : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => modelBuilder.Entity<Slot>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), deferral: Deferral.InitiallyImmediate)]);
        }

        /// <summary><see cref="SlotUnderGist" />, deferrable and checked at commit.</summary>
        public sealed class SlotUnderGistDeferred : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => modelBuilder.Entity<Slot>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), deferral: Deferral.InitiallyDeferred)]);
        }

        /// <summary>One table and no constraint.</summary>
        public sealed class SlotAlone : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Slot>();
        }

        /// <summary><see cref="Declared" />, and the 5.x annotation still on one entity type.</summary>
        public sealed class DeclaredAndTheOldAnnotationKept : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Declared.Build(modelBuilder);
                modelBuilder.Entity<Slot>().HasAnnotation(
                    "CustomExclusion:Constraints", """[{"parts":[{"path":"During","op":"&&"}],"method":"spgist"}]""");
            }
        }
    }

    /// <summary>
    /// The files <c>EFCore.ComplexIndexes.PostgreSQL</c> 5.6.0 scaffolded for the model, compiled as
    /// they are checked in (<c>test/Fixtures/ComplexIndexes5x</c>): the snapshot a consumer's next
    /// diff starts from, and the migration their database was built by.
    /// </summary>
    internal static class LegacyFixture
    {
        private static readonly string Fixtures = Path.Combine(FindRoot(), "test", "Fixtures", "ComplexIndexes5x");

        /// <summary>The model with exclusion constraints, which the package reads.</summary>
        public static string Folder { get; } = Path.Combine(Fixtures, "Scaffolded");

        /// <summary>The model with what 5.x stores besides: indexes and a temporal constraint.</summary>
        public static string OtherKindsFolder { get; } = Path.Combine(Fixtures, "ScaffoldedOtherKinds");

        private static readonly Lazy<(ModelSnapshot Snapshot, Migration Migration)> Compiled = new(() => Compile(Folder));

        private static readonly Lazy<(ModelSnapshot Snapshot, Migration Migration)> CompiledOtherKinds = new(() => Compile(OtherKindsFolder));

        /// <summary>The model with exclusion constraints on two TPC hierarchies, a copy in every table (#189).</summary>
        public static string TpcFolder { get; } = Path.Combine(Fixtures, "ScaffoldedTpc");

        private static readonly Lazy<(ModelSnapshot Snapshot, Migration Migration)> CompiledTpc = new(() => Compile(TpcFolder));

        /// <summary>The 5.x snapshot of the TPC hierarchies as <c>dotnet ef</c> prepares it for a diff.</summary>
        public static IRelationalModel TpcSnapshot(DbContext context) => Prepare(context, CompiledTpc.Value.Snapshot.Model);

        /// <summary>What the 5.x migration of the TPC hierarchies does to a database, as 5.x scaffolded it.</summary>
        public static IReadOnlyList<MigrationOperation> TpcUp => CompiledTpc.Value.Migration.UpOperations;

        /// <summary>The model with every kind of index 5.x stored (#218).</summary>
        public static string IndexesFolder { get; } = Path.Combine(Fixtures, "ScaffoldedIndexes");

        private static readonly Lazy<(ModelSnapshot Snapshot, Migration Migration)> CompiledIndexes = new(() => Compile(IndexesFolder));

        /// <summary>The 5.x snapshot of the indexes as <c>dotnet ef</c> prepares it for a diff.</summary>
        public static IRelationalModel IndexesSnapshot(DbContext context) => Prepare(context, CompiledIndexes.Value.Snapshot.Model);

        /// <summary>The same snapshot as it is compiled, for a test that changes what it holds.</summary>
        public static IModel IndexesSnapshotModel => CompiledIndexes.Value.Snapshot.Model;

        /// <summary>What the 5.x migration of the indexes holds, as 5.x scaffolded it.</summary>
        public static IReadOnlyList<MigrationOperation> IndexesUp => CompiledIndexes.Value.Migration.UpOperations;

        /// <summary>
        /// The script 5.x's own generator wrote for that migration, statement by statement: what a
        /// database built by 5.x holds. It is the oracle for the readers (#218) and for the replay
        /// of the migration itself (#28): neither is held against a statement written here.
        /// </summary>
        public static IReadOnlyList<string> IndexesScript { get; } =
        [
            .. System.Text.RegularExpressions.Regex.Split(File.ReadAllText(Path.Combine(IndexesFolder, "Initial.sql")), @"\r?\n\s*\r?\n")
                .Select(statement => statement.Trim().TrimStart('\uFEFF'))
                .Where(statement => statement.Length > 0),
        ];

        /// <summary>
        /// The model whose unique indexes and exclusion constraints got one more condition from a
        /// convention, beside a condition of their own (#249), and the script 5.6.0 wrote for it.
        /// </summary>
        public static string ConventionFolder { get; } = Path.Combine(Fixtures, "ScaffoldedConvention");

        private static readonly Lazy<(ModelSnapshot Snapshot, Migration Migration)> CompiledConvention = new(() => Compile(ConventionFolder));

        /// <summary>The 5.x snapshot of that model as <c>dotnet ef</c> prepares it for a diff.</summary>
        public static IRelationalModel ConventionSnapshot(DbContext context) => Prepare(context, CompiledConvention.Value.Snapshot.Model);

        /// <summary>What the 5.x migration of that model holds, as 5.x scaffolded it.</summary>
        public static IReadOnlyList<MigrationOperation> ConventionUp => CompiledConvention.Value.Migration.UpOperations;

        /// <summary>The script 5.x's own generator wrote for it, statement by statement.</summary>
        public static IReadOnlyList<string> ConventionScript { get; } = Statements(Path.Combine(ConventionFolder, "Initial.sql"));

        /// <summary>
        /// Two migrations whose indexes only 5.x's SQL generator rendered (#28), each with an option
        /// of Npgsql's beside the parts, and the scripts the published 5.6.0 wrote for them.
        /// </summary>
        public static string ReplayFolder { get; } = Path.Combine(Fixtures, "ScaffoldedReplay");

        private static readonly Lazy<System.Reflection.Assembly> LoadedReplay = new(() => Load(ReplayFolder));

        /// <summary>The compiled migrations as a migrations assembly, for a context that applies them itself.</summary>
        public static System.Reflection.Assembly ReplayAssembly => LoadedReplay.Value;

        private static readonly Lazy<IReadOnlyList<Migration>> CompiledReplay = new(() => MigrationsOf(LoadedReplay.Value));

        private static IReadOnlyList<Migration> MigrationsOf(System.Reflection.Assembly assembly) =>
        [
            .. assembly.GetTypes()
                .Where(t => typeof(Migration).IsAssignableFrom(t))
                .OrderBy(t => t.GetCustomAttributes(typeof(MigrationAttribute), inherit: false).Cast<MigrationAttribute>().Single().Id, StringComparer.Ordinal)
                .Select(t => (Migration)Activator.CreateInstance(t)!),
        ];

        private static readonly Lazy<System.Reflection.Assembly> LoadedForeignKey = new(() => Load(Path.Combine(Fixtures, "ScaffoldedForeignKey")));

        private static readonly Lazy<IReadOnlyList<Migration>> CompiledForeignKey = new(() => MigrationsOf(LoadedForeignKey.Value));

        /// <summary>
        /// A temporal foreign key and the migration that takes it out (#478), both 5.6.0's:
        /// <c>Initial</c>, then <c>Removed</c>.
        /// </summary>
        public static IReadOnlyList<Migration> ForeignKey => CompiledForeignKey.Value;

        /// <summary>
        /// A consumer's context after the move: SchemaKit's wiring, and the migrations 5.x scaffolded
        /// as its migrations assembly. It applies and scripts them itself, through EF Core's migrator.
        /// </summary>
        public static Legacy5x.Replay.ReplayContext ReplayContext(string? connection = null)
            => new(new DbContextOptionsBuilder<Legacy5x.Replay.ReplayContext>()
                .ConfigureWarnings(w => w
                    .Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)
                    // The stand-in context has no model. What is measured is the migrations.
                    .Ignore(RelationalEventId.PendingModelChangesWarning))
                .UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit().MigrationsAssembly(ReplayAssembly))
                .Options);

        /// <summary>The two migrations in their order, as 5.x scaffolded them: <c>Initial</c>, then <c>Changed</c>.</summary>
        public static IReadOnlyList<Migration> Replay => CompiledReplay.Value;

        /// <summary>Every migration of the fixtures, each by its folder and its name.</summary>
        public static IReadOnlyList<(string Name, Migration Migration)> Scaffolded5x =>
        [
            ("Scaffolded/Initial", Compiled.Value.Migration),
            ("ScaffoldedOtherKinds/Initial", CompiledOtherKinds.Value.Migration),
            ("ScaffoldedTpc/Initial", CompiledTpc.Value.Migration),
            ("ScaffoldedIndexes/Initial", CompiledIndexes.Value.Migration),
            ("ScaffoldedConvention/Initial", CompiledConvention.Value.Migration),
            ("ScaffoldedLeaving/Initial", CompiledLeaving.Value.Migration),
            ("ScaffoldedReplay/Initial", Replay[0]),
            ("ScaffoldedReplay/Changed", Replay[1]),
            ("ScaffoldedForeignKey/Initial", ForeignKey[0]),
            ("ScaffoldedForeignKey/Removed", ForeignKey[1]),
        ];

        /// <summary>What 5.x's generator wrote from nothing to the second migration, and back to nothing: statement by statement.</summary>
        public static (IReadOnlyList<string> Up, IReadOnlyList<string> Down) ReplayScripts { get; } =
            (Statements(Path.Combine(ReplayFolder, "Up.sql")), Statements(Path.Combine(ReplayFolder, "Down.sql")));

        private static IReadOnlyList<string> Statements(string script) =>
        [
            .. System.Text.RegularExpressions.Regex.Split(File.ReadAllText(script), @"\r?\n\s*\r?\n")
                .Select(statement => statement.Trim().TrimStart('\uFEFF'))
                .Where(statement => statement.Length > 0),
        ];

        /// <summary>What 5.6.0 scaffolded and a declaration here is refused for (#545), an entity type for each.</summary>
        public static string LeavingFolder { get; } = Path.Combine(Fixtures, "ScaffoldedLeaving");

        private static readonly Lazy<(ModelSnapshot Snapshot, Migration Migration)> CompiledLeaving = new(() => Compile(LeavingFolder));

        /// <summary>
        /// That snapshot with what it holds for one entity type alone: read as it is, the first of
        /// its shapes to be refused would hide the others.
        /// </summary>
        public static IModel LeavingSnapshot(string entityType)
        {
            var model = ((ModelSnapshot)Activator.CreateInstance(CompiledLeaving.Value.Snapshot.GetType())!).Model;
            var kept = 0;
            foreach (var entity in ((IMutableModel)model).GetEntityTypes())
            foreach (var annotation in entity.GetAnnotations().Where(annotation => annotation.Name.StartsWith("Custom", StringComparison.Ordinal)).ToList())
            {
                if (entity.ShortName() == entityType) kept++;
                else entity.RemoveAnnotation(annotation.Name);
            }

            Assert.AreEqual(1, kept, $"5.6.0 stored nothing on {entityType}.");
            return model;
        }

        /// <summary>The names 5.6.0 gave the copies in a hundred TPC hierarchies (#545), one hierarchy to a line.</summary>
        public static string CopyNames { get; } = Path.Combine(Fixtures, "ScaffoldedCopyNames", "names.jsonl");
        public static string OrderedCopyNames { get; } = Path.Combine(Fixtures, "ScaffoldedCopyNames", "ordered.jsonl");

        /// <summary>The script 5.x's own generator wrote for it, statement by statement.</summary>
        public static IReadOnlyList<string> LeavingScript { get; } = Statements(Path.Combine(LeavingFolder, "Initial.sql"));

        /// <summary>
        /// The names 5.x's own script gave the objects of an entity type, a copy in a derived
        /// type's table among them: what the database has, whatever a snapshot is read as.
        /// </summary>
        public static string[] LeavingNames(string entityType)
        {
            var script = File.ReadAllText(Path.Combine(LeavingFolder, "Initial.sql"));
            var tables = ((IMutableModel)LeavingSnapshot(entityType)).GetEntityTypes()
                .Where(entity => entity.ShortName() == entityType || entity.BaseType?.ShortName() == entityType)
                .Select(entity => entity.GetTableName());
            string[] names =
            [
                .. from table in tables
                   from System.Text.RegularExpressions.Match made in System.Text.RegularExpressions.Regex.Matches(
                       script, $"""(?:CREATE INDEX "?(?<name>[^" ]+)"? ON "?{table}"? )|(?:ALTER TABLE "{table}" ADD CONSTRAINT "(?<name>[^"]+)")""")
                   select made.Groups["name"].Value,
            ];
            Assert.IsNotEmpty(names, $"The script names nothing of {entityType}.");
            return names;
        }

        /// <summary>The snapshot of the kinds nothing reads yet, as 5.x wrote it.</summary>
        public static IModel OtherKinds => CompiledOtherKinds.Value.Snapshot.Model;

        public static Moved<TModel> Context<TModel>(string? connection = null)
            where TModel : ITestModel
            => new(new DbContextOptionsBuilder<Moved<TModel>>()
                .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
                .UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit())
                .Options);

        /// <summary>The folder that holds the scaffolded ones.</summary>
        public static string All => Fixtures;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Type> Snapshots = new();

        /// <summary>The snapshot of a folder, a new one each time: for a test that changes what it holds.</summary>
        public static ModelSnapshot SnapshotOf(string folder)
            => (ModelSnapshot)Activator.CreateInstance(Snapshots.GetOrAdd(folder, path => Load(path).GetTypes().Single(t => typeof(ModelSnapshot).IsAssignableFrom(t))))!;

        /// <summary>
        /// A context of <typeparamref name="TModel" /> that confirms what the first migration from the
        /// snapshot drops with nothing in its place (#479): each line the refusal prints, in the model.
        /// </summary>
        public static ModelOf Confirmed<TModel>(Func<DbContext, IRelationalModel> snapshot, string? connection = null)
            where TModel : ITestModel
            => ConfirmedDrops.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit()), TModel.Build, snapshot);

        /// <summary>The 5.x snapshot as <c>dotnet ef</c> prepares it for a diff.</summary>
        public static IRelationalModel Snapshot(DbContext context) => Prepare(context, Compiled.Value.Snapshot.Model);

        /// <summary>A model as the source of a diff.</summary>
        public static IRelationalModel Prepare(DbContext context, IModel model)
            => context.GetService<IModelRuntimeInitializer>().Initialize(model, designTime: true, validationLogger: null).GetRelationalModel();

        /// <summary>What the 5.x migration does to a database, statement by statement as 5.x scaffolded it.</summary>
        public static IReadOnlyList<MigrationOperation> Up => Compiled.Value.Migration.UpOperations;

        /// <summary>The way back, as 5.x scaffolded it.</summary>
        public static IReadOnlyList<MigrationOperation> Down => Compiled.Value.Migration.DownOperations;

        /// <summary>The 5.x migration of the kinds nothing reads yet: Up, then Down.</summary>
        public static (IReadOnlyList<MigrationOperation> Up, IReadOnlyList<MigrationOperation> Down) OtherKindsMigration
            => (CompiledOtherKinds.Value.Migration.UpOperations, CompiledOtherKinds.Value.Migration.DownOperations);

        /// <summary>What <c>migrations add</c> scaffolds for the consumer's first migration after the move.</summary>
        public static IReadOnlyList<MigrationOperation> DiffTo<TModel>()
            where TModel : ITestModel
        {
            using var context = Context<TModel>();
            return context.GetService<IMigrationsModelDiffer>().GetDifferences(Snapshot(context), context.Relational());
        }

        /// <summary><see cref="DiffTo{TModel}" /> with the drops confirmed of what the model has nothing in place of.</summary>
        public static IReadOnlyList<MigrationOperation> ConfirmedDiffTo<TModel>()
            where TModel : ITestModel
        {
            using var context = Confirmed<TModel>(Snapshot);
            return context.GetService<IMigrationsModelDiffer>().GetDifferences(Snapshot(context), context.Relational());
        }

        /// <summary>
        /// The diff from a model written here to <typeparamref name="TModel" />: for what a 5.x
        /// project could have stored and the fixture does not hold. The drops are confirmed: what is
        /// asked here is what the snapshot is read as.
        /// </summary>
        public static IReadOnlyList<MigrationOperation> DiffFrom<TModel>(Action<ModelBuilder> source)
            where TModel : ITestModel
        {
            using var plain = Context<TModel>();
            var builder = new ModelBuilder(plain.GetService<IConventionSetBuilder>().CreateConventionSet());
            source(builder);
            var stored = builder.FinalizeModel();
            using var context = Confirmed<TModel>(now => Prepare(now, stored));
            return context.GetService<IMigrationsModelDiffer>().GetDifferences(Prepare(context, stored), context.Relational());
        }

        private static (ModelSnapshot, Migration) Compile(string folder)
        {
            var assembly = Load(folder);
            var snapshot = (ModelSnapshot)Activator.CreateInstance(assembly.GetTypes().Single(t => typeof(ModelSnapshot).IsAssignableFrom(t)))!;
            var migration = (Migration)Activator.CreateInstance(assembly.GetTypes().Single(t => typeof(Migration).IsAssignableFrom(t)))!;
            migration.ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";
            return (snapshot, migration);
        }

        private static System.Reflection.Assembly Load(string folder)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.Location.Length > 0).Select(a => a.Location))
                .Append(typeof(LegacyFixture).Assembly.Location)
                .Distinct()
                .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path));

            // The scaffolded files and nothing else: the context they name is this assembly's.
            var compilation = CSharpCompilation.Create(
                $"Legacy5x_{Guid.NewGuid():N}",
                Directory.GetFiles(folder, "*.cs").Order(StringComparer.Ordinal).Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file)),
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

            stream.Position = 0;
            return new AssemblyLoadContext("legacy5x", isCollectible: false).LoadFromStream(stream);
        }

        private static string FindRoot()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "global.json")) && Directory.Exists(Path.Combine(directory.FullName, "src")))
                    return directory.FullName;

            throw new InvalidOperationException($"No repository root (global.json beside src/) above {AppContext.BaseDirectory}.");
        }
    }
}
