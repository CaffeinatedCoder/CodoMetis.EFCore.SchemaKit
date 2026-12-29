using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

/// <summary>An enum whose value is the code of a char and a number of the rows.</summary>
public enum KindLevel { None = 0, One = 1, Final = 65 }

/// <summary>A row with a value of each kind, and two chars.</summary>
public sealed class KindRow
{
    public int Id { get; set; }
    public string Str { get; set; } = "";
    public string? NStr { get; set; }
    public string Txt { get; set; } = "";
    public char Chr { get; set; }
    public char? NChr { get; set; }

    /// <summary>Stored as its number.</summary>
    public char ChN { get; set; }
    public int Int { get; set; }
    public int? NInt { get; set; }
    public short Short { get; set; }
    public long Long { get; set; }
    public uint? NUint { get; set; }
    public bool Bool { get; set; }
    public decimal Dec { get; set; }
    public double Dbl { get; set; }
    public Guid Guid { get; set; }
    public DateTime Date { get; set; }
    public DateOnly Day { get; set; }
    public DateTimeOffset At { get; set; }
    public TimeOnly Clock { get; set; }
    public TimeSpan Span { get; set; }

    /// <summary>Of no kind a database is said to keep apart (<c>Conversions.Kind</c>).</summary>
    public byte[] Bytes { get; set; } = [];
}

/// <summary>
/// Every kind of value beside every other, in each place a lambda puts one beside another (#623): what C#
/// takes without a word, the code of a char and any two things under <c>object</c>. The four shapes the
/// issue began with were four of some 2,600 that a server answered otherwise and 2,100 it refused.
/// </summary>
internal static class KindsFamily
{
    private static readonly string[] Atoms =
        ["x.Str", "x.NStr", "x.Chr", "x.NChr", "x.ChN", "x.Int", "x.NInt", "x.Short", "x.Long", "x.NUint", "x.Bool", "x.Dec", "x.Dbl", "x.Guid", "x.Date", "x.Day", "x.At", "x.Clock", "x.Span", "(x.NChr ?? 'A')", "x.Str.Length", "(x.Str + \"\")", "((object?)x.NInt ?? x.Short)"];

    private static readonly string[] Casts = ["", "(int)", "(int?)", "(long)", "(long)(int)", "(object)", "(object)(int)", "(char)"];

    private static readonly string[] Values =
        ["'A'", "65", "(short)65", "65L", "(long?)65L", "\"A\"", "(char?)'A'", "(int?)65", "(object)65", "(object)'A'", "(object)\"A\"", "65.0", "65m", "(byte)65",
         "(object)65m", "(object)65.5m", "(object)65.5", "(object)0.1", "(object)70000", "(object)65ul", "(object)70000ul", "(object)-1", "(object)5000000000L", "(object)\"65\"", "(object)true", "(object)Guid.Empty", "(object)new DateOnly(2026, 1, 1)", "(object)new TimeOnly(1, 0)", "(object)new TimeSpan(1, 0, 0)", "(object)KindLevel.Final", "(object)KindLevel.One", "(object)0.1m", "(object)double.NaN", "(object)double.PositiveInfinity"];

    // Every expression under each cast, and through a nullable of a number: its Value, and whether it has one.
    private static readonly List<string> Sides =
        [.. from atom in Atoms from cast in Casts select cast + atom, .. Atoms.Select(atom => $"((int?){atom})!.Value"), .. Atoms.Select(atom => $"((long?)(int?){atom})!.Value"), .. Atoms.Select(atom => $"((int?){atom}).HasValue"),
         // The Value of a ?? of two columns, which hid the two from what asks about a column (#754).
         "(x.NInt ?? (int?)x.Short)!.Value", "(object)(x.NInt ?? (int?)x.Short)!.Value", "(x.NChr ?? (char?)x.Chr)!.Value", "(object)(int)(x.NChr ?? (char?)x.Chr)!.Value"];

