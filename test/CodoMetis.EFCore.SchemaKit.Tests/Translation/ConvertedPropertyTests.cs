using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>A value object that C# compares by operators of its own, with the text it holds and with that text's length.</summary>
public sealed record StoredTag(string Value)
{
    public static bool operator ==(StoredTag? tag, string? text) => tag?.Value == text;
    public static bool operator !=(StoredTag? tag, string? text) => !(tag == text);
    public static bool operator ==(StoredTag? tag, int length) => tag?.Value.Length == length;
    public static bool operator !=(StoredTag? tag, int length) => !(tag == length);
}

/// <summary>The same as a struct, compared with a number.</summary>
public readonly record struct StoredRank(int Value)
{
    public static bool operator ==(StoredRank rank, int number) => rank.Value == number;
    public static bool operator !=(StoredRank rank, int number) => !(rank == number);
}

/// <summary>A row whose every property is stored through a converter, but for those that begin with Plain.</summary>
public sealed class StoredRow
{
    public int Id { get; set; }
    public char CharAsNumber { get; set; }
    public char? NCharAsNumber { get; set; }
    public char CharAsText { get; set; }
    public byte ByteTens { get; set; }
    public short ShortTens { get; set; }
    public int IntTens { get; set; }
    public int? NIntTens { get; set; }
    public int IntAsText { get; set; }
    public int IntAsLong { get; set; }
    public uint UintTens { get; set; }
    public long LongAsText { get; set; }
    public decimal Cents { get; set; }
    public double DoubleTens { get; set; }
    public float FloatTens { get; set; }
    public string Prefixed { get; set; } = "";
    public string? NPrefixed { get; set; }
    public bool YesNo { get; set; }
    public bool? NBoolAsNumber { get; set; }
    public Guid GuidAsText { get; set; }
    public DateTime DateAsTicks { get; set; }
    public DateOnly DayAsNumber { get; set; }
    public DateTimeOffset AtAsTicks { get; set; }
    public TimeOnly ClockAsTicks { get; set; }
    public TimeSpan SpanAsTicks { get; set; }
    public StoredTag Tag { get; set; } = new("");
    public StoredTag PrefixedTag { get; set; } = new("");
    public StoredRank Rank { get; set; }
    public StoredRank? NRank { get; set; }
    public KindLevel LevelAsText { get; set; }
    public int PlainInt { get; set; }
    public char PlainChar { get; set; }
    public float PlainFloat { get; set; }
}

