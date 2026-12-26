using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// What SQL Server's dialect says, without a server (#377). Each answer is a claim about the
/// server, and <c>Integration/SqlServerDialectLiveTests</c> asks SQL Server 2022 the same.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerDialectTests
{
    private static ISchemaDialect Dialect<TModel>(out Db<TModel> context)
        where TModel : ITestModel
    {
        context = Contexts.Of<TModel>();
        return context.Dialect();
    }

    [TestMethod]
    public void A_table_without_a_schema_is_in_dbo()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
            Assert.AreEqual("dbo", dialect.DefaultSchema?.Name);
    }

    /// <summary>An identifier is written in brackets by the provider's helper, which doubles a closing one.</summary>
    [TestMethod]
    public void An_identifier_is_written_in_brackets()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            Assert.AreEqual("[Orders]", dialect.Delimit(dialect.Identifier("Orders")));
            Assert.AreEqual("[select]", dialect.Delimit(dialect.Identifier("select")));
            Assert.AreEqual("[a]]b]", dialect.Delimit(dialect.Identifier("a]b")));
            Assert.AreEqual(";", dialect.StatementTerminator);
        }
    }

    /// <summary>
    /// SQL Server keeps 128 of a name, counted as .NET counts a string's length. A model can
    /// state a shorter limit for its own names and not a longer one: what the server keeps is not
    /// the model's to say.
    /// </summary>
    [TestMethod]
    public void A_name_is_at_most_128_long_whatever_the_model_states()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            Assert.AreEqual(128, dialect.Identifier(new string('a', 128)).Name.Length);
            Assert.IsNull(dialect.Identifier(new string('a', 128)).Finding);
            StringAssert.Contains(dialect.Identifier(new string('a', 129)).Finding!.Message, "is 129 long and this database keeps 128");

            // A character outside the Basic Multilingual Plane is two of the 128, here and on the server.
            Assert.AreEqual(128, dialect.Identifier(string.Concat(Enumerable.Repeat("😀", 64))).Name.Length);
            Assert.IsNull(dialect.Identifier(string.Concat(Enumerable.Repeat("😀", 64))).Finding);
            Assert.IsNotNull(dialect.Identifier(string.Concat(Enumerable.Repeat("😀", 64)) + "a").Finding);
        }

        var longer = Dialect<Models.ALongerLimitOfItsOwn>(out var stated);
        using (stated)
        {
            Assert.AreEqual(200, stated.DesignTimeModel().GetMaxIdentifierLength());
            Assert.IsNotNull(longer.Identifier(new string('a', 129)).Finding);
        }

        var shorter = Dialect<Models.AShorterLimitOfItsOwn>(out var kept);
        using (kept)
        {
            Assert.AreEqual(30, shorter.Identifier(new string('a', 30)).Name.Length);
            Assert.IsNotNull(shorter.Identifier(new string('a', 31)).Finding);

            // A name the database defines is held to the server's limit, not to the model's.
            Assert.AreEqual(128, shorter.Name(new string('c', 128)).Name.Length);
            StringAssert.Contains(shorter.Name(new string('c', 129)).Finding!.Message, "is 129 long and SQL Server keeps 128");
        }
    }

    /// <summary>
    /// A name the database defines is written in brackets, in any case: written bare,
    /// <c>primary</c>, the filegroup every database has, is the keyword (Msg 156,
    /// <c>A_name_the_database_defines_is_taken_in_brackets_unless_it_is_a_collation</c>).
    /// </summary>
    [TestMethod]
    public void A_name_the_database_defines_is_written_in_brackets()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            Assert.AreEqual("[primary]", dialect.Delimit(dialect.Name("primary")));
            Assert.AreEqual("[PRIMARY]", dialect.Delimit(dialect.Name("PRIMARY")));
            Assert.AreEqual("[archive_2026]", dialect.Delimit(dialect.Name("archive_2026")));
            Assert.AreEqual("[a]]b]", dialect.Delimit(dialect.Name("a]b")));
            Assert.IsFalse(dialect.Name("primary").IsBare);
        }
    }

    /// <summary>
    /// A collation is written bare, since the server refuses one in brackets (Msg 102, the same
    /// live test), and is made only of letters, digits and underscores, so that nothing but a
    /// word reaches the statement. It is a <c>sysname</c> like every other name.
    /// </summary>
    [TestMethod]
    public void A_collation_is_written_bare_and_is_one_word_or_refused()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            foreach (var name in new[] { "Latin1_General_100_CI_AS", "SQL_Latin1_General_CP1_CI_AS", "Japanese_XJIS_140_CI_AS_KS_WS_VSS_UTF8", "database_default" })
            {
                Assert.IsTrue(dialect.Collation(name).IsBare, name);
                Assert.AreEqual(name, dialect.Delimit(dialect.Collation(name)));
            }

            foreach (var name in new[] { "[Latin1_General_100_CI_AS]", "Latin1_General_100_CI_AS; DROP TABLE Orders", "Latin1 General", "Latin1_General_100_CI_AS\n", "a]b", "a-b", "1_CI_AS" })
            {
                var refused = Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Collation(name), $"'{name}' was made a bare name.");
                StringAssert.Contains(refused.Message, "cannot be written into a statement without delimiters");
            }

            Assert.AreEqual(128, dialect.Collation(new string('c', 128)).Name.Length);
            StringAssert.Contains(dialect.Collation(new string('c', 129)).Finding!.Message, "is 129 long and SQL Server keeps 128");
        }
    }

    /// <summary>
    /// The rule is the provider's own: its generator writes a column's collation bare, where EF
    /// Core Relational's writes it as an identifier, which is what the kernel's dialect repeats.
    /// The control is that dialect, whose text is not in the statement. And the generator
    /// refuses a collation that is anything but letters, digits and underscores, as a bare
    /// name is refused here: nothing the dialect makes is a name the provider would not write.
    /// </summary>
    [TestMethod]
    public void A_collation_is_written_as_the_providers_generator_writes_one()
    {
        const string collation = "Latin1_General_100_CS_AS";
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            var written = context.GetService<IMigrationsSqlGenerator>().Generate(
            [
                new AddColumnOperation { Table = "Orders", Name = "Note", ClrType = typeof(string), ColumnType = "nvarchar(40)", IsNullable = true, Collation = collation },
            ]).Single().CommandText;

            StringAssert.Contains(written, "COLLATE ", "The premise: the generator writes the collation.");
            StringAssert.Contains(written, $"COLLATE {dialect.Delimit(dialect.Collation(collation))} ");

            using var alone = Contexts.KernelAlone<Models.Bare>();
            var kernels = alone.Dialect().Delimit(alone.Dialect().Collation(collation));
            Assert.AreEqual($"[{collation}]", kernels);
            Assert.IsFalse(written.Contains(kernels, StringComparison.Ordinal), written);

            foreach (var name in new[] { "Latin1-General", "Latin1 General", "[Latin1_General_100_CS_AS]", "a]b", "x; DROP TABLE Orders", "a.b" })
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Collation(name), name);
                var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsSqlGenerator>().Generate(
                [
                    new AddColumnOperation { Table = "Orders", Name = "Note", ClrType = typeof(string), ColumnType = "nvarchar(40)", IsNullable = true, Collation = name },
                ]), name);
                StringAssert.Contains(refused.Message, "collation names may only contain alphanumeric characters and underscores");
            }
        }
    }

    private static readonly SchemaModelObject[] Kinds = Enum.GetValues<SchemaModelObject>();

    /// <summary>
    /// Where SQL Server keeps the name of each kind of object EF Core creates: an index within
    /// its table, everything else in the schema, and a key in both, since it is built on an index
    /// of its name. The rows are held on the server by
    /// <c>Each_claim_is_refused_or_taken_by_the_server_as_the_dialect_says</c>.
    /// </summary>
    [TestMethod]
    public void The_dialect_says_where_SQL_Server_keeps_each_name()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            var orders = new TableRef(dialect.Identifier("sales"), dialect.Identifier("Orders"));
            var name = dialect.Identifier("N");

            // Under the kinds the package hands out, each with its scope: what a contributor of
            // another package claims under to be in the same namespace.
            string Claimed(SchemaModelObject kind) => string.Join(" + ", dialect.Claims(kind, orders, name).Select(claim => (claim.Kind, claim.Scope) switch
            {
                (var of, SchemaScope.Schema schema) when ReferenceEquals(of, SqlServerNameKinds.SchemaObject) => $"schema {schema.Name}: {claim.Name}",
                (var of, SchemaScope.Table table) when ReferenceEquals(of, SqlServerNameKinds.Index)          => $"indexes of {table.Ref}: {claim.Name}",
                _                                                                                             => claim.ToString(),
            }));

            CollectionAssert.AreEqual(
                new[]
                {
                    "Table: schema sales: N",
                    "Index: indexes of sales.Orders: N",
                    "PrimaryKey: schema sales: N + indexes of sales.Orders: N",
                    "UniqueConstraint: schema sales: N + indexes of sales.Orders: N",
                    "ForeignKey: schema sales: N",
                    "CheckConstraint: schema sales: N",
                    "Sequence: schema sales: N",
                },
                Kinds.Select(kind => $"{kind}: {Claimed(kind)}").ToList());
        }
    }

    /// <summary>
    /// The two namespaces in SQL Server's own words, as a finding names them (#396): the objects
    /// of a schema are tables, sequences and constraints, and no index is among them. Described
    /// as PostgreSQL's relations, which was all the contract could say, the one kind that is not
    /// in the schema's namespace was named as being in it.
    /// </summary>
    [TestMethod]
    public void The_dialect_describes_a_namespace_in_SQL_Servers_words()
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            var orders = new TableRef(dialect.Identifier("sales"), dialect.Identifier("Orders"));
            var name = dialect.Identifier("N");

            CollectionAssert.AreEqual(
                new[] { "the objects of schema 'sales' (tables, sequences and constraints)", "the indexes of table 'sales.Orders'" },
                dialect.Claims(SchemaModelObject.PrimaryKey, orders, name).Select(dialect.Describe).ToList());
            Assert.AreEqual(
                "the objects of the default schema (tables, sequences and constraints)",
                dialect.Describe(dialect.Claims(SchemaModelObject.Table, new TableRef(null, orders.Name), name).Single()));
        }
    }

    /// <summary>
    /// How SQL Server's dialect answers the seven pairs the server was asked about under five
    /// collations (#396; decided with #200 on 2026-12-04): one name for two that are equal once
    /// trailing blanks are off, two names for two that differ under the strictest reading, and
    /// not decided for the rest, which one collation takes for one name and another for two.
    /// The server's word for each pair under each collation, and that no pair it takes for one
    /// is answered "two" here, is <c>SqlServerNameComparisonLiveTests</c>. So is its word for
    /// the last seven rows: a soft hyphen and an ideographic space are not decided, since some
    /// collations pass the one over and take the other for a blank; a zero-width space and a
    /// no-break space are another name under every collation asked; and two sequences of
    /// letters are answered "two" although a collation of their language takes them for one,
    /// which is the limit of a reading that goes a character at a time.
    /// </summary>
    [TestMethod]
    [DataRow("IX_orders", "IX_ORDERS", NameComparison.NotDecided, DisplayName = "case")]
    [DataRow("IX_Straße", "IX_Strasse", NameComparison.NotDecided, DisplayName = "sharp s")]
    [DataRow("IX_cafe", "IX_café", NameComparison.NotDecided, DisplayName = "accent")]
    [DataRow("IX_i", "IX_I", NameComparison.NotDecided, DisplayName = "dotted and dotless i")]
    [DataRow("IX_a", "IX_ａ", NameComparison.NotDecided, DisplayName = "width")]
    [DataRow("IX_a", "IX_a ", NameComparison.OneName, DisplayName = "a trailing blank")]
    [DataRow("IX_a", "IX_b", NameComparison.TwoNames, DisplayName = "nothing in common")]
    [DataRow("IX_a", "IX_a", NameComparison.OneName, DisplayName = "the same name")]
    [DataRow("IX_a   ", "IX_a ", NameComparison.OneName, DisplayName = "trailing blanks on both")]
    [DataRow("IX_a ", "IX_A", NameComparison.NotDecided, DisplayName = "a trailing blank and a case")]
    [DataRow("IX_é ", "IX_é", NameComparison.OneName, DisplayName = "a trailing blank behind a letter that is not ASCII")]
    [DataRow("IX_É ", "IX_é", NameComparison.NotDecided, DisplayName = "a trailing blank and the case of a letter that is not ASCII")]
    [DataRow("IX_é ", "IX_f", NameComparison.TwoNames, DisplayName = "a trailing blank and another letter")]
    [DataRow(" IX_a", "IX_a", NameComparison.TwoNames, DisplayName = "a leading blank")]
    [DataRow("IX_a\t", "IX_a", NameComparison.TwoNames, DisplayName = "a trailing tab")]
    [DataRow("IX_ab", "IX_a\u00ADb", NameComparison.NotDecided, DisplayName = "a soft hyphen")]
    [DataRow("IX_a b", "IX_a\u3000b", NameComparison.NotDecided, DisplayName = "an ideographic space and a blank")]
    [DataRow("IX_a", "IX_a\u3000", NameComparison.NotDecided, DisplayName = "an ideographic space at the end")]
    [DataRow("IX_a", "IX_a\u200B", NameComparison.TwoNames, DisplayName = "a zero-width space")]
    [DataRow("IX_a b", "IX_a\u00A0b", NameComparison.TwoNames, DisplayName = "a no-break space and a blank")]
    [DataRow("IX_ccs", "IX_cscs", NameComparison.TwoNames, DisplayName = "a contraction of Hungarian, which no table of characters sees")]
    [DataRow("IX_Baer", "IX_Bär", NameComparison.TwoNames, DisplayName = "an expansion of a German phone book, which no table of characters sees")]
    public void The_dialect_says_whether_two_names_are_one(string first, string second, NameComparison expected)
    {
        var dialect = Dialect<Models.Bare>(out var context);
        using (context)
        {
            Assert.AreEqual(expected, dialect.Compare(dialect.Identifier(first), dialect.Identifier(second)));
            Assert.AreEqual(expected, dialect.Compare(dialect.Identifier(second), dialect.Identifier(first)));
        }

        // The control for the one answer that is SQL Server's alone: the kernel's own dialect does
        // not know that a trailing blank is passed over, and does not decide it.
        using var alone = Contexts.KernelAlone<Models.Bare>();
        Assert.AreEqual(
            expected == NameComparison.OneName && first != second ? NameComparison.NotDecided : expected,
            alone.Dialect().Compare(alone.Dialect().Identifier(first), alone.Dialect().Identifier(second)));
    }

    private const string Stamp = "CodoMetis:SchemaKit:Object";

    private static SqlOperation OutsideATransaction()
    {
        var operation = new SqlOperation { Sql = "ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;", SuppressTransaction = true };
        operation.AddAnnotation(Stamp, "the index 'IX_Orders_Number' on Order");
        return operation;
    }

    /// <summary>
    /// A statement that runs outside a transaction is carried by every way of applying a
    /// migration, the idempotent script among them (spike D, and
    /// <c>An_idempotent_script_carries_a_statement_outside_a_transaction</c> on the server). The
    /// kernel's own dialect refuses that script, since it does not know (#214): the control.
    /// </summary>
    [TestMethod]
    public void A_statement_outside_a_transaction_is_carried_on_every_path()
    {
        MigrationsSqlGenerationOptions[] ways =
        [
            MigrationsSqlGenerationOptions.Default,
            MigrationsSqlGenerationOptions.Script,
            MigrationsSqlGenerationOptions.Idempotent,
            MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent,
            MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent | MigrationsSqlGenerationOptions.NoTransactions,
        ];

        using (var context = Contexts.Of<Models.Bare>())
        {
            foreach (var way in ways)
            {
                Assert.IsNull(context.Dialect().WhyNotOutsideTransaction(way), way.ToString());

                var command = context.GetService<IMigrationsSqlGenerator>().Generate([OutsideATransaction()], context.DesignTimeModel(), way).Single();
                Assert.IsTrue(command.TransactionSuppressed, way.ToString());
                StringAssert.Contains(command.CommandText, "ALLOW_SNAPSHOT_ISOLATION ON");
            }
        }

        using var alone = Contexts.KernelAlone<Models.Bare>();
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => alone.GetService<IMigrationsSqlGenerator>().Generate(
            [OutsideATransaction()], alone.DesignTimeModel(), MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent));
        StringAssert.Contains(refused.Message, "the index 'IX_Orders_Number' on Order");
    }

    /// <summary>
    /// What the package does not say, and the kernel's dialect refuses for it: SQL Server has no
    /// extension, and an index of SQL Server takes no expression, so no member of a JSON document.
    /// </summary>
    [TestMethod]
    public void No_extension_is_installed()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        BaseObject extension = new(new BaseObjectKind("extension"), new SchemaScope.Database(), dialect.Identifier("btree_gist"));
        Assert.AreEqual(BaseObjectSource.None, dialect.SourceOf(extension, context.Relational()));
        Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Ensure(extension, context.DesignTimeModel(), null!));
    }

    // ── A statement as one string constant (issue 156) ──

    /// <summary>
    /// A statement as one constant of <c>nvarchar</c>: each quote doubled, the one character that
    /// ends a constant, and a line break inside it. The server runs it as it was written
    /// (<c>A_statement_written_as_one_constant_is_the_one_EXEC_runs</c>). The kernel's own
    /// dialect refuses: the control.
    /// </summary>
    [TestMethod]
    public void A_statement_is_written_as_one_constant()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        Assert.AreEqual(
            "N'CREATE TRIGGER [it''s] ON [Orders] AS\nBEGIN\r\n    THROW 50000, N''it''''s'', 1;\nEND'",
            dialect.StatementConstant("CREATE TRIGGER [it's] ON [Orders] AS\nBEGIN\r\n    THROW 50000, N'it''s', 1;\nEND"));
        Assert.AreEqual("N'SELECT N''ü'' AS [x\\y]'", dialect.StatementConstant("SELECT N'ü' AS [x\\y]"));

        var longer = "SELECT N'" + new string('x', 5000) + "'";
        Assert.AreEqual("N'" + longer.Replace("'", "''", StringComparison.Ordinal) + "'", dialect.StatementConstant(longer));

        using var alone = Contexts.KernelAlone<Models.Bare>();
        Assert.ThrowsExactly<InvalidOperationException>(() => alone.Dialect().StatementConstant("SELECT 1"));
    }

    /// <summary>
    /// A terminator that only blanks, comments and further ones part from a parenthesis or from
    /// <c>WITH (</c> ends no statement and is taken out, in a constant and in a statement by itself, by
    /// SQL Server's own reading of what is a string, a name and a comment (#670). What the server
    /// takes, and what is a consumer's own to have refused, is the text it was.
    /// </summary>
    [TestMethod]
    [DataRow("a <> N'c:\\'; -- it's\n WITH (X = 1)", "a <> N'c:\\' -- it's\n WITH (X = 1)", DisplayName = "Behind a backslash at a string's end")]
    [DataRow("[it's] <> N'a'; -- it's\n) AND b", "[it's] <> N'a' -- it's\n) AND b", DisplayName = "Behind a name in brackets with an apostrophe")]
    [DataRow("[a]]'] = 1; -- c\n)", "[a]]'] = 1 -- c\n)", DisplayName = "Behind a name with a bracket and an apostrophe")]
    [DataRow("\"it's\" = 1; -- c\n)", "\"it's\" = 1 -- c\n)", DisplayName = "Behind a name in double quotes with an apostrophe")]
    [DataRow("a /* one /* in */ it's */; -- c\n)", "a /* one /* in */ it's */ -- c\n)", DisplayName = "Behind a comment that holds another")]
    [DataRow("a; /* one /* in */ it's ) */ )", "a /* one /* in */ it's ) */ )", DisplayName = "Ahead of a comment that holds another")]
    [DataRow("a; /* ; */ ;; WITH (X = 1)", "a /* ; */  WITH (X = 1)", DisplayName = "Three, with a comment between them")]
    [DataRow("a;)", "a)", DisplayName = "With nothing between")]
    [DataRow("(a; -- b\n) AND (c; -- d\n) WITH (X = 1)", "(a -- b\n) AND (c -- d\n) WITH (X = 1)", DisplayName = "One in each of two parentheses")]
    [DataRow("a <> $$; -- b$$\n)", "a <> $$ -- b$$\n)", DisplayName = "Two dollar signs are no quote")]
    [DataRow("a <> N''; -- it's\n)", "a <> N'' -- it's\n)", DisplayName = "Behind an empty string")]
    [DataRow("a = 1; -- c\r)", "a = 1 -- c\r)", DisplayName = "Behind it a comment that ends at a carriage return")]
    [DataRow("a; WITH(X = 1)", "a WITH(X = 1)", DisplayName = "Ahead of options without a blank")]
    [DataRow("a; with (X = 1)", "a with (X = 1)", DisplayName = "Ahead of options in lower case")]
    [DataRow("a;\tWITH\t(X = 1)", "a\tWITH\t(X = 1)", DisplayName = "Ahead of options behind a tab")]
    [DataRow("a;\nWITH\n(X = 1)", "a\nWITH\n(X = 1)", DisplayName = "Ahead of options behind a line feed")]
    [DataRow("a;\rWITH\r(X = 1)", "a\rWITH\r(X = 1)", DisplayName = "Ahead of options behind a carriage return")]
    [DataRow("a /*/ ;) */ )", null, DisplayName = "In a comment that begins with its end's sign")]
    [DataRow("a <> N'' AND b <> N';)'", null, DisplayName = "In a string behind an empty one")]
    [DataRow("a = N';)' AND b = '; WITH (c'", null, DisplayName = "In a string")]
    [DataRow("a = N'it''s;)' AND [b;)]]; WITH (] = 1 AND \"c;)\" = 1", null, DisplayName = "In a name, and in a string behind a doubled quote")]
    [DataRow("a -- b;)\n WITH (X = 1)", null, DisplayName = "In a line comment")]
    [DataRow("a /* b;) /* ; WITH ( */ ;) */ WITH (X = 1)", null, DisplayName = "In a comment that holds another")]
    [DataRow("a; -- it's", null, DisplayName = "With nothing but a comment behind it")]
    [DataRow("(a; AND (b))", null, DisplayName = "In the middle")]
    [DataRow("a;; b; -- c\n;", null, DisplayName = "Two statements, and an empty one")]
    [DataRow("SELECT 1; WITH x AS (SELECT 1 AS a) SELECT a FROM x;", null, DisplayName = "Ahead of a common table expression")]
    [DataRow("a = 1;WITH (X = 1)", null, DisplayName = "One without which two words would be one")]
    [DataRow("a; -- ) WITH (X = 1)", null, DisplayName = "Ahead of a parenthesis in a comment")]
    [DataRow("a; ')", null, DisplayName = "Ahead of a string that does not end")]
    public void A_terminator_that_ends_nothing_is_taken_out(string sql, string? written)
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();
        written ??= sql;

        Assert.AreEqual(written, dialect.Carried(sql));
        Assert.AreEqual("N'" + written.Replace("'", "''", StringComparison.Ordinal) + "'", dialect.StatementConstant(sql));

        // Within the constant it is out already: around it nothing is left to do, however often it is asked.
        var whole = $"EXEC({dialect.StatementConstant(sql)});";
        Assert.AreEqual(whole, dialect.Carried(whole));
    }

    /// <summary>
    /// For every text without a line break, which the provider's literal writes as one constant,
    /// the constant is that literal, character for character, at any length. So the filtered
    /// index, which went from its statement to a constant through the literal until issue 156,
    /// writes the statement it wrote, and a migration scaffolded before reads as before. With a
    /// line break the literal is a <c>CONCAT</c>: the control.
    /// </summary>
    [TestMethod]
    [DataRow("CREATE NONCLUSTERED INDEX [IX_a] ON [Tickets] ([QueueId]) WHERE [Tag] <> N'spam'")]
    [DataRow("CREATE UNIQUE NONCLUSTERED INDEX [IX_it's]]x] ON [dbo].[T] ([A] DESC) INCLUDE ([B]) WHERE [A] IS NOT NULL WITH (FILLFACTOR = 70)")]
    [DataRow("SELECT N'Grüße' + N'' + N''''")]
    [DataRow("")]
    public void Where_the_literal_is_one_constant_the_constant_is_the_literal(string text)
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        foreach (var value in new[] { text, text + new string('x', 4000 - text.Length), text + new string('x', 9000) })
        {
            var literal = dialect.Literal(value).ToString();
            StringAssert.StartsWith(literal, "N'");
            Assert.AreEqual(literal, dialect.StatementConstant(value));
        }

        StringAssert.StartsWith(dialect.Literal(text + "\nx").ToString(), "CONCAT(");
    }

    /// <summary>
    /// What one constant does not carry alike on every way a migration is applied is a finding of the
    /// own model, and is written as it is (#540). A backslash at the end of a line, which the server takes out with the
    /// line break (<c>A_backslash_at_the_end_of_a_line_is_taken_out_of_a_constant</c>), as EF
    /// Core's generator does before it runs a migration's text. And a line that is <c>GO</c>, at
    /// which a tool that cuts a script into batches by its lines may cut inside the constant too.
    /// </summary>
    [TestMethod]
    [DataRow("SELECT 1 \\\nAS x", "backslash", DisplayName = "a backslash before a line feed")]
    [DataRow("SELECT 1 \\\r\nAS x", "backslash", DisplayName = "a backslash before a carriage return")]
    [DataRow("SELECT 1\nGO\nSELECT 2", "GO", DisplayName = "a line that is GO")]
    [DataRow("SELECT 1\r\n  go 2\r\nSELECT 2", "GO", DisplayName = "a line that is GO and a count")]
    [DataRow("GO\nSELECT 2", "GO", DisplayName = "GO first")]
    [DataRow("SELECT 1\n\tGO", "GO", DisplayName = "GO last, behind a tab")]
    [DataRow("SELECT N'a\nb'", "inside a string", DisplayName = "a line break in a string")]
    [DataRow("SELECT N'it''s\r\n'", "inside a string", DisplayName = "a line break in a string behind a doubled quote")]
    [DataRow("SELECT N'a\rb'", "inside a string", DisplayName = "a carriage return in a string")]
    [DataRow("SELECT 1 -- it's\r+ N'a\nb'", "inside a string", DisplayName = "a line break in a string behind a comment that ends at a carriage return")]
    [DataRow("SELECT 1 AS [a\nb]", "delimited name", DisplayName = "a line break in a name in brackets")]
    [DataRow("SELECT 1 AS [a]]\nb]", "delimited name", DisplayName = "a line break in a name behind a doubled bracket")]
    [DataRow("SELECT 1 AS \"a\r\nb\"", "delimited name", DisplayName = "a line break in a name in double quotes")]
    public void A_text_the_constant_cannot_carry_on_every_way_has_a_finding_and_is_written(string text, string reason)
    {
        using var context = Contexts.Of<Models.Bare>();

        var finding = context.Dialect().AgainstAConstant(text);

        Assert.AreEqual("SK3005", finding?.Id);
        StringAssert.Contains(finding!.Message, reason);
        Assert.AreEqual("N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'", context.Dialect().StatementConstant(text), "A snapshot's text is written as it is.");
    }

    /// <summary>
    /// A word that begins with GO, GO later on a line, a backslash before anything but a line
    /// break, and a line break between the words of the statement are taken: a quote in a
    /// comment opens no string, and a doubled quote or bracket ends none.
    /// </summary>
    [TestMethod]
    [DataRow("SELECT N'it''s'\nAS [x]]y]\nFROM t")]
    [DataRow("SELECT N''\nAS x, N'a'\nAS y", DisplayName = "an empty string ahead of a line break")]
    [DataRow("-- it's\nSELECT 1")]
    [DataRow("SELECT 1 /*/ it's */\nAS x", DisplayName = "a quote in a comment that begins with its end's sign")]
    [DataRow("/* it's\n[ */ SELECT 1\nAS x")]
    [DataRow("/* one /* in */ it's */\nSELECT 1", DisplayName = "a quote in a comment, behind the end of one inside it")]
    [DataRow("SELECT N'--'\nAS x")]
    [DataRow("SELECT 1\nGOTO x")]
    [DataRow("SELECT 1 GO\nSELECT 2")]
    [DataRow("SELECT N'a\\b'\nAS x")]
    [DataRow("SELECT 1\n-- GO\nAS x")]
    public void A_text_like_one_that_is_refused_is_taken(string text)
    {
        using var context = Contexts.Of<Models.Bare>();
        Assert.AreEqual("N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'", context.Dialect().StatementConstant(text));
        Assert.IsNull(context.Dialect().AgainstAConstant(text));
    }

    /// <summary>
    /// Why a line break inside a string or a delimited name is refused: EF Core's generator writes
    /// every line break of a migration's text anew when it runs the migration by commands, as the
    /// runtime's own, and writes the text into a script as it is. A string with a carriage return
    /// and a line feed in it is another string on each way. A record of EF Core's: when the
    /// commands keep the text, the refusal can go.
    /// </summary>
    [TestMethod]
    public void A_line_break_is_written_anew_by_EF_Cores_commands()
    {
        using var context = Contexts.Of<Models.Bare>();
        var operation = new SqlOperation { Sql = "EXEC(N'SELECT N''a\r\nb''');" };
        string Written(MigrationsSqlGenerationOptions options)
            => context.GetService<IMigrationsSqlGenerator>().Generate([operation], context.DesignTimeModel(), options).Single().CommandText;

        StringAssert.Contains(Written(MigrationsSqlGenerationOptions.Script), "N''a\r\nb''");
        var byCommands = Written(MigrationsSqlGenerationOptions.Default);
        StringAssert.Contains(byCommands, "N''a" + Environment.NewLine + "b''");
        if (Environment.NewLine != "\r\n") Assert.IsFalse(byCommands.Contains("a\r\nb", StringComparison.Ordinal), byCommands);
    }

    /// <summary>
    /// What <c>SK3005</c> says of a line that is <c>GO</c> (#677): EF Core's generator ends a batch
    /// at such a line between statements and not inside a string, so its commands run the statement
    /// whole, and the script it writes has the line as it is, for the tool that runs it to read. That
    /// the server takes the statement by commands is <c>What_5x_built_is_dropped_and_built_again</c>.
    /// A record of EF Core's.
    /// </summary>
    [TestMethod]
    public void A_line_that_is_GO_inside_a_constant_is_not_cut_by_EF_Cores_commands()
    {
        using var context = Contexts.Of<Models.Bare>();
        const string statement = "CREATE INDEX [ix] ON [T] ([A]) WHERE [A] > 1 /*\nGO\n*/ AND [A] < 9";
        Assert.AreEqual("SK3005", context.Dialect().AgainstAConstant(statement)?.Id);
        string[] Written(string sql, MigrationsSqlGenerationOptions options)
            => [.. context.GetService<IMigrationsSqlGenerator>().Generate([new SqlOperation { Sql = sql }], context.DesignTimeModel(), options).Select(command => command.CommandText.ReplaceLineEndings("\n").Trim())];

        var whole = $"EXEC({context.Dialect().StatementConstant(statement)});";
        CollectionAssert.AreEqual(new[] { whole }, Written(whole, MigrationsSqlGenerationOptions.Default));
        CollectionAssert.AreEqual(new[] { whole }, Written(whole, MigrationsSqlGenerationOptions.Script));

        // Outside a string the same line ends a batch.
        CollectionAssert.AreEqual(new[] { "SELECT 1", "SELECT 2" }, Written("SELECT 1\nGO\nSELECT 2", MigrationsSqlGenerationOptions.Default));
    }
}
