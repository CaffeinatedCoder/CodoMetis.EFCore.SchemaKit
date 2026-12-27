using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>ToLower and ToUpper over a letter outside ASCII, by the database's locale (#722).</summary>
internal static class Group07
{
    private sealed class Clinic : IRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    private static Clinic[] Rows() => [new() { Name = "ÄRZTE" }, new() { Name = "ärzte" }, new() { Name = "x" }];

    public static void Run()
    {
        // SQL Server takes nothing computed in a filter: SK2014 in a consumer's build, and the factory here.
        Expression<Func<Clinic, bool>> lowered = x => x.Name.ToLower() == "ärzte";
        Conditions.Ask<Clinic>(Server.MsSql, "ToLower() == ärzte", (_, _) => { }, lowered, Rows);

        foreach (var server in Server.Postgres)
        {
            (string Name, string Options)[] locales =
            [
                ("the server's default", ""),
                ("LOCALE 'C'", "TEMPLATE template0 ENCODING 'UTF8' LOCALE 'C'"),
                ("ICU, und", "TEMPLATE template0 ENCODING 'UTF8' LOCALE_PROVIDER icu ICU_LOCALE 'und'"),
                .. server == Server.Pg18 ? [("builtin, C.UTF-8", "TEMPLATE template0 ENCODING 'UTF8' LOCALE_PROVIDER builtin BUILTIN_LOCALE 'C.UTF-8' LOCALE 'C'")] : Array.Empty<(string, string)>(),
            ];
            foreach (var (name, options) in locales)
            {
                Conditions.Ask<Clinic>(server, $"ToLower() == ärzte, {name}", (_, _) => { }, x => x.Name.ToLower() == "ärzte", Rows, database: options);
                Conditions.Ask<Clinic>(server, $"ToUpper() == ÄRZTE, {name}", (_, _) => { }, x => x.Name.ToUpper() == "ÄRZTE", Rows, database: options, slots: [Slot.Guard]);

                // The unique index a consumer writes for "no two of one name, whatever its case".
                using var db = new Database(server, options);
                var setup = new Setup(model => model.Entity<Clinic>(c =>
                {
                    c.Property(x => x.Id).ValueGeneratedNever();
                    c.DeclarePostgres(pg => [pg.Unique(x => x.Name.ToLower(), name: "ux_probe")]);
                }));
                using var context = db.Context(setup);
                context.Apply(null);
                context.AddRange(new Clinic { Id = 1, Name = "ÄRZTE" }, new Clinic { Id = 2, Name = "ärzte" });
                try
                {
                    context.SaveChanges();
                    Say.Cell(server, $"Unique(ToLower()), {name}", "ÄRZTE and ärzte are both TAKEN");
                    Queries.Equals<Clinic, string>(server, $"Unique(ToLower()), {name}", db, setup, x => x.Name.ToLower());
                }
                catch (DbUpdateException refused)
                {
                    Say.Cell(server, $"Unique(ToLower()), {name}", "the second is refused, " + ((Npgsql.PostgresException)refused.InnerException!).SqlState);
                }
            }
        }
    }
}
