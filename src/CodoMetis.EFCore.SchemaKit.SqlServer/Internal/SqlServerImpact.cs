namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>The kinds of object this package renders, as far as the table below has rows for them.</summary>
internal enum SqlServerObjectKind
{
    Index,
}

/// <summary>
/// What SQL Server does to an object when EF Core changes what the object depends on: one table
/// for the package, read by every contributor's <c>ImpactOf</c> (issue 117).
/// </summary>
/// <remarks>
/// <para>
/// A row is a measurement on SQL Server 2022, and its test is the live server:
/// <c>SqlServerImpactLiveTests</c> has the server's word for each row, for a clustered and a
/// nonclustered index, and <c>SqlServerIndexLiveTests</c> the migration that rests on it. A row
/// is added with its test, not from the documentation. The second provider's probe measured the
/// first of them (issue 119).
/// </para>
/// <para>
/// A change no row answers is <see cref="Impact.RebuildAround" />: dropped before EF Core's
/// operations and created after them. That is a rebuild that may not have been needed, never an
/// object the server refuses to change under, and never one that is gone without a word.
/// </para>
/// </remarks>
internal static class SqlServerImpact
{
    // Role: for a change of a column, how the object reads it; null for any way, and for a change
    // of the table. Only: for an altered column, what at most was altered; null for whatever was.
    private sealed record Row(SqlServerObjectKind Kind, Type Change, ColumnRole? Role, ColumnAlteration? Only, Impact Impact);

    private static readonly Row[] Rows =
    [
        // A column the filter reads comes first: the rows of a change are read in order, and a
        // column that is a key and is read by the filter is the filter's to answer for.
        //
        // sp_rename of a column the filter reads is refused while the index is there (Msg 4922,
        // with Msg 5074 in front of it): out of the way and back, on the column's new name.
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnRenamed), ColumnRole.Condition, null, new Impact.RebuildAround()),

        // sp_rename of a column, of the table, and ALTER SCHEMA … TRANSFER carry the index along:
        // it is the one it was, and the catalog names the new column.
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnRenamed), ColumnRole.Key, null, new Impact.Follows()),
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnRenamed), ColumnRole.Included, null, new Impact.Follows()),
        new(SqlServerObjectKind.Index, typeof(BaseChange.TableRenamed), null, null, new Impact.Follows()),
        new(SqlServerObjectKind.Index, typeof(BaseChange.TableMoved), null, null, new Impact.Follows()),

        // A default is a constraint of its own, for which the provider writes no ALTER COLUMN:
        // the index is the one it was, also where its filter reads the column (measured; issue
        // 379 expected a rebuild there).
        //
        // A column that may be null from now on is taken under a key and under a column the index
        // carries, and the index stays, also with a default that comes or goes in the same
        // migration. Its storage the server builds again by itself where no column of a
        // nonclustered index could be null before; a drop and a create around that would build
        // it a second time. Under a filter that reads the column the server refuses every
        // ALTER COLUMN, either way and to the type the column has (Msg 4922), so the filter says
        // so in a row of its own, in front of the key's: without it, a column that is a key and
        // is read by the filter would be answered as the key.
        //
        // Every other alteration has no row, and the index is out of its way. A column that has
        // to be there from now on is refused while the index is there (Msg 5074, Msg 4922), and
        // so is a change of type; the server takes a wider nvarchar alone, and the change does
        // not say that it is one. SPARSE is refused as well and is Other to the kernel, beside a
        // default too (issue 408), as is the name of a default's constraint, for which the
        // provider writes an ALTER COLUMN that a filter does not stand.
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Condition, ColumnAlteration.Default, new Impact.Unaffected()),
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Condition, null, new Impact.RebuildAround()),
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Key, ColumnAlteration.BecomesNullable | ColumnAlteration.Default, new Impact.Unaffected()),
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Included, ColumnAlteration.BecomesNullable | ColumnAlteration.Default, new Impact.Unaffected()),

        // DROP COLUMN is refused while an index reads the column, as a key, as a column it
        // carries or in its filter (Msg 5074, Msg 4922). PostgreSQL drops the index with the
        // column in silence; that answer is Lost.
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnDropped), ColumnRole.Key, null, new Impact.RebuildAround()),
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnDropped), ColumnRole.Included, null, new Impact.RebuildAround()),
        new(SqlServerObjectKind.Index, typeof(BaseChange.ColumnDropped), ColumnRole.Condition, null, new Impact.RebuildAround()),

        // DROP TABLE takes the table's indexes with it.
        new(SqlServerObjectKind.Index, typeof(BaseChange.TableDropped), null, null, new Impact.Lost()),

        // Not something SQL Server's provider does; were a table created again, nothing attached
        // to it would be on the new one.
        new(SqlServerObjectKind.Index, typeof(BaseChange.TableRebuilt), null, null, new Impact.Lost()),
    ];

    /// <summary>What the table has rows for, which a test holds against every way an object reads a column.</summary>
    internal static IEnumerable<(SqlServerObjectKind Kind, Type Change, ColumnRole? Role)> Answered => Rows.Select(row => (row.Kind, row.Change, row.Role));

    /// <summary>The table's answer for an object of this kind that reads these things.</summary>
    /// <param name="kind">The object's kind.</param>
    /// <param name="reads">The object's dependencies, as its descriptor lists them.</param>
    /// <param name="change">The change.</param>
    public static Impact Of(SqlServerObjectKind kind, IEnumerable<Dependency> reads, BaseChange change)
    {
        // Both name a column as the source has it (#552), so it is found by its name: an object
        // of this package is on one table.
        var (column, altered) = change switch
        {
            BaseChange.ColumnRenamed renamed => (renamed.From, (ColumnAlteration?)null),
            BaseChange.ColumnAltered alter   => (alter.Column, alter.What),
            BaseChange.ColumnDropped dropped => (dropped.Column, null),
            _                                => (null, null),
        };

        var all = reads as IReadOnlyCollection<Dependency> ?? [.. reads];
        var roles = column is null ? [] : all.OfType<Dependency.Column>().Where(read => read.Name.Equals(column)).Select(read => read.Role).ToHashSet();

        // A filter with SQL written by hand reads the whole table: which columns it names is in
        // text nobody reads, so it is taken to read the one that changes.
        if (column is not null && all.OfType<Dependency.WholeTable>().Any()) roles.Add(ColumnRole.Condition);

        foreach (var row in Rows)
        {
            if (row.Kind == kind
                && row.Change == change.GetType()
                && (row.Role is not { } role || roles.Contains(role))
                && (row.Only is not { } only || (altered is { } what && (what & ~only) == 0)))
                return row.Impact;
        }

        return new Impact.RebuildAround();
    }
}
