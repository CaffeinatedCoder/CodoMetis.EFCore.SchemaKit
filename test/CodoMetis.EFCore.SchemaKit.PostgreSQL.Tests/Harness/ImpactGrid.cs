using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// The grid as data (#552): the objects a table can have, and what EF Core changes about the table
/// and its columns. Every change alone and every pair of changes that fits in one migration, there
/// and back, is a cell for each object it touches, and nobody chooses one. A new object, a new way
/// to read a column and a new change are one line each.
/// </summary>
/// <remarks>
/// The live tests apply every cell and compare what it leaves with what a new database has
/// (<c>ImpactGridLiveTests</c>). <c>ImpactGridTests</c> holds, without a server, that every kind of
/// object the package has stands here.
/// </remarks>
internal static class ImpactGrid
{
    public sealed class Doc
    {
        public string Title { get; set; } = "";
        public int Rank { get; set; }
    }

    public sealed class Item
    {
        public int Id { get; set; }
        public string A { get; set; } = "";
        public string B { get; set; } = "";
        public int? N { get; set; }
        public NpgsqlRange<DateOnly> R { get; set; }
        public string[] G { get; set; } = [];
        public Doc Doc { get; set; } = new();
    }

    /// <summary>What a column is on one side of a migration.</summary>
    public sealed record Column(string Name, string Type)
    {
        public string? Collation { get; init; }
        public bool Nullable { get; init; }
        public object? Default { get; init; }
        public string? Comment { get; init; }
        public string? Computed { get; init; }
        public bool Dropped { get; init; }
    }

    /// <summary>One side of a migration. As it is made, it is the one the grid starts from.</summary>
    public sealed record Side
    {
        public Column A { get; init; } = new("a", "text");
        public Column B { get; init; } = new("b", "text");
        public Column N { get; init; } = new("n", "integer");
        public Column R { get; init; } = new("r", "daterange");
        public Column G { get; init; } = new("g", "text[]");
        public string DocName { get; init; } = "doc";
        public string DocType { get; init; } = "jsonb";
        public string Table { get; init; } = "items";
        public string? Schema { get; init; } = "public";
        public string? DefaultSchema { get; init; }
        public string ObjectName { get; init; } = "o";
        public bool Declared { get; init; } = true;
    }

    /// <summary>A change of the model.</summary>
    /// <param name="Name">What a cell calls it.</param>
    /// <param name="Touches">
    /// What it touches, each a column and a part of it: two changes that touch one part, or of which one
    /// touches the whole of what the other touches a part of, do not fit in one migration.
    /// </param>
    /// <param name="To">The later side, made of the earlier one.</param>
    /// <param name="From">What the earlier side has to be for the change, made of the one the grid starts from.</param>
    public sealed record Change(string Name, string Touches, Func<Side, Side> To, Func<Side, Side>? From = null)
    {
        /// <summary>
        /// Whether it gives a table or a column another name or takes a column away: what makes a
        /// name stand for one thing in the first operation of a migration and for another in the last.
        /// </summary>
        public bool MovesAName => Touches.Split(' ').Any(part => part is "a" || part.EndsWith(".name", StringComparison.Ordinal) || part.EndsWith(".schema", StringComparison.Ordinal));

        private IEnumerable<(string What, string Part)> Parts => Touches.Split(' ').Select(part => part.Split('.') is [var what, var of] ? (what, of) : (part, ""));

        public bool Fits(Change other) => !Parts.Any(mine => other.Parts.Any(theirs => mine.What == theirs.What && (mine.Part == theirs.Part || mine.Part == "" || theirs.Part == "")));

        /// <summary>Whether it touches something that is read, each a letter of <see cref="Declared.Reads" />. The object itself is.</summary>
        public bool Touched(Declared declared) => Parts.Any(part => part.What == "o" || declared.Reads.Split(' ').Contains(part.What));
    }

