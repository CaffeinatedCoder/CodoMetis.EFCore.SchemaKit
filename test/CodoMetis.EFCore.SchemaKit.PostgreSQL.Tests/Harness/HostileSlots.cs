using System.Linq.Expressions;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

using Declared = Expression<Func<PgSchema<RoleGrant>, string, IPgDeclaration<RoleGrant>>>;

/// <summary>
/// Every place the PostgreSQL package writes SQL written by hand into a statement (#546): each
/// parameter of its factories that takes a lambda, the ways such SQL is a part of a condition, and
/// what 5.x left in a snapshot and in a migration.
/// </summary>
internal static class HostileSlots
{
    // ── The SQL a slot takes ──

    private static string Literal(string value, bool dollar) => dollar ? $"$${value}$$" : $"'{value}'";

    private static Written Of(Func<string, string, string, string> sql, string byHandAs = "\"it's\"")
        => (value, gap, byHand, dollar) => sql(byHand ? byHandAs : "{Note}", Literal(value, dollar), gap);

    private static readonly Written Condition = Of((note, a, gap) => $"{note}{gap}<> {a}");

    private static readonly Written OldCondition = Of((note, a, gap) => $"{note}{gap}<> {a}", "OLD.\"it's\"");

    private static readonly Written Text = Of((note, a, gap) => $"coalesce({note},{gap}{a})");

    private static readonly Written Words = Of((note, a, gap) => $"to_tsvector('simple',{gap}coalesce({note}, {a}))");

    private static readonly Written Days = Of((note, a, gap) => $"CASE WHEN {note}{gap}= {a} THEN \"Period\" END");

    private static readonly Written ManyDays = Of((note, a, gap) => $"CASE WHEN {note}{gap}= {a} THEN datemultirange(\"Period\") END");

    /// <summary>A parameter that takes one property and nothing else, for which SQL written by hand is a path.</summary>
    public static readonly Written Path = (value, gap, byHand, dollar) => byHand ? "\"RoleId\"" : "{RoleId}";

    /// <summary>No SQL: the value by itself, with whatever the text puts around it.</summary>
    private static readonly Written AsAValue = (value, gap, _, _) => value + gap;

    // ── The declarations ──

    private static readonly PgSchema<RoleGrant> Grants = PgSchema.For<RoleGrant>();

    private static ValueList<T> Keys<T>(params T[] keys) => [.. keys];

    private static Expression<Func<RoleGrant, object?>>[] Carried(params Expression<Func<RoleGrant, object?>>[] paths) => paths;

    private static HostileSlot Slot(string name, Written shape, Declared declared) => new(name, shape, declared);

