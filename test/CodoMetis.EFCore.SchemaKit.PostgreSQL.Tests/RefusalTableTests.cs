using System.Collections.Immutable;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Legacy5x.Leaving;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;
using Booking5x = Legacy5x.Leaving.Booking;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public sealed class Folder
{
    public int Id { get; set; }
    public int A { get; set; }
    public string? T { get; set; }
    public NpgsqlRange<DateOnly> Open { get; set; }
    public FolderContent Content { get; set; } = new();
}

public sealed class FolderContent
{
    public DateOnly On { get; set; }
    public int No { get; set; }
    public FolderMood Mood { get; set; }
    public FolderCounts Counts { get; set; } = new();
}

/// <summary>Pairs that are in another order in each process.</summary>
public sealed class TaggedFolder
{
    public int Id { get; set; }
    public ImmutableDictionary<string, string> Tags { get; set; } = ImmutableDictionary<string, string>.Empty;
}

/// <summary>The same table with the pairs as they were filled in.</summary>
public sealed class FolderInOrder
{
    public int Id { get; set; }
    public Dictionary<string, string> Tags { get; set; } = [];
}

public enum FolderMood
{
    Calm,
    Busy,
}

public sealed class FolderCounts
{
    public int Null { get; set; }
}

/// <summary>
/// Everything the package refuses of the context's own model, in a snapshot, and what the published
/// 5.6.0 scaffolded and a declaration here is refused for (#545): a project that holds the shape
/// scaffolds the migration that takes it out, and the one the message asks for, or the row says
/// that it cannot, and which issue that is. The kernel's own messages have their table in the
/// kernel's tests; what they refuse of a 5.x snapshot is here.
/// </summary>
[TestClass]
public sealed class RefusalTableTests
{
    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static Action<ModelBuilder> Both(Action<ModelBuilder> tables, Action<ModelBuilder> declare) => modelBuilder => { tables(modelBuilder); declare(modelBuilder); };

    private static void Folders(ModelBuilder modelBuilder) => modelBuilder.Entity<Folder>().ToTable("folders")
        .ComplexProperty(x => x.Content, c => { c.ToJson(); c.ComplexProperty(x => x.Counts); });

    private static Action<ModelBuilder> Typed(string storeType) => m => m.Entity<Folder>().Property(x => x.T).HasColumnType(storeType);

    private static Action<ModelBuilder> Generated(bool? stored) => m => m.Entity<Folder>().Property(x => x.T).HasComputedColumnSql("upper('a')", stored);

    private static Action<ModelBuilder> Declared(params IPostgresObject[] declared) => Both(Folders, m => m.Entity<Folder>().DeclarePostgresUnchecked(declared));

    /// <summary>The table with its document in a column of 64 letters, and the guards' function.</summary>
    private static Action<ModelBuilder> LongDocument(Action<ModelBuilder>? declare) => modelBuilder =>
    {
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Folder>().ToTable("folders").ComplexProperty(x => x.Content, c => { c.ToJson(new string('d', 64)); c.ComplexProperty(x => x.Counts); });
        declare?.Invoke(modelBuilder);
    };

    private static Action<ModelBuilder> Papers(Action<EntityTypeBuilder<Paper>> declare) => m => { PaperContext.Columns(m, "jsonb"); declare(m.Entity<Paper>()); };

    private static readonly ImmutableDictionary<string, string> TagsOfAProcess = ImmutableDictionary<string, string>.Empty.Add("a", "1").Add("b", "2");

    private static readonly Dictionary<string, string> TagsInOrder = new() { ["a"] = "1", ["b"] = "2" };

    private static Action<ModelBuilder> Tagged(Action<EntityTypeBuilder<TaggedFolder>> declare) => m => declare(m.HasPostgresExtension("hstore").Entity<TaggedFolder>().ToTable("tagged"));

    private static Action<ModelBuilder> Satchels(Action<EntityTypeBuilder<Satchel>> declare) => m => { SatchelContext.Columns(m); declare(m.Entity<Satchel>()); };

    private static PgIndex.BTree On(BTreeKey key) => new([key]) { Name = "ix" };

    private static PgIndex.BTree On(string path) => On(new BTreeKey(new KeyTarget.Column(path)));

