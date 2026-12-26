using System.Globalization;
using System.Reflection;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// How Npgsql's query translation spells what a lambda holds, character for character: an index
/// serves only a query whose expression matches it.
/// </summary>
/// <remarks>
/// <para>
/// The tables are 5.x's translator's, with its rules unchanged; each comment that names a failure
/// records one that happened there. A stored template must come out the same, and the parity
/// sweep compares every entry with what Npgsql renders for the same lambda.
/// </para>
/// <para>
/// A construct belongs in a table, not only in a method: the sweep and the analyzer read the tables.
/// </para>
/// </remarks>
internal sealed class NpgsqlSpelling : SqlSpelling
{
    // The characters Npgsql's query translation passes for a parameterless Trim/TrimStart/TrimEnd.
    private const string TrimCharacters = "E' \\t\\n\\r'";

    /// <summary>The spelling's provider, which <see cref="DeclarationLambdaAttribute" /> names.</summary>
    public const string ProviderName = "PostgreSQL";

    private NpgsqlSpelling() : base(ProviderName) { }

    /// <summary>The one spelling: two lambdas are one declaration only under the same instance.</summary>
    public static NpgsqlSpelling Instance { get; } = new();

    /// <inheritdoc />
    public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods { get; } = new Dictionary<MethodInfo, SpelledCall>
    {
        [StringMethod(nameof(string.ToLower))] = (target, _) => $"lower({target})",
        [StringMethod(nameof(string.ToUpper))] = (target, _) => $"upper({target})",

        // Spelled as Npgsql's query translation spells them, character for character: an index
        // serves only a query whose expression matches it, and btrim(x) alone trims spaces, so a
        // unique index on it let 'Y\t' and 'Y' coexist where Trim() says equal.
        [StringMethod(nameof(string.Trim))]      = (target, _) => $"btrim({target}, {TrimCharacters})",
        [StringMethod(nameof(string.TrimStart))] = (target, _) => $"ltrim({target}, {TrimCharacters})",
        [StringMethod(nameof(string.TrimEnd))]   = (target, _) => $"rtrim({target}, {TrimCharacters})",

        [StringMethod(nameof(string.Replace), typeof(string), typeof(string))]
            = (target, arguments) => $"replace({target}, {arguments[0].Sql}, {arguments[1].Sql})",

        // .NET substrings are 0-based, SQL's are 1-based. substring, not substr: they are different
        // functions to the planner, and Npgsql's queries call substring.
        [StringMethod(nameof(string.Substring), typeof(int))]
            = (target, arguments) => $"substring({target}, {SubstringStart(arguments[0])})",
        [StringMethod(nameof(string.Substring), typeof(int), typeof(int))]
            = (target, arguments) => $"substring({target}, {SubstringStart(arguments[0])}, {arguments[1].Sql})",
    };

    /// <inheritdoc />
    public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members { get; } = new Dictionary<MemberInfo, Func<string, string>>
    {
        [typeof(string).GetProperty(nameof(string.Length))!] = target => $"length({target})",
    };

    /// <summary>
    /// The types with a spelling that needs no column: a DateTime, Guid or enum is IFormattable
    /// too, and came out as bare text that is not SQL.
    /// </summary>
    public override IReadOnlySet<Type> LiteralTypes { get; } = new HashSet<Type>
    {
        typeof(string), typeof(bool), typeof(char),
        typeof(int), typeof(long), typeof(short), typeof(byte), typeof(sbyte),
        typeof(uint), typeof(ulong), typeof(ushort), typeof(decimal), typeof(double), typeof(float),
    };

    /// <inheritdoc />
    public override string Literal(object value) => value switch
    {
        // A brace needs no escape: inside quotes the resolver takes nothing for a placeholder.
        string s => "'" + s.Replace("'", "''") + "'",
        bool b   => b ? "TRUE" : "FALSE",
        char c   => Literal(c.ToString()),
        // A float as the double it is: 0.1f is 0.10000000149011612. Its shortest digits, 0.1, are
        // read as numeric and compared with a real as double precision, which 0.1f is not (#127).
        // A float that its shortest digits hold exactly, 5.5f, is written as before.
        float f when float.IsFinite(f) => ((double)f).ToString("R", CultureInfo.InvariantCulture),
        // NaN and the infinities are no numbers to PostgreSQL's parser: bare, Infinity was read
        // as a column, which fails at apply (42703) or, beside a column of that name, reads it
        // (#339). Quoted, as EF Core's query writes them, the server takes the text for the
        // type the expression needs: coalesce("Ratio", 'Infinity').
        double d when !double.IsFinite(d) => NonFinite(d),
        float f => NonFinite(f),
        // Invariant culture: a de-DE thread culture must never turn 1.5 into '1,5'.
        IFormattable number when LiteralTypes.Contains(value.GetType())
            => number.ToString(null, CultureInfo.InvariantCulture),
        _ => throw new ArgumentException($"A value of type '{value.GetType().Name}' is none of {nameof(LiteralTypes)}.", nameof(value)),
    };

    // PostgreSQL's || returns NULL for a NULL operand. An operand that can be null is wrapped as
    // Npgsql's queries wrap it; one that is no string is cast to text first, as COALESCE needs
    // one type. So is a string in a column whose type has no empty text: coalesce("Doc", '') over a jsonb
    // is 22P02 wherever it stands, in EF Core's query too (#673).
    /// <inheritdoc />
    public override string ConcatenationOperand(SpelledOperand operand)
        => !operand.CanBeNull ? operand.Sql : CoalescesWithAnEmptyText(operand) ? $"coalesce({operand.Sql}, '')" : Text(operand);

