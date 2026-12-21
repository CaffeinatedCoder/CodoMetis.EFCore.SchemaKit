using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Integration;

/// <summary>
/// A trigger with a body of several lines on SQL Server 2022, created by a contributor written
/// against the public contract alone (issue 156). <c>CREATE TRIGGER</c> has to begin its batch,
/// so it stands inside <c>EXEC</c>, as one string constant the dialect writes; the three ways a
/// migration is applied are the migrations script, the idempotent script applied twice, and the
/// migrator's commands, which is what a bundle runs, twice.
/// </summary>
/// <remarks>
/// Spike D's consumer <c>sqlserver-trigger-exec-raw</c> measured this form with the constant
/// written by hand; this is the contract's. What spike D also found is not held here: a trigger
/// created through <c>sqlcmd</c> without <c>-I</c> keeps <c>QUOTED_IDENTIFIER</c> off with it
/// (<c>sys.sql_modules.uses_quoted_identifier</c>), and SqlClient, as these tests and a bundle
/// run it, has it on.
/// </remarks>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerTriggerLiveTests
{
    public enum Path
    {
        TheMigrationsScript,
        TheIdempotentScriptTwice,
        TheMigratorsCommandsTwice,
    }

    private static void Apply(SqlServerDatabase database, Path path)
    {
        switch (path)
        {
            case Path.TheMigrationsScript:
                database.ExecuteScript(Guarded.Script());
                break;

            case Path.TheIdempotentScriptTwice:
                var script = Guarded.Script(MigrationsSqlGenerationOptions.Idempotent);
                database.ExecuteScript(script);
                database.ExecuteScript(script);
                break;

            case Path.TheMigratorsCommandsTwice:
                using (var context = Guarded.Of(database.ConnectionString))
                {
                    context.Database.Migrate();
                    context.Database.Migrate();
                }

                break;
        }
    }

    private static void IsTheTriggerThatWasDeclared(SqlServerDatabase database)
    {
        // The name with its quote, as it was declared: a quote of the name that ended the
        // constant would have been another statement, or none.
        CollectionAssert.AreEqual(
            new[] { "Customers | TR_customer's_guard | 0" },
            database.Column("SELECT OBJECT_NAME(parent_id) + ' | ' + name + ' | ' + CAST(is_disabled AS nvarchar(1)) FROM sys.triggers"));

        // The body has its lines, as the statement had them. An idempotent script indents each
        // of them (The_idempotent_script_indents_the_lines_inside_the_constant), which is
        // whitespace between the words, so they are compared without it. Created as the statement
        // it is, by commands, the module keeps the statement's terminator and the line break
        // behind it, which inside EXEC is no part of the statement.
        var body = database.Column($"SELECT OBJECT_DEFINITION(OBJECT_ID(N'[{Guards.Name.Replace("'", "''", StringComparison.Ordinal)}]'))").Single();
        CollectionAssert.AreEqual(
            new[]
            {
                "CREATE TRIGGER [TR_customer's_guard] ON [Customers] AFTER INSERT, UPDATE AS",
                "BEGIN",
                "SET NOCOUNT ON;",
                "IF EXISTS (SELECT 1 FROM inserted WHERE [Name] = N'blocked')",
                "THROW 50000, N'it''s refused', 1;",
                "END",
            },
            body.ReplaceLineEndings("\n").TrimEnd().TrimEnd(';').Split('\n').Select(line => line.Trim()).ToArray(),
            body);

        CollectionAssert.AreEqual(
            new[] { Guarded.Customers, Guarded.Guard },
            database.Column("SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId"));

        // What it does: a row that holds the value is refused with the message, a quote and all,
        // and another is taken.
        database.Execute("INSERT INTO Customers (Name) VALUES (N'fine')");
        var refused = Assert.ThrowsExactly<SqlException>(() => database.Execute($"INSERT INTO Customers (Name) VALUES (N'{Guards.Refused}')"));
        Assert.AreEqual(50000, refused.Number, refused.Message);
        Assert.AreEqual(Guards.Message, refused.Errors[0].Message);
        Assert.AreEqual(50000, Assert.ThrowsExactly<SqlException>(() => database.Execute($"UPDATE Customers SET Name = N'{Guards.Refused}'")).Number);
        CollectionAssert.AreEqual(new[] { "fine" }, database.Column("SELECT Name FROM Customers"));
    }

    /// <summary>The trigger as the contributor writes it, on every path.</summary>
    [TestMethod]
    [DataRow(Path.TheMigrationsScript, DisplayName = "the migrations script")]
    [DataRow(Path.TheIdempotentScriptTwice, DisplayName = "the idempotent script, twice")]
    [DataRow(Path.TheMigratorsCommandsTwice, DisplayName = "the migrator's commands, twice")]
    public void A_trigger_written_as_one_constant_applies(Path path)
    {
        using var database = new SqlServerDatabase();

        Apply(database, path);

        IsTheTriggerThatWasDeclared(database);
    }

    /// <summary>
    /// The control: the same statement through the provider's literal, which is a <c>CONCAT</c>
    /// for a text with line breaks, and <c>EXEC</c> takes a constant or a variable alone
    /// (Msg 102). On every path, the commands too: nothing of the trigger's migration is applied.
    /// </summary>
    [TestMethod]
    [DataRow(Path.TheMigrationsScript, DisplayName = "the migrations script")]
    [DataRow(Path.TheIdempotentScriptTwice, DisplayName = "the idempotent script")]
    [DataRow(Path.TheMigratorsCommandsTwice, DisplayName = "the migrator's commands")]
    public void Through_the_providers_literal_the_statement_is_refused(Path path)
    {
        Guarded.Written = TriggerWritten.ThroughTheLiteral;
        try
        {
            using var database = new SqlServerDatabase();

            var refused = Assert.ThrowsExactly<SqlException>(() => Apply(database, path));

            Assert.AreEqual(102, refused.Number, refused.Message);
            Assert.AreEqual(0, database.Column("SELECT name FROM sys.triggers").Count);
            CollectionAssert.AreEqual(new[] { Guarded.Customers }, database.Column("SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId"));
        }
        finally
        {
            Guarded.Written = TriggerWritten.AsOneConstant;
        }
    }

    /// <summary>
    /// Why the statement is inside <c>EXEC</c>, as spike D found it: as the statement it is,
    /// <c>CREATE TRIGGER</c> has to begin its batch (Msg 111) and cannot stand inside the
    /// idempotent script's <c>IF … BEGIN … END</c> (Msg 156). The commands send it by itself,
    /// and it applies there.
    /// </summary>
    [TestMethod]
    [DataRow(Path.TheMigrationsScript, 111, DisplayName = "the migrations script")]
    [DataRow(Path.TheIdempotentScriptTwice, 156, DisplayName = "the idempotent script")]
    [DataRow(Path.TheMigratorsCommandsTwice, 0, DisplayName = "the migrator's commands")]
    public void As_the_statement_it_is_the_trigger_fails_both_scripts(Path path, int number)
    {
        Guarded.Written = TriggerWritten.AsAPlainStatement;
        try
        {
            using var database = new SqlServerDatabase();

            if (number == 0)
            {
                Apply(database, path);
                IsTheTriggerThatWasDeclared(database);
                return;
            }

            var refused = Assert.ThrowsExactly<SqlException>(() => Apply(database, path));
            Assert.AreEqual(number, refused.Number, refused.Message);
            Assert.AreEqual(0, database.Column("SELECT name FROM sys.triggers").Count);
        }
        finally
        {
            Guarded.Written = TriggerWritten.AsOneConstant;
        }
    }

    /// <summary>
    /// A constant longer than 4000 characters, more than an <c>nvarchar</c> of a length holds:
    /// the server types it as <c>nvarchar(max)</c>, and runs the whole of it, by commands and
    /// from a script.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "by commands")]
    [DataRow(true, DisplayName = "from a script")]
    public void A_constant_longer_than_4000_characters_is_run_whole(bool script)
    {
        using var database = new SqlServerDatabase();
        database.Create<Guards.Bare>();

        using var context = Contexts.SqlServer<Guards.GuardedAtLength>(database.ConnectionString);
        using var from = Contexts.SqlServer<Guards.Bare>();
        var operations = from.DiffTo(context);
        var statement = operations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>().Single().Sql;
        Assert.IsGreaterThan(4500, statement.Length);
        StringAssert.StartsWith(statement, "EXEC(N'CREATE TRIGGER");
        Assert.IsFalse(statement.Contains("CONCAT(", StringComparison.Ordinal), statement[..200]);

        var model = context.GetService<IDesignTimeModel>().Model;
        var generator = context.GetService<IMigrationsSqlGenerator>();
        if (script)
        {
            database.ExecuteScript(string.Join("GO\n", generator.Generate(operations, model, MigrationsSqlGenerationOptions.Script).Select(command => command.CommandText + "\n")));
        }
        else
        {
            context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(generator.Generate(operations, model), context.GetService<IRelationalConnection>());
        }

        database.Execute("INSERT INTO Customers (Name) VALUES (N'blocked')");
        var refused = Assert.ThrowsExactly<SqlException>(() => database.Execute($"INSERT INTO Customers (Name) VALUES (N'{Guards.GuardedAtLength.Long}')"));
        Assert.AreEqual(50000, refused.Number, refused.Message);
    }
}
