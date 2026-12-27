using System.Globalization;
using System.Reflection;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// How the query translation of EF Core's SQL Server provider spells what a lambda holds,
/// character for character: an index serves only a query whose condition matches it.
/// </summary>
/// <remarks>
/// <para>
/// Each entry is held against the provider's own <c>ToQueryString()</c> for the same lambda by
/// the sweep of this package's tests, which reads these tables, and on SQL Server 2022. A
/// construct belongs in a table, not only in a method: the sweep and the analyzer read the
/// tables.
/// </para>
/// <para>
/// The second provider's probe (issue 119) measured a handful of these first. Two shapes of the
/// contract come from it: SQL Server has no boolean that is a condition, so
/// <see cref="Condition" /> compares a bit with what true or false is, and its queries do not
/// fold a substring's start.
/// </para>
/// <para>
/// A filtered index takes few of these forms: a function over a column is refused there
/// (Msg 10735). Which forms a filter takes is <see cref="SqlServerFilters" />'s to say, not this
/// class's: the spelling says how a query writes a lambda, whatever the lambda is for.
/// </para>
/// </remarks>
internal sealed partial class SqlServerSpelling : SqlSpelling
{
    /// <summary>The spelling's provider, which <see cref="DeclarationLambdaAttribute" /> names.</summary>
    public const string ProviderName = "SQL Server";

    private SqlServerSpelling() : base(ProviderName) { }

    /// <summary>The one spelling: two lambdas are one declaration only under the same instance.</summary>
    public static SqlServerSpelling Instance { get; } = new();

    /// <inheritdoc />
    public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods { get; } = new Dictionary<MethodInfo, SpelledCall>
    {
        [StringMethod(nameof(string.ToLower))] = (target, _) => $"LOWER({target})",
        [StringMethod(nameof(string.ToUpper))] = (target, _) => $"UPPER({target})",

        // Without an argument LTRIM and RTRIM take off blanks alone, where C#'s Trim() takes off
        // every white space. That is what the provider's query does with the same lambda, and an
        // index has to be the query's expression.
        [StringMethod(nameof(string.Trim))]      = (target, _) => $"LTRIM(RTRIM({target}))",
        [StringMethod(nameof(string.TrimStart))] = (target, _) => $"LTRIM({target})",
        [StringMethod(nameof(string.TrimEnd))]   = (target, _) => $"RTRIM({target})",

        [StringMethod(nameof(string.Replace), typeof(string), typeof(string))]
            = (target, arguments) => $"REPLACE({target}, {arguments[0].Sql}, {arguments[1].Sql})",

        // .NET substrings are 0-based, SQL's are 1-based, and the provider's queries write the
        // sum and do not fold it: SUBSTRING([Code], 1 + 1, 3). Without a length SQL Server has
        // no form, so the provider passes the string's own.
        [StringMethod(nameof(string.Substring), typeof(int))]
            = (target, arguments) => $"SUBSTRING({target}, {arguments[0].Sql} + 1, LEN({target}))",
        [StringMethod(nameof(string.Substring), typeof(int), typeof(int))]
            = (target, arguments) => $"SUBSTRING({target}, {arguments[0].Sql} + 1, {arguments[1].Sql})",
    };

    /// <inheritdoc />
    public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members { get; } = new Dictionary<MemberInfo, Func<string, string>>
    {
        // LEN is a bigint for a column of nvarchar(max), and C#'s Length is an int.
        [typeof(string).GetProperty(nameof(string.Length))!] = target => $"CAST(LEN({target}) AS int)",
    };

    /// <summary>
    /// The types with a literal that needs no column. A <see cref="DateTime" />, a
    /// <see cref="Guid" /> or an enum is written only where it is compared with a property, by
    /// that property's mapping.
    /// </summary>
    public override IReadOnlySet<Type> LiteralTypes { get; } = new HashSet<Type>
    {
        typeof(string), typeof(bool), typeof(char),
        typeof(int), typeof(long), typeof(short), typeof(byte),
        typeof(decimal), typeof(double), typeof(float),
    };

    /// <inheritdoc />
    public override string Literal(object value) => value switch
    {
        // A brace needs no escape: inside quotes the resolver takes nothing for a placeholder.
        string text => "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'",
        bool flag   => flag ? "CAST(1 AS bit)" : "CAST(0 AS bit)",
        char sign   => Literal(sign.ToString()),
        int number  => number.ToString(CultureInfo.InvariantCulture),

        // A number is an int to SQL Server unless it says otherwise, so every other integer type
        // says its own, as the provider's queries write one.
        long number  => $"CAST({number.ToString(CultureInfo.InvariantCulture)} AS bigint)",
        short number => $"CAST({number.ToString(CultureInfo.InvariantCulture)} AS smallint)",
        byte number  => $"CAST({number.ToString(CultureInfo.InvariantCulture)} AS tinyint)",

        // Invariant culture: a de-DE thread culture must never turn 1.5 into 1,5. A decimal keeps
        // a fraction, 5 is 5.0, so that the server reads a decimal and not an int.
        decimal number => number.ToString("0.0###########################", CultureInfo.InvariantCulture),

        // A double is written with its exponent, which is what makes it a float to the server:
        // 5.5 alone is a decimal. With seventeen digits, as the provider's mapping writes one:
        // 0.1 is 0.10000000000000001E0. A float is its shortest digits, as a real.
        double number when double.IsFinite(number) => Exponent(number.ToString("G17", CultureInfo.InvariantCulture)),
        float number when float.IsFinite(number)   => $"CAST({number.ToString("R", CultureInfo.InvariantCulture)} AS real)",

        // SQL Server has no NaN and no infinity: there is no literal to write.
        double or float => throw new NotSupportedException(SqlServerStrings.NotFinite(value)),

        _ => throw new ArgumentException($"A value of type '{value.GetType().Name}' is none of {nameof(LiteralTypes)}.", nameof(value)),
    };

