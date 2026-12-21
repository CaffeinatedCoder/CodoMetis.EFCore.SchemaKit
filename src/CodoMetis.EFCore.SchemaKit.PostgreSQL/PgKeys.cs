using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

// A key is typed by the access method it is for. What only one method has, an order or that
// method's operator classes, is on that method's key and nowhere else, so a key with a direction
// does not go into a GIN index and a GIN operator class does not reach a B-tree key: neither
// compiles. PgKey<TEntity, TValue> is the key before that is decided, and is a key of each.
// Every key the factory hands out carries its entity type, so a key made for one entity type
// does not go into another's index (#316); the records below carry none and are what is stored.

internal static class Keys
{
    // A record's `with` goes through init and not through the constructor, so the rule is in both.
    public static KeyTarget Target(KeyTarget? target, string name) => target ?? throw new ArgumentNullException(name);

    public static string? Collation(string? collation)
        => collation is null || !string.IsNullOrWhiteSpace(collation) ? collation : throw new ArgumentException(PgStrings.CollationNeedsAName, nameof(collation));

    public static string ClassName(string name)
        => !string.IsNullOrWhiteSpace(name) ? name : throw new ArgumentException(PgStrings.OperatorClassNeedsAName, nameof(name));

    // A schema is a name of its own beside the class's or the collation's, never a part of it:
    // nothing splits a name at a dot (#212).
    public static string? Schema(string? schema, string name)
        => schema is null || !string.IsNullOrWhiteSpace(schema) ? schema : throw new ArgumentException(PgStrings.SchemaNeedsAName, name);
}

/// <summary>A key of a B-tree index: what is indexed, and in which order.</summary>
/// <param name="Target">A column or an expression.</param>
public sealed record BTreeKey(KeyTarget Target)
{
    /// <summary>A column or an expression.</summary>
    public KeyTarget Target
    {
        get;
        init => field = Keys.Target(value, nameof(Target));
    } = Keys.Target(Target, nameof(Target));

    /// <summary>Whether the key is in descending order.</summary>
    public bool Descending { get; init; }

