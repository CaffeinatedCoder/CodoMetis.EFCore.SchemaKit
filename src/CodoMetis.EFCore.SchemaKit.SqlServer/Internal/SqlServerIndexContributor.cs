using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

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
/// SQL Server keeps one clustered index for a table, and the primary key is it unless the model
/// says otherwise. Whether a table has two is a fact of the whole table, which no one declaration
/// says, so <see cref="Check" /> holds it, with the table's keys and indexes as the relational
/// model has them (#400), and with it the forms of a condition that only the model knows (#411),
/// the types of the columns the keys are (#405), what a column's type or option rules out
/// besides (#559), and a character no migration carries (#541).
/// </para>
/// </remarks>
internal sealed class SqlServerIndexContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<SqlServerIndex, SqlServerIndexDescriptor>(dependencies)
{
    // After the tables, as EF Core writes its own indexes.
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    // SQL Server builds every nonclustered index of a table again when the table's clustered index
    // is created after it or dropped ahead of it, since its rows point to the clustered key (#406).
    // Measured on SQL Server 2022
    // (The_server_builds_the_others_again_under_a_clustered_index_that_comes_or_goes).
    protected override int OrderOf(SqlServerIndexDescriptor descriptor) => descriptor.IsClustered ? 0 : 1;

    protected override SqlServerIndexDescriptor Resolve(SqlServerIndex declaration, TableResolver resolver)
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
            declaration is SqlServerIndex.Nonclustered { Where: { } where }
                ? resolver.Template(where.Template).As(ColumnRole.Condition)
                : SqlFragment.Empty,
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
        //
        // Its names are held to what a constant holds them to (#658). A line break in one is a line
        // of the script, which an idempotent script indents and EF Core's commands write anew, inside
        // EXEC and outside it alike
        // (A_line_break_in_a_name_is_another_name_on_another_way). Nothing but a name can hold a
        // line break here, so no other text of AgainstAConstant's is met.
        if (descriptor.Where.IsEmpty)
        {
            sql.Statement($"{(sql.Dialect.AgainstAConstant(create.ToString()) is { } finding ? create.WithFinding(finding) : create)}");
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
        // The constant is the dialect's (issue 156): each quote doubled and a line break kept
        // inside it, which SQL written by hand may have
        // (A_condition_by_hand_with_a_line_break_is_written_into_one_constant). Until then the
        // way to one was SqlFragment.ToString() and the provider's literal, a CONCAT for such a
        // text, which EXEC refuses (Msg 102), and the index was refused at the diff. For every
        // statement it took, the two write the same text.
        sql.Statement($"EXEC({sql.StatementConstant(create)})");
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
        var index = $"{table}.{dialect.Delimit(from.Name.Name)}";
        var renamed = to.Name.Name.Name;

        // The provider writes a text with a line break as a CONCAT, which a procedure takes for no
        // argument (Msg 102). A snapshot can have such a name, and the way out of SK3005 is to give
        // the index another one, so that way and the way back are a drop and a create (#658,
        // The_way_out_of_a_name_with_a_line_break_applies_and_goes_back).
        if (index.AsSpan().ContainsAny('\r', '\n') || renamed.AsSpan().ContainsAny('\r', '\n')) return new SchemaChange.Rebuild();

        sql.Statement($"EXEC sp_rename {sql.Literal(index)}, {sql.Literal(renamed)}, N'INDEX'");
        return new SchemaChange.InPlace();
    }

    // What SQL Server does is the package's one table's to say, not this contributor's.
    protected override Impact ImpactOf(SqlServerIndexDescriptor descriptor, BaseChange change)
        => SqlServerImpact.Of(SqlServerObjectKind.Index, descriptor.Dependencies, change);

    // An index is named within its table, among that table's indexes and the indexes of its
    // primary key and its unique constraints (Msg 1913), and nowhere else.
    protected override IEnumerable<NameClaim> Claims(SqlServerIndexDescriptor descriptor)
        => [new NameClaim(SqlServerNameKinds.Index, new SchemaScope.Table(descriptor.Table), descriptor.Name.Name)];

    // Of the context's own model as a whole, wherever it stands in a diff: a table with two
    // clustered indexes, a key or a carried column of a type the server takes for none, an option a
    // column of the table rules out, and a condition it takes no filter of. Each finding at once.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<SqlServerIndex, SqlServerIndexDescriptor> model)
    {
        foreach (var table in model.Objects.Where(item => item.Table is not null).GroupBy(item => item.Table!, ReferenceEqualityComparer.Instance))
        {
            foreach (var finding in SecondClustered((ITable)table.Key!, [.. table])) yield return finding;
        }

        foreach (var item in model.Objects.Where(item => item.Table is not null))
        {
            foreach (var (property, storeType, sparse, wayOut) in SqlServerKeyTypes.NotTaken(item.Declaration, item.Descriptor, item.Table!))
                yield return new KeyNotTaken(Named(item.Table!), item.Description, property, storeType, sparse, wayOut);

            foreach (var (property, storeType) in SqlServerKeyTypes.NotCarried(item.Declaration, item.Descriptor, item.Table!))
                yield return new CarriedColumnNotTaken(Named(item.Table!), item.Description, property, storeType, SqlServerStrings.WayOutOfACarriedLargeObject);

            foreach (var (option, column, wayOut) in SqlServerKeyTypes.OptionsNotTaken(item.Descriptor, item.Table!))
                yield return new OptionNotTaken(Named(item.Table!), item.Description, option, column, wayOut);

            if (item is { Declaration: SqlServerIndex.Nonclustered index, Table: { } table }
                && SqlServerFilters.WhyNotTaken(index, item.Descriptor, table) is var (reason, wayOutOfIt))
                yield return new FilterNotTaken(Named(table), item.Description, index.Where!.Template.ToString(), reason, wayOutOfIt);

            foreach (var (character, wayOut) in NotCarried(item.Descriptor))
                yield return new CharacterNotCarried(Named(item.Table!), item.Description, character, wayOut);
        }
    }

