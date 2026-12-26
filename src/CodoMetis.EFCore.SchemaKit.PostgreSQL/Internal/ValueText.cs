using System.Globalization;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>A value as a message says it: every digit it has, whatever the culture is.</summary>
internal static class ValueText
{
    public static string Of(object value) => value switch
    {
        DateTime moment       => moment.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateTimeOffset moment => moment.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
        TimeOnly time         => time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        TimeSpan time         => time.ToString("c", CultureInfo.InvariantCulture),
        string text           => $"'{text}'",
        _                     => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };
}