    /// <summary>Where nulls are put, or null for where the direction puts them.</summary>
    public NullOrder? Nulls
    {
        get;
        init => field = value is null || Enum.IsDefined(value.Value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>The collation the key is compared by, or null for the column's own.</summary>
    public string? Collation
    {
        get;
        init => field = Keys.Collation(value);
    }

    /// <summary>
    /// The schema the collation is in, or null for the one the search path finds it in. Only
    /// with a <see cref="Collation" />.
    /// </summary>
    public string? CollationSchema
    {
        get;
        init => field = Keys.Schema(value, nameof(CollationSchema));
    }

    /// <summary>The operator class, or null for the default one of the key's type.</summary>
    public BTreeOpClass? OpClass { get; init; }

    /// <summary>The same key in descending order.</summary>
    public BTreeKey Desc() => this with { Descending = true };

    /// <summary>The same key with nulls before every other value.</summary>
    public BTreeKey NullsFirst() => this with { Nulls = NullOrder.First };

    /// <summary>The same key with nulls after every other value.</summary>
    public BTreeKey NullsLast() => this with { Nulls = NullOrder.Last };

    /// <summary>The same key under an operator class.</summary>
    /// <param name="opClass">The operator class.</param>
    public BTreeKey Ops(BTreeOpClass opClass) => this with { OpClass = opClass ?? throw new ArgumentNullException(nameof(opClass)) };
}

/// <summary>The key of a hash index.</summary>
/// <param name="Target">A column or an expression.</param>
public sealed record HashKey(KeyTarget Target)
{
    /// <summary>A column or an expression.</summary>
    public KeyTarget Target
    {
        get;
        init => field = Keys.Target(value, nameof(Target));
    } = Keys.Target(Target, nameof(Target));

    /// <inheritdoc cref="BTreeKey.Collation" />
    public string? Collation
    {
        get;
        init => field = Keys.Collation(value);
    }

    /// <inheritdoc cref="BTreeKey.CollationSchema" />
    public string? CollationSchema
    {
        get;
        init => field = Keys.Schema(value, nameof(CollationSchema));
    }

    /// <inheritdoc cref="BTreeKey.OpClass" />
    public HashOpClass? OpClass { get; init; }
}

/// <summary>A key of a GiST index.</summary>
/// <param name="Target">A column or an expression.</param>
public sealed record GistKey(KeyTarget Target)
{
    /// <summary>A column or an expression.</summary>
    public KeyTarget Target
    {
        get;
        init => field = Keys.Target(value, nameof(Target));
    } = Keys.Target(Target, nameof(Target));

    /// <inheritdoc cref="BTreeKey.Collation" />
    public string? Collation
    {
        get;
        init => field = Keys.Collation(value);
    }

    /// <inheritdoc cref="BTreeKey.CollationSchema" />
    public string? CollationSchema
    {
        get;
        init => field = Keys.Schema(value, nameof(CollationSchema));
    }

    /// <inheritdoc cref="BTreeKey.OpClass" />
    public GistOpClass? OpClass { get; init; }
}

/// <summary>The key of an SP-GiST index.</summary>
/// <param name="Target">A column or an expression.</param>
public sealed record SpGistKey(KeyTarget Target)
{
    /// <summary>A column or an expression.</summary>
    public KeyTarget Target
    {
        get;
        init => field = Keys.Target(value, nameof(Target));
    } = Keys.Target(Target, nameof(Target));

    /// <inheritdoc cref="BTreeKey.Collation" />
    public string? Collation
    {
        get;
        init => field = Keys.Collation(value);
    }

    /// <inheritdoc cref="BTreeKey.CollationSchema" />
    public string? CollationSchema
    {
        get;
        init => field = Keys.Schema(value, nameof(CollationSchema));
    }

    /// <inheritdoc cref="BTreeKey.OpClass" />
    public SpGistOpClass? OpClass { get; init; }
}

/// <summary>A key of a GIN index.</summary>
/// <param name="Target">A column or an expression.</param>
public sealed record GinKey(KeyTarget Target)
{
    /// <summary>A column or an expression.</summary>
    public KeyTarget Target
    {
        get;
        init => field = Keys.Target(value, nameof(Target));
    } = Keys.Target(Target, nameof(Target));

    /// <inheritdoc cref="BTreeKey.Collation" />
    public string? Collation
    {
        get;
        init => field = Keys.Collation(value);
    }

    /// <inheritdoc cref="BTreeKey.CollationSchema" />
    public string? CollationSchema
    {
        get;
        init => field = Keys.Schema(value, nameof(CollationSchema));
    }

    /// <inheritdoc cref="BTreeKey.OpClass" />
    public GinOpClass? OpClass { get; init; }
}

/// <summary>A key of a BRIN index.</summary>
/// <param name="Target">A column or an expression.</param>
public sealed record BrinKey(KeyTarget Target)
{
    /// <summary>A column or an expression.</summary>
    public KeyTarget Target
    {
        get;
        init => field = Keys.Target(value, nameof(Target));
    } = Keys.Target(Target, nameof(Target));

    /// <inheritdoc cref="BTreeKey.Collation" />
    public string? Collation
    {
        get;
        init => field = Keys.Collation(value);
    }

    /// <inheritdoc cref="BTreeKey.CollationSchema" />
    public string? CollationSchema
    {
        get;
        init => field = Keys.Schema(value, nameof(CollationSchema));
    }

    /// <inheritdoc cref="BTreeKey.OpClass" />
    public BrinOpClass? OpClass { get; init; }
}

/// <summary>A key of a B-tree index for <typeparamref name="TEntity" />, as the factory takes it.</summary>
/// <remarks>
/// Contravariant: a key made over a base type or an interface of <typeparamref name="TEntity" />
/// serves it too. The records (<see cref="BTreeKey" />) implement none of these interfaces, so a
/// key that was not made for an entity type does not reach a typed factory.
/// </remarks>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public interface IBTreeKey<in TEntity>
    where TEntity : class
{
    /// <summary>The key as it is stored.</summary>
    BTreeKey Key { get; }
}

/// <summary>The key of a hash index for <typeparamref name="TEntity" />, as the factory takes it.</summary>
/// <inheritdoc cref="IBTreeKey{TEntity}" path="/remarks" />
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public interface IHashKey<in TEntity>
    where TEntity : class
{
    /// <summary>The key as it is stored.</summary>
    HashKey Key { get; }
}

/// <summary>A key of a GiST index for <typeparamref name="TEntity" />, as the factory takes it.</summary>
/// <inheritdoc cref="IBTreeKey{TEntity}" path="/remarks" />
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public interface IGistKey<in TEntity>
    where TEntity : class
{
    /// <summary>The key as it is stored.</summary>
    GistKey Key { get; }
}

/// <summary>The key of an SP-GiST index for <typeparamref name="TEntity" />, as the factory takes it.</summary>
/// <inheritdoc cref="IBTreeKey{TEntity}" path="/remarks" />
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public interface ISpGistKey<in TEntity>
    where TEntity : class
{
    /// <summary>The key as it is stored.</summary>
    SpGistKey Key { get; }
}

/// <summary>A key of a GIN index for <typeparamref name="TEntity" />, as the factory takes it.</summary>
/// <inheritdoc cref="IBTreeKey{TEntity}" path="/remarks" />
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public interface IGinKey<in TEntity>
    where TEntity : class
{
    /// <summary>The key as it is stored.</summary>
    GinKey Key { get; }
}

/// <summary>A key of a BRIN index for <typeparamref name="TEntity" />, as the factory takes it.</summary>
/// <inheritdoc cref="IBTreeKey{TEntity}" path="/remarks" />
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public interface IBrinKey<in TEntity>
    where TEntity : class
{
    /// <summary>The key as it is stored.</summary>
    BrinKey Key { get; }
}

/// <summary>
/// A key as <see cref="PgSchema{TEntity}.Key" /> makes it: what is indexed, over which entity
/// type and with the type of its values, before anything says which access method it is for. It
/// is a key of each method; an order makes it a B-tree key, and an operator class the key of that
/// class's method.
/// </summary>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
/// <typeparam name="TValue">The type of the key's values.</typeparam>
public sealed class PgKey<TEntity, TValue>
    : IBTreeKey<TEntity>, IHashKey<TEntity>, IGistKey<TEntity>, ISpGistKey<TEntity>, IGinKey<TEntity>, IBrinKey<TEntity>
    where TEntity : class
{
    internal PgKey(KeyTarget target, string? collation = null, string? collationSchema = null)
    {
        Target = target;
        Collation = Keys.Collation(collation);
        CollationSchema = Keys.Schema(collationSchema, nameof(collationSchema));
    }

    /// <summary>A column or an expression.</summary>
    public KeyTarget Target { get; }

    /// <summary>The collation the key is compared by, or null for the column's own.</summary>
    public string? Collation { get; }

    /// <summary>The schema the collation is in, or null for the one the search path finds it in.</summary>
    public string? CollationSchema { get; }

    private BTreeKey BTree => new(Target) { Collation = Collation, CollationSchema = CollationSchema };

    BTreeKey IBTreeKey<TEntity>.Key => BTree;

    HashKey IHashKey<TEntity>.Key => new(Target) { Collation = Collation, CollationSchema = CollationSchema };

    GistKey IGistKey<TEntity>.Key => new(Target) { Collation = Collation, CollationSchema = CollationSchema };

    SpGistKey ISpGistKey<TEntity>.Key => new(Target) { Collation = Collation, CollationSchema = CollationSchema };

    GinKey IGinKey<TEntity>.Key => new(Target) { Collation = Collation, CollationSchema = CollationSchema };

    BrinKey IBrinKey<TEntity>.Key => new(Target) { Collation = Collation, CollationSchema = CollationSchema };

    /// <summary>A B-tree key in descending order. No other access method has an order.</summary>
    public BTreeKey<TEntity> Desc() => new(BTree.Desc());

    /// <summary>A B-tree key with nulls before every other value.</summary>
    public BTreeKey<TEntity> NullsFirst() => new(BTree.NullsFirst());

    /// <summary>A B-tree key with nulls after every other value.</summary>
    public BTreeKey<TEntity> NullsLast() => new(BTree.NullsLast());

    /// <summary>A B-tree key under an operator class.</summary>
    /// <param name="opClass">The operator class.</param>
    public BTreeKey<TEntity> Ops(BTreeOpClass opClass) => new(BTree.Ops(opClass));

    /// <summary>A hash key under an operator class.</summary>
    /// <param name="opClass">The operator class.</param>
    public HashKey<TEntity> Ops(HashOpClass opClass) => new(new HashKey(Target) { Collation = Collation, CollationSchema = CollationSchema, OpClass = opClass ?? throw new ArgumentNullException(nameof(opClass)) });

    /// <summary>A GiST key under an operator class.</summary>
    /// <param name="opClass">The operator class.</param>
    public GistKey<TEntity> Ops(GistOpClass opClass) => new(new GistKey(Target) { Collation = Collation, CollationSchema = CollationSchema, OpClass = opClass ?? throw new ArgumentNullException(nameof(opClass)) });

    /// <summary>An SP-GiST key under an operator class.</summary>
    /// <param name="opClass">The operator class.</param>
    public SpGistKey<TEntity> Ops(SpGistOpClass opClass) => new(new SpGistKey(Target) { Collation = Collation, CollationSchema = CollationSchema, OpClass = opClass ?? throw new ArgumentNullException(nameof(opClass)) });

    /// <summary>A GIN key under an operator class.</summary>
    /// <param name="opClass">The operator class.</param>
    public GinKey<TEntity> Ops(GinOpClass opClass) => new(new GinKey(Target) { Collation = Collation, CollationSchema = CollationSchema, OpClass = opClass ?? throw new ArgumentNullException(nameof(opClass)) });

    /// <summary>A BRIN key under an operator class.</summary>
    /// <param name="opClass">The operator class.</param>
    public BrinKey<TEntity> Ops(BrinOpClass opClass) => new(new BrinKey(Target) { Collation = Collation, CollationSchema = CollationSchema, OpClass = opClass ?? throw new ArgumentNullException(nameof(opClass)) });
}

/// <summary>A key of a B-tree index for <typeparamref name="TEntity" />, with an order or an operator class.</summary>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public sealed class BTreeKey<TEntity> : IBTreeKey<TEntity>
    where TEntity : class
{
    internal BTreeKey(BTreeKey key) => Key = key;

    /// <inheritdoc />
    public BTreeKey Key { get; }

    /// <summary>The same key in descending order.</summary>
    public BTreeKey<TEntity> Desc() => new(Key.Desc());

    /// <summary>The same key with nulls before every other value.</summary>
    public BTreeKey<TEntity> NullsFirst() => new(Key.NullsFirst());

    /// <summary>The same key with nulls after every other value.</summary>
    public BTreeKey<TEntity> NullsLast() => new(Key.NullsLast());

    /// <summary>The same key under an operator class.</summary>
    /// <param name="opClass">The operator class.</param>
    public BTreeKey<TEntity> Ops(BTreeOpClass opClass) => new(Key.Ops(opClass));
}

/// <summary>The key of a hash index for <typeparamref name="TEntity" />, with an operator class.</summary>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public sealed class HashKey<TEntity> : IHashKey<TEntity>
    where TEntity : class
{
    internal HashKey(HashKey key) => Key = key;

    /// <inheritdoc />
    public HashKey Key { get; }
}

/// <summary>A key of a GiST index for <typeparamref name="TEntity" />, with an operator class.</summary>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public sealed class GistKey<TEntity> : IGistKey<TEntity>
    where TEntity : class
{
    internal GistKey(GistKey key) => Key = key;

    /// <inheritdoc />
    public GistKey Key { get; }
}

/// <summary>The key of an SP-GiST index for <typeparamref name="TEntity" />, with an operator class.</summary>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public sealed class SpGistKey<TEntity> : ISpGistKey<TEntity>
    where TEntity : class
{
    internal SpGistKey(SpGistKey key) => Key = key;

    /// <inheritdoc />
    public SpGistKey Key { get; }
}

/// <summary>A key of a GIN index for <typeparamref name="TEntity" />, with an operator class.</summary>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public sealed class GinKey<TEntity> : IGinKey<TEntity>
    where TEntity : class
{
    internal GinKey(GinKey key) => Key = key;

    /// <inheritdoc />
    public GinKey Key { get; }
}

/// <summary>A key of a BRIN index for <typeparamref name="TEntity" />, with an operator class.</summary>
/// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
public sealed class BrinKey<TEntity> : IBrinKey<TEntity>
    where TEntity : class
{
    internal BrinKey(BrinKey key) => Key = key;

    /// <inheritdoc />
    public BrinKey Key { get; }
}

/// <summary>What a key of text has and no other key: a collation.</summary>
public static class PgKeyExtensions
{
    /// <summary>
    /// The same key compared by a collation. Only a key of text has the method: PostgreSQL
    /// refuses <c>COLLATE</c> on a type that has no collations, such as an integer.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="collation">The collation's name, such as <c>C</c> or <c>en-US-x-icu</c>.</param>
    /// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
    public static PgKey<TEntity, string> Collate<TEntity>(this PgKey<TEntity, string> key, string collation)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(collation);
        return new PgKey<TEntity, string>(key.Target, collation);
    }

    /// <summary>
    /// The same key compared by a collation in a schema of its own, which the search path need
    /// not find: <c>COLLATE schema.collation</c>. The two are two names, and a dot in either is
    /// part of that name.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="collation">The collation's name, without its schema.</param>
    /// <param name="schema">The schema the collation is in.</param>
    /// <typeparam name="TEntity">The entity type the key was made for.</typeparam>
    public static PgKey<TEntity, string> Collate<TEntity>(this PgKey<TEntity, string> key, string collation, string schema)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(collation);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        return new PgKey<TEntity, string>(key.Target, collation, schema);
    }

