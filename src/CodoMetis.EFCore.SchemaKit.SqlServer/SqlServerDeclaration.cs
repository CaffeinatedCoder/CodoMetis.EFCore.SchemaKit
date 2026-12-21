using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

namespace CodoMetis.EFCore.SchemaKit.SqlServer;

/// <summary>
/// A declaration for <typeparamref name="TEntity" />: what <c>DeclareSqlServer</c> takes on that
/// entity type.
/// </summary>
/// <remarks>
/// Contravariant: a declaration made over a base type or an interface of
/// <typeparamref name="TEntity" /> goes onto it too. A record such as
/// <see cref="SqlServerIndex" /> carries no entity type and is no such declaration; it goes onto
/// an entity type through <see cref="SqlServerDeclarationExtensions.DeclareSqlServerUnchecked" />.
/// </remarks>
/// <typeparam name="TEntity">The entity type the declaration was made for.</typeparam>
public interface ISqlServerDeclaration<in TEntity>
    where TEntity : class
{
    /// <summary>The declaration as it is stored.</summary>
    ISqlServerObject Declaration { get; }
}

/// <summary>
/// What a method of <see cref="SqlServerSchema{TEntity}" /> returns: the declaration, and the
/// entity type it was made for. A value: compare it, keep it in a field, change it with
/// <see cref="Map" />.
/// </summary>
/// <remarks>
/// A declaration that has a condition, a nonclustered index, has <c>AndWhere</c> too
/// (<see cref="SqlServerIndexDeclarationExtensions" />).
/// </remarks>
/// <param name="Declaration">The declaration as it is stored.</param>
/// <typeparam name="TEntity">The entity type the declaration was made for.</typeparam>
/// <typeparam name="TDeclaration">The declaration's type, such as <see cref="SqlServerIndex.Nonclustered" />.</typeparam>
public sealed record SqlServerDeclaration<TEntity, TDeclaration>(TDeclaration Declaration) : ISqlServerDeclaration<TEntity>
    where TEntity : class
    where TDeclaration : ISqlServerObject
{
    /// <summary>The declaration as it is stored.</summary>
    public TDeclaration Declaration
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(Declaration));
    } = Declaration ?? throw new ArgumentNullException(nameof(Declaration));

    ISqlServerObject ISqlServerDeclaration<TEntity>.Declaration => Declaration;

    /// <summary>
    /// The same declaration changed, for the same entity type: <c>decl.Map(d => d with { Name = "…" })</c>.
    /// </summary>
    /// <param name="change">Makes the changed declaration from this one.</param>
    public SqlServerDeclaration<TEntity, TDeclaration> Map(Func<TDeclaration, TDeclaration> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return new SqlServerDeclaration<TEntity, TDeclaration>(change(Declaration));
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
/// condition; it is added to a record, by <see cref="SqlServerIndex.Nonclustered.AndWhereUnchecked" />.
/// </remarks>
/// <typeparam name="TEntity">The entity type the condition was made for.</typeparam>
public interface ISqlServerPredicate<in TEntity>
    where TEntity : class
{
    /// <summary>The condition as it is stored.</summary>
    Predicate Predicate { get; }
}

/// <summary>
/// What <see cref="SqlServerSchema.Where{TEntity}" /> returns: a condition spelled for SQL Server,
/// and the entity type it was made for. A value: compare it, keep it in a field, share it between
/// declarations.
/// </summary>
/// <typeparam name="TEntity">The entity type the condition was made for, or an interface or a base type of it.</typeparam>
public sealed record SqlServerPredicate<TEntity> : ISqlServerPredicate<TEntity>
    where TEntity : class
{
    internal SqlServerPredicate(Predicate predicate) => Predicate = predicate;

    /// <summary>
    /// The condition as it is stored. It carries no entity type: what takes it does not check
    /// which entity type it was made for.
    /// </summary>
    public Predicate Predicate { get; }
}

/// <summary><c>AndWhere</c> on a nonclustered index the factory handed out.</summary>
/// <remarks>
/// The method is offered where the declaration's type has a condition, and so is no method of
/// <see cref="SqlServerDeclaration{TEntity, TDeclaration}" /> itself: a clustered index is the
/// table's rows and has none, and on one it does not compile.
/// </remarks>
public static class SqlServerIndexDeclarationExtensions
{
    /// <summary>
    /// The same index over fewer rows: its condition and <paramref name="where" />, for the same
    /// entity type. One that is already the condition, or its last conjunct, is not added again.
    /// </summary>
    /// <param name="declaration">The index.</param>
    /// <param name="where">
    /// The condition to add, over the entity type the index was made for, in a form SQL Server
    /// takes in a filter, as for <see cref="SqlServerSchema.Where{TEntity}" />.
    /// </param>
    /// <typeparam name="TEntity">The entity type the index was made for.</typeparam>
    /// <exception cref="NotSupportedException">The lambda holds something the translator has no SQL for, or a form SQL Server takes in no filter.</exception>
    public static SqlServerDeclaration<TEntity, SqlServerIndex.Nonclustered> AndWhere<TEntity>(
        this SqlServerDeclaration<TEntity, SqlServerIndex.Nonclustered> declaration,
        [DeclarationLambda(SqlServerSpelling.ProviderName)] Expression<Func<TEntity, bool>> where)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(where);
        return declaration.AndWhere(SqlServerSchema.Where(where));
    }

    /// <summary>
    /// The same index over fewer rows: its condition and <paramref name="predicate" />, for the
    /// same entity type. One that is already the condition, or its last conjunct, is not added
    /// again.
    /// </summary>
    /// <remarks>
    /// A condition made for another entity type does not compile here. One made with
    /// <see cref="SqlServerSchema.Where{TEntity}" /> over an interface or a base type of this one
    /// does, and its paths are resolved against the entity type the index is put on.
    /// </remarks>
    /// <param name="declaration">The index.</param>
    /// <param name="predicate">The condition to add, as <see cref="SqlServerSchema.Where{TEntity}" /> makes one.</param>
    /// <typeparam name="TEntity">The entity type the index was made for.</typeparam>
    public static SqlServerDeclaration<TEntity, SqlServerIndex.Nonclustered> AndWhere<TEntity>(
        this SqlServerDeclaration<TEntity, SqlServerIndex.Nonclustered> declaration,
        ISqlServerPredicate<TEntity> predicate)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(declaration);
        ArgumentNullException.ThrowIfNull(predicate);

        // A condition of another package's type that holds none is refused by the record, as a null.
        return declaration.Map(index => index.AndWhereUnchecked(predicate.Predicate));
    }
}

/// <summary>A key of an index for <typeparamref name="TEntity" />, as the factory takes it.</summary>
/// <remarks>
/// Contravariant: a key made over a base type or an interface of <typeparamref name="TEntity" />
/// serves it too. The record <see cref="SqlServerKey" /> does not implement it, so a key that was
/// not made for an entity type does not reach a typed factory.
/// </remarks>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public interface ISqlServerKey<in TEntity>
    where TEntity : class
{
    /// <summary>The key as it is stored.</summary>
    SqlServerKey Key { get; }
}

/// <summary>
/// A key as <see cref="SqlServerSchema{TEntity}.Key" /> makes it: a property's column, over one
/// entity type. It has an order and nothing else: SQL Server has no order for nulls of its own.
/// </summary>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public sealed class SqlServerKey<TEntity> : ISqlServerKey<TEntity>
    where TEntity : class
{
    internal SqlServerKey(SqlServerKey key) => Key = key;

    /// <inheritdoc />
    public SqlServerKey Key { get; }

    /// <summary>The same key in descending order.</summary>
    public SqlServerKey<TEntity> Desc() => new(Key.Desc());
}
