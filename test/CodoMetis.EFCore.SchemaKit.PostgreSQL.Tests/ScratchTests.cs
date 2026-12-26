using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public sealed class Papers
{
    public int Id { get; set; }
    public int Total { get; set; }
    public string Doc { get; set; } = "";
    public string Doc2 { get; set; } = "";
    public string? Maybe { get; set; }
    public string Code { get; set; } = "";
}

internal sealed class PapersContext(string type, Expression<Func<Papers, string>> key) : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder o) => o.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
        .UseNpgsql("Host=localhost", x => x.UseSchemaKit()).ReplaceService<IModelCacheKeyFactory, Each>();

    protected override void OnModelCreating(ModelBuilder m) => m.Entity<Papers>(b =>
    {
        b.ToTable("papers");
        b.Property(x => x.Doc).HasColumnType(type);
        b.Property(x => x.Doc2).HasColumnType(type);
        b.Property(x => x.Maybe).HasColumnType(type);
        b.DeclarePostgres(pg => [pg.BTree(key, name: "ix_probe")]);
    });

    public string Statement() => this.GetService<IMigrationsModelDiffer>().GetDifferences(null, this.Relational()).Sql().Single(sql => sql.Contains("ix_probe", StringComparison.Ordinal));

    private sealed class Each : IModelCacheKeyFactory { public object Create(DbContext c, bool d) => (c.ContextId.InstanceId, d); }
}

/// <summary>Issue 673, measured before anything is changed. It fails with the table on purpose.</summary>
[TestClass]
[TestCategory("Integration")]
public sealed class ScratchTests
{
    [TestMethod]
    public void Measured()
    {
        var seven = 7;
        Expression<Func<Papers, string>>[] keys =
        [
            x => x.Total + (x.Doc + x.Code), x => x.Doc + (x.Total + x.Code), x => x.Doc + (x.Doc2 + x.Code), x => x.Doc + x.Doc2,
            x => x.Doc + x.Code, x => x.Code + x.Doc, x => x.Code + x.Total + x.Doc, x => seven + (x.Doc + x.Code), x => (object)x.Doc + (x.Total + x.Code),
            x => x.Doc + "a" + x.Code, x => "a" + x.Doc, x => x.Doc + "1", x => x.Code + x.Maybe, x => x.Maybe + x.Code, x => x.Total + (x.Maybe + x.Code), x => x.Maybe + (x.Total + x.Code),
            x => (x.Maybe ?? x.Doc) + (x.Total + x.Code), x => (x.Maybe ?? x.Doc) + x.Code, x => (x.Maybe ?? "1") + (x.Total + x.Code), x => x.Total + (x.Total + (x.Doc + x.Code)),
        ];
        string[] byHand =
        [
            "\"Total\"::text || \"Doc\"", "\"Total\" || \"Doc\"::text", "\"Doc\"::text || \"Total\"", "\"Doc\"::text || \"Doc2\"", "\"Doc\"::text || \"Doc2\"::text",
            "\"Doc\"::text || 'a'", "'a' || \"Doc\"::text", "\"Code\" || coalesce(\"Maybe\"::text, '')", "coalesce(\"Maybe\"::text, '') || \"Total\"", "\"Total\" || coalesce(\"Maybe\"::text, '')",
            "coalesce(\"Maybe\", \"Doc\")::text || \"Total\"",
        ];
        (string Type, string One, string Two)[] types =
        [
            ("jsonb", "{\"a\": 1}", "{\"b\": 2}"), ("json", "{\"a\": 1}", "{\"b\": 2}"), ("xml", "<a/>", "<b/>"), ("ltree", "a.b", "c"), ("lquery", "a.b", "c"), ("ltxtquery", "a", "c"), ("jsonpath", "$.\"a\"", "$.\"b\""),
            ("int4multirange", "{[1,2)}", "{[5,6)}"), ("seg", "1", "2"), ("citext", "A", "b"), ("text", "A", "b"), ("varchar(10)", "A", "b"), ("character(3)", "abc", "def"), ("name", "A", "b"), ("\"char\"", "A", "b"),
            ("refcursor", "A", "b"), ("regclass", "pg_class", "pg_type"), ("mood", "sad", "ok"), ("email", "A", "b"),
        ];

        using var database = new LiveDatabase();
        using var connection = database.Open();
        connection.Execute("CREATE EXTENSION citext; CREATE EXTENSION ltree; CREATE EXTENSION seg; CREATE TYPE mood AS ENUM ('sad', 'ok'); CREATE DOMAIN email AS text");
        var table = new System.Text.StringBuilder().AppendLine(connection.Column("SHOW server_version").Single());

        string Try(Func<string> ask)
        {
            try { return ask(); }
            catch (PostgresException e) { return $"{e.SqlState} {e.MessageText}"; }
            catch (Exception e) when (e is not AssertFailedException) { return $"{e.GetType().Name} {e.Message.Split('\n')[0]}"; }
        }

        foreach (var (type, one, two) in types)
        {
            connection.Execute($"DROP TABLE IF EXISTS papers; CREATE TABLE papers (\"Id\" int, \"Total\" int, \"Doc\" {type}, \"Doc2\" {type}, \"Maybe\" {type}, \"Code\" text)");
            connection.Execute($"INSERT INTO papers VALUES (1, 5, '{one}', '{two}', NULL, 'z')");
            var row = new Papers { Id = 1, Total = 5, Doc = one, Doc2 = two, Code = "z" };

            void Ask(string lambda, string expression, string inCSharp)
            {
                var value = Try(() => connection.Column($"SELECT pg_typeof({expression})::text || ' ' || ({expression})::text FROM papers").Single());
                var index = Try(() => { connection.Execute($"CREATE INDEX ix_probe ON papers (({expression}))"); connection.Execute("DROP INDEX ix_probe"); return "taken"; });
                table.AppendLine($"M673|{type}|{lambda}|{expression}|{inCSharp}|{value}|{index}");
            }

            foreach (var key in keys)
            {
                string expression;
                try
                {
                    using var context = new PapersContext(type, key);
                    var statement = context.Statement();
                    var from = statement.IndexOf("((", StringComparison.Ordinal);
                    expression = statement[(from + 1)..statement.LastIndexOf(')')];
                }
                catch (Exception e) { table.AppendLine($"M673|{type}|{key.Body}|refused: {e.Message.Split('\n')[0]}"); continue; }
                Ask(key.Body.ToString(), expression, key.Compile()(row));
            }

            foreach (var expression in byHand) Ask("by hand", expression, "");
        }

        Assert.Fail(table.ToString());
    }
}
