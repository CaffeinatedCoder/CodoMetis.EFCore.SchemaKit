using System.Runtime.Loader;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

// The consumer's own namespace and types: the same before and after the move, and the scaffolded
// files name its context.
namespace Legacy5xSqlServer
{
    public sealed class Contact
    {
        public string Phone { get; set; } = "";
        public string City { get; set; } = "";
        public string? Fax { get; set; }
    }

    public sealed class Account
    {
        public int Id { get; set; }
        public string Email { get; set; } = "";
        public string? Nick { get; set; }
        public string Kind { get; set; } = "";
        public string Title { get; set; } = "";
        public int GranteeId { get; set; }
        public int Rank { get; set; }
        public int? Score { get; set; }
        public DateOnly? DeletedOn { get; set; }
        public DateTime CreatedAt { get; set; }
        public Contact Contact { get; set; } = new();
    }

    public sealed class Ledger
    {
        public int Id { get; set; }
        public DateTime BookedAt { get; set; }
        public int? Number { get; set; }
        public string Memo { get; set; } = "";
    }

    public sealed class Member
    {
        public int Id { get; set; }
        public string Handle { get; set; } = "";
        public string? Badge { get; set; }
        public int TeamId { get; set; }
        public DateOnly? LeftOn { get; set; }
    }

    public class Vehicle
    {
        public int Id { get; set; }
        public string Plate { get; set; } = "";
        public string? Vin { get; set; }
        public int OwnerId { get; set; }
    }

    public sealed class Car : Vehicle;

    public sealed class Boat : Vehicle;

    /// <summary>What the scaffolded files' <c>[DbContext]</c> names. Nothing is made of it.</summary>
    public abstract class IndexesContext : DbContext;
}

