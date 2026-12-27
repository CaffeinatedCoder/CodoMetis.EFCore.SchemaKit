using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SchemaKit.Spikes.H;

/// <summary>A converter, a store type and a type mapping that a convention gives, and no property says.</summary>
internal static class Group03
{
    private enum Status
    {
        Open,
        Closed,
    }

    private readonly record struct Cents(decimal Value);

    private sealed class CentsConverter() : ValueConverter<Cents, long>(v => (long)(v.Value * 100), v => new Cents(v / 100m));

    private sealed class Order : IRow
    {
        public int Id { get; set; }
        public Status Status { get; set; }
        public Status? Before { get; set; }
        public string Code { get; set; } = "";
        public Cents Price { get; set; }
        public bool Paid { get; set; }
    }

    private static Order[] Rows() =>
    [
        new() { Status = Status.Closed, Before = Status.Closed, Code = "a", Price = new(5m), Paid = true },
        new() { Status = Status.Open, Before = Status.Open, Code = "b", Price = new(6m) },
        new() { Status = Status.Closed, Code = "A", Price = new(0.05m) },
    ];

    public static void Run()
    {
        var conventions = new Setup(_ => { })
        {
            Conventions = c =>
            {
                c.Properties<Status>().HaveConversion<string>();
                c.Properties<Cents>().HaveConversion<CentsConverter>();
                c.Properties<string>().HaveMaxLength(20).AreUnicode(false);
                c.Properties<bool>().HaveConversion<int>();
            },
        };

        foreach (var server in Server.All)
        {
            void Ask(string cell, Expression<Func<Order, bool>> condition) => Conditions.Ask<Order>(server, cell, (_, _) => { }, condition, Rows, conventions);

            Ask("HaveConversion<string>(), x.Status == Closed", x => x.Status == Status.Closed);
            Ask("the same over a nullable, x.Before != Closed", x => x.Before != null && x.Before != Status.Closed);
            Ask("HaveConversion<CentsConverter>(), x.Price == 5", x => x.Price == new Cents(5m));
            Ask("HaveConversion<int>() of a bool, x.Paid", x => x.Paid);
            Ask("AreUnicode(false), x.Code == a", x => x.Code == "b");
            Ask("an order over the enum as text, x.Status > Open", x => x.Status > Status.Open);
            // DefaultTypeMapping says how a value is written where no property stands beside it.
            Conditions.Ask<Order>(server, "DefaultTypeMapping<Status>() alone, x.Status == Closed", (_, _) => { }, x => x.Status == Status.Closed, Rows, new Setup(_ => { })
            {
                Conventions = c =>
                {
                    c.DefaultTypeMapping<Status>().HasConversion<string>();
                    c.Properties<Cents>().HaveConversion<CentsConverter>();
                },
            });
        }
    }
}
