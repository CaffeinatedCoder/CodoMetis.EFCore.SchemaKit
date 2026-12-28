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
        RefuseWhatTheColumnDoesNotHold(value, storeType, literal);

        if ((InTheColumnsType(value, storeType, literal) ?? EachInTheColumnsType(value, storeType, literal)) is { } own) return own;

        literal = SignOnTheDaysAlone().Replace(literal, "INTERVAL '-$1 days -$2'");
        return value is NpgsqlRange<TimeSpan> ? SignOnTheDaysOfABound().Replace(literal, "\"-$1 days -$2\"")
             : literal.Contains('\'') ? TimeOfDay(value, literal)
             : SignAheadOfACast().Replace(literal, "($1)::money");
    }

    // A plain number is an integer or a numeric to PostgreSQL, and beside three kinds of column that is no value of
    // theirs. A money has no operator with one (42883, #690), and an xid8 and a cid have none either (#701). An
    // xid has one with an integer, "Version" = 5, which is what EF Core's query has and what an index stored so
    // far, so a number an integer holds stays as it is. No domain over one is told by its name, and stays the server's to
    // reject. An amount has a digit behind the point, as the mapping writes it: 5.0::money.
    private static string? InTheColumnsType(object value, string storeType, string literal, bool isElement = false)
        => PgKeyTypes.NameOf(storeType) switch
        {
            "money" when PlainNumber().IsMatch(literal)               => value is decimal amount ? Money(Digits(amount)) : Money(literal),
            "xid8"                                                    => AsAText(value, "xid8"),
            "cid"                                                     => AsAText(value, "cid"),
            "xid" when value is > (uint)int.MaxValue                  => AsAText(value, "xid"),
            "numeric" when value is double or float                   => PgNumericLiterals.Of(value, storeType, ScaleOf(storeType), literal, isElement),
            _                                                         => null,
        };

    // Of an array each element. No number is cast to an xid, one an integer holds included.
    // An array without a number is as the mapping wrote it.
    private static string? EachInTheColumnsType(object value, string storeType, string literal)
    {
        if (value is not IEnumerable several || !storeType.EndsWith("[]", StringComparison.Ordinal) || Numbers().Match(literal) is not { Success: true } array)
            return null;

        var (elements, written, type) = (several.Cast<object?>().ToList(), array.Groups["elements"].Value.Split(','), storeType[..^2]);
        if (elements.Count != written.Length) return null;

        var own = written.Select((text, at) => elements[at] is not { } element ? text : InTheColumnsType(element, type, text, isElement: true) ?? (PgKeyTypes.NameOf(type) is "xid" ? AsAText(element, "xid") : null) ?? text).ToList();
        return own.SequenceEqual(written) ? null : literal.Replace(array.Groups["elements"].Value, string.Join(",", own), StringComparison.Ordinal);
    }

    // The sign binds behind the cast: -5.5::money is minus (5.5::money), for which there is no operator (#687).
    private static string Money(string number) => number.StartsWith('-') ? $"({number})::money" : $"{number}::money";

    // The number in quotes, since no number is cast to one of the three (42846).
    private static string? AsAText(object value, string type)
        => value is uint or ulong or ushort or byte ? $"'{((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)}'::{type}" : null;

    private static string Digits(decimal number) => number.ToString("0.0###########################", CultureInfo.InvariantCulture);

    // numeric(10,2) has two digits behind the point and numeric(10) none, and numeric keeps what it is given.
    private static int? ScaleOf(string storeType)
        => Facets().Match(storeType) is not { Success: true } facets ? null
         : facets.Groups["scale"] is { Success: true } scale ? int.Parse(scale.Value, CultureInfo.InvariantCulture) : 0;

    [GeneratedRegex(@"\(\s*\d+\s*(?:,\s*(?<scale>-?\d+)\s*)?\)", RegexOptions.CultureInvariant)]
    private static partial Regex Facets();

    [GeneratedRegex(@"\AARRAY\[(?<elements>[^'\[\]]+)\]::", RegexOptions.CultureInvariant)]
    private static partial Regex Numbers();

    [GeneratedRegex(@"\A-?\d+(?:\.\d+)?(?:E[+-]?\d+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainNumber();

    // The column holds 24:00 beside 00:00 and tells the two apart. Any other value outside the day it
    // rejects (22008), and is refused before this.
    private static string TimeOfDay(object value, string literal)
    {
        if (!Time().IsMatch(literal)) return literal;

        TimeSpan[] times = [.. value is TimeSpan one ? [one] : value is IEnumerable several ? several.OfType<TimeSpan>() : []];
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
        operands = AsTheQueryCastsThem(operands);
        var written = operands.Select(ConcatenationOperand).ToList();

        CastWhatIsNoTextInItsColumn(operands, written);
        if (!IsATextToCSharp(operands[0]) && !IsATextToCSharp(operands[1]) && !IsCastInFrontOfAnArrayAlone(operands))
            written[0] = Text(operands[0]);
        CastWhatIsJoinedByItsOwn(operands, written);
        CastWhatTheQueryCasts(operands, written);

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
        // domain may be over one. And an array takes a text beside it as an element, on either side (#727).
        if (!operands.Any(operand => MayJoinATextAsItself(operand) || OwnTypeOf(operand) is AnArray))
            for (var i = 0; i < operands.Count; i++)
                if (operands[i].CanBeNull && IsNoText(operands[i]) && !PgKeyTypes.HasAnEmptyText(operands[i].StoreType!))
                    written[i] = Text(operands[i]);

        if (!IsText(first) && !IsText(second) && !operands.Skip(1).Any(MayJoinATextAsItself) && !IsCastInFrontOfAnArrayAlone(operands))
            written[0] = Text(first);

        // One that can be null is the text it is cast to.
        static bool MayBeJsonb(SpelledOperand operand) => operand.StoreType is { } storeType ? !operand.CanBeNull && PgKeyTypes.NameOf(storeType) is "jsonb" : IsAStringToCSharp(operand);
    }

    private static bool MayJoinATextAsItself(SpelledOperand operand) => operand.StoreType is { } storeType && (!PgKeyTypes.IsKnown(storeType) || PgKeyTypes.NameOf(storeType) is "ltree");

    // With an array behind, the text a cast makes of the first operand is no part of a text but one more element of the array:
    // ("Data"::text || "Doc") || "Tags" is {"\x01{}",a,b}, and the server took it where it had rejected the two (42883, #727).
    // So the first is cast there only where EF Core's query joins the two and has that element too. The query casts what
    // C# boxes, a number, a Guid or a JsonElement, and nothing that is a class: "Data" || "Number"::text runs, and "Data" || "Doc"
    // does not. In front of a class it casts the number to that one's type, "Number"::hstore (42846), but for a type with a
    // size, a bit(4) or a vector(2), where it has "Number"::text.
    private static bool IsCastInFrontOfAnArrayAlone(IReadOnlyList<SpelledOperand> operands)
    {
        var (first, second) = (operands[0], operands[1]);
        // One right behind what is no string is a text itself (#705), and rejected.
        return operands.Skip(IsAStringToCSharp(first) ? 1 : 2).Any(operand => OwnTypeOf(operand) is AnArray)
               && !(IsCastByTheQuery(second) && !IsAnLtree(first) && OwnTypeOf(first) is not "hstore"
                    || IsCastByTheQuery(first) && (IsAStringToCSharp(second) || (second.StoreType ?? second.MemberStoreType)?.Contains('(') is true)
                    || IsJoinedByTheServer());

        // A string the lambda casts to object by hand has the cast of the query as well: "Json" || "Doc"::text.
        static bool IsCastByTheQuery(SpelledOperand operand) => operand.Type == typeof(object) || !IsAStringToCSharp(operand) && operand.Type.IsValueType || operand.IsCastInTheQuery;

        static bool IsAnLtree(SpelledOperand operand) => IsAStringToCSharp(operand) && operand.StoreType is { } storeType && PgKeyTypes.IsNamed(storeType, "ltree");

        // Several of one type with a text behind them were an array before the cast too: it keeps them apart.
        bool IsJoinedByTheServer()
        {
            var alike = FamilyOf(first) is { } family ? operands.TakeWhile(operand => FamilyOf(operand) == family).Count() : 0;
            return alike >= 2 && alike < operands.Count && IsText(operands[alike]);
        }

        static string? FamilyOf(SpelledOperand operand) => OwnTypeOf(operand) switch { "bit varying" => "bit", "halfvec" => "vector", var type => type };
    }

    // What is no string to C# and has a || of its own is a text by a cast, as it is where it can be null (#705). A literal beside
    // it took its type, and "Doc" || '1' was the jsonb [{"a": 1}, 1] in an index of a lambda that has {"a": 1}1. A JsonElement
    // is cast beside a string that is a jsonb too, as the query casts it; a JsonDocument is not, and neither is the key. Nor
    // is a vector or a halfvec beside a string stored as one: the query merges the two, and the key is there for it (#740).
    // Beside a text column the server makes a text of it by itself, and the query's key has no cast: it stays as it is, with
    // what stands further back, where there is a text on the left. An array is no text there either, "Text" || "Tags" is a
    // text[] in the query too. Behind a number no query runs, and the number is a text already, so the array is cast. The server
    // takes no array's text into an index (42P17), and rejects what was silent. A text in front of an ltree is joined with a
    // dot, and one in front of an array is an element of it, where the server rejected the operand it was before: there only
    // a JsonElement is cast, as the query has it.
    private static void CastWhatIsJoinedByItsOwn(IReadOnlyList<SpelledOperand> operands, List<string> written)
    {
        if (operands.Any(operand => IsAStringToCSharp(operand) && operand.StoreType is { } storeType && PgKeyTypes.IsNamed(storeType, "ltree")) || HoldsTheTextAsItIs(operands))
            return;

        var inFrontOfAnArray = operands.Skip(2).Any(operand => OwnTypeOf(operand) is AnArray);

        // One that can be null is written so already, and stays the same text.
        for (var i = 0; i < 2; i++)
        {
            var (operand, other) = (operands[i], operands[1 - i]);
            var isJsonElement = operand.Type == typeof(System.Text.Json.JsonElement);
            if (OwnTypeOf(operand) is not { } type || inFrontOfAnArray && !isJsonElement && type is not AnArray)
                continue;

            // Beside a string column a member is a text already: the column has a cast itself (#673).
            if (IsAStringToCSharp(other)
                    ? other.IsValue || (type is not ("jsonb" or "vector" or "halfvec") || isJsonElement)
                      && (type is "jsonb" && IsReadAsJson(other) || operand.StoreType is not null && other is { CanBeNull: false, StoreType: { } same } && PgKeyTypes.IsNamed(same, type))
                    : type is AnArray)
                written[i] = Text(operand);
        }
    }

    // Beside a literal that adds nothing but its own characters the operator of the type makes what the texts are joined to,
    // and a text column behind them makes a text of that. Such a key was right, and what the query has where one runs, so it
    // stays: bits beside a literal of their two digits, however many, and one of the others beside the empty text.
    private static bool HoldsTheTextAsItIs(IReadOnlyList<SpelledOperand> operands)
    {
        var digits = operands.TakeWhile(operand => IsBits(operand) || IsLiteralOf(operand, digit => digit is '0' or '1')).ToList();
        var empty  = operands.TakeWhile(operand => IsLeftByTheEmptyText(operand) || IsLiteralOf(operand, _ => false)).ToList();
        return IsATextBehind(digits.Count) || empty.Count(IsLeftByTheEmptyText) == 1 && IsATextBehind(empty.Count);

        bool IsATextBehind(int count) => count >= 2 && count < operands.Count && operands[count] is { IsValue: false } behind && IsText(behind) && !IsReadAsJson(behind);

        static bool IsBits(SpelledOperand operand) => !operand.CanBeNull && OwnTypeOf(operand) is "bit" or "bit varying";

        static bool IsLeftByTheEmptyText(SpelledOperand operand) => !operand.CanBeNull && OwnTypeOf(operand) is "bytea" or "tsvector" or "tsquery" or "hstore";

        // All of its characters, so the empty text too. The quotes around it are not among them.
        static bool IsLiteralOf(SpelledOperand operand, Func<char, bool> character) => operand.IsValue && IsAStringToCSharp(operand) && operand.Sql[1..^1].All(character);
    }

    // An ltree is joined to a text with a dot, on either side, and to nothing else: "Code" || "Path" is z.a.b. Where the lambda casts it to
    // object the query joins its text (#757), which stands in no other operand's way.
    //
    // With an array in it a key is cast for the query only where that joins the first two (#727), since the server takes a text beside
    // one as an element. And the text of an array itself is no key (42P17): one the lambda casts stays an array, which the query has
    // not, so everything beside it is written as before too. Both are #756's.
    private static IReadOnlyList<SpelledOperand> AsTheQueryCastsThem(IReadOnlyList<SpelledOperand> operands)
    {
        List<SpelledOperand> cast = [.. operands.Select(operand => operand is { IsCastInTheQuery: true, StoreType: { } storeType } && IsAStringToCSharp(operand) && PgKeyTypes.IsNamed(storeType, "ltree")
            ? new SpelledOperand(Text(operand), typeof(string), CanBeNull: false, HasDefaultStoreType: true, IsCastInTheQuery: !operand.CanBeNull)
            : operand)];
        return operands.Any(operand => operand.IsCastInTheQuery && TypeWithItsOwn(operand) is AnArray) || !IsText(cast[0]) && IsCastInFrontOfAnArrayAlone(cast)
            ? [.. operands.Select(operand => operand with { IsCastInTheQuery = false })]
            : cast;
    }

    // What the lambda casts to object by hand has a cast in EF Core's query. Beside a text the server makes the same of it without one,
    // so it stays as it was; joined to anything else it is cast: "Doc" || '1' merged the two, and the query has "Doc"::text || '1' (#757).
    // What C# boxes is cast beside a string whose type the rules above are not told of, a member read as JSON and one stored as a
    // vector: the server rejects "Total" || ("Papers" -> 'J'), and the query has "Total"::text (#747).
    // One of those that can be null is rejected whatever stands beside it, coalesce("Papers" -> 'J', ''), and in the query too.
    // So it is beside a jsonb column where no older rule has cast one of the two: a character took the column's type, "Doc" || '9', and a value
    // behind two that are merged was merged with them or rejected (#768). Not with an ltree, a type nobody knows or an array in the key,
    // which take a text in: the server's rejection stays there (#673), and an array is #756's.
    //
    // A key that moves for one of these has every cast it needs to be the query's: of whatever C# boxes, and of a string in a type the
    // package does not know, a domain over an ltree or over a text, of which nobody can say whether the server makes the same without it, or of
    // what stands beside it: over a jsonb it is merged with a JsonElement. So a domain the lambda converts is cast always (#769). It stands in
    // Sql.Unchecked, or beside SQL written by hand alone. Not so a vector, whose || is known here, nor an enum, which has none and is taken outside the marker:
    // beside a text both stay as they were.
    private static void CastWhatTheQueryCasts(IReadOnlyList<SpelledOperand> operands, List<string> written)
    {
        var before = written.ToList();
        var isAJsonColumnMerged = !operands.Any(operand => MayJoinATextAsItself(operand) || TypeWithItsOwn(operand) is AnArray);
        Cast(everything: false);
        // An ltree is cast already.
        if (written.SequenceEqual(before) && !operands.Any(operand => operand.IsCastInTheQuery && (operand.Type == typeof(string) || IsOfAnUnknownType(operand) && TypeWithItsOwn(operand) is null && !operand.Type.IsEnum)))
            return;

        Cast(everything: true);

        void Cast(bool everything)
        {
            if (IsLeftOut(0, everything) && Join(As(0, everything), As(1, everything)) is not Joined.Text || everything && operands[0].IsCastInTheQuery && IsOfAnUnknownType(operands[0]))
                written[0] = Text(operands[0]);

            var left = As(0, everything);
            for (var i = 1; i < operands.Count; i++)
            {
                if (IsLeftOut(i, everything) && Join(left, As(i, everything)) is not Joined.Text || everything && operands[i].IsCastInTheQuery && IsOfAnUnknownType(operands[i]))
                    written[i] = Text(operands[i]);
                left = Join(left, As(i, everything));
            }
        }

        bool IsLeftOut(int i, bool everything)
            => operands[i] is { IsCastInTheQuery: true } operand && As(i, everything) is not Joined.Text
               && (everything || !(operand.Type.IsValueType || operand.IsValue) || (i == 0 ? IsMerged(operands[1]) : operands.Take(i).Any(IsMerged)));

        Joined As(int i, bool everything)
            => written[i] == Text(operands[i])                                  ? Joined.Text
             : everything && IsOfAnUnknownType(operands[i])                     ? Joined.ByItsOwn
             : operands[i].IsValue && IsAStringToCSharp(operands[i])            ? Joined.Literal
             : TypeWithItsOwn(operands[i]) is { } type                          ? type is AnArray or "ltree" ? Joined.TakesATextIn : Joined.ByItsOwn
             : IsText(operands[i])                                              ? Joined.Text
             :                                                                    Joined.AsAnything;

        bool IsMerged(SpelledOperand operand) => IsJoinedUntold(operand) || isAJsonColumnMerged && !operand.CanBeNull && IsAStringToCSharp(operand) && TypeWithItsOwn(operand) is "jsonb";

        static bool IsJoinedUntold(SpelledOperand operand)
            => !operand.CanBeNull && IsAStringToCSharp(operand) && (IsReadAsJson(operand) || TypeWithItsOwn(operand) is "vector" or "halfvec");

        static bool IsOfAnUnknownType(SpelledOperand operand)
            => operand.StoreType is { } storeType && !PgKeyTypes.IsKnown(storeType);
    }

    // What an operand is to the || beside it, and what a || makes of two.
    private enum Joined
    {
        /// <summary>A text, which makes one of whatever stands beside it, but for the last.</summary>
        Text,

        /// <summary>A string literal, which takes the type of an operand with a <c>||</c> of its own and is a text beside any other.</summary>
        Literal,

        /// <summary>A type with no <c>||</c> of its own, a number or an <c>xml</c>: a text or a literal alone is joined to it.</summary>
        AsAnything,

        /// <summary>A type with one, a <c>jsonb</c>.</summary>
        ByItsOwn,

        /// <summary>An array, which takes a text as an element, or an <c>ltree</c>, which takes it with a dot.</summary>
        TakesATextIn,
    }

    // Of two the server has no operator for it does not matter: the whole is rejected.
    private static Joined Join(Joined left, Joined right)
        => left is Joined.TakesATextIn || right is Joined.TakesATextIn ? Joined.TakesATextIn
         : left is Joined.Text || right is Joined.Text                 ? Joined.Text
         : left is Joined.Literal && right is not Joined.ByItsOwn || right is Joined.Literal && left is not Joined.ByItsOwn ? Joined.Text
         :                                                               Joined.ByItsOwn;

    private static string? OwnTypeOf(SpelledOperand operand) => IsAStringToCSharp(operand) ? null : TypeWithItsOwn(operand);

    // By what the server is handed: a member of a document that is stated json is read as a jsonb. A string member is that or a text.
    private static string? TypeWithItsOwn(SpelledOperand operand)
    {
        if (IsReadAsJson(operand)) return "jsonb";
        if ((operand.StoreType ?? (IsAStringToCSharp(operand) ? null : NpgsqlSchemaDialect.IsReadAsJson(operand.MemberStoreType) ? "jsonb" : operand.MemberStoreType)) is not { } storeType)
            return null;

        return storeType.EndsWith(AnArray, StringComparison.Ordinal) ? AnArray
             : IsAStringToCSharp(operand) && PgKeyTypes.IsNamed(storeType, "ltree") ? "ltree"
             : HasItsOwnToCSharp.FirstOrDefault(type => PgKeyTypes.IsNamed(storeType, type));
    }

    private const string AnArray = "[]";

    // The types with a || of their own that something else than a string is stored in, but for ltree, whose LTree has a converter
    // and is refused in a concatenation.
    private static readonly string[] HasItsOwnToCSharp = ["bytea", "jsonb", "bit", "bit varying", "tsvector", "tsquery", "hstore", "vector", "halfvec"];

    // A string member of a document stated json is read as a jsonb, with its quotes: "w" for w (#693). One stated JSONB is
    // read as a text that is cast to one. By another name, "jsonb" or pg_catalog.jsonb, it is a plain text: how a member is read
    // goes by the name the provider knows the type by.
    private static bool IsReadAsJson(SpelledOperand operand)
        => IsAStringToCSharp(operand) && (NpgsqlSchemaDialect.IsReadAsJson(operand.MemberStoreType) || string.Equals(operand.MemberStoreType, "jsonb", StringComparison.OrdinalIgnoreCase));

    // By what Concatenation writes, step by step. Behind the first two there is a text on the left, and a text in front of
    // an ltree is joined to it with a dot. Of the first two an ltree is joined so with a text and with another, a jsonb is
    // merged with another, and a literal beside one is read as JSON. In front of a number both are cast, and a number in
    // front of an ltree is the server's to reject. pgvector's vector and halfvec are joined as a jsonb is, each with the
    // other too: [1,2] and [3] are [1,2,3]. A domain over one of the four is joined as it is, and no store type says so.
    // All of the types are named, one that is written as a text here too, or the way out led to the next refusal, or past
    // the cast of one that can be null: "Doc" || "Other" || coalesce("Maybe", '') is rejected with the first two cast (22P02).
    // A member read as JSON is no text of C#'s whatever it stands beside: a text column in front of it is joined with its
    // quotes. It merges a jsonb beside it. And two in front are SQL by hand once the way out is taken, which may be two jsonb to
    // the cast of one behind them that can be null, so that one is named too (#693).
    /// <inheritdoc />
    public override IReadOnlyList<int> JoinedAsNoText(IReadOnlyList<SpelledOperand> operands)
    {
        var all      = Enumerable.Range(0, operands.Count).ToList();
        var ofItsOwn = all.Any(IsJoinedByItsOwn);
        var asSql    = operands.Any(IsReadAsJson) && operands.Take(2).All(operand => operand.StoreType is null && IsAStringToCSharp(operand));
        return [.. all.Where(i => IsReadAsJson(operands[i]) || (ofItsOwn || asSql && operands[i].CanBeNull) && HasItsOwn.Any(type => IsOfType(operands[i], type)))];

        bool IsJoinedByItsOwn(int i)
        {
            var other = operands[i == 0 ? 1 : 0];
            return IsStoredAs(operands[i], "ltree") ? i > 1 || IsText(other) || IsStoredAs(other, "ltree")
                 : i < 2 && Merges(operands[i]) is { } type && (Merges(other) == type || type is "jsonb" && IsReadAsJson(other) || other.IsValue && IsAStringToCSharp(other));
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
