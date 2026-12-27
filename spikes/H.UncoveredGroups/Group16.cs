using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>A table excluded from migrations whose columns are not what the model says.</summary>
internal static class Group16
{
    private sealed class Order : IRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public int Rank { get; set; }
    }

    public static void Run()
    {
        foreach (var server in Server.All)
        {
            Ask(server, "the first cell, x.Code != a over a column that takes NULL", x => x.Code != "a");
            Ask(server, "x.Rank != 5 over a column that takes NULL", x => x.Rank != 5);
            Ask(server, "x.Code == a, the control", x => x.Code == "a");
            // Another type than the model's text, whose rows EF Core reads.
            if (!server.IsPostgres) continue;
            Ask(server, "x.Code == a over a citext column", x => x.Code == "a", "citext", "(1, 'a', 5), (2, 'A', 6)");
            Ask(server, "x.Code == a over a character(5) column", x => x.Code == "a", "character(5)", "(1, 'a', 5), (2, 'b', 6)");
        }
    }

    private static void Ask(Server server, string cell, System.Linq.Expressions.Expression<Func<Order, bool>> condition, string type = "text", string rows = "(1, 'a', 5), (2, 'b', 6), (3, NULL, NULL)")
    {
        using var db = new Database(server);
        db.Execute(server.IsPostgres
            ? $"CREATE EXTENSION citext; CREATE TABLE orders (\"Id\" integer PRIMARY KEY, \"Code\" {type} NULL, \"Rank\" integer NULL); INSERT INTO orders VALUES {rows}"
            : "CREATE TABLE orders (Id int PRIMARY KEY, Code nvarchar(50) NULL, Rank int NULL); INSERT INTO orders VALUES (1, 'a', 5), (2, 'b', 6), (3, NULL, NULL)");
        var setup = new Setup(model => model.Entity<Order>(order =>
        {
            order.ToTable("orders", t => t.ExcludeFromMigrations());
            order.Property(x => x.Code).HasMaxLength(50);
            if (server.IsPostgres) order.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: "ix_probe")]);
            else order.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: condition, name: "ix_probe")]);
        }));
        try
        {
            using var context = db.Context(setup);
            var statement = context.Commands(null).Select(c => c.CommandText).Single(sql => sql.Contains("ix_probe"));
            context.Apply(null);
            string read;
            try
            {
                read = string.Join(",", context.Set<Order>().AsNoTracking().AsEnumerable().Where(condition.Compile()).Select(x => x.Id));
            }
            catch (Exception thrown)
            {
                read = $"EF Core cannot read the row with NULL, {thrown.GetType().Name}";
            }

            // C# over a row whose code is null and whose rank is nothing: a null is not "a".
            using var connection = db.Open();
            var covered = Conditions.Covered(server, connection, "orders");
            Say.Cell(server, cell, $"rows {rows}. The index covers {{{Conditions.Covered(server, connection, "orders")}}}; C# over what EF Core reads: {{{read}}}. {statement.Trim()}");
            Queries.Ask(server, cell, db, setup, condition, covered, read, [("", null)]);
        }
        catch (Exception thrown)
        {
            Say.Cell(server, cell, Say.Of(thrown));
        }
    }
}