    public static readonly Change[] Changes =
    [
        new("a:varchar50", "a.type", s => s with { A = s.A with { Type = "character varying(50)" } }),
        new("a:length", "a.type", s => s with { A = s.A with { Type = "character varying(100)" } }, s => s with { A = s.A with { Type = "character varying(50)" } }),
        new("a:citext", "a.type", s => s with { A = s.A with { Type = "citext" } }),
        new("a:collation", "a.collation", s => s with { A = s.A with { Collation = "C" } }),
        new("a:nullable", "a.null", s => s with { A = s.A with { Nullable = true } }),
        new("a:default", "a.default", s => s with { A = s.A with { Default = "d" } }),
        new("a:comment", "a.comment", s => s with { A = s.A with { Comment = "c" } }),
        new("a:computed", "a.default", s => s with { A = s.A with { Computed = "'X'::text" } }),
        new("a:recomputed", "a.default", s => s with { A = s.A with { Computed = "'X'::text" } }, s => s with { A = s.A with { Computed = "'Y'::text" } }),
        new("a:rename", "a.name", s => s with { A = s.A with { Name = "a2" } }),
        new("a:drop", "a", s => s with { A = s.A with { Dropped = true } }),
        new("a:drop,b->a", "a b.name", s => s with { A = s.A with { Dropped = true }, B = s.B with { Name = "a" } }),
        new("a<->b", "a.name b.name", s => s with { A = s.A with { Name = "b" }, B = s.B with { Name = "a" } }),
        new("b->a,a->a2", "a.name b.name", s => s with { A = s.A with { Name = "a2" }, B = s.B with { Name = "a" } }),
        new("a:case", "a.name", s => s with { A = s.A with { Name = "A" } }),
        new("b:citext", "b.type", s => s with { B = s.B with { Type = "citext" } }),
        new("b:collation", "b.collation", s => s with { B = s.B with { Collation = "C" } }),
        new("b:rename", "b.name", s => s with { B = s.B with { Name = "b2" } }),
        new("n:bigint", "n.type", s => s with { N = s.N with { Type = "bigint" } }),
        new("n:nullable", "n.null", s => s with { N = s.N with { Nullable = true } }),
        new("n:default", "n.default", s => s with { N = s.N with { Default = 7 } }),
        new("n:rename", "n.name", s => s with { N = s.N with { Name = "n2" } }),
        new("r:rename", "r.name", s => s with { R = s.R with { Name = "r2" } }),
        new("r:comment", "r.comment", s => s with { R = s.R with { Comment = "c" } }),
        new("g:varchar50", "g.type", s => s with { G = s.G with { Type = "character varying(50)[]" } }),
        new("g:rename", "g.name", s => s with { G = s.G with { Name = "g2" } }),
        new("doc:rename", "doc.name", s => s with { DocName = "doc2" }),
        new("doc:json", "doc.type", s => s with { DocType = "json" }),
        new("t:rename", "t.name", s => s with { Table = "items2" }),
        new("t:case", "t.name", s => s with { Table = "Items" }),
        new("t:move", "t.schema", s => s with { Schema = "elsewhere" }),
        new("t:move from unsaid", "t.schema", s => s with { Schema = "elsewhere" }, s => s with { Schema = null }),
        new("t:default schema", "t.schema", s => s with { DefaultSchema = "elsewhere" }, s => s with { Schema = null }),
        new("t:rename+move from unsaid", "t.name t.schema", s => s with { Table = "items2", Schema = "elsewhere" }, s => s with { Schema = null }),
        new("t:rename+move", "t.name t.schema", s => s with { Table = "items2", Schema = "elsewhere" }),
        new("o:rename", "o", s => s with { ObjectName = "o2" }),
        new("o:gone", "o", s => s with { Declared = false }),
    ];

    /// <summary>An object: what a cell calls it, what it reads, and its declaration on a side.</summary>
    /// <param name="Name">What a cell calls it.</param>
    /// <param name="Reads">The columns it reads, and the table: <c>a b n r g doc t</c>. SQL written by hand reads what it names.</param>
    /// <param name="Declare">Its declaration. One that reads A reads B where A is dropped, or is none.</param>
    /// <param name="Refuses">Whether it refuses a row: the second of two equal ones, or a delete.</param>
    public sealed record Declared(string Name, string Reads, Func<Side, IPgDeclaration<Item>?> Declare, bool Refuses = false);

    private static readonly PgSchema<Item> Pg = PgSchema.For<Item>();

    /// <summary>The control: the table alone. What fails here is EF Core's or the server's, and no cell of a declared object's.</summary>
    public static readonly Declared Nothing = new("nothing", "", _ => null);

