using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// The grid as data (#552): the objects a table can have, and what EF Core changes about the table
/// and its columns. Every change alone and every pair of changes that fits in one migration, there
/// and back, is a cell for each object it touches, and nobody chooses one. A new object, a new way
/// to read a column and a new change are one line each.
/// </summary>
/// <remarks>
/// The live tests apply every cell and compare what it leaves with what a new database has
/// (<c>ImpactGridLiveTests</c>). <c>ImpactGridTests</c> holds, without a server, that both kinds of
/// index stand here.
/// </remarks>
internal static class ImpactGrid
{
    public sealed class Item
    {
        public int Id { get; set; }
        public string A { get; set; } = "";
        public string B { get; set; } = "";
        public int? N { get; set; }
    }

    /// <summary>What a column is on one side of a migration.</summary>
    public sealed record Column(string Name, string Type)
    {
        public string? Collation { get; init; }
        public bool Nullable { get; init; }
        public object? Default { get; init; }
        public string? Comment { get; init; }
        public string? Computed { get; init; }
        public bool Sparse { get; init; }
        public bool Dropped { get; init; }
    }

    /// <summary>One side of a migration. As it is made, it is the one the grid starts from.</summary>
    public sealed record Side
    {
        public Column A { get; init; } = new("a", "nvarchar(50)");
        public Column B { get; init; } = new("b", "nvarchar(50)");
        public Column N { get; init; } = new("n", "int");
        public string Table { get; init; } = "items";
        public string? Schema { get; init; } = "dbo";
        public string ObjectName { get; init; } = "o";
        public bool Declared { get; init; } = true;
        public bool Temporal { get; init; }
        public bool WideKey { get; init; }
        public bool ClusteredKey { get; init; }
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
        new("a:length", "a.type", s => s with { A = s.A with { Type = "nvarchar(100)" } }),
        new("a:varchar", "a.type", s => s with { A = s.A with { Type = "varchar(50)" } }),
        new("a:collation", "a.collation", s => s with { A = s.A with { Collation = "Latin1_General_BIN2" } }),
        new("a:nullable", "a.null", s => s with { A = s.A with { Nullable = true } }),
        new("a:sparse", "a.null", s => s with { A = s.A with { Sparse = true } }, s => s with { A = s.A with { Nullable = true } }),
        new("a:default", "a.default", s => s with { A = s.A with { Default = "d" } }),
        new("a:comment", "a.comment", s => s with { A = s.A with { Comment = "c" } }),
        new("a:computed", "a.default", s => s with { A = s.A with { Computed = "CAST(N'X' AS nvarchar(50))" } }),
        new("a:rename", "a.name", s => s with { A = s.A with { Name = "a2" } }),
        new("a:drop", "a", s => s with { A = s.A with { Dropped = true } }),
        new("a:drop,b->a", "a b.name", s => s with { A = s.A with { Dropped = true }, B = s.B with { Name = "a" } }),
        new("a<->b", "a.name b.name", s => s with { A = s.A with { Name = "b" }, B = s.B with { Name = "a" } }),
        new("b->a,a->a2", "a.name b.name", s => s with { A = s.A with { Name = "a2" }, B = s.B with { Name = "a" } }),
        new("a:case", "a.name", s => s with { A = s.A with { Name = "A" } }),
        new("b:length", "b.type", s => s with { B = s.B with { Type = "nvarchar(100)" } }),
        new("b:nullable", "b.null", s => s with { B = s.B with { Nullable = true } }),
        new("b:rename", "b.name", s => s with { B = s.B with { Name = "b2" } }),
        new("n:bigint", "n.type", s => s with { N = s.N with { Type = "bigint" } }),
        new("n:nullable", "n.null", s => s with { N = s.N with { Nullable = true } }),
        new("n:default", "n.default", s => s with { N = s.N with { Default = 7 } }),
        new("n:rename", "n.name", s => s with { N = s.N with { Name = "n2" } }),
        new("t:rename", "t.name", s => s with { Table = "items2" }),
        new("t:case", "t.name", s => s with { Table = "Items" }),
        new("t:move", "t.schema", s => s with { Schema = "elsewhere" }),
        new("t:move to unsaid", "t.schema", s => s with { Schema = null }, s => s with { Schema = "elsewhere" }),
        new("t:rename+move", "t.name t.schema", s => s with { Table = "items2", Schema = "elsewhere" }),
        new("t:temporal", "t.temporal", s => s with { Temporal = true }),
        new("pk:wider", "t.key", s => s with { WideKey = true }),
        new("pk:clustered", "t.key", s => s with { ClusteredKey = true }),
        new("o:rename", "o", s => s with { ObjectName = "o2" }),
        new("o:gone", "o", s => s with { Declared = false }),
    ];

    /// <summary>An object: what a cell calls it, what it reads, and its declaration on a side.</summary>
    /// <param name="Name">What a cell calls it.</param>
    /// <param name="Reads">The columns it reads, and the table: <c>a b n t</c>. SQL written by hand reads what it names.</param>
    /// <param name="Declare">Its declaration. One that reads A reads B where A is dropped, or is none.</param>
    /// <param name="Refuses">Whether it refuses a row, the second of two equal ones.</param>
    public sealed record Declared(string Name, string Reads, Func<Side, ISqlServerDeclaration<Item>?> Declare, bool Refuses = false);

