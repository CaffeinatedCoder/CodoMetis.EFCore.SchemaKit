namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>The kinds of object this package renders, as far as the table below has rows for them.</summary>
internal enum PgObjectKind
{
    ExclusionConstraint,
    Index,
    RowConstraint,
}

/// <summary>
/// What PostgreSQL does to an object when EF Core changes what the object depends on: one table
/// for the package, read by every contributor's <c>ImpactOf</c> (issue 117).
/// </summary>
/// <remarks>
/// <para>
/// A row is a measurement, and its test is the live server: <c>PgExclusionLiveTests</c>,
/// <c>PgIndexLiveTests</c> and <c>PgDeleteGuardLiveTests</c> have one test for each way an object reads a column. A row is added with its test, not from the
/// documentation. The rows of one change are read in their order and the first that fits
/// answers, because PostgreSQL's answer for a column read in two ways is not the stronger of the
/// two: a column that is an element by itself takes the constraint with it, whatever else of the
/// constraint reads it too.
/// </para>
/// <para>
/// A change no row answers is <see cref="Impact.RebuildAround" />: dropped before EF Core's
/// operations and created after them. That is a rebuild that may not have been needed, never an
/// object that is gone without a word. So no row answers an altered or a dropped column for any
/// way it is read: such a row answers a column that is not among what the object reads as well,
/// and one that said nothing happens made a failed lookup a silent one (issue 552).
/// </para>
/// </remarks>
internal static class PgImpact
{
    // Role: for a change of a column, how the object reads it; null for any way, and for a change of the table.
    // Altered: for an altered column, what of it; the row fits when the change says any of it. Null for whatever it was.
    private sealed record Row(PgObjectKind Kind, Type Change, ColumnRole? Role, Impact Impact, ColumnAlteration? Altered = null);

    // What of a column PostgreSQL reads an expression or a condition again for. It writes the
    // definition out as it was parsed under the old column and parses that under the new one: a
    // literal keeps the old type and the column gets a cast to it, so a condition over text that
    // becomes citext goes on comparing text. And it does so after each ALTER TABLE, so of two
    // columns that change together one is compared with the other as it was, which fails (42P17
    // for a timestamp with and without time zone, 42P22 for two collations). Measured on 16 and
    // 18 (issue 515). Other is what the change has no word for, a comment or an annotation of
    // the provider's: answered as what nobody measured.
    private const ColumnAlteration ReadAgain = ColumnAlteration.Type | ColumnAlteration.Collation | ColumnAlteration.Other;

