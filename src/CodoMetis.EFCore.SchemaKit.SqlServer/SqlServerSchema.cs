using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SqlServer;

/// <summary>
/// The factory for SQL Server declarations on <typeparamref name="TEntity" />: every method is a
/// function from typed lambdas and options to a value. It holds nothing; <c>DeclareSqlServer</c>
/// hands one in, and <see cref="SqlServerSchema.For{TEntity}" /> gives one outside a configuration.
/// </summary>
/// <remarks>
/// A key and an included column are each one property. A lambda that is more is refused where it
/// is written, in <c>OnModelCreating</c>: SQL Server indexes no expression. A condition is spelled
/// as the provider's queries spell the same lambda, and held to the forms SQL Server takes in a
/// filter.
/// </remarks>
/// <typeparam name="TEntity">The entity type being configured. Every lambda is over it.</typeparam>
public readonly struct SqlServerSchema<TEntity>
    where TEntity : class
{
    /// <summary>
    /// A key of an index, for where a key needs more than a lambda says: its order, or its place
    /// in a list of several.
    /// </summary>
    /// <param name="key">
    /// A property. Its column is the key. A string needs a length, <c>HasMaxLength(…)</c>: SQL
    /// Server takes no <c>nvarchar(max)</c> as one (<see cref="KeyNotTaken" />, at the diff).
    /// </param>
    /// <typeparam name="TValue">The property's type.</typeparam>
    /// <exception cref="NotSupportedException">
    /// The lambda is more than one property. SQL Server has no index on an expression: the
    /// expression goes into a computed column that is persisted, and that column's property is
    /// the key.
    /// </exception>
    public SqlServerKey<TEntity> Key<TValue>([DeclarationLambda(SqlServerSpelling.ProviderName, Role = DeclarationLambdaAttribute.Path)] Expression<Func<TEntity, TValue>> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return new SqlServerKey<TEntity>(new SqlServerKey(SqlServerPaths.Of(
            key, static (lambda, refused) => new NotSupportedException(SqlServerStrings.KeyTakesAProperty(lambda), refused))));
    }

    /// <summary>A clustered index on one key: the order the table's rows are kept in.</summary>
    /// <remarks>
    /// A table has one clustered index, and its primary key is that index unless the model says
    /// <c>HasKey(…).IsClustered(false)</c>, and a second is refused at the diff
    /// (<see cref="SecondClusteredIndex" />). A clustered index has no included columns: it holds
    /// every column already.
    /// </remarks>
    /// <param name="key">A property. Its column is the key.</param>
    /// <param name="unique">Whether no two rows may have the same key.</param>
    /// <param name="fillFactor"><c>FILLFACTOR</c>, 1 to 100; the server's own when null.</param>
    /// <param name="online">True to build the index without keeping the table from being written to (<c>ONLINE = ON</c>).</param>
    /// <param name="sortInTempDb">True to sort in <c>tempdb</c> while the index is built (<c>SORT_IN_TEMPDB = ON</c>).</param>
    /// <param name="compression"><c>DATA_COMPRESSION</c>; what the server takes when null.</param>
    /// <param name="name">The index's name; <c>IX_{table}_{keys}</c> when null.</param>
    /// <typeparam name="TValue">The property's type.</typeparam>
    public SqlServerDeclaration<TEntity, SqlServerIndex.Clustered> Clustered<TValue>(
        [DeclarationLambda(SqlServerSpelling.ProviderName, Role = DeclarationLambdaAttribute.Path)] Expression<Func<TEntity, TValue>> key,
        bool unique = false,
        int? fillFactor = null,
        bool online = false,
        bool sortInTempDb = false,
        Compression? compression = null,
        string? name = null)
        => Clustered([Key(key)], unique, fillFactor, online, sortInTempDb, compression, name);

    /// <summary>A clustered index on several keys, or on keys with an order.</summary>
    /// <inheritdoc cref="Clustered{TValue}(Expression{Func{TEntity, TValue}}, bool, int?, bool, bool, Compression?, string?)" path="/remarks" />
    /// <param name="keys">The keys in their order, as <c>[ss.Key(…), ss.Key(…).Desc()]</c>.</param>
    /// <param name="unique">Whether no two rows may agree in every key.</param>
    /// <param name="fillFactor"><c>FILLFACTOR</c>, 1 to 100; the server's own when null.</param>
    /// <param name="online">True to build the index without keeping the table from being written to (<c>ONLINE = ON</c>).</param>
    /// <param name="sortInTempDb">True to sort in <c>tempdb</c> while the index is built (<c>SORT_IN_TEMPDB = ON</c>).</param>
    /// <param name="compression"><c>DATA_COMPRESSION</c>; what the server takes when null.</param>
    /// <param name="name">The index's name; <c>IX_{table}_{keys}</c> when null.</param>
    public SqlServerDeclaration<TEntity, SqlServerIndex.Clustered> Clustered(
        ValueList<ISqlServerKey<TEntity>> keys,
        bool unique = false,
        int? fillFactor = null,
        bool online = false,
        bool sortInTempDb = false,
        Compression? compression = null,
        string? name = null)
        => new(new SqlServerIndex.Clustered(Indexes.Keys(keys))
        {
            Unique = unique,
            FillFactor = fillFactor,
            Online = online,
            SortInTempDb = sortInTempDb,
            Compression = compression,
            Name = name,
        });

    /// <summary>A nonclustered index on one key.</summary>
    /// <param name="key">A property. Its column is the key.</param>
    /// <param name="unique">Whether no two rows may have the same key. SQL Server takes two nulls for the same value: say <c>where: x => x.… != null</c> to leave them out.</param>
    /// <param name="where">
    /// The rows the index covers; all of them when null. A property compared with a value, a test
    /// for null, and those joined by <c>&amp;&amp;</c>, which is what SQL Server takes in a filter, or
    /// SQL written by hand, <c>x => Sql.Raw&lt;bool&gt;("…")</c>.
    /// </param>
    /// <param name="include">Properties whose columns the index carries without their being keys.</param>
    /// <param name="fillFactor"><c>FILLFACTOR</c>, 1 to 100; the server's own when null.</param>
    /// <param name="online">True to build the index without keeping the table from being written to (<c>ONLINE = ON</c>).</param>
    /// <param name="sortInTempDb">True to sort in <c>tempdb</c> while the index is built (<c>SORT_IN_TEMPDB = ON</c>).</param>
    /// <param name="compression"><c>DATA_COMPRESSION</c>; what the server takes when null.</param>
    /// <param name="name">The index's name; <c>IX_{table}_{keys}</c> when null.</param>
    /// <typeparam name="TValue">The property's type.</typeparam>
    public SqlServerDeclaration<TEntity, SqlServerIndex.Nonclustered> Nonclustered<TValue>(
        [DeclarationLambda(SqlServerSpelling.ProviderName, Role = DeclarationLambdaAttribute.Path)] Expression<Func<TEntity, TValue>> key,
        bool unique = false,
        [DeclarationLambda(SqlServerSpelling.ProviderName, Role = DeclarationLambdaAttribute.SqlServerFilter)] Expression<Func<TEntity, bool>>? where = null,
        [DeclarationLambda(SqlServerSpelling.ProviderName, Role = DeclarationLambdaAttribute.Path)] IEnumerable<Expression<Func<TEntity, object?>>>? include = null,
        int? fillFactor = null,
        bool online = false,
        bool sortInTempDb = false,
        Compression? compression = null,
        string? name = null)
        => Nonclustered([Key(key)], unique, where, include, fillFactor, online, sortInTempDb, compression, name);

    /// <summary>A nonclustered index on several keys, or on keys with an order.</summary>
    /// <param name="keys">The keys in their order, as <c>[ss.Key(…), ss.Key(…).Desc()]</c>.</param>
    /// <param name="unique">Whether no two rows may agree in every key.</param>
    /// <param name="where">
    /// The rows the index covers; all of them when null. A property compared with a value, a test
    /// for null, and those joined by <c>&amp;&amp;</c>, which is what SQL Server takes in a filter, or
    /// SQL written by hand, <c>x => Sql.Raw&lt;bool&gt;("…")</c>.
    /// </param>
    /// <param name="include">Properties whose columns the index carries without their being keys.</param>
    /// <param name="fillFactor"><c>FILLFACTOR</c>, 1 to 100; the server's own when null.</param>
    /// <param name="online">True to build the index without keeping the table from being written to (<c>ONLINE = ON</c>).</param>
    /// <param name="sortInTempDb">True to sort in <c>tempdb</c> while the index is built (<c>SORT_IN_TEMPDB = ON</c>).</param>
    /// <param name="compression"><c>DATA_COMPRESSION</c>; what the server takes when null.</param>
    /// <param name="name">The index's name; <c>IX_{table}_{keys}</c> when null.</param>
    public SqlServerDeclaration<TEntity, SqlServerIndex.Nonclustered> Nonclustered(
        ValueList<ISqlServerKey<TEntity>> keys,
        bool unique = false,
        [DeclarationLambda(SqlServerSpelling.ProviderName, Role = DeclarationLambdaAttribute.SqlServerFilter)] Expression<Func<TEntity, bool>>? where = null,
        [DeclarationLambda(SqlServerSpelling.ProviderName, Role = DeclarationLambdaAttribute.Path)] IEnumerable<Expression<Func<TEntity, object?>>>? include = null,
        int? fillFactor = null,
        bool online = false,
        bool sortInTempDb = false,
        Compression? compression = null,
        string? name = null)
        => new(new SqlServerIndex.Nonclustered(Indexes.Keys(keys))
        {
            Unique = unique,
            Where = where is null ? null : SqlServerSchema.Where(where).Predicate,
            Include = Indexes.Paths(include),
            FillFactor = fillFactor,
            Online = online,
            SortInTempDb = sortInTempDb,
            Compression = compression,
            Name = name,
        });
}

