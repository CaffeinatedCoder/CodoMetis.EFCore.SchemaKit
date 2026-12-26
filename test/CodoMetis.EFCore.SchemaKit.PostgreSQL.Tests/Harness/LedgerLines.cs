using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CodoMetis.EFCore.SchemaKit.Tests.OverARow;

public enum LineKind { Open, Closed }

/// <summary>A line of a ledger, with a property of each kind a condition may read otherwise than C# does.</summary>
public sealed class Line
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string? Nick { get; set; }
    public string Name { get; set; } = "";
    public int Total { get; set; }
    public int? Count { get; set; }
    public decimal Amount { get; set; }
    public decimal? Price { get; set; }
    public double Ratio { get; set; }
    public bool Plain { get; set; }
    public LineKind Kind { get; set; }
    public DateOnly Day { get; set; }
    public Guid Key { get; set; }
    public ulong? Big { get; set; }
    public char Grade { get; set; } = 'a';

    // An interval on PostgreSQL, and on SQL Server a time of day, which holds no negative one.
    public TimeSpan? Took { get; set; }

    // Stored as cents, all three through one converter, and in tenths of a cent through another.
    public decimal Paid { get; set; }
    public decimal Owed { get; set; }
    public decimal? Part { get; set; }
    public decimal Exact { get; set; }

    // Stored as cents by two lambdas that differ in the Nullable alone.
    public decimal? Fee { get; set; }
    public decimal Cost { get; set; }

    // An integer in a column with two decimal places.
    public int Scaled { get; set; }

    // Stored as a letter, and behind a prefix.
    public bool Flag { get; set; }
    public string Secret { get; set; } = "";
}

/// <summary>A condition and rows that tell its two readings apart: C#'s, over the compiled lambda, and the database's.</summary>
internal sealed record RowCase(Expression<Func<Line, bool>> Condition, params Line[] Rows)
{
    /// <summary>The rows the lambda is true of, by their place.</summary>
    public string InCSharp => string.Join(",", Rows.Select((row, at) => (row, at)).Where(pair => Condition.Compile()(pair.row)).Select(pair => pair.at + 1));

    public override string ToString() => Condition.Body.ToString();
}

/// <summary>
/// Lambdas over a row (issues 549, 550 and 518): the ones whose stored condition holds for exactly the
/// rows the lambda does, and the ones that are refused because it would not. One table for the
/// tests without a server and for each provider's live test, which the SQL Server package's
/// project links.
/// </summary>
internal static class LedgerLines
{
    private static readonly ValueConverter<decimal, int> Cents = new(v => (int)(v * 100), v => v / 100m);

    public static void Configure(EntityTypeBuilder<Line> lines)
    {
        lines.Property(x => x.Id).ValueGeneratedNever();
        lines.Property(x => x.Paid).HasConversion(Cents);
        lines.Property(x => x.Owed).HasConversion(Cents);
        lines.Property(x => x.Part).HasConversion(Cents);
        lines.Property(x => x.Exact).HasConversion(v => (int)(v * 1000), v => v / 1000m);
        lines.Property(x => x.Fee).HasConversion(v => (int?)(v!.Value * 100), v => v / 100m);
        lines.Property(x => x.Cost).HasConversion(v => (int)(v * 100), v => v / 100m);
        lines.Property(x => x.Scaled).HasConversion<decimal>().HasPrecision(18, 2);
        lines.Property(x => x.Flag).HasConversion(v => v ? "Y" : "N", v => v == "Y");
        lines.Property(x => x.Secret).HasConversion(v => "enc:" + v, v => v.Substring(4));
    }

