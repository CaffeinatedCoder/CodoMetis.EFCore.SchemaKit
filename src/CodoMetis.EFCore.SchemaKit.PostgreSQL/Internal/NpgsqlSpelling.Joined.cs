namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

// A key that joins an array (#756, decided by the maintainer on 2026-12-27).
internal sealed partial class NpgsqlSpelling
{
    // An array takes what stands beside it as one element more, or as more of its own: "Title" || "Tags" is {title,a,b}. C# has
    // System.String[] there, so nothing says what such a key should be, and four rules about what stands where in a chain each left keys
    // that EF Core has no query for, applied without an error (#705, #727, #746).
    /// <inheritdoc />
    public override string? WhyNotJoined(IReadOnlyList<SpelledOperand> operands)
        => operands.FirstOrDefault(IsAnArray) is { Sql: { } array, StoreType: { } storeType } ? PgStrings.JoinsAnArray(array, storeType) : null;

    // By the column and never by the C# type: a list in a text or a jsonb is none, a byte[] is a bytea, and an NpgsqlRange<int>[] an
    // int4multirange. SQL written by hand has no store type, and is whatever it says.
    private static bool IsAnArray(SpelledOperand operand) => operand.StoreType is { } storeType && storeType.EndsWith("[]", StringComparison.Ordinal);

    // What stands inside Sql.Unchecked: EF Core's own text for the lambda, which is what the promise there is (#715), and no rule of this
    // package's about what the server makes of a type. The query casts what C# boxes, and has the empty text for a null only where the lambda
    // joins it to a text: "Tags" || "Nick", and "Code" || COALESCE("Nick", '') || "Tags". What the server rejects then, it rejects in the query too.
    private static string ConcatenationWithAnArray(IReadOnlyList<SpelledOperand> operands)
        => operands.Select(operand =>
        {
            var sql = operand.IsCastInTheQuery ? Text(operand with { CanBeNull = false }) : operand.Sql;
            return operand.IsCoalescedInTheQuery ? $"coalesce({sql}, '')" : sql;
        }).Aggregate((left, right) => $"({left} || {right})");
}