    // A ?? that is an object to C#, of two integers, of an integer and another number, and of two chars or
    // texts: its type says nothing, and its operands do (#643).
    private static readonly string[] BehindObject =
        ["((object?)x.NInt ?? x.Short)", "((object?)x.NInt ?? x.NUint)", "(((object?)x.NInt ?? x.NUint) ?? x.Long)", "((object?)x.NInt ?? 5)", "((object?)x.NInt ?? x.Dbl)", "((object?)x.NInt ?? x.Dec)", "((object?)x.NInt ?? 5.5m)", "((object?)x.NInt ?? 5m)", "((object?)x.NInt ?? 5.0)", "((object?)x.NInt ?? 5.5)", "(x.NInt ?? 5.0)", "(x.NInt ?? 5.5)", "(x.NInt ?? 5f)", "((object?)x.NChr ?? x.Chr)", "((object?)x.NChr ?? x.Str)", "((object?)x.NStr ?? 'A')"];

    /// <summary>The conditions, without <c>x =&gt;</c>. The grid crosses blindly: what does not compile is no row.</summary>
    public static IEnumerable<string> Conditions()
    {
        foreach (var behind in BehindObject)
        {
            foreach (var side in BehindObject.Concat(["(object)(int)x.Chr", "(object)(int?)x.NChr", "(object)(long)(int)x.Chr", "(object)((int?)x.NChr)!.Value", "(object)x.Chr", "(object)(int)(x.NChr ?? 'A')", "(object)x.Int", "(object)x.Str"]))
            {
                yield return $"{side} == {behind}";
                yield return $"{behind} != {side}";
                yield return $"({behind} ?? {side}) == {side}";
            }

            foreach (var value in Values.Where(value => value.StartsWith("(object)", StringComparison.Ordinal)))
            {
                yield return $"{behind} == {value}";
                yield return $"{value} != {behind}";
                yield return $"({behind} ?? {value}) == {behind}";
            }
        }

        // A text beside a column that is none: PostgreSQL reads the literal as the column's type, 'A' as
        // the byte 65 (#636). Beside any other value the server has no operator.
        foreach (var text in Values.Where(value => value.Contains("'A'") || value.Contains('"')))
        foreach (var bytes in new[] { "(object)x.Bytes", "((object?)x.Bytes ?? x.Bytes)" })
        {
            yield return $"{bytes} == {text}";
            yield return $"{text} != {bytes}";
            yield return $"({bytes} ?? {text}) == {text}";
            yield return $"({bytes} ?? {text}) == {bytes}";
            yield return $"({text} ?? {bytes}) == {text}";
        }

        // A text column behind an interface, which is a text all the same.
        foreach (var side in new[] { "((System.Collections.Generic.IEnumerable<char>?)x.NStr ?? x.Str)", "((IComparable?)x.NStr ?? x.Str)" })
        foreach (var text in new[] { "\"A\"", "\"5\"" })
        {
            yield return $"{side} == {text}";
            yield return $"{text} != {side}";
        }

        foreach (var left in Sides)
        {
            yield return left;
            foreach (var right in Sides) yield return $"{left} == {right}";
            foreach (var right in Sides.Where(side => side.Contains("Chr") || left.Contains("Chr"))) yield return $"{left} < {right}";
            foreach (var value in Values)
            {
                yield return $"{left} == {value}";
                yield return $"{left} >= {value}";
                yield return $"{value} != {left}";
            }

            foreach (var text in new[] { "A65", "AA", "A5" })
            {
                yield return $"x.Str + {left} == \"{text}\"";
                yield return $"{left} + x.Str == \"{text}\"";
            }

            yield return $"x.Txt.Substring({left}) == \"q\"";
            yield return $"x.Txt.Substring({left}).Length > 40";
            yield return $"x.Txt.Substring(0, {left}).Length == 65";
            yield return $"x.Str.Replace(\"A\", {left}) == \"A\"";
            foreach (var right in Atoms.Concat(Atoms.Select(atom => "(object)" + atom)).Concat(Values)) yield return $"({left} ?? {right}) == {left}";
        }
    }

