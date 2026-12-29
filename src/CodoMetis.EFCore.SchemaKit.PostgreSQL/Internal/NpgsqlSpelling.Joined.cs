namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

// A key that joins an array (#756, decided by the maintainer on 2026-12-27), and one with a group EF Core's query takes as one operand (#782).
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

    // EF Core's own text for the lambda. A key that joins an array has it inside Sql.Unchecked, which is what the promise there is (#715), and no rule
    // of this package's about what the server makes of a type; and one with a group the query takes as one operand has it throughout, since with the
    // rules for its other operands it served no query: beside a group "NData" is COALESCE("NData", '') (#782). The query casts what C# boxes, and has the
    // empty text for a null only where the lambda joins it to a text: "Tags" || "Nick", and "Code" || COALESCE("Nick", '') || "Tags". What the server
    // rejects then, it rejects in the query too.
    private static string AsTheQueryHasIt(IReadOnlyList<SpelledOperand> operands)
        => operands.Select(operand =>
        {
            var sql = operand.Group is { } group ? AsTheQueryHasIt(group) : operand.IsCastInTheQuery ? Text(operand with { CanBeNull = false }) : operand.Sql;
            return operand.IsCoalescedInTheQuery ? $"coalesce({sql}, '')" : sql;
        }).Aggregate((left, right) => $"({left} || {right})");

    // One the server rejects for the types it joins is served by no key, and such a key is written as any other: coalesce("MaybeDoc", '') is no jsonb,
    // and a bytea is not joined to one.
    /// <inheritdoc />
    public override string? ConcatenationWithGroups(IReadOnlyList<SpelledOperand> operands)
        => operands.Select(InTheQuery).Aggregate(JoinInTheQuery) is null ? null : AsTheQueryHasIt(operands);

    private const string AText = "text", AnyText = "a literal", WithoutItsOwn = "";

    // What an operand is to the server as EF Core's query writes it: a text, a literal, the type with a || of its own, or one without. Null for
    // one that is rejected, the empty text beside a type it is no value of (22P02), and for one nobody knows, a domain: over a jsonb it is no value for ''
    // and joins no bytea, and over an ltree the rows say whether the server takes the key.
    private static string? InTheQuery(SpelledOperand operand)
    {
        if (operand.Group is { } group)
            return group.Select(InTheQuery).Aggregate(JoinInTheQuery) is AText ? AText : null;
        if (operand.IsCastInTheQuery)
            return AText;
        if (operand.IsValue)
            return AnyText;

        var (type, storeType) = (TypeWithItsOwn(operand), operand.StoreType);
        if (type is null && storeType is not null && !PgKeyTypes.IsKnown(storeType))
            return null;

        // It takes the text of the group in with a dot, and a bytea's or a jsonb's is no label of one: whether the server takes the key is the rows' to say.
        if (type is "ltree")
            return null;

        var isNoText = type is not null || !IsAStringToCSharp(operand) || IsNoText(operand);
        if (isNoText && operand.IsCoalescedInTheQuery && !(type is "bytea" or "bit" or "bit varying" or "tsvector" or "tsquery" or "hstore" || storeType is not null && PgKeyTypes.NameOf(storeType) is "xml"))
            return null;

        return type ?? (isNoText ? WithoutItsOwn : AText);
    }

    // What a || makes of two, and null where the server has none for them (42883).
    private static string? JoinInTheQuery(string? left, string? right)
        => (left, right) switch
        {
            (null, _) or (_, null)                                          => null,
            (AText, _) or (_, AText)                                        => AText,
            (AnyText, AnyText or WithoutItsOwn) or (WithoutItsOwn, AnyText) => AText,
            (AnyText, _)                                                    => right,
            (_, AnyText)                                                    => left,
            _                                                               => left == right && left is not WithoutItsOwn ? left : null,
        };
}
