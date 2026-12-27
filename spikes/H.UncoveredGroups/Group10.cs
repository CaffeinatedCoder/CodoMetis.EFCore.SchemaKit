using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SchemaKit.Spikes.H;

/// <summary>What a migration changes, applied by commands, as a script and as an idempotent script.</summary>
internal static class Group10
{
    public sealed class Part
    {
        public int Id { get; set; }
        public int A { get; set; }
        public int B { get; set; }
        public string C { get; set; } = "";
        public int? D { get; set; }
    }

    private static readonly Way[] Ways = [Way.Commands, Way.Script, Way.Idempotent];

    public static void Run()
    {
        foreach (var server in Server.All)
        {
            Setup Parts(Action<EntityTypeBuilder<Part>> configure, bool keyIsC = false, bool declared = true) => new(model => model.Entity<Part>(part =>
            {
                part.ToTable("parts");
                part.Property(x => x.C).HasMaxLength(50);
                part.Property(x => x.A).HasColumnName("a");
                part.Property(x => x.B).HasColumnName("b");
                configure(part);
                if (!declared) return;
                if (server.IsPostgres) part.DeclarePostgres(pg => [keyIsC ? pg.BTree(x => x.C, include: [x => x.B], name: "ix_a") : pg.BTree(x => x.A, include: [x => x.D], name: "ix_a")]);
                else part.DeclareSqlServer(ss => [keyIsC ? ss.Nonclustered(x => x.C, include: [x => x.B], name: "ix_a") : ss.Nonclustered(x => x.A, include: [x => x.D], name: "ix_a")]);
            }));

            var plain = Parts(_ => { });
            Changes.Ask(server, "the first cell, a and b swapped", plain, Parts(p =>
            {
                p.Property(x => x.A).HasColumnName("b");
                p.Property(x => x.B).HasColumnName("a");
            }), Ways);
            Changes.Ask(server, "b gives its name up and a takes it", plain, Parts(p =>
            {
                p.Property(x => x.A).HasColumnName("b");
                p.Property(x => x.B).HasColumnName("c2");
            }), Ways);
            Changes.Ask(server, "the key gets another type and another name", plain, Parts(p => p.Property(x => x.A).HasColumnName("a2").HasColumnType("bigint").HasConversion<long>()), Ways);
            Changes.Ask(server, "the column of the index comes with it", Parts(p => p.Ignore(x => x.A), declared: false), plain, Ways);
        }
    }
}
