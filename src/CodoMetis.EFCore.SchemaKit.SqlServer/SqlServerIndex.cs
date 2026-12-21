using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

namespace CodoMetis.EFCore.SchemaKit.SqlServer;

/// <summary>
/// A declaration for SQL Server: what <c>DeclareSqlServerUnchecked</c> takes. A declaration of
/// another provider is no such object, so it does not go into a SQL Server list.
/// </summary>
public interface ISqlServerObject : ISchemaObject;

/// <summary>
/// A SQL Server index. Clustered and nonclustered are two cases, since SQL Server has included
/// columns and a condition on a nonclustered index alone. A value: compare it, keep it in a field, change it
/// with <c>with</c>.
/// </summary>
/// <remarks>
/// <para>
/// A key is a column. SQL Server indexes no expression: what is computed is indexed through a
/// computed column that is persisted, and that column is the key.
/// </para>
/// <para>
/// The index may be one EF Core's own <c>HasIndex</c> could declare as well. Declared here it is
/// created, renamed and dropped by SchemaKit's statements, and EF Core's index metadata does not
/// hold it.
/// </para>
/// <para>
/// Stored as one annotation, <c>CodoMetis:SqlServer.Index:{hash}</c>. The owner, the kinds and
/// the property names written below are in consumers' snapshots: a file format.
/// </para>
/// </remarks>
public closed record SqlServerIndex : ISqlServerObject, ISchemaDeclaration<SqlServerIndex>
{
    /// <summary>The owner of every index: the middle part of its annotation key.</summary>
    public static string OwnerId => "SqlServer.Index";

    /// <inheritdoc />
    public string Owner => OwnerId;

    /// <summary>The index's name, or null for <c>IX_{table}_{keys}</c>, which is how EF Core names its own.</summary>
    public string? Name { get; init; }

    /// <inheritdoc />
    public int Epoch { get; init; } = 1;

    /// <summary>Whether no two rows may have the same key. SQL Server takes two nulls for the same value.</summary>
    public bool Unique { get; init; }

    /// <summary><c>FILLFACTOR</c>, 1 to 100, or null for the server's own.</summary>
    public int? FillFactor
    {
        get;
        init => field = value is null or >= 1 and <= 100
            ? value
            : throw new ArgumentOutOfRangeException(nameof(FillFactor), value, SqlServerStrings.OutOfRange(nameof(FillFactor), 1, 100));
    }

    /// <summary>
    /// <c>DATA_COMPRESSION</c>. Null is <see cref="SqlServer.Compression.None" />: the two are
    /// one index, and a change between them is no migration.
    /// </summary>
    /// <remarks>
    /// A clustered index is its table's rows, and SQL Server keeps their compression where a
    /// statement names none. So the statement for a clustered index always names it,
    /// <c>NONE</c> too: created on a table somebody compressed by hand, a clustered index that
    /// states no compression takes that compression off.
    /// </remarks>
    public Compression? Compression { get; init; }

    /// <summary>
    /// True to build the index without keeping the table from being written to
    /// (<c>ONLINE = ON</c>). It says how the index is created and nothing about the index: two
    /// declarations that differ only here are one object, and a change of it is no migration.
    /// </summary>
    /// <remarks>
    /// SQL Server takes it in a transaction, so the statement is in the migration's own. Measured
    /// on the Developer edition; what an edition that builds no index online answers was not.
    /// </remarks>
    public bool Online { get; init; }

    /// <summary>
    /// True to sort in <c>tempdb</c> while the index is built (<c>SORT_IN_TEMPDB = ON</c>). Like
    /// <see cref="Online" /> it says how the index is created: no part of what the index is.
    /// </summary>
    public bool SortInTempDb { get; init; }

    /// <summary>The keys, in their order.</summary>
    public ValueList<SqlServerKey> KeyList => this switch
    {
        Clustered index    => index.Keys,
        Nonclustered index => index.Keys,
    };

    /// <inheritdoc />
    public string Kind => this switch
    {
        Clustered    => "clustered",
        Nonclustered => "nonclustered",
    };

    /// <inheritdoc />
    public void Write(SchemaJsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        // One order for both cases. A parameter that was not given is left out, which is the one
        // thing a writer may leave out: a null. A flag is always written.
        writer.Array("keys", KeyList, static (key, value) =>
        {
            key.String("column", value.Path);
            key.Boolean("desc", value.Descending);
        });
        writer.Boolean("unique", Unique);
        if (this is Nonclustered nonclustered) writer.Strings("include", nonclustered.Include);
        writer.OptionalInt32("fillFactor", FillFactor);
        writer.OptionalString("compression", Compression?.Token);

        // Left out where there is none, as every null is: an index without a condition is stored
        // as it was before an index had one.
        if (this is Nonclustered filtered) writer.OptionalTemplate("where", filtered.Where?.Template);

        // How the index is built, not what it is: stored, and left out of the identity.
        writer.Operational.Boolean("online", Online);
        writer.Operational.Boolean("sortInTempDb", SortInTempDb);
    }

    /// <inheritdoc />
    public static SqlServerIndex Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(reader);

        var keys = reader.Array("keys", static key => new SqlServerKey(key.String("column")) { Descending = key.Boolean("desc") });

        SqlServerIndex index = header.Kind switch
        {
            "clustered"    => new Clustered(keys),
            "nonclustered" => new Nonclustered(keys)
            {
                Include = reader.Strings("include"),
                Where = reader.OptionalTemplate("where") is { } where ? new Predicate(where) : null,
            },
            var kind       => throw new InvalidOperationException(SqlServerStrings.UnknownKind(OwnerId, kind)),
        };

        return index with
        {
            Name = header.Name,
            Epoch = header.Epoch,
            Unique = reader.Boolean("unique"),
            FillFactor = reader.OptionalInt32("fillFactor"),
            Compression = reader.OptionalString("compression") is { } compression ? Compression.Parse(compression) : null,
            Online = reader.Boolean("online"),
            SortInTempDb = reader.Boolean("sortInTempDb"),
        };
    }

    // SQL Server takes a column once in an index, as a key or as a column it carries (Msg 1909),
    // so a property named twice is refused where the list is written. A path is compared as it
    // is written: nothing here knows a model.
    private static ValueList<SqlServerKey> RequireKeys(ValueList<SqlServerKey> keys, string name)
    {
        ArgumentNullException.ThrowIfNull(keys, name);
        if (keys.Count == 0 || keys.Any(key => key is null)) throw new ArgumentException(SqlServerStrings.IndexNeedsAKey, name);
        if (Repeated(keys.Select(key => key.Path)) is { } twice) throw new ArgumentException(SqlServerStrings.KeyTwice(twice), name);
        return keys;
    }

    private static ValueList<string> RequirePaths(ValueList<string> paths, string name)
    {
        ArgumentNullException.ThrowIfNull(paths, name);
        if (paths.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException(SqlServerStrings.IncludeNeedsAPath, name);
        if (Repeated(paths) is { } twice) throw new ArgumentException(SqlServerStrings.IncludedTwice(twice), name);
        return paths;
    }

    // The one rule that reads two properties of a record. Each of the two asks it as it is set,
    // of the other as the record holds it then. The constructor does not ask: a new record
    // carries nothing, and what it is given to carry asks the keys.
    private static void RequireApart(ValueList<SqlServerKey> keys, ValueList<string> include, string name)
    {
        if (keys.Select(key => key.Path).FirstOrDefault(include.Contains) is { } both)
            throw new ArgumentException(SqlServerStrings.KeyAlsoIncluded(both), name);
    }

    private static string? Repeated(IEnumerable<string> paths)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        return paths.FirstOrDefault(path => !seen.Add(path));
    }

    /// <summary>
    /// A clustered index: the order the table's rows are kept in. A table has one, and the
    /// primary key is it unless the model says <c>HasKey(…).IsClustered(false)</c>: a second is
    /// refused at the diff (<see cref="SecondClusteredIndex" />).
    /// </summary>
    /// <param name="Keys">The keys, in their order. At least one.</param>
    public sealed record Clustered(ValueList<SqlServerKey> Keys) : SqlServerIndex
    {
        /// <summary>The keys, in their order. At least one, and each property once.</summary>
        public ValueList<SqlServerKey> Keys
        {
            get;
            init => field = RequireKeys(value, nameof(Keys));
        } = RequireKeys(Keys, nameof(Keys));
    }

    /// <summary>A nonclustered index: keys, columns it carries without their being keys, and a condition for the rows it covers.</summary>
    /// <param name="Keys">The keys, in their order. At least one.</param>
    public sealed record Nonclustered(ValueList<SqlServerKey> Keys) : SqlServerIndex
    {
        /// <summary>The keys, in their order. At least one, and each property once.</summary>
        /// <remarks>
        /// A key that is also in <see cref="Include" /> is refused. In a <c>with</c> that changes
        /// both lists each is checked as it is set, against the other as it is then: set first
        /// the list that gives the property up.
        /// </remarks>
        public ValueList<SqlServerKey> Keys
        {
            get;
            init
            {
                RequireApart(RequireKeys(value, nameof(Keys)), Include, nameof(Keys));
                field = value;
            }
        } = RequireKeys(Keys, nameof(Keys));

        /// <summary>
        /// The properties whose columns the index carries without their being keys
        /// (<c>INCLUDE</c>), by their paths. Each once, and none that is a key.
        /// </summary>
        public ValueList<string> Include
        {
            get;
            init
            {
                RequireApart(this.Keys, RequirePaths(value, nameof(Include)), nameof(Include));
                field = value;
            }
        } = [];

        /// <summary>
        /// The rows the index covers, or null for all of them: SQL Server's filtered index. A
        /// clustered index has none, since it is the table's rows.
        /// </summary>
        /// <remarks>
        /// <para>
        /// SQL Server takes few forms in a filter: a column compared with a value, a test for
        /// null, and those joined by <c>AND</c>. A condition from a lambda that is anything else
        /// is refused where the lambda is written or at the first diff (<see cref="FilterNotTaken" />),
        /// never when the migration is applied. SQL written by hand is the server's to judge.
        /// </para>
        /// <para>
        /// Nothing adds a condition. A unique index over a column that can be null takes two
        /// nulls for the same value, on SQL Server, and EF Core's own <c>HasIndex</c> gives such
        /// an index the filter <c>IS NOT NULL</c>; here the declaration says it or does not have it.
        /// </para>
        /// </remarks>
        public Predicate? Where { get; init; }

        /// <summary>
        /// The same index over fewer rows: its condition and <paramref name="predicate" />. One
        /// that is already the condition, or its last conjunct, is not added again.
        /// </summary>
        /// <remarks>
        /// Not checked: a record carries no entity type and neither does a
        /// <see cref="SchemaKit.Predicate" />, so nothing says at compile time that the condition
        /// was made for the entity type the record is put on. Its paths are resolved against that
        /// entity type by name. It is the route of a convention's loop over the model's entity
        /// types, with <see cref="ISqlServerPredicate{TEntity}.Predicate" /> of a condition from
        /// <see cref="SqlServerSchema.Where{TEntity}" />. Where the entity type is known,
        /// <c>AndWhere</c> on what the factory hands out takes the condition with its entity type.
        /// </remarks>
        /// <param name="predicate">The condition to add.</param>
        public Nonclustered AndWhereUnchecked(Predicate predicate)
        {
            ArgumentNullException.ThrowIfNull(predicate);
            return this with { Where = Where?.And(predicate) ?? predicate };
        }
    }
}

