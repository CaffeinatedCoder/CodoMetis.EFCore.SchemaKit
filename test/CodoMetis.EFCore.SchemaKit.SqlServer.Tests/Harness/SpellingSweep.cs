using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

public enum SweptState
{
    Draft,
    Final,
}

/// <summary>The sweep's entity: a column of every type the spelling writes a literal of, each also as one that can be null.</summary>
public sealed class SweptRow
{
    public int Id { get; set; }
    public string Str { get; set; } = "";
    public string? NStr { get; set; }
    public string Str2 { get; set; } = "";
    public string? NStr2 { get; set; }
    public string? NStr3 { get; set; }
    public string? Short20 { get; set; }
    public string? Stated { get; set; }
    public bool Bool { get; set; }
    public bool? NBool { get; set; }
    public char Chr { get; set; }
    public char? NChr { get; set; }
    public int Int { get; set; }
    public int? NInt { get; set; }
    public int? NInt2 { get; set; }
    public long Long { get; set; }
    public long? NLong { get; set; }
    public short Short { get; set; }
    public short? NShort { get; set; }
    public byte Byte { get; set; }
    public byte? NByte { get; set; }
    public decimal Decimal { get; set; }
    public decimal? NDecimal { get; set; }
    public decimal? Precise { get; set; }
    public double Double { get; set; }
    public double? NDouble { get; set; }
    public float Float { get; set; }
    public float? NFloat { get; set; }
    public Guid Guid { get; set; }
    public DateTime Date { get; set; }
    public DateTime? NDate { get; set; }
    public DateOnly Day { get; set; }
    public TimeOnly Time { get; set; }
    public DateTimeOffset Moment { get; set; }
    public SweptState State { get; set; }
    public SweptState Stage { get; set; }
}

/// <summary>One row of the sweep: a lambda, whether it is a condition or a value, and the constructs of the spelling it holds.</summary>
internal sealed record SweptCase(string Id, bool IsCondition, LambdaExpression Lambda, IReadOnlySet<string> Constructs);

/// <summary>What became of a row: what the package wrote, what EF Core's query has, and whether the two are one expression.</summary>
internal sealed record SweptResult(SweptCase Case, string? Package, string? EfCore, string? Refused, bool Agree)
{
    /// <summary>Both sides wrote the lambda, and not as one expression.</summary>
    public bool Differ => Refused is null && !Agree;

    public override string ToString()
        => $"{Case.Id}\n    package: {Package ?? Refused ?? "-"}\n    EF Core: {EfCore ?? "-"}";
}

/// <summary>
/// The sweep of SQL Server's spelling: every method and member of its tables over a column that
/// cannot be null and one that can, every type it writes a literal of, and each form the kernel
/// asks of it, each compared with what EF Core's SQL Server provider writes for the same lambda
/// in a query. A construct added to a table is swept with no edit here.
/// </summary>
/// <remarks>
/// The kernel's own sweep (its test project's <c>TranslatorParity</c>) crosses the translator's
/// rules with every operand shape, on PostgreSQL. This one is for what is SQL Server's: the
/// spelling, and what the kernel's rules write through this provider's mappings.
/// </remarks>
internal static class SpellingSweep
{
    private static readonly Lazy<IReadOnlyList<SweptResult>> Cached = new(() => Run());

    public static IReadOnlyList<SweptResult> Results => Cached.Value;

    public static void Configure(EntityTypeBuilder<SweptRow> rows)
    {
        rows.ToTable("Rows");
        rows.Property(x => x.Decimal).HasPrecision(18, 2);
        rows.Property(x => x.NDecimal).HasPrecision(18, 2);
        rows.Property(x => x.Precise).HasPrecision(18, 4);
        rows.Property(x => x.Short20).HasMaxLength(20);
        rows.Property(x => x.Stated).HasColumnType("nvarchar(max)");
        rows.Property(x => x.Stage).HasConversion<string>().HasMaxLength(20);
    }

    public sealed class Rows(DbContextOptions<Rows> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => Configure(modelBuilder.Entity<SweptRow>());
    }

