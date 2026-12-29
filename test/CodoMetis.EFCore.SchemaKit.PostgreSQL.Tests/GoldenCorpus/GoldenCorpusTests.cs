using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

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

    private static readonly EpochCorpus Corpus = new("CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests", Current, lineBreak: " ", Models);

    /// <summary>The corpus: members of a JSON document of every kind, the 32 indexes 5.x built of every shape, exclusion constraints, the row guard's function, delete guards, a value operator inside itself, and concatenations of what is no text.</summary>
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

        // A concatenation whose first two operands are no text (#656).
        yield return (nameof(ChainModels) + "." + nameof(ChainModels.NoTextInFront), Contexts.Of<ChainModels.NoTextInFront>());

        // A concatenation of a string in a column that is no text to the server (#673).
        yield return (nameof(ChainModels) + "." + nameof(ChainModels.StringsThatAreNoText), Contexts.Of<ChainModels.StringsThatAreNoText>());

        // What EF Core shortens or casts before it writes a query (#548): one of each shape.
        yield return (nameof(NormalizedModels) + "." + nameof(NormalizedModels.Unnamed), Contexts.Of<NormalizedModels.Unnamed>());

        // A negative interval of more than a day (#665), and the ones that keep the mapping's text.
        yield return (nameof(IntervalModels) + "." + nameof(IntervalModels.Turns), Contexts.Of<IntervalModels.Turns>());

        // A key that joins what is no string and has a || of its own, beside a literal and beside a text column (#705), and a member read as JSON (#693).
        yield return (nameof(SatchelContext), new SatchelContext(pg =>
        [
            pg.BTree(x => x.Data + "a"), pg.BTree(x => x.Data + x.Code), pg.BTree(x => x.Bits + "1"), pg.BTree(x => x.Words + "a"), pg.BTree(x => x.Asked + "a"), pg.BTree(x => x.Pairs + "a"),
            pg.BTree(x => x.Body + "1"), pg.BTree(x => "1" + (x.Body + x.Code)), pg.BTree(x => x.Body + x.Doc), pg.BTree(x => x.Code + x.Papers.J), pg.BTree(x => Sql.Unchecked(x.Tags + x.Code)), pg.BTree(x => Sql.Unchecked(x.Total + x.Code + x.Nick + x.Tags)), pg.BTree(x => Sql.Unchecked(x.Tags + x.Nick)),
            // With a cast of EF Core's query: a number beside that member (#747), and a string and a class the lambda converts to object (#757).
            pg.BTree(x => x.Total + x.Papers.J), pg.BTree(x => x.Doc + (object)x.Doc), pg.BTree(x => (object)x.Doc + "1"), pg.BTree(x => x.Doc + (object)x.Sheet), pg.BTree(x => x.Code + (object)x.Path), pg.BTree(x => x.Code + (object)x.Doc), pg.BTree(x => x.Doc + '9'),
            // With a group the query coalesces as one (#782).
            pg.BTree(x => x.Doc + (x.Sheet + x.Nick)), pg.BTree(x => x.Code + (x.Data + x.Nick) + x.Total),
        ]));
    }

    [TestMethod]
    public void The_current_epoch_resolves_the_corpus_as_its_file_says() => Corpus.The_current_epoch_resolves_the_corpus_as_its_file_says();

    /// <summary>An epoch's file stays when a later one is written: a snapshot of that epoch still exists somewhere.</summary>
    [TestMethod]
    public void Every_epoch_up_to_the_current_one_has_its_file() => Corpus.Every_epoch_up_to_the_current_one_has_its_file();
}
