using System.Collections;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>A row with a column of any type, the same value held by a value object, and a text and a number to stand beside it.</summary>
public sealed class ValueRow<T, TValue>
    where TValue : notnull
{
    public int Id { get; set; }
    public T C { get; set; } = default!;

    /// <summary>The same value in a second column of the type, for a <c>??</c> of two.</summary>
    public T P { get; set; } = default!;

    /// <summary>The same value in a column that cannot be null: what stands beside another operand is written with no <c>coalesce</c> then.</summary>
    public TValue N { get; set; } = default!;

    public HeldValue<TValue>? M { get; set; }
    public string Text { get; set; } = "z";
    public int Number { get; set; } = 7;
}

/// <summary>A value object whose converter stores its member and nothing else.</summary>
public sealed record HeldValue<TValue>(TValue Value);

/// <summary>
/// A value, or a second operand, beside a column of every store type, as data (#691): the store types and the
/// C# types a provider maps to each, the values of each, and the places a value or an operand
/// stands in. Each combination is a cell, and nobody chooses one. A type, a value and a place are one line each.
/// </summary>
/// <remarks>
/// <para>
/// The oracle is the compiled lambda over the rows as they are read back, never EF Core's query, which has the same
/// literal and the same operator. A key over a concatenation alone is held to that query instead, by its values and by
/// the planner, since such a key is there to serve it (#518, #688). Where EF Core has none that runs, a key
/// is asked whether it is a text at all. A cell is right, refused by the package before there is a
/// migration, rejected by the server, or wrong in silence, and the last two stand on a list with their issue.
/// </para>
/// <para>
/// The package's word is in one file, the text it writes for each cell, and the server's in one for each version,
/// the cells that are not right. The first is held without a server, so the second is about the
/// texts the package writes today.
/// </para>
/// </remarks>
internal static class ValueGrid
{
    /// <summary>A cell of a column: a place, the value in it by its number, or 0 for a place without one, and the lambda as it is declared and as it is meant.</summary>
    /// <param name="IsKey">Whether the lambda is a key, and not a condition.</param>
    /// <remarks>
    /// It is declared inside <c>Sql.Unchecked</c>: the grid asks what is written beside a column whether the package takes the
    /// pair by default or not, and a pair is on the package's list because the grid has it (#715).
    /// </remarks>
    public sealed record Cell(string Place, int Value, LambdaExpression Declared, LambdaExpression Meant, bool IsKey)
    {
        /// <summary>The lambda as a consumer declares it who does not say that nobody has measured it.</summary>
        public LambdaExpression Unmarked { get; } = Declared;

        public LambdaExpression Declared { get; } = Declared.InMarker();

        /// <summary>Whether the cell is a key over a concatenation, whose oracle is EF Core's query and not C# (#518, #688).</summary>
        public bool IsTheQuerys => IsKey && Value == 0;

        public string Name => Value == 0 ? Place : $"{Place} {Value}";
    }

    /// <summary>A column: a store type and the C# type of its property, with the values beside it.</summary>
    public abstract class Column(string store, Type clr, IReadOnlyList<object> values, string? twin, Type? through)
    {
        /// <summary>The type of a <c>HasConversion&lt;T&gt;()</c> on the property, where the model comes to the column by one (#766).</summary>
        public Type? Through { get; } = through;

        public string Store { get; } = store;

        /// <summary>The column this one is under another name of its store type, <c>ltree</c> for <c>ext.ltree</c>: what is said of the one has to be said of the other (#715).</summary>
        public string? Twin { get; } = twin;

        public Type Clr { get; } = clr;

        /// <summary>The values, numbered from one. A row holds each that the column takes, under its number.</summary>
        public IReadOnlyList<object> Values { get; } = values;

        public string Name => $"{Store} {Short(Clr)}{(Through is null ? "" : $" by {Short(Through)}")}";

        public abstract IReadOnlyList<Cell> Cells { get; }

        /// <summary>The entity type, in the table <c>rows</c>. The member is left out where no mapping takes the value object.</summary>
        public abstract EntityTypeBuilder Configure(ModelBuilder modelBuilder);

        /// <summary>A row with the value of a number, or with none for the number behind the last.</summary>
        public abstract object Row(int id);

        /// <summary>The row of a number as a context reads it.</summary>
        public abstract object Read(DbContext context, int id);

        /// <summary>Puts a value into a row, and one into the column that cannot be null.</summary>
        public abstract void Hold(object row, object? value, object required);

        /// <summary>The numbers of the rows a condition is true of in C#, but for those it throws for, and which those are.</summary>
        public abstract (string Rows, IReadOnlySet<int> Thrown) True(Cell cell, IReadOnlyList<object> rows);

        /// <summary>The key of each row in C#.</summary>
        public abstract IReadOnlyList<object?> Keys(Cell cell, IReadOnlyList<object> rows);

        /// <summary>EF Core's query that orders the rows by a key, or null where it has none.</summary>
        public abstract string? QueryBy(Cell cell, DbContext context);

        /// <summary>The numbers of the rows EF Core's own query returns for a condition, with its value as a constant or in a variable, or why there is none.</summary>
        public abstract (string? Rows, string? Refusal) Queried(Cell cell, DbContext context, bool inAVariable = false);

        public abstract int IdOf(object row);

        /// <summary>The value a reader is at, as the C# type.</summary>
        public abstract object Read(DbDataReader reader);

        /// <summary>Hands a condition of the grid to a declaration's factory, which is generic in the entity type.</summary>
        public abstract Predicate Where(LambdaExpression condition, IFactory factory);

        /// <summary>The column under another name of its store type.</summary>
        public Column Named(string store) => Of(store, Clr, Values, Name);

        public static Column Of(string store, Type clr, IReadOnlyList<object> values, string? twin = null, Type? through = null)
            => (Column)Activator.CreateInstance(
                typeof(Column<,>).MakeGenericType(clr.IsValueType ? typeof(Nullable<>).MakeGenericType(clr) : clr, clr), store, clr, values, twin, through)!;
    }

    public interface IFactory
    {
        Predicate Where<TRow>(Expression<Func<TRow, bool>> condition) where TRow : class;
    }

