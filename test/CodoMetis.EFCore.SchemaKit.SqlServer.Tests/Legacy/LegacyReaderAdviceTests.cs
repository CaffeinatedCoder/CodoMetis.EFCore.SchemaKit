using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Legacy;

/// <summary>
/// What the readers of 5.x's annotations refuse, each with the message's advice followed to a
/// migration (#524). Each snapshot is written in 5.x's form.
/// </summary>
[TestClass]
public sealed class LegacyReaderAdviceTests
{
    public sealed class Lot
    {
        public int Id { get; set; }
        public int A { get; set; }
        public int B { get; set; }
        public string T { get; set; } = "";
        public string Lower { get; private set; } = "";
    }

    public class Rent
    {
        public int Id { get; set; }
        public int UnitId { get; set; }
    }

    public sealed class CarRent : Rent;

    private static void SqlServer(DbContextOptionsBuilder<ModelOf> options) => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit());

    private static EntityTypeBuilder<Lot> Lots(ModelBuilder modelBuilder)
    {
        var lots = modelBuilder.Entity<Lot>().ToTable("lots");
        lots.HasKey(x => x.Id).IsClustered(false);
        lots.Property(x => x.T).HasMaxLength(40);
        lots.Ignore(x => x.Lower);
        return lots;
    }

    /// <summary>The table with the expression in a computed column that is persisted, as the message says.</summary>
    private static EntityTypeBuilder<Lot> Computed(ModelBuilder modelBuilder)
    {
        var lots = Lots(modelBuilder);
        lots.Property(x => x.Lower).HasMaxLength(40).HasComputedColumnSql("lower([T])", stored: true);
        return lots;
    }

    private static Action<ModelBuilder> Rents(int? version) => modelBuilder =>
    {
        modelBuilder.Entity<Rent>().UseTpcMappingStrategy().ToTable("rents");
        modelBuilder.Entity<CarRent>().ToTable("car_rents");
        if (version is null) return;

        modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", version);
        modelBuilder.Entity<Rent>().HasAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["UnitId"],"unique":false,"name":"ix_unit"}]""");
    };

    // ── The rows ──

    // What each message says to do, written out: held against the class's own constant, a message
    // that sends a project where it cannot go would pass.
    private const string OnFive = "Remove it from the model and add a migration while the project is on 5.x; declare what replaces it here afterwards.";
    private const string MoveFirst = "Move the project to EFCore.ComplexIndexes 5.6.0 first and apply the migration it scaffolds";
    private const string AComputedColumn =
        "remove the index from the model and add a migration while the project is on 5.x, then give the expression a computed column that is persisted, " +
        "HasComputedColumnSql(…, stored: true), and declare an index on its property here.";

    private static Action<ModelBuilder> Indexed(string json) => modelBuilder =>
    {
        modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
        Lots(modelBuilder).HasAnnotation("CustomIndex:CompositeIndexes", $"[{json}]");
    };

    /// <summary>An index that is removed on 5.x and declared here otherwise.</summary>
    private static LegacyAdvice Replaced(string shape, string json, Func<SqlServerSchema<Lot>, ISqlServerDeclaration<Lot>> replacement, string create)
        => new(shape, Indexed(json), OnFive, m => Lots(m), m => Lots(m).DeclareSqlServer(ss => [replacement(ss)]), create);

    private static LegacyAdvice Expression(string shape, string json) => new(
        shape, Indexed(json), AComputedColumn, m => Lots(m),
        m => Computed(m).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Lower, name: "ix")]),
        "AddColumnOperation", "CREATE NONCLUSTERED INDEX [ix] ON [lots] ([Lower]);");

    private const string Plain = "CREATE NONCLUSTERED INDEX [ix] ON [lots] ([A]);";

    private static readonly LegacyAdvice[] Rows =
    [
        Expression("an expression as SQL", """{"paths":[],"parts":[{"expr":"lower([T])"}],"unique":false,"name":"ix"}"""),
        Expression("an expression as a lambda", """{"paths":[],"parts":[{"tmpl":"lower({T})"}],"unique":false,"name":"ix"}"""),
        Replaced("an order of nulls", """{"paths":[],"parts":[{"path":"A","nulls":"First"}],"unique":false,"name":"ix"}""", ss => ss.Nonclustered(x => x.A, name: "ix"), Plain),
        Replaced("an option that is not SQL Server's", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"hash"}}""", ss => ss.Nonclustered(x => x.A, name: "ix"), Plain),
        Replaced("a fill factor out of range", """{"paths":["A"],"unique":false,"name":"ix","props":{"SqlServer:FillFactor":0}}""",
            ss => ss.Nonclustered(x => x.A, fillFactor: 90, name: "ix"), "CREATE NONCLUSTERED INDEX [ix] ON [lots] ([A]) WITH (FILLFACTOR = 90);"),
        Replaced("a compression that is none of an index's", """{"paths":["A"],"unique":false,"name":"ix","props":{"SqlServer:DataCompression":"columnstore"}}""",
            ss => ss.Nonclustered(x => x.A, compression: Compression.Page, name: "ix"), "CREATE NONCLUSTERED INDEX [ix] ON [lots] ([A]) WITH (DATA_COMPRESSION = PAGE);"),
        Replaced("an included entry that names nothing", """{"paths":["A"],"unique":false,"name":"ix","props":{"SqlServer:Include":["Gone"]}}""",
            ss => ss.Nonclustered(x => x.A, include: [x => x.B], name: "ix"), "CREATE NONCLUSTERED INDEX [ix] ON [lots] ([A]) INCLUDE ([B]);"),
        Replaced("a clustered index with an included column", """{"paths":["A"],"unique":false,"name":"ix","props":{"SqlServer:Clustered":true,"SqlServer:Include":["B"]}}""",
            ss => ss.Clustered(x => x.A, name: "ix"), "CREATE CLUSTERED INDEX [ix] ON [lots] ([A]) WITH (DATA_COMPRESSION = NONE);"),
        Replaced("a clustered index with a condition", """{"paths":["A"],"unique":false,"name":"ix","filter":"[A] > 1","props":{"SqlServer:Clustered":true}}""",
            ss => ss.Clustered(x => x.A, name: "ix"), "CREATE CLUSTERED INDEX [ix] ON [lots] ([A]) WITH (DATA_COMPRESSION = NONE);"),
        Replaced("a property named twice", """{"paths":["A","A"],"unique":false,"name":"ix"}""", ss => ss.Nonclustered(x => x.A, name: "ix"), Plain),
        new("an index on a TPC root before 5.5.0", Rents(2), MoveFirst, Rents(3),
            m => { Rents(null)(m); m.Entity<Rent>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.UnitId, name: "ix_unit")]); }),
    ];

    public static IEnumerable<object[]> Shapes => Rows.Select(row => new object[] { row.Shape });

    [TestMethod, DynamicData(nameof(Shapes))]
    public void The_advice_leads_to_a_migration(string shape) => Rows.Single(row => row.Shape == shape).Follow(SqlServer);

    /// <summary>
    /// Every place where a reader refuses something it can read has a row that follows its advice.
    /// The places are the source's own: a refusal that is added has none until somebody writes it.
    /// </summary>
    [TestMethod]
    public void Every_refusal_of_the_readers_that_names_a_way_off_has_a_row()
    {
        var said = Rows.Select(row => row.Refusal(SqlServer)).ToList();
        var sites = RefusalSites.Of("src/CodoMetis.EFCore.SchemaKit.SqlServer/Legacy/Internal/ComplexIndexes5xIndexReader.cs", ("CannotSay", 0));
        Assert.IsGreaterThanOrEqualTo(11, sites.Count);

        var missing = sites.Where(site => !said.Any(message => site.Text.All(text => message.Contains(text, StringComparison.Ordinal))))
            .Select(site => $"line {site.Line} of the index reader: {string.Join("…", site.Text)}").ToList();
        Assert.IsEmpty(missing, "Refusals whose advice nothing follows:\n" + string.Join("\n", missing));
    }
}