    public static readonly IReadOnlyList<HostileSlot> All =
    [
        // An index, by its method: the key, the condition behind the options, a carried column.
        Slot("Key, collated, classed and ordered, the first of two", Text, (pg, t) => pg.BTree(
            Keys<IBTreeKey<RoleGrant>>(pg.Key(x => Sql.Raw<string>(t)).Collate("C").Ops(BTreeOpClass.TextPatternOps).Desc().NullsLast(), pg.Key(x => x.RoleId)),
            x => x.RoleId > 1, Carried(x => x.GranteeId), 70)),
        Slot("BTree key", Text, (pg, t) => pg.BTree(x => Sql.Raw<string>(t))),
        Slot("BTree key, where", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => Sql.Raw<bool>(t), null, 70)),
        Slot("BTree key, include", Path, (pg, t) => pg.BTree(x => x.GranteeId, null, Carried(x => Sql.Raw<object>(t)))),
        Slot("BTree keys, where", Condition, (pg, t) => pg.BTree(Keys<IBTreeKey<RoleGrant>>(pg.Key(x => x.GranteeId)), x => Sql.Raw<bool>(t))),
        Slot("BTree keys, include", Path, (pg, t) => pg.BTree(Keys<IBTreeKey<RoleGrant>>(pg.Key(x => x.GranteeId)), null, Carried(x => Sql.Raw<object>(t)))),
        Slot("Unique key", Text, (pg, t) => pg.Unique(x => Sql.Raw<string>(t), null, null, false)),
        Slot("Unique key, where", Condition, (pg, t) => pg.Unique(x => x.GranteeId, x => Sql.Raw<bool>(t))),
        Slot("Unique key, include", Path, (pg, t) => pg.Unique(x => x.GranteeId, null, Carried(x => Sql.Raw<object>(t)))),
        Slot("Unique keys, where", Condition, (pg, t) => pg.Unique(Keys<IBTreeKey<RoleGrant>>(pg.Key(x => x.GranteeId)), x => Sql.Raw<bool>(t))),
        Slot("Unique keys, include", Path, (pg, t) => pg.Unique(Keys<IBTreeKey<RoleGrant>>(pg.Key(x => x.GranteeId)), null, Carried(x => Sql.Raw<object>(t)))),
        Slot("Hash key", Text, (pg, t) => pg.Hash(x => Sql.Raw<string>(t))),
        Slot("Hash key, where", Condition, (pg, t) => pg.Hash(x => x.GranteeId, x => Sql.Raw<bool>(t))),
        Slot("Hash made key, where", Condition, (pg, t) => pg.Hash(pg.Key(x => x.GranteeId), x => Sql.Raw<bool>(t))),
        Slot("Gist key", Days, (pg, t) => pg.Gist(x => Sql.Raw<NpgsqlRange<DateOnly>>(t))),
        Slot("Gist key, where", Condition, (pg, t) => pg.Gist(x => x.Period, x => Sql.Raw<bool>(t))),
        Slot("Gist key, include", Path, (pg, t) => pg.Gist(x => x.Period, null, Carried(x => Sql.Raw<object>(t)))),
        Slot("Gist keys, where", Condition, (pg, t) => pg.Gist(Keys<IGistKey<RoleGrant>>(pg.Key(x => x.Period)), x => Sql.Raw<bool>(t))),
        Slot("Gist keys, include", Path, (pg, t) => pg.Gist(Keys<IGistKey<RoleGrant>>(pg.Key(x => x.Period)), null, Carried(x => Sql.Raw<object>(t)))),
        Slot("SpGist key", Days, (pg, t) => pg.SpGist(x => Sql.Raw<NpgsqlRange<DateOnly>>(t))),
        Slot("SpGist key, where", Condition, (pg, t) => pg.SpGist(x => x.Period, x => Sql.Raw<bool>(t))),
        Slot("SpGist key, include", Path, (pg, t) => pg.SpGist(x => x.Period, null, Carried(x => Sql.Raw<object>(t)))),
        Slot("SpGist made key, where", Condition, (pg, t) => pg.SpGist(pg.Key(x => x.Period), x => Sql.Raw<bool>(t))),
        Slot("SpGist made key, include", Path, (pg, t) => pg.SpGist(pg.Key(x => x.Period), null, Carried(x => Sql.Raw<object>(t)))),
        Slot("Gin key", Words, (pg, t) => pg.Gin(x => Sql.Raw<NpgsqlTsVector>(t))),
        Slot("Gin key, where", Condition, (pg, t) => pg.Gin(x => Sql.Raw<NpgsqlTsVector>("to_tsvector('simple', \"it's\")"), null, x => Sql.Raw<bool>(t))),
        Slot("Gin keys, where", Condition, (pg, t) => pg.Gin(Keys<IGinKey<RoleGrant>>(pg.Key(x => Sql.Raw<NpgsqlTsVector>("to_tsvector('simple', \"it's\")"))), x => Sql.Raw<bool>(t))),
        Slot("Brin key", Text, (pg, t) => pg.Brin(x => Sql.Raw<string>(t), null, 64)),
        Slot("Brin key, where", Condition, (pg, t) => pg.Brin(x => x.GranteeId, x => Sql.Raw<bool>(t))),
        Slot("Brin keys, where", Condition, (pg, t) => pg.Brin(Keys<IBrinKey<RoleGrant>>(pg.Key(x => x.GranteeId)), x => Sql.Raw<bool>(t))),

