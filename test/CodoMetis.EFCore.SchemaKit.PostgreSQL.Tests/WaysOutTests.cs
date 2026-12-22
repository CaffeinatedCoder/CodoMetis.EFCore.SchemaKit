using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public interface ILabelled
{
    string Tag { get; }
}

public sealed class Cabin : ILabelled
{
    public int Id { get; set; }
    public int A { get; set; }
    public string T { get; set; } = "";
    public NpgsqlRange<DateOnly> Open { get; set; }
    public FolderContent Content { get; set; } = new();

    string ILabelled.Tag => T;
}

/// <summary>
/// Every way out a message of the package's names, followed (#554, #553, #572), as the kernel's
/// <c>WaysOutTests</c> follows the kernel's. <c>WaysOutLiveTests</c> asks the server of those that
/// end in SQL written by hand.
/// </summary>
[TestClass]
public sealed class WaysOutTests
{
    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    internal static void Cabins(ModelBuilder modelBuilder) => modelBuilder.Entity<Cabin>().ToTable("cabins")
        .ComplexProperty(x => x.Content, c => { c.ToJson(); c.ComplexProperty(x => x.Counts); });

    private static Action<ModelBuilder> Declared(Func<PgSchema<Cabin>, IPgDeclaration<Cabin>> declare) => m => { Cabins(m); m.Entity<Cabin>().DeclarePostgres(pg => [declare(pg)]); };

    private static Action<ModelBuilder> Records(params IPostgresObject[] declared) => m => { Cabins(m); m.Entity<Cabin>().DeclarePostgresUnchecked(declared); };

    private static Action<ModelBuilder> Where(Expression<Func<Cabin, bool>> where) => Declared(pg => pg.BTree(x => x.A, where: where, name: "ix"));

    private static WayOut Row(string message, string says, Action<ModelBuilder> refused, Action<ModelBuilder> followed, string writes)
        => new($"PgStrings.{message}", says) { Refused = refused, Before = Cabins, Followed = followed, Writes = writes };

    private static PgIndex.BTree Collated(string? schema, string? name) => new([new BTreeKey(new KeyTarget.Column("T")) { CollationSchema = schema, Collation = name }]) { Name = "ix" };

    private const string AsText = "read the member's text with SQL written by hand, the document by its property's path";

