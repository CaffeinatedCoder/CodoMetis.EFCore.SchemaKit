using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>
/// What the readers of 5.x's annotations refuse, each with the message's advice followed to a
/// migration (#524): the operator classes have theirs in <see cref="ComplexIndexes5xOperatorClassTests" />.
/// Each snapshot is written in 5.x's form. That moving to 5.6.0 first scaffolds what the message
/// says was measured with the published 5.6.0 (#524): it rebuilds an index on a number in a
/// document, creates the copies of a TPC hierarchy, and writes nothing for a text in a document
/// and for an expression without a name, whose index is the one a declaration here describes.
/// </summary>
[TestClass]
public sealed class LegacyReaderAdviceTests
{
    public class Lot
    {
        public int Id { get; set; }
        public int A { get; set; }
        public int B { get; set; }
        public string T { get; set; } = "";
        public string[] Labels { get; set; } = [];
        public NpgsqlRange<DateOnly> During { get; set; }
        public LotContent Content { get; set; } = new();
    }

    public sealed class LotContent
    {
        public DateOnly On { get; set; }
        public int Rank { get; set; }
        public string Title { get; set; } = "";
        public byte[] Digest { get; set; } = [];
    }

    public class Rent
    {
        public int Id { get; set; }
        public int UnitId { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
    }

    public sealed class CarRent : Rent;

    public abstract class Lease
    {
        public int Id { get; set; }
        public int UnitId { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
    }

    public sealed class FlatLease : Lease;

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static EntityTypeBuilder<Lot> Lots(ModelBuilder modelBuilder)
    {
        var lots = modelBuilder.Entity<Lot>().ToTable("lots");
        lots.ComplexProperty(x => x.Content, c => c.ToJson());
        return lots;
    }

    private static void Rents(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Rent>().UseTpcMappingStrategy().ToTable("rents");
        modelBuilder.Entity<CarRent>().ToTable("car_rents");
    }

    private static void Leases(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Lease>().UseTpcMappingStrategy();
        modelBuilder.Entity<FlatLease>().ToTable("flat_leases");
    }

    // ── The rows ──

    private const string OnFive = "Remove it from the model and add a migration while the project is on 5.x; declare what replaces it here afterwards.";
    private const string MoveFirst = "Move the project to EFCore.ComplexIndexes 5.6.0 first and apply the migration it scaffolds";

    private static Action<ModelBuilder> Holding(string annotation, string json, int version = 3) => modelBuilder =>
    {
        modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", version);
        Lots(modelBuilder).HasAnnotation(annotation, json);
    };

    private static Action<ModelBuilder> Indexed(string json, int version = 3) => Holding("CustomIndex:CompositeIndexes", $"[{json}]", version);

    /// <summary>An index that is removed on 5.x and declared here otherwise.</summary>
    private static LegacyAdvice Replaced(string shape, string json, Func<PgSchema<Lot>, IPgDeclaration<Lot>> replacement, string create, string advice = OnFive)
        => new(shape, Indexed(json), advice, m => Lots(m), m => Lots(m).DeclarePostgres(pg => [replacement(pg)]), create);

    /// <summary>One that 5.6.0 moves to what a declaration here describes: the same annotation, in the third rendering version.</summary>
    private static LegacyAdvice Moved(string shape, string json, int version, Func<PgSchema<Lot>, IPgDeclaration<Lot>> same)
        => new(shape, Indexed(json, version), MoveFirst, Indexed(json), m => Lots(m).DeclarePostgres(pg => [same(pg)]));

    private static Action<ModelBuilder> Tpc(Action<ModelBuilder> tables, string root, string annotation, string json, int version) => modelBuilder =>
    {
        modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", version);
        tables(modelBuilder);
        modelBuilder.Entity(root).HasAnnotation(annotation, json);
    };

    private const string Depot = """[{"paths":["UnitId"],"unique":false,"name":"ix_unit"}]""";
    private const string Units = """[{"name":"ex_unit","parts":[{"path":"UnitId","op":"="},{"path":"During","op":"&&"}]}]""";

    private const string Plain = "CREATE INDEX ix ON lots (\"A\");";

