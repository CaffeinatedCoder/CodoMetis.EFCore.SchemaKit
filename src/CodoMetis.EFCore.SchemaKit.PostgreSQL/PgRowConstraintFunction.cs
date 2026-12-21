using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

/// <summary>
/// A declaration of the model for PostgreSQL: what <c>DeclarePostgres</c> takes on the model's
/// builder. An object of a schema or of the database, on no table.
/// </summary>
/// <remarks>
/// A declaration of an entity type, such as an index, is no such declaration and does not compile
/// there, and this one does not compile on an entity type. A package that adds PostgreSQL objects
/// of the model of its own implements it on its own declarations.
/// </remarks>
public interface IPgModelDeclaration : IPostgresObject, IModelSchemaObject;

/// <summary>
/// The function every row guard's trigger calls, <c>codometis_row_constraint()</c>, in one schema.
/// A value: compare it, keep it in a field, change its schema with <c>with</c>.
/// </summary>
/// <remarks>
/// <para>
/// The function raises <c>check_violation</c> (23514) with the trigger's name as the constraint's,
/// and the trigger's table and schema, and the message the trigger passes as its first argument,
/// or one made from the operation, the table and the trigger's name. Its name, its signature
/// (no arguments, <c>RETURNS trigger</c>, <c>LANGUAGE plpgsql</c>) and its body are this
/// package's and never change: the declaration says which schema it is in and nothing else. A
/// function with another body would be another function, under another name.
/// </para>
/// <para>
/// It is created with a plain <c>CREATE FUNCTION</c>, never <c>CREATE OR REPLACE</c>: a function
/// of the same name without arguments that is in the schema already is not replaced, and the
/// migration fails (42723). Two contexts on one database each declare it in a schema of their
/// own.
/// </para>
/// <para>
/// Stored as one annotation of the model, <c>CodoMetis:Pg.RowConstraintFunction:{hash}</c>, with
/// the kind <c>function</c>, the name and an empty signature. The owner, the kind and the name are
/// in consumers' snapshots: a file format.
/// </para>
/// </remarks>
public sealed record PgRowConstraintFunction : IPgModelDeclaration, ISchemaDeclaration<PgRowConstraintFunction>
{
    /// <summary>The owner of the function's declaration: the middle part of its annotation key.</summary>
    public static string OwnerId => "Pg.RowConstraintFunction";

    /// <summary>The function's name, which no declaration changes.</summary>
    public const string FunctionName = "codometis_row_constraint";

    private const string FunctionKind = "function";

    /// <inheritdoc />
    public string Owner => OwnerId;

    /// <inheritdoc />
    public string Kind => FunctionKind;

    /// <summary>The function's name, <see cref="FunctionName" />, always.</summary>
    public string Name => FunctionName;

    string? ISchemaObject.Name => FunctionName;

    /// <summary>
    /// The schema the function is in, as written, or null for the model's default schema, and
    /// failing that <c>public</c>. A model whose default schema changes moves it there.
    /// </summary>
    public string? Schema
    {
        get;
        init
        {
            if (value is { Length: 0 }) throw new ArgumentException(PgStrings.EmptySchema(FunctionName), nameof(Schema));
            field = value;
        }
    }

    /// <summary>The types of its arguments: none.</summary>
    public ValueList<string> Signature => [];

    ValueList<string>? IModelSchemaObject.Signature => Signature;

    /// <inheritdoc />
    public int Epoch { get; init; } = 1;

    /// <summary>Nothing: the kernel writes the schema, the name and the signature, and the function has nothing else a declaration says.</summary>
    /// <param name="writer">The writer.</param>
    public void Write(SchemaJsonWriter writer) => ArgumentNullException.ThrowIfNull(writer);

    /// <inheritdoc />
    public static PgRowConstraintFunction Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(reader);

        // The name, the signature and the body are the package's. A stored value that says
        // another name or another signature is another function, which this version cannot
        // write: read as this one, it would be created where the model meant the other.
        if (header.Kind != FunctionKind) throw new InvalidOperationException(PgStrings.UnknownKind(OwnerId, header.Kind));
        if (header.Name != FunctionName) throw new InvalidOperationException(PgStrings.RowConstraintFunctionNamed(header.Name));
        if (header.Signature is not { Count: 0 }) throw new InvalidOperationException(PgStrings.RowConstraintFunctionSignature(header.Signature));

        return new PgRowConstraintFunction { Schema = header.Schema, Epoch = header.Epoch };
    }
}

/// <summary>
/// The factory for PostgreSQL declarations of the model: what <c>DeclarePostgres</c> on the
/// model's builder hands in. It holds nothing.
/// </summary>
/// <remarks>Other packages add methods for their own objects of the model as extension members.</remarks>
public readonly struct PgModelSchema
{
    /// <summary>
    /// The function every row guard's trigger calls, <c>codometis_row_constraint()</c>, in
    /// <paramref name="schema" />.
    /// </summary>
    /// <param name="schema">The schema it is in; null for the model's default schema, and failing that <c>public</c>.</param>
    public PgRowConstraintFunction RowConstraintFunction(string? schema = null) => new() { Schema = schema };
}
