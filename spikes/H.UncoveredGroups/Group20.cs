using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace SchemaKit.Spikes.H;

/// <summary>A method or a ?? inside an exclusion constraint or a row guard.</summary>
internal static class Group20
{
    private sealed class Seat : IRow
    {
        public int Id { get; set; }
        public string? Nick { get; set; }
        public string Code { get; set; } = "";
        public NpgsqlRange<int> Period { get; set; } = new(1, 5);
    }

    private static Seat[] Rows() => [new() { Code = "ab" }, new() { Nick = "xb", Code = "ac" }, new() { Nick = "xc", Code = "ab" }, new() { Nick = "b", Code = "ab" }];

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            Conditions.Ask<Seat>(server, "the first cell, (Nick ?? Code).Substring(1) == b", (_, _) => { }, x => (x.Nick ?? x.Code).Substring(1) == "b", Rows);
            Conditions.Ask<Seat>(server, "(Nick ?? Code).ToUpper().Trim() + Code != …", (_, _) => { }, x => (x.Nick ?? x.Code).ToUpper().Trim() + x.Code != "ABab", Rows);

            using var db = new Database(server);
            var setup = new Setup(model => model.Entity<Seat>(seat =>
            {
                seat.Property(x => x.Id).ValueGeneratedNever();
                seat.DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => (x.Nick ?? x.Code).ToLower().Trim()).Overlaps(x => x.Period), where: x => x.Code.Length > 1, name: "ex_probe")]);
            }));
            using var context = db.Context(setup);
            context.Apply(null);
            string Add(Seat seat)
            {
                using var writer = db.Context(setup);
                writer.Add(seat);
                try
                {
                    writer.SaveChanges();
                    return "taken";
                }
                catch (DbUpdateException refused)
                {
                    return "refused, " + ((Npgsql.PostgresException)refused.InnerException!).SqlState;
                }
            }

            Say.Cell(server, "Equal((Nick ?? Code).ToLower().Trim()), where Code.Length > 1",
                $"'ab' {Add(new() { Id = 1, Code = "ab" })}; Nick ' AB' {Add(new() { Id = 2, Nick = " AB", Code = "zz" })} (equal to C#); Nick 'cd' {Add(new() { Id = 3, Nick = "cd", Code = "ab" })} (another); Code 'z' beside Nick 'ab' {Add(new() { Id = 4, Nick = "ab", Code = "z" })} (outside the condition). {db.Column("SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ex_probe'").Single()}");
        }
    }
}
