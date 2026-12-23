using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// Members of a JSON document on a live server (#208): what the catalog holds, whether the
/// planner takes the index for the query EF Core writes, what the server refuses, and what it
/// does to an index when the document's column goes or is renamed.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgJsonMemberLiveTests
{
    private static void AssertMigratesTo<TFrom, TTo>(Action<LiveDatabase, LiveDatabase>? also = null)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var migrated = new LiveDatabase();
        using var created = new LiveDatabase();
        using (var context = Contexts.Of<TTo>(created.ConnectionString)) context.Database.EnsureCreated();

        migrated.Create<TFrom>();
        migrated.Migrate<TFrom, TTo>();

        CollectionAssert.AreEqual(created.Indexes(), migrated.Indexes());
        CollectionAssert.AreEqual(created.Exclusions(), migrated.Exclusions());
        also?.Invoke(migrated, created);
    }

    /// <summary>The server takes every key, and a migration leaves what <c>EnsureCreated()</c> builds.</summary>
    [TestMethod]
    public void Every_member_reaches_the_catalog_by_a_migration_as_by_EnsureCreated()
    {
        AssertMigratesTo<JsonModels.Bare, JsonModels.EveryMember>((migrated, _) => Assert.AreEqual(JsonModels.EveryMember.Declared.Length, migrated.Indexes().Count));
        AssertMigratesTo<JsonModels.Bare, JsonModels.Documents>((migrated, _) => Assert.AreEqual(5, migrated.Indexes().Count));
        AssertMigratesTo<JsonModels.Bare, JsonModels.Conditions>((migrated, _) => Assert.AreEqual(5, migrated.Indexes().Count));
        AssertMigratesTo<JsonModels.Bare, JsonModels.Unnamed>((migrated, _) => Assert.AreEqual(4, migrated.Indexes().Count));
        AssertMigratesTo<JsonModels.Bare, JsonModels.Excluding>((migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));
        AssertMigratesTo<JsonModels.EveryMember, JsonModels.Bare>((migrated, _) => Assert.AreEqual(0, migrated.Indexes().Count));
    }

    private static string Plan(LiveDatabase database, string query)
    {
        using var connection = database.Open();
        connection.Execute("SET enable_seqscan = off");
        return string.Join("\n", connection.Column("EXPLAIN " + query));
    }

    /// <summary>
    /// The point of writing a member as the query writes it: the planner takes the index for the
    /// query EF Core writes for the same lambda, and for no other expression over the member.
    /// </summary>
    [TestMethod]
    public void The_planner_takes_a_members_index_for_the_query_EF_Core_writes()
    {
        using var database = new LiveDatabase();
        database.Create<JsonModels.EveryMember>();
        using var context = Contexts.Of<JsonModels.EveryMember>(database.ConnectionString);
        var people = context.Set<Person>();

        void Uses(string index, IQueryable<Person> query)
            => StringAssert.Contains(Plan(database, query.ToQueryString()), index, query.ToQueryString());

        Uses("ix_rank", people.Where(x => x.Prefs.Rank == 5));
        Uses("ix_theme", people.Where(x => x.Prefs.Theme == "dark"));
        Uses("ix_active", people.Where(x => x.Prefs.Active));
        Uses("ix_money", people.Where(x => x.Prefs.Money == 5.5m));
        Uses("ix_key", people.Where(x => x.Prefs.Key == Guid.Empty));
        Uses("ix_modetext", people.Where(x => x.Prefs.ModeText == Mode.Loud));
        Uses("ix_mode", people.Where(x => x.Prefs.Mode == Mode.Loud));
        Uses("ix_odd", people.Where(x => x.Prefs.Odd == "a"));
        Uses("ix_city", people.Where(x => x.Prefs.Address.City == "a"));
        Uses("ix_oddzip", people.Where(x => x.Prefs.Address.OddZip == 5));
        Uses("ix_extra_rank", people.Where(x => x.Extra!.Rank == 5));
        Uses("ix_tags", people.Where(x => x.Prefs.Tags.Contains(3)));

        // The control: the member as text is another expression, and no index of these is taken for it.
        var asText = Plan(database, """SELECT p."Id" FROM people AS p WHERE (p.prefs ->> 'Rank') = '5'""");
        Assert.IsFalse(asText.Contains("ix_rank", StringComparison.Ordinal), asText);
    }

    /// <summary>A partial index on a member's condition serves the query with that condition.</summary>
    [TestMethod]
    public void The_planner_takes_a_partial_index_whose_condition_reads_a_member()
    {
        using var database = new LiveDatabase();
        database.Create<JsonModels.OneActivePerRank>();
        using var context = Contexts.Of<JsonModels.OneActivePerRank>(database.ConnectionString);

        var query = context.Set<Person>().Where(x => x.Prefs.Rank == 5 && x.Prefs.Active).ToQueryString();
        StringAssert.Contains(Plan(database, query), "ux_rank", query);

        var all = context.Set<Person>().Where(x => x.Prefs.Rank == 5).ToQueryString();
        Assert.IsFalse(Plan(database, all).Contains("ux_rank", StringComparison.Ordinal), all);
    }

    private static void Save<TModel>(LiveDatabase database, Person person) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        context.Add(person);
        context.SaveChanges();
    }

    private static Person Ranked(int rank, bool active)
        => new() { Name = "n", Period = new NpgsqlRange<DateOnly>(new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1)), Prefs = new Prefs { Rank = rank, Active = active, Letter = 'a' } };

    /// <summary>Behaviour: the rows a unique index on a member must refuse are refused, and the ones its condition leaves out are not.</summary>
    [TestMethod]
    public void A_unique_index_on_a_member_refuses_the_second_row()
    {
        using var database = new LiveDatabase();
        database.Create<JsonModels.OneActivePerRank>();

        Save<JsonModels.OneActivePerRank>(database, Ranked(1, active: true));
        Save<JsonModels.OneActivePerRank>(database, Ranked(2, active: true));
        Save<JsonModels.OneActivePerRank>(database, Ranked(1, active: false));

        var refusal = Assert.ThrowsExactly<DbUpdateException>(() => Save<JsonModels.OneActivePerRank>(database, Ranked(1, active: true)));
        Assert.AreEqual(PostgresErrorCodes.UniqueViolation, ((PostgresException)refusal.InnerException!).SqlState);
    }

    /// <summary>The same for an exclusion constraint whose element is a member.</summary>
    [TestMethod]
    public void An_exclusion_constraint_on_a_member_refuses_the_overlapping_row()
    {
        using var database = new LiveDatabase();
        database.Create<JsonModels.Excluding>();

        Save<JsonModels.Excluding>(database, Ranked(1, active: true));
        Save<JsonModels.Excluding>(database, Ranked(2, active: true));
        Save<JsonModels.Excluding>(database, Ranked(1, active: false));

        var refusal = Assert.ThrowsExactly<DbUpdateException>(() => Save<JsonModels.Excluding>(database, Ranked(1, active: true)));
        Assert.AreEqual(PostgresErrorCodes.ExclusionViolation, ((PostgresException)refusal.InnerException!).SqlState);
    }

    /// <summary>
    /// The types whose cast from text the server refuses in an index, as the test writes them
    /// down: the package's list has to be this one (<c>PgJsonMemberTests</c>), so a type taken out
    /// of it, or put into it, fails without a server (#229).
    /// </summary>
    internal static readonly string[] RefusedByTheServer =
    [
        "date", "time", "time without time zone", "time with time zone", "timetz",
        "timestamp", "timestamp without time zone", "timestamp with time zone", "timestamptz",
        "interval", "money", "xml",
        "int4range", "int8range", "numrange", "daterange", "tsrange", "tstzrange",
        "int4multirange", "int8multirange", "nummultirange", "datemultirange", "tsmultirange", "tstzmultirange",
    ];

    /// <summary>
    /// The list of casts an index refuses is the server's (#208, #588): every type the package
    /// knows, under each of its names, in a database with the extensions PostgreSQL brings. One on
    /// the test's own list fails as a key and in a condition (42P17), and every other is taken in a
    /// condition; as a key it may have no operator class, which is another rule. The package's list
    /// is held to the test's in <c>PgJsonMemberTests</c>.
    /// </summary>
    [TestMethod]
    public void The_casts_an_index_refuses_are_the_servers()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE t (id int, d jsonb NOT NULL)");
        foreach (var extension in (string[])["citext", "hstore", "ltree", "cube", "seg"]) database.Execute($"CREATE EXTENSION {extension}");

        string[] asked = [.. PgKeyTypes.Known, .. PgKeyTypes.Aliases.Keys, "numeric(10,2)", "character(1)", "character varying(20)"];
        CollectionAssert.IsSubsetOf(RefusedByTheServer, asked);
        string[] keys = ["integer", "bigint", "smallint", "numeric", "numeric(10,2)", "double precision", "real", "boolean", "uuid", "character(1)", "character varying(20)", "text"];
        var n = 0;

        string? Refusal(string sql)
        {
            try
            {
                database.Execute(sql);
                return null;
            }
            catch (PostgresException refused)
            {
                return refused.SqlState;
            }
        }

        foreach (var type in RefusedByTheServer)
        {
            Assert.IsTrue(PgJsonMembers.IsRefused(type), type);
            Assert.AreEqual("42P17", Refusal($"CREATE INDEX k{++n} ON t ((CAST(d ->> 'a' AS {type})))"), $"{type} as a key");
            Assert.AreEqual("42P17", Refusal($"CREATE INDEX k{++n} ON t (id) WHERE (CAST(d ->> 'a' AS {type})) IS NULL"), $"{type} in a condition");
        }

        foreach (var type in asked.Except(RefusedByTheServer))
        {
            Assert.IsFalse(PgJsonMembers.IsRefused(type), type);
            if (keys.Contains(type)) Assert.IsNull(Refusal($"CREATE INDEX k{++n} ON t ((CAST(d ->> 'a' AS {type})))"), $"{type} as a key");
            Assert.IsNull(Refusal($"CREATE INDEX k{++n} ON t (id) WHERE (CAST(d ->> 'a' AS {type})) IS NULL"), $"{type} in a condition");
        }

        // A precision changes nothing about the rule.
        Assert.IsTrue(PgJsonMembers.IsRefused("timestamp(3) with time zone"));
        Assert.AreEqual("42P17", Refusal("CREATE INDEX kp ON t ((CAST(d ->> 'a' AS timestamp(3) with time zone)))"));
        Assert.AreEqual("0A000", Refusal("CREATE INDEX ki ON t (id) INCLUDE ((d ->> 'a'))"), "an expression among the included columns");
    }

    // The labels are the names here. Npgsql writes the name into a document and casts it to the
    // enum in a query, so with labels of another spelling the cast is an error (below).
    public enum Mood
    {
        [PgName("Sad")] Sad,
        [PgName("Happy")] Happy,
    }

    public enum Pitch
    {
        [PgName("Flat")] Flat,
        [PgName("Sharp")] Sharp,
    }

    /// <summary>An enum under the labels Npgsql gives it unasked: <c>low_tide</c> for <c>LowTide</c>.</summary>
    public enum Tide
    {
        LowTide,
        HighTide,
    }

    public sealed class Take
    {
        public int Id { get; set; }
        public TakeNotes Notes { get; set; } = new();
    }

    public sealed class TakeNotes
    {
        public Mood Mood { get; set; }
        public Pitch Pitch { get; set; }
        public Tide Tide { get; set; }
    }

    private static ModelOf Takes(LiveDatabase database, Action<ModelBuilder>? declare) => Leaving.Context(
        options => options.UseNpgsql(database.ConnectionString, o =>
        {
            o.UseSchemaKit();
            o.MapEnum<Mood>("mood");
            o.MapEnum<Pitch>("Pitch", "ext");
            o.MapEnum<Tide>("tide");
        }),
        m =>
        {
            m.Entity<Take>().ToTable("takes").ComplexProperty(x => x.Notes, notes => notes.ToJson());
            declare?.Invoke(m);
        });

    private static string? Refusal(LiveDatabase database, string sql, Func<PostgresException, string?> said)
    {
        try
        {
            database.Execute(sql);
            return null;
        }
        catch (PostgresException refused)
        {
            return said(refused);
        }
    }

    /// <summary>
    /// The way out of <c>SK4002</c> for an enum, <c>HasConversion&lt;string&gt;()</c>, over the
    /// documents that are there: Npgsql wrote the enum's name into them, which is the text the
    /// member is read as from then on, and the planner takes the index for the query. The record
    /// beside it is Npgsql's own (11.0.0, without SchemaKit too): where the labels are not the
    /// names, a query that reads the member as the enum fails, and so does a delete under a guard
    /// that reads it (22P02). When it fails here, Npgsql writes the label, and the message is wrong.
    /// </summary>
    [TestMethod]
    public void An_enum_stored_as_its_name_is_what_the_documents_hold_already()
    {
        using var database = new LiveDatabase();
        using (var mapped = Takes(database, m =>
               {
                   m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
                   m.Entity<Take>().DeclarePostgres(pg => [pg.DeleteGuard("rc_high", when: x => x.Notes.Tide == Tide.HighTide)]);
               }))
        {
            mapped.Database.EnsureCreated();
            mapped.AddRange(new Take { Id = 1, Notes = new() { Tide = Tide.HighTide } }, new Take { Id = 2 });
            mapped.SaveChanges();
            Assert.AreEqual("22P02", Assert.ThrowsExactly<PostgresException>(() => mapped.Set<Take>().Count(x => x.Notes.Tide == Tide.HighTide)).SqlState);
            Assert.AreEqual("22P02", Refusal(database, "DELETE FROM takes", refused => refused.SqlState));
        }

        using var asItsName = Takes(database, m =>
        {
            m.Entity<Take>().ComplexProperty(x => x.Notes, notes => notes.Property(x => x.Tide).HasConversion<string>());
            m.Entity<Take>().DeclarePostgres(pg => [pg.BTree(x => x.Notes.Tide, name: "ix_tide")]);
        });
        database.Execute(asItsName.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(asItsName)).Sql().Single());

        var query = asItsName.Set<Take>().Where(x => x.Notes.Tide == Tide.HighTide);
        Assert.AreEqual(1, query.Single().Id);
        StringAssert.Contains(Plan(database, query.ToQueryString()), "ix_tide");
    }

    /// <summary>
    /// The cast to an enum is one the server takes in no index and no exclusion constraint, as a key
    /// or in a condition, and a trigger takes it (#588): of an enum in the default schema and of one
    /// in a schema, whose name needs quotes. Asked with the statements the package writes for such a
    /// model, which the diff refuses: the snapshot's side of a migration has them.
    /// </summary>
    [TestMethod]
    public void An_enum_of_a_document_is_refused_in_an_index_and_a_constraint_and_read_by_a_guard()
    {
        using var database = new LiveDatabase();
        ModelOf Model(Action<ModelBuilder>? declare) => Takes(database, declare);

        // The guards and the row they keep: the premise that the enums are the ones the document holds.
        using (var guarded = Model(m =>
               {
                   m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
                   m.Entity<Take>().DeclarePostgres(pg =>
                   [
                       pg.DeleteGuard("rc_happy", when: x => x.Notes.Mood == Mood.Happy),
                       pg.DeleteGuard("rc_sharp", when: x => x.Notes.Pitch == Pitch.Sharp),
                   ]);
               }))
        {
            guarded.Database.EnsureCreated();
            guarded.AddRange(
                new Take { Id = 1, Notes = new() { Mood = Mood.Happy } }, new Take { Id = 2, Notes = new() { Pitch = Pitch.Sharp } }, new Take { Id = 3 });
            guarded.SaveChanges();
            string? Deleting(int id) => Refusal(database, $"DELETE FROM takes WHERE \"Id\" = {id}", refused => refused.ConstraintName ?? refused.Message);

            Assert.AreEqual("rc_happy", Deleting(1));
            Assert.AreEqual("rc_sharp", Deleting(2));
            Assert.IsNull(Deleting(3));
        }

        database.Execute("CREATE EXTENSION btree_gist");
        Func<PgSchema<Take>, IPgDeclaration<Take>>[] refused =
        [
            pg => pg.BTree(x => x.Notes.Mood, name: "ix"),
            pg => pg.BTree(x => x.Id, where: x => x.Notes.Mood == Mood.Happy, name: "ix"),
            pg => pg.Exclusion(pg.Equal(x => x.Notes.Mood).WithUncheckedOperator(x => x.Id, "<>"), name: "ex"),
            pg => pg.Exclusion(pg.Equal(x => x.Id).WithUncheckedOperator(x => x.Id, "<>"), where: x => x.Notes.Mood == Mood.Happy, name: "ex"),
            pg => pg.BTree(x => x.Notes.Pitch, name: "ix"),
            pg => pg.BTree(x => x.Id, where: x => x.Notes.Pitch == Pitch.Sharp, name: "ix"),
            pg => pg.Exclusion(pg.Equal(x => x.Notes.Pitch).WithUncheckedOperator(x => x.Id, "<>"), name: "ex"),
            pg => pg.Exclusion(pg.Equal(x => x.Id).WithUncheckedOperator(x => x.Id, "<>"), where: x => x.Notes.Pitch == Pitch.Sharp, name: "ex"),
        ];

        foreach (var declare in refused)
        {
            using var own = Model(m => m.Entity<Take>().DeclarePostgres(pg => [declare(pg)]));
            Assert.AreEqual("SK4002", Assert.ThrowsExactly<SchemaValidationException>(
                () => own.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(own))).Diagnostics.Single().Id);

            // Down to a snapshot that holds it writes what preview.7 wrote on the way up.
            using var without = Model(declare: null);
            var down = Leaving.Ask(without, Snapshots.Written(own).Model).Single(answer => answer.Way == "Down");
            Assert.IsNull(down.Refusal);
            var create = down.Shape.Single(sql => sql.Contains(" ix ", StringComparison.Ordinal) || sql.Contains(" ex ", StringComparison.Ordinal));
            Assert.AreEqual("42P17", Assert.ThrowsExactly<PostgresException>(() => database.Execute(create), create).SqlState, create);
        }
    }

    /// <summary>
    /// A record of what <c>SK4002</c> costs: with a cast from text to the enum that its owner made
    /// immutable, the server takes the index and the planner uses it for the query, and the package
    /// refuses the model all the same, since no model says that there is such a cast. The way out
    /// is the message's, the enum stored as its name.
    /// </summary>
    [TestMethod]
    public void With_an_immutable_cast_of_ones_own_the_server_takes_an_enum_the_package_refuses()
    {
        using var database = new LiveDatabase();
        using var context = Takes(database, declare: null);
        context.Database.EnsureCreated();
        const string create = "CREATE INDEX ix_mood ON takes ((CAST(\"Notes\" ->> 'Mood' AS mood)))";
        Assert.AreEqual("42P17", Refusal(database, create, refused => refused.SqlState), "without the cast");

        // PostgreSQL 17 and later build an index with a search path of their own, so the type has its schema.
        database.Execute("CREATE FUNCTION mood_of(text) RETURNS mood LANGUAGE sql IMMUTABLE AS $$ SELECT CASE $1 WHEN 'Sad' THEN 'Sad'::public.mood WHEN 'Happy' THEN 'Happy'::public.mood END $$");
        database.Execute("CREATE CAST (text AS mood) WITH FUNCTION mood_of(text)");
        Assert.IsNull(Refusal(database, create, refused => refused.SqlState), "with it");
        StringAssert.Contains(Plan(database, context.Set<Take>().Where(x => x.Notes.Mood == Mood.Happy).ToQueryString()), "ix_mood");

        using var own = Takes(database, m => m.Entity<Take>().DeclarePostgres(pg => [pg.BTree(x => x.Notes.Mood, name: "ix_mood")]));
        Assert.AreEqual("SK4002", Assert.ThrowsExactly<SchemaValidationException>(
            () => own.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(own))).Diagnostics.Single().Id);
    }

    private static string DroppingTheDocument<TModel>() where TModel : ITestModel
    {
        using var database = new LiveDatabase();
        database.Create<TModel>();

        try
        {
            database.Execute("ALTER TABLE people DROP COLUMN prefs");
        }
        catch (PostgresException refused)
        {
            return $"refused {refused.SqlState}";
        }

        return $"dropped, {database.Indexes().Count} indexes and {database.Exclusions().Count} constraints left";
    }

    /// <summary>
    /// The rows of the impact table a member is read by: its document's column, as an expression.
    /// PostgreSQL drops an index with the column and holds the column under an exclusion
    /// constraint, as for any other expression.
    /// </summary>
    [TestMethod]
    public void The_server_treats_a_members_document_as_an_expressions_column()
    {
        Assert.AreEqual("dropped, 0 indexes and 0 constraints left", DroppingTheDocument<JsonModels.OneActivePerRank>());
        Assert.AreEqual("refused 2BP01", DroppingTheDocument<JsonModels.Excluding>());
    }

    /// <summary>The migrations that follow from it: the constraint rebuilt around the drop, the index gone with the column.</summary>
    [TestMethod]
    public void Dropping_the_documents_column_by_a_migration()
    {
        AssertMigratesTo<JsonModels.Excluding, JsonModels.ExcludingWithoutTheDocument>((migrated, _) => Assert.AreEqual(1, migrated.Exclusions().Count));
        AssertMigratesTo<JsonModels.OneActivePerRank, JsonModels.WithoutTheDocument>((migrated, _) => Assert.AreEqual(0, migrated.Indexes().Count));
    }

    /// <summary>
    /// The document's column renamed: the indexes follow, in place, and a default name, which is
    /// built from the column's name, is renamed with it.
    /// </summary>
    [TestMethod]
    public void Renaming_the_documents_column()
    {
        AssertMigratesTo<JsonModels.EveryMember, JsonModels.EveryMemberInARenamedColumn>((migrated, _) =>
            Assert.AreEqual(JsonModels.EveryMember.Declared.Length, migrated.Indexes().Count));

        using var database = new LiveDatabase();
        database.Create<JsonModels.UnnamedOnRank>();
        var oid = database.IndexOid("IX_people_prefsRank");

        database.Migrate<JsonModels.UnnamedOnRank, JsonModels.UnnamedOnRankInARenamedColumn>();

        Assert.AreEqual(oid, database.IndexOid("IX_people_preferencesRank"));
    }
}