/// <summary>The factory outside a configuration: for declarations kept in a field, shared, or tested on their own.</summary>
public static class SqlServerSchema
{
    /// <summary>The factory for <typeparamref name="TEntity" />.</summary>
    /// <typeparam name="TEntity">The entity type the declarations are for.</typeparam>
    public static SqlServerSchema<TEntity> For<TEntity>()
        where TEntity : class
        => default;

    /// <summary>
    /// A condition as a value, spelled for SQL Server where it is written: for one that several
    /// declarations share, or that a convention adds to each of them. <c>AndWhere</c> on a
    /// nonclustered index the factory hands out takes it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The condition carries <typeparamref name="TEntity" />, so it is added only to a declaration
    /// made for that entity type, or for one that implements or derives from it.
    /// <typeparamref name="TEntity" /> may be an interface, so that one condition serves every
    /// entity type that implements it, or <see cref="object" /> for SQL written by hand, which
    /// serves every entity type. Its paths are resolved against each entity type it is declared
    /// on.
    /// </para>
    /// <para>
    /// A loop over the model's entity types knows no entity type where it is compiled. It adds
    /// the condition's <see cref="SqlServerPredicate{TEntity}.Predicate" /> to a record, with
    /// <see cref="SqlServerIndex.Nonclustered.AndWhereUnchecked" />.
    /// </para>
    /// <para>
    /// The condition is a filter of an index, and SQL Server takes few forms in one: a property
    /// compared with a value, a null test, and those joined by <c>&amp;&amp;</c>. Anything else is
    /// refused here, or at the first diff where only the model says what the condition becomes
    /// (<see cref="FilterNotTaken" />). SQL written by hand, <c>Sql.Raw&lt;bool&gt;("…")</c>, is the server's to judge.
    /// </para>
    /// </remarks>
    /// <param name="condition">The condition.</param>
    /// <typeparam name="TEntity">The entity type, or an interface or a base type of it.</typeparam>
    /// <exception cref="NotSupportedException">The lambda holds something the translator has no SQL for, or a form SQL Server takes in no filter.</exception>
    public static SqlServerPredicate<TEntity> Where<TEntity>([DeclarationLambda(SqlServerSpelling.ProviderName, Role = DeclarationLambdaAttribute.SqlServerFilter)] Expression<Func<TEntity, bool>> condition)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(condition);

