using System.Collections.Frozen;

namespace CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

/// <summary>
/// A type as C# writes it where nothing is in scope and whatever is: <c>global::Shop.Note&lt;int&gt;</c>.
/// Without <c>global::</c> a namespace or a class nearer to the place would answer for the first part
/// of the name, and the line would not compile, or name another class (#680).
/// </summary>
/// <remarks>
/// Not EF Core's name of the type, which is C#'s for most: that one has a plus in front of a nested
/// class, a dot in front of a generic one in no namespace, and no <c>@</c> in front of a reserved word.
/// </remarks>
internal static class CSharpTypeName
{
    private static readonly FrozenDictionary<Type, string> Keywords = new Dictionary<Type, string>
    {
        [typeof(bool)] = "bool", [typeof(byte)] = "byte", [typeof(sbyte)] = "sbyte", [typeof(char)] = "char", [typeof(decimal)] = "decimal",
        [typeof(double)] = "double", [typeof(float)] = "float", [typeof(int)] = "int", [typeof(uint)] = "uint", [typeof(long)] = "long",
        [typeof(ulong)] = "ulong", [typeof(short)] = "short", [typeof(ushort)] = "ushort", [typeof(string)] = "string", [typeof(object)] = "object",
    }.ToFrozenDictionary();

    /// <summary>C#'s reserved words, which are a name with an <c>@</c> in front alone. A contextual one, such as <c>record</c>, is a name behind a dot.</summary>
    internal static readonly FrozenSet<string> Reserved = (
        "abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event " +
        "explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null " +
        "object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string " +
        "struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while")
        .Split(' ').ToFrozenSet(StringComparer.Ordinal);

    public static string Of(Type type)
    {
        if (Keywords.TryGetValue(type, out var keyword)) return keyword;
        if (Nullable.GetUnderlyingType(type) is { } value) return $"{Of(value)}?";
        if (!type.IsArray) return Named(type, type.GetGenericArguments());

        // An array of arrays has its own rank first: int[][,] is an array of int[,].
        var ranks = "";
        for (; type.IsArray; type = type.GetElementType()!) ranks += $"[{new string(',', type.GetArrayRank() - 1)}]";
        return Of(type) + ranks;
    }

    // A nested class has the arguments of the ones around it ahead of its own.
    private static string Named(Type type, Type[] arguments)
    {
        var around = type.DeclaringType?.GetGenericArguments().Length ?? 0;
        var scope = type.DeclaringType is { } outer ? Named(outer, arguments[..around]) + "."
            : type.Namespace is { } space ? $"global::{string.Join('.', space.Split('.').Select(Identifier))}."
            : "global::";
        var own = arguments.Length == around ? "" : $"<{string.Join(", ", arguments[around..].Select(Of))}>";
        return scope + Identifier(type.Name.Split('`')[0]) + own;
    }

    private static string Identifier(string name) => Reserved.Contains(name) ? $"@{name}" : name;
}
