using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>A value object that holds a text. What an operator of its own beside another type is, is <c>OwnEqualityTests</c>'.</summary>
public sealed record StoredTag(string Value);

/// <summary>The same as a struct that holds a number.</summary>
public readonly record struct StoredRank(int Value);

/// <summary>A JSON document with a <c>char</c> that is stored as its number.</summary>
public sealed class StoredDocument
{
    public char Letter { get; set; }
}

/// <summary>A row whose every property is stored through a converter, but for those that begin with Plain.</summary>
public sealed class StoredRow
{
    public int Id { get; set; }
    public char CharAsNumber { get; set; }
    public char? NCharAsNumber { get; set; }
    public char CharAsText { get; set; }
    public char CharAsLong { get; set; }
    public char CharAsString { get; set; }
    public char CharAsTheNext { get; set; }
    public char CharAsLower { get; set; }
    public char DigitAsDecimal { get; set; }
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
    public string PlainText { get; set; } = "";
    public string? NPlainText { get; set; }
    public float PlainFloat { get; set; }
    public StoredDocument Document { get; set; } = new();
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
        row.Property(x => x.CharAsLong).HasConversion<long>();
        row.Property(x => x.CharAsString).HasConversion<string>();
        row.Property(x => x.CharAsTheNext).HasConversion(v => (char)(v + 1), v => (char)(v - 1));
        row.Property(x => x.CharAsLower).HasConversion(v => char.ToLowerInvariant(v), v => char.ToUpperInvariant(v));
        row.Property(x => x.DigitAsDecimal).HasConversion(v => (decimal)(v - '0'), v => (char)((int)v + '0')).HasPrecision(18, 2);
        row.ComplexProperty(x => x.Document, document => document.ToJson().Property(x => x.Letter).HasConversion<int>());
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
            CharAsNumber = "A5\0\ue000a"[i], NCharAsNumber = new char?[] { 'A', '5', null, '\ue000', 'a' }[i], CharAsText = "A5\u0001\ue000a"[i], PlainChar = "A56xa"[i], PlainText = new[] { "A", "5", " ", "pA", "a" }[i], NPlainText = new[] { "A", "5", null, "pA", "a" }[i],
            CharAsLong = "A56xa"[i], CharAsString = "A56xa"[i], CharAsTheNext = "A56xa"[i], CharAsLower = "A5\ue000XB"[i], DigitAsDecimal = "05912"[i], Document = new StoredDocument { Letter = "A56xa"[i] },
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

