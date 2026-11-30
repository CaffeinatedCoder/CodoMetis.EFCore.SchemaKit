using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

/// <summary>
/// A declaration for <typeparamref name="TEntity" />: what <c>DeclarePostgres</c> takes on that
/// entity type.
/// </summary>
/// <remarks>
/// Contravariant: a declaration made over a base type or an interface of
/// <typeparamref name="TEntity" /> goes onto it too. A record such as <see cref="PgIndex" />
/// carries no entity type and is no such declaration; it goes onto an entity type through
/// <see cref="PostgresDeclarationExtensions.DeclarePostgresUnchecked" />.
/// </remarks>
/// <typeparam name="TEntity">The entity type the declaration was made for.</typeparam>
public interface IPgDeclaration<in TEntity>
    where TEntity : class
{
    /// <summary>The declaration as it is stored.</summary>
    IPostgresObject Declaration { get; }
}

/// <summary>
/// What a method of <see cref="PgSchema{TEntity}" /> returns: the declaration, and the entity type
/// it was made for. A value: compare it, keep it in a field, change it with <see cref="Map" />.
/// </summary>
/// <param name="Declaration">The declaration as it is stored.</param>
/// <typeparam name="TEntity">The entity type the declaration was made for.</typeparam>
/// <typeparam name="TDeclaration">The declaration's type, such as <see cref="PgIndex.BTree" />.</typeparam>
public sealed record PgDeclaration<TEntity, TDeclaration>(TDeclaration Declaration) : IPgDeclaration<TEntity>
    where TEntity : class
    where TDeclaration : IPostgresObject
{
    /// <summary>The declaration as it is stored.</summary>
    public TDeclaration Declaration
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(Declaration));
    } = Declaration ?? throw new ArgumentNullException(nameof(Declaration));

    IPostgresObject IPgDeclaration<TEntity>.Declaration => Declaration;

    /// <summary>
    /// The same declaration changed, for the same entity type: <c>decl.Map(d => d with { Name = "…" })</c>.
    /// </summary>
    /// <param name="change">Makes the changed declaration from this one.</param>
    public PgDeclaration<TEntity, TDeclaration> Map(Func<TDeclaration, TDeclaration> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return new PgDeclaration<TEntity, TDeclaration>(change(Declaration));
    }

    /// <summary>
    /// The same declaration over fewer rows: its condition and <paramref name="where" />, for the
    /// same entity type. One that is already the condition, or its last conjunct, is not added
    /// again.
    /// </summary>
    /// <param name="where">The condition to add, over the entity type the declaration was made for.</param>
    /// <exception cref="NotSupportedException">The declaration is of a kind that has no condition.</exception>
    public PgDeclaration<TEntity, TDeclaration> AndWhere([DeclarationLambda(NpgsqlSpelling.ProviderName)] Expression<Func<TEntity, bool>> where)
    {
        ArgumentNullException.ThrowIfNull(where);
        return AndWhere(PgSchema.Where(where));
    }

    /// <summary>
    /// The same declaration over fewer rows: its condition and <paramref name="predicate" />, for
    /// the same entity type. One that is already the condition, or its last conjunct, is not
    /// added again.
    /// </summary>
    /// <remarks>
    /// A predicate carries no entity type: one made with <see cref="PgSchema.Where{TEntity}" />
    /// over an interface serves every entity type that implements it, and its paths are resolved
    /// against the entity type the declaration is put on.
    /// </remarks>
    /// <param name="predicate">The condition to add.</param>
    /// <exception cref="NotSupportedException">The declaration is of a kind that has no condition.</exception>
    public PgDeclaration<TEntity, TDeclaration> AndWhere(Predicate predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        // `with` keeps the case, so the result is of the type this one holds.
        IPostgresObject narrowed = Declaration switch
        {
            PgIndex index         => index.AndWhere(predicate),
            PgExclusion exclusion => exclusion.AndWhere(predicate),
            _                     => throw new NotSupportedException(PgStrings.NoCondition(Declaration.GetType().Name)),
        };
        return new PgDeclaration<TEntity, TDeclaration>((TDeclaration)narrowed);
    }
}
