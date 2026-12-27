using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>Provider options that change EF Core's query and not the declaration: does the index still serve it.</summary>
internal static class Group21
{
    private sealed class Member : IRow
    {
        public int Id { get; set; }
        public string? Nick { get; set; }
        public string? City { get; set; }
        public string Pad { get; set; } = "";
    }

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            Setup Indexed(Action<Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder>? options, Func<PgSchema<Member>, IPgDeclaration<Member>> declare)
                => new(model => model.Entity<Member>().DeclarePostgres(pg => [declare(pg)])) { Npgsql = options };

            void Ask(string cell, Setup setup, Func<IQueryable<Member>, IQueryable<Member>> query)
            {
                using var db = new Database(server);
                using var context = db.Context(setup);
                context.Apply(null);
                var sql = query(context.Set<Member>()).ToQueryString().Split("\n\n")[^1];
                using var connection = db.Open();
                Database.Run(connection, "INSERT INTO \"Member\" (\"Nick\", \"City\", \"Pad\") SELECT CASE WHEN i % 10 = 0 THEN NULL ELSE i::text END, CASE WHEN i % 7 = 0 THEN NULL ELSE i::text END, '' FROM generate_series(1, 2000) i; ANALYZE \"Member\"; SET enable_seqscan = off; SET enable_sort = off");
                var plan = string.Join(" / ", Database.Column(connection, "EXPLAIN (COSTS OFF) " + sql).Select(line => line.Trim()));
                Say.Cell(server, cell, $"{(plan.Contains("ix_probe") && !plan.Contains("Sort") ? "the index serves it" : "THE INDEX SERVES IT NOT")}. {sql.ReplaceLineEndings(" ")} Plan: {plan}");
            }

            Ask("the control, OrderBy(Nick)", Indexed(null, pg => pg.BTree(x => x.Nick, name: "ix_probe")), q => q.OrderBy(x => x.Nick));
            // The first cell cannot be written: NpgsqlDbContextOptionsBuilder.ReverseNullOrdering is internal in 11.0.0.
            Ask("UseRelationalNulls(), where Nick != 5", Indexed(o => o.UseRelationalNulls(), pg => pg.BTree(x => x.Id, where: x => x.Nick != "5", name: "ix_probe")), q => q.Where(x => x.Nick != "5").OrderBy(x => x.Id));
            Ask("UseRelationalNulls(), where Nick != City", Indexed(o => o.UseRelationalNulls(), pg => pg.BTree(x => x.Id, where: x => x.Nick != x.City, name: "ix_probe")), q => q.Where(x => x.Nick != x.City).OrderBy(x => x.Id));
            Ask("SetPostgresVersion(12, 0), a key that is (Nick ?? City).ToLower()", Indexed(o => o.SetPostgresVersion(12, 0), pg => pg.BTree(x => (x.Nick ?? x.City)!.ToLower(), name: "ix_probe")), q => q.Where(x => (x.Nick ?? x.City)!.ToLower() == "5"));
        }

        foreach (var level in new[] { 100, 160 })
        {
            using var db = new Database(Server.MsSql);
            using var context = db.Context(new Setup(model => model.Entity<Member>(member =>
            {
                member.Property(x => x.Nick).HasMaxLength(50);
                member.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Nick, where: x => x.Nick != null && x.Nick != "5", name: "ix_probe")]);
            })) { SqlServer = o => o.UseCompatibilityLevel(level).UseRelationalNulls() });
            context.Apply(null);
            var sql = context.Set<Member>().Where(x => x.Nick != null && x.Nick != "5").Select(x => x.Nick).ToQueryString();
            using var connection = (SqlConnection)db.Open();
            Database.Run(connection, "SET SHOWPLAN_ALL ON");
            var plan = string.Join(" / ", Database.Column(connection, sql));
            Say.Cell(Server.MsSql, $"UseCompatibilityLevel({level}) and UseRelationalNulls()", $"{(plan.Contains("ix_probe") ? "the index serves it" : "THE INDEX SERVES IT NOT")}. {sql.ReplaceLineEndings(" ")}");
        }
    }
}
