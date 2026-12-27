using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

// The values a column cuts, cannot hold or takes for another one (#696, #700, #686). The mapping writes what is left of
// such a value, or the server cuts the literal when it reads it, so the condition was true of the rows that hold the
// rest, and the lambda of none. Each is refused for every operator, which a spelling is not told.
//
// It is a list for each type, and no test whether a column gives the value back: a numeric(10,2) does not give 1.234567
// back, and the literal is the whole value there, as a longer text is beside a varchar(5). Those conditions are C#'s.
internal sealed partial class NpgsqlSpelling
{
    private const decimal LeastMoney = -92233720368547758.08m;
    private const decimal MostMoney = 92233720368547758.07m;

    // What the server keeps of a name, in bytes: it cuts the rest off without an error.
    private const int NameLength = 63;

    private static void RefuseWhatTheColumnDoesNotHold(object value, string storeType, string literal)
    {
        // Of an array its elements' type, since the server compares those.
        var type = PgKeyTypes.ElementOf(storeType);
        foreach (var part in PartsOf(value))
            if (ReasonAgainst(part, type, storeType, literal, isTheValue: ReferenceEquals(part, value)) is { } reason)
                throw new NotSupportedException(reason);
    }

    private static string? ReasonAgainst(object part, string? type, string storeType, string literal, bool isTheValue)
    {
        switch (part)
        {
            // A domain of time has an interval beside it, which holds every TimeSpan.
            case TimeSpan time when Time().IsMatch(literal) && (time < TimeSpan.Zero || time > EndOfDay):
                return PgStrings.NoTimeOfDay(time, storeType);

            // Npgsql reads a time out of the column as one of the second day there is, so that an offset leaves it a day.
            case DateTimeOffset moment when type is "time with time zone" && moment.Date != ReadAsOf:
                return PgStrings.TimeOfAnotherDay(ValueText.Of(moment), storeType, ValueText.Of(new DateTimeOffset(ReadAsOf.AddTicks(Microseconds(moment.TimeOfDay.Ticks)), moment.Offset)));

            case decimal amount when type is "money" && Cents(amount) is < LeastMoney or > MostMoney:
                return PgStrings.NoAmountOfMoney(ValueText.Of(amount), storeType);

            // The text is a value of the lambda's as the mapping wrote it, so it can stand in the SQL a consumer writes.
            case NpgsqlCircle or NpgsqlBox:
                return PgStrings.EqualByTheirArea(part is NpgsqlCircle ? "circles" : "boxes", isTheValue ? literal : null);

            case NpgsqlPath:
                return PgStrings.EqualByTheNumberOfPoints;
        }

        // A timestamp(3) rounds what is saved to it, and its literal is compared with every microsecond it has.
        var keepsFewer = part is not (string or decimal) && FewerThanMicroseconds().IsMatch(storeType);
        if (IsWrittenAsInfinity(part, literal) || LeftOf(part, type, keepsFewer) is not { } left || left.Equals(part)) return null;

        // A name has no order in C#, and an element or a bound none of its own.
        bool? isBelow = isTheValue && part is not string ? Comparer.DefaultInvariant.Compare(left, part) < 0 : null;
        return PgStrings.ColumnCuts(ValueText.Of(part), storeType, ValueText.Of(left), isBelow, keepsFewer);
    }

    // What the column holds of a value once Npgsql has saved it, or its literal; null for a type that cuts none.
    // PostgreSQL's types of time keep microseconds.
    private static object? LeftOf(object part, string? type, bool ofTheLiteral) => part switch
    {
        DateTime moment when type is "date" or "daterange" or "datemultirange" => moment.Date,

        DateTime moment       => new DateTime(ofTheLiteral ? Microseconds(moment.Ticks) : moment.Ticks - SinceTheEpoch(moment.Ticks), moment.Kind),
        DateTimeOffset moment => moment.AddTicks(ofTheLiteral || type is "time with time zone" ? -(moment.Ticks % TimeSpan.TicksPerMicrosecond) : -SinceTheEpoch(moment.UtcTicks)),
        TimeOnly time         => new TimeOnly(Microseconds(time.Ticks)),
        TimeSpan time         => new TimeSpan(Microseconds(time.Ticks)),
        decimal amount        => type is "money" ? Cents(amount) : null,
        string text           => type is "name" ? FirstBytes(text, NameLength) : null,
        _                     => null,
    };

    private static readonly DateTime ReadAsOf = new(1, 1, 2);

    private static long Microseconds(long ticks) => ticks - ticks % TimeSpan.TicksPerMicrosecond;

    // Npgsql sends a moment as the microseconds since 2000 and cuts toward that, so that one before it becomes a later one.
    private static long SinceTheEpoch(long ticks) => (ticks - Epoch.Ticks) % TimeSpan.TicksPerMicrosecond;

    private static readonly DateTime Epoch = new(2000, 1, 1);

    [GeneratedRegex(@"\(\s*[0-5]\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex FewerThanMicroseconds();

    private static decimal Cents(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    // The server never cuts a character in two.
    private static string FirstBytes(string text, int limit)
    {
        var (length, at) = (0, 0);
        foreach (var rune in text.EnumerateRunes())
        {
            if ((length += rune.Utf8SequenceLength) > limit) return text[..at];
            at += rune.Utf16SequenceLength;
        }

        return text;
    }

    // The first and the last moment there is are the two ends of PostgreSQL's types, and come back as they went, unless
    // Npgsql's switch for it is off: then they are moments like any other.
    private static bool IsWrittenAsInfinity(object part, string literal)
        => (part is DateTime moment && (moment == DateTime.MinValue || moment == DateTime.MaxValue)
            || part is DateTimeOffset zoned && (zoned == DateTimeOffset.MinValue || zoned == DateTimeOffset.MaxValue))
           && literal.Contains("infinity", StringComparison.Ordinal);

    // The elements of an array and the bounds of a range, which the column cuts one by one. A shape is made of points, and is one value.
    private static IEnumerable<object> PartsOf(object value) => value switch
    {
        string or NpgsqlPath or NpgsqlPolygon => [value],
        NpgsqlRange<DateTime> range           => BoundsOf(range),
        NpgsqlRange<DateTimeOffset> range     => BoundsOf(range),
        NpgsqlRange<TimeSpan> range           => BoundsOf(range),
        NpgsqlRange<TimeOnly> range           => BoundsOf(range),
        IEnumerable several                   => several.OfType<object>().SelectMany(PartsOf),
        _                                     => [value],
    };

    private static IEnumerable<object> BoundsOf<T>(NpgsqlRange<T> range) where T : struct
    {
        if (range.IsEmpty) yield break;
        if (!range.LowerBoundInfinite) yield return range.LowerBound;
        if (!range.UpperBoundInfinite) yield return range.UpperBound;
    }
}
