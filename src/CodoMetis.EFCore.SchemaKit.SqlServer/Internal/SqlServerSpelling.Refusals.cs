using System.Collections;
using System.Data.SqlTypes;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

// The values a column cuts, does not reach or has no literal for (#696, #703, #704, #711). The provider's mapping writes
// what is left of such a value, or the server cuts the literal when it reads it, so the filter was true of the rows that
// hold the rest, and the lambda of none. Each is refused for every operator, which a spelling is not told.
//
// It is a list for each type, and no test whether a column gives the value back: a decimal(18,2) does not give 1.234567
// back, and the literal is the whole value there. A letter the code page of a varchar lacks is the database's to say.
internal sealed partial class SqlServerSpelling
{
    /// <inheritdoc />
    public override string ColumnLiteral(object value, string storeType, string literal)
    {
        RefuseWhatTheColumnDoesNotHold(value, storeType);

        return InTheCodePage(storeType, literal);
    }

    private static void RefuseWhatTheColumnDoesNotHold(object value, string storeType)
    {
        if (ReasonAgainst(value, storeType) is { } reason) throw new NotSupportedException(reason);
    }

    private static string? ReasonAgainst(object value, string storeType)
    {
        // The column holds it, and no literal says it: the server reads every one as 0.
        if (value is double number && number != 0 && double.IsSubnormal(number)) return SqlServerStrings.ReadAsZero(ValueText.Of(number));

        // A name in brackets or with its schema is no type EF Core knows, as an alias type is none: its literal has every digit.
        if (TypeWithDigits().Match(storeType) is not { Success: true } match) return null;
        var type = match.Groups["type"].Value.ToLowerInvariant();
        var digits = match.Groups["digits"] is { Success: true } stated ? int.Parse(stated.Value, CultureInfo.InvariantCulture) : MostDigits;

        if (type is "time" && value is TimeSpan time && (time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))) return SqlServerStrings.NoTimeOfDay(ValueText.Of(time), storeType);

        object? left = (type, value) switch
        {
            ("date", DateTime moment)                 => moment.Date,
            ("datetime", DateTime moment)             => InDateTime(moment),
            ("smalldatetime", DateTime moment)        => InSmallDateTime(moment),
            ("datetime2", DateTime moment)            => new DateTime(Saved(moment.Ticks, digits, DateTime.MaxValue.Ticks)),
            ("datetimeoffset", DateTimeOffset moment) => new DateTimeOffset(Saved(moment.Ticks, digits, DateTime.MaxValue.Ticks + Math.Min(0, moment.Offset.Ticks)), moment.Offset),
            ("time", TimeOnly clock)                  => new TimeOnly(Saved(clock.Ticks, digits, TimeOnly.MaxValue.Ticks)),
            ("time", TimeSpan clock)                  => new TimeSpan(Saved(clock.Ticks, digits, TimeOnly.MaxValue.Ticks)),
            _                                         => value,
        };
        if (left is null) return SqlServerStrings.MomentNotReached(ValueText.Of(value), storeType, type is "datetime" ? "1753-01-01T00:00:00 to 9999-12-31T23:59:59.997" : "1900-01-01T00:00:00 to 2079-06-06T23:59:00");

        return left.Equals(value) ? null : SqlServerStrings.ColumnCuts(ValueText.Of(value), storeType, ValueText.Of(left), isBelow: Comparer.DefaultInvariant.Compare(left, value) < 0);
    }

    private const int MostDigits = 7;

    // A datetime counts three hundredths of a second, and SqlDateTime, which SqlClient saves one by, is .NET's copy of it. It
    // takes DateTime.MaxValue for the type's own last moment. Null for a moment it does not reach, at either end.
    private static DateTime? InDateTime(DateTime moment)
    {
        try
        {
            return new SqlDateTime(moment).Value;
        }
        catch (Exception e) when (e is SqlTypeException or OverflowException)
        {
            return null;
        }
    }

    // SqlClient counts it in a datetime's three hundredths first, so that 29.9989 seconds are 30 and the next minute.
    private static DateTime? InSmallDateTime(DateTime moment)
    {
        if (InDateTime(moment) is not { } nearest || nearest < new DateTime(1900, 1, 1) || nearest >= new DateTime(2079, 6, 6, 23, 59, 30)) return null;
        var up = nearest.AddSeconds(30);
        return up.AddTicks(-(up.Ticks % TimeSpan.TicksPerMinute));
    }

    // What is in the column once EF Core has saved the value. SqlClient cuts it to the digits the column has, as the mapping's
    // literal does. A precision of 0 is one nobody stated to it: it sends every digit then, and the server rounds, down where
    // the next second is past the end of the type. A row SQL wrote is always rounded. Neither is the value.
    private static long Saved(long ticks, int digits, long last)
    {
        var one = 1L;
        for (var digit = digits; digit < MostDigits; digit++) one *= 10;
        var below = ticks - ticks % one;
        return digits == 0 && ticks - below >= one / 2 && below + one <= last ? below + one : below;
    }

    [GeneratedRegex(@"\A\s*(?<type>date|datetime|smalldatetime|datetime2|datetimeoffset|time)\s*(?:\(\s*(?<digits>[0-9]+)\s*\))?\s*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TypeWithDigits();
}
