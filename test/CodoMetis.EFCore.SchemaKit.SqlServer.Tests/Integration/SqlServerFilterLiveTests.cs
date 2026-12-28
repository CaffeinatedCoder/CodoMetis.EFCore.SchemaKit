using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// The condition of an index on SQL Server 2022 (#379): which forms the server takes in a
/// filter, that the package refuses exactly the lambdas the server would refuse, that the
/// planner uses the index for the query EF Core writes with the same lambda, that a migration
/// which renames a column a filter reads applies as a script and by commands, and the server's
/// word for each row the filter adds to <c>SqlServerImpact</c>.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerFilterLiveTests
{
    private const string Tagged = "dbo.Tickets | IX_tickets_tagged | NONCLUSTERED (QueueId) INCLUDE (Title) WHERE ([Tag] IS NOT NULL)";

    private const string KeyOfTheTable = "dbo.Tickets | PK_Tickets | CLUSTERED PRIMARY KEY (Id)";

    /// <summary>The index is dependent on the column, and the statement failed because an object accesses it.</summary>
    private static readonly int[] Dependent = [5074, 4922];

    private static LiveDatabase With(Func<string, DbContext> model)
    {
        var database = new LiveDatabase();
        using var context = model(database.ConnectionString);
        database.Apply(context, source: null);
        return database;
    }

    private static List<string> Created(Func<string, DbContext> model)
    {
        using var database = new LiveDatabase();
        using var context = model(database.ConnectionString);
        context.Database.EnsureCreated();
        return database.Indexes();
    }

    // ── Which forms the server takes ──

    /// <summary>
    /// Every condition the package takes is a filter the server takes: one index for each row of
    /// the table, created by the first migration, and each is in the catalog with a filter.
    /// </summary>
    [TestMethod]
    public void Every_condition_the_package_takes_is_a_filter_the_server_takes()
    {
        var forms = SqlServerFilterForms.Taken;
        using var database = With(connection => Tickets.Declaring(
            ss => forms.Select((form, index) => ss.Nonclustered(x => x.QueueId, where: form.Where, name: $"IX_form_{index:00}")),
            connection: connection));

        var filtered = database.Indexes().Where(index => index.Contains(" WHERE ", StringComparison.Ordinal)).ToList();

        Assert.HasCount(forms.Length, filtered, string.Join("\n", filtered));
    }

    /// <summary>
    /// A null that an operator of a value object's own makes of a text is a null test on either side of the
    /// comparison (#764): the two lambdas leave one index in the catalog, which holds among the rows without a code.
    /// </summary>
    [TestMethod]
    public void A_null_an_operator_makes_first_creates_the_index_the_lambda_turned_round_creates()
    {
        var empty = "";
        using var first = With(connection => Tickets.Parcels(x => empty == x.Code, connection));
        using var turned = With(connection => Tickets.Parcels(x => x.Code == empty, connection));

        var index = first.Indexes().Single(index => index.Contains("IX_filtered", StringComparison.Ordinal));
        StringAssert.EndsWith(index, "WHERE ([Code] IS NULL)");
        CollectionAssert.AreEqual(turned.Indexes().ToList(), first.Indexes().ToList());
    }

    /// <summary>
    /// Every condition the package refuses is one the server refuses: the SQL the lambda
    /// becomes, written by the spelling as it would be for the index, is sent as a filter and
    /// refused with the message the row names. Refused by the package where the lambda is
    /// written or at the diff, the migration would otherwise fail here, at apply.
    /// </summary>
    [TestMethod]
    public void Every_condition_the_package_refuses_is_a_filter_the_server_refuses()
    {
        using var database = With(connection => Tickets.Bare(connection: connection));

        var refused = SqlServerFilterForms.RefusedWhereWritten.Concat(SqlServerFilterForms.RefusedAtTheDiff).ToList();
        Assert.IsGreaterThan(15, refused.Count);

        foreach (var (where, _, message, shows) in refused)
        {
            var sql = Spelled.Condition(where, tickets => Tickets.Columns(tickets));

            Assert.AreEqual(message, database.Refused($"CREATE INDEX [IX_refused] ON [Tickets] ([QueueId]) WHERE {sql}"), $"{shows}: {where} is {sql}");
        }
    }

    /// <summary>
    /// The server's own grammar, form by form, and the package's reading of the same text: what
    /// <c>SqlServerFilters</c> says a filter is. A row the package takes is one the server
    /// takes (<c>What_the_package_reads_as_a_filter_is_one_the_server_takes</c> holds that of
    /// the table without a server). The one row the server takes and the package does not is a
    /// form no lambda becomes: it is written by hand, and SQL by hand is not read.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(SqlServerFilterForms.GrammarRows), typeof(SqlServerFilterForms), DynamicDataDisplayName = nameof(SqlServerFilterForms.GrammarName), DynamicDataDisplayNameDeclaringType = typeof(SqlServerFilterForms))]
    public void The_servers_grammar_for_a_filter_and_the_packages_reading_of_it(string filter, int message, bool taken)
    {
        using var database = With(connection => Tickets.Bare(connection: connection));
        var sql = System.Text.RegularExpressions.Regex.Replace(filter, @"\{(\w+)\}", "[$1]");

        Assert.AreEqual(message == 0 ? null : message, database.Refused($"CREATE INDEX [IX_form] ON [Tickets] ([QueueId]) WHERE {sql}"), sql);
        Assert.AreEqual(taken, SqlServerFilters.RequireTaken(SqlTemplate.FromPlaceholders(filter)) is null, filter);
    }

    /// <summary>
    /// A computed column is refused in a filter, persisted or not (Msg 10609), which is why the
    /// package refuses a condition on one at the diff, and why a computed column is
    /// no way round a function in a filter.
    /// </summary>
    [TestMethod]
    public void A_computed_column_is_refused_in_a_filter()
    {
        using var database = With(connection => Tickets.Bare(tickets => tickets.Property(x => x.Doubled).HasComputedColumnSql("[Rank] * 2", stored: true), connection));
        database.Execute("ALTER TABLE [Tickets] ADD [Tripled] AS ([Rank] * 3);");

        Assert.AreEqual(10609, database.Refused("CREATE INDEX [IX_computed] ON [Tickets] ([QueueId]) WHERE [Doubled] > 4"));
        Assert.AreEqual(10609, database.Refused("CREATE INDEX [IX_computed] ON [Tickets] ([QueueId]) WHERE [Tripled] > 4"));

        // The control: the same filter on the column both are computed from.
        Assert.IsNull(database.Refused("CREATE INDEX [IX_computed] ON [Tickets] ([QueueId]) WHERE [Rank] > 4"));
    }

    /// <summary>
    /// A constant of a type that ranks above the column's is refused (Msg 10611): a Unicode
    /// string for a <c>varchar</c> column. The value of a lambda is written by the column's
    /// mapping, which writes it as the column's type, and the index is created.
    /// </summary>
    [TestMethod]
    public void A_value_is_written_by_the_columns_mapping_which_the_server_takes()
    {
        static TicketDb Model(string connection) => Tickets.Declaring(
            ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Title == "urgent", name: "IX_tickets_urgent")],
            tickets => tickets.Property(x => x.Title).IsUnicode(false),
            connection);

        using var database = With(Model);

        CollectionAssert.Contains(database.Indexes(), "dbo.Tickets | IX_tickets_urgent | NONCLUSTERED (QueueId) WHERE ([Title]='urgent')");
        Assert.AreEqual(10611, database.Refused("CREATE INDEX [IX_unicode] ON [Tickets] ([QueueId]) WHERE [Title] = N'urgent'"));
    }

    // ── Every path that creates the index ──

    [TestMethod]
    public void EnsureCreated_and_a_first_migration_create_the_filtered_index()
    {
        static DbContext Model(string connection) => Contexts.Of<FilterModels.Tagged>(connection);

        CollectionAssert.AreEqual(new[] { Tagged, KeyOfTheTable }, Created(Model));

        using var database = With(Model);
        CollectionAssert.AreEqual(new[] { Tagged, KeyOfTheTable }, database.Indexes());
    }

    private static string Script(string? from = null, string? to = null, MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default)
    {
        using var context = FilterStepped.Of();
        return context.GetService<IMigrator>().GenerateScript(from, to, options);
    }

    private static readonly string[] Relabelled = [Tagged.Replace("[Tag]", "[Label]"), KeyOfTheTable];

    /// <summary>
    /// Three migrations as one script: the table, the filtered index, and the column its filter
    /// reads renamed, with the index dropped before and created after in the same migration. EF
    /// Core writes a migration as one batch and the server compiles a batch before it runs any
    /// of it. Inside <c>EXEC</c> the statement is compiled when it runs, after the rename.
    /// </summary>
    [TestMethod]
    public void A_filter_on_a_column_the_same_migration_renames_applies_as_a_script()
    {
        using var database = new LiveDatabase();
        var script = Script();
        StringAssert.Contains(script, "EXEC sp_rename N'[Tickets].[Tag]', N'Label', 'COLUMN';");
        StringAssert.Contains(script, "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_tagged] ON [Tickets] ([QueueId]) INCLUDE ([Title]) WHERE [Label] IS NOT NULL');");

        database.ExecuteScript(script);

        CollectionAssert.AreEqual(Created(connection => Contexts.Of<FilterModels.Relabelled>(connection)), database.Indexes());
        CollectionAssert.AreEqual(Relabelled, database.Indexes());
        CollectionAssert.AreEqual(
            new[] { FilterStepped.Tickets, FilterStepped.Tagged, FilterStepped.Relabelled },
            database.Column("SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId"));
    }

    /// <summary>
    /// The control, and the server's own refusal: the same script with the statement taken out
    /// of its <c>EXEC</c>. The batch of the third migration names a column that is not there
    /// while the batch is compiled, and nothing of it runs (Msg 207).
    /// </summary>
    [TestMethod]
    public void Written_as_a_plain_statement_the_same_script_is_refused()
    {
        using var database = new LiveDatabase();
        const string wrapped = "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_tagged] ON [Tickets] ([QueueId]) INCLUDE ([Title]) WHERE [Label] IS NOT NULL');";
        var script = Script();
        StringAssert.Contains(script, wrapped);

        var refused = Assert.ThrowsExactly<SqlException>(() => database.ExecuteScript(script.Replace(wrapped, Tickets.Unwrapped(wrapped) + ";", StringComparison.Ordinal)));

        Assert.AreEqual(207, refused.Number);
        CollectionAssert.AreEqual(new[] { Tagged, KeyOfTheTable }, database.Indexes(), "The first two migrations applied; the third did not.");
    }

    /// <summary>The idempotent script, on a new database, on one at the second migration, and a second time.</summary>
    [TestMethod]
    public void The_idempotent_script_applies_to_a_database_at_any_migration()
    {
        var script = Script(options: MigrationsSqlGenerationOptions.Idempotent);

        using var empty = new LiveDatabase();
        empty.ExecuteScript(script);
        CollectionAssert.AreEqual(Relabelled, empty.Indexes());

        using var halfway = new LiveDatabase();
        halfway.ExecuteScript(Script(to: FilterStepped.Tagged));
        CollectionAssert.AreEqual(new[] { Tagged, KeyOfTheTable }, halfway.Indexes());
        halfway.ExecuteScript(script);
        CollectionAssert.AreEqual(Relabelled, halfway.Indexes());

        // The second run does nothing, and has to compile every batch to find that out: the
        // batch of the second migration names the column the third took away.
        empty.ExecuteScript(script);
        CollectionAssert.AreEqual(Relabelled, empty.Indexes());
    }

    /// <summary>The runtime's path: <c>Migrate()</c> applies the three migrations by commands, and takes them back one by one.</summary>
    [TestMethod]
    public void Migrate_applies_the_migrations_and_takes_them_back()
    {
        using var database = new LiveDatabase();
        using var context = FilterStepped.Of(database.ConnectionString);

        context.Database.Migrate();
        CollectionAssert.AreEqual(Relabelled, database.Indexes());

        var migrator = context.GetService<IMigrator>();
        migrator.Migrate(FilterStepped.Tagged);
        CollectionAssert.AreEqual(new[] { Tagged, KeyOfTheTable }, database.Indexes());

        migrator.Migrate(FilterStepped.Tickets);
        CollectionAssert.AreEqual(new[] { KeyOfTheTable }, database.Indexes());
    }

    /// <summary>
    /// <c>EXEC</c> takes a string constant and no function call (Msg 102), and the provider's
    /// literal for a text with a line break is a <c>CONCAT</c>. Until the contract wrote a
    /// constant itself (issue 156) a statement with a line break was refused where the migration
    /// is scaffolded; now the dialect writes one constant
    /// (<c>A_condition_by_hand_with_a_line_break_creates_the_index</c>). A record of the way it
    /// replaced.
    /// </summary>
    [TestMethod]
    public void EXEC_takes_a_constant_and_no_CONCAT()
    {
        using var database = With(connection => Tickets.Bare(connection: connection));
        using var context = Tickets.Bare();
        var literal = context.Dialect().Literal("CREATE INDEX [IX_exec] ON [Tickets] ([QueueId])\nWHERE [Rank] > 1").ToString();

        StringAssert.StartsWith(literal, "CONCAT(");
        Assert.AreEqual(102, database.Refused($"EXEC({literal});"));

        // The control: the same statement on one line, as one constant.
        Assert.IsNull(database.Refused("EXEC(N'CREATE INDEX [IX_exec] ON [Tickets] ([QueueId]) WHERE [Rank] > 1');"));
    }

    /// <summary>
    /// SQL written by hand with a line break and a quote is written into one constant, and the
    /// index is created with its condition, by the migrator's commands and from a script, where
    /// it was refused at the diff until issue 156.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_with_a_line_break_creates_the_index()
    {
        static TicketDb Model(string? connection = null) => Tickets.Declaring(
            ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1\n AND {Tag} <> N'it''s'"), name: "IX_filtered")],
            connection: connection);

        using var database = With(connection => Model(connection));
        var created = database.Indexes().Single(index => index.Contains("| IX_filtered |", StringComparison.Ordinal));
        StringAssert.Contains(created, "WHERE ([Rank]>(1) AND [Tag]<>N'it''s')");

        using var scripted = new LiveDatabase();
        using var context = Model();
        scripted.ExecuteScript(context.Database.GenerateCreateScript());
        CollectionAssert.AreEqual(database.Indexes(), scripted.Indexes());
    }

    // ── A terminator at the end of SQL written by hand (#511) ──

    /// <summary>
    /// The indexes a model with the terminator leaves are the ones the model without it builds, as
    /// the catalog writes their filter: by <c>EnsureCreated()</c>, by the migrations script, by the
    /// idempotent script, twice, and by the migrator's commands, which also take the migration
    /// that drops them back.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_that_ends_with_a_terminator_creates_the_index_on_every_path()
    {
        string[] expected =
        [
            "dbo.Tickets | IX_ranked | NONCLUSTERED (QueueId) WHERE ([Rank]>(1))",
            "dbo.Tickets | IX_ranked_filled | NONCLUSTERED (QueueId) FILLFACTOR 80 WHERE ([Rank]>(1))",
            KeyOfTheTable,
        ];
        CollectionAssert.AreEqual(expected, Created(connection => Contexts.Of<TerminatedModels.WithoutIt>(connection)), "The model without it.");
        CollectionAssert.AreEqual(expected, Created(connection => Contexts.Of<TerminatedModels.WithIt>(connection)), "EnsureCreated().");

        using var offline = TerminatedStepped.Of();
        var scripts = offline.GetService<IMigrator>();

        using var scripted = new LiveDatabase();
        scripted.ExecuteScript(scripts.GenerateScript(null, TerminatedStepped.Ranked));
        CollectionAssert.AreEqual(expected, scripted.Indexes(), "The migrations script.");

        using var idempotent = new LiveDatabase();
        var script = scripts.GenerateScript(null, TerminatedStepped.Ranked, MigrationsSqlGenerationOptions.Idempotent);
        idempotent.ExecuteScript(script);
        CollectionAssert.AreEqual(expected, idempotent.Indexes(), "The idempotent script.");
        idempotent.ExecuteScript(script);
        CollectionAssert.AreEqual(expected, idempotent.Indexes(), "The idempotent script, a second time.");

        using var migrated = new LiveDatabase();
        using var context = TerminatedStepped.Of(migrated.ConnectionString);
        var migrator = context.GetService<IMigrator>();
        migrator.Migrate(TerminatedStepped.Ranked);
        CollectionAssert.AreEqual(expected, migrated.Indexes(), "The migrator's commands.");
        migrator.Migrate();
        CollectionAssert.AreEqual(new[] { KeyOfTheTable }, migrated.Indexes(), "The migration that takes the indexes out.");
        migrator.Migrate(TerminatedStepped.Ranked);
        CollectionAssert.AreEqual(expected, migrated.Indexes(), "And back.");
    }

    /// <summary>
    /// What <c>preview.6</c> wrote for such a condition, sent as it wrote it: the server takes the
    /// terminator inside <c>EXEC</c>, two of them too, and builds the index without it, so a
    /// database built then holds the index the model is read as now. With an option behind the
    /// condition the terminator ends the statement ahead of it, and the server refuses the rest.
    /// </summary>
    [TestMethod]
    public void The_index_preview_6_built_with_a_terminator_is_the_one_built_without_it()
    {
        using var database = With(connection => Tickets.Bare(connection: connection));
        foreach (var end in new[] { "", ";", "; ;" })
        {
            database.Execute($"EXEC(N'CREATE NONCLUSTERED INDEX [IX_ranked] ON [Tickets] ([QueueId]) WHERE [Rank] > 1{end}');");
            CollectionAssert.Contains(database.Indexes(), "dbo.Tickets | IX_ranked | NONCLUSTERED (QueueId) WHERE ([Rank]>(1))", end);
            database.Execute("DROP INDEX [IX_ranked] ON [Tickets];");
        }

        Assert.IsNotNull(database.Refused("EXEC(N'CREATE NONCLUSTERED INDEX [IX_ranked] ON [Tickets] ([QueueId]) WHERE [Rank] > 1; WITH (FILLFACTOR = 80)');"));
        CollectionAssert.AreEqual(new[] { KeyOfTheTable }, database.Indexes());
    }

    // ── A comment at the end of SQL written by hand (#521) ──

    /// <summary>
    /// The indexes a model whose conditions end with a comment leaves have every option the model
    /// declares, and are the ones a model with a lambda builds: by <c>EnsureCreated()</c>, by the
    /// migrations script, by the idempotent script, twice, which indents the line the options are
    /// on, and by the migrator's commands, which also take the migration that drops them back.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_that_ends_with_a_comment_leaves_every_option_on_every_path()
    {
        string[] expected =
        [
            "dbo.Tickets | IX_backslash | NONCLUSTERED (QueueId) FILLFACTOR 60 WHERE ([Rank]>(1))",
            "dbo.Tickets | IX_every | NONCLUSTERED (QueueId) FILLFACTOR 70 COMPRESSION PAGE WHERE ([Rank]>(1))",
            "dbo.Tickets | IX_filled | NONCLUSTERED (QueueId) FILLFACTOR 80 WHERE ([Rank]>(1))",
            "dbo.Tickets | IX_inner | NONCLUSTERED (QueueId) FILLFACTOR 40 WHERE ([Rank]>(1))",
            "dbo.Tickets | IX_paged | NONCLUSTERED (QueueId) COMPRESSION PAGE WHERE ([Rank]>(1))",
            "dbo.Tickets | IX_quote | NONCLUSTERED (QueueId) FILLFACTOR 50 WHERE ([Rank]>(1))",
            "dbo.Tickets | IX_rowed | NONCLUSTERED (QueueId) COMPRESSION ROW WHERE ([Rank]>(1))",
            "dbo.Tickets | IX_terminated | NONCLUSTERED (QueueId) FILLFACTOR 30 WHERE ([Rank]>(1))",
            KeyOfTheTable,
        ];
        CollectionAssert.AreEqual(expected, Created(connection => Contexts.Of<CommentedModels.WithoutThem>(connection)), "The model with a lambda.");
        CollectionAssert.AreEqual(expected, Created(connection => Contexts.Of<CommentedModels.WithThem>(connection)), "EnsureCreated().");

        using var offline = CommentedStepped.Of();
        var scripts = offline.GetService<IMigrator>();

        using var scripted = new LiveDatabase();
        scripted.ExecuteScript(scripts.GenerateScript(null, CommentedStepped.Ranked));
        CollectionAssert.AreEqual(expected, scripted.Indexes(), "The migrations script.");

        using var idempotent = new LiveDatabase();
        var script = scripts.GenerateScript(null, CommentedStepped.Ranked, MigrationsSqlGenerationOptions.Idempotent);
        idempotent.ExecuteScript(script);
        CollectionAssert.AreEqual(expected, idempotent.Indexes(), "The idempotent script.");
        idempotent.ExecuteScript(script);
        CollectionAssert.AreEqual(expected, idempotent.Indexes(), "The idempotent script, a second time.");

        using var migrated = new LiveDatabase();
        using var context = CommentedStepped.Of(migrated.ConnectionString);
        var migrator = context.GetService<IMigrator>();
        migrator.Migrate(CommentedStepped.Ranked);
        CollectionAssert.AreEqual(expected, migrated.Indexes(), "The migrator's commands.");
        migrator.Migrate();
        CollectionAssert.AreEqual(new[] { KeyOfTheTable }, migrated.Indexes(), "The migration that takes the indexes out.");
        migrator.Migrate(CommentedStepped.Ranked);
        CollectionAssert.AreEqual(expected, migrated.Indexes(), "And back.");
    }

    /// <summary>
    /// The catalog does not say that an index was built with <c>ONLINE</c> or
    /// <c>SORT_IN_TEMPDB</c>, so the server is asked whether it reads them: with a word it does
    /// not know in the place of <c>ON</c>, it refuses the statement the package writes, and takes
    /// the one with the options in the comment, where it reads nothing.
    /// </summary>
    [TestMethod]
    [DataRow(true, false, "ONLINE = ON")]
    [DataRow(false, true, "SORT_IN_TEMPDB = ON")]
    public void The_server_reads_how_an_index_is_built_behind_a_comment(bool online, bool sortInTempDb, string option)
    {
        using var context = Tickets.Declaring(ss =>
            [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 -- urgent"), online: online, sortInTempDb: sortInTempDb, name: "IX_built")]);
        var statement = context.First().Sql().Single();
        StringAssert.Contains(statement, option);
        var unknown = statement.Replace(option, option.Replace("ON", "PERHAPS", StringComparison.Ordinal).Replace("PERHAPSLINE", "ONLINE", StringComparison.Ordinal), StringComparison.Ordinal);
        StringAssert.Contains(unknown, "= PERHAPS)");

        using var database = With(connection => Tickets.Bare(connection: connection));
        Assert.IsNotNull(database.Refused(unknown), unknown);
        Assert.IsNull(database.Refused(unknown.Replace(" \n", " ", StringComparison.Ordinal)), "On one line the options are part of the comment.");
        database.Execute("DROP INDEX [IX_built] ON [Tickets];");
        Assert.IsNull(database.Refused(statement), statement);
    }

    /// <summary>
    /// What <c>preview.7</c> wrote for such a condition, sent as it wrote it: the server takes it
    /// and builds the index without the options, and the model that declares them scaffolds
    /// nothing against its snapshot. Rebuilt once with the options, as the package's page says, it is the
    /// index the model declares. A record of the defect and of the way off it.
    /// </summary>
    [TestMethod]
    public void The_index_preview_7_built_without_its_options_has_them_after_a_rebuild()
    {
        using var database = With(connection => Tickets.Bare(connection: connection));

        database.Execute("EXEC(N'CREATE NONCLUSTERED INDEX [IX_ranked] ON [Tickets] ([QueueId]) WHERE [Rank] > 1 -- urgent WITH (FILLFACTOR = 80, DATA_COMPRESSION = PAGE)');");
        CollectionAssert.Contains(database.Indexes(), "dbo.Tickets | IX_ranked | NONCLUSTERED (QueueId) WHERE ([Rank]>(1))");

        database.Execute("ALTER INDEX [IX_ranked] ON [Tickets] REBUILD WITH (FILLFACTOR = 80, DATA_COMPRESSION = PAGE);");
        CollectionAssert.Contains(database.Indexes(), "dbo.Tickets | IX_ranked | NONCLUSTERED (QueueId) FILLFACTOR 80 COMPRESSION PAGE WHERE ([Rank]>(1))");
    }

    /// <summary>
    /// A block comment that is not closed takes in the line behind it too, and the server refuses
    /// it (Msg 113), one that holds a closed comment as well, since the server reads a comment
    /// inside a comment. So it does a string without an end. Either way the migration fails and no
    /// index is left without its options.
    /// </summary>
    [TestMethod]
    [DataRow("{Rank} > 1 /* urgent", 113)]
    [DataRow("{Rank} > 1 /* one /* in */", 113)]
    [DataRow("{Tag} = N'urgent", 105)]
    public void What_a_line_break_cannot_end_is_refused_by_the_server(string where, int message)
    {
        using var context = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>(where), fillFactor: 80, name: "IX_filtered")]);
        using var database = With(connection => Tickets.Bare(connection: connection));

        CollectionAssert.Contains(database.Messages(context.First().Sql().Single()), message);
        CollectionAssert.AreEqual(new[] { KeyOfTheTable }, database.Indexes());
    }

    // ── The planner ──

    private static string Plan(LiveDatabase database, string query)
    {
        using var connection = database.Open();
        connection.Execute("SET SHOWPLAN_XML ON");
        try
        {
            return string.Concat(connection.Column(query));
        }
        finally
        {
            connection.Execute("SET SHOWPLAN_XML OFF");
        }
    }

    // An index an operator of the plan reads: its kind stands with it there, and does not in the
    // plan's list of filtered indexes it could not match.
    private static bool Reads(string plan, string index)
        => System.Text.RegularExpressions.Regex.IsMatch(plan, $"<Object [^>]*Index=\"\\[{index}\\]\"[^>]*IndexKind=");

    private const string Served = "IX_tickets_served";

    /// <summary>A table of 2000 tickets of which 50 are open, tagged, closed by state and of rank 4, with the index on it.</summary>
    private static (LiveDatabase Database, TicketDb Context) Seeded(Expression<Func<Ticket, bool>> where, bool carriesClosedOn = false)
    {
        TicketDb Model(string connection) => Tickets.Declaring(
            ss => [ss.Nonclustered(x => x.QueueId, where: where, include: carriesClosedOn ? [x => x.Title, x => x.ClosedOn] : [x => x.Title], name: Served)],
            connection: connection);

        var database = With(Model);
        var context = Model(database.ConnectionString);
        context.Set<Ticket>().AddRange(Enumerable.Range(0, 2000).Select(i => new Ticket
        {
            QueueId = i % 7,
            Title = $"Ticket {i}",
            Open = i % 40 == 0,
            ClosedOn = i % 40 == 0 ? null : new DateTime(2026, 12, 1),
            Tag = i % 40 == 0 ? "urgent" : null,
            State = i % 40 == 0 ? TicketState.Closed : TicketState.New,
            Rank = i % 40 == 0 ? 4 : i % 4,
        }));
        context.SaveChanges();
        database.Execute("UPDATE STATISTICS [Tickets]");
        return (database, context);
    }

    /// <summary>
    /// The planner of SQL Server reads the filtered index for the query EF Core writes with the
    /// same lambda: the filter is the query's condition as the provider's query spells it, which
    /// is what the spelling is for. A query without the condition does not read the index, which
    /// holds 50 of the table's 2000 rows.
    /// </summary>
    [TestMethod]
    public void The_planner_uses_the_index_for_the_query_EF_Core_writes_with_the_same_lambda()
    {
        (Expression<Func<Ticket, bool>> Where, string Condition, bool CarriesClosedOn)[] conditions =
        [
            (x => x.Open, "WHERE [t].[Open] = CAST(1 AS bit)", false),
            (x => x.Tag != null, "WHERE [t].[Tag] IS NOT NULL", false),
            (x => x.Tag == "urgent", "WHERE [t].[Tag] = N'urgent'", false),
            (x => x.State == TicketState.Closed, "WHERE [t].[State] = N'Closed'", false),
            (x => x.Rank > 3, "WHERE [t].[Rank] > 3", false),
            (x => !(x.Rank <= 3), "WHERE [t].[Rank] > 3", false),
            (x => !(x.Tag == null), "WHERE [t].[Tag] IS NOT NULL", false),
            (x => x.Open && x.Rank > 3, "WHERE [t].[Open] = CAST(1 AS bit) AND [t].[Rank] > 3", false),
            (x => x.Open && x.ClosedOn == null, "WHERE [t].[Open] = CAST(1 AS bit) AND [t].[ClosedOn] IS NULL", true),
        ];

        foreach (var (where, condition, carriesClosedOn) in conditions)
        {
            var (database, context) = Seeded(where, carriesClosedOn);
            using (database)
            using (context)
            {
                var set = context.Set<Ticket>();

                var query = set.Where(where).Select(x => new { x.QueueId, x.Title }).ToQueryString();
                StringAssert.Contains(query, condition);
                Assert.IsTrue(Reads(Plan(database, query), Served), query);
                Assert.AreEqual(50, set.Count(where), "The rows the index holds.");

                // The same condition in a query the server does not parameterize by itself.
                Assert.IsTrue(Reads(Plan(database, set.Where(where).Select(x => x.QueueId).Distinct().ToQueryString()), Served), condition);

                // The control: every row is asked for, and the index has 50 of them.
                Assert.IsFalse(Reads(Plan(database, set.Select(x => new { x.QueueId, x.Title }).ToQueryString()), Served), condition);
            }
        }
    }

    /// <summary>
    /// A record of the server's: a filter that tests a column for null serves a query only when
    /// the index carries that column, as a key or in <c>include:</c>. Without it the planner
    /// reads the table for the query that has the filter's own condition; with it, the index.
    /// The package's page says to carry the column. A test for not being null needs nothing.
    /// </summary>
    [TestMethod]
    public void A_filter_that_tests_for_null_serves_a_query_only_when_the_index_carries_the_column()
    {
        Expression<Func<Ticket, bool>> open = x => x.Open && x.ClosedOn == null;

        foreach (var carries in new[] { false, true })
        {
            var (database, context) = Seeded(open, carries);
            using (database)
            using (context)
            {
                var query = context.Set<Ticket>().Where(open).Select(x => new { x.QueueId, x.Title }).ToQueryString();

                Assert.AreEqual(carries, Reads(Plan(database, query), Served), $"carried: {carries}");
                Assert.IsTrue(Reads(Plan(database, query), carries ? Served : "PK_Tickets"));
            }
        }
    }

    /// <summary>
    /// A record of the server's: the index serves the query that has the value as a constant,
    /// which is how EF Core writes a value that stands in the lambda. A value from a variable
    /// reaches the server as a parameter, and the planner does not read the index for that
    /// query: the plan has to hold for every value of the parameter.
    /// </summary>
    [TestMethod]
    public void A_query_whose_value_is_a_parameter_is_not_served()
    {
        var (database, context) = Seeded(x => x.Rank > 3);
        using (database)
        using (context)
        {
            var set = context.Set<Ticket>();
            var rank = 3;

            var constant = set.Where(x => x.Rank > 3).Select(x => new { x.QueueId, x.Title }).ToQueryString();
            var parameter = set.Where(x => x.Rank > rank).Select(x => new { x.QueueId, x.Title }).ToQueryString();

            StringAssert.Contains(constant, "WHERE [t].[Rank] > 3");
            StringAssert.Contains(parameter, "WHERE [t].[Rank] > @rank");
            Assert.IsTrue(Reads(Plan(database, constant), Served));
            Assert.IsFalse(Reads(Plan(database, parameter), Served));
        }
    }

    // ── Behaviour ──

    /// <summary>
    /// What a unique index with a condition is for: among the rows the filter covers no two
    /// share the key, and the rows it leaves out are not compared. Nothing adds the filter
    /// (decided with #29): without one, SQL Server takes two nulls for the same value.
    /// </summary>
    [TestMethod]
    public void A_unique_filtered_index_holds_among_the_rows_it_covers_and_no_others()
    {
        static TicketDb Model(string connection, bool filtered) => Tickets.Declaring(
            ss => [filtered
                ? ss.Nonclustered(x => x.Tag, unique: true, where: x => x.Tag != null, name: "UX_tickets_tag")
                : ss.Nonclustered(x => x.Tag, unique: true, name: "UX_tickets_tag")],
            connection: connection);

        static int? Saved(TicketDb context, string? tag)
        {
            context.ChangeTracker.Clear();
            context.Set<Ticket>().Add(new Ticket { Tag = tag });
            try
            {
                context.SaveChanges();
                return null;
            }
            catch (DbUpdateException refused) when (refused.InnerException is SqlException sql)
            {
                return sql.Number;
            }
        }

        using (var database = With(connection => Model(connection, filtered: true)))
        using (var context = Model(database.ConnectionString, filtered: true))
        {
            Assert.IsNull(Saved(context, null));
            Assert.IsNull(Saved(context, null), "A second row without a tag is not compared.");
            Assert.IsNull(Saved(context, "a"));
            Assert.AreEqual(2601, Saved(context, "a"), "A second row with the tag is refused.");
        }

        // The control: without the filter, the second null is a duplicate.
        using (var database = With(connection => Model(connection, filtered: false)))
        using (var context = Model(database.ConnectionString, filtered: false))
        {
            Assert.IsNull(Saved(context, null));
            Assert.AreEqual(2601, Saved(context, null));
        }
    }

    // ── SqlServerImpact: the server's word for the filter's rows ──

    private const string Ranked = "IX_tickets_ranked";

    /// <summary>An index whose filter reads a column and nothing else of it, and one whose key the filter reads too.</summary>
    private static TicketDb Measured(string connection, Action<EntityTypeBuilder<Ticket>>? configure = null)
        => Tickets.Declaring(
            ss =>
            [
                ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null, include: [x => x.Title], name: FilterModels.TaggedName),
                ss.Nonclustered(x => x.Rank, where: x => x.Rank > 1, name: Ranked),
            ],
            configure,
            connection);

    private static void TakenAndTheIndexesAreTheOnesTheyWere(LiveDatabase database, string sql)
    {
        var (tagged, ranked) = (database.StorageOf(FilterModels.TaggedName), database.StorageOf(Ranked));

        CollectionAssert.AreEqual(Array.Empty<int>(), database.Messages(sql), sql);

        Assert.AreEqual(tagged, database.StorageOf(FilterModels.TaggedName), sql);
        Assert.AreEqual(ranked, database.StorageOf(Ranked), sql);
    }

    /// <summary>
    /// <c>ColumnRenamed</c>, read by the filter: <c>RebuildAround</c>. <c>sp_rename</c> is
    /// refused while a filter reads the column, also where the column is the index's key as
    /// well. The rename of a key and of a column the index carries is taken, and the index is
    /// the one it was: <c>Follows</c>.
    /// </summary>
    [TestMethod]
    public void A_renamed_column_is_refused_while_a_filter_reads_it()
    {
        using var database = With(connection => Measured(connection));

        // The third message is the procedure's caution that a rename can break a script.
        int[] refused = [.. Dependent, 15477];
        CollectionAssert.AreEqual(refused, database.Messages("EXEC sp_rename N'[Tickets].[Tag]', N'Label', 'COLUMN';"), "read by the filter alone");
        CollectionAssert.AreEqual(refused, database.Messages("EXEC sp_rename N'[Tickets].[Rank]', N'Level', 'COLUMN';"), "a key the filter reads too");
        CollectionAssert.AreEqual(Created(connection => Measured(connection)), database.Indexes(), "Neither rename happened.");

        TakenAndTheIndexesAreTheOnesTheyWere(database, "EXEC sp_rename N'[Tickets].[QueueId]', N'Queue', 'COLUMN';");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "EXEC sp_rename N'[Tickets].[Title]', N'Subject', 'COLUMN';");
    }

    /// <summary>
    /// <c>ColumnAltered</c>, read by the filter: <c>RebuildAround</c>, whatever was altered but
    /// a default. The server refuses every <c>ALTER COLUMN</c> of such a column: one that makes
    /// it required, one that lets it be null, which it takes under a key (issue 402), another
    /// type, a wider one, and the definition the column has already.
    /// </summary>
    [TestMethod]
    [DataRow("[Tag] nvarchar(40) NOT NULL", DisplayName = "required from now on")]
    [DataRow("[Tag] nvarchar(80) NULL", DisplayName = "a wider type")]
    [DataRow("[Tag] nvarchar(40) NULL", DisplayName = "the definition it has")]
    [DataRow("[Rank] int NULL", DisplayName = "may be null from now on")]
    [DataRow("[Rank] bigint NOT NULL", DisplayName = "another type")]
    public void Every_alteration_of_a_column_is_refused_while_a_filter_reads_it(string column)
    {
        using var database = With(connection => Measured(connection));

        // One 5074 for each way the index depends on the column, then the statement's own.
        var messages = database.Messages($"ALTER TABLE [Tickets] ALTER COLUMN {column};");
        CollectionAssert.AreEqual(Dependent, messages.Distinct().ToList(), string.Join(",", messages));
    }

    /// <summary>
    /// <c>ColumnAltered</c>, a default alone, read by the filter: <c>Unaffected</c>. A default
    /// is a constraint of its own, added and dropped while the filter reads the column, and the
    /// indexes are the ones they were. Issue 379 expected a rebuild; this is the server's word.
    /// </summary>
    [TestMethod]
    public void A_default_is_taken_on_a_column_a_filter_reads()
    {
        using var database = With(connection => Measured(connection));

        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER TABLE [Tickets] ADD CONSTRAINT [DF_Tickets_Tag] DEFAULT N'none' FOR [Tag];");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER TABLE [Tickets] DROP CONSTRAINT [DF_Tickets_Tag];");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER TABLE [Tickets] ADD CONSTRAINT [DF_Tickets_Rank] DEFAULT 0 FOR [Rank];");
    }

    /// <summary><c>ColumnDropped</c>, read by the filter: <c>RebuildAround</c>. The server refuses the drop while the index is there.</summary>
    [TestMethod]
    public void A_dropped_column_is_refused_while_a_filter_reads_it()
    {
        using var database = With(connection => Measured(connection));

        CollectionAssert.AreEqual(Dependent, database.Messages("ALTER TABLE [Tickets] DROP COLUMN [Tag];"));
    }

    /// <summary><c>TableRenamed</c> and <c>TableMoved</c>: <c>Follows</c>, with a filter as without one.</summary>
    [TestMethod]
    public void A_renamed_and_a_moved_table_carry_a_filtered_index_along()
    {
        using var database = With(connection => Measured(connection));
        database.Execute("CREATE SCHEMA [support];");

        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER SCHEMA [support] TRANSFER [dbo].[Tickets];");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "EXEC sp_rename N'[support].[Tickets]', N'Cases';");
        CollectionAssert.Contains(database.Indexes(), "support.Cases | IX_tickets_tagged | NONCLUSTERED (QueueId) INCLUDE (Title) WHERE ([Tag] IS NOT NULL)");
    }

    // ── Catalog equivalence: a migration leaves what EnsureCreated would have built ──

    /// <summary>Applies the first migration of one model and the migration to the other, and returns whether the index is still the one that was created.</summary>
    private static bool Migrates(Func<string, Action<EntityTypeBuilder<Ticket>>?, TicketDb> model, Action<EntityTypeBuilder<Ticket>>? from, Action<EntityTypeBuilder<Ticket>>? to, string index)
    {
        using var database = With(connection => model(connection, from));
        var storage = database.StorageOf(index);

        using (var source = model(database.ConnectionString, from))
        using (var target = model(database.ConnectionString, to))
            database.Apply(target, source.Relational());

        CollectionAssert.AreEqual(Created(connection => model(connection, to)), database.Indexes());
        return storage == database.StorageOf(index);
    }

    private static TicketDb TaggedModel(string connection, Action<EntityTypeBuilder<Ticket>>? configure)
        => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null, include: [x => x.Title], name: FilterModels.TaggedName)], configure, connection);

    private static TicketDb ScoredModel(string connection, Action<EntityTypeBuilder<Ticket>>? configure)
        => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Score > 5, name: FilterModels.TaggedName)], configure, connection);

    private static TicketDb ScoreKeyModel(string connection, Action<EntityTypeBuilder<Ticket>>? configure)
        => Tickets.Declaring(ss => [ss.Nonclustered(x => x.Score, where: x => x.Score > 5, name: FilterModels.TaggedName)], configure, connection);

    private static TicketDb RankedModel(string connection, Action<EntityTypeBuilder<Ticket>>? configure)
        => Tickets.Declaring(ss => [ss.Nonclustered(x => x.Rank, where: x => x.Rank > 1, name: FilterModels.TaggedName)], configure, connection);

    private static TicketDb ByHandModel(string connection, Action<EntityTypeBuilder<Ticket>>? configure)
        => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} IN (1, 2)"), name: FilterModels.TaggedName)], configure, connection);

    /// <summary>
    /// Each migration of <c>SqlServerFilterMigrationTests</c> applied: the server takes it, and
    /// it leaves the indexes <c>EnsureCreated()</c> builds for the model it leads to. Where the
    /// table says the index stays, it is the one that was created, by its storage; where it
    /// says the index is rebuilt, it is another.
    /// </summary>
    [TestMethod]
    public void A_migration_over_what_a_filter_reads_leaves_what_EnsureCreated_builds()
    {
        // RebuildAround: the filter's column renamed, alone and as the key too.
        Assert.IsFalse(Migrates(TaggedModel, null, tickets => tickets.Property(x => x.Tag).HasColumnName("Label"), FilterModels.TaggedName));
        Assert.IsFalse(Migrates(RankedModel, null, tickets => tickets.Property(x => x.Rank).HasColumnName("Level"), FilterModels.TaggedName));

        // Follows: the key and the carried column renamed under a filter on another column.
        Assert.IsTrue(Migrates(TaggedModel, null, tickets => tickets.Property(x => x.QueueId).HasColumnName("Queue"), FilterModels.TaggedName));
        Assert.IsTrue(Migrates(TaggedModel, null, tickets => tickets.Property(x => x.Title).HasColumnName("Subject"), FilterModels.TaggedName));

        // RebuildAround: the filter's column altered, either way and to another type.
        Assert.IsFalse(Migrates(ScoredModel, null, tickets => tickets.Property(x => x.Score).IsRequired(), FilterModels.TaggedName));
        Assert.IsFalse(Migrates(ScoredModel, tickets => tickets.Property(x => x.Score).IsRequired(), null, FilterModels.TaggedName));
        Assert.IsFalse(Migrates(ScoredModel, null, tickets => tickets.Property(x => x.Score).HasColumnType("bigint"), FilterModels.TaggedName));

        // Unaffected: a default on the filter's column, added and taken away.
        Assert.IsTrue(Migrates(TaggedModel, null, tickets => tickets.Property(x => x.Tag).HasDefaultValue("none"), FilterModels.TaggedName));
        Assert.IsTrue(Migrates(TaggedModel, tickets => tickets.Property(x => x.Tag).HasDefaultValue("none"), null, FilterModels.TaggedName));

        // RebuildAround: the filter's column optional from now on, where it is the key as well,
        // which by itself would leave the index.
        Assert.IsFalse(Migrates(ScoreKeyModel, tickets => tickets.Property(x => x.Score).IsRequired(), null, FilterModels.TaggedName));

        // RebuildAround: a default whose constraint has a name, for which the provider writes an ALTER COLUMN.
        Assert.IsFalse(Migrates(TaggedModel, null, tickets => tickets.Property(x => x.Tag).HasDefaultValue("none", "DF_tickets_tag"), FilterModels.TaggedName));
        Assert.IsFalse(Migrates(TaggedModel, tickets => tickets.Property(x => x.Tag).HasDefaultValue("none", "DF_tickets_tag"), null, FilterModels.TaggedName));

        // Follows: the table moved to another schema.
        Assert.IsTrue(Migrates(TaggedModel, null, tickets => tickets.ToTable("Tickets", "support"), FilterModels.TaggedName));

        // SQL by hand: around a rename of the column it names by a path, and of one it does not name.
        Assert.IsFalse(Migrates(ByHandModel, null, tickets => tickets.Property(x => x.Rank).HasColumnName("Level"), FilterModels.TaggedName));
        Assert.IsFalse(Migrates(ByHandModel, null, tickets => tickets.Property(x => x.Tag).HasColumnName("Label"), FilterModels.TaggedName));
    }

    /// <summary>
    /// A filter by hand is taken to read every column, so the index is out of the way of a
    /// column that is dropped, and in a migration that renames or moves the table too (#516):
    /// the server takes each, it leaves what <c>EnsureCreated()</c> builds, and the index is
    /// another one by its storage. Before, the index followed the move and stayed where the
    /// drop alone rebuilt it, which is the first row.
    /// </summary>
    /// <remarks>
    /// The storage tells it for the move alone. EF Core renames a table's primary key with the
    /// table, as a key dropped and a key added, and the server builds a nonclustered index again
    /// by itself when the clustered key goes: the last row is another index either way, and is
    /// here for the catalog it leaves.
    /// </remarks>
    [TestMethod]
    public void A_migration_that_drops_a_column_beside_a_condition_by_hand_rebuilds_the_index_also_when_the_table_is_renamed_or_moved()
    {
        Assert.IsFalse(Migrates(ByHandModel, null, tickets => tickets.Ignore(x => x.Tag), FilterModels.TaggedName), "the control");
        Assert.IsFalse(Migrates(ByHandModel, null, tickets => tickets.ToTable("Tickets", "support").Ignore(x => x.Tag), FilterModels.TaggedName), "moved");
        Assert.IsFalse(Migrates(ByHandModel, null, tickets => tickets.ToTable("Cases").Ignore(x => x.Tag), FilterModels.TaggedName), "renamed");
    }

    /// <summary>
    /// A column the filter reads is dropped with the condition that read it, in one migration:
    /// the index is out of the way before the column goes.
    /// </summary>
    [TestMethod]
    public void A_migration_that_drops_the_filters_column_applies()
    {
        using var database = With(connection => TaggedModel(connection, null));

        using (var source = TaggedModel(database.ConnectionString, null))
        using (var target = Tickets.Declaring(
                   ss => [ss.Nonclustered(x => x.QueueId, include: [x => x.Title], name: FilterModels.TaggedName)],
                   tickets => tickets.Ignore(x => x.Tag),
                   database.ConnectionString))
            database.Apply(target, source.Relational());

        CollectionAssert.AreEqual(new[] { "dbo.Tickets | IX_tickets_tagged | NONCLUSTERED (QueueId) INCLUDE (Title)", KeyOfTheTable }, database.Indexes());
    }

    /// <summary>
    /// The model a snapshot holds is the model's own: a migration from the compiled snapshot of
    /// a model with a filtered index to a model that changes the filter leaves what
    /// <c>EnsureCreated()</c> builds.
    /// </summary>
    [TestMethod]
    public void A_migration_from_the_snapshot_leaves_what_EnsureCreated_builds()
    {
        using var database = With(connection => TaggedModel(connection, null));

        using (var source = TaggedModel(database.ConnectionString, null))
        using (var same = TaggedModel(database.ConnectionString, null))
        using (var target = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null && x.Open, include: [x => x.Title], name: FilterModels.TaggedName)], connection: database.ConnectionString))
        {
            Assert.IsEmpty(same.GetService<IMigrationsModelDiffer>().GetDifferences(source.Snapshot(), same.Relational()));
            database.Apply(target, source.Snapshot());
        }

        CollectionAssert.AreEqual(
            new[] { "dbo.Tickets | IX_tickets_tagged | NONCLUSTERED (QueueId) INCLUDE (Title) WHERE ([Tag] IS NOT NULL AND [Open]=CONVERT([bit],(1)))", KeyOfTheTable },
            database.Indexes());
    }
}
