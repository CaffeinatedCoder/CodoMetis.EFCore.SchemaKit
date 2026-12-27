using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace SchemaKit.Spikes.H;

/// <summary>An option of an object, over a change after which the server builds the object again by itself.</summary>
internal static class Group11
{
    public sealed class Room
    {
        public int Id { get; set; }
        public string? A { get; set; }
        public int N { get; set; }
        public NpgsqlRange<int> R { get; set; }
    }

    public sealed class Shelf
    {
        public int Id { get; set; }
        public int A { get; set; }
        public int? N { get; set; }
    }

    public static void Run()
    {
        foreach (var server in Server.Postgres)
        {
            Setup Rooms(string text, string number, bool nullable = true) => new(model => model.Entity<Room>(room =>
            {
                room.ToTable("rooms");
                room.Property(x => x.A).HasColumnName("a").HasColumnType(text).IsRequired(!nullable);
                room.Property(x => x.N).HasColumnName("n").HasColumnType(number);
                room.Property(x => x.R).HasColumnName("r");
                room.DeclarePostgres(pg =>
                [
                    pg.Exclusion(pg.Equal(x => x.A).Overlaps(x => x.R), deferral: Deferral.InitiallyDeferred, name: "ex_deferred"),
                    pg.Unique([pg.Key(x => x.A).Desc().NullsLast()], nullsDistinct: false, fillFactor: 70, name: "ux_options"),
                    pg.BTree(x => x.N, include: [x => x.A], deduplicateItems: false, name: "ix_dedup"),
                    pg.Hash(x => x.A, fillFactor: 60, name: "ix_hash"),
                ]);
            }));

            Changes.Ask(server, "the first cell, text to character varying(50) under every option", Rooms("text", "integer"), Rooms("character varying(50)", "integer"));
            Changes.Ask(server, "text to character varying(9), integer to bigint", Rooms("text", "integer"), Rooms("character varying(9)", "bigint"));
            Changes.Ask(server, "takes NULL, to required", Rooms("text", "integer"), Rooms("text", "integer", nullable: false));
        }

        // SQL Server builds an index again by itself when its first column begins to take NULL (#402).
        Setup Shelves(bool required) => new(model => model.Entity<Shelf>(shelf =>
        {
            shelf.ToTable("shelves");
            shelf.Property(x => x.N).HasColumnName("n").IsRequired(required);
            shelf.Property(x => x.A).HasColumnName("a");
            shelf.DeclareSqlServer(ss =>
            [
                ss.Nonclustered([ss.Key(x => x.N).Desc()], include: [x => x.A], fillFactor: 70, compression: Compression.Page, name: "ix_options"),
                ss.Nonclustered(x => x.N, unique: true, fillFactor: 60, name: "ux_options"),
            ]);
        }));
        Changes.Ask(Server.MsSql, "a key begins to take NULL, fill factor and compression", Shelves(true), Shelves(false));
    }
}
