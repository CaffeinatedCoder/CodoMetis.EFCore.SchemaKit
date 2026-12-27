namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

// Two columns beside each other that PostgreSQL does not compare as C# does.
internal sealed partial class NpgsqlSpelling
{
    // Beside a timestamp with time zone PostgreSQL reads one without in the time zone of the session: a guard over x.Due > x.Closed
    // kept a row for a client in UTC and let it go for one in New York (#731). C# compares the two DateTime by their
    // ticks, and Npgsql's query has no such comparison. A ?? of the two is converted alike. A date beside a timestamp with time
    // zone is read so as well, and the query has that one, so it is no refusal. A domain over one of the two is
    // not known by its name.
    /// <inheritdoc />
    public override string? WhyNotCompared(SpelledOperand left, SpelledOperand right)
        => IsMoment(left, "timestamp with time zone") && IsMoment(right, "timestamp without time zone") ? PgStrings.ReadInTheSessionsTimeZone(left.Sql, right.Sql)
         : IsMoment(right, "timestamp with time zone") && IsMoment(left, "timestamp without time zone") ? PgStrings.ReadInTheSessionsTimeZone(right.Sql, left.Sql)
         :                                                                                               null;

    private static bool IsMoment(SpelledOperand operand, string type) => (operand.StoreType ?? operand.MemberStoreType) is { } storeType && PgKeyTypes.IsNamed(storeType, type);
}
