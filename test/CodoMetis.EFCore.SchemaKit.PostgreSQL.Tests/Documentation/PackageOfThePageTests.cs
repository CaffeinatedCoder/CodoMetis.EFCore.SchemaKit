using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Documentation;

/// <summary>
/// The package <c>docs/write-your-own-package.md</c> builds up (#628), compiled and asked: how its
/// samples are opted into the contract, and that the contributor the page shows writes what the
/// page says it writes. What PostgreSQL makes of it is <c>PackageOfThePageLiveTests</c>.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PackageOfThePageTests
{
    private const string Create =
        """CREATE INDEX "IX_products_Brand_Color_Size" ON products USING bloom ("Brand", "Color", "Size") WITH (length = 96) WHERE "RetiredOn" IS NULL;""";

    private const string Extension = "CREATE EXTENSION IF NOT EXISTS bloom;";

    private const string Drop = """DROP INDEX "IX_products_Brand_Color_Size";""";

    // ── How the samples are compiled ──

    [TestMethod]
    public void The_samples_of_the_page_compile_as_one_package()
    {
        Assert.IsGreaterThan(8, PackageOfThePage.Samples.Count, "The samples of the page are no longer found.");

        var reported = PackageOfThePage.Diagnostics(PackageOfThePage.Samples, PackageOfThePage.NoWarn);
        Assert.IsEmpty(reported, string.Join("\n", reported));
    }

    /// <summary>
    /// The opt-in is the page's own: without what its project file suppresses, the samples need the
    /// mark. A page that forgot the line would tell its reader to write what does not build.
    /// </summary>
    [TestMethod]
    public void Without_the_line_of_the_pages_project_file_the_samples_do_not_compile()
    {
        CollectionAssert.AreEqual(new[] { "SK9001" }, PackageOfThePage.NoWarn.ToArray(), "The page's project file suppresses something else than the contract's mark.");
        CollectionAssert.Contains(PackageOfThePage.Diagnostics(PackageOfThePage.Samples, noWarn: []).Select(d => d.Id).ToList(), "SK9001");
    }

    [TestMethod]
    [DataRow("public sealed partial class BloomContributor { protected override int OrderOf(BloomDescriptor index) => index.Rank; }", "CS1061")]
    [DataRow("public sealed partial class BloomContributor { protected override Impact ImpactOf(BloomDescriptor index) => new Impact.Lost(); }", "CS0115")]
    [DataRow("modelBuilder.Entity<Product>().DeclarePostgres(pg => [pg.Blooming([x => x.Brand])]);", "CS1061")]
    public void A_sample_of_the_page_that_names_a_member_that_does_not_exist_fails(string code, string id)
    {
        var broken = new Markdown.CodeBlock(Path.Combine(Markdown.Root, PackageOfThePage.Page), 1, "csharp", code);

        var reported = PackageOfThePage.Diagnostics([.. PackageOfThePage.Samples, broken], PackageOfThePage.NoWarn);

        CollectionAssert.AreEqual(new[] { (id, broken.ToString()) }, reported.Select(d => (d.Id, d.Location.SourceTree!.FilePath)).ToArray(), string.Join("\n", reported));
    }

    /// <summary>The version the page's project asks for is this one's, and no other: what a package outside the repository has for a check of the kernel.</summary>
    [TestMethod]
    public void The_pages_project_references_exactly_the_version_the_page_is_about()
    {
        var reference = PackageOfThePage.Project.Descendants("PackageReference").Single();
        var version = Regex.Match(File.ReadAllText(Path.Combine(Markdown.Root, "Directory.Build.props")), "<Version>(.+)</Version>").Groups[1].Value;

        Assert.AreEqual("CodoMetis.EFCore.SchemaKit.PostgreSQL", reference.Attribute("Include")!.Value);
        Assert.AreEqual($"[{version}]", reference.Attribute("Version")!.Value);
    }

    // ── What the page says of its contributor ──

    /// <summary>The statements the page shows are the ones of the first migration, around EF Core's table.</summary>
    [TestMethod]
    public void The_first_migration_has_the_statements_the_page_shows()
    {
        var shown = Markdown.CodeBlocks(Path.Combine(Markdown.Root, PackageOfThePage.Page)).First(block => block.Info == "sql").Code.Split('\n');

        CollectionAssert.AreEqual(new[] { Extension, Create }, shown);
        CollectionAssert.AreEqual(new[] { shown[0], nameof(CreateTableOperation), shown[1] }, Diff(null, "Page").Shape());
    }

    /// <summary>The annotation the page shows is what the model holds.</summary>
    [TestMethod]
    public void The_stored_form_is_the_one_the_page_shows()
    {
        using var context = PackageOfThePage.Context("Page");
        var stored = context.GetService<IDesignTimeModel>().Model.GetEntityTypes().Single().GetAnnotations().Single(a => a.Name.StartsWith("CodoMetis:", StringComparison.Ordinal));
        var shown = Markdown.CodeBlocks(Path.Combine(Markdown.Root, PackageOfThePage.Page)).Single(block => block.Info == "text").Code;

        Assert.AreEqual($"{stored.Name}\n{stored.Value}", shown);
    }

    [TestMethod]
    [DataRow("Page")]
    [DataRow("AnotherName")]
    [DataRow("BuiltConcurrently")]
    [DataRow("ByHand")]
    public void A_model_against_its_own_snapshot_is_no_migration_either_way(string variant)
    {
        using var context = PackageOfThePage.Context(variant);
        var model = context.Relational();
        // The context is a type of the page's assembly, which is on no disk to compile the snapshot against.
        var code = Regex.Replace(Snapshots.Code(context), @"\[DbContext\(typeof\(.+\)\)\]", "[DbContext(typeof(DbContext))]");
        var snapshot = context.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Compile(code), designTime: true, validationLogger: null).GetRelationalModel();
        var differ = context.GetService<IMigrationsModelDiffer>();

        Assert.IsEmpty(differ.GetDifferences(snapshot, model));
        Assert.IsEmpty(differ.GetDifferences(model, snapshot));
    }

    [TestMethod]
    public void Each_change_of_the_index_is_the_statements_the_page_says()
    {
        CollectionAssert.AreEqual(new[] { """ALTER INDEX "IX_products_Brand_Color_Size" RENAME TO ix_catalog;""" }, Diff("Page", "AnotherName").Shape());
        CollectionAssert.AreEqual(new[] { Extension, Drop, Create.Replace("96", "160", StringComparison.Ordinal) }, Diff("Page", "AnotherLength").Shape());
        CollectionAssert.AreEqual(new[] { Drop }, Diff("Page", "WithoutTheIndex").Shape());

        // How it is built is not what it is: no migration, and the create outside a transaction.
        Assert.IsEmpty(Diff("Page", "BuiltConcurrently"));
        var concurrently = Diff("WithoutTheIndex", "BuiltConcurrently").OfType<SqlOperation>().Single(o => o.Sql.StartsWith("CREATE INDEX", StringComparison.Ordinal));
        Assert.AreEqual(Create.Replace("CREATE INDEX", "CREATE INDEX CONCURRENTLY", StringComparison.Ordinal), concurrently.Sql);
        Assert.IsTrue(concurrently.SuppressTransaction);
    }

    /// <summary>
    /// In another schema than the default one the drop and the rename name it, as the page says: without
    /// it PostgreSQL takes the first index of the name on the search path.
    /// </summary>
    [TestMethod]
    public void In_a_schema_the_drop_and_the_rename_name_the_schema()
    {
        CollectionAssert.AreEqual(new[] { """DROP INDEX shop."IX_products_Brand_Color_Size";""" }, Diff("MovedTable", "MovedTableWithoutTheIndex").Shape());
        CollectionAssert.AreEqual(new[] { """ALTER INDEX shop."IX_products_Brand_Color_Size" RENAME TO ix_catalog;""" }, Diff("MovedTable", "MovedTableAndAnotherName").Shape());
        CollectionAssert.AreEqual(new[] { Extension, Create.Replace("ON products", "ON shop.products", StringComparison.Ordinal) }, Diff("MovedTableWithoutTheIndex", "MovedTable").Shape());
    }

    [TestMethod]
    public void Each_change_under_the_index_is_answered_as_the_page_says()
    {
        CollectionAssert.AreEqual(
            new[] { nameof(RenameColumnOperation), nameof(RenameColumnOperation), """ALTER INDEX "IX_products_Brand_Color_Size" RENAME TO "IX_products_Maker_Color_Size";""" },
            Diff("Page", "RenamedColumns").Shape());

        Assert.IsEmpty(Diff("Page", "AnotherDefaultOfAKey").OfType<SqlOperation>());
        Assert.IsEmpty(Diff("Page", "AnotherTypeOfAKey").OfType<SqlOperation>());

        CollectionAssert.AreEqual(new[] { Extension, Drop, nameof(AlterColumnOperation), Create }, Diff("Page", "AnotherTypeInTheCondition").Shape());

        // SQL written by hand goes on saying the old name, so the index is built again around the rename.
        CollectionAssert.AreEqual(
            new[] { Extension, "DROP INDEX ix_catalog;", nameof(RenameColumnOperation), """CREATE INDEX ix_catalog ON products USING bloom ("Brand") WHERE "GoneOn" IS NULL;""" },
            Diff("ByHand", "ByHandOverARenamedColumn").Shape());
    }

    /// <summary>A finding attached to the key is of the own model alone: a snapshot with the same index can be left.</summary>
    [TestMethod]
    public void A_column_bloom_does_not_take_is_the_pages_finding_and_a_snapshot_with_one_can_be_left()
    {
        using var refused = PackageOfThePage.Context("ATypeBloomDoesNotTake");
        var exception = Assert.ThrowsExactly<SchemaValidationException>(() => refused.GetService<IMigrationsModelDiffer>().GetDifferences(null, refused.Relational()));
        Assert.AreEqual(
            "ACME1001: Acme.Bloom bloom 'IX_products_Brand_Color_Size' on Product on the table 'products' has the key 'Size', which is bigint. A bloom index takes an integer or a text column. " +
            "Map the property to an integer or a text column, or take it out of the index.",
            exception.Message);
        CollectionAssert.AreEqual(
            new[]
            {
                "table=products", "object=Acme.Bloom bloom 'IX_products_Brand_Color_Size' on Product", "property=Size", "storeType=bigint",
                "wayOut=Map the property to an integer or a text column, or take it out of the index.",
            },
            exception.Diagnostics.Single().Details.Select(detail => $"{detail.Key}={detail.Value}").ToList());

        CollectionAssert.Contains(Diff("ATypeBloomDoesNotTake", "WithoutTheIndex").Shape(), Drop);
    }

    [TestMethod]
    public void The_name_of_one_of_EF_Cores_own_indexes_is_taken()
    {
        using var context = PackageOfThePage.Context("UnderANameOfEfCores");
        var exception = Assert.ThrowsExactly<SchemaValidationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()));

        Assert.IsInstanceOfType<SchemaDiagnostic.NameCollision>(exception.Diagnostics.Single());
    }

    private static IReadOnlyList<MigrationOperation> Diff(string? from, string to)
    {
        using var source = from is null ? null : PackageOfThePage.Context(from);
        using var target = PackageOfThePage.Context(to);
        return target.GetService<IMigrationsModelDiffer>().GetDifferences(source?.Relational(), target.Relational());
    }
}