        // The translator first: what it has no SQL for is refused in its words, which are the
        // analyzer's too. Then the form, of a lambda it took.
        var predicate = Predicate.Of(condition, Spelling);
        SqlServerFilters.RequireForm(condition);
        return new SqlServerPredicate<TEntity>(predicate);
    }

    /// <summary>
    /// How this package spells a lambda: as the query translation of EF Core's SQL Server provider
    /// does, character for character. For a package that adds SQL Server declarations of its own
    /// and takes lambdas for them; a consumer writes a lambda into a factory and never names a
    /// spelling.
    /// </summary>
    /// <remarks>
    /// Such a package marks each parameter that takes a lambda with an internal attribute of its
    /// own named <c>DeclarationLambdaAttribute</c>, in any namespace, with this spelling's
    /// provider as its one argument, <c>[DeclarationLambda("SQL Server")]</c>: the kernel's
    /// analyzer then reports what the translator refuses there where it is compiled. A parameter
    /// that takes less states its role, as this package's do: <c>Role = "Path"</c> for a key and
    /// a carried column, and <c>Role = "SqlServerFilter"</c> for the condition of a filtered
    /// index, whose forms the analyzer then holds a lambda to as well.
    /// <see cref="SqlSpelling" /> says what the marker is and which roles there are.
    /// </remarks>
    [Experimental("SK9001")]
    public static SqlSpelling Spelling => SqlServerSpelling.Instance;
}

