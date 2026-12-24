using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.GoldenCorpus;

/// <summary>
/// The golden corpus of the resolution epoch for SQL Server (#633; <c>design/schemakit-core-plan.md</c>,
/// section 3.5), as the PostgreSQL package's tests have one for PostgreSQL (#33). For each model of
/// the corpus, the statement every declaration is created by, resolved from the configured model
/// and from its compiled snapshot. The text is checked in, one file per epoch: a change to a
/// default name, to what an option that is not said becomes, or to how a condition is written or
/// ended moves a line, and fails here until it is either taken back or made a new epoch with a
/// file of its own.
/// </summary>
/// <remarks>
/// Until 11.0.0 a preview may change what epoch 1 resolves to, with a changelog line that says the
/// object is dropped and created by the next migration: such a PR rewrites <c>epoch-1.txt</c>
/// (delete it and run with the variable below). From 11.0.0 on it is a new epoch, which is the
/// kernel's and so one for both packages. To write a new epoch's file: raise <c>Current</c>, run
/// this class with <c>SCHEMAKIT_GOLDEN_WRITE=1</c>, and check in the file it writes beside the
/// others, which stay.
/// </remarks>
[TestClass]
[DoNotParallelize]
public sealed class GoldenCorpusTests
{
    /// <summary>The epoch a declaration written by this version carries, which is the one it resolves under.</summary>
    private static int Current => SqlServerSchema.For<Invoice>().Nonclustered(x => x.CustomerId).Declaration.Epoch;

    // A line break is a sign of its own in the file and no blank: behind a condition that ends with
    // a comment it is what keeps WITH (…) out of the comment.
    private static readonly EpochCorpus Corpus = new("CodoMetis.EFCore.SchemaKit.SqlServer.Tests", Current, lineBreak: "⏎", Models);

    /// <summary>The corpus: the 29 indexes 5.x built, both kinds with each option, default and stated names, a table in a schema, a hierarchy and a split entity, and conditions by lambda and by hand.</summary>
    private static IEnumerable<(string Name, DbContext Context)> Models()
    {
        yield return Of<CorpusModels.IndexesOf5x>(nameof(CorpusModels));

        // Each option by itself, and all of them at once beside a clustered index.
        yield return Of<CorpusModels.NonclusteredOptions>(nameof(CorpusModels));
        yield return Of<CorpusModels.ClusteredOptions>(nameof(CorpusModels));
        yield return Of<IndexModels.Both>(nameof(IndexModels));

        // A compression that is not said, and one said to be none, which are one index.
        yield return Of<IndexModels.ClusteredWithNoCompressionSaid>(nameof(IndexModels));
        yield return Of<IndexModels.ClusteredWithNoneSaid>(nameof(IndexModels));
        yield return Of<IndexModels.ClusteredWithPages>(nameof(IndexModels));

        // Default names, and a name with a bracket and a quote.
        yield return Of<IndexModels.Unnamed>(nameof(IndexModels));
        yield return Of<IndexModels.ByCityAndZip>(nameof(IndexModels));
        yield return Of<IndexModels.UnnamedKeyColumnRenamed>(nameof(IndexModels));
        yield return Of<IndexModels.OddlyNamed>(nameof(IndexModels));

        // Where a declaration lands: a schema, each table of a hierarchy, the table of a split
        // entity that has the column, and a path that names a derived type (#85).
        yield return Of<IndexModels.TableMoved>(nameof(IndexModels));
        yield return Of<IndexModels.Tpc>(nameof(IndexModels));
        yield return Of<IndexModels.TpcClusteredOnHeaps>(nameof(IndexModels));
        yield return Of<CorpusModels.SplitNotes>(nameof(CorpusModels));
        yield return Of<DerivedTypeModels.Declared>(nameof(DerivedTypeModels));

        // Conditions, and the end of one written by hand: a terminator (#511), a comment (#521).
        yield return Of<FilterModels.Relabelled>(nameof(FilterModels));
        yield return Of<CorpusModels.Conditions>(nameof(CorpusModels));
        yield return Of<TerminatedModels.WithIt>(nameof(TerminatedModels));
        yield return Of<CommentedModels.WithThem>(nameof(CommentedModels));
    }

    private static (string, DbContext) Of<TModel>(string models)
        where TModel : ITestModel
        => ($"{models}.{typeof(TModel).Name}", Contexts.Of<TModel>());

    [TestMethod]
    public void The_current_epoch_resolves_the_corpus_as_its_file_says() => Corpus.The_current_epoch_resolves_the_corpus_as_its_file_says();

    /// <summary>An epoch's file stays when a later one is written: a snapshot of that epoch still exists somewhere.</summary>
    [TestMethod]
    public void Every_epoch_up_to_the_current_one_has_its_file() => Corpus.Every_epoch_up_to_the_current_one_has_its_file();
}
