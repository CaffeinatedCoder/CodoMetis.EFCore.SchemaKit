using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// Which type of SQL Server's a store type is, by any name the server has for it: <c>national character varying (50)</c>,
/// <c>[nvarchar](50)</c>, <c>sys.nvarchar(50)</c>. Every rule that reads what type a column is asks here (#715).
/// </summary>
/// <remarks>
/// A name in another schema than <c>sys</c> is an alias type, <c>dbo.Code</c>, and no type of the server's: what it is over no model says. One
/// without a schema may be an alias type too, and is then a name no rule has.
/// </remarks>
internal static partial class SqlServerStoreTypes
{
    private static readonly FrozenDictionary<string, string> Aliases = new Dictionary<string, string>
    {
        ["binary varying"] = "varbinary",
        ["char varying"] = "varchar",
        ["character varying"] = "varchar",
        ["character"] = "char",
        ["dec"] = "decimal",
        ["numeric"] = "decimal",
        ["integer"] = "int",
        ["double precision"] = "float",
        ["national char varying"] = "nvarchar",
        ["national character varying"] = "nvarchar",
        ["national character"] = "nchar",
        ["national char"] = "nchar",
        ["national text"] = "ntext",
        ["timestamp"] = "rowversion",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The server's own name of the type in lower case, and what stands in its parentheses, without blanks and in lower case; null for an alias type in a schema and for what is no name.</summary>
    public static (string Name, string? Facets)? Read(string storeType)
    {
        if (Stated().Match(storeType) is not { Success: true } stated) return null;
        if (stated.Groups["schema"] is { Success: true } schema && !string.Equals(Undelimited(schema.Value), "sys", StringComparison.OrdinalIgnoreCase)) return null;

        var name = string.Join(' ', Undelimited(stated.Groups["name"].Value).ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (Aliases.GetValueOrDefault(name, name), stated.Groups["facets"] is { Success: true } facets ? string.Concat(facets.Value.Where(character => !char.IsWhiteSpace(character))).ToLowerInvariant() : null);
    }

    /// <summary>Whether a store type is stated by a name alone, in no delimiters and without a schema: that is how EF Core knows a type.</summary>
    public static bool IsBare(string storeType) => storeType.AsSpan().IndexOfAny("[\".") < 0;

    /// <summary>The name with its facets where those are <c>max</c>, which makes another type of three.</summary>
    public static string? NameWithMax(string storeType) => Read(storeType) is var (name, facets) ? facets is "max" ? name + "(max)" : name : null;

    private static string Undelimited(string name) => name.Trim() is ['[' or '"', .. var inside, _] ? inside : name.Trim();

    [GeneratedRegex("""\A\s*(?:(?<schema>\[[^\]]+\]|"[^"]+"|\w+)\s*\.\s*)?(?<name>\[[^\]]+\]|"[^"]+"|[A-Za-z_]\w*(?:\s+[A-Za-z_]\w*)*)\s*(?:\((?<facets>[^()]*)\)\s*)?\z""", RegexOptions.CultureInvariant)]
    private static partial Regex Stated();
}
