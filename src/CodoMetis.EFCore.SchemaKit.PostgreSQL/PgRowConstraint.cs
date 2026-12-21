using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

/// <summary>
/// A guard on the rows of a table: a trigger that refuses an operation on a row while a condition
/// over the row holds. A value: compare it, keep it in a field, change it with <c>with</c>.
/// </summary>
/// <remarks>
/// <para>
/// There is one kind, <see cref="DeleteGuard" />. The record is not a closed union, unlike
/// <see cref="PgIndex" /> and <see cref="PgExclusion" />: a later version adds kinds, and a switch
/// over them needs a case for the ones it does not know.
/// </para>
/// <para>
/// Every guard calls the function <see cref="PgRowConstraintFunction" /> declares, which raises
/// <c>check_violation</c> (23514) with the guard's name as the constraint's. The model declares
/// the function, once: a guard whose function the model does not declare is refused where a
/// migration is scaffolded (<see cref="RowConstraintFunctionNotDeclared" />).
/// </para>
/// <para>
/// Stored as one annotation, <c>CodoMetis:Pg.RowConstraint:{hash}</c>. The owner, the kinds and
/// the names of what is stored are in consumers' snapshots: a file format.
/// </para>
/// </remarks>
public abstract record PgRowConstraint : IPostgresObject, ISchemaDeclaration<PgRowConstraint>
{
    private protected PgRowConstraint(string name) => Name = name;

    /// <summary>The owner of every guard's declaration: the middle part of its annotation key.</summary>
    public static string OwnerId => "Pg.RowConstraint";

    /// <inheritdoc />
    public string Owner => OwnerId;

    /// <inheritdoc />
    public abstract string Kind { get; }

    /// <summary>
    /// The guard's name, which the error carries as the constraint's (<c>ConstraintName</c>). Always
    /// stated: an application reads it to tell which rule refused its row, so there is no default.
    /// </summary>
    public string Name
    {
        get;
        init => field = !string.IsNullOrWhiteSpace(value) ? value : throw new ArgumentException(PgStrings.GuardNeedsAName, nameof(Name));
    }

    /// <summary>
    /// The schema of the function the guard calls, as written, or null for the model's default
    /// schema, and failing that <c>public</c>, whatever schema the guarded table is in: where
    /// <c>pg.RowConstraintFunction()</c> declares it.
    /// </summary>
    public string? FunctionSchema
    {
        get;
        init => field = value is not { Length: 0 } ? value : throw new ArgumentException(PgStrings.EmptySchema(PgRowConstraintFunction.FunctionName), nameof(FunctionSchema));
    }

    /// <inheritdoc />
    public int Epoch { get; init; } = 1;

    /// <inheritdoc />
    public abstract void Write(SchemaJsonWriter writer);

    /// <inheritdoc />
    public static PgRowConstraint Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(reader);

        // Every guard is stored with its name. A value without one was not written here, and a
        // name made up for it would be a trigger the database does not have.
        if (header.Kind != DeleteGuard.StoredKind) throw new InvalidOperationException(PgStrings.UnknownKind(OwnerId, header.Kind));
        if (header.Name is null) throw new InvalidOperationException(PgStrings.StoredGuardWithoutAName);

        return new DeleteGuard(header.Name)
        {
            When = reader.OptionalTemplate("when") is { } when ? new Predicate(when) : null,
            FunctionSchema = reader.OptionalString("functionSchema"),
            Epoch = header.Epoch,
        };
    }

    /// <summary>
    /// Refuses the delete of a row, always or while a condition over the row holds:
    /// <c>BEFORE DELETE … FOR EACH ROW</c>.
    /// </summary>
    /// <remarks>
    /// It holds for a delete by whatever way it comes: <c>SaveChanges</c>, <c>ExecuteDelete</c>, SQL
    /// written by hand, and the cascade from a parent row, which fails with this table's name and
    /// this guard's. It does not hold for <c>TRUNCATE</c>, which fires no trigger of a row, nor in a
    /// session with <c>session_replication_role = replica</c>.
    /// </remarks>
    public sealed record DeleteGuard : PgRowConstraint
    {
        internal const string StoredKind = "delete";

        /// <summary>A guard of this name that refuses the delete of every row, until <see cref="When" /> says of which.</summary>
        /// <param name="name">The guard's name, which the error carries.</param>
        public DeleteGuard(string name) : base(name)
        {
        }

        /// <inheritdoc />
        public override string Kind => StoredKind;

        /// <summary>
        /// The rows that cannot be deleted, or null for all of them. A condition over the row as it is
        /// when it is to be deleted; one that is NULL for a row does not guard it.
        /// </summary>
        public Predicate? When { get; init; }

        /// <inheritdoc />
        public override void Write(SchemaJsonWriter writer)
        {
            ArgumentNullException.ThrowIfNull(writer);
            writer.OptionalTemplate("when", When?.Template);
            writer.OptionalString("functionSchema", FunctionSchema);
        }
    }
}