    /// <inheritdoc cref="Collate{TEntity}(PgKey{TEntity, string}, string)" />
    public static PgKey<TEntity, char> Collate<TEntity>(this PgKey<TEntity, char> key, string collation)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(collation);
        return new PgKey<TEntity, char>(key.Target, collation);
    }

    /// <inheritdoc cref="Collate{TEntity}(PgKey{TEntity, string}, string, string)" />
    public static PgKey<TEntity, char> Collate<TEntity>(this PgKey<TEntity, char> key, string collation, string schema)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(collation);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        return new PgKey<TEntity, char>(key.Target, collation, schema);
    }
}

// An operator class is typed by its access method. Each takes any name, for the classes an
// extension brings (pg_trgm's gin_trgm_ops); the ones named here are PostgreSQL's own. A class
// in a schema the search path does not find is named with its schema beside its name (#212):
// new GinOpClass("gin_trgm_ops") { Schema = "extensions" }.

/// <summary>An operator class of B-tree.</summary>
/// <param name="Name">The class's name.</param>
public sealed record BTreeOpClass(string Name)
{
    /// <summary>The class's name.</summary>
    public string Name
    {
        get;
        init => field = Keys.ClassName(value);
    } = Keys.ClassName(Name);

    /// <summary>
    /// The schema the class is in, or null for the one the search path finds it in: an
    /// extension's classes are in the schema it was created in.
    /// </summary>
    public string? Schema
    {
        get;
        init => field = Keys.Schema(value, nameof(Schema));
    }

