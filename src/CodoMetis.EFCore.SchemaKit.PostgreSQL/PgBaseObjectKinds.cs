using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

/// <summary>
/// The kinds of object PostgreSQL's dialect knows beside <see cref="BaseObjectKinds" />, for what a
/// declared object of this package or of another one needs.
/// </summary>
[Experimental("SK9001")]
public static class PgBaseObjectKinds
{
    /// <summary>
    /// An extension of the database, such as <c>btree_gist</c>. It is in the
    /// <see cref="SchemaScope.Database" />: a database has an extension once, in whatever schema.
    /// </summary>
    /// <remarks>
    /// A migration that creates an object that needs one creates the extension first, with
    /// <c>CREATE EXTENSION IF NOT EXISTS</c>, unless the model declares it with
    /// <c>HasPostgresExtension</c> or calls <c>SuppressExtensionCreation()</c>.
    /// </remarks>
    public static BaseObjectKind Extension { get; } = new("extension");
}
