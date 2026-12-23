using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// Declarations that differ from one another in one property, as data (#595): an index, an exclusion
/// constraint and a row guard, each under one name. <c>DeclaredPairsLiveTests</c> builds each and
/// asks the verifier for every other. Nobody chooses a pair: a new property is a line here.
/// </summary>
internal static class DeclaredPairs
{
    private static readonly PgSchema<RoleGrant> G = PgSchema.For<RoleGrant>();
    private static readonly PgSchema<Dossier> D = PgSchema.For<Dossier>();

    /// <param name="Name">What the family's objects are, for a message.</param>
    /// <param name="Table">Its table.</param>
    /// <param name="Definition">The server's own text for the objects of the table, by their names.</param>
    /// <param name="All">Each declaration, with what it has that the others have not.</param>
    /// <param name="OneToTheServer">
    /// What is one object to the server and several to the planner, each its own class: the diff
    /// between two classes of a line is a rebuild that was not needed, and is known to be.
    /// </param>
    public sealed record Family(string Name, string Table, string Definition, (string Of, IPostgresObject Declared)[] All, string[][][] OneToTheServer)
    {
        /// <summary>A model with the family's table and these objects on it.</summary>
        public Action<ModelBuilder> Model(IEnumerable<IPostgresObject> objects) => modelBuilder =>
        {
            if (Table == "role_grants")
            {
                modelBuilder.Entity<RoleGrant>().ToTable(Table).DeclarePostgresUnchecked([.. objects]);
                return;
            }

            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction(), pg.RowConstraintFunction(schema: "audit")]);
            modelBuilder.Entity<Dossier>().ToTable(Table).Ignore(x => x.Entries);
            modelBuilder.Entity<Dossier>().DeclarePostgresUnchecked([.. objects]);
        };

        public override string ToString() => Name;
    }

    /// <summary>The declaration under another name. Not built concurrently, which no transaction takes: the index is the same.</summary>
    public static IPostgresObject Named(IPostgresObject declared, string name, bool built = false) => declared switch
    {
        PgIndex index           => index with { Name = name, Concurrently = index.Concurrently && !built },
        PgExclusion constraint  => constraint with { Name = name },
        PgRowConstraint guard   => guard with { Name = name },
        _                       => throw new ArgumentException($"{declared.GetType().Name} is of no family."),
    };

    private static (string, IPostgresObject) Of<TEntity>(string of, IPgDeclaration<TEntity> declared) where TEntity : class => (of, declared.Declaration);

    public static readonly Family Indexes = new("an index", "role_grants",
        "SELECT c.relname::text, pg_get_indexdef(c.oid) FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid WHERE i.indrelid = 'role_grants'::regclass",
        [
            // Its keys
            Of("a column", G.BTree(x => x.GranteeId)),
            Of("another column", G.BTree(x => x.RoleId)),
            Of("two columns", G.BTree([G.Key(x => x.GranteeId), G.Key(x => x.RoleId)])),
            Of("two columns, the other first", G.BTree([G.Key(x => x.RoleId), G.Key(x => x.GranteeId)])),
            Of("descending", G.BTree([G.Key(x => x.GranteeId).Desc()])),
            Of("descending, nulls first", G.BTree([G.Key(x => x.GranteeId).Desc().NullsFirst()])),
            Of("descending, nulls last", G.BTree([G.Key(x => x.GranteeId).Desc().NullsLast()])),
            Of("nulls first", G.BTree([G.Key(x => x.GranteeId).NullsFirst()])),
            Of("nulls last", G.BTree([G.Key(x => x.GranteeId).NullsLast()])),
            Of("a text", G.BTree(x => x.Note)),
            Of("a text in C", G.BTree([G.Key(x => x.Note!).Collate("C")])),
            Of("a text in pg_catalog.C", G.BTree([G.Key(x => x.Note!).Collate("C", schema: "pg_catalog")])),
            Of("a text in POSIX", G.BTree([G.Key(x => x.Note!).Collate("POSIX")])),
            Of("a text in default", G.BTree([G.Key(x => x.Note!).Collate("default")])),
            Of("a text by its default class", G.BTree([G.Key(x => x.Note!).Ops(new BTreeOpClass("text_ops"))])),
            Of("a text by its pattern", G.BTree([G.Key(x => x.Note!).Ops(BTreeOpClass.TextPatternOps)])),
            Of("a text in C by its pattern", G.BTree([G.Key(x => x.Note!).Collate("C").Ops(BTreeOpClass.TextPatternOps)])),
            Of("lower", G.BTree(x => x.Note!.ToLower())),
            Of("lower by hand", G.BTree(x => Sql.Raw<string>("lower({Note})"))),
            Of("lower in C", G.BTree([G.Key(x => x.Note!.ToLower()).Collate("C")])),
            Of("lower in default", G.BTree([G.Key(x => x.Note!.ToLower()).Collate("default")])),
            Of("lower by its pattern", G.BTree([G.Key(x => x.Note!.ToLower()).Ops(BTreeOpClass.TextPatternOps)])),
            Of("lower, descending", G.BTree([G.Key(x => x.Note!.ToLower()).Desc()])),
            Of("upper", G.BTree(x => x.Note!.ToUpper())),
            Of("lower and a column", G.BTree([G.Key(x => x.Note!.ToLower()), G.Key(x => x.GranteeId)])),
            Of("lower and another column", G.BTree([G.Key(x => x.Note!.ToLower()), G.Key(x => x.RoleId)])),
            Of("a column by hand", G.BTree(x => Sql.Raw<int>("\"GranteeId\""))),
            Of("a column by hand in parentheses", G.BTree(x => Sql.Raw<int>("(\"GranteeId\")"))),
            Of("a sum by hand", G.BTree(x => Sql.Raw<int>("\"GranteeId\" + 0"))),
            Of("a text by hand", G.BTree(x => Sql.Raw<string>("\"Note\""))),
            Of("a text in C by hand", G.BTree(x => Sql.Raw<string>("\"Note\" COLLATE \"C\""))),
            // What it is besides
            Of("unique", G.Unique(x => x.GranteeId)),
            Of("unique, one null", G.Unique(x => x.GranteeId, nullsDistinct: false)),
            Of("unique, carrying a text", G.Unique(x => x.GranteeId, include: [x => x.Note])),
            Of("carrying a text", G.BTree(x => x.GranteeId, include: [x => x.Note])),
            Of("carrying a column", G.BTree(x => x.GranteeId, include: [x => x.RoleId])),
            Of("carrying both", G.BTree(x => x.GranteeId, include: [x => x.RoleId, x => x.Note])),
            Of("carrying both, the other first", G.BTree(x => x.GranteeId, include: [x => x.Note, x => x.RoleId])),
            Of("filled to 70", G.BTree(x => x.GranteeId, fillFactor: 70)),
            Of("filled to 90", G.BTree(x => x.GranteeId, fillFactor: 90)),
            Of("deduplicated", G.BTree(x => x.GranteeId, deduplicateItems: true)),
            Of("not deduplicated", G.BTree(x => x.GranteeId, deduplicateItems: false)),
            Of("filled to 70, not deduplicated", G.BTree(x => x.GranteeId, fillFactor: 70, deduplicateItems: false)),
            Of("built concurrently", G.BTree(x => x.GranteeId, concurrently: true)),
            // Its condition
            Of("where null", G.BTree(x => x.GranteeId, where: x => x.RevokedOn == null)),
            Of("where null by hand", G.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{RevokedOn} IS NULL"))),
            Of("where not null", G.BTree(x => x.GranteeId, where: x => x.RevokedOn != null)),
            Of("where above 1", G.BTree(x => x.GranteeId, where: x => x.RoleId > 1)),
            Of("where above 2", G.BTree(x => x.GranteeId, where: x => x.RoleId > 2)),
            Of("where 1 or above", G.BTree(x => x.GranteeId, where: x => x.RoleId >= 1)),
            Of("where not above 1", G.BTree(x => x.GranteeId, where: x => !(x.RoleId > 1))),
            Of("where in", G.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{RoleId} IN (1, 2)"))),
            Of("where any", G.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{RoleId} = ANY (ARRAY[1, 2])"))),
            Of("where in, of bigint", G.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{RoleId} IN (1::bigint, 2::bigint)"))),
            Of("where a text", G.BTree(x => x.GranteeId, where: x => x.Note == "a")),
            Of("where a text with a blank", G.BTree(x => x.GranteeId, where: x => x.Note == "a ")),
            Of("where not a text", G.BTree(x => x.GranteeId, where: x => x.Note != "a")),
            Of("where above a text", G.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{Note} > 'a'"))),
            Of("where above a text in C", G.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{Note} > 'a' COLLATE \"C\""))),
            Of("where after a date", G.BTree(x => x.GranteeId, where: x => x.RevokedOn > new DateOnly(2026, 1, 2))),
            Of("where after another date", G.BTree(x => x.GranteeId, where: x => x.RevokedOn > new DateOnly(2026, 2, 1))),
            Of("where both", G.BTree(x => x.GranteeId, where: x => x.RoleId > 1 && x.RevokedOn == null)),
            Of("where both, the other first", G.BTree(x => x.GranteeId, where: x => x.RevokedOn == null && x.RoleId > 1)),
            Of("where either", G.BTree(x => x.GranteeId, where: x => x.RoleId > 1 || x.RevokedOn == null)),
            Of("where true", G.BTree(x => x.GranteeId, where: x => true)),
            Of("where false", G.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("false"))),
            // The other methods
            Of("hash", G.Hash(x => x.GranteeId)),
            Of("hash, filled to 70", G.Hash(x => x.GranteeId, fillFactor: 70)),
            Of("GiST on a column", G.Gist(x => x.GranteeId)),
            Of("GiST", G.Gist(x => x.Period)),
            Of("GiST, buffered as it sees fit", G.Gist(x => x.Period, buffering: GistBuffering.Auto)),
            Of("GiST, buffered", G.Gist(x => x.Period, buffering: GistBuffering.On)),
            Of("GiST, carrying a column", G.Gist(x => x.Period, include: [x => x.GranteeId])),
            Of("SP-GiST", G.SpGist(x => x.Period)),
            Of("SP-GiST, filled to 70", G.SpGist(x => x.Period, fillFactor: 70)),
            Of("BRIN", G.Brin(x => x.GranteeId)),
            Of("BRIN by 128 pages", G.Brin(x => x.GranteeId, pagesPerRange: 128)),
            Of("BRIN by 10 pages", G.Brin(x => x.GranteeId, pagesPerRange: 10)),
            Of("BRIN, summarized", G.Brin(x => x.GranteeId, autosummarize: true)),
            Of("BRIN, not summarized", G.Brin(x => x.GranteeId, autosummarize: false)),
            Of("GIN", G.Gin(x => Sql.Raw<string>("to_tsvector('simple', {Note})"))),
            Of("GIN in English", G.Gin(x => Sql.Raw<string>("to_tsvector('english', {Note})"))),
            Of("GIN, updated fast", G.Gin(x => Sql.Raw<string>("to_tsvector('simple', {Note})"), fastUpdate: true)),
            Of("GIN, not updated fast", G.Gin(x => Sql.Raw<string>("to_tsvector('simple', {Note})"), fastUpdate: false)),
            Of("GIN, pending to 128", G.Gin(x => Sql.Raw<string>("to_tsvector('simple', {Note})"), pendingListLimit: 128)),
        ],
        [
            [["a column", "nulls last", "a column by hand", "built concurrently"], ["a column by hand in parentheses"], ["where true"]],
            [["a text", "a text in default", "a text by hand"], ["a text by its default class"]],
            [["a text in C"], ["a text in pg_catalog.C"], ["a text in C by hand"]],
            [["lower", "lower by hand"], ["lower in default"]],
            [["where in"], ["where any"]],
        ]);

    public static readonly Family Constraints = new("an exclusion constraint", "role_grants",
        "SELECT conname::text, pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid = 'role_grants'::regclass",
        [
            Of("a column and the period", G.Exclusion(G.Equal(x => x.GranteeId).Overlaps(x => x.Period))),
            Of("another column and the period", G.Exclusion(G.Equal(x => x.RoleId).Overlaps(x => x.Period))),
            Of("two columns and the period", G.Exclusion(G.Equal(x => x.GranteeId).Equal(x => x.RoleId).Overlaps(x => x.Period))),
            Of("two columns, the other first", G.Exclusion(G.Equal(x => x.RoleId).Equal(x => x.GranteeId).Overlaps(x => x.Period))),
            Of("the period", G.Exclusion(G.Overlaps(x => x.Period))),
            Of("the period in SP-GiST", G.SpGistExclusion(x => x.Period)),
            Of("the period, adjacent", G.Exclusion(G.WithUncheckedOperator(x => x.Period, "-|-"))),
            Of("a column that differs", G.Exclusion(G.WithUncheckedOperator(x => x.GranteeId, "<>").Overlaps(x => x.Period))),
            Of("a column that differs, with a bang", G.Exclusion(G.WithUncheckedOperator(x => x.GranteeId, "!=").Overlaps(x => x.Period))),
            Of("deferred", G.Exclusion(G.Equal(x => x.GranteeId).Overlaps(x => x.Period), deferral: Deferral.InitiallyDeferred)),
            Of("deferrable", G.Exclusion(G.Equal(x => x.GranteeId).Overlaps(x => x.Period), deferral: Deferral.InitiallyImmediate)),
            Of("where null", G.Exclusion(G.Equal(x => x.GranteeId).Overlaps(x => x.Period), where: x => x.RevokedOn == null)),
            Of("where null by hand", G.Exclusion(G.Equal(x => x.GranteeId).Overlaps(x => x.Period), where: x => Sql.Raw<bool>("{RevokedOn} IS NULL"))),
            Of("where not null", G.Exclusion(G.Equal(x => x.GranteeId).Overlaps(x => x.Period), where: x => x.RevokedOn != null)),
            Of("where true", G.Exclusion(G.Equal(x => x.GranteeId).Overlaps(x => x.Period), where: x => true)),
            Of("a text", G.Exclusion(G.Equal(x => x.Note).Overlaps(x => x.Period))),
            Of("lower", G.Exclusion(G.Equal(x => x.Note!.ToLower()).Overlaps(x => x.Period))),
            Of("upper", G.Exclusion(G.Equal(x => x.Note!.ToUpper()).Overlaps(x => x.Period))),
            Of("a column by hand", G.Exclusion(G.Equal(x => Sql.Raw<int>("\"GranteeId\"")).Overlaps(x => x.Period))),
        ],
        [
            [["a column and the period", "a column by hand"], ["where true"]],
        ]);

    public static readonly Family Guards = new("a row guard", "dossiers",
        "SELECT tgname::text, pg_get_triggerdef(oid) FROM pg_trigger WHERE tgrelid = 'dossiers'::regclass",
        [
            Of("every row", D.DeleteGuard("o")),
            Of("every row, in public", D.DeleteGuard("o", functionSchema: "public")),
            Of("every row, in audit", D.DeleteGuard("o", functionSchema: "audit")),
            Of("locked", D.DeleteGuard("o", when: x => x.Locked)),
            Of("locked by hand", D.DeleteGuard("o", when: x => Sql.Raw<bool>("{Locked}"))),
            Of("locked, in audit", D.DeleteGuard("o", when: x => x.Locked, functionSchema: "audit")),
            Of("not locked", D.DeleteGuard("o", when: x => !x.Locked)),
            Of("closed", D.DeleteGuard("o", when: x => x.ClosedOn != null)),
            Of("open", D.DeleteGuard("o", when: x => x.ClosedOn == null)),
            Of("above 3 pages", D.DeleteGuard("o", when: x => x.Pages > 3)),
            Of("above 4 pages", D.DeleteGuard("o", when: x => x.Pages > 4)),
            Of("a status", D.DeleteGuard("o", when: x => x.Status == "Final")),
            Of("a status in lower case", D.DeleteGuard("o", when: x => x.Status!.ToLower() == "final")),
            Of("a status in", D.DeleteGuard("o", when: x => Sql.Raw<bool>("{Status} IN ('a', 'b')"))),
            Of("a status any", D.DeleteGuard("o", when: x => Sql.Raw<bool>("{Status} = ANY (ARRAY['a', 'b'])"))),
            // PostgreSQL keeps the condition of a trigger that is always true, as it keeps an index's not.
            Of("true", D.DeleteGuard("o", when: x => true)),
        ],
        [
            [["a status in"], ["a status any"]],
        ]);
}