    /// <summary><c>text_pattern_ops</c>: text compared character by character, for <c>LIKE 'abc%'</c> under a collation that is not <c>C</c>.</summary>
    public static BTreeOpClass TextPatternOps { get; } = new("text_pattern_ops");

    /// <summary><c>varchar_pattern_ops</c>: the same for <c>character varying</c>.</summary>
    public static BTreeOpClass VarcharPatternOps { get; } = new("varchar_pattern_ops");

    /// <summary><c>bpchar_pattern_ops</c>: the same for <c>character(n)</c>, which is the one of the three that takes it.</summary>
    public static BTreeOpClass BpcharPatternOps { get; } = new("bpchar_pattern_ops");
}

/// <summary>An operator class of hash. PostgreSQL's own are the defaults of their types, so none is named here.</summary>
/// <param name="Name">The class's name.</param>
public sealed record HashOpClass(string Name)
{
    /// <summary>The class's name.</summary>
    public string Name
    {
        get;
        init => field = Keys.ClassName(value);
    } = Keys.ClassName(Name);

    /// <summary>
    /// The schema the class is in, or null for the one the search path finds it in: an
    /// extension's classes are in the schema it was created in.
    /// </summary>
    public string? Schema
    {
        get;
        init => field = Keys.Schema(value, nameof(Schema));
    }
}