internal static class Indexes
{
    public static ValueList<SqlServerKey> Keys<TEntity>(ValueList<ISqlServerKey<TEntity>> keys)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(keys);
        return [.. keys.Select(key => (key ?? throw new ArgumentNullException(nameof(keys))).Key)];
    }

    /// <summary>
    /// The paths of the properties a list of lambdas names. A lambda over <c>object</c> boxes a
    /// value type, which the kernel's walk takes off as it does every conversion that keeps the
    /// value; anything else than a property is refused, since an index carries columns.
    /// </summary>
    public static ValueList<string> Paths<TEntity>(IEnumerable<Expression<Func<TEntity, object?>>>? include)
    {
        if (include is null) return [];

        return [.. include.Select(lambda =>
        {
            ArgumentNullException.ThrowIfNull(lambda, nameof(include));
            return SqlServerPaths.Of(lambda, static (text, refused) => new ArgumentException(SqlServerStrings.IncludeTakesAProperty(text), nameof(include), refused));
        })];
    }
}

/// <summary>Where SQL Server declarations meet EF Core's builders.</summary>
public static class SqlServerDeclarationExtensions
{
    /// <summary>
    /// Declares SQL Server objects on the entity type: one call, a list of values, each made for
    /// this entity type by the factory it is handed or by <see cref="SqlServerSchema.For{TEntity}" />.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each declaration is stored as its own annotation. A declaration never replaces another: two
    /// with one name, or two without a name that say the same, are refused. The context's options
    /// need <c>UseSqlServer(…, o => o.UseSchemaKit())</c>; without it this call throws.
    /// </para>
    /// <para>
    /// A declaration made for another entity type does not compile here. One made over a base type
    /// or an interface of this one does; a declaration over an interface that reads a member this
    /// entity type implements explicitly is refused, since it would read another property or none.
    /// A declaration of another package made over an interface is refused whatever it reads:
    /// nothing says which members those are.
    /// A record, such as <see cref="SqlServerIndex.Nonclustered" />, goes through
    /// <see cref="DeclareSqlServerUnchecked" />.
    /// </para>
    /// </remarks>
    /// <param name="builder">The entity type's builder.</param>
    /// <param name="declare">Builds the declarations from the factory it is handed.</param>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The same builder.</returns>
    /// <exception cref="InvalidOperationException">A declaration made over an interface reads a member the entity type implements explicitly, or is a declaration of another package.</exception>
    public static EntityTypeBuilder<TEntity> DeclareSqlServer<TEntity>(
        this EntityTypeBuilder<TEntity> builder,
        Func<SqlServerSchema<TEntity>, IEnumerable<ISqlServerDeclaration<TEntity>>> declare)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(declare);

        List<ISqlServerObject> declarations = [];
        foreach (var made in declare(default) ?? throw new ArgumentNullException(nameof(declare)))
        {
            ArgumentNullException.ThrowIfNull(made, nameof(declare));
            var declaration = made.Declaration ?? throw new ArgumentNullException(nameof(declare));
            InterfaceMembers.Require(made, declaration, builder.Metadata);
            declarations.Add(declaration);
        }

        builder.Metadata.Declare(declarations);
        return builder;
    }

    /// <summary>
    /// Declares SQL Server objects on the entity type from records that carry no entity type: what
    /// a reader or a convention builds, or a loop over the model's entity types. Nothing checks at
    /// compile time that their paths are this entity type's; each is resolved against it by name.
    /// </summary>
    /// <remarks>
    /// The rest is as for <see cref="DeclareSqlServer{TEntity}" />: each declaration is its own
    /// annotation, and none replaces another.
    /// </remarks>
    /// <param name="builder">The entity type's builder.</param>
    /// <param name="declarations">The declarations.</param>
    /// <returns>The same builder.</returns>
    public static EntityTypeBuilder DeclareSqlServerUnchecked(this EntityTypeBuilder builder, IEnumerable<ISqlServerObject> declarations)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(declarations);
        builder.Metadata.Declare(declarations);
        return builder;
    }
}
