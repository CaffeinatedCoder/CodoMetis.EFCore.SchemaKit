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

    private sealed class Person : IRow
    {
        public int Id { get; set; }
        public CiText Name { get; set; } = new("");
    }

    private static Person[] Rows() => [new() { Name = new("a") }, new() { Name = new("A") }, new() { Name = new("b") }];

    public static void Run()
    {
        foreach (var server in Server.All)
        {
            void Ask(string cell, Expression<Func<Person, bool>> condition) => Conditions.Ask<Person>(server, cell, (_, person) =>
            {
                var name = person.Property(x => x.Name).HasConversion(v => v.Value, v => new CiText(v));
                // The server's own collation passes over case, which would hide it.
                if (!server.IsPostgres) name.UseCollation("Latin1_General_BIN2");
            }, condition, Rows);

            Ask("the first cell, x.Name == a", x => x.Name == "a");
            Ask("x.Name != a", x => x.Name != "a");
        }
    }
}