    public static Rows Context(string? connection = null)
        => new(new DbContextOptionsBuilder<Rows>().UseSqlServer(connection ?? Contexts.Offline).Options);

    // ── The catalogue ──

    private sealed class Captured
    {
        public int Start = 1;
    }

    public static IReadOnlyList<SweptCase> Catalogue()
    {
        var spelling = SqlServerSchema.Spelling;
        var x = Expression.Parameter(typeof(SweptRow), "x");
        (string Shape, Expression Operand)[] strings =
        [
            ("column", Expression.Property(x, nameof(SweptRow.Str))),
            ("nullable", Expression.Property(x, nameof(SweptRow.NStr))),
        ];

        List<SweptCase> cases = [];

        foreach (var method in spelling.Methods.Keys)
        {
            if (method.DeclaringType != typeof(string) || method.ReturnType != typeof(string))
                throw new InvalidOperationException($"No operand for {method.DeclaringType!.Name}.{method.Name}; add one so the method is swept.");

            foreach (var (shape, operand) in strings)
            {
                var arguments = method.GetParameters().Select((parameter, position) => (Expression)Expression.Constant(ArgumentSample(parameter.ParameterType, position))).ToList();
                Add(Expression.Call(operand, method, arguments), "");

                // A start that is no constant: the provider's query has a parameter there.
                if (method.GetParameters().FirstOrDefault()?.ParameterType == typeof(int))
                    Add(Expression.Call(operand, method, [Expression.Field(Expression.Constant(new Captured()), nameof(Captured.Start)), .. arguments.Skip(1)]), " with a captured start");

                void Add(Expression call, string note)
                {
                    var constructs = Set(MethodKey(method), $"shape:{shape}");
                    cases.Add(new SweptCase($"value: {call}{note}", false, Expression.Lambda(call, x), constructs));
                    cases.Add(Condition(Expression.Equal(call, Expression.Constant("a")), note, constructs));
                    cases.Add(Condition(Expression.NotEqual(call, Expression.Constant("a")), note, constructs));
                }
            }
        }

        foreach (var member in spelling.Members.Keys.Cast<PropertyInfo>())
        {
            if (member.DeclaringType != typeof(string) || member.PropertyType != typeof(int))
                throw new InvalidOperationException($"No operand for {member.DeclaringType!.Name}.{member.Name}; add one so the member is swept.");

            foreach (var (shape, operand) in strings)
            {
                var read = Expression.Property(operand, member);
                var constructs = Set(MemberKey(member), $"shape:{shape}");
                cases.Add(new SweptCase($"value: {read}", false, Expression.Lambda(read, x), constructs));
                cases.Add(Condition(Expression.GreaterThan(read, Expression.Constant(3)), "", constructs));
                cases.Add(Condition(Expression.Equal(read, Expression.Constant(3)), "", constructs));
                cases.Add(Condition(Expression.Not(Expression.GreaterThan(read, Expression.Constant(3))), "", constructs));
            }
        }

        cases.AddRange(Written());
        return cases;

        SweptCase Condition(Expression body, string note, IReadOnlySet<string> constructs)
            => new($"condition: {body}{note}", true, Expression.Lambda<Func<SweptRow, bool>>(body, x), constructs);
    }

    /// <summary>Every construct the spelling has, by the key a row records: its tables' entries and the forms the kernel asks of it.</summary>
    public static IEnumerable<string> Constructs()
    {
        var spelling = SqlServerSchema.Spelling;
        return spelling.Methods.Keys.Select(MethodKey)
            .Concat(spelling.Members.Keys.Select(MemberKey))
            .Concat(spelling.LiteralTypes.Select(type => $"literal:{type.Name}"))
            .Concat(["form:Concatenation", "form:ConcatenationOperand", "form:Coalesce", "form:Condition", "form:Value", "form:UnlessTrue", "form:KeepsNegation"]);
    }