    private sealed class Column<T, TValue>(string store, Type clr, IReadOnlyList<object> values, string? twin, Type? through) : Column(store, clr, values, twin, through)
        where TValue : notnull
    {
        private readonly Lazy<IReadOnlyList<Cell>> _cells = new(() => [.. Invariant(() => Places(values, through is not null).ToList())]);

        public override IReadOnlyList<Cell> Cells => _cells.Value;

        public override EntityTypeBuilder Configure(ModelBuilder modelBuilder)
        {
            var row = modelBuilder.Entity<ValueRow<T, TValue>>().ToTable("rows");
            row.Property(x => x.Id).ValueGeneratedNever();
            row.Property(x => x.C).HasColumnType(Store).IsRequired(false);
            row.Property(x => x.P).HasColumnType(Store).IsRequired(false);
            row.Property(x => x.N).HasColumnType(Store).IsRequired();
            if (Through is not null)
                foreach (var stated in new[] { nameof(ValueRow<,>.C), nameof(ValueRow<,>.P), nameof(ValueRow<,>.N) })
                    row.Property(stated).HasConversion(Through);
            row.Property(x => x.M).HasColumnType(Store).HasConversion(v => v!.Value, v => new HeldValue<TValue>(v));
            return row;
        }

        public override object Row(int id)
        {
            var row = new ValueRow<T, TValue> { Id = id };
            Hold(row, id <= Values.Count ? Values[id - 1] : null, id <= Values.Count ? Values[id - 1] : Values[0]);
            return row;
        }

        public override void Hold(object row, object? value, object required)
        {
            var held = (ValueRow<T, TValue>)row;
            held.C = held.P = (T)value!;
            held.N = (TValue)required;
            held.M = value is null ? null : new HeldValue<TValue>((TValue)value);
        }

        public override object Read(DbContext context, int id) => context.Set<ValueRow<T, TValue>>().AsNoTracking().Single(x => x.Id == id);

        public override int IdOf(object row) => ((ValueRow<T, TValue>)row).Id;

        public override object Read(DbDataReader reader) => reader.GetFieldValue<TValue>(0);

        public override (string Rows, IReadOnlySet<int> Thrown) True(Cell cell, IReadOnlyList<object> rows)
        {
            var holds = ((Expression<Func<ValueRow<T, TValue>, bool>>)cell.Meant).Compile(preferInterpretation: true);
            List<int> found = [];
            HashSet<int> thrown = [];
            foreach (var row in rows.Cast<ValueRow<T, TValue>>())
            {
                try
                {
                    if (holds(row)) found.Add(row.Id);
                }
                catch (Exception none) when (none is NullReferenceException or InvalidOperationException)
                {
                    // The member of a value object the row has none of, or the Value of a null: C# has no answer.
                    thrown.Add(row.Id);
                }
            }

            return (string.Join(" ", found), thrown);
        }

        public override IReadOnlyList<object?> Keys(Cell cell, IReadOnlyList<object> rows)
        {
            var key = cell.Meant.Compile(preferInterpretation: true);
            return [.. rows.Select(row => key.DynamicInvoke(row))];
        }

        public override string? QueryBy(Cell cell, DbContext context)
        {
            try
            {
                return context.Set<ValueRow<T, TValue>>().OrderBy((Expression<Func<ValueRow<T, TValue>, string>>)cell.Unmarked).Select(x => x.Id).ToQueryString();
            }
            catch (Exception)
            {
                // A literal beside a column of another type gets that type's mapping, which throws in a way of its own.
                return null;
            }
        }

        public override (string? Rows, string? Refusal) Queried(Cell cell, DbContext context, bool inAVariable = false)
        {
            try
            {
                var condition = (Expression<Func<ValueRow<T, TValue>, bool>>)(inAVariable ? new InAVariable().Visit(cell.Unmarked) : cell.Unmarked);
                return (string.Join(" ", context.Set<ValueRow<T, TValue>>().Where(condition).OrderBy(x => x.Id).Select(x => x.Id).ToArray()), null);
            }
            catch (Exception refused)
            {
                return (null, refused.GetType().Name);
            }
        }

        public override Predicate Where(LambdaExpression condition, IFactory factory) => factory.Where((Expression<Func<ValueRow<T, TValue>, bool>>)condition);

        private static IEnumerable<Cell> Places(IReadOnlyList<object> values, bool isConverted)
        {
            var x = Expression.Parameter(typeof(ValueRow<T, TValue>), "x");
            var c = Expression.Property(x, nameof(ValueRow<,>.C));
            var required = Expression.Property(x, nameof(ValueRow<,>.N));
            var member = Expression.Property(Expression.Property(x, nameof(ValueRow<,>.M)), nameof(HeldValue<>.Value));

            foreach (var (name, node) in Comparisons)
            foreach (var (place, left) in new (string, Expression)[] { ("C", c), ("N", required), ("member", member) })
            {
                // A != of a column that cannot be null has no null test, and SQL Server takes no filter with one. The rest is written alike for both.
                if (Compared(node, left, values[0]) is null || place is "N" && node is not ExpressionType.NotEqual) continue;
                for (var i = 0; i < values.Count; i++)
                    if (Condition($"{place} {name}", i + 1, value => Compared(node, left, value)!, values[i]) is { } cell) yield return cell;
            }

            // The value object by itself, whose converter makes the value and the provider's the column (#766).
            if (isConverted)
                foreach (var (name, node) in Comparisons.Where(comparison => comparison.Node is ExpressionType.Equal or ExpressionType.NotEqual))
                    for (var i = 0; i < values.Count; i++)
                        yield return Condition($"M {name}", i + 1, value => Expression.MakeBinary(node, Expression.Property(x, nameof(ValueRow<,>.M)), Expression.Constant(new HeldValue<TValue>((TValue)value))), values[i])!;

            for (var i = 0; i < values.Count; i++)
            {
                var (or, id) = (Expression.Coalesce(c, Expression.Constant(values[i], typeof(TValue))), i + 1);
                yield return new Cell("key C ??", id, Expression.Lambda(or, x), Expression.Lambda(or, x), IsKey: true);
                if (Compared(ExpressionType.Equal, or, values[i]) is not null) yield return Condition("(C ??) ==", id, value => Compared(ExpressionType.Equal, or, value)!, values[i])!;
            }

            // A ?? of two columns and no value, under a nullable's Value where the type has one, which hid the two from every rule about a column beside a value (#754).
            var two = Expression.Coalesce(c, Expression.Property(x, nameof(ValueRow<,>.P)));
            var (both, either) = Nullable.GetUnderlyingType(typeof(T)) is null ? ("(C ?? P)", (Expression)two) : ("(C ?? P).Value", Expression.Property(two, nameof(Nullable<>.Value)));
            for (var i = 0; i < values.Count; i++)
                if (Compared(ExpressionType.Equal, either, values[i]) is not null) yield return Condition($"{both} ==", i + 1, value => Compared(ExpressionType.Equal, either, value)!, values[i])!;

            // The text C# makes of the first value that has one.
            var said = new ValueRow<T, TValue>();
            said.N = (TValue)values.FirstOrDefault(value => Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 1 }, values[0]);
            said.C = (T)(object)said.N;
            foreach (var (name, joined) in new[] { c, required }.SelectMany(column => Joined(column, Expression.Property(x, nameof(ValueRow<,>.Text)), Expression.Property(x, nameof(ValueRow<,>.Number)))))
            {
                var key = Expression.Lambda<Func<ValueRow<T, TValue>, string>>(joined, x);
                yield return new Cell("key " + name, 0, key, key, IsKey: true);

                var equal = Expression.Lambda<Func<ValueRow<T, TValue>, bool>>(Expression.Equal(joined, Expression.Constant(key.Compile(preferInterpretation: true)(said))), x);
                yield return new Cell($"{name} ==", 0, equal, equal, IsKey: false);
            }

            Cell? Condition(string place, int id, Func<object, Expression> body, object value)
            {
                var declared = Expression.Lambda<Func<ValueRow<T, TValue>, bool>>(body(value), x);
                return new Cell(place, id, declared, (LambdaExpression)new ByValue().Visit(declared), IsKey: false);
            }
        }

