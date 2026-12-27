using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>A database of a test's own on the server of <c>SCHEMAKIT_TEST_PG</c>, dropped when the test is done.</summary>
internal sealed class LiveDatabase : IDisposable
{
    private readonly string _name = $"sk_{Guid.NewGuid():N}";

    /// <param name="options">What follows the name in <c>CREATE DATABASE</c>, such as a locale; nothing for the server's own.</param>
    public LiveDatabase(string options = "")
    {
        using var server = PostgresServer.Open();
        server.Execute($"CREATE DATABASE \"{_name}\" {options}");
        ConnectionString = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = _name, Pooling = false }.ToString();
    }

    public string ConnectionString { get; }

    public NpgsqlConnection Open()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        return connection;
    }

    public void Execute(string sql)
    {
        using var connection = Open();
        connection.Execute(sql);
    }

    /// <summary>
    /// Every exclusion constraint the database holds: its table, its name, its backing index and
    /// its definition as the server writes it. No OID: a rebuilt constraint is the same constraint.
    /// </summary>
    public List<string> Exclusions()
    {
        using var connection = Open();
        return connection.Column(
            """
            SELECT n.nspname || '.' || t.relname || ' | ' || c.conname || ' | index ' || i.relname || ' | ' || pg_get_constraintdef(c.oid)
            FROM pg_constraint c
            JOIN pg_class t ON t.oid = c.conrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_class i ON i.oid = c.conindid
            WHERE c.contype = 'x'
            ORDER BY 1
            """);
    }

    /// <summary>
    /// Every index the database holds that is no primary key: its table and its definition as the
    /// server writes it, which names the index and its schema. No OID: a rebuilt index is the same index.
    /// </summary>
    public List<string> Indexes()
    {
        using var connection = Open();
        return connection.Column(
            """
            SELECT n.nspname || '.' || t.relname || ' | ' || pg_get_indexdef(i.indexrelid)
            FROM pg_index i
            JOIN pg_class t ON t.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            WHERE NOT i.indisprimary AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
            ORDER BY 1
            """);
    }

    public string IndexOid(string name)
    {
        using var connection = Open();
        return connection.Column($"SELECT c.oid::text FROM pg_class c WHERE c.relkind = 'i' AND c.relname = '{name}'").Single();
    }

    public string ConstraintOid(string name)
    {
        using var connection = Open();
        return connection.Column($"SELECT oid::text FROM pg_constraint WHERE conname = '{name}'").Single();
    }

    /// <summary>Applies what the differ scaffolds for a new database: the first migration.</summary>
    public void Create<TModel>() where TModel : ITestModel => Apply<TModel>(source: null);

    /// <summary>Applies what the differ scaffolds to get from one model to the other, through the provider's generator.</summary>
    public void Migrate<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
        => Migrate<TFrom, TTo>(scaffolded => scaffolded);

    /// <summary>The same with the migration edited by hand before it is applied, as a consumer adds a statement of their own.</summary>
    public void Migrate<TFrom, TTo>(Func<IReadOnlyList<MigrationOperation>, IReadOnlyList<MigrationOperation>> edit)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Contexts.Of<TFrom>();
        Apply<TTo>(from.Relational(), edit);
    }

    /// <summary>
    /// What the server makes of the declared objects under EF Core's own statements of a
    /// migration, with nothing of SchemaKit's run: refused with a SQLSTATE, the same index as
    /// before, the one <c>EnsureCreated()</c> builds for the target, or another, by its text.
    /// </summary>
    /// <param name="rows">Rows to have in the table, for what the server finds only when it evaluates a condition.</param>
    public static string UnderEfCoresStatementsAlone<TFrom, TTo>(string? rows = null)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var altered = new LiveDatabase();
        using var created = new LiveDatabase();
        using (var target = Contexts.Of<TTo>(created.ConnectionString)) target.Database.EnsureCreated();
        altered.Create<TFrom>();
        if (rows is not null) altered.Execute(rows);
        var before = altered.IndexOid(AlteredColumnModels.Name);

        using var from = Contexts.Of<TFrom>();
        using var context = Contexts.Of<TTo>(altered.ConnectionString);
        var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(from.Relational(), context.Relational())
            .Where(operation => operation is not Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation).ToList();
        Assert.AreNotEqual(0, operations.Count, "EF Core has nothing to alter between the two models, so nothing is measured.");
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model);

        try
        {
            context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());
        }
        catch (PostgresException refused)
        {
            return $"refused {refused.SqlState}";
        }

        List<string> Objects(LiveDatabase database) => [.. database.Exclusions(), .. database.Indexes()];
        if (!Objects(created).SequenceEqual(Objects(altered))) return "another: " + string.Join("\n", Objects(altered));
        return altered.IndexOid(AlteredColumnModels.Name) == before ? "left as it was" : "built again as declared";
    }

    private void Apply<TTo>(IRelationalModel? source, Func<IReadOnlyList<MigrationOperation>, IReadOnlyList<MigrationOperation>>? edit = null) where TTo : ITestModel
    {
        using var context = Contexts.Of<TTo>(ConnectionString);
        var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(source, context.Relational());
        if (edit is not null) operations = edit(operations);
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model);
        context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());

        // One oracle with the feature (#268): whatever a live test migrates to, the verifier has
        // to call clean. The catalog's text, compared with what EnsureCreated() builds, is the
        // tests' own judge; this is the verifier's, asked of every database a test leaves.
        var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
        Assert.IsTrue(report.IsClean, $"After the migration to {typeof(TTo).Name} the verifier does not call the database clean:\n{string.Join("\n", report.NotPresent)}");
    }

    public void Dispose()
    {
        using var server = PostgresServer.Open();
        server.Execute($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)");
    }
}