    private static readonly WayOut[] Rows =
    [
        // ── Where it is written ──
        Row("ExclusionOfEqualityOnly", "declare that instead",
            m => Records(new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("A"), new ExclusionOperator("="))]) { Name = "ux" })(m),
            Declared(pg => pg.Unique(x => x.A, name: "ux")), "CREATE UNIQUE INDEX ux ON cabins (\"A\");"),
        Row("UncheckedEquality", "For an element compared by '=', call Equal.",
            Declared(pg => pg.Exclusion(pg.WithUncheckedOperator(x => x.A, "=").Overlaps(x => x.Open), name: "ex")),
            Declared(pg => pg.Exclusion(pg.Equal(x => x.A).Overlaps(x => x.Open), name: "ex")), "EXCLUDE USING gist (\"A\" WITH =, \"Open\" WITH &&);"),
        Row("IncludeTakesAProperty", "An expression can be a key.",
            Declared(pg => pg.BTree(x => x.A, include: [x => x.T.ToLower()], name: "ix")),
            Declared(pg => pg.BTree([pg.Key(x => x.A), pg.Key(x => x.T.ToLower())], name: "ix")), "(\"A\", (lower(\"T\")));"),
        Row("ReadThroughAnotherMember", "Declare it on Cabin itself, with PgSchema<Cabin> or inside its DeclarePostgres.",
            Declared(_ => PgSchema.For<ILabelled>().BTree(x => x.Tag, name: "ix")),
            Declared(_ => PgSchema.For<Cabin>().BTree(x => x.T, name: "ix")), "CREATE INDEX ix ON cabins (\"T\");"),
        Row("CollationSchemaWithoutACollation", "Name the collation beside its schema",
            m => Records(Collated("ext", null))(m), Records(Collated("ext", "note_c")), "(\"T\" COLLATE ext.note_c);"),
        Row("CollationSchemaWithoutACollation", "or leave both out for the column's own", m => Records(Collated("ext", null))(m), Records(Collated(null, null)), "CREATE INDEX ix ON cabins (\"T\");"),

        // ── A member of a document ──
        Row("JsonMemberCastNotImmutable", AsText,
            Declared(pg => pg.BTree(x => x.Content.On, name: "ix")),
            Declared(pg => pg.BTree(x => Sql.Raw<string>("{Content} ->> 'On'"), name: "ix")), "((\"Content\" ->> 'On'));"),
        Row("JsonMemberCastNotImmutable", "Keep the value in a column of its own",
            Declared(pg => pg.BTree(x => x.Content.On, name: "ix")), Declared(pg => pg.Gist(x => x.Open, name: "ix")), "USING gist (\"Open\");"),
        Row("JsonPathNameReadAsNull", "Give the member another name with HasJsonPropertyName",
            Declared(pg => pg.BTree(x => x.Content.Counts.Null, name: "ix")),
            m =>
            {
                Declared(pg => pg.BTree(x => x.Content.Counts.Null, name: "ix"))(m);
                m.Entity<Cabin>().ComplexProperty(x => x.Content, c => c.ComplexProperty(x => x.Counts, n => n.Property(x => x.Null).HasJsonPropertyName("none")));
            },
            "#>> '{Counts,none}'"),
        Row("JsonPathNameReadAsNull", "or write the expression as SQL by hand",
            Declared(pg => pg.BTree(x => x.Content.Counts.Null, name: "ix")),
            Declared(pg => pg.BTree(x => Sql.Raw<string>("{Content} -> 'Counts' ->> 'Null'"), name: "ix")), "((\"Content\" -> 'Counts' ->> 'Null'));"),
        Row("IncludeNeedsAColumn", "Include the document",
            Declared(pg => pg.BTree(x => x.A, include: [x => x.Content.No], name: "ix")),
            Declared(pg => pg.BTree(x => x.A, include: [x => x.Content], name: "ix")), "INCLUDE (\"Content\");"),
        Row("IncludeNeedsAColumn", "or make the member a key",
            Declared(pg => pg.BTree(x => x.A, include: [x => x.Content.No], name: "ix")),
            Declared(pg => pg.BTree([pg.Key(x => x.A), pg.Key(x => x.Content.No)], name: "ix")), "(CAST(\"Content\" ->> 'No' AS integer))"),

        // ── An operator class ──
        Row("OperatorClassNotForType", "Leave the class out",
            Declared(pg => pg.BTree([pg.Key(x => x.A).Ops(new BTreeOpClass("text_pattern_ops"))], name: "ix")),
            Declared(pg => pg.BTree(x => x.A, name: "ix")), "CREATE INDEX ix ON cabins (\"A\");"),
        Row("OperatorClassNotForType", "or name one that takes the type",
            Declared(pg => pg.BTree([pg.Key(x => x.A).Ops(new BTreeOpClass("text_pattern_ops"))], name: "ix")),
            Declared(pg => pg.BTree([pg.Key(x => x.A).Ops(new BTreeOpClass("int4_ops"))], name: "ix")), "(\"A\" int4_ops);"),

        // ── A line break inside a quote ──
        Row("LineBreakInAName", "Give it a name without a line break in your model.",
            Declared(pg => pg.BTree(x => x.A, name: "i\nx")), Declared(pg => pg.BTree(x => x.A, name: "ix")), "CREATE INDEX ix ON cabins (\"A\");"),
        Row("LineBreakInALiteral", "Write this text as E'a\\nb'",
            Where(x => x.T == "a\nb"), Where(x => Sql.Raw<bool>("{T} = E'a\\nb'")), "WHERE \"T\" = E'a\\nb';"),
        Row("LineBreakInAQuote", "Write that SQL on one line, with the text as an escape string",
            Where(x => Sql.Raw<bool>("{T} = U&'a\nb'")), Where(x => Sql.Raw<bool>("{T} = E'a\\nb'")), "WHERE \"T\" = E'a\\nb';"),
    ];

    internal static readonly WaysOut Out = new(Npgsql, Rows);

    public static IEnumerable<object[]> Ways => Out.Ways;

    [TestMethod, DynamicData(nameof(Ways))]
    public void The_way_a_message_names_is_a_migration(string way) => Out.Follow(way);

    [TestMethod]
    public void Every_way_out_a_message_names_is_followed() => Out.Accounts_for(typeof(PgStrings), RefusalTableTests.Rows, Elsewhere);

    private static readonly (string By, string[] Messages)[] Elsewhere =
    [
        ("A_declaration_of_another_package_made_over_an_interface_is_refused", ["MadeOverAnInterfaceByAnotherPackage"]),
        ("The_advice_leads_to_a_migration",
        [
            "LegacyIndexCannotSay", "MoveTo56First", "LegacyExclusionOfEqualityOnly", "LegacyExclusionMethod", "LegacyExclusionOperator", "LegacyExclusionFilterMemberAsText",
            "LegacyExclusionOnTpcRootBeforeCopies", "LegacyTemporalOnTpcRootBeforeCopies",
        ]),
        ("The_way_off_a_refused_class_scaffolds", ["LegacyClassWayOff", "LegacyClassByItsName", "LegacyClassIsAnOrder", "LegacyClassShortened"]),
        ("a report, of a stored form 5.x never wrote", ["LegacyExclusionUnreadable", "LegacyTemporalUnreadable"]),
        ("An_idempotent_script_with_an_index_built_concurrently_is_refused", ["NotInAnIdempotentScript"]),
        ("SQL_that_names_its_table_with_the_schema_is_unverifiable_and_the_next_object_is_compared", ["ShadowRefused"]),
        ("a dialect other than the package's: PgDeleteGuardTests has every form the package's own writes", ["GuardCannotReadTheMember"]),
    ];
}
