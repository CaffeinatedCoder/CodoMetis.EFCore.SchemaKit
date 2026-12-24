using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// The golden corpus of a provider's package (#33, #633): for each model, the statement every
/// declaration is created by, from the configured model and from its compiled snapshot, held to a
/// checked-in file for each resolution epoch. Each package's <c>GoldenCorpusTests</c> says which
/// models are in it and how a file is written.
/// </summary>
/// <param name="project">The test project's folder under <c>test/</c>, whose folder <c>GoldenCorpus</c> holds the files.</param>
/// <param name="current">The epoch a declaration written by this version carries, which is the one it resolves under.</param>
/// <param name="lineBreak">What stands in the file for a line break inside a statement, each of which is one line there.</param>
/// <param name="models">The models, each under the name its lines stand under.</param>
internal sealed class EpochCorpus(string project, int current, string lineBreak, Func<IEnumerable<(string Name, DbContext Context)>> models)
{
    private string FileOf(int epoch) => Path.Combine(RepositoryLayout.Root, "test", project, "GoldenCorpus", $"epoch-{epoch}.txt");

    private string Resolved()
    {
        var text = new StringBuilder();
        foreach (var (name, context) in models())
        {
            using (context)
            {
                var differ = context.GetService<IMigrationsModelDiffer>();
                var model = Created(differ.GetDifferences(null, context.GetService<IDesignTimeModel>().Model.GetRelationalModel()));
                var snapshot = Created(differ.GetDifferences(null, context.GetService<IModelRuntimeInitializer>()
                    .Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null).GetRelationalModel()));

                CollectionAssert.AreEqual(model, snapshot, $"{name}: the configured model and its snapshot resolve alike");
                text.Append("# ").AppendLine(name);
                foreach (var statement in model) text.AppendLine(statement);
                text.AppendLine();
            }
        }

        return text.ToString().ReplaceLineEndings("\n");
    }

    // An extension is the dialect's to ensure and no declaration's statement.
    private List<string> Created(IReadOnlyList<MigrationOperation> operations)
        => [.. operations.OfType<SqlOperation>().Select(o => o.Sql.Trim().ReplaceLineEndings(lineBreak)).Where(sql => !sql.StartsWith("CREATE EXTENSION", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    public void The_current_epoch_resolves_the_corpus_as_its_file_says()
    {
        var file = FileOf(current);
        var corpus = Resolved();

        if (Environment.GetEnvironmentVariable("SCHEMAKIT_GOLDEN_WRITE") == "1" && !File.Exists(file))
            File.WriteAllText(file, corpus);

        Assert.IsTrue(File.Exists(file), $"No corpus for epoch {current}: write it with SCHEMAKIT_GOLDEN_WRITE=1 and check it in.");
        var expected = File.ReadAllText(file).ReplaceLineEndings("\n");
        if (expected == corpus) return;

        var (was, now) = (expected.Split('\n'), corpus.Split('\n'));
        Assert.Fail(
            $"Epoch {current} resolves the corpus otherwise than its file says. A declaration a snapshot holds would be another object to this version. " +
            "Take the change back, or make it a new epoch: raise ResolutionEpoch.Current and write its file. " +
            "Before 11.0.0, a fix that is meant to move it rewrites the file and says so in the changelog (this class's remarks).\n" +
            $"Gone: {string.Join("\n      ", was.Except(now))}\nNew:  {string.Join("\n      ", now.Except(was))}");
    }

    public void Every_epoch_up_to_the_current_one_has_its_file()
    {
        for (var epoch = 1; epoch <= current; epoch++)
            Assert.IsTrue(RepositoryLayout.Files().Contains(FileOf(epoch)), $"epoch-{epoch}.txt is not in the repository.");
    }
}
