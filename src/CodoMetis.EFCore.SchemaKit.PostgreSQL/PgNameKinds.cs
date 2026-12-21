using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

/// <summary>
/// The kinds of name PostgreSQL keeps apart, as this package claims them: for its own indexes,
/// exclusion constraints and the row guard's function, and for EF Core's tables, indexes, keys,
/// constraints and sequences. A
/// package that adds PostgreSQL objects of its own claims under these, so that its names collide
/// with the ones that are in the same namespace on the server.
/// </summary>
/// <remarks>
/// Each is held against PostgreSQL 16 and 18 by <c>NameClaimLiveTests</c>: an object under a name
/// another holds is refused with 42P07 or 42710 where the two share a kind and a scope, and taken
/// otherwise.
/// </remarks>
[Experimental("SK9001")]
public static class PgNameKinds
{
    /// <summary>
    /// A relation, named within its schema: a table, an index, a sequence, a view, and the index
    /// behind a primary key, a unique constraint or an exclusion constraint. Claimed with a
    /// <see cref="SchemaScope.Schema" />.
    /// </summary>
    public static NameClaimKind Relation { get; } = new("relations");

    /// <summary>
    /// A constraint, named within its table: a key, a foreign key, a check constraint, an
    /// exclusion constraint. Claimed with a <see cref="SchemaScope.Table" />.
    /// </summary>
    public static NameClaimKind Constraint { get; } = new("constraints");

    /// <summary>
    /// A routine, named within its schema: a function, a procedure, an aggregate. Claimed with a
    /// <see cref="SchemaScope.Schema" />.
    /// </summary>
    /// <remarks>
    /// PostgreSQL tells two routines of one name apart by the types of their arguments, and a
    /// claim carries a name and no argument types: two routines of one name in one schema are one
    /// claim here, which the server takes where their arguments differ. A routine and a relation
    /// of one name are two namespaces to the server (<c>NameClaimLiveTests</c>).
    /// </remarks>
    public static NameClaimKind Routine { get; } = new("routines");
}
