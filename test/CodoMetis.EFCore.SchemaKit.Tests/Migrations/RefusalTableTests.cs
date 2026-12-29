using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>Whose names are in another order than its values once <c>MapEnum</c> has sorted them (#720).</summary>
public enum Mood
{
    Calm,
    Angry,

    /// <summary>A value a <c>smallint</c> has no room for (#766).</summary>
    Wild = 65536,
}

public readonly record struct Code(string Value)
{
    public static string Text(Code code) => code.Value;
}

public readonly record struct Rate(decimal Value);

public sealed class Site
{
    public int City { get; set; }
}

public sealed class Papers
{
    public int Rank { get; set; }
    public long Count { get; set; }
    public string Title { get; set; } = "";
    public List<Page> Pages { get; set; } = [];
}

public sealed class Page
{
    public int No { get; set; }
}

/// <summary>A row with a property for each way a path goes wrong.</summary>
public sealed class Wide
{
    public int Id { get; set; }
    public int A { get; set; }
    public string? T { get; set; }
    public Code Made { get; set; }
    public Rate Halved { get; set; }
    public NpgsqlRange<DateOnly> Period { get; set; }
    public Site Site { get; set; } = new();
    public Papers Papers { get; set; } = new();
}

/// <summary>The same for a provider without a package, with nothing of PostgreSQL's in it.</summary>
public sealed class Sheet
{
    public int Id { get; set; }
    public int A { get; set; }
    public int B { get; set; }
    public Papers Papers { get; set; } = new();
}

public class Crate
{
    public int Id { get; set; }
    public int DepotId { get; set; }
}

public sealed class SealedCrate : Crate
{
    public int SealNo { get; set; }
}

/// <summary>
/// Everything the kernel refuses of the context's own model, in a snapshot (#545): a project that
/// holds the shape scaffolds the migration that takes it out, and the one the message asks for, or
/// the row says that it cannot, and which issue that is. Beside it every message of the kernel's
/// has a row or a reason, so a refusal added without either fails.
/// </summary>
[TestClass]
public sealed class RefusalTableTests
{
    internal static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => NpgsqlOn(options, "Host=127.0.0.1;Port=1;Database=nowhere");

    internal static void NpgsqlOn(DbContextOptionsBuilder<ModelOf> options, string connection)
    {
        options.UseNpgsql(connection, o => o.UseSchemaKit());
        ServicesExtension.Add(options, "refusals", Samples);
    }

    /// <summary>A provider without a SchemaKit package: the kernel's own dialect.</summary>
    private static void KernelAlone(DbContextOptionsBuilder<ModelOf> options)
        => ServicesExtension.Add(options.UseSqlServer("Server=localhost;Database=nowhere;TrustServerCertificate=True").UseSchemaKit(), "refusals+kernel", Samples);

    private static void Samples(IServiceCollection services) => services
        .AddSchemaContributor<TestGuardContributor>().AddSchemaContributor<LooseGuardContributor>().AddSchemaContributor<TestDomainContributor>()
        .AddSchemaContributor<TestRoutineContributor>().AddSchemaContributor<TestTypeContributor>().AddSchemaContributor<TestReportContributor>().AddSchemaContributor<TestModelObjectContributor>()
        .AddLegacyDeclarationReader<OldGuardReader>();

    internal static void Table(ModelBuilder modelBuilder) => modelBuilder.Entity<Wide>(e =>
    {
        e.ToTable("wide");
        e.Property(x => x.Made).HasConversion(code => Code.Text(code), text => new Code(text));
        e.Property(x => x.Halved).HasConversion(rate => (int)rate.Value, whole => new Rate(whole));
        e.ComplexProperty(x => x.Site);
        e.ComplexProperty(x => x.Papers, p => { p.ToJson(); p.ComplexCollection(x => x.Pages); });
    });

    private static void Counted(ModelBuilder modelBuilder, string type) => modelBuilder.Entity<Wide>().ComplexProperty(x => x.Papers, p => p.Property(x => x.Count).HasColumnType(type));

    private static void Hyphened(ModelBuilder modelBuilder) => modelBuilder.Entity<Wide>().ComplexProperty(x => x.Papers, p => p.Property(x => x.Rank).HasColumnType("my-rank"));

    private static void Sheets(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Sheet>().ToTable("sheets").ComplexProperty(x => x.Papers, p => { p.ToJson(); p.ComplexCollection(x => x.Pages); });

    private static Action<ModelBuilder> Loose(params LooseGuard[] declared) => Both(Sheets, m => m.Entity<Sheet>().Metadata.Declare(declared));

    private static void Split(ModelBuilder modelBuilder)
    {
        Table(modelBuilder);
        modelBuilder.Entity<Wide>().SplitToTable("more", t => t.Property(x => x.T));
    }

    /// <summary>Split still, with both of the properties the declaration reads in the second table.</summary>
    private static void SplitTogether(ModelBuilder modelBuilder)
    {
        Table(modelBuilder);
        modelBuilder.Entity<Wide>().SplitToTable("more", t => { t.Property(x => x.T); t.Property(x => x.A); });
    }

    private static void SharedCrates(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Crate>().ToTable("crates");
        modelBuilder.Entity<SealedCrate>();
    }

    private static void CratesInTwoTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Crate>().UseTptMappingStrategy().ToTable("crates");
        modelBuilder.Entity<SealedCrate>().ToTable("sealed");
    }

    private static Action<ModelBuilder> Both(Action<ModelBuilder> tables, Action<ModelBuilder> declare) => modelBuilder => { tables(modelBuilder); declare(modelBuilder); };

    private static PgIndex.BTree On(string path) => new([new BTreeKey(new KeyTarget.Column(path))]) { Name = "ix" };

    private static PgIndex.BTree ByHand(string where) => On("A") with { Where = new Predicate(SqlTemplate.Raw(where)) };

    private static Action<ModelBuilder> Wide(params IPostgresObject[] declared) => Both(Table, m => m.Entity<Wide>().DeclarePostgresUnchecked(declared));

    /// <summary>An index over a path no lambda says, as a record carries it, and the one the message asks for.</summary>
    private static Refusal Path(string message, string shape, string path, string corrected, bool readInASnapshot = false, string? says = null) => new($"SchemaKitStrings.{message}", shape)
    {
        Says = says,
        Refused = Wide(On(path)),
        Without = Table,
        Corrected = Wide(On(corrected)),
        Kept = readInASnapshot ? null : (Unread, NeverScaffolded),
    };

    private static Action<ModelBuilder> OfTheModel(params ISchemaObject[] declared) => Both(Table, m =>
    {
        m.Model.Declare(declared.OfType<TestRoutine>().ToList());
        m.Model.Declare(declared.OfType<TestType>().ToList());
        m.Model.Declare(declared.OfType<TestReport>().ToList());
        m.Model.Declare(declared.OfType<TestDomain>().ToList());
    });

    // Every question is refused: the snapshot is not read at all.
    private const string Unread = "without: Up, Down, Remove; corrected: Up, Down, Remove";

    // The snapshot is read and its object dropped, and the statement that creates it again is refused.
    private const string WayBack = "without: Down; corrected: Down";

    // No version of SchemaKit scaffolds the shape, whose own model was always refused for it, and
    // the published 5.6.0 refused it too or wrote a statement no server takes. What 5.6.0 did build,
    // or passed over, is read: the rows of the PostgreSQL package's table have it from 5.x's format.
    private const string NeverScaffolded = "#545: a path or a mapping no version ever built an object for";

    internal static readonly Refusal[] Rows =
    [
        // ── What a dialect says of a name, an operator and a type ──
        new("SchemaKitStrings.IdentifierTooLong", "a name over the server's limit")
        {
            Says = "Give the object a shorter name.",
            Refused = Wide(On("A") with { Name = new string('n', 70) }), Without = Table, Corrected = Wide(On("A") with { Name = new string('n', 63) }),
            Also = ["SK1010"],
        },
        new("SchemaKitStrings.NotAnOperator", "an operator with its schema")
        {
            Refused = Wide(new PgExclusion.SpGist(new ExclusionElement(new KeyTarget.Column("Period"), new ExclusionOperator("OPERATOR(pg_catalog.&&)"))) { Name = "ex" }),
            Without = Table,
            Corrected = Wide(new PgExclusion.SpGist(new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps)) { Name = "ex" }),
            Kept = (Unread, "#545: the grammar of an operator, which guards what reaches a statement undelimited; the reader of 5.x's makes its text one first"),
        },
        new("SchemaKitStrings.NoJsonMembers", "a member of a document on a provider without a package")
        {
            Refused = Loose(new LooseGuard("Papers.Rank") { Name = "lx" }), Without = Sheets, Corrected = Loose(new LooseGuard("A") { Name = "lx" }),
            Provider = KernelAlone,
            Kept = (Unread, "#545: a provider without a package, whose snapshot another provider's model left"),
        },

        new("SchemaKitStrings.JsonMemberTypeNotKept", "a member of a document that is stored as another type, of which the snapshot keeps a part")
        {
            Says = "State the type on the member, HasColumnType(\"numeric(20,0)\").",
            Refused = Both(Table, m => { Counted(m, "numeric"); m.Entity<Wide>().DeclarePostgresUnchecked([On("Papers.Count")]); }), Without = Both(Table, m => Counted(m, "numeric")), Also = ["SK1011"],
            Corrected = Both(Table, m => { Counted(m, "numeric(20,0)"); m.Entity<Wide>().DeclarePostgresUnchecked([On("Papers.Count")]); }),
        },
        new("SchemaKitStrings.NotAStoreType", "a member of a document whose type is a name that has to be delimited and is not")
        {
            Says = "Write the expression that needs it as SQL by hand.",
            Refused = Both(Table, m => { Hyphened(m); m.Entity<Wide>().DeclarePostgresUnchecked([On("Papers.Rank")]); }), Without = Both(Table, Hyphened),
            Corrected = Both(Table, m => { Hyphened(m); m.Entity<Wide>().DeclarePostgres(pg => [pg.BTree(x => CodoMetis.EFCore.SchemaKit.Sql.Raw<string>("{Papers} ->> 'Rank'"), name: "ix")]); }),
            Kept = (Unread, "#545: the form of a type, which guards what reaches a statement undelimited; no server reads this one"),
        },

        // ── What a statement is held to ──
        // One at the end of a condition is left out of the statement (#546), so what is left of it is refused alone.
        new("SchemaKitStrings.StatementHasTerminator", "a condition by hand that is a terminator and nothing else")
        {
            Says = "remove it from the text",
            Refused = Wide(ByHand(";")), Without = Table, Corrected = Wide(On("A")),
            Kept = (WayBack, "#546: it is no condition, and a server refuses the statement with it, so no database holds one"),
        },

        // ── A path ──
        Path("NotAPropertyPath", "a path that is none", "A-B", "A"),
        Path("PathNotFound", "a path to a property that is gone", "Gone", "A"),
        Path("PathEndsOnComplexProperty", "a path to several columns", "Site", "Site.City", says: "Name one of its properties."),
        Path("PathPastScalar", "a member of a property without a converter", "T.Length", "T", readInASnapshot: true),
        Path("PathPastConverterWithoutMember", "a member of a property whose converter names none", "Made.Value", "Made", readInASnapshot: true, says: "name the property and not its member"),
        Path("PathPastConvertedMember", "a member its converter changes", "Halved.Value", "Halved", readInASnapshot: true, says: "Name the property and not its member"),
        Path("PathThroughCollection", "a member of a collection's element", "Papers.Pages.No", "Papers.Pages", readInASnapshot: true),
        new("SchemaKitStrings.PathNamesTheDeclaringType", "a path that names the type it is on")
        {
            Says = "Write the path without it",
            Refused = Both(SharedCrates, m => m.Entity<Crate>().DeclarePostgresUnchecked([On($"({typeof(Crate).FullName}).DepotId")])),
            Without = SharedCrates,
            Corrected = Both(SharedCrates, m => m.Entity<Crate>().DeclarePostgresUnchecked([On("DepotId")])),
            Kept = (Unread, NeverScaffolded),
        },
        new("SchemaKitStrings.PathNamesNoDerivedType", "a path that names a type that is no derived one")
        {
            Refused = Both(SharedCrates, m => m.Entity<Crate>().DeclarePostgresUnchecked([On("(Gone.Crate).SealNo")])),
            Without = SharedCrates,
            Corrected = Both(SharedCrates, m => m.Entity<Crate>().DeclarePostgresUnchecked([On($"({typeof(SealedCrate).FullName}).SealNo")])),
            Kept = (Unread, NeverScaffolded),
        },
        new("SchemaKitStrings.PathNamesATypeOfAnotherTable", "a path that names a derived type with a table of its own")
        {
            Says = "Declare the object on SealedCrate",
            Refused = Both(CratesInTwoTables, m => m.Entity<Crate>().DeclarePostgresUnchecked([On($"({typeof(SealedCrate).FullName}).SealNo")])),
            Without = CratesInTwoTables,
            Corrected = Both(CratesInTwoTables, m => m.Entity<SealedCrate>().DeclarePostgresUnchecked([On("SealNo")])),
            Kept = (Unread, NeverScaffolded),
        },

        // ── The table a declaration lands on ──
        new("SchemaKitStrings.DeclaredOnUnmappedType", "a declaration on a view")
        {
            Refused = m => m.Entity<Crate>().ToView("crates").DeclarePostgresUnchecked([On("DepotId")]),
            Without = m => m.Entity<Crate>().ToView("crates"),
            Also = ["SK1008"],
            Kept = ("without: Up, Down, Remove", NeverScaffolded),
        },
        new("SchemaKitStrings.DeclaredOnDerivedTypeOfSharedTable", "a declaration on a type that shares its table")
        {
            Says = $"Declare it on {typeof(Crate).FullName}",
            Refused = Both(SharedCrates, m => m.Entity<SealedCrate>().DeclarePostgresUnchecked([On("SealNo")])),
            Without = SharedCrates,
            Corrected = Both(SharedCrates, m => m.Entity<Crate>().DeclarePostgresUnchecked([On($"({typeof(SealedCrate).FullName}).SealNo")])),
            Also = ["SK1007"],
        },
        new("SchemaKitStrings.ReadsAnInheritedColumn", "an inherited column, on a type with a table of its own")
        {
            Says = $"declare it on {typeof(Crate).FullName}",
            Refused = Both(CratesInTwoTables, m => m.Entity<SealedCrate>().DeclarePostgresUnchecked([On("DepotId")])),
            Without = CratesInTwoTables,
            Corrected = Both(CratesInTwoTables, m => m.Entity<Crate>().DeclarePostgresUnchecked([On("DepotId")])),
            Kept = (Unread, NeverScaffolded),
        },
        new("SchemaKitStrings.ReadsColumnsOfSeveralFragments", "columns of two tables of a split entity")
        {
            Says = "Map the properties it reads to the same table.",
            Refused = Both(Split, m => m.Entity<Wide>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("A")), new BTreeKey(new KeyTarget.Column("T"))]) { Name = "ix" }])),
            Without = Split,
            Corrected = Both(SplitTogether, m => m.Entity<Wide>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("A")), new BTreeKey(new KeyTarget.Column("T"))]) { Name = "ix" }])),
            Kept = (Unread, NeverScaffolded),
        },
        new("SchemaKitStrings.HandWrittenSqlOnASplitEntity", "SQL by hand beside the key of a split entity")
        {
            Says = "Name a column of the table by its property",
            Refused = Both(Split, m => m.Entity<Wide>().DeclarePostgresUnchecked([On("Id") with { Where = new Predicate(SqlTemplate.Raw("\"Id\" > 1")) }])),
            Without = Split,
            Corrected = Both(Split, m => m.Entity<Wide>().DeclarePostgresUnchecked([On("Id") with { Where = new Predicate(SqlTemplate.Raw("\"Id\" > 1 AND {A} IS NOT NULL")) }])),
        },

        // ── The model as a whole ──
        new("SK1001", "a name taken twice")
        {
            Refused = Wide(On("A"), new PgIndex.Hash(new HashKey(new KeyTarget.Column("A"))) { Name = "ix" }), Without = Table, Corrected = Wide(On("A")),
        },
        new("SK1002", "two names that may be one")
        {
            Refused = Loose(new LooseGuard("A") { Name = "lx" }, new LooseGuard("B") { Name = "LX" }),
            Without = Sheets,
            Corrected = Loose(new LooseGuard("A") { Name = "lx" }, new LooseGuard("B") { Name = "ly" }),
            Provider = KernelAlone,
        },
        new("SK1003", "one object of a table declared twice")
        {
            Refused = Wide(On("A") with { Name = "IX_wide_A" }, On("A") with { Name = null }), Without = Table, Corrected = Wide(On("A") with { Name = "IX_wide_A" }),
            Also = ["SchemaKitStrings.DeclaredTwice(first, second, name)"],
            Kept = (Unread, "decided with #337: one of the two annotations is deleted from the snapshot, as the message says"),
        },
        new("SK1003", "one object of the model declared twice")
        {
            Refused = Both(m => m.HasDefaultSchema("app"), OfTheModel(new TestRoutine([]) { Name = "saw" }, new TestRoutine([]) { Name = "saw", Schema = "app" })),
            Without = Both(m => m.HasDefaultSchema("app"), Table),
            Corrected = Both(m => m.HasDefaultSchema("app"), OfTheModel(new TestRoutine([]) { Name = "saw" })),
        },
        new("SK1004", "two objects of the model under one name")
        {
            Refused = Both(m => m.HasDefaultSchema("app"), OfTheModel(new TestRoutine([]) { Name = "saw" }, new TestRoutine(["Test.Routine:vise"]) { Name = "saw", Schema = "app" }, new TestRoutine([]) { Name = "vise" })),
            Without = Both(m => m.HasDefaultSchema("app"), Table),
            Corrected = Both(m => m.HasDefaultSchema("app"), OfTheModel(new TestRoutine([]) { Name = "saw" }, new TestRoutine([]) { Name = "drill" })),
        },
        new("SchemaKitStrings.DependsOnAnUndeclaredObject", "a need of an object that is not declared")
        {
            Says = "Declare what is needed in the model",
            Refused = OfTheModel(new TestRoutine(["Test.Routine:vise"]) { Name = "saw" }), Without = Table,
            Corrected = OfTheModel(new TestRoutine(["Test.Routine:vise"]) { Name = "saw" }, new TestRoutine([]) { Name = "vise" }),
            Also = ["SK1005", "SchemaKitStrings.StaysWhileWhatItNeedsDoesNot"],
            Kept = ("corrected: Up, Down", "decided with #384: an object that stays over one that is created is two migrations"),
        },
        new("SchemaKitStrings.NeedsWhatNothingBrings", "a need of a sequence the model does not have")
        {
            Says = "Add the sequence to the model.",
            Refused = OfTheModel(new TestReport(["sequence:numbers"]) { Name = "report" }), Without = Table,
            Corrected = Both(m => m.HasSequence("numbers"), OfTheModel(new TestReport(["sequence:numbers"]) { Name = "report" })),
        },
        new("SchemaKitStrings.DependencyCycle", "objects that need each other")
        {
            Refused = OfTheModel(new TestRoutine(["Test.Routine:vise"]) { Name = "saw" }, new TestRoutine(["Test.Routine:saw"]) { Name = "vise" }),
            Without = Table,
            Corrected = OfTheModel(new TestRoutine(["Test.Routine:vise"]) { Name = "saw" }, new TestRoutine([]) { Name = "vise" }),
            Also = ["SK1006", "SchemaKitStrings.StaysWhileWhatItNeedsDoesNot"],
            Kept = ("without: Up, Down; corrected: Up, Down", "#545: a circle no version ever scaffolded"),
        },
        new("SchemaKitStrings.NeedsWhatIsCreatedLater", "an object the tables are made of that needs one created after them")
        {
            Refused = OfTheModel(new TestType(["Test.Routine:saw"]) { Name = "plank" }, new TestRoutine([]) { Name = "saw" }),
            Without = Table,
            Corrected = OfTheModel(new TestType([]) { Name = "plank" }, new TestRoutine([]) { Name = "saw" }),
            Also = ["SchemaKitStrings.RebuildBeforeTables"],
            Kept = ("without: Down; corrected: Up, Down", "#545: an order no version ever scaffolded; and an object tables are made of is never rebuilt, so its need goes with a new name"),
        },
        new("SchemaKitStrings.LegacyAnnotationInTheModel", "an earlier package's annotation")
        {
            Says = "Remove the annotation and declare the object.",
            Refused = Both(Table, m => m.Entity<Wide>().HasAnnotation(OldGuardReader.Name, "A")),
            Without = Both(Table, m => m.Entity<Wide>().AcknowledgeLegacyDrop("ux_animal")),
            Corrected = Both(Table, m => m.Entity<Wide>().Metadata.Declare([(TestGuard)new TestGuard.Unique([new GuardKey("A")]) { Name = "ux_wide" }])),
            Also = ["SK1009"],
        },
        new("SchemaKitStrings.LegacyObjectsGoWithNothingInTheirPlace", "an earlier package's object that nothing replaces")
        {
            Refused = Table,
            Snapshot = () => Leaving.Written(Npgsql, Both(Table, m => m.Entity<Wide>().HasAnnotation(OldGuardReader.Name, "A"))),
            Without = Both(Table, m => m.Entity<Wide>().AcknowledgeLegacyDrop("ux_animal")),
            Corrected = Both(Table, m => m.Entity<Wide>().Metadata.Declare([(TestGuard)new TestGuard.Unique([new GuardKey("A")]) { Name = "ux_animal" }])),
        },
        new("SchemaKitStrings.UnreadLegacyAnnotation", "an annotation of 5.x's that nothing reads")
        {
            Refused = Table,
            Snapshot = () => Leaving.Written(Npgsql, Both(Table, m => m.Entity<Wide>().HasAnnotation("CustomTemporal:ForeignKeys", """[{"name":"fk"}]"""))),
            Without = Table,
            Kept = ("without: Up, Down, Remove", "#478"),
        },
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
    public void Every_message_and_every_finding_of_the_kernel_has_a_row_or_a_reason() => Refusals.Accounts_for(typeof(SchemaKitStrings), WithoutARow);

    /// <summary>
    /// Every message no row leaves the shape of, by the reason. A message about what a model says,
    /// met while a snapshot is read or written into a statement, belongs in <see cref="Rows" />.
    /// </summary>
    private static readonly (string Why, string[] Messages)[] WithoutARow =
    [
        ("The wiring of a context: no model is read before it is right, and registering a package leaves no trace in a snapshot.",
        [
            "NotWired", "NotWiredForOwner", "MixedVersions", "DisplacedByReplaceService", "NotOutermost", "SingletonBehind", "OnlyKeyedRegistrations", "InternalServiceProviderWithoutServices", "InternalServiceProviderWithoutPlugin",
            "NoInnerRegistration", "LegacyPackageReferenced", "NoContributorForOwner", "AcknowledgedWithoutSchemaKit",
        ]),
        ("Refused where a declaration is written or amended, so no snapshot holds the shape.",
        [
            "DeclaredTwice(declaring, first, second)", "AlreadyDeclared", "RedeclaredOntoOneKey", "AmendReturnedNull", "NameIsAmbiguous", "ModelNameIsAmbiguous",
            "DeclaredOnAnEntityType", "LambdaOnTheModel", "ColumnOnTheModel", "TableOwnerOnTheModel", "ModelOwnerOnAnEntityType", "SegmentNotAPropertyPath",
            "TemplateWithoutSegments", "RawIsAMarker", "UncheckedIsAMarker",
        ]),
        ("A lambda, refused where it is written or when its model is finalized: what is stored is SQL.",
        [
            "NoMappingForLiteral", "LiteralRefusedByMapping", "ReadThroughAnotherMember", "LambdaForAnotherType", "NeedsTheModel", "OrderOfConverted",
            "EqualityOfDifferentlyStored", "ValueBesideConverted", "NoValueOfTheConverted", "OwnOperatorBesideAnotherType", "ColumnsNotCompared", "ConvertedInsideAnExpression", "ConvertedInsideAKey", "KeyReadsNothing", "TextOfAnIntegerStoredOtherwise", "PairNotMeasured", "ValueDoesNotComeBack", "OrderOfAnEnum", "NoOrderThatLasts", "ModelChangedAfterBinding", "DeclaredAfterBinding", "RedeclaredAfterBinding", "TemplateNotBound", "DeclarationNotBound", "BoundToOneKey",
            "PathEndsOnDocument", "NullTestInsideDocument", "RawFromTheEntity", "RawWithoutSql", "RawWithALiteralNotRead", "RawWithANameNotRead", "RawHoldsAMark", "LambdaTakesOneParameter",
            "ExpressionNotTranslated", "PredicateNotTranslated", "EnumNotTranslated", "NotAValueOfTheEnum", "NotACharacter", "ConversionNotTranslated", "CastToAnInterface", "CastToObjectInAConcatenation", "WidenedByCoalesce", "CharacterBesideANumber", "CharacterComparedWithANumber", "CodeOfAChar", "TwoKindsUnderObject", "TextBesideAnotherType", "NumberMadeAnother", "NotFiniteBesideAnInteger",
            "MemberOfScalarNotTranslated", "NullHandedToMethod", "NullableHandedToMethod", "TextOfAValue", "JoinedAsNoText", "NotJoined", "NotJoinedInAQuery", "MembersJoinedAsJson", "LiteralNotTranslated",
        ]),
        ("A declaration type or a codec of a package that breaks the contract: a defect of the package and nothing a consumer declared.",
        [
            "InvalidOwner", "ReservedOwner", "DeclarationWithoutKind", "InvalidKind", "EmptyDeclarationName", "InvalidEpoch", "ReservedPropertyName",
            "EmptyDeclarationSchema", "NullInSignature", "InvalidPropertyName", "TextIsNotUnicode", "PropertyWrittenTwice", "ReadReturnedNull", "ReadLostTheHeader",
            "ReadChangedTheDeclaration",
        ]),
        ("A stored form that cannot be read: written by a newer version, by preview.1 (#9), or edited by hand. It stays an exception in every model (#545).",
        [
            "DeclarationNotJson", "UnknownFormatVersion", "DeclarationPropertyTwice", "DeclarationPropertyMissing", "DeclarationPropertyMalformed",
            "DeclarationPropertyNotRead", "UnknownEpoch", "StoredColumnOnTheModel", "ModelOwnerAnnotationOnAnEntityType", "TableOwnerAnnotationOnTheModel",
            "LegacyAnnotationIsNotText",
        ]),
        ("A contributor, a dialect, a reader or a rewriter whose answer breaks the contract: a defect of the package, whichever model is read.",
        [
            "DescriptorIsNotARecord", "RoutedToTheWrongContributor", "ContributorNotDerived", "TableContributorWithoutATable", "ModelDescriptorInATable",
            "ResolveReturnedNull", "DescriptorNeedsItself", "ScopeAndNameDisagree", "ClaimsReturnedNull", "CheckReturnedNull", "CheckReturnedANullFinding", "SaidOfReturnedNull",
            "CheckAnsweredAKernelId", "PlanReturnedNull", "ImpactReturnedNull", "InPlaceWithoutStatements", "StatementsWithoutInPlace", "ContributorWithoutPlacement",
            "TwoContributorsForOneOwner", "RebuildAroundBeforeTables", "RenameBeforeTablesCollides", "EffectOfReturnedNull", "NothingEnsures", "NotABareName",
            "EmptyStatement", "DropIfExists", "NoStringMapping", "LegacyReaderNotDerived", "LegacyReaderReturnedNull", "TwoReadersForOneAnnotation", "LegacyRewriterNamesNothing",
            "LegacyRewriterReturnedNothing", "LegacyRewriterPassedOn", "LegacyRewriterAnsweredForAnother", "LegacyRewriterChangedTheOperation",
            "LegacyRewriterTookOffAnother", "LegacyRewriterRevalued", "LegacyRewriterAdded", "TwoRewritersForOneAnnotation", "TwoRewritersForOneOperation",
        ]),
        ("The operations of one migration and no shape of a model: the message names the migrations to make of it, and its own tests follow them " +
         "(SchemaOperationPlannerTests, OrderedPlanTests, the second provider's SqliteExpressionIndexTests).",
        [
            "UnknownOperation", "MadeBeforeWhatItMayNeed", "DroppedBeforeWhatUsesIt", "CreateOnARebuiltTable",
        ]),
        ("An operation the provider writes no statement for and its package cannot complete. No dialect here answers that since #544: Npgsql's " +
         "moves back to the default schema are written (SchemaMoveScaffoldingTests).",
        [
            "OperationNotWritten(declaration, table, operation, wayOut)", "OperationNotWritten(declaration, needed, operation, wayOut)",
        ]),
        ("The way a migration is applied, which the generator is told and no diff asks.",
        [
            "NotCarriedOutsideATransaction", "NotKnownToCarry",
        ]),
        ("An operation 5.x scaffolded, met when a migration is generated and never in a diff.",
        [
            "UnreplayedLegacyOperation", "UnreplayedBesideReplayed", "UnreplayedInsideReplayed", "RewritersAnnotationInside",
        ]),
        ("The verifier, which reads a database and refuses no migration.",
        [
            "NoCatalogProbe", "ProbeAnsweredOtherwise", "VerifyWithoutSchemaKit", "DifferentWithoutAFacet",
        ]),
        ("A part of another message.",
        [
            "TheObject", "ReplayedOperation", "StaysWhileItNeeds", "AnObjectThatGoes", "TablesThatStay", "WhereEFCoreCreatesNothing", "AcknowledgingLine", "Quoted",
        ]),
        ("The resolver says it to the kernel, which says SK1007 or SK1008 with it: the rows of those have it.", ["PathHasNoColumn"]),
        ("No contributor of this repository asks the resolver for the collation of a member of a document. One of another package meets it in a " +
         "snapshot too (SchemaResolverTests), which is #545's to settle with the rest of the resolver.", ["JsonMemberStatesACollation"]),
        ("A member the provider has no mapping for: EF Core refuses the model first.", ["JsonMemberWithoutAMapping"]),
        ("A provider without a package, asked for a constant by a contributor of another package: the shape is that contributor's to leave out.", ["NoStatementConstant"]),
    ];
}
