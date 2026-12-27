using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SchemaKit.Spikes.H;

/// <summary>A member of a JSON document beside a value, over a row (#726 for the types that cut).</summary>
internal static class Group05
{
    private sealed class Doc
    {
        public TimeOnly At { get; set; }
        public DateTime On { get; set; }
        public DateTime Day { get; set; }
        public decimal Cash { get; set; }
        public TimeSpan Took { get; set; }
        public double Ratio { get; set; }
        public float Small { get; set; }
        public string? Nick { get; set; }
        public Guid Key { get; set; }
        public char Grade { get; set; } = 'a';
        public byte[] Data { get; set; } = [];
        public DateTimeOffset Zoned { get; set; }
    }

    private sealed class Paper : IRow
    {
        public int Id { get; set; }
        public Doc Doc { get; set; } = new();
    }

    private static readonly TimeOnly At = new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234567));
    private static readonly DateTime On = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567);
    private static readonly DateTime Noon = new(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Took = new TimeSpan(1, 2, 3).Add(TimeSpan.FromTicks(1234567));
    private static readonly Guid Key = Guid.Parse("a0eebc99-9c0b-4ef8-bb6d-6bb9bd380a11");
    private static readonly DateTimeOffset Zoned = new(2026, 1, 2, 12, 0, 0, TimeSpan.FromHours(2));

    // The value itself, a value beside it and one far from it.
    private static Paper[] Rows() =>
    [
        new() { Doc = new() { At = At, On = On, Day = Noon, Cash = 1.234m, Took = Took, Ratio = 0.1, Small = 0.1f, Nick = "a", Key = Key, Grade = 'b', Data = [1, 2], Zoned = Zoned } },
        new() { Doc = new() { At = new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234560)), On = On.AddTicks(-7), Day = Noon.Date, Cash = 1.23m, Took = new TimeSpan(1, 2, 3).Add(TimeSpan.FromTicks(1234560)), Ratio = 0.2, Small = 0.2f, Nick = null, Zoned = Zoned.ToUniversalTime() } },
        new() { Doc = new() { At = new(9, 0, 0), On = On.AddDays(1), Day = Noon.AddDays(1), Cash = 5m, Took = new(9, 0, 0), Ratio = 5, Small = 5f, Nick = "b", Zoned = Zoned.AddDays(1) } },
    ];

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            void Ask(string cell, Expression<Func<Paper, bool>> condition, Action<ComplexPropertyBuilder<Doc>>? doc = null, Slot[]? slots = null)
                => Conditions.Ask<Paper>(server, cell, (_, paper) => paper.ComplexProperty(x => x.Doc, d =>
                {
                    d.ToJson();
                    doc?.Invoke(d);
                }), condition, Rows, slots: slots);

            Ask("the first cell, a TimeOnly finer than a microsecond", x => x.Doc.At == At);
            Ask("the same, <=", x => x.Doc.At <= At);
            Ask("a DateTime finer than a microsecond", x => x.Doc.On == On);
            Ask("a TimeSpan finer than a microsecond", x => x.Doc.Took == Took);
            Ask("a DateTime stated date, beside noon", x => x.Doc.Day == Noon, d => d.Property(x => x.Day).HasColumnType("date"));
            Ask("a DateTime stated date, beside midnight", x => x.Doc.Day == Noon.Date, d => d.Property(x => x.Day).HasColumnType("date"));
            Ask("a decimal stated numeric(10,2), beside 1.234", x => x.Doc.Cash == 1.234m, d => d.Property(x => x.Cash).HasPrecision(10, 2));
            // The document keeps what the type would cut, so a value that is whole beside it is not enough.
            Ask("a decimal stated numeric(10,2), beside 1.23", x => x.Doc.Cash == 1.23m, d => d.Property(x => x.Cash).HasPrecision(10, 2));
            Ask("a decimal of no stated precision, beside 1.23", x => x.Doc.Cash == 1.23m);
            Ask("a TimeOnly beside a whole microsecond", x => x.Doc.At == new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234570)));
            Ask("a decimal stated money, beside 1.234", x => x.Doc.Cash == 1.234m, d => d.Property(x => x.Cash).HasColumnType("money"));
            Ask("a double == 0.1", x => x.Doc.Ratio == 0.1);
            Ask("a float == 0.1f", x => x.Doc.Small == 0.1f);
            Ask("a nullable text != a", x => x.Doc.Nick != "a");
            Ask("a Guid", x => x.Doc.Key == Key);
            Ask("a char", x => x.Doc.Grade == 'b');
            Ask("a DateTimeOffset of another offset", x => x.Doc.Zoned == Zoned);

            foreach (var stated in new[] { true, false })
            {
                using var keyed = new Database(server);
                Setup Keyed(bool declared) => new(model => model.Entity<Paper>(paper =>
                {
                    paper.Property(x => x.Id).ValueGeneratedNever();
                    paper.ComplexProperty(x => x.Doc, d =>
                    {
                        d.ToJson();
                        if (stated) d.Property(x => x.Cash).HasPrecision(10, 2);
                    });
                    if (declared) paper.DeclarePostgres(pg => [pg.Unique(x => x.Doc.Cash, name: "ux_cash")]);
                }));
                using var writer = keyed.Context(Keyed(declared: true));
                writer.Apply(null);
                writer.AddRange(new Paper { Id = 1, Doc = new() { Cash = 1.231m, On = On, Day = Noon } }, new Paper { Id = 2, Doc = new() { Cash = 1.234m, On = On, Day = Noon } });
                string answer;
                try
                {
                    writer.SaveChanges();
                    answer = "both taken";
                }
                catch (DbUpdateException refused)
                {
                    answer = "the second is REFUSED, " + ((Npgsql.PostgresException)refused.InnerException!).SqlState;
                }

                Say.Cell(server, $"Unique(x.Doc.Cash){(stated ? " stated numeric(10,2)" : "")}, 1.231 and 1.234", answer);

                // The two rows in a table without the index, and EF Core's query over them.
                using var bare = new Database(server);
                using (var context2 = bare.Context(Keyed(declared: false)))
                {
                    context2.Apply(null);
                    context2.AddRange(new Paper { Id = 1, Doc = new() { Cash = 1.231m, On = On, Day = Noon } }, new Paper { Id = 2, Doc = new() { Cash = 1.234m, On = On, Day = Noon } });
                    context2.SaveChanges();
                }

                Queries.Equals<Paper, decimal>(server, $"Unique(x.Doc.Cash){(stated ? " stated numeric(10,2)" : "")}, 1.231 and 1.234", bare, Keyed(declared: false), x => x.Doc.Cash);
            }

            using var db = new Database(server);
            var setup = new Setup(model => model.Entity<Paper>(paper =>
            {
                paper.Property(x => x.Id).ValueGeneratedNever();
                paper.ComplexProperty(x => x.Doc, d =>
                {
                    d.ToJson();
                    d.Property(x => x.Day).HasColumnType("date");
                    d.Property(x => x.Cash).HasColumnType("money");
                });
            }));
            using var context = db.Context(setup);
            context.Apply(null);
            var rows = Rows();
            for (var i = 0; i < rows.Length; i++) rows[i].Id = i + 1;
            context.AddRange(rows);
            context.SaveChanges();
            Say.Cell(server, "what the document holds, Day stated date and Cash money", db.Column("SELECT \"Doc\"::text FROM \"Paper\" WHERE \"Id\" = 1").Single());
        }

        // A filter of SQL Server takes no member of a document.
        Conditions.Ask<Paper>(Server.MsSql, "x.Doc.Nick != a", (_, paper) => paper.ComplexProperty(x => x.Doc, d => d.ToJson()), x => x.Doc.Nick != "a", Rows);
    }
}
