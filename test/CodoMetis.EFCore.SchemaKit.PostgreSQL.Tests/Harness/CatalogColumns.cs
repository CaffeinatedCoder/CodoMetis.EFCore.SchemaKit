using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// What the verifier makes of each column of the catalog's tables that hold what this package
/// declares (#593): compared, with a change by hand that shows it, or without effect on what the
/// object is there for, with the reason. <c>CatalogColumnsLiveTests</c> holds the table to the
/// server's own list of columns, so a column a new major brings has no row, and fails it.
/// </summary>
/// <remarks>
/// The readers' lists were written from what a declaration says, and not from what the catalog
/// holds: that is how a flag beside <c>indisvalid</c> was read by nobody and said by nobody.
/// </remarks>
internal static class CatalogColumns
{
    /// <param name="Table">The catalog's table.</param>
    /// <param name="Name">The column.</param>
    /// <param name="Finding">What is not present once it is changed by hand, each object with what the report says of it; null for a column without effect.</param>
    /// <param name="ByHand">The change. A column that is compared has one, and one without effect where a statement can change it alone.</param>
    /// <param name="Why">Why the column decides nothing the object is there for; null for one that is compared.</param>
    /// <param name="Since">The first major that has the column, of the majors tested.</param>
    public sealed record Column(string Table, string Name, string? Finding, string? ByHand, string? Why, int Since = 16)
    {
        public override string ToString() => $"{Table}.{Name}";
    }

    public const string Unique = "ux_role";
    public const string Hashed = "hx_role";
    public const string ByNote = "ix_note";
    public const string Lowered = "ix_lower";
    public const string When = "ix_when";
    public const string Deferred = "ex_deferred";
    public const string AtOnce = "ex_at_once";
    public const string Guard = "rc_closed";