    private static string Text(SpelledOperand operand)
        => operand.CanBeNull ? $"coalesce({operand.Sql}::text, '')" : operand.Sql.StartsWith('-') ? $"({operand.Sql})::text" : $"{operand.Sql}::text";

    /// <inheritdoc />
    public override string Concatenation(string left, string right) => $"({left} || {right})";

    // PostgreSQL's || takes a text and anything, and no two things of which neither is a text (42883). In a
    // lambda each + has a text on one side, which joining the operands from the left takes apart:
    // x.TenantId + (x.Year + x.Number) was ("TenantId" || ("Year" || "Number")) until #519, and
    // (("TenantId" || "Year") || "Number") had no operator (#656). So the first operand is made a text
    // where the second is none either, and nowhere else: behind it every || has the text on its left.
    //
    // Whether one is a text is its column's to say: a string in a jsonb or an xml is one to C# alone, and beside a
    // number the server has no operator for it (#673). What the server takes is written as it is, also where it joins
    // otherwise than C#: a key is there for EF Core's query, which has the same operator, and a condition is refused (#688).
    /// <inheritdoc />
    public override string Concatenation(IReadOnlyList<SpelledOperand> operands)
    {
        var written = operands.Select(ConcatenationOperand).ToList();
        if (!IsText(operands[0]) && !IsText(operands[1]) && !HasAnOperatorOfItsOwn(operands[0], operands[1]))
            written[0] = Text(operands[0]);

        return written.Aggregate((left, right) => Concatenation(left, right));
    }

    // By what Concatenation writes, step by step. Behind the first two there is a text on the left, and a text in front of
    // an ltree is joined to it with a dot. Of the first two an ltree is joined so with a text and with another, a jsonb is
    // merged with another, and a literal beside one is read as JSON. In front of a number both are cast, and a number in
    // front of an ltree is the server's to reject. All of the types are named, or the way out led to the next refusal.
    /// <inheritdoc />
    public override IReadOnlyList<int> JoinedAsNoText(IReadOnlyList<SpelledOperand> operands)
    {
        return Enumerable.Range(0, operands.Count).Any(IsJoinedByItsOwn)
            ? [.. Enumerable.Range(0, operands.Count).Where(i => IsStoredAs(operands[i], "ltree") || IsStoredAs(operands[i], "jsonb"))]
            : [];

        bool IsJoinedByItsOwn(int i)
        {
            var other = operands[i == 0 ? 1 : 0];
            return IsStoredAs(operands[i], "ltree") ? i > 1 || IsText(other) || IsStoredAs(other, "ltree")
                 : i < 2 && IsStoredAs(operands[i], "jsonb") && (IsStoredAs(other, "jsonb") || other.IsValue && IsAStringToCSharp(other));
        }
    }

    // Two jsonb are merged by an operator of the type's own. An ltree has one for a text in front of it too, which puts
    // a dot between them: "Total"::text || "Path" is 5.a.b, so a cast there would make of what the server rejects another
    // value than the lambda's.
    private static bool HasAnOperatorOfItsOwn(SpelledOperand first, SpelledOperand second)
        => IsStoredAs(second, "ltree") || IsStoredAs(first, "jsonb") && IsStoredAs(second, "jsonb");

    private static bool IsStoredAs(SpelledOperand operand, string type) => !IsText(operand) && IsStoredAsNoText(operand) && PgKeyTypes.NameOf(operand.StoreType!) == type;

    // Whether an operand is a text as it is written by itself: one that can be null is cast there, but for a string in a
    // column whose type has an empty text. An object is a text with a store type of its own that the lambda casts,
    // (object)x.Code over a varchar(10).
    private static bool IsText(SpelledOperand operand)
        => IsStoredAsNoText(operand) ? operand.CanBeNull && !CoalescesWithAnEmptyText(operand) : operand.CanBeNull || IsAStringToCSharp(operand);

    private static bool CoalescesWithAnEmptyText(SpelledOperand operand)
        => operand.Type == typeof(string) && (!IsStoredAsNoText(operand) || PgKeyTypes.HasAnEmptyText(operand.StoreType!));

    private static bool IsStoredAsNoText(SpelledOperand operand) => IsAStringToCSharp(operand) && operand.StoreType is { } storeType && PgKeyTypes.IsNoText(storeType);

    private static bool IsAStringToCSharp(SpelledOperand operand) => operand.Type == typeof(string) || operand.Type == typeof(char) || operand.Type == typeof(object);

    // One function for the whole chain, as Npgsql's queries write a ?? b ?? c: to the planner
    // coalesce(a, coalesce(b, c)) is another expression than COALESCE(a, b, c) (#519).
    /// <inheritdoc />
    public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => $"coalesce({string.Join(", ", operands.Select(operand => operand.Sql))})";

    // A boolean is a condition by itself.
    /// <inheritdoc />
    public override string Condition(string value, bool negated) => negated ? $"NOT ({value})" : value;

    /// <inheritdoc />
    public override string UnlessTrue(string comparison) => $"CASE WHEN {comparison} THEN FALSE ELSE TRUE END";

    private static string NonFinite(double value)
        => double.IsNaN(value) ? "'NaN'" : value > 0 ? "'Infinity'" : "'-Infinity'";

    private static MethodInfo StringMethod(string name, params Type[] parameters)
        => typeof(string).GetMethod(name, parameters)
        ?? throw new InvalidOperationException($"string.{name}({string.Join(", ", parameters.Select(p => p.Name))}) does not exist.");

    // A start known at the declaration, a literal or a captured variable, is folded as EF Core
    // folds it: substring("Code", 2), not substring("Code", (1 + 1)).
    private static string SubstringStart(SpelledArgument start)
        => start is { IsValue: true, Value: int index }
               ? (index + 1).ToString(CultureInfo.InvariantCulture)
               : $"({start.Sql} + 1)";
}
