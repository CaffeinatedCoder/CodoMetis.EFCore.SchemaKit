using System.Text;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// One key of an index, as the database holds it. What PostgreSQL does unasked is not in it: an
/// ascending key has its nulls last and a descending one first, and the catalog says neither,
/// so two keys that state it or not are one key here.
/// </summary>
/// <param name="Target">The column, or the expression without parentheses of its own.</param>
/// <param name="Collation">The collation, where one is stated and is not the column's own.</param>
/// <param name="CollationSchema">The schema the collation was named in, where one was stated (#212).</param>
/// <param name="OpClass">The operator class, where one is stated.</param>
/// <param name="OpClassSchema">The schema the operator class was named in, where one was stated (#212).</param>
/// <param name="Descending">Whether the key is ordered downwards. Of a B-tree key only.</param>
/// <param name="NullsFirst">Whether nulls come first: stated, or what the direction brings.</param>
/// <param name="CollationInTheModel">
/// The collation the key has in the model where <paramref name="Collation" /> says none: the stated
/// one that is its column's own, or its column's. Not compared: it is no part of what is created,
/// and the verifier holds the index to it (#594).
/// </param>
/// <param name="StoreType">The type of the property the key is, where it names an operator class: what <c>Check</c> judges the class by. Not compared.</param>
internal sealed record PgIndexKey(
    SqlFragment Target, SqlName? Collation, SqlName? CollationSchema, SqlName? OpClass, SqlName? OpClassSchema, bool Descending, bool NullsFirst,
    Operational<SqlName?> CollationInTheModel, Operational<string?> StoreType);

/// <summary>A storage parameter that was given.</summary>
/// <param name="Name">PostgreSQL's name for it.</param>
/// <param name="Value">Its value as it is written: a number, <c>on</c> or <c>off</c>, a word.</param>
internal sealed record PgStorageParameter(SqlName Name, SqlFragment Value);

/// <summary>An index as the database holds it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The index's name, with the table's schema: an index is a relation of the schema its table is in.</param>
/// <param name="Method">The access method.</param>
/// <param name="IsUnique">Whether no two rows the index covers may share a key.</param>
/// <param name="NullsNotDistinct">Whether two rows with a null in the key share it. Of a unique index only.</param>
/// <param name="Keys">Each key: its column or expression, then its collation, its operator class and its order, each where it is stated and not the default (a collation: not the column's own).</param>
/// <param name="Include">The columns carried without being keys.</param>
/// <param name="Parameters">The storage parameters that were given.</param>
/// <param name="Where">The condition, or the empty fragment.</param>
/// <param name="Extension">
/// The extension the index cannot be created without, or null. Not compared: it says how the
/// index comes to be, and an index that is there needs nothing done for it.
/// </param>
/// <param name="Concurrently">
/// Whether the index is built with <c>CONCURRENTLY</c>. Not compared: an index built either way
/// is the same index.
/// </param>
internal sealed record PgIndexDescriptor(
    TableRef Table,
    QualifiedName Name,
    SqlName Method,
    bool IsUnique,
    bool NullsNotDistinct,
    ValueList<PgIndexKey> Keys,
    ValueList<SqlFragment> Include,
    ValueList<PgStorageParameter> Parameters,
    SqlFragment Where,
    Operational<BaseObject?> Extension,
    Operational<bool> Concurrently) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies =>
    [
        .. Keys.Select(key => key.Target).Concat(Include).Append(Where).SelectMany(part => part.Dependencies).Distinct(),
        .. Extension.Value is { } extension ? new Dependency[] { new Dependency.OnBaseObject(extension) } : [],
    ];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// Renders <see cref="PgIndex" />: a plain <c>CREATE INDEX</c>, a drop by the qualified name, a
