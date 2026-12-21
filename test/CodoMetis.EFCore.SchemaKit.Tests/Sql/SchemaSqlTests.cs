using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Tests.Sql;

/// <summary>
/// What the statement builder writes, on the three providers. Expectations are built with the
/// provider's own <see cref="ISqlGenerationHelper" /> where the point is "as the provider does", and
/// spelled out where the point is that something was delimited or escaped at all.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SchemaSqlTests
{
    private sealed class Plain(DbContextOptions<Plain> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    private static Plain Context(Provider provider)
        => new(new DbContextOptionsBuilder<Plain>().Use(provider).UseSchemaKit().Options);

    private static string Only(SchemaSql sql) => sql.Operations.Single().Sql;

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_statement_delimits_as_the_provider_does_and_ends_with_its_terminator(Provider provider)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();
        var helper  = context.GetService<ISqlGenerationHelper>();
        var sql     = new SchemaSql(dialect);

        var index  = dialect.Identifier("ix people");
        var table  = new TableRef(dialect.Identifier("app"), dialect.Identifier("people"));
        var column = dialect.Identifier("Name");
        sql.Statement($"CREATE INDEX {index} ON {table} ({column})");

        Assert.AreEqual(
            $"CREATE INDEX {helper.DelimitIdentifier("ix people")} ON {helper.DelimitIdentifier("app")}.{helper.DelimitIdentifier("people")} ({helper.DelimitIdentifier("Name")}){helper.StatementTerminator}",
            Only(sql));
        StringAssert.Contains(Only(sql), provider == Provider.SqlServer ? "[ix people]" : "\"ix people\"");
        Assert.IsTrue(Only(sql).EndsWith(';'), "Every provider here ends a statement with a semicolon.");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_name_cannot_break_out_of_its_delimiters(Provider provider)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();
        var sql     = new SchemaSql(dialect);

        var hostile = dialect.Identifier(provider == Provider.SqlServer ? "x]; DROP TABLE t; --" : "x\"; DROP TABLE t; --");
        sql.Statement($"CREATE INDEX {hostile} ON t (c)");

        StringAssert.Contains(Only(sql), provider == Provider.SqlServer ? "[x]]; DROP TABLE t; --]" : "\"x\"\"; DROP TABLE t; --\"");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_qualified_name_carries_its_schema_and_a_default_schema_carries_none(Provider provider)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();
        var helper  = context.GetService<ISqlGenerationHelper>();
        var sql     = new SchemaSql(dialect);

        var index   = dialect.Identifier("ix");
        var tenant  = new TableRef(dialect.Identifier("tenant"), dialect.Identifier("things"));
        var @default = new TableRef(null, dialect.Identifier("things"));
        sql.Statement($"DROP INDEX {tenant.Qualify(index)}");
        sql.Statement($"DROP INDEX {@default.Qualify(index)}");

        Assert.AreEqual($"DROP INDEX {helper.DelimitIdentifier("tenant")}.{helper.DelimitIdentifier("ix")};", sql.Operations[0].Sql);
        Assert.AreEqual($"DROP INDEX {helper.DelimitIdentifier("ix")};", sql.Operations[1].Sql);
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_literal_is_escaped_by_the_provider(Provider provider)
    {
        using var context = Context(provider);
        var sql = new SchemaSql(context.GetService<ISchemaDialect>());

        sql.Statement($"COMMENT ON TABLE t IS {sql.Literal("it's; DROP TABLE t")}");

        StringAssert.Contains(Only(sql), provider == Provider.SqlServer ? "N'it''s; DROP TABLE t'" : "'it''s; DROP TABLE t'");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Fragments_lists_names_operators_and_numbers_compose(Provider provider)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();
        var helper  = context.GetService<ISqlGenerationHelper>();
        var sql     = new SchemaSql(dialect);

        var a = dialect.Identifier("A");
        var b = dialect.Identifier("B");
        var element = sql.Fragment($"{a} WITH {dialect.Operator("&&")}");
        var include = sql.List([a, b]);
        var both    = sql.List([element, sql.Fragment($"{b} {dialect.Name("jsonb_path_ops")}")]);
        sql.Statement($"X ({both}) INCLUDE ({include}) WITH (fillfactor = {70}, pages = {123456789012L}) COLLATE {dialect.Collation("C")}");

        var qa = helper.DelimitIdentifier("A");
        var qb = helper.DelimitIdentifier("B");
        Assert.AreEqual(
            $"X ({qa} WITH &&, {qb} {helper.DelimitIdentifier("jsonb_path_ops")}) INCLUDE ({qa}, {qb}) WITH (fillfactor = 70, pages = 123456789012) COLLATE {helper.DelimitIdentifier("C")};",
            Only(sql));
    }

    [TestMethod]
    public void The_transaction_requirement_is_carried()
    {
        using var context = Context(Provider.Npgsql);
        var sql = new SchemaSql(context.GetService<ISchemaDialect>());

        sql.Statement($"CREATE INDEX CONCURRENTLY x ON t (c)", suppressTransaction: true);
        sql.Statement($"CREATE INDEX y ON t (c)");

        Assert.IsTrue(sql.Operations[0].SuppressTransaction);
        Assert.IsFalse(sql.Operations[1].SuppressTransaction);
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_statement_that_brings_its_own_terminator_is_refused(Provider provider)
    {
        using var context = Context(provider);
        var sql = new SchemaSql(context.GetService<ISchemaDialect>());

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => sql.Statement($"CREATE INDEX x ON t (c);"));

        StringAssert.Contains(error.Message, "appends the provider's statement terminator");
        Assert.IsEmpty(sql.Operations);
    }

    [TestMethod]
    public void An_empty_statement_is_refused()
    {
        using var context = Context(Provider.Sqlite);
        var sql = new SchemaSql(context.GetService<ISchemaDialect>());

        Assert.ThrowsExactly<InvalidOperationException>(() => sql.Statement($"  "));
    }

    /// <summary>
    /// The words inside a value or a delimited name are no drop: an index whose condition compares
    /// a column with them is a statement like any other. What is quoted is quoted by the dialect,
    /// so the test writes it through the dialect too.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_words_of_a_drop_inside_a_value_or_a_name_are_no_drop(Provider provider)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();
        var sql = new SchemaSql(dialect);

        sql.Statement($"CREATE INDEX ix ON t (c) WHERE c = {sql.Literal("DROP TABLE IF EXISTS it's")}");
        sql.Statement($"CREATE INDEX {dialect.Identifier("drop it if exists")} ON t (c)");
        Assert.AreEqual(2, sql.Operations.Count);

        // And outside the quotes it still is one, with a value before it and after it.
        Assert.ThrowsExactly<InvalidOperationException>(() => sql.Statement($"COMMENT ON t IS {sql.Literal("a")}; DROP INDEX IF EXISTS x"));
        Assert.ThrowsExactly<InvalidOperationException>(() => sql.Statement($"ALTER TABLE t DROP CONSTRAINT IF EXISTS {dialect.Identifier("c")}"));
    }

    [TestMethod]
    [DataRow("DROP INDEX IF EXISTS x")]
    [DataRow("ALTER TABLE t DROP CONSTRAINT IF EXISTS c")]
    [DataRow("drop trigger if  exists tr ON t")]
    public void A_drop_that_cannot_fail_is_refused(string statement)
    {
        using var context = Context(Provider.Npgsql);
        var sql = new SchemaSql(context.GetService<ISchemaDialect>());

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => Add(sql, statement));

        StringAssert.Contains(error.Message, "IF EXISTS");
    }

    [TestMethod]
    [DataRow("DROP INDEX x")]
    [DataRow("CREATE EXTENSION IF NOT EXISTS btree_gist")]
    [DataRow("ALTER TABLE t ADD CONSTRAINT drop_if_exists_c CHECK (c > 0)")]
    public void Other_statements_are_not_mistaken_for_one(string statement)
    {
        using var context = Context(Provider.Npgsql);
        var sql = new SchemaSql(context.GetService<ISchemaDialect>());

        Add(sql, statement);

        Assert.AreEqual(statement + ";", Only(sql));
    }

    // ── A statement as one string constant (issue 156) ──

    /// <summary>
    /// A dialect that writes a constant as nobody's database does, so that what the kernel adds
    /// is told from what the dialect writes: it records the text it was asked for.
    /// </summary>
    private sealed class Bracketing(SchemaDialectDependencies dependencies) : SchemaDialect(dependencies)
    {
        public List<string> Asked { get; } = [];

        public override string StatementConstant(string statement)
        {
            Asked.Add(statement);
            return "<<" + statement + ">>";
        }
    }

    private static (SchemaSql Sql, Bracketing Dialect) WithConstants(Provider provider)
    {
        using var context = Context(provider);
        var dialect = new Bracketing(new SchemaDialectDependencies(context.GetService<ISqlGenerationHelper>(), context.GetService<IRelationalTypeMappingSource>()));
        return (new SchemaSql(dialect), dialect);
    }

    /// <summary>
    /// The constant is the dialect's text, of the statement as it was composed, and a fragment
    /// that reads what the statement reads: it goes into a statement through a hole like any
    /// other, and an object whose statement it carries still has its dependencies.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_constant_is_the_dialects_text_and_reads_what_its_statement_reads(Provider provider)
    {
        var (sql, dialect) = WithConstants(provider);
        var table = new TableRef(null, dialect.Identifier("things"));
        var column = new SqlFragment(dialect.Delimit(dialect.Identifier("Name")), [new Dependency.Column(table, dialect.Identifier("Name"), ColumnRole.Condition)], nameToken: "Name", isColumn: true);
        var statement = sql.Fragment($"  CREATE TRIGGER t ON {table} AS\nSELECT {column} FROM inserted\n");

        var constant = sql.StatementConstant(statement);
        sql.Statement($"EXEC({constant})");

        CollectionAssert.AreEqual(new[] { statement.ToString().Trim() }, dialect.Asked, "The dialect is handed the statement, trimmed as a statement is.");
        Assert.AreEqual("<<" + statement.ToString().Trim() + ">>", constant.ToString());
        CollectionAssert.AreEqual(statement.Dependencies.ToList(), constant.Dependencies.ToList());
        Assert.HasCount(1, constant.Dependencies);
        Assert.IsFalse(constant.IsColumn);
        Assert.AreEqual("EXEC(<<" + statement.ToString().Trim() + ">>);", Only(sql));
    }

    /// <summary>
    /// The statement inside is held to what every statement is held to. Inside a constant the
    /// statement that carries it could not see a terminator or a drop, which is quoted there.
    /// The dialect is not asked.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_statement_inside_a_constant_is_held_to_what_a_statement_is_held_to(Provider provider)
    {
        var (sql, dialect) = WithConstants(provider);

        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => sql.StatementConstant(sql.Fragment($"CREATE INDEX x ON t (c);"))).Message, "appends the provider's statement terminator");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => sql.StatementConstant(sql.Fragment($"DROP INDEX IF EXISTS x"))).Message, "IF EXISTS");
        Assert.AreEqual(SchemaKitStrings.EmptyStatement, Assert.ThrowsExactly<InvalidOperationException>(() => sql.StatementConstant(sql.Fragment($" \n "))).Message);
        Assert.AreEqual(SchemaKitStrings.EmptyStatement, Assert.ThrowsExactly<InvalidOperationException>(() => sql.StatementConstant(SqlFragment.Empty)).Message);

        Assert.IsEmpty(dialect.Asked);
        Assert.IsEmpty(sql.Operations);

        // The words of a drop in a value are no drop inside a constant either.
        _ = sql.StatementConstant(sql.Fragment($"CREATE INDEX ix ON t (c) WHERE c = {sql.Literal("DROP TABLE IF EXISTS it's")}"));
        Assert.HasCount(1, dialect.Asked);
    }

    /// <summary>
    /// The kernel's own dialect writes no constant, on any provider: how a database reads one is
    /// that database's rule, and nobody said it of a provider without a package.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_kernels_own_dialect_writes_no_constant(Provider provider)
    {
        using var context = Context(provider);
        var sql = new SchemaSql(context.GetService<ISchemaDialect>());

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => sql.StatementConstant(sql.Fragment($"CREATE INDEX x ON t (c)")));

        Assert.AreEqual(SchemaKitStrings.NoStatementConstant, refused.Message);
    }

    // Test-only: the text of a statement as one literal, the handler driven by hand. A contributor's
    // build reports this call (CA1857, #109): the literal is not a constant, and there is no hole
    // for a string.
    private static void Add(SchemaSql sql, string text)
    {
        var handler = new SqlHandler(text.Length, 0, sql);
#pragma warning disable CA1857 // The rows' statements are data; the refusals they test are the subject.
        handler.AppendLiteral(text);
#pragma warning restore CA1857
        sql.Statement(ref handler);
    }
}
