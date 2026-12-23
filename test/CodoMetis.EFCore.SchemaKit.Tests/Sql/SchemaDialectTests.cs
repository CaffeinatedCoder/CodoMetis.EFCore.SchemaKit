using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Tests.Sql;

/// <summary>The checks a value passes before it can be written into a statement.</summary>
[TestClass]
[DoNotParallelize]
public sealed class SchemaDialectTests
{
    private sealed class Plain(DbContextOptions<Plain> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    private static Plain Context(Provider provider)
        => new(new DbContextOptionsBuilder<Plain>().Use(provider).UseSchemaKit().Options);

    /// <summary>
    /// PostgreSQL shortens a longer name without an error, so two names can become one; SQL Server
    /// refuses it at apply. Either way the place to hear about it is here.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql, 63), DataRow(Provider.SqlServer, 128)]
    public void A_name_longer_than_the_database_keeps_has_a_finding_and_is_not_thrown(Provider provider, int limit)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();
        Assert.AreEqual(limit, context.GetService<IDesignTimeModel>().Model.GetMaxIdentifierLength(), "The premise: the limit the provider states.");

        Assert.AreEqual(limit, dialect.Identifier(new string('a', limit)).Name.Length);
        Assert.IsNull(dialect.Identifier(new string('a', limit)).Finding);
        var finding = dialect.Identifier(new string('a', limit + 1)).Finding;

        Assert.IsInstanceOfType<SchemaDiagnostic.NameTooLong>(finding);
        StringAssert.Contains(finding.Message, $"is {limit + 1} long and this database keeps {limit}");
    }

    /// <summary>
    /// A store type is written into a statement as the model's mapping states it, when it has the
    /// form of one: words, with numbers in parentheses, and brackets for an array, or a name with
    /// its schema, each in double quotes where the model has them. There is no hole for a string,
    /// and a type's name is no way round that: a quote in one is doubled, or it is none.
    /// </summary>
    [TestMethod]
    [DataRow("integer"), DataRow("double precision"), DataRow("numeric(10,2)"), DataRow("numeric(10, 2)"), DataRow("character varying(20)")]
    [DataRow("timestamp(3) with time zone"), DataRow("nvarchar(max)"), DataRow("int"), DataRow("integer[]"), DataRow("TEXT")]
    [DataRow("app.mood"), DataRow("\"Mood\""), DataRow("app.\"Mood\""), DataRow("\"my app\".\"the \"\"mood\"\"\"[]"), DataRow("\"); DROP TABLE t; --\"")]
    public void A_store_type_of_the_usual_form_is_written(string storeType)
    {
        using var context = Context(Provider.Npgsql);

        Assert.AreEqual(storeType, context.GetService<ISchemaDialect>().TypeName(storeType).ToString());
    }

