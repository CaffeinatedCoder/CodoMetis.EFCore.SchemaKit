using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// What a migration holds for a trigger on SQL Server, without a server (issue 156): a statement
/// of several lines inside <c>EXEC</c>, as one constant the dialect writes. Whether the server
/// takes it is <see cref="Integration.SqlServerTriggerLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerTriggerTests
{
    /// <summary>
    /// The statement as the probe's dialect writes it: the name's quote, which a delimited name
    /// keeps as it is, doubled once in the constant; the message's, doubled by the literal, twice.
    /// </summary>
    private const string Create =
        "EXEC(N'CREATE TRIGGER [TR_customer''s_guard] ON [Customers] AFTER INSERT, UPDATE AS\n" +
        "BEGIN\n" +
        "    SET NOCOUNT ON;\n" +
        "    IF EXISTS (SELECT 1 FROM inserted WHERE [Name] = N''blocked'')\n" +
        "        THROW 50000, N''it''''s refused'', 1;\n" +
        "END');";

    private static IReadOnlyList<MigrationOperation> Diff<TFrom, TTo>(TriggerWritten written = TriggerWritten.AsOneConstant, bool dialect = true)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Contexts.SqlServer<TFrom>(dialect: dialect);
        using var to = Contexts.SqlServer<TTo>(dialect: dialect);
        to.Contributor<ProbeTriggerContributor>().Written = written;
        return from.DiffTo(to);
    }

    [TestMethod]
    public void The_trigger_is_created_inside_EXEC_as_one_constant_with_its_line_breaks()
    {
        CollectionAssert.AreEqual(new[] { Create }, Diff<Guards.Bare, Guards.Guarded>().Shape());
        CollectionAssert.AreEqual(new[] { "DROP TRIGGER [TR_customer's_guard];" }, Diff<Guards.Guarded, Guards.Bare>().Shape());
    }

    /// <summary>
    /// The control: the provider's literal of a text with line breaks is a <c>CONCAT</c>, which
    /// <c>EXEC</c> refuses (Msg 102, <c>SqlServerTriggerLiveTests</c>). That was the only way to
    /// a constant before the contract had one.
    /// </summary>
    [TestMethod]
    public void Through_the_providers_literal_the_statement_is_a_CONCAT()
        => StringAssert.StartsWith(Diff<Guards.Bare, Guards.Guarded>(TriggerWritten.ThroughTheLiteral).Shape().Single(), "EXEC(CONCAT(");

    /// <summary>
    /// What the trigger reads is the column its body names, in a condition: the descriptor's
    /// dependencies are the column's, whatever the statement is written as.
    /// </summary>
    [TestMethod]
    public void The_trigger_reads_its_column()
    {
        using var to = Contexts.SqlServer<Guards.Guarded>();
        _ = to.FirstMigration();

        var column = Assert.IsInstanceOfType<Dependency.Column>(to.Contributor<ProbeTriggerContributor>().Resolved.Last().Dependencies.Single());
        Assert.AreEqual("Customers", column.Table.Name.Name);
        Assert.AreEqual("Name", column.Name.Name);
        Assert.AreEqual(ColumnRole.Condition, column.Role);
    }

    /// <summary>
    /// A provider without a package has no constant: the kernel's own dialect refuses where the
    /// migration is scaffolded, since nobody said how its database reads one.
    /// </summary>
    [TestMethod]
    public void The_kernels_own_dialect_refuses_the_constant_at_the_diff()
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<Guards.Bare, Guards.Guarded>(dialect: false));
        StringAssert.Contains(refused.Message, "No SchemaKit package for this provider says how its database reads a statement written as a string constant");
    }

    /// <summary>
    /// The constant reaches the database as it was written, by the migrator's commands and in a
    /// script: EF Core's generator cuts a migration's text into batches at a line that is
    /// <c>GO</c> outside a string, and takes a backslash out with the line break behind it, by
    /// commands. Neither is in the constant, so each way hands it on whole.
    /// </summary>
    [TestMethod]
    [DataRow(MigrationsSqlGenerationOptions.Default, DisplayName = "by commands")]
    [DataRow(MigrationsSqlGenerationOptions.Script, DisplayName = "in a script")]
    [DataRow(MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent, DisplayName = "in an idempotent script")]
    public void EF_Cores_generator_hands_the_constant_on_whole(MigrationsSqlGenerationOptions options)
    {
        using var to = Contexts.SqlServer<Guards.Guarded>();
        var commands = to.GetService<IMigrationsSqlGenerator>().Generate(Diff<Guards.Bare, Guards.Guarded>(), to.GetService<IDesignTimeModel>().Model, options);

        var command = commands.Single(c => c.CommandText.Contains("CREATE TRIGGER", StringComparison.Ordinal)).CommandText;
        StringAssert.Contains(command.ReplaceLineEndings("\n"), Create);
    }

    /// <summary>
    /// What a constant of SQL Server's cannot carry as it is, the probe's dialect says and writes
    /// all the same, as the SQL Server package's does: a backslash at the end of a line, which the
    /// server and EF Core's generator take out with the line break, and a line that is <c>GO</c>,
    /// at which a script is cut into batches.
    /// </summary>
    [TestMethod]
    public void A_dialect_of_ones_own_writes_a_statement_as_one_constant()
    {
        using var context = Contexts.SqlServer<Guards.Bare>();
        var dialect = context.GetService<ISchemaDialect>();

        Assert.AreEqual("N'SELECT N''it''''s''\nAS x'", dialect.StatementConstant("SELECT N'it''s'\nAS x"));
        Assert.AreEqual("N'SELECT 1\nGOTO x'", dialect.StatementConstant("SELECT 1\nGOTO x"));
        Assert.IsNull(dialect.AgainstAConstant("SELECT 1\nGOTO x"));
        foreach (var text in new[] { "SELECT 1 \\\nAS x", "SELECT 1\nGO\nSELECT 2", "SELECT 1\n  go 2\nSELECT 2" })
        {
            Assert.AreEqual($"N'{text}'", dialect.StatementConstant(text));
            Assert.AreEqual("PROBE1002", dialect.AgainstAConstant(text)?.Id);
        }
    }

    /// <summary>
    /// So the context's own model is refused with the finding of the package, wherever it stands in
    /// a diff, and a snapshot that holds such a filter is left and gone back to (issue 545).
    /// </summary>
    [TestMethod]
    public void A_finding_of_ones_own_dialect_refuses_the_own_model_and_no_snapshot()
    {
        using var own = Contexts.SqlServer<Sales.FilteredByATextNoConstantCarries>();
        using var bare = Contexts.SqlServer<Sales.Bare>();
        var differ = own.GetService<IMigrationsModelDiffer>();

        foreach (var ask in new Func<object>[] { () => differ.GetDifferences(bare.Relational(), own.Relational()), () => differ.GetDifferences(own.Relational(), bare.Relational()) })
        {
            // Said of the index whose statement it is, which the dialect that made it does not know (issue 652).
            var finding = (ProbeTextNotCarried)Assert.ThrowsExactly<SchemaValidationException>(ask).Diagnostics.Single();
            Assert.AreEqual(("PROBE1002", "Orders", "Probe.SqlServerIndex nonclustered 'IX_batch' on CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness.Order"), (finding.Id, finding.Table, finding.Index));
        }

        // Written by EF Core's snapshot generator alone: its scaffolder asks the differ, which refuses.
        var snapshot = bare.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Written(own).Model, designTime: true, validationLogger: null).GetRelationalModel();
        var leaving = bare.GetService<IMigrationsModelDiffer>();
        StringAssert.StartsWith(leaving.GetDifferences(snapshot, bare.Relational()).Shape().Single(), "DROP INDEX [IX_batch] ON ");
        StringAssert.Contains(leaving.GetDifferences(bare.Relational(), snapshot).Shape().Single(), "/*\nGO\n*/");
    }

    /// <summary>
    /// What the idempotent script does to the constant: it writes every line of a migration's
    /// statement inside its <c>IF NOT EXISTS (…) BEGIN … END</c>, indented, and the lines inside
    /// the constant with them. Between the words of a statement that is whitespace, and the
    /// trigger is the one declared (<c>SqlServerTriggerLiveTests</c>); inside a string it would
    /// be another value, which is one reason SQL Server's dialect refuses a line break there. A
    /// record of EF Core's.
    /// </summary>
    [TestMethod]
    public void The_idempotent_script_indents_the_lines_inside_the_constant()
    {
        var script = Guarded.Script(MigrationsSqlGenerationOptions.Idempotent).ReplaceLineEndings("\n");

        StringAssert.Contains(script, "EXEC(N'CREATE TRIGGER [TR_customer''s_guard] ON [Customers] AFTER INSERT, UPDATE AS\n    BEGIN\n        SET NOCOUNT ON;\n");
        StringAssert.Contains(Guarded.Script().ReplaceLineEndings("\n"), "AFTER INSERT, UPDATE AS\nBEGIN\n    SET NOCOUNT ON;\n");
    }
}