    public static readonly Declared[] Objects =
    [
        new("idx.key(a)", "a t", s => s.A.Dropped ? Pg.BTree(x => x.B, name: s.ObjectName) : Pg.BTree(x => x.A, name: s.ObjectName)),
        new("idx.key(b)", "b t", s => Pg.BTree(x => x.B, name: s.ObjectName)),
        new("idx.key(a collate C)", "a t", s => s.A.Dropped ? null : Pg.BTree([Pg.Key(x => x.A).Collate("C")], name: s.ObjectName)),
        new("idx.expr(lower a)", "a t", s => s.A.Dropped ? Pg.BTree(x => x.B.ToLower(), name: s.ObjectName) : Pg.BTree(x => x.A.ToLower(), name: s.ObjectName)),
        new("idx.expr(a||b)", "a b t", s => s.A.Dropped ? Pg.BTree(x => x.B, name: s.ObjectName) : Pg.BTree(x => x.A + x.B, name: s.ObjectName)),
        new("idx.where(a='x')", "a t", s => s.A.Dropped ? Pg.BTree(x => x.Id, where: x => x.B == "x", name: s.ObjectName) : Pg.BTree(x => x.Id, where: x => x.A == "x", name: s.ObjectName)),
        new("idx.where(a<>'x')", "a t", s => s.A.Dropped ? null : Pg.BTree(x => x.Id, where: x => x.A != "x", name: s.ObjectName)),
        new("idx.where(a=b)", "a b t", s => s.A.Dropped ? null : Pg.BTree(x => x.Id, where: x => x.A == x.B, name: s.ObjectName)),
        new("idx.key(a) where(a)", "a t", s => s.A.Dropped ? null : Pg.BTree(x => x.A, where: x => x.A != "x", name: s.ObjectName)),
        new("idx.include(a)", "a t", s => s.A.Dropped ? Pg.BTree(x => x.Id, include: [x => x.B], name: s.ObjectName) : Pg.BTree(x => x.Id, include: [x => x.A], name: s.ObjectName)),
        new("idx.where(raw a)", "a t", s => s.A.Dropped ? null : Pg.BTree(x => x.Id, where: ByHand($"\"{s.A.Name}\" = 'x'"), name: s.ObjectName)),
        new("idx.where(raw {a})", "a t", s => s.A.Dropped ? null : Pg.BTree(x => x.Id, where: ByHand("{A} = 'x'"), name: s.ObjectName)),
        new("idx.where(raw b) key(a)", "a b t", s => s.A.Dropped ? null : Pg.BTree(x => x.A, where: ByHand($"\"{s.B.Name}\" = 'x'"), name: s.ObjectName)),
        new("unique.key(a)", "a t", s => s.A.Dropped ? Pg.Unique(x => x.B, name: s.ObjectName) : Pg.Unique(x => x.A, name: s.ObjectName), Refuses: true),
        new("unique.key(b) where(a='x')", "a b t", s => s.A.Dropped ? null : Pg.Unique(x => x.B, where: x => x.A == "x", name: s.ObjectName), Refuses: true),
        new("conc.key(a,b)", "a b t", s => s.A.Dropped ? Pg.BTree(x => x.B, concurrently: true, name: s.ObjectName) : Pg.BTree([Pg.Key(x => x.A), Pg.Key(x => x.B)], concurrently: true, name: s.ObjectName)),
        new("conc.key(b) include(a)", "a b t", s => s.A.Dropped ? Pg.BTree(x => x.B, concurrently: true, name: s.ObjectName) : Pg.BTree([Pg.Key(x => x.B)], include: [x => x.A], concurrently: true, name: s.ObjectName)),
        new("conc.key(b) where(a='x')", "a b t", s => s.A.Dropped ? Pg.BTree(x => x.B, concurrently: true, name: s.ObjectName) : Pg.BTree(x => x.B, where: x => x.A == "x", concurrently: true, name: s.ObjectName)),
        new("conc.key(b) where(raw a)", "a b t", s => s.A.Dropped ? Pg.BTree(x => x.B, concurrently: true, name: s.ObjectName) : Pg.BTree(x => x.B, where: ByHand($"\"{s.A.Name}\" = 'x'"), concurrently: true, name: s.ObjectName)),
        new("unnamed.key(a)", "a t", s => s.A.Dropped ? Pg.BTree(x => x.B) : Pg.BTree(x => x.A)),
        new("unnamed.conc.expr(lower a)", "a t", s => s.A.Dropped ? null : Pg.BTree(x => x.A.ToLower(), concurrently: true)),
        new("unnamed.ex(n) where(a)", "a n r t", s => s.A.Dropped ? null : Pg.Exclusion(Pg.Equal(x => x.N).Overlaps(x => x.R), where: x => x.A == "x"), Refuses: true),
        new("idx.key(n)", "n t", s => Pg.BTree(x => x.N, name: s.ObjectName)),
        new("idx.where(n>5)", "n t", s => Pg.BTree(x => x.Id, where: x => x.N > 5, name: s.ObjectName)),
        new("idx.expr(n+1)", "n t", s => Pg.BTree([Pg.Key(x => Sql.Raw<int>("{N} + 1"))], name: s.ObjectName)),
        new("idx.expr(doc.title)", "doc t", s => Pg.BTree(x => x.Doc.Title, name: s.ObjectName)),
        new("idx.expr(doc.rank)", "doc t", s => Pg.BTree(x => x.Doc.Rank, name: s.ObjectName)),
        new("hash.key(a)", "a t", s => s.A.Dropped ? null : Pg.Hash(x => x.A, name: s.ObjectName)),
        new("hash.key(b) where(a='x')", "a b t", s => s.A.Dropped ? null : Pg.Hash(x => x.B, where: x => x.A == "x", name: s.ObjectName)),
        new("gist.key(r) where(a='x')", "a r t", s => s.A.Dropped ? null : Pg.Gist(x => x.R, where: x => x.A == "x", name: s.ObjectName)),
        new("spgist.key(r) where(a='x')", "a r t", s => s.A.Dropped ? null : Pg.SpGist(x => x.R, where: x => x.A == "x", name: s.ObjectName)),
        new("gin.key(g) where(a='x')", "a g t", s => s.A.Dropped ? null : Pg.Gin(x => x.G, where: x => x.A == "x", name: s.ObjectName)),
        new("brin.key(n) where(a='x')", "a n t", s => s.A.Dropped ? null : Pg.Brin(x => x.N, where: x => x.A == "x", name: s.ObjectName)),
        new("ex.elem(n)", "n r t", s => Pg.Exclusion(Pg.Equal(x => x.N).Overlaps(x => x.R), name: s.ObjectName), Refuses: true),
        new("ex.elem(a)", "a r t", s => s.A.Dropped ? Pg.Exclusion(Pg.Equal(x => x.B).Overlaps(x => x.R), name: s.ObjectName) : Pg.Exclusion(Pg.Equal(x => x.A).Overlaps(x => x.R), name: s.ObjectName), Refuses: true),
        new("ex.expr(lower a)", "a r t", s => s.A.Dropped ? null : Pg.Exclusion(Pg.Equal(x => x.A.ToLower()).Overlaps(x => x.R), name: s.ObjectName), Refuses: true),
        new("ex.where(a='x')", "a n r t", s => s.A.Dropped ? null : Pg.Exclusion(Pg.Equal(x => x.N).Overlaps(x => x.R), where: x => x.A == "x", name: s.ObjectName), Refuses: true),
        new("ex.where(n>5)", "n r t", s => Pg.Exclusion(Pg.Overlaps(x => x.R), where: x => x.N > 5, name: s.ObjectName), Refuses: true),
        new("ex.elem(n) where(raw a)", "a n r t", s => s.A.Dropped ? null : Pg.Exclusion(Pg.Equal(x => x.N).Overlaps(x => x.R), where: ByHand($"\"{s.A.Name}\" = 'x'"), name: s.ObjectName), Refuses: true),
        new("ex.spgist(r) where(a='x')", "a r t", s => s.A.Dropped ? null : Pg.SpGistExclusion(x => x.R, where: x => x.A == "x", name: s.ObjectName), Refuses: true),
        new("guard(a='x')", "a t", s => s.A.Dropped ? Pg.DeleteGuard(name: s.ObjectName, when: x => x.B == "x") : Pg.DeleteGuard(name: s.ObjectName, when: x => x.A == "x"), Refuses: true),
        new("guard(raw a)", "a t", s => s.A.Dropped ? null : Pg.DeleteGuard(name: s.ObjectName, when: ByHand($"OLD.\"{s.A.Name}\" = 'x'")), Refuses: true),
        new("guard(n>5)", "n t", s => Pg.DeleteGuard(name: s.ObjectName, when: x => x.N > 5), Refuses: true),
        new("guard()", "t", s => Pg.DeleteGuard(name: s.ObjectName), Refuses: true),
        new("guard(doc.title)", "doc t", s => Pg.DeleteGuard(name: s.ObjectName, when: x => x.Doc.Title == "x"), Refuses: true),
    ];