    // ── What 5.6.0 scaffolded ──

    /// <summary>The snapshot 5.6.0 wrote (<c>ScaffoldedLeaving</c>), with what it holds for one entity type alone.</summary>
    private static Func<Microsoft.EntityFrameworkCore.Metadata.IModel> Of5x<TEntity>() => () => LegacyFixture.LeavingSnapshot(typeof(TEntity).Name);

    // What goes with nothing of its name in its place is confirmed (#479), by the names 5.x's own script created it under.
    private static void Confirmed<TEntity>(ModelBuilder modelBuilder) where TEntity : class
        => modelBuilder.Entity<TEntity>().AcknowledgeLegacyDrop(LegacyFixture.LeavingNames(typeof(TEntity).Name));

    private static Refusal From5x<TEntity>(string message, string shape, Action<ModelBuilder> corrected) where TEntity : class => new(message, $"5.x, {shape}")
    {
        Snapshot = Of5x<TEntity>(),
        Refused = LeavingTables.Build,
        Without = Both(LeavingTables.Build, Confirmed<TEntity>),
        Corrected = Both(Both(LeavingTables.Build, corrected), Confirmed<TEntity>),
        Drops = LegacyFixture.LeavingNames(typeof(TEntity).Name),
    };

    // ── A name on a table with no declaration ──

    /// <summary>An index on one table, and a second table, whose names nothing of SchemaKit's writes.</summary>
    private static Action<ModelBuilder> Beside(Action<EntityTypeBuilder<Order>>? orders) => modelBuilder =>
    {
        modelBuilder.Entity<Memo>().ToTable("memos").DeclarePostgres(pg => [pg.BTree(x => x.Text, name: "ix_memo")]);
        if (orders is not null) orders(modelBuilder.Entity<Order>().ToTable("orders"));
    };

    private static void LongColumn(EntityTypeBuilder<Order> orders) => orders.Property(x => x.Label).HasColumnName(LeavingTables.LongInBytes);

    // The model that holds the name is not refused: only an operation on what has it is.
    private static Refusal OnATableWithoutADeclaration(string shape, Action<EntityTypeBuilder<Order>> was, Action<ModelBuilder> now)
        => new("SchemaKitStrings.IdentifierTooLong", $"a table with no declaration: {shape}")
        {
            Snapshot = () => Leaving.Written(Npgsql, Beside(was)), Refused = Beside(was), Corrected = now,
        };

    private static Refusal ArrayKey(string shape, string stored, Expression<Func<Satchel, string>> refused, Expression<Func<Satchel, string>> corrected) => new("PgStrings.JoinsAnArray", $"{shape}, from preview.7")
    {
        Snapshot = () => Leaving.Written(Npgsql, Satchels(m => m.DeclarePostgresUnchecked([On(new BTreeKey(new KeyTarget.Template(SqlTemplate.FromPlaceholders(stored))))]))),
        Refused = Satchels(m => m.DeclarePostgres(pg => [pg.BTree(refused, name: "ix")])),
        Without = Satchels(_ => { }),
        Corrected = Satchels(m => m.DeclarePostgres(pg => [pg.BTree(corrected, name: "ix")])),
        Drops = ["ix"],
    };

    private static readonly string LongName = new('n', 64);

    // The document's enum as one of PostgreSQL's, in the default schema or in one of its own.
    private static Action<DbContextOptionsBuilder<ModelOf>> WithTheEnum(string? schema)
        => options => options.UseNpgsql(Contexts.Offline, o => { o.UseSchemaKit(); o.MapEnum<FolderMood>("mood", schema); });

