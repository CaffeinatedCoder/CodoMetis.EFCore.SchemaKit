using System.Diagnostics;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>The switch many projects from Npgsql 5 still set, on a machine in Berlin.</summary>
internal static class Group15
{
    public const string Variable = "SPIKE_H_LEGACY_TIMESTAMPS";

    private sealed class Visit : IRow
    {
        public int Id { get; set; }
        public DateTime At { get; set; }
    }

    private static Visit[] Rows() =>
    [
        new() { At = new DateTime(2026, 1, 1, 23, 30, 0, DateTimeKind.Utc) },
        new() { At = new DateTime(2026, 1, 2, 0, 30, 0, DateTimeKind.Utc) },
        new() { At = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc) },
    ];

    public static void Run()
    {
        if (Environment.GetEnvironmentVariable(Variable) is null)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath!) == "dotnet") start.ArgumentList.Add(typeof(Group15).Assembly.Location);
            start.ArgumentList.Add("15");
            start.Environment[Variable] = "1";
            start.Environment["TZ"] = "Europe/Berlin";
            using var child = Process.Start(start)!;
            Console.Write(child.StandardOutput.ReadToEnd());
            child.WaitForExit();
            // And without the switch, as the control.
            foreach (var server in Server.Postgres) Ask(server, "without the switch, > an unspecified moment", x => x.At > new DateTime(2026, 1, 2));
            return;
        }

        Say.Line($"the machine is in {TimeZoneInfo.Local.Id}");
        foreach (var server in Server.Postgres)
        {
            Ask(server, "the first cell, > an unspecified moment", x => x.At > new DateTime(2026, 1, 2));
            Ask(server, "> a local moment", x => x.At > new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Local));
            Ask(server, "> a UTC moment", x => x.At > new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        }
    }

    private static void Ask(Server server, string cell, Expression<Func<Visit, bool>> condition)
        => Conditions.Ask<Visit>(server, cell, (_, visit) => visit.Property(x => x.At).HasColumnType("timestamp with time zone"), condition, Rows);
}
