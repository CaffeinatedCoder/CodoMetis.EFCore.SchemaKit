using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>A virtual column in a guard, over rows: PostgreSQL 18 alone has one. On 16 the column is stored, as the control.</summary>
internal static class Group22
{
    private sealed class Line : IRow
    {
        public int Id { get; set; }
        public int A { get; set; }
        public int? B { get; set; }
        public int? Total { get; private set; }
    }

    private static Line[] Rows() => [new() { A = 2, B = 4 }, new() { A = 2, B = 3 }, new() { A = 9 }, new() { A = 10, B = 1 }];

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            var stored = server == Server.Pg16;
            var setup = new Setup(_ => { }) { Npgsql = o => o.SetPostgresVersion(stored ? 16 : 18, 0) };
            void Ask(string cell, System.Linq.Expressions.Expression<Func<Line, bool>> condition) => Conditions.Ask<Line>(server, $"{(stored ? "stored" : "virtual")}, {cell}",
                (_, line) => line.Property(x => x.Total).HasComputedColumnSql("\"A\" + \"B\"", stored: stored), condition, Rows, setup, slots: [Slot.Guard]);

            // C# over the rows as they are read back: the total is the database's to compute.
            Ask("the first cell, x.Total > 5", x => x.Total > 5);
            Ask("x.Total == null", x => x.Total == null);
            Ask("x.Total != 6", x => x.Total != 6);
        }

        // SQL Server filters on no computed column.
        Conditions.Ask<Line>(Server.MsSql, "x.Total > 5", (_, line) => line.Property(x => x.Total).HasComputedColumnSql("[A] + [B]"), x => x.Total > 5, Rows);
    }
}