    internal static readonly Refusal[] Rows =
    [
        new("PgStrings.IncludeNeedsAColumn", "an included member of a document")
        {
            Refused = Declared(On("A") with { Include = ["Content.No"] }), Without = Folders, Corrected = Declared(On("A") with { Include = ["Content"] }),
            Also = ["SK4005"],
        },
        new("PgStrings.JsonMemberCastNotImmutable", "a date of a document as a key")
        {
            Refused = Declared(On("Content.On")), Without = Folders,
            Corrected = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.BTree(x => Sql.Raw<string>("\"Content\" ->> 'On'"), name: "ix")])),
            Also = ["SK4002"],
        },
        new("PgStrings.JsonMemberCastNotImmutable", "a date of a document in a constraint's condition")
        {
            Refused = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.Open), where: x => x.Content.On > new DateOnly(2026, 1, 1), name: "ex")])),
            Without = Folders,
            Corrected = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.Open), where: x => Sql.Raw<bool>("(\"Content\" ->> 'On') > '2026-01-01'"), name: "ex")])),
        },
        .. new (string? Schema, string Enum)[] { (null, "an enum of a document"), ("ext", "an enum with a schema, of a document,") }.SelectMany(named => new Refusal[]
        {
            new("PgStrings.JsonMemberCastNotImmutable", $"{named.Enum} as a key")
            {
                Provider = WithTheEnum(named.Schema), Refused = Declared(On("Content.Mood")), Without = Folders,
                Corrected = Both(Declared(On("Content.Mood")), m => m.Entity<Folder>().ComplexProperty(x => x.Content, c => c.Property(x => x.Mood).HasConversion<string>())),
            },
            new("PgStrings.JsonMemberCastNotImmutable", $"{named.Enum} in a condition")
            {
                Provider = WithTheEnum(named.Schema),
                Refused = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.BTree(x => x.A, where: x => x.Content.Mood == FolderMood.Busy, name: "ix")])),
                Without = Folders,
                Corrected = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.BTree(x => x.A, where: x => Sql.Raw<bool>("(\"Content\" ->> 'Mood') = 'busy'"), name: "ix")])),
            },
            new("PgStrings.JsonMemberCastNotImmutable", $"{named.Enum} in an element and in the condition of a constraint")
            {
                Provider = WithTheEnum(named.Schema),
                Refused = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.Content.Mood).Overlaps(x => x.Open), where: x => x.Content.Mood == FolderMood.Busy, name: "ex")])),
                Without = Folders,
            },
        }),
        new("PgStrings.JsonPathNameReadAsNull", "a member of a document named like null")
        {
            Refused = Declared(On("Content.Counts.Null")), Without = Folders,
            Corrected = Both(Declared(On("Content.Counts.Null")), m => m.Entity<Folder>().ComplexProperty(x => x.Content, c => c.ComplexProperty(x => x.Counts, n => n.Property(x => x.Null).HasJsonPropertyName("none")))),
            Also = ["SK4003"],
        },
        new("PgStrings.NameTooLong", "a collation over 63 bytes")
        {
            Refused = Declared(On(new BTreeKey(new KeyTarget.Column("T")) { Collation = LongName })), Without = Folders,
            Corrected = Declared(On(new BTreeKey(new KeyTarget.Column("T")) { Collation = "C" })),
        },
        new("PgStrings.NameTooLong", "an operator class over 63 bytes")
        {
            Refused = Declared(On(new BTreeKey(new KeyTarget.Column("T")) { OpClass = new BTreeOpClass(LongName) })), Without = Folders,
            Corrected = Declared(On(new BTreeKey(new KeyTarget.Column("T")) { OpClass = BTreeOpClass.TextPatternOps })),
        },
        new("PgStrings.OperatorClassNotForType", "an operator class of another type")
        {
            Refused = Declared(On(new BTreeKey(new KeyTarget.Column("A")) { OpClass = BTreeOpClass.TextPatternOps })), Without = Folders, Corrected = Declared(On("A")),
            Also = ["SK4004"],
        },
        new("SK4001", "a line break inside a string of a condition by hand")
        {
            Refused = Declared(On("A") with { Where = new Predicate(SqlTemplate.Raw("\"T\" <> N'a\nb'")) }), Without = Folders,
            Corrected = Declared(On("A") with { Where = new Predicate(SqlTemplate.Raw("\"T\" <> E'a\\nb'")) }),
        },
        new("SK4006", "a json as a key")
        {
            Refused = Both(Declared(On("T")), Typed("json")), Without = Both(Folders, Typed("json")), Corrected = Both(Declared(On("T")), Typed("jsonb")),
        },
        new("SK4006", "a citext compared by = in an exclusion constraint")
        {
            Refused = Both(Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.T).Overlaps(x => x.Open), name: "ex")])), Typed("citext")),
            Without = Both(Folders, Typed("citext")),
            Corrected = Both(Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.T!.ToLower()).Overlaps(x => x.Open), name: "ex")])), Typed("citext")),
        },
        new("SK4006", "a collation on a jsonb")
        {
            Refused = Both(Declared(On(new BTreeKey(new KeyTarget.Column("T")) { Collation = "C" })), Typed("jsonb")), Without = Both(Folders, Typed("jsonb")),
            Corrected = Both(Declared(On("T")), Typed("jsonb")),
        },
        new("SK4007", "an index over a virtual column")
        {
            Refused = Both(Declared(On("T")), Generated(stored: null)), Without = Both(Folders, Generated(stored: null)), Corrected = Both(Declared(On("T")), Generated(stored: true)),
            Provider = options => options.UseNpgsql(Contexts.Offline, o => { o.UseSchemaKit(); o.SetPostgresVersion(18, 0); }),
        },
        new("SchemaKitStrings.DependsOnAnUndeclaredObject", "a guard whose function is not declared")
        {
            Refused = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.DeleteGuard("rc")])), Without = Folders,
            Corrected = Both(m => m.DeclarePostgres(pg => [pg.RowConstraintFunction()]), Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.DeleteGuard("rc")]))),
            Kept = ("corrected: Up, Down", "decided with #384: an object that stays over one that is created is two migrations"),
            Also = ["SchemaKitStrings.StaysWhileWhatItNeedsDoesNot"],
        },

        // A lambda is refused when its model is finalized, and a snapshot holds its SQL: as 11.0.0-preview.7 wrote it (#688).
        new("SchemaKitStrings.JoinedAsNoText", "a condition over two jsonb joined, from preview.7")
        {
            Snapshot = () => Leaving.Written(Npgsql, Papers(m => m.DeclarePostgresUnchecked(
                [new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = "ix", Where = new Predicate(SqlTemplate.FromPlaceholders("(({Doc} || {Other}) || {Code}) = 'a'")) }]))),
            Refused = Papers(m => m.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Doc + x.Other + x.Code == "a", name: "ix")])),
            Without = Papers(_ => { }),
            Corrected = Papers(m => m.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => Sql.Raw<string>("{Doc}::text") + Sql.Raw<string>("{Other}::text") + x.Code == "a", name: "ix")])),
        },

        // A key whose ?? ends at a value (#662), as the published 11.0.0-preview.7 stored it and created the index.
        new("SchemaKitStrings.KeyReadsNothing", "a text in front of a ?? as a key, from preview.7")
        {
            Snapshot = () => Leaving.Written(Npgsql, Declared(On(new BTreeKey(new KeyTarget.Template(SqlTemplate.FromPlaceholders("coalesce('s', {T})")))))),
            Refused = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.BTree(x => "s" ?? x.T, name: "ix")])),
            Without = Folders,
            Corrected = Both(Folders, m => m.Entity<Folder>().DeclarePostgres(pg => [pg.BTree(x => x.T ?? "s", name: "ix")])),
            Drops = ["ix"],
        },

        // A key that joins an array (#756), as the published 11.0.0-preview.7 stored it: one it created, one that was silently an array
        // no query has (#746), and one the server rejected, which a snapshot holds all the same.
        ArrayKey("a key that joins a text and an array", "({Code} || {Tags})", x => x.Code + x.Tags, x => Sql.Unchecked(x.Code + x.Tags)),
        ArrayKey("a key that joins an array to a byte[] and a text", "(({Data} || {Code}) || {Tags})", x => x.Data + x.Code + x.Tags, x => Sql.Raw<string>("{Data}::text || {Code} || {Tags}")),
        ArrayKey("a key that joins an array to a byte[] and a jsonb", "(({Data} || {Doc}) || {Tags})", x => x.Data + x.Doc + x.Tags, x => Sql.Raw<string>("{Data}::text || {Doc}::text || {Tags}")),

        // And a member of a document that states json (#693). The template is written by hand as this package had it before the
        // refusal: no published snapshot of the fixtures holds one.
        new("SchemaKitStrings.MembersJoinedAsJson", "a condition over a member stated json joined, as it was written before")
        {
            Snapshot = () => Leaving.Written(Npgsql, Satchels(m => m.DeclarePostgresUnchecked(
                [new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = "ix", Where = new Predicate(SqlTemplate.FromPlaceholders("({Code} || {Papers.J}) = 'a'")) }]))),
            Refused = Satchels(m => m.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Code + x.Papers.J == "a", name: "ix")])),
            Without = Satchels(_ => { }),
            Corrected = Satchels(m => m.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Code + Sql.Raw<string>("{Papers} ->> 'J'") == "a", name: "ix")])),
        },

        // A value whose text is another in each process (#771): the snapshot holds the text of the one it was written in, as 11.0.0-preview.7 wrote it.
        new("SchemaKitStrings.NoOrderThatLasts", "a condition over an ImmutableDictionary, from preview.7")
        {
            Snapshot = () => Leaving.Written(Npgsql, Tagged(m => m.DeclarePostgresUnchecked(
                [new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = "ix", Where = new Predicate(SqlTemplate.FromPlaceholders("{Tags} = HSTORE '\"b\"=>\"2\",\"a\"=>\"1\"'")) }]))),
            Refused = Tagged(m => m.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => Sql.Unchecked(x.Tags == TagsOfAProcess), name: "ix")])),
            Without = Tagged(_ => { }),
            Corrected = m => m.HasPostgresExtension("hstore").Entity<FolderInOrder>().ToTable("tagged")
                .DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Tags == TagsInOrder, name: "ix")]),
            Drops = ["ix"],
        },

        // Names, which the dialect measures wherever it is handed one.
        new("SchemaKitStrings.IdentifierTooLong", "a guard's name over 63 bytes")
        {
            Refused = Both(Both(Folders, m => m.DeclarePostgres(pg => [pg.RowConstraintFunction()])), m => m.Entity<Folder>().DeclarePostgres(pg => [pg.DeleteGuard(LongName)])),
            Without = Both(Folders, m => m.DeclarePostgres(pg => [pg.RowConstraintFunction()])),
            Corrected = Both(Both(Folders, m => m.DeclarePostgres(pg => [pg.RowConstraintFunction()])), m => m.Entity<Folder>().DeclarePostgres(pg => [pg.DeleteGuard("rc")])),
        },
        new("SchemaKitStrings.IdentifierTooLong", "a guard that reads a member of a document whose column's name is over 63 bytes")
        {
            Refused = LongDocument(m => m.Entity<Folder>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: x => x.Content.No > 1)])),
            Without = LongDocument(null),
            Corrected = LongDocument(m => m.Entity<Folder>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: x => x.A > 1)])),
        },
        new("SchemaKitStrings.IdentifierTooLong", "a model that states a shorter limit than the name its snapshot holds")
        {
            Snapshot = () => Leaving.Written(Npgsql, Declared(On("A") with { Name = "ix_folders_by_what_they_are_about" })),
            Refused = Folders,
            Without = Both(m => m.Model.SetMaxIdentifierLength(30), Folders),
            Corrected = Both(m => m.Model.SetMaxIdentifierLength(30), Declared(On("A"))),
        },
        new("SchemaKitStrings.IdentifierTooLong", "the copy of a stated name in a derived type's table")
        {
            Refused = Both(LeavingTables.Build, m => m.Entity<Crate>().DeclarePostgres(pg => [pg.BTree(x => x.DepotId, name: "ix_crates_by_depot_for_the_inventory")])),
            Without = LeavingTables.Build,
            Corrected = Both(LeavingTables.Build, m => m.Entity<Crate>().DeclarePostgres(pg => [pg.BTree(x => x.DepotId, name: "ix_crates")])),
        },
        OnATableWithoutADeclaration("a column of 66 bytes is renamed", LongColumn, Beside(o => o.Property(x => x.Label).HasColumnName("label"))),
        OnATableWithoutADeclaration("a column of 66 bytes is dropped", LongColumn, Beside(o => o.Ignore(x => x.Label))),
        OnATableWithoutADeclaration("a column of 66 bytes is altered", LongColumn, Beside(o => { LongColumn(o); o.Property(x => x.Label).HasMaxLength(20); })),
        OnATableWithoutADeclaration("one with a name of 66 bytes is dropped", o => o.ToTable(LeavingTables.LongInBytes), Beside(null)),

        // What the published 5.6.0 scaffolded.
        From5x<Crate>("SchemaKitStrings.IdentifierTooLong", "indexes on a TPC root whose copies have shortened names",
            m => m.Entity<Crate>().DeclarePostgres(pg => [pg.BTree(x => x.DepotId, name: "ix_crates")])),
        From5x<Rental>("SchemaKitStrings.IdentifierTooLong", "a constraint on a TPC root whose copy has a shortened name",
            m => m.Entity<Rental>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.UnitId).Overlaps(x => x.During), name: "ex")])),
        From5x<Pallet>("SchemaKitStrings.IdentifierTooLong", "an index on an abstract TPC root with one table below it",
            m => m.Entity<Pallet>().DeclarePostgres(pg => [pg.BTree(x => x.DepotId, name: "ix_pallets")])),
        From5x<Loan>("SchemaKitStrings.IdentifierTooLong", "a constraint on an abstract TPC root with one table below it",
            m => m.Entity<Loan>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.UnitId).Overlaps(x => x.During), name: "ex")])),
        From5x<Reading>("SchemaKitStrings.IdentifierTooLong", "a short name on a column of 66 bytes",
            m =>
            {
                m.Entity<Reading>().Property(x => x.State).HasColumnName("state");
                m.Entity<Reading>().DeclarePostgres(pg => [pg.BTree(x => x.State, name: "ix_reading_state")]);
            }),
        From5x<Order>("SchemaKitStrings.StatementHasTerminator", "a filter that ends with a terminator",
            m => m.Entity<Order>().DeclarePostgres(pg => [pg.BTree(x => x.DepotId, where: x => x.Label == null, name: "ix_order_open")])),
        From5x<Parcel>("SchemaKitStrings.HandWrittenSqlOnASplitEntity", "the key of a split entity with a filter by hand",
            m => m.Entity<Parcel>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Id > 5, name: "ix_parcel")])),
        From5x<Sheet>("PgStrings.JsonPathNameReadAsNull", "a member of a document named Null",
            m => m.Entity<Sheet>().DeclarePostgres(pg => [pg.BTree(x => x.Content.Rank, name: "ix_sheet_rank")])),
        From5x<Booking5x>("SchemaKitStrings.NotAnOperator", "an operator with its schema",
            m => m.Entity<Booking5x>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), name: "ex_booking")])),
        From5x<Slot>("SchemaKitStrings.NotAnOperator", "an operator with a blank in front of it",
            m => m.Entity<Slot>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), name: "ex_slot")])),
        From5x<Memo>("PgStrings.NameTooLong", "a collation of 64 letters",
            m => m.Entity<Memo>().DeclarePostgres(pg => [pg.BTree(x => x.Text, name: "ix_memo_text")])),
    ];

    private static readonly RefusalTable Refusals = new(Npgsql, Rows);

    public static IEnumerable<object[]> Shapes => Refusals.Shapes;

    internal static IEnumerable<RefusedModel> RefusedModels => Refusals.RefusedModels;

    [TestMethod, DynamicData(nameof(Shapes))]
    public void The_own_model_is_refused(string shape) => Refusals.The_own_model_is_refused(shape);

    [TestMethod, DynamicData(nameof(Shapes))]
    public void Its_snapshot_can_be_left_or_the_row_says_why_not(string shape) => Refusals.Its_snapshot_can_be_left(shape);

    [TestMethod, DynamicData(nameof(Shapes))]
    public void The_model_it_asks_for_is_a_migration(string shape) => Refusals.The_model_it_asks_for_is_a_migration(shape);

    [TestMethod, DynamicData(nameof(Shapes))]
    public void Migrations_add_says_the_same(string shape) => Refusals.Migrations_add_says_the_same(shape);

    [TestMethod]
    public void Every_message_and_every_finding_of_the_package_has_a_row_or_a_reason() => Refusals.Accounts_for(typeof(PgStrings), WithoutARow);

    /// <summary>
    /// Every message no row leaves the shape of, by the reason. A message about what a model says,
    /// met while a snapshot is read or written into a statement, belongs in <see cref="Rows" />.
    /// </summary>
    private static readonly (string Why, string[] Messages)[] WithoutARow =
    [
        ("Refused where a declaration is written, by a factory, a record's init or DeclarePostgres. The reader of a snapshot builds the record too: a stored form " +
         "that fails there was edited by hand.",
        [
            "ExclusionOfEqualityOnly", "OperatorNeedsCharacters", "UncheckedEquality", "IndexNeedsAKey", "IncludeNeedsAPath", "IncludeTakesAProperty",
            "ReadThroughAnotherMember", "MadeOverAnInterfaceByAnotherPackage", "CollationNeedsAName", "OperatorClassNeedsAName", "SchemaNeedsAName",
            "CollationSchemaWithoutACollation", "OutOfRange", "EmptySchema", "GuardNeedsAName",
        ]),
        ("Refused while a lambda is bound, which the context's own model has alone: a snapshot holds the condition as text (CutValueTests, NumericLiteralTests and TimeOfDayLiteralTests).",
            ["NoTimeOfDay", "TimeOfAnotherDay", "ColumnCuts", "NoAmountOfMoney", "EqualByTheirArea", "EqualByTheNumberOfPoints", "NoNumeric", "CutByNumeric", "TwoNumbers", "OrderOfTheLabels"]),
        ("The same of two columns: a snapshot that holds the text is read both ways (ComparedMomentsTests).", ["ReadInTheSessionsTimeZone", "MidnightInTheSessionsTimeZone", "MidnightInUtc", "WayOutOfTheSessionsTimeZone"]),
        ("A stored form that cannot be read: written by a newer version, or edited by hand. It stays an exception in every model (#545).",
        [
            "ElementNeedsOneTarget", "KeyNeedsOneTarget", "StoredSchemaWithoutAName", "UnknownBuffering", "UnknownNullOrder", "UnknownKind", "UnknownDeferral",
            "StoredGuardWithoutAName", "RowConstraintFunctionNamed", "RowConstraintFunctionSignature",
        ]),
        ("A stored form of 5.x's that 5.x never wrote, or that holds what no declaration here says: its way off starts on 5.x, and LegacyReaderAdviceTests " +
         "and ComplexIndexes5xOperatorClassTests follow it to a migration (#524).",
        [
            "LegacyIndexUnreadable", "LegacyIndexCannotSay", "LegacyExclusionUnreadable", "LegacyExclusionOfEqualityOnly", "LegacyExclusionMethod",
            "LegacyExclusionOperator", "LegacyExclusionFilterMemberAsText", "LegacyExclusionMemberBeforeQueries", "LegacyExclusionOnTpcRootBeforeCopies", "LegacyTemporalUnreadable",
            "LegacyTemporalOnTpcRootBeforeCopies",
        ]),
        ("A part of another message.",
        [
            "LineBreakInAQuote", "CharacterInAQuote", "WayOutOfAKeyWithoutAClass", "WayOutOfAnElement", "WayOutOfACollation", "WayOutOfAVirtualColumn",
            "WayOutOfAMemberThatIsCast", "WayOutOfANameReadAsNull", "WayOutOfAnIncludedMember", "WayOutOfAnOperatorClass", "MoveTo56First", "LegacyClassWayOff", "LegacyClassByItsName", "LegacyClassWithParameters", "LegacyClassIsAnOrder",
            "LegacyClassShortened", "DeclaresTheRowConstraintFunction",
        ]),
        ("The verifier, which reads a database and refuses no migration.",
        [
            "CatalogNotReadable", "TableGoneWhileVerifying", "ShadowMadeNothing", "ShadowForbidden", "ShadowRefused", "StorageParameterNotRead",
        ]),
        ("The way a migration is applied, which the generator is told and no diff asks.", ["NotInAnIdempotentScript"]),
        ("A dialect other than the package's, which answers a member of a document in a form the guard does not know, or no default schema: " +
         "the package's own does neither (PgDeleteGuardTests has every form it writes).", ["GuardCannotReadTheMember", "NoSchemaForTheFunction"]),
    ];
}
