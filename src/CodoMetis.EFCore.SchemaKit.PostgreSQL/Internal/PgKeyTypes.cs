using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>A key of an index or an element of an exclusion constraint, as the declaration has it and as it was resolved.</summary>
/// <param name="Target">The property, or the expression.</param>
/// <param name="Resolved">What the resolver made of it in the table.</param>
/// <param name="NamesAClass">Whether it names its operator class.</param>
/// <param name="Collation">The collation it states, or null.</param>
internal readonly record struct PgStatedKey(KeyTarget Target, SqlFragment Resolved, bool NamesAClass, string? Collation);

/// <summary>
/// The store types PostgreSQL takes as no key of an access method, compares by <c>=</c> in no
/// exclusion constraint and has no collation for, and the generated columns it builds no index
/// over (#560).
/// </summary>
/// <remarks>
/// <para>
/// Each entry is the server's word on PostgreSQL 16 and 18, asked in a database with every
/// extension the server brings
/// (<c>Each_type_the_package_refuses_is_refused_with_every_extension_the_server_brings</c>). What
/// one of those extensions makes right is not here, since no model says whether it is installed: a
/// scalar under GIN (<c>btree_gin</c>), an <c>integer[]</c> under GiST (<c>intarray</c>), an
/// <c>ltree[]</c> there (<c>ltree</c>).
/// </para>
/// <para>
/// A type that is not here is the server's to judge: a domain, an enum, a composite type, an
/// extension's type nobody asked about, and a name with a schema or in quotes. And so is an enum
/// of the model's whose name is here, a <c>seg</c> of the consumer's own.
/// </para>
/// </remarks>
internal static partial class PgKeyTypes
{
    internal static readonly string[] Ranges = ["int4range", "int8range", "numrange", "daterange", "tsrange", "tstzrange"];
    internal static readonly string[] Multiranges = ["int4multirange", "int8multirange", "nummultirange", "datemultirange", "tsmultirange", "tstzmultirange"];

    // The types that have a collation.
    private static readonly string[] Texts = ["text", "character varying", "character", "name", "citext"];

    private static readonly string[] Scalars =
    [
        "smallint", "integer", "bigint", "numeric", "real", "double precision", "money", "boolean", "bytea", "uuid",
        "date", "time without time zone", "time with time zone", "timestamp without time zone", "timestamp with time zone", "interval",
        "json", "jsonb", "xml", "jsonpath", "inet", "cidr", "macaddr", "macaddr8", "bit", "bit varying",
        "point", "line", "lseg", "box", "path", "polygon", "circle", "tsvector", "tsquery", "oid", "xid", "xid8", "cid", "pg_lsn",
        "hstore", "ltree", "lquery", "ltxtquery", "cube", "seg",
    ];