/// <summary>
/// A key of a SQL Server index: a column, ascending or descending. SQL Server has no order for
/// nulls of its own, and indexes no expression.
/// </summary>
/// <param name="Path">The path of the property whose column is the key.</param>
public sealed record SqlServerKey(string Path)
{
    /// <summary>The path of the property whose column is the key.</summary>
    public string Path
    {
        get;
        init => field = RequirePath(value);
    } = RequirePath(Path);

    /// <summary>Whether the key is in descending order.</summary>
    public bool Descending { get; init; }

    /// <summary>The same key in descending order.</summary>
    public SqlServerKey Desc() => this with { Descending = true };

    private static string RequirePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, nameof(Path));
        return path;
    }
}

/// <summary>How the rows of an index are compressed: SQL Server's <c>DATA_COMPRESSION</c>.</summary>
public closed record Compression
{
    private sealed record NoneCase : Compression;

    private sealed record RowCase : Compression;

    private sealed record PageCase : Compression;

    /// <summary><c>DATA_COMPRESSION = NONE</c></summary>
    public static Compression None { get; } = new NoneCase();

    /// <summary><c>DATA_COMPRESSION = ROW</c></summary>
    public static Compression Row { get; } = new RowCase();

    /// <summary><c>DATA_COMPRESSION = PAGE</c></summary>
    public static Compression Page { get; } = new PageCase();

    /// <summary>How the case is stored. In consumers' snapshots: a file format.</summary>
    internal string Token => this switch
    {
        NoneCase => "none",
        RowCase  => "row",
        PageCase => "page",
    };

    internal static Compression Parse(string token) => token switch
    {
        "none" => None,
        "row"  => Row,
        "page" => Page,
        _      => throw new InvalidOperationException(SqlServerStrings.UnknownCompression(token)),
    };

    /// <summary>The case's name, for messages.</summary>
    public sealed override string ToString() => Token;
}