    // N'abc' is an nvarchar, which ranks above a varchar and a char, and a filter takes no constant that does
    // (Msg 10611). Beside such a column the mapping writes 'abc', and so is what this class wrote (#690). A text of
    // ASCII alone: without the N any other letter is what the code page of the database has for it, 'ł' an l,
    // and a filter over other rows than its lambda is worse than a statement the server rejects.
    //
    // EF Core knows a type by its bare name alone. Beside an [nvarchar](50) it writes a text without its N, and beside a
    // [bigint] a CAST to [bigint], which is no form of a constant to SqlServerFilters. Both are written as beside the bare name (#715).
    // A bare name stays as the model has it: with BIGINT written as bigint every filter that was stored was dropped and created.
    private static string OfTheType(string storeType, string literal)
        => SqlServerStoreTypes.Read(storeType) switch
        {
            ("varchar" or "char", _) when literal.StartsWith("N'", StringComparison.Ordinal) && System.Text.Ascii.IsValid(literal) => literal[1..],
            ("nvarchar" or "nchar", _) when literal.StartsWith('\'')                                                               => "N" + literal,
            var (name, facets) when !SqlServerStoreTypes.IsBare(storeType) && literal.EndsWith($" AS {storeType})", StringComparison.Ordinal)                                => $"{literal[..^(storeType.Length + 1)]}{name}{(facets is null ? "" : $"({facets})")})",
            _                                                                                                                     => literal,
        };

    // SQL Server's + returns NULL for a NULL operand, and adds two numbers. So an operand that is
    // no string is cast to one, and one that can be null is given the empty string C# makes of
    // a null, each as the provider's queries write it: a ?? with the empty string, in the form a ??
    // has for that operand.
    /// <inheritdoc />
    public override string ConcatenationOperand(SpelledOperand operand)
    {
        var text = operand.Type == typeof(string)
            ? operand
            : operand with { Sql = $"CAST({operand.Sql} AS nvarchar(max))", Type = typeof(string), HasDefaultStoreType = true, StoreType = null, IsValue = false };
        return operand.CanBeNull ? Coalesce([text, new SpelledOperand(Literal(""), typeof(string), CanBeNull: false, HasDefaultStoreType: true)]) : text.Sql;
    }

    /// <inheritdoc />
    public override string Concatenation(string left, string right) => $"{left} + {right}";

    /// <inheritdoc />
    // The provider's queries write a ?? in two forms, and what the operands are stored as decides
    // (SqlServerQuerySqlGenerator.VisitSqlFunction). Where all have one C# type and that type's own
    // store type it is ISNULL, for a chain around the operands before it, ISNULL(ISNULL(a, b), c),
    // however the lambda groups it (#519). ISNULL has the type of its first operand, so for any
    // others it is COALESCE(a, b, c): ISNULL([Code], N'abcdef') over an nvarchar(2) is 'ab' (#535).
    public override string Coalesce(IReadOnlyList<SpelledOperand> operands)
        => operands.All(operand => operand.HasDefaultStoreType && operand.Type == operands[0].Type)
            ? operands.Select(operand => operand.Sql).Aggregate((before, operand) => $"ISNULL({before}, {operand})")
            : $"COALESCE({string.Join(", ", operands.Select(operand => operand.Sql))})";

    // SQL Server has no boolean that is a condition: a bit is compared with what true or false is.
    /// <inheritdoc />
    public override string Condition(string value, bool negated) => $"{value} = {Literal(!negated)}";

    // And a condition is no value: the bit for each case, as the provider's queries write it (#565).
    /// <inheritdoc />
    public override string Value(string condition) => $"CASE WHEN {condition} THEN {Literal(true)} ELSE {Literal(false)} END";

    /// <inheritdoc />
    public override string UnlessTrue(string comparison)
        => $"CASE WHEN {comparison} THEN CAST(0 AS bit) ELSE CAST(1 AS bit) END = CAST(1 AS bit)";

    // The provider's queries have no NOT over a comparison, and the filter of an index takes none
    // (Msg 156): !(x.Rank > 1) is [Rank] <= 1 in both (#412).
    /// <inheritdoc />
    public override bool KeepsNegation => false;

    // 5 is 5.0E0 and 5.5 is 5.5E0, as the provider's mapping writes a double; 1E+30 has its own.
    private static string Exponent(string digits)
        => digits.Contains('E', StringComparison.Ordinal) ? digits
         : digits.Contains('.', StringComparison.Ordinal) ? digits + "E0"
         :                                                  digits + ".0E0";

    private static MethodInfo StringMethod(string name, params Type[] parameters)
        => typeof(string).GetMethod(name, parameters)
        ?? throw new InvalidOperationException($"string.{name}({string.Join(", ", parameters.Select(p => p.Name))}) does not exist.");
}
