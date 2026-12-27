using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace SchemaKit.Spikes.H;

/// <summary>PostgreSQL does not check a row one of whose elements is null.</summary>
internal static class Group02
{
    private sealed class Booking : IRow
    {
        public int Id { get; set; }
        public int? RoomId { get; set; }
        public NpgsqlRange<DateOnly> Period { get; set; }
    }

    private static Booking At(int id, int? room) => new() { Id = id, RoomId = room, Period = new(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 10)) };

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            Two(server, "Equal(RoomId), two rows of room 7", 7, pg => pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.Period), name: "ex_probe"));
            Two(server, "Equal(RoomId), two rows without a room", null, pg => pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.Period), name: "ex_probe"));
            // What a consumer can write for "no room is a room".
            Two(server, "Equal(RoomId ?? 0), two rows without a room", null, pg => pg.Exclusion(pg.Equal(x => x.RoomId ?? 0).Overlaps(x => x.Period), name: "ex_probe"));
            // The unique index beside it, which has a word for it.
            Two(server, "Unique(RoomId), two rows without a room", null, pg => pg.Unique(x => x.RoomId, name: "ux_probe"));
            Two(server, "Unique(RoomId, nullsDistinct: false), two rows without a room", null, pg => pg.Unique(x => x.RoomId, nullsDistinct: false, name: "ux_probe"));
        }
    }

    private static void Two(Server server, string cell, int? room, Func<PgSchema<Booking>, IPgDeclaration<Booking>> declare)
    {
        using var db = new Database(server);
        var setup = new Setup(model => model.Entity<Booking>(b =>
        {
            b.Property(x => x.Id).ValueGeneratedNever();
            b.DeclarePostgres(pg => [declare(pg)]);
        }));
        try
        {
            string statement;
            using (var context = db.Context(setup))
            {
                statement = context.Commands(null).Select(c => c.CommandText).Single(sql => sql.Contains("x_probe"));
                context.Apply(null);
            }

            string answer;
            try
            {
                using var context = db.Context(setup);
                context.AddRange(At(1, room), At(2, room));
                context.SaveChanges();
                answer = "both rows are TAKEN";
            }
            catch (DbUpdateException refused)
            {
                answer = "the second row is refused, " + ((Npgsql.PostgresException)refused.InnerException!).SqlState;
            }

            Say.Cell(server, cell, $"{answer}. {statement.Trim()}");
        }
        catch (Exception thrown)
        {
            Say.Cell(server, cell, Say.Of(thrown));
        }
    }
}