    /// <summary>Every property beside every value: under object, under an interface, as the number C# compares two of, and by the operator the property's type has.</summary>
    private static IEnumerable<(string Text, Expression<Func<StoredRow, bool>> Lambda)> Conditions()
    {
        var x = Expression.Parameter(typeof(StoredRow), "x");
        foreach (var property in typeof(StoredRow).GetProperties().Where(property => property.Name is not (nameof(StoredRow.Id) or nameof(StoredRow.Document))))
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

            if (type == value.GetType() && Operator("op_Equality") is { } equals && Operator("op_Inequality") is { } differs)
            {
                var other = Expression.Constant(value, property.PropertyType);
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

        // And nothing is refused that tells one row from another, but for a date beside another type of
        // date, which no spelling has a literal of and which was refused before.
        Assert.IsGreaterThan(500, refused.Count, "Too little is refused to say anything.");
        string[] known = [nameof(StoredRow.DateAsTicks), nameof(StoredRow.DayAsNumber), nameof(StoredRow.AtAsTicks)];
        var everyRow = string.Join(",", rows.Select(row => row.Id));
        var told = refused.Where(answer => answer.Rows.Length > 0 && answer.Rows != everyRow && !known.Any(name => answer.Text.Contains(name, StringComparison.Ordinal))).ToList();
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

    private const string One = "A";
    private static readonly string Text = "A";
    private static readonly string? None = null;
    private static object Boxed { get; } = "A"; // No readonly field: EF Core reads one as a constant.
    private static bool Yes { get; } = true;
    private static readonly IEnumerable<char> Chars = "A";
    private static readonly IComparable Comparable = "A";
    private static readonly StoredTag Tagged = new("A");

#pragma warning disable CS0252, CS0253 // Two references are compared on purpose. The compiler warns of a variable that is an object, and not of a cast by hand.
    /// <summary>
    /// Comparisons of which one side alone is cast to <c>object</c>, in every shape one can have (#798, #801, #806, #807), with
    /// what each is written as in PostgreSQL's and SQL Server's spelling inside the marker. Outside it each is refused.
    /// </summary>
    private static readonly (Expression<Func<StoredRow, bool>> Lambda, string OnPostgres, string OnSqlServer)[] OnOneSide =
    [
        // The property is cast and the text is not: a constant and a variable, on either side, under == and !=.
        (x => (object)x.Prefixed == One, "{Prefixed} = 'pA'", "{Prefixed} = N'pA'"), (x => (object)x.Prefixed != Text, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"), (x => One == (object)x.Prefixed, "'pA' = {Prefixed}", "N'pA' = {Prefixed}"), (x => Text != (object)x.Prefixed, "'pA' <> {Prefixed}", "N'pA' <> {Prefixed}"),
        (x => (object)x.PlainText != One, "{PlainText} <> 'A'", "{PlainText} <> N'A'"), (x => (object)x.PlainText == Text, "{PlainText} = 'A'", "{PlainText} = N'A'"),
        (x => (object?)x.NPlainText != One, "({NPlainText} <> 'A' OR {NPlainText} IS NULL)", "({NPlainText} <> N'A' OR {NPlainText} IS NULL)"),

        // The text is cast and the property is not.
        (x => x.Prefixed != (object)One, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"), (x => x.Prefixed == (object)Text, "{Prefixed} = 'pA'", "{Prefixed} = N'pA'"), (x => (object)Text != x.Prefixed, "'pA' <> {Prefixed}", "N'pA' <> {Prefixed}"), (x => x.PlainText != (object)One, "{PlainText} <> 'A'", "{PlainText} <> N'A'"),

        // A char, stored as its number, as another text, as another char, as the character and as a decimal, and a char?.
        (x => (object)x.CharAsNumber == One, "{CharAsNumber} = 65", "{CharAsNumber} = 65"), (x => (object)x.CharAsNumber != Text, "{CharAsNumber} <> 65", "{CharAsNumber} <> 65"), (x => One != (object)x.CharAsNumber, "65 <> {CharAsNumber}", "65 <> {CharAsNumber}"),
        (x => (object)(char?)x.CharAsNumber != One, "{CharAsNumber} <> 65", "{CharAsNumber} <> 65"), (x => (object?)x.NCharAsNumber != One, "({NCharAsNumber} <> 65 OR {NCharAsNumber} IS NULL)", "({NCharAsNumber} <> 65 OR {NCharAsNumber} IS NULL)"),
        (x => (object)x.CharAsLong != One, "{CharAsLong} <> 65", "{CharAsLong} <> CAST(65 AS bigint)"), (x => (object)x.CharAsText != Text, "{CharAsText} <> '65'", "{CharAsText} <> N'65'"), (x => (object)x.CharAsString != One, "{CharAsString} <> 'A'", "{CharAsString} <> N'A'"),
        (x => (object)x.CharAsTheNext != One, "{CharAsTheNext} <> 'B'", "{CharAsTheNext} <> N'B'"), (x => (object)x.CharAsLower == One, "{CharAsLower} = 'a'", "{CharAsLower} = N'a'"), (x => (object)x.DigitAsDecimal != "5", "{DigitAsDecimal} <> 5.0", "{DigitAsDecimal} <> 5.0"),
        (x => (object)x.PlainChar == One, "{PlainChar} = 'A'", "{PlainChar} = N'A'"), (x => (object)x.PlainChar != " ", "{PlainChar} <> ' '", "{PlainChar} <> N' '"),

        // Another type of reference on the other side: a text held as its characters or as an interface, and a value object.
        (x => (object)x.PlainChar != Chars, "{PlainChar} <> 'A'", "{PlainChar} <> N'A'"), (x => (object)x.PlainText != Chars, "{PlainText} <> 'A'", "{PlainText} <> N'A'"), (x => (object)x.CharAsNumber != (IComparable)One, "{CharAsNumber} <> 65", "{CharAsNumber} <> 65"), (x => (object)x.Prefixed != Comparable, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"),
        (x => (object)x.Tag != Tagged, "{Tag} <> 'A'", "{Tag} <> N'A'"), (x => x.PrefixedTag == (object)Tagged, "{PrefixedTag} = 'pA'", "{PrefixedTag} = N'pA'"), (x => (IComparable)x.Prefixed != (object)One, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"),

        // Two columns, a member of a JSON document, a cast under another one, under checked and around something computed.
        (x => (object)x.PlainText != x.NPlainText, "({PlainText} <> {NPlainText} OR {NPlainText} IS NULL)", "({PlainText} <> {NPlainText} OR {NPlainText} IS NULL)"), (x => x.PlainText == (object?)x.NPlainText, "{PlainText} = {NPlainText}", "{PlainText} = {NPlainText}"),
        (x => (object)x.Document.Letter != One, "{Document.Letter} <> 65", "{Document.Letter} <> 65"), (x => (object)(object)x.Prefixed != One, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"), (x => checked((object)x.Prefixed != One), "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"),
        (x => (object)x.PlainText.ToLower() != "a", "lower({PlainText}) <> 'a'", "LOWER({PlainText}) <> N'a'"), (x => x.PlainText.ToLower() == (object)"a", "lower({PlainText}) = 'a'", "LOWER({PlainText}) = N'a'"),

        // Inside a ??, around one, under a negation and behind an &&.
        (x => ((object?)x.NPlainText ?? "Z") != One, "coalesce({NPlainText}, 'Z') <> 'A'", "ISNULL({NPlainText}, N'Z') <> N'A'"), (x => (x.NPlainText ?? (object)"Z") != One, "coalesce({NPlainText}, 'Z') <> 'A'", "COALESCE({NPlainText}, N'Z') <> N'A'"), (x => (object)(x.NPlainText ?? "Z") != One, "coalesce({NPlainText}, 'Z') <> 'A'", "ISNULL({NPlainText}, N'Z') <> N'A'"),
        // A ?: with a cast by hand in it: the compiler converts the other branch by itself, whichever is taken.
        (x => x.Prefixed != (Yes ? (object)Text : "B"), "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"), (x => x.Prefixed != (Yes ? "A" : (object)Text), "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"), (x => (Yes ? (object)Text : "B") == x.Prefixed, "'pA' = {Prefixed}", "N'pA' = {Prefixed}"),
        (x => x.Prefixed != (Boxed ?? (object)"B"), "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'"),
        (x => !((object)x.Prefixed == One), "NOT ({Prefixed} = 'pA')", "{Prefixed} <> N'pA'"), (x => x.Id > 0 && (object)x.Prefixed != One, "({Id} > 0 AND {Prefixed} <> 'pA')", "({Id} > 0 AND {Prefixed} <> N'pA')"),
    ];

    /// <summary>
    /// What stays taken: no cast, both sides cast, a null test, and a variable that is an <c>object</c> by itself. For each EF Core's
    /// query finds the object's rows, but for a cast beside such a variable, for which it has none.
    /// </summary>
    private static readonly (Expression<Func<StoredRow, bool>> Lambda, string OnPostgres, string OnSqlServer, bool HasAQuery)[] Taken =
    [
        (x => (object)x.CharAsNumber == (object)One, "{CharAsNumber} = 65", "{CharAsNumber} = 65", true), (x => (object)One != (object)x.CharAsNumber, "65 <> {CharAsNumber}", "65 <> {CharAsNumber}", true), (x => (object?)x.NCharAsNumber != (object)Text, "({NCharAsNumber} <> 65 OR {NCharAsNumber} IS NULL)", "({NCharAsNumber} <> 65 OR {NCharAsNumber} IS NULL)", true),
        (x => (object)x.CharAsText == (object)One, "{CharAsText} = '65'", "{CharAsText} = N'65'", true), (x => (object)x.CharAsTheNext != (object)One, "{CharAsTheNext} <> 'B'", "{CharAsTheNext} <> N'B'", true), (x => (object)x.PlainChar != (object)One, "{PlainChar} <> 'A'", "{PlainChar} <> N'A'", true),
        (x => (object)x.Prefixed != (object)One, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'", true), (x => (object)x.PlainText == (object)Text, "{PlainText} = 'A'", "{PlainText} = N'A'", true), (x => (object)x.Tag != (object)Tagged, "{Tag} <> 'A'", "{Tag} <> N'A'", true), (x => (object)x.PlainText == (object?)x.NPlainText, "{PlainText} = {NPlainText}", "{PlainText} = {NPlainText}", true),
        (x => ((object?)x.NPlainText ?? "Z") != (object)One, "coalesce({NPlainText}, 'Z') <> 'A'", "ISNULL({NPlainText}, N'Z') <> N'A'", true),

        (x => x.CharAsNumber == 'A', "{CharAsNumber} = 65", "{CharAsNumber} = 65", true), (x => x.CharAsTheNext != 'A', "{CharAsTheNext} <> 'B'", "{CharAsTheNext} <> N'B'", true), (x => x.Prefixed == One, "{Prefixed} = 'pA'", "{Prefixed} = N'pA'", true), (x => x.Prefixed != Text, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'", true),

        // A null test, whatever is null: C# finds the rows without a value under a cast too.
        (x => (object?)x.NPlainText == null, "{NPlainText} IS NULL", "{NPlainText} IS NULL", true), (x => (object?)x.NPlainText != None, "{NPlainText} IS NOT NULL", "{NPlainText} IS NOT NULL", true), (x => (object?)x.NPrefixed != null, "{NPrefixed} IS NOT NULL", "{NPrefixed} IS NOT NULL", true), (x => x.NPrefixed == (object?)None, "{NPrefixed} IS NULL", "{NPrefixed} IS NULL", true),

        // A variable that is an object has no cast. The first two are the same value as x.Prefixed != (object)Text, for which the query finds other rows.
        (x => x.Prefixed != Boxed, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'", true), (x => Boxed == x.Prefixed, "'pA' = {Prefixed}", "N'pA' = {Prefixed}", true), (x => (x.NPlainText ?? Boxed) != One, "coalesce({NPlainText}, 'A') <> 'A'", "COALESCE({NPlainText}, N'A') <> N'A'", true),
        (x => (object)x.Prefixed != Boxed, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'", false), (x => (object)x.CharAsNumber != Boxed, "{CharAsNumber} <> 65", "{CharAsNumber} <> 65", false),

        // What the compiler converts beside such a variable is no cast: the 5 behind the ??, and the other branch of the ?:.
        (x => x.PlainText != (Boxed ?? 5), "{PlainText} <> 'A'", "{PlainText} <> N'A'", true), (x => x.Prefixed != (Boxed ?? 5), "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'", true), (x => x.Prefixed != (Yes ? Boxed : "B"), "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'", true),

        // Another type than object is none: EF Core has no query for it.
        (x => (IComparable)x.Prefixed != One, "{Prefixed} <> 'pA'", "{Prefixed} <> N'pA'", false),
    ];

#pragma warning restore CS0252, CS0253

    private static string Sql(string template) => "SELECT \"Id\" AS \"Value\" FROM stored WHERE " + System.Text.RegularExpressions.Regex.Replace(template.Replace("{Document.Letter}", "(\"Document\" ->> 'Letter')::int"), @"\{(\w+)\}", "\"$1\"");

    private static string InCSharp(Expression<Func<StoredRow, bool>> lambda, List<StoredRow> rows) => string.Join(",", rows.Where(lambda.Compile()).Select(row => row.Id));

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_comparison_with_one_side_alone_cast_to_object_is_refused_outside_the_marker(Provider provider)
    {
        using var context = new Stored(KindsFamily.Options().UseProvider(provider).Options);
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(StoredRow))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        var spelling = provider == Provider.SqlServer ? SqlServerSchema.Spelling : Shipped.Spelling;
        foreach (var (lambda, onPostgres, onSqlServer) in OnOneSide)
        {
            // Where the lambda is written nothing is refused: the marker is asked when the model is finalized.
            var unbound = UnboundLambda.Of(lambda, spelling, isPredicate: true);
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => unbound.Translate(facts), lambda.ToString()).Message, "on StoredRow casts one side alone to object", lambda.ToString());
            Assert.AreEqual(provider == Provider.SqlServer ? onSqlServer : onPostgres, UnboundLambda.Of(lambda.InMarker(), spelling, isPredicate: true).Translate(facts), lambda.ToString());
        }

        foreach (var (lambda, onPostgres, onSqlServer, _) in Taken)
        {
            Assert.AreEqual(provider == Provider.SqlServer ? onSqlServer : onPostgres, UnboundLambda.Of(lambda, spelling, isPredicate: true).Translate(facts), lambda.ToString());
            Assert.AreEqual(provider == Provider.SqlServer ? onSqlServer : onPostgres, UnboundLambda.Of(lambda.InMarker(), spelling, isPredicate: true).Translate(facts), lambda.ToString());
        }
    }

#pragma warning disable CS0252, CS0253 // Two references are compared on purpose. The compiler warns of a variable that is an object, and not of a cast by hand.
    /// <summary>The marker is around the column, or it is around nothing: a value has no type of the database's.</summary>
    [TestMethod]
    public void The_marker_lifts_a_cast_on_one_side_where_every_property_of_the_comparison_is_inside_it()
    {
        using var context = new Stored(KindsFamily.Options().UseProvider(Provider.Npgsql).Options);
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(StoredRow))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        string Written(Expression<Func<StoredRow, bool>> lambda) => UnboundLambda.Of(lambda, Shipped.Spelling, isPredicate: true).Translate(facts);

        Assert.AreEqual("{Prefixed} <> 'pA'", Written(x => CodoMetis.EFCore.SchemaKit.Sql.Unchecked((object)x.Prefixed) != One));
        Assert.AreEqual("({Id} > 0 AND {Prefixed} <> 'pA')", Written(x => x.Id > 0 && CodoMetis.EFCore.SchemaKit.Sql.Unchecked((object)x.Prefixed != One)));
        foreach (var lambda in new Expression<Func<StoredRow, bool>>[]
                 {
                     x => x.Prefixed != CodoMetis.EFCore.SchemaKit.Sql.Unchecked((object)Text), x => (object)CodoMetis.EFCore.SchemaKit.Sql.Unchecked(x.PlainText) != x.NPlainText,
                     x => CodoMetis.EFCore.SchemaKit.Sql.Unchecked((object)x.Prefixed != One) && (object)x.PlainText != One,
                 })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Written(lambda), lambda.ToString()).Message, "casts one side alone to object", lambda.ToString());

        // Beside SQL written by hand nothing is judged.
        Assert.AreEqual("({Prefixed} <> ('pA') OR ('pA') IS NULL)", CodoMetis.EFCore.SchemaKit.Translation.Internal.RawSql.Template(Written(x => (object)x.Prefixed != CodoMetis.EFCore.SchemaKit.Sql.Raw<string>("'pA'"))).ToString());
    }

#pragma warning restore CS0252, CS0253

    /// <summary>
    /// EF Core's query is the oracle. For what is taken it finds the object's rows. For what is refused it finds C#'s rows, or the
    /// object's, or there is none, by the column's converter, its type and the value, so nothing could be written that is right for all.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void Of_a_text_beside_a_char_what_is_taken_finds_the_rows_of_EF_Cores_query_on_PostgreSQL()
    {
        using var server = PostgresServer.Open();
        var name = $"sk_{Guid.NewGuid():N}";
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString();
            using var context = new Stored(KindsFamily.Options().UseNpgsql(connection).Options);
            context.Database.EnsureCreated();
            context.AddRange(Rows());
            context.SaveChanges();
            context.ChangeTracker.Clear();
            string OfTheObject(string template) => string.Join(",", context.Database.SqlQueryRaw<int>(Sql(template)).ToList().Order());
            string? OfTheQuery(Expression<Func<StoredRow, bool>> lambda)
            {
                try
                {
                    return string.Join(",", context.Set<StoredRow>().Where(lambda).Select(row => row.Id).OrderBy(id => id));
                }
                catch (Exception e) when (e is InvalidOperationException or PostgresException)
                {
                    return null;
                }
            }

            foreach (var (lambda, written, _, hasAQuery) in Taken)
                Assert.AreEqual(hasAQuery ? OfTheObject(written) : null, OfTheQuery(lambda), lambda.ToString());

            // Over the rows as they are read back: two texts of the test's own code are one reference where the compiler made them one.
            var read = context.Set<StoredRow>().AsNoTracking().OrderBy(row => row.Id).ToList();
            var refused = OnOneSide.Select(row => (Text: row.Lambda.ToString(), Query: OfTheQuery(row.Lambda), Object: OfTheObject(row.OnPostgres), CSharp: InCSharp(row.Lambda, read))).ToList();
            var others = refused.Where(row => row.Query is not null && row.Query != row.Object).ToList();
            Assert.IsGreaterThan(10, others.Count);
            foreach (var row in others) Assert.AreEqual(row.CSharp, row.Query, row.Text);
            Assert.IsTrue(refused.Exists(row => row.Query == row.Object) && refused.Exists(row => row.Query is null));
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }
}