        // An exclusion constraint: the first element, one behind an element of equality, one behind an overlap.
        Slot("Equal, first", Text, (pg, t) => pg.Exclusion(pg.Equal(x => Sql.Raw<string>(t)).Overlaps(x => x.Period))),
        Slot("Overlaps, first", Days, (pg, t) => pg.Exclusion(pg.Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>>(t)))),
        Slot("Overlaps of a range that can be null, first", Days, (pg, t) => pg.Exclusion(pg.Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>?>(t)))),
        Slot("Overlaps of an array, first", ManyDays, (pg, t) => pg.Exclusion(pg.Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>[]>(t)))),
        Slot("Overlaps of a list, first", ManyDays, (pg, t) => pg.Exclusion(pg.Overlaps(x => Sql.Raw<List<NpgsqlRange<DateOnly>>>(t)))),
        Slot("WithUncheckedOperator, first", Days, (pg, t) => pg.Exclusion(pg.WithUncheckedOperator(x => Sql.Raw<NpgsqlRange<DateOnly>>(t), "&&"))),
        Slot("Equal behind Equal", Text, (pg, t) => pg.Exclusion(pg.Equal(x => x.RoleId).Equal(x => Sql.Raw<string>(t)).Overlaps(x => x.Period))),
        Slot("Overlaps behind Equal", Days, (pg, t) => pg.Exclusion(pg.Equal(x => x.RoleId).Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>>(t)))),
        Slot("Overlaps of a range that can be null behind Equal", Days, (pg, t) => pg.Exclusion(pg.Equal(x => x.RoleId).Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>?>(t)))),
        Slot("Overlaps of an array behind Equal", ManyDays, (pg, t) => pg.Exclusion(pg.Equal(x => x.RoleId).Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>[]>(t)))),
        Slot("Overlaps of a list behind Equal", ManyDays, (pg, t) => pg.Exclusion(pg.Equal(x => x.RoleId).Overlaps(x => Sql.Raw<List<NpgsqlRange<DateOnly>>>(t)))),
        Slot("WithUncheckedOperator behind Equal", Days, (pg, t) => pg.Exclusion(pg.Equal(x => x.RoleId).WithUncheckedOperator(x => Sql.Raw<NpgsqlRange<DateOnly>>(t), "&&"))),
        Slot("Equal behind Overlaps", Text, (pg, t) => pg.Exclusion(pg.Overlaps(x => x.Period).Equal(x => Sql.Raw<string>(t)))),
        Slot("Overlaps behind Overlaps", Days, (pg, t) => pg.Exclusion(pg.Overlaps(x => x.Period).Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>>(t)))),
        Slot("Overlaps of a range that can be null behind Overlaps", Days, (pg, t) => pg.Exclusion(pg.Overlaps(x => x.Period).Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>?>(t)))),
        Slot("Overlaps of an array behind Overlaps", ManyDays, (pg, t) => pg.Exclusion(pg.Overlaps(x => x.Period).Overlaps(x => Sql.Raw<NpgsqlRange<DateOnly>[]>(t)))),
        Slot("Overlaps of a list behind Overlaps", ManyDays, (pg, t) => pg.Exclusion(pg.Overlaps(x => x.Period).Overlaps(x => Sql.Raw<List<NpgsqlRange<DateOnly>>>(t)))),
        Slot("WithUncheckedOperator behind Overlaps", Days, (pg, t) => pg.Exclusion(pg.Overlaps(x => x.Period).WithUncheckedOperator(x => Sql.Raw<NpgsqlRange<DateOnly>>(t), "&&"))),
        Slot("Exclusion, where, ahead of the deferral", Condition, (pg, t) => pg.Exclusion(pg.Overlaps(x => x.Period), x => Sql.Raw<bool>(t), Deferral.InitiallyDeferred)),
        Slot("SpGistExclusion", Days, (pg, t) => pg.SpGistExclusion(x => Sql.Raw<NpgsqlRange<DateOnly>>(t))),
        Slot("SpGistExclusion, where", Condition, (pg, t) => pg.SpGistExclusion(x => x.Period, x => Sql.Raw<bool>(t))),
        Slot("SpGistExclusion of a range that can be null", Days, (pg, t) => pg.SpGistExclusion(x => Sql.Raw<NpgsqlRange<DateOnly>?>(t))),
        Slot("SpGistExclusion of a range that can be null, where", Condition, (pg, t) => pg.SpGistExclusion(x => (NpgsqlRange<DateOnly>?)x.Period, x => Sql.Raw<bool>(t))),

        // A row guard.
        Slot("DeleteGuard, when", OldCondition, (pg, t) => pg.DeleteGuard("probe", x => Sql.Raw<bool>(t))),
        Slot("DeleteGuard, when, a part of a lambda", OldCondition, (pg, t) => pg.DeleteGuard("probe", x => Sql.Raw<bool>(t) && x.RoleId > 1)),

        // A part of a lambda, and a condition added to another, either way round.
        Slot("a part of a lambda, first", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => Sql.Raw<bool>(t) && x.RoleId > 1)),
        Slot("a part of a lambda, last", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => x.RoleId > 1 && Sql.Raw<bool>(t))),
        Slot("a part of a lambda, negated", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => !Sql.Raw<bool>(t))),
        Slot("a part of a lambda, compared", Text, (pg, t) => pg.BTree(x => x.GranteeId, x => Sql.Raw<string>(t) == "x")),
        Slot("a part of a lambda, twice", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => Sql.Raw<bool>(t) || Sql.Raw<bool>(t))),
        Slot("a part of a key", Text, (pg, t) => pg.BTree(x => Sql.Raw<string>(t).ToLower())),
        Slot("AndWhere behind a lambda", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => x.RoleId > 1).AndWhere(x => Sql.Raw<bool>(t))),
        Slot("AndWhere of a lambda behind it", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => Sql.Raw<bool>(t)).AndWhere(x => x.RoleId > 1)),
        Slot("AndWhere of an exclusion constraint", Condition, (pg, t) => pg.Exclusion(pg.Overlaps(x => x.Period), x => x.RoleId > 1).AndWhere(x => Sql.Raw<bool>(t))),
        Slot("PgSchema.Where", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => x.RoleId > 1).AndWhere(PgSchema.Where<RoleGrant>(x => Sql.Raw<bool>(t)))),
        Slot("a convention's condition, with another behind it", Condition, (pg, t) => pg.BTree(x => x.GranteeId, x => x.RoleId > 1)
            .AndWhereUnchecked(PgSchema.Where<object>(x => Sql.Raw<bool>(t)).Predicate).AndWhere(x => x.GranteeId > 1)),

        // The text as a value of a lambda, for which the package writes the literal.
        Slot("a value in a condition", AsAValue, (pg, t) => pg.Unique(x => x.GranteeId, x => x.Note != t)) with { IsValue = true },
        Slot("a value in a key", AsAValue, (pg, t) => pg.BTree(x => x.Note!.Replace("x", t))) with { IsValue = true },
        Slot("a value in an exclusion constraint", AsAValue, (pg, t) => pg.Exclusion(pg.Equal(x => x.Note ?? t).Overlaps(x => x.Period), x => x.Note != t)) with { IsValue = true },
        Slot("a value in a row guard", AsAValue, (pg, t) => pg.DeleteGuard("probe", x => x.Note == t)) with { IsValue = true },

        // What 5.x left: a snapshot, whose object the way back creates, and an operation of a migration.
        Snapshot("5.x snapshot, an index's filter", Condition, "CustomIndex:CompositeIndexes", sql => $$"""[{"paths":["GranteeId"],"unique":false,"filter":{{JsonSerializer.Serialize(sql)}},"name":"probe_5x"}]"""),
        Snapshot("5.x snapshot, an index's expression", Of((_, a, gap) => $"coalesce(\"it's\",{gap}{a})"), "CustomIndex:CompositeIndexes", sql => $$"""[{"paths":[],"parts":[{"expr":{{JsonSerializer.Serialize(sql)}}},{"path":"RoleId"}],"unique":false,"name":"probe_5x"}]"""),
        Snapshot("5.x snapshot, an exclusion constraint's filter", Condition, "CustomExclusion:Constraints", sql => $$"""[{"parts":[{"path":"Period","op":"&&"}],"filter":{{JsonSerializer.Serialize(sql)}},"name":"probe_5x"}]"""),
        Snapshot("5.x snapshot, an exclusion constraint's expression", Of((_, a, gap) => $"coalesce(\"it's\",{gap}{a})"), "CustomExclusion:Constraints", sql => $$"""[{"parts":[{"expr":{{JsonSerializer.Serialize(sql)}},"op":"="},{"path":"Period","op":"&&"}],"name":"probe_5x"}]"""),
        new("5.x migration, an index's filter", ByHand(Condition), null) { Replayed = sql => Replayed("lower(\"it's\")", sql) },
        new("5.x migration, an index's expression", ByHand(Text), null) { Replayed = sql => Replayed(sql, null) },
    ];

    private static HostileSlot Snapshot(string name, Written shape, string annotation, Func<string, string> json)
        => new(name, shape, null)
        {
            Stored = (modelBuilder, sql) =>
            {
                modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
                modelBuilder.Entity<RoleGrant>().HasAnnotation(annotation, json(sql));
            },
        };

    // 5.x's operation holds the columns' names: its paths were resolved when it was scaffolded.
    private static Written ByHand(Written shape) => (value, gap, _, dollar) => shape(value, gap, true, dollar);

    private static CreateIndexOperation Replayed(string expression, string? filter)
    {
        var index = new CreateIndexOperation { Name = "probe_5x", Table = "grants", Columns = ["GranteeId"], Filter = filter };
        index.AddAnnotation("CustomIndex:IndexParts", $$"""[{"e":true,"v":{{JsonSerializer.Serialize(expression)}}},{"e":false,"v":"RoleId","d":true}]""");
        return index;
    }

    /// <summary>What the slot declares for the text, under this name: a tree takes no named argument out of its place, and a name is behind every option.</summary>
    public static IPostgresObject Made(HostileSlot slot, string sql, string name) => ((Declared)slot.Declared!).Compile()(Grants, sql).Declaration switch
    {
        PgIndex index                     => index with { Name = name },
        PgExclusion exclusion             => exclusion with { Name = name },
        PgRowConstraint.DeleteGuard guard => guard with { Name = name },
        var other                         => throw new InvalidOperationException($"A declaration of the kind {other.GetType().Name}."),
    };
}

