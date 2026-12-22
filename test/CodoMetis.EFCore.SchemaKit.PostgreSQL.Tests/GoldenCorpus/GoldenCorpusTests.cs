using System.Text;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.GoldenCorpus;

/// <summary>
/// The golden corpus of the resolution epoch (#33; <c>design/schemakit-core-plan.md</c>,
/// section 3.5). For each model of the corpus, the statement every declaration is created by,
/// resolved from the configured model and from its compiled snapshot, the property bag without
/// converters that broke 5.3.0. The text is checked in, one file per epoch: a change to what a
/// path resolves to, a cast, a JSON member, a default name, moves a line, and fails here until it
/// is either taken back or made a new epoch with a file of its own.
/// </summary>
/// <remarks>
/// Until 11.0.0 a preview may change what epoch 1 resolves to, as #125 and #127 did, with a
/// changelog line that says the object is dropped and created by the next migration: such a PR
/// rewrites <c>epoch-1.txt</c> (delete it and run with the variable below). From 11.0.0 on it is a
/// new epoch. To write a new epoch's file: raise <c>Current</c>, run this class with
/// <c>SCHEMAKIT_GOLDEN_WRITE=1</c>, and check in the file it writes beside the others, which stay.
/// </remarks>
[TestClass]
[DoNotParallelize]
public sealed class GoldenCorpusTests
{
    /// <summary>The epoch a declaration written by this version carries, which is the one it resolves under.</summary>
    private static int Current => PgSchema.For<RoleGrant>().BTree(x => x.GranteeId).Declaration.Epoch;

    private static string Folder => Path.Combine(RepositoryLayout.Root, "test", "CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests", "GoldenCorpus");

    private static string FileOf(int epoch) => Path.Combine(Folder, $"epoch-{epoch}.txt");

    /// <summary>The corpus: members of a JSON document of every kind, the 32 indexes 5.x built of every shape, exclusion constraints, the row guard's function, delete guards, and a value operator inside itself.</summary>
    private static IEnumerable<(string Name, DbContext Context)> Models()
    {
        yield return (nameof(JsonModels.EveryMember), Contexts.Of<JsonModels.EveryMember>());
        yield return (nameof(MovedIndexes) + "." + nameof(MovedIndexes.Declared), LegacyFixture.Context<MovedIndexes.Declared>());
        yield return (nameof(Harness.Models) + "." + nameof(Harness.Models.Scheduling), Contexts.Of<Harness.Models.Scheduling>());
        yield return (nameof(Harness.Models) + "." + nameof(Harness.Models.WithAnExpressionOverTheNote), Contexts.Of<Harness.Models.WithAnExpressionOverTheNote>());
        // The row guard's function (#446): its body is part of its statement, and permanent.
        yield return (nameof(RowConstraintModels) + "." + nameof(RowConstraintModels.TwoSchemas), Contexts.Of<RowConstraintModels.TwoSchemas>());
        // The delete guard (#47): its trigger, with a condition and without, over every kind of
        // member of a document, on each table of a hierarchy.
        yield return (nameof(DeleteGuardModels) + "." + nameof(DeleteGuardModels.OnClosedDossiers), Contexts.Of<DeleteGuardModels.OnClosedDossiers>());
        yield return (nameof(DeleteGuardModels) + "." + nameof(DeleteGuardModels.Always), Contexts.Of<DeleteGuardModels.Always>());
        yield return (nameof(DeleteGuardModels) + "." + nameof(DeleteGuardModels.UnlessDraft), Contexts.Of<DeleteGuardModels.UnlessDraft>());
        yield return (nameof(DeleteGuardModels) + "." + nameof(DeleteGuardModels.OnATpcRoot), Contexts.Of<DeleteGuardModels.OnATpcRoot>());
        yield return (nameof(DeleteGuardModels) + "." + nameof(DeleteGuardModels.OnEveryMember), Contexts.Of<DeleteGuardModels.OnEveryMember>());
        // A path that names a derived type that shares the table (#85): its form is permanent.
        yield return (nameof(DerivedTypeModels) + "." + nameof(DerivedTypeModels.Declared), Contexts.Of<DerivedTypeModels.Declared>());

        // A ?? inside a ?? and a concatenation inside a concatenation, which no model above has (#519).
        yield return (nameof(ChainModels) + "." + nameof(ChainModels.Unnamed), Contexts.Of<ChainModels.Unnamed>());

        // What EF Core shortens or casts before it writes a query (#548): one of each shape.
        yield return (nameof(NormalizedModels) + "." + nameof(NormalizedModels.Unnamed), Contexts.Of<NormalizedModels.Unnamed>());
    }

    private static string Corpus()
    {
        var text = new StringBuilder();
        foreach (var (name, context) in Models())
        {
            using (context)
            {
                var differ = context.GetService<IMigrationsModelDiffer>();
                var model = Created(differ.GetDifferences(null, context.Relational()));
                var snapshot = Created(differ.GetDifferences(null, context.GetService<IModelRuntimeInitializer>()
                    .Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null).GetRelationalModel()));

                CollectionAssert.AreEqual(model, snapshot, $"{name}: the configured model and its snapshot resolve alike");
                text.Append("# ").AppendLine(name);
                foreach (var statement in model) text.AppendLine(statement);
                text.AppendLine();
            }
        }

        return text.ToString().ReplaceLineEndings("\n");

        static List<string> Created(IReadOnlyList<MigrationOperation> operations)
            => [.. operations.OfType<SqlOperation>().Select(o => o.Sql.ReplaceLineEndings(" ").Trim()).Where(sql => !sql.StartsWith("CREATE EXTENSION", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
    }

    [TestMethod]
    public void The_current_epoch_resolves_the_corpus_as_its_file_says()
    {
        var file = FileOf(Current);
        var corpus = Corpus();

        if (Environment.GetEnvironmentVariable("SCHEMAKIT_GOLDEN_WRITE") == "1" && !File.Exists(file))
            File.WriteAllText(file, corpus);

        Assert.IsTrue(File.Exists(file), $"No corpus for epoch {Current}: write it with SCHEMAKIT_GOLDEN_WRITE=1 and check it in.");
        var expected = File.ReadAllText(file).ReplaceLineEndings("\n");
        if (expected == corpus) return;

        var (was, now) = (expected.Split('\n'), corpus.Split('\n'));
        Assert.Fail(
            $"Epoch {Current} resolves the corpus otherwise than its file says. A declaration a snapshot holds would be another object to this version. " +
            "Take the change back, or make it a new epoch: raise ResolutionEpoch.Current and write its file. " +
            "Before 11.0.0, a fix that is meant to move it rewrites the file and says so in the changelog (this class's remarks).\n" +
            $"Gone: {string.Join("\n      ", was.Except(now))}\nNew:  {string.Join("\n      ", now.Except(was))}");
    }

    /// <summary>An epoch's file stays when a later one is written: a snapshot of that epoch still exists somewhere.</summary>
    [TestMethod]
    public void Every_epoch_up_to_the_current_one_has_its_file()
    {
        for (var epoch = 1; epoch <= Current; epoch++)
            Assert.IsTrue(RepositoryLayout.Files().Contains(FileOf(epoch)), $"epoch-{epoch}.txt is not in the repository.");
    }
}
