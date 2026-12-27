using System.Data.Common;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace SchemaKit.Spikes.H;

/// <summary>A server the probes run on, named by an environment variable that holds its connection string.</summary>
internal sealed record Server(string Name, string Variable, bool IsPostgres)
{
    public static readonly Server Pg16 = new("PostgreSQL 16", "SPIKE_H_PG16", true);
    public static readonly Server Pg18 = new("PostgreSQL 18", "SPIKE_H_PG18", true);
    public static readonly Server MsSql = new("SQL Server 2022", "SPIKE_H_MSSQL", false);

    public static readonly Server[] Postgres = [Pg16, Pg18];
    public static readonly Server[] All = [Pg16, Pg18, MsSql];

    public string ConnectionString => Environment.GetEnvironmentVariable(Variable) ?? throw new InvalidOperationException($"{Variable} is not set.");
}

/// <summary>What a model of a probe is made of: a context of its own for each, so nothing is cached between two.</summary>
internal sealed record Setup(Action<ModelBuilder> Build)
{
    public Action<NpgsqlDbContextOptionsBuilder>? Npgsql { get; init; }
    public Action<SqlServerDbContextOptionsBuilder>? SqlServer { get; init; }
    public Action<ModelConfigurationBuilder>? Conventions { get; init; }
}

internal sealed class ProbeContext(Server server, string connection, Setup setup) : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder options) => Configure(options);

    public void Configure(DbContextOptionsBuilder options)
    {
        options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .ReplaceService<IModelCacheKeyFactory, PerContext>();
        if (server.IsPostgres)
        {
            options.UseNpgsql(connection, o =>
            {
                setup.Npgsql?.Invoke(o);
                o.UseSchemaKit();
            });
        }
        else
        {
            options.UseSqlServer(connection, o =>
            {
                setup.SqlServer?.Invoke(o);
                o.UseSchemaKit();
            });
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) => setup.Conventions?.Invoke(builder);

    protected override void OnModelCreating(ModelBuilder builder) => setup.Build(builder);

    public IRelationalModel Relational => this.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    /// <summary>What the differ scaffolds from a model, or from nothing, to this one, as commands.</summary>
    public IReadOnlyList<MigrationCommand> Commands(IRelationalModel? from)
        => this.GetService<IMigrationsSqlGenerator>().Generate(
            this.GetService<IMigrationsModelDiffer>().GetDifferences(from, Relational), this.GetService<IDesignTimeModel>().Model);

    public void Apply(IRelationalModel? from)
    {
        this.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(Commands(from), this.GetService<IRelationalConnection>());
        if (Database.GetDbConnection() is NpgsqlConnection npgsql)
        {
            // As Npgsql's own migrator does: a type the migration created.
            Database.OpenConnection();
            npgsql.ReloadTypes();
            Database.CloseConnection();
        }
    }

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }
}

/// <summary>A database of a probe's own, dropped when the probe is done.</summary>
internal sealed class Database : IDisposable
{
    private readonly string _name = $"h_{Guid.NewGuid():N}";
    private readonly Server _server;

