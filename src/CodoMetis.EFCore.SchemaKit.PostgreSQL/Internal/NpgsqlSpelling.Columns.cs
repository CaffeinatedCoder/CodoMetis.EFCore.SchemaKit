namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

// Two columns beside each other that PostgreSQL does not compare as C# does.
internal sealed partial class NpgsqlSpelling
{
    // Beside a timestamp with time zone PostgreSQL reads one without in the time zone of the session, and a date as the midnight
    // there: a guard over x.Due > x.Closed kept a row for a client in UTC and let it go for one in New York (#731, #742). C# compares
    // the two DateTime by their ticks. Npgsql's query has no comparison of the first pair and has one of the second, which
    // answers as the guard does; both are refused, since who deletes decides whether a row goes. A ?? of the two is converted
    // alike. A date beside a timestamp without time zone is its midnight in every session. A domain over one of
    // the types is not known by its name, and is a point of the page (#758).
    /// <inheritdoc />
    public override string? WhyNotCompared(SpelledOperand left, SpelledOperand right, IReadOnlyList<SpelledOperand> others)
        => IsMoment(left, WithTimeZone) ? ReadInTheSession(left, right, others) : IsMoment(right, WithTimeZone) ? ReadInTheSession(right, left, others) : null;

    private const string WithTimeZone = "timestamp with time zone";

    private static string? ReadInTheSession(SpelledOperand withTimeZone, SpelledOperand other, IReadOnlyList<SpelledOperand> others)
        => InUtc(other) is not { } inUtc ? null
         : (IsMoment(other, "date")
               ? PgStrings.MidnightInTheSessionsTimeZone(withTimeZone.Sql, other.Sql)
               : PgStrings.ReadInTheSessionsTimeZone(withTimeZone.Sql, other.Sql))
           + PgStrings.WayOutOfTheSessionsTimeZone(
               [.. others.Select(InUtc).OfType<string>().Prepend(inUtc).Distinct()],
               [.. others.Where(operand => !IsMoment(operand, WithTimeZone) && InUtc(operand) is null).Select(operand => operand.Sql).Distinct()]);

    // A date AT TIME ZONE is made a timestamp with time zone first, by the session's: the cast to a timestamp says it is none.
    private static string? InUtc(SpelledOperand operand)
        => IsMoment(operand, "timestamp without time zone") ? $"{operand.Sql} AT TIME ZONE 'UTC'" : IsMoment(operand, "date") ? PgStrings.MidnightInUtc(operand.Sql) : null;

    private static bool IsMoment(SpelledOperand operand, string type) => (operand.StoreType ?? operand.MemberStoreType) is { } storeType && PgKeyTypes.IsNamed(storeType, type);
}
