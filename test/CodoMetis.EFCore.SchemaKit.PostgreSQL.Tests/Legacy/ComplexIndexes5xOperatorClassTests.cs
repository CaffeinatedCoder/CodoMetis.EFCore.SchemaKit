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

    /// <summary>The first migration after the move, and its Down.</summary>
    private static (List<string> Up, List<string> Down) Moved<TModel>(string json) where TModel : ITestModel
    {
        using var context = LegacyFixture.Context<TModel>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var builder = new ModelBuilder(context.GetService<IConventionSetBuilder>().CreateConventionSet());
        MovedIndexes.Tables(builder).HasAnnotation(Annotation, json);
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

    [TestMethod]
    [DataRow("gin_trgm_ops ", "is not one plain word or two with a dot between them")]
    [DataRow(" gin_trgm_ops", "is not one plain word or two with a dot between them")]
    [DataRow("\"Gin_Trgm_Ops\"", "is not one plain word or two with a dot between them")]
    [DataRow("extensions.\"Gin_Trgm_Ops\"", "is not one plain word or two with a dot between them")]
    [DataRow("a.b.c", "is not one plain word or two with a dot between them")]
    [DataRow(".gin_trgm_ops", "is not one plain word or two with a dot between them")]
    [DataRow("gin_trgm_ops.", "is not one plain word or two with a dot between them")]
    [DataRow("gin-trgm-ops", "is not one plain word or two with a dot between them")]
    [DataRow("1ops", "is not one plain word or two with a dot between them")]
    [DataRow("$ops", "is not one plain word or two with a dot between them")]
    [DataRow("gist_trgm_ops(siglen=32)", "is not one plain word or two with a dot between them")]
    [DataRow("gïn_ops", "is not one plain word or two with a dot between them")]
    [DataRow("ÉXT.gin_ops", "is not one plain word or two with a dot between them")]
    [DataRow("Select", "in which 'select' is a word PostgreSQL reserves")]
    [DataRow("extensions.default", "in which 'default' is a word PostgreSQL reserves")]
    [DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "is longer than the 63 bytes PostgreSQL keeps of a name")]
    public void A_class_5x_wrote_that_is_no_plain_word_is_refused_by_name(string written, string expected)
    {
        var refusal = Refused(ByFive(written));

        StringAssert.Contains(refusal, "the index 'ix_trgm' of Account as EFCore.ComplexIndexes 5.x stored it");
        StringAssert.Contains(refusal, $"names the operator class '{written}'");
        StringAssert.Contains(refusal, expected);
        StringAssert.Contains(refusal, "Declare the index here afresh with the operator class as the database holds it, and add one migration");
    }

    /// <summary>Sixty-three letters are a name the server keeps whole.</summary>
    [TestMethod]
    public void A_plain_word_of_63_letters_is_read()
        => StringAssert.Contains(Read(ByFive(new string('A', 63))), $" {new string('a', 63)});");

    [TestMethod]
    [DataRow(".gin_trgm_ops")]
    [DataRow("gin_trgm_ops.")]
    public void A_class_Npgsql_wrote_with_an_empty_schema_or_name_is_refused_by_name(string written)
    {
        var refusal = Refused(ByNpgsql(written));

        StringAssert.Contains(refusal, $"names the operator class '{written}', which Npgsql's generator wrote with an empty schema or name");
        StringAssert.Contains(refusal, "Declare the index here afresh");
    }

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