    /// <param name="options">What follows the name in <c>CREATE DATABASE</c>: a locale, a collation.</param>
    public Database(Server server, string options = "")
    {
        _server = server;
        using var admin = Connect(server, server.ConnectionString);
        Run(admin, server.IsPostgres ? $"CREATE DATABASE {_name} {options}" : $"CREATE DATABASE [{_name}] {options}");
        ConnectionString = server.IsPostgres
            ? new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = _name, Pooling = false }.ToString()
            : new SqlConnectionStringBuilder(server.ConnectionString) { InitialCatalog = _name, Pooling = false }.ToString();
    }

    public string ConnectionString { get; set; }

    public string Name => _name;

    public ProbeContext Context(Setup setup) => new(_server, ConnectionString, setup);

    public DbConnection Open() => Connect(_server, ConnectionString);

    public void Execute(string sql)
    {
        using var connection = Open();
        Run(connection, sql);
    }

    public List<string> Column(string sql)
    {
        using var connection = Open();
        return Column(connection, sql);
    }

    public static DbConnection Connect(Server server, string connectionString)
    {
        DbConnection connection = server.IsPostgres ? new NpgsqlConnection(connectionString) : new SqlConnection(connectionString);
        connection.Open();
        return connection;
    }

    public static void Run(DbConnection connection, string sql, DbTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }

    public static List<string> Column(DbConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        List<string> values = [];
        while (reader.Read()) values.Add(string.Join(" | ", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
        return values;
    }

    public void Dispose()
    {
        using var admin = Connect(_server, _server.ConnectionString);
        Run(admin, _server.IsPostgres
            ? $"DROP DATABASE IF EXISTS {_name} WITH (FORCE)"
            : $"ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_name}]");
    }
}

/// <summary>Where a condition stands: the partial or filtered index, and PostgreSQL's row guard.</summary>
internal enum Slot
{
    Index,
    Guard,
}

/// <summary>A row a condition is asked of. The probes name a row by its Id.</summary>
internal interface IRow
{
    int Id { get; set; }
}

internal static class Say
{
    public static void Group(int number, string title) => Console.WriteLine($"\n## {number}. {title}");

    public static void Line(string text) => Console.WriteLine("   " + text.ReplaceLineEndings(" "));

    public static void Cell(Server server, string cell, string text) => Console.WriteLine($"- [{server.Name}] {cell}: {text.ReplaceLineEndings(" ")}");

    /// <summary>The message of what was thrown, and the server's code where it was the server.</summary>
    public static string Of(Exception thrown)
    {
        var inner = thrown is DbUpdateException { InnerException: { } cause } ? cause : thrown;
        var code = inner switch
        {
            PostgresException p => $"the server, {p.SqlState}",
            SqlException s => $"the server, Msg {s.Number}",
            NotSupportedException => "refused by the package",
            _ => inner.GetType().Name,
        };
        return $"LOUD ({code}) {inner.Message}{(inner is NullReferenceException ? inner.StackTrace : "")}";
    }
}

internal static class Conditions
{
    /// <summary>
    /// Declares the condition in each slot the provider has, creates the database by the differ, saves the
    /// rows through EF Core, and says of which rows (by Id) the lambda is true in C#, as they were saved and
    /// as EF Core reads them back, and which the object covers: the rows a guard keeps, by deleting each, and
    /// the rows of the index's own condition as the catalog has it.
    /// </summary>
    public static void Ask<T>(
        Server server, string cell, Action<ModelBuilder, EntityTypeBuilder<T>> configure, Expression<Func<T, bool>> condition, Func<T[]> rows,
        Setup? options = null, string database = "", Action<Database>? before = null, string? session = null, Slot[]? slots = null, (string Name, string? Sql)[]? querySessions = null)
        where T : class, IRow
    {
        foreach (var slot in slots ?? (server.IsPostgres ? [Slot.Guard, Slot.Index] : [Slot.Index]))
        {
            var setup = (options ?? new Setup(_ => { })) with
            {
                Build = model =>
                {
                    options?.Build(model);
                    var entity = model.Entity<T>();
                    entity.Property(x => x.Id).ValueGeneratedNever();
                    configure(model, entity);
                    if (!server.IsPostgres) entity.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: condition, name: "ix_probe")]);
                    else if (slot == Slot.Index) entity.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: "ix_probe")]);
                    else
                    {
                        model.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
                        entity.DeclarePostgres(pg => [pg.DeleteGuard("rc_probe", when: condition)]);
                    }
                },
            };

            using var db = new Database(server, database);
            var where = $"{cell} [{slot.ToString().ToLowerInvariant()}]";
            try
            {
                before?.Invoke(db);
                string table, statement;
                using (var context = db.Context(setup))
                {
                    statement = context.Commands(null).Select(c => c.CommandText).Single(sql => sql.Contains("ix_probe") || sql.Contains("rc_probe"));
                    context.Apply(null);
                    var type = context.Model.FindEntityType(typeof(T))!;
                    table = context.GetService<ISqlGenerationHelper>().DelimitIdentifier(type.GetTableName()!, type.GetSchema());
                }

                var saved = rows();
                for (var i = 0; i < saved.Length; i++) saved[i].Id = i + 1;
                var holds = condition.Compile();
                var asSaved = Ids(saved, holds);
                using (var context = db.Context(setup))
                {
                    context.AddRange(saved);
                    context.SaveChanges();
                }

                string readBack;
                using (var context = db.Context(setup)) readBack = Ids(context.Set<T>().AsNoTracking().OrderBy(x => x.Id).ToArray(), holds);

                using var connection = db.Open();
                if (session is not null) Database.Run(connection, session);
                var covered = slot == Slot.Guard ? Kept(connection, table, saved.Length) : Covered(server, connection, table);
                var verdict = covered == readBack && covered == asSaved ? "right" : covered == readBack ? "right over the rows read back" : "OTHER ROWS";
                Say.Cell(server, where, $"{verdict}. C# {{{asSaved}}}{(readBack == asSaved ? "" : $", read back {{{readBack}}}")}, server {{{covered}}}. {statement.Trim()}");
                Queries.Ask(server, where, db, setup, condition, covered, readBack, querySessions ?? [("", session)]);
            }
            catch (Exception thrown)
            {
                Say.Cell(server, where, Say.Of(thrown));
            }
        }
    }

    private static string Ids<T>(T[] rows, Func<T, bool> holds) where T : IRow
        => string.Join(",", rows.Where(row =>
        {
            try
            {
                return holds(row);
            }
            catch (NullReferenceException)
            {
                return false;
            }
        }).Select(row => row.Id));

    /// <summary>The rows a delete is refused for, each asked in a transaction that is rolled back.</summary>
    public static string Kept(DbConnection connection, string table, int count)
    {
        List<int> kept = [];
        for (var id = 1; id <= count; id++)
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                Database.Run(connection, $"DELETE FROM {table} WHERE \"Id\" = {id}", transaction);
            }
            catch (PostgresException refused) when (refused.SqlState == "23514")
            {
                kept.Add(id);
            }

            transaction.Rollback();
        }

        return string.Join(",", kept);
    }

    /// <summary>The rows the index's condition is true of, as the catalog holds the condition.</summary>
    public static string Covered(Server server, DbConnection connection, string table)
    {
        var condition = Database.Column(connection, server.IsPostgres
            ? "SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = 'ix_probe'::regclass"
            : "SELECT filter_definition FROM sys.indexes WHERE name = N'ix_probe'").Single();
        return string.Join(",", Database.Column(connection, $"SELECT {(server.IsPostgres ? "\"Id\"" : "[Id]")} FROM {table} WHERE {condition} ORDER BY 1"));
    }
}
