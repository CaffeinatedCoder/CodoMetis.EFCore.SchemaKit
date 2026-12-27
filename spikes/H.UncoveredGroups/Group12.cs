using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

#pragma warning disable CS0660, CS0661 // The operator is with a string; Equals and GetHashCode are the record's.

namespace SchemaKit.Spikes.H;

/// <summary>An operator of a value object's own beside a value (#649).</summary>
internal static class Group12
{
    private sealed record CiText(string Value)
    {
        public static bool operator ==(CiText? a, string? b) => string.Equals(a?.Value, b, StringComparison.OrdinalIgnoreCase);

        public static bool operator !=(CiText? a, string? b) => !(a == b);
    }

    /// <summary>The other shape of it: an operator between two of the value objects.</summary>
    private sealed class CiName(string value) : IEquatable<CiName>
    {
        public string Value { get; } = value;

        public bool Equals(CiName? other) => string.Equals(Value, other?.Value, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? other) => Equals(other as CiName);

        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Value);

        public static bool operator ==(CiName? a, CiName? b) => Equals(a, b);

        public static bool operator !=(CiName? a, CiName? b) => !Equals(a, b);
    }

    private readonly record struct Shift(int Value)
    {
        public static bool operator ==(Shift a, int b) => Math.Abs(a.Value) == b;

        public static bool operator !=(Shift a, int b) => !(a == b);
    }

    private sealed class Person : IRow
    {
        public int Id { get; set; }
        public CiName Alias { get; set; } = new("");
        public Shift Shift { get; set; }
        public CiText Name { get; set; } = new("");
    }

    private static Person[] Rows() => [new() { Name = new("a"), Alias = new("a"), Shift = new(5) }, new() { Name = new("A"), Alias = new("A"), Shift = new(-5) }, new() { Name = new("b"), Alias = new("b"), Shift = new(1) }];

    public static void Run()
    {
        foreach (var server in Server.All)
        {
            void Ask(string cell, Expression<Func<Person, bool>> condition) => Conditions.Ask<Person>(server, cell, (_, person) =>
            {
                var name = person.Property(x => x.Name).HasConversion(v => v.Value, v => new CiText(v));
                // The server's own collation passes over case, which would hide it.
                if (!server.IsPostgres) name.UseCollation("Latin1_General_BIN2");
                var alias = person.Property(x => x.Alias).HasConversion(v => v.Value, v => new CiName(v));
                if (!server.IsPostgres) alias.UseCollation("Latin1_General_BIN2");
                person.Property(x => x.Shift).HasConversion(v => v.Value, v => new Shift(v));
            }, condition, Rows);

            Ask("the first cell, x.Name == a", x => x.Name == "a");
            Ask("x.Name != a", x => x.Name != "a");
            Ask("an operator by the absolute value, x.Shift == 5", x => x.Shift == 5);
            // Between two value objects, EF Core has a query: the way to write the first one, with the record's own equality, and an own operator.
            Ask("x.Name == new CiText(a), the record's equality", x => x.Name == new CiText("a"));
            Ask("an own operator between two objects, x.Alias == new CiName(a)", x => x.Alias == new CiName("a"));
        }
    }
}
