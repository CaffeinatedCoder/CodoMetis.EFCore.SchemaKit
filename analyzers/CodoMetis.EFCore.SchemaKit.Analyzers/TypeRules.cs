using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// The rules of the kernel's <c>Conversions</c>, over type symbols. The table they read is
/// <c>Conversions.SilentConversions</c> itself, as the text the kernel's tests write from it
/// (<c>Tables/SilentConversions.txt</c>), so the two cannot hold different pairs.
/// </summary>
internal static class TypeRules
{
    /// <summary>The pairs of <c>Conversions.SilentConversions</c>, by the types' full names.</summary>
    public static IReadOnlyCollection<(string From, string To)> SilentConversions { get; } = Read("SilentConversions.txt")
        .Select(line => line.Split(' '))
        .Select(pair => (pair[0], pair[1]))
        .ToList();

    /// <summary>The pairs of <c>Conversions.ExactWidenings</c>, by the types' full names.</summary>
    public static IReadOnlyCollection<(string From, string To)> ExactWidenings { get; } = Read("ExactWidenings.txt")
        .Select(line => line.Split(' '))
        .Select(pair => (pair[0], pair[1]))
        .ToList();

    private static readonly HashSet<(string, string)> Exact = new(ExactWidenings);

    private static readonly HashSet<(string, string)> Silent = new(SilentConversions);

    private static readonly HashSet<string> Integers =
    [
        "System.SByte", "System.Byte", "System.Int16", "System.UInt16", "System.Int32", "System.UInt32", "System.Int64", "System.UInt64",
    ];

    /// <summary>The lines of a table, without its comments.</summary>
    internal static IEnumerable<string> Read(string table)
    {
        using var stream = typeof(TypeRules).Assembly.GetManifestResourceStream(table)
                           ?? throw new InvalidOperationException($"The analyzer has no table {table}.");
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#')
                lines.Add(line);

        return lines;
    }

    public static bool IsNullable(ITypeSymbol? type)
        => type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

    /// <summary>A type parameter, or a <c>Nullable&lt;T&gt;</c> of one: what it is, only the lambda's own run says.</summary>
    public static bool IsTypeParameter(ITypeSymbol type)
        => Underlying(type).TypeKind == TypeKind.TypeParameter;

    public static ITypeSymbol Underlying(ITypeSymbol type)
        => IsNullable(type) ? ((INamedTypeSymbol)type).TypeArguments[0] : type;

    /// <summary>The translator's <c>IsScalar</c>: a type no member of which is a property the model maps.</summary>
    public static bool IsScalar(ITypeSymbol type)
    {
        type = Underlying(type);
        if (type.TypeKind is TypeKind.Enum or TypeKind.Array)
            return true;

        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean: case SpecialType.System_Char: case SpecialType.System_SByte: case SpecialType.System_Byte:
            case SpecialType.System_Int16: case SpecialType.System_UInt16: case SpecialType.System_Int32: case SpecialType.System_UInt32:
            case SpecialType.System_Int64: case SpecialType.System_UInt64: case SpecialType.System_Single: case SpecialType.System_Double:
            case SpecialType.System_IntPtr: case SpecialType.System_UIntPtr: case SpecialType.System_String: case SpecialType.System_Decimal:
            case SpecialType.System_DateTime:
                return true;
        }

