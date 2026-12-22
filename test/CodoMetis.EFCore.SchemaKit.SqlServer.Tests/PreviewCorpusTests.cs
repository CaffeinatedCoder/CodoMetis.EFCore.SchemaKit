using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Previews.SqlServer;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The snapshot each published version of the package wrote for one model with every kind of
/// declaration (#545): a project that scaffolded with that version can take every index out of its
/// model, and goes on to this version with no operations.
/// </summary>
[TestClass]
public sealed class PreviewCorpusTests
{
    private static readonly PreviewCorpus Corpus = new(
        "SqlServer", options => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit()), PreviewModel.Tables, PreviewModel.Build);

    public static IEnumerable<object[]> Versions => Corpus.Versions.Select(version => new object[] { version });

    /// <summary>
    /// The step of a release that comes after it: the version just published gets its file when the
    /// next one is opened (CONTRIBUTING.md, Branches and releases). preview.6 is the first with the package.
    /// </summary>
    [TestMethod]
    public void Every_published_version_from_preview_6_on_has_its_snapshot()
    {
        CollectionAssert.AreEqual(PreviewCorpus.Published("11.0.0-preview.6").ToList(), Corpus.Versions.ToList(),
            "Add the version to PreviewModel.Versions and run test/Fixtures/Previews/generate.sh SqlServer <version>.");
        CollectionAssert.AreEqual(PreviewModel.Versions, Corpus.Versions.ToList());
    }

    [TestMethod, DynamicData(nameof(Versions))]
    public void The_file_holds_every_declaration_of_the_model(string version)
        => CollectionAssert.AreEquivalent(PreviewModel.Declared(version), Corpus.Held(version));

    [TestMethod, DynamicData(nameof(Versions))]
    public void Every_object_taken_out_is_a_drop_and_its_way_back_a_create(string version) => Corpus.Everything_taken_out(version);

    [TestMethod, DynamicData(nameof(Versions))]
    public void The_same_model_declared_here_is_no_operations_both_ways(string version)
    {
        var (up, down) = Corpus.Declared_here(version);
        Assert.IsEmpty(up, string.Join("\n", up));
        Assert.IsEmpty(down, string.Join("\n", down));
    }
}
