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