/// <summary>
/// The oracles of the plan's section 4 for exclusion constraints, on a live server: what the
/// catalog holds after each path that creates the constraint, whether the rows it must refuse are
/// refused, and whether a migration leaves the catalog <c>EnsureCreated()</c> would have built.
/// A statement that reads correctly proves none of it.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgExclusionLiveTests
{
    private const string Scheduling =
        """public.role_grants | ex_role_grant_active_period | index ex_role_grant_active_period | EXCLUDE USING gist ("GranteeId" WITH =, "RoleId" WITH =, "Period" WITH &&) WHERE (("RevokedOn" IS NULL)) DEFERRABLE INITIALLY DEFERRED""";

    // From the first day up to, and without, the second: PostgreSQL's own form of a date range.
    private static NpgsqlRange<DateOnly> Days(int from, int to)
        => new(new DateOnly(2026, 1, from), lowerBoundIsInclusive: true, new DateOnly(2026, 1, to), upperBoundIsInclusive: false);

    private static RoleGrant Grant(int grantee, int role, int from, int to, bool revoked = false)
        => new() { GranteeId = grantee, RoleId = role, Period = Days(from, to), RevokedOn = revoked ? new DateOnly(2026, 2, 1) : null };

    // ── Every path that creates the constraint ──

    [TestMethod]
    public void EnsureCreated_creates_the_constraint()
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<Models.Scheduling>(database.ConnectionString);

        context.Database.EnsureCreated();

        CollectionAssert.AreEqual(new[] { Scheduling }, database.Exclusions());
    }

    /// <summary>The script is applied, not read: one that lacks a terminator, or orders the constraint before its table, fails here.</summary>
    [TestMethod]
    public void The_create_script_creates_the_constraint()
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<Models.Scheduling>();

        database.Execute(context.Database.GenerateCreateScript());

        CollectionAssert.AreEqual(new[] { Scheduling }, database.Exclusions());
    }

    [TestMethod]
    public void A_first_migration_creates_the_constraint()
    {
        using var database = new LiveDatabase();

        database.Create<Models.Scheduling>();

        CollectionAssert.AreEqual(new[] { Scheduling }, database.Exclusions());
    }

    [TestMethod]
    public void A_default_name_and_an_expression_reach_the_catalog()
    {
        using var database = new LiveDatabase();

        database.Create<Models.Unnamed>();

        CollectionAssert.AreEqual(
            new[] { """public.role_grants | EX_role_grants_GranteeId_lowerNote_Period | index EX_role_grants_GranteeId_lowerNote_Period | EXCLUDE USING gist ("GranteeId" WITH =, lower("Note") WITH =, "Period" WITH &&)""" },
            database.Exclusions());
    }

    // ── btree_gist ──

    private static List<string> Extensions(LiveDatabase database)
    {
        using var connection = database.Open();
        return connection.Column("SELECT extname::text FROM pg_extension WHERE extname <> 'plpgsql' ORDER BY 1");
    }

    /// <summary>
    /// The premise of every other test here, said once: the database of a test has no extension,
    /// and the model declares none. Each path that created the constraint installed it.
    /// </summary>
    [TestMethod]
    public void A_database_without_the_extension_gets_it_from_the_migration()
    {
        using var database = new LiveDatabase();
        Assert.AreEqual(0, Extensions(database).Count);

        database.Create<Models.Scheduling>();

        CollectionAssert.AreEqual(new[] { "btree_gist" }, Extensions(database));
    }

    [TestMethod]
    public void A_constraint_on_a_range_alone_installs_nothing()
    {
        using var database = new LiveDatabase();

        database.Create<Models.RangeOnly>();

        Assert.AreEqual(0, Extensions(database).Count);
        Assert.AreEqual(1, database.Exclusions().Count);
    }

    /// <summary>An expression compared by <c>=</c> needs it as a column does: without the statement this add fails.</summary>
    [TestMethod]
    public void A_constraint_with_an_expression_compared_by_equality_gets_the_extension()
    {
        using var database = new LiveDatabase();

        database.Create<Models.ExpressionCompared>();

        CollectionAssert.AreEqual(new[] { "btree_gist" }, Extensions(database));
    }

    [TestMethod]
    public void A_model_that_declares_the_extension_itself_applies()
    {
        using var database = new LiveDatabase();

        database.Create<Models.SchedulingWithTheExtensionDeclared>();

        CollectionAssert.AreEqual(new[] { Scheduling }, database.Exclusions());
    }

    /// <summary>
    /// What the switch means, and why the injection exists: suppressed, the migration installs
    /// nothing, and on a database that lacks the extension PostgreSQL refuses the constraint. With
    /// the extension installed by other means the same migration applies.
    /// </summary>
    [TestMethod]
    public void Suppressed_the_migration_needs_the_extension_to_be_there()
    {
        using var without = new LiveDatabase();
        var refusal = Assert.ThrowsExactly<PostgresException>(without.Create<Models.SchedulingSuppressed>);
        Assert.AreEqual(PostgresErrorCodes.UndefinedObject, refusal.SqlState);
        StringAssert.Contains(refusal.MessageText, "no default operator class for access method \"gist\"");

        using var with = new LiveDatabase();
        with.Execute("CREATE EXTENSION btree_gist");
        with.Create<Models.SchedulingSuppressed>();
        CollectionAssert.AreEqual(new[] { Scheduling }, with.Exclusions());
    }

    /// <summary>A constraint is added to a table that exists, on a database that was created without the extension.</summary>
    [TestMethod]
    public void A_later_migration_installs_the_extension_too()
    {
        using var database = new LiveDatabase();
        database.Create<Models.RangeOnly>();

        database.Migrate<Models.RangeOnly, Models.Scheduling>();

        CollectionAssert.AreEqual(new[] { "btree_gist" }, Extensions(database));
        CollectionAssert.AreEqual(new[] { Scheduling }, database.Exclusions());
    }

    /// <summary>
    /// A column's type changes to one GiST has no operator class for. PostgreSQL rebuilds the
    /// constraint's index under it, and without the extension that fails (42704), so the migration
    /// brings it although it creates nothing (#81).
    /// </summary>
    /// <remarks>
    /// The other direction is not SchemaKit's to make work: PostgreSQL casts no text to ltree by
    /// itself (42804), so Npgsql's own statement for the column fails, with or without a constraint.
    /// </remarks>
    [TestMethod]
    public void A_type_change_that_begins_the_need_for_the_extension_applies()
    {
        using var database = new LiveDatabase();
        database.Create<Models.NoteAsLtree>();
        CollectionAssert.AreEqual(new[] { "ltree" }, Extensions(database));

        database.Migrate<Models.NoteAsLtree, Models.NoteAsText>();
        CollectionAssert.Contains(Extensions(database), "btree_gist");
        Assert.AreEqual(1, database.Exclusions().Count);
    }

    // ── Behaviour: what must fail does, what must pass does ──

    [TestMethod]
    public void Overlapping_rows_are_refused_and_rows_outside_the_filter_are_not()
    {
        using var database = new LiveDatabase();
        database.Create<Models.Immediate>();

        void Save(RoleGrant grant)
        {
            using var context = Contexts.Of<Models.Immediate>(database.ConnectionString);
            context.Grants.Add(grant);
            context.SaveChanges();
        }

        Save(Grant(grantee: 1, role: 1, from: 1, to: 10));

        // The same grantee and role over days that overlap: the one thing the constraint is for.
        var refusal = Assert.ThrowsExactly<DbUpdateException>(() => Save(Grant(1, 1, 5, 15)));
        Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, ((PostgresException)refusal.InnerException!).SqlState);
        Assert.AreEqual(Models.Name, ((PostgresException)refusal.InnerException!).ConstraintName);

        // Each of these differs from the refused row in one thing.
        Save(Grant(2, 1, 5, 15));                  // another grantee
        Save(Grant(1, 2, 5, 15));                  // another role
        Save(Grant(1, 1, 10, 20));                 // adjacent: a range ends before its upper bound
        Save(Grant(1, 1, 5, 15, revoked: true));   // revoked: outside the filter
        Save(Grant(1, 1, 5, 15, revoked: true));   // and a second one like it

        using var read = Contexts.Of<Models.Immediate>(database.ConnectionString);
        Assert.AreEqual(6, read.Grants.Count());
    }

    private sealed class RoomBooking
    {
        public int Id { get; set; }
        public int? RoomId { get; set; }
        public NpgsqlRange<DateOnly> Period { get; set; }
    }

    private sealed class RoomBookings(string connection, bool noRoomIsARoom) : DbContext
    {
        public DbSet<RoomBooking> Bookings => Set<RoomBooking>();

        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql(connection, o => o.UseSchemaKit()).EnableServiceProviderCaching(false).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<RoomBooking>().DeclarePostgres(pg =>
        [
            pg.Exclusion(noRoomIsARoom ? pg.Equal(x => x.RoomId ?? 0).Overlaps(x => x.Period) : pg.Equal(x => x.RoomId).Overlaps(x => x.Period), name: "ex_room"),
        ]);
    }

    /// <summary>
    /// A record, and a sentence of the package's README and of <c>Equal</c> (#730): PostgreSQL does not check a row with a null
    /// in an element compared by <c>=</c>, and a value in the null's place has it checked.
    /// </summary>
    [TestMethod]
    [DataRow(false, "2 taken")]
    [DataRow(true, "23P01")]
    public void A_row_with_a_null_compared_by_equality_is_checked_only_with_a_value_in_its_place(bool noRoomIsARoom, string twoWithoutARoom)
    {
        using var database = new LiveDatabase();
        using (var context = new RoomBookings(database.ConnectionString, noRoomIsARoom)) context.Database.EnsureCreated();

        Assert.AreEqual(twoWithoutARoom, Two(null));
        Assert.AreEqual("23P01", Two(7));

        string Two(int? room)
        {
            using var context = new RoomBookings(database.ConnectionString, noRoomIsARoom);
            context.AddRange(new RoomBooking { RoomId = room, Period = Days(1, 10) }, new RoomBooking { RoomId = room, Period = Days(5, 15) });
            try
            {
                return $"{context.SaveChanges()} taken";
            }
            catch (DbUpdateException refused) when (refused.InnerException is PostgresException { ConstraintName: "ex_room" } inner)
            {
                return inner.SqlState;
            }
        }
    }

    /// <summary>
    /// An entity split over two tables (#191): the constraint is in the second, where its column
    /// is, as <c>EnsureCreated()</c> builds it too, and two berths whose periods overlap are refused.
    /// </summary>
    [TestMethod]
    public void On_a_split_entity_the_table_with_the_column_refuses_overlapping_rows()
    {
        using var database = new LiveDatabase();
        database.Create<Models.BerthPeriodsMayNotOverlap>();

        CollectionAssert.AreEqual(
            new[] { """public.berth_periods | ex_berth | index ex_berth | EXCLUDE USING gist ("Period" WITH &&)""" },
            database.Exclusions());

        using (var created = new LiveDatabase())
        {
            using var fresh = Contexts.Of<Models.BerthPeriodsMayNotOverlap>(created.ConnectionString);
            fresh.Database.EnsureCreated();
            CollectionAssert.AreEqual(database.Exclusions(), created.Exclusions());
        }

        void Save(Berth berth)
        {
            using var context = Contexts.Of<Models.BerthPeriodsMayNotOverlap>(database.ConnectionString);
            context.Add(berth);
            context.SaveChanges();
        }

        Save(new Berth { PierId = 1, Period = Days(1, 10) });
        Save(new Berth { PierId = 1, Period = Days(10, 20) });

        var refusal = (PostgresException)Assert.ThrowsExactly<DbUpdateException>(() => Save(new Berth { PierId = 2, Period = Days(5, 15) })).InnerException!;
        Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, refusal.SqlState);
        Assert.AreEqual("ex_berth", refusal.ConstraintName);
    }

    /// <summary>
    /// A constraint declared on the root of a TPC hierarchy is in every table of it (#118), and
    /// each table refuses its own overlapping rows, under its own constraint's name. What a
    /// migration leaves is what <c>EnsureCreated()</c> builds. A stay and a hold of one room that
    /// overlap are both taken: they are rows of two tables, and no constraint holds across tables.
    /// </summary>
    [TestMethod]
    public void On_the_root_of_TPC_each_table_refuses_its_own_overlapping_rows()
    {
        using var database = new LiveDatabase();
        database.Create<Models.ReservationsInThreeTablesDeclaredOnTheRoot>();

        const string Definition = """EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&)""";
        CollectionAssert.AreEqual(
            new[]
            {
                $"public.holds | ex_reservation_holds | index ex_reservation_holds | {Definition}",
                $"public.reservations | ex_reservation | index ex_reservation | {Definition}",
                $"public.stays | ex_reservation_stays | index ex_reservation_stays | {Definition}",
            },
            database.Exclusions());

        using (var created = new LiveDatabase())
        {
            using var context = Contexts.Of<Models.ReservationsInThreeTablesDeclaredOnTheRoot>(created.ConnectionString);
            context.Database.EnsureCreated();
            CollectionAssert.AreEqual(database.Exclusions(), created.Exclusions());
        }

        var id = 0;
        void Save(Reservation reservation)
        {
            reservation.Id = ++id;
            using var context = Contexts.Of<Models.ReservationsInThreeTablesDeclaredOnTheRoot>(database.ConnectionString);
            context.Add(reservation);
            context.SaveChanges();
        }

        string Refused(Reservation reservation)
        {
            var refusal = (PostgresException)Assert.ThrowsExactly<DbUpdateException>(() => Save(reservation)).InnerException!;
            Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, refusal.SqlState);
            return refusal.ConstraintName!;
        }

        Save(new Reservation { RoomId = 1, Period = Days(1, 10) });
        Save(new Stay { RoomId = 1, Period = Days(1, 10) });
        Save(new Hold { RoomId = 1, Period = Days(1, 10) });

        Assert.AreEqual("ex_reservation", Refused(new Reservation { RoomId = 1, Period = Days(5, 15) }));
        Assert.AreEqual("ex_reservation_stays", Refused(new Stay { RoomId = 1, Period = Days(5, 15) }));
        Assert.AreEqual("ex_reservation_holds", Refused(new Hold { RoomId = 1, Period = Days(5, 15) }));

        Save(new Stay { RoomId = 2, Period = Days(5, 15) });
    }

    /// <summary>
    /// A multirange, as an array of ranges and as a list of them, reaches the catalog as one, and
    /// the constraint refuses rows whose ranges overlap anywhere (#104). The equality element on
    /// the integer brings btree_gist; the multirange needs nothing.
    /// </summary>
    [TestMethod]
    public void A_constraint_on_a_multirange_refuses_overlapping_rows()
    {
        using var database = new LiveDatabase();
        database.Create<Models.Multiranges>();

        CollectionAssert.AreEqual(
            new[]
            {
                """public.rosters | ex_leave | index ex_leave | EXCLUDE USING gist ("Leave" WITH &&)""",
                """public.rosters | ex_shifts | index ex_shifts | EXCLUDE USING gist ("WorkerId" WITH =, "Shifts" WITH &&)""",
            },
            database.Exclusions());
        using (var connection = database.Open())
        {
            CollectionAssert.AreEqual(
                new[] { "Leave datemultirange", "Shifts datemultirange" },
                connection.Column("""SELECT attname || ' ' || format_type(atttypid, atttypmod) FROM pg_attribute WHERE attrelid = 'rosters'::regclass AND attname IN ('Shifts', 'Leave') ORDER BY 1"""));
        }

        void Save(int worker, NpgsqlRange<DateOnly>[] shifts, params NpgsqlRange<DateOnly>[] leave)
        {
            using var context = Contexts.Of<Models.Multiranges>(database.ConnectionString);
            context.Set<Roster>().Add(new Roster { WorkerId = worker, Shifts = shifts, Leave = [.. leave] });
            context.SaveChanges();
        }

        void Refused(string constraint, Action save)
        {
            var refusal = Assert.ThrowsExactly<DbUpdateException>(save);
            Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, ((PostgresException)refusal.InnerException!).SqlState);
            Assert.AreEqual(constraint, ((PostgresException)refusal.InnerException!).ConstraintName);
        }

        Save(1, [Days(1, 5), Days(10, 15)], Days(1, 2));

        // The second range of the first row overlaps: a multirange is compared as a whole.
        Refused("ex_shifts", () => Save(1, [Days(12, 13)], Days(20, 21)));
        Refused("ex_leave", () => Save(2, [], Days(1, 3), Days(25, 26)));

        Save(2, [Days(12, 13)], Days(20, 21));      // another worker
        Save(1, [Days(5, 10)], Days(2, 3));         // the gap between the shifts, adjacent on both sides

        using var read = Contexts.Of<Models.Multiranges>(database.ConnectionString);
        Assert.AreEqual(3, read.Set<Roster>().Count());
    }

    /// <summary>
    /// Issue 347: the SP-GiST constraint the factory declares reaches the catalog as written, the
    /// verifier finds it (<see cref="LiveDatabase" /> asks it after the migration), and two rows
    /// whose ranges overlap are refused among the rows the condition covers.
    /// </summary>
    [TestMethod]
    public void An_SP_GiST_constraint_from_the_factory_refuses_overlapping_rows()
    {
        using var database = new LiveDatabase();
        database.Create<Models.SpGistByTheFactory>();

        CollectionAssert.AreEqual(
            new[] { """public.role_grants | ex_range_sp | index ex_range_sp | EXCLUDE USING spgist ("Period" WITH &&) WHERE (("RevokedOn" IS NULL))""" },
            database.Exclusions());

        void Save(RoleGrant grant)
        {
            using var context = Contexts.Of<Models.SpGistByTheFactory>(database.ConnectionString);
            context.Grants.Add(grant);
            context.SaveChanges();
        }

        Save(Grant(grantee: 1, role: 1, from: 1, to: 10));

        // Another grantee and another role: the range is the constraint's one element.
        var refusal = Assert.ThrowsExactly<DbUpdateException>(() => Save(Grant(2, 2, 5, 15)));
        Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, ((PostgresException)refusal.InnerException!).SqlState);
        Assert.AreEqual("ex_range_sp", ((PostgresException)refusal.InnerException!).ConstraintName);

        Save(Grant(2, 2, 10, 20));                 // adjacent: a range ends before its upper bound
        Save(Grant(2, 2, 5, 15, revoked: true));   // revoked: outside the condition

        using var read = Contexts.Of<Models.SpGistByTheFactory>(database.ConnectionString);
        Assert.AreEqual(3, read.Grants.Count());
    }

    /// <summary><c>INITIALLY DEFERRED</c>: rows may overlap inside a transaction, and not when it commits.</summary>
    [TestMethod]
    public void A_deferred_constraint_is_checked_at_commit()
    {
        using var database = new LiveDatabase();
        database.Create<Models.Scheduling>();

        using var context = Contexts.Of<Models.Scheduling>(database.ConnectionString);
        var first = Grant(1, 1, 1, 10);
        context.Grants.Add(first);
        context.SaveChanges();

        // Overlapping for a moment, and put right before the commit.
        using (var transaction = context.Database.BeginTransaction())
        {
            context.Grants.Add(Grant(1, 1, 5, 15));
            context.SaveChanges();
            first.RevokedOn = new DateOnly(2026, 1, 5);
            context.SaveChanges();
            transaction.Commit();
        }

        // Left overlapping: the insert passes and the commit does not.
        using (var transaction = context.Database.BeginTransaction())
        {
            context.Grants.Add(Grant(1, 1, 8, 12));
            context.SaveChanges();
            var refusal = Assert.ThrowsExactly<PostgresException>(transaction.Commit);
            Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, refusal.SqlState);
        }
    }

    // ── Catalog equivalence: a migration leaves what EnsureCreated would have built ──

    private static void AssertMigratesTo<TFrom, TTo>(Action<LiveDatabase, LiveDatabase>? also = null)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var migrated = new LiveDatabase();
        using var created = new LiveDatabase();
        using (var context = Contexts.Of<TTo>(created.ConnectionString)) context.Database.EnsureCreated();

        migrated.Create<TFrom>();
        var before = migrated.Exclusions();
        migrated.Migrate<TFrom, TTo>();

        CollectionAssert.AreEqual(created.Exclusions(), migrated.Exclusions(), "Before the migration: " + string.Join("\n", before));
        also?.Invoke(migrated, created);
    }

    [TestMethod]
    public void Adding_a_constraint_to_a_table_that_exists()
        => AssertMigratesTo<Models.Bare, Models.Scheduling>((migrated, _) => CollectionAssert.AreEqual(new[] { Scheduling }, migrated.Exclusions()));

    [TestMethod]
    public void Dropping_a_constraint()
        => AssertMigratesTo<Models.Scheduling, Models.Bare>((migrated, _) => Assert.AreEqual(0, migrated.Exclusions().Count));

    /// <summary>In place: the constraint that is there afterwards is the one that was there before, and its index took the name too.</summary>
    [TestMethod]
    public void Renaming_a_constraint_keeps_the_constraint()
    {
        using var database = new LiveDatabase();
        database.Create<Models.Scheduling>();
        var oid = database.ConstraintOid(Models.Name);

        database.Migrate<Models.Scheduling, Models.Renamed>();

        Assert.AreEqual(oid, database.ConstraintOid("ex_renamed"));
        CollectionAssert.AreEqual(new[] { Scheduling.Replace(Models.Name, "ex_renamed") }, database.Exclusions());
    }

    /// <summary>
    /// Both ways, and by the catalog's text: two catalogs that agree say nothing when neither
    /// holds a deferral, which is what a create that never wrote one would leave (#107).
    /// </summary>
    [TestMethod]
    public void Changing_the_deferral()
    {
        const string deferred = " DEFERRABLE INITIALLY DEFERRED";
        StringAssert.EndsWith(Scheduling, deferred);

        AssertMigratesTo<Models.Scheduling, Models.Immediate>(
            (migrated, _) => CollectionAssert.AreEqual(new[] { Scheduling[..^deferred.Length] }, migrated.Exclusions()));
        AssertMigratesTo<Models.Immediate, Models.Scheduling>(
            (migrated, _) => CollectionAssert.AreEqual(new[] { Scheduling }, migrated.Exclusions()));
    }

    [TestMethod]
    public void Changing_the_condition() => AssertMigratesTo<Models.Scheduling, Models.SchedulingWithAnotherCondition>(
        (migrated, _) => StringAssert.Contains(migrated.Exclusions().Single(), "\"Note\" IS NOT NULL"));

    [TestMethod]
    public void Changing_an_operator() => AssertMigratesTo<Models.Scheduling, Models.SchedulingAdjacent>(
        (migrated, _) => StringAssert.Contains(migrated.Exclusions().Single(), "WITH -|-"));

    [TestMethod]
    public void Changing_the_access_method() => AssertMigratesTo<Models.RangeOnly, Models.RangeOnlySpGist>(
        (migrated, _) => StringAssert.Contains(migrated.Exclusions().Single(), "USING spgist"));

    [TestMethod]
    public void Adding_an_SP_GiST_constraint_from_the_factory() => AssertMigratesTo<Models.Bare, Models.SpGistByTheFactory>(
        (migrated, _) => StringAssert.Contains(migrated.Exclusions().Single(), "USING spgist"));

    /// <summary>
    /// The way back from a schema of its own with the default schema named (#105): Npgsql writes
    /// the move, and the table and its constraint end where <c>EnsureCreated()</c> puts them.
    /// Taking the name off again afterwards is no move: the table is where it is to be.
    /// </summary>
    [TestMethod]
    public void Moving_the_table_back_with_the_default_schema_named()
    {
        using var database = new LiveDatabase();
        database.Create<Models.SchedulingMoved>();
        StringAssert.StartsWith(database.Exclusions().Single(), "grants.role_grants | ");

        database.Migrate<Models.SchedulingMoved, Models.SchedulingInPublic>();
        database.Migrate<Models.SchedulingInPublic, Models.Scheduling>();

        CollectionAssert.AreEqual(new[] { Scheduling }, database.Exclusions());
    }

    /// <summary>The constraint moves with its table; the catalog has it in the new schema, under its name.</summary>
    [TestMethod]
    public void Moving_the_table_to_another_schema()
    {
        AssertMigratesTo<Models.Scheduling, Models.SchedulingMoved>(
            (migrated, _) => StringAssert.StartsWith(migrated.Exclusions().Single(), "grants.role_grants | ex_role_grant_active_period"));

        // And back, which is the Down of the first (#544).
        AssertMigratesTo<Models.SchedulingMoved, Models.Scheduling>((migrated, _) => CollectionAssert.AreEqual(new[] { Scheduling }, migrated.Exclusions()));
    }

    [TestMethod]
    public void Moving_the_table_of_a_default_named_constraint()
    {
        AssertMigratesTo<Models.Unnamed, Models.UnnamedMoved>();
        AssertMigratesTo<Models.UnnamedMoved, Models.Unnamed>();
    }

    /// <summary>
    /// The statement SchemaKit writes for the move back stands in the migration for good. A
    /// generator that writes the move itself has made it when the statement runs: it does nothing
    /// then, and does not fail (#544).
    /// </summary>
    [TestMethod]
    public void The_move_back_does_nothing_where_the_table_was_moved_already()
    {
        using var database = new LiveDatabase();
        database.Create<Models.SchedulingMoved>();
        database.Execute("ALTER TABLE grants.role_grants SET SCHEMA public");

        database.Migrate<Models.SchedulingMoved, Models.Scheduling>();

        CollectionAssert.AreEqual(new[] { Scheduling }, database.Exclusions());
    }

    /// <summary>
    /// What <c>IF EXISTS</c> costs, a record: a table somebody moved by hand to a third schema is in
    /// neither place, the statement does nothing and the migration applies. The verifier says that
    /// the constraint is missing, and the next statement that names the table fails.
    /// </summary>
    [TestMethod]
    public void The_move_back_passes_over_a_table_that_is_in_a_third_schema_and_the_verifier_says_so()
    {
        using var database = new LiveDatabase();
        database.Create<Models.SchedulingMoved>();
        database.Execute("CREATE SCHEMA archive; ALTER TABLE grants.role_grants SET SCHEMA archive");

        // The harness asks the verifier after each migration, and that is all that is wrong.
        var unclean = Assert.ThrowsExactly<AssertFailedException>(database.Migrate<Models.SchedulingMoved, Models.Scheduling>);
        StringAssert.Contains(unclean.Message, "the verifier does not call the database clean");

        StringAssert.StartsWith(database.Exclusions().Single(), "archive.role_grants | ");
        using var context = Contexts.Of<Models.Scheduling>(database.ConnectionString);
        var missing = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().NotPresent.Single();
        Assert.IsInstanceOfType<CatalogFinding.Missing>(missing.Finding);

        var next = Assert.ThrowsExactly<PostgresException>(database.Migrate<Models.Scheduling, Models.SchedulingWithAnotherCondition>);
        Assert.AreEqual("42P01", next.SqlState);
    }

    /// <summary>The scalar stands after the range, and the constraint is created: the extension was installed for it.</summary>
    [TestMethod]
    public void A_scalar_after_the_range_gets_the_extension()
    {
        using var database = new LiveDatabase();

        database.Create<Models.ScalarSecond>();

        CollectionAssert.AreEqual(new[] { "btree_gist" }, Extensions(database));
    }

    /// <summary>The constraint follows EF Core's renames of its table and its columns by itself; a statement of SchemaKit's would have nothing left to do, or fail.</summary>
    [TestMethod]
    public void Renaming_the_table_and_columns_under_a_constraint() => AssertMigratesTo<Models.Scheduling, Models.SchedulingRenamedAround>();

    [TestMethod]
    public void Renaming_a_column_only_the_condition_reads() => AssertMigratesTo<Models.Scheduling, Models.SchedulingRevokedRenamed>();

    [TestMethod]
    public void Renaming_a_column_a_default_name_is_built_from() => AssertMigratesTo<Models.Unnamed, Models.UnnamedRenamedAround>();

    [TestMethod]
    public void Altering_the_type_of_an_element_column() => AssertMigratesTo<Models.Scheduling, Models.SchedulingWithLongGrantee>();

    /// <summary>
    /// The migration holds no drop of the constraint and adds one under the same name. That it
    /// applies is the measurement: the server took the old one away with the column.
    /// </summary>
    [TestMethod]
    public void Dropping_a_column_that_is_an_element() => AssertMigratesTo<Models.Scheduling, Models.WithoutRole>();

    /// <summary>
    /// Npgsql drops the column and adds it again, and PostgreSQL drops the constraint with it. The
    /// constraint is there afterwards, as <c>EnsureCreated()</c> builds it: before #80 this
    /// migration applied and left none, and no later diff saw it missing.
    /// </summary>
    [TestMethod]
    public void Making_an_element_column_a_computed_one() => AssertMigratesTo<Models.Scheduling, Models.SchedulingWithAComputedGrantee>(
        (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

    /// <summary>The same with the table renamed in the same migration (#172): the constraint is there afterwards, on the table under its new name.</summary>
    [TestMethod]
    public void Making_an_element_column_a_computed_one_and_renaming_its_table() => AssertMigratesTo<Models.Scheduling, Models.SchedulingRenamedWithAComputedGrantee>(
        (migrated, _) => StringAssert.StartsWith(migrated.Exclusions().Single(), "public.grants_renamed | "));

    [TestMethod]
    public void Making_a_computed_element_column_a_plain_one() => AssertMigratesTo<Models.SchedulingWithAComputedGrantee, Models.Scheduling>(
        (migrated, _) => CollectionAssert.AreEqual(new[] { Scheduling }, migrated.Exclusions()));

    [TestMethod]
    public void Making_the_conditions_column_a_computed_one() => AssertMigratesTo<Models.Scheduling, Models.SchedulingWithAComputedRevocation>(
        (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

    /// <summary>On a type of a TPC hierarchy without derived types the constraint is in that type's table, over the columns it inherits.</summary>
    [TestMethod]
    public void A_constraint_on_a_leaf_of_TPC_is_in_its_own_table() => AssertMigratesTo<Models.ReservationsInThreeTables, Models.StaysInTheirOwnTableMayNotOverlap>(
        (migrated, _) => StringAssert.StartsWith(migrated.Exclusions().Single(), "public.stays | ex_stay"));

    /// <summary>The column's drop fails while the constraint is there (2BP01), so the migration applies only with the constraint dropped first.</summary>
    [TestMethod]
    public void Dropping_a_column_only_the_condition_reads() => AssertMigratesTo<Models.Scheduling, Models.WithoutRevocation>();

    /// <summary>
    /// An element's column and the condition's in one migration: the constraint is dropped
    /// first, so neither drop meets it, and it is added afterwards (#169).
    /// </summary>
    [TestMethod]
    public void Dropping_an_element_column_and_one_only_the_condition_reads() => AssertMigratesTo<Models.Scheduling, Models.WithoutRoleAndRevocation>();

    /// <summary>What the server does when a column is dropped by hand, with the constraint in place: gone with it, or the drop refused.</summary>
    private static string DroppingByHand<TModel>(string column) where TModel : ITestModel
    {
        using var database = new LiveDatabase();
        database.Create<TModel>();

        try
        {
            database.Execute($"ALTER TABLE role_grants DROP COLUMN \"{column}\";");
        }
        catch (PostgresException refused)
        {
            return $"refused {refused.SqlState}, {database.Exclusions().Count} left";
        }

        return $"dropped, {database.Exclusions().Count} left";
    }

    /// <summary>
    /// The measurement behind <c>PgExclusionDescriptor.GoesWith</c> (#102), one row for each way a
    /// constraint reads a column. A column that is an element by itself goes, and the constraint
    /// with it, whatever else reads it. A column read only through an element's expression, or
    /// only by the condition, is held: the drop is refused while the constraint is there.
    /// </summary>
    [TestMethod]
    public void The_server_drops_the_constraint_with_an_elements_column_and_holds_every_other_column_it_reads()
    {
        const string Gone = "dropped, 0 left";
        const string Held = "refused 2BP01, 1 left";

        Assert.AreEqual(Gone, DroppingByHand<Models.WithAnExpressionOverTheNote>("GranteeId"), "an element by itself");
        Assert.AreEqual(Held, DroppingByHand<Models.WithAnExpressionOverTheNote>("Note"), "in an element's expression only");
        Assert.AreEqual(Held, DroppingByHand<Models.Scheduling>("RevokedOn"), "in the condition only");
        Assert.AreEqual(Gone, DroppingByHand<Models.WithTheNoteBothWays>("Note"), "an element, and in another element's expression");
        Assert.AreEqual(Gone, DroppingByHand<Models.WithTheGranteeInTheConditionToo>("GranteeId"), "an element, and in the condition");
        Assert.AreEqual(Gone, DroppingByHand<Models.WithTheGranteeBesideSqlThatNamesNoColumn>("GranteeId"), "an element, beside SQL that names no column");
        Assert.AreEqual(Held, DroppingByHand<Models.WithTheGranteeBesideSqlThatNamesNoColumn>("Note"), "read by SQL that names no column");
    }

    /// <summary>So the migration applies only with the constraint dropped first (#102): answered as lost, the column's drop failed.</summary>
    [TestMethod]
    public void Dropping_a_column_an_elements_expression_reads() => AssertMigratesTo<Models.WithAnExpressionOverTheNote, Models.WithoutTheNote>(
        (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

    [TestMethod]
    public void Making_a_column_of_an_elements_expression_a_computed_one() => AssertMigratesTo<Models.WithAnExpressionOverTheNote, Models.WithAnExpressionOverAComputedNote>(
        (migrated, _) => StringAssert.Contains(migrated.Exclusions().Single(), "lower("));

    [TestMethod]
    public void Dropping_a_column_that_is_an_element_and_in_an_expression() => AssertMigratesTo<Models.WithTheNoteBothWays, Models.WithoutTheNoteAtAll>(
        (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

    [TestMethod]
    public void Dropping_an_element_column_the_condition_reads_too() => AssertMigratesTo<Models.WithTheGranteeInTheConditionToo, Models.WithoutTheGrantee>(
        (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

    [TestMethod]
    public void Dropping_an_element_column_beside_SQL_that_names_no_column() => AssertMigratesTo<Models.WithTheGranteeBesideSqlThatNamesNoColumn, Models.WithoutTheGrantee>(
        (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

    /// <summary>
    /// A renamed column beside SQL written by hand (#209): rebuilt around the rename, the SQL
    /// that still names the old column fails the migration (42703) and the constraint stays as
    /// it was, and a rename the SQL does not read leaves the constraint the model declares.
    /// </summary>
    [TestMethod]
    public void Renaming_a_column_beside_SQL_that_names_no_column()
    {
        AssertMigratesTo<Models.WithTheGranteeBesideSqlThatNamesNoColumn, Models.WithTheRoleRenamedBesideSqlThatNamesNoColumn>(
            (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

        using var database = new LiveDatabase();
        database.Create<Models.WithTheGranteeBesideSqlThatNamesNoColumn>();
        var before = database.Exclusions();

        var refusal = Assert.ThrowsExactly<PostgresException>(
            database.Migrate<Models.WithTheGranteeBesideSqlThatNamesNoColumn, Models.WithTheNoteRenamedBesideSqlThatNamesNoColumn>);

        Assert.AreEqual(PostgresErrorCodes.UndefinedColumn, refusal.SqlState);
        CollectionAssert.AreEqual(before, database.Exclusions());
    }

    /// <summary>The column that SQL reads, which only the server knows: the constraint is out of its way before the drop.</summary>
    [TestMethod]
    public void Dropping_a_column_that_SQL_which_names_no_column_reads() => AssertMigratesTo<Models.WithTheGranteeBesideSqlThatNamesNoColumn, Models.WithoutTheNote>(
        (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

    [TestMethod]
    public void Renaming_a_column_an_elements_expression_reads() => AssertMigratesTo<Models.WithAnExpressionOverTheNote, Models.WithAnExpressionOverARenamedNote>(
        (migrated, _) => StringAssert.Contains(migrated.Exclusions().Single(), "memo"));

    [TestMethod]
    public void Altering_the_type_of_a_column_an_elements_expression_reads() => AssertMigratesTo<Models.WithAnExpressionOverTheNote, Models.WithAnExpressionOverAShortNote>(
        (migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));

    private static string Altered<TObject, TFrom, TTo>(string? rows = null)
        where TObject : IMembershipObject
        where TFrom : IMembershipColumns
        where TTo : IMembershipColumns
        => LiveDatabase.UnderEfCoresStatementsAlone<AlteredColumnModels.On<TObject, TFrom>, AlteredColumnModels.On<TObject, TTo>>(rows);

    /// <summary>
    /// The measurement behind the rows of <c>PgImpact</c> for an altered column (#515), as
    /// <c>PgIndexLiveTests</c> has it for an index: EF Core's statements alone, with the
    /// constraint in place. The definition is parsed again under the altered column, so what an
    /// expression or the condition says of the old type stays in it.
    /// </summary>
    [TestMethod]
    public void The_server_builds_a_constraint_again_from_the_definition_it_had_when_a_column_is_altered()
    {
        const string Left = "left as it was";
        const string Again = "built again as declared";

        // The condition's column.
        StringAssert.Contains(Altered<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCase>(), """WHERE ((("Status")::text = 'Active'::text))""", "the type");
        StringAssert.Contains(Altered<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.StatusWithoutCase, AlteredColumnModels.Plain>(), """WHERE (("Status" = ('Active'::citext)::text))""", "the type, back");
        Assert.AreEqual("refused 42P17", Altered<AlteredColumnModels.HandleOverAPeriodStartingBeforeTheEnd, AlteredColumnModels.Plain, AlteredColumnModels.InTimeZones>(), "the type of two columns");
        Assert.AreEqual("refused 42P22", Altered<AlteredColumnModels.HandleOverAPeriodOfOneRegion, AlteredColumnModels.CollatedC, AlteredColumnModels.CollatedPosix>(OneMembership), "the collation of two columns");
        Assert.AreEqual(Left, Altered<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithADefault>(), "the default");
        Assert.AreEqual(Left, Altered<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.StatusWithADefault, AlteredColumnModels.Plain>(), "the default, back");
        Assert.AreEqual(Left, Altered<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.OptionalStatus>(), "it can be null");
        Assert.AreEqual(Left, Altered<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.OptionalStatus, AlteredColumnModels.Plain>(), "it cannot be null");

        // A column of an element's expression.
        StringAssert.Contains(Altered<AlteredColumnModels.StatusReplacedOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCase>(), """replace(("Status")::text, 'Active'::text, 'On'::text)""", "the type");
        Assert.AreEqual("refused 42P22", Altered<AlteredColumnModels.StatusAndRegionOverAPeriod, AlteredColumnModels.CollatedC, AlteredColumnModels.CollatedPosix>(), "the collation of two columns");
        Assert.AreEqual(Left, Altered<AlteredColumnModels.LowerStatusOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithADefault>(), "the default");
        Assert.AreEqual(Left, Altered<AlteredColumnModels.LowerStatusOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.OptionalStatus>(), "it can be null");
        Assert.AreEqual(Left, Altered<AlteredColumnModels.LowerStatusOverAPeriod, AlteredColumnModels.OptionalStatus, AlteredColumnModels.Plain>(), "it cannot be null");

        // An element by itself: nothing of the column's type or collation is in the definition.
        Assert.AreEqual(Again, Altered<AlteredColumnModels.StatusOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.ShortStatus>(), "the type");
        Assert.AreEqual(Again, Altered<AlteredColumnModels.StatusOverAPeriod, AlteredColumnModels.CollatedC, AlteredColumnModels.CollatedPosix>(), "the collation");
        Assert.AreEqual(Left, Altered<AlteredColumnModels.StatusOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithADefault>(), "the default");

        // A comment touches nothing. The change does not say that it is one, so the table answers a rebuild.
        Assert.AreEqual(Left, Altered<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithAComment>(), "a comment");
    }

    private const string OneMembership =
        """INSERT INTO memberships ("Handle", "Status", "Region", "Kind", "StartsAt", "EndsAt", "Period") VALUES ('ada', 'Active', 'Active', 1, '2026-01-01', '2026-02-01', '[2026-01-01,2026-02-01)');""";

    private static void AssertMigratesBothWays<TObject, TFrom, TTo>()
        where TObject : IMembershipObject
        where TFrom : IMembershipColumns
        where TTo : IMembershipColumns
    {
        AssertMigratesTo<AlteredColumnModels.On<TObject, TFrom>, AlteredColumnModels.On<TObject, TTo>>((migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));
        AssertMigratesTo<AlteredColumnModels.On<TObject, TTo>, AlteredColumnModels.On<TObject, TFrom>>((migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));
    }

    /// <summary>
    /// The condition's column becomes <c>citext</c> (#515): the constraint refuses the second
    /// membership whose status differs in case alone, as a new database does. Left in place it
    /// went on comparing text, and the migration said nothing.
    /// </summary>
    [TestMethod]
    public void A_condition_over_a_column_that_becomes_citext_holds_without_regard_to_case()
    {
        AssertMigratesBothWays<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCase>();

        using var database = new LiveDatabase();
        database.Create<AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain>>();
        database.Migrate<AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.Plain>, AlteredColumnModels.On<AlteredColumnModels.ActiveHandleOverAPeriod, AlteredColumnModels.StatusWithoutCase>>();
        database.Execute(OneMembership);

        var refusal = Assert.ThrowsExactly<PostgresException>(() => database.Execute(OneMembership.Replace("'Active', 'Active'", "'active', 'Active'")));
        Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, refusal.SqlState);
    }

    [TestMethod]
    public void Altering_the_type_of_a_column_an_elements_expression_compares_with_a_value()
        => AssertMigratesBothWays<AlteredColumnModels.StatusReplacedOverAPeriod, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCase>();

    /// <summary>The same where the condition is SQL written by hand with the column's name in its text, which nothing here reads (#532).</summary>
    [TestMethod]
    public void Altering_the_type_of_a_column_that_SQL_which_names_no_column_reads()
    {
        StringAssert.Contains(
            Altered<AlteredColumnModels.ActiveHandleOverAPeriodInSqlThatNamesNoColumn, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCase>(),
            """WHERE ((("Status")::text = 'Active'::text))""");
        AssertMigratesBothWays<AlteredColumnModels.ActiveHandleOverAPeriodInSqlThatNamesNoColumn, AlteredColumnModels.Plain, AlteredColumnModels.StatusWithoutCase>();
    }

    /// <summary>Two columns at once, which EF Core alters one after the other: in between, the constraint would compare a column of the one kind with one of the other (#515).</summary>
    [TestMethod]
    public void Altering_two_columns_that_a_constraint_compares_or_joins()
    {
        AssertMigratesBothWays<AlteredColumnModels.HandleOverAPeriodStartingBeforeTheEnd, AlteredColumnModels.Plain, AlteredColumnModels.InTimeZones>();
        AssertMigratesBothWays<AlteredColumnModels.StatusAndRegionOverAPeriod, AlteredColumnModels.CollatedC, AlteredColumnModels.CollatedPosix>();
    }

    /// <summary>
    /// One constraint name on two tables in two schemas, and one of them dropped: the other is
    /// still there. A constraint is named within its table, so the table's schema is what tells
    /// the two apart.
    /// </summary>
    [TestMethod]
    public void Dropping_a_constraint_leaves_its_namesake_in_another_schema()
        => AssertMigratesTo<Models.TwoSchemas, Models.TwoSchemasOneConstraint>((migrated, _) =>
            CollectionAssert.AreEqual(
                new[] { """rooms.bookings | ex_no_overlap | index ex_no_overlap | EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&)""" },
                migrated.Exclusions()));

    /// <summary>
    /// No <c>DROP CONSTRAINT IF EXISTS</c> in front of the add, as 5.x had it: a constraint of that
    /// name that is there already is a collision, and it fails instead of being replaced.
    /// </summary>
    [TestMethod]
    public void A_name_that_is_taken_fails_and_replaces_nothing()
    {
        using var database = new LiveDatabase();
        database.Create<Models.Bare>();
        database.Execute($"""ALTER TABLE role_grants ADD CONSTRAINT {Models.Name} EXCLUDE USING gist ("Period" WITH &&)""");

        var refusal = Assert.ThrowsExactly<PostgresException>(database.Migrate<Models.Bare, Models.Scheduling>);

        // The name is taken twice over, as a constraint of the table and as a relation of the schema.
        // The server reports the relation: the constraint's index.
        Assert.AreEqual(PostgresErrorCodes.DuplicateTable, refusal.SqlState);
        CollectionAssert.AreEqual(
            new[] { """public.role_grants | ex_role_grant_active_period | index ex_role_grant_active_period | EXCLUDE USING gist ("Period" WITH &&)""" },
            database.Exclusions());
    }

    // ── A name a rename frees or takes in the same migration (#99) ──
    //
    // A rename in place runs after EF Core's operations. Each pair here is applied both ways: one
    // direction frees a name EF Core takes, the other takes a name EF Core gives up.

    /// <summary>EF Core creates an index under the name the constraint gives up: the rename becomes a drop before and an add after.</summary>
    [TestMethod]
    public void An_index_takes_the_name_a_renamed_constraint_gives_up()
        => AssertMigratesTo<Models.Scheduling, Models.RenamedAndItsOldNameReused>();

    /// <summary>
    /// The other way: the constraint takes the name of an index EF Core drops. EF Core's drop runs
    /// first, so the rename finds the name free, and the constraint stays the one it was.
    /// </summary>
    [TestMethod]
    public void A_renamed_constraint_takes_the_name_of_an_index_that_is_dropped()
    {
        AssertMigratesTo<Models.RenamedAndItsOldNameReused, Models.Scheduling>();

        using var database = new LiveDatabase();
        database.Create<Models.RenamedAndItsOldNameReused>();
        var oid = database.ConstraintOid("ex_renamed");
        database.Migrate<Models.RenamedAndItsOldNameReused, Models.Scheduling>();
        Assert.AreEqual(oid, database.ConstraintOid(Models.Name));
    }

    [TestMethod]
    public void An_index_takes_the_default_name_a_column_rename_gives_up()
        => AssertMigratesTo<Models.Unnamed, Models.UnnamedRenamedAroundAndItsOldNameReused>();

    [TestMethod]
    public void A_column_rename_gives_a_constraint_the_default_name_of_an_index_that_is_dropped()
        => AssertMigratesTo<Models.UnnamedRenamedAroundAndItsOldNameReused, Models.Unnamed>();

    /// <summary>The constraint takes the name of an index EF Core renames: EF Core's rename runs first.</summary>
    [TestMethod]
    public void A_renamed_constraint_takes_the_name_of_an_index_that_is_renamed()
    {
        AssertMigratesTo<Models.SchedulingBesideAnIndexNamedLikeItsNextName, Models.RenamedIntoTheNameAnIndexGaveUp>();

        using var database = new LiveDatabase();
        database.Create<Models.SchedulingBesideAnIndexNamedLikeItsNextName>();
        var oid = database.ConstraintOid(Models.Name);
        database.Migrate<Models.SchedulingBesideAnIndexNamedLikeItsNextName, Models.RenamedIntoTheNameAnIndexGaveUp>();
        Assert.AreEqual(oid, database.ConstraintOid("ex_renamed"));
    }

    /// <summary>EF Core renames an index into the name a renamed constraint gives up.</summary>
    [TestMethod]
    public void An_index_is_renamed_into_the_name_a_renamed_constraint_gives_up()
        => AssertMigratesTo<Models.RenamedIntoTheNameAnIndexGaveUp, Models.SchedulingBesideAnIndexNamedLikeItsNextName>();

    /// <summary>The names are compared as EF Core's table rename leaves them: an index on the renamed table takes the old name.</summary>
    [TestMethod]
    public void A_table_rename_does_not_hide_a_collision()
    {
        AssertMigratesTo<Models.Scheduling, Models.RenamedOnARenamedTableAndItsOldNameReused>();
        AssertMigratesTo<Models.RenamedOnARenamedTableAndItsOldNameReused, Models.Scheduling>();
    }

    /// <summary>
    /// The schemas are compared as EF Core's move leaves them: the old name is free in the schema
    /// the table leaves, so the rename stays one, and held in the one it goes to. Up only: a move
    /// back to a table without a schema does not reach the server on Npgsql (#105).
    /// </summary>
    [TestMethod]
    public void A_move_to_another_schema_neither_invents_a_collision_nor_hides_one()
    {
        AssertMigratesTo<Models.Scheduling, Models.RenamedOnAMovedTableAndItsOldNameReusedWhereItWas>();
        AssertMigratesTo<Models.Scheduling, Models.RenamedOnAMovedTableAndItsOldNameReusedWhereItGoes>();
    }

    /// <summary>Two constraints on two tables of a schema swap names, and a rename chain runs through them, both ways.</summary>
    [TestMethod]
    public void Constraints_on_two_tables_swap_names_and_pass_one_on()
    {
        AssertMigratesTo<Models.TwoTables<Models.AB>, Models.TwoTables<Models.BA>>();
        AssertMigratesTo<Models.TwoTables<Models.AB>, Models.TwoTables<Models.BC>>();
        AssertMigratesTo<Models.TwoTables<Models.BC>, Models.TwoTables<Models.AB>>();
    }

    /// <summary>The same on one table, where the review found today's order sound: it stays so.</summary>
    [TestMethod]
    public void Constraints_on_one_table_swap_names_and_pass_one_on()
    {
        AssertMigratesTo<Models.OneTable<Models.AB>, Models.OneTable<Models.BA>>();
        AssertMigratesTo<Models.OneTable<Models.AB>, Models.OneTable<Models.BC>>();
        AssertMigratesTo<Models.OneTable<Models.BC>, Models.OneTable<Models.AB>>();
    }

    // ── An operator's name ──

    /// <summary>
    /// The dialect's rule for an operator against the server (#291): which token the lexer
    /// stores under another name is asked, not remembered. Every token of one to three of the
    /// operator characters is made an operator of a scratch schema, and the name the catalog
    /// then holds is the token the dialect makes of it. On PostgreSQL 16 and 18 that is another
    /// name for <c>!=</c> alone, which is <c>&lt;&gt;</c>; 171 of the 5219 are no operator to the
    /// lexer, a comment's start or a token it splits, and are a syntax error wherever they stand.
    /// </summary>
    [TestMethod]
    public void The_dialect_names_an_operator_as_the_server_stores_it()
    {
        using var database = new LiveDatabase();
        using var connection = database.Open();
        connection.Execute(
            """
            CREATE SCHEMA lexer;
            CREATE TABLE lexer.read (token text NOT NULL, stored text NOT NULL);
            DO $do$
            DECLARE
                characters text[] := ARRAY['+', '-', '*', '/', '<', '>', '=', '~', '!', '@', '#', '%', '^', '&', '|', '`', '?'];
                tokens text[] := '{}';
                a text; b text; c text; token text; stored text;
            BEGIN
                FOREACH a IN ARRAY characters LOOP
                    tokens := tokens || a;
                    FOREACH b IN ARRAY characters LOOP
                        tokens := tokens || (a || b);
                        FOREACH c IN ARRAY characters LOOP tokens := tokens || (a || b || c); END LOOP;
                    END LOOP;
                END LOOP;

                FOREACH token IN ARRAY tokens LOOP
                    BEGIN
                        EXECUTE 'CREATE OPERATOR lexer.' || token || ' (LEFTARG = int4, RIGHTARG = int4, FUNCTION = int4eq)';
                    EXCEPTION WHEN syntax_error THEN CONTINUE;
                    END;

                    SELECT oprname INTO STRICT stored FROM pg_operator WHERE oprnamespace = 'lexer'::regnamespace;
                    INSERT INTO lexer.read VALUES (token, stored);
                    EXECUTE 'DROP OPERATOR lexer.' || stored || ' (int4, int4)';
                END LOOP;
            END $do$;
            """);
        var read = connection.Column("SELECT token || ' ' || stored FROM lexer.read ORDER BY token COLLATE \"C\"").Select(row => row.Split(' ')).ToList();

        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.GetService<ISchemaDialect>();

        Assert.IsTrue(read.Count > 5000, $"The server took {read.Count} of the tokens: the rule was asked little.");
        Assert.AreEqual(
            "",
            string.Join("\n", read.Where(row => dialect.Operator(row[0]).Token != row[1]).Select(row => $"{row[0]} is stored as {row[1]}, and the dialect makes it {dialect.Operator(row[0]).Token}")));
        Assert.AreEqual("!= <>", string.Join(", ", read.Where(row => row[0] != row[1]).Select(row => $"{row[0]} {row[1]}")));
    }
}