    private static readonly LegacyAdvice[] Rows =
    [
        // ── An index ──
        new("an index on a TPC root before 5.5.0",
            Tpc(Rents, typeof(Rent).FullName!, "CustomIndex:CompositeIndexes", Depot, version: 2), MoveFirst,
            Tpc(Rents, typeof(Rent).FullName!, "CustomIndex:CompositeIndexes", Depot, version: 3),
            m => { Rents(m); m.Entity<Rent>().DeclarePostgres(pg => [pg.BTree(x => x.UnitId, name: "ix_unit")]); }),
        Moved("a number in a document before 5.4.0", """{"paths":["Content.Rank"],"unique":false,"name":"ix"}""", 1, pg => pg.BTree(x => x.Content.Rank, name: "ix")),
        Moved("a text in a document before 5.4.0", """{"paths":["Content.Title"],"unique":false,"name":"ix"}""", 1, pg => pg.BTree(x => x.Content.Title, name: "ix")),
        Moved("an expression without a name before 5.4.0", """{"paths":[],"parts":[{"tmpl":"lower({T})"}],"unique":false}""", 1, pg => pg.BTree(x => x.T.ToLower())),
        Replaced("a date in a document", """{"paths":["Content.On"],"unique":false,"name":"ix"}""",
            pg => pg.BTree(x => Sql.Raw<string>("\"Content\" ->> 'On'"), name: "ix"), "CREATE INDEX ix ON lots ((\"Content\" ->> 'On'));",
            "Remove it from the model and add a migration while the project is on 5.x; declare it afterwards with the expression written as SQL, if it is still wanted."),
        Replaced("an option that is not Npgsql's", """{"paths":["A"],"unique":false,"name":"ix","props":{"SqlServer:Clustered":true}}""", pg => pg.BTree(x => x.A, name: "ix"), Plain),
        Replaced("an order on a key of a hash index", """{"paths":[],"parts":[{"path":"A","desc":true}],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"hash"}}""",
            pg => pg.Hash(x => x.A, name: "ix"), "CREATE INDEX ix ON lots USING hash (\"A\");"),
        Replaced("a unique index of another method", """{"paths":["A"],"unique":true,"name":"ix","props":{"Npgsql:IndexMethod":"hash"}}""",
            pg => pg.Unique(x => x.A, name: "ix"), "CREATE UNIQUE INDEX ix ON lots (\"A\");"),
        Replaced("NULLS NOT DISTINCT on an index that is not unique", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:NullsDistinct":false}}""", pg => pg.BTree(x => x.A, name: "ix"), Plain),
        Replaced("an included entry that names nothing", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:IndexInclude":["Gone"]}}""",
            pg => pg.BTree(x => x.A, include: [x => x.B], name: "ix"), "CREATE INDEX ix ON lots (\"A\") INCLUDE (\"B\");"),
        Replaced("a storage parameter that is no number", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:StorageParameter:fillfactor":"most"}}""",
            pg => pg.BTree(x => x.A, fillFactor: 90, name: "ix"), "CREATE INDEX ix ON lots (\"A\") WITH (fillfactor = 90);"),
        Replaced("a storage parameter that is neither on nor off", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:StorageParameter:deduplicate_items":"some"}}""",
            pg => pg.BTree(x => x.A, deduplicateItems: false, name: "ix"), "CREATE INDEX ix ON lots (\"A\") WITH (deduplicate_items = off);"),
        Replaced("a buffering no GiST index has", """{"paths":["During"],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"gist","Npgsql:StorageParameter:buffering":"some"}}""",
            pg => pg.Gist(x => x.During, buffering: GistBuffering.Auto, name: "ix"), "CREATE INDEX ix ON lots USING gist (\"During\") WITH (buffering = auto);"),
        Replaced("a hash index of two keys", """{"paths":["A","B"],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"hash"}}""", pg => pg.BTree(x => x.A, name: "ix"), Plain),
        Replaced("a hash index with an included column", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"hash","Npgsql:IndexInclude":["B"]}}""",
            pg => pg.Hash(x => x.A, name: "ix"), "CREATE INDEX ix ON lots USING hash (\"A\");"),
        Replaced("an SP-GiST index of two keys", """{"paths":["During","T"],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"spgist"}}""",
            pg => pg.SpGist(x => x.During, name: "ix"), "CREATE INDEX ix ON lots USING spgist (\"During\");"),
        Replaced("a GIN index with an included column", """{"paths":["Labels"],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"gin","Npgsql:IndexInclude":["B"]}}""",
            pg => pg.Gin(x => x.Labels, name: "ix"), "CREATE INDEX ix ON lots USING gin (\"Labels\");"),
        Replaced("a BRIN index with an included column", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"brin","Npgsql:IndexInclude":["B"]}}""",
            pg => pg.Brin(x => x.A, name: "ix"), "CREATE INDEX ix ON lots USING brin (\"A\");"),
        Replaced("an access method of an extension", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:IndexMethod":"bloom"}}""", pg => pg.BTree(x => x.A, name: "ix"), Plain),
        Replaced("a storage parameter of another method", """{"paths":["A"],"unique":false,"name":"ix","props":{"Npgsql:StorageParameter:fastupdate":true}}""", pg => pg.BTree(x => x.A, name: "ix"), Plain),
        Replaced("more collations than keys", """{"paths":["T"],"unique":false,"name":"ix","props":{"Npgsql:IndexCollation":["C","C"]}}""",
            pg => pg.BTree([pg.Key(x => x.T).Collate("C")], name: "ix"), "CREATE INDEX ix ON lots (\"T\" COLLATE \"C\");"),

        // ── An exclusion constraint ──
        new("a constraint of equality elements only",
            Holding("CustomExclusion:Constraints", """[{"name":"ex","parts":[{"path":"A","op":"="}]}]"""), "replace it with a unique index in the 5.x project and apply that migration.",
            Indexed("""{"paths":["A"],"unique":true,"name":"ex"}"""),
            m => Lots(m).DeclarePostgres(pg => [pg.Unique(x => x.A, name: "ex")])),
        new("a constraint of another access method",
            Holding("CustomExclusion:Constraints", """[{"name":"ex","method":"btree","parts":[{"path":"During","op":"&&"}]}]"""), "remove the constraint in the 5.x project and apply that migration; afterwards keep it by hand-written SQL.",
            m => Lots(m), m => Lots(m)),
        new("an operator of another schema",
            Holding("CustomExclusion:Constraints", """[{"name":"ex","parts":[{"path":"During","op":"OPERATOR(ext.&&)"}]}]"""),
            "remove the constraint in the 5.x project and apply that migration; declare it afterwards by the operator's characters if the search path finds it, or keep it by hand-written SQL.",
            m => Lots(m), m => Lots(m).DeclarePostgres(pg => [pg.Exclusion(pg.WithUncheckedOperator(x => x.During, "&&"), name: "ex")]),
            "ALTER TABLE lots ADD CONSTRAINT ex EXCLUDE USING gist (\"During\" WITH &&);"),
        new("binary data of a document in a constraint's filter",
            Holding("CustomExclusion:Constraints", """[{"name":"ex","filter":"{Content.Digest} IS NOT NULL","parts":[{"path":"During","op":"&&"}]}]"""),
            "remove the constraint in the 5.x project and apply that migration; declare it afterwards, with the condition written as SQL if the text is what is meant.",
            m => Lots(m),
            m => Lots(m).DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => Sql.Raw<bool>("(\"Content\" ->> 'Digest') IS NOT NULL"), name: "ex")]),
            "ALTER TABLE lots ADD CONSTRAINT ex EXCLUDE USING gist (\"During\" WITH &&) WHERE ((\"Content\" ->> 'Digest') IS NOT NULL);"),
        new("a constraint on a member of a document before 5.4.0",
            Holding("CustomExclusion:Constraints", """[{"name":"ex","parts":[{"path":"Content.Title","op":"="},{"path":"During","op":"&&"}]}]""", version: 1), MoveFirst,
            Holding("CustomExclusion:Constraints", """[{"name":"ex","parts":[{"path":"Content.Title","op":"="},{"path":"During","op":"&&"}]}]"""),
            m => Lots(m).DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.Content.Title).Overlaps(x => x.During), name: "ex")])),
        new("a constraint on a TPC root before 5.5.0",
            Tpc(Rents, typeof(Rent).FullName!, "CustomExclusion:Constraints", Units, version: 2), "update the project to EFCore.ComplexIndexes 5.6, add a migration, which creates the constraints in the derived types' tables, and apply it.",
            Tpc(Rents, typeof(Rent).FullName!, "CustomExclusion:Constraints", Units, version: 3),
            m => { Rents(m); m.Entity<Rent>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.UnitId).Overlaps(x => x.During), name: "ex_unit")]); }),

        // ── A temporal constraint ──
        new("a temporal constraint on an abstract TPC root, declared on the concrete type",
            Tpc(Leases, typeof(Lease).FullName!, "CustomTemporal:Constraints", Temporal, version: 3), DeclareOnTheConcreteTypes,
            Tpc(Leases, typeof(FlatLease).FullName!, "CustomTemporal:Constraints", Temporal, version: 3),
            m => { Leases(m); m.Entity<FlatLease>().AcknowledgeLegacyDrop("ak_unit"); },
            "ALTER TABLE flat_leases DROP CONSTRAINT ak_unit;"),
        new("a temporal constraint on a TPC root, taken out",
            Tpc(Rents, typeof(Rent).FullName!, "CustomTemporal:Constraints", Temporal, version: 3), "or take it out, then add a migration and apply it.",
            Rents, Rents),
    ];

    private const string Temporal = """[{"keys":["UnitId"],"period":"During","name":"ak_unit"}]""";
    private const string DeclareOnTheConcreteTypes = "declare each constraint on the concrete types instead";

    public static IEnumerable<object[]> Shapes => Rows.Select(row => new object[] { row.Shape });

    private static LegacyAdvice Row(string shape) => Rows.Single(row => row.Shape == shape);

    [TestMethod, DynamicData(nameof(Shapes))]
    public void The_advice_leads_to_a_migration(string shape) => Row(shape).Follow(Npgsql);

    /// <summary>
    /// Advice that cannot be followed, as a record: a root that is concrete has a table of its own
    /// and is one of the concrete types, so its constraint stays where it was refused. Taking it
    /// out, the other half of the sentence, is a row above.
    /// </summary>
    [TestMethod]
    public void A_temporal_constraint_on_a_concrete_TPC_root_declared_on_the_concrete_types_is_refused_again()
    {
        Action<ModelBuilder> onEach = m =>
        {
            Tpc(Rents, typeof(Rent).FullName!, "CustomTemporal:Constraints", Temporal, version: 3)(m);
            m.Entity<CarRent>().HasAnnotation("CustomTemporal:Constraints", Temporal);
        };
        using var now = Leaving.Context(Npgsql, Rents);

        var refusal = Leaving.Ask(now, Leaving.Written(Npgsql, onEach))[0].Refusal;

        Assert.IsNotNull(refusal, "The advice can be followed now: move it into the rows, and say so on #554.");
        StringAssert.Contains(refusal.Message, DeclareOnTheConcreteTypes);
        StringAssert.Contains(refusal.Message, "on Rent, a type of a TPC hierarchy with derived types");
    }

    /// <summary>
    /// Every place where a reader refuses something it can read has a row that follows its advice.
    /// The places are the source's own: a refusal that is added has none until somebody writes it.
    /// Left out are a stored form 5.x never wrote, which has no way off but the file (<c>…Unreadable</c>),
    /// and the operator classes, whose rows are <see cref="ComplexIndexes5xOperatorClassTests" />.
    /// </summary>
    [TestMethod]
    public void Every_refusal_of_the_readers_that_names_a_way_off_has_a_row()
    {
        const string readers = "src/CodoMetis.EFCore.SchemaKit.PostgreSQL/Legacy/Internal/";
        var said = Rows.Select(row => row.Refusal(Npgsql)).ToList();

        var indexes = RefusalSites.Of(readers + "ComplexIndexes5xIndexReader.cs", ("CannotSay", 0), ("Requires", 1));
        Assert.IsGreaterThanOrEqualTo(16, indexes.Count);
        var missing = indexes.Where(site => !said.Any(message => site.Text.All(text => message.Contains(text, StringComparison.Ordinal))))
            .Select(site => $"line {site.Line} of the index reader: {string.Join("…", site.Text)}").ToList();

        foreach (var message in Messages.Of(typeof(Internal.PgStrings)).Where(name => name.StartsWith("PgStrings.LegacyExclusion", StringComparison.Ordinal) || name.StartsWith("PgStrings.LegacyTemporal", StringComparison.Ordinal)))
            if (!message.EndsWith("Unreadable", StringComparison.Ordinal) && !said.Any(text => Messages.Says(message, text)))
                missing.Add(message);

        Assert.IsEmpty(missing, "Refusals whose advice nothing follows:\n" + string.Join("\n", missing));
    }

    /// <summary>
    /// The replay's one way out, a statement of one's own in the operation's place: the operation in
    /// a shape 5.x never wrote is refused, and the statement is applied as it is written.
    /// </summary>
    [TestMethod]
    public void An_operation_the_replay_refuses_is_replaced_by_the_statement()
    {
        const string statement = "CREATE INDEX ix ON lots (lower(\"T\"));";
        using var context = Leaving.Context(Npgsql, m => Lots(m));
        var generator = context.GetServiceOf<IMigrationsSqlGenerator>();
        var operation = new CreateIndexOperation { Name = "ix", Table = "lots", Columns = ["T"] };
        operation.AddAnnotation("CustomIndex:IndexParts", """[{"e":true}]""");

        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => generator.Generate([operation], model: null)).Message;
        StringAssert.Contains(refusal, "Replace the operation in the migration with migrationBuilder.Sql(…) of the statement the index is to be created by.");

        Assert.AreEqual(statement, generator.Generate([new SqlOperation { Sql = statement }], model: null).Single().CommandText.Trim());
    }
}