    /// <summary>One of each kind of object, over what each column of the catalog can hold of one.</summary>
    public static void Model(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
        [
            pg.Unique(x => x.RoleId, nullsDistinct: false, fillFactor: 70, name: Unique),
            pg.Hash(x => x.RoleId, name: Hashed),
            pg.BTree(x => x.Note, name: ByNote),
            pg.BTree(x => x.Note!.ToLower(), name: Lowered),
            pg.BTree(x => x.GranteeId, where: x => x.RevokedOn == null, name: When),
            pg.Exclusion(pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), deferral: Deferral.InitiallyDeferred, name: Deferred),
            pg.Exclusion(pg.Overlaps(x => x.Period), where: x => x.GranteeId < 0, name: AtOnce),
        ]);
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Dossier>(dossier =>
        {
            dossier.ToTable("dossiers").Ignore(x => x.Entries);
            dossier.DeclarePostgres(pg => [pg.DeleteGuard(Guard, when: x => x.Locked)]);
        });
    }

    /// <summary>What the objects are there to refuse, each with its SQLSTATE: said of a database whose column "without effect" was changed.</summary>
    public static readonly (string Statement, string SqlState)[] Refused =
    [
        ("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (1, 7, 'empty'), (2, 7, 'empty')""", "23505"),
        ("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (1, 1, '[2026-01-01,2026-02-01)'), (1, 2, '[2026-01-01,2026-02-01)'); SET CONSTRAINTS ALL IMMEDIATE""", "23P01"),
        ("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (-1, 1, '[2026-01-01,2026-02-01)'), (-2, 2, '[2026-01-01,2026-02-01)')""", "23P01"),
        ("""INSERT INTO dossiers ("Locked", "Pages") VALUES (true, 1); DELETE FROM dossiers""", "23514"),
    ];

    private static string Index(string set, string name = Unique) => $"UPDATE pg_catalog.pg_index SET {set} WHERE indexrelid = '{name}'::regclass";
    private static string Constraint(string set, string name = Deferred) => $"UPDATE pg_catalog.pg_constraint SET {set} WHERE conname = '{name}'";
    private static string GuardSet(string set) => $"UPDATE pg_catalog.pg_trigger SET {set} WHERE tgname = '{Guard}'";
    private static string RecheckSet(string set) => $"UPDATE pg_catalog.pg_trigger SET {set} WHERE tgconstraint = (SELECT oid FROM pg_catalog.pg_constraint WHERE conname = '{Deferred}')";
    private static string Function(string set) => $"UPDATE pg_catalog.pg_proc SET {set} WHERE proname = '{PgRowConstraintFunction.FunctionName}'";
    private static string Class(string set, string name = "role_grants") => $"UPDATE pg_catalog.pg_class SET {set} WHERE relname = '{name}'";
    private static string Again(string name, string definition) => $"DROP INDEX {name}; CREATE {definition}";
    private static string AgainAs(string constraint, string definition) => $"ALTER TABLE role_grants DROP CONSTRAINT {constraint}, ADD CONSTRAINT {constraint} {definition}";
    private static string GuardAgain(string definition) => $"DROP TRIGGER {Guard} ON dossiers; CREATE TRIGGER {Guard} {definition}";

    private const string UniqueAsIs = "NULLS NOT DISTINCT WITH (fillfactor = 70)";
    private const string DeferredAsIs = """EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&)""";
    private const string CallsIt = "EXECUTE FUNCTION codometis_row_constraint()";

    /// <summary>The dossiers in partitions: the guard is on the table and a copy of it, which the server makes, on the partition.</summary>
    public const string PartitionedDossiers =
        $"""
        ALTER TABLE dossiers RENAME TO before; CREATE TABLE dossiers (LIKE before) PARTITION BY LIST ("Pages");
        CREATE TABLE dossiers_1 PARTITION OF dossiers FOR VALUES IN (1);
        CREATE TRIGGER {Guard} BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD."Locked") EXECUTE FUNCTION codometis_row_constraint();
        """;

    public static readonly Column[] All =
    [
        .. Of("pg_index",
        [
            Not("indexrelid", "The index's own OID, which its row is found by."),
            Is("indrelid", "table is public.other, declared role_grants", Unique, Again(Unique, $"""TABLE other ("RoleId" integer); CREATE UNIQUE INDEX {Unique} ON other ("RoleId") {UniqueAsIs}""")),
            Is("indnatts", "included columns is Note, declared none", Unique, Again(Unique, $"""UNIQUE INDEX {Unique} ON role_grants ("RoleId") INCLUDE ("Note") {UniqueAsIs}""")),
            Is("indnkeyatts", "keys is RoleId, GranteeId, declared RoleId", Unique, Again(Unique, $"""UNIQUE INDEX {Unique} ON role_grants ("RoleId", "GranteeId") {UniqueAsIs}""")),
            Is("indisunique", "uniqueness is not unique, declared unique", Unique, Index("indisunique = false")),
            Is("indnullsnotdistinct", "nulls is distinct, declared not distinct", Unique, Index("indnullsnotdistinct = false")),
            Is("indisprimary", "catalog is indisprimary=true, declared indisprimary=false", Unique, Index("indisprimary = true")),
            Is("indisexclusion", "catalog is indisexclusion=false, declared indisexclusion=true", AtOnce, Index("indisexclusion = false", AtOnce)),
            Is("indimmediate", "catalog is indimmediate=false, declared indimmediate=true", Unique, Index("indimmediate = false")),
            Not("indisclustered", "Which index CLUSTER orders the table by.", $"ALTER TABLE role_grants CLUSTER ON {Unique}"),
            Is("indisvalid", "validity is invalid, declared valid", Unique, Index("indisvalid = false")),
            Not("indcheckxmin", "Whether a transaction older than the index may read by it. Every new row reaches it and is checked.", Index("indcheckxmin = true")),
            Is("indisready", "catalog is indisready=false, declared indisready=true", Unique, Index("indisready = false")),
            Is("indislive", "catalog is indislive=false, declared indislive=true", Unique, Index("indislive = false")),
            Not("indisreplident", "What a logical replica identifies a row by.", $"ALTER TABLE role_grants REPLICA IDENTITY USING INDEX {Unique}"),
            Is("indkey", "keys is GranteeId, declared RoleId", Unique, Again(Unique, $"""UNIQUE INDEX {Unique} ON role_grants ("GranteeId") {UniqueAsIs}""")),
            Is("indcollation", "keys is Note COLLATE C, declared Note", ByNote, Again(ByNote, $"""INDEX {ByNote} ON role_grants ("Note" COLLATE "C")""")),
            Is("indclass", "keys is Note text_pattern_ops, declared Note", ByNote, Again(ByNote, $"""INDEX {ByNote} ON role_grants ("Note" text_pattern_ops)""")),
            Is("indoption", "keys is Note DESC, declared Note", ByNote, Again(ByNote, $"""INDEX {ByNote} ON role_grants ("Note" DESC)""")),
            Is("indexprs", """keys is (upper("Note")) text_ops, declared (lower("Note")) text_ops""", Lowered, Again(Lowered, $"""INDEX {Lowered} ON role_grants (upper("Note"))""")),
            Is("indpred", """condition is ("RevokedOn" IS NOT NULL), declared ("RevokedOn" IS NULL)""", When, Again(When, $"""INDEX {When} ON role_grants ("GranteeId") WHERE "RevokedOn" IS NOT NULL""")),
        ]),
        .. Of("pg_constraint",
        [
            Not("oid", "The constraint's own OID."),
            Gone("conname", Deferred, $"ALTER TABLE role_grants RENAME CONSTRAINT {Deferred} TO another"),
            Not("connamespace", "The schema of its table, which it is found through.", Constraint("connamespace = 'pg_catalog'::regnamespace")),
            Is("contype", "kind is a check constraint, declared an exclusion constraint", Deferred, AgainAs(Deferred, """CHECK ("RoleId" > 0)""")),
            Is("condeferrable", "deferral is not deferrable, declared deferrable, initially deferred", Deferred, AgainAs(Deferred, DeferredAsIs)),
            Is("condeferred", "deferral is deferrable, declared deferrable, initially deferred", Deferred, AgainAs(Deferred, DeferredAsIs + " DEFERRABLE")),
            Not("conenforced", "Of a foreign key and a check constraint: PostgreSQL takes no exclusion constraint that is not enforced, and does not ask the column for one.", Constraint("conenforced = false"), since: 18),
            Not("convalidated", "Of a foreign key, a check and a not-null constraint: whether the rows from before were checked. An exclusion constraint has an index, and building it checks them.", Constraint("convalidated = false")),
            Gone("conrelid", Deferred, $"ALTER TABLE role_grants DROP CONSTRAINT {Deferred}; CREATE TABLE other (LIKE role_grants); ALTER TABLE other ADD CONSTRAINT {Deferred} {DeferredAsIs} DEFERRABLE INITIALLY DEFERRED"),
            Not("contypid", "Of a domain's constraint."),
            Is("conindid", "access method is hash, declared gist | keys is RoleId WITH =, declared GranteeId WITH =, Period WITH && | catalog is indimmediate=true, indisexclusion=false, tgconstrindid=ex_deferred, declared indimmediate=false, indisexclusion=true, tgconstrindid=hx_role", Deferred, Constraint($"conindid = '{Hashed}'::regclass")),
            Not("conparentid", "The constraint a partition's is a copy of. The copies are found through their indexes.", Constraint("conparentid = 1")),
            Not("confrelid", OfAForeignKey), Not("confupdtype", OfAForeignKey), Not("confdeltype", OfAForeignKey), Not("confmatchtype", OfAForeignKey),
            Not("conislocal", Inherited, Constraint("conislocal = false")),
            Not("coninhcount", Inherited, Constraint("coninhcount = 1")),
            Not("connoinherit", Inherited, Constraint("connoinherit = false")),
            Not("conperiod", "WITHOUT OVERLAPS and PERIOD, of a key and a foreign key.", since: 18),
            Not("conkey", "The columns it depends on. A row is checked by its index's keys, which are compared.", Constraint("conkey = '{1}'")),
            Not("confkey", OfAForeignKey), Not("conpfeqop", OfAForeignKey), Not("conppeqop", OfAForeignKey), Not("conffeqop", OfAForeignKey), Not("confdelsetcols", OfAForeignKey),
            Is("conexclop", "keys is GranteeId WITH <>, Period WITH &&, declared GranteeId WITH =, Period WITH &&", Deferred, AgainAs(Deferred, """EXCLUDE USING gist ("GranteeId" WITH <>, "Period" WITH &&) DEFERRABLE INITIALLY DEFERRED""")),
            Not("conbin", "Of a check constraint."),
        ]),
        .. Of("pg_trigger",
        [
            Not("oid", "The trigger's own OID."),
            Gone("tgrelid", Guard, $"DROP TRIGGER {Guard} ON dossiers; CREATE TRIGGER {Guard} BEFORE DELETE ON role_grants FOR EACH ROW {CallsIt}"),
            Is("tgparentid", "enabled is not there on dossiers_1, declared enabled", Guard, PartitionedDossiers + "UPDATE pg_catalog.pg_trigger SET tgparentid = 0 WHERE tgrelid = 'dossiers_1'::regclass"),
            Gone("tgname", Guard, $"ALTER TRIGGER {Guard} ON dossiers RENAME TO another"),
            Is("tgfoid", "function is public.another, declared public.codometis_row_constraint", Guard, "CREATE FUNCTION another() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN OLD; END'; " + GuardAgain("""BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD."Locked") EXECUTE FUNCTION another()""")),
            Is("tgtype", "fires is BEFORE UPDATE OR DELETE FOR EACH ROW, declared BEFORE DELETE FOR EACH ROW", Guard, GuardAgain($"""BEFORE DELETE OR UPDATE ON dossiers FOR EACH ROW WHEN (OLD."Locked") {CallsIt}""")),
            Is("tgenabled", "enabled is disabled, declared enabled", Guard, $"ALTER TABLE dossiers DISABLE TRIGGER {Guard}"),
            Gone("tgisinternal", Guard, GuardSet("tgisinternal = true")),
            Not("tgconstrrelid", "The other table of a foreign key.", RecheckSet("tgconstrrelid = 'dossiers'::regclass")),
            Is("tgconstrindid", "catalog is tgconstrindid=-, declared tgconstrindid=ex_deferred", Deferred, RecheckSet("tgconstrindid = 0")),
            Is("tgconstraint", "trigger is not there, declared enabled", Deferred, RecheckSet("tgconstraint = 0")),
            Is("tgdeferrable", "catalog is tgdeferrable=false, declared tgdeferrable=true", Deferred, RecheckSet("tgdeferrable = false")),
            Is("tginitdeferred", "catalog is tginitdeferred=false, declared tginitdeferred=true", Deferred, RecheckSet("tginitdeferred = false")),
            Is("tgnargs", "arguments is 1, declared 0", Guard, GuardAgain("""BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD."Locked") EXECUTE FUNCTION codometis_row_constraint('no')""")),
            Is("tgattr", "catalog is tgattr=2, declared tgattr=", Deferred, RecheckSet("tgattr = '2'")),
            Not("tgargs", "The arguments themselves: with none counted (tgnargs) none is handed over.", GuardSet(@"tgargs = 'no\000'")),
            Is("tgqual", "condition is (NOT \"Locked\"), declared \"Locked\"", Guard, GuardAgain($"""BEFORE DELETE ON dossiers FOR EACH ROW WHEN (NOT OLD."Locked") {CallsIt}""")),
            Not("tgoldtable", OfATransition), Not("tgnewtable", OfATransition),
        ]),
        .. Of("pg_proc",
        [
            Not("oid", "The function's own OID."),
            FunctionIs("proname", "missing", "ALTER FUNCTION codometis_row_constraint() RENAME TO another", "; rc_closed: function is public.another, declared public.codometis_row_constraint"),
            FunctionIs("pronamespace", "missing", "CREATE SCHEMA other; ALTER FUNCTION codometis_row_constraint() SET SCHEMA other", "; rc_closed: function is other.codometis_row_constraint, declared public.codometis_row_constraint"),
            Not("proowner", "It runs with the rights of who deletes (prosecdef), not with its owner's.", "CREATE ROLE sk_another_owner; ALTER FUNCTION codometis_row_constraint() OWNER TO sk_another_owner"),
            FunctionIs("prolang", "language is internal, declared plpgsql | body is", "CREATE OR REPLACE FUNCTION codometis_row_constraint() RETURNS trigger LANGUAGE internal AS 'suppress_redundant_updates_trigger'"),
            Not("procost", InAQuery, "ALTER FUNCTION codometis_row_constraint() COST 5"),
            Not("prorows", InAQuery, Function("prorows = 5")),
            Not("provariadic", WithoutArguments),
            Not("prosupport", InAQuery),
            FunctionIs("prokind", "kind is procedure, declared function", Function("prokind = 'p'")),
            FunctionIs("prosecdef", "security is definer, declared invoker", "ALTER FUNCTION codometis_row_constraint() SECURITY DEFINER"),
            Not("proleakproof", InAQuery, "ALTER FUNCTION codometis_row_constraint() LEAKPROOF"),
            FunctionIs("proisstrict", "strict is yes, declared no", "ALTER FUNCTION codometis_row_constraint() STRICT"),
            FunctionIs("proretset", "returns a set is yes, declared no", Function("proretset = true")),
            FunctionIs("provolatile", "volatility is stable, declared volatile", "ALTER FUNCTION codometis_row_constraint() STABLE"),
            Not("proparallel", InAQuery, "ALTER FUNCTION codometis_row_constraint() PARALLEL SAFE"),
            FunctionIs("pronargs", "missing", Function("pronargs = 1")),
            Not("pronargdefaults", WithoutArguments),
            FunctionIs("prorettype", "returns is event_trigger, declared trigger", Function("prorettype = 'event_trigger'::regtype")),
            Not("proargtypes", WithoutArguments), Not("proallargtypes", WithoutArguments), Not("proargmodes", WithoutArguments), Not("proargnames", WithoutArguments), Not("proargdefaults", WithoutArguments),
            Not("protrftypes", "Transforms of an argument's type, for the languages that take them."),
            FunctionIs("prosrc", "body is BEGIN RETURN OLD; END, declared", "CREATE OR REPLACE FUNCTION codometis_row_constraint() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN OLD; END'"),
            Not("probin", "The file of a function in C.", Function("probin = 'no'")),
            Not("prosqlbody", "The body of a function in SQL, as a tree."),
            FunctionIs("proconfig", "settings is search_path=pg_catalog, declared none", "ALTER FUNCTION codometis_row_constraint() SET search_path = pg_catalog"),
            Not("proacl", "Who may execute it is asked when a trigger is created, not when it fires.", "REVOKE ALL ON FUNCTION codometis_row_constraint() FROM PUBLIC"),
        ]),
        .. Of("pg_class",
        [
            Not("oid", "Its own OID."),
            Gone("relname", Hashed, $"ALTER INDEX {Hashed} RENAME TO another"),
            Is("relnamespace", "missing", Guard, "CREATE SCHEMA other; ALTER TABLE dossiers SET SCHEMA other"),
            Not("reltype", OfTheTable), Not("reloftype", OfTheTable),
            Not("relowner", "Who may alter the table.", "CREATE ROLE sk_another_owner; ALTER TABLE role_grants OWNER TO sk_another_owner"),
            Is("relam", "access method is btree, declared hash", Hashed, Again(Hashed, $"""INDEX {Hashed} ON role_grants ("RoleId")""")),
            Not("relfilenode", WhereItIs), Not("reltablespace", WhereItIs),
            Not("relpages", ForThePlanner, Class("relpages = 5")), Not("reltuples", ForThePlanner, Class("reltuples = 5")), Not("relallvisible", ForThePlanner, Class("relallvisible = 5")),
            Not("relallfrozen", ForThePlanner, Class("relallfrozen = 5"), since: 18),
            Not("reltoastrelid", WhereItIs),
            Is("relhasindex", $"catalog is relhasindex=false, declared relhasindex=true", [AtOnce, Deferred, Hashed, Lowered, ByNote, When, Unique], Class("relhasindex = false")),
            Not("relisshared", "Of the catalog's own tables that all databases share."),
            Not("relpersistence", "Whether the table's rows outlive a crash. Its indexes are kept as it is, and check it as they did.", "ALTER TABLE role_grants SET UNLOGGED"),
            Is("relkind", "missing", Guard, "ALTER TABLE dossiers RENAME TO before; CREATE VIEW dossiers AS SELECT * FROM before"),
            Not("relnatts", OfTheTable), Not("relchecks", OfTheTable),
            Not("relhasrules", "A rule rewrites a statement before it touches a row. What is left of it meets the objects.", "CREATE RULE r AS ON UPDATE TO role_grants DO ALSO NOTIFY nobody"),
            Is("relhastriggers", "catalog is relhastriggers=false, declared relhastriggers=true", Guard, Class("relhastriggers = false", "dossiers")),
            Not("relhassubclass", "Whether a query looks for tables below it. The partitions are found through pg_inherits.", Class("relhassubclass = true")),
            Not("relrowsecurity", Rows, "ALTER TABLE role_grants ENABLE ROW LEVEL SECURITY"), Not("relforcerowsecurity", Rows, "ALTER TABLE role_grants FORCE ROW LEVEL SECURITY"),
            Not("relispopulated", "Of a materialized view."),
            Not("relreplident", "What a logical replica identifies a row by.", "ALTER TABLE role_grants REPLICA IDENTITY FULL"),
            Not("relispartition", "The partitions are found through pg_inherits."),
            Not("relrewrite", WhereItIs), Not("relfrozenxid", WhereItIs), Not("relminmxid", WhereItIs),
            Not("relacl", "Who may read and write the table.", "GRANT SELECT ON role_grants TO PUBLIC"),
            Is("reloptions", "storage parameters is fillfactor=80, declared fillfactor=70", Unique, $"ALTER INDEX {Unique} SET (fillfactor = 80)"),
            Not("relpartbound", "Which rows a partition has."),
        ]),
    ];

    /// <summary>One flag the reader asks of a partition's copy.</summary>
    /// <param name="Flag">The flag, by its name in the reader's statement.</param>
    /// <param name="ByHand">The change, on the partition alone.</param>
    /// <param name="Finding">What the report says then, in full.</param>
    public sealed record OfACopy(string Flag, string ByHand, string Finding);

    private static OfACopy Flag(string flag, string set, string update, string created, string partition, string? held = null)
        => new(flag, update.Replace("{set}", set, StringComparison.Ordinal), $"catalog is {held ?? $"{flag}=false"} on {partition}, declared {created}");

    private const string OfTheCopy = "UPDATE pg_catalog.pg_index SET {set} WHERE indrelid = 'role_grants_7'::regclass";
    private const string TheCopy = "(SELECT indexrelid FROM pg_catalog.pg_index WHERE indrelid = 'role_grants_7'::regclass)";

    private static OfACopy OfIndex(string flag, bool created = true)
        => Flag(flag, $"{flag} = {(created ? "false" : "true")}", OfTheCopy, $"{flag}={(created ? "true" : "false")}", "role_grants_7", $"{flag}={(created ? "false" : "true")}");

    /// <summary>What is read of the copy of a unique index on <c>role_grants_7</c>.</summary>
    public static readonly OfACopy[] CopiesOfAnIndex =
    [
        OfIndex("indisready"), OfIndex("indislive"), OfIndex("indimmediate"), OfIndex("indisexclusion", created: false),
        OfIndex("indisvalid"), OfIndex("indisunique"), OfIndex("indnullsnotdistinct", created: false),
        Flag("indoption", "indoption = '1'", OfTheCopy, "indoption=0", "role_grants_7", "indoption=1"),
        Flag("relhasindex", "relhasindex = false", "UPDATE pg_catalog.pg_class SET {set} WHERE oid = 'role_grants_7'::regclass", "relhasindex=true", "role_grants_7"),
        Flag("attoptions", "attoptions = '{siglen=64}'", "UPDATE pg_catalog.pg_attribute SET {set} WHERE attrelid = " + TheCopy, "attoptions=none", "role_grants_7", "attoptions=siglen=64"),
        new("reloptions", "UPDATE pg_catalog.pg_class SET reloptions = '{fillfactor=20}' WHERE oid = " + TheCopy, "storage parameters is fillfactor=20 on role_grants_7, declared none"),
    ];

    private const string OfTheConstraint = "UPDATE pg_catalog.pg_constraint SET {set} WHERE conrelid = 'role_grants_7'::regclass AND contype = 'x'";
    private const string OfTheRecheck = "UPDATE pg_catalog.pg_trigger SET {set} WHERE tgconstraint = (SELECT oid FROM pg_catalog.pg_constraint WHERE conrelid = 'role_grants_7'::regclass AND contype = 'x')";

    /// <summary>What is read of the copy of a deferred exclusion constraint on <c>role_grants_7</c>, and of the trigger that one is checked through.</summary>
    public static readonly OfACopy[] CopiesOfAConstraint =
    [
        // The index's and the recheck's own word for each is another column, and they go by that.
        Flag("condeferrable", "condeferrable = false", OfTheConstraint, "indimmediate=true, condeferrable=true", "role_grants_7", "indimmediate=false on role_grants_7, condeferrable=false"),
        Flag("condeferred", "condeferred = false", OfTheConstraint, "condeferred=true, tginitdeferred=false", "role_grants_7", "condeferred=false on role_grants_7, tginitdeferred=true"),
        Flag("conexclop", "conexclop = '{1,2}'", OfTheConstraint, "conexclop={96,3888}", "role_grants_7", "conexclop={1,2}"),
        Flag("relhastriggers", "relhastriggers = false", "UPDATE pg_catalog.pg_class SET {set} WHERE oid = 'role_grants_7'::regclass", "relhastriggers=true", "role_grants_7"),
        new("tgenabled", OfTheRecheck.Replace("{set}", "tgenabled = 'R'", StringComparison.Ordinal), "trigger is enabled on a replica only on role_grants_7, declared enabled"),
        Flag("tgtype", "tgtype = 5", OfTheRecheck, "tgtype=21", "role_grants_7", "tgtype=5"),
        Flag("tgfoid", "tgfoid = 'pg_catalog.suppress_redundant_updates_trigger'::regproc", OfTheRecheck, "tgfoid=unique_key_recheck", "role_grants_7", "tgfoid=suppress_redundant_updates_trigger"),
        Flag("tgdeferrable", "tgdeferrable = false", OfTheRecheck, "tgdeferrable=true", "role_grants_7"),
        Flag("tginitdeferred", "tginitdeferred = false", OfTheRecheck, "tginitdeferred=true", "role_grants_7"),
        Flag("tgconstrindid", "tgconstrindid = 0", OfTheRecheck, "tgconstrindid=\"role_grants_7_GranteeId_Period_excl\"", "role_grants_7", "tgconstrindid=-"),
        Flag("tgattr", "tgattr = '2'", OfTheRecheck, "tgattr=", "role_grants_7", "tgattr=2"),
        Flag("tgqual", "tgqual = (SELECT adbin FROM pg_catalog.pg_attrdef LIMIT 1)", OfTheRecheck, "tgqual=none", "role_grants_7", "tgqual=a condition"),
    ];

    private const string OfTheGuard = "UPDATE pg_catalog.pg_trigger SET {set} WHERE tgrelid = 'dossiers_1'::regclass";

    /// <summary>What is read of the copy of a guard on <c>dossiers_1</c>, which is two tables down.</summary>
    public static readonly OfACopy[] CopiesOfAGuard =
    [
        Flag("relhastriggers", "relhastriggers = false", "UPDATE pg_catalog.pg_class SET {set} WHERE oid = 'dossiers_1'::regclass", "relhastriggers=true", "dossiers_1"),
        // As on the table itself, a trigger that fires always was altered.
        new("tgenabled", $"ALTER TABLE dossiers_1 ENABLE ALWAYS TRIGGER {Guard}", "enabled is enabled always on dossiers_1, declared enabled"),
        Flag("tgtype", "tgtype = 7", OfTheGuard, "tgtype=11", "dossiers_1", "tgtype=7"),
        Flag("tgfoid", "tgfoid = 'pg_catalog.suppress_redundant_updates_trigger'::regproc", OfTheGuard, "tgfoid=codometis_row_constraint", "dossiers_1", "tgfoid=suppress_redundant_updates_trigger"),
        Flag("tgnargs", "tgnargs = 1", OfTheGuard, "tgnargs=0", "dossiers_1", "tgnargs=1"),
    ];

    private const string OfAForeignKey = "Of a foreign key.";
    private const string Inherited = "How it came to a table that inherits, and whether one does.";
    private const string OfATransition = "The name of a transition table, which neither a trigger before a row nor the recheck of a constraint reads.";
    private const string InAQuery = "Of a function in a query: a trigger's is called whatever it says.";
    private const string WithoutArguments = "Of a function with arguments, and it has none (pronargs).";
    private const string OfTheTable = "What the table is made of, which is the table's and no object's on it.";
    private const string WhereItIs = "Where and how its pages are kept.";
    private const string ForThePlanner = "What the planner takes the size to be.";
    private const string Rows = "Which rows a role sees. A constraint is checked against every row all the same.";

    private static IEnumerable<Column> Of(string table, Column[] columns) => columns.Select(column => column with { Table = table });

    private static Column Is(string name, string finding, string of, string byHand) => new("", name, $"{of}: {finding}", byHand, null);
    private static Column Is(string name, string finding, string[] of, string byHand) => new("", name, string.Join("; ", of.Select(one => $"{one}: {finding}")), byHand, null);
    private static Column FunctionIs(string name, string finding, string byHand, string and = "") => new("", name, $"public.{PgRowConstraintFunction.FunctionName}: {finding}{and}", byHand, null);
    private static Column Gone(string name, string of, string byHand) => new("", name, $"{of}: missing", byHand, null);
    private static Column Not(string name, string why, string? byHand = null, int since = 16) => new("", name, null, byHand, why, since);
}
