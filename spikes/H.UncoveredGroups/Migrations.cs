using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace SchemaKit.Spikes.H;

/// <summary>How a migration reaches the database.</summary>
internal enum Way
{
    Commands,
    Script,
    Idempotent,
}

internal static class Changes
{
    /// <summary>The declared objects of a database as the server writes them: its indexes that back no key, its constraints and its triggers.</summary>
    public static List<string> Catalog(Server server, Database db) => server.IsPostgres
        ?
        [
            .. db.Column("SELECT pg_get_indexdef(i.indexrelid) FROM pg_index i JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace WHERE NOT i.indisprimary AND n.nspname = 'public' ORDER BY 1"),
            .. db.Column("SELECT conrelid::regclass::text || ' ' || conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE contype = 'x' ORDER BY 1"),
            .. db.Column("SELECT pg_get_triggerdef(oid) FROM pg_trigger WHERE NOT tgisinternal ORDER BY 1"),
        ]
        : db.Column(
            """
            SELECT t.name + ' ' + i.name + ' ' + i.type_desc COLLATE DATABASE_DEFAULT + CASE i.is_unique WHEN 1 THEN ' UNIQUE' ELSE '' END + ' ('
                + (SELECT STRING_AGG(c.name + CASE ic.is_included_column WHEN 1 THEN ' INCLUDED' ELSE CASE ic.is_descending_key WHEN 1 THEN ' DESC' ELSE '' END END, ', ') WITHIN GROUP (ORDER BY ic.is_included_column, ic.key_ordinal, c.name)
                   FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id)
                + ') fill ' + CAST(i.fill_factor AS varchar(3)) + ' ' + p.data_compression_desc COLLATE DATABASE_DEFAULT + ISNULL(' WHERE ' + i.filter_definition, '')
            FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id JOIN sys.partitions p ON p.object_id = i.object_id AND p.index_id = i.index_id
            WHERE i.type > 0 AND i.is_primary_key = 0 AND t.name <> '__EFMigrationsHistory' ORDER BY t.name, i.name
            """);

    /// <summary>
    /// Takes a database from one model to the other, each way asked for, and compares the declared objects
    /// with what EnsureCreated() builds for the target. The source is the compiled snapshot of the first model.
    /// </summary>
    public static void Ask(Server server, string cell, Setup from, Setup to, Way[]? ways = null, string? rows = null)
    {
        One(server, cell + ", there", from, to, ways ?? [Way.Commands], rows);
        One(server, cell + ", back", to, from, ways ?? [Way.Commands], rows);
    }

    public static void One(Server server, string cell, Setup from, Setup to, Way[] ways, string? rows = null)
    {
        List<string> wanted;
        try
        {
            using var fresh = new Database(server);
            using var context = fresh.Context(to);
            context.Database.EnsureCreated();
            wanted = Catalog(server, fresh);
        }
        catch (Exception thrown)
        {
            Say.Cell(server, cell, "the target by itself: " + Say.Of(thrown));
            return;
        }

        foreach (var way in ways)
        {
            var where = $"{cell} [{way.ToString().ToLowerInvariant()}]";
            using var db = new Database(server);
            try
            {
                using var context = new Stepped(server, db.ConnectionString, from, to);
                context.To(Stepped.First, way);
                if (rows is not null) db.Execute(rows);
                context.To(Stepped.Second, way);
                var found = Catalog(server, db);
                var same = found.SequenceEqual(wanted);
                Say.Cell(server, where, same
                    ? $"right. {string.Join("; ", found)}"
                    : $"ANOTHER DATABASE. Migrated: {string.Join("; ", found)}. EnsureCreated(): {string.Join("; ", wanted)}. Statements: {string.Join(" ", context.Statements())}");
            }
            catch (Exception thrown)
            {
                Say.Cell(server, where, Say.Of(thrown));
            }
        }
    }
}

/// <summary>A context with two migrations, what the differ scaffolds to the first model and from it to the second, so that EF Core's own migrator writes the scripts.</summary>
internal sealed class Stepped : IDisposable
{
    public const string First = "20261227000001_First", Second = "20261227000002_Second";

    private readonly Server _server;
    private readonly string _connection;
    private readonly MigratedContext _context;

