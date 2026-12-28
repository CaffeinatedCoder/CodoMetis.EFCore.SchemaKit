using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// What a message of the package's says to write, on the server (#554): <see cref="WaysOutTests" />
/// holds that it scaffolds, and SQL written by hand is the server's to take.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class WaysOutLiveTests
{
    public static IEnumerable<object[]> Ways => WaysOutTests.Out.OnAServer;

    [TestMethod, DynamicData(nameof(Ways))]
    public void The_way_a_message_names_applies_and_goes_back(string way)
    {
        List<LiveDatabase> databases = [];
        try
        {
            WaysOutTests.Out.Apply(
                way,
                (options, connection) => options.UseNpgsql(connection, o => { o.UseSchemaKit(); o.MapEnum<CabinRank>("cabin_rank"); }),
                () =>
                {
                    LiveDatabase database = new();
                    databases.Add(database);
                    database.Execute("CREATE SCHEMA ext");
                    database.Execute("CREATE COLLATION ext.note_c FROM \"C\"");
                    // An operator class for a type that has none: money under hash.
                    database.Execute("CREATE FUNCTION cash_hash(money) RETURNS int LANGUAGE sql IMMUTABLE STRICT AS 'SELECT hashtext($1::text)'");
                    database.Execute("CREATE OPERATOR CLASS cash_ops FOR TYPE money USING hash AS OPERATOR 1 =, FUNCTION 1 cash_hash(money)");
                    return database.ConnectionString;
                },
                connection =>
                {
                    var database = databases.Single(database => database.ConnectionString == connection);
                    using var open = database.Open();
                    // A row guard is no index, and a way that ends in one has to be seen too.
                    return [.. database.Indexes(), .. open.Column("SELECT pg_get_triggerdef(oid) FROM pg_trigger WHERE NOT tgisinternal ORDER BY tgname")];
                });
        }
        finally
        {
            databases.ForEach(database => database.Dispose());
        }
    }

    // ── The text of a value, written as SQL (#655) ──

    public enum Berth { Low, High }

    /// <summary>A row with a column of each type whose text is not C#'s.</summary>
    public sealed class Voyage
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public bool Final { get; set; }
        public decimal Price { get; set; }
        public double Length { get; set; }
        public float Weight { get; set; }
        public TimeOnly Hour { get; set; }
        public DateOnly Day { get; set; }
        public DateTime At { get; set; }
        public DateTimeOffset Seen { get; set; }
        public TimeSpan Lasts { get; set; }

        /// <summary>Stored as its number.</summary>
        public Berth Berth { get; set; }

        /// <summary>Stored as an enum of PostgreSQL's.</summary>
        public Tier Tier { get; set; }
    }

    public enum Tier { First, Second }

    private static ModelOf Voyages(LiveDatabase database, Expression<Func<Voyage, bool>>? where = null, bool guard = false) => Leaving.Context(
        options => options.UseNpgsql(database.ConnectionString, o => { o.UseSchemaKit(); o.MapEnum<Tier>("tier"); }),
        m =>
        {
            var voyage = m.Entity<Voyage>().ToTable("voyages");
            if (where is null) return;
            if (guard) m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            voyage.DeclarePostgres(pg => [guard ? pg.DeleteGuard("rc", when: where) : pg.BTree(x => x.Id, where: where, name: "ix")]);
        });

    /// <summary>
    /// What <c>SK2018</c> and the message of <c>TextOfAValue</c> say of an index: PostgreSQL makes
    /// the text of a date, a timestamp, an interval and an enum of its own by the session's settings or by
    /// a table that can change, so it takes none in a condition of an index (42P17), and the text of
    /// every other type the message is about it does take. A row guard's condition may read each of
    /// them, and the property compared by itself is taken everywhere.
    /// </summary>
    [TestMethod]
    public void The_text_the_message_says_an_index_may_not_take_is_the_text_PostgreSQL_refuses()
    {
        using var database = new LiveDatabase();
        using (var bare = Voyages(database)) bare.Database.EnsureCreated();

        (string Name, bool Taken, Expression<Func<Voyage, bool>> Lambda, Expression<Func<Voyage, bool>> AsSql, Expression<Func<Voyage, bool>> ByItself)[] rows =
        [
            ("Final", true, x => x.Code + x.Final == "a", x => x.Code + Sql.Raw<string>("{Final}::text") == "a", x => x.Final),
            ("Price", true, x => x.Code + x.Price == "a", x => x.Code + Sql.Raw<string>("{Price}::text") == "a", x => x.Price == 2m),
            ("Length", true, x => x.Code + x.Length == "a", x => x.Code + Sql.Raw<string>("{Length}::text") == "a", x => x.Length == 2.5),
            ("Weight", true, x => x.Code + x.Weight == "a", x => x.Code + Sql.Raw<string>("{Weight}::text") == "a", x => x.Weight == 2.5f),
            ("Hour", true, x => x.Code + x.Hour == "a", x => x.Code + Sql.Raw<string>("{Hour}::text") == "a", x => x.Hour == new TimeOnly(8, 0)),
            ("Berth", true, x => x.Code + x.Berth == "a", x => x.Code + Sql.Raw<string>("{Berth}::text") == "a", x => x.Berth == Berth.High),
            ("Day", false, x => x.Code + x.Day == "a", x => x.Code + Sql.Raw<string>("{Day}::text") == "a", x => x.Day == new DateOnly(2026, 1, 2)),
            ("Day, formatted", false, x => x.Code + x.Day == "a", x => x.Code + Sql.Raw<string>("to_char({Day}, 'YYYY-MM-DD')") == "a", x => x.Day == new DateOnly(2026, 1, 2)),
            ("At", false, x => x.Code + x.At == "a", x => x.Code + Sql.Raw<string>("{At}::text") == "a", x => x.At == new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)),
            ("Seen", false, x => x.Code + x.Seen == "a", x => x.Code + Sql.Raw<string>("{Seen}::text") == "a", x => x.Seen == new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)),
            ("Lasts", false, x => x.Code + x.Lasts == "a", x => x.Code + Sql.Raw<string>("{Lasts}::text") == "a", x => x.Lasts == TimeSpan.FromHours(1)),
            ("Tier", false, x => x.Code + x.Tier == "a", x => x.Code + Sql.Raw<string>("{Tier}::text") == "a", x => x.Tier == Tier.Second),
        ];

        List<string> wrong = [];
        foreach (var (name, taken, lambda, asSql, byItself) in rows)
        {
            var refused = Assert.ThrowsExactly<NotSupportedException>(() => { using var context = Voyages(database, lambda); _ = context.Model; }, name);
            StringAssert.Contains(refused.Message, "A database may reject the text of a date, a TimeSpan or an enum in an index or a constraint: compare the property by itself there.");

            Is($"{name}, as SQL in an index", taken ? null : "42P17", asSql, guard: false);
            Is($"{name}, as SQL in a guard", null, asSql, guard: true);
            Is($"{name}, by itself in an index", null, byItself, guard: false);
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));

        void Is(string what, string? state, Expression<Func<Voyage, bool>> where, bool guard)
        {
            using var bare = Voyages(database);
            using var context = Voyages(database, where, guard);
            var statements = context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(Leaving.Own(bare), Leaving.Own(context)).Sql();
            Assert.HasCount(guard ? 2 : 1, statements, what);
            string? said = null;
            try
            {
                // One text is one transaction: a statement that is taken leaves nothing either.
                database.Execute($"BEGIN; {string.Join("\n", statements)} ROLLBACK;");
            }
            catch (PostgresException refused)
            {
                said = refused.SqlState;
            }

            if (said != state) wrong.Add($"{what}: the server says {said ?? "yes"}, and {state ?? "yes"} was expected");
        }
    }

    // ── A default operator class of one's own (#661) ──

    public sealed class Letter
    {
        public int Id { get; set; }
        public string Doc { get; set; } = "";
    }

    private static Action<ModelBuilder> Letters(Func<PgSchema<Letter>, IPgDeclaration<Letter>>? declare) => m =>
    {
        var letter = m.Entity<Letter>().ToTable("letters");
        letter.Property(x => x.Doc).HasColumnType("json");
        if (declare is not null) letter.DeclarePostgres(pg => [declare(pg)]);
    };

    /// <summary>
    /// A record of what <c>SK4006</c> costs, and its way out: where a database's owner made a default
    /// operator class for a type PostgreSQL has none for, the server takes the index without a class,
    /// which <c>11.0.0-preview.7</c> created, and the package refuses the model, since no model says that there
    /// is such a class. Named with <c>Ops(…)</c>, the index is dropped and created once and is the one it was.
    /// </summary>
    [TestMethod]
    public void With_a_default_class_of_ones_own_the_server_takes_a_key_the_package_refuses()
    {
        using var database = new LiveDatabase();
        void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit());
        ModelOf Model(Func<PgSchema<Letter>, IPgDeclaration<Letter>>? declare) => Leaving.Context(Npgsql, Letters(declare));

        using var bare = Model(null);
        bare.Database.EnsureCreated();
        Func<PgSchema<Letter>, IPgDeclaration<Letter>> without = pg => pg.BTree(x => x.Doc, name: "ix_doc");

        using (var refused = Model(without))
            Assert.AreEqual("SK4006", Assert.ThrowsExactly<SchemaValidationException>(
                () => refused.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(refused))).Diagnostics.Single().Id);

        // What preview.7 wrote on the way up is what the way back to its snapshot writes.
        var create = Leaving.Ask(bare, Leaving.Written(Npgsql, Letters(without))).Single(answer => answer.Way == "Down").Shape.Single();
        Assert.AreEqual("42704", Assert.ThrowsExactly<PostgresException>(() => database.Execute(create), create).SqlState, "without the class");

        foreach (var (name, sign) in new[] { ("lt", "<"), ("le", "<="), ("eq", "="), ("ge", ">="), ("gt", ">") })
            database.Execute(
                $"CREATE FUNCTION json_own_{name}(json, json) RETURNS boolean LANGUAGE sql IMMUTABLE STRICT AS 'SELECT pg_catalog.jsonb_{name}($1::pg_catalog.jsonb, $2::pg_catalog.jsonb)'; "
                + $"CREATE OPERATOR {sign} (LEFTARG = json, RIGHTARG = json, FUNCTION = json_own_{name});");
        database.Execute("CREATE FUNCTION json_own_cmp(json, json) RETURNS int LANGUAGE sql IMMUTABLE STRICT AS 'SELECT pg_catalog.jsonb_cmp($1::pg_catalog.jsonb, $2::pg_catalog.jsonb)'");
        database.Execute("CREATE OPERATOR CLASS json_own DEFAULT FOR TYPE json USING btree AS OPERATOR 1 <, OPERATOR 2 <=, OPERATOR 3 =, OPERATOR 4 >=, OPERATOR 5 >, FUNCTION 1 json_own_cmp(json, json)");
        database.Execute(create);
        var was = database.Indexes();

        using var named = Model(pg => pg.BTree([pg.Key(x => x.Doc).Ops(new BTreeOpClass("json_own"))], name: "ix_doc"));
        var up = Leaving.Ask(named, Leaving.Written(Npgsql, Letters(without)))[0].Shape;
        CollectionAssert.AreEqual(new[] { "DROP INDEX ix_doc;", "CREATE INDEX ix_doc ON letters (\"Doc\" json_own);" }, up.ToArray());
        foreach (var statement in up) database.Execute(statement);

        CollectionAssert.AreEqual(was, database.Indexes());
        var report = named.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
        Assert.IsTrue(report.IsClean, report.ToString());
    }
}