/// <summary>An operator class of GiST.</summary>
/// <param name="Name">The class's name.</param>
public sealed record GistOpClass(string Name)
{
    /// <summary>The class's name.</summary>
    public string Name
    {
        get;
        init => field = Keys.ClassName(value);
    } = Keys.ClassName(Name);

    /// <summary>
    /// The schema the class is in, or null for the one the search path finds it in: an
    /// extension's classes are in the schema it was created in.
    /// </summary>
    public string? Schema
    {
        get;
        init => field = Keys.Schema(value, nameof(Schema));
    }

    /// <summary><c>range_ops</c>, the default for a range.</summary>
    public static GistOpClass RangeOps { get; } = new("range_ops");

    /// <summary><c>multirange_ops</c>, the default for a multirange.</summary>
    public static GistOpClass MultirangeOps { get; } = new("multirange_ops");

    /// <summary><c>inet_ops</c>, which <c>inet</c> and <c>cidr</c> have and do not use by default.</summary>
    public static GistOpClass InetOps { get; } = new("inet_ops");
}

/// <summary>An operator class of SP-GiST.</summary>
/// <param name="Name">The class's name.</param>
public sealed record SpGistOpClass(string Name)
{
    /// <summary>The class's name.</summary>
    public string Name
    {
        get;
        init => field = Keys.ClassName(value);
    } = Keys.ClassName(Name);

