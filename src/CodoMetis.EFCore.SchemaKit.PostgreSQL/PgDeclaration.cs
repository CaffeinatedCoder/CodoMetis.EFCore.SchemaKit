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
/// <remarks>
/// A declaration that has a condition, an index or an exclusion constraint, has <c>AndWhere</c>
/// and <c>AndWhereUnchecked</c> too (<see cref="PgIndexDeclarationExtensions" />,
/// <see cref="PgExclusionDeclarationExtensions" />).
/// </remarks>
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
}

/// <summary>
/// A condition for <typeparamref name="TEntity" />: what <c>AndWhere</c> takes on a declaration
/// made for that entity type.
/// </summary>
/// <remarks>
/// Contravariant: a condition made over a base type or an interface of
/// <typeparamref name="TEntity" /> serves it too, and one made over <see cref="object" /> every
/// entity type. A <see cref="SchemaKit.Predicate" /> carries no entity type and is no such
/// condition; it is added by <c>AndWhereUnchecked</c>, on what the factory hands out
/// (<see cref="PgIndexDeclarationExtensions" />, <see cref="PgExclusionDeclarationExtensions" />)
/// or on a record (<see cref="PgIndex.AndWhereUnchecked" />, <see cref="PgExclusion.AndWhereUnchecked" />).
/// </remarks>
/// <typeparam name="TEntity">The entity type the condition was made for.</typeparam>
public interface IPgPredicate<in TEntity>
    where TEntity : class
{
    /// <summary>The condition as it is stored.</summary>
    Predicate Predicate { get; }
}

/// <summary>
/// What <see cref="PgSchema.Where{TEntity}" /> returns: a condition spelled for PostgreSQL, and
/// the entity type it was made for. A value: compare it, keep it in a field, share it between
/// declarations.
/// </summary>
/// <typeparam name="TEntity">The entity type the condition was made for, or an interface or a base type of it.</typeparam>
public sealed record PgPredicate<TEntity> : IPgPredicate<TEntity>
    where TEntity : class
{
    internal PgPredicate(Predicate predicate) => Predicate = predicate;

    /// <summary>
    /// The condition as it is stored. It carries no entity type: what takes it does not check
    /// which entity type it was made for.
    /// </summary>
    public Predicate Predicate { get; }
}

/// <summary><c>AndWhere</c> and <c>AndWhereUnchecked</c> on an index the factory handed out.</summary>
/// <remarks>
/// The methods are offered where the declaration's type has a condition, and so are no methods of
/// <see cref="PgDeclaration{TEntity, TDeclaration}" /> itself: on a declaration of another
/// package's kind they do not compile.
/// </remarks>
public static class PgIndexDeclarationExtensions
{
    /// <summary>
    /// The same index over fewer rows: its condition and <paramref name="where" />, for the same
    /// entity type. One that is already the condition, or its last conjunct, is not added again.
    /// </summary>
    /// <param name="declaration">The index.</param>
    /// <param name="where">The condition to add, over the entity type the index was made for.</param>
    /// <typeparam name="TEntity">The entity type the index was made for.</typeparam>
    /// <typeparam name="TDeclaration">The index's type, such as <see cref="PgIndex.BTree" />.</typeparam>
    public static PgDeclaration<TEntity, TDeclaration> AndWhere<TEntity, TDeclaration>(
        this PgDeclaration<TEntity, TDeclaration> declaration,
        [DeclarationLambda(NpgsqlSpelling.ProviderName)] Expression<Func<TEntity, bool>> where)
        where TEntity : class
        where TDeclaration : PgIndex
    {
        ArgumentNullException.ThrowIfNull(where);
        return declaration.AndWhere(PgSchema.Where(where));
    }

    /// <summary>
    /// The same index over fewer rows: its condition and <paramref name="predicate" />, for the
    /// same entity type. One that is already the condition, or its last conjunct, is not added
    /// again.
    /// </summary>
    /// <remarks>
    /// A condition made for another entity type does not compile here. One made with
    /// <see cref="PgSchema.Where{TEntity}" /> over an interface or a base type of this one does,
    /// and its paths are resolved against the entity type the index is put on.
    /// </remarks>
    /// <param name="declaration">The index.</param>
    /// <param name="predicate">The condition to add, as <see cref="PgSchema.Where{TEntity}" /> makes one.</param>
    /// <typeparam name="TEntity">The entity type the index was made for.</typeparam>
    /// <typeparam name="TDeclaration">The index's type, such as <see cref="PgIndex.BTree" />.</typeparam>
    public static PgDeclaration<TEntity, TDeclaration> AndWhere<TEntity, TDeclaration>(
        this PgDeclaration<TEntity, TDeclaration> declaration,
        IPgPredicate<TEntity> predicate)
        where TEntity : class
        where TDeclaration : PgIndex
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(predicate);

