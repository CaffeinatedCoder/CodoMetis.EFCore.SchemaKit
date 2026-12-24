using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using HnswSatellite.Internal;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;

// A satellite of the PostgreSQL package, as a package outside the repository has to write one:
// against the kernel's public contract and the PostgreSQL package's public surface, with no
// InternalsVisibleTo. It ships nowhere. What it could not say, or could say only by copying or by
// going around something, is the evidence #391 asks for; each such place is marked "Audit:".

/// <summary>
/// The operator classes pgvector 1.0.0 brings for <c>hnsw</c>, as the server lists them
/// (<c>pg_opclass</c> for the access method). None is a type's default: the server refuses an
/// <c>hnsw</c> key without one.
/// </summary>
public enum HnswOps
{
    VectorL2,
    VectorIp,
    VectorCosine,
    VectorL1,
    HalfvecL2,
    HalfvecIp,
    HalfvecCosine,
    HalfvecL1,
    SparsevecL2,
    SparsevecIp,
    SparsevecCosine,
    SparsevecL1,
    BitHamming,
    BitJaccard,
}

/// <summary>What the server calls each class, and the one type it takes.</summary>
public static class HnswOperatorClasses
{
    private static readonly Dictionary<HnswOps, (string Name, string Type)> Classes = new()
    {
        [HnswOps.VectorL2] = ("vector_l2_ops", "vector"),
        [HnswOps.VectorIp] = ("vector_ip_ops", "vector"),
        [HnswOps.VectorCosine] = ("vector_cosine_ops", "vector"),
        [HnswOps.VectorL1] = ("vector_l1_ops", "vector"),
        [HnswOps.HalfvecL2] = ("halfvec_l2_ops", "halfvec"),
        [HnswOps.HalfvecIp] = ("halfvec_ip_ops", "halfvec"),
        [HnswOps.HalfvecCosine] = ("halfvec_cosine_ops", "halfvec"),
        [HnswOps.HalfvecL1] = ("halfvec_l1_ops", "halfvec"),
        [HnswOps.SparsevecL2] = ("sparsevec_l2_ops", "sparsevec"),
        [HnswOps.SparsevecIp] = ("sparsevec_ip_ops", "sparsevec"),
        [HnswOps.SparsevecCosine] = ("sparsevec_cosine_ops", "sparsevec"),
        [HnswOps.SparsevecL1] = ("sparsevec_l1_ops", "sparsevec"),
        [HnswOps.BitHamming] = ("bit_hamming_ops", "bit"),
        [HnswOps.BitJaccard] = ("bit_jaccard_ops", "bit"),
    };

    public static IEnumerable<HnswOps> All => Classes.Keys;

    public static string Name(HnswOps ops)
        => Classes.TryGetValue(ops, out var known) ? known.Name : throw new ArgumentOutOfRangeException(nameof(ops), ops, null);

    public static HnswOps Parse(string name)
    {
        foreach (var (ops, known) in Classes)
            if (known.Name == name) return ops;
        throw new InvalidOperationException($"'{name}' is no operator class of hnsw this version knows.");
    }

    /// <summary>The type a class takes, without its modifier: <c>vector</c> for <c>vector(3)</c>.</summary>
    public static string TypeOf(HnswOps ops) => Classes[ops].Type;