/// <summary>
/// Every kind of property that is stored through a converter beside every kind of value (#626). The mapping
/// writes a value of the property's own type as the column stores it, and one it cannot make was
/// written by the spelling, where the database read it as what the converter had written: <c>'65'</c>
/// as the code of a char, and 5000000000 as the 500000000 an int stored as ten times itself can be.
/// </summary>
[TestClass]
public sealed class ConvertedPropertyTests
{
    private static readonly DateTime Day = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static void Configure(EntityTypeBuilder<StoredRow> row)
    {
        row.ToTable("stored").Property(x => x.Id).ValueGeneratedNever();
        row.Property(x => x.CharAsNumber).HasConversion<int>();
        row.Property(x => x.NCharAsNumber).HasConversion<int?>();
        row.Property(x => x.CharAsText).HasConversion(v => ((int)v).ToString(), v => (char)int.Parse(v));
        row.Property(x => x.ByteTens).HasConversion(v => v * 10, v => (byte)(v / 10));
        row.Property(x => x.ShortTens).HasConversion(v => v * 10, v => (short)(v / 10));
        row.Property(x => x.IntTens).HasConversion(v => v * 10L, v => (int)(v / 10));
        row.Property(x => x.NIntTens).HasConversion(v => v * 10L, v => (int?)(v / 10));
        row.Property(x => x.IntAsText).HasConversion(v => (v * 10L).ToString(), v => (int)(long.Parse(v) / 10));
        row.Property(x => x.IntAsLong).HasConversion<long>();
        row.Property(x => x.UintTens).HasConversion(v => v * 10L, v => (uint)(v / 10));
        row.Property(x => x.LongAsText).HasConversion<string>();
        row.Property(x => x.Cents).HasConversion(v => (long)(v * 100), v => v / 100m);
        row.Property(x => x.DoubleTens).HasConversion(v => v * 10, v => v / 10);
        row.Property(x => x.FloatTens).HasConversion(v => v * 10, v => v / 10);
        row.Property(x => x.Prefixed).HasConversion(v => "p" + v, v => v.Substring(1));
        row.Property(x => x.NPrefixed).HasConversion(v => "p" + v, v => v!.Substring(1));
        row.Property(x => x.YesNo).HasConversion(v => v ? "Y" : "N", v => v == "Y");
        row.Property(x => x.NBoolAsNumber).HasConversion<int?>();
        row.Property(x => x.GuidAsText).HasConversion<string>();
        row.Property(x => x.DateAsTicks).HasConversion(v => v.Ticks, v => new DateTime(v, DateTimeKind.Utc));
        row.Property(x => x.DayAsNumber).HasConversion(v => v.DayNumber, v => DateOnly.FromDayNumber(v));
        row.Property(x => x.AtAsTicks).HasConversion(v => v.UtcTicks, v => new DateTimeOffset(v, TimeSpan.Zero));
        row.Property(x => x.ClockAsTicks).HasConversion(v => v.Ticks, v => new TimeOnly(v));
        row.Property(x => x.SpanAsTicks).HasConversion<long>();
        row.Property(x => x.Tag).HasConversion(v => v.Value, v => new StoredTag(v));
        row.Property(x => x.PrefixedTag).HasConversion(v => "p" + v.Value, v => new StoredTag(v.Substring(1)));
        row.Property(x => x.NRank).HasConversion(v => v!.Value.Value, v => new StoredRank(v));
        row.Property(x => x.Rank).HasConversion(v => v.Value, v => new StoredRank(v));
        row.Property(x => x.LevelAsText).HasConversion<string>();
    }

    private static List<StoredRow> Rows()
        => [.. Enumerable.Range(0, 5).Select(i => new StoredRow
        {
            Id = i + 1,
            CharAsNumber = "A5\0\ue000a"[i], NCharAsNumber = new char?[] { 'A', '5', null, '\ue000', 'a' }[i], CharAsText = "A5\u0001\ue000a"[i], PlainChar = "A56xa"[i],
            ByteTens = new byte[] { 0, 5, 50, 65, 30 }[i], ShortTens = new short[] { 0, 5, -5, 650, 7000 }[i], IntTens = new[] { 0, 5, -5, 65, 500000000 }[i], NIntTens = new int?[] { null, 5, -5, 65, 500000000 }[i],
            IntAsText = new[] { 0, 5, -5, 65, 500000000 }[i], IntAsLong = new[] { 0, 5, -5, 65, 500000000 }[i], PlainInt = new[] { 0, 5, -5, 65, 500000000 }[i], UintTens = new uint[] { 0, 5, 50, 65, 500000000 }[i], LongAsText = new[] { 0, 5, -5, 65, 5000000000 }[i],
            Cents = new[] { 0m, 0.05m, 5m, 65m, 0.65m }[i], DoubleTens = new[] { 0, 0.5, 5, 6.5, 65 }[i], FloatTens = new[] { 0f, 0.5f, 5f, 6.5f, 0.1f }[i],
            Prefixed = new[] { "", "A", "65", "pA", "5" }[i], NPrefixed = new[] { null, "A", "65", "pA", "5" }[i], YesNo = i % 2 == 0, NBoolAsNumber = new bool?[] { null, true, false, true, false }[i],
            GuidAsText = i == 0 ? Guid.Empty : new Guid(i, 0, 0, new byte[8]), DateAsTicks = i == 0 ? new DateTime(5, DateTimeKind.Utc) : Day.AddDays(i), DayAsNumber = i == 0 ? DateOnly.FromDayNumber(65) : new DateOnly(2026, 1, i),
            AtAsTicks = new DateTimeOffset(Day.AddDays(i)), ClockAsTicks = new TimeOnly(i, 0), SpanAsTicks = TimeSpan.FromTicks(i * 5), Tag = new StoredTag(new[] { "", "A", "65", "x", "5" }[i]), PrefixedTag = new StoredTag(new[] { "", "A", "65", "pA", "5" }[i]),
            Rank = new StoredRank(new[] { 0, 5, 65, 1, 2 }[i]), NRank = i == 0 ? null : new StoredRank(new[] { 0, 5, 65, 1, 2 }[i]), PlainFloat = new[] { 0f, 0.5f, 5f, float.PositiveInfinity, 0.1f }[i],
            LevelAsText = new[] { KindLevel.None, KindLevel.One, KindLevel.Final, KindLevel.One, KindLevel.None }[i],
        })];