        // A condition of another package's type that holds none is refused, as a null.
        return declaration.AndWhereUnchecked(predicate.Predicate);
    }

    /// <summary>
    /// The same index over fewer rows: its condition and <paramref name="predicate" />, in
    /// its own type, for the same entity type. One that is already the condition, or its last
    /// conjunct, is not added again.
    /// </summary>
    /// <remarks>
    /// Not checked: a <see cref="SchemaKit.Predicate" /> carries no entity type and no
    /// provider, so nothing says at compile time that it was made for the entity type the
    /// index is put on, or spelled for PostgreSQL. Its paths are resolved against that entity
    /// type by name. It is the route of a condition a convention or another package holds as
    /// a <see cref="SchemaKit.Predicate" />, and joins as <see cref="PgIndex.AndWhereUnchecked" />
    /// does, where <c>Map(d => d with { Where = … })</c> replaces the condition the index
    /// has. Where the entity type is known, <c>AndWhere</c> takes the condition with it.
    /// </remarks>
    /// <param name="declaration">The index.</param>
    /// <param name="predicate">The condition to add.</param>
    /// <typeparam name="TEntity">The entity type the index was made for.</typeparam>
    /// <typeparam name="TDeclaration">The index's type, such as <see cref="PgIndex.BTree" />.</typeparam>
    public static PgDeclaration<TEntity, TDeclaration> AndWhereUnchecked<TEntity, TDeclaration>(
        this PgDeclaration<TEntity, TDeclaration> declaration,
        Predicate predicate)
        where TEntity : class
        where TDeclaration : PgIndex
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(predicate);

        // `with` keeps the case, so the result is of the type this one holds.
        return declaration.Map(index => (TDeclaration)index.AndWhereUnchecked(predicate));
    }
}

/// <summary><c>AndWhere</c> and <c>AndWhereUnchecked</c> on an exclusion constraint the factory handed out.</summary>
/// <remarks>
/// The methods are offered where the declaration's type has a condition, and so are no methods of
/// <see cref="PgDeclaration{TEntity, TDeclaration}" /> itself: on a declaration of another
/// package's kind they do not compile.
/// </remarks>
public static class PgExclusionDeclarationExtensions
{
    /// <summary>
    /// The same constraint over fewer rows: its condition and <paramref name="where" />, for the
    /// same entity type. One that is already the condition, or its last conjunct, is not added
    /// again.
    /// </summary>
    /// <param name="declaration">The constraint.</param>
    /// <param name="where">The condition to add, over the entity type the constraint was made for.</param>
    /// <typeparam name="TEntity">The entity type the constraint was made for.</typeparam>
    /// <typeparam name="TDeclaration">The constraint's type, such as <see cref="PgExclusion.Gist" />.</typeparam>
    public static PgDeclaration<TEntity, TDeclaration> AndWhere<TEntity, TDeclaration>(
        this PgDeclaration<TEntity, TDeclaration> declaration,
        [DeclarationLambda(NpgsqlSpelling.ProviderName)] Expression<Func<TEntity, bool>> where)
        where TEntity : class
        where TDeclaration : PgExclusion
    {
        ArgumentNullException.ThrowIfNull(where);
        return declaration.AndWhere(PgSchema.Where(where));
    }

    /// <summary>
    /// The same constraint over fewer rows: its condition and <paramref name="predicate" />, for
    /// the same entity type. One that is already the condition, or its last conjunct, is not
    /// added again.
    /// </summary>
    /// <remarks>
    /// A condition made for another entity type does not compile here. One made with
    /// <see cref="PgSchema.Where{TEntity}" /> over an interface or a base type of this one does,
    /// and its paths are resolved against the entity type the constraint is put on.
    /// </remarks>
    /// <param name="declaration">The constraint.</param>
    /// <param name="predicate">The condition to add, as <see cref="PgSchema.Where{TEntity}" /> makes one.</param>
    /// <typeparam name="TEntity">The entity type the constraint was made for.</typeparam>
    /// <typeparam name="TDeclaration">The constraint's type, such as <see cref="PgExclusion.Gist" />.</typeparam>
    public static PgDeclaration<TEntity, TDeclaration> AndWhere<TEntity, TDeclaration>(
        this PgDeclaration<TEntity, TDeclaration> declaration,
        IPgPredicate<TEntity> predicate)
        where TEntity : class
        where TDeclaration : PgExclusion
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(predicate);

        // A condition of another package's type that holds none is refused, as a null.
        return declaration.AndWhereUnchecked(predicate.Predicate);
    }

    /// <summary>
    /// The same constraint over fewer rows: its condition and <paramref name="predicate" />, in
    /// its own type, for the same entity type. One that is already the condition, or its last
    /// conjunct, is not added again.
    /// </summary>
    /// <remarks>
    /// Not checked: a <see cref="SchemaKit.Predicate" /> carries no entity type and no
    /// provider, so nothing says at compile time that it was made for the entity type the
    /// constraint is put on, or spelled for PostgreSQL. Its paths are resolved against that entity
    /// type by name. It is the route of a condition a convention or another package holds as
    /// a <see cref="SchemaKit.Predicate" />, and joins as <see cref="PgExclusion.AndWhereUnchecked" />
    /// does, where <c>Map(d => d with { Where = … })</c> replaces the condition the constraint
    /// has. Where the entity type is known, <c>AndWhere</c> takes the condition with it.
    /// </remarks>
    /// <param name="declaration">The constraint.</param>
    /// <param name="predicate">The condition to add.</param>
    /// <typeparam name="TEntity">The entity type the constraint was made for.</typeparam>
    /// <typeparam name="TDeclaration">The constraint's type, such as <see cref="PgExclusion.Gist" />.</typeparam>
    public static PgDeclaration<TEntity, TDeclaration> AndWhereUnchecked<TEntity, TDeclaration>(
        this PgDeclaration<TEntity, TDeclaration> declaration,
        Predicate predicate)
        where TEntity : class
        where TDeclaration : PgExclusion
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(predicate);

        // `with` keeps the case, so the result is of the type this one holds.
        return declaration.Map(exclusion => (TDeclaration)exclusion.AndWhereUnchecked(predicate));
    }
}