    public Stepped(Server server, string connection, Setup from, Setup to)
    {
        (_server, _connection) = (server, connection);
        using var source = new ProbeContext(server, connection, from);
        var start = source.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Of(source), designTime: true, validationLogger: null);
        Steps.Up = [Diff(source, null), []];
        using var target = new ProbeContext(server, connection, to);
        Steps.Up[1] = Diff(target, start.GetRelationalModel());
        Steps.Models = [start, target.GetService<IDesignTimeModel>().Model];
        _context = new MigratedContext(server, connection, to);
    }

    private static IReadOnlyList<MigrationOperation> Diff(ProbeContext context, IRelationalModel? from)
        => context.GetService<IMigrationsModelDiffer>().GetDifferences(from, context.Relational);

    public void To(string migration, Way way)
    {
        var migrator = _context.GetService<IMigrator>();
        if (way == Way.Commands)
        {
            migrator.Migrate(migration);
            return;
        }

        // The idempotent script is the whole one, applied at each step as a deployment does.
        var script = way == Way.Idempotent
            ? migrator.GenerateScript(toMigration: migration, options: MigrationsSqlGenerationOptions.Idempotent)
            : migrator.GenerateScript(migration == First ? null : First, migration);
        using var connection = Database.Connect(_server, _connection);
        foreach (var batch in _server.IsPostgres ? [script] : Batches(script)) Database.Run(connection, batch);
    }

    public List<string> Statements()
        => [.. _context.GetService<IMigrationsSqlGenerator>().Generate(Steps.Up[1], Steps.Models[1]).Select(command => command.CommandText.Trim())];

    /// <summary>What a tool sends one by one: the text between two lines that say GO.</summary>
    private static List<string> Batches(string script)
    {
        List<string> batches = [];
        var batch = new System.Text.StringBuilder();
        foreach (var line in script.Split('\n').Append("GO"))
        {
            if (line.Trim() != "GO")
            {
                batch.Append(line).Append('\n');
                continue;
            }

            if (!string.IsNullOrWhiteSpace(batch.ToString())) batches.Add(batch.ToString());
            batch.Clear();
        }

        return batches;
    }

    public void Dispose() => _context.Dispose();
}

/// <summary>What the two migrations hold; one pair at a time.</summary>
internal static class Steps
{
    public static IReadOnlyList<MigrationOperation>[] Up { get; set; } = [];
    public static IModel[] Models { get; set; } = [];
}

[Migration(Stepped.First)]
internal sealed class FirstStep : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Operations.AddRange(Steps.Up[0]);

    public override IModel TargetModel => Steps.Models[0];
}

[Migration(Stepped.Second)]
internal sealed class SecondStep : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Operations.AddRange(Steps.Up[1]);

    public override IModel TargetModel => Steps.Models[1];
}

internal sealed class MigratedContext(Server server, string connection, Setup setup) : DbContext
{
    private readonly ProbeContext _inner = new(server, connection, setup);

    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        _inner.Configure(options);
        options.ReplaceService<IMigrationsAssembly, Assembly>();
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) => setup.Conventions?.Invoke(builder);

    protected override void OnModelCreating(ModelBuilder builder) => setup.Build(builder);

    private sealed class Assembly : IMigrationsAssembly
    {
        public IReadOnlyDictionary<string, TypeInfo> Migrations { get; } = new SortedDictionary<string, TypeInfo>
        {
            [Stepped.First] = typeof(FirstStep).GetTypeInfo(),
            [Stepped.Second] = typeof(SecondStep).GetTypeInfo(),
        };

        public ModelSnapshot? ModelSnapshot => null;

        System.Reflection.Assembly IMigrationsAssembly.Assembly => typeof(Assembly).Assembly;

        public void AddMigrations(System.Reflection.Assembly additionalMigrationsAssembly) => throw new NotSupportedException();

        public string? FindMigrationId(string nameOrId) => Migrations.Keys.FirstOrDefault(id => id == nameOrId);

        public Migration CreateMigration(TypeInfo migrationClass, string activeProvider)
        {
            var migration = (Migration)Activator.CreateInstance(migrationClass.AsType())!;
            migration.ActiveProvider = activeProvider;
            return migration;
        }
    }
}
