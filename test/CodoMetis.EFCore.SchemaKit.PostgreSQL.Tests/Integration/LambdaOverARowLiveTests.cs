using System.Linq.Expressions;
using System.Net.NetworkInformation;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.OverARow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The rows a declared condition is true of on the server, beside the rows its lambda is true of in
/// C#. EF Core's query is no oracle here: it writes the same SQL, and an index serves it. A partial
/// index, a unique one above all, and a delete guard cover what the condition covers, and the
/// lambda is what the consumer reads.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed partial class LambdaOverARowLiveTests
{
    private static NpgsqlConnection Lines(LiveDatabase database)
    {
        using var context = new LedgerContext(index: null, database.ConnectionString);
        context.Database.EnsureCreated();
        return database.Open();
    }

    /// <summary>The rows, by their place, that the condition of the index is true of, as the server holds that condition.</summary>
    private static string InTheDatabase(LiveDatabase database, NpgsqlConnection connection, RowCase row)
    {
        using var context = new LedgerContext(row.Condition, database.ConnectionString);
        connection.Execute("TRUNCATE lines");
        for (var i = 0; i < row.Rows.Length; i++) row.Rows[i].Id = i + 1;
        context.AddRange(row.Rows);
        context.SaveChanges();

        connection.Execute(context.Statement());
        var stored = connection.Column($"SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = '{LedgerContext.Index}'::regclass").Single();
        connection.Execute($"DROP INDEX {LedgerContext.Index}");
        return string.Join(",", connection.Column($"SELECT \"Id\"::text FROM lines WHERE {stored} ORDER BY \"Id\""));
    }

    [TestMethod]
    public void A_stored_condition_is_true_of_the_rows_its_lambda_is_true_of()
    {
        using var database = new LiveDatabase();
        using var connection = Lines(database);

        List<string> differ = [];
        // Two that SQL Server's spelling has no literal for, or stores through a converter.
        RowCase[] here =
        [
            new(x => x.Code + x.Grade == "ab", new Line { Code = "a", Grade = 'b' }, new Line { Code = "a", Grade = 'c' }),
            new(x => x.Code + (x.Big ?? 5ul) == "a5", new Line { Code = "a" }, new Line { Code = "a", Big = 6 }),
        ];
        foreach (var row in LedgerLines.Alike.Concat(here))
        {
            // The premise: the rows tell something apart.
            Assert.IsFalse(string.IsNullOrEmpty(row.InCSharp), row.ToString());
            if (InTheDatabase(database, connection, row) is var found && found != row.InCSharp)
                differ.Add($"{row}: true of {row.InCSharp} in C#, and of {found} on the server");
        }

        Assert.IsEmpty(differ, string.Join("\n", differ));
    }

    /// <summary>
    /// A TimeSpan compared with an interval, as the condition of an index and of a delete guard (#665):
    /// Npgsql's mapping writes minus (one day, 02:03:04) as an interval the server reads as 79016 seconds
    /// back, and not 93784. The other three values are written as they were.
    /// </summary>
    [TestMethod]
    public void A_condition_over_an_interval_is_true_of_the_rows_its_lambda_is_true_of()
    {
        using var database = new LiveDatabase();
        using var connection = Lines(database);

        List<string> differ = [];
        foreach (var value in new[] { new TimeSpan(1, 2, 3, 4), -new TimeSpan(1, 2, 3, 4), -new TimeSpan(2, 3, 4), TimeSpan.FromDays(-1) })
        foreach (var condition in new Expression<Func<Line, bool>>[] { x => x.Took == value, x => x.Took != value, x => x.Took > value, x => x.Took <= value })
        {
            // The value, one on each side of it, the one the server read in place of the second, and none.
            var row = new RowCase(condition,
                new Line { Took = value }, new Line { Took = value + TimeSpan.FromSeconds(1) }, new Line { Took = value - TimeSpan.FromSeconds(1) },
                new Line { Took = TimeSpan.FromSeconds(-79016) }, new Line());
            Assert.IsFalse(string.IsNullOrEmpty(row.InCSharp), row.ToString());

            var covered = InTheDatabase(database, connection, row);
            if (covered != row.InCSharp) differ.Add($"{condition.Body.NodeType} {value}: true of {row.InCSharp} in C#, and the index covers {covered}");

            using var guarded = new LedgerContext(pg => pg.DeleteGuard(LedgerContext.Index, when: condition), database.ConnectionString);
            connection.Execute(guarded.Statement());
            var kept = string.Join(",", Enumerable.Range(1, row.Rows.Length).Where(id => IsKept(connection, id)));
            connection.Execute($"DROP TRIGGER {LedgerContext.Index} ON lines");
            if (kept != row.InCSharp) differ.Add($"{condition.Body.NodeType} {value}: true of {row.InCSharp} in C#, and the guard keeps {kept}");
        }

        Assert.IsEmpty(differ, string.Join("\n", differ));

        static bool IsKept(NpgsqlConnection connection, int id)
        {
            try
            {
                connection.Execute($"DELETE FROM lines WHERE \"Id\" = {id}");
                return false;
            }
            catch (PostgresException refused) when (refused is { SqlState: PostgresErrorCodes.CheckViolation, ConstraintName: LedgerContext.Index })
            {
                return true;
            }
        }
    }

    /// <summary>
    /// A concatenation whose first two operands are no text, as the key of an index (#656). C# joins them because
    /// the lambda groups them with a text behind, <c>x.Total + (x.Id + x.Code)</c>; the operands are joined from the left
    /// since #519, and PostgreSQL has no operator for the first two (42883). Each index is created, and
    /// its expression is what the lambda is for each row.
    /// </summary>
    [TestMethod]
    public void A_key_that_begins_with_two_operands_that_are_no_text_is_what_its_lambda_is()
    {
        var seven = 7;
        Expression<Func<Line, string>>[] keys =
        [
            x => x.Total + (x.Id + x.Code), x => x.Key + (x.Total + x.Nick), x => x.Total + (x.Key + x.Code), x => seven + (x.Total + x.Code), x => -seven + (x.Total + x.Code),
            x => x.Total + (x.Id + (x.Total + x.Code)), x => (x.Total + (x.Id + x.Code)) + x.Key, x => x.Total + ((x.Count ?? 5) + x.Code), x => ((object?)x.Count ?? x.Total) + (x.Id + x.Code),
            x => x.Code.Length + (x.Total + x.Code), x => Sql.Raw<int>("{Total}") + (x.Id + x.Code),

            // The controls, which no cast is written for.
            x => x.Total + x.Code, x => x.Code + x.Total + x.Id, x => x.Grade + (x.Total + x.Code), x => x.Count + (x.Total + x.Code),
        ];
        Line[] rows = [new() { Id = 1, Total = 5, Code = "a" }, new() { Id = 2, Total = -5, Code = "bc", Nick = "n", Count = 3, Key = new Guid("00000000-0000-0000-0000-0000000000ab"), Grade = 'z' }];

        using var database = new LiveDatabase();
        using var connection = Lines(database);
        using (var context = new LedgerContext(index: null, database.ConnectionString))
        {
            context.AddRange(rows);
            context.SaveChanges();
        }

        foreach (var key in keys)
        {
            using var context = new LedgerContext(pg => pg.BTree(key, name: LedgerContext.Index), database.ConnectionString);
            connection.Execute(context.Statement());
            var stored = connection.Column($"SELECT pg_get_indexdef('{LedgerContext.Index}'::regclass, 1, true)").Single();
            connection.Execute($"DROP INDEX {LedgerContext.Index}");

            // What SQL written by hand is, C# cannot say: it is the total here.
            var inCSharp = ((Expression<Func<Line, string>>)new RawTotal().Visit(key)).Compile();
            CollectionAssert.AreEqual(rows.Select(inCSharp).ToList(), connection.Column($"SELECT {stored} FROM lines ORDER BY \"Id\""), $"{key}\n{stored}");
        }
    }

    private sealed class RawTotal : ExpressionVisitor
    {
        private ParameterExpression? _line;

        protected override Expression VisitLambda<T>(Expression<T> node)
        {
            _line = node.Parameters[0];
            return base.VisitLambda(node);
        }

        protected override Expression VisitMethodCall(MethodCallExpression node)
            => node.Method.DeclaringType == typeof(Sql) ? Expression.Property(_line!, nameof(Line.Total)) : base.VisitMethodCall(node);
    }

    /// <summary>
    /// Records, each a sentence of a page (#551): the condition is the one EF Core's query has, and
    /// PostgreSQL answers it otherwise than C#. A record that fails says that the server stopped, and
    /// the sentence goes then.
    /// </summary>
    [TestMethod]
    public void Where_PostgreSQL_answers_otherwise_than_CSharp()
    {
        (string Cause, RowCase Row, string InTheDatabase)[] records =
        [
            ("Trim takes off another set of characters: no no-break space", new(x => x.Code.Trim() == "ab", new Line { Code = "\u00A0ab" }, new Line { Code = "ab" }), "2"),
            ("Trim takes off another set of characters: no vertical tab", new(x => x.Code.Trim() == "ab", new Line { Code = "\vab" }, new Line { Code = "ab" }), "2"),
            ("Length counts code points: an emoji is one, and two chars to C#", new(x => x.Code.Length == 1, new Line { Code = "\U0001F600" }, new Line { Code = "a" }), "1,2"),
            ("NaN is equal to itself", new(x => x.Ratio == double.NaN, new Line { Ratio = double.NaN }), "1"),
            ("NaN is above every number", new(x => x.Ratio > 5, new Line { Ratio = double.NaN }), "1"),
            ("a char that is a blank is lost in a concatenation", new(x => x.Code + x.Grade == "a ", new Line { Code = "a", Grade = ' ' }), ""),
        ];

        using var database = new LiveDatabase();
        using var connection = Lines(database);

        foreach (var (cause, row, expected) in records)
        {
            Assert.AreNotEqual(expected, row.InCSharp, cause);
            Assert.AreEqual(expected, InTheDatabase(database, connection, row), cause);
        }

        // A text and a char are ordered by the column's collation, and C# compares the codes, where B is below a.
        connection.Execute("CREATE TABLE ordered (g character(1) COLLATE \"en-US-x-icu\"); INSERT INTO ordered VALUES ('B')");
        CollectionAssert.AreEqual(new[] { "false" }, connection.Column("SELECT (g < 'a')::text FROM ordered"));

        // Two texts are equal when they are the same characters, unless the collation is not deterministic.
        connection.Execute("CREATE COLLATION any_case (provider = icu, locale = 'und-u-ks-level2', deterministic = false)");
        CollectionAssert.AreEqual(new[] { "false|true" }, connection.Column("SELECT ('ACTIVE' = 'Active')::text || '|' || ('ACTIVE' = 'Active' COLLATE any_case)::text"));

        // What the page says to write for NaN: it is left out here as it is in C#.
        var withoutNaN = new RowCase(x => x.Ratio > 5 && x.Ratio != double.NaN, new Line { Ratio = double.NaN }, new Line { Ratio = 6 }, new Line { Ratio = 4 });
        Assert.AreEqual("2", withoutNaN.InCSharp);
        Assert.AreEqual("2", InTheDatabase(database, connection, withoutNaN));
    }

    /// <summary>A row with a property for each store type whose <c>=</c> is its own.</summary>
    private sealed class Berth
    {
        public int Id { get; set; }
        public string Code { get; set; } = "z";
        public string? Handle { get; set; }
        public string? Fixed { get; set; }
        public string? Payload { get; set; }
        public NpgsqlRange<int>? Nights { get; set; }
        public NpgsqlRange<int>[]? Stays { get; set; }
        public PhysicalAddress? Device { get; set; }
        public string? Route { get; set; }
        public DateTimeOffset? Opens { get; set; }
    }

    private sealed class Berths(string connection, Expression<Func<Berth, bool>>? where = null) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql(connection, o => o.UseSchemaKit()).EnableServiceProviderCaching(false).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.HasPostgresExtension("citext");
            modelBuilder.Entity<Berth>(berth =>
            {
                berth.ToTable("berths").Property(x => x.Id).ValueGeneratedNever();
                berth.Property(x => x.Handle).HasColumnType("citext");
                berth.Property(x => x.Fixed).HasColumnType("character(5)");
                berth.Property(x => x.Payload).HasColumnType("jsonb");
                berth.Property(x => x.Stays).HasColumnType("int4multirange");
                berth.Property(x => x.Device).HasColumnType("macaddr8");
                berth.Property(x => x.Route).HasColumnType("jsonpath");
                berth.Property(x => x.Opens).HasColumnType("time with time zone");
                if (where is not null) berth.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: where, name: "ix_berth")]);
            });
        }
    }

    /// <summary>
    /// Records, each a sentence of the page (#702): the type of the column has an <c>=</c> that passes over what C# tells
    /// apart, or the other way round. C# is asked over the row as EF Core reads it back.
    /// </summary>
    [TestMethod]
    public void Where_the_type_of_the_column_has_an_equality_of_its_own()
    {
        var six = PhysicalAddress.Parse("08-00-2B-01-02-03");
        var (inclusive, days) = (new NpgsqlRange<int>(1, true, 5, true), new NpgsqlRange<int>(1, true, 6, false));
        NpgsqlRange<int>[] apart = [new(1, true, 4, false), new(3, true, 6, false)];
        var opens = new DateTimeOffset(1, 1, 2, 2, 3, 4, TimeSpan.FromHours(2));
        (string Cause, Expression<Func<Berth, bool>> Condition, Func<Berth, bool> InCSharp, Berth Row, bool InTheDatabase)[] records =
        [
            ("a citext passes over case", x => x.Handle == "abc", x => x.Handle == "abc", new Berth { Handle = "ABC" }, true),
            ("a character(n) is read back with blanks behind", x => x.Fixed == "abc", x => x.Fixed == "abc", new Berth { Fixed = "abc" }, true),
            ("and joined without them", x => x.Fixed + x.Code == "abcz", x => x.Fixed + x.Code == "abcz", new Berth { Fixed = "abc" }, true),
            ("a jsonb has its own blanks", x => x.Payload == "{\"a\":1}", x => x.Payload == "{\"a\":1}", new Berth { Payload = "{\"a\":1}" }, true),
            ("a range of whole numbers is read back without its end", x => x.Nights == inclusive, x => x.Nights == inclusive, new Berth { Nights = inclusive }, true),
            ("a multirange is read back as the ranges that are left", x => x.Stays == apart, x => x.Stays!.SequenceEqual(apart), new Berth { Stays = apart }, true),
            ("a macaddr8 is read back with eight bytes", x => x.Device == six, x => x.Device!.Equals(six), new Berth { Device = six }, true),
            ("a time with a zone is another one in another zone", x => x.Opens == opens, x => x.Opens == opens, new Berth { Opens = opens.ToOffset(TimeSpan.Zero) }, false),
        ];

        using var database = new LiveDatabase();
        using (var context = new Berths(database.ConnectionString)) context.Database.EnsureCreated();
        using var connection = database.Open();

        foreach (var (cause, condition, inCSharp, row, expected) in records)
        {
            Assert.AreEqual(!expected, inCSharp(Stored(row)), cause);
            Assert.AreEqual(expected, Holds(condition), cause);
        }

        // The one form of a range is the other to PostgreSQL, whichever a lambda has.
        Stored(new Berth { Nights = inclusive });
        Assert.IsTrue(Holds(x => x.Nights == days));

        // A jsonpath is another text from the moment it is saved, and is joined as that one. It has no = of its own.
        Assert.AreEqual("$.\"a\"", Stored(new Berth { Route = "$.a" }).Route);
        Assert.IsFalse(Holds(x => x.Route + x.Code == "$.az"));
        Assert.IsTrue(Holds(x => x.Route + x.Code == "$.\"a\"z"));
        Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => Holds(x => x.Route == "$.a")).SqlState);

        Berth Stored(Berth row)
        {
            connection.Execute("TRUNCATE berths");
            row.Id = 1;
            using var context = new Berths(database.ConnectionString);
            context.Add(row);
            context.SaveChanges();
            context.ChangeTracker.Clear();
            return context.Set<Berth>().Single();
        }

        bool Holds(Expression<Func<Berth, bool>> condition)
        {
            using var context = new Berths(database.ConnectionString, condition);
            var statement = context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Sql().Single(sql => sql.Contains("ix_berth", StringComparison.Ordinal));
            connection.Execute(statement);
            var stored = connection.Column("SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = 'ix_berth'::regclass").Single();
            connection.Execute("DROP INDEX ix_berth");
            return connection.Column($"SELECT \"Id\"::text FROM berths WHERE {stored}").Count == 1;
        }
    }

    public sealed class Crossing
    {
        public int Id { get; set; }
        public DateTime Due { get; set; }
        public DateTime Local { get; set; }

        /// <summary>In a domain over <c>timestamp</c>.</summary>
        public DateTime LocalNote { get; set; }

        /// <summary>In a domain over <c>timestamptz</c>.</summary>
        public DateTime DueNote { get; set; }
    }

    /// <summary>
    /// A record of the page (#758): nothing in a model says what a domain is over, so a domain over <c>timestamp</c> beside a <c>timestamptz</c> is taken inside
    /// <c>Sql.Unchecked</c>, and so is one over <c>timestamptz</c> beside a <c>timestamp</c>. Either is compared by the time zone of the session, and the guard keeps
    /// other rows for another client. EF Core's query has the guard's rows in each zone for the first, and there is none for the second. By a zone
    /// named in SQL, and with both properties in one column type, a guard keeps what C# says.
    /// </summary>
    [TestMethod]
    public void A_domain_over_a_moment_is_compared_by_the_sessions_time_zone()
    {
        Expression<Func<Crossing, bool>> isLate = x => x.LocalNote > x.Due;
        var midnight = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        // Due is 5 hours after, at and 9 hours before the midnight in UTC that the other columns hold.
        Crossing[] rows = [.. new[] { 5, 0, -9 }.Select((hours, at) => new Crossing { Id = at + 1, Due = midnight.AddHours(hours), DueNote = midnight.AddHours(hours), LocalNote = midnight, Local = DateTime.SpecifyKind(midnight, DateTimeKind.Unspecified) })];
        const string InCSharp = "3";
        Assert.AreEqual(InCSharp, string.Join(",", rows.Where(isLate.Compile()).Select(row => row.Id)));

        CollectionAssert.AreEqual(new[] { "3", "2,3", "" }, Kept(x => Sql.Unchecked(x.LocalNote > x.Due), isLate));
        CollectionAssert.AreEqual(new[] { "3", "2,3", "" }, Kept(x => Sql.Unchecked(x.Local > x.DueNote)));
        CollectionAssert.AreEqual(new[] { InCSharp, InCSharp, InCSharp }, Kept(x => Sql.Raw<bool>("{LocalNote} AT TIME ZONE 'UTC' > {Due}")));
        CollectionAssert.AreEqual(new[] { InCSharp, InCSharp, InCSharp }, Kept(x => Sql.Raw<bool>("{Local} AT TIME ZONE 'UTC' > {DueNote}")));

        // Both properties in one column type, which is a timestamp with time zone and no domain any more. It is measured, and needs no marker.
        foreach (var row in rows) row.Local = midnight;
        CollectionAssert.AreEqual(new[] { InCSharp, InCSharp, InCSharp }, Kept(isLate, isLate, isOneType: true));
        CollectionAssert.AreEqual(new[] { InCSharp, InCSharp, InCSharp }, Kept(x => x.Local > x.DueNote, x => x.Local > x.DueNote, isOneType: true));

        using (var bare = Leaving.Context(options => options.UseNpgsql(Contexts.Offline), Table))
            Assert.ThrowsExactly<NotSupportedException>(() => bare.Set<Crossing>().Where(x => x.Local > x.DueNote).ToQueryString());

        List<string> Kept(Expression<Func<Crossing, bool>> when, Expression<Func<Crossing, bool>>? asked = null, bool isOneType = false)
        {
            using var database = new LiveDatabase();
            using var connection = database.Open();
            connection.Execute("CREATE DOMAIN local_moment AS timestamp; CREATE DOMAIN zoned_moment AS timestamptz");
            using (var context = Leaving.Context(options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()), modelBuilder =>
                   {
                       Columns(modelBuilder);
                       modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
                       modelBuilder.Entity<Crossing>().DeclarePostgres(pg => [pg.DeleteGuard("rc_late", when: when)]);
                   }))
            {
                context.Database.EnsureCreated();
                context.AddRange(rows.AsEnumerable<object>());
                context.SaveChanges();
            }

            return [.. new[] { "UTC", "America/New_York", "Asia/Tokyo" }.Select(zone =>
            {
                connection.Execute($"SET TIME ZONE '{zone}'");
                connection.Execute("BEGIN; DO $$ DECLARE i int; BEGIN FOR i IN 1..3 LOOP BEGIN DELETE FROM crossings WHERE \"Id\" = i; EXCEPTION WHEN check_violation THEN NULL; END; END LOOP; END $$");
                var kept = string.Join(",", connection.Column("SELECT \"Id\"::text FROM crossings ORDER BY 1"));
                connection.Execute("ROLLBACK");
                if (asked is not null)
                {
                    using var bare = Leaving.Context(options => options.UseNpgsql(connection), Columns);
                    Assert.AreEqual(kept, string.Join(",", bare.Set<Crossing>().Where(asked).Select(x => x.Id).Order().ToList()), $"EF Core's query in {zone}");
                }

                return kept;
            })];

            void Columns(ModelBuilder modelBuilder)
            {
                Table(modelBuilder);
                if (isOneType)
                    foreach (var name in new[] { nameof(Crossing.Local), nameof(Crossing.LocalNote), nameof(Crossing.DueNote) }) modelBuilder.Entity<Crossing>().Property(name).HasColumnType("timestamp with time zone");
            }
        }

        static void Table(ModelBuilder modelBuilder) => modelBuilder.Entity<Crossing>(crossings =>
        {
            crossings.ToTable("crossings").Property(x => x.Id).ValueGeneratedNever();
            crossings.Property(x => x.Local).HasColumnType("timestamp without time zone");
            crossings.Property(x => x.LocalNote).HasColumnType("local_moment");
            crossings.Property(x => x.DueNote).HasColumnType("zoned_moment");
        });
    }

    public sealed class Lease
    {
        public int Id { get; set; }
        public string Code { get; set; } = "a";

        /// <summary>In a <c>money</c>.</summary>
        public int Fee { get; set; }
        public NodaTime.Period Term { get; set; } = NodaTime.Period.Zero;
    }

    /// <summary>
    /// Records, a sentence each of the page and of the README (#715): what a column nobody has measured can do inside <c>Sql.Unchecked</c>. An
    /// <c>int</c> in a <c>money</c> is <c>$5.00</c> in a text (#721), and a <c>Period</c> of a month equals one of 30 days (#734). EF Core's query finds the same rows.
    /// </summary>
    [TestMethod]
    public void What_a_column_nobody_measured_does_in_the_marker_and_in_the_query()
    {
        var (month, days) = (NodaTime.Period.FromMonths(1), NodaTime.Period.FromDays(30));
        foreach (var (condition, marked, inCSharp, inTheDatabase) in new (Expression<Func<Lease, bool>>, Expression<Func<Lease, bool>>, int, int)[]
                 {
                     (x => x.Code + x.Fee == "a5", x => Sql.Unchecked(x.Code + x.Fee == "a5"), 1, 0), (x => x.Code + x.Fee == "a$5.00", x => Sql.Unchecked(x.Code + x.Fee == "a$5.00"), 0, 1),
                     (x => x.Term == days, x => Sql.Unchecked(x.Term == days), 0, 1),
                 })
        {
            using var database = new LiveDatabase();
            using var source = new NpgsqlDataSourceBuilder(database.ConnectionString).UseNodaTime().Build();
            using var context = Leaving.Context(options => options.UseNpgsql(source, o => { o.UseSchemaKit(); o.UseNodaTime(); }), m => m.DeclarePostgres(pg => [pg.RowConstraintFunction()]).Entity<Lease>(lease =>
            {
                lease.ToTable("leases").Property(x => x.Id).ValueGeneratedNever();
                lease.Property(x => x.Fee).HasColumnType("money");
                lease.DeclarePostgres(pg => [pg.DeleteGuard("rc_lease", when: marked)]);
            }));
            context.Database.EnsureCreated();
            context.Add(new Lease { Id = 1, Fee = 5, Term = month });
            context.SaveChanges();
            context.ChangeTracker.Clear();

            Assert.AreEqual(inCSharp, context.Set<Lease>().AsNoTracking().ToList().Count(condition.Compile()), condition.ToString());
            Assert.AreEqual(inTheDatabase, context.Set<Lease>().Count(condition), condition.ToString());
            using var connection = database.Open();
            connection.Execute("DO $$ BEGIN DELETE FROM leases; EXCEPTION WHEN check_violation THEN NULL; END $$");
            Assert.AreEqual(inTheDatabase, connection.Column("SELECT \"Id\"::text FROM leases").Count, condition.ToString());
        }
    }

    public enum TicketPriority { Low, Medium, High }

    public sealed class Ticket
    {
        public int Id { get; set; }
        public TicketPriority Priority { get; set; }
    }

    /// <summary>
    /// A record of the page (#720): an enum type is ordered by its labels, which MapEnum has created as high, low, medium. A guard inside <c>Sql.Unchecked</c> keeps
    /// the rows EF Core's query returns, and lets one with High go. Over a type whose labels were created in the order of the values it keeps what C# says, and so does <c>==</c> over either.
    /// </summary>
    [TestMethod]
    public void An_order_over_an_enum_type_is_the_order_of_its_labels()
    {
        foreach (var (labels, when, kept) in new (string[], System.Linq.Expressions.Expression<Func<Ticket, bool>>, string)[]
                 {
                     ([], x => Sql.Unchecked(x.Priority > TicketPriority.Low), "2"), (["low", "medium", "high"], x => Sql.Unchecked(x.Priority > TicketPriority.Low), "2,3"),
                     ([], x => x.Priority == TicketPriority.Medium || x.Priority == TicketPriority.High, "2,3"),
                 })
        {
            using var database = new LiveDatabase();
            using (var context = Tickets(database.ConnectionString)) context.Database.EnsureCreated();
            using var source = new NpgsqlDataSourceBuilder(database.ConnectionString).MapEnum<TicketPriority>("priority").Build();
            using var connection = source.OpenConnection();
            using (var context = Tickets(connection))
            {
                context.AddRange(new Ticket { Id = 1, Priority = TicketPriority.Low }, new Ticket { Id = 2, Priority = TicketPriority.Medium }, new Ticket { Id = 3, Priority = TicketPriority.High });
                context.SaveChanges();
                System.Linq.Expressions.Expression<Func<Ticket, bool>> above = x => x.Priority > TicketPriority.Low;
                Assert.AreEqual(labels.Length == 0 ? "2" : "2,3", string.Join(",", context.Set<Ticket>().Where(above).OrderBy(x => x.Id).Select(x => x.Id)), "EF Core's query.");
            }

            connection.Execute("DO $$ DECLARE i int; BEGIN FOR i IN 1..3 LOOP BEGIN DELETE FROM tickets WHERE \"Id\" = i; EXCEPTION WHEN check_violation THEN NULL; END; END LOOP; END $$");
            Assert.AreEqual(kept, string.Join(",", connection.Column("SELECT \"Id\"::text FROM tickets ORDER BY 1")), when.ToString());

            DbContext Tickets(object to) => Leaving.Context(
                options => _ = to is string text ? options.UseNpgsql(text, Wired) : options.UseNpgsql((NpgsqlConnection)to, Wired),
                modelBuilder =>
                {
                    if (labels.Length > 0) modelBuilder.HasPostgresEnum("priority", labels);
                    modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
                    modelBuilder.Entity<Ticket>(tickets =>
                    {
                        tickets.ToTable("tickets").Property(x => x.Id).ValueGeneratedNever();
                        tickets.DeclarePostgres(pg => [pg.DeleteGuard("rc_urgent", when: when)]);
                    });
                });
        }

        static void Wired(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder o) => o.MapEnum<TicketPriority>("priority").UseSchemaKit();
    }

    /// <summary>
    /// Why a key over a property stored through a converter is refused too (#549), with the SQL the
    /// translator wrote for one: over cents and units a unique index takes two rows the lambda gives
    /// one value and refuses two it gives different ones, and beside a boolean a flag stored as a
    /// letter is no SQL the server takes. And the key that is taken, a <c>??</c> of cents alone.
    /// </summary>
    [TestMethod]
    public void A_refused_key_would_have_compared_what_is_stored()
    {
        using var database = new LiveDatabase();
        using var connection = Lines(database);
        connection.Execute("CREATE UNIQUE INDEX ux_mixed ON lines ((coalesce(\"Part\", \"Amount\")))");
        System.Linq.Expressions.Expression<Func<Line, decimal>> key = x => x.Part ?? x.Amount;
        var value = key.Compile();

        void Add(params Line[] rows)
        {
            connection.Execute("TRUNCATE lines");
            using var context = new LedgerContext(index: null, database.ConnectionString);
            for (var i = 0; i < rows.Length; i++) rows[i].Id = i + 1;
            context.AddRange(rows);
            context.SaveChanges();
        }

        Line[] alike = [new() { Part = 5m }, new() { Amount = 5m }];
        Assert.AreEqual(value(alike[0]), value(alike[1]));
        Add(alike);

        Line[] apart = [new() { Part = 5m }, new() { Amount = 500m }];
        Assert.AreNotEqual(value(apart[0]), value(apart[1]));
        Assert.AreEqual("23505", ((PostgresException)Assert.ThrowsExactly<DbUpdateException>(() => Add(apart)).InnerException!).SqlState);

        Assert.AreEqual("42804", Assert.ThrowsExactly<PostgresException>(() => connection.Execute("CREATE INDEX ix_flag ON lines ((coalesce(\"Flag\", TRUE)))")).SqlState);
    }

    /// <summary>
    /// A char compared with a number was written as the two columns, which the server has no operator
    /// for (#619): the migration never applied. The condition over the code, written by hand as the
    /// message says, is true of the rows C# says.
    /// </summary>
    [TestMethod]
    public void A_char_is_compared_with_no_number_and_its_code_is_SQL_by_hand()
    {
        (string Written, System.Linq.Expressions.Expression<Func<Line, bool>> ByHand)[] sql =
        [
            ("\"Grade\" = \"Total\"", x => Sql.Raw<bool>("ascii({Grade}) = {Total}")),
            ("\"Grade\" <> \"Total\"", x => Sql.Raw<bool>("ascii({Grade}) <> {Total}")),
            ("\"Grade\" > \"Total\"", x => Sql.Raw<bool>("ascii({Grade}) > {Total}")),
            ("\"Total\" <= \"Grade\"", x => Sql.Raw<bool>("{Total} <= ascii({Grade})")),
            ("\"Grade\" = coalesce(\"Count\", 53)", x => Sql.Raw<bool>("ascii({Grade}) = coalesce({Count}, 53)")),
        ];

        using var database = new LiveDatabase();
        using var connection = Lines(database);
        Assert.HasCount(sql.Length, LedgerLines.CharBesideNumber);

        foreach (var (row, (written, byHand)) in LedgerLines.CharBesideNumber.Zip(sql))
        {
            Assert.IsFalse(string.IsNullOrEmpty(row.InCSharp), row.ToString());
            Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => connection.Execute($"CREATE INDEX ix_code ON lines (\"Id\") WHERE {written}"), written).SqlState);
            Assert.AreEqual(row.InCSharp, InTheDatabase(database, connection, row with { Condition = byHand }), written);
        }
    }

    /// <summary>
    /// Why each refusal is there: the SQL the translator wrote, over the rows of the refused lambda,
    /// is true of other rows than the lambda, or no SQL the server takes.
    /// </summary>
    [TestMethod]
    public void A_refused_lambda_would_have_been_true_of_other_rows()
    {
        (RowCase Row, string Written)[] refused =
        [
            (LedgerLines.ConvertedInside[0].Case, "\"Paid\" = coalesce(\"Price\", \"Amount\")"),
            (LedgerLines.ConvertedInside[1].Case, "coalesce(\"Part\", \"Amount\") = \"Amount\""),
            (LedgerLines.ConvertedInside[2].Case, "coalesce(\"Part\", \"Exact\") = \"Paid\""),
            (LedgerLines.ConvertedInside[3].Case, "length(\"Secret\") = \"Total\""),
            (LedgerLines.ConvertedInside[4].Case, "lower(\"Secret\") = \"Name\""),
            (LedgerLines.NullableInput[0], "replace(\"Code\", '-', \"Nick\") = \"Name\""),
            (LedgerLines.NullableInput[1], "\"Nick\" IS NULL"),
            (LedgerLines.OtherText[0].Case, "((\"Code\" || '/') || \"Plain\") = 'a/True'"),
            (LedgerLines.OtherText[1].Case, "((\"Code\" || '/') || \"Kind\") = 'a/Closed'"),
            (LedgerLines.OtherText[3].Case, "(\"Code\" || \"Ratio\") = 'a1E+20'"),
            (new RowCase(x => x.Code + (int)x.Grade == "a65", new Line { Code = "a", Grade = 'A' }), "(\"Code\" || \"Grade\") = 'a65'"),
            (new RowCase(x => x.Code + (int)x.Grade == "aA", new Line { Code = "a", Grade = 'A' }), "(\"Code\" || \"Grade\") = 'aA'"),
            (new RowCase(x => x.Code + x.Scaled == "a5", new Line { Code = "a", Scaled = 5 }), "(\"Code\" || \"Scaled\") = 'a5'"),
        ];

        using var database = new LiveDatabase();
        using var connection = Lines(database);
        using var context = new LedgerContext(index: null, database.ConnectionString);

        foreach (var (row, written) in refused)
        {
            connection.Execute("TRUNCATE lines");
            for (var i = 0; i < row.Rows.Length; i++) row.Rows[i].Id = i + 1;
            context.AddRange(row.Rows);
            context.SaveChanges();
            context.ChangeTracker.Clear();

            var found = string.Join(",", connection.Column($"SELECT \"Id\"::text FROM lines WHERE {written} ORDER BY \"Id\""));
            Assert.AreNotEqual(row.InCSharp, found, $"{row}: {written}");
        }

        Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => connection.Execute("SELECT 1 FROM lines WHERE \"Flag\" = (\"Count\" IS NOT NULL)")).SqlState);
    }
}