    // The rows that are written out: the compiler's own trees, with the conversions it adds.
    private static IEnumerable<SweptCase> Written()
    {
        // A boolean where a condition stands, and its negation.
        yield return Where(x => x.Bool, "form:Condition");
        yield return Where(x => !x.Bool, "form:Condition");
        yield return Where(x => x.Bool == true);
        yield return Where(x => x.Bool != true);
        yield return Where(x => x.NBool == true);
        yield return Where(x => x.NBool != true);
        yield return Where(x => x.NBool!.Value, "form:Condition");
        yield return Where(x => !x.NBool!.Value);
        yield return Where(x => x.NBool.HasValue);
        yield return Where(x => !x.NBool.HasValue);

        // A condition where a boolean stands (#565).
        yield return Where(x => x.Bool == x.NInt.HasValue, "form:Value");
        yield return Where(x => x.NInt.HasValue != x.NLong.HasValue, "form:Value");
        yield return Where(x => (x.NBool ?? x.NInt.HasValue) == true, "form:Value");
        yield return Select(x => x.NInt.HasValue, "form:Value");

        // Null tests and the comparisons that keep their null rows.
        yield return Where(x => x.NStr == null);
        yield return Where(x => x.NStr != null);
        yield return Where(x => x.NInt == null);
        yield return Where(x => x.NStr == "a");
        yield return Where(x => x.NStr != "a");
        yield return Where(x => x.NStr == x.NStr2);
        yield return Where(x => x.NStr != x.NStr2);
        yield return Where(x => x.Str != x.NStr2);
        yield return Where(x => x.NInt != 5);
        yield return Where(x => x.NInt > 5);

        // The negation of a comparison that can be null.
        yield return Where(x => !(x.NInt < 5), "form:UnlessTrue");
        yield return Where(x => !(x.NInt >= 5), "form:UnlessTrue");
        yield return Where(x => !(x.Int < 5), "form:KeepsNegation");
        yield return Where(x => !(x.NStr == "a"));
        yield return Where(x => !(x.NStr != "a"));

        // The negation of what cannot be null: the condition that holds instead (#412).
        yield return Where(x => !(x.Int <= 5));
        yield return Where(x => !(x.Int > 5));
        yield return Where(x => !(x.Int >= 5));
        yield return Where(x => !(x.Int == 5));
        yield return Where(x => !(x.Int != 5));
        yield return Where(x => !(x.Str == x.Str2));
        yield return Where(x => !(x.Long > x.Int));
        yield return Where(x => !(5 < x.Int));
        yield return Where(x => !(x.Int == 5L));
        yield return Where(x => !(x.Double > 1.5));
        yield return Where(x => !(x.Day == new DateOnly(2026, 1, 1)));
        yield return Where(x => !(x.State == SweptState.Final));
        yield return Where(x => !(x.Stage == SweptState.Final));
        yield return Where(x => !(x.Bool == true));
        yield return Where(x => !(x.NStr == null));
        yield return Where(x => !(x.NStr != null));
        yield return Where(x => !(x.Str.Trim() == "a"));
        yield return Where(x => !(x.Str + x.NStr2 == "ab"));
        yield return Where(x => !((x.NInt ?? 5) > 1));

        // Negations inside each other, and over a group.
        yield return Where(x => !!(x.Int > 5));
        yield return Where(x => !!x.Bool);
        yield return Where(x => !!!x.Bool);
        yield return Where(x => !!x.NBool!.Value);
        yield return Where(x => !!(x.NInt > 5));
        yield return Where(x => x.Bool && !(x.Int > 1));
        yield return Where(x => !(x.Int > 1 && x.Short > 2));
        yield return Where(x => !(x.Int > 1 || x.Str == "a"));
        yield return Where(x => !(x.Bool && x.Int > 1));
        yield return Where(x => !(x.Int > 1 && !(x.Int > 9)));
        yield return Where(x => !(x.NInt.HasValue && x.Int > 1));
        yield return Where(x => !(x.NBool!.Value && x.Int > 1));
        yield return Where(x => !(x.NBool!.Value || x.NInt > 3));
        yield return Where(x => !(x.Int > 1 || x.NInt > 5));

        // The boolean structure, which is the kernel's, over this provider's conditions.
        yield return Where(x => x.Int > 1 && x.Bool);
        yield return Where(x => x.Int > 1 || !x.Bool);
        yield return Where(x => !(x.Int > 1 && x.NStr != "a"));
        yield return Where(x => !(x.Int > 1 || x.NInt == 5));
        yield return Where(x => (x.Int > 1 || x.Bool) && x.NStr == null);

        // Concatenation: a string, one that can be null, a number, a number that can be null, a char.
        yield return Where(x => x.Str + x.Str2 == "ab", "form:Concatenation", "form:ConcatenationOperand");
        yield return Where(x => x.Str + x.NStr2 == "ab", "form:ConcatenationOperand");
        yield return Where(x => x.NStr + x.NStr2 == "ab", "form:ConcatenationOperand");
        yield return Where(x => x.Str + x.Int == "a1", "form:ConcatenationOperand");
        yield return Where(x => x.Str + x.NInt == "a1", "form:ConcatenationOperand");
        yield return Where(x => x.Str + x.Chr == "ab", "form:ConcatenationOperand");
        yield return Where(x => "x" + x.Str == "xa");
        yield return Where(x => x.Str + "x" != "ax");
        yield return Select(x => x.Str + x.NStr2, "form:Concatenation");
        yield return Select(x => x.Str + x.Int);

        // ??.
        yield return Where(x => (x.NStr ?? "none") == "none", "form:Coalesce");
        yield return Where(x => (x.NStr ?? x.NStr2) == "a", "form:Coalesce");
        yield return Where(x => (x.NStr ?? x.Str2) != "a", "form:Coalesce");
        yield return Where(x => (x.NInt ?? 5) > 1, "form:Coalesce");
        yield return Select(x => x.NStr ?? "none", "form:Coalesce");

        // A ?? inside a ??, on the right, which is how C# reads a ?? b ?? c, on the left and on
        // both sides: the provider's queries write ISNULL around the operands before, whatever
        // the grouping, and the null test over all of them in one group (#519).
        yield return Select(x => x.NStr ?? x.NStr2 ?? "none", "form:Coalesce");
        yield return Select(x => (x.NStr ?? x.NStr2) ?? "none", "form:Coalesce");
        yield return Select(x => x.NStr ?? x.NStr2 ?? x.NStr3 ?? x.Str, "form:Coalesce");
        yield return Where(x => (x.NStr ?? x.NStr2 ?? x.Str) == "a", "form:Coalesce");
        yield return Where(x => (x.NStr ?? x.NStr2 ?? x.NStr3) == "a", "form:Coalesce");
        yield return Where(x => (x.NStr ?? x.NStr2 ?? x.NStr3) != "a", "form:Coalesce");
        yield return Where(x => ((x.NStr ?? x.NStr2) ?? x.NStr3) != "a", "form:Coalesce");
        yield return Where(x => ((x.NStr ?? x.NStr2) ?? (x.NStr3 ?? "none")) == "none", "form:Coalesce");
        yield return Where(x => (x.NStr ?? x.NStr2 ?? x.NStr3) == null);
        yield return Where(x => (x.NInt ?? x.NInt2 ?? 5) > 1, "form:Coalesce");
        yield return Where(x => !((x.NInt ?? x.NInt2 ?? 5) > 1));
        yield return Where(x => x.Str + (x.NStr ?? x.NStr2 ?? x.NStr3) == "ab", "form:ConcatenationOperand");

        // Operands that are not all stored as their type is by itself: COALESCE, which does not cut
        // the second off at the first one's length (#535).
        yield return Select(x => x.Short20 ?? "none", "form:Coalesce");
        yield return Select(x => x.NStr ?? x.Short20, "form:Coalesce");
        yield return Select(x => x.NStr ?? x.Short20 ?? x.Str, "form:Coalesce");
        yield return Select(x => x.Stated ?? "none", "form:Coalesce");
        yield return Select(x => x.Precise ?? 5.5m, "form:Coalesce");
        yield return Select(x => x.NDecimal ?? x.Precise, "form:Coalesce");
        yield return Select(x => x.NInt ?? x.Long, "form:Coalesce");
        yield return Select(x => x.Short20 ?? "a text of more than twenty characters", "form:Coalesce");
        yield return Select(x => (long?)x.NInt ?? x.Long, "form:Coalesce");
        yield return Where(x => (x.Short20 ?? x.Str) == "a", "form:Coalesce");
        yield return Where(x => x.Str + x.Short20 == "ab", "form:ConcatenationOperand");
        yield return Where(x => x.Str + (object)x.Str2 == "ab", "form:ConcatenationOperand");
        yield return Where(x => x.Str + (object?)x.NStr2 == "ab", "form:ConcatenationOperand");

        // A concatenation inside a concatenation, on the right and on both sides: joined from
        // left to right in the provider's queries, whatever the grouping (#519).
        yield return Select(x => x.Str + (x.Str2 + x.NStr2), "form:Concatenation");
        yield return Where(x => x.Str + (x.Str2 + x.NStr2) == "abc", "form:Concatenation");
        yield return Where(x => (x.Str + x.Str2) + (x.NStr2 + "x") != "abcx", "form:Concatenation");
        yield return Where(x => x.Str + (x.Int + x.Str2) == "a1b", "form:Concatenation");
        yield return Where(x => x.Str + (x.Str2 + x.NInt) == "ab1", "form:Concatenation");

        // A value beside no column: the spelling's own literal, for each type it has one of.
        yield return Where(x => (x.NStr ?? "it's {x}") == "a", "literal:String");
        yield return Where(x => (x.NBool ?? true) == true, "literal:Boolean");
        yield return Where(x => (x.NChr ?? 'A') == 'B');
        yield return Where(x => x.Str + 'A' == "aA", "literal:Char");
        yield return Where(x => x.Str + 5 == "a5");
        // In a condition the text of these two is refused, being another than C#'s (#518).
        yield return Select(x => x.Str + 5.5);
        yield return Select(x => x.Str + true);
        yield return Where(x => (x.NInt ?? 5) == 6, "literal:Int32");
        yield return Where(x => (x.NInt ?? -5) == 6, "literal:Int32");
        yield return Where(x => (x.NLong ?? 5L) == 6L, "literal:Int64");
        yield return Where(x => (x.NShort ?? (short)5) == x.Short, "literal:Int16");
        yield return Where(x => (x.NByte ?? (byte)5) == x.Byte, "literal:Byte");
        yield return Where(x => (x.NShort ?? (short)5) == 6);
        yield return Where(x => (x.NByte ?? (byte)5) == 6);
        yield return Where(x => (x.NDecimal ?? 5.5m) == 6.5m, "literal:Decimal");
        yield return Where(x => (x.NDecimal ?? 5m) == 6m, "literal:Decimal");
        yield return Where(x => (x.NDouble ?? 5.5) == 6.5, "literal:Double");
        yield return Where(x => (x.NDouble ?? 5d) == 1e30, "literal:Double");
        yield return Where(x => (x.NDouble ?? 0.1) == -1e-7, "literal:Double");
        yield return Where(x => (x.NFloat ?? 5.5f) == 6.5f, "literal:Single");
        yield return Where(x => (x.NFloat ?? 0.1f) == 6f, "literal:Single");

        // A value compared with a column: the mapping's literal, for each type of column.
        yield return Where(x => x.Str == "a");
        yield return Where(x => x.Chr == 'A');
        yield return Where(x => x.Int == 5);
        yield return Where(x => x.Long == 5L);
        yield return Where(x => x.Short == 5);
        yield return Where(x => x.Byte == 5);
        yield return Where(x => x.Decimal == 5.5m);
        yield return Where(x => x.Double == 5.5);
        yield return Where(x => x.Float == 5.5f);
        yield return Where(x => x.Guid == new Guid("00000000-0000-0000-0000-000000000005"));
        yield return Where(x => x.Date > new DateTime(2026, 1, 1));
        yield return Where(x => x.NDate == null);
        yield return Where(x => x.Day == new DateOnly(2026, 1, 1));
        yield return Where(x => x.Time < new TimeOnly(12, 0));
        yield return Where(x => x.Moment >= new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        yield return Where(x => x.State == SweptState.Final);
        yield return Where(x => x.Stage != SweptState.Final);

        // A column the compiler widened, a value that stands first, and two columns.
        yield return Where(x => x.Int == 5L);
        yield return Where(x => x.Short > 3);
        yield return Where(x => x.Byte < 200);
        yield return Where(x => x.Long > x.Int);
        yield return Where(x => 5 < x.Int);
        yield return Where(x => x.Int > x.NInt);
        yield return Where(x => x.Str == x.Str2);
    }

    private static SweptCase Where(Expression<Func<SweptRow, bool>> condition, params string[] constructs)
        => new($"condition: {condition.Body}", true, condition, Set(constructs));

    private static SweptCase Select<T>(Expression<Func<SweptRow, T>> value, params string[] constructs)
        => new($"value: {value.Body}", false, value, Set(constructs));

    private static object ArgumentSample(Type type, int position) => type switch
    {
        _ when type == typeof(int)    => position == 0 ? 1 : 3,
        _ when type == typeof(string) => position == 0 ? "-" : "",
        _ => throw new InvalidOperationException($"No argument sample for {type.Name}; add one so the method is swept."),
    };

    public static string MethodKey(MethodInfo method)
        => $"method:{method.DeclaringType!.Name}.{method.Name}({string.Join(",", method.GetParameters().Select(p => p.ParameterType.Name))})";

    public static string MemberKey(MemberInfo member) => $"member:{member.DeclaringType!.Name}.{member.Name}";

    private static IReadOnlySet<string> Set(params string[] items) => new HashSet<string>(items);

    // ── The two sides ──

    private static IReadOnlyList<SweptResult> Run()
    {
        using var context = Context();
        return [.. Catalogue().Select(row => Result(row, context))];
    }

    private static SweptResult Result(SweptCase row, DbContext context)
    {
        string package;
        try
        {
            package = row.IsCondition
                ? Spelled.Condition((Expression<Func<SweptRow, bool>>)row.Lambda.InMarker(), Configure)
                : Spelled.Value<SweptRow>(row.Lambda.InMarker(), Configure);
        }
        catch (NotSupportedException refused)
        {
            return new SweptResult(row, null, null, refused.Message, false);
        }

        var efCore = EfCoreSql(context, row);
        bool agree;
        try
        {
            agree = TSqlShape.Of(package) == TSqlShape.Of(efCore);
        }
        catch (FormatException)
        {
            agree = false;
        }

        return new SweptResult(row, package, efCore, null, agree);
    }

    /// <summary>The condition, or the value, of the query EF Core's provider writes for the row's lambda: without the table's alias, and with each parameter's value in its place.</summary>
    public static string EfCoreSql(DbContext context, SweptCase row)
    {
        var set = context.Set<SweptRow>();
        var query = row.IsCondition
            ? set.Where((Expression<Func<SweptRow, bool>>)row.Lambda).ToQueryString()
            : ((IQueryable)typeof(Queryable).GetMethods()
                .Single(m => m.Name == nameof(Queryable.Select) && m.GetParameters()[1].ParameterType.GetGenericArguments()[0].GetGenericArguments().Length == 2)
                .MakeGenericMethod(typeof(SweptRow), row.Lambda.ReturnType)
                .Invoke(null, [set, row.Lambda])!).ToQueryString();

        var parameters = Regex.Matches(query, @"^DECLARE (@\w+) [^=]+ = (.+);\r?$", RegexOptions.Multiline)
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
        query = Regex.Replace(query, @"^DECLARE .*\r?\n", "", RegexOptions.Multiline).Trim();

        var part = row.IsCondition
            ? query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..]
            : Regex.Match(query, @"^SELECT (.*?)\s+FROM \[Rows\]", RegexOptions.Singleline).Groups[1].Value;

        part = Regex.Replace(part, @"\[[a-z]\d*\]\.", "");
        part = Regex.Replace(part, @"@\w+", match => parameters.TryGetValue(match.Value, out var value) ? value : match.Value);
        return Regex.Replace(part, @"\s+", " ").Trim();
    }
}
