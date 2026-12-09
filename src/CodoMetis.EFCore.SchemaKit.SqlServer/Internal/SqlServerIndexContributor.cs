namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>One key of an index, as the database holds it: a column and its order.</summary>
/// <param name="Column">The column.</param>
/// <param name="Descending">Whether the key is ordered downwards.</param>
internal sealed record SqlServerIndexKey(SqlFragment Column, bool Descending);

/// <summary>An index as the database holds it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The index's name. Without a schema: SQL Server names an index within its table.</param>
/// <param name="IsClustered">Whether the index is the table's clustered one.</param>
/// <param name="IsUnique">Whether no two rows may share a key.</param>
/// <param name="Keys">The keys, in their order.</param>
/// <param name="Include">The columns carried without being keys. Of a nonclustered index only.</param>
/// <param name="Where">The condition for the rows the index covers, or the empty fragment. Of a nonclustered index only.</param>
/// <param name="FillFactor">The fill factor, where one was stated.</param>
/// <param name="Compression">
/// The compression, and <c>NONE</c> where none was stated: the catalog has a compression for
/// every index, so the two are one index.
/// </param>
/// <param name="Online">
/// Whether the index is built with <c>ONLINE = ON</c>. Not compared: an index built either way
/// is the same index.
/// </param>
/// <param name="SortInTempDb">
/// Whether the build sorts in <c>tempdb</c>. Not compared, for the same reason.
/// </param>
internal sealed record SqlServerIndexDescriptor(
    TableRef Table,
    QualifiedName Name,
    bool IsClustered,
    bool IsUnique,
    ValueList<SqlServerIndexKey> Keys,
    ValueList<SqlFragment> Include,
    SqlFragment Where,
    int? FillFactor,
    Compression Compression,
    Operational<bool> Online,
    Operational<bool> SortInTempDb) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies =>
        [.. Keys.Select(key => key.Column).Concat(Include).Append(Where).SelectMany(part => part.Dependencies).Distinct()];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// Renders <see cref="SqlServerIndex" />: <c>CREATE INDEX</c>, <c>DROP INDEX … ON</c>, a rename
/// through <c>sp_rename</c>.
/// </summary>
/// <remarks>
/// <para>
/// No catalog probe: the verifier answers <c>Unverifiable</c> for an index of SQL Server (issue
/// 378, decided with issue 29).
/// </para>
/// <para>
/// Audit: SQL Server keeps one clustered index for a table, and the primary key is it unless the
/// model says otherwise. Whether a table has two is a fact of the whole table, and this class is
/// handed one declaration and a resolver that knows the table's name, its columns and their
/// types: not the table's other objects, and not the model's keys. Name claims are the one
/// place where the objects of the context's own model meet, and a collision there says to give
/// one of the two another name, which is no way out of this one; nor is the dialect told which
/// key it is asked about, so it could not say that a primary key is clustered. So nothing here
/// refuses a second clustered index, where <c>Resolve</c> would if it could see the table
/// (accepted for this slice on issue 378, 2026-12-04; what the contract lacks is issue 400).
/// </para>
/// <para>
/// What the server does is measured for every order and held as records in
/// <c>SqlServerIndexLiveTests</c>. Beside a clustered primary key, another declared clustered
/// index or a clustered index of EF Core's own it refuses the migration when it is applied
/// (Msg 1902). It refuses nothing when the declared index is there first and the table then
/// gets a primary key that does not say <c>IsClustered(false)</c>: the key becomes nonclustered
/// without a word, the migration applies, and the model it leads to cannot be built from
/// nothing.
/// </para>
/// </remarks>
internal sealed class SqlServerIndexContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<SqlServerIndex, SqlServerIndexDescriptor>(dependencies)
{
    // After the tables, as EF Core writes its own indexes.
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    protected override SqlServerIndexDescriptor Resolve(SqlServerIndex declaration, SchemaResolver resolver)
    {
        // The keys as the resolver returns them: a default name is built from what each one
        // carries for it, which is EF Core's own name for an index on the same columns.
        var keys = declaration.KeyList.Select(key => resolver.Column(key.Path)).ToList();
        var name = resolver.Name(declaration.Name, "IX", keys);

        return new SqlServerIndexDescriptor(
            resolver.Table,
            new QualifiedName(null, name),
            declaration is SqlServerIndex.Clustered,
            declaration.Unique,
            [.. declaration.KeyList.Select((key, index) => new SqlServerIndexKey(keys[index], key.Descending))],
            [.. declaration is SqlServerIndex.Nonclustered { Include: var include } ? include.Select(path => resolver.Column(path).As(ColumnRole.Included)) : []],
            declaration is SqlServerIndex.Nonclustered { Where: { } where } ? resolver.Template(where.Template).As(ColumnRole.Condition) : SqlFragment.Empty,
            declaration.FillFactor,
            declaration.Compression ?? Compression.None,
            new Operational<bool>(declaration.Online),
            new Operational<bool>(declaration.SortInTempDb));
    }