    /// <summary>
    /// Whether the class takes a column of the store type. A type without a modifier is compared by
    /// its name, so <c>vector(1536)</c> is a <c>vector</c>.
    /// </summary>
    /// <remarks>
    /// Audit: the PostgreSQL package has the same check for its own methods,
    /// <c>PgOperatorClasses.Refuses</c>, which is internal; this is the rule written again for
    /// four types, as a package with an extension's method has to.
    /// </remarks>
    public static bool Takes(HnswOps ops, string storeType)
    {
        var type = storeType.Trim();
        var open = type.IndexOf('(');
        if (open >= 0) type = type[..open].TrimEnd();
        return string.Equals(type, TypeOf(ops), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// An index of pgvector's <c>hnsw</c> access method: one key, a column, with its operator class,
/// the two build parameters, and a condition. A value: compare it, keep it in a field, change it
/// with <c>with</c>.
/// </summary>
/// <remarks>
/// <para>
/// What the server takes for <c>hnsw</c> (pgvector 1.0.0 on PostgreSQL 18.7, measured for #391): one
/// key column and no more ("does not support multicolumn indexes"), an operator class always, no
/// order, no <c>INCLUDE</c>, no <c>UNIQUE</c>; <c>m</c> from 2 to 100, <c>ef_construction</c> from
/// 4 to 1000 and at least twice <c>m</c>. A condition is taken, and an expression as the key. This
/// record has no expression key: see <see cref="Key" />.
/// </para>
/// <para>
/// Stored as one annotation, <c>CodoMetis:Pgvector.Hnsw:{hash}</c>: <c>key</c> (a property's
/// path), <c>ops</c> (the class as the server names it), <c>m</c> and <c>efConstruction</c> where
/// given, <c>where</c> where there is a condition.
/// </para>
/// </remarks>
public sealed record HnswIndex : IPostgresObject, ISchemaDeclaration<HnswIndex>
{
    public HnswIndex(string key, HnswOps ops)
    {
        Key = key;
        Ops = ops;
    }

    public static string OwnerId => "Pgvector.Hnsw";

    public string Owner => OwnerId;

    public string Kind => "hnsw";

    /// <summary>The index's name, or null for <c>IX_{table}_{key}</c>, which is how EF Core names its own.</summary>
    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    /// <summary>
    /// The key: a property's path, which resolves to its column.
    /// </summary>
    /// <remarks>
    /// Audit: the server takes an expression as the key, and <c>PgIndex</c> has one
    /// (<c>KeyTarget.Template</c>). This record does not: an expression would be compared with
    /// the catalog through a shadow of the table, and <c>PgShadow</c> is internal to the
    /// PostgreSQL package. Without it a probe could say no more than "unverifiable" for such a key.
    /// </remarks>
    public string Key
    {
        get;
        init => field = string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("The key of an hnsw index is a property's path.", nameof(Key)) : value;
    }

    /// <summary>The operator class, which says which distance the index answers for.</summary>
    public HnswOps Ops
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(Ops), value, null);
    }

    /// <summary>The most connections of a node in a layer, or null for the server's default (16).</summary>
    public int? M
    {
        get;
        init => field = value is null or (>= 2 and <= 100) ? value : throw new ArgumentOutOfRangeException(nameof(M), value, "m is 2 to 100, as the server takes it.");
    }

    /// <summary>The size of the candidate list while the index is built, or null for the server's default (64).</summary>
    public int? EfConstruction
    {
        get;
        init => field = value is null or (>= 4 and <= 1000) ? value : throw new ArgumentOutOfRangeException(nameof(EfConstruction), value, "ef_construction is 4 to 1000, as the server takes it.");
    }

    /// <summary>The rows the index covers, or null for all of them.</summary>
    public Predicate? Where { get; init; }

    /// <summary>
    /// The server's own rule between the two, with whatever is stated: a default of the other is
    /// the server's, 16 for m and 64 for ef_construction. Not in <c>init</c>, where an object
    /// initializer sets one before the other; the factory asks it, and the contributor of a record that went around the factory.
    /// </summary>
    /// <returns>What is wrong, or null.</returns>
    public string? AgainstEfConstruction()
    {
        var (built, links) = (EfConstruction ?? 64, M ?? 16);
        return built < 2 * links ? $"ef_construction ({built}) must be at least twice m ({links}), as the server takes it" : null;
    }

    public void Write(SchemaJsonWriter writer)
    {
        writer.String("key", Key);
        writer.String("ops", HnswOperatorClasses.Name(Ops));
        writer.OptionalInt32("m", M);
        writer.OptionalInt32("efConstruction", EfConstruction);
        writer.OptionalTemplate("where", Where?.Template);
    }

    public static HnswIndex Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => header.Kind != "hnsw" ? throw new InvalidOperationException($"An hnsw index of kind '{header.Kind}' is no kind this version knows.") : new(reader.String("key"), HnswOperatorClasses.Parse(reader.String("ops")))
        {
            Name = header.Name,
            Epoch = header.Epoch,
            M = reader.OptionalInt32("m"),
            EfConstruction = reader.OptionalInt32("efConstruction"),
            Where = reader.OptionalTemplate("where") is { } where ? new Predicate(where) : null,
        };
}

/// <summary>What <see cref="PgSchemaHnswExtensions.Hnsw{TEntity, TValue}" /> hands to <c>DeclarePostgres</c>.</summary>
/// <param name="Declaration">The index as it is stored.</param>
/// <typeparam name="TEntity">The entity type it was made for.</typeparam>
/// <remarks>
/// Audit: <c>DeclarePostgres</c> checks a declaration made over an interface for a member the
/// entity type implements explicitly (#316), and can do so only for the PostgreSQL package's own
/// records, whose paths it knows (<c>InterfaceMembers</c>, internal). A satellite's declaration
/// made over an interface is refused (#424), so this index is declared for an entity type and
/// never over an interface several types share:
/// <c>HnswMigrationTests</c>' <c>A_key_made_over_an_interface_is_refused_by_DeclarePostgres</c>.
/// Passed through, as it was, its key was resolved by the member's name and landed on another
/// column. Nothing in the contract lets a declaration say which members it reads.
/// <c>PgDeclaration&lt;,&gt;</c> could carry this record, with <c>Map</c> and without
/// <c>AndWhere</c>: that is an extension for the package's two unions and is not offered on
/// any other kind (#387), where it compiled and threw. A condition is added to this index by
/// <c>Map</c>, or by a method the satellite writes for its own type.
/// </remarks>
public sealed record HnswDeclaration<TEntity>(HnswIndex Declaration) : IPgDeclaration<TEntity>
    where TEntity : class
{
    IPostgresObject IPgDeclaration<TEntity>.Declaration => Declaration;

    /// <summary>The same index changed, for the same entity type.</summary>
    public HnswDeclaration<TEntity> Map(Func<HnswIndex, HnswIndex> change) => new(change(Declaration));
}

/// <summary>The factory method, on the PostgreSQL package's factory: <c>DeclarePostgres(pg => [pg.Hnsw(…)])</c>.</summary>
public static class PgSchemaHnswExtensions
{
    // The provider of PgSchema.Spelling, which the marker names. An attribute's argument is a
    // constant, and the spelling's Provider is a property: HnswAnalyzerTests holds the two equal.
    internal const string Provider = "PostgreSQL";

