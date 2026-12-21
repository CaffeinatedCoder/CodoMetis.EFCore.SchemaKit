using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// The packages' <see cref="LegacyOperationRewriter" />s, as the one rewriter the generator runs:
/// each operation that carries an annotation a rewriter names is replaced by that rewriter's
/// answer, in its place, and every other operation is handed on as it came.
/// </summary>
/// <remarks>
/// <para>
/// One annotation has one rewriter, as one annotation of a snapshot has one reader. Two would
/// each have a statement for the operation, and which of them wrote the database would be the
/// order of two registrations. The pair is refused at the first migration that is generated, not
/// where it is registered: a rewriter says its annotations only once it is made.
/// </para>
/// <para>
/// One operation has one rewriter too (#311). A rewriter is handed the whole operation, so of
/// two that each name one of its annotations one would write the statement and the other would
/// be passed over without a word, and which of them would be how two names sort. Such an
/// operation is refused where it is met, with both rewriters named.
/// </para>
/// <para>
/// A rewriter's answer is generated as it is, and is not handed to the rewriters again: an
/// operation of the answer that carries an annotation another rewriter names is refused, with
/// both rewriters named (#453). Replayed a second time, the answer would be an order of rewriters
/// nobody declared; passed on, the provider would write it as if the annotation were not there.
/// </para>
/// <para>
/// A statement a rewriter writes outside a transaction is stamped as SchemaKit's own are
/// (<see cref="StatementStamp" />), so that it is refused where the way the migration is applied
/// does not carry one. The stamp is on the operation in memory only: the migration's file holds
/// the earlier package's operation, and is not written again.
/// </para>
/// <para>
/// An operation is replaced as a whole, so an annotation of 5.x's list on it that its rewriter
/// does not name is refused before it is replaced
/// (<see cref="LegacyFormats.RequireReplayable" />, #288).
/// </para>
/// </remarks>
internal sealed class LegacyOperationRewriters(IEnumerable<LegacyOperationRewriter> rewriters) : IMigrationOperationRewriter
{
    private Dictionary<string, LegacyOperationRewriter> ByAnnotation => field ??= Index(rewriters);

    public IReadOnlyList<MigrationOperation> Rewrite(IReadOnlyList<MigrationOperation> operations, IModel? model)
    {
        if (ByAnnotation.Count == 0) return operations;

        List<MigrationOperation>? rewritten = null;
        for (var i = 0; i < operations.Count; i++)
        {
            var operation = operations[i];
            if (For(operation) is not { } rewriter)
            {
                rewritten?.Add(operation);
                continue;
            }

            // Before the operation is replaced: what goes with it is not met by the guard after the
            // rewriters (#288).
            LegacyFormats.RequireReplayable(operation, rewriter);

            rewritten ??= [.. operations.Take(i)];
            foreach (var replaced in rewriter.Replay(operation))
            {
                RequireNoneOfAnother(operation, rewriter, replaced);
                if (replaced is SqlOperation { SuppressTransaction: true } statement && statement.FindAnnotation(StatementStamp.Annotation) is null)
                    StatementStamp.Stamp(statement, SchemaKitStrings.ReplayedOperation(LegacyFormats.Describe(operation), rewriter.CarriedBy(operation)));
                rewritten.Add(replaced);
            }
        }

        return rewritten ?? operations;
    }

    // The answer is generated as it is, never handed to the rewriters again: replayed a second
    // time, it would be an order of rewriters nobody declared. So an annotation another rewriter
    // names is refused on it, and not passed on, where the provider writes the operation as if the
    // annotation were not there (#453). The rewriter's own annotations are its base class's to refuse,
    // which it has done by now.
    private void RequireNoneOfAnother(MigrationOperation operation, LegacyOperationRewriter answering, MigrationOperation replaced)
    {
        foreach (var annotation in replaced.GetAnnotations())
        {
            if (ByAnnotation.TryGetValue(annotation.Name, out var other) && !ReferenceEquals(other, answering))
                throw new InvalidOperationException(SchemaKitStrings.LegacyRewriterAnsweredForAnother(
                    answering.GetType(), LegacyFormats.Describe(operation), LegacyFormats.Describe(replaced), annotation.Name, other.GetType()));
        }
    }

    // Every annotation is asked, and a second rewriter among them is refused: taking the first
    // the operation holds would let the names' order say which package writes the database, and
    // pass the other over (#311). The two are named in the order the operation holds their
    // annotations, which is by name, so the message does not depend on the registrations either.
    private LegacyOperationRewriter? For(MigrationOperation operation)
    {
        LegacyOperationRewriter? answers = null;
        string? asked = null;
        foreach (var annotation in operation.GetAnnotations())
        {
            if (!ByAnnotation.TryGetValue(annotation.Name, out var rewriter) || ReferenceEquals(rewriter, answers)) continue;

            if (answers is not null)
                throw new InvalidOperationException(SchemaKitStrings.TwoRewritersForOneOperation(
                    LegacyFormats.Describe(operation), asked!, answers.GetType(), annotation.Name, rewriter.GetType()));

            (answers, asked) = (rewriter, annotation.Name);
        }

        return answers;
    }

    private static Dictionary<string, LegacyOperationRewriter> Index(IEnumerable<LegacyOperationRewriter> rewriters)
    {
        Dictionary<string, LegacyOperationRewriter> byAnnotation = new(StringComparer.Ordinal);
        foreach (var rewriter in rewriters)
        {
            foreach (var annotation in rewriter.Named)
            {
                // One class registered twice is one rewriter; TryAddEnumerable sees to that.
                if (byAnnotation.TryGetValue(annotation, out var first))
                    throw new InvalidOperationException(SchemaKitStrings.TwoRewritersForOneAnnotation(annotation, first.GetType(), rewriter.GetType()));

                byAnnotation.Add(annotation, rewriter);
            }
        }

        return byAnnotation;
    }
}
