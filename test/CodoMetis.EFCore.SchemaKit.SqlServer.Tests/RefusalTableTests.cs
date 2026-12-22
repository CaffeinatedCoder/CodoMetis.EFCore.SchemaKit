using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Legacy5xSqlServer.Leaving;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

public sealed class Folder
{
    public int Id { get; set; }
    public int A { get; set; }
    public int? B { get; set; }
    public string? T { get; set; }
    public string? Long { get; set; }
    public FolderContent Content { get; set; } = new();
}

public sealed class FolderContent
{
    public int No { get; set; }
}

/// <summary>
/// Everything the package refuses of the context's own model, in a snapshot, and what the published
/// 5.6.0 scaffolded and a declaration here is refused for (#545): a project that holds the shape
/// scaffolds the migration that takes it out, and the one the message asks for, or the row says
/// that it cannot, and which issue that is. The kernel's own messages have their table in the
/// kernel's tests; what they refuse on SQL Server alone is here.
/// </summary>
[TestClass]
public sealed class RefusalTableTests
{
    private static void SqlServer(DbContextOptionsBuilder<ModelOf> options) => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit());

    private static void Folders(ModelBuilder modelBuilder) => modelBuilder.Entity<Folder>(e =>
    {
        e.ToTable("folders");
        e.Property(x => x.T).HasMaxLength(40);
        e.ComplexProperty(x => x.Content, c => c.ToJson());
    });

    private static void Sparse(ModelBuilder modelBuilder) => modelBuilder.Entity<Folder>().Property(x => x.T).IsRequired(false).IsSparse();

    private static Action<ModelBuilder> Typed(string storeType) => m => m.Entity<Folder>().Property(x => x.Long).HasColumnType(storeType);

    private static void NonclusteredKey(ModelBuilder modelBuilder) => modelBuilder.Entity<Folder>().HasKey(x => x.Id).IsClustered(false);

    private static Action<ModelBuilder> Both(Action<ModelBuilder> tables, Action<ModelBuilder> declare) => modelBuilder => { tables(modelBuilder); declare(modelBuilder); };

    private static Action<ModelBuilder> Declared(params ISqlServerObject[] declared) => Both(Folders, m => m.Entity<Folder>().DeclareSqlServerUnchecked(declared));

    private static SqlServerIndex.Nonclustered On(string path) => new([new SqlServerKey(path)]) { Name = "ix" };

    private static Action<ModelBuilder> ByHand(string where) => Declared(On("A") with { Where = new Predicate(SqlTemplate.Raw(where)) });

    /// <summary>The snapshot 5.6.0 wrote (<c>ScaffoldedLeaving</c>), with what it holds for one entity type alone.</summary>
    private static Refusal From5x<TNote>(string message, string shape, (string, string)? kept) where TNote : Note => new(message, $"5.x, {shape}")
    {
        Snapshot = () => LegacyFixture.LeavingSnapshot(typeof(TNote).Name),
        Refused = LeavingTables.Build,
        Without = LeavingTables.Build,
        Corrected = Both(LeavingTables.Build, m => m.Entity<TNote>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.DepotId, where: x => x.DepotId > 1, name: "ix")])),
        Kept = kept,
    };

    // Every question is refused: the snapshot is not read at all.
    private const string Unread = "without: Up, Down, Remove; corrected: Up, Down, Remove";

    // The snapshot is read and its object dropped, and the statement that creates it again is refused.
    private const string WayBack = "without: Down; corrected: Down";

    private static readonly Refusal[] Rows =
    [
        new("SqlServerStrings.NoIndexOnAMember", "a member of a document as a key")
        {
            Refused = Declared(On("Content.No")), Without = Folders, Corrected = Declared(On("A")),
            Kept = (Unread, "#545: the dialect refuses it, where the contributor's Check would find it"),
        },
        new("SK3001", "a second clustered index")
        {
            Refused = Declared(new SqlServerIndex.Clustered([new SqlServerKey("A")]) { Name = "cx" }), Without = Folders, Corrected = Declared(On("A") with { Name = "cx" }),
        },
        new("SK3002", "a filter with an OR")
        {
            Refused = Both(Folders, m => m.Entity<Folder>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.A, where: x => x.B != 5, name: "ix")])),
            Without = Folders,
            Corrected = ByHand("[B] <> 5"),
        },
        new("SK3002", "a filter that tests a geography for null")
        {
            Refused = Both(Both(Folders, Typed("geography")), m => m.Entity<Folder>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.A, where: x => x.Long != null, name: "ix")])),
            Without = Both(Folders, Typed("geography")),
            Corrected = Both(Both(Folders, Typed("geography")), m => m.Entity<Folder>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.A, where: x => x.B == 1, name: "ix")])),
        },
        new("SK3003", "a key without a length")
        {
            Refused = Declared(On("Long")), Without = Folders, Corrected = Both(Declared(On("Long")), m => m.Entity<Folder>().Property(x => x.Long).HasMaxLength(100)),
        },
        new("SK3003", "a clustered index on a sparse column")
        {
            Refused = Both(Declared(new SqlServerIndex.Clustered([new SqlServerKey("T")]) { Name = "cx" }), Sparse), Without = Both(Folders, Sparse),
            Corrected = Both(Declared(On("T") with { Name = "cx" }), Sparse),
        },
        new("SK3007", "an ntext an index carries")
        {
            Refused = Both(Declared(On("A") with { Include = ["Long"] }), Typed("ntext")), Without = Both(Folders, Typed("ntext")),
            Corrected = Both(Declared(On("A") with { Include = ["Long"] }), Typed("nvarchar(max)")),
        },
        new("SK3008", "a compression beside a sparse column")
        {
            Refused = Both(Declared(On("A") with { Compression = Compression.Page }), Sparse), Without = Both(Folders, Sparse), Corrected = Both(Declared(On("A")), Sparse),
        },
        new("SK3008", "a clustered index built online beside an ntext")
        {
            Refused = Both(Declared(new SqlServerIndex.Clustered([new SqlServerKey("A")]) { Name = "cx", Online = true }), Both(Typed("ntext"), NonclusteredKey)),
            Without = Both(Folders, Both(Typed("ntext"), NonclusteredKey)),
            Corrected = Both(Declared(new SqlServerIndex.Clustered([new SqlServerKey("A")]) { Name = "cx" }), Both(Typed("ntext"), NonclusteredKey)),
            // How an index is built is no part of it: the correction is no migration.
        },

        // A statement as one constant, which is what creates an index with a filter.
        new("SqlServerStrings.ConstantBreaksALineInAQuote", "a filter by hand with a line break in a string")
        {
            Refused = ByHand("[T] <> N'a\nb'"), Without = Folders, Corrected = ByHand("[T] <> N'a b'"), Kept = (WayBack, "#540, row 9 of #545"),
        },
        new("SqlServerStrings.ConstantSeparatesABatch", "a filter by hand with a line that is GO")
        {
            Refused = ByHand("[A] > 1 /*\nGO\n*/ AND [A] < 9"), Without = Folders, Corrected = ByHand("[A] > 1 AND [A] < 9"), Kept = (WayBack, "#540, row 9 of #545"),
        },
        new("SqlServerStrings.ConstantContinuesALine", "a filter by hand with a backslash at a line's end")
        {
            Refused = ByHand("[A] > 1 /* \\\n */ AND [A] < 9"), Without = Folders, Corrected = ByHand("[A] > 1 AND [A] < 9"), Kept = (WayBack, "#540, row 9 of #545"),
        },
        new("SchemaKitStrings.DropIfExists", "a filter by hand with the words of a drop in a comment, which preview.6 scaffolded")
        {
            Refused = ByHand("[A] > 1 /* drop if exists */"), Without = Folders, Corrected = ByHand("[A] > 1"), Kept = (WayBack, "#545, row 8"),
        },
        new("SchemaKitStrings.IdentifierTooLong", "a name over 128")
        {
            Refused = Declared(On("A") with { Name = new string('n', 129) }), Without = Folders, Corrected = Declared(On("A")), Kept = (Unread, "#545, row 3"),
        },

        // What the published 5.6.0 scaffolded.
        From5x<BrokenString>("SqlServerStrings.ConstantBreaksALineInAQuote", "a filter with a line break in a string", (WayBack, "#540, row 9 of #545")),
        From5x<BatchLine>("SqlServerStrings.ConstantSeparatesABatch", "a filter with a line that is GO", (WayBack, "#540, row 9 of #545")),
        From5x<ContinuedLine>("SqlServerStrings.ConstantContinuesALine", "a filter with a backslash at a line's end", (WayBack, "#540, row 9 of #545")),
        From5x<WordsOfADrop>("SchemaKitStrings.DropIfExists", "a filter with the words of a drop in a comment", (WayBack, "#545, row 8")),

        // Left since #511, whose rule this row holds.
        From5x<Terminated>("SchemaKitStrings.StatementHasTerminator", "a filter that ends with a terminator", null),
    ];

    private static readonly RefusalTable Refusals = new(SqlServer, Rows);

    public static IEnumerable<object[]> Shapes => Refusals.Shapes;

    [TestMethod, DynamicData(nameof(Shapes))]
    public void The_own_model_is_refused(string shape) => Refusals.The_own_model_is_refused(shape);

    [TestMethod, DynamicData(nameof(Shapes))]
    public void Its_snapshot_can_be_left_or_the_row_says_why_not(string shape) => Refusals.Its_snapshot_can_be_left(shape);

    [TestMethod, DynamicData(nameof(Shapes))]
    public void Migrations_add_says_the_same(string shape) => Refusals.Migrations_add_says_the_same(shape);

    [TestMethod]
    public void Every_message_and_every_finding_of_the_package_has_a_row_or_a_reason() => Refusals.Accounts_for(typeof(SqlServerStrings), WithoutARow);

    /// <summary>
    /// Every message no row leaves the shape of, by the reason. A message about what a model says,
    /// met while a snapshot is read or written into a statement, belongs in <see cref="Rows" />.
    /// </summary>
    private static readonly (string Why, string[] Messages)[] WithoutARow =
    [
        ("Refused where a declaration is written, by a factory, a record's init or DeclareSqlServer. The reader of a snapshot builds the record too: a stored form " +
         "that fails there was edited by hand.",
        [
            "KeyTakesAProperty", "IncludeTakesAProperty", "IndexNeedsAKey", "IncludeNeedsAPath", "KeyTwice", "IncludedTwice", "KeyAlsoIncluded", "OutOfRange",
            "ReadThroughAnotherMember", "MadeOverAnInterfaceByAnotherPackage", "FilterTakesNoOr", "FilterComparesAColumn", "FilterComparesWithAValue",
            "FilterHasTheColumnFirst", "NotFinite",
        ]),
        ("A stored form that cannot be read: written by a newer version, or edited by hand. It stays an exception in every model (#545).", ["UnknownKind", "UnknownCompression"]),
        ("What a finding of the own model says of itself: SK3001, SK3002, SK3003, SK3007 and SK3008 have a row each, and SqlServerFilterTests, SqlServerIndexMigrationTests and " +
         "SqlServerKeyTypeTests have the snapshots of their other forms.",
        [
            "WhatAFilterTakes", "ByHand", "FilterReadsAComputedColumn", "FilterEndsEarly", "FilterHasAnOr", "FilterHasANot", "FilterHasACase", "FilterCastsAColumn",
            "FilterHasAColumnThere", "FilterHasSqlByHandThere", "FilterHasAValueFirst", "FilterHasSomethingElse", "FilterHasAValueOfMax",
            "SecondClusteredBesideTheKey", "SecondClusteredBesideAConstraint", "SecondClusteredBesideAnIndex", "WayOutOfAKeyThatSaysNothing", "WayOutOfAClusteredKey",
            "WayOutOfAClusteredConstraint", "WayOutOfAClusteredIndex", "WayOutOfTwoDeclared", "WayOutOfAKeyWithoutALength", "WayOutOfAKeyNoIndexCarries",
            "WayOutOfAnXmlKey", "WayOutOfASpatialKey", "WayOutOfASparseKey", "FilterReadsAClrType", "FilterComparesAType", "FilterByAnotherColumn", "AndTheKeyIsSparse",
            "WayOutOfACarriedLargeObject", "WayOutOfACompressionBesideASparseColumn", "WayOutOfAnOnlineBuildBesideALargeObject",
        ]),
        ("A stored form of 5.x's that 5.x never wrote, or that holds what no declaration here says: its way off starts on 5.x, and LegacyReaderAdviceTests " +
         "follows it to a migration (#524).", ["LegacyIndexUnreadable", "LegacyIndexCannotSay"]),
        ("A part of the message about a 5.x index.", ["RemoveOn5x", "MoveTo56First", "ComputedColumnInstead"]),
        ("A name the database defines, a collation or a filegroup: the package declares nothing that has one.", ["NameTooLong"]),
    ];
}
