using System.Diagnostics.CodeAnalysis;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// What a contributor's <c>Resolve</c> is handed: the dialect, a statement builder for composing
/// the descriptor's fragments, and the schema an object that names none is in. The kernel
/// implements it, the same way for both sides of a diff.
/// </summary>
/// <remarks>
/// This is the whole of what a declaration of the model is resolved with
/// (<see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" />): it is on no table, so it
/// has no column to ask for. A declaration of an entity type is handed a
/// <see cref="TableResolver" />, which has the table besides (#444).
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public abstract class SchemaResolver
{
    // Only the kernel resolves: a resolver of someone else's could answer the two sides of a diff
    // differently, which is the one thing a resolver must never do.
    private protected SchemaResolver()
    {
    }

    /// <summary>The dialect the descriptor's names and fragments are made with.</summary>
    public abstract ISchemaDialect Dialect { get; }

    /// <summary>
    /// The schema an object that names none is in: the model's default schema
    /// (<c>HasDefaultSchema</c>), and failing that the dialect's
    /// (<see cref="ISchemaDialect.DefaultSchema" />). Null where neither says one, as for a
    /// provider without a SchemaKit package.
    /// </summary>
    /// <remarks>
    /// Each side of a diff answers it from its own model, by the same rule: a model whose default
    /// schema changed has its objects without a schema in another schema, as EF Core moves its
    /// tables. A descriptor that carries it makes a declaration without a schema and one that
    /// names this schema one object to the kernel, where the store keeps two keys for them.
    /// </remarks>
    public abstract Identifier? DefaultSchema { get; }

    /// <summary>For composing the descriptor's fragments. Statements written to it go nowhere.</summary>
    public SchemaSql Sql => field ??= new SchemaSql(Dialect);
}

/// <summary>
/// What the <c>Resolve</c> of a contributor of a table's objects is handed: the
/// <see cref="SchemaResolver" />'s answers, and the table the declaration is on, with its columns.
/// </summary>
/// <remarks>
/// Every fragment it returns records what it reads (<see cref="SqlFragment.Dependencies" />), which
/// is what a descriptor lists as its dependencies.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public abstract class TableResolver : SchemaResolver
{
    // As for the resolver it derives from: the kernel's alone.
    private protected TableResolver()
    {
    }

    /// <summary>The table the declaring entity type is mapped to.</summary>
    public abstract TableRef Table { get; }

    /// <summary>The table a default name is built from: <see cref="Table" />, unless the resolver answers under a rename.</summary>
    private protected virtual TableRef NamedAfter => Table;

    /// <summary>The name a declaration states, as this table's object takes it.</summary>
    private protected virtual string Declared(string name) => name;

    /// <summary>
    /// The column a property path has in <see cref="Table" />, delimited: <c>Name</c>,
    /// <c>Address.City</c> through a complex property, or <c>Email.Value</c> where <c>Email</c> has
    /// a converter that stores the type of <c>Value</c>.
    /// </summary>
    /// <param name="path">The property names from the entity type down, separated by dots.</param>
    /// <exception cref="InvalidOperationException">The path names no property, or one with no column in the table.</exception>
    public abstract SqlFragment Column(string path);

    /// <summary>
    /// The SQL of a template in <see cref="Table" />: its text as written, and each column it
    /// reads by a path as that path's column, delimited.
    /// </summary>
    /// <remarks>
    /// The fragment reads the columns of its paths. Where a segment is SQL written by hand it reads
    /// every column of the table besides: a column such SQL names directly cannot be seen, so
    /// nothing less would be safe to assume.
    /// </remarks>
    /// <param name="template">The SQL, as the declaration holds it.</param>
    /// <exception cref="InvalidOperationException">A path names no property, or one with no column in the table.</exception>
    public abstract SqlFragment Template(SqlTemplate template);

    /// <summary>
    /// The store type of a property path's column, as the model states it: <c>integer</c>,
    /// <c>character varying(50)</c>, <c>daterange</c>. For what the database decides by the type
    /// of a column and not by its name, such as which operator classes it has.
    /// </summary>
    /// <remarks>
    /// It is the model's fact, not the CLR type's: a converter, <c>HasColumnType</c> or a provider's
    /// plugin decides it, and a snapshot records it.
    /// </remarks>
    /// <param name="path">The property names from the entity type down, separated by dots.</param>
    /// <exception cref="InvalidOperationException">The path names no property, or one with no column in the table.</exception>
    public abstract string StoreType(string path);

    /// <summary>
    /// The collation a property path's column states, as the model states it, or null where the
    /// column states none: <c>C</c> for a property configured with <c>UseCollation("C")</c>. For
    /// what the database decides by a column's collation, such as whether a key that names one
    /// names the column's own.
    /// </summary>
    /// <remarks>
    /// The column's own statement alone, asked of the declared property in <see cref="Table" />.
    /// Null is not a name: a column that states none has the collation of its type, which the
    /// database decides, and a collation the model states for the whole database is not one the
    /// column states. A member of a JSON document and the document itself have no column of their
    /// own, and state none. A snapshot records the property's collation, so both sides answer
    /// alike, also under the renames of a diff.
    /// </remarks>
    /// <param name="path">The property names from the entity type down, separated by dots.</param>
    /// <exception cref="InvalidOperationException">
    /// The path names no property, or one with no column in the table, or a member of a JSON
    /// document that the model gives a collation, which the database does not hold.
    /// </exception>
    public abstract string? Collation(string path);

    /// <summary>
    /// The declared name, or the default <c>{prefix}_{table}_{parts}</c>. Either is measured by the
    /// dialect: a name the database would shorten is returned with a finding against it
    /// (<see cref="Identifier.Finding" />), which refuses the context's own model and no snapshot.
    /// </summary>
    /// <remarks>
    /// A column contributes its name and a template its letters and digits, with a column's name in
    /// place of each placeholder. The default name therefore does not change when the SQL of a part
    /// is rendered differently.
    /// </remarks>
    /// <param name="declared">The explicit name, or null.</param>
    /// <param name="prefix">What names of this kind begin with, such as <c>IX</c> or <c>EX</c>.</param>
    /// <param name="parts">The fragments the object is made of, in their order.</param>
    public Identifier Name(string? declared, string prefix, IEnumerable<SqlFragment> parts)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        ArgumentNullException.ThrowIfNull(parts);
        if (declared is not null) return Dialect.Identifier(Declared(declared));

        var tokens = parts.Select(part => part.NameToken ?? NameTokens.Of(part.Text));
        return Dialect.Identifier(string.Join("_", [prefix, NamedAfter.Name.Name, .. tokens]));
    }
}
