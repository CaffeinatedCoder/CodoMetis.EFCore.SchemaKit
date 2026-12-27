using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>The settings of the session a migration is applied in: the database's own here, as ALTER DATABASE … SET or a role gives them.</summary>
internal static class Group17
{
    private sealed class Entry : IRow
    {
        public int Id { get; set; }
        public string Path { get; set; } = "";
        public TimeSpan Took { get; set; }
        public DateTime At { get; set; }
        public DateTime Old { get; set; }
        public DateOnly Day { get; set; }
    }

    private static readonly TimeSpan Back = -new TimeSpan(1, 2, 3, 4);

    private static DateTime Moment(int month, int day) => new(2026, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static Entry[] Rows() =>
    [
        new() { Path = @"c:\temp", Took = Back, At = Moment(2, 1), Old = Moment(2, 1), Day = new(2026, 2, 1) },
        new() { Path = "c:\temp", Took = new(1, 2, 3, 4), At = Moment(1, 2), Old = Moment(1, 2), Day = new(2026, 1, 2) },
        new() { Path = "x", Took = TimeSpan.Zero, At = Moment(3, 1), Old = Moment(3, 1), Day = new(2026, 3, 1) },
    ];

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            void Ask(string cell, string setting, Expression<Func<Entry, bool>> condition)
                => Conditions.Ask<Entry>(server, $"{setting}, {cell}", (_, _) => { }, condition, Rows, before: db =>
                {
                    db.Execute($"ALTER DATABASE {db.Name} SET {setting}");
                }, session: "SET standard_conforming_strings = on; SET IntervalStyle = postgres; SET DateStyle = 'ISO, MDY'",
                    // The database's setting reaches the application too; a role's that migrates does not.
                    querySessions: [("in a session with the database's setting", null), ("in a session with PostgreSQL's defaults", "SET standard_conforming_strings = on; SET IntervalStyle = postgres; SET DateStyle = 'ISO, MDY'")]);

            Ask("the first cell, x.Path != c:\\temp", "standard_conforming_strings = off", x => x.Path != @"c:\temp");
            Ask("x.Path == c:\\temp", "standard_conforming_strings = off", x => x.Path == @"c:\temp");
            Ask("the control", "standard_conforming_strings = on", x => x.Path == @"c:\temp");
            Ask("a negative interval", "IntervalStyle = sql_standard", x => x.Took == Back);
            Ask("a day", "DateStyle = 'SQL, DMY'", x => x.Day == new DateOnly(2026, 2, 1));
        }

        Expression<Func<Entry, bool>>[] days = [x => x.At == Moment(2, 1), x => x.Old == Moment(2, 1), x => x.Day == new DateOnly(2026, 2, 1)];
        foreach (var condition in days)
            Conditions.Ask<Entry>(Server.MsSql, $"DATEFORMAT dmy by the language, {condition.Body}", (_, entry) =>
            {
                entry.Property(x => x.Old).HasColumnType("datetime");
                entry.Ignore(x => x.Took);
            }, condition, Rows, before: db => db.ConnectionString += ";Current Language=French");
    }
}