    private static Expression<Func<Item, bool>> ByHand(string sql) => x => Sql.Raw<bool>(sql);

    /// <summary>A migration and its way back, for one object: two cells.</summary>
    /// <param name="Declared">The object.</param>
    /// <param name="Changes">What the migration changes, one name or two.</param>
    /// <param name="From">The side it comes from.</param>
    /// <param name="Between">Of two changes, the side with the first of them alone.</param>
    /// <param name="To">The side it leads to.</param>
    /// <param name="Everyday">
    /// Whether every pull request runs it on a server: a change alone, and a pair in which one of the two moves
    /// a name (<see cref="Change.MovesAName" />). The rest is the nightly run's.
    /// </param>
    public sealed record Cell(Declared Declared, string Changes, Side From, Side? Between, Side To, bool Everyday)
    {
        public override string ToString() => $"{Declared.Name} x {Changes}";
    }

    /// <summary>Every change alone and every pair that fits, for the control and for each object that reads something of each of them.</summary>
    public static IEnumerable<Cell> Cells()
    {
        for (var at = 0; at < Changes.Length; at++)
        foreach (var second in Changes.Skip(at + 1).Where(Changes[at].Fits).Prepend(null))
        {
            var first = Changes[at];
            var from  = first.From?.Invoke(new Side()) ?? new Side();
            from = second?.From?.Invoke(from) ?? from;
            var one = first.To(from);
            var to  = second?.To(one) ?? one;

            foreach (var declared in Objects.Prepend(Nothing))
            {
                // Of a pair the object reads one change of, it sees that change alone.
                if (declared != Nothing && !(first.Touched(declared) && second?.Touched(declared) is not false)) continue;

                yield return new Cell(
                    declared, second is null ? first.Name : $"{first.Name} + {second.Name}", from, second is null ? null : one, to,
                    second is null || first.MovesAName || second.MovesAName);
            }
        }
    }