/// rename in place. And reads the catalog for one, for the verifier.
/// </summary>
internal sealed class PgIndexContributor(SchemaContributorDependencies dependencies, IDesignTimeModel own)
    : SchemaContributor<PgIndex, PgIndexDescriptor>(dependencies), ICatalogProbe
{
    public Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
        => PgCatalogProbe.IndexesAsync(
            [.. objects.Cast<PgIndexDescriptor>()],
            context,
            // The index as this contributor creates it, on the shadow of its table. Built in
            // the migration's own way: a shadow is rolled back with the transaction it is in.
            index => context.Statements(sql =>
            {
                var shadow = PgShadow.Of(index.Table, sql.Dialect);
                Create(index with { Table = shadow, Name = shadow.Qualify(index.Name.Name), Concurrently = new Operational<bool>(false) }, sql);
            }),
            cancellationToken);

    // Ahead of the exclusion constraints, as EF Core writes its indexes ahead of nothing that
    // needs them: neither kind reads the other.
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    // What every method's key has, and what a B-tree key has besides.
    private readonly record struct Key(
        KeyTarget Target, string? Collation, string? CollationSchema, string? OpClass, string? OpClassSchema, bool Descending = false, NullOrder? Nulls = null);

    private static List<Key> KeysOf(PgIndex declaration) => declaration switch
    {
        PgIndex.BTree index  => [.. index.Keys.Select(key => new Key(key.Target, key.Collation, key.CollationSchema, key.OpClass?.Name, key.OpClass?.Schema, key.Descending, key.Nulls))],
        PgIndex.Hash index   => [new Key(index.Key.Target, index.Key.Collation, index.Key.CollationSchema, index.Key.OpClass?.Name, index.Key.OpClass?.Schema)],
        PgIndex.Gist index   => [.. index.Keys.Select(key => new Key(key.Target, key.Collation, key.CollationSchema, key.OpClass?.Name, key.OpClass?.Schema))],
        PgIndex.SpGist index => [new Key(index.Key.Target, index.Key.Collation, index.Key.CollationSchema, index.Key.OpClass?.Name, index.Key.OpClass?.Schema)],
        PgIndex.Gin index    => [.. index.Keys.Select(key => new Key(key.Target, key.Collation, key.CollationSchema, key.OpClass?.Name, key.OpClass?.Schema))],
        PgIndex.Brin index   => [.. index.Keys.Select(key => new Key(key.Target, key.Collation, key.CollationSchema, key.OpClass?.Name, key.OpClass?.Schema))],
    };

    private static ValueList<string> IncludeOf(PgIndex declaration) => declaration switch
    {
        PgIndex.BTree index  => index.Include,
        PgIndex.Gist index   => index.Include,
        PgIndex.SpGist index => index.Include,
        PgIndex.Hash or PgIndex.Gin or PgIndex.Brin => [],
    };

    // Each parameter under PostgreSQL's own name, in one order, and only where it was given: a
    // parameter that is not stated is the server's to decide, and the catalog does not hold it.
    private static IEnumerable<PgStorageParameter> ParametersOf(PgIndex declaration, SchemaSql sql)
    {
        PgStorageParameter? Number(SqlName name, int? value) => value is { } number ? new(name, sql.Fragment($"{number}")) : null;
        PgStorageParameter? Flag(SqlName name, bool? value) => value is { } flag ? new(name, flag ? sql.Fragment($"on") : sql.Fragment($"off")) : null;
        SqlName Name(string name) => sql.Dialect.Name(name);

        // A parameter's value is a word of PostgreSQL's own and no name. Written as a name, on
        // was a reserved word where a name stands, and came out delimited (issue 284): the
        // server takes "on" there too, and the catalog then holds the quotes' content, but the
        // statement was another text. The three words are this package's to write.
        SqlFragment Word(GistBuffering buffering)
            => buffering == GistBuffering.On ? sql.Fragment($"on") : buffering == GistBuffering.Off ? sql.Fragment($"off") : sql.Fragment($"auto");

        PgStorageParameter?[] parameters = declaration switch
        {
            PgIndex.BTree index  => [Number(Name("fillfactor"), index.FillFactor), Flag(Name("deduplicate_items"), index.DeduplicateItems)],
            PgIndex.Hash index   => [Number(Name("fillfactor"), index.FillFactor)],
            PgIndex.Gist index   =>
            [
                Number(Name("fillfactor"), index.FillFactor),
                index.Buffering is { } buffering ? new(Name("buffering"), Word(buffering)) : null,
            ],
            PgIndex.SpGist index => [Number(Name("fillfactor"), index.FillFactor)],
            PgIndex.Gin index    => [Flag(Name("fastupdate"), index.FastUpdate), Number(Name("gin_pending_list_limit"), index.PendingListLimit)],
            PgIndex.Brin index   => [Number(Name("pages_per_range"), index.PagesPerRange), Flag(Name("autosummarize"), index.Autosummarize)],
        };

        return parameters.OfType<PgStorageParameter>();
    }

    protected override PgIndexDescriptor Resolve(PgIndex declaration, TableResolver resolver)
    {
        var sql = resolver.Sql;
        var keys = KeysOf(declaration);

        // The keys as the resolver returns them, before anything is written around them: a default
        // name is built from what each one carries for it, which is not its SQL.
        var targets = keys
            .Select(key => key.Target switch
            {
                KeyTarget.Column column     => resolver.Column(column.Path),
                KeyTarget.Template template => resolver.Template(template.Sql),
            })
            .ToList();

        var name = resolver.Name(declaration.Name, "IX", targets);

        // What the server would refuse of the index is said of its first key, which is in the
        // statement that creates it: of the own model it is a finding, and a snapshot is read (#545).
        targets = targets.With(PgJsonMembers.NotImmutable(
            resolver,
            own.Model,
            [.. keys.SelectMany(key => PgJsonMembers.PathsOf(key.Target)), .. declaration.Where is { } condition ? PgJsonMembers.PathsOf(condition.Template) : []],
            PgStrings.TheIndex(name.Name)));

        return new PgIndexDescriptor(
            resolver.Table,
            resolver.Table.Qualify(name),
            resolver.Dialect.Name(declaration.Kind),
            declaration is PgIndex.BTree { Unique: not null },
            declaration is PgIndex.BTree { Unique.NullsDistinct: false },
            [.. keys.Select((key, index) =>
            {
                // A collation that is the column's own is not kept apart from none (#285): the
                // index takes the column's collation unasked, and the catalog holds one index for
                // both. Only a column's is known here, never an expression's, and never under a
                // schema the key names (#212). The names are asked of the dialect either way, so
                // one the server would shorten is a finding as before.
                var collation = key.Collation is { } stated ? resolver.Dialect.Collation(stated) : null;
                var collationSchema = key.CollationSchema is { } inSchema ? resolver.Dialect.Name(inSchema) : null;
                var folded = key.Collation is { } own && PgCollations.IsTheColumns(own, key.CollationSchema, key.Target, targets[index], resolver);

                // Folded away, a collation is in no statement, and what was said against its name
                // would go with it: the key says it instead (#545).
                return new PgIndexKey(
                    folded && collation?.Finding is { } said ? targets[index].WithFinding(said) : targets[index],
                    folded ? null : collation,
                    folded ? null : collationSchema,
                    // A class named with its schema and one named without are two descriptors,
                    // also where the search path finds the second in the first's schema: which
                    // schema that is, only a connection says (#212). The diff between them is a
                    // rebuild that was not needed, as for a class that is its type's default.
                    key.OpClass is { } opClass ? resolver.Dialect.Name(opClass) : null,
                    key.OpClassSchema is { } classSchema ? resolver.Dialect.Name(classSchema) : null,
                    key.Descending,
                // What PostgreSQL does unasked is not kept apart from what was stated: an
                // ascending key has its nulls last and a descending one first, and the catalog
                // says neither. Kept apart, a key that says so would be another index than one
                // that does not, and the database holds one index for both.
                    NullsFirst: key.Descending ? key.Nulls != NullOrder.Last : key.Nulls == NullOrder.First,
                    CollationInTheModel: new(folded ? collation : collation is null ? PgCollations.OfItsColumn(key.Target, targets[index], resolver) : null),
                    StoreType: new(key is { OpClass: not null, Target: KeyTarget.Column classed } ? resolver.StoreType(classed.Path) : null));
            })],
            [.. IncludeOf(declaration).Select(path => resolver.Column(path).As(ColumnRole.Included) is { IsColumn: false } member
                ? member.WithFinding(new IncludedMember(PgStrings.TheIndex(name.Name), path))
                : resolver.Column(path).As(ColumnRole.Included))],
            [.. ParametersOf(declaration, sql)],
            declaration.Where is { } where ? resolver.Template(where.Template).As(ColumnRole.Condition) : SqlFragment.Empty,
            new Operational<BaseObject?>(NeedsBtreeGist(declaration, resolver) ? PgExclusionContributor.BtreeGistOf(resolver.Dialect) : null),
            new Operational<bool>(declaration.Concurrently));
    }

    // The rule of an exclusion constraint, for what an index can say: under GiST a column whose
    // type has no GiST operator class of its own needs btree_gist, unless the key names a class,
    // which may be anyone's. An expression's type is not known here, so it is the model's to
    // declare the extension for one.
    private static bool NeedsBtreeGist(PgIndex declaration, TableResolver resolver)
        => declaration is PgIndex.Gist gist
           && gist.Keys.Any(key => key is { Target: KeyTarget.Column column, OpClass: null }
                                   && !PgExclusionContributor.HasGistOperatorClass(resolver.StoreType(column.Path)));

    // No IF NOT EXISTS: a name that is taken fails (42P07) and nothing is passed over. The index
    // is created in its table's schema, so the statement names it without one; PostgreSQL has no
    // syntax for another. B-tree is what PostgreSQL takes when no method is named, and so no
    // method is named for it.
    protected override void Create(PgIndexDescriptor descriptor, SchemaSql sql)
    {
        var unique = descriptor.IsUnique ? sql.Fragment($"UNIQUE ") : SqlFragment.Empty;
        var method = descriptor.Method.Name == "btree" ? SqlFragment.Empty : sql.Fragment($" USING {descriptor.Method}");
        var include = descriptor.Include.Count > 0 ? sql.Fragment($" INCLUDE ({sql.List(descriptor.Include)})") : SqlFragment.Empty;
        var nulls = descriptor.NullsNotDistinct ? sql.Fragment($" NULLS NOT DISTINCT") : SqlFragment.Empty;
        var with = descriptor.Parameters.Count > 0
            ? sql.Fragment($" WITH ({sql.List(descriptor.Parameters.Select(parameter => sql.Fragment($"{parameter.Name} = {parameter.Value}")))})")
            : SqlFragment.Empty;
        var where = descriptor.Where.IsEmpty ? SqlFragment.Empty : sql.Fragment($" WHERE {descriptor.Where}");

        // CONCURRENTLY cannot run in a transaction, so the statement is written outside the
        // migration's. It is how the index is built and no part of the descriptor's equality:
        // an index built either way is the same index.
        var concurrently = descriptor.Concurrently.Value ? sql.Fragment($"CONCURRENTLY ") : SqlFragment.Empty;

        sql.Statement(
            $"CREATE {unique}INDEX {concurrently}{descriptor.Name.Name} ON {descriptor.Table}{method} ({sql.List(descriptor.Keys.Select(key => Written(key, sql)))}){include}{nulls}{with}{where}",
            suppressTransaction: descriptor.Concurrently.Value);
    }

    // A column stands bare and everything else in parentheses of its own, which is what
    // PostgreSQL's grammar asks of a key. What the declaration held does not say which: a path
    // into a JSON document is a column there and an expression here. The order is written
    // where it is not the one PostgreSQL has anyway.
    private static SqlFragment Written(PgIndexKey key, SchemaSql sql)
    {
        var target = key.Target.IsColumn ? key.Target : sql.Fragment($"({key.Target})");

        // A schema stands before its name, each written as the dialect writes a name the
        // database defines: COLLATE extensions.note_c, extensions.gin_trgm_ops (#212).
        if (key.Collation is { } collation)
            target = key.CollationSchema is { } collationSchema
                ? sql.Fragment($"{target} COLLATE {collationSchema}.{collation}")
                : sql.Fragment($"{target} COLLATE {collation}");
        if (key.OpClass is { } opClass)
            target = key.OpClassSchema is { } classSchema
                ? sql.Fragment($"{target} {classSchema}.{opClass}")
                : sql.Fragment($"{target} {opClass}");

        return (key.Descending, key.NullsFirst) switch
        {
            (false, true)  => sql.Fragment($"{target} NULLS FIRST"),
            (false, false) => target,
            (true, false)  => sql.Fragment($"{target} DESC NULLS LAST"),
            (true, true)   => sql.Fragment($"{target} DESC"),
        };
    }

    // By its qualified name: without the schema PostgreSQL takes the first index of that name on
    // the search path, which may be another schema's. No IF EXISTS: an index that is gone already
    // is a database that differs from the snapshot.
    protected override void Drop(PgIndexDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP INDEX {descriptor.Name}");

    // A rename, and a rebuild for everything else (decided with issue 27). PostgreSQL can set a
    // storage parameter in place, which leaves the pages that are there as they were: the index
    // would not be the one a new database gets.
    protected override SchemaChange Plan(PgIndexDescriptor from, PgIndexDescriptor to, SchemaSql sql)
    {
        if (from.WithName(to.Name).Equals(to))
        {
            // The new name without a schema: a rename leaves the index in the schema it is in.
            sql.Statement($"ALTER INDEX {from.Name} RENAME TO {to.Name.Name}");
            return new SchemaChange.InPlace();
        }

        if (!to.Concurrently.Value) return new SchemaChange.Rebuild();

        // Built concurrently, a rebuild is no drop and create (issue 213). The build runs outside
        // the migration's transaction, so a drop written ahead of it is committed before it
        // begins: until it ends the table has no such index, a unique one checks nothing, and
        // when the build fails the index that was there is gone. So the new index is built
        // beside the old one, and the old one goes only once the new one is there. The drop and
        // the rename that follow are in one transaction: no moment has neither index, and none
        // has the new one under another name than the model's.
        //
        // The two have one name here: an index that changes its name and what it is at once is
        // no pair to the planner but one index dropped and another created, in that order.
        var beside = to with { Name = to.Name with { Name = Beside(to.Name.Name, sql.Dialect) } };
        Create(beside, sql);
        Drop(from, sql);
        sql.Statement($"ALTER INDEX {beside.Name} RENAME TO {to.Name.Name}");

        return new SchemaChange.InPlace();
    }

    /// <summary>What PostgreSQL itself puts behind the name of an index it builds beside another, in <c>REINDEX CONCURRENTLY</c>.</summary>
    internal const string BesideSuffix = "_ccnew";

    // The name the new index has while the old one is still there. PostgreSQL's own suffix for
    // the same thing: a build that failed leaves an invalid index of that name, which is what
    // its documentation tells an operator to look for and drop. A name too long to take the
    // suffix is cut, at a character, to the bytes PostgreSQL keeps; two indexes whose names then
    // come out alike fail at the second build (42P07) and replace nothing, and so does a name
    // something else holds. A model that states a shorter limit of its own does not shorten it
    // further: the name is the server's to keep, for the time of the migration alone, and is no
    // name of the model's.
    private static Identifier Beside(Identifier name, ISchemaDialect dialect)
    {
        var limit = NpgsqlSchemaDialect.DefaultMaxIdentifierLength - BesideSuffix.Length;
        var kept = name.Name;
        while (Encoding.UTF8.GetByteCount(kept) > limit)
            kept = kept[..^(char.IsLowSurrogate(kept[^1]) ? 2 : 1)];

        return dialect.Identifier(kept + BesideSuffix);
    }

    // What PostgreSQL does is the package's one table's to say, not this contributor's.
    protected override Impact ImpactOf(PgIndexDescriptor descriptor, BaseChange change)
        => PgImpact.Of(PgObjectKind.Index, descriptor.Dependencies, change);

    // A line break inside a quote the dialect cannot write otherwise (#514, #541), of the context's
    // own model alone: Create refuses none, since the way back from a migration creates the
    // snapshot's index again. Only SQL written by hand has one; a name never does.
    // PostgreSQL keeps any number of indexes on a table, and a name taken twice is the kernel's to find.
    // And what the server takes no index of for a column's type or for a column that is not stored (#560).
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<PgIndex, PgIndexDescriptor> model)
        => model.Objects.SelectMany(item => PgCarried.Findings(item.Table!, item.Description, PartsOf(item.Declaration))
            .Concat(PgKeyTypes.OfAnIndex(item.Table!, item.Description, item.Declaration.Kind, StatedKeys(item.Declaration, item.Descriptor)))
            .Concat(ClassesNotTaken(item))
            .Concat(PgKeyTypes.VirtualColumns(item.Table!, item.Description, item.Descriptor.Dependencies)));

    // An operator class of PostgreSQL's own on a key whose type does not take it. A class or a type
    // this package does not know is the server's to judge, and so is a class named in a schema that
    // is not the catalog's. And so is a column of a table that is excluded from migrations: the model
    // does not create it, so it may be of another type (#660). A member of a document is judged there
    // too: its type is what the statement casts it to, whatever the column is.
    private static IEnumerable<SchemaDiagnostic> ClassesNotTaken(CheckedObject<PgIndex, PgIndexDescriptor> item)
        => from pair in KeysOf(item.Declaration).Zip(item.Descriptor.Keys)
           let stated = pair.First
           let key = pair.Second
           where stated is { Target: KeyTarget.Column, OpClass: not null } && key.StoreType.Value is not null
           where !(key.Target.IsColumn && item.Table!.IsExcludedFromMigrations)
           where PgOperatorClasses.Refuses(item.Declaration.Kind, stated.OpClass!, stated.OpClassSchema, key.StoreType.Value!)
           select new OperatorClassNotTaken(
               PgStrings.TheIndex(item.Descriptor.Name.Name.Name), stated.OpClassSchema is { } schema ? $"{schema}.{stated.OpClass}" : stated.OpClass!,
               item.Declaration.Kind, ((KeyTarget.Column)stated.Target).Path, key.StoreType.Value!);

    private static IEnumerable<PgStatedKey> StatedKeys(PgIndex declaration, PgIndexDescriptor index)
        => KeysOf(declaration).Zip(index.Keys, (stated, key) => new PgStatedKey(stated.Target, key.Target, stated.OpClass is not null, stated.Collation));

    // The included columns are properties, and hold no SQL of anyone's.
    private static IEnumerable<(string, SqlTemplate?)> PartsOf(PgIndex index)
        => [.. KeysOf(index).Select(key => ("key", PgCarried.Of(key.Target))), ("condition", index.Where?.Template)];

    // An index is a relation: its name is unique within its schema, among tables, views,
    // sequences and every other index.
    protected override IEnumerable<NameClaim> Claims(PgIndexDescriptor descriptor)
        => [new NameClaim(PgNameKinds.Relation, new SchemaScope.Schema(descriptor.Name.Schema), descriptor.Name.Name)];
}