    /// <summary>
    /// SQL written by hand whose type says it is a char, under each cast and beside a value, a char and a
    /// number. C# cannot run it, so no database is asked: it is not judged, and its text is what it was.
    /// </summary>
    public static IEnumerable<string> ByHand()
        => from raw in new[] { "Sql.Raw<char>(\"{Chr}\")", "Sql.Raw<char?>(\"{NChr}\")" }
           from cast in (string[])[.. Casts, "(char?)", "(IComparable)", "(char)(char?)", "(int?)(char?)"]
           from other in (string[])[.. Values, "x.Chr", "x.NChr", "x.Int", "(IComparable)70000", "(IComparable)65m", "70000", "70000L", "null"]
           from op in new[] { "==", "!=" }
           select $"{cast}{raw} {op} {other}";

    /// <summary>The same as keys: each by itself, joined to a text, handed to a method and in a <c>??</c>.</summary>
    public static IEnumerable<string> Keys()
    {
        foreach (var text in new[] { "\"A\"", "(object)\"A\"", "'A'" })
        {
            yield return $"(object?)x.Bytes ?? {text}";
            yield return $"((object?)x.Bytes ?? x.Bytes) ?? {text}";
        }

        foreach (var left in Sides)
        {
            yield return left;
            yield return $"x.Str + {left}";
            yield return $"{left} + x.Str";
            yield return $"x.Txt.Substring({left})";
            foreach (var right in Atoms.Concat(Values)) yield return $"{left} ?? {right}";
        }
    }

    /// <summary>'A' is 65 and '5' is 53, so that a code, a character and a digit are told apart.</summary>
    internal static List<KindRow> Rows()
    {
        var text = string.Concat(Enumerable.Range(0, 100).Select(i => (char)('a' + i % 26)));
        return [Row(1, "A", "A", 'A', 'A', 65, 65), Row(2, "A", "5", '5', '5', 5, 5), Row(3, "5", null, 'A', null, 5, null), Row(4, "A", null, '5', null, 53, null), Row(5, "A65", "65", 'A', 'A', 1, 65), Row(6, "", "A", '5', 'A', 0, 0)];

        KindRow Row(int id, string str, string? nStr, char chr, char? nChr, int number, int? nNumber) => new()
        {
            Id = id, Str = str, NStr = nStr, Txt = text, Chr = chr, NChr = nChr, ChN = chr, Int = number, NInt = nNumber, Short = (short)number, Long = number, NUint = (uint?)nNumber,
            Bool = number == 5, Dec = number, Dbl = number, Guid = Guid.Empty, Date = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Day = new DateOnly(2026, 1, id), At = new DateTimeOffset(2026, 1, id, 0, 0, 0, TimeSpan.Zero), Clock = new TimeOnly(id, 0), Span = new TimeSpan(id, 0, 0), Bytes = System.Text.Encoding.ASCII.GetBytes(str),
        };
    }

    /// <summary>What C# and the database say of one condition: the rows, by their id, or null for C# where it throws.</summary>
    internal sealed record Answer(string Lambda, string Sql, string? InCSharp, string? InTheDatabase, string? Refusal, bool ComparesReferences)
    {
        /// <summary>
        /// Under <c>object</c> C# compares two references, which no two boxes share; a database and EF
        /// Core's query compare the values, so that is what a lambda with such a comparison is held to
        /// (<see cref="ByValue" />): 65.5 beside an int was made 66, and the rows with 66 were found (#625).
        /// </summary>
        public bool IsRight => Refusal is null && (InCSharp is null || InCSharp == InTheDatabase);

        public override string ToString() => $"{Lambda}\n    {Sql}: {Refusal ?? $"true of [{InTheDatabase}] in the database, and of [{InCSharp}] in C#"}";
    }

    /// <summary>Every condition of the family the translator takes, run on the database the options name.</summary>
    /// <param name="options">The provider and the database, which gets the one table.</param>
    /// <param name="written">Whether the SQL is one the database is asked: PostgreSQL's spelling has a cast SQLite does not read.</param>
    public static List<Answer> Ask(DbContextOptions options, Func<string, bool> written)
    {
        using var context = new Kinds(options);
        return Ask(context, "kinds", Rows(), row => row.Id, Compiled.Value, written);
    }