    public sealed class Context(DbContextOptions<Context> options, Action<ModelBuilder> build) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => build(modelBuilder);
    }

    /// <summary>Each context has a model of its own.</summary>
    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }

    /// <summary>A side with an object on it, as a context of the consumer's.</summary>
    public static Context Of(Side side, Declared declared, DbConnection? connection = null)
        => new(new DbContextOptionsBuilder<Context>()
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection ?? new NpgsqlConnection("Host=nowhere"), o => o.UseSchemaKit())
            .ReplaceService<IModelCacheKeyFactory, PerContext>()
            .Options, Model(side, declared));

    /// <summary>A side with an object on it, for a context of a test's own: a compiled snapshot names its context's type, and sees none in here.</summary>
    public static Action<ModelBuilder> Model(Side side, Declared declared) => modelBuilder =>
    {
        if (side.DefaultSchema is { } schema) modelBuilder.HasDefaultSchema(schema);
        modelBuilder.HasPostgresExtension("citext");
        modelBuilder.HasPostgresExtension("btree_gist");
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);

        var items = modelBuilder.Entity<Item>().ToTable(side.Table, side.Schema);
        if (side.A.Dropped) items.Ignore(x => x.A);
        else Build(items.Property(x => x.A), side.A);
        Build(items.Property(x => x.B), side.B);
        Build(items.Property(x => x.N), side.N);
        Build(items.Property(x => x.R), side.R);
        Build(items.Property(x => x.G), side.G);
        items.ComplexProperty(x => x.Doc, doc => doc.ToJson(side.DocName).HasColumnType(side.DocType));

        if (side.Declared && declared.Declare(side) is { } declaration) items.DeclarePostgres(_ => [declaration]);
    };

    private static void Build<T>(PropertyBuilder<T> property, Column column)
    {
        property.HasColumnName(column.Name).HasColumnType(column.Type).IsRequired(!column.Nullable);
        if (column.Collation is { } collation) property.UseCollation(collation);
        if (column.Default is { } value) property.HasDefaultValue(value);
        if (column.Comment is { } comment) property.HasComment(comment);
        if (column.Computed is { } sql) property.HasComputedColumnSql(sql, stored: true);
    }
}