    /// <summary>An <c>hnsw</c> index on a property, with the class of the distance it answers for.</summary>
    /// <remarks>
    /// The key and the condition carry the satellite's own <c>DeclarationLambdaAttribute</c>, in a
    /// namespace that is not SchemaKit's, which the analyzer takes by its name (#426): what the
    /// translator refuses in either is reported where it is compiled
    /// (<c>HnswAnalyzerTests</c>), as on the PostgreSQL package's own factory methods. The key's
    /// marker states the role <c>Path</c> (#409), so a key that is more than one property, which
    /// this method refuses, is reported there too.
    /// </remarks>
    public static HnswDeclaration<TEntity> Hnsw<TEntity, TValue>(
        this PgSchema<TEntity> pg,
        [DeclarationLambda(Provider, Role = DeclarationLambdaAttribute.Path)] Expression<Func<TEntity, TValue>> key,
        HnswOps ops,
        int? m = null,
        int? efConstruction = null,
        [DeclarationLambda(Provider)] Expression<Func<TEntity, bool>>? where = null,
        string? name = null)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(key);

        // The kernel's walk from a lambda to a path, with the PostgreSQL package's spelling, which
        // is public for this (PgSchema.Spelling).
        var path = KeyTarget.Of(key, PgSchema.Spelling) is KeyTarget.Column column
            ? column.Path
            : throw new ArgumentException($"The key of an hnsw index here is a property, and '{key}' is more than one.", nameof(key));

        var index = new HnswIndex(path, ops)
        {
            Name = name,
            M = m,
            EfConstruction = efConstruction,
            Where = where is null ? null : PgSchema.Where(where).Predicate,
        };
        if (index.AgainstEfConstruction() is { } against)
            throw new ArgumentOutOfRangeException(nameof(efConstruction), efConstruction, against + ".");
        return new HnswDeclaration<TEntity>(index);
    }
}
