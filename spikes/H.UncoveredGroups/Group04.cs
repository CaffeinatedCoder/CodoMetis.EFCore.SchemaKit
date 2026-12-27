using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>Two columns of two store types, compared or in a ??.</summary>
internal static class Group04
{
    private sealed class Task : IRow
    {
        public int Id { get; set; }
        public DateTime Due { get; set; }
        public DateTime Closed { get; set; }
        public DateTime? Moved { get; set; }
        public string Handle { get; set; } = "";
        public string Name { get; set; } = "";
        public string Fixed { get; set; } = "";
        public string? Nick { get; set; }
    }

    private static DateTime Utc(int hour, int minute = 0) => new(2026, 1, 2, hour, minute, 0, DateTimeKind.Utc);

    private static DateTime Local(int hour, int minute = 0) => new(2026, 1, 2, hour, minute, 0, DateTimeKind.Unspecified);

    private static Task[] Rows() =>
    [
        new() { Due = Utc(12), Closed = Local(11, 30), Moved = Local(11, 30), Handle = "ABC", Name = "abc", Fixed = "abc", Nick = "ABC" },
        new() { Due = Utc(12), Closed = Local(12, 30), Handle = "abc", Name = "abc", Fixed = "abc  ", Nick = "abc" },
        new() { Due = Utc(12), Closed = Local(12), Moved = Local(12), Handle = "x", Name = "abc  ", Fixed = "abc" },
    ];

    public static void Run()
    {
        var setup = new Setup(model => model.HasPostgresExtension("citext"));
        foreach (var server in Server.Postgres)
        {
            void Ask(string cell, Expression<Func<Task, bool>> condition, string? session = null) => Conditions.Ask<Task>(server, cell, (_, task) =>
            {
                task.Property(x => x.Due).HasColumnType("timestamp with time zone");
                task.Property(x => x.Closed).HasColumnType("timestamp without time zone");
                task.Property(x => x.Moved).HasColumnType("timestamp without time zone");
                task.Property(x => x.Handle).HasColumnType("citext");
                task.Property(x => x.Fixed).HasColumnType("character(5)");
            }, condition, Rows, setup, session: session);

            const string newYork = "SET TIME ZONE 'America/New_York'";
            Ask("timestamptz > timestamp, a session in UTC", x => x.Due > x.Closed, "SET TIME ZONE 'UTC'");
            Ask("timestamptz > timestamp, a session in New York", x => x.Due > x.Closed, newYork);
            Ask("(timestamp ?? timestamptz) == timestamptz, New York", x => (x.Moved ?? x.Due) == x.Due, newYork);
            Ask("citext == text", x => x.Handle == x.Name);
            Ask("(text ?? citext) == text", x => (x.Nick ?? x.Handle) == x.Name);
            Ask("character(5) == text", x => x.Fixed == x.Name);
        }

        // A filter of SQL Server compares no two columns: SK2015 in a consumer's build, and the factory here.
        Expression<Func<Task, bool>> late = x => x.Due > x.Closed;
        Conditions.Ask<Task>(Server.MsSql, "datetimeoffset or datetime2, two columns", (_, _) => { }, late, Rows);
    }
}
