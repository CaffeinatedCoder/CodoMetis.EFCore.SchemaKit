using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Legacy5x.Indexes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>
/// An operator class of a 5.x index, read as the server read the statement it was built by (#471).
/// Two generators wrote that statement. 5.x's own wrote an index with an expression or a null
/// order, and put the class into it as it was: a word without quotes was folded to lower case,
/// and a dot parted a schema from the name. Npgsql's wrote every other index, and parted the
/// class at its first dot and delimited each part, which keeps both as written. Each snapshot
/// here is written in 5.x's form, since no fixture holds such a class.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ComplexIndexes5xOperatorClassTests
{
    private const string Annotation = "CustomIndex:CompositeIndexes";

    /// <summary>A GIN index on an expression, whose statement 5.x's generator wrote.</summary>
    private static string ByFive(string opClass)
        => """[{"paths":[],"parts":[{"expr":"lower(\"Title\")"}],"unique":false,"name":"ix_trgm","props":{"Npgsql:IndexMethod":"gin","Npgsql:IndexOperators":[CLASS]}}]"""
            .Replace("CLASS", Json(opClass), StringComparison.Ordinal);

    /// <summary>A GIN index on a column, whose statement Npgsql's generator wrote.</summary>
    private static string ByNpgsql(string opClass)
        => """[{"paths":["Title"],"unique":false,"name":"ix_trgm","props":{"Npgsql:IndexMethod":"gin","Npgsql:IndexOperators":[CLASS]}}]"""
            .Replace("CLASS", Json(opClass), StringComparison.Ordinal);

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    /// <summary>
    /// The first migration after the move, and its Down. Null is the snapshot after a migration
    /// of 5.x's took the index out.
    /// </summary>
    private static (List<string> Up, List<string> Down) Moved<TModel>(string? json) where TModel : ITestModel
    {
        using var context = LegacyFixture.Context<TModel>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var builder = new ModelBuilder(context.GetService<IConventionSetBuilder>().CreateConventionSet());
        var accounts = MovedIndexes.Tables(builder);
        if (json is not null) accounts.HasAnnotation(Annotation, json);
        builder.HasAnnotation("CustomIndex:RenderingVersion", 3);
        var (snapshot, model) = (LegacyFixture.Prepare(context, builder.FinalizeModel()), context.Relational());
        return (differ.GetDifferences(snapshot, model).Shape(), differ.GetDifferences(model, snapshot).Shape());
    }

    /// <summary>The statement that builds the index as it is read, which is the Down of a model that declares nothing.</summary>
    private static string Read(string json) => Moved<MovedIndexes.NothingDeclared>(json).Down.Single();

    private static string Refused(string json)
        => Assert.ThrowsExactly<InvalidOperationException>(() => Moved<MovedIndexes.NothingDeclared>(json)).Message;

    // ── What each text names ──

    /// <summary>
    /// 5.x wrote the text into the statement as it was: each plain word is folded to lower case,
    /// and two with a dot are the schema and the name. A dollar sign is a letter of a plain word
    /// after its first. A text that is one lower-case word reads as it did before (#212).
    /// </summary>
    [TestMethod]
    [DataRow("gin_trgm_ops", "gin_trgm_ops")]
    [DataRow("Gin_Trgm_Ops", "gin_trgm_ops")]
    [DataRow("GIN_TRGM_OPS", "gin_trgm_ops")]
    [DataRow("extensions.gin_trgm_ops", "extensions.gin_trgm_ops")]
    [DataRow("EXTENSIONS.Gin_Trgm_Ops", "extensions.gin_trgm_ops")]
    [DataRow("_ext.ops_2", "_ext.ops_2")]
    [DataRow("Ops$1", "ops$1")]
    public void A_class_5x_wrote_is_read_as_the_server_read_it(string written, string named)
        => Assert.AreEqual($"""CREATE INDEX ix_trgm ON accounts USING gin ((lower("Title")) {named});""", Read(ByFive(written)));

    /// <summary>A null order brings the statement to 5.x's generator as an expression does.</summary>
    [TestMethod]
    public void A_class_on_a_key_with_a_null_order_is_read_as_5x_wrote_it()
        => Assert.AreEqual(
            """CREATE INDEX ix_title ON accounts ("Title" text_pattern_ops NULLS FIRST);""",
            Read("""[{"paths":[],"parts":[{"path":"Title","nulls":"First"}],"unique":false,"name":"ix_title","props":{"Npgsql:IndexOperators":["Text_Pattern_Ops"]}}]"""));

    /// <summary>
    /// Npgsql's generator parted the text at its first dot and delimited each part as its helper
    /// does, so both are taken as written. PostgreSQL's dialect writes the same text here, so each
    /// statement names the class the server was named.
    /// </summary>
    [TestMethod]
    [DataRow("gin_trgm_ops", "gin_trgm_ops")]
    [DataRow("Gin_Trgm_Ops", "\"Gin_Trgm_Ops\"")]
    [DataRow("extensions.gin_trgm_ops", "extensions.gin_trgm_ops")]
    [DataRow("Extensions.Gin_Trgm_Ops", "\"Extensions\".\"Gin_Trgm_Ops\"")]
    [DataRow("extensions.trgm.ops", "extensions.\"trgm.ops\"")]
    public void A_class_Npgsql_wrote_is_read_as_the_server_read_it(string written, string named)
    {
        Assert.AreEqual($"""CREATE INDEX ix_trgm ON accounts USING gin ("Title" {named});""", Read(ByNpgsql(written)));

        // What Npgsql's generator writes for the operation 5.x scaffolded for the same index.
        var operation = new CreateIndexOperation { Name = "ix_trgm", Table = "accounts", Columns = ["Title"] };
        operation.AddAnnotation("Npgsql:IndexMethod", "gin");
        operation.AddAnnotation("Npgsql:IndexOperators", new[] { written });
        using var context = LegacyFixture.Context<MovedIndexes.NothingDeclared>();
        StringAssert.Contains(
            context.GetService<IMigrationsSqlGenerator>().Generate([operation], model: null).Single().CommandText,
            $"""("Title" {named})""");
    }

    // ── What is refused, and the way off it ──

    private const string NoPlainWord = "which 5.x wrote into the statement as it was and which is not one plain word or two with a dot between them";
    private const string EmptyPart = "which Npgsql's generator wrote with an empty schema or name";
    private const string Reserved = "is a word PostgreSQL reserves";

    private const string OnFive = "Remove the index from the model and add a migration while the project is on 5.x, which drops it.";
    private const string Rejected = "If PostgreSQL rejected the statement 5.x wrote, no database has the index: remove the migration that creates it instead, also on 5.x.";
    private const string DeclareIt = "Then declare the index here, and the next migration creates it. Name the operator class as the database holds it";
    private const string ByItsName = DeclareIt + ", without quotes and with its schema in Schema. An order or a collation beside it goes on the key, as Desc() or Collate(…).";
    private const string AStatementOfYourOwn = "No declaration here states the parameters of an operator class, so after the move create the index with a statement of your own in a migration";
    private const string WithoutAClass = "Then declare the index here without an operator class, and the next migration creates it.";

    private static readonly string Long = new('A', 64);

    /// <summary>A refused operator class with the model its advice leads to. No row can be added without one.</summary>
    /// <param name="Advice">What the message says to do after the move.</param>
    /// <param name="Declared">The model that does it, against a snapshot.</param>
    /// <param name="Create">The statement that model's index is created by, or null where the message names no declaration.</param>
    private sealed record Refusal(
        string Json, string Class, string Why, string Advice, Func<string?, (List<string> Up, List<string> Down)> Declared, string? Create);

    /// <summary>An index of 5.x's own generator, whose advice is the class by a name.</summary>
    private static Refusal Named<TModel>(string written, string created, string why = NoPlainWord, string advice = ByItsName) where TModel : ITestModel
        => new(ByFive(written), written, why, advice, Moved<TModel>, $"""CREATE INDEX ix_trgm ON accounts USING gin ((lower("Title")) {created});""");

    /// <summary>A B-tree index of 5.x's own generator.</summary>
    private static string Ordered(string opClass) => ByFive(opClass).Replace("\"Npgsql:IndexMethod\":\"gin\",", "", StringComparison.Ordinal);

    private static readonly Refusal[] Refusals =
    [
        // The text holds the class's name, and more than a plain word.
        Named<LowerTitle>("gin_trgm_ops ", "gin_trgm_ops"),
        Named<LowerTitle>(" gin_trgm_ops", "gin_trgm_ops"),
        Named<LowerTitleInCapitals>("\"Gin_Trgm_Ops\"", "\"Gin_Trgm_Ops\""),
        Named<LowerTitleInCapitalsInExtensions>("extensions.\"Gin_Trgm_Ops\"", "extensions.\"Gin_Trgm_Ops\""),
        Named<LowerTitleWithAParenthesis>("\"ops(2)\"", "\"ops(2)\""),
        Named<LowerTitleInB>("a.b.c", "b.c"),
        Named<LowerTitleWithAnUmlaut>("gïn_ops", "gïn_ops"),
        Named<LowerTitleInAnAccent>("ÉXT.gin_ops", "\"Éxt\".gin_ops"),

        // No class at all to PostgreSQL's grammar: the class that was meant is what is declared.
        Named<LowerTitle>(".gin_trgm_ops", "gin_trgm_ops"),
        Named<LowerTitle>("gin_trgm_ops.", "gin_trgm_ops"),
        Named<LowerTitle>("gin-trgm-ops", "gin_trgm_ops"),
        Named<LowerTitle>("1ops", "gin_trgm_ops"),
        Named<LowerTitle>("$ops", "gin_trgm_ops"),
        Named<LowerTitle>("Select", "gin_trgm_ops", $"in which 'select' {Reserved}"),
        new(ByNpgsql(".gin_trgm_ops"), ".gin_trgm_ops", EmptyPart, ByItsName, Moved<Title>, """CREATE INDEX ix_trgm ON accounts USING gin ("Title" gin_trgm_ops);"""),
        new(ByNpgsql("gin_trgm_ops."), "gin_trgm_ops.", EmptyPart, ByItsName, Moved<Title>, """CREATE INDEX ix_trgm ON accounts USING gin ("Title" gin_trgm_ops);"""),

        // Named by a declaration, a reserved word is written in quotes.
        Named<LowerTitleInDefault>("extensions.default", "extensions.\"default\"", $"in which 'default' {Reserved}"),

        // Behind a key these two are its order.
        new(Ordered("DESC"), "DESC", $"in which 'desc' {Reserved}",
            $"{WithoutAClass} Behind a key PostgreSQL reads 'desc' as the key's order, which is Desc() on a key of a B-tree index here.",
            Moved<LowerTitleDescending>, """CREATE INDEX ix_trgm ON accounts ((lower("Title")) DESC);"""),
        new(Ordered("asc"), "asc", $"in which 'asc' {Reserved}",
            $"{WithoutAClass} Behind a key PostgreSQL reads 'asc' as the key's order, which a key of a B-tree index has anyway.",
            Moved<LowerTitleAscending>, """CREATE INDEX ix_trgm ON accounts ((lower("Title")));"""),
        new(Ordered("text_pattern_ops DESC"), "text_pattern_ops DESC", NoPlainWord, ByItsName,
            Moved<LowerTitlePatternDescending>, """CREATE INDEX ix_trgm ON accounts ((lower("Title")) text_pattern_ops DESC);"""),

        // The server kept 63 bytes of the word, and a declaration of all 64 is refused.
        Named<LowerTitleShortened>(Long, Kept, "is longer than the 63 bytes PostgreSQL keeps of a name", $"{DeclareIt}: PostgreSQL kept '{Kept}'."),

        // No declaration says the parameters, so none is promised.
        new(ByFive("gist_trgm_ops(siglen=32)"), "gist_trgm_ops(siglen=32)", NoPlainWord, AStatementOfYourOwn, Moved<MovedIndexes.NothingDeclared>, null),
        new(ByFive("\"Ext\".gist_trgm_ops (siglen=32)"), "\"Ext\".gist_trgm_ops (siglen=32)", NoPlainWord, AStatementOfYourOwn, Moved<MovedIndexes.NothingDeclared>, null),
    ];

    public static IEnumerable<object[]> RefusedClasses => Refusals.Select((refusal, i) => new object[] { i, refusal.Class });

    [TestMethod]
    [DynamicData(nameof(RefusedClasses))]
    public void A_class_that_is_no_name_the_reader_can_tell_is_refused_with_a_way_off(int row, string written)
    {
        var refusal = Refusals[row];
        var message = Refused(refusal.Json);

        StringAssert.Contains(message, "the index 'ix_trgm' of Account as EFCore.ComplexIndexes 5.x stored it");
        StringAssert.Contains(message, $"names the operator class '{written}'");
        StringAssert.Contains(message, refusal.Why);
        StringAssert.Contains(message, $"{OnFive} {refusal.Advice}");
        StringAssert.EndsWith(message, Rejected);
        Assert.AreEqual(refusal.Create is not null, message.Contains("declare the index here", StringComparison.Ordinal), message);
    }

    /// <summary>
    /// The advice, followed to its end (#512): with the index out of the snapshot, which is what a
    /// migration of 5.x's leaves, the model the message describes scaffolds the create, and its
    /// drop as the way back.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(RefusedClasses))]
    public void The_way_off_a_refused_class_scaffolds(int row, string written)
    {
        var refusal = Refusals[row];
        var (up, down) = refusal.Declared(null);

        CollectionAssert.AreEqual(refusal.Create is { } create ? new[] { create } : [], up, written);
        CollectionAssert.AreEqual(refusal.Create is not null ? new[] { "DROP INDEX ix_trgm;" } : [], down, written);
    }

    /// <summary>
    /// Why the way off starts on 5.x: while the snapshot holds the index, the model that declares
    /// it here meets the same refusal, so the message may not send anyone straight to it.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(RefusedClasses))]
    public void Declared_here_while_the_snapshot_holds_it_the_index_is_still_refused(int row, string written)
    {
        var refusal = Refusals[row];

        var message = Assert.ThrowsExactly<InvalidOperationException>(() => refusal.Declared(refusal.Json), written).Message;

        Assert.AreEqual(Refused(refusal.Json), message);
        StringAssert.Contains(message, OnFive);
    }

    /// <summary>
    /// What the message says of a class with parameters: a statement of one's own is applied as it
    /// is written, and no declaration's name for a class writes the parameters. The migration 5.x
    /// scaffolded for the index stays in the project, and goes on creating it as 5.x did.
    /// </summary>
    [TestMethod]
    public void An_index_whose_class_has_parameters_is_a_statement_of_ones_own()
    {
        const string statement = """CREATE INDEX ix_trgm ON accounts USING gist ((lower("Title")) gist_trgm_ops(siglen=32));""";
        using var context = LegacyFixture.Context<MovedIndexes.NothingDeclared>();
        string Generated(MigrationOperation operation)
            => context.GetService<IMigrationsSqlGenerator>().Generate([operation], model: null).Single().CommandText.Trim();

        Assert.AreEqual(statement, Generated(new SqlOperation { Sql = statement }));

        var scaffolded = new CreateIndexOperation { Name = "ix_trgm", Table = "accounts", Columns = ["lower(\"Title\")", "__requires_UseNpgsqlComplexIndexes__"] };
        scaffolded.AddAnnotation("CustomIndex:IndexParts", """[{"e":true,"v":"lower(\"Title\")"}]""");
        scaffolded.AddAnnotation("Npgsql:IndexMethod", "gist");
        scaffolded.AddAnnotation("Npgsql:IndexOperators", new[] { "gist_trgm_ops(siglen=32)" });
        Assert.AreEqual(statement, Generated(scaffolded));

        StringAssert.Contains(Moved<LowerTitleWithParametersInTheName>(null).Up.Single(), "\"gist_trgm_ops(siglen=32)\"");
    }

    /// <summary>Sixty-three letters are a name the server keeps whole.</summary>
    [TestMethod]
    public void A_plain_word_of_63_letters_is_read()
        => StringAssert.Contains(Read(ByFive(new string('A', 63))), $" {new string('a', 63)});");

    // ── The handover ──

    private sealed class LowerTitleInExtensions : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
            [pg.Gin([pg.Key(x => Sql.Raw<string>("lower(\"Title\")")).Ops(new GinOpClass("gin_trgm_ops") { Schema = "extensions" })], name: "ix_trgm")]);
    }

    private sealed class LowerTitle : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
            [pg.Gin([pg.Key(x => Sql.Raw<string>("lower(\"Title\")")).Ops(new GinOpClass("gin_trgm_ops"))], name: "ix_trgm")]);
    }

    private static void DeclareLowerTitle(ModelBuilder modelBuilder, GinOpClass opClass) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
        [pg.Gin([pg.Key(x => Sql.Raw<string>("lower(\"Title\")")).Ops(opClass)], name: "ix_trgm")]);

    private sealed class LowerTitleInCapitals : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass("Gin_Trgm_Ops"));
    }

    private sealed class LowerTitleInCapitalsInExtensions : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass("Gin_Trgm_Ops") { Schema = "extensions" });
    }

    private sealed class LowerTitleWithAParenthesis : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass("ops(2)"));
    }

    private sealed class LowerTitleInB : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass("c") { Schema = "b" });
    }

    private sealed class LowerTitleWithAnUmlaut : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass("gïn_ops"));
    }

    private sealed class LowerTitleInAnAccent : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass("gin_ops") { Schema = "Éxt" });
    }

    private sealed class LowerTitleInDefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass("default") { Schema = "extensions" });
    }

    private const string Kept = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private sealed class LowerTitleShortened : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass(Kept));
    }

    private sealed class LowerTitleWithParametersInTheName : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DeclareLowerTitle(modelBuilder, new GinOpClass("gist_trgm_ops(siglen=32)"));
    }

    private sealed class LowerTitleDescending : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree([pg.Key(x => Sql.Raw<string>("lower(\"Title\")")).Desc()], name: "ix_trgm")]);
    }

    private sealed class LowerTitleAscending : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree([pg.Key(x => Sql.Raw<string>("lower(\"Title\")"))], name: "ix_trgm")]);
    }

    private sealed class LowerTitlePatternDescending : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree([pg.Key(x => Sql.Raw<string>("lower(\"Title\")")).Ops(BTreeOpClass.TextPatternOps).Desc()], name: "ix_trgm")]);
    }

    private sealed class TitleInExtensions : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
            [pg.Gin([pg.Key(x => x.Title).Ops(new GinOpClass("gin_trgm_ops") { Schema = "extensions" })], name: "ix_trgm")]);
    }

    private sealed class TitleInCapitals : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
            [pg.Gin([pg.Key(x => x.Title).Ops(new GinOpClass("Gin_Trgm_Ops"))], name: "ix_trgm")]);
    }

    private sealed class Title : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).DeclarePostgres(pg =>
            [pg.Gin([pg.Key(x => x.Title).Ops(new GinOpClass("gin_trgm_ops"))], name: "ix_trgm")]);
    }

    private static void NoOperations<TModel>(string json) where TModel : ITestModel
    {
        var (up, down) = Moved<TModel>(json);
        CollectionAssert.AreEqual(Array.Empty<string>(), up, $"Up, {typeof(TModel).Name}: {json}");
        CollectionAssert.AreEqual(Array.Empty<string>(), down, $"Down, {typeof(TModel).Name}: {json}");
    }

    /// <summary>
    /// A project that comes from 5.x with such a class and declares the index as the database
    /// holds it scaffolds nothing, both ways.
    /// </summary>
    [TestMethod]
    public void The_model_that_declares_the_class_the_database_holds_is_no_migration()
    {
        NoOperations<LowerTitleInExtensions>(ByFive("extensions.gin_trgm_ops"));
        NoOperations<LowerTitleInExtensions>(ByFive("EXTENSIONS.Gin_Trgm_Ops"));
        NoOperations<LowerTitle>(ByFive("Gin_Trgm_Ops"));
        NoOperations<LowerTitle>(ByFive("gin_trgm_ops"));

        NoOperations<TitleInExtensions>(ByNpgsql("extensions.gin_trgm_ops"));
        NoOperations<TitleInCapitals>(ByNpgsql("Gin_Trgm_Ops"));
        NoOperations<Title>(ByNpgsql("gin_trgm_ops"));
    }

    /// <summary>
    /// The control: where the server was named another class, the model that declares this one
    /// rebuilds the index. Npgsql's generator kept the capitals in quotes, and the dotted text
    /// read as one name is no class in a schema.
    /// </summary>
    [TestMethod]
    public void The_model_that_declares_another_class_rebuilds_the_index()
    {
        Assert.AreNotEqual(0, Moved<Title>(ByNpgsql("Gin_Trgm_Ops")).Up.Count);
        Assert.AreNotEqual(0, Moved<LowerTitle>(ByFive("extensions.gin_trgm_ops")).Up.Count);
        Assert.AreNotEqual(0, Moved<Title>(ByNpgsql("extensions.gin_trgm_ops")).Up.Count);
    }

    // ── What else reads the class ──

    /// <summary>
    /// The package's table of classes judges the class as the server was named it: one of
    /// PostgreSQL's own on an integer is refused in capitals and with the catalog's schema, where
    /// 5.x's generator wrote it, and not judged where Npgsql's generator kept the capitals,
    /// which is a class the table does not know.
    /// </summary>
    [TestMethod]
    [DataRow("Text_Pattern_Ops", "'text_pattern_ops'")]
    [DataRow("PG_CATALOG.TEXT_PATTERN_OPS", "'pg_catalog.text_pattern_ops'")]
    public void A_folded_class_is_judged_on_its_column_as_a_declared_one(string written, string named)
    {
        var refusal = Refused(
            """[{"paths":[],"parts":[{"path":"Rank","nulls":"First"}],"unique":false,"name":"ix_rank","props":{"Npgsql:IndexOperators":[CLASS]}}]"""
                .Replace("CLASS", Json(written), StringComparison.Ordinal));
        StringAssert.Contains(refusal, $"The index 'ix_rank' gives its key 'Rank' the operator class {named} of btree");

        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_rank;" },
            Moved<MovedIndexes.NothingDeclared>("""[{"paths":["Rank"],"unique":false,"name":"ix_rank","props":{"Npgsql:IndexOperators":["Text_Pattern_Ops"]}}]""").Up);
    }

    /// <summary>
    /// A collation was delimited by both generators, so a dot and capitals are one name, as they
    /// were before.
    /// </summary>
    [TestMethod]
    public void A_collation_is_one_name_whichever_generator_wrote_it()
    {
        Assert.AreEqual(
            """CREATE INDEX ix_title ON accounts ("Title" COLLATE "Ext.Note_C" NULLS FIRST);""",
            Read("""[{"paths":[],"parts":[{"path":"Title","nulls":"First"}],"unique":false,"name":"ix_title","props":{"Npgsql:IndexCollation":["Ext.Note_C"]}}]"""));
        Assert.AreEqual(
            """CREATE INDEX ix_title ON accounts ("Title" COLLATE "Ext.Note_C");""",
            Read("""[{"paths":["Title"],"unique":false,"name":"ix_title","props":{"Npgsql:IndexCollation":["Ext.Note_C"]}}]"""));
    }
}
