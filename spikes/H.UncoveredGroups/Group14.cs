using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>A converter the provider puts between a C# type and a store type made for another (#721, #713).</summary>
internal static class Group14
{
    private sealed class Bill : IRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "a";
        public int Fee { get; set; }
        public double Ratio { get; set; }
    }

    private static Bill[] Rows() => [new() { Fee = 5, Ratio = 0.1 }, new() { Fee = 6, Ratio = 0.2 }, new() { Fee = 5000, Ratio = 0.5 }];

    public static void Run()
    {
        foreach (var server in Server.All)
        {
            void Ask(string cell, Expression<Func<Bill, bool>> condition) => Conditions.Ask<Bill>(server, cell, (_, bill) =>
            {
                bill.Property(x => x.Fee).HasColumnType("money");
                bill.Property(x => x.Ratio).HasColumnType("real");
            }, condition, Rows);

            // A filter of SQL Server takes nothing computed, so the first is PostgreSQL's alone.
            if (server.IsPostgres)
            {
                Ask("the first cell, text + int in money == a5", x => x.Code + x.Fee == "a5");
                Ask("text + int in money != a5", x => x.Code + x.Fee != "a5");
            }

            Ask("int in money == 5", x => x.Fee == 5);
            Ask("double in real == 0.1", x => x.Ratio == 0.1);
            Ask("double in real > 0.1", x => x.Ratio > 0.1);
            Ask("double in real == 0.5", x => x.Ratio == 0.5);
        }
    }
}