/// <summary>
/// Which of PostgreSQL's own operator classes a column's type does not take. It answers only
/// where both are known: a class an extension brings, and a type the model names that is not on
/// the list (a domain, an enum, an extension's type), are the server's to judge.
/// </summary>
/// <remarks>
/// Each answer is held against the server: <c>PgIndexLiveTests</c> creates an index for every
/// pair of a class and a type listed here, on PostgreSQL 16 and 18, and compares.
/// </remarks>
internal static class PgOperatorClasses
{
    private enum Family
    {
        Text,
        Varchar,
        Character,
        Jsonb,
        TsVector,
        Network,
        Range,
        Multirange,
        Array,
        Other,
    }

    // The store types Npgsql gives the CLR types it maps, by their names without a length.
    private static readonly Dictionary<string, Family> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["text"] = Family.Text,
        ["character varying"] = Family.Varchar,
        ["varchar"] = Family.Varchar,
        ["character"] = Family.Character,
        ["bpchar"] = Family.Character,
        ["jsonb"] = Family.Jsonb,
        ["tsvector"] = Family.TsVector,
        ["inet"] = Family.Network,
        ["cidr"] = Family.Network,
        ["int4range"] = Family.Range,
        ["int8range"] = Family.Range,
        ["numrange"] = Family.Range,
        ["daterange"] = Family.Range,
        ["tsrange"] = Family.Range,
        ["tstzrange"] = Family.Range,
        ["int4multirange"] = Family.Multirange,
        ["int8multirange"] = Family.Multirange,
        ["nummultirange"] = Family.Multirange,
        ["datemultirange"] = Family.Multirange,
        ["tsmultirange"] = Family.Multirange,
        ["tstzmultirange"] = Family.Multirange,
        ["smallint"] = Family.Other,
        ["integer"] = Family.Other,
        ["bigint"] = Family.Other,
        ["boolean"] = Family.Other,
        ["numeric"] = Family.Other,
        ["real"] = Family.Other,
        ["double precision"] = Family.Other,
        ["uuid"] = Family.Other,
        ["date"] = Family.Other,
        ["time without time zone"] = Family.Other,
        ["timestamp without time zone"] = Family.Other,
        ["timestamp with time zone"] = Family.Other,
        ["interval"] = Family.Other,
        ["bytea"] = Family.Other,
        ["json"] = Family.Other,
    };

    private static readonly Dictionary<(string Method, string Class), Family[]> Classes = new()
    {
        [("btree", "text_pattern_ops")] = [Family.Text, Family.Varchar],
        [("btree", "varchar_pattern_ops")] = [Family.Text, Family.Varchar],
        // Measured: the server takes this one for text too, and text_pattern_ops for no character(n).
        [("btree", "bpchar_pattern_ops")] = [Family.Text, Family.Varchar, Family.Character],
        [("gin", "jsonb_ops")] = [Family.Jsonb],
        [("gin", "jsonb_path_ops")] = [Family.Jsonb],
        [("gin", "array_ops")] = [Family.Array],
        [("gin", "tsvector_ops")] = [Family.TsVector],
        [("gist", "range_ops")] = [Family.Range],
        [("gist", "multirange_ops")] = [Family.Multirange],
        [("gist", "inet_ops")] = [Family.Network],
        [("spgist", "range_ops")] = [Family.Range],
        [("spgist", "text_ops")] = [Family.Text, Family.Varchar],
        [("spgist", "inet_ops")] = [Family.Network],
    };

    /// <summary>The classes the table answers for, for the test that asks the server about each.</summary>
    public static IEnumerable<(string Method, string Class)> Known => Classes.Keys;

    /// <summary>The types the table answers for, besides an array of any of them.</summary>
    public static IEnumerable<string> KnownTypes => Types.Keys;

    /// <summary>The schema PostgreSQL's own classes are in.</summary>
    public const string Catalog = "pg_catalog";

    public static bool Refuses(string method, string opClass, string? schema, string storeType)
    {
        // A class named in another schema than the catalog's is not one of PostgreSQL's own,
        // whatever its name: an extension's, or one created by hand (#212).
        if (schema is not null && !string.Equals(schema, Catalog, StringComparison.Ordinal)) return false;
        if (!Classes.TryGetValue((method, opClass), out var takes)) return false;

        var type = storeType.Trim();
        if (type.EndsWith("[]", StringComparison.Ordinal)) return !takes.Contains(Family.Array);

        return WithoutModifiers(type) is { } named && Types.TryGetValue(named, out var family) && !takes.Contains(family);
    }

    /// <summary>
    /// A store type without its modifiers: <c>character varying(40)</c> is <c>character varying</c>,
    /// <c>timestamp(3) with time zone</c> is <c>timestamp with time zone</c>. Null where a
    /// parenthesis is not closed.
    /// </summary>
    internal static string? WithoutModifiers(string storeType)
    {
        var type = storeType.Trim();
        var open = type.IndexOf('(');
        if (open < 0) return type;

        var close = type.IndexOf(')', open);
        return close < 0 ? null : string.Concat(type.AsSpan(0, open).TrimEnd(), type.AsSpan(close + 1));
    }
}

