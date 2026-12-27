using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SchemaKit.Spikes.H;

/// <summary>A converter that converts nulls: the column holds a text for one.</summary>
internal static class Group23
{
    private sealed class NullAsBlank() : ValueConverter<string?, string?>(v => v ?? "", v => v == "" ? null : v, convertsNulls: true);

    private sealed class Person : IRow
    {
        public int Id { get; set; }
        public string? Nick { get; set; }
    }

    private static Person[] Rows() => [new() { Nick = "a" }, new(), new() { Nick = "b" }];

    public static void Run()
    {
        foreach (var server in Server.All)
        {
            void Ask(string cell, Expression<Func<Person, bool>> condition)
                => Conditions.Ask<Person>(server, cell, (_, person) => person.Property(x => x.Nick).HasConversion(new NullAsBlank()).HasMaxLength(50), condition, Rows);

            Ask("the first cell, x.Nick == null", x => x.Nick == null);
            Ask("x.Nick != null", x => x.Nick != null);
            Ask("x.Nick == a", x => x.Nick == "a");
        }
    }
}