    private static readonly object[] Values =
    [
        'A', '5', '\ue000', "A", "65", "5", "53", "", "pA", "p65", "Y", "1", "True", "True ", "00000000-0000-0000-0000-000000000000", "2026-01-02", "One", "xyz",
        (sbyte)5, (sbyte)-5, (byte)65, (short)65, (short)-5, 0, 1, 5, 65, -5, 300, 500, 650, 70000, 65L, -5L, 5000000000L, 50000000000L, (ushort)65, 65u, 4294967295u, 5000000000ul, ulong.MaxValue,
        5m, 65m, 0.65m, 65.5m, 1e20m, 5.0, 0.1, 65.5, 1e20, 1e300, 5f, 0.1f, 1e20f, true, false, Guid.Empty,
        Day, Day.AddDays(1), new DateOnly(2026, 1, 2), new DateTimeOffset(Day.AddDays(1)), new TimeOnly(1, 0), TimeSpan.FromTicks(5), TimeSpan.FromHours(1),
        new StoredTag("A"), new StoredRank(5), KindLevel.Final, KindLevel.One, new byte[] { 65 },
    ];

    /// <summary>Every property beside every value: under object, under an interface, as the number C# compares two of, and by an operator of the value object's own.</summary>
    private static IEnumerable<(string Text, Expression<Func<StoredRow, bool>> Lambda)> Conditions()
    {
        var x = Expression.Parameter(typeof(StoredRow), "x");
        foreach (var property in typeof(StoredRow).GetProperties().Where(property => property.Name != nameof(StoredRow.Id)))
        foreach (var value in Values)
        {
            var member = Expression.Property(x, property);
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            foreach (var boxed in new[] { typeof(object), typeof(IComparable) }.Where(boxed => boxed.IsAssignableFrom(type) && boxed.IsInstanceOfType(value)))
            {
                yield return Of(Expression.Equal(Expression.Convert(member, boxed), Expression.Constant(value, boxed)));
                yield return Of(Expression.NotEqual(Expression.Constant(value, boxed), Expression.Convert(member, boxed)));
            }

            // What C# writes for x.Count == 5000000000L: both sides are longs.
            foreach (var wide in new[] { typeof(int), typeof(long) }.Where(_ => Widened(type) && value is int or long or char))
            {
                if (value is char != (type == typeof(char)) && value is char || wide == typeof(int) && value is long) continue;

                var to = type == property.PropertyType ? wide : typeof(Nullable<>).MakeGenericType(wide);
                var other = Expression.Constant(Convert.ChangeType(value is char c ? (int)c : value, wide, CultureInfo.InvariantCulture), to);
                yield return Of(Expression.Equal(Expression.Convert(member, to), other));
                yield return Of(Expression.NotEqual(other, Expression.Convert(member, to)));
                // Not of a char, which PostgreSQL orders by the column's collation: a record of LambdaOverARowLiveTests.
                if (type != typeof(char)) yield return Of(Expression.LessThan(Expression.Convert(member, to), other));
            }

            if (type != value.GetType() && Operator("op_Equality") is { } equals && Operator("op_Inequality") is { } differs)
            {
                var lifted = type != property.PropertyType;
                var other = Expression.Constant(value, lifted ? typeof(Nullable<>).MakeGenericType(value.GetType()) : value.GetType());
                yield return Of(Expression.Equal(member, other, false, equals));
                yield return Of(Expression.NotEqual(member, other, false, differs));
            }

            // The one for these two types exactly: the binder takes a short for an int.
            MethodInfo? Operator(string name)
                => type.GetMethods().SingleOrDefault(method => method.Name == name && method.GetParameters() is [var left, var right] && left.ParameterType == type && right.ParameterType == value.GetType());

            (string, Expression<Func<StoredRow, bool>>) Of(Expression body)
                => ($"{body} with the {value.GetType().Name} {Convert.ToString(value, CultureInfo.InvariantCulture)}", Expression.Lambda<Func<StoredRow, bool>>(body, x));
        }

        static bool Widened(Type type) => type == typeof(byte) || type == typeof(short) || type == typeof(int) || type == typeof(char);
    }

