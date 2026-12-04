using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit.SqlServer;

/// <summary>
/// The kinds of name SQL Server keeps apart, as this package claims them for EF Core's tables,
/// indexes, keys, constraints and sequences. A package that adds SQL Server objects of its own
/// claims under these, so that its names collide with the ones that are in the same namespace on
/// the server.
/// </summary>
/// <remarks>
/// Each is held against SQL Server 2022 by <c>SqlServerDialectLiveTests</c>: an object under a
/// name another holds is refused with Msg 2714 where the two are objects of one schema and with
/// Msg 1913 where they are indexes of one table, and taken otherwise.
/// </remarks>
[Experimental("SK9001")]
public static class SqlServerNameKinds
{
    /// <summary>
    /// An object of a schema: a table, a sequence and every constraint, whatever table it is on.
    /// Claimed with a <see cref="SchemaScope.Schema" />.
    /// </summary>
    public static NameClaimKind SchemaObject { get; } = new("objects");

    /// <summary>
    /// An index, named within its table, and the index a primary key or a unique constraint is
    /// built on. Claimed with a <see cref="SchemaScope.Table" />.
    /// </summary>
    public static NameClaimKind Index { get; } = new("indexes");
}
