using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// An operation, and the operation that holds it where it is not in a list of operations itself:
/// a foreign key inside the <see cref="CreateTableOperation" /> of its table, or the old state an
/// alter carries.
/// </summary>
internal sealed record HeldOperation(MigrationOperation Operation, HeldOperation? Container)
{
    /// <summary>The operation as a message names it, and where it stands when another holds it.</summary>
    public string Describe()
        => Container is null ? LegacyFormats.Describe(Operation) : $"{LegacyFormats.Describe(Operation)} inside {Container.Describe()}";
}

/// <summary>
/// The one walk from an operation to the operations it holds, for every check that reads an
/// operation's annotations (#454). A check that read the list it is handed alone passed over a
/// foreign key inside a <see cref="CreateTableOperation" />, and the provider wrote it inside
/// <c>CREATE TABLE</c> as if its annotation were not there.
/// </summary>
/// <remarks>
/// <para>
/// Every property of an operation type that holds an operation, or a list of them, is walked: a
/// created table's primary key, columns, unique constraints, foreign keys and check constraints,
/// and the old state of an alter of a column, a table, a sequence or the database. Measured on
/// EF Core Relational 11.0.0, Npgsql's, SQL Server's and SQLite's: no other operation type of
/// theirs holds one. <c>HeldOperationsTests</c> reads the types out of those assemblies and fails
/// on a property this walk does not ask, so one added later is not passed over without a word.
/// </para>
/// <para>
/// The old state is walked too, though the provider writes nothing from it: the guard holds an
/// annotation of 5.x's list whatever operation carries it (<see cref="LegacyFormats.RequireRewritten" />).
/// </para>
/// </remarks>
internal static class HeldOperations
{
    /// <summary>The operation, then each operation it holds, and what those hold, depth first.</summary>
    public static IEnumerable<HeldOperation> Of(MigrationOperation operation) => Walk(new HeldOperation(operation, null));

    /// <summary>What <see cref="Of" /> answers, without the operation itself.</summary>
    public static IEnumerable<HeldOperation> Within(MigrationOperation operation) => Of(operation).Skip(1);

    private static IEnumerable<HeldOperation> Walk(HeldOperation held)
    {
        yield return held;
        foreach (var inner in HeldBy(held.Operation))
        foreach (var each in Walk(new HeldOperation(inner, held)))
            yield return each;
    }

    /// <summary>The operations the operation holds itself, in the order its type declares them.</summary>
    internal static IEnumerable<MigrationOperation> HeldBy(MigrationOperation operation) => operation switch
    {
        CreateTableOperation table =>
        [
            .. One(table.PrimaryKey), .. table.Columns, .. table.UniqueConstraints, .. table.ForeignKeys, .. table.CheckConstraints,
        ],
        AlterColumnOperation alter   => One(alter.OldColumn),
        AlterTableOperation alter    => One(alter.OldTable),
        AlterSequenceOperation alter => One(alter.OldSequence),
        AlterDatabaseOperation alter => One(alter.OldDatabase),
        _                            => [],
    };

    private static MigrationOperation[] One(MigrationOperation? operation) => operation is null ? [] : [operation];
}
