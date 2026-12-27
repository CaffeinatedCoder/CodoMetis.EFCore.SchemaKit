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
    public override string? WhyNotCompared(SpelledOperand left, SpelledOperand right)
        => IsMoment(left, "timestamp with time zone") ? ReadInTheSession(left, right) : IsMoment(right, "timestamp with time zone") ? ReadInTheSession(right, left) : null;

    private static string? ReadInTheSession(SpelledOperand withTimeZone, SpelledOperand other)
        => IsMoment(other, "timestamp without time zone") ? PgStrings.ReadInTheSessionsTimeZone(withTimeZone.Sql, other.Sql)
         : IsMoment(other, "date")                        ? PgStrings.MidnightInTheSessionsTimeZone(withTimeZone.Sql, other.Sql)
         :                                                  null;

    private static bool IsMoment(SpelledOperand operand, string type) => (operand.StoreType ?? operand.MemberStoreType) is { } storeType && PgKeyTypes.IsNamed(storeType, type);
}
