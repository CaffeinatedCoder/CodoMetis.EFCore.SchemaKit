using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The server's word for what a statement quotes and not every way carries (#514, #541): each model
/// is applied by the migrator's commands, by the plain script and by the idempotent script, all
/// three EF Core's own, and what the catalog holds afterwards is compared with what the server
/// makes of the condition as it was written.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class LineBreakLiveTests
{
    private static string Script<TModel>(MigrationsSqlGenerationOptions options) where TModel : ITestModel
    {
        using var context = LineBreakSteps<TModel>.Of();
        return context.GetService<IMigrator>().GenerateScript(options: options);
    }

    private static NpgsqlConnection Open(LiveDatabase database, string session)
    {
        NpgsqlConnection connection = new(database.ConnectionString + session);
        connection.Open();
        return connection;
    }

    private static void Run(LiveDatabase database, string script, string session)
    {
        using var connection = Open(database, session);
        foreach (var statement in Regex.Split(script, @"\r?\n\s*\r?\n").Select(s => s.Trim()).Where(s => s.Length > 0))
            connection.Execute(statement);
    }

    // What a connection string has for a session that reads a backslash in a plain literal as an escape (#737).
    private const string WithEscapes = ";Options=-c standard_conforming_strings=off";

    private static LiveDatabase ByCommands<TModel>(string session = "") where TModel : ITestModel
    {
        LiveDatabase database = new();
        using var context = LineBreakSteps<TModel>.Of(database.ConnectionString + session);
        context.Database.Migrate();
        return database;
    }

    private static LiveDatabase ByScript<TModel>(MigrationsSqlGenerationOptions options, string session = "") where TModel : ITestModel
    {
        LiveDatabase database = new();
        var script = Script<TModel>(options);
        Run(database, script, session);
        if (options.HasFlag(MigrationsSqlGenerationOptions.Idempotent)) Run(database, script, session);
        return database;
    }

    /// <summary>Every index by its name, with its definition as the server writes it.</summary>
    private static Dictionary<string, string> Indexes(LiveDatabase database)
    {
        using var connection = database.Open();
        using var command = new NpgsqlCommand(
            """
            SELECT c.relname::text, pg_get_indexdef(i.indexrelid)
            FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE NOT i.indisprimary AND n.nspname = 'public'
            """,
            connection);
        using var reader = command.ExecuteReader();
        Dictionary<string, string> indexes = [];
        while (reader.Read()) indexes.Add(reader.GetString(0), reader.GetString(1));
        return indexes;
    }

    private static List<string> Triggers(LiveDatabase database)
    {
        using var connection = database.Open();
        return connection.Column("SELECT pg_get_triggerdef(oid) FROM pg_trigger WHERE NOT tgisinternal ORDER BY tgname");
    }

    /// <summary>What the server makes of each condition, sent as it is written.</summary>
    private static Dictionary<string, string> AsWritten(IEnumerable<LineBreakForm> forms)
    {
        using LiveDatabase database = new();
        database.Create<LineBreakModels.Bare>();
        foreach (var form in forms) database.Execute($"CREATE INDEX ix_{form.Name} ON role_grants (\"RoleId\") WHERE {form.Sql}");
        return Indexes(database);
    }

    private static IEnumerable<(string Way, Dictionary<string, string> Indexes)> EveryWay<TModel>(string session = "") where TModel : ITestModel
    {
        using var commands = ByCommands<TModel>(session);
        yield return ("commands", Indexes(commands));
        using var plain = ByScript<TModel>(MigrationsSqlGenerationOptions.Default, session);
        yield return ("plain script", Indexes(plain));
        using var idempotent = ByScript<TModel>(MigrationsSqlGenerationOptions.Idempotent, session);
        yield return ("idempotent script", Indexes(idempotent));
    }

    /// <summary>
    /// Every way builds the index the condition means as it was written: the same text to the
    /// server, form by form. The control is the next test's, where the idempotent script changes it.
    /// </summary>
    [TestMethod]
    public void Every_path_builds_the_object_each_carried_form_means()
    {
        var written = AsWritten(LineBreakModels.Carried);
        Assert.HasCount(LineBreakModels.Carried.Length, written);

        foreach (var (way, indexes) in EveryWay<LineBreakModels.CarriedForms>())
        foreach (var (name, definition) in written)
            Assert.AreEqual(definition, indexes[name], $"{name}, {way}");
    }

    /// <summary>
    /// A literal with a backslash, applied in a session with <c>standard_conforming_strings</c> off (#737):
    /// every way builds the index the condition means where the setting is on, form by form. The premise
    /// is asked too. Sent as it was written until then, each literal without a prefix is another text
    /// there or none at all, and each form that has always been written as it is means the same in both.
    /// </summary>
    [TestMethod]
    public void Every_path_builds_the_object_a_backslash_means_also_where_a_session_takes_it_for_an_escape()
    {
        var written = AsWritten(LineBreakModels.Backslashes);
        Assert.HasCount(LineBreakModels.Backslashes.Length, written);

        foreach (var (way, indexes) in EveryWay<LineBreakModels.BackslashForms>(WithEscapes))
        foreach (var (name, definition) in written)
            Assert.AreEqual(definition, indexes[name], $"{name}, {way}");

        using LiveDatabase database = new();
        database.Create<LineBreakModels.Bare>();
        using (var connection = Open(database, WithEscapes))
            foreach (var form in LineBreakModels.Backslashes)
                try
                {
                    connection.Execute($"CREATE INDEX ix_{form.Name} ON role_grants (\"RoleId\") WHERE {form.Sql}");
                }
                catch (PostgresException refused) when (refused.SqlState is "42601")
                {
                }

        var plain = Indexes(database);
        foreach (var form in LineBreakModels.Backslashes)
            Assert.AreEqual(LineBreakModels.BackslashesAsTheyAre.Contains(form), plain.GetValueOrDefault($"ix_{form.Name}") == written[$"ix_{form.Name}"], form.Name);
    }

    /// <summary>
    /// What the lambdas are for: in a session of either kind every way leaves the objects
    /// <c>EnsureCreated()</c> builds, the verifier is clean, the row with the backslash is held by each of
    /// the three, the row with a tab in its place goes, and the planner takes each index for the query
    /// EF Core writes.
    /// </summary>
    [TestMethod]
    [DataRow("", DisplayName = "standard_conforming_strings on")]
    [DataRow(WithEscapes, DisplayName = "standard_conforming_strings off")]
    public void A_text_with_a_backslash_guards_after_every_way(string session)
    {
        using var created = new LiveDatabase();
        using (var context = Contexts.Of<LineBreakModels.BackslashScenario>(created.ConnectionString)) context.Database.EnsureCreated();
        using var ensured = new LiveDatabase();
        using (var context = Contexts.Of<LineBreakModels.BackslashScenario>(ensured.ConnectionString + session)) context.Database.EnsureCreated();
        using var commands = ByCommands<LineBreakModels.BackslashScenario>(session);
        using var plain = ByScript<LineBreakModels.BackslashScenario>(MigrationsSqlGenerationOptions.Default, session);
        using var idempotent = ByScript<LineBreakModels.BackslashScenario>(MigrationsSqlGenerationOptions.Idempotent, session);

        foreach (var database in new[] { ensured, commands, plain, idempotent })
        {
            CollectionAssert.AreEqual(created.Indexes(), database.Indexes());
            CollectionAssert.AreEqual(created.Exclusions(), database.Exclusions());
            CollectionAssert.AreEqual(Triggers(created), Triggers(database));
            foreach (var each in new[] { "", WithEscapes })
            {
                using var verified = Contexts.Of<LineBreakModels.BackslashScenario>(database.ConnectionString + each);
                var report = verified.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
                Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
            }

            using var context = Contexts.Of<LineBreakModels.BackslashScenario>(database.ConnectionString);
            StringAssert.Contains(Plan(database, context.Set<RoleGrant>().Where(x => x.GranteeId == 1 && x.Note == @"c:\temp").ToQueryString()), "ux_path");
            StringAssert.Contains(Plan(database, context.Set<RoleGrant>().Where(x => x.Note!.Replace(@"\t", "/") == "y").ToQueryString()), "ix_path");
            StringAssert.Contains(Plan(database, context.Set<Person>().Where(x => x.Prefs.Nick == "y").ToQueryString()), "ix_nick");
            StringAssert.Contains(Plan(database, context.Set<Person>().Where(x => x.Name == "y" && x.Prefs.Address.City == "Berlin").ToQueryString()), "ix_city");

            Row(database, 1, @"c:\\temp");
            Row(database, 1, @"c:\temp");
            Row(database, 1, @"c:\temp");
            Assert.AreEqual("23P01 ex_path", Refused(database, d => Row(d, 2, @"c:\\temp")));
            database.Execute("ALTER TABLE role_grants DROP CONSTRAINT ex_path");
            Assert.AreEqual("23505 ux_path", Refused(database, d => Row(d, 1, @"c:\\temp")));
            Assert.AreEqual("23514 rc_path", Refused(database, d => d.Execute(@"DELETE FROM role_grants WHERE ""Note"" = E'c:\\temp'")));
            database.Execute(@"DELETE FROM role_grants WHERE ""Note"" = E'c:\temp'");
        }

        static void Row(LiveDatabase database, int grantee, string note)
            => database.Execute($"""INSERT INTO role_grants ("GranteeId", "RoleId", "Period", "Note") VALUES ({grantee}, 1, '[2026-01-01,2026-01-10)', E'{note}')""");
    }

    /// <summary>
    /// What an earlier version's migration built in a session with the setting off: the text was written as a plain
    /// literal, so each object is another one, the verifier says so, and the next diff is empty. A migration
    /// without the declarations and one with them put it right.
    /// </summary>
    [TestMethod]
    public void An_object_built_with_a_backslash_taken_for_an_escape_is_different_and_two_migrations_put_it_right()
    {
        static List<string> OfThePath(IEnumerable<string> statements) => [.. statements.Where(sql => new[] { "ux_path", "ex_path", "rc_path" }.Any(name => sql.Contains(name, StringComparison.Ordinal)))];
        var (create, drop) = (OfThePath(Contexts.Diff<LineBreakModels.Bare, LineBreakModels.BackslashScenario>().Sql()), OfThePath(Contexts.Diff<LineBreakModels.BackslashScenario, LineBreakModels.Bare>().Sql()));
        Assert.HasCount(3, create);
        Assert.HasCount(3, drop);

        using LiveDatabase database = new();
        database.Create<LineBreakModels.BackslashScenario>();
        foreach (var statement in drop) database.Execute(statement);
        using (var connection = Open(database, WithEscapes))
            foreach (var statement in create) connection.Execute(statement.Replace(@"E'c:\\temp'", @"'c:\temp'", StringComparison.Ordinal));

        var found = NotPresent<LineBreakModels.BackslashScenario>(database);
        Assert.HasCount(3, found);
        foreach (var each in found) Assert.IsInstanceOfType<CatalogFinding.Different>(each.Finding, each.ToString());

        foreach (var statement in drop.Concat(create)) database.Execute(statement);
        Assert.IsEmpty(NotPresent<LineBreakModels.BackslashScenario>(database));
    }

    // Each text that is a value, or a value with a name.
    private static readonly string[] Texts =
    [
        "'x'", "'x\ny'", "'x\r\ny'", "'c:\\'", "'c:\\\nd\\'", "'it''s\nb'", "'\n'''", "'a\u2028b'", "'$EF$'", "E'x\\'y\nz'", "E'\\\\'", "E'\\\\\\\\\nq'", "E'a\\\nb'",
        "E'\\x4\nb'", "E'x\ny\\x4'", "E'x\ny\\x'", "'41'", "u&'\\0061\nb'", "E'x\ny\\1'", "E'x\ny\\12'", "E'x\ny\\\\1'", "'1'", "'12'", "E'\\u0041\n'", "e'\\n\n'", "$$a\nb$$", "$t$'\n\\'$t$", "$ä$x\n'$ä$", "$EF$x$EF$",
        "'c:\\temp'", "'\\101'", "N'a\\tb'", "N'it''s \\d'", "N'$EF$\\'", "N'x'", "1 AS \"n\\tm\"",
        "U&'\\0061\nb'", "U&'a''\nb\\\\'", "1 AS \"n\nm\"", "1 AS \"n\\\n$EF$\"", "1 AS U&\"\\0061\nb\"", "1 AS\"n\nm\"",
    ];

    /// <summary>
    /// The rewriting itself, against the server as the judge of every two texts in a row, joined in
    /// each way a statement joins them: what it takes as written it takes with the same names and
    /// values as it is carried, also once every line is indented, as the idempotent script does, and
    /// in a session that reads a backslash in a plain literal as an escape. There the server refuses a
    /// literal of code points, whatever it holds (0A000).
    /// </summary>
    [TestMethod]
    public void Every_two_texts_mean_the_same_to_the_server_as_they_are_carried()
    {
        using LiveDatabase database = new();
        using var usual = database.Open();
        using var withEscapes = Open(database, WithEscapes);
        string? Read(string sql, NpgsqlConnection connection)
        {
            using var command = new NpgsqlCommand(sql, connection) { AllResultTypesAreUnknown = true };
            try
            {
                using var reader = command.ExecuteReader();
                reader.Read();
                return string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(at => $"{reader.GetName(at)}={reader.GetString(at)}"));
            }
            catch (PostgresException)
            {
                return null;
            }
        }

        List<string> wrong = [];
        var taken = 0;
        foreach (var first in Texts)
        foreach (var second in Texts)
        foreach (var between in new[] { " || ", "\n", " -- it's \u2028 $EF$\n", ", ", " /* \n $EF$ */ ," })
        {
            var sql = $"SELECT {first}{between}{second}";
            // A line break in a national text, or in one it goes on with, is SK4001 and written as it was.
            if (PgCarried.NotCarried(sql).Count > 0 || Read(sql, usual) is not { } meant) continue;

            taken++;
            var carried = PgCarried.Statement(sql);
            var indented = carried.Replace("\n", "\n    ", StringComparison.Ordinal);
            if (Read(indented, usual) != meant || Read(indented, withEscapes) != (carried.Contains("u&'", StringComparison.OrdinalIgnoreCase) ? null : meant) || carried.AsSpan().ContainsAny('\u0085', '\u2028', '\u2029') || carried.Contains("$EF$", StringComparison.Ordinal))
                wrong.Add($"{sql}\n   carried: {carried}");
        }

        Assert.IsEmpty(wrong.Take(10), $"{wrong.Count} of {taken}:\n{string.Join("\n", wrong.Take(10))}");
        Assert.IsGreaterThan(1000, taken);
    }

    /// <summary>
    /// The premise of what is refused, form by form: the commands and the plain script build the
    /// index, and the idempotent script another, whose text has the indent in it. Written as the
    /// finding says, every way builds the one the model meant.
    /// </summary>
    [TestMethod]
    public void The_idempotent_script_builds_another_object_for_each_refused_form()
    {
        var written = AsWritten(LineBreakModels.Refused);
        foreach (var (way, indexes) in EveryWay<LineBreakModels.RefusedForms>())
        foreach (var (name, definition) in written)
        {
            Assert.AreEqual(way != "idempotent script", definition == indexes[name], $"{name}, {way}");
            if (way == "idempotent script") StringAssert.Matches(indexes[name], new Regex(@"\n {4}"), name);
        }

        using var advised = new LiveDatabase();
        advised.Create<LineBreakModels.RefusedFormsAsAdvised>();
        var byAdvice = Indexes(advised);
        Assert.HasCount(LineBreakModels.Refused.Length, byAdvice);

        // A national literal is a character, whose comparison is another expression with the same text.
        foreach (var (name, definition) in byAdvice.Where(index => !index.Key.StartsWith("ix_national", StringComparison.Ordinal))) Assert.AreEqual(written[name], definition, name);
        StringAssert.Contains(byAdvice["ix_national"], "'a\nb'");
        StringAssert.Contains(byAdvice["ix_national_in_lower_case"], "'a\nb'");
    }

    /// <summary>And of each form that is let through, every path builds the one index.</summary>
    [TestMethod]
    public void Every_path_builds_one_object_for_each_form_that_is_let_through()
    {
        var written = AsWritten(LineBreakModels.LetThrough);
        Assert.HasCount(LineBreakModels.LetThrough.Length, written);
        foreach (var (way, indexes) in EveryWay<LineBreakModels.LetThroughForms>())
        foreach (var (name, definition) in written)
            Assert.AreEqual(definition, indexes[name], $"{name}, {way}");
    }

    /// <summary>The verifier finds what the idempotent script built to be what the model declares.</summary>
    [TestMethod]
    public void The_verifier_calls_each_form_present_after_the_idempotent_script()
    {
        Verified<LineBreakModels.CarriedForms>();
        Verified<LineBreakModels.LetThroughForms>();
        Verified<LineBreakModels.Scenario>();

        static void Verified<TModel>() where TModel : ITestModel
        {
            using var database = ByScript<TModel>(MigrationsSqlGenerationOptions.Idempotent);
            using var context = Contexts.Of<TModel>(database.ConnectionString);
            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
            Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
        }
    }

    /// <summary>
    /// An index an earlier version's migration built by the idempotent script, with the indent in
    /// its text, is another than the model declares, and the verifier is what says it: the next diff
    /// is empty.
    /// </summary>
    [TestMethod]
    public void An_index_the_idempotent_script_built_before_is_different_to_the_verifier()
    {
        using var database = ByScript<LineBreakModels.Scenario>(MigrationsSqlGenerationOptions.Idempotent);
        database.Execute("DROP INDEX ux_two_lines");
        database.Execute("CREATE UNIQUE INDEX ux_two_lines ON role_grants (\"GranteeId\") WHERE \"Note\" = 'first line\n    second line'");

        using var context = Contexts.Of<LineBreakModels.Scenario>(database.ConnectionString);
        var found = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().NotPresent.Single();
        StringAssert.Contains(found.ToString(), "ux_two_lines");
        Assert.IsInstanceOfType<CatalogFinding.Different>(found.Finding);
    }

    // The statements that create the model's objects, as a version before rc.1 wrote them: over
    // several lines, which the idempotent script then indented.
    private static LiveDatabase BuiltBefore<TBare, TModel>(string carried, string written) where TBare : ITestModel where TModel : ITestModel
    {
        LiveDatabase database = new();
        database.Create<TBare>();
        var statements = Contexts.Diff<TBare, TModel>().Sql();
        foreach (var statement in statements)
        {
            StringAssert.Contains(statement, carried);
            database.Execute(Indented(statement.Replace(carried, written, StringComparison.Ordinal)));
        }

        return database;
    }

    private static string Indented(string statement) => $"DO $EF$\nBEGIN\n    {statement.Replace("\n", "\n    ", StringComparison.Ordinal)}\nEND $EF$;";

    private static List<VerifiedObject> NotPresent<TModel>(LiveDatabase database) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        return [.. context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().NotPresent];
    }

    /// <summary>
    /// The way to put such objects right, which nothing else does since the next diff is empty: a
    /// migration without the declarations and one with them again. Applied by the idempotent script
    /// themselves, they leave what the model declares, and the verifier says so: a unique index, an
    /// index on an expression, an exclusion constraint and a guard.
    /// </summary>
    [TestMethod]
    public void Two_migrations_put_right_what_the_idempotent_script_built_before()
    {
        using var database = BuiltBefore<LineBreakModels.Bare, LineBreakModels.Scenario>(@"E'first line\nsecond line'", "'first line\nsecond line'");

        using var context = Contexts.Of<LineBreakModels.Scenario>(database.ConnectionString);
        Assert.IsEmpty(context.GetService<IMigrationsModelDiffer>().GetDifferences(LineBreakModels.WrittenSnapshot<LineBreakModels.Scenario>().GetRelationalModel(), context.Relational()));
        var found = NotPresent<LineBreakModels.Scenario>(database);
        Assert.HasCount(4, found);
        foreach (var each in found) Assert.IsInstanceOfType<CatalogFinding.Different>(each.Finding, each.ToString());

        // What they were declared against goes in, and the guard lets it out again.
        Grant(database, 1);
        Grant(database, 1);
        Grant(database, 2);
        database.Execute("DELETE FROM role_grants WHERE \"GranteeId\" = 2");

        foreach (var statement in Contexts.Diff<LineBreakModels.Scenario, LineBreakModels.Bare>().Sql()) database.Execute(Indented(statement));

        // The second is refused while the rows are there, by the index and by the constraint alike.
        var again = Contexts.Diff<LineBreakModels.Bare, LineBreakModels.Scenario>().Sql();
        Assert.AreEqual("23505 ux_two_lines", Refused(database, _ => database.Execute(Indented(again.Single(statement => statement.Contains("ux_two_lines", StringComparison.Ordinal))))));
        Assert.AreEqual("23P01 ex_two_lines", Refused(database, _ => database.Execute(Indented(again.Single(statement => statement.Contains("ex_two_lines", StringComparison.Ordinal))))));
        database.Execute("TRUNCATE role_grants");
        foreach (var statement in again) database.Execute(Indented(statement));

        Assert.IsEmpty(NotPresent<LineBreakModels.Scenario>(database));
        Grant(database, 1);
        Assert.AreEqual("23514 rc_two_lines", Refused(database, _ => database.Execute("DELETE FROM role_grants")));
    }

    /// <summary>
    /// A line break in an object's own name is not put right that way: the object is there under
    /// the indented name, so the verifier misses it, and the migration that drops it is refused
    /// (42704). Renamed by hand it is the one the model declares. The statements are the page's own,
    /// for a table in a schema the search path does not have, and without the schema for one it has.
    /// </summary>
    [TestMethod]
    public void An_object_the_idempotent_script_built_under_an_indented_name_is_renamed_by_hand()
    {
        var page = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "docs", "check-the-database.md")).ReplaceLineEndings("\n");
        var renames = page.Split("```sql\n").Single(part => part.Contains("RENAME CONSTRAINT", StringComparison.Ordinal) && part.TrimStart().StartsWith("ALTER INDEX", StringComparison.Ordinal)).Split("```")[0];

        RenamedByHand<LineBreakModels.BareInGrants, LineBreakModels.OwnNamesInGrants>(renames);
        RenamedByHand<LineBreakModels.Bare, LineBreakModels.OwnNames>(renames.Replace("grants.", "", StringComparison.Ordinal));
    }

    private static void RenamedByHand<TBare, TModel>(string renames) where TBare : ITestModel where TModel : ITestModel
    {
        using var database = BuiltBefore<TBare, TModel>(@"\000Aname""", "\nname\"");
        var found = NotPresent<TModel>(database);
        Assert.HasCount(3, found);
        foreach (var each in found) Assert.IsInstanceOfType<CatalogFinding.Missing>(each.Finding, each.ToString());

        var drops = Contexts.Diff<TModel, TBare>().Sql();
        Assert.HasCount(3, drops);
        foreach (var drop in drops) StringAssert.StartsWith(Refused(database, _ => database.Execute(Indented(drop))), "42704", drop);

        database.Execute(renames);
        Assert.IsEmpty(NotPresent<TModel>(database));
        foreach (var drop in drops) database.Execute(Indented(drop));
    }

    /// <summary>One built outside a transaction, which the idempotent script does not carry: by commands and by the plain script it is the index a transaction builds.</summary>
    [TestMethod]
    public void An_index_built_concurrently_is_the_one_declared_by_commands_and_by_the_plain_script()
    {
        using var written = new LiveDatabase();
        written.Create<LineBreakModels.Bare>();
        written.Execute("CREATE INDEX \"ix\u0085\u2028over\nlines\u2029\" ON role_grants (\"RoleId\") WHERE \"Note\" = 'first line\nsecond\u2028line'");

        using var commands = ByCommands<LineBreakModels.Concurrent>();
        using var plain = ByScript<LineBreakModels.Concurrent>(MigrationsSqlGenerationOptions.Default);
        foreach (var database in new[] { commands, plain })
        {
            CollectionAssert.AreEqual(written.Indexes(), database.Indexes());
            using var context = Contexts.Of<LineBreakModels.Concurrent>(database.ConnectionString);
            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
            Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
        }
    }

    /// <summary>The same for an object's own name and for a JSON name, which the dialect writes as a literal.</summary>
    [TestMethod]
    public void Every_path_carries_a_name_and_a_JSON_name_too()
    {
        foreach (var (way, indexes) in EveryWay<LineBreakModels.NamedOverTwoLines>())
            Assert.AreEqual("ix\nname", indexes.Keys.Single(), way);

        var ways = EveryWay<LineBreakModels.JsonNames>().ToList();
        foreach (var (way, indexes) in ways)
        {
            CollectionAssert.AreEquivalent(ways[0].Indexes, indexes, way);
            StringAssert.Contains(indexes["ix_nick"], "'ni\nck'", way);
            StringAssert.Contains(indexes["ix_city"], "ci\nty", way);
        }
    }

    private static void Grant(LiveDatabase database, int grantee)
        => database.Execute(
            $"""INSERT INTO role_grants ("GranteeId", "RoleId", "Period", "Note") VALUES ({grantee}, 1, '[2026-01-01,2026-01-10)', E'first line\nsecond line')""");

    private static string? Refused(LiveDatabase database, Action<LiveDatabase> action)
    {
        try
        {
            action(database);
            return null;
        }
        catch (PostgresException refused)
        {
            return $"{refused.SqlState} {refused.ConstraintName}";
        }
    }

    /// <summary>
    /// What the declarations are for, with the text itself in the row: after every way, twice the
    /// idempotent script, the second row and the delete are refused. Until the text was written on
    /// one line, the idempotent script applied as cleanly and all three went through. The three
    /// declarations are asked by themselves: the constraint stands in the way of a row the unique
    /// index would refuse, so it is dropped for that.
    /// </summary>
    [TestMethod]
    public void A_text_of_several_lines_guards_after_every_way()
    {
        using var created = new LiveDatabase();
        using (var context = Contexts.Of<LineBreakModels.Scenario>(created.ConnectionString)) context.Database.EnsureCreated();
        using var commands = ByCommands<LineBreakModels.Scenario>();
        using var plain = ByScript<LineBreakModels.Scenario>(MigrationsSqlGenerationOptions.Default);
        using var idempotent = ByScript<LineBreakModels.Scenario>(MigrationsSqlGenerationOptions.Idempotent);

        foreach (var database in new[] { commands, plain, idempotent })
        {
            CollectionAssert.AreEqual(created.Indexes(), database.Indexes());
            CollectionAssert.AreEqual(created.Exclusions(), database.Exclusions());
            CollectionAssert.AreEqual(Triggers(created), Triggers(database));
            CollectionAssert.AreEqual(new[] { "23P01 ex_two_lines", "23505 ux_two_lines", "23514 rc_two_lines" }, Refusals(database));
        }
    }

    private static List<string?> Refusals(LiveDatabase database)
    {
        Grant(database, 1);
        var overlap = Refused(database, d => Grant(d, 2));
        database.Execute("ALTER TABLE role_grants DROP CONSTRAINT ex_two_lines");
        var twice = Refused(database, d => Grant(d, 1));
        return [overlap, twice, Refused(database, d => d.Execute("DELETE FROM role_grants"))];
    }

    /// <summary>
    /// The planner still takes the index for the query EF Core writes with the lambda: an escape
    /// string is the constant the query's literal is, and <c>chr(10)</c> is computed before the
    /// two are compared. A query for another text is not served, the control.
    /// </summary>
    [TestMethod]
    public void The_index_serves_the_query_EF_Core_writes_with_the_lambda()
    {
        using var escaped = ByScript<LineBreakModels.Scenario>(MigrationsSqlGenerationOptions.Idempotent);
        using var chr = ByScript<LineBreakModels.WithChr>(MigrationsSqlGenerationOptions.Idempotent);

        foreach (var database in new[] { escaped, chr })
        {
            using var context = Contexts.Of<LineBreakModels.Bare>(database.ConnectionString);
            StringAssert.Contains(Plan(database, context.Set<RoleGrant>().Where(x => x.GranteeId == 1 && x.Note == "first line\nsecond line").ToQueryString()), "ux_two_lines");
            Assert.DoesNotContain("ux_two_lines", Plan(database, context.Set<RoleGrant>().Where(x => x.GranteeId == 1 && x.Note == "first line").ToQueryString()));
        }

        using var expressions = Contexts.Of<LineBreakModels.Bare>(escaped.ConnectionString);
        StringAssert.Contains(Plan(escaped, expressions.Set<RoleGrant>().Where(x => x.Note!.Replace("first line\nsecond line", "x") == "y").ToQueryString()), "ix_two_lines");
    }

    private static string Plan(LiveDatabase database, string query)
    {
        using var connection = database.Open();
        connection.Execute("SET enable_seqscan = off");
        return string.Join("\n", connection.Column("EXPLAIN " + query));
    }
}