    /// <summary>
    /// The schema the class is in, or null for the one the search path finds it in: an
    /// extension's classes are in the schema it was created in.
    /// </summary>
    public string? Schema
    {
        get;
        init => field = Keys.Schema(value, nameof(Schema));
    }

    /// <summary><c>range_ops</c>, the default for a range.</summary>
    public static SpGistOpClass RangeOps { get; } = new("range_ops");

    /// <summary><c>text_ops</c>, the default for text.</summary>
    public static SpGistOpClass TextOps { get; } = new("text_ops");

    /// <summary><c>inet_ops</c>, the default for <c>inet</c> and <c>cidr</c>.</summary>
    public static SpGistOpClass InetOps { get; } = new("inet_ops");
}

/// <summary>An operator class of GIN.</summary>
/// <param name="Name">The class's name.</param>
public sealed record GinOpClass(string Name)
{
    /// <summary>The class's name.</summary>
    public string Name
    {
        get;
        init => field = Keys.ClassName(value);
    } = Keys.ClassName(Name);

    /// <summary>
    /// The schema the class is in, or null for the one the search path finds it in: an
    /// extension's classes are in the schema it was created in.
    /// </summary>
    public string? Schema
    {
        get;
        init => field = Keys.Schema(value, nameof(Schema));
    }

    /// <summary><c>jsonb_ops</c>, the default for <c>jsonb</c>.</summary>
    public static GinOpClass JsonbOps { get; } = new("jsonb_ops");

    /// <summary><c>jsonb_path_ops</c>: smaller and faster for containment (<c>@&gt;</c>), and for nothing else.</summary>
    public static GinOpClass JsonbPathOps { get; } = new("jsonb_path_ops");

    /// <summary><c>array_ops</c>, the default for an array.</summary>
    public static GinOpClass ArrayOps { get; } = new("array_ops");

    /// <summary><c>tsvector_ops</c>, the default for <c>tsvector</c>.</summary>
    public static GinOpClass TsVectorOps { get; } = new("tsvector_ops");
}

/// <summary>An operator class of BRIN. PostgreSQL has several per type (<c>int4_minmax_ops</c>, <c>int4_bloom_ops</c>), so none is named here.</summary>
/// <param name="Name">The class's name.</param>
public sealed record BrinOpClass(string Name)
{
    /// <summary>The class's name.</summary>
    public string Name
    {
        get;
        init => field = Keys.ClassName(value);
    } = Keys.ClassName(Name);

    /// <summary>
    /// The schema the class is in, or null for the one the search path finds it in: an
    /// extension's classes are in the schema it was created in.
    /// </summary>
    public string? Schema
    {
        get;
        init => field = Keys.Schema(value, nameof(Schema));
    }
}