    // The three characters at which C# ends a line and which EF Core's code generator leaves in a
    // string (#541; MigrationCodeTests asks it of every one). SQL Server says no text of an index
    // otherwise, where PostgreSQL's dialect writes an escape string. Asked here and not where the
    // statement is written: the way back from a migration creates the snapshot's index again.
    private static IEnumerable<(string Character, string WayOut)> NotCarried(SqlServerIndexDescriptor index)
    {
        var condition = index.Where.ToString();
        var names = string.Join(" ", (string?[])[index.Table.Schema?.Name, index.Table.Name.Name, index.Name.Name.Name, .. index.Keys.Select(key => key.Column.ToString()), .. index.Include.Select(column => column.ToString())]);
        foreach (var character in (char[])['\u0085', '\u2028', '\u2029'])
        {
            if (condition.Contains(character)) yield return ($"U+{(int)character:X4}", SqlServerStrings.WayOutOfACharacterInTheCondition);
            else if (names.Contains(character)) yield return ($"U+{(int)character:X4}", SqlServerStrings.WayOutOfACharacterInAName);
        }
    }

    // SQL Server keeps one clustered index for a table (Msg 1902). EF Core's primary key holds it
    // first, unless the model says it is not clustered: SQL Server makes a key clustered where
    // the statement says nothing and the table has no clustered index yet, which is so on every
    // path that builds a table from nothing. Then a unique constraint or an index of EF Core's
    // said to be clustered, then the declared clustered indexes in the order of the model; each
    // declared one behind the first is a finding.
    //
    // The order the table comes to it in does not matter. Where the declared index is there
    // first and a key that says nothing comes later, by a key added to a table that had none or
    // IsClustered(false) taken off, the server makes the key nonclustered without an error and
    // the migration applies (#400): the database then holds what EnsureCreated() of the same
    // model refuses to build, so the model is refused here too.
    private static IEnumerable<SchemaDiagnostic> SecondClustered(ITable table, IReadOnlyList<CheckedObject<SqlServerIndex, SqlServerIndexDescriptor>> declared)
    {
        var clustered = declared.Where(item => item.Descriptor.IsClustered).ToList();
        if (clustered.Count == 0) yield break;

        var (holder, wayOut, beyond) = HolderOf(table) is { } own
            ? (own.Holder, own.WayOut, clustered)
            : (clustered[0].Description, SqlServerStrings.WayOutOfTwoDeclared, clustered[1..]);

        foreach (var item in beyond)
            yield return new SecondClusteredIndex(Named(table), item.Description, holder, wayOut);
    }

    // What of EF Core's own holds the table's clustered index, and how to make it give it up.
    // Read from the provider's annotation on the relational model, which is what EF Core's
    // generator reads when it writes CLUSTERED or NONCLUSTERED: true, false, or not said.
    //
    // A primary key that says nothing is clustered because EF Core's statement for it says
    // nothing. The model writes no such statement for a table that is excluded from migrations,
    // so there the key is what whoever created the table made it, and the server judges the
    // index (#513, A_clustered_index_on_a_table_excluded_from_migrations_is_the_servers_to_judge).
    private static (string Holder, string WayOut)? HolderOf(ITable table)
    {
        if (table.PrimaryKey is { } key && (Clustered(key) ?? !table.IsExcludedFromMigrations))
            return (SqlServerStrings.SecondClusteredBesideTheKey(key.Name),
                    Clustered(key) is true ? SqlServerStrings.WayOutOfAClusteredKey : SqlServerStrings.WayOutOfAKeyThatSaysNothing);

        if (table.UniqueConstraints.FirstOrDefault(constraint => constraint != table.PrimaryKey && Clustered(constraint) is true) is { } unique)
            return (SqlServerStrings.SecondClusteredBesideAConstraint(unique.Name), SqlServerStrings.WayOutOfAClusteredConstraint);

        if (table.Indexes.FirstOrDefault(index => Clustered(index) is true) is { } native)
            return (SqlServerStrings.SecondClusteredBesideAnIndex(native.Name), SqlServerStrings.WayOutOfAClusteredIndex);

        return null;
    }

    // The provider's annotation, SqlServer:Clustered. A name and no type of the provider's: the
    // type that holds the name is in an internal namespace of EF Core's (EF1001).
    private static bool? Clustered(IAnnotatable item) => item.FindAnnotation("SqlServer:Clustered")?.Value as bool?;

    // A table as the database names it.
    private static string Named(ITable table) => table.Schema is { } schema ? $"{schema}.{table.Name}" : table.Name;
}
