using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using NpgsqlTypes;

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
internal sealed partial class NpgsqlSpelling : SqlSpelling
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

    // Npgsql writes the sign of a negative interval ahead of its days alone, INTERVAL '-1 02:03:04' for minus
    // (one day, 02:03:04), and PostgreSQL adds the hours: 79016 seconds back, and not 93784 (#665). Only under
    // IntervalStyle sql_standard is a sign in front the whole interval's, unless another field has one of
    // its own, so the text with two signs is one interval under every style. An interval of less than a
    // day has one field, and one of whole days nothing to add: both are left as EF Core's query has
    // them. The literal's own keyword says that it is an interval, and neither the store type, which is the
    // domain's name over a domain, nor the value's type, which is NodaTime's Duration to its plugin. No
    // text can hold it: its quotes are doubled. The bounds of a range have no keyword, and the value says
    // what they are.
    //
    // A negative amount beside a money column is -5.5::money, which PostgreSQL reads as minus (5.5::money) and
    // has no operator for (42883, #687). No other literal of Npgsql's has a sign ahead of a cast, and what has
    // no quote in it is no text: asked by the store type, a text in a domain named money_note was changed.
    //
    // A TimeSpan beside a time column is TIME 'hh:mm:ss', without its sign and its days (#686). Over a domain of
    // time it is an interval, which PostgreSQL compares with the time as C# does.
    /// <inheritdoc />
    public override string ColumnLiteral(object value, string storeType, string literal)
    {
        if ((InTheColumnsType(value, storeType, literal) ?? EachInTheColumnsType(value, storeType, literal)) is { } own) return own;

        literal = SignOnTheDaysAlone().Replace(literal, "INTERVAL '-$1 days -$2'");
        return value is NpgsqlRange<TimeSpan> ? SignOnTheDaysOfABound().Replace(literal, "\"-$1 days -$2\"")
             : literal.Contains('\'') ? TimeOfDay(value, storeType, literal)
             : SignAheadOfACast().Replace(literal, "($1)::money");
    }

    // A plain number is an integer or a numeric to PostgreSQL, and beside three kinds of column that is no value of
    // theirs. A money has no operator with one (42883, #690), and an xid8 and a cid have none either (#701). An
    // xid has one with an integer, "Version" = 5, which is what EF Core's query has and what an index stored so
    // far, so a number an integer holds stays as it is. No domain over one is told by its name, and stays the server's to
    // reject. An amount has a digit behind the point, as the mapping writes it: 5.0::money.
    private static string? InTheColumnsType(object value, string storeType, string literal)
        => PgKeyTypes.NameOf(storeType) switch
        {
            "money" when PlainNumber().IsMatch(literal) => value is decimal amount ? Money(Digits(amount)) : Money(literal),
            "xid8"                                      => AsAText(value, "xid8"),
            "cid"                                       => AsAText(value, "cid"),
            "xid" when value is > (uint)int.MaxValue    => AsAText(value, "xid"),
            "numeric"                                   => value switch
            {
                double number => AsANumericHoldsIt(number, storeType, literal, held => (double)held == number, () => (decimal)number),
                float number  => AsANumericHoldsIt(number, storeType, literal, held => (float)held == number, () => (decimal)number),
                _             => null,
            },
            _ => null,
        };

    // Of an array each element, ARRAY[0.1]::numeric[]: the cast is one of the short digits. No number is cast to an
    // xid, one an integer holds included. An array without a number is as the mapping wrote it.
    private static string? EachInTheColumnsType(object value, string storeType, string literal)
    {
        if (value is not IEnumerable several || !storeType.EndsWith("[]", StringComparison.Ordinal) || Numbers().Match(literal) is not { Success: true } array)
            return null;

        var (elements, written, type) = (several.Cast<object?>().ToList(), array.Groups["elements"].Value.Split(','), storeType[..^2]);
        if (elements.Count != written.Length) return null;

        var own = written.Select((text, at) => elements[at] is not { } element ? text : InTheColumnsType(element, type, text) ?? (PgKeyTypes.NameOf(type) is "xid" ? AsAText(element, "xid") : null) ?? text).ToList();
        return own.SequenceEqual(written) ? null : literal.Replace(array.Groups["elements"].Value, string.Join(",", own), StringComparison.Ordinal);
    }

    // The sign binds behind the cast: -5.5::money is minus (5.5::money), for which there is no operator (#687).
    private static string Money(string number) => number.StartsWith('-') ? $"({number})::money" : $"{number}::money";

    // The number in quotes, since no number is cast to one of the three (42846).
    private static string? AsAText(object value, string type)
        => value is uint or ulong or ushort or byte ? $"'{((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)}'::{type}" : null;

    private static string Digits(decimal number) => number.ToString("0.0###########################", CultureInfo.InvariantCulture);

    // Npgsql saves a double and a float into a numeric as the decimal of it, which is the number it exactly is
    // to 28 digits behind the point, and the server rounds that to the column's own: "Ratio" = 0.1 was true of no row, not
    // even of the one 0.1 was saved into (#697). What a decimal has no room for Npgsql refuses to save, and one
    // that comes back as another number is not the value the lambda names. Under numeric(10,2) a row holds 0.10
    // for 0.1, which is read as 0.1 again, and none holds 2.675. There the literal stays where it stands to every
    // number of the column as that value does.
    private static string AsANumericHoldsIt(object value, string storeType, string literal, Func<decimal, bool> isTheValue, Func<decimal> toDecimal)
    {
        decimal exact;
        try
        {
            exact = toDecimal();
        }
        catch (OverflowException)
        {
            throw new NotSupportedException(PgStrings.NoNumeric(value, storeType));
        }

        if (!isTheValue(exact))
            throw new NotSupportedException(PgStrings.CutByNumeric(value, storeType, exact.ToString("0.############################", CultureInfo.InvariantCulture)));

        var scale   = ScaleOf(storeType);
        var rounded = scale is null ? exact : decimal.Round(exact, scale.Value, MidpointRounding.AwayFromZero);
        var held    = isTheValue(rounded) ? rounded : exact;
        return decimal.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var written)
               && (scale < MostDigits || Significant(literal) == Significant(Digits(written))) && IsBetweenTheSame(written, held, scale ?? MostDigits)
            ? literal : Digits(held);

        // The server reads every digit of 9.999999682655225E-21, and a decimal the first 28 behind the point.
        static string Significant(string number) => number.Split('E')[0].Replace(".", "").Trim('-', '0');

        // Between the same two neighbours of a scale, or both one and the same of its numbers.
        static bool IsBetweenTheSame(decimal left, decimal right, int scale)
            => decimal.Round(left, scale, MidpointRounding.ToNegativeInfinity) == decimal.Round(right, scale, MidpointRounding.ToNegativeInfinity)
               && decimal.Round(left, scale, MidpointRounding.ToPositiveInfinity) == decimal.Round(right, scale, MidpointRounding.ToPositiveInfinity);
    }

    private const int MostDigits = 28;

    // numeric(10,2) has two digits behind the point and numeric(10) none; numeric has what the value has. A
    // scale below zero rounds to tens, and is taken for none: only a whole number is a number of the column then.
    private static int? ScaleOf(string storeType)
        => Facets().Match(storeType) is not { Success: true } facets ? null
         : !facets.Groups["scale"].Success ? 0
         : Math.Clamp(int.Parse(facets.Groups["scale"].Value, CultureInfo.InvariantCulture), 0, MostDigits);

    [GeneratedRegex(@"\(\s*\d+\s*(?:,\s*(?<scale>-?\d+)\s*)?\)", RegexOptions.CultureInvariant)]
    private static partial Regex Facets();

    [GeneratedRegex(@"\AARRAY\[(?<elements>[^'\[\]]+)\]::", RegexOptions.CultureInvariant)]
    private static partial Regex Numbers();

    [GeneratedRegex(@"\A-?\d+(?:\.\d+)?(?:E[+-]?\d+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainNumber();

    // The column holds 24:00 beside 00:00 and tells the two apart. Any other value outside the day it
    // rejects (22008): the condition would be about a value the lambda does not name.
    private static string TimeOfDay(object value, string storeType, string literal)
    {
        if (!Time().IsMatch(literal)) return literal;

        TimeSpan[] times = [.. value is TimeSpan one ? [one] : value is IEnumerable several ? several.OfType<TimeSpan>() : []];
        foreach (var time in times)
            if (time < TimeSpan.Zero || time > EndOfDay)
                throw new NotSupportedException(PgStrings.NoTimeOfDay(time, storeType));

        var at = 0;
        return times.Contains(EndOfDay) ? Time().Replace(literal, written => times[at++] == EndOfDay ? "TIME '24:00:00'" : written.Value) : literal;
    }

    private static readonly TimeSpan EndOfDay = TimeSpan.FromDays(1);

    [GeneratedRegex("TIME '[^']*'", RegexOptions.CultureInvariant)]
    private static partial Regex Time();

    [GeneratedRegex(@"(-\d+(?:\.\d+)?)::money", RegexOptions.CultureInvariant)]
    private static partial Regex SignAheadOfACast();

    [GeneratedRegex(@"INTERVAL '-(\d+) (?!00:00:00')(\d\d:\d\d:\d\d(?:\.\d+)?)'", RegexOptions.CultureInvariant)]
    private static partial Regex SignOnTheDaysAlone();

    [GeneratedRegex(@"""-(\d+) (?!00:00:00"")(\d\d:\d\d:\d\d(?:\.\d+)?)""", RegexOptions.CultureInvariant)]
    private static partial Regex SignOnTheDaysOfABound();

    // PostgreSQL's || returns NULL for a NULL operand. An operand that can be null is wrapped as
    // Npgsql's queries wrap it; one that is no string is cast to text first, as COALESCE needs
    // one type.
    /// <inheritdoc />
    public override string ConcatenationOperand(SpelledOperand operand)
        => !operand.CanBeNull             ? operand.Sql
         : operand.Type == typeof(string) ? $"coalesce({operand.Sql}, '')"
         :                                  Text(operand);

    private static string Text(SpelledOperand operand)
        => operand.CanBeNull ? $"coalesce({operand.Sql}::text, '')" : operand.Sql.StartsWith('-') ? $"({operand.Sql})::text" : $"{operand.Sql}::text";

    /// <inheritdoc />
    public override string Concatenation(string left, string right) => $"({left} || {right})";

    // PostgreSQL's || takes a text and anything, and no two things of which neither is a text (42883). In a
    // lambda each + has a text on one side, which joining the operands from the left takes apart:
    // x.TenantId + (x.Year + x.Number) was ("TenantId" || ("Year" || "Number")) until #519, and
    // (("TenantId" || "Year") || "Number") had no operator (#656). So the first operand is made a text
    // where the second is none either, and nowhere else: behind it every || has the text on its left.
    /// <inheritdoc />
    public override string Concatenation(IReadOnlyList<SpelledOperand> operands)
    {
        var written = operands.Select(ConcatenationOperand).ToList();

        CastWhatIsNoTextInItsColumn(operands, written);
        if (!IsATextToCSharp(operands[0]) && !IsATextToCSharp(operands[1]))
            written[0] = Text(operands[0]);

        return written.Aggregate((left, right) => Concatenation(left, right));

        // One that can be null is written as a text already. An object is a text with a store type of its
        // own that the lambda casts, (object)x.Code over a varchar(10).
        static bool IsATextToCSharp(SpelledOperand operand) => operand.CanBeNull || IsAStringToCSharp(operand);
    }

    // A string in a jsonb or an xml column is a text to C# alone, and its column says so (#673). Only what the server
    // rejects for the types is cast: beside a number it has no operator (42883), and coalesce("Doc", '') over a type whose
    // values the empty text is none of is 22P02 wherever it stands, in EF Core's query too. What it takes is written as
    // before, also where it joins otherwise than C#: a key is there for EF Core's query, which has the same operator, and a
    // condition is refused (#688).
    private static void CastWhatIsNoTextInItsColumn(IReadOnlyList<SpelledOperand> operands, List<string> written)
    {
        // Two jsonb the server merges, whatever they are to C#, a JsonElement as well, and a literal beside one it reads as
        // JSON. A cast further back would have it take that in place of rejecting the whole. What nobody told the type of may be
        // one: a member of a document that is stated json is read as a jsonb, and SQL written by hand is anything.
        var (first, second) = (operands[0], operands[1]);
        if (MayBeJsonb(first) && MayBeJsonb(second))
            return;

        // A text in front of an ltree is joined to it with a dot: "Total"::text || "Path" is the ltree 5.a.b. So is a cast in
        // front of one. What a type the package does not know does with a text nobody knows: ext.ltree does the same, and a
        // domain may be over one.
        if (!operands.Any(MayJoinATextAsItself))
            for (var i = 0; i < operands.Count; i++)
                if (operands[i].CanBeNull && IsNoText(operands[i]) && !PgKeyTypes.HasAnEmptyText(operands[i].StoreType!))
                    written[i] = Text(operands[i]);

        if (!IsText(first) && !IsText(second) && !operands.Skip(1).Any(MayJoinATextAsItself))
            written[0] = Text(first);

        // One that can be null is the text it is cast to.
        static bool MayBeJsonb(SpelledOperand operand) => operand.StoreType is { } storeType ? !operand.CanBeNull && PgKeyTypes.NameOf(storeType) is "jsonb" : IsAStringToCSharp(operand);

        static bool MayJoinATextAsItself(SpelledOperand operand) => operand.StoreType is { } storeType && (!PgKeyTypes.IsKnown(storeType) || PgKeyTypes.NameOf(storeType) is "ltree");
    }

    // By what Concatenation writes, step by step. Behind the first two there is a text on the left, and a text in front of
    // an ltree is joined to it with a dot. Of the first two an ltree is joined so with a text and with another, a jsonb is
    // merged with another, and a literal beside one is read as JSON. In front of a number both are cast, and a number in
    // front of an ltree is the server's to reject. pgvector's vector and halfvec are joined as a jsonb is, each with the
    // other too: [1,2] and [3] are [1,2,3]. A domain over one of the four is joined as it is, and no store type says so.
    // All of the types are named, one that is written as a text here too, or the way out led to the next refusal, or past
    // the cast of one that can be null: "Doc" || "Other" || coalesce("Maybe", '') is rejected with the first two cast (22P02).
    /// <inheritdoc />
    public override IReadOnlyList<int> JoinedAsNoText(IReadOnlyList<SpelledOperand> operands)
    {
        return Enumerable.Range(0, operands.Count).Any(IsJoinedByItsOwn)
            ? [.. Enumerable.Range(0, operands.Count).Where(i => HasItsOwn.Any(type => IsOfType(operands[i], type)))]
            : [];

        bool IsJoinedByItsOwn(int i)
        {
            var other = operands[i == 0 ? 1 : 0];
            return IsStoredAs(operands[i], "ltree") ? i > 1 || IsText(other) || IsStoredAs(other, "ltree")
                 : i < 2 && Merges(operands[i]) is { } type && (Merges(other) == type || other.IsValue && IsAStringToCSharp(other));
        }

        // The type whose || an operand is merged by; a vector becomes a halfvec beside one.
        static string? Merges(SpelledOperand operand)
            => IsStoredAs(operand, "jsonb") ? "jsonb" : IsStoredAs(operand, "vector") || IsStoredAs(operand, "halfvec") ? "vector" : null;

        // By any name of the type: the operator is the same for ext.ltree.
        static bool IsOfType(SpelledOperand operand, string type)
            => IsAStringToCSharp(operand) && operand.StoreType is { } storeType && PgKeyTypes.IsNamed(storeType, type);

        // And not written as a text: one that can be null is cast under an object, and as a string where '' is no value of it.
        static bool IsStoredAs(SpelledOperand operand, string type)
            => IsOfType(operand, type) && !(operand.CanBeNull && (operand.Type != typeof(string) || IsNoText(operand) && !PgKeyTypes.HasAnEmptyText(operand.StoreType!)));
    }

    // The types with a || of their own that a string can be stored in.
    private static readonly string[] HasItsOwn = ["ltree", "jsonb", "vector", "halfvec"];

    // As they are written: a string that can be null is a text unless it is coalesced as what its column is.
    private static bool IsText(SpelledOperand operand)
        => IsNoText(operand) ? operand.CanBeNull && !(operand.Type == typeof(string) && PgKeyTypes.HasAnEmptyText(operand.StoreType!)) : operand.CanBeNull || IsAStringToCSharp(operand);

    private static bool IsNoText(SpelledOperand operand) => IsAStringToCSharp(operand) && operand.StoreType is { } storeType && PgKeyTypes.IsNoText(storeType);

    private static bool IsAStringToCSharp(SpelledOperand operand) => operand.Type == typeof(string) || operand.Type == typeof(char) || operand.Type == typeof(object);

    // One function for the whole chain, as Npgsql's queries write a ?? b ?? c: to the planner
    // coalesce(a, coalesce(b, c)) is another expression than COALESCE(a, b, c) (#519).
    /// <inheritdoc />
    public override string Coalesce(IReadOnlyList<SpelledOperand> operands)
    {
        // An integer has an operator with an xid and no type in common (42804, #701).
        var besideAnXid = operands.Any(operand => operand.StoreType is { } storeType && PgKeyTypes.NameOf(storeType) is "xid");
        return $"coalesce({string.Join(", ", operands.Select(operand => besideAnXid && operand.IsValue && PlainNumber().IsMatch(operand.Sql) ? $"'{operand.Sql}'::xid" : operand.Sql))})";
    }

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
