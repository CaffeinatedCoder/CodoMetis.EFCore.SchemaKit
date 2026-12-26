using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Legacy5xSqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Legacy;

/// <summary>
/// What 5.x could store of an index on SQL Server and the fixture does not hold (#380). Each
/// annotation is written as 5.x's serializer wrote it: <c>paths</c> and <c>unique</c> always, a
/// null left out. An index that is read shows as its drop against a model that declares nothing,
/// under the name it has in the database, or as no operations against the model that declares it.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ComplexIndexes5xIndexReaderTests
{
    private const string Annotation = "CustomIndex:CompositeIndexes";

    private static void Source(ModelBuilder source, string json, int? version, Action<ModelBuilder>? more)
    {
        MovedIndexes.Tables(source).Entity<Account>().HasAnnotation(Annotation, json);
        if (version is { } stated) source.HasAnnotation("CustomIndex:RenderingVersion", stated);
        more?.Invoke(source);
    }

    /// <summary>The statements of the first migration after the move, with nothing declared here.</summary>
    private static List<string> Dropped(string json, int? version = 3, Action<ModelBuilder>? more = null)
        => LegacyFixture.DiffFrom<MovedIndexes.NothingDeclared>(source => Source(source, json, version, more)).Shape();

    private static string Refused(string json, int? version = 3, Action<ModelBuilder>? more = null)
        => Assert.ThrowsExactly<InvalidOperationException>(() => Dropped(json, version, more)).Message;

    private static List<string> Against<TModel>(string json, int? version = 3) where TModel : ITestModel
        => LegacyFixture.DiffFrom<TModel>(source => Source(source, json, version, null)).Shape();

    [TestMethod]
    [DataRow(""), DataRow("[]")]
    public void An_annotation_that_holds_nothing_holds_no_index(string json)
        => CollectionAssert.AreEqual(Array.Empty<string>(), Dropped(json));

    // ── The same index, however 5.x stored it ──

    private sealed class TitleAndNick : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).Entity<Account>().DeclareSqlServer(ss =>
        [
            ss.Nonclustered(
                [ss.Key(x => x.Title), ss.Key(x => x.Nick)],
                include: [x => x.Rank, x => x.Contact.City],
                fillFactor: 70,
                compression: Compression.Page,
                online: true),
        ]);
    }

    /// <summary>
    /// A fill factor as a number or as text; a compression as the number of EF Core's enum or as
    /// its name; an included entry as a property path or as its column; nonclustered said or left
    /// unsaid. 5.x took each of these, and each is the one index.
    /// </summary>
    [TestMethod]
    [DataRow("""{"SqlServer:Include":["Rank","Contact.City"],"SqlServer:FillFactor":70,"SqlServer:DataCompression":2,"SqlServer:Online":true}""")]
    [DataRow("""{"SqlServer:Include":["Rank","Contact_City"],"SqlServer:FillFactor":"70","SqlServer:DataCompression":"Page","SqlServer:Online":true,"SqlServer:Clustered":false,"SqlServer:SortInTempDb":false}""")]
    public void Options_are_read_as_5x_took_them(string options)
        => CollectionAssert.AreEqual(
            Array.Empty<string>(),
            Against<TitleAndNick>($$"""[{"paths":["Title","Nick"],"unique":false,"props":{{options}}}]"""));

    private sealed class OnRank : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => MovedIndexes.Tables(modelBuilder).Entity<Account>().DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Rank).Desc()], name: "ix_both")]);
    }

    /// <summary>5.x's own rule for an index that holds both: the parts are the index, and the paths are not looked at.</summary>
    [TestMethod]
    public void Parts_are_the_index_where_paths_are_there_too()
        => CollectionAssert.AreEqual(
            Array.Empty<string>(),
            Against<OnRank>("""[{"paths":["Kind"],"parts":[{"path":"Rank","desc":true}],"unique":false,"name":"ix_both"}]"""));

    // ── A filter that ends with a statement terminator (#511) ──

    private const string Terminated = """[{"paths":["Kind"],"unique":false,"filter":"{Rank} > 1;","name":"ix_ranked"}]""";

    private sealed class Ranked : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => MovedIndexes.Tables(modelBuilder).Entity<Account>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.Kind, where: x => Sql.Raw<bool>("{Rank} > 1"), name: "ix_ranked")]);
    }

    private sealed class RankedAsWritten : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => MovedIndexes.Tables(modelBuilder).Entity<Account>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.Kind, where: x => Sql.Raw<bool>("{Rank} > 1;"), name: "ix_ranked")]);
    }

    /// <summary>The first migration after the move, up and down, from a 5.x snapshot with this annotation.</summary>
    private static (List<string> Up, List<string> Down) BothWays<TModel>(string json) where TModel : ITestModel
    {
        using var plain = Contexts.Of<TModel>();
        var builder = new ModelBuilder(plain.GetService<IConventionSetBuilder>().CreateConventionSet());
        Source(builder, json, 3, null);
        var stored = builder.FinalizeModel();
        using var context = LegacyFixture.Confirmed<TModel>(now => LegacyFixture.Prepare(now, stored));
        var snapshot = LegacyFixture.Prepare(context, stored);
        var differ = context.GetService<IMigrationsModelDiffer>();
        return (differ.GetDifferences(snapshot, context.Relational()).Sql(), differ.GetDifferences(context.Relational(), snapshot).Sql());
    }

    /// <summary>
    /// 5.x handed the filter to EF Core's generator, whose statement the server took with a
    /// terminator at its end. Against a model that declares nothing the index is dropped, and the
    /// way back creates it without the terminator, which is the same index.
    /// </summary>
    [TestMethod]
    public void A_filter_that_ends_with_a_terminator_is_dropped_and_created_again_by_the_way_back()
    {
        var (up, down) = BothWays<MovedIndexes.NothingDeclared>(Terminated);

        CollectionAssert.AreEqual(new[] { "DROP INDEX [ix_ranked] ON [accounts];" }, up);
        CollectionAssert.AreEqual(new[] { "EXEC(N'CREATE NONCLUSTERED INDEX [ix_ranked] ON [accounts] ([Kind]) WHERE [Rank] > 1');" }, down);
    }

    /// <summary>
    /// One ahead of a comment that a backslash or a name could be read into goes too where an option
    /// stands behind the filter: the server refused the way back (Msg 102, #670).
    /// </summary>
    [TestMethod]
    public void A_filter_with_a_terminator_ahead_of_its_comment_is_created_again_by_the_way_back()
    {
        var (up, down) = BothWays<MovedIndexes.NothingDeclared>(
            """[{"paths":["Kind"],"unique":false,"props":{"SqlServer:FillFactor":80},"filter":"{Nick} <> N'c:\\'; -- it's the root","name":"ix_ranked"}]""");

        CollectionAssert.AreEqual(new[] { "DROP INDEX [ix_ranked] ON [accounts];" }, up);
        CollectionAssert.AreEqual(
            new[] { "EXEC(N'CREATE NONCLUSTERED INDEX [ix_ranked] ON [accounts] ([Kind]) WHERE [Nick] <> N''c:\\'' -- it''s the root \n WITH (FILLFACTOR = 80)');" },
            down);
    }

    /// <summary>
    /// And it is the index the model declares, with the terminator and without it: nothing to do,
    /// up and down. The control is the same filter over another value.
    /// </summary>
    [TestMethod]
    public void A_filter_that_ends_with_a_terminator_is_the_index_declared_with_it_and_without_it()
    {
        foreach (var (up, down) in new[] { BothWays<Ranked>(Terminated), BothWays<RankedAsWritten>(Terminated) })
        {
            Assert.AreEqual("", string.Join("\n", up));
            Assert.AreEqual("", string.Join("\n", down));
        }

        var (other, back) = BothWays<Ranked>(Terminated.Replace("> 1;", "> 2;", StringComparison.Ordinal));
        CollectionAssert.AreEqual(new[] { "DROP INDEX [ix_ranked] ON [accounts];", "EXEC(N'CREATE NONCLUSTERED INDEX [ix_ranked] ON [accounts] ([Kind]) WHERE [Rank] > 1');" }, other);
        CollectionAssert.AreEqual(new[] { "DROP INDEX [ix_ranked] ON [accounts];", "EXEC(N'CREATE NONCLUSTERED INDEX [ix_ranked] ON [accounts] ([Kind]) WHERE [Rank] > 2');" }, back);
    }

    // ── The filter IS NOT NULL of the third rendering version ──

    private sealed class UniqueOverThree : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => MovedIndexes.Tables(modelBuilder).Entity<Account>().DeclareSqlServer(ss =>
            [ss.Nonclustered([ss.Key(x => x.Nick), ss.Key(x => x.Rank), ss.Key(x => x.Score), ss.Key(x => x.DeletedOn)], unique: true, where: x => x.Nick != null && x.Score != null && x.DeletedOn != null)]);
    }

    /// <summary>
    /// Over three keys that can be null, beside one that cannot: the filter is over the three, in
    /// the order of the keys, and is what the lambda that says it writes.
    /// </summary>
    [TestMethod]
    public void A_unique_index_over_keys_that_can_be_null_has_the_filter_5x_gave_it()
        => CollectionAssert.AreEqual(
            Array.Empty<string>(),
            Against<UniqueOverThree>("""[{"paths":["Nick","Rank","Score","DeletedOn"],"unique":true}]"""));

    private sealed class UniqueOnNick : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => MovedIndexes.Tables(modelBuilder).Entity<Account>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.Nick, unique: true, name: "ux_nick")]);
    }

    /// <summary>
    /// 5.x gave the filter from its third rendering version on (5.5.0), and a model declared before
    /// kept its index without one: so does the reader.
    /// </summary>
    [TestMethod]
    [DataRow(null), DataRow(1), DataRow(2)]
    public void Before_the_third_rendering_version_a_unique_index_has_no_filter(int? version)
        => CollectionAssert.AreEqual(Array.Empty<string>(), Against<UniqueOnNick>("""[{"paths":["Nick"],"unique":true,"name":"ux_nick"}]""", version));

    /// <summary>And with it, the same declaration is another index: the one without the filter is dropped, the one with it created.</summary>
    [TestMethod]
    public void From_the_third_rendering_version_on_the_same_declaration_is_another_index()
        => CollectionAssert.AreEqual(
            new[] { "DROP INDEX [ux_nick] ON [accounts];", "CREATE UNIQUE NONCLUSTERED INDEX [ux_nick] ON [accounts] ([Nick]);" },
            Against<UniqueOnNick>("""[{"paths":["Nick"],"unique":true,"name":"ux_nick"}]"""));

    /// <summary>No filter for an index that is not unique, one that has a condition of its own, or one that is clustered.</summary>
    [TestMethod]
    [DataRow("""[{"paths":["Nick"],"unique":false,"name":"ux_nick"}]""", "CREATE NONCLUSTERED INDEX [ux_nick] ON [accounts] ([Nick]);")]
    [DataRow("""[{"paths":["Nick"],"unique":true,"filter":"[Rank] > 0","name":"ux_nick"}]""", "EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX [ux_nick] ON [accounts] ([Nick]) WHERE [Rank] > 0');")]
    [DataRow("""[{"paths":["Nick"],"unique":true,"name":"ux_nick","props":{"SqlServer:Clustered":true}}]""", "CREATE UNIQUE CLUSTERED INDEX [ux_nick] ON [accounts] ([Nick]) WITH (DATA_COMPRESSION = NONE);")]
    public void No_other_index_gets_the_filter(string json, string created)
    {
        using var context = Contexts.Of<MovedIndexes.NothingDeclared>();
        var builder = new ModelBuilder(context.GetService<IConventionSetBuilder>().CreateConventionSet());
        Source(builder, json, 3, more: null);
        var creates = context.GetService<IMigrationsModelDiffer>()
            .GetDifferences(context.Relational(), LegacyFixture.Prepare(context, builder.FinalizeModel())).Sql();

        CollectionAssert.AreEqual(new[] { created }, creates);
    }

    // ── What SqlServerIndex cannot say ──

    /// <summary>
    /// Each is refused by name, the index's and the type's. 5.x refused most of them at the diff
    /// itself, so no database holds one; a snapshot can, from a model 5.x never scaffolded.
    /// </summary>
    [TestMethod]
    [DataRow("""[{"paths":[],"parts":[{"expr":"lower([Email])"}],"unique":false,"name":"ix_lower"}]""", "the index 'ix_lower' of Account", "is on the expression 'lower([Email])'", "computed column that is persisted")]
    [DataRow("""[{"paths":[],"parts":[{"tmpl":"upper({Title})"}],"unique":false}]""", "the index 'upper({Title})' of Account", "is on the expression 'upper({Title})'", "computed column that is persisted")]
    [DataRow("""[{"paths":[],"parts":[{"path":"Score","nulls":"First"}],"unique":false}]""", "the index 'Score' of Account", "puts the nulls of 'Score' first, and SQL Server has no order for nulls", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"Npgsql:IndexMethod":"gin"}}]""", "the index 'Rank' of Account", "carries the option 'Npgsql:IndexMethod', which is none of SQL Server's", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:Sparse":true}}]""", "the index 'Rank' of Account", "carries the option 'SqlServer:Sparse', which is none of SQL Server's", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:FillFactor":0}}]""", "the index 'Rank' of Account", "has the fill factor '0', and SQL Server's is a whole number from 1 to 100", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:FillFactor":101}}]""", "the index 'Rank' of Account", "has the fill factor '101'", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:FillFactor":"most"}}]""", "the index 'Rank' of Account", "has the fill factor 'most'", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:DataCompression":3}}]""", "the index 'Rank' of Account", "has the data compression '3', and an index of SQL Server's is compressed by none, row or page", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:DataCompression":"ColumnStore"}}]""", "the index 'Rank' of Account", "has the data compression 'ColumnStore'", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:Include":["Nowhere"]}}]""", "the index 'Rank' of Account", "includes 'Nowhere', which is neither a property of Account nor the column of one", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:Clustered":true,"SqlServer:Include":["Kind"]}}]""", "the index 'Rank' of Account", "is clustered and includes columns, which a clustered index cannot", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"filter":"[Rank] > 0","props":{"SqlServer:Clustered":true}}]""", "the index 'Rank' of Account", "is clustered and has a condition, which a clustered index cannot", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank","Rank"],"unique":false}]""", "the index 'Rank, Rank' of Account", "is refused as a declaration: 'Rank' is a key of the index twice", "Remove it from the model")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:Include":["Rank"]}}]""", "the index 'Rank' of Account", "is refused as a declaration: 'Rank' is a key of the index and is also a column it carries", "Remove it from the model")]
    public void What_SqlServerIndex_cannot_say_is_refused_by_name(string json, string index, string what, string wayOff)
    {
        var refused = Refused(json);

        StringAssert.Contains(refused, $"The model snapshot holds {index} as EFCore.ComplexIndexes 5.x stored it");
        StringAssert.Contains(refused, what);
        StringAssert.Contains(refused, wayOff);
    }

    /// <summary>
    /// Before its third rendering version 5.x had an index of a TPC type in that type's table
    /// alone; a declaration here has a copy in every table. Read as one, the next migration would
    /// say the copies are there.
    /// </summary>
    [TestMethod]
    [DataRow(null), DataRow(2)]
    public void An_index_on_a_TPC_type_with_derived_types_before_the_third_rendering_version_is_refused(int? version)
    {
        var refused = Refused("[]", version, more: source => source.Entity<Vehicle>().HasAnnotation(Annotation, """[{"paths":["Plate"],"unique":true,"name":"ux_plate"}]"""));

        StringAssert.Contains(refused, "The model snapshot holds the index 'ux_plate' of Vehicle as EFCore.ComplexIndexes 5.x stored it");
        StringAssert.Contains(refused, "in a snapshot scaffolded before 5.5.0");
        StringAssert.Contains(refused, "Move the project to EFCore.ComplexIndexes 5.6.0 first");
    }

    /// <summary>What is not what 5.x wrote at all is refused too, and the type named: the indexes are in the database.</summary>
    [TestMethod]
    [DataRow("{", "")]
    [DataRow("{}", "it is not a list")]
    [DataRow("[1]", "an index is not an object")]
    [DataRow("""[{"paths":[1],"unique":false}]""", "a path is not text")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"include":["Kind"]}]""", "an index holds 'include' in a form 5.x did not write")]
    [DataRow("""[{"paths":["Rank"],"unique":"yes"}]""", "an index holds 'unique' in a form 5.x did not write")]
    [DataRow("""[{"paths":[],"parts":[1],"unique":false}]""", "a part is not an object")]
    [DataRow("""[{"paths":[],"parts":[{"path":"Rank","asc":true}],"unique":false}]""", "a part holds 'asc' in a form 5.x did not write")]
    [DataRow("""[{"paths":[],"parts":[{"path":"Rank","expr":"[Rank]"}],"unique":false}]""", "a part needs exactly one of 'path', 'expr' and 'tmpl'")]
    [DataRow("""[{"paths":[],"unique":false}]""", "an index has no parts")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:FillFactor":{"value":70}}}]""", "the option 'SqlServer:FillFactor' is neither text, a flag, a number nor a list")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:Clustered":"yes"}}]""", "the option 'SqlServer:Clustered' is not of the type 5.x wrote")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:Online":1}}]""", "the option 'SqlServer:Online' is not of the type 5.x wrote")]
    [DataRow("""[{"paths":["Rank"],"unique":false,"props":{"SqlServer:Include":"Kind"}}]""", "the option 'SqlServer:Include' is not of the type 5.x wrote")]
    public void What_5x_did_not_write_is_refused(string json, string why)
    {
        var refused = Refused(json);

        StringAssert.Contains(refused, "The model snapshot holds indexes of Account as EFCore.ComplexIndexes 5.x stored them");
        StringAssert.Contains(refused, why);
    }

    // ── On a property ──

    private static void OnFax(ModelBuilder source, Action<Microsoft.EntityFrameworkCore.Metadata.Builders.ComplexTypePropertyBuilder<string?>> annotate)
        => MovedIndexes.Tables(source).Entity<Account>().ComplexProperty(x => x.Contact, contact => annotate(contact.Property(x => x.Fax)));

    /// <summary>5.x read the marker with <c>is true</c>: anything else declares nothing.</summary>
    [TestMethod]
    public void A_marker_that_is_not_true_declares_nothing()
        => CollectionAssert.AreEqual(
            Array.Empty<string>(),
            LegacyFixture.DiffFrom<MovedIndexes.NothingDeclared>(source => OnFax(source, fax => fax.HasAnnotation("CustomIndex:IsIndexed", false))).Shape());

    /// <summary>
    /// Beside the marker, an annotation of SQL Server's that is no index option is a fact about the
    /// column, and is passed over as 5.x passed it over; an annotation of Npgsql's is refused, as
    /// 5.x refused it.
    /// </summary>
    [TestMethod]
    public void Beside_the_marker_a_fact_about_the_column_is_passed_over_and_an_option_of_Npgsqls_refused()
    {
        // The column itself is altered too, by EF Core, since the model here says nothing of sparse.
        CollectionAssert.Contains(
            LegacyFixture.DiffFrom<MovedIndexes.NothingDeclared>(source => OnFax(source, fax => fax
                .HasAnnotation("CustomIndex:IsIndexed", true)
                .HasAnnotation("SqlServer:Sparse", true))).Shape(),
            "DROP INDEX [IX_accounts_Contact_Fax] ON [accounts];");

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => LegacyFixture.DiffFrom<MovedIndexes.NothingDeclared>(source => OnFax(source, fax => fax
            .HasAnnotation("CustomIndex:IsIndexed", true)
            .HasAnnotation("Npgsql:IndexMethod", "gin")))).Message;
        StringAssert.Contains(refused, "The model snapshot holds the index 'Contact.Fax' of Account as EFCore.ComplexIndexes 5.x stored it");
        StringAssert.Contains(refused, "carries the option 'Npgsql:IndexMethod'");
    }
}
