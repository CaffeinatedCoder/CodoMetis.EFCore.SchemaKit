using System.Linq.Expressions;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

using Declared = Expression<Func<SqlServerSchema<Ticket>, string, ISqlServerDeclaration<Ticket>>>;

/// <summary>
/// Every place the SQL Server package writes SQL written by hand into a statement (#546): each
/// parameter of its factories that takes a lambda, the ways such SQL is a part of a condition, and
/// what 5.x left in a snapshot. 5.x's migrations on SQL Server are EF Core's own operations, which
/// its generator writes.
/// </summary>
internal static class HostileSlots
{
    // SQL Server has no dollar quote: that text is not one of its own (HostileTextTests).
    private static Written Of(Func<string, string, string, string> sql)
        => (value, gap, byHand, dollar) => sql(byHand ? "[it's]" : "{Title}", dollar ? $"$${value}$$" : $"N'{value}'", gap);

    private static readonly Written Condition = Of((title, a, gap) => $"{title}{gap}<> {a}");

    /// <summary>A parameter that takes one property and nothing else, for which SQL written by hand is a path.</summary>
    public static readonly Written Path = (value, gap, byHand, dollar) => byHand ? "[Rank]" : "{Rank}";

    /// <summary>No SQL: the value by itself, with whatever the text puts around it.</summary>
    private static readonly Written AsAValue = (value, gap, _, _) => value + gap;

    /// <summary>The slot whose SQL is the last of its statement: no option, no parenthesis and no other condition behind it.</summary>
    public const string WithNothingBehind = "Nonclustered key, where, without options";

    private static readonly SqlServerSchema<Ticket> OfTickets = SqlServerSchema.For<Ticket>();

    private static ValueList<ISqlServerKey<Ticket>> Keys(params ISqlServerKey<Ticket>[] keys) => [.. keys];

    private static Expression<Func<Ticket, object?>>[] Carried(params Expression<Func<Ticket, object?>>[] paths) => paths;

    private static HostileSlot Slot(string name, Written shape, Declared declared) => new(name, shape, declared);

    public static readonly IReadOnlyList<HostileSlot> All =
    [
        Slot("Key", Path, (ss, t) => ss.Nonclustered(Keys(ss.Key(x => Sql.Raw<int>(t)).Desc()))),
        Slot("Clustered", Path, (ss, t) => ss.Clustered(x => Sql.Raw<int>(t))),
        Slot("Nonclustered key", Path, (ss, t) => ss.Nonclustered(x => Sql.Raw<int>(t))),
        Slot(WithNothingBehind, Condition, (ss, t) => ss.Nonclustered(x => x.QueueId, false, x => Sql.Raw<bool>(t))),
        Slot("Nonclustered key, where, ahead of every option", Condition, (ss, t) => ss.Nonclustered(x => x.QueueId, true, x => Sql.Raw<bool>(t), Carried(x => x.Rank), 80, true, true, Compression.Page)),
        Slot("Nonclustered key, include", Path, (ss, t) => ss.Nonclustered(x => x.QueueId, false, null, Carried(x => Sql.Raw<object>(t)))),
        Slot("Nonclustered keys, where", Condition, (ss, t) => ss.Nonclustered(Keys(ss.Key(x => x.QueueId)), false, x => Sql.Raw<bool>(t), null, 80)),
        Slot("Nonclustered keys, include", Path, (ss, t) => ss.Nonclustered(Keys(ss.Key(x => x.QueueId)), false, null, Carried(x => Sql.Raw<object>(t)))),

        // A part of a lambda, and a condition added to another, either way round, each ahead of an option.
        Slot("a part of a lambda, first", Condition, (ss, t) => ss.Nonclustered(x => x.QueueId, false, x => Sql.Raw<bool>(t) && x.Rank > 1, null, 80)),
        Slot("a part of a lambda, last", Condition, (ss, t) => ss.Nonclustered(x => x.QueueId, false, x => x.Rank > 1 && Sql.Raw<bool>(t), null, 80)),
        Slot("AndWhere behind a lambda", Condition, (ss, t) => ss.Nonclustered(x => x.QueueId, false, x => x.Rank > 1, null, 80).AndWhere(x => Sql.Raw<bool>(t))),
        Slot("AndWhere of a lambda behind it", Condition, (ss, t) => ss.Nonclustered(x => x.QueueId, false, x => Sql.Raw<bool>(t), null, 80).AndWhere(x => x.Rank > 1)),
        Slot("SqlServerSchema.Where", Condition, (ss, t) => ss.Nonclustered(x => x.QueueId, false, x => x.Rank > 1, null, 80).AndWhere(SqlServerSchema.Where<Ticket>(x => Sql.Raw<bool>(t)))),
        Slot("a convention's condition, with another behind it", Condition, (ss, t) => ss.Nonclustered(x => x.QueueId, false, x => x.Rank > 1, null, 80)
            .AndWhereUnchecked(SqlServerSchema.Where<object>(x => Sql.Raw<bool>(t)).Predicate).AndWhere(x => x.QueueId > 1)),

        // The text as a value of a lambda, for which the package writes the literal.
        Slot("a value in a condition", AsAValue, (ss, t) => ss.Nonclustered(x => x.QueueId, false, x => x.Title != t, null, 80)) with { IsValue = true },

        // The text as a name, on a statement that is inside EXEC and on one that is not (#658).
        Slot("an index's name", AsAValue, (ss, t) => ss.Nonclustered(Keys(ss.Key(x => x.QueueId)), false, null, null, 80, false, false, null, t)) with { IsValue = true },
        Slot("the name of an index with a condition", AsAValue, (ss, t) => ss.Nonclustered(Keys(ss.Key(x => x.QueueId)), false, x => x.Rank > 1, null, 80, false, false, null, t)) with { IsValue = true },

        new("5.x snapshot, an index's filter", Condition, null)
        {
            Stored = (modelBuilder, sql) =>
            {
                modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
                modelBuilder.Entity<Ticket>().HasAnnotation(
                    "CustomIndex:CompositeIndexes",
                    $$"""[{"paths":["QueueId"],"unique":false,"props":{"SqlServer:FillFactor":80},"filter":{{JsonSerializer.Serialize(sql)}},"name":"probe_5x"}]""");
            },
        },
    ];