    private sealed class Stored(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => Configure(modelBuilder.Entity<StoredRow>());
    }

    private static void AssertRight(DbContextOptions options, Func<string, bool> written)
    {
        using var context = new Stored(options);
        var rows = Rows();
        List<(string Text, string Rows)> refused = [];
        var answers = KindsFamily.Ask(context, "stored", rows, row => row.Id, Conditions(), written, (text, lambda, refusal) =>
        {
            if (refusal.Message.Contains("is stored through a value converter: nothing writes the value as the column stores it", StringComparison.Ordinal))
                refused.Add((text, KindsFamily.InCSharp(lambda, rows, row => row.Id).Rows ?? ""));
        });

        Console.WriteLine($"{answers.Count} taken, {refused.Count} refused for the converter");
        Assert.IsGreaterThan(1000, answers.Count, "Nearly everything is refused.");
        var wrong = answers.Where(answer => !answer.IsRight).ToList();
        Assert.IsEmpty(wrong, $"{wrong.Count} of {answers.Count}:\n" + string.Join("\n", wrong.Take(15)));

        // And nothing is refused that tells one row from another, but for two things: a date beside another
        // type of date, which no spelling has a literal of and which was refused before, and an operator of
        // the value object's own over a column that is not the value it compares.
        Assert.IsGreaterThan(500, refused.Count, "Too little is refused to say anything.");
        string[] known = [nameof(StoredRow.DateAsTicks), nameof(StoredRow.DayAsNumber), nameof(StoredRow.AtAsTicks), nameof(StoredRow.PrefixedTag)];
        var everyRow = string.Join(",", rows.Select(row => row.Id));
        var told = refused.Where(answer => answer.Rows.Length > 0 && answer.Rows != everyRow && !known.Any(name => answer.Text.Contains(name, StringComparison.Ordinal))
                                              && !(answer.Text.StartsWith("(x.Tag ", StringComparison.Ordinal) && answer.Text.Contains("with the Int32", StringComparison.Ordinal))).ToList();
        Assert.IsEmpty(told, $"{told.Count} of {refused.Count}:\n" + string.Join("\n", told.Take(15)));
    }

    /// <summary>
    /// Every condition over a converted property that is taken is true of the rows C# says, or under
    /// <c>object</c> of the rows whose values are equal (#626). SQLite has no literal for an infinity and
    /// reads no cast of PostgreSQL's.
    /// </summary>
    [TestMethod]
    public void What_is_taken_beside_a_converted_property_is_true_of_the_rows_CSharp_says_on_SQLite()
        => AssertRight(KindsFamily.Options().UseSqlite("Data Source=:memory:").Options, sql => !sql.Contains("::", StringComparison.Ordinal) && !sql.Contains('\0'));

    [TestMethod]
    [TestCategory("Integration")]
    public void What_is_taken_beside_a_converted_property_is_true_of_the_rows_CSharp_says_on_PostgreSQL()
    {
        using var server = PostgresServer.Open();
        var name = $"sk_{Guid.NewGuid():N}";
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString();
            AssertRight(KindsFamily.Options().UseNpgsql(connection).Options, sql => !sql.Contains('\0'));
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }
}
