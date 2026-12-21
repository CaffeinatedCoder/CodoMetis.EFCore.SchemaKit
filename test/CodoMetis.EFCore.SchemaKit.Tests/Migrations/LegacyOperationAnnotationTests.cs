using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>A rewriter that takes every annotation 5.x stamped on an operation, through the host's own interface.</summary>
internal sealed class Replays5x : IMigrationOperationRewriter
{
    public IReadOnlyList<MigrationOperation> Rewrite(IReadOnlyList<MigrationOperation> operations, IModel? model)
    {
        foreach (var operation in operations)
        foreach (var annotation in LegacyOperationAnnotationTests.Stamped)
            operation.RemoveAnnotation(annotation);

        return operations;
    }
}

/// <summary>
/// An operation of a migration <c>EFCore.ComplexIndexes</c> 5.x scaffolded that carries an
/// annotation only 5.x's SQL generators rendered (#110). The provider's generator writes the
/// operation as if the annotation were not there: a plain unique constraint under the temporal
/// one's name. Until a rewriter replays it (#28) the generator refuses it, on every provider: the
/// kernel alone has none, and the PostgreSQL package's is for <c>CustomIndex:IndexParts</c>
/// (<c>LegacyIndexReplayTests</c>).
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LegacyOperationAnnotationTests
{
    /// <summary>The list, written down a second time: what 5.x's source says, not what the guard holds.</summary>
    internal static readonly string[] Stamped =
    [
        "CustomTemporal:WithoutOverlaps",
        "CustomTemporal:ForeignKeyDependentPeriod",
        "CustomTemporal:ForeignKeyPrincipalPeriod",
        "CustomIndex:IndexParts",
        "CustomIndex:AfterTableRebuild",
    ];

    private sealed class Plain(DbContextOptions<Plain> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    private static Plain Context(Provider provider, Action<IServiceCollection>? rewriters = null)
    {
        var builder = new DbContextOptionsBuilder<Plain>().UseProvider(provider);
        if (rewriters is not null) ServicesExtension.Add(builder, rewriters.Method.Name, rewriters);
        return new Plain(builder.UseSchemaKit().Options);
    }

    private static void WithTheRewriter(IServiceCollection services) => services.AddScoped<IMigrationOperationRewriter, Replays5x>();

    /// <summary>The operation of the issue: what 5.0.1 scaffolded for <c>HasTemporalConstraint</c>.</summary>
    private static AddUniqueConstraintOperation Unique(string? schema = null)
        => new() { Schema = schema, Table = "Tariff", Name = "AK_Tariff_ProductId_Valid", Columns = ["ProductId", "Valid"] };

    private static AddForeignKeyOperation ForeignKey() => new()
    {
        Table = "Price",
        Name = "FK_Price_Tariff_ProductId_During",
        Columns = ["ProductId", "During"],
        PrincipalTable = "Tariff",
        PrincipalColumns = ["ProductId", "Valid"],
    };

    /// <summary>An expression index as 5.x scaffolded it: the parts' text as columns, and the sentinel.</summary>
    private static CreateIndexOperation ExpressionIndex() => new()
    {
        Table = "Customer",
        Name = "IX_Customer_Name_Lower",
        Columns = ["lower(\"Name\")", "__requires_UseNpgsqlComplexIndexes__"],
    };

    /// <summary>An index on a table SQLite rebuilds, as 5.5.0 scaffolded it: the marker as its filter.</summary>
    private static CreateIndexOperation IndexAfterRebuild() => new()
    {
        Table = "Customer",
        Name = "IX_Customer_Address_City",
        Columns = ["Address_City"],
        Filter = "__requires_UseComplexIndexes__()",
    };

    /// <summary>Each case: the operation without what 5.x stamped on it, and the stamps.</summary>
    private static (MigrationOperation Operation, (string Name, object? Value)[] Stamps) Case(string name) => name switch
    {
        "unique"           => (Unique(), [("CustomTemporal:WithoutOverlaps", "Valid")]),
        "foreign key"      => (ForeignKey(), [("CustomTemporal:ForeignKeyDependentPeriod", "During"), ("CustomTemporal:ForeignKeyPrincipalPeriod", "Valid")]),
        "dependent alone"  => (ForeignKey(), [("CustomTemporal:ForeignKeyDependentPeriod", "During")]),
        "principal alone"  => (ForeignKey(), [("CustomTemporal:ForeignKeyPrincipalPeriod", "Valid")]),
        "expression index" => (ExpressionIndex(), [("CustomIndex:IndexParts", """[{"Value":"lower(\"Name\")","IsExpression":true,"Descending":false,"NullSort":0}]""")]),
        "after rebuild"    => (IndexAfterRebuild(), [("CustomIndex:AfterTableRebuild", true)]),
        _                  => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    private static MigrationOperation Stamped5x(string name)
    {
        var (operation, stamps) = Case(name);
        foreach (var (annotation, value) in stamps) operation.AddAnnotation(annotation, value);
        return operation;
    }

    /// <summary>What a generator answers: its SQL, or the exception it throws. SQLite refuses a constraint added without a model.</summary>
    private static string Answer(IMigrationsSqlGenerator generator, params MigrationOperation[] operations)
    {
        try
        {
            return string.Join("\n", generator.Generate(operations).Select(c => c.CommandText));
        }
        catch (Exception refused)
        {
            return $"{refused.GetType().Name}: {refused.Message}";
        }
    }

    public static IEnumerable<object[]> Refused =>
        from row in new[]
        {
            ("unique", "AddUniqueConstraintOperation 'AK_Tariff_ProductId_Valid' on table 'Tariff'", "CustomTemporal:WithoutOverlaps", "a unique constraint WITHOUT OVERLAPS"),
            ("foreign key", "AddForeignKeyOperation 'FK_Price_Tariff_ProductId_During' on table 'Price'", "CustomTemporal:ForeignKeyDependentPeriod", "a temporal foreign key (PERIOD)"),
            ("dependent alone", "AddForeignKeyOperation 'FK_Price_Tariff_ProductId_During' on table 'Price'", "CustomTemporal:ForeignKeyDependentPeriod", "a temporal foreign key (PERIOD)"),
            ("principal alone", "AddForeignKeyOperation 'FK_Price_Tariff_ProductId_During' on table 'Price'", "CustomTemporal:ForeignKeyPrincipalPeriod", "a temporal foreign key (PERIOD)"),
            ("expression index", "CreateIndexOperation 'IX_Customer_Name_Lower' on table 'Customer'", "CustomIndex:IndexParts", "an index over the expressions and the null ordering"),
            ("after rebuild", "CreateIndexOperation 'IX_Customer_Address_City' on table 'Customer'", "CustomIndex:AfterTableRebuild", "the index after SQLite's table rebuild"),
        }
        from provider in Enum.GetValues<Provider>()
        select new object[] { row.Item1, row.Item2, row.Item3, row.Item4, provider };

    public static IEnumerable<object[]> Cases =>
        from name in new[] { "unique", "foreign key", "dependent alone", "principal alone", "expression index", "after rebuild" }
        from provider in Enum.GetValues<Provider>()
        select new object[] { name, provider };

    [TestMethod, DynamicData(nameof(Refused))]
    public void An_operation_only_5x_rendered_is_refused(string name, string operation, string annotation, string rendered, Provider provider)
    {
        using var context = Context(provider);
        var generator = context.GetService<IMigrationsSqlGenerator>();

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => generator.Generate(
        [
            new SqlOperation { Sql = "SELECT 1" },
            Stamped5x(name),
        ]));

        StringAssert.Contains(refused.Message, $"The migration holds {operation} with the annotation '{annotation}' of EFCore.ComplexIndexes 5.x.");
        StringAssert.Contains(refused.Message, rendered);
        StringAssert.Contains(refused.Message, annotation == "CustomIndex:IndexParts"
            ? "the kernel alone cannot replay the operation, and passed on as it is"
            : "This version of SchemaKit cannot replay the operation, and passed on as it is");
        StringAssert.Contains(refused.Message, "https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/28");
    }

    /// <summary>
    /// One of the five has a rewriter, in the PostgreSQL package (#28). On a context without that
    /// package the refusal names it: the fix is a registration, not a migration edited by hand.
    /// </summary>
    [TestMethod]
    public void The_refusal_of_an_index_on_an_expression_names_the_package_that_replays_it()
    {
        using var context = Context(Provider.Npgsql);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsSqlGenerator>().Generate([Stamped5x("expression index")]));

        StringAssert.Contains(refused.Message,
            "CodoMetis.EFCore.SchemaKit.PostgreSQL replays the operation on PostgreSQL, when UseSchemaKit() is called on the options builder of UseNpgsql");
    }

    /// <summary>
    /// The premise, and why the refusal is needed: the provider's own generator takes the stamped
    /// operation without a word and writes what it would write for the bare one.
    /// </summary>
    [TestMethod, DynamicData(nameof(Cases))]
    public void The_providers_generator_writes_it_as_if_nothing_were_stamped_on_it(string name, Provider provider)
    {
        using var context = Context(provider);
        var inner = ((SchemaKitSqlGenerator)context.GetService<IMigrationsSqlGenerator>()).Inner;

        Assert.AreEqual(Answer(inner, Case(name).Operation), Answer(inner, Stamped5x(name)));
    }

    /// <summary>The issue's statement, verbatim: a plain unique constraint under the temporal one's name.</summary>
    [TestMethod]
    public void On_postgres_that_is_a_plain_unique_constraint_under_the_temporal_ones_name()
    {
        using var context = Context(Provider.Npgsql);
        var inner = ((SchemaKitSqlGenerator)context.GetService<IMigrationsSqlGenerator>()).Inner;

        Assert.AreEqual(
            """ALTER TABLE "Tariff" ADD CONSTRAINT "AK_Tariff_ProductId_Valid" UNIQUE ("ProductId", "Valid");""",
            Answer(inner, Stamped5x("unique")).Trim());
    }

    [TestMethod, DynamicData(nameof(Cases))]
    public void The_same_operation_without_the_annotation_is_generated_as_before(string name, Provider provider)
    {
        using var context = Context(provider);
        var generator = (SchemaKitSqlGenerator)context.GetService<IMigrationsSqlGenerator>();

        var expected = Answer(generator.Inner, Case(name).Operation);

        Assert.AreEqual(expected, Answer(generator, Case(name).Operation));
        Assert.IsFalse(expected.Contains("EFCore.ComplexIndexes"), expected);
    }

    /// <summary>
    /// A rewriter leaves the guard by taking the annotation off, as a reader leaves the snapshot's
    /// guard by being registered. The guard runs after the rewriters: before them, this is refused.
    /// </summary>
    [TestMethod, DynamicData(nameof(Cases))]
    public void An_operation_whose_annotation_a_rewriter_took_is_generated(string name, Provider provider)
    {
        using var context = Context(provider, WithTheRewriter);
        var generator = (SchemaKitSqlGenerator)context.GetService<IMigrationsSqlGenerator>();

        Assert.AreEqual(Answer(generator.Inner, Case(name).Operation), Answer(generator, Stamped5x(name)));
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_table_is_named_with_its_schema(Provider provider)
    {
        using var context = Context(provider);
        var operation = Unique(schema: "billing");
        operation.AddAnnotation("CustomTemporal:WithoutOverlaps", "Valid");

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsSqlGenerator>().Generate([operation]));

        StringAssert.Contains(refused.Message, "AddUniqueConstraintOperation 'AK_Tariff_ProductId_Valid' on table 'billing.Tariff'");
    }

    /// <summary>
    /// An annotation of 5.x in a shape 5.x never wrote, a value it did not read or an operation it
    /// did not stamp, is not passed through either: what it was meant to say cannot be told.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_annotation_in_a_shape_5x_never_wrote_is_refused_too(Provider provider)
    {
        using var context = Context(provider);
        var generator = context.GetService<IMigrationsSqlGenerator>();

        var unread = IndexAfterRebuild();
        unread.AddAnnotation("CustomIndex:AfterTableRebuild", false);
        var elsewhere = new DropUniqueConstraintOperation { Table = "Tariff", Name = "AK_Tariff_ProductId_Valid" };
        elsewhere.AddAnnotation("CustomIndex:IndexParts", null);

        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => generator.Generate([unread])).Message,
            "CreateIndexOperation 'IX_Customer_Address_City' on table 'Customer' with the annotation 'CustomIndex:AfterTableRebuild'");
        StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => generator.Generate([elsewhere])).Message,
            "DropUniqueConstraintOperation on table 'Tariff' with the annotation 'CustomIndex:IndexParts'");
    }

    // ---- an operation inside another (#454) ------------------------------------------------------------------

    /// <summary>
    /// The table a unique constraint or a foreign key of the cases is created with, holding the
    /// operation as EF Core's differ puts it there: in the table's lists, not after the table.
    /// </summary>
    private static CreateTableOperation TableWith(MigrationOperation inside, string? schema = null)
    {
        var (table, columns) = inside switch
        {
            AddUniqueConstraintOperation unique => (unique.Table, unique.Columns),
            AddForeignKeyOperation foreignKey   => (foreignKey.Table, foreignKey.Columns),
            _                                   => throw new ArgumentOutOfRangeException(nameof(inside)),
        };
        var created = new CreateTableOperation { Schema = schema, Name = table };
        foreach (var column in columns)
            created.Columns.Add(new AddColumnOperation { Schema = schema, Table = table, Name = column, ClrType = typeof(int), ColumnType = "integer" });
        created.PrimaryKey = new AddPrimaryKeyOperation { Schema = schema, Table = table, Name = $"PK_{table}", Columns = [columns[0]] };
        switch (inside)
        {
            case AddUniqueConstraintOperation unique: unique.Schema = schema; created.UniqueConstraints.Add(unique); break;
            case AddForeignKeyOperation foreignKey:   foreignKey.Schema = schema; created.ForeignKeys.Add(foreignKey); break;
        }

        return created;
    }

    public static IEnumerable<object[]> RefusedInside =>
        from row in new[]
        {
            ("unique", "AddUniqueConstraintOperation 'AK_Tariff_ProductId_Valid' on table 'Tariff' inside CreateTableOperation on table 'Tariff'", "CustomTemporal:WithoutOverlaps"),
            ("foreign key", "AddForeignKeyOperation 'FK_Price_Tariff_ProductId_During' on table 'Price' inside CreateTableOperation on table 'Price'", "CustomTemporal:ForeignKeyDependentPeriod"),
            ("dependent alone", "AddForeignKeyOperation 'FK_Price_Tariff_ProductId_During' on table 'Price' inside CreateTableOperation on table 'Price'", "CustomTemporal:ForeignKeyDependentPeriod"),
            ("principal alone", "AddForeignKeyOperation 'FK_Price_Tariff_ProductId_During' on table 'Price' inside CreateTableOperation on table 'Price'", "CustomTemporal:ForeignKeyPrincipalPeriod"),
        }
        from provider in Enum.GetValues<Provider>()
        select new object[] { row.Item1, row.Item2, row.Item3, provider };

    public static IEnumerable<object[]> CasesInside =>
        from name in new[] { "unique", "foreign key", "dependent alone", "principal alone" }
        from provider in Enum.GetValues<Provider>()
        select new object[] { name, provider };

    /// <summary>
    /// The operation of the issue: a unique constraint or a foreign key of 5.x's inside the
    /// <see cref="CreateTableOperation" /> of its table is refused as the same operation is on its
    /// own, and the message says where it stands. Read off the migration's list alone, it was
    /// written inside <c>CREATE TABLE</c> as a plain one.
    /// </summary>
    [TestMethod, DynamicData(nameof(RefusedInside))]
    public void An_operation_only_5x_rendered_is_refused_inside_the_table_it_is_created_with(string name, string operation, string annotation, Provider provider)
    {
        using var context = Context(provider);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsSqlGenerator>().Generate(
        [
            new SqlOperation { Sql = "SELECT 1" },
            TableWith(Stamped5x(name)),
        ]));

        StringAssert.Contains(refused.Message, $"The migration holds {operation} with the annotation '{annotation}' of EFCore.ComplexIndexes 5.x.");
        StringAssert.Contains(refused.Message, "A rewriter is asked for an operation in the migration's list alone, and not for one inside another, and passed on as it is");
        StringAssert.Contains(refused.Message, "https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/28");
    }

    /// <summary>The premise: inside the table, the provider's generator writes the operation as if nothing were stamped on it.</summary>
    [TestMethod, DynamicData(nameof(CasesInside))]
    public void The_providers_generator_writes_one_inside_a_table_as_if_nothing_were_stamped_on_it(string name, Provider provider)
    {
        using var context = Context(provider);
        var inner = ((SchemaKitSqlGenerator)context.GetService<IMigrationsSqlGenerator>()).Inner;

        var plain = Answer(inner, TableWith(Case(name).Operation));

        Assert.AreEqual(plain, Answer(inner, TableWith(Stamped5x(name))));
        StringAssert.Contains(plain, "CREATE TABLE");
        StringAssert.Contains(plain, name == "unique" ? "UNIQUE" : "FOREIGN KEY");
    }

    [TestMethod, DynamicData(nameof(CasesInside))]
    public void A_table_whose_operations_carry_no_such_annotation_is_generated_as_before(string name, Provider provider)
    {
        using var context = Context(provider);
        var generator = (SchemaKitSqlGenerator)context.GetService<IMigrationsSqlGenerator>();

        var expected = Answer(generator.Inner, TableWith(Case(name).Operation));

        Assert.AreEqual(expected, Answer(generator, TableWith(Case(name).Operation)));
        StringAssert.Contains(expected, "CREATE TABLE");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_table_an_operation_is_inside_is_named_with_its_schema(Provider provider)
    {
        using var context = Context(provider);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(
            () => context.GetService<IMigrationsSqlGenerator>().Generate([TableWith(Stamped5x("unique"), schema: "billing")]));

        StringAssert.Contains(refused.Message,
            "AddUniqueConstraintOperation 'AK_Tariff_ProductId_Valid' on table 'billing.Tariff' inside CreateTableOperation on table 'billing.Tariff'");
    }

    /// <summary>
    /// Every operation a created table holds is asked, its key, a column and a check constraint
    /// too, and so is the old state an alter carries: an annotation of 5.x's list in a shape 5.x
    /// never wrote is not passed through there either.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Every_operation_inside_another_is_asked(Provider provider)
    {
        using var context = Context(provider);
        var generator = context.GetService<IMigrationsSqlGenerator>();

        string Refusal(MigrationOperation operation) => Assert.ThrowsExactly<InvalidOperationException>(() => generator.Generate([operation])).Message;

        var key = TableWith(Unique());
        key.PrimaryKey!.AddAnnotation("CustomIndex:AfterTableRebuild", true);
        var column = TableWith(Unique());
        column.Columns[1].AddAnnotation("CustomIndex:IndexParts", "[]");
        var check = TableWith(Unique());
        check.CheckConstraints.Add(new AddCheckConstraintOperation { Table = "Tariff", Name = "CK_Tariff_Valid", Sql = "\"Valid\" > 0" });
        check.CheckConstraints[0].AddAnnotation("CustomTemporal:WithoutOverlaps", "Valid");
        var alter = new AlterColumnOperation { Table = "Tariff", Name = "Valid", ClrType = typeof(long), OldColumn = new AddColumnOperation { Table = "Tariff", Name = "Valid", ClrType = typeof(int) } };
        alter.OldColumn.AddAnnotation("CustomTemporal:WithoutOverlaps", "Valid");

        StringAssert.Contains(Refusal(key), "AddPrimaryKeyOperation 'PK_Tariff' on table 'Tariff' inside CreateTableOperation on table 'Tariff' with the annotation 'CustomIndex:AfterTableRebuild'");
        StringAssert.Contains(Refusal(column), "AddColumnOperation 'Valid' on table 'Tariff' inside CreateTableOperation on table 'Tariff' with the annotation 'CustomIndex:IndexParts'");
        StringAssert.Contains(Refusal(check), "AddCheckConstraintOperation 'CK_Tariff_Valid' on table 'Tariff' inside CreateTableOperation on table 'Tariff' with the annotation 'CustomTemporal:WithoutOverlaps'");
        StringAssert.Contains(Refusal(alter), "AddColumnOperation 'Valid' on table 'Tariff' inside AlterColumnOperation 'Valid' on table 'Tariff' with the annotation 'CustomTemporal:WithoutOverlaps'");
    }

    /// <summary>
    /// What the published 5.6.0 scaffolds carries none of them: its temporal constraint is SQL
    /// written at design time, and the indexes the fixture holds are plain. Read from the files a
    /// consumer has (<c>test/Fixtures/ComplexIndexes5x</c>), which the PostgreSQL package's tests
    /// compile and run through the real generator.
    /// </summary>
    [TestMethod, DataRow("Scaffolded"), DataRow("ScaffoldedOtherKinds")]
    public void A_migration_5_6_0_scaffolded_carries_none_of_them(string folder)
    {
        var migration = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "test", "Fixtures", "ComplexIndexes5x", folder, "Initial.cs"));

        foreach (var annotation in Stamped)
            Assert.IsFalse(migration.Contains(annotation, StringComparison.Ordinal), $"{folder}/Initial.cs holds '{annotation}'.");

        StringAssert.Contains(migration, "migrationBuilder.Sql(");
    }

    /// <summary>The operations of that migration's temporal constraint and its indexes, on every provider.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void What_5_6_0_scaffolds_for_the_same_objects_is_generated(Provider provider)
    {
        using var context = Context(provider);
        var generator = context.GetService<IMigrationsSqlGenerator>();

        // ScaffoldedOtherKinds/Initial.cs, lines 60 to 71.
        var commands = generator.Generate(
        [
            new CreateIndexOperation { Name = "IX_Customer_Address_City", Table = "Customer", Columns = ["Address_City"] },
            new CreateIndexOperation { Name = "IX_Supplier_Address_Zip", Table = "Supplier", Columns = ["Address_Zip"], IsUnique = true },
            new SqlOperation { Sql = "ALTER TABLE \"Tariff\" ADD CONSTRAINT \"AK_Tariff_ProductId_Valid\" UNIQUE (\"ProductId\", \"Valid\" WITHOUT OVERLAPS);" },
        ]);

        Assert.HasCount(3, commands);
        StringAssert.Contains(commands[2].CommandText, "WITHOUT OVERLAPS");
    }
}