/// <summary>The grid on PostgreSQL.</summary>
internal sealed class PgHostileGrid : HostileGrid
{
    protected override void Use(DbContextOptionsBuilder<HostileDb> builder, string? connection)
        => builder.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit());

    protected override void Tables(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("btree_gist");
        modelBuilder.Entity<RoleGrant>().ToTable("grants").Property(x => x.Note).HasColumnName("it's");
    }

    // An index and a constraint, one of which is behind every kind's statement.
    private static readonly IPgDeclaration<RoleGrant>[] Beside =
    [
        PgSchema.For<RoleGrant>().BTree(x => x.RevokedOn, name: "zz_index"),
        PgSchema.For<RoleGrant>().SpGistExclusion(x => x.Period, name: "zz_exclusion"),
        PgSchema.For<RoleGrant>().DeleteGuard("zz_guard", x => x.RevokedOn != null),
    ];

    protected override void Bare(ModelBuilder modelBuilder) => Declare(modelBuilder, []);

    protected override void Declare(ModelBuilder modelBuilder, IReadOnlyList<(HostileSlot Slot, string Sql, string Name)> probes)
    {
        Tables(modelBuilder);
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<RoleGrant>()
            .DeclarePostgresUnchecked([.. probes.Select(probe => HostileSlots.Made(probe.Slot, probe.Sql, probe.Name)), .. Beside.Select(made => made.Declaration)]);
    }

    protected override string? Refusal(Exception exception)
        => (exception as PostgresException ?? exception.InnerException as PostgresException) is { } refused ? $"{refused.SqlState} {refused.MessageText}" : null;

    protected override string? Verified(DbContext context)
        => context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult() is { IsClean: false } report ? string.Join("\n", report.NotPresent) : null;

    protected override IHostileDatabase New() => new Database();

    private sealed class Database : IHostileDatabase
    {
        private readonly string _name = $"sk_{Guid.NewGuid():N}";

        // A backslash in a plain literal is an escape there (#737).
        public IReadOnlyList<(string Setting, IHostileDatabase Database)> Otherwise => [("standard_conforming_strings off", new Session(this, ConnectionString + ";Options=-c standard_conforming_strings=off"))];

        public Database()
        {
            using var server = PostgresServer.Open();
            server.Execute($"CREATE DATABASE \"{_name}\"");
            ConnectionString = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = _name, MaxPoolSize = 4 }.ToString();
        }

        public string ConnectionString { get; }

        public void Empty() => Run("DROP SCHEMA public CASCADE; CREATE SCHEMA public");

        public void Run(string script) => Run(script, ConnectionString);

        private static void Run(string script, string session)
        {
            using var connection = new NpgsqlConnection(session);
            connection.Open();
            connection.Execute(script.TrimStart('\uFEFF'));
        }

        public string Catalog()
        {
            using var connection = new NpgsqlConnection(ConnectionString);
            connection.Open();
            return string.Join("\n", connection.Column(
                """
                SELECT d FROM (
                  SELECT pg_get_indexdef(i.indexrelid) d FROM pg_index i JOIN pg_class c ON c.oid = i.indrelid
                    WHERE c.relnamespace = 'public'::regnamespace AND NOT i.indisprimary AND NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conindid = i.indexrelid)
                  UNION ALL SELECT conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE contype = 'x'
                  UNION ALL SELECT pg_get_triggerdef(oid) FROM pg_trigger WHERE NOT tgisinternal) objects
                ORDER BY d COLLATE "C"
                """));
        }

        public void Dispose()
        {
            foreach (var session in (string[])[ConnectionString, Otherwise[0].Database.ConnectionString]) NpgsqlConnection.ClearPool(new NpgsqlConnection(session));
            using var server = PostgresServer.Open();
            server.Execute($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)");
        }

        private sealed class Session(Database database, string connection) : IHostileDatabase
        {
            public string ConnectionString => connection;

            public void Empty() => database.Empty();

            public void Run(string script) => Database.Run(script, connection);

            public string Catalog() => database.Catalog();

            // The database is the outer one's to drop.
            public void Dispose()
            {
            }
        }
    }
}