/// <summary>
/// Whether a collation a key states is the one its column has anyway (#285), so that the key is
/// the same key as one that states none: the index takes the column's collation unasked, and
/// the catalog holds one index for both.
/// </summary>
/// <remarks>
/// It answers for a key that is a column by itself, whose collation the model says. An
/// expression's collation and a member of a JSON document's are the server's to work out, and
/// are not asked: a key over one that states a collation stays another key than one that states
/// none. Each answer is held against the server in <c>PgIndexLiveTests</c>.
/// </remarks>
internal static class PgCollations
{
    /// <summary>What PostgreSQL calls the collation a column has where it states none and its type is one of <see cref="OfTheDefaultCollation" />.</summary>
    public const string Default = "default";

    // The store types whose collation is the one named default, the database's: a column of one
    // that states no collation of its own has it. Not name, whose collation is C, nor a domain,
    // which may have one of its own, nor a type an extension brings but citext: only what the
    // server was asked (Each_type_a_collation_is_folded_for_has_the_collation_default).
    private static readonly HashSet<string> OfTheDefaultCollation = new(StringComparer.OrdinalIgnoreCase)
    {
        "text",
        "character varying",
        "varchar",
        "character",
        "char",
        "bpchar",
        "citext",
    };

    /// <summary>The types a stated <c>default</c> is the column's own for, for the test that asks the server.</summary>
    public static IEnumerable<string> KnownTypes => OfTheDefaultCollation;