    private static readonly Row[] Rows =
    [
        // ALTER TABLE … RENAME COLUMN, RENAME TO and SET SCHEMA rewrite what reads the column or
        // the table.
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnRenamed), null, new Impact.Follows()),
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.TableRenamed), null, new Impact.Follows()),
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.TableMoved), null, new Impact.Follows()),

        // A column an element's expression or the condition reads: see ReadAgain. A default and
        // the nullability touch no index, and an element that is the column by itself holds
        // nothing of the old type: PostgreSQL builds the index again under a new OID, by the
        // definition a new database gets.
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnAltered), ColumnRole.Expression, new Impact.RebuildAround(), ReadAgain),
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnAltered), ColumnRole.Condition, new Impact.RebuildAround(), ReadAgain),
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnAltered), ColumnRole.Key, new Impact.Unaffected()),
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnAltered), ColumnRole.Expression, new Impact.Unaffected()),
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnAltered), ColumnRole.Condition, new Impact.Unaffected()),

        // With the column as an element by itself the constraint goes with it, in silence,
        // whatever else reads the column. With the column in an element's expression or in the
        // condition only, the drop is refused while the constraint is there (2BP01). Measured on
        // 16 and 18 (issue 102).
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnDropped), ColumnRole.Key, new Impact.Lost()),
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnDropped), ColumnRole.Expression, new Impact.RebuildAround()),
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.ColumnDropped), ColumnRole.Condition, new Impact.RebuildAround()),

        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.TableDropped), null, new Impact.Lost()),

        // Not something PostgreSQL does; were a table created again, nothing attached to it would be on the new one.
        new(PgObjectKind.ExclusionConstraint, typeof(BaseChange.TableRebuilt), null, new Impact.Lost()),

        // An index follows the renames as a constraint does.
        new(PgObjectKind.Index, typeof(BaseChange.ColumnRenamed), null, new Impact.Follows()),
        new(PgObjectKind.Index, typeof(BaseChange.TableRenamed), null, new Impact.Follows()),
        new(PgObjectKind.Index, typeof(BaseChange.TableMoved), null, new Impact.Follows()),

        // An altered column as under a constraint. One that is carried is like a key: nothing of
        // its type is in the definition.
        new(PgObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Expression, new Impact.RebuildAround(), ReadAgain),
        new(PgObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Condition, new Impact.RebuildAround(), ReadAgain),
        new(PgObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Key, new Impact.Unaffected()),
        new(PgObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Expression, new Impact.Unaffected()),
        new(PgObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Condition, new Impact.Unaffected()),
        new(PgObjectKind.Index, typeof(BaseChange.ColumnAltered), ColumnRole.Included, new Impact.Unaffected()),

        // An index goes with any column it reads, in silence: a key, a column of a key's
        // expression, a column of the condition, an included one. Nothing is refused, unlike
        // under an exclusion constraint. A column that only SQL written by hand may read has no
        // row and is rebuilt around.
        new(PgObjectKind.Index, typeof(BaseChange.ColumnDropped), ColumnRole.Key, new Impact.Lost()),
        new(PgObjectKind.Index, typeof(BaseChange.ColumnDropped), ColumnRole.Expression, new Impact.Lost()),
        new(PgObjectKind.Index, typeof(BaseChange.ColumnDropped), ColumnRole.Condition, new Impact.Lost()),
        new(PgObjectKind.Index, typeof(BaseChange.ColumnDropped), ColumnRole.Included, new Impact.Lost()),

        new(PgObjectKind.Index, typeof(BaseChange.TableDropped), null, new Impact.Lost()),
        new(PgObjectKind.Index, typeof(BaseChange.TableRebuilt), null, new Impact.Lost()),

        // A trigger follows its table, and its condition the columns it reads.
        new(PgObjectKind.RowConstraint, typeof(BaseChange.ColumnRenamed), null, new Impact.Follows()),
        new(PgObjectKind.RowConstraint, typeof(BaseChange.TableRenamed), null, new Impact.Follows()),
        new(PgObjectKind.RowConstraint, typeof(BaseChange.TableMoved), null, new Impact.Follows()),

        // While a trigger's condition reads a column, a change of its type, a longer varchar
        // too, or of its collation is refused (0A000). A change of its default or of its
        // nullability is taken: the guard is rebuilt around those as well, which is two
        // statements over the catalog and no work on the table.
        new(PgObjectKind.RowConstraint, typeof(BaseChange.ColumnAltered), ColumnRole.Condition, new Impact.RebuildAround()),

        // Refused as well (2BP01): a trigger does not go with a column its condition reads.
        new(PgObjectKind.RowConstraint, typeof(BaseChange.ColumnDropped), ColumnRole.Condition, new Impact.RebuildAround()),

        new(PgObjectKind.RowConstraint, typeof(BaseChange.TableDropped), null, new Impact.Lost()),
        new(PgObjectKind.RowConstraint, typeof(BaseChange.TableRebuilt), null, new Impact.Lost()),
    ];

    /// <summary>What the table has rows for, which a test holds against every way an object reads a column.</summary>
    internal static IEnumerable<(PgObjectKind Kind, Type Change, ColumnRole? Role)> Answered => Rows.Select(row => (row.Kind, row.Change, row.Role));

    /// <summary>The table's answer for an object of this kind that reads these things.</summary>
    /// <param name="kind">The object's kind.</param>
    /// <param name="reads">The object's dependencies, as its descriptor lists them.</param>
    /// <param name="change">The change.</param>
    public static Impact Of(PgObjectKind kind, IEnumerable<Dependency> reads, BaseChange change)
    {
        // Both name a column as the source has it (#552), so it is found by its name: an object
        // of this package is on one table.
        var column = change switch
        {
            BaseChange.ColumnRenamed renamed => renamed.From,
            BaseChange.ColumnAltered altered => altered.Column,
            BaseChange.ColumnDropped dropped => dropped.Column,
            _                                => null,
        };

        // SQL written by hand names its columns and its table in its own text, which nothing
        // here reads. PostgreSQL carries a rename into the object, and the SQL in the model goes
        // on saying the old name: left to follow, the model would describe an object the
        // database does not hold, on a column that is gone or on another one that took the name.
        // Rebuilt around the rename, such SQL fails the migration, and SQL that never named what
        // was renamed is built again as it was. Measured for an index and for a constraint.
        if (change is (BaseChange.ColumnRenamed or BaseChange.TableRenamed or BaseChange.TableMoved) && reads.Any(read => read is Dependency.WholeTable))
            return new Impact.RebuildAround();

        var roles = column is null ? [] : reads.OfType<Dependency.Column>().Where(read => read.Name.Equals(column)).Select(read => read.Role).ToHashSet();

        // The same for an altered column: whether the text names it nothing here knows, so it is
        // taken to, as a condition is read. An alteration PostgreSQL reads such SQL again for has
        // the object built again, also around a column its SQL does not read (issue 532); one it
        // does not leaves it. A dropped column is no role here: the server says otherwise of one
        // that is a key as well, and one only the text may read has no row and is rebuilt around.
        if (change is BaseChange.ColumnAltered && reads.Any(read => read is Dependency.WholeTable)) roles.Add(ColumnRole.Condition);

        foreach (var row in Rows)
        {
            if (row.Kind == kind && row.Change == change.GetType()
                && (row.Role is not { } role || roles.Contains(role))
                && (row.Altered is not { } parts || change is BaseChange.ColumnAltered altered && (altered.What & parts) != 0))
                return row.Impact;
        }

        // Among the rest: SQL written by hand, which names no column and may read this one or not.
        return new Impact.RebuildAround();
    }
}