    /// <summary>Taken, on every database: the condition is true of a row exactly when the lambda is.</summary>
    public static readonly RowCase[] Alike =
    [
        // Two operands in front that are no text, and a value (#656): PostgreSQL joins no two of them.
        new(x => x.Key + (x.Total + x.Code) == "00000000-0000-0000-0000-0000000000015a", new Line { Key = new Guid("00000000-0000-0000-0000-000000000001"), Total = 5, Code = "a" }, new Line { Total = 5, Code = "a" }),
        new(x => x.Total + (x.Key + (x.Total + x.Code)) == "500000000-0000-0000-0000-0000000000005a", new Line { Total = 5, Code = "a" }, new Line { Total = 5, Code = "b" }),
        new(x => 7 + (x.Total + x.Code) == "75a", new Line { Total = 5, Code = "a" }, new Line { Total = 6, Code = "a" }),
        new(x => -7 + (x.Total + x.Code) != "-75a", new Line { Total = 5, Code = "a" }, new Line { Total = 6, Code = "a" }),
        new(x => x.Total + ((x.Count ?? 5) + x.Code) == "15a", new Line { Total = 1, Code = "a" }, new Line { Total = 1, Count = 6, Code = "a" }),

        new(x => x.Total > 3, new Line { Total = 3 }, new Line { Total = 4 }),
        new(x => x.Nick != "a", new Line { Nick = "a" }, new Line { Nick = "b" }, new Line()),

        // What a null test settles (#548).
        new(x => x.Count != null && !(x.Count > 5), new Line { Count = 5 }, new Line { Count = 6 }, new Line()),
        new(x => x.Count == null || !(x.Count > 5), new Line { Count = 5 }, new Line { Count = 6 }, new Line()),
        new(x => !(x.Count != null && x.Count > 5), new Line { Count = 5 }, new Line { Count = 6 }, new Line()),
        new(x => (x.Count != null && x.Plain || x.Count != null && x.Total == 1) && x.Count != 5, new Line { Count = 5, Plain = true }, new Line { Count = 6, Total = 1 }, new Line { Plain = true, Total = 1 }),
        new(x => x.Plain && x.Code != null, new Line { Plain = true }, new Line()),
        new(x => (x.Nick ?? x.Code ?? x.Name) == "b", new Line { Nick = "b" }, new Line { Code = "b" }, new Line { Name = "b" }),
        new(x => x.Code.Length > 1L, new Line { Code = "a" }, new Line { Code = "ab" }),
        new(x => (x.Price ?? 5m) > 4m, new Line { Price = 4m }, new Line { Price = 4.5m }, new Line()),

        // A property stored through a converter, by itself and beside one stored alike (#549).
        new(x => x.Paid == 5m, new Line { Paid = 5m }, new Line { Paid = 0.05m }),
        new(x => x.Paid == x.Owed, new Line { Paid = 5m, Owed = 5m }, new Line { Paid = 5m }),
        new(x => (x.Part ?? x.Paid) == x.Owed, new Line { Part = 5m, Owed = 5m }, new Line { Paid = 5m, Owed = 5m }, new Line { Part = 5m, Paid = 4m, Owed = 4m }),
        new(x => (x.Part ?? x.Paid) != x.Owed, new Line { Part = 5m, Owed = 5m }, new Line { Paid = 5m, Owed = 5m }, new Line { Part = 5m, Paid = 4m, Owed = 4m }),
        new(x => x.Part == null, new Line { Part = 5m }, new Line()),
        new(x => (x.Fee ?? x.Cost) == x.Cost, new Line { Fee = 5m, Cost = 5m }, new Line { Fee = 5m, Cost = 4m }, new Line { Cost = 4m }),
        new(x => x.Part.HasValue == x.Plain, new Line { Part = 5m, Plain = true }, new Line { Part = 5m }, new Line { Plain = true }, new Line()),
        new(x => x.Part.HasValue != x.Count.HasValue, new Line { Part = 5m, Count = 1 }, new Line { Part = 5m }, new Line { Count = 1 }, new Line()),
        new(x => x.Flag && x.Total > 1, new Line { Flag = true, Total = 2 }, new Line { Total = 2 }),
        new(x => !x.Flag, new Line { Flag = true }, new Line()),

        // A null given a value, or left out by a null test (#550).
        new(x => x.Code.Replace("-", x.Nick ?? "") == x.Name, new Line { Code = "a-b", Name = "ab" }, new Line { Code = "a-b", Name = "a_b", Nick = "_" }, new Line { Code = "a-b", Name = "ab", Nick = "_" }),
        new(x => x.Nick != null && x.Code.Replace("-", x.Nick) == x.Name, new Line { Code = "a-b", Name = "ab" }, new Line { Code = "a-b", Name = "a_b", Nick = "_" }),

        // The text of an integer and of a Guid (#518).
        new(x => x.Code + x.Total == "a-5", new Line { Code = "a", Total = -5 }, new Line { Code = "a", Total = 5 }),
        new(x => x.Code + x.Count == "a5", new Line { Code = "a", Count = 5 }, new Line { Code = "a5" }, new Line { Code = "a" }),
        new(x => x.Code + (x.Count ?? 5) == "a5", new Line { Code = "a" }, new Line { Code = "a", Count = 6 }),
        new(x => x.Code + x.Key == "a0a0b0c0d-0000-0000-0000-00000000000e", new Line { Code = "a", Key = new Guid("0a0b0c0d-0000-0000-0000-00000000000e") }, new Line { Code = "a" }),
    ];