    [TestMethod]
    [DataRow("integer); DROP TABLE t; --"), DataRow("\"Mood"), DataRow("Mood\""), DataRow("\"a\"b\""), DataRow("\"\""), DataRow("\"a\nb\""), DataRow("a.b.c"), DataRow(".mood"), DataRow("app."), DataRow("my-type"), DataRow("numeric(10,2,3)"), DataRow("integer "), DataRow(" integer")]
    [DataRow("numeric(a)"), DataRow("text'"), DataRow("int4range(1)(2)"), DataRow("a--b"), DataRow("varchar()")]
    [DataRow("integer\n"), DataRow("integer\r\n"), DataRow("numeric(10,2)\n")] // Issue 401: a dollar sign matches ahead of a line break that ends the text.
    public void Anything_else_is_no_store_type(string storeType)
    {
        using var context = Context(Provider.Npgsql);

        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<ISchemaDialect>().TypeName(storeType));
        StringAssert.Contains(refusal.Message, "cannot be written into a statement as a store type");
    }

    /// <summary>
    /// SQLite states no limit, and EF Core's answer for a model without one is 32767. A long name is
    /// simply accepted there, as the database accepts it.
    /// </summary>
    [TestMethod]
    public void A_provider_that_states_no_limit_gets_ef_cores_default()
    {
        using var context = Context(Provider.Sqlite);
        Assert.AreEqual(short.MaxValue, context.GetService<IDesignTimeModel>().Model.GetMaxIdentifierLength(), "The premise: SQLite states no limit.");

        Assert.AreEqual(500, context.GetService<ISchemaDialect>().Identifier(new string('a', 500)).Name.Length);
    }

    [TestMethod]
    public void A_dialect_built_with_no_limit_checks_none()
    {
        using var context = Context(Provider.Npgsql);
        var unlimited = new SchemaDialect(new SchemaDialectDependencies(
            context.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>(),
            context.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalTypeMappingSource>()));

        Assert.AreEqual(100_000, unlimited.Identifier(new string('a', 100_000)).Name.Length);
    }

    [TestMethod]
    [DataRow("="), DataRow("&&"), DataRow("<>"), DataRow("-|-"), DataRow("@>"), DataRow("~~*")]
    public void An_operator_is_accepted(string token)
    {
        using var context = Context(Provider.Npgsql);
        Assert.AreEqual(token, context.GetService<ISchemaDialect>().Operator(token).Token);
    }

    [TestMethod]
    [DataRow("= 1; DROP TABLE t"), DataRow("LIKE"), DataRow("=--"), DataRow("/*"), DataRow("= "), DataRow("(")]
    [DataRow("&&\n"), DataRow("&&\r\n")] // Issue 401: a dollar sign matches ahead of a line break that ends the text.
    public void Anything_else_is_not_an_operator(string token)
    {
        using var context = Context(Provider.Npgsql);
        Assert.ThrowsExactly<ArgumentException>(() => context.GetService<ISchemaDialect>().Operator(token));
    }

    /// <summary>
    /// A name the database defines is written as the provider delimits an identifier, whatever
    /// it holds: no rule of the kernel's own says which name is safe bare, since a word a
    /// database reserves looks like any other (issue 284, and <c>primary</c> on SQL Server,
    /// Msg 156). Npgsql's helper leaves a lower-case name bare, which is its rule and not the
    /// kernel's.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "jsonb_path_ops", "\"C\"", "\"primary\"", "\"a\"\"b]\"")]
    [DataRow(Provider.SqlServer, "[jsonb_path_ops]", "[C]", "[primary]", "[a\"b]]]")]
    [DataRow(Provider.Sqlite, "\"jsonb_path_ops\"", "\"C\"", "\"primary\"", "\"a\"\"b]\"")]
    public void A_name_the_database_defines_is_written_as_the_provider_delimits_an_identifier(Provider provider, string lower, string upper, string reserved, string delimiters)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();
        var helper = context.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>();
        string Written(string name) => dialect.Delimit(dialect.Name(name));

        Assert.AreEqual(lower, Written("jsonb_path_ops"));
        Assert.AreEqual(upper, Written("C"));
        Assert.AreEqual(reserved, Written("primary"));
        Assert.AreEqual(delimiters, Written("a\"b]"));

        foreach (var name in new[] { "jsonb_path_ops", "C", "en-US-x-icu", "primary", "x; DROP TABLE t", "a\"b]", "line\nbreak" })
        {
            Assert.IsFalse(dialect.Name(name).IsBare, name);
            Assert.AreEqual(helper.DelimitIdentifier(name), Written(name), name);
        }
    }

    /// <summary>A dialect that writes a collation bare, as a package's does: the one way to the kernel's bare name from outside it.</summary>
    private sealed class BareCollations(SchemaDialectDependencies dependencies) : SchemaDialect(dependencies)
    {
        public override SqlName Collation(string name) => BareName(name);
    }

    private static BareCollations Bare(Plain context) => new(new SchemaDialectDependencies(
        context.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>(),
        context.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalTypeMappingSource>()));

    /// <summary>
    /// A bare name is written as it is, on every provider, and is made only of what can be
    /// nothing but one word: ASCII letters, digits and underscores, the first no digit. Nothing
    /// stands between a bare name and the statement, so everything else is refused where the
    /// name is made.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_bare_name_is_written_as_it_is_and_is_one_word_or_refused(Provider provider)
    {
        using var context = Context(provider);
        var dialect = Bare(context);

        foreach (var name in new[] { "Latin1_General_100_CI_AS_SC_UTF8", "NOCASE", "C", "_x1", "primary" })
        {
            Assert.IsTrue(dialect.Collation(name).IsBare, name);
            Assert.AreEqual(name, dialect.Collation(name).Name);
            Assert.AreEqual(name, dialect.Delimit(dialect.Collation(name)), name);
        }

        foreach (var name in new[]
                 {
                     "en-US-x-icu", "x; DROP TABLE t", "C;", "a b", " C", "C ", "C\n", "C\r\n", "\nC", "1abc", "a]b", "[C]", "\"C\"", "a.b", "a$b", "a--b",
                     "a/*b", "C'", "ä", "Ｃ", "a\u0661", "a\0b",
                 })
        {
            var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Collation(name), $"'{name}' was made a bare name.");
            StringAssert.Contains(refusal.Message, "cannot be written into a statement without delimiters");
        }

        Assert.ThrowsExactly<ArgumentException>(() => dialect.Collation(""));
        Assert.ThrowsExactly<ArgumentNullException>(() => dialect.Collation(null!));

        // In a statement, through the hole, it is the same text.
        var sql = new SchemaSql(dialect);
        sql.Statement($"X COLLATE {dialect.Collation("Latin1_General_100_CI_AS")}");
        Assert.AreEqual("X COLLATE Latin1_General_100_CI_AS;", sql.Operations.Single().Sql);
    }

    /// <summary>
    /// The kernel's own dialect makes a collation the name it makes of any other, delimited:
    /// it is how EF Core Relational's generator writes a column's collation, asked here by
    /// itself with each provider's services. SQLite's and Npgsql's own generators write it the
    /// same way. SQL Server's writes it bare, and so its package's dialect does and not this
    /// one.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Sqlite, true), DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, false)]
    public void The_kernels_collation_is_written_as_EF_Core_Relationals_generator_writes_one(Provider provider, bool providersToo)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();
        var relational = new Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerator(
            context.GetService<Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGeneratorDependencies>());
        var providers = context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsSqlGenerator>();

        // SQL Server's generator refuses a name that is not letters, digits and underscores.
        foreach (var collation in providersToo ? ["Some_Collation_100_CI", "en-US-x-icu", "C"] : new[] { "Some_Collation_100_CI", "C" })
        {
            Assert.IsFalse(dialect.Collation(collation).IsBare);
            Assert.AreEqual(dialect.Name(collation), dialect.Collation(collation));
            var ours = dialect.Delimit(dialect.Collation(collation));

            StringAssert.Contains(Written(relational, collation), $" COLLATE {ours}");

            var written = Written(providers, collation);
            StringAssert.Contains(written, "COLLATE ", "The premise: the provider's generator writes the collation.");
            Assert.AreEqual(providersToo, written.Contains($"COLLATE {ours}", StringComparison.Ordinal), written);
            if (!providersToo) StringAssert.Contains(written, $"COLLATE {collation}");
        }

        static string Written(Microsoft.EntityFrameworkCore.Migrations.IMigrationsSqlGenerator generator, string collation) => generator.Generate(
        [
            new Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation
            {
                Table = "t", Name = "c", ClrType = typeof(string), ColumnType = "text", IsNullable = true, Collation = collation,
            },
        ]).Single().CommandText;
    }

    /// <summary>A dialect that says a rule of its own for a name, and nothing for a collation.</summary>
    private sealed class ShortNames(SchemaDialectDependencies dependencies) : SchemaDialect(dependencies)
    {
        public override SqlName Name(string name)
            => name.Length > 5 ? throw new InvalidOperationException($"'{name}' is longer than five.") : base.Name(name);
    }

    /// <summary>
    /// The kernel's collation is what the dialect's own <c>Name</c> makes of it, and not what
    /// the kernel's makes: a dialect that overrides <c>Name</c> alone, with a limit as
    /// PostgreSQL's and SQL Server's have one, has said it for a collation too. Made past
    /// <c>Name</c>, a collation longer than the database keeps would be written.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_dialect_that_overrides_Name_alone_has_said_it_for_a_collation_too(Provider provider)
    {
        using var context = Context(provider);
        var dialect = new ShortNames(new SchemaDialectDependencies(
            context.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>(),
            context.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalTypeMappingSource>()));

        Assert.AreEqual(dialect.Name("abcde"), dialect.Collation("abcde"));
        Assert.AreEqual(dialect.Delimit(dialect.Name("abcde")), dialect.Delimit(dialect.Collation("abcde")));
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Name("abcdef")).Message, "is longer than five");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Collation("abcdef")).Message, "is longer than five");

        // The control: the kernel's own dialect has no such limit.
        Assert.AreEqual("abcdef", context.GetService<ISchemaDialect>().Collation("abcdef").Name);
    }

    /// <summary>A name the database defines has a text: an empty one would be written as an empty pair of delimiters.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_name_the_database_defines_is_not_empty(Provider provider)
    {
        using var context = Context(provider);
        var dialect = context.GetService<ISchemaDialect>();

        Assert.ThrowsExactly<ArgumentException>(() => dialect.Name(""));
        Assert.ThrowsExactly<ArgumentNullException>(() => dialect.Name(null!));
        Assert.ThrowsExactly<ArgumentException>(() => dialect.Collation(""));
        Assert.ThrowsExactly<ArgumentNullException>(() => dialect.Collation(null!));
    }

    /// <summary>
    /// SQLite takes a collation as the kernel's dialect writes it, in an index's key, and uses
    /// it: under <c>NOCASE</c> a unique index refuses a second row that differs in case alone.
    /// The control is the same index without the collation, which takes the row.
    /// </summary>
    [TestMethod]
    public void SQLite_takes_a_collation_as_the_kernels_dialect_writes_it()
    {
        using var context = Context(Provider.Sqlite);
        var dialect = context.GetService<ISchemaDialect>();
        var sql = new SchemaSql(dialect);
        sql.Statement($"CREATE UNIQUE INDEX {dialect.Identifier("ix")} ON {dialect.Identifier("t")} ({dialect.Identifier("a")} COLLATE {dialect.Collation("NOCASE")})");
        Assert.AreEqual("CREATE UNIQUE INDEX \"ix\" ON \"t\" (\"a\" COLLATE \"NOCASE\");", sql.Operations.Single().Sql);

        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        Run("CREATE TABLE t (a TEXT); CREATE TABLE plain (a TEXT); CREATE UNIQUE INDEX ix_plain ON plain (a)");
        Run(sql.Operations.Single().Sql);
        Run("INSERT INTO t VALUES ('a'); INSERT INTO plain VALUES ('a'); INSERT INTO plain VALUES ('A')");

        var refused = Assert.ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>(() => Run("INSERT INTO t VALUES ('A')"));
        Assert.AreEqual(19, refused.SqliteErrorCode, refused.Message);

        void Run(string statement)
        {
            using var command = connection.CreateCommand();
            command.CommandText = statement;
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// A closed union: this switch has no discard arm and compiles, and a fourth case would make it
    /// an error here and in every contributor at once.
    /// </summary>
    [TestMethod]
    public void A_scope_is_one_of_three()
    {
        using var context = Context(Provider.Npgsql);
        var dialect = context.GetService<ISchemaDialect>();
        SchemaScope[] scopes =
        [
            new SchemaScope.Table(new TableRef(null, dialect.Identifier("t"))),
            new SchemaScope.Schema(dialect.Identifier("app")),
            new SchemaScope.Database(),
        ];

        var described = scopes.Select(s => s switch
        {
            SchemaScope.Table t => $"table {t.Ref}",
            SchemaScope.Schema s2 => $"schema {s2.Name}",
            SchemaScope.Database => "database",
        }).ToList();

        CollectionAssert.AreEqual(new[] { "table t", "schema app", "database" }, described);
    }
}
