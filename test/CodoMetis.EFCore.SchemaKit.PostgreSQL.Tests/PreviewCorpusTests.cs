using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Previews.PostgreSQL;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The snapshot each published version of the package wrote for one model with every kind of
/// declaration (#545): a project that scaffolded with that version can take every object out of its
/// model, and goes on to this version with no operations.
/// </summary>
[TestClass]
public sealed class PreviewCorpusTests
{
    private static readonly PreviewCorpus Corpus = new(
        "PostgreSQL", options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), PreviewModel.Tables, PreviewModel.Build);

    public static IEnumerable<object[]> Versions => Corpus.Versions.Select(version => new object[] { version });

    /// <summary>
    /// What this version declares otherwise than the one that scaffolded, on purpose: the object,
    /// what the snapshot's says, and what this version's says. A row that is no longer true fails.
    /// </summary>
    private static readonly Dictionary<string, (string Name, string Was, string Is)> Rebuilt = new()
    {
        // A float compared with a real column is written as the double it is (#127): 0.1 was a
        // numeric to the server and true of no row that holds 0.1f.
        ["11.0.0-preview.2"] = ("ix_phase", "\"Weight\" <> 0.1)", "\"Weight\" <> 0.10000000149011612)"),
        ["11.0.0-preview.3"] = ("ix_phase", "\"Weight\" <> 0.1)", "\"Weight\" <> 0.10000000149011612)"),
        ["11.0.0-preview.4"] = ("ix_phase", "\"Weight\" <> 0.1)", "\"Weight\" <> 0.10000000149011612)"),
    };

    /// <summary>
    /// The step of a release that comes after it: the version just published gets its file when the
    /// next one is opened (CONTRIBUTING.md, Branches and releases). preview.1 has none, since its
    /// format, <c>v</c> 2, is refused by decision (#9).
    /// </summary>
    [TestMethod]
    public void Every_published_version_from_preview_2_on_has_its_snapshot()
    {
        CollectionAssert.AreEqual(PreviewCorpus.Published("11.0.0-preview.2").ToList(), Corpus.Versions.ToList(),
            "Add the version to PreviewModel.Versions and run test/Fixtures/Previews/generate.sh PostgreSQL <version>.");
        CollectionAssert.AreEqual(PreviewModel.Versions, Corpus.Versions.ToList());
    }

    [TestMethod, DynamicData(nameof(Versions))]
    public void The_file_holds_every_declaration_of_the_model(string version)
        => CollectionAssert.AreEquivalent(PreviewModel.Declared(version), Corpus.Held(version));

    [TestMethod, DynamicData(nameof(Versions))]
    public void Every_object_taken_out_is_a_drop_and_its_way_back_a_create(string version)
        => Corpus.Everything_taken_out(version, Rebuilt.TryGetValue(version, out var row) ? [row.Name] : []);

    [TestMethod, DynamicData(nameof(Versions))]
    public void The_same_model_declared_here_is_no_operations_both_ways(string version)
    {
        var (up, down) = Corpus.Declared_here(version);

        if (!Rebuilt.TryGetValue(version, out var row))
        {
            Assert.IsEmpty(up, string.Join("\n", up));
            Assert.IsEmpty(down, string.Join("\n", down));
            return;
        }

        Is(up, row.Is);
        Is(down, row.Was);

        void Is(IReadOnlyList<string> statements, string condition)
        {
            Assert.HasCount(2, statements, string.Join("\n", statements));
            StringAssert.StartsWith(statements[0], $"DROP INDEX booking.{row.Name}");
            StringAssert.StartsWith(statements[1], $"CREATE INDEX {row.Name} ");
            StringAssert.Contains(statements[1], condition);
        }
    }
}