    /// <summary>The types that are judged, and an array of each, by the name PostgreSQL gives them.</summary>
    internal static readonly FrozenSet<string> Known = Texts.Concat(Scalars).Concat(Ranges).Concat(Multiranges).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The other names PostgreSQL has for the same types, which a model may state.</summary>
    internal static readonly FrozenDictionary<string, string> Aliases = new Dictionary<string, string>
    {
        ["int2"] = "smallint",
        ["int"] = "integer",
        ["int4"] = "integer",
        ["int8"] = "bigint",
        ["decimal"] = "numeric",
        ["float4"] = "real",
        ["float8"] = "double precision",
        ["bool"] = "boolean",
        ["varchar"] = "character varying",
        ["char"] = "character",
        ["bpchar"] = "character",
        ["varbit"] = "bit varying",
        ["time"] = "time without time zone",
        ["timetz"] = "time with time zone",
        ["timestamp"] = "timestamp without time zone",
        ["timestamptz"] = "timestamp with time zone",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // The types with no operator class that is their default, for each access method.
    private static readonly FrozenDictionary<string, FrozenSet<string>> WithoutAClass = new Dictionary<string, FrozenSet<string>>
    {
        ["btree"] = Types("json", "xml", "jsonpath", "point", "line", "lseg", "box", "path", "polygon", "circle", "xid", "cid", "lquery", "ltxtquery"),
        // Not ltree: PostgreSQL 18's extension has one, and 16's has none.
        ["hash"] = Types("money", "bit", "bit varying", "json", "xml", "jsonpath", "point", "line", "lseg", "box", "path", "polygon", "circle", "tsvector", "tsquery", "lquery", "ltxtquery", "cube", "seg"),
        ["gist"] = Types("name", "json", "jsonb", "xml", "jsonpath", "line", "lseg", "path", "xid", "xid8", "cid", "pg_lsn", "lquery", "ltxtquery"),
        ["spgist"] = [.. Known.Except([.. Ranges, "text", "character varying", "citext", "inet", "cidr", "point", "box", "polygon"])],
        ["gin"] = Types([
            .. Ranges, .. Multiranges, "json", "xml", "jsonpath", "point", "line", "lseg", "box", "path", "polygon", "circle", "tsquery", "xid", "xid8", "cid", "pg_lsn",
            "ltree", "lquery", "ltxtquery", "cube", "seg"]),
        ["brin"] = Types([
            .. Multiranges, "money", "boolean", "json", "jsonb", "xml", "jsonpath", "point", "line", "lseg", "path", "polygon", "circle", "tsvector", "tsquery", "xid", "xid8", "cid",
            "hstore", "ltree", "lquery", "ltxtquery", "cube", "seg"]),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // The types with a default class under GiST and no = in its operator family, which an
    // exclusion constraint needs: 42809, and 42883 for the last two, which have no = at all.
    private static readonly FrozenSet<string> WithoutEquality = Types("citext", "hstore", "tsvector", "tsquery", "box", "circle", "point", "polygon");

    private static FrozenSet<string> Types(params string[] types) => types.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The name a store type states, by itself: without its schema, its quotes, its modifiers and the <c>[]</c> of an array, and in lower case where
    /// it stands in no quotes, as the server reads it. <c>ext.ltree</c> is <c>ltree</c>, <c>"jsonb"</c> and <c>pg_catalog.jsonb</c> are <c>jsonb</c>, and
    /// <c>public.halfvec(2)</c> is <c>halfvec</c>. Null for what is no name.
    /// </summary>
    /// <remarks>
    /// Every rule that reads what type a column is asks this one (#715, decided by the maintainer on 2026-12-27): an extension is often in a
    /// schema of its own. So a type of the consumer's own that has the name of a built-in or of an extension's type is read as that one.
    /// Whether a store type is an enum of the model's is another question, whose schema counts (<see cref="EnumOf" />).
    /// </remarks>
    internal static (string Name, bool IsArray)? BareNameOf(string storeType)
    {
        if (PgOperatorClasses.WithoutModifiers(storeType) is not { } stated) return null;

        var type = stated.TrimEnd();
        var isArray = type.EndsWith("[]", StringComparison.Ordinal);
        if (isArray) type = type[..^2].TrimEnd();
        if (QualifiedName().Match(type) is not { Success: true } named) return null;

        var (name, isPlain) = (named.Groups["name"].Value, !named.Groups["schema"].Success && type[0] != '"');
        name = name[0] == '"' ? Unquoted(name) : string.Join(' ', name.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        // The catalog's own "char" is one byte, and only the bare word is a character(1).
        return name is "char" && !isPlain ? null : (name, isArray);
    }

    // The type by PostgreSQL's own name, and whether the store type is an array of it; null where
    // the package does not know it.
    private static (string Type, bool IsArray)? Read(string storeType)
        => BareNameOf(storeType) is var (stated, isArray) && Aliases.GetValueOrDefault(stated, stated) is var name && Known.Contains(name) ? (name, isArray) : null;

    /// <summary>PostgreSQL's own name of a type, without its modifiers; null for an array and for a type the package does not know.</summary>
    internal static string? NameOf(string storeType) => Read(storeType) is (var type, false) ? type : null;

    /// <summary>The same of an array's elements, and of a type that is no array.</summary>
    internal static string? ElementOf(string storeType) => Read(storeType)?.Type;

    /// <summary>
    /// PostgreSQL's own name of a type without its modifiers, or of an array that has none, with <c>[]</c> behind it. Null for
    /// a type the package does not know, and for an array of one with modifiers.
    /// </summary>
    internal static string? NameWithArrayOf(string storeType)
        => Read(storeType) is not var (type, isArray) ? null : !isArray ? type : storeType.Contains('(') ? null : type + "[]";

    /// <summary>Whether an access method has no operator class that is a type's default, with any extension PostgreSQL brings.</summary>
    internal static bool HasNoClass(string method, string storeType) => Read(storeType) switch
    {
        null => false,
        (var type, false) => WithoutAClass[method].Contains(type),
        // An array is compared by its elements under B-tree and GIN. B-tree and hash take any and
        // fail at a row; GIN asks for the elements' comparison when the index is built (42883).
        (var type, true) => method switch
        {
            "gist"             => type is not ("integer" or "ltree"),
            "spgist" or "brin" => true,
            "gin"              => WithoutAClass["btree"].Contains(type),
            _                  => false,
        },
    };

    /// <summary>Whether an exclusion constraint cannot compare a column of a type by <c>=</c>, with any extension PostgreSQL brings.</summary>
    internal static bool HasNoEquality(string storeType)
        => HasNoClass("gist", storeType) || Read(storeType) is { } read && (read.IsArray ? read.Type is "ltree" : WithoutEquality.Contains(read.Type));

    /// <summary>Whether a type has no collation. An array has its elements'.</summary>
    internal static bool HasNoCollation(string storeType) => Read(storeType) is { } read && !Texts.Contains(read.Type);

    /// <summary>
    /// Whether a type is no text to the server's <c>||</c>, although a string of C# can be stored in it:
    /// <c>jsonb</c>, <c>xml</c>, <c>ltree</c> (#673). False for a type the package does not know, since a domain
    /// over a text is one, and for an array, which the server joins with another and with its elements.
    /// </summary>
    internal static bool IsNoText(string storeType) => Read(storeType) is (var type, false) && !Texts.Contains(type);

    /// <summary>Whether a store type is a type, also one the package does not know: <c>vector(3)</c>, <c>ext.vector</c>.</summary>
    internal static bool IsNamed(string storeType, string type) => BareNameOf(storeType) is (var name, false) && Aliases.GetValueOrDefault(name, name) == type;

    /// <summary>Whether the package knows a type, or an array of it, by a name of PostgreSQL's own.</summary>
    internal static bool IsKnown(string storeType) => Read(storeType) is not null;

    /// <summary>Whether the empty string is a value of a type that is no text: of these two it is, and of every other a string can be stored in it is none (22P02, 42601).</summary>
    internal static bool HasAnEmptyText(string storeType) => NameOf(storeType) is "xml" or "ltree";

    /// <summary>
    /// The keys of a declared index PostgreSQL does not take for their columns' types, in the
    /// context's own model: one finding for a key.
    /// </summary>
    public static IEnumerable<SchemaDiagnostic> OfAnIndex(ITable table, string description, string method, IEnumerable<PgStatedKey> keys)
        => OfKeys(table, description, keys, (key, storeType) =>
            !key.NamesAClass && HasNoClass(method, storeType) ? ($"a key of a {method} index", PgStrings.WayOutOfAKeyWithoutAClass)
            : key.Collation is { } collation && HasNoCollation(storeType) ? ($"a key with the collation '{collation}'", PgStrings.WayOutOfACollation)
            : null);

    /// <summary>
    /// The elements compared by <c>=</c> that PostgreSQL does not take for their columns' types. An
    /// element compared otherwise is a range, or came through <c>WithUncheckedOperator</c>, which
    /// leaves it to the server.
    /// </summary>
    public static IEnumerable<SchemaDiagnostic> OfAConstraint(ITable table, string description, IEnumerable<PgStatedKey> comparedByEquality)
        => OfKeys(table, description, comparedByEquality, (_, storeType) =>
            HasNoEquality(storeType) ? ("an element compared by =", PgStrings.WayOutOfAnElement) : null);

    /// <summary>
    /// Whether a store type is an enum a model declares, as <c>MapEnum</c> and
    /// <c>HasPostgresEnum</c> do: <c>mood</c>, <c>ext.mood</c>, <c>"Mood"</c>. Not an array of one.
    /// </summary>
    internal static bool IsAnEnum(IReadOnlyModel model, string storeType) => EnumOf(model, storeType) is not null;

    /// <summary>Whether a store type is stated by a name alone, in no quotes and without a schema: that is how Npgsql knows a type.</summary>
    internal static bool IsBare(string storeType) => storeType.AsSpan().IndexOfAny('"', '.') < 0;

    /// <summary>The enum a store type is that the model declares, or null.</summary>
    internal static PostgresEnum? EnumOf(IReadOnlyModel model, string storeType)
        => QualifiedName().Match(storeType.Trim()) is { Success: true } named
           && (named.Groups["schema"].Success ? Unquoted(named.Groups["schema"].Value) : null) is var schema
           && Unquoted(named.Groups["name"].Value) is var name
               ? model.GetPostgresEnums().FirstOrDefault(declared => declared.Name == name && declared.Schema == schema)
               : null;

    // As the server reads a name: in quotes as it stands, and in lower case without them.
    private static string Unquoted(string name)
        => name[0] == '"' ? name[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal) : name.ToLowerInvariant();

    [GeneratedRegex("""\A(?:(?<schema>"(?:[^"]|"")+"|[^".]+)\.)?(?<name>"(?:[^"]|"")+"|[^".]+)\z""", RegexOptions.CultureInvariant)]
    private static partial Regex QualifiedName();

    // MapEnum<Seg>("seg"): the name is the model's own, and what it names is an enum, not the
    // extension's type of that name. An array of the enum neither.
    private static bool IsAnEnum(ITable table, string storeType)
    {
        var name = storeType.Trim();
        return IsAnEnum(table.Model.Model, name.EndsWith("[]", StringComparison.Ordinal) ? name[..^2] : name);
    }

    // The type is asked of the column the key was resolved to. A member of a JSON document and an
    // expression are no column, and what the server makes of them is its to say.
    private static IEnumerable<SchemaDiagnostic> OfKeys(ITable table, string description, IEnumerable<PgStatedKey> keys, Func<PgStatedKey, string, (string Use, string WayOut)?> judge)
        => table.IsExcludedFromMigrations ? []
            : from key in keys
              where key.Target is KeyTarget.Column && key.Resolved.IsColumn
              from read in key.Resolved.Dependencies.OfType<Dependency.Column>()
              let column = table.FindColumn(read.Name.Name)
              where column is not null && !IsAnEnum(table, column.StoreType)
              let refused = judge(key, column.StoreType)
              where refused is not null
              select new ColumnTypeNotTaken(Named(table), description, ((KeyTarget.Column)key.Target).Path, column.StoreType, refused.Value.Use, refused.Value.WayOut);

    /// <summary>
    /// The generated columns that are not stored among what an index or an exclusion constraint
    /// reads, in the context's own model: one finding for a column. A column only SQL written by hand
    /// names is not known here.
    /// </summary>
    public static IEnumerable<SchemaDiagnostic> VirtualColumns(ITable table, string description, IEnumerable<Dependency> reads)
        => table.IsExcludedFromMigrations ? []
            : from name in reads.OfType<Dependency.Column>().Select(read => read.Name.Name).Distinct(StringComparer.Ordinal)
              let column = table.FindColumn(name)
              where column is { ComputedColumnSql: not null } and not { IsStored: true }
              select new VirtualColumnNotTaken(Named(table), description, PropertyOf(column), PgStrings.WayOutOfAVirtualColumn);

    // By the property's path, as a declaration names it.
    private static string PropertyOf(IColumn column)
    {
        var property = column.PropertyMappings.First().Property;
        var path = property.Name;
        for (var type = property.DeclaringType; type is IComplexType complex; type = complex.ComplexProperty.DeclaringType)
            path = $"{complex.ComplexProperty.Name}.{path}";

        return path;
    }

    /// <summary>A table as the database names it.</summary>
    public static string Named(ITable table) => table.Schema is { } schema ? $"{schema}.{table.Name}" : table.Name;
}