    /// <summary>
    /// Refused when the model is finalized: a property stored through a converter inside an
    /// expression (#549). The rows are the ones the condition was right and wrong about when it was taken.
    /// </summary>
    public static readonly (string Property, RowCase Case)[] ConvertedInside =
    [
        (nameof(Line.Paid),   new(x => x.Paid == (x.Price ?? x.Amount), new Line { Paid = 5m, Amount = 5m }, new Line { Paid = 5m, Amount = 500m })),
        (nameof(Line.Part),   new(x => (x.Part ?? x.Amount) == x.Amount, new Line { Part = 5m, Amount = 5m }, new Line { Part = 5m, Amount = 500m })),
        (nameof(Line.Part),   new(x => (x.Part ?? x.Exact) == x.Paid, new Line { Exact = 5m, Paid = 5m }, new Line { Exact = 0.5m, Paid = 5m })),
        (nameof(Line.Secret), new(x => x.Secret.Length == x.Total, new Line { Secret = "ab", Total = 2 }, new Line { Secret = "ab", Total = 6 })),
        (nameof(Line.Secret), new(x => x.Secret.ToLower() == x.Name, new Line { Secret = "AB", Name = "ab" }, new Line { Secret = "AB", Name = "enc:ab" })),
        (nameof(Line.Flag),   new(x => x.Flag == x.Count.HasValue, new Line { Flag = true, Count = 1 }, new Line { Flag = true })),
        (nameof(Line.Part),   new(x => (x.Part ?? x.Paid) > x.Owed, new Line { Part = 5m }, new Line())),
    ];

    /// <summary>Refused where the lambda is written: a property that can be null where C#'s meaning of a null is no NULL (#550).</summary>
    public static readonly RowCase[] NullableInput =
    [
        new(x => x.Code.Replace("-", x.Nick) == x.Name, new Line { Code = "a-b", Name = "ab" }, new Line { Code = "a-b", Name = "a_b", Nick = "_" }),
        new(x => x.Code.Replace("-", x.Nick) == null, new Line { Code = "a" }),
        new(x => x.Nick == "b" || x.Code.Replace("-", x.Nick) == x.Name, new Line { Code = "a-b", Name = "ab" }),
    ];

    /// <summary>
    /// Refused where the lambda is written: a char compared with a number, both read from the row (#619).
    /// C# compares the code. The rows tell a code from a digit: 'A' is 65, and '5' is 53.
    /// </summary>
    public static readonly RowCase[] CharBesideNumber =
    [
        new(x => x.Grade == x.Total, Coded()),
        new(x => x.Grade != x.Total, Coded()),
        new(x => x.Grade > x.Total, Coded()),
        new(x => x.Total <= x.Grade, Coded()),
        new(x => x.Grade == (x.Count ?? 53), Coded()),
    ];

    private static Line[] Coded() => [new() { Grade = 'A', Total = 65, Count = 65 }, new() { Grade = '5', Total = 5, Count = 5 }, new() { Grade = 'A', Total = 5 }, new() { Grade = '5', Total = 53 }];

    /// <summary>Refused where the lambda is written: a value whose text is another in a database (#518).</summary>
    public static readonly (Type Type, RowCase Case)[] OtherText =
    [
        (typeof(bool),     new(x => x.Code + "/" + x.Plain == "a/True", new Line { Code = "a", Plain = true })),
        (typeof(LineKind), new(x => x.Code + "/" + x.Kind == "a/Closed", new Line { Code = "a", Kind = LineKind.Closed })),
        (typeof(DateOnly), new(x => x.Code + x.Day == x.Name, new Line { Code = "a", Day = new DateOnly(2026, 1, 2) })),
        (typeof(double),   new(x => x.Code + x.Ratio == "a1E+20", new Line { Code = "a", Ratio = 1e20 })),
        (typeof(decimal),  new(x => x.Code + x.Price == "a5.5", new Line { Code = "a", Price = 5.5m })),
        (typeof(decimal),  new(x => x.Code + (x.Price ?? 5m) == "a5", new Line { Code = "a" })),
        (typeof(double),   new(x => x.Code + 5.5 == "a5.5", new Line { Code = "a" })),
    ];
}
