using System.Globalization;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// What PostgreSQL makes of a storage parameter's text. The catalog keeps the text as it was
/// written, <c>fillfactor=070</c>, and the server reads it by rules of its own: that one is 56.
/// </summary>
/// <remarks>
/// <para>
/// Each rule here was asked of the server, on PostgreSQL 16 and 18, and
/// <c>PgCatalogProbeLiveTests</c> asks again on every run: a number through the pages a BRIN
/// index is built with and through the bounds each parameter has, a flag through what an index
/// built with it does. A text the server takes and no rule here reads is answered with null,
/// never with a guess: the verifier then says it could not compare the parameter (issue 295).
/// </para>
/// <para>
/// A number: blanks around it and a plus sign in front are passed over, a zero in front makes
/// it octal and <c>0x</c> hexadecimal. The server also takes a fraction and an exponent, which
/// it rounds, and what else its C library reads as a number (<c>0b1010</c> on the servers that
/// were asked); none of those is read here.
/// </para>
/// <para>
/// A flag: <c>1</c>, <c>0</c>, and whatever begins one of <c>true</c>, <c>false</c>,
/// <c>yes</c>, <c>no</c>, <c>on</c> and <c>off</c> and no other of them, in any case. So
/// <c>o</c> is none, and no blank is passed over.
/// </para>
/// </remarks>
internal static class PgStorageParameters
{
    private static readonly HashSet<string> Numbers = ["fillfactor", "pages_per_range", "gin_pending_list_limit"];

    // 5.x wrote deduplicate_items=false where this package writes off.
    private static readonly HashSet<string> Flags = ["deduplicate_items", "fastupdate", "autosummarize"];

    private static readonly string[] Words = ["on", "off", "auto"];

    /// <summary>
    /// The value the server reads the text as, in the one form this package writes it in
    /// (<c>70</c>, <c>on</c>, <c>auto</c>); null where the text is none the rules here read.
    /// A parameter this package does not declare is its text: nothing declared is compared with it.
    /// </summary>
    public static string? Read(string name, string text)
        => Numbers.Contains(name) ? Number(text)?.ToString(CultureInfo.InvariantCulture)
            : Flags.Contains(name) ? Flag(text)
            : name == "buffering" ? Words.FirstOrDefault(word => string.Equals(word, text, StringComparison.OrdinalIgnoreCase))
            : text;

    /// <summary>The parameter as a difference shows it: what it is read as, and the catalog's text where that says more.</summary>
    public static string Shown(string name, string text)
        => Read(name, text) switch
        {
            null                                             => $"{name}={text} (not read)",
            var read when Numbers.Contains(name) && read != text => $"{name}={read} (written {text})",
            var read                                         => $"{name}={read}",
        };

    private static long? Number(string text)
    {
        var digits = text.Trim(' ', '\t', '\n');
        if (digits.StartsWith('+')) digits = digits[1..];

        var radix = digits switch
        {
            ['0', 'x' or 'X', ..] => 16,
            ['0', _, ..]          => 8,
            _                     => 10,
        };

        var rest = radix switch { 16 => digits[2..], 8 => digits[1..], _ => digits };
        if (rest.Length == 0) return null;

        long number = 0;
        foreach (var character in rest)
        {
            var digit = character switch
            {
                >= '0' and <= '9' => character - '0',
                >= 'a' and <= 'f' => character - 'a' + 10,
                >= 'A' and <= 'F' => character - 'A' + 10,
                _                 => radix,
            };

            // No parameter is a number as large as this: a text that long is not read, where a
            // sum that wrapped around would be a number the server never saw.
            if (digit >= radix || number > int.MaxValue) return null;
            number = number * radix + digit;
        }

        return number;
    }

    private static string? Flag(string text)
    {
        if (text is "1") return "on";
        if (text is "0") return "off";

        string[] words = ["true", "false", "yes", "no", "on", "off"];
        var begun = words.Where(word => text.Length > 0 && word.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList();

        return begun is [var word] ? word is "true" or "yes" or "on" ? "on" : "off" : null;
    }
}