    /// <summary>
    /// The collation a key that names none has in the model: the one its column states, or null
    /// where the column states none or the key is no column by itself. What the database's column
    /// has is another matter, which the verifier compares with it (#594).
    /// </summary>
    public static SqlName? OfItsColumn(KeyTarget key, SqlFragment target, TableResolver resolver)
        => key is KeyTarget.Column column && target.IsColumn && resolver.Collation(column.Path) is { } own ? resolver.Dialect.Collation(own) : null;

    public static bool IsTheColumns(string stated, string? schema, KeyTarget key, SqlFragment target, TableResolver resolver)
    {
        // A collation the key names in a schema is not the column's, which the model names
        // without one: the two may be one collation where the search path finds the one in that
        // schema, and only a connection says so (#212). Kept apart, the diff between them is a
        // rebuild that was not needed.
        if (schema is not null) return false;

        // A path into a JSON document resolves to an expression, which is no column with a
        // collation of its own; a template is SQL.
        if (key is not KeyTarget.Column column || !target.IsColumn) return false;

        // A collation the column states is its own under that name, compared code point by code
        // point, as both are written delimited: "C" and "c" are two collations to the server.
        if (resolver.Collation(column.Path) is { } own) return string.Equals(stated, own, StringComparison.Ordinal);

        return string.Equals(stated, Default, StringComparison.Ordinal)
               && PgOperatorClasses.WithoutModifiers(resolver.StoreType(column.Path)) is { } type
               && OfTheDefaultCollation.Contains(type);
    }
}