    private static readonly SqlServerSchema<Item> Ss = SqlServerSchema.For<Item>();

    /// <summary>The control: the table alone. What fails here is EF Core's or the server's, and no cell of a declared object's.</summary>
    public static readonly Declared Nothing = new("nothing", "", _ => null);

    public static readonly Declared[] Objects =
    [
        new("clustered(a)", "a t", s => s.ClusteredKey ? null : s.A.Dropped ? Ss.Clustered(x => x.B, name: s.ObjectName) : Ss.Clustered(x => x.A, name: s.ObjectName)),
        new("clustered(b)", "b t", s => s.ClusteredKey ? null : Ss.Clustered(x => x.B, name: s.ObjectName)),
        new("key(a)", "a t", s => s.A.Dropped ? Ss.Nonclustered(x => x.B, name: s.ObjectName) : Ss.Nonclustered(x => x.A, name: s.ObjectName)),
        new("key(b)", "b t", s => Ss.Nonclustered(x => x.B, name: s.ObjectName)),
        new("unique.key(a)", "a t", s => s.A.Dropped ? Ss.Nonclustered(x => x.B, unique: true, name: s.ObjectName) : Ss.Nonclustered(x => x.A, unique: true, name: s.ObjectName), Refuses: true),
        new("unique.key(n)", "n t", s => Ss.Nonclustered(x => x.N, unique: true, name: s.ObjectName), Refuses: true),
        new("unique.key(b) where(a='x')", "a b t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.B, unique: true, where: x => x.A == "x", name: s.ObjectName), Refuses: true),
        new("include(a)", "a t", s => s.A.Dropped ? Ss.Nonclustered(x => x.Id, include: [x => x.B], name: s.ObjectName) : Ss.Nonclustered(x => x.Id, include: [x => x.A], name: s.ObjectName)),
        new("key(a) include(b)", "a b t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.A, include: [x => x.B], name: s.ObjectName)),
        new("where(a='x')", "a t", s => s.A.Dropped ? Ss.Nonclustered(x => x.Id, where: x => x.B == "x", name: s.ObjectName) : Ss.Nonclustered(x => x.Id, where: x => x.A == "x", name: s.ObjectName)),
        new("unnamed.key(a)", "a t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.A)),
        new("unnamed.key(a) where(raw b)", "a b t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.A, where: ByHand($"[{s.B.Name}] = N'x'"))),
        new("where(b='x')", "b t", s => Ss.Nonclustered(x => x.Id, where: x => x.B == "x", name: s.ObjectName)),
        new("where(n>5)", "n t", s => Ss.Nonclustered(x => x.Id, where: x => x.N > 5, name: s.ObjectName)),
        new("where(a not null and b='x')", "a b t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.Id, where: x => x.A != null && x.B == "x", name: s.ObjectName)),
        new("key(a) where(a='x')", "a t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.A, where: x => x.A == "x", name: s.ObjectName)),
        new("where(raw a)", "a t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.Id, where: ByHand($"[{s.A.Name}] = N'x'"), name: s.ObjectName)),
        new("where(raw {a})", "a t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.Id, where: ByHand("{A} = N'x'"), name: s.ObjectName)),
        new("key(a) where(raw b)", "a b t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.A, where: ByHand($"[{s.B.Name}] = N'x'"), name: s.ObjectName)),
        new("key(b) include(a) where(raw n)", "a b n t", s => s.A.Dropped ? null : Ss.Nonclustered(x => x.B, include: [x => x.A], where: ByHand($"[{s.N.Name}] > 5"), name: s.ObjectName)),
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
            .UseSqlServer(connection ?? new SqlConnection("Server=nowhere"), o => o.UseSchemaKit())
            .ReplaceService<IModelCacheKeyFactory, PerContext>()
            .Options, Model(side, declared));

    /// <summary>A side with an object on it, for a context of a test's own: a compiled snapshot names its context's type, and sees none in here.</summary>
    public static Action<ModelBuilder> Model(Side side, Declared declared) => modelBuilder =>
    {
        var items = modelBuilder.Entity<Item>();
        if (side.Temporal) items.ToTable(side.Table, side.Schema, table => table.IsTemporal());
        else items.ToTable(side.Table, side.Schema);

        if (side.WideKey) items.HasKey(x => new { x.Id, x.B }).IsClustered(side.ClusteredKey);
        else items.HasKey(x => x.Id).IsClustered(side.ClusteredKey);
        items.Property(x => x.Id).ValueGeneratedNever();

        if (side.A.Dropped) items.Ignore(x => x.A);
        else Build(items.Property(x => x.A), side.A);
        Build(items.Property(x => x.B), side.B);
        Build(items.Property(x => x.N), side.N);

        if (side.Declared && declared.Declare(side) is { } declaration) items.DeclareSqlServer(_ => [declaration]);
    };

    private static void Build<T>(PropertyBuilder<T> property, Column column)
    {
        property.HasColumnName(column.Name).HasColumnType(column.Type).IsRequired(!column.Nullable);
        if (column.Collation is { } collation) property.UseCollation(collation);
        if (column.Default is { } value) property.HasDefaultValue(value);
        if (column.Comment is { } comment) property.HasComment(comment);
        if (column.Computed is { } sql) property.HasComputedColumnSql(sql, stored: true);
        if (column.Sparse) property.IsSparse();
    }
}
