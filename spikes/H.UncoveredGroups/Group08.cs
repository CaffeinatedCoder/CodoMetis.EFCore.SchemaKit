using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace SchemaKit.Spikes.H;

/// <summary>The types a plugin maps: NodaTime's (#712 for the ones finer than a microsecond).</summary>
internal static class Group08
{
    private sealed class Lease : IRow
    {
        public int Id { get; set; }
        public Period Term { get; set; } = Period.Zero;
        public Instant At { get; set; }
        public LocalTime Opens { get; set; }
        public LocalDate Day { get; set; }
        public Duration Took { get; set; }
        public OffsetDateTime Signed { get; set; }
    }

    private static readonly Instant At = Instant.FromUtc(2026, 1, 2, 3, 4, 5).PlusNanoseconds(123456778);
    private static readonly LocalTime Opens = new LocalTime(3, 4, 5).PlusNanoseconds(123456778);
    private static readonly OffsetDateTime Signed = new(new LocalDateTime(2026, 1, 2, 3, 0), Offset.Zero);

    private static Lease[] Rows() =>
    [
        new() { Term = Period.FromDays(1), At = At, Opens = Opens, Day = new(2026, 1, 2), Took = Duration.FromHours(1), Signed = Signed },
        new() { Term = Period.FromHours(24), At = Instant.FromUtc(2026, 1, 2, 3, 4, 5), Opens = new(3, 4, 5), Day = new(2026, 1, 3), Took = Duration.FromHours(-26), Signed = Signed },
        new() { Term = Period.FromMonths(1), At = Instant.FromUtc(2026, 1, 2, 3, 4, 5).PlusNanoseconds(123457000), Opens = new LocalTime(3, 4, 5).PlusNanoseconds(123457000), Day = new(2025, 1, 2), Took = Duration.FromNanoseconds(-123456000), Signed = new(new(2027, 1, 2, 3, 0), Offset.Zero) },
        new() { Term = Period.FromDays(30), Day = LocalDate.MaxIsoValue, Took = Duration.FromDays(-1) },
    ];

    public static void Run()
    {
        var noda = new Setup(_ => { }) { Npgsql = o => o.UseNodaTime() };
        foreach (var server in Server.Postgres)
        {
            void Ask(string cell, Expression<Func<Lease, bool>> condition) => Conditions.Ask<Lease>(server, cell, (_, _) => { }, condition, Rows, noda);

            Ask("the first cell, Period == one day", x => x.Term == Period.FromDays(1));
            Ask("Period == one month", x => x.Term == Period.FromMonths(1));
            Ask("Instant with nanoseconds", x => x.At == At);
            Ask("LocalTime with nanoseconds", x => x.Opens == Opens);
            Ask("LocalDate > a day", x => x.Day > new LocalDate(2026, 1, 2));
            Ask("Duration == minus 26 hours", x => x.Took == Duration.FromHours(-26));
            Ask("Duration with nanoseconds", x => x.Took == Duration.FromNanoseconds(-123456789));
            Ask("Duration < zero", x => x.Took < Duration.Zero);
        }
    }
}