    /// <summary>What the slot declares for the text, under this name: a tree takes no named argument out of its place, and a name is behind every option. The name a slot gives stands behind it.</summary>
    public static ISqlServerObject Made(HostileSlot slot, string sql, string name) => ((Declared)slot.Declared!).Compile()(OfTickets, sql).Declaration switch
    {
        SqlServerIndex index => index with { Name = index.Name is { } text ? $"{name} {text}" : name },
        var other            => throw new InvalidOperationException($"A declaration of the kind {other.GetType().Name}."),
    };
}

/// <summary>The grid on SQL Server.</summary>
internal sealed class SqlServerHostileGrid : HostileGrid
{
    protected override int Width => 4;

    protected override void Use(DbContextOptionsBuilder<HostileDb> builder, string? connection)
        => builder.UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit());

    // The key leaves the clustered index to the slot that declares one.
    protected override void Tables(ModelBuilder modelBuilder)
    {
        Tickets.Table(modelBuilder).HasKey(x => x.Id).IsClustered(false);
        modelBuilder.Entity<Ticket>().Property(x => x.Title).HasColumnName("it's");
    }

    protected override void Bare(ModelBuilder modelBuilder) => Declare(modelBuilder, []);

    protected override void Declare(ModelBuilder modelBuilder, IReadOnlyList<(HostileSlot Slot, string Sql, string Name)> probes)
    {
        Tables(modelBuilder);
        modelBuilder.Entity<Ticket>().DeclareSqlServerUnchecked(
        [
            .. probes.Select(probe => HostileSlots.Made(probe.Slot, probe.Sql, probe.Name)),
            SqlServerSchema.For<Ticket>().Nonclustered(x => x.Rank, name: "zz_index").Declaration,
        ]);
    }

    protected override string? Refusal(Exception exception)
        => (exception as SqlException ?? exception.InnerException as SqlException) is { } refused ? $"Msg {refused.Number} {refused.Message.Split('\n')[0]}" : null;

    protected override IHostileDatabase New() => new Database();

    private sealed class Database : IHostileDatabase
    {
        private readonly LiveDatabase _database = new();

        public string ConnectionString => _database.ConnectionString;

        public void Empty() => _database.Execute("DROP TABLE IF EXISTS [Tickets]; DROP TABLE IF EXISTS [__EFMigrationsHistory]");

        public void Run(string script) => _database.ExecuteScript(script);

        public string Catalog() => string.Join("\n", _database.Indexes());

        public void Dispose() => _database.Dispose();
    }
}
