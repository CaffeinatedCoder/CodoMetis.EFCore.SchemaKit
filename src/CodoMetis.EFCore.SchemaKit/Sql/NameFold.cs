using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// The strictest reading of two names: whether they still differ once everything a collation may
/// pass over is off them. It is what <see cref="SchemaDialect.Compare" /> answers "two names" by,
/// for a provider nobody measured and for one whose database compares by a collation.
/// </summary>
/// <remarks>
/// <para>
/// Passed over: trailing blanks, case, accents, the width of a character and the kana type, a
/// soft hyphen, and an ideographic space, which is a blank. The letters of ASCII are folded by
/// the code, every other character by the table <c>Sql/Tables/NameFold.txt</c>, which is this
/// assembly's own. Not .NET's culture comparison: its tables are ICU's and move with the runtime
/// and the machine, and under invariant globalization, where <c>dotnet ef migrations add</c>
/// runs like anywhere else (issue 396 has the measurement), it compares by case alone and takes
/// an accent for another name.
/// </para>
/// <para>
/// A character the table does not have is compared as it is. Two names that differ only in such
/// a character are two here, and a database whose collation takes them for one refuses the
/// migration when it is applied. That is the cheaper way to be wrong: nothing is replaced and
/// nothing is lost.
/// </para>
/// <para>
/// The table writes a character at a time, so it cannot see what a collation makes of a
/// sequence of letters: a contraction, as Hungarian's <c>ccs</c> read as <c>cscs</c>, or an
/// expansion, as <c>ä</c> read as <c>ae</c> by a German phone-book collation (both measured on
/// SQL Server, issue 396). Such a pair is two names here, and the server refuses the second
/// when the migration is applied.
/// </para>
/// </remarks>
internal static class NameFold
{
    private const string Resource = "NameFold.txt";

    private static readonly Lazy<FrozenDictionary<char, string>> Table = new(Read);

    /// <summary>Whether the two names differ under every reading: by more than what a collation may pass over.</summary>
    /// <param name="first">One name.</param>
    /// <param name="second">The other.</param>
    public static bool Differ(string first, string second)
    {
        var one = first.AsSpan().TrimEnd(' ');
        var other = second.AsSpan().TrimEnd(' ');

        // Most names are ASCII, and for those the table is not read.
        if (Ascii.IsValid(one) && Ascii.IsValid(other)) return !Ascii.EqualsIgnoreCase(one, other);

        return !string.Equals(Fold(one), Fold(other), StringComparison.Ordinal);
    }

    /// <summary>The name, each character as the table writes it, without the blanks that then stand at its end.</summary>
    /// <param name="name">The name.</param>
    /// <remarks>
    /// The blanks are taken off after the table was read and not before: a character the table
    /// writes as a blank, an ideographic space, is a trailing blank where it ends a name.
    /// </remarks>
    public static string Fold(ReadOnlySpan<char> name)
    {
        var table = Table.Value;
        StringBuilder folded = new(name.Length);
        foreach (var character in name)
        {
            if (character < 0x80) folded.Append(char.ToLowerInvariant(character));
            else if (table.TryGetValue(character, out var written)) folded.Append(written);
            else folded.Append(character);
        }

        var length = folded.Length;
        while (length > 0 && folded[length - 1] == ' ') length--;

        return folded.ToString(0, length);
    }

    /// <summary>The table's lines: a character, and what it is written as.</summary>
    internal static IReadOnlyDictionary<char, string> Lines => Table.Value;

    private static FrozenDictionary<char, string> Read()
    {
        using var stream = typeof(NameFold).Assembly.GetManifestResourceStream(Resource)
                           ?? throw new InvalidOperationException($"The assembly lacks its resource '{Resource}'.");
        using StreamReader reader = new(stream, Encoding.UTF8);

        Dictionary<char, string> lines = [];
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;

            // Four hexadecimal digits, an equals sign, and the rest of the line, which may be empty.
            if (line.Length < 5 || line[4] != '='
                || !ushort.TryParse(line.AsSpan(0, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
                || !lines.TryAdd((char)code, line[5..]))
                throw new InvalidOperationException($"The line '{line}' of '{Resource}' is no line of the table, or a character's second one.");
        }

        return lines.ToFrozenDictionary();
    }
}