// The entity types of this one are the generator's own file (Generator/LeavingTypes.cs).
namespace Legacy5xSqlServer.Leaving
{
    /// <summary>The same for the snapshot of the filters a declaration here is refused for (#545).</summary>
    public abstract class LeavingContext : DbContext;
}

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Legacy
{
    using Legacy5xSqlServer;

    /// <summary>
    /// The model of <c>test/Fixtures/ComplexIndexes5xSqlServer/Generator/Indexes.cs</c> after the
    /// move: the same tables, and each index 5.x stored declared with SchemaKit.
    /// </summary>
    public static class MovedIndexes
    {
        /// <summary>The tables, as the generator maps them.</summary>
        public static ModelBuilder Tables(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Account>(account =>
            {
                account.ToTable("accounts");
                account.Property(x => x.Email).HasMaxLength(200);
                account.Property(x => x.Nick).HasMaxLength(100);
                account.Property(x => x.Kind).HasMaxLength(50);
                account.Property(x => x.Title).HasMaxLength(200);
                account.ComplexProperty(x => x.Contact, contact =>
                {
                    contact.Property(x => x.City).HasMaxLength(100);
                    contact.Property(x => x.Phone).HasMaxLength(50);
                    contact.Property(x => x.Fax).HasMaxLength(50);
                });
            });
            modelBuilder.Entity<Ledger>(ledger =>
            {
                ledger.ToTable("ledgers", "fin");
                ledger.HasKey(x => x.Id).IsClustered(false);
                ledger.Property(x => x.Memo).HasMaxLength(100);
            });
            modelBuilder.Entity<Member>(member =>
            {
                member.ToTable("members");
                member.Property(x => x.Handle).HasMaxLength(100);
                member.Property(x => x.Badge).HasMaxLength(100);
            });
            modelBuilder.Entity<Vehicle>(vehicle =>
            {
                vehicle.UseTpcMappingStrategy().ToTable("vehicles");
                vehicle.Property(x => x.Plate).HasMaxLength(20);
                vehicle.Property(x => x.Vin).HasMaxLength(20);
            });
            modelBuilder.Entity<Car>().ToTable("cars");
            modelBuilder.Entity<Boat>().ToTable("boats");
            return modelBuilder;
        }

        /// <summary>
        /// The condition 5.x's <c>AddComplexIndexFilter</c> added to every unique index of
        /// <see cref="Member" />: <c>Redeclare</c> with <c>AndWhere</c>, over every type it is
        /// asked of, as a convention's loop writes it.
        /// </summary>
        public static void Convention(ModelBuilder modelBuilder)
        {
            var stayed = SqlServerSchema.Where<object>(x => Sql.Raw<bool>("{LeftOn} IS NULL")).Predicate;
            modelBuilder.Entity<Member>().Metadata.Redeclare<SqlServerIndex>(index =>
                index is SqlServerIndex.Nonclustered { Unique: true } unique ? unique.AndWhereUnchecked(stayed) : index);
        }

        /// <summary>
        /// Every index of the 5.x model, declared with SchemaKit. SQL 5.x took as written is
        /// <c>Sql.Raw</c> here, and the filter <c>IS NOT NULL</c> it gave a unique index over
        /// columns that can be null is the lambda that says it.
        /// </summary>
        public sealed class Declared : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, nullFilters: true);
        }

        /// <summary>
        /// <see cref="Declared" /> without the filter <c>IS NOT NULL</c> on the six unique indexes
        /// 5.x gave it: what a consumer declares who takes EF Core's rule for its own indexes as
        /// SchemaKit's.
        /// </summary>
        public sealed class WithoutTheNullFilters : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, nullFilters: false);
        }

        private static void Declare(ModelBuilder modelBuilder, bool nullFilters)
        {
                Tables(modelBuilder);

                modelBuilder.Entity<Account>().DeclareSqlServer(ss =>
                [
                    ss.Nonclustered(x => x.Contact.City),
                    ss.Nonclustered(x => x.Contact.Phone, unique: true, where: x => Sql.Raw<bool>("{DeletedOn} IS NULL"), name: "ux_account_phone"),
                    ss.Nonclustered(
                        x => x.Contact.Fax,
                        unique: true,
                        where: nullFilters ? x => x.Contact.Fax != null : null,
                        include: [x => x.Rank],
                        fillFactor: 80,
                        online: true,
                        sortInTempDb: true,
                        compression: Compression.Row,
                        name: "ux_account_fax"),
                    ss.Nonclustered(x => x.Email, unique: true, where: x => Sql.Raw<bool>("[DeletedOn] IS NULL"), name: "ux_account_email_active"),
                    ss.Nonclustered(x => x.Email, name: "ix_account_email_all"),
                    ss.Nonclustered([ss.Key(x => x.GranteeId), ss.Key(x => x.Kind)], unique: true),
                    ss.Nonclustered([ss.Key(x => x.Kind), ss.Key(x => x.Rank).Desc()]),
                    ss.Nonclustered(x => x.Nick, unique: true, where: nullFilters ? x => x.Nick != null : null, name: "ux_account_nick"),
                    ss.Nonclustered([ss.Key(x => x.Kind), ss.Key(x => x.Nick), ss.Key(x => x.Score)], unique: true, where: nullFilters ? x => x.Nick != null && x.Score != null : null),
                    ss.Nonclustered(x => x.Score, unique: true, where: x => Sql.Raw<bool>("{Rank} > 0"), name: "ux_account_score_ranked"),
                    ss.Nonclustered(
                        [ss.Key(x => x.Title), ss.Key(x => x.Nick)],
                        include: [x => x.Rank, x => x.Contact.City, x => x.Contact.Phone],
                        fillFactor: 70,
                        online: true,
                        sortInTempDb: true,
                        compression: Compression.Page),
                    ss.Nonclustered(x => x.Rank, compression: Compression.None, name: "ix_account_rank"),
                    ss.Nonclustered(
                        [ss.Key(x => x.GranteeId), ss.Key(x => x.Rank)],
                        where: x => Sql.Raw<bool>("{DeletedOn} IS NOT NULL AND {Kind} = 'federated'"),
                        name: "ix_account_federated"),
                    ss.Nonclustered([ss.Key(x => x.CreatedAt).Desc()], where: x => Sql.Raw<bool>("[Score] IS NOT NULL")),
                ]);

                modelBuilder.Entity<Ledger>().DeclareSqlServer(ss =>
                [
                    ss.Clustered([ss.Key(x => x.BookedAt), ss.Key(x => x.Number).Desc()], unique: true, fillFactor: 90, sortInTempDb: true, compression: Compression.Page, name: "cx_ledger"),
                    ss.Nonclustered(x => x.Memo),
                ]);

                modelBuilder.Entity<Member>().DeclareSqlServer(ss =>
                [
                    ss.Nonclustered(x => x.Handle, unique: true),
                    ss.Nonclustered(x => x.Badge, unique: true),
                    ss.Nonclustered([ss.Key(x => x.TeamId), ss.Key(x => x.Handle)], unique: true, where: x => Sql.Raw<bool>("{TeamId} > 0")),
                    ss.Nonclustered(x => x.TeamId),
                ]);
                Convention(modelBuilder);

                modelBuilder.Entity<Vehicle>().DeclareSqlServer(ss =>
                [
                    ss.Nonclustered(x => x.Plate, unique: true, name: "ux_vehicle_plate"),
                    ss.Nonclustered(x => x.Vin, unique: true, where: nullFilters ? x => x.Vin != null : null),
                    ss.Nonclustered(x => x.OwnerId),
                ]);
        }

        /// <summary>The tables alone: what a consumer has who swapped the packages and declared nothing yet.</summary>
        public sealed class NothingDeclared : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Tables(modelBuilder);
        }
    }

    /// <summary>
    /// The files <c>EFCore.ComplexIndexes.SqlServer</c> 5.6.0 scaffolded for the model, compiled as
    /// they are checked in (<c>test/Fixtures/ComplexIndexes5xSqlServer/ScaffoldedIndexes</c>): the
    /// snapshot a consumer's next diff starts from, the migration their database was built by,
    /// and the script EF Core's generator wrote for that migration.
    /// </summary>
    internal static class LegacyFixture
    {
        /// <summary>The folder of the scaffolded files.</summary>
        public static string Folder { get; } = Path.Combine(FindRoot(), "test", "Fixtures", "ComplexIndexes5xSqlServer", "ScaffoldedIndexes");

        private static readonly Lazy<(ModelSnapshot Snapshot, Migration Migration)> Compiled = new(() => Compile(Folder));

        private static readonly Lazy<Type> CompiledLeaving = new(() => Compile(Path.Combine(Path.GetDirectoryName(Folder)!, "ScaffoldedLeaving")).Item1.GetType());

        /// <summary>
        /// What 5.6.0 scaffolded and a declaration here is refused for (#545), for one entity type
        /// alone: read as it is, the first shape to be refused would hide the others.
        /// </summary>
        public static IModel LeavingSnapshot(string entityType)
        {
            var model = ((ModelSnapshot)Activator.CreateInstance(CompiledLeaving.Value)!).Model;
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

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Type> Snapshots = new();

        /// <summary>The snapshot of a folder, a new one each time: for a test that changes what it holds.</summary>
        public static ModelSnapshot SnapshotOf(string folder)
            => (ModelSnapshot)Activator.CreateInstance(Snapshots.GetOrAdd(folder, path => Compile(path).Item1.GetType()))!;

        /// <summary>The name 5.x's own script gave the index of one of those entity types.</summary>
        public static string LeavingName(string entityType)
        {
            var table = LeavingSnapshot(entityType).GetEntityTypes().Single(entity => entity.ShortName() == entityType).GetTableName();
            var script = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Folder)!, "ScaffoldedLeaving", "Initial.sql"));
            return Regex.Match(script, $@"CREATE INDEX \[(?<name>[^\]]+)\] ON \[{table}\] ").Groups["name"] is { Success: true } name
                ? name.Value
                : throw new AssertFailedException($"The script names nothing of {entityType}.");
        }

        /// <summary>
        /// A context of <typeparamref name="TModel" /> that confirms what the first migration from the
        /// snapshot drops with nothing in its place (#479): each line the refusal prints, in the model.
        /// </summary>
        public static ModelOf Confirmed<TModel>(Func<DbContext, IRelationalModel> snapshot)
            where TModel : ITestModel
            => ConfirmedDrops.Context(options => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit()), TModel.Build, snapshot);

        /// <summary>The 5.x snapshot as <c>dotnet ef</c> prepares it for a diff.</summary>
        public static IRelationalModel Snapshot(DbContext context) => Prepare(context, Compiled.Value.Snapshot.Model);

        /// <summary>What the 5.x migration holds, as 5.x scaffolded it: Up, then Down.</summary>
        public static (IReadOnlyList<MigrationOperation> Up, IReadOnlyList<MigrationOperation> Down) Migration
            => (Compiled.Value.Migration.UpOperations, Compiled.Value.Migration.DownOperations);

        /// <summary>The migration's target model, from its designer file, as the migrator hands it to the generator.</summary>
        public static IModel TargetModel(DbContext context)
            => context.GetService<IModelRuntimeInitializer>().Initialize(Compiled.Value.Migration.TargetModel!, designTime: true, validationLogger: null);

        /// <summary>
        /// The script EF Core's generator wrote for that migration with 5.x's differ in front, batch
        /// by batch: what a database built by 5.x holds. The oracle for the readers: 5.x on SQL
        /// Server had no generator of its own, and nothing here is held against a statement
        /// written by SchemaKit.
        /// </summary>
        public static string Script { get; } = File.ReadAllText(Path.Combine(Folder, "Initial.sql"));

        /// <summary>The statements of the script that create an index.</summary>
        public static IReadOnlyList<string> IndexStatements { get; } =
        [
            .. Regex.Split(Script, @"^GO\s*$", RegexOptions.Multiline)
                .SelectMany(batch => batch.Split('\n'))
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("CREATE ", StringComparison.Ordinal) && line.Contains(" INDEX ", StringComparison.Ordinal)),
        ];

        /// <summary>A model as the source of a diff.</summary>
        public static IRelationalModel Prepare(DbContext context, IModel model)
            => context.GetService<IModelRuntimeInitializer>().Initialize(model, designTime: true, validationLogger: null).GetRelationalModel();

        /// <summary>
        /// The diff from a model written here to <typeparamref name="TModel" />: for what a 5.x
        /// project could have stored and the fixture does not hold. The drops are confirmed: what is
        /// asked here is what the snapshot is read as.
        /// </summary>
        public static IReadOnlyList<MigrationOperation> DiffFrom<TModel>(Action<ModelBuilder> source)
            where TModel : ITestModel
        {
            using var plain = Contexts.Of<TModel>();
            var builder = new ModelBuilder(plain.GetService<IConventionSetBuilder>().CreateConventionSet());
            source(builder);
            var stored = builder.FinalizeModel();
            using var context = Confirmed<TModel>(now => Prepare(now, stored));
            return context.GetService<IMigrationsModelDiffer>().GetDifferences(Prepare(context, stored), context.Relational());
        }

        private static (ModelSnapshot, Migration) Compile(string folder)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.Location.Length > 0).Select(a => a.Location))
                .Append(typeof(LegacyFixture).Assembly.Location)
                .Append(typeof(DataCompressionType).Assembly.Location)
                .Distinct()
                .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path));

            // The scaffolded files and nothing else: the context they name is this assembly's.
            var compilation = CSharpCompilation.Create(
                $"Legacy5xSqlServer_{Guid.NewGuid():N}",
                Directory.GetFiles(folder, "*.cs").Order(StringComparer.Ordinal).Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file)),
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

            stream.Position = 0;
            var assembly = new AssemblyLoadContext("legacy5x-sqlserver", isCollectible: false).LoadFromStream(stream);
            var snapshot = (ModelSnapshot)Activator.CreateInstance(assembly.GetTypes().Single(t => typeof(ModelSnapshot).IsAssignableFrom(t)))!;
            var migration = (Migration)Activator.CreateInstance(assembly.GetTypes().Single(t => typeof(Migration).IsAssignableFrom(t)))!;
            migration.ActiveProvider = "Microsoft.EntityFrameworkCore.SqlServer";
            return (snapshot, migration);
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