        return Name(type) is "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" or "System.Guid";
    }

    public static bool IsCharacter(ITypeSymbol type) => Underlying(type).SpecialType == SpecialType.System_Char;

    public static bool IsInteger(ITypeSymbol type) => Integers.Contains(Name(Underlying(type)));

    public static bool IsNumber(ITypeSymbol type)
        => IsInteger(type) || Underlying(type).SpecialType is SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal;

    /// <summary><c>Conversions.Kind</c>: what a value is to a database, for the types every one of them keeps apart.</summary>
    public static string? Kind(ITypeSymbol type)
    {
        type = Underlying(type);
        if (type.TypeKind is TypeKind.Enum or TypeKind.TypeParameter)
            return null;

        return IsNumber(type) ? "number" : Name(type) switch
        {
            "System.String" or "System.Char"                                  => "text",
            "System.Boolean"                                                  => "bool",
            "System.Guid"                                                     => "Guid",
            "System.DateTime" or "System.DateTimeOffset" or "System.DateOnly" => "date",
            "System.TimeOnly"                                                 => "time",
            "System.TimeSpan"                                                 => "duration",
            _                                                                 => null,
        };
    }

    /// <summary><c>Conversions.IsToAnInterface</c>: an interface, <c>ValueType</c> and <c>Enum</c>, which a value is put into a box for.</summary>
    public static bool IsAnInterface(ITypeSymbol type)
        => type.TypeKind == TypeKind.Interface || type.SpecialType is SpecialType.System_ValueType or SpecialType.System_Enum;

    public static bool IsEnum(ITypeSymbol? type)
        => type is not null && Underlying(type).TypeKind == TypeKind.Enum;

    /// <summary>The translator's <c>TextCheck</c>: a type whose text a database makes as C# does, a string itself, an integer, a Guid and a char.</summary>
    public static bool IsWrittenAsCSharpWritesIt(ITypeSymbol type)
    {
        type = Underlying(type);
        return type.TypeKind != TypeKind.Enum && (Integers.Contains(Name(type)) || Name(type) is "System.String" or "System.Char" or "System.Guid");
    }

    // As Type.FullName writes it, which the table holds: System.Int16, never the keyword short.
    public static string FullName(ITypeSymbol type) => Name(type);

    private static string Name(ITypeSymbol type)
        => type.ContainingNamespace is { IsGlobalNamespace: false } ns ? $"{ns.ToDisplayString()}.{type.MetadataName}" : type.MetadataName;

    /// <summary><c>Conversions.IsSilentConversion</c>: to the type itself or its nullable, to a type the source already is, or a pair of the table.</summary>
    public static bool IsSilentConversion(ITypeSymbol from, ITypeSymbol to, Compilation compilation)
    {
        var source = Underlying(from);
        var target = Underlying(to);

        return SymbolEqualityComparer.Default.Equals(source, target)
               || IsA(from, to, compilation) || IsA(source, target, compilation)
               || Silent.Contains((Name(source), Name(target)));
    }

    /// <summary><c>Conversions.IsKeptByCoalesce</c>.</summary>
    public static bool IsKeptByCoalesce(ITypeSymbol from, ITypeSymbol to, Compilation compilation)
        => IsSilentConversion(from, to, compilation) || Exact.Contains((Name(Underlying(from)), Name(Underlying(to))));

    // Type.IsAssignableFrom: the same type, a base class, an interface, object; not a numeric or a
    // user-defined conversion.
    public static bool IsA(ITypeSymbol from, ITypeSymbol to, Compilation compilation)
    {
        var conversion = ((Microsoft.CodeAnalysis.CSharp.CSharpCompilation)compilation).ClassifyConversion(from, to);
        return conversion.IsIdentity || (conversion.IsImplicit && (conversion.IsReference || conversion.IsBoxing));
    }

    /// <summary><c>Conversions.KeepsEnum</c>.</summary>
    public static bool KeepsEnum(ITypeSymbol from, ITypeSymbol to)
    {
        var source = Underlying(from);
        var target = Underlying(to);
        if (SymbolEqualityComparer.Default.Equals(source, target))
            return true;

        var number = source is INamedTypeSymbol { EnumUnderlyingType: { } underlying } ? underlying : source;
        return SymbolEqualityComparer.Default.Equals(number, target) || Silent.Contains((Name(number), Name(target)));
    }

    /// <summary>Whether a constant is a number.</summary>
    public static bool IsNumber(object value) => Integers.Contains(value.GetType().FullName!) || value is float or double or decimal;

    /// <summary><c>Conversions.CharOf</c>: whether a number is the code of a char.</summary>
    public static bool IsACharacter(object number)
    {
        try
        {
            var code = Convert.ToDecimal(number, System.Globalization.CultureInfo.InvariantCulture);
            return code is >= char.MinValue and <= char.MaxValue && decimal.Truncate(code) == code;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary><c>Conversions.IsWhole</c>: whether a number is one an integer can be.</summary>
    public static bool IsWhole(object number) => number switch
    {
        decimal exact => decimal.Truncate(exact) == exact,
        double wide   => !double.IsNaN(wide) && !double.IsInfinity(wide) && Math.Truncate(wide) == wide,
        float narrow  => !float.IsNaN(narrow) && !float.IsInfinity(narrow) && Math.Truncate((double)narrow) == narrow,
        _             => true,
    };

    /// <summary><c>Conversions.IsWrittenAsAnInteger</c>: 5 and 5.0, and no decimal.</summary>
    public static bool IsWrittenAsAnInteger(object value) => value is not decimal && IsNumber(value) && IsWhole(value);

    /// <summary>
    /// <c>Conversions.EnumHolds</c>: anything that is no integer, or an integer within the range of
    /// the enum's underlying type. A constant of the enum itself is its number to Roslyn, and one of
    /// that type.
    /// </summary>
    public static bool EnumHolds(ITypeSymbol underlying, object value)
    {
        if (!Integers.Contains(value.GetType().FullName!))
            return true;

        var number = value is ulong unsigned ? (decimal)unsigned : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
        var (min, max) = underlying.SpecialType switch
        {
            SpecialType.System_SByte  => ((decimal)sbyte.MinValue, (decimal)sbyte.MaxValue),
            SpecialType.System_Byte   => (byte.MinValue, byte.MaxValue),
            SpecialType.System_Int16  => (short.MinValue, short.MaxValue),
            SpecialType.System_UInt16 => (ushort.MinValue, ushort.MaxValue),
            SpecialType.System_Int32  => (int.MinValue, int.MaxValue),
            SpecialType.System_UInt32 => (uint.MinValue, uint.MaxValue),
            SpecialType.System_Int64  => (long.MinValue, long.MaxValue),
            _                         => (ulong.MinValue, (decimal)ulong.MaxValue),
        };

        return number >= min && number <= max;
    }
}
