using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What a statement quotes and not every way of applying a migration carries is written as its
/// code (#514, #541): a line break, which EF Core's idempotent script indents, the three
/// characters at which EF Core's code for a migration does not compile, and Npgsql's own tag of
/// that script. What cannot be written so is refused at the diff, as <c>SK4001</c>. What the server
/// makes of each form is <see cref="Integration.LineBreakLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LineBreakTests
{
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

    private static readonly string[] CreateScenario =
    [
        @"CREATE UNIQUE INDEX ux_two_lines ON role_grants (""GranteeId"") WHERE ""Note"" = E'first line\nsecond line';",
        @"CREATE INDEX ix_two_lines ON role_grants ((replace(""Note"", E'first line\nsecond line', 'x')));",
        @"ALTER TABLE role_grants ADD CONSTRAINT ex_two_lines EXCLUDE USING gist (""Period"" WITH &&) WHERE (""Note"" = E'first line\nsecond line');",
        @"CREATE TRIGGER rc_two_lines BEFORE DELETE ON role_grants FOR EACH ROW WHEN (OLD.""Note"" = E'first line\nsecond line') EXECUTE FUNCTION public.codometis_row_constraint();",
    ];

    /// <summary>
    /// A text of several lines in every kind of object, as a lambda says it: written on one line, and
    /// no finding. What is stored has not moved, so a snapshot that holds the objects as
    /// <c>preview.7</c> declared them is the model, both ways.
    /// </summary>
    [TestMethod]
    public void A_text_of_several_lines_is_written_on_one_line_in_every_kind_of_object()
    {
        CollectionAssert.AreEquivalent(CreateScenario, Contexts.Diff<LineBreakModels.Bare, LineBreakModels.Scenario>().Sql());

        var snapshot = LineBreakModels.WrittenSnapshot<LineBreakModels.Scenario>().GetRelationalModel();
        using var context = Contexts.Of<LineBreakModels.Scenario>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        Assert.IsEmpty(differ.GetDifferences(snapshot, context.Relational()));
        Assert.IsEmpty(differ.GetDifferences(context.Relational(), snapshot));

        using var bare = Contexts.Of<LineBreakModels.Bare>();
        CollectionAssert.AreEquivalent(CreateScenario, bare.GetService<IMigrationsModelDiffer>().GetDifferences(bare.Relational(), snapshot).Sql());
    }

    /// <summary>Every form, as the migration has it. The rest of the statement stays as it was.</summary>
    [TestMethod]
    public void Every_form_that_can_be_is_written_so_that_every_way_carries_it()
    {
        var statements = Contexts.Diff<LineBreakModels.Bare, LineBreakModels.CarriedForms>().Sql();

        Assert.HasCount(LineBreakModels.Carried.Length, statements);
        foreach (var form in LineBreakModels.Carried)
        {
            // The kernel ends a comment behind the trim, with a blank and a line break.
            var statement = statements.Single(statement => statement.StartsWith($"CREATE INDEX ix_{form.Name} ON", StringComparison.Ordinal));
            var expected = form.Written!.EndsWith('\n') ? form.Written.TrimEnd() + " \n" : form.Written;
            Assert.AreEqual($"CREATE INDEX ix_{form.Name} ON role_grants (\"RoleId\") WHERE {expected};", statement);
        }
    }

    /// <summary>
    /// What is found of a part of the statement (#571) is not lost where the statement's text is
    /// written otherwise, and is the one finding. A snapshot that holds the object is left and
    /// gone back to with the text as it is carried, its comment ended.
    /// </summary>
    [TestMethod]
    public void A_finding_of_a_part_is_there_beside_a_text_that_is_written_otherwise()
    {
        var refused = RefusedEverywhere<LineBreakModels.WithANameTooLong>();
        Assert.AreEqual("SK1010", refused.Diagnostics.Single().Id);

        var snapshot = LineBreakModels.WrittenSnapshot<LineBreakModels.WithANameTooLong>().GetRelationalModel();
        using var bare = Contexts.Of<LineBreakModels.Bare>();
        CollectionAssert.AreEqual(
            new[] { $"CREATE INDEX {LineBreakModels.WithANameTooLong.Name} ON role_grants (\"GranteeId\") WHERE \"Note\" = E'a\\nb' -- c \n;" },
            bare.GetService<IMigrationsModelDiffer>().GetDifferences(bare.Relational(), snapshot).Sql());
    }

    /// <summary>The id, the kind's name, the names of its details and its message are permanent once they ship.</summary>
    [TestMethod]
    public void The_finding_is_held_verbatim()
    {
        var finding = Findings<LineBreakModels.RefusedForms>().Single(finding => finding.Object.Contains("'ix_national'", StringComparison.Ordinal));

        Assert.AreEqual("SK4001", finding.Id);
        const string wayOut = @"Write that SQL on one line, with the text as an escape string, E'…', where \n is a line break and \\ a backslash.";
        CollectionAssert.AreEqual(
            new Dictionary<string, string>
            {
                ["table"] = "role_grants",
                ["object"] = "Pg.Index btree 'ix_national' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.RoleGrant",
                ["part"] = "condition",
                ["quoted"] = @"N'a\nb'",
                ["wayOut"] = wayOut,
            }.ToList(),
            finding.Details.ToList());
        Assert.AreEqual(
            @"SK4001: Pg.Index btree 'ix_national' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.RoleGrant on the table 'role_grants' has a line break inside a quote that cannot be written on one line for you, "
            + @"in its condition: N'a\nb'. An idempotent script indents every line of a statement, inside a quote too, and would build "
            + "another object than your model declares. " + wayOut,
            finding.Message);
    }

    /// <summary>One of the three characters C# ends a line at has a reason and a way out of its own: no script changes it, and the migration does not compile.</summary>
    [TestMethod]
    public void A_character_that_no_migration_carries_is_refused_for_that_reason()
    {
        const string wayOut = @"Write that text as an escape string, E'…', where \u0085, \u2028 and \u2029 are the characters and \\ a backslash.";
        var finding = Findings<LineBreakModels.CharacterInANationalText>().Single();

        Assert.AreEqual(@"N'a\u2028b'", finding.Quoted);
        Assert.AreEqual(wayOut, finding.WayOut);
        Assert.AreEqual(
            @"SK4001: Pg.Index btree 'ix' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.RoleGrant on the table 'role_grants' has a character inside a quote that cannot be written as its code for you, "
            + @"in its condition: N'a\u2028b'. EF Core writes U+0085, U+2028 and U+2029 into a migration as they are, and C# ends a line at each, so the "
            + "migration would not compile. " + wayOut,
            finding.Message);
    }

    /// <summary>What cannot be written on one line is refused, every object in one exception, each named with the text.</summary>
    [TestMethod]
    public void Every_form_that_cannot_be_written_so_is_refused()
    {
        var findings = Findings<LineBreakModels.RefusedForms>().ToDictionary(finding => LineBreakModels.Refused.Single(form => finding.Object.Contains($"'ix_{form.Name}'", StringComparison.Ordinal)));

        Assert.HasCount(LineBreakModels.Refused.Length, findings);
        foreach (var (form, finding) in findings) Assert.AreEqual(form.Quoted, finding.Quoted, form.Name);
        Assert.HasCount(LineBreakModels.RefusedFormsAsAdvised.Forms.Length, Contexts.Diff<LineBreakModels.Bare, LineBreakModels.RefusedFormsAsAdvised>());
    }

    /// <summary>
    /// The line break the kernel writes behind a comment is not the consumer's to take out. A
    /// <c>--</c> in a path that ends with a backslash is no comment, and the kernel, which has no
    /// lexer, ends it all the same.
    /// </summary>
    [TestMethod]
    public void The_line_break_the_kernel_writes_is_no_finding()
        => CollectionAssert.AreEqual(
            new[] { "CREATE INDEX ix ON role_grants (\"GranteeId\") WHERE (\"RoleId\" > 1 AND (\"Note\" <> E'c:\\\\old--x\\\\' \n));" },
            Contexts.Diff<LineBreakModels.Bare, LineBreakModels.PathWithTwoHyphens>().Sql());

    /// <summary>A column is something where the text is read: with nothing in its place the two hyphens around it were a comment, and the text behind them was let through.</summary>
    [TestMethod]
    public void A_column_between_two_hyphens_makes_no_comment()
        => Assert.AreEqual("N'a\\nb'", Findings<LineBreakModels.AColumnBetweenHyphens>().Single().Quoted);

    /// <summary>In a constraint's element and condition and in a guard's too, each under the word for its part.</summary>
    [TestMethod]
    public void The_finding_names_the_part_of_each_kind_of_object()
        => CollectionAssert.AreEquivalent(
            new[] { "Pg.Index: key", "Pg.Index: condition", "Pg.Exclusion: element", "Pg.Exclusion: condition", "Pg.RowConstraint: condition" },
            Findings<LineBreakModels.RefusedParts>().Select(finding => $"{finding.Object[..finding.Object.IndexOf(' ', StringComparison.Ordinal)]}: {finding.Part}").ToList());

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
    /// A quote that is never closed is refused where a line break follows, and so is one in a quote
    /// that has no other form. It is written as it was. Without a line break either is the server's
    /// to judge.
    /// </summary>
    [TestMethod]
    [DataRow("a = 'it\\'s\nc'\n", "'\n", DisplayName = "A quote behind a backslash, which ends the literal")]
    [DataRow("a = 'x\nb", "'x\nb", DisplayName = "A literal without an end")]
    [DataRow("a = \"x\nb", "\"x\nb", DisplayName = "A name without an end")]
    [DataRow("a = U&\"x\nb", "U&\"x\nb", DisplayName = "A name of code points without an end")]
    [DataRow("a = B'x\nb", "B'x\nb", DisplayName = "Bits without an end")]
    [DataRow("a = $t$x\nb$u$", "$t$x\nb$u$", DisplayName = "A dollar quote without an end")]
    [DataRow("a = $$x\ny$$\n'z'", "$$x\ny$$", DisplayName = "A dollar quote, behind which no literal goes on")]
    [DataRow("a = X'0\u20281'", "X'0\u20281'", DisplayName = "Digits, and a character C# ends a line at")]
    [DataRow("a = N'c:\\t\nb'", "N'c:\\t\nb'", DisplayName = "A national text with a backslash, too")]
    public void What_is_not_read_is_refused_where_a_line_break_follows(string sql, string rest)
    {
        CollectionAssert.AreEqual(new[] { rest }, PgCarried.NotCarried(sql).ToList());
        // The literal it stands behind is written so that no setting reads it otherwise.
        Assert.AreEqual(sql.Replace(@"'it\'", @"E'it\\'", StringComparison.Ordinal), PgCarried.Statement(sql));

        Assert.IsEmpty(PgCarried.NotCarried("1 = 1\nAND " + sql.Replace('\n', ' ').Replace('\u2028', ' ')));
    }

    /// <summary>A statement as every way carries it, where a form alone does not show the rule. The server's word is <c>LineBreakLiveTests</c>'.</summary>
    [TestMethod]
    [DataRow("a = 'x\ny' AND b = 'x\r\ny'", "a = E'x\\ny' AND b = E'x\\r\\ny'")]
    [DataRow("a = 'x'\n  'y\nz' -- it's\n AND b", "a = E'xy\\nz' -- it's\n AND b", DisplayName = "Parts of a literal, the break in the second")]
    [DataRow("a = 'x\ny' -- c\n'z\n\\q' OR b", "a = E'x\\nyz\\n\\\\q' OR b", DisplayName = "In both, a comment between them")]
    [DataRow("\"a\nb\" = \"c\\d\r\"", "U&\"a\\000Ab\" = U&\"c\\\\d\\000D\"")]
    [DataRow("U&\"\\0061\nb\" = 1", "U&\"\\0061\\000Ab\" = 1")]
    [DataRow("a AS\"b\nc\"", "a AS U&\"b\\000Ac\"", DisplayName = "A name right behind a word")]
    [DataRow("a &\"b\nc\" ", "a &U&\"b\\000Ac\" ", DisplayName = "A name right behind an operator")]
    [DataRow("lu&'b\nc' ", "lu&E'b\\nc' ", DisplayName = "No prefix but the end of a word")]
    [DataRow("a = 'x' -- it's\nAND b = 'y'\n'z' /* \n */", "a = 'x' -- it's\nAND b = 'y'\n'z' /* \n */", DisplayName = "No break inside a quote")]
    public void A_statement_is_written_so_that_every_way_carries_it(string sql, string written)
    {
        Assert.AreEqual(written, PgCarried.Statement(sql));
        Assert.IsEmpty(PgCarried.NotCarried(sql));
    }

    /// <summary>
    /// A backslash is an escape in a plain literal where a session has <c>standard_conforming_strings</c>
    /// off, so the literal is written as an escape string (#737). What has no escapes, or its own, is the
    /// text it was, and so is a literal without a backslash. The server's word, with the setting on and
    /// off, is <c>LineBreakLiveTests</c>'.
    /// </summary>
    [TestMethod]
    [DataRow(@"a = 'c:\temp'", @"a = E'c:\\temp'")]
    [DataRow(@"a = ''", @"a = ''")]
    [DataRow(@"a = '\'", @"a = E'\\'")]
    [DataRow(@"a = 'x' AND b = '\d'", @"a = 'x' AND b = E'\\d'", DisplayName = "One of two")]
    [DataRow(@"a = ARRAY['x\y', 'z']::text[]", @"a = ARRAY[E'x\\y', 'z']::text[]", DisplayName = "A path into a document")]
    [DataRow(@"a = jsonb '{""b"": ""\n""}'", @"a = jsonb E'{""b"": ""\\n""}'", DisplayName = "Behind a type")]
    [DataRow(@"a LIKE '\_%' ESCAPE '\'", @"a LIKE E'\\_%' ESCAPE E'\\'", DisplayName = "Both of a LIKE")]
    [DataRow(@"a = N'c:\temp'", @"a = nchar E'c:\\temp'", DisplayName = "A national text")]
    [DataRow(@"a = N'x'", @"a = N'x'", DisplayName = "A national text without one")]
    [DataRow(@"a = N'it''s \d'", @"a = nchar E'it''s \\d'", DisplayName = "A national text with a quote")]
    [DataRow(@"a = N'$EF$\'", @"a = nchar E'\x24EF$\\'", DisplayName = "A national text with a script's tag")]
    [DataRow("a = N'x\\' -- \u2028\n'y'", @"a = nchar E'x\\y'", DisplayName = "A national text in two parts, a comment between them")]
    [DataRow(@"a = E'c:\\temp'", @"a = E'c:\\temp'", DisplayName = "An escape string")]
    [DataRow(@"a = $$c:\temp$$", @"a = $$c:\temp$$", DisplayName = "A dollar quote")]
    [DataRow(@"""a\b"" = 1", @"""a\b"" = 1", DisplayName = "A name")]
    [DataRow(@"U&""a\0062"" = 1", @"U&""a\0062"" = 1", DisplayName = "A name of code points")]
    [DataRow(@"a = U&'\0061'", @"a = U&'\0061'", DisplayName = "Code points, which the server refuses where the setting is off")]
    [DataRow(@"a = U&'!0061\' UESCAPE '!'", @"a = U&'!0061\' UESCAPE '!'", DisplayName = "With an escape character of its own")]
    [DataRow(@"a = B'0\1' OR a = X'0\1'", @"a = B'0\1' OR a = X'0\1'", DisplayName = "Digits, of which a backslash is none")]
    [DataRow(@"a = 1 /* 'c:\temp' */", @"a = 1 /* 'c:\temp' */", DisplayName = "A comment")]
    [DataRow(@"a = 'c:\temp", @"a = 'c:\temp", DisplayName = "A literal without an end")]
    public void A_literal_with_a_backslash_is_read_alike_in_every_session(string sql, string written)
    {
        Assert.AreEqual(written, PgCarried.Statement(sql));
        Assert.AreEqual(written, PgCarried.Statement(written));
        Assert.IsEmpty(PgCarried.NotCarried(sql));
    }

    /// <summary>
    /// The same of every kind of object. What is stored is the plain literal it was, so a snapshot of
    /// <c>preview.7</c> is the model, both ways, and the way back creates the objects as they are written now.
    /// </summary>
    [TestMethod]
    public void A_text_with_a_backslash_is_an_escape_string_in_every_kind_of_object_and_no_migration()
    {
        string[] create =
        [
            @"CREATE UNIQUE INDEX ux_path ON role_grants (""GranteeId"") WHERE ""Note"" = E'c:\\temp';",
            @"CREATE INDEX ix_path ON role_grants ((replace(""Note"", E'\\t', '/')));",
            @"ALTER TABLE role_grants ADD CONSTRAINT ex_path EXCLUDE USING gist (""Period"" WITH &&) WHERE (""Note"" = E'c:\\temp');",
            @"CREATE TRIGGER rc_path BEFORE DELETE ON role_grants FOR EACH ROW WHEN (OLD.""Note"" = E'c:\\temp') EXECUTE FUNCTION public.codometis_row_constraint();",
            @"CREATE INDEX ix_nick ON people ((prefs ->> E'n\\t'));",
            @"CREATE INDEX ix_city ON people (""Name"") WHERE (prefs #>> ARRAY['addr', E'c\\101']::text[]) = 'Berlin';",
        ];

        var snapshot = LineBreakModels.WrittenSnapshot<LineBreakModels.BackslashScenario>();
        StringAssert.Contains(string.Join("\n", snapshot.GetEntityTypes().SelectMany(type => type.GetAnnotations()).Select(annotation => annotation.Value)), @"'c:\\temp'");

        using var context = Contexts.Of<LineBreakModels.BackslashScenario>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        Assert.IsEmpty(differ.GetDifferences(snapshot.GetRelationalModel(), context.Relational()));
        Assert.IsEmpty(differ.GetDifferences(context.Relational(), snapshot.GetRelationalModel()));

        CollectionAssert.IsSubsetOf(create, Contexts.Diff<LineBreakModels.Bare, LineBreakModels.BackslashScenario>().Sql(), string.Join("\n", Contexts.Diff<LineBreakModels.Bare, LineBreakModels.BackslashScenario>().Sql()));
        using var bare = Contexts.Of<LineBreakModels.Bare>();
        CollectionAssert.IsSubsetOf(create, bare.GetService<IMigrationsModelDiffer>().GetDifferences(bare.Relational(), snapshot.GetRelationalModel()).Sql());
    }

    /// <summary>
    /// A terminator that only blank space and comments part from the next one, or from the parenthesis
    /// it stands in, ends nothing and is taken out, by PostgreSQL's own reading of what is a value, a
    /// name and a comment (#657). The server's word is <c>HostileTextTests</c>'.
    /// </summary>
    [TestMethod]
    [DataRow("a <> 'c:\\'; -- it's \n;", "a <> E'c:\\\\' -- it's \n;", DisplayName = "Behind a backslash at a literal's end")]
    [DataRow("a <> $$a -- b$$; -- c \n;", "a <> $$a -- b$$ -- c \n;", DisplayName = "Behind a dollar quote")]
    [DataRow("a <> $$a; -- b$$ -- c \n;", "a <> $$a; -- b$$ -- c \n;", DisplayName = "Within a dollar quote")]
    [DataRow("a <> $$a; -- b$$ \n;", "a <> $$a; -- b$$ \n;", DisplayName = "Within a dollar quote, and no comment")]
    [DataRow("a <> 'a; -- b';", "a <> 'a; -- b';", DisplayName = "Within a literal")]
    [DataRow("a <> \"a; -- b\" ;", "a <> \"a; -- b\" ;", DisplayName = "Within a name")]
    [DataRow("a -- b; \n;", "a -- b; \n;", DisplayName = "Within a comment")]
    [DataRow("a; /* ; */ ; -- c \n;", "a /* ; */  -- c \n;", DisplayName = "Two of them")]
    [DataRow("WHEN (a = 'c:\\'; -- it's \n) EXECUTE;", "WHEN (a = E'c:\\\\' -- it's \n) EXECUTE;", DisplayName = "Ahead of a parenthesis")]
    [DataRow("a; b;", "a; b;", DisplayName = "Two statements")]
    [DataRow("(a; b);", "(a; b);", DisplayName = "One within parentheses that something follows")]
    [DataRow("a = 1;", "a = 1;", DisplayName = "One")]
    [DataRow("WHERE ;", "WHERE ;", DisplayName = "One and nothing else")]
    [DataRow("a <> 'x\ny'; -- it's \n;", "a <> E'x\\ny' -- it's \n;", DisplayName = "Beside a text that is written otherwise")]
    public void A_terminator_that_ends_nothing_is_taken_out(string sql, string written) => Assert.AreEqual(written, PgCarried.Statement(sql));

    /// <summary>
    /// A row of hyphens behind a literal is one comment, whatever its length. Read as comments in
    /// every way it can be, forty of them took a diff thirteen seconds.
    /// </summary>
    [TestMethod, Timeout(10_000, CooperativeCancellation = false)]
    public void A_long_row_of_hyphens_is_one_comment()
    {
        var hyphens = new string('-', 4_001);
        Assert.AreEqual($"a = E'x\\ny' {hyphens}\nAND b = 1", PgCarried.Statement($"a = 'x\ny' {hyphens}\nAND b = 1"));
        Assert.AreEqual($"a = 'x' {hyphens}\nAND b = 1", PgCarried.Statement($"a = 'x' {hyphens}\nAND b = 1"));
        Assert.AreEqual("a = E'xy\\nz' AND b = 1", PgCarried.Statement($"a = 'x' {hyphens}\n{hyphens}\n'y\nz' AND b = 1"));
    }

    /// <summary>One text twice in a condition is one finding, and a column beside it is no part of it.</summary>
    [TestMethod]
    public void A_text_that_stands_twice_is_one_finding()
        => Assert.AreEqual(@"N'a\nb'", Findings<LineBreakModels.TheSameTextTwice>().Single().Quoted);

    /// <summary>A dollar sign inside a word, a name with a quote in it, two backslashes ahead of a quote: read as the server reads each, so the literal behind it is found.</summary>
    [TestMethod]
    [DataRow("a$b$ = 1\nAND c$b$ = 2")]
    [DataRow("é$b$ = 1\nAND c$b$ = 2")]
    [DataRow("\"it's\" = 1\nAND \"it's\" = 2")]
    [DataRow("\"a\"\"'\" = 1\nAND b = 2")]
    [DataRow("a = 'c:\\\\'\nAND b = 2")]
    [DataRow("a = E'\\\\'\nAND b = 2")]
    [DataRow("a = E'\\''\nAND b = 2")]
    [DataRow("a = 'c:\\'\nAND b = 2")]
    [DataRow("a = $1\nAND b = $2")]
    [DataRow("a - -1 / 2 * 3\n> 1")]
    [DataRow("a = $x$'$x$\nAND b = $x$'$x$")]
    [DataRow("/* it's /* it's */ it's */ a = 1\nAND b = 2")]
    public void What_only_looks_like_a_quote_is_read_as_the_server_reads_it(string sql)
    {
        var read = sql.Replace("= 'c:\\\\'", "= E'c:\\\\\\\\'", StringComparison.Ordinal).Replace("= 'c:\\'", "= E'c:\\\\'", StringComparison.Ordinal);
        Assert.AreEqual(read + " AND c = E'x\\ny'", PgCarried.Statement(sql + " AND c = 'x\ny'"));
        Assert.IsEmpty(PgCarried.NotCarried(sql + " AND c = 'x\ny'"));
    }

    /// <summary>A name is written with its code points wherever a statement has one, and is no finding.</summary>
    [TestMethod]
    public void A_line_break_in_a_name_is_written_as_its_code_point()
    {
        using var context = Contexts.Of<LineBreakModels.Names>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var statements = differ.GetDifferences(null, context.Relational()).Sql().Where(sql => !sql.StartsWith("CREATE FUNCTION", StringComparison.Ordinal)).ToList();

        const string table = @"U&""the\000D\000Aschema"".U&""role\000Agrants""";
        CollectionAssert.IsSubsetOf(
            new[]
            {
                @$"CREATE INDEX U&""ix\000Aname"" ON {table} (U&""no\000Ate"" COLLATE U&""col\000Aschema"".U&""col\000Alation"" U&""op\000Aschema"".U&""op\000Aclass"") WHERE U&""no\000Ate"" IS NOT NULL;",
                @$"ALTER TABLE {table} ADD CONSTRAINT U&""ex\000Aname"" EXCLUDE USING gist (""Period"" WITH &&);",
                @$"CREATE TRIGGER U&""rc\000Aname"" BEFORE DELETE ON {table} FOR EACH ROW EXECUTE FUNCTION U&""fn\000Aschema"".codometis_row_constraint();",
            },
            statements,
            string.Join("\n", statements));
        Assert.IsFalse(statements.Any(statement => statement.Contains('\n', StringComparison.Ordinal)), string.Join("\n", statements));
        Assert.IsNotEmpty(differ.GetDifferences(context.Relational(), null));
    }

    /// <summary>The dialect writes a JSON name as a literal, one step down and in a path of several.</summary>
    [TestMethod]
    public void A_line_break_in_a_JSON_name_is_written_on_one_line()
    {
        var statements = Contexts.Diff<LineBreakModels.Bare, LineBreakModels.JsonNames>().Sql();

        Assert.IsTrue(statements.Any(statement => statement.Contains(@"->> E'ni\nck'", StringComparison.Ordinal)), string.Join("\n", statements));
        Assert.IsTrue(statements.Any(statement => statement.Contains(@"#>> ARRAY['addr', E'ci\nty']::text[]", StringComparison.Ordinal)), string.Join("\n", statements));
    }

    /// <summary>
    /// An index built outside a transaction is written as every other, and what its operation says of
    /// itself for a person has the character as C# writes it: the migration's code compiles, and
    /// holds what was scaffolded.
    /// </summary>
    [TestMethod]
    public void An_index_built_concurrently_is_carried_and_so_is_what_its_operation_says()
    {
        using var context = Contexts.Of<LineBreakModels.Concurrent>();
        var scaffolded = Contexts.Diff<LineBreakModels.Bare, LineBreakModels.Concurrent>();

        foreach (var operations in new[] { scaffolded, HostileGrid.Compiled(context, scaffolded) })
        {
            var statement = operations.OfType<SqlOperation>().Single();
            Assert.IsTrue(statement.SuppressTransaction);
            Assert.AreEqual(@"CREATE INDEX CONCURRENTLY U&""ix\0085\2028over\000Alines\2029"" ON role_grants (""RoleId"") WHERE ""Note"" = E'first line\nsecond\u2028line';", statement.Sql);
            Assert.AreEqual("Pg.Index 'ix\\u0085\\u2028over\nlines\\u2029' on RoleGrant", statement.FindAnnotation("CodoMetis:SchemaKit:Object")?.Value);
        }
    }

    /// <summary>
    /// A snapshot that holds what the model is refused for is read on either side of a diff, and
    /// Down writes what it wrote before: refused there, the migration that takes the objects out
    /// could not be scaffolded (#511).
    /// </summary>
    [TestMethod]
    public void A_snapshot_that_holds_one_is_read_both_ways()
    {
        var snapshot = LineBreakModels.WrittenSnapshot<LineBreakModels.RefusedForms>().GetRelationalModel();
        string[] create = [.. LineBreakModels.Refused.Select(form => $"CREATE INDEX ix_{form.Name} ON role_grants (\"RoleId\") WHERE {form.Sql};")];
        string[] drop = [.. LineBreakModels.Refused.Select(form => $"DROP INDEX ix_{form.Name};")];

        using (var bare = Contexts.Of<LineBreakModels.Bare>())
        {
            var differ = bare.GetService<IMigrationsModelDiffer>();
            CollectionAssert.AreEquivalent(drop, differ.GetDifferences(snapshot, bare.Relational()).Sql());
            CollectionAssert.AreEquivalent(create, differ.GetDifferences(bare.Relational(), snapshot).Sql());
        }

        // Written as the finding says: each is dropped and created again, which is what puts one
        // right that the idempotent script built.
        using var now = Contexts.Of<LineBreakModels.RefusedFormsAsAdvised>();
        var repair = now.GetService<IMigrationsModelDiffer>().GetDifferences(snapshot, now.Relational()).Sql();
        CollectionAssert.IsSubsetOf(drop, repair);
        Assert.HasCount(2 * drop.Length, repair);
    }
}
