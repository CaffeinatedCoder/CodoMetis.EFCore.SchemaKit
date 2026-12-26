using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// What SQL Server's dialect says, as SQL Server 2022 says it (#377). Each test asks the dialect
/// and the server the same question: what is refused here is what the dialect calls taken twice,
/// and what is taken here it lets through.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerDialectLiveTests
{
    // ── Where the server keeps a name ──

    private enum Placed
    {
        /// <summary>The second object is on the table the first is on, or is.</summary>
        OnTheSameTable,

        /// <summary>On another table of the same schema, or in the same schema.</summary>
        OnAnotherTable,

        /// <summary>On a table of another schema, or in another schema.</summary>
        InAnotherSchema,
    }

    private static readonly SchemaModelObject[] Kinds = Enum.GetValues<SchemaModelObject>();

    private static bool IsOfTheSchema(SchemaModelObject kind) => kind is SchemaModelObject.Table or SchemaModelObject.Sequence;

    private const string Columns = "(Id int NOT NULL, A int NOT NULL, B int NOT NULL)";

    /// <summary>The statement that creates an object of a kind under a name, and the table the dialect is asked about for it.</summary>
    private static (TableRef Table, string Sql) Create(ISchemaDialect dialect, SchemaModelObject kind, string schema, string host, string name, string column)
    {
        var on = $"[{schema}].[{host}]";
        var attached = new TableRef(dialect.Identifier(schema), dialect.Identifier(host));
        var itself = new TableRef(dialect.Identifier(schema), dialect.Identifier(name));

        return kind switch
        {
            SchemaModelObject.Table            => (itself, $"CREATE TABLE [{schema}].[{name}] {Columns}"),
            SchemaModelObject.Sequence         => (itself, $"CREATE SEQUENCE [{schema}].[{name}]"),
            SchemaModelObject.Index            => (attached, $"CREATE INDEX [{name}] ON {on} ([{column}])"),
            SchemaModelObject.PrimaryKey       => (attached, $"ALTER TABLE {on} ADD CONSTRAINT [{name}] PRIMARY KEY NONCLUSTERED (Id)"),
            SchemaModelObject.UniqueConstraint => (attached, $"ALTER TABLE {on} ADD CONSTRAINT [{name}] UNIQUE ([{column}])"),
            SchemaModelObject.ForeignKey       => (attached, $"ALTER TABLE {on} ADD CONSTRAINT [{name}] FOREIGN KEY ([{column}]) REFERENCES dbo.Principal (Id)"),
            SchemaModelObject.CheckConstraint  => (attached, $"ALTER TABLE {on} ADD CONSTRAINT [{name}] CHECK ([{column}] > 0)"),
            _                                  => throw new InvalidOperationException($"No statement for {kind}: the contract gained a kind, and this test has to create one."),
        };
    }

    /// <summary>
    /// Every kind of object EF Core names, created under a name that another kind holds already:
    /// on the same table, on another table of the schema, and in another schema. The dialect says
    /// which namespaces each of the two takes; where they share one the server refuses the second
    /// object, with Msg 2714 for an object of the schema and Msg 1913 for an index of the table,
    /// and where they share none it takes it.
    /// </summary>
    [TestMethod]
    public void Each_claim_is_refused_or_taken_by_the_server_as_the_dialect_says()
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        database.Execute("CREATE SCHEMA other");
        database.Execute("CREATE TABLE dbo.Principal (Id int NOT NULL CONSTRAINT PK_Principal PRIMARY KEY)");

        List<string> rows = [];
        List<string> disagreed = [];
        var number = 0;

        foreach (var first in Kinds)
        foreach (var second in Kinds)
        foreach (var placed in Enum.GetValues<Placed>())
        {
            // An object of the schema is on no table: for it, the same table and another one are one case.
            if (placed == Placed.OnTheSameTable && (IsOfTheSchema(second) || first == SchemaModelObject.Sequence)) continue;

            // A table has one primary key, whatever its name (Msg 1779).
            if (placed == Placed.OnTheSameTable && first == SchemaModelObject.PrimaryKey && second == SchemaModelObject.PrimaryKey) continue;

            number++;
            var name = $"N{number}";
            var (own, other, elsewhere) = ($"H{number}a", $"H{number}b", $"H{number}c");
            database.Execute($"CREATE TABLE dbo.[{own}] {Columns}; CREATE TABLE dbo.[{other}] {Columns}; CREATE TABLE other.[{elsewhere}] {Columns};");

            var before = Create(dialect, first, "dbo", own, name, "A");
            database.Execute(before.Sql);

            // The table the first object is on, which for a table is the table itself.
            var sameTable = first == SchemaModelObject.Table ? name : own;
            var after = placed switch
            {
                Placed.OnTheSameTable  => Create(dialect, second, "dbo", sameTable, name, "B"),
                Placed.OnAnotherTable  => Create(dialect, second, "dbo", other, name, "B"),
                _                      => Create(dialect, second, "other", elsewhere, name, "B"),
            };

            var identifier = dialect.Identifier(name);
            var shared = dialect.Claims(first, before.Table, identifier).Intersect(dialect.Claims(second, after.Table, identifier)).ToList();
            int? said = shared.Any(claim => ReferenceEquals(claim.Kind, SqlServerNameKinds.SchemaObject)) ? 2714
                : shared.Any(claim => ReferenceEquals(claim.Kind, SqlServerNameKinds.Index)) ? 1913
                : null;

            var refused = database.Refused(after.Sql);

            var row = $"{first}, then {second} {placed}: the dialect says {said?.ToString() ?? "taken"}, the server {refused?.ToString() ?? "took it"}";
            rows.Add(row);
            if (said != refused) disagreed.Add(row);
        }

        Assert.AreEqual(0, disagreed.Count, string.Join("\n", disagreed));

        // The premise: the cases were run, and both answers occur among them.
        Assert.AreEqual(127, rows.Count, string.Join("\n", rows));
        Assert.IsTrue(rows.Any(row => row.EndsWith("the server 2714", StringComparison.Ordinal)), "No object of the schema was refused.");
        Assert.IsTrue(rows.Any(row => row.EndsWith("the server 1913", StringComparison.Ordinal)), "No index of a table was refused.");
        Assert.IsTrue(rows.Any(row => row.EndsWith("the server took it", StringComparison.Ordinal)), "Nothing was taken.");
    }

    /// <summary>
    /// A default with a constraint name is an object of the schema like every constraint
    /// (Msg 2714) and no index (#392), which is the premise of what the dialect claims for it:
    /// <c>SqlServerDefaultConstraintTests</c> holds the claim without a server. The names the
    /// server has for a model's defaults are the ones the dialect claims, and a default the model
    /// does not name is not claimed.
    /// </summary>
    [TestMethod]
    public void A_named_default_constraint_is_an_object_of_the_schema_under_the_name_the_dialect_claims()
    {
        using var database = new LiveDatabase();
        using (var context = Contexts.Of<DefaultConstraintModels.EveryDefaultNamed>(database.ConnectionString))
        {
            context.Database.EnsureCreated();
            CollectionAssert.AreEquivalent(
                database.Column("SELECT CONCAT(SCHEMA_NAME(schema_id), '.', name) FROM sys.default_constraints"),
                context.Dialect().ProviderClaims(context.Relational())
                    .Select(claimed => $"{((SchemaScope.Schema)claimed.Claim.Scope).Name?.Name ?? "dbo"}.{claimed.Claim.Name.Name}").ToList());
        }

        Assert.AreEqual(2714, database.Refused("ALTER TABLE Invoices ADD CONSTRAINT DF_Orders_Total CHECK (Id > 0)"));
        Assert.AreEqual(2714, database.Refused("CREATE TABLE DF_Orders_Total (Id int)"));
        Assert.IsNull(database.Refused("CREATE INDEX DF_Orders_Total ON Invoices (Id)"));

        // The migration the diff refuses, on the server.
        Assert.AreEqual(2714, database.Refused("ALTER TABLE Invoices ADD CONSTRAINT DF_Orders_Total DEFAULT (1) FOR Total"));

        using var unnamed = new LiveDatabase();
        using (var context = Contexts.Of<DefaultConstraintModels.NoDefaultNamed>(unnamed.ConnectionString)) context.Database.EnsureCreated();
        Assert.AreEqual(1, unnamed.Column("SELECT name FROM sys.default_constraints WHERE is_system_named = 1").Count);
    }

    // ── A table without a schema ──

    /// <summary>
    /// The premise of <c>DefaultSchema</c>, on what EF Core creates through SchemaKit's generator
    /// for a model that names no schema: for the owner of a database every object is in
    /// <c>dbo</c>, and the name of a table there is taken whether a statement says the schema or not.
    /// </summary>
    [TestMethod]
    public void What_a_model_without_a_schema_creates_is_in_dbo()
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<Models.Sales>(database.ConnectionString);

        context.GetService<IRelationalDatabaseCreator>().CreateTables();

        CollectionAssert.AreEqual(
            new[] { "dbo.Customers", "dbo.OrderNumbers", "dbo.Orders" },
            database.Column(
                """
                SELECT SCHEMA_NAME(schema_id) + N'.' + name FROM sys.objects
                WHERE type IN ('U', 'SO') AND is_ms_shipped = 0 ORDER BY name
                """));
        Assert.AreEqual(context.Dialect().DefaultSchema!.Name, database.Column("SELECT SCHEMA_NAME()").Single());
        Assert.AreEqual(2714, database.Refused("CREATE TABLE dbo.Orders (Id int)"));
        Assert.AreEqual(2714, database.Refused("CREATE TABLE Orders (Id int)"));
    }

    /// <summary>
    /// A table moved back to the default schema is moved by what the generator writes for the
    /// operation, into the schema <c>DefaultSchema</c> names. That is why the dialect has no rule
    /// for the move, where PostgreSQL's has one (#105).
    /// </summary>
    [TestMethod]
    public void A_move_back_to_the_default_schema_lands_in_dbo()
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<Models.Bare>(database.ConnectionString);
        database.Execute("CREATE SCHEMA sales");
        database.Execute("CREATE TABLE sales.Orders (Id int NOT NULL)");

        database.ExecuteScript(SqlServerOperationEffectTests.Generated(
            context, new RenameTableOperation { Name = "Orders", Schema = "sales", NewName = "Orders", NewSchema = null }));

        CollectionAssert.AreEqual(new[] { "dbo" }, database.Column("SELECT SCHEMA_NAME(schema_id) FROM sys.tables WHERE name = N'Orders'"));
    }

    /// <summary>
    /// A record of what the server is left with when the move is not written: a migration whose
    /// designer file was deleted has a target model that does not say which EF Core scaffolded
    /// it, and EF Core's generator then writes nothing for a move back to the default schema
    /// (<c>Without_a_target_model_the_move_back_is_not_written</c>). Applied by the migrator,
    /// the table stays in its schema, the next statement that names it in the default schema is
    /// refused (Msg 1088), and the migration is rolled back and not recorded: nothing is lost.
    /// With the designer the same migration applies and the table is in <c>dbo</c>, which is
    /// the control.
    /// </summary>
    /// <remarks>
    /// It is EF Core's rule for its own operation, the same on a context without SchemaKit, so
    /// the dialect says a moved table for the operation and has no rule for this case. When
    /// this fails without the designer, EF Core writes the move without it, and the record goes.
    /// </remarks>
    [TestMethod, DataRow(false), DataRow(true)]
    public void Without_its_designer_a_move_back_leaves_the_table_and_the_migration_fails(bool withItsDesigner)
    {
        using var database = new LiveDatabase();
        using var context = MovedBack.Of(database.ConnectionString);
        MovedBack.WithItsDesigner = withItsDesigner;
        try
        {
            context.Database.Migrate(MovedBack.InASchema);

            int? refused = null;
            try
            {
                context.Database.Migrate();
            }
            catch (SqlException exception)
            {
                refused = exception.Number;
            }

            var schema = database.Column("SELECT SCHEMA_NAME(schema_id) FROM sys.tables WHERE name = N'Orders'");
            var indexes = database.Column("SELECT name FROM sys.indexes WHERE object_id = (SELECT object_id FROM sys.tables WHERE name = N'Orders') ORDER BY name");
            var history = database.Column("SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId");

            if (withItsDesigner)
            {
                Assert.IsNull(refused);
                CollectionAssert.AreEqual(new[] { "dbo" }, schema);
                CollectionAssert.AreEqual(new[] { "IX_Orders_Id", "PK_Orders" }, indexes);
                CollectionAssert.AreEqual(new[] { MovedBack.InASchema, MovedBack.BackToTheDefault }, history);
            }
            else
            {
                Assert.AreEqual(1088, refused);
                CollectionAssert.AreEqual(new[] { "sales" }, schema);
                CollectionAssert.AreEqual(new[] { "PK_Orders" }, indexes);
                CollectionAssert.AreEqual(new[] { MovedBack.InASchema }, history);
            }
        }
        finally
        {
            MovedBack.WithItsDesigner = false;
        }
    }

    // ── How long a name is ──

    /// <summary>
    /// The server takes a name of 128 and refuses one of 129 (Msg 103), counted as the dialect
    /// counts: a character outside the Basic Multilingual Plane is two. The model here states a
    /// longer limit, so the limit asked of the server is the dialect's own and not the 128 EF
    /// Core's convention writes into a model.
    /// </summary>
    [TestMethod]
    public void The_server_keeps_128_of_a_name_as_the_dialect_counts_them()
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<Models.ALongerLimitOfItsOwn>();
        var dialect = context.Dialect();
        database.Execute("CREATE TABLE Orders (Id int NOT NULL)");

        string[] names =
        [
            new('a', 128),
            new('a', 129),
            new('ä', 128),
            new('ä', 129),
            string.Concat(Enumerable.Repeat("😀", 64)),
            string.Concat(Enumerable.Repeat("😀", 64)) + "a",
        ];

        foreach (var name in names)
        {
            var taken = dialect.Identifier(name).Finding is null;

            var refused = database.Refused($"CREATE INDEX [{name}] ON Orders (Id)");
            Assert.AreEqual(taken ? null : 103, refused, $"A name of {name.Length} UTF-16 code units, '{name[..2]}…'");

            // What was taken is kept whole: nothing was shortened.
            if (taken) Assert.AreEqual(1, database.Column($"SELECT name FROM sys.indexes WHERE name = N'{name}'").Count);
        }
    }

    // ── A name the database defines ──

    /// <summary>
    /// A name the database defines is taken in brackets where it is an identifier: a filegroup,
    /// whose name <c>primary</c> is refused bare (Msg 156). A collation is no identifier: in
    /// brackets it is refused (Msg 102) and bare it is taken, so the dialect makes it by a
    /// member of its own (#397, decided with #200), and the column has the collation that was
    /// named.
    /// </summary>
    [TestMethod]
    public void A_name_the_database_defines_is_taken_in_brackets_unless_it_is_a_collation()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE Orders (Id int NOT NULL, Number nvarchar(40) NOT NULL)");

        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        var lower = dialect.Delimit(dialect.Name("primary"));
        Assert.AreEqual("[primary]", lower);
        Assert.IsNull(database.Refused($"CREATE INDEX IX_lower ON Orders (Id) ON {lower}"));
        Assert.IsNull(database.Refused($"CREATE INDEX IX_upper ON Orders (Id) ON {dialect.Delimit(dialect.Name("PRIMARY"))}"));
        Assert.AreEqual(156, database.Refused("CREATE INDEX IX_bare ON Orders (Id) ON primary"));

        var collation = dialect.Delimit(dialect.Collation("Latin1_General_100_CS_AS"));
        Assert.AreEqual("Latin1_General_100_CS_AS", collation);
        Assert.IsNull(database.Refused($"SELECT Id FROM Orders WHERE Number = N'a' COLLATE {collation}"));
        Assert.IsNull(database.Refused($"ALTER TABLE Orders ADD Note nvarchar(40) COLLATE {collation} NULL"));
        CollectionAssert.AreEqual(
            new[] { "Latin1_General_100_CS_AS" },
            database.Column("SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID(N'Orders') AND name = N'Note'"));
        Assert.AreEqual(102, database.Refused("SELECT Id FROM Orders WHERE Number = N'a' COLLATE [Latin1_General_100_CS_AS]"));

        // The control: the kernel's own dialect, which writes a name as this one does and a
        // collation as a name, EF Core Relational's rule, which the server refuses.
        using var alone = Contexts.KernelAlone<Models.Bare>();
        Assert.AreEqual(lower, alone.Dialect().Delimit(alone.Dialect().Name("primary")));
        var kernels = alone.Dialect().Delimit(alone.Dialect().Collation("Latin1_General_100_CS_AS"));
        Assert.AreEqual("[Latin1_General_100_CS_AS]", kernels);
        Assert.AreEqual(102, database.Refused($"ALTER TABLE Orders ADD Third nvarchar(40) COLLATE {kernels} NULL"));
    }

    /// <summary>
    /// A bare name is letters, digits and underscores, and the dialect refuses any other name
    /// for a collation. That refuses no collation the server has: each of them is made, and is
    /// written as the server names it.
    /// </summary>
    [TestMethod]
    public void Every_collation_of_the_server_is_a_name_the_dialect_writes_bare()
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        var collations = database.Column("SELECT name FROM sys.fn_helpcollations()");

        Assert.IsGreaterThan(1000, collations.Count, "The premise: the server lists its collations.");
        foreach (var name in collations) Assert.AreEqual(name, dialect.Delimit(dialect.Collation(name)));
    }

    /// <summary>
    /// A bare name can be a word the server reserves, and nothing here knows the server's words.
    /// Behind <c>COLLATE</c> such a word is refused: it is read as no order of a key and as no
    /// other clause, so a collation that is no collation fails where the migration is applied.
    /// </summary>
    [TestMethod]
    [DataRow("primary"), DataRow("asc"), DataRow("desc"), DataRow("null"), DataRow("not_a_collation")]
    public void A_word_that_is_no_collation_is_refused_by_the_server_where_a_collation_stands(string word)
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE Orders (Id int NOT NULL, Number nvarchar(40) NOT NULL)");

        using var context = Contexts.Of<Models.Bare>();
        var collation = context.Dialect().Delimit(context.Dialect().Collation(word));

        Assert.AreEqual(word, collation);
        Assert.IsNotNull(database.Refused($"SELECT Id FROM Orders ORDER BY Number COLLATE {collation}"), "ORDER BY");
        Assert.IsNotNull(database.Refused($"ALTER TABLE Orders ADD Note nvarchar(40) COLLATE {collation}"), "ADD");
        Assert.IsEmpty(database.Column("SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'Orders') AND name = N'Note'"));
    }

    // ── A statement outside a transaction ──

    private static string Script(MigrationsSqlGenerationOptions options)
    {
        using var context = Scripted.Of();
        return context.GetService<IMigrator>().GenerateScript(options: options);
    }

    private static void IsApplied(LiveDatabase database)
    {
        CollectionAssert.AreEqual(new[] { "ON" }, database.Column("SELECT snapshot_isolation_state_desc FROM sys.databases WHERE name = DB_NAME()"));
        CollectionAssert.AreEqual(new[] { Scripted.SnapshotIsolation }, database.Column("SELECT MigrationId FROM __EFMigrationsHistory"));
        CollectionAssert.AreEqual(new[] { "Orders" }, database.Column("SELECT name FROM sys.tables WHERE name <> N'__EFMigrationsHistory'"));
    }

    /// <summary>
    /// The dialect refuses no way of applying a migration that holds a statement outside a
    /// transaction. Here is one the server refuses inside a transaction, stamped as SchemaKit
    /// stamps its own, in the script EF Core's migrator writes: plain, and idempotent, which is
    /// applied a second time and changes nothing.
    /// </summary>
    [TestMethod, DataRow(false, DisplayName = "a script"), DataRow(true, DisplayName = "an idempotent script")]
    public void A_script_carries_a_statement_outside_a_transaction(bool idempotent)
    {
        var script = Script(idempotent ? MigrationsSqlGenerationOptions.Idempotent : MigrationsSqlGenerationOptions.Default);
        StringAssert.Contains(script, "ALLOW_SNAPSHOT_ISOLATION ON");
        Assert.AreEqual(idempotent, script.Contains("IF NOT EXISTS", StringComparison.Ordinal));

        using var database = new LiveDatabase();
        CollectionAssert.AreEqual(new[] { "OFF" }, database.Column("SELECT snapshot_isolation_state_desc FROM sys.databases WHERE name = DB_NAME()"));

        database.ExecuteScript(script);
        IsApplied(database);

        if (!idempotent) return;

        database.ExecuteScript(script);
        IsApplied(database);
    }

    /// <summary>The same migration applied by commands, as <c>dotnet ef database update</c> and a bundle apply it.</summary>
    [TestMethod]
    public void The_migrators_commands_carry_a_statement_outside_a_transaction()
    {
        using var database = new LiveDatabase();
        using var context = Scripted.Of(database.ConnectionString);

        context.Database.Migrate();

        IsApplied(database);
    }

    /// <summary>
    /// The control: the same statement written into the migration's transaction is refused by the
    /// server (Msg 226), so the test above passes for the suppression and not for the statement.
    /// </summary>
    [TestMethod]
    public void Inside_the_transaction_the_server_refuses_the_statement()
    {
        Scripted.OutsideATransaction = false;
        try
        {
            using var database = new LiveDatabase();

            var refused = Assert.ThrowsExactly<SqlException>(() => database.ExecuteScript(Script(MigrationsSqlGenerationOptions.Idempotent)));

            Assert.AreEqual(226, refused.Number, refused.Message);
            CollectionAssert.AreEqual(new[] { "OFF" }, database.Column("SELECT snapshot_isolation_state_desc FROM sys.databases WHERE name = DB_NAME()"));
        }
        finally
        {
            Scripted.OutsideATransaction = true;
        }
    }

    // ── An alter the generator writes as a dropped column ──

    /// <summary>
    /// Why the dialect has to say a dropped column: what the generator writes for a column that
    /// becomes computed is refused by the server under an index that reads the column
    /// (Msg 5074), and applies without one. An object that reads the column has to be out of the
    /// way first, which its contributor can answer only when it hears of a drop.
    /// </summary>
    [TestMethod]
    public void A_column_dropped_for_an_alter_is_refused_under_an_index_that_reads_it()
    {
        using var context = Contexts.Of<Models.Bare>();
        var alter = SqlServerOperationEffectTests.Alter(now: a => a.ComputedColumnSql = "N'x'");
        Assert.IsInstanceOfType<BaseChange.ColumnDropped>(((OperationEffect.Changes)context.Dialect().EffectOf(alter)).List.Single());
        var statements = SqlServerOperationEffectTests.Generated(context, alter);

        using var indexed = new LiveDatabase();
        indexed.Execute("CREATE TABLE Orders (Id int NOT NULL, Number nvarchar(40) NOT NULL); CREATE INDEX IX_Number ON Orders (Number);");
        var refused = Assert.ThrowsExactly<SqlException>(() => indexed.ExecuteScript(statements));
        Assert.AreEqual(5074, refused.Number, refused.Message);

        using var bare = new LiveDatabase();
        bare.Execute("CREATE TABLE Orders (Id int NOT NULL, Number nvarchar(40) NOT NULL)");
        bare.ExecuteScript(statements);
        CollectionAssert.AreEqual(new[] { "True" }, bare.Column("SELECT is_computed FROM sys.columns WHERE object_id = OBJECT_ID(N'Orders') AND name = N'Number'"));
    }

    // ── A statement as one string constant (issue 156) ──

    /// <summary>
    /// What <c>EXEC</c> runs is the statement the dialect was handed: a trigger whose name has a
    /// quote and a bracket, whose body is several lines and has a literal with a quote of its
    /// own, created inside <c>EXEC</c> anywhere in a batch, where the statement by itself has
    /// to begin one (Msg 111). And a statement longer than 4000 characters, which the server
    /// types as <c>nvarchar(max)</c>. The provider's literal of the same text is a
    /// <c>CONCAT</c>, which <c>EXEC</c> refuses (Msg 102): the control.
    /// </summary>
    [TestMethod]
    public void A_statement_written_as_one_constant_is_the_one_EXEC_runs()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE Orders (Id int NOT NULL, Number nvarchar(max) NOT NULL)");

        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();
        var name = dialect.Delimit(dialect.Identifier("TR_it's]guard"));
        var trigger = $"CREATE TRIGGER {name} ON Orders AFTER INSERT AS\nBEGIN\r\n    IF EXISTS (SELECT 1 FROM inserted WHERE Number = N'it''s')\n        THROW 50000, N'it''s refused', 1;\nEND";

        Assert.AreEqual(111, database.Refused($"SELECT 1;\n{trigger}"));
        Assert.AreEqual(102, database.Refused($"SELECT 1;\nEXEC({dialect.Literal(trigger)});"));
        Assert.IsNull(database.Refused($"SELECT 1;\nEXEC({dialect.StatementConstant(trigger)});"));

        CollectionAssert.AreEqual(new[] { "TR_it's]guard" }, database.Column("SELECT name FROM sys.triggers"));
        CollectionAssert.AreEqual(
            new[] { trigger },
            database.Column("SELECT OBJECT_DEFINITION(object_id) FROM sys.triggers"),
            "The server keeps the statement it ran, line breaks and all.");
        var refused = Assert.ThrowsExactly<SqlException>(() => database.Execute("INSERT INTO Orders (Id, Number) VALUES (1, N'it''s')"));
        Assert.AreEqual(50000, refused.Number, refused.Message);
        Assert.AreEqual("it's refused", refused.Errors[0].Message);

        var longer = $"INSERT INTO Orders (Id, Number) VALUES (2, N'{new string('x', 5000)}')";
        Assert.IsNull(database.Refused($"EXEC({dialect.StatementConstant(longer)});"));
        CollectionAssert.AreEqual(new[] { "5000" }, database.Column("SELECT LEN(Number) FROM Orders WHERE Id = 2"));
    }

    /// <summary>
    /// Where a comment ends, which the dialect's reading of a statement rests on
    /// (<c>SqlServerText</c>, #670): a line comment at a line feed and at a carriage return by itself,
    /// and at none of the three characters C# ends a line at besides, and <c>/*/</c> opens a comment
    /// and closes none. In a constant handed to <c>EXEC</c> as in a statement by itself.
    /// </summary>
    [TestMethod]
    [DataRow("SELECT 1 -- c\n+ 2", "3", DisplayName = "A line feed ends a line comment")]
    [DataRow("SELECT 1 -- c\r\n+ 2", "3", DisplayName = "Both do")]
    [DataRow("SELECT 1 -- c\r+ 2", "3", DisplayName = "A carriage return by itself does")]
    [DataRow("SELECT 1 -- c\u0085+ 2", "1", DisplayName = "U+0085 does not")]
    [DataRow("SELECT 1 -- c\u2028+ 2", "1", DisplayName = "U+2028 does not")]
    [DataRow("SELECT 1 -- c\u2029+ 2", "1", DisplayName = "U+2029 does not")]
    [DataRow("SELECT 1 /*/ + 1 */ + 2", "3", DisplayName = "A block comment that begins with its end's sign")]
    public void A_comment_ends_where_the_dialect_reads_its_end(string statement, string answer)
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<Models.Bare>();

        CollectionAssert.AreEqual(new[] { answer }, database.Column(statement));
        CollectionAssert.AreEqual(new[] { answer }, database.Column($"EXEC({context.Dialect().StatementConstant(statement)})"));
    }

    /// <summary>
    /// Why the dialect refuses a backslash at the end of a line: the server reads it in a
    /// constant as a line that goes on, and takes it out with the line break
    /// (<c>A_text_the_constant_cannot_carry_on_every_way_has_a_finding_and_is_written</c>). A record: when the server
    /// keeps the two, the refusal can go.
    /// </summary>
    [TestMethod]
    public void A_backslash_at_the_end_of_a_line_is_taken_out_of_a_constant()
    {
        using var database = new LiveDatabase();

        CollectionAssert.AreEqual(new[] { "ab" }, database.Column("SELECT N'a\\\nb'"));
        CollectionAssert.AreEqual(new[] { "ab" }, database.Column("SELECT N'a\\\r\nb'"));
        CollectionAssert.AreEqual(new[] { "a\\b" }, database.Column("SELECT N'a\\b'"));
    }
}
