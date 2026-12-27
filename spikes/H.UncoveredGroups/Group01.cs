using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>MapEnum creates the type with its labels in alphabetical order, and PostgreSQL orders by the labels (#720).</summary>
internal static class Group01
{
    private enum Priority
    {
        Low,
        Medium,
        High,
    }

    private sealed class Ticket : IRow
    {
        public int Id { get; set; }
        public Priority Priority { get; set; }
        public Priority? Wanted { get; set; }
    }

    private static Ticket[] Rows() =>
    [
        new() { Priority = Priority.Low, Wanted = Priority.Low },
        new() { Priority = Priority.Medium, Wanted = Priority.Medium },
        new() { Priority = Priority.High, Wanted = Priority.High },
        new() { Priority = Priority.Low },
    ];

    public static void Run()
    {
        var mapped = new Setup(_ => { }) { Npgsql = o => o.MapEnum<Priority>("priority") };
        foreach (var server in Server.Postgres)
        {
            void Ask(string cell, System.Linq.Expressions.Expression<Func<Ticket, bool>> condition, Setup? options = null)
                => Conditions.Ask<Ticket>(server, cell, (_, _) => { }, condition, Rows, options ?? mapped);

            // The first cell, and the other operators.
            Ask("x.Priority > Low", x => x.Priority > Priority.Low);
            Ask("x.Priority >= Medium", x => x.Priority >= Priority.Medium);
            Ask("x.Priority < High", x => x.Priority < Priority.High);
            Ask("x.Wanted > Low", x => x.Wanted > Priority.Low);
            // Two properties of the type.
            Ask("x.Priority >= x.Wanted", x => x.Priority >= x.Wanted);
            // Equality does not ask for an order.
            Ask("x.Priority == High", x => x.Priority == Priority.High);
            // The way round it that HasPostgresEnum gives: the labels in the order of the class.
            Ask("labels in the enum's order, x.Priority > Low", x => x.Priority > Priority.Low,
                mapped with { Build = model => model.HasPostgresEnum("priority", ["low", "medium", "high"]) });

            using var db = new Database(server);
            using var context = db.Context(mapped with { Build = model => model.Entity<Ticket>().DeclarePostgres(pg => [pg.BTree(x => x.Id)]) });
            context.Apply(null);
            Say.Cell(server, "labels", string.Join(", ", db.Column("SELECT enumlabel FROM pg_enum ORDER BY enumsortorder")));
        }
    }
}