    // No DROP_EXISTING and no IF NOT EXISTS: a name that is taken fails (Msg 1913) and nothing is
    // replaced or passed over. Which of the two an index is, is always written, so the statement
    // says what the declaration says.
    protected override void Create(SqlServerIndexDescriptor descriptor, SchemaSql sql)
    {
        var unique = descriptor.IsUnique ? sql.Fragment($"UNIQUE ") : SqlFragment.Empty;
        var kind = descriptor.IsClustered ? sql.Fragment($"CLUSTERED") : sql.Fragment($"NONCLUSTERED");
        var keys = sql.List(descriptor.Keys.Select(key => key.Descending ? sql.Fragment($"{key.Column} DESC") : key.Column));
        var include = descriptor.Include.Count > 0 ? sql.Fragment($" INCLUDE ({sql.List(descriptor.Include)})") : SqlFragment.Empty;
        var where = descriptor.Where.IsEmpty ? SqlFragment.Empty : sql.Fragment($" WHERE {descriptor.Where}");
        var options = Options(descriptor, sql);
        var with = options.Count > 0 ? sql.Fragment($" WITH ({sql.List(options)})") : SqlFragment.Empty;
        var create = sql.Fragment($"CREATE {unique}{kind} INDEX {descriptor.Name.Name} ON {descriptor.Table} ({keys}){include}{where}{with}");

        // A plain statement for an index without a filter: it binds nothing the batch it is in
        // may have renamed (The_migrations_script_leaves_what_EnsureCreated_builds).
        if (descriptor.Where.IsEmpty)
        {
            sql.Statement($"{create}");
            return;
        }

        // EF Core writes a migration into a script as one batch, and SQL Server binds the columns
        // of a filter when it compiles the batch, before any statement of it has run. After a
        // rename of the filter's column in the same migration the batch does not compile
        // (Msg 207), and in an idempotent script neither does the batch of a migration that is
        // skipped, on a database a later migration took the column from. Inside EXEC the
        // statement is compiled when it runs. EF Core writes its own filtered index that way in
        // an idempotent script and in no other; here it is written so always, since a statement
        // is rendered where the migration is scaffolded, before anyone has said whether it is
        // applied by commands or as a script
        // (A_filter_on_a_column_the_same_migration_renames_applies_as_a_script).
        //
        // Audit: the contract has no way from a composed statement to a string constant but
        // SqlFragment.ToString(), the text "for messages and tests", and the dialect's literal
        // (issue 156, from the audit of issue 119). That literal is the provider's for a value,
        // and for a text with a line break or of more than 4000 characters it is a CONCAT or a
        // CAST, which EXEC does not take (Msg 102). Such a statement is refused here, where the
        // migration is scaffolded: SQL written by hand goes on one line until the contract
        // writes a constant itself.
        var text = create.ToString();
        var constant = sql.Literal(text);
        if (constant.ToString() != "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'")
            throw new InvalidOperationException(SqlServerStrings.FilterNotOneConstant(descriptor.Name.Name.Name, text));

        sql.Statement($"EXEC({constant})");
    }

    // Each option where it was given, in the order EF Core's generator writes its own.
    private static List<SqlFragment> Options(SqlServerIndexDescriptor descriptor, SchemaSql sql)
    {
        List<SqlFragment> options = [];
        if (descriptor.FillFactor is { } fillFactor) options.Add(sql.Fragment($"FILLFACTOR = {fillFactor}"));
        if (descriptor.Online.Value) options.Add(sql.Fragment($"ONLINE = ON"));
        if (descriptor.SortInTempDb.Value) options.Add(sql.Fragment($"SORT_IN_TEMPDB = ON"));

        // A clustered index is the table's rows, and the server keeps their compression where
        // the statement names none: made of a compressed heap, or in the place of a compressed
        // clustered index that was dropped just before, it would stay compressed while the
        // model says it is not. So a clustered index always says its compression, NONE too. A
        // nonclustered index is NONE unless the statement says otherwise, whatever its table
        // has, and says only what is not NONE.
        var compression = descriptor.Compression;
        if (descriptor.IsClustered || compression != Compression.None)
        {
            options.Add(
                compression == Compression.Page ? sql.Fragment($"DATA_COMPRESSION = PAGE")
                : compression == Compression.Row ? sql.Fragment($"DATA_COMPRESSION = ROW")
                : sql.Fragment($"DATA_COMPRESSION = NONE"));
        }

        return options;
    }

    // With its table: an index is named within one, and the statement has no other form. No
    // IF EXISTS: an index that is gone already is a database that differs from the snapshot.
    protected override void Drop(SqlServerIndexDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP INDEX {descriptor.Name.Name} ON {descriptor.Table}");

    // A rename, and a rebuild for everything else (decided with issue 29). SQL Server can change
    // a fill factor or a compression with ALTER INDEX … REBUILD, which is a rebuild by another
    // name, and nothing else of an index in place.
    protected override SchemaChange Plan(SqlServerIndexDescriptor from, SqlServerIndexDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        // SQL Server renames an index through a procedure and has no statement for it. The first
        // argument is a string that holds the index's name with its table's, each delimited; the
        // second is the new name as it is, since N'[IX_new]' would name the index with its
        // brackets. Both descriptors name the table as it is by then: the kernel hands this
        // method the source as EF Core's operations leave it.
        var dialect = sql.Dialect;
        var table = to.Table.Schema is { } schema ? $"{dialect.Delimit(schema)}.{dialect.Delimit(to.Table.Name)}" : dialect.Delimit(to.Table.Name);
        var index = sql.Literal($"{table}.{dialect.Delimit(from.Name.Name)}");
        var renamed = sql.Literal(to.Name.Name.Name);

        sql.Statement($"EXEC sp_rename {index}, {renamed}, N'INDEX'");
        return new SchemaChange.InPlace();
    }

    // What SQL Server does is the package's one table's to say, not this contributor's.
    protected override Impact ImpactOf(SqlServerIndexDescriptor descriptor, BaseChange change)
        => SqlServerImpact.Of(SqlServerObjectKind.Index, descriptor.Dependencies, change);

    // An index is named within its table, among that table's indexes and the indexes of its
    // primary key and its unique constraints (Msg 1913), and nowhere else.
    protected override IEnumerable<NameClaim> Claims(SqlServerIndexDescriptor descriptor)
        => [new NameClaim(SqlServerNameKinds.Index, new SchemaScope.Table(descriptor.Table), descriptor.Name.Name)];
}
