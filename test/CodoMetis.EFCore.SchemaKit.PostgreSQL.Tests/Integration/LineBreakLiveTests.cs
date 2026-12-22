using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The server's word for the line breaks <c>SK4001</c> refuses and for those it lets through (#514):
/// each model is applied by the migrator's commands, by the plain script and by the idempotent
/// script, all three EF Core's own, and what the catalog holds afterwards is compared.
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

    private static void Run(LiveDatabase database, string script)
    {
        using var connection = database.Open();
        foreach (var statement in Regex.Split(script, @"\r?\n\s*\r?\n").Select(s => s.Trim()).Where(s => s.Length > 0))
            connection.Execute(statement);
    }

    private static LiveDatabase ByCommands<TModel>() where TModel : ITestModel
    {
        LiveDatabase database = new();
        using var context = LineBreakSteps<TModel>.Of(database.ConnectionString);
        context.Database.Migrate();
        return database;
    }

    private static LiveDatabase ByScript<TModel>(MigrationsSqlGenerationOptions options) where TModel : ITestModel
    {
        LiveDatabase database = new();
        var script = Script<TModel>(options);
        Run(database, script);
        if (options.HasFlag(MigrationsSqlGenerationOptions.Idempotent)) Run(database, script);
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

    /// <summary>
    /// Each form as it was and as <c>Carried</c> writes it for a migration of 5.x that is replayed
    /// (#539) is one object to the server, a name with a line break too, and has no line break
    /// left that a script could indent.
    /// </summary>
    [TestMethod]
    public void Each_refused_form_written_for_every_way_is_the_object_it_was()
    {
        using LiveDatabase database = new();
        database.Execute("CREATE TABLE t (\"Note\" text, \"a\nb\\\" text)");
        string Built(string statement)
        {
            database.Execute(statement);
            using var connection = database.Open();
            var definition = connection.Column("SELECT pg_get_indexdef(indexrelid) FROM pg_index WHERE indrelid = 't'::regclass").Single();
            connection.Execute("DO $$ BEGIN EXECUTE (SELECT 'DROP INDEX ' || indexrelid::regclass FROM pg_index WHERE indrelid = 't'::regclass); END $$");
            return definition;
        }

        foreach (var condition in LineBreakModels.Refused.Select(form => form.Sql).Append("\"a\nb\\\" = 'c'"))
        {
            var statement = $"CREATE INDEX \"i\nx\" ON t (\"Note\") WHERE {condition}";
            var carried = PgLineBreaks.Carried(statement);

            Assert.IsEmpty(PgLineBreaks.In(carried), carried);
            Assert.AreEqual(Built(statement), Built(carried), carried);
        }
    }

    /// <summary>
    /// The premise of the refusal, form by form: the commands and the plain script build one index,
    /// and the idempotent script another, whose text has the indent in it.
    /// </summary>
    [TestMethod]
    public void The_idempotent_script_builds_another_object_for_each_refused_form()
    {
        using var commands = ByCommands<LineBreakModels.RefusedForms>();
        using var plain = ByScript<LineBreakModels.RefusedForms>(MigrationsSqlGenerationOptions.Default);
        using var idempotent = ByScript<LineBreakModels.RefusedForms>(MigrationsSqlGenerationOptions.Idempotent);
        var (byCommands, byPlain, byIdempotent) = (Indexes(commands), Indexes(plain), Indexes(idempotent));

        foreach (var form in LineBreakModels.Refused)
        {
            var name = $"ix_{form.Name}";
            Assert.AreEqual(byCommands[name], byPlain[name], form.Name);
            Assert.AreNotEqual(byPlain[name], byIdempotent[name], form.Name);
            StringAssert.Matches(byIdempotent[name], new Regex(@"\n {4}"), form.Name);
        }

        // Each text written as the finding says is the text the model meant.
        using var advised = new LiveDatabase();
        advised.Create<LineBreakModels.RefusedFormsAsAdvised>();
        var byAdvice = Indexes(advised);
        Assert.HasCount(LineBreakModels.RefusedFormsAsAdvised.Forms.Length, byAdvice);
        foreach (var (name, definition) in byAdvice) Assert.AreEqual(byPlain[name], definition, name);
    }

    /// <summary>And of each form that is let through, every path builds the one index.</summary>
    [TestMethod]
    public void Every_path_builds_one_object_for_each_form_that_is_let_through()
    {
        using var commands = ByCommands<LineBreakModels.LetThroughForms>();
        using var plain = ByScript<LineBreakModels.LetThroughForms>(MigrationsSqlGenerationOptions.Default);
        using var idempotent = ByScript<LineBreakModels.LetThroughForms>(MigrationsSqlGenerationOptions.Idempotent);
        var (byCommands, byPlain, byIdempotent) = (Indexes(commands), Indexes(plain), Indexes(idempotent));

        Assert.HasCount(LineBreakModels.LetThrough.Length, byCommands);
        foreach (var name in LineBreakModels.LetThrough.Select(form => $"ix_{form.Name}"))
        {
            Assert.AreEqual(byCommands[name], byPlain[name], name);
            Assert.AreEqual(byCommands[name], byIdempotent[name], name);
        }

        using var context = Contexts.Of<LineBreakModels.LetThroughForms>(idempotent.ConnectionString);
        var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
        Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
    }

    /// <summary>The same for an object's own name and for a JSON name, which the dialect writes as a literal.</summary>
    [TestMethod]
    public void The_idempotent_script_changes_a_name_and_a_JSON_name_too()
    {
        using (var plain = ByScript<LineBreakModels.NamedOverTwoLines>(MigrationsSqlGenerationOptions.Default))
        using (var idempotent = ByScript<LineBreakModels.NamedOverTwoLines>(MigrationsSqlGenerationOptions.Idempotent))
        {
            Assert.AreEqual("ix\nname", Indexes(plain).Keys.Single());
            Assert.AreEqual("ix\n    name", Regex.Replace(Indexes(idempotent).Keys.Single(), "\n +", "\n    "));
        }

        using var plainMembers = ByScript<LineBreakModels.JsonNames>(MigrationsSqlGenerationOptions.Default);
        using var idempotentMembers = ByScript<LineBreakModels.JsonNames>(MigrationsSqlGenerationOptions.Idempotent);
        foreach (var (name, definition) in Indexes(plainMembers))
            Assert.AreNotEqual(definition, Indexes(idempotentMembers)[name], name);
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
    /// What the declarations are for, with the text itself in the row. By the plain script the
    /// second row and the delete are refused; the idempotent script applies as cleanly, and both go
    /// through. The three declarations are asked by themselves: the constraint stands in the way of
    /// a row the unique index would refuse, so it is dropped for that.
    /// </summary>
    [TestMethod]
    public void A_text_of_several_lines_guards_nothing_after_the_idempotent_script()
    {
        using var plain = ByScript<LineBreakModels.Scenario>(MigrationsSqlGenerationOptions.Default);
        using var idempotent = ByScript<LineBreakModels.Scenario>(MigrationsSqlGenerationOptions.Idempotent);

        CollectionAssert.AreEqual(new[] { "23P01 ex_two_lines", "23505 ux_two_lines", "23514 rc_two_lines" }, Refusals(plain));
        CollectionAssert.AreEqual(new string?[] { null, null, null }, Refusals(idempotent));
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
    /// The way out the finding names: with the text as an escape string the model scaffolds, the
    /// idempotent script applied twice leaves what <c>EnsureCreated()</c> builds and what the
    /// plain script built of the lambda, the verifier is clean, and each row is refused.
    /// </summary>
    [TestMethod]
    public void Written_as_escape_strings_every_path_builds_what_was_declared()
    {
        using var lambda = ByScript<LineBreakModels.Scenario>(MigrationsSqlGenerationOptions.Default);
        using var created = new LiveDatabase();
        using (var context = Contexts.Of<LineBreakModels.ScenarioAsEscapeStrings>(created.ConnectionString)) context.Database.EnsureCreated();

        foreach (var build in new Func<LiveDatabase>[]
                 {
                     ByCommands<LineBreakModels.ScenarioAsEscapeStrings>,
                     () => ByScript<LineBreakModels.ScenarioAsEscapeStrings>(MigrationsSqlGenerationOptions.Default),
                     () => ByScript<LineBreakModels.ScenarioAsEscapeStrings>(MigrationsSqlGenerationOptions.Idempotent),
                 })
        {
            using var database = build();
            foreach (var expected in new[] { created, lambda })
            {
                CollectionAssert.AreEqual(expected.Indexes(), database.Indexes());
                CollectionAssert.AreEqual(expected.Exclusions(), database.Exclusions());
                CollectionAssert.AreEqual(Triggers(expected), Triggers(database));
            }

            using var context = Contexts.Of<LineBreakModels.ScenarioAsEscapeStrings>(database.ConnectionString);
            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
            Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
            Assert.HasCount(5, report.Objects);
            CollectionAssert.AreEqual(new[] { "23P01 ex_two_lines", "23505 ux_two_lines", "23514 rc_two_lines" }, Refusals(database));
        }
    }

    /// <summary>
    /// The planner still takes the index for the query EF Core writes with the lambda: an escape
    /// string is the constant the query's literal is, and <c>chr(10)</c> is computed before the
    /// two are compared. A query for another text is not served, the control.
    /// </summary>
    [TestMethod]
    public void The_index_serves_the_query_EF_Core_writes_with_the_lambda()
    {
        using var escaped = ByScript<LineBreakModels.ScenarioAsEscapeStrings>(MigrationsSqlGenerationOptions.Idempotent);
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
