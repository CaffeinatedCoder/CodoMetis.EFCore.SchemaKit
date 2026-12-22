using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A line break inside something a declared object's statement quotes is refused at the diff, as
/// <c>SK4001</c> (#514). EF Core's idempotent script indents every line of a statement, and
/// PostgreSQL keeps a quoted text as it was sent: that script built a unique index that covered
/// no row it was declared for, and a delete guard that stopped nothing. What the server makes of
/// each form is <see cref="Integration.LineBreakLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LineBreakTests
{
    private const string OnGrants = "RoleGrant";

    /// <summary>The model is refused alike as the target of Up and as the source of Down, and by the verifier, which opens no connection for it.</summary>
    private static SchemaValidationException RefusedEverywhere<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        using var bare = Contexts.Of<LineBreakModels.Bare>();
        var differ = context.GetService<IMigrationsModelDiffer>();

        var up = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(bare.Relational(), context.Relational()));
        var down = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(context.Relational(), bare.Relational()));
        Assert.AreEqual(up.Message, down.Message);

        var verified = Assert.ThrowsExactly<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult());
        Assert.AreEqual(up.Message, verified.Message);
        return up;
    }

    private static List<LineBreakInQuotes> Findings<TModel>() where TModel : ITestModel
        => [.. RefusedEverywhere<TModel>().Diagnostics.Select(finding => Assert.IsInstanceOfType<LineBreakInQuotes>(finding))];

    /// <summary>The issue's two declarations, with an exclusion constraint and an expression: every object in one exception.</summary>
    [TestMethod]
    public void A_text_of_several_lines_is_refused_in_every_kind_of_object_at_once()
    {
        var findings = Findings<LineBreakModels.Scenario>();

        CollectionAssert.AreEquivalent(
            new[] { "ux_two_lines condition", "ex_two_lines condition", "rc_two_lines condition", "ix_two_lines key" },
            findings.Select(finding => $"{System.Text.RegularExpressions.Regex.Match(finding.Object, "'(.*)'").Groups[1].Value} {finding.Part}").ToList());
        foreach (var finding in findings)
        {
            Assert.AreEqual("role_grants", finding.Table);
            Assert.AreEqual(@"'first line\nsecond line'", finding.Quoted);
            StringAssert.Contains(finding.Object, OnGrants);
            StringAssert.Contains(finding.WayOut, @"E'first line\nsecond line'");
        }
    }

    /// <summary>The id, the kind's name, the names of its details and its message are permanent once they ship.</summary>
    [TestMethod]
    public void The_finding_is_held_verbatim()
    {
        var finding = Findings<LineBreakModels.Scenario>().Single(finding => finding.Object.Contains("ux_two_lines", StringComparison.Ordinal));

        Assert.AreEqual("SK4001", finding.Id);
        const string wayOut = @"Write this text as E'first line\nsecond line', which is the same text without a line break in the statement, "
                              + @"as SQL of your own: Sql.Raw<bool>(""{Property} = E'…'""), with each backslash doubled in a C# string.";
        CollectionAssert.AreEqual(
            new Dictionary<string, string>
            {
                ["table"] = "role_grants",
                ["object"] = "Pg.Index btree 'ux_two_lines' on RoleGrant",
                ["part"] = "condition",
                ["quoted"] = @"'first line\nsecond line'",
                ["wayOut"] = wayOut,
            }.ToList(),
            finding.Details.ToList());
        Assert.AreEqual(
            @"SK4001: Pg.Index btree 'ux_two_lines' on RoleGrant on the table 'role_grants' has a line break inside a quote, in its condition: "
            + @"'first line\nsecond line'. An idempotent script indents every line of a statement, inside a quote too, and would build "
            + "another object than your model declares. " + wayOut,
            finding.Message);
    }

    /// <summary>Every form PostgreSQL quotes a text in, each named with the text on one line and, where the scan can say it, the escape string that is the same text.</summary>
    [TestMethod]
    public void Every_quoted_form_with_a_line_break_in_it_is_refused()
    {
        var findings = Findings<LineBreakModels.RefusedForms>().ToDictionary(finding => LineBreakModels.Refused.Single(form => finding.Object.Contains($"'ix_{form.Name}'", StringComparison.Ordinal)));

        Assert.HasCount(LineBreakModels.Refused.Length, findings);
        foreach (var (form, finding) in findings)
        {
            Assert.AreEqual(form.Quoted, finding.Quoted, form.Name);
            StringAssert.Contains(finding.WayOut, form.EscapeString is { } text ? $"Write this text as {text}, " : "Write that SQL on one line", form.Name);
        }
    }

    /// <summary>A line break between two words, at the end of a comment, inside one or between two parts of a literal is only blank space.</summary>
    [TestMethod]
    public void A_line_break_outside_every_quote_is_not_refused()
    {
        var statements = Contexts.Diff<LineBreakModels.Bare, LineBreakModels.LetThroughForms>().Sql();

        Assert.HasCount(LineBreakModels.LetThrough.Length, statements);
        foreach (var form in LineBreakModels.LetThrough)
            Assert.IsTrue(statements.Any(statement => statement.EndsWith($"WHERE {form.Sql};", StringComparison.Ordinal)), form.Name);
        Assert.IsNotEmpty(Contexts.Diff<LineBreakModels.LetThroughForms, LineBreakModels.Bare>());
    }

    /// <summary>
    /// What the scan does not read is refused where a line break follows: a quote that is never
    /// closed. Without a line break behind it it is the server's to judge.
    /// </summary>
    [TestMethod]
    [DataRow("a = 'it\\'s\nc'\n", "'\n", DisplayName = "A quote behind a backslash, which ends the literal")]
    [DataRow("a = 'x\nb", "'x\nb", DisplayName = "A literal without an end")]
    [DataRow("a = \"x\nb", "\"x\nb", DisplayName = "A name without an end")]
    [DataRow("a = $t$x\nb$u$", "$t$x\nb$u$", DisplayName = "A dollar quote without an end")]
    public void What_the_scan_does_not_read_is_refused_where_a_line_break_follows(string sql, string rest)
    {
        var quote = PgLineBreaks.In(sql).Single();
        Assert.AreEqual((PgLineBreaks.QuoteKind.NotRead, rest, null), (quote.Kind, quote.Text, quote.AsEscapeString));

        Assert.IsEmpty(PgLineBreaks.In("1 = 1\nAND " + sql.Replace("\n", " ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The statement of a migration that exists is written with no line break inside a quote and
    /// says what it said (#539): a literal as an escape string, all parts of one that goes on
    /// behind a line break as one, a name with code points. What the scan does not read stays, and so
    /// does a statement without such a break. The server's word is <c>LineBreakLiveTests</c>'.
    /// </summary>
    [TestMethod]
    [DataRow("a = 'x\ny' AND b = 'x\r\ny'", "a = E'x\\ny' AND b = E'x\\r\\ny'")]
    [DataRow("a = 'x'\n  'y\nz' -- it's\n AND b", "a = E'xy\\nz' -- it's\n AND b", DisplayName = "Parts of a literal, the break in the second")]
    [DataRow("a = 'x\ny' -- c\n'z\n\\q' OR b", "a = E'x\\nyz\\n\\\\q' OR b", DisplayName = "In both, a comment between them")]
    [DataRow("a = $t$x\ny$t$", "a = E'x\\ny'")]
    [DataRow("a = U&'\\0061\nb'", "a = U&'\\0061\\000Ab'")]
    [DataRow("a = U&'!0061\nb' UESCAPE '!'", "a = U&'!0061\nb' UESCAPE '!'", DisplayName = "An escape character of its own")]
    [DataRow("\"a\nb\" = \"c\\d\r\"", "U&\"a\\000Ab\" = U&\"c\\\\d\\000D\"")]
    [DataRow("U&\"\\0061\nb\" = 1", "U&\"\\0061\\000Ab\" = 1")]
    [DataRow("a = 'x' -- it's\nAND b = 'y'\n'z' /* \n */", "a = 'x' -- it's\nAND b = 'y'\n'z' /* \n */", DisplayName = "No break inside a quote")]
    [DataRow("a = 'c:\\'\nAND b = 'x\ny'", "a = 'c:\\'\nAND b = E'x\\ny'", DisplayName = "Behind a quote behind a backslash")]
    [DataRow("a = N'x\ny'", "a = N'x\ny'", DisplayName = "A national literal")]
    [DataRow("a = 'x\ny", "a = 'x\ny", DisplayName = "One without an end")]
    public void A_statement_that_exists_is_written_with_no_line_break_in_a_quote(string sql, string written)
        => Assert.AreEqual(written, PgLineBreaks.Carried(sql));

    /// <summary>A dollar sign inside a word, a name with a quote in it, two backslashes ahead of a quote: read as the server reads each.</summary>
    [TestMethod]
    [DataRow("a$b$ = 1\nAND c$b$ = 2")]
    [DataRow("é$b$ = 1\nAND c$b$ = 2")]
    [DataRow("\"it's\" = 1\nAND \"it's\" = 2")]
    [DataRow("\"a\"\"'\" = 1\nAND b = 2")]
    [DataRow("a = 'c:\\\\'\nAND b = 2")]
    [DataRow("a = 'c:\\'\nAND b = 2")]
    [DataRow("a = E'\\\\'\nAND b = 2")]
    [DataRow("a = $1\nAND b = $2")]
    [DataRow("a - -1 / 2 * 3\n> 1")]
    [DataRow("a = $x$'$x$\nAND b = $x$'$x$")]
    public void What_only_looks_like_a_quote_is_read_as_the_server_reads_it(string sql) => Assert.IsEmpty(PgLineBreaks.In(sql));

    /// <summary>
    /// The line break the kernel writes behind a comment (#546) is in no quote, and not the
    /// consumer's to take out. A <c>--</c> in a path that ends with a backslash is no comment, and
    /// the kernel, which has no lexer, ends it all the same.
    /// </summary>
    [TestMethod]
    public void The_line_break_the_kernel_writes_is_no_finding()
        => CollectionAssert.AreEqual(
            new[] { "CREATE INDEX ix ON role_grants (\"GranteeId\") WHERE (\"RoleId\" > 1 AND (\"Note\" <> 'c:\\old--x\\' \n));" },
            Contexts.Diff<LineBreakModels.Bare, LineBreakModels.PathWithTwoHyphens>().Sql());

    /// <summary>Two texts of one condition are two findings, and one written twice is one.</summary>
    [TestMethod]
    public void Each_text_of_a_condition_is_found()
        => CollectionAssert.AreEqual(new[] { "'a\nb'", "\"c\nd\"", "'a\nb'" }, PgLineBreaks.In("x = 'a\nb' OR \"c\nd\" = 'a\nb'").Select(quote => quote.Text).ToList());

    /// <summary>
    /// A name is refused as a text is, once for an object however often its statement has it, and
    /// a default name, which is made of the table's and the columns', is no finding of its own.
    /// </summary>
    [TestMethod]
    public void A_line_break_in_a_name_is_refused_once_for_each_object()
    {
        var findings = Findings<LineBreakModels.Names>();
        List<string> Of(string start) => [.. findings.Where(finding => finding.Object.StartsWith(start, StringComparison.Ordinal)).Select(finding => $"{finding.Part}: {finding.Quoted}")];

        string[] table = [@"table: ""role\ngrants""", @"table's schema: ""the\r\nschema"""];
        CollectionAssert.AreEquivalent(
            (string[])
            [
                @"name: ""ix\nname""", .. table, @"key: ""no\nte""", @"collation: ""col\nlation""", @"collation's schema: ""col\nschema""",
                @"operator class: ""op\nclass""", @"operator class's schema: ""op\nschema""",
            ],
            Of(@"Pg.Index btree 'the\r\nschema.ix\nname'"));
        CollectionAssert.AreEquivalent((string[])[@"name: ""ex\nname""", .. table], Of("Pg.Exclusion"));
        CollectionAssert.AreEquivalent((string[])[@"name: ""rc\nname""", .. table, @"function's schema: ""fn\nschema"""], Of("Pg.RowConstraint"));
        Assert.HasCount(8 + 3 + 4 + table.Length, findings, "the index without a name has its table's two");
        foreach (var finding in findings)
        {
            Assert.AreEqual(@"the\r\nschema.role\ngrants", finding.Table);
            StringAssert.StartsWith(finding.WayOut, "Give it a name without a line break");
            Assert.IsFalse(finding.Message.Contains('\n', StringComparison.Ordinal), finding.Message);
        }
    }

    /// <summary>The dialect writes a JSON name as a literal, one step down and in a path of several.</summary>
    [TestMethod]
    public void A_line_break_in_a_JSON_name_is_refused()
        => CollectionAssert.AreEqual(
            new[] { @"ix_nick key 'ni\nck'", @"ix_city condition 'ci\nty'" }.Order().ToList(),
            Findings<LineBreakModels.JsonNames>()
                .Select(finding => $"{System.Text.RegularExpressions.Regex.Match(finding.Object, "'(.*)'").Groups[1].Value} {finding.Part} {finding.Quoted}").Order().ToList());

    /// <summary>
    /// A snapshot that holds such objects, as <c>preview.7</c> scaffolded one, is read on either
    /// side of a diff, and Down writes what it wrote before: refused there, the migration that
    /// takes the objects out could not be scaffolded (#511).
    /// </summary>
    [TestMethod]
    public void A_snapshot_that_holds_one_is_read_both_ways()
    {
        const string text = "'first line\nsecond line'";
        string[] create =
        [
            $"""CREATE UNIQUE INDEX ux_two_lines ON role_grants ("GranteeId") WHERE "Note" = {text};""",
            $"""CREATE INDEX ix_two_lines ON role_grants ((replace("Note", {text}, 'x')));""",
            $"""ALTER TABLE role_grants ADD CONSTRAINT ex_two_lines EXCLUDE USING gist ("Period" WITH &&) WHERE ("Note" = {text});""",
            $"""CREATE TRIGGER rc_two_lines BEFORE DELETE ON role_grants FOR EACH ROW WHEN (OLD."Note" = {text}) EXECUTE FUNCTION public.codometis_row_constraint();""",
        ];
        string[] drop =
        [
            "DROP TRIGGER rc_two_lines ON role_grants;", "ALTER TABLE role_grants DROP CONSTRAINT ex_two_lines;",
            "DROP INDEX ux_two_lines;", "DROP INDEX ix_two_lines;",
        ];
        var snapshot = LineBreakModels.WrittenSnapshot<LineBreakModels.Scenario>().GetRelationalModel();

        // Taken out of the model.
        using (var bare = Contexts.Of<LineBreakModels.Bare>())
        {
            var differ = bare.GetService<IMigrationsModelDiffer>();
            CollectionAssert.AreEquivalent(drop, differ.GetDifferences(snapshot, bare.Relational()).Sql());
            CollectionAssert.AreEquivalent(create, differ.GetDifferences(bare.Relational(), snapshot).Sql());
        }

        // Written as the finding says: each object is dropped and created again, which is what
        // puts one right that the idempotent script built.
        using var now = Contexts.Of<LineBreakModels.ScenarioAsEscapeStrings>();
        var repair = now.GetService<IMigrationsModelDiffer>();
        CollectionAssert.AreEquivalent(
            drop.Concat(create.Select(statement => statement.Replace(text, @"E'first line\nsecond line'", StringComparison.Ordinal))).ToList(),
            repair.GetDifferences(snapshot, now.Relational()).Sql());
        CollectionAssert.AreEquivalent(drop.Concat(create).ToList(), repair.GetDifferences(now.Relational(), snapshot).Sql());
    }
}