        private static Expression? Compared(ExpressionType node, Expression left, object value)
        {
            // The compiler compares two enums as their numbers.
            if ((Nullable.GetUnderlyingType(left.Type) ?? left.Type) is { IsEnum: true } type)
            {
                var number = Enum.GetUnderlyingType(type);
                var compared = left.Type == type ? number : typeof(Nullable<>).MakeGenericType(number);
                return Expression.MakeBinary(node, Expression.Convert(left, compared), Expression.Constant(Convert.ChangeType(value, number, CultureInfo.InvariantCulture), compared));
            }

            try
            {
                return Expression.MakeBinary(node, left, Expression.Constant(value, left.Type));
            }
            catch (InvalidOperationException)
            {
                // C# has no such operator for the type.
                return null;
            }
        }
    }

    public static readonly (string Name, ExpressionType Node)[] Comparisons =
        [("==", ExpressionType.Equal), ("!=", ExpressionType.NotEqual), ("<", ExpressionType.LessThan), (">", ExpressionType.GreaterThan)];

    // The column in a concatenation: first, second and behind a group, beside a text column, a literal and a number. "1" is a literal that is JSON too.
    // C# joins only where one side is a text, so what is none stands beside a group that is.
    private static IEnumerable<(string Name, Expression Joined)> Joined(Expression c, Expression text, Expression number)
    {
        var name = ((MemberExpression)c).Member.Name;
        yield return ($"{name} + text", Join(c, text));
        yield return ($"text + {name}", Join(text, c));
        yield return ($"{name} + \"a\"", Join(c, Expression.Constant("a")));
        yield return ($"\"a\" + {name}", Join(Expression.Constant("a"), c));
        yield return ($"{name} + \"1\"", Join(c, Expression.Constant("1")));
        yield return ($"\"1\" + {name}", Join(Expression.Constant("1"), c));
        yield return ($"{name} + (number + text)", Join(c, Join(number, text)));
        yield return ($"number + ({name} + text)", Join(number, Join(c, text)));
        yield return ($"(text + number) + {name}", Join(Join(text, number), c));
        yield return ($"{name} + ({name} + text)", Join(c, Join(c, text)));
        yield return ($"\"1\" + ({name} + text)", Join(Expression.Constant("1"), Join(c, text)));
        if (c.Type != typeof(string)) yield break;

        yield return ($"{name} + number", Join(c, number));
        yield return ($"number + {name}", Join(number, c));
        yield return ($"{name} + {name}", Join(c, c));
    }

    // As the compiler writes a + that has a text on one side.
    private static BinaryExpression Join(Expression left, Expression right)
        => left.Type == typeof(string) && right.Type == typeof(string)
            ? Expression.Add(left, right, ((Func<string, string, string>)string.Concat).Method)
            : Expression.Add(Boxed(left), Boxed(right), ((Func<object, object, string>)string.Concat).Method);

    private static Expression Boxed(Expression side) => side.Type.IsValueType ? Expression.Convert(side, typeof(object)) : side;

    /// <summary>Runs in the culture whose texts and numbers the grid is written in.</summary>
    public static T Invariant<T>(Func<T> run)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            return run();
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    // Two arrays are two references to C#, and equal to the database and to EF Core when they hold the same.
    private sealed class ByValue : ExpressionVisitor
    {
        protected override Expression VisitBinary(BinaryExpression node)
        {
            if (node.NodeType is not (ExpressionType.Equal or ExpressionType.NotEqual) || node.Method is not null || node.Left.Type.IsValueType)
                return base.VisitBinary(node);

            Expression same = Expression.Call(((Func<object?, object?, bool>)Same).Method, Expression.Convert(node.Left, typeof(object)), Expression.Convert(node.Right, typeof(object)));
            return node.NodeType == ExpressionType.Equal ? same : Expression.Not(same);
        }
    }

    private sealed class InAVariable : ExpressionVisitor
    {
        protected override Expression VisitConstant(ConstantExpression node)
            => Expression.Field(Expression.Constant(Activator.CreateInstance(typeof(System.Runtime.CompilerServices.StrongBox<>).MakeGenericType(node.Type), node.Value)), "Value");
    }

    /// <summary>Whether two values are one, by what they hold.</summary>
    public static bool Same(object? left, object? right) => (left, right) switch
    {
        (null, null)                         => true,
        (null, _) or (_, null)               => false,
        (string, _)                          => left.Equals(right),
        (JsonDocument a, JsonDocument b)     => JsonElement.DeepEquals(a.RootElement, b.RootElement),
        (JsonElement a, JsonElement b)       => JsonElement.DeepEquals(a, b),
        (IDictionary a, IDictionary b)       => a.Count == b.Count && a.Keys.Cast<object>().All(key => b.Contains(key) && Same(a[key], b[key])),
        _ when left.Equals(right)            => true,
        (BitArray or IList, BitArray or IList) => ((IEnumerable)left).Cast<object?>().ToList() is var a && ((IEnumerable)right).Cast<object?>().ToList() is var b
                                                  && a.Count == b.Count && a.Zip(b).All(pair => Same(pair.First, pair.Second)),
        _                                    => false,
    };

    // ── The values ──

    /// <summary>The values of a type of the base library. A provider adds its own types, and what a store type holds up to.</summary>
    public static IEnumerable<object> ValuesOf(Type type)
    {
        if (type.IsEnum) return Enum.GetValues(type).Cast<object>();
        if (type == typeof(bool)) return [true, false];
        if (type == typeof(byte)) return [(byte)0, (byte)5, byte.MaxValue];
        if (type == typeof(sbyte)) return [(sbyte)0, sbyte.MinValue, sbyte.MaxValue];
        if (type == typeof(short)) return [(short)0, (short)-5, short.MinValue, short.MaxValue];
        if (type == typeof(ushort)) return [(ushort)0, (ushort)5, ushort.MaxValue];
        if (type == typeof(int)) return [0, -5, int.MinValue, int.MaxValue];
        if (type == typeof(uint)) return [0u, 5u, uint.MaxValue];
        if (type == typeof(long)) return [0L, -5L, long.MinValue, long.MaxValue];
        if (type == typeof(ulong)) return [0ul, 5ul, ulong.MaxValue];
        if (type == typeof(decimal)) return [0m, -5.5m, 5.5m, 1.234567m, 1.23m, 1.2346m];
        if (type == typeof(float)) return [0f, -5.5f, 0.1f, float.MinValue, float.MaxValue, float.Epsilon, float.NaN, float.PositiveInfinity, float.NegativeInfinity];
        if (type == typeof(double)) return [0d, -5.5d, 0.1d, double.MinValue, double.MaxValue, double.Epsilon, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        if (type == typeof(char)) return ['a', 'A', '\'', ' ', '\u0142'];
        if (type == typeof(Guid)) return [Guid.Empty, new Guid("0a0b0c0d-0102-0304-0506-0708090a0bff"), new Guid("00000001-0000-0000-0000-000000000000"), new Guid("00000000-0000-0000-0000-000000000001")];
        if (type == typeof(byte[])) return [Array.Empty<byte>(), new byte[] { 0x27, 0xff }, new byte[] { 1, 0 }, new byte[] { 1 }];

        // A fraction finer than a microsecond, the two beside it, and the time of day of the one with a day and a half second.
        if (type == typeof(TimeSpan))
            return
            [
                TimeSpan.Zero, new TimeSpan(1, 2, 3, 4), -new TimeSpan(1, 2, 3, 4), new TimeSpan(2, 3, 4), -new TimeSpan(2, 3, 4), TimeSpan.FromDays(1), TimeSpan.FromDays(-1),
                new TimeSpan(1, 2, 3, 4, 500), new TimeSpan(2, 3, 4) + TimeSpan.FromTicks(1234567), new TimeSpan(2, 3, 4) + TimeSpan.FromTicks(1234560), new TimeSpan(2, 3, 4) + TimeSpan.FromTicks(1234570),
                TimeSpan.MinValue, TimeSpan.MaxValue, new TimeSpan(0, 2, 3, 4, 500),
            ];
        if (type == typeof(TimeOnly))
            return
            [
                TimeOnly.MinValue, new TimeOnly(2, 3, 4), new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234567)), new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234560)), new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234570)),
                new TimeOnly(23, 59, 59, 999, 999), TimeOnly.MaxValue,
            ];
        if (type == typeof(DateOnly)) return [new DateOnly(2026, 1, 2), new DateOnly(1753, 1, 1), DateOnly.MinValue, DateOnly.MaxValue];
        if (type == typeof(DateTime)) return [.. Moments, DateTime.MinValue, DateTime.MaxValue];
        if (type == typeof(DateTimeOffset)) return [.. Moments.Select(moment => new DateTimeOffset(moment, TimeSpan.Zero)), DateTimeOffset.MinValue, DateTimeOffset.MaxValue];
        return [];
    }

    /// <summary>An enum whose names are in another order than its values once they are sorted, as <c>MapEnum</c> sorts them (#720).</summary>
    public enum Priority { Low, Medium, High }

    /// <summary>One whose names are in the order of its values.</summary>
    public enum Grade { Best, Middle, Worst }

    /// <summary>One with a value a <c>smallint</c> has no room for (#766).</summary>
    public enum Reach { None, Near, Far = 65536 }

    /// <summary>One no context maps to a type of the database's: its number is stored.</summary>
    public enum Level { None, Some = 5, Below = -1 }

    private static readonly DateTime[] Moments =
    [
        new(2026, 1, 2), new DateTime(2026, 1, 2, 3, 4, 5), new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234567), new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234560), new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234570),
        new DateTime(2026, 1, 2, 3, 4, 5, 1), new DateTime(1752, 12, 31),
    ];

    /// <summary>The texts any column of texts is asked with: none, two of another case, a quote, a blank behind, a backslash and a letter of another code page.</summary>
    public static readonly string[] Texts = ["", "abc", "ABC", "it's", "abc ", "\\", "\u0142"];

    private static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A value as the files write it, on one line.</summary>
    public static string Show(object? value) => value switch
    {
        null                     => "null",
        string text              => JsonSerializer.Serialize(text, Readable),
        char sign                => JsonSerializer.Serialize(sign.ToString(), Readable),
        byte[] bytes             => "0x" + Convert.ToHexString(bytes),
        BitArray bits            => "B" + string.Concat(bits.Cast<bool>().Select(bit => bit ? '1' : '0')),
        DateTime moment          => moment.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture),
        DateTimeOffset moment    => moment.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
        TimeOnly time            => time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateOnly day             => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        JsonDocument document    => document.RootElement.GetRawText(),
        JsonElement element      => element.GetRawText(),
        IDictionary pairs        => "{" + string.Join(", ", pairs.Keys.Cast<object>().Select(key => $"{Show(key)}: {Show(pairs[key])}")) + "}",
        IList many               => "[" + string.Join(", ", many.Cast<object?>().Select(Show)) + "]",
        _                        => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    public static string Short(Type type)
        => type.IsArray ? Short(type.GetElementType()!) + "[]"
         : Nullable.GetUnderlyingType(type) is { } underlying ? Short(underlying) + "?"
         : type.IsGenericType ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(Short))}>"
         : type.Name;

    // ── What the package writes ──

    /// <summary>What the package says of a cell under one kind of object: the text of the condition or the key, with the statement, or what it refuses it with.</summary>
    /// <param name="Text">The text as the file has it, on one line.</param>
    /// <param name="Statement">The statement the migration has, or null for a refusal.</param>
    public sealed record Written(string Text, string? Statement)
    {
        public bool IsRefused => Statement is null;
    }

    /// <summary>What a provider's grid gives: a context, an object for a cell, and the piece of a statement that is about the cell.</summary>
    public interface IProvider
    {
        /// <summary>The kinds of object a condition is asked under, and the one a key is.</summary>
        IReadOnlyList<string> Conditions { get; }
        IReadOnlyList<string> KeysOf { get; }

        /// <summary>Declares the object under its name, by the lambda as the cell has it or unmarked. A refusal of the factory is thrown here.</summary>
        Action<EntityTypeBuilder> Declare(Column column, Cell cell, LambdaExpression lambda, string kind, string name);

        DbContext Context(Action<ModelBuilder> build);
        EntityTypeBuilder Configure(Column column, ModelBuilder modelBuilder);

        /// <summary>The name of the object a statement creates.</summary>
        string? NameIn(string statement);

        /// <summary>The condition or the key in the statement, the same text under every kind of object.</summary>
        string TextIn(string statement);

        /// <summary>The strings classes whose messages a refusal is named by.</summary>
        IReadOnlyList<Type> Strings { get; }
    }

    /// <summary>Every cell of a column under every kind of object, by the migration its model scaffolds.</summary>
    public static Dictionary<(Cell Cell, string Kind), Written> Write(IProvider provider, Column column, Func<Cell, bool>? isAsked = null)
    {
        Dictionary<(Cell, string), Written> answers = [];
        List<(string Name, Cell Cell, string Kind, Action<EntityTypeBuilder> Declared)> asked = [];
        foreach (var cell in column.Cells.Where(cell => isAsked?.Invoke(cell) is not false))
        foreach (var kind in cell.IsKey ? provider.KeysOf : provider.Conditions)
        {
            var name = $"o{asked.Count}";
            try
            {
                asked.Add((name, cell, kind, provider.Declare(column, cell, cell.Declared, kind, name)));
            }
            catch (Exception refused) when (refused is NotSupportedException or InvalidOperationException or ArgumentException)
            {
                answers[(cell, kind)] = new Written(NameOf(provider, refused), null);
            }
        }

        // One model for them all. What a model is refused for is found by its halves, a place at a time first.
        Queue<List<(string Name, Cell Cell, string Kind, Action<EntityTypeBuilder> Declared)>> parts = new(asked.GroupBy(one => one.Cell.Place).Select(place => place.ToList()));
        while (parts.TryDequeue(out var part))
        {
            if (part.Count == 0) continue;
            try
            {
                using var context = provider.Context(modelBuilder =>
                {
                    var row = provider.Configure(column, modelBuilder);
                    foreach (var one in part) one.Declared(row);
                });
                var model = context.GetService<IDesignTimeModel>().Model;
                var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel()).OfType<SqlOperation>().ToList();
                var statements = context.GetService<IMigrationsSqlGenerator>().Generate(operations, model).Select(command => command.CommandText)
                    .Where(statement => provider.NameIn(statement) is not null).ToDictionary(statement => provider.NameIn(statement)!, StringComparer.Ordinal);
                foreach (var one in part)
                    answers[(one.Cell, one.Kind)] = new Written(OneLine(provider.TextIn(statements[one.Name])), statements[one.Name]);
            }
            catch (SchemaValidationException refused) when (refused.Diagnostics.SelectMany(finding => part.Where(one => IsAbout(finding, one.Name))).Any())
            {
                foreach (var one in part.Where(one => refused.Diagnostics.Any(finding => IsAbout(finding, one.Name))))
                    answers[(one.Cell, one.Kind)] = new Written(string.Join(" ", refused.Diagnostics.Where(finding => IsAbout(finding, one.Name)).Select(finding => finding.Id).Distinct()), null);
                parts.Enqueue([.. part.Where(one => !answers.ContainsKey((one.Cell, one.Kind)))]);
            }
            catch (Exception refused) when (refused is NotSupportedException or InvalidOperationException && part.Count == 1)
            {
                answers[(part[0].Cell, part[0].Kind)] = new Written(NameOf(provider, refused), null);
            }
            catch (Exception refused) when (refused is NotSupportedException or InvalidOperationException)
            {
                parts.Enqueue(part[..(part.Count / 2)]);
                parts.Enqueue(part[(part.Count / 2)..]);
            }
        }

        return answers;

        static bool IsAbout(SchemaDiagnostic finding, string name) => finding.Details.Values.Any(detail => detail is not null && Regex.IsMatch(detail, $@"'{name}'"));
    }

    private static string NameOf(IProvider provider, Exception refused)
    {
        for (var at = refused; at is not null; at = at.InnerException)
            if (provider.Strings.SelectMany(Messages.Of).Where(message => !Messages.IsId(message) && Messages.Text(message).Any(piece => piece.Trim().Length >= 10) && Messages.Says(message, at.Message)).ToList() is { Count: > 0 } said)
                return string.Join("/", said);
        return $"{refused.GetType().Name}: {OneLine(refused.Message)}";
    }

    public static string OneLine(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);

    /// <summary>
    /// The lines of a column: its values, and for each cell the text or the refusal. A place whose cells all
    /// say one thing is one line, and an order or a <c>!=</c> is written only where it is not the <c>==</c> with
    /// another operator.
    /// </summary>
    public static IEnumerable<string> Lines(IProvider provider, Column column, Dictionary<(Cell Cell, string Kind), Written> answers)
    {
        yield return column.Name;
        yield return "  values: " + string.Join(" | ", column.Values.Select((value, at) => $"{at + 1} = {Show(value)}"));

        var cells = column.Cells.Where(cell => !cell.IsKey || provider.KeysOf.Count > 0).ToList();
        var said = cells.ToDictionary(cell => cell, cell => string.Join("; ",
            (cell.IsKey ? provider.KeysOf : provider.Conditions).GroupBy(kind => answers[(cell, kind)] is var word && word.IsRefused ? "refused " + word.Text : word.Text)
            .Select(word => word.Count() == (cell.IsKey ? provider.KeysOf : provider.Conditions).Count ? word.Key : $"[{string.Join(" ", word)}] {word.Key}")));

        // The operands are a dozen, and a type is mostly refused beside all of them for one reason.
        HashSet<Cell> together = [];
        foreach (var joined in cells.Where(cell => cell.Value == 0).GroupBy(cell => cell.IsKey))
        {
            if (joined.Select(cell => said[cell]).Distinct().Count() > 1) continue;
            yield return $"  every {(joined.Key ? "key" : "condition")} of a text: {said[joined.First()]}";
            together.UnionWith(joined);
        }

        foreach (var place in cells.Where(cell => !together.Contains(cell)).GroupBy(cell => cell.Place))
        {
            if (place.Count() > 1 && place.Select(cell => said[cell]).Distinct().Count() == 1)
            {
                yield return $"  {place.Key} *: {said[place.First()]}";
                continue;
            }

            foreach (var cell in place)
            {
                if (!Follows(cell)) yield return $"  {cell.Name}: {said[cell]}";
            }
        }

        bool Follows(Cell cell)
        {
            var blank = cell.Place.LastIndexOf(' ');
            if (blank < 0 || cell.Place[(blank + 1)..] is not ("!=" or "<" or ">") || cell.IsKey) return false;
            if (cell.Place == "N !=") return false;
            var equal = said[cells.Single(other => other.Value == cell.Value && other.Place == cell.Place[..blank] + " ==")];
            var at = equal.IndexOf(" = ", StringComparison.Ordinal);
            if (at < 0) return false;

            var (left, right) = (equal[..at], equal[(at + 3)..]);
            return said[cell] == (cell.Place.EndsWith("!=", StringComparison.Ordinal) ? $"({left} <> {right} OR {left} IS NULL)" : $"{left} {cell.Place[^1]} {right}");
        }
    }

    /// <summary>
    /// Holds the grid to the provider's mapping source: each store type it has is a type of the grid, another name of one or
    /// left out with a reason, and each C# type it maps to one is a column.
    /// </summary>
    public static void HoldToMappings(
        Dictionary<string, Type[]> mapped, IReadOnlyList<Column> columns, IReadOnlyDictionary<string, string> aliases, IReadOnlyList<(string Store, Type? Clr, string Reason)> leftOut, Func<string, string> unfaceted)
    {
        var there = columns.Select(column => (Store: unfaceted(column.Store), column.Clr)).ToHashSet();
        List<string> wrong =
        [
            .. from store in mapped
               let name = aliases.GetValueOrDefault(store.Key, store.Key)
               from clr in store.Value
               where !there.Contains((name, clr)) && !leftOut.Any(left => left.Store == name && (left.Clr is null || left.Clr == clr))
               select $"{store.Key} as {Short(clr)} is no column of the grid, and nothing says why.",
            .. aliases.Where(alias => !mapped.ContainsKey(alias.Key)).Select(alias => $"{alias.Key} is no name of the provider's any more."),
            .. leftOut.Where(left => !mapped.TryGetValue(left.Store, out var types) || left.Clr is not null && !types.Contains(left.Clr)).Select(left => $"{left.Store} is left out, and the provider does not map it."),
            .. columns.Where(column => column.Values.Count < 2).Select(column => $"{column.Name} has {column.Values.Count} values."),
            .. columns.GroupBy(column => column.Name).Where(name => name.Count() > 1).Select(name => $"{name.Key} is in the grid twice."),
        ];
        Assert.AreEqual(0, wrong.Count, string.Join("\n", wrong));
        Assert.IsGreaterThan(30, mapped.Count, "The premise: the mapping source was read.");
    }

    /// <summary>The package's word for every column, as its file has it.</summary>
    public static string WriteAll(IProvider provider, IReadOnlyList<Column> columns)
        => Invariant(() => string.Join("\n", columns.SelectMany(column => Lines(provider, column, Answers(provider, columns)[column.Name])))) + "\n";

    private static readonly ConcurrentDictionary<IProvider, Lazy<IReadOnlyDictionary<string, Dictionary<(Cell Cell, string Kind), Written>>>> Asked = new();

    /// <summary>What the package writes for every cell of every column, asked once in a run.</summary>
    public static IReadOnlyDictionary<string, Dictionary<(Cell Cell, string Kind), Written>> Answers(IProvider provider, IReadOnlyList<Column> columns)
        => Asked.GetOrAdd(provider, _ => new(() =>
        {
            ConcurrentDictionary<string, Dictionary<(Cell, string), Written>> answers = [];
            Parallel.ForEach(columns, column => answers[column.Name] = Invariant(() => Write(provider, column)));
            return answers;
        })).Value;

    // ── What the server says ──

    /// <summary>A cell that is not right: the column, the place with the number of the value, the kinds of object it is so for, and the server's word.</summary>
    public sealed record Judged(string Column, string Cell, string Kinds, string Word)
    {
        /// <summary>The place without the number of the value.</summary>
        public string Place => Regex.Replace(Cell, " [0-9]+$", "");

        /// <summary>The error the server answers with, or nothing for a cell that is wrong in silence.</summary>
        public string Code => Regex.Match(Word, "^(?<code>[0-9][0-9A-Z]{2,4})( over the rows|, as the query is)?$").Groups["code"].Value;

        public bool IsSilent => Code is "";

        /// <summary>The number of the value in the cell, which is its row's too, or 0 for a cell without one.</summary>
        public int Number => int.TryParse(Regex.Match(Cell, "(?<= )[0-9]+$").Value, out var number) ? number : 0;

        /// <summary>The rows the server's condition is true of, and those the lambda is, or null where the word is another.</summary>
        public (HashSet<int> Found, HashSet<int> Wanted)? Rows
            => Regex.Match(Word, "^true of (?<found>none|[0-9 ]+), not of (?<wanted>none|[0-9 ]+)$") is { Success: true } match ? (Ids(match.Groups["found"].Value), Ids(match.Groups["wanted"].Value)) : null;

        /// <summary>The rows one of the two is true of and the other is not.</summary>
        public HashSet<int> Differing
        {
            get
            {
                if (Rows is not { } rows) return [];
                rows.Found.SymmetricExceptWith(rows.Wanted);
                return rows.Found;
            }
        }

        /// <summary>
        /// Whether the server takes for the value what C# does not, the value's own row among it: it is there under
        /// <c>==</c> and gone under <c>!=</c>, an order is wrong for it, and a key tells fewer rows apart.
        /// </summary>
        public bool TakesMore => IsLiteral ? Word.EndsWith(", as the parameter is", StringComparison.Ordinal)
            : Keys is { } keys ? keys.Wanted.All(wanted => keys.Found.Any(wanted.IsSubsetOf))
            : Rows is { Found.Count: > 0 } rows && Operator switch
            {
                "==" => rows.Found.Contains(Number) && rows.Wanted.IsProperSubsetOf(rows.Found),
                "!=" => !rows.Found.Contains(Number) && rows.Found.IsProperSubsetOf(rows.Wanted),
                _    => Differing.Contains(Number),
            };

        /// <summary>Whether every row the two disagree on is one of these, and a key tells more rows apart.</summary>
        public bool DiffersIn(Func<int, bool> row)
            => Keys is { } keys ? keys.Found.All(found => keys.Wanted.Any(found.IsSubsetOf)) && keys.Wanted.Any(wanted => !keys.Found.Any(wanted.IsSubsetOf) && wanted.Any(row))
            : Rows is not null && Differing.All(row);

        /// <summary>Whether it is the literal by itself that is another value.</summary>
        public bool IsLiteral => Cell.StartsWith("literal ", StringComparison.Ordinal);

        public string Operator => Place[(Place.LastIndexOf(' ') + 1)..];

        // The rows that have one key, on the server and in C#.
        private (List<HashSet<int>> Found, List<HashSet<int>> Wanted)? Keys
            => Regex.Match(Word, "^one key for (?<found>none|[0-9 and]+), not for (?<wanted>none|[0-9 and]+)$") is { Success: true } match ? (Groups(match.Groups["found"].Value), Groups(match.Groups["wanted"].Value)) : null;

        private static List<HashSet<int>> Groups(string word) => [.. word.Split(" and ").Select(Ids).Where(ids => ids.Count > 0)];

        private static HashSet<int> Ids(string word) => word is "none" ? [] : [.. word.Split(' ').Select(int.Parse)];

        /// <summary>Whether the column is an operand of a concatenation.</summary>
        public bool IsJoined => Cell.Contains(" + ", StringComparison.Ordinal);

        public bool IsKey => Cell.StartsWith("key ", StringComparison.Ordinal);

        public override string ToString() => $"{Column} | {Cell} [{Kinds}]: {Word}";

        public static Judged Read(string line)
        {
            var match = Regex.Match(line, @"^(?<column>.+?) \| (?<cell>.+) \[(?<kinds>[a-z ]+)\]: (?<word>.+)$");
            Assert.IsTrue(match.Success, line);
            return new Judged(match.Groups["column"].Value, match.Groups["cell"].Value, match.Groups["kinds"].Value, match.Groups["word"].Value);
        }
    }

    /// <summary>The word for a condition the server is true of other rows for than C#, or null where the two are one.</summary>
    public static string? Wrong(string found, string wanted)
        => found == wanted ? null : $"true of {(found is "" ? "none" : found)}, not of {(wanted is "" ? "none" : wanted)}";

    /// <summary>The word for a key that holds another value than the query has, by the first row that does.</summary>
    public static string? Other(IReadOnlyList<string> found, IReadOnlyList<string> wanted, IReadOnlyList<int> ids)
        => Enumerable.Range(0, ids.Count).Where(at => found[at] != wanted[at]).Select(at => $"row {ids[at]} is {Show(found[at])}, and {Show(wanted[at])} in the query").FirstOrDefault();

    /// <summary>The word for a key that tells other rows apart than C# does.</summary>
    public static string? OtherwiseApart(IReadOnlyList<object?> found, IReadOnlyList<object?> wanted, IReadOnlyList<int> ids)
    {
        var (server, lambda) = (Alike(found), Alike(wanted));
        return server == lambda ? null : $"one key for {server}, not for {lambda}";

        string Alike(IReadOnlyList<object?> keys) => string.Join(" and ", Enumerable.Range(0, keys.Count)
            .GroupBy(at => Enumerable.Range(0, at + 1).First(before => Same(keys[before], keys[at])))
            .Where(rows => rows.Count() > 1).Select(rows => string.Join(" ", rows.Select(at => ids[at]))).DefaultIfEmpty("none"));
    }

    /// <summary>The one line of a column of which the package refuses every cell: there is nothing to ask a server.</summary>
    public static string Refused(Column column) => $"{column.Name}: every cell is refused";

    /// <summary>The first line of a column: which of its values it takes.</summary>
    public static string Holds(Column column, IReadOnlyList<int> values)
        => $"{column.Name}: {(values.Count == column.Values.Count ? "every value" : values.Count == 0 ? "none" : string.Join(" ", values))}";

    /// <summary>What is said of cells that are not right, and where it is tracked.</summary>
    /// <param name="Tracked">An issue, the page that says it to a consumer, or the test class that holds what was decided.</param>
    public sealed record Known(string Cause, string Tracked, Func<Judged, Column, object?, bool> Is)
    {
        /// <summary>
        /// The one entry of the pairs that are in the grid to show why no list has them (#715): it takes whatever a server says of such a column, and
        /// no other entry says anything of one.
        /// </summary>
        public static Known[] WithRefused(Known[] list, string cause, Func<Column, bool> isRefused)
            => [.. list.Select(entry => entry with { Is = (cell, column, value) => !isRefused(column) && entry.Is(cell, column, value) }),
                new Known(cause, "#715", (_, column, _) => isRefused(column)) { TakesAnything = true }];

        /// <summary>Whether it takes every error there can be in its columns: then none is invented there.</summary>
        public bool TakesAnything { get; private init; }
    }

    /// <summary>
    /// Every line of a server's file is about a cell the package writes and has its one entry of the list, and every
    /// entry has a line: a cell that goes wrong has none, and one that becomes right leaves its line, which the live test
    /// takes out. A column without a line of its own was not asked.
    /// </summary>
    public static void HoldTo(IReadOnlyList<Known> list, string path, IProvider provider, IReadOnlyList<Column> columns, Action<string> output)
    {
        var name = Path.GetFileName(path);
        var written = Text(path).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var byName = columns.ToDictionary(column => column.Name);
        List<string> wrong =
        [
            .. columns.Where(column => written.Count(line => line.StartsWith(column.Name + ": ", StringComparison.Ordinal) && HeadOf(line)) != 1).Select(column => $"{column.Name}: is not in the file once"),
            .. written.Where(line => !IsCell(line) && !columns.Any(column => line.StartsWith(column.Name + ": ", StringComparison.Ordinal))).Select(line => $"{line}: is about no column of the grid"),
        ];

        var answers = Answers(provider, columns);

        var asked = answers.ToDictionary(column => column.Key, column => column.Value.Where(answer => !answer.Value.IsRefused).Select(answer => (answer.Key.Cell.Name, answer.Key.Kind)).ToHashSet());
        HashSet<(string, string, string)> seen = [];
        var cells = list.ToDictionary(entry => entry.Cause, _ => new List<Judged>());
        var lines = Read(path);
        // What is said of an object under another name of a type is said of its twin's word for word, and has no entry of its own. A literal is asked
        // through the provider's parameter, which gets no facets from a name the provider does not know.
        foreach (var column in columns.Where(column => column.Twin is not null))
        {
            var (own, twin) = (About(column.Name), About(column.Twin!));
            wrong.AddRange(own.Except(twin).Select(line => $"{column.Name}{line}: is not said of {column.Twin}"));
            wrong.AddRange(twin.Except(own).Select(line => $"{column.Twin}{line}: is not said of {column.Name}"));
        }

        List<string> About(string column)
            => [.. lines.Where(line => line.Column == column && !line.IsLiteral).Select(line => line.ToString()[column.Length..])];

        foreach (var line in lines)
        {
            if (!byName.ContainsKey(line.Column))
            {
                wrong.Add($"{line}: is about no column of the grid");
                continue;
            }

            foreach (var kind in line.Kinds.Split(' '))
            {
                if (!seen.Add((line.Column, line.Cell, kind))) wrong.Add($"{line}: is there twice");
                if (line.IsLiteral ? !Literals.Any(place => line.Place == place.Name && asked[line.Column].Any(cell => cell.Name == $"{place.Of} {line.Number}")) : !asked[line.Column].Contains((line.Cell, kind)))
                    wrong.Add($"{line}: is no cell the package writes");
            }

            if (byName[line.Column].Twin is not null) continue;
            var known = Of(list, line, byName);
            foreach (var entry in known) cells[entry.Cause].Add(line);
            if (known.Count != 1) wrong.Add($"{line}: {(known.Count == 0 ? "on no list" : "on the list as " + string.Join(" and as ", known.Select(entry => entry.Cause)))}");
        }

        Assert.AreEqual(0, wrong.Count, $"{name}, {wrong.Count} of {lines.Count} cells:\n{string.Join("\n", wrong.Take(150))}");

        foreach (var entry in list)
        {
            var (silent, rejected) = (cells[entry.Cause].Where(line => line.IsSilent).ToList(), cells[entry.Cause].Where(line => !line.IsSilent).ToList());
            output($"{name} | {entry.Tracked} | {entry.Cause} | {silent.Count} silent | {rejected.Count} rejected {string.Join(" ", rejected.Select(line => line.Code).Distinct().Order(StringComparer.Ordinal))} | {string.Join(", ", cells[entry.Cause].Select(line => line.Column).Distinct())}");
        }

        var over = list.Where(entry => cells[entry.Cause].Count == 0).Select(entry => $"{entry.Cause}, {entry.Tracked}").ToList();
        Assert.AreEqual(0, over.Count, $"{name}: no cell needs these entries any more, so they go: {string.Join("; ", over)}");

        // A right cell that goes wrong is a line somebody writes into the file, and no entry may take it for one of its own.
        List<string> excused = [];
        var invented = 0;
        foreach (var column in columns.Where(column => column.Twin is null))
        foreach (var (cell, kind) in answers[column.Name].Where(answer => !answer.Value.IsRefused).Select(answer => answer.Key))
        {
            if (seen.Contains((column.Name, cell.Name, kind)) || cell.IsTheQuerys && HasNoQuery(column, cell)) continue;
            if (list.Any(entry => entry.TakesAnything && entry.Is(new Judged(column.Name, cell.Name, kind, ""), column, null))) continue;
            foreach (var word in Inventions(column, cell))
            {
                invented++;
                var line = new Judged(column.Name, cell.Name, kind, word);
                if (Of(list, line, byName) is { Count: > 0 } known) excused.Add($"{line}: would be {string.Join(" and ", known.Select(entry => entry.Cause))}");
            }
        }

        output($"{name}: {invented} errors invented in cells that are right");
        Assert.IsGreaterThan(lines.Count / 4, invented, "The premise: most cells are right.");
        Assert.AreEqual(0, excused.Count, $"{name}: {excused.Count} errors nobody knows of would be on the list:\n{string.Join("\n", excused.Take(80))}");

        // A key EF Core has no query for is held to none.
        bool HasNoQuery(Column column, Cell cell)
            => written.FirstOrDefault(line => line.StartsWith($"{column.Name}: {NoQuery} ", StringComparison.Ordinal)) is { } none
               && none[$"{column.Name}: {NoQuery} ".Length..].Split(", ").Contains(cell.Place["key ".Length..]);
    }

    /// <summary>
    /// Holds the package's list of measured pairs to the grid, both ways (#715): a pair is on the list exactly where it is a column of the grid
    /// and no cell of it is wrong in silence on any server, but for what a page says to a consumer. An open issue excuses none.
    /// </summary>
    /// <param name="list">The list, each type by the server's own name without its facets.</param>
    /// <param name="columns">The columns of the grid.</param>
    /// <param name="nameOf">The name a column's store type has on the list, or null for one no list can have: a type of the grid's own making, whose name is another type in a consumer's database.</param>
    /// <param name="withFacets">The types a model may give a length, a precision or a scale, which the list has as one: the grid has to have asked each with one.</param>
    /// <param name="typeOf">What the list has for a C# type, where one stands for several: an array for a list.</param>
    public static void HoldList(IReadOnlyList<(string StoreType, Type Type)> list, IReadOnlyList<Column> columns, Func<Column, string?> nameOf, IReadOnlyList<string> withFacets, IReadOnlyList<Known> known, IReadOnlyList<string> files, Func<Type, Type>? typeOf = null)
    {
        typeOf ??= type => type;
        var there = columns.Select(column => (Name: nameOf(column), Clr: typeOf(column.Clr))).Where(pair => pair.Name is not null).Select(pair => (pair.Name!, pair.Clr)).ToHashSet();
        var byName = columns.ToDictionary(column => column.Name);
        var silent =
            (from path in files
             from line in Read(path)
             where line.IsSilent && byName[line.Column].Twin is null && nameOf(byName[line.Column]) is not null
             from entry in Of(known, line, byName)
             where !entry.Tracked.EndsWith(".md", StringComparison.Ordinal)
             select (Pair: (nameOf(byName[line.Column])!, typeOf(byName[line.Column].Clr)), Line: $"{line} ({entry.Tracked})")).ToLookup(cell => cell.Pair, cell => cell.Line);
        List<string> wrong =
        [
            .. list.Where(pair => !there.Contains(pair)).Select(pair => $"{pair.StoreType} {Short(pair.Type)} is on the list, and no column of the grid"),
            .. there.Except(list).Where(pair => !silent.Contains(pair)).Select(pair => $"{pair.Item1} {Short(pair.Item2)} is a column of the grid without a cell that is wrong in silence, and not on the list"),
            .. list.Where(silent.Contains).SelectMany(pair => silent[pair].Take(3)).Select(line => $"{line}: is wrong in silence and on no page, and its pair is on the list"),
            .. list.GroupBy(pair => pair).Where(pair => pair.Count() > 1).Select(pair => $"{pair.Key} is on the list twice"),
            .. withFacets.Where(name => !columns.Any(column => nameOf(column) == name && column.Store.Contains('('))).Select(name => $"{name} is on the list with any facets, and the grid has asked it with none"),
            .. withFacets.Where(name => !list.Any(pair => pair.StoreType == name)).Select(name => $"{name} takes facets and is not on the list"),
        ];
        Assert.AreEqual(0, wrong.Count, string.Join("\n", wrong));
        Assert.IsTrue(silent.Any(), "The premise: the grid has a pair that is wrong in silence.");
    }

    /// <summary>
    /// Every column once more under every other name of its store type (#715): in quotes, with its schema, by an alias. What is written is the
    /// text of the column under the name the grid has, so what the server said of that holds, or the pair is not on the list under the other name.
    /// The provider knows a type by some of its names alone, and under any other it takes the C# type's own mapping, whose
    /// literal may be of another type: a <c>TIMESTAMPTZ</c> beside a <c>pg_catalog.timestamp</c>.
    /// </summary>
    /// <param name="literalOf">What a literal has of a store type: the name of an array's element, in a cast.</param>
    public static void HoldNames(IProvider provider, IReadOnlyList<Column> columns, Func<Column, IEnumerable<string>> otherNames, Func<string, Type, bool> isMeasured, Func<string, string> literalOf)
    {
        // One kind of object: a condition is the same text under each. And a literal is the same text beside every operator.
        var once = new OneKind(provider);
        ConcurrentBag<(string Pair, bool IsBare, bool IsListed, bool WasListed, string? Differs, string Line)> found = [];
        var asked = 0;
        Parallel.ForEach(columns.Where(column => column.Twin is null), column => Invariant(() =>
        {
            Dictionary<string, string>? own = null;
            foreach (var name in otherNames(column))
            {
                own ??= Write(once, column, IsAsked).ToDictionary(answer => answer.Key.Cell.Name, answer => answer.Value.Text);
                Interlocked.Increment(ref asked);
                var written = Write(once, column.Named(name), IsAsked);

                // The provider maps the pair under none but its own names: there is no such model.
                if (written.Values.Any(answer => answer.Text.StartsWith(nameof(InvalidOperationException), StringComparison.Ordinal))) continue;
                // In capitals the name of the type is, wherever a literal has it.
                var by = name == name.ToUpperInvariant() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                var differs = written.Where(answer => !answer.Value.Text.Replace(literalOf(name), literalOf(column.Store), by).Equals(own[answer.Key.Cell.Name], by))
                    .Select(answer => $"{answer.Key.Cell.Name} is {answer.Value.Text} and not {own[answer.Key.Cell.Name]}").FirstOrDefault();
                var (listed, was) = (isMeasured(name, column.Clr), isMeasured(column.Store, column.Clr));
                found.Add((Regex.Replace(column.Name, @"\(.*?\)", ""), IsBare(name), listed, was, differs,
                    $"{name} {Short(column.Clr)} is {(listed ? "" : "not ")}on the list, and {column.Name} is{(was ? "" : " not")}: {differs ?? "every text is the same"}"));
            }

            return true;
        }));

        Assert.IsGreaterThan(columns.Count / 2, asked, "The premise: most types have another name.");

        // The list has a pair with any facets, so one that differs with some is off it with each.
        List<string> wrong = [.. found.GroupBy(name => (name.Pair, name.IsBare)).SelectMany(pair => pair.Where(name => name.IsListed != (name.WasListed && pair.All(other => other.Differs is null)))).Select(name => name.Line)];
        Assert.AreEqual(0, wrong.Count, string.Join("\n", wrong.Order(StringComparer.Ordinal)));

        static bool IsBare(string name) => name[0] is not '[' && name.IndexOfAny(['.', '"']) < 0;
        static bool IsAsked(Cell cell) => cell.IsKey || cell.Value == 0 || cell.Place.EndsWith("==", StringComparison.Ordinal) || cell.Place is "N !=";
    }

    private sealed class OneKind(IProvider provider) : IProvider
    {
        public IReadOnlyList<string> Conditions => [.. provider.Conditions.Take(1)];
        public IReadOnlyList<string> KeysOf => provider.KeysOf;
        public Action<EntityTypeBuilder> Declare(Column column, Cell cell, LambdaExpression lambda, string kind, string name) => provider.Declare(column, cell, lambda, kind, name);
        public DbContext Context(Action<ModelBuilder> build) => provider.Context(build);
        public EntityTypeBuilder Configure(Column column, ModelBuilder modelBuilder) => provider.Configure(column, modelBuilder);
        public string? NameIn(string statement) => provider.NameIn(statement);
        public string TextIn(string statement) => provider.TextIn(statement);
        public IReadOnlyList<Type> Strings => provider.Strings;
    }

    /// <summary>
    /// The cells that say something else without <c>Sql.Unchecked</c> than with it: of a column on the list none may, and of any other every
    /// cell that is written with it has to be refused for not being measured. A key that joins a column the provider's spelling does not join is
    /// refused for that. One cell of each place is asked.
    /// </summary>
    public static string HoldUnmarked(IProvider provider, IReadOnlyList<Column> columns, Func<Column, bool> isOnTheList, Func<Column, bool>? isNotJoined = null)
    {
        var answers = Answers(provider, columns);
        ConcurrentBag<string> wrong = [];
        var taken = 0;
        Parallel.ForEach(columns, column => Invariant(() =>
        {
            foreach (var place in column.Cells.GroupBy(cell => cell.Place))
            {
                var kind = (place.First().IsKey ? provider.KeysOf : provider.Conditions).FirstOrDefault();
                if (kind is null || place.FirstOrDefault(cell => !answers[column.Name][(cell, kind)].IsRefused) is not { } cell) continue;

                // An order over an enum type is the other refusal the marker lifts.
                var notJoined = cell.IsKey && cell.Place.Contains(" + ", StringComparison.Ordinal) && isNotJoined?.Invoke(column) is true;
                var expected  = notJoined || !isOnTheList(column) || column.Clr.IsEnum && place.Key[^1] is ('<' or '>');
                string? refused = null;
                try
                {
                    using var context = provider.Context(modelBuilder => provider.Declare(column, cell, cell.Unmarked, kind, "o1")(provider.Configure(column, modelBuilder)));
                    _ = context.Model;
                }
                catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                {
                    refused = NameOf(provider, e);
                }

                Interlocked.Increment(ref taken);
                string[] reasons = notJoined ? ["SchemaKitStrings.NotJoined"] : ["SchemaKitStrings.PairNotMeasured", "SchemaKitStrings.OrderOfAnEnum"];
                if ((refused is not null) != expected || refused is not null && !reasons.Any(reason => refused.Contains(reason, StringComparison.Ordinal)))
                    wrong.Add($"{column.Name} | {cell.Name}: {refused ?? "is taken"}");
            }

            return true;
        }));

        Assert.IsGreaterThan(columns.Count * 2, taken, "The premise: each column was asked at some place.");
        return string.Join("\n", wrong.Order(StringComparer.Ordinal).Take(60));
    }

    /// <summary>What the server, EF Core's query with the value as a constant and in a variable, and C# say of a condition: the numbers of the rows.</summary>
    public sealed record Answered(Column Column, Cell Cell, string Kind, string Found, string? Queried, string? InAVariable, string Wanted)
    {
        public override string ToString()
            => $"{Column.Name} | {Cell.Name} [{Kind}]: {Convert.ToString(Cell.Value > 0 ? Column.Values[Cell.Value - 1] : null, CultureInfo.InvariantCulture)}, true of {Shown(Found)}, "
               + $"the query returns {(Queried is null ? "nothing it can run" : Shown(Queried))}, with a variable {(InAVariable is null ? "nothing it can run" : Shown(InAVariable))}, and C# says {Shown(Wanted)}";
    }

    /// <summary>
    /// A value beside a column a converter makes narrower (#766), as a consumer declares it, without the marker. One that comes back from the column is taken and
    /// true of C#'s rows. Any other is refused, and by its own message unless an older rule has it. The first list has what is wrong; the others what is refused where the
    /// server and C# disagree, and where they do not, and what is taken where the two disagree and a page or an issue says it.
    /// </summary>
    public static (List<string> Wrong, List<string> RefusedAndWrong, List<string> RefusedAndRight, List<string> Said, int Taken) HoldComesBack(IProvider provider, IReadOnlyCollection<Answered> answers)
    {
        (List<string> Wrong, List<string> RefusedAndWrong, List<string> RefusedAndRight, List<string> Said) lists = ([], [], [], []);
        var taken = 0;
        foreach (var answered in answers)
        {
            string? refused = null;
            try
            {
                using var context = provider.Context(modelBuilder => provider.Declare(answered.Column, answered.Cell, answered.Cell.Unmarked, answered.Kind, "o1")(provider.Configure(answered.Column, modelBuilder)));
                _ = context.Model;
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
            {
                refused = NameOf(provider, e);
            }

            var isRight = answered.Found == answered.Wanted;
            if (refused is null)
            {
                taken++;
                if (!isRight) (WhoSays(answered) is not null ? lists.Said : lists.Wrong).Add($"taken{(WhoSays(answered) is { } where ? $", {where}" : "")}: {answered}");
            }
            else if (refused.Contains("SchemaKitStrings.ValueDoesNotComeBack", StringComparison.Ordinal))
                (isRight ? lists.RefusedAndRight : lists.RefusedAndWrong).Add(answered.ToString());
            else if (!refused.Contains("SchemaKitStrings.OrderOfConverted", StringComparison.Ordinal) && !refused.Contains("SchemaKitStrings.OrderOfAnEnum", StringComparison.Ordinal) && !refused.Contains("SchemaKitStrings.ConvertedInsideAnExpression", StringComparison.Ordinal))
                lists.Wrong.Add($"{refused}: {answered}");
        }

        return (lists.Wrong, lists.RefusedAndWrong, lists.RefusedAndRight, lists.Said, taken);

        // A decimal in a column of floats is read back with more digits since .NET 11, where the server and the query find its row; a NaN is equal to itself on
        // PostgreSQL; and the literal of a double stored as a decimal has more digits than the column (#749). Each is a point of the page, and in each the query with the constant is true of the object's rows.
        static string? WhoSays(Answered answered)
            => answered.Found != answered.Queried                                                                                                             ? null
             : answered.Column.Clr == typeof(decimal) && answered.Column.Through is { } to && (to == typeof(double) || to == typeof(float)) && answered.Found == answered.InAVariable ? "the page"
             : answered.Column.Values[answered.Cell.Value - 1] is double.NaN or float.NaN                                                                    ? "the page"
             : answered.Column.Clr != typeof(decimal) && answered.Column.Through == typeof(decimal)                                                             ? "the page"
             :                                                                                                                                                  null;
    }

    /// <summary>
    /// The second promise (#715): a condition over a pair nobody has measured covers the rows EF Core's own query returns for the lambda on
    /// the same database. No type is known here: the query is the judge, by its rows. Where the object covers the rows C# says it is right whatever
    /// the query returns, since then it is the query's literal that is another value.
    /// </summary>
    /// <returns>The cell where the object covers neither, as its line, or null.</returns>
    public static string? AgainstTheQuery(Column column, Cell cell, string kind, string found, string? queried, string wanted)
        => queried is null || found == queried || found == wanted ? null
            : $"{column.Name} | {cell.Name} [{kind}]: true of {Shown(found)}, and the query returns {Shown(queried)}, and C# says {Shown(wanted)}";

    private static string Shown(string rows) => rows is "" ? "none" : rows;

    /// <summary>What a server's file says of the operands EF Core has no query for.</summary>
    public const string NoQuery = "EF Core has no query that runs for";

    // The value's own row lost or taken, an order that holds for nothing, a key that tells nothing or everything apart, and one that serves no query.
    private static IEnumerable<string> Inventions(Column column, Cell cell)
    {
        var all = string.Join(" ", Enumerable.Range(1, column.Values.Count));
        var others = string.Join(" ", Enumerable.Range(1, column.Values.Count).Where(id => id != cell.Value));
        if (cell.IsTheQuerys) return ["serves no query EF Core writes", "row 1 is \"text a\", and \"text b\" in the query"];
        if (cell.Value == 0) return ["true of none, not of 1", $"true of {all}, not of none"];
        if (cell.IsKey) return [$"one key for none, not for 1 {column.Values.Count + 1}"];
        return cell.Place[^1] is '<' or '>' ? [$"true of none, not of {all}"]
            : cell.Place.EndsWith("!=", StringComparison.Ordinal) ? [$"true of {all}, not of {others}", $"true of none, not of {others}"]
            : [$"true of none, not of {cell.Value}", $"true of {others}, not of {cell.Value}"];
    }

    /// <summary>The cells whose literal is asked by itself, and the name of that cell: the column's, a member's and a fallback's, which the package writes in ways of their own.</summary>
    public static readonly (string Of, string Name)[] Literals = [("C ==", "literal"), ("member ==", "literal member"), ("key C ??", "literal ??")];

    /// <summary>
    /// The literal of each value the package writes beside the column, beside a member and behind a <c>??</c>, the last two where
    /// it is another text than the column's.
    /// </summary>
    public static IEnumerable<(string Cell, int Value, string Literal)> LiteralsOf(IProvider provider, Column column, IReadOnlyDictionary<(Cell Cell, string Kind), Written> answers)
    {
        Dictionary<int, string> beside = [];
        foreach (var (of, name) in Literals)
        foreach (var cell in column.Cells.Where(cell => cell.Place == of))
        {
            if (answers.Where(answer => answer.Key.Cell == cell && !answer.Value.IsRefused).Select(answer => answer.Value.Statement).FirstOrDefault() is not { } statement) continue;
            if (Regex.Match(provider.TextIn(statement), @"^(?:[""\[][CM][""\]] = (?<literal>.+)|(?:coalesce|ISNULL)\([""\[]C[""\]], (?<literal>.+)\))$", RegexOptions.Singleline) is not { Success: true } match) continue;
            var literal = match.Groups["literal"].Value;
            if (beside.TryAdd(cell.Value, literal) || beside[cell.Value] != literal) yield return ($"{name} {cell.Value}", cell.Value, literal);
        }
    }

    private static bool IsCell(string line) => line.Contains(" | ", StringComparison.Ordinal);

    // Which values the column takes, or that every cell of it is refused.
    private static bool HeadOf(string line) => Regex.IsMatch(line, ": (every value|none|[0-9 ]+|every cell is refused)$");

    /// <summary>
    /// Whether the server compares with another value than the one that was written: the two disagree on rows alone that
    /// stand to the one otherwise than to the other.
    /// </summary>
    /// <param name="held">What the column holds of a value, where it is not the value.</param>
    public static bool IsComparedWith(Judged cell, Column column, object other, Func<object, object>? held = null)
    {
        return cell.Differing is { Count: > 0 } rows && !(cell.Operator is "==" or "!=" && rows.SetEquals([cell.Number])) && rows.All(row => Holds(row, column.Values[cell.Number - 1]) != Holds(row, other));

        // The row behind the last value has the first in the column that takes no null.
        bool Holds(int row, object value)
        {
            var order = Comparer<object>.Default.Compare(column.Values[row <= column.Values.Count ? row - 1 : 0] is var there && held is not null ? held(there) : there, value);
            return cell.Operator switch { "==" => order == 0, "!=" => order != 0, "<" => order < 0, ">" => order > 0, _ => false };
        }
    }

    public static List<Known> Of(IReadOnlyList<Known> list, Judged line, Dictionary<string, Column> columns)
    {
        var column = columns[line.Column];
        var value = line.Number is > 0 and var number && number <= column.Values.Count ? column.Values[number - 1] : null;
        return [.. list.Where(entry => entry.Is(line, column, value))];
    }

    /// <summary>The cells of a file of the server's word.</summary>
    public static IReadOnlyList<Judged> Read(string path) => [.. Text(path).Split('\n').Where(IsCell).Select(Judged.Read)];

    private static string Text(string path) => File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : "";

    /// <summary>Whether <c>SCHEMAKIT_WRITE_VALUE_GRID</c> asks for the files to be written.</summary>
    private static bool Writes => Environment.GetEnvironmentVariable("SCHEMAKIT_WRITE_VALUE_GRID") is { Length: > 0 };

    /// <summary>
    /// Holds a file to what was found, and writes it where the variable says so. Where there is no way to the file, on
    /// a runner, every line that is new is in the test's output, behind the name of the file.
    /// </summary>
    public static void HoldFile(string path, string found, string what, Action<string> output)
    {
        var expected = Text(path);
        if (Writes) File.WriteAllText(path, found);
        if (expected == found) return;

        var (before, after) = (expected.Split('\n'), found.Split('\n'));
        var (gone, added) = (before.Except(after).ToList(), after.Except(before).ToList());
        foreach (var line in gone) output($"{Path.GetFileName(path)}- {line}");
        foreach (var line in added) output($"{Path.GetFileName(path)}+ {line}");
        Assert.Fail(new StringBuilder($"{what}: {gone.Count} lines of {Path.GetFileName(path)} are no longer so, and {added.Count} are new.\n")
            .AppendJoin("\n", gone.Take(40).Select(line => "- " + line)).Append('\n').AppendJoin("\n", added.Take(40).Select(line => "+ " + line)).ToString());
    }
}
