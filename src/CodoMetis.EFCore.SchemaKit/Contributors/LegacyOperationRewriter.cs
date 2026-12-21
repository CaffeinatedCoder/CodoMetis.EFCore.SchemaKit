using System.Diagnostics.CodeAnalysis;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// Replays an operation of a migration an earlier package scaffolded: one that carries an
/// annotation only that package's SQL generator rendered, such as the index with an expression
/// <c>EFCore.ComplexIndexes</c> 5.x scaffolded as a <see cref="CreateIndexOperation" />. What it
/// returns is generated in the operation's place, by the provider's generator.
/// </summary>
/// <remarks>
/// <para>
/// Such a migration is in a consumer's repository and is applied to a fresh database for as long
/// as the project lives. The provider's generator does not read the annotation and writes the
/// operation as if it were not there: another object, or a statement that fails. A rewriter
/// writes what the earlier package's generator wrote.
/// </para>
/// <para>
/// A rewriter translates and decides nothing. An annotation in a shape the earlier package never
/// wrote, and an option its generator rendered that the rewriter does not, are thrown: an
/// operation passed on, or answered with nothing, is an object the database does not get.
/// </para>
/// <para>
/// It names every annotation it replays (<see cref="Annotations" />), and is asked for an
/// operation that carries one of them, in the place the operation has in its migration, and for
/// no other. It is not asked for an operation inside another, a foreign key inside a
/// <see cref="CreateTableOperation" />, which has no place for its answer: such an operation that
/// carries one of its annotations is refused. It is handed the whole operation and answers for the whole of it. So an operation has
/// one rewriter, whatever its annotations are called and in whatever order the packages were
/// registered: one that also carries an annotation another rewriter names is refused with both
/// rewriters named, and so is one that carries an annotation of an earlier package this rewriter
/// does not name, before the rewriter is asked. An operation with two annotations that one
/// generator read together, as the two periods of a temporal foreign key, has one rewriter that
/// names both.
/// </para>
/// <para>
/// It is created without the model and without the dialect: the SQL is generated for a
/// migration, not for the model of the day.
/// </para>
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public abstract class LegacyOperationRewriter
{
    /// <summary>
    /// The names of the annotations on a migration operation that this rewriter replays: every
    /// annotation the earlier package's generator read to write the operation as it did, and at
    /// least one. A rewriter for one annotation names that one, <c>=> ["Earlier:Annotation"]</c>.
    /// </summary>
    /// <remarks>
    /// Asked once for a rewriter, and what it answers then holds. No two rewriters name the same
    /// annotation, and an annotation left out here is no detail: on an operation this rewriter
    /// replaces it would go with the operation, unread.
    /// </remarks>
    public abstract IReadOnlyList<string> Annotations { get; }

    /// <summary>
    /// The operations to generate in place of <paramref name="operation" />, in their order. None
    /// of them carries one of <see cref="Annotations" />, nor an annotation another registered
    /// rewriter names, and neither does an operation one of them holds, such as a foreign key
    /// inside a <see cref="CreateTableOperation" />: the answer is generated as it is, by the
    /// provider's generator, and is not handed to the rewriters again. <paramref name="operation" /> is left as it came: it is
    /// generated from again.
    /// </summary>
    /// <remarks>
    /// The operation's annotations are held to that, every one: a rewriter that took one off,
    /// gave one another value or added one is refused, and the annotations are put back as they
    /// came, also when it threw. What else the operation holds, its name or its columns, nothing
    /// puts back.
    /// </remarks>
    /// <param name="operation">
    /// The operation, which carries at least one of <see cref="Annotations" />. Which of them an
    /// operation has to carry to be the object the earlier package wrote is the rewriter's to
    /// say: one that carries too few is thrown.
    /// </param>
    /// <exception cref="InvalidOperationException">The operation holds something the rewriter has no statement for.</exception>
    protected abstract IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation);

    /// <summary><see cref="Annotations" />, asked once and held to what the class says of it.</summary>
    internal IReadOnlyList<string> Named => field ??= Checked(Annotations);

    private string[] Checked(IReadOnlyList<string>? annotations)
    {
        // A rewriter that names nothing is asked for nothing: a registration that replays no
        // operation, and says so nowhere.
        if (annotations is null || annotations.Count == 0 || annotations.Any(string.IsNullOrEmpty))
            throw new InvalidOperationException(SchemaKitStrings.LegacyRewriterNamesNothing(GetType()));

        return [.. annotations.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The annotations of this rewriter's that the operation carries, in the order the rewriter names them.</summary>
    internal IReadOnlyList<string> CarriedBy(MigrationOperation operation)
        => [.. Named.Where(name => ((IAnnotatable)operation).FindAnnotation(name) is not null)];

    /// <summary>The answer, held to what the class says of it.</summary>
    internal IReadOnlyList<MigrationOperation> Replay(MigrationOperation operation)
    {
        // As names and values: an annotation is the operation's own object, which a rewriter
        // replaces when it sets a value.
        (string Name, object? Value)[] came = [.. operation.GetAnnotations().Select(a => (a.Name, a.Value))];
        var carried = CarriedBy(operation);
        string? changed = null;
        IReadOnlyList<MigrationOperation> replaced;
        try
        {
            replaced = Rewrite(operation);
        }
        finally
        {
            // Put back as it came, also when Rewrite throws: refused once, the operation would be
            // read as the rewriter left it the next time it is generated, without a word (#288).
            changed = PutBack(operation, came);
        }

        if (replaced is null || replaced.Count == 0 || replaced.Any(r => r is null))
            throw new InvalidOperationException(SchemaKitStrings.LegacyRewriterReturnedNothing(GetType(), carried));

        // The operation is the migration's own, compiled once and generated from each time the
        // migration is applied or scripted. With an annotation of the rewriter's taken off it,
        // the next time it is the provider's to write, as if nothing had been stamped on it; with
        // any other changed, it is read as another operation than the migration holds.
        if (changed is not null)
            throw new InvalidOperationException(changed);

        // Any of them, also one the operation did not carry: it is an annotation this rewriter
        // says only the earlier package's generator read. On an operation of the answer and on one
        // it holds, a foreign key inside a created table, which the provider writes alike (#454).
        foreach (var name in Named)
        foreach (var held in replaced.SelectMany(HeldOperations.Of))
        {
            if (((IAnnotatable)held.Operation).FindAnnotation(name) is not null)
                throw new InvalidOperationException(SchemaKitStrings.LegacyRewriterPassedOn(GetType(), name, held.Container is null ? null : held.Describe()));
        }

        return replaced;
    }

    /// <summary>
    /// Makes the operation's annotations what they were, every one and not the rewriter's alone,
    /// and says the first thing that was changed: one taken off, one whose value is another, one
    /// that was added.
    /// </summary>
    /// <remarks>
    /// A value is compared with <see cref="object.Equals(object?, object?)" />: an array or a list
    /// a rewriter changed in place is the object it was, and is not seen. Nor is anything else of
    /// the operation, its name or its columns: no rule says of an operation's type what it is made
    /// of.
    /// </remarks>
    private string? PutBack(MigrationOperation operation, (string Name, object? Value)[] came)
    {
        string? changed = null;
        foreach (var (name, value) in came)
        {
            var now = operation.FindAnnotation(name);
            if (now is not null && Equals(now.Value, value)) continue;

            changed ??= now is not null ? SchemaKitStrings.LegacyRewriterRevalued(GetType(), name)
                : Named.Contains(name)  ? SchemaKitStrings.LegacyRewriterChangedTheOperation(GetType(), name)
                                          : SchemaKitStrings.LegacyRewriterTookOffAnother(GetType(), name);
            operation.SetAnnotation(name, value);
        }

        foreach (var added in operation.GetAnnotations().Select(a => a.Name).Where(name => !came.Any(c => c.Name == name)).ToList())
        {
            changed ??= SchemaKitStrings.LegacyRewriterAdded(GetType(), added);
            operation.RemoveAnnotation(added);
        }

        return changed;
    }
}