    /// <summary>Whether the family asks for a condition, whatever becomes of it.</summary>
    public static bool Holds(string lambda) => Compiled.Value.Exists(asked => asked.Text == lambda);

    /// <summary>Every condition with what the model refuses it for in <see cref="Sql.Unchecked{T}" /> and outside it, null where it is taken, in PostgreSQL's spelling.</summary>
    public static List<(string Text, LambdaExpression Lambda, string? Inside, string? Outside)> InsideAndOutsideTheMarker()
    {
        using var context = new Kinds(Options().UseNpgsql("Host=nowhere").Options);
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(KindRow))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        return [.. Compiled.Value.Select(asked => (asked.Text, (LambdaExpression)asked.Lambda, Refused(asked.Lambda.InMarker()), Refused(asked.Lambda)))];

        string? Refused(LambdaExpression lambda)
        {
            try
            {
                UnboundLambda.Of(lambda, Shipped.Spelling, isPredicate: true).Translate(facts);
                return null;
            }
            catch (NotSupportedException refusal)
            {
                return refusal.Message;
            }
        }
    }

    /// <summary>Each condition over one table that the translator takes, run on the context's database, which gets the table and the rows.</summary>
    internal static List<Answer> Ask<TRow>(DbContext context, string table, List<TRow> rows, Func<TRow, int> id, IEnumerable<(string Text, Expression<Func<TRow, bool>> Lambda)> conditions,
                                           Func<string, bool> written, Action<string, Expression<Func<TRow, bool>>, NotSupportedException>? refused = null)
        where TRow : class
    {
        context.Database.OpenConnection();
        foreach (var statement in context.Database.GenerateCreateScript().Split(";\n", StringSplitOptions.RemoveEmptyEntries).Where(statement => !string.IsNullOrWhiteSpace(statement)))
            context.Database.ExecuteSqlRaw(statement);
        context.AddRange(rows);
        context.SaveChanges();

        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(TRow))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        var connection = context.Database.GetDbConnection();
        List<Answer> answers = [];
        foreach (var (text, lambda) in conditions)
        {
            string sql;
            try
            {
                // As a declaration does it: checked at the call with every value read, then from the model.
                sql = System.Text.RegularExpressions.Regex.Replace(UnboundLambda.Of(lambda.InMarker(), Shipped.Spelling, isPredicate: true).Translate(facts), @"\{(\w+)\}", "\"$1\"");
            }
            catch (NotSupportedException refusal)
            {
                refused?.Invoke(text, lambda, refusal);
                continue;
            }
            catch (Exception e)
            {
                // Nothing but a refusal may leave the translator.
                answers.Add(new Answer(text, "", null, null, $"threw {e.GetType().Name}, {e.Message}", false));
                continue;
            }

            if (!written(sql)) continue;

            var (says, comparesReferences) = InCSharp(lambda, rows, id);
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT \"Id\" FROM {table} WHERE {sql} ORDER BY \"Id\"";
                using var reader = command.ExecuteReader();
                List<int> found = [];
                while (reader.Read()) found.Add(reader.GetInt32(0));
                answers.Add(new Answer(text, sql, says, string.Join(",", found), null, comparesReferences));
            }
            catch (System.Data.Common.DbException e)
            {
                answers.Add(new Answer(text, sql, says, null, $"refused, {e.SqlState ?? e.Message}", comparesReferences));
            }
        }

        return answers;
    }

    /// <summary>The rows C# says a condition is true of, by their id, or null where it throws, and whether it compares references.</summary>
    internal static (string? Rows, bool ComparesReferences) InCSharp<TRow>(Expression<Func<TRow, bool>> lambda, List<TRow> rows, Func<TRow, int> id)
    {
        var references = new ByValue();
        try
        {
            var holds = ((Expression<Func<TRow, bool>>)references.Visit(lambda)).Compile(preferInterpretation: true);
            return (string.Join(",", rows.Where(holds).Select(id)), references.Found);
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException or ArgumentOutOfRangeException)
        {
            // (int)x.NChr of a row without one: C# has no answer.
            return (null, references.Found);
        }
    }

    /// <summary>A lambda with every comparison of two references made one of the values.</summary>
    private sealed class ByValue : ExpressionVisitor
    {
        public bool Found { get; private set; }

        protected override Expression VisitBinary(BinaryExpression node)
        {
            if (node.NodeType is not (ExpressionType.Equal or ExpressionType.NotEqual) || node.Method is not null || node.Left.Type.IsValueType)
                return base.VisitBinary(node);

            Found = true;
            Expression equal = Expression.Call(((Func<object?, object?, bool>)AreEqual).Method, Visit(node.Left)!, Visit(node.Right)!);
            return node.NodeType == ExpressionType.Equal ? equal : Expression.Not(equal);
        }

        // Two of one kind, of whatever type each is: 65 and 65m, "A" and 'A'.
        private static bool AreEqual(object? left, object? right) => (left, right) switch
        {
            (null, null)                        => true,
            (null, _) or (_, null)              => false,
            (Enum level, not Enum)              => AreEqual(Convert.ToInt32(level, System.Globalization.CultureInfo.InvariantCulture), right),
            (not Enum, Enum level)              => AreEqual(left, Convert.ToInt32(level, System.Globalization.CultureInfo.InvariantCulture)),
            (string or char, string or char)    => left.ToString() == right.ToString(),
            _ when IsNumber(left) && IsNumber(right) => left is double or float || right is double or float
                                                       ? Convert.ToDouble(left, System.Globalization.CultureInfo.InvariantCulture).Equals(Convert.ToDouble(right, System.Globalization.CultureInfo.InvariantCulture))
                                                       : Convert.ToDecimal(left, System.Globalization.CultureInfo.InvariantCulture) == Convert.ToDecimal(right, System.Globalization.CultureInfo.InvariantCulture),
            _ when IsMoment(left) && IsMoment(right) && left.GetType() != right.GetType() => Moment(left) == Moment(right),
            _                                   => left.Equals(right),
        };

        private static bool IsMoment(object value) => value is DateTime or DateTimeOffset or DateOnly;

        private static bool IsNumber(object value) => value is sbyte or byte or short or ushort or int or uint or long or ulong or decimal or double or float;

        private static DateTime Moment(object value) => value switch
        {
            DateTime date         => date,
            DateTimeOffset offset => offset.UtcDateTime,
            DateOnly day          => day.ToDateTime(TimeOnly.MinValue),
            _                     => throw new InvalidOperationException($"No moment: {value.GetType()}"),
        };
    }

    private sealed class Kinds(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<KindRow>(kinds =>
        {
            kinds.ToTable("kinds").Property(x => x.Id).ValueGeneratedNever();
            kinds.Property(x => x.ChN).HasConversion<int>();
        });
    }

    public static DbContextOptionsBuilder Options() => new DbContextOptionsBuilder().ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

    private static readonly Lazy<List<(string Text, Expression<Func<KindRow, bool>> Lambda)>> Compiled = new(() => Compile(Conditions()));

    /// <summary>The conditions C# takes, as lambdas.</summary>
    internal static List<(string Text, Expression<Func<KindRow, bool>> Lambda)> Compile(IEnumerable<string> conditions)
    {
        var rows = Analyzers.AnalyzerGrid.Compiling(conditions.Select(condition => new Analyzers.AnalyzerGrid.Row(true, "x => " + condition)), nameof(KindRow), "").Select(row => row.Lambda).ToList();
        var source = new StringBuilder("using System; using System.Linq.Expressions; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;\n");
        for (var i = 0; i < rows.Count; i++)
            source.AppendLine($"public static class M{i} {{ public static Expression<Func<KindRow, bool>> R() => {rows[i]}; }}");

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Append(typeof(KindRow).Assembly.Location).Distinct()
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path));
        using var stream = new MemoryStream();
        var emitted = CSharpCompilation.Create("Kinds" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(source.ToString())], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(stream);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(5)));

        var assembly = Assembly.Load(stream.ToArray());
        return [.. rows.Select((row, i) => (row, (Expression<Func<KindRow, bool>>)assembly.GetType($"M{i}")!.GetMethod("R")!.Invoke(null, null)!))];
    }
}
