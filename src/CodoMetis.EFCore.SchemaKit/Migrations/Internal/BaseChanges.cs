using System.Collections;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// The inner differ's operations, reduced to what a schema object can depend on.
/// </summary>
/// <remarks>
/// <para>
/// Every <see cref="MigrationOperation" /> type of EF Core Relational is in <see cref="Known" />:
/// mapped to a <see cref="BaseChange" /> here, or harmless to an object attached to a table. A
/// type that is not in it, a provider's own among them, is its provider's dialect's to answer
/// (issue 116); one nobody answers is reported in <see cref="Unknown" />, and the planner refuses
/// it: what it does to a declared object is not known. A convention test fails when an assembly
/// gains a type the table lacks.
/// </para>
/// <para>
/// An operation names what it touches as the database has it when the operation runs: a dropped
/// column, which goes ahead of the renames, as the source has it, and an altered one, which comes
/// behind them, as the target has it. A descriptor of the source side has the source's names
/// alone. So the operations are walked in their order, with what each name stands for at that
/// moment, and every change is told in the source's names (issue 552). That is the one place a
/// name is translated: whoever reads a change, the kernel or a contributor's table, compares it
/// with a descriptor as it is. Translated in each reader instead, one of them compared a name of
/// one side with a name of the other whenever two operations touched one thing (issues 193, 516
/// and 533).
/// </para>
/// </remarks>
internal sealed class BaseChanges : ISchemaRenames
{
    /// <summary>
    /// The operation types that change nothing a declared object can depend on. A kind of object
    /// whose operations are here has no <see cref="BaseObjectKind" />, or its operations only
    /// create one.
    /// </summary>
    private static readonly HashSet<string> Harmless = new(StringComparer.Ordinal)
    {
        typeof(AddCheckConstraintOperation).FullName!,
        typeof(AddColumnOperation).FullName!,
        typeof(AddForeignKeyOperation).FullName!,
        typeof(AddPrimaryKeyOperation).FullName!,
        typeof(AddUniqueConstraintOperation).FullName!,
        typeof(AlterDatabaseOperation).FullName!,
        "Microsoft.EntityFrameworkCore.Migrations.Operations.AlterDatabaseOperation+CreateDatabaseOperation",
        typeof(AlterTableOperation).FullName!,
        typeof(CreateIndexOperation).FullName!,
        typeof(CreateSequenceOperation).FullName!,
        typeof(CreateTableOperation).FullName!,
        typeof(DeleteDataOperation).FullName!,
        typeof(DropCheckConstraintOperation).FullName!,
        typeof(DropForeignKeyOperation).FullName!,
        typeof(DropIndexOperation).FullName!,
        typeof(DropPrimaryKeyOperation).FullName!,
        typeof(DropUniqueConstraintOperation).FullName!,
        typeof(EnsureSchemaOperation).FullName!,
        typeof(InsertDataOperation).FullName!,
        typeof(RenameIndexOperation).FullName!,
        typeof(UpdateDataOperation).FullName!,

        // Raw SQL of the consumer's or of another package: what it does cannot be known, and
        // refusing it would refuse every migration that carries one.
        typeof(SqlOperation).FullName!,

        // No provider's own type is here: the kernel references no provider, and what a
        // provider's operation does is its package's dialect's to say (#116).
    };

    /// <summary>The operation types that become a <see cref="BaseChange" />.</summary>
    private static readonly HashSet<string> Mapped = new(StringComparer.Ordinal)
    {
        typeof(RenameColumnOperation).FullName!,
        typeof(AlterColumnOperation).FullName!,
        typeof(DropColumnOperation).FullName!,
        typeof(RenameTableOperation).FullName!,
        typeof(DropTableOperation).FullName!,
        typeof(DropSequenceOperation).FullName!,
        typeof(RenameSequenceOperation).FullName!,
        typeof(AlterSequenceOperation).FullName!,
        typeof(RestartSequenceOperation).FullName!,
        typeof(DropSchemaOperation).FullName!,
    };

    /// <summary>Every operation type the kernel has an answer for.</summary>
    public static IReadOnlySet<string> Known { get; } = new HashSet<string>(Harmless.Concat(Mapped), StringComparer.Ordinal);

    private readonly Names<TableRef> _tables = new();

    // A column's table is the source's, whatever the table is called by the time.
    private readonly Names<(TableRef Table, Identifier Column)> _columns = new();

    // Each in the schema it is in where the operation leaves it unsaid.
    private readonly Names<BaseObject> _objects = new();
    private readonly Dictionary<BaseObject, int> _dropped = [];

    private readonly HashSet<TableRef> _rebuilt = [];

    // What each operation changes, by its place.
    private readonly List<IReadOnlyList<BaseChange>> _byOperation = [];

    // An operation names a schema only where the model has one, so one it leaves unsaid is the
    // schema the database puts an object without one in.
    private readonly Identifier? _unsaid;

    private BaseChanges(List<BaseChange> changes, List<Type> unknown, Identifier? unsaid)
    {
        _unsaid = unsaid;
        Changes = changes;
        Unknown = unknown;
    }

    /// <summary>What the operations change, each change in the names the source has for what it is about.</summary>
    public IReadOnlyList<BaseChange> Changes { get; }

    /// <summary>The tables SQLite's provider rebuilds, as the target model names them: what a create is compared with.</summary>
    public IReadOnlySet<TableRef> Rebuilt => _rebuilt;

    /// <summary>The types of the operations <see cref="Known" /> does not hold, each once.</summary>
    public IReadOnlyList<Type> Unknown { get; }

    /// <summary>A table of the source model as the target model names it.</summary>
    public TableRef Forward(TableRef table) => _tables.Forward(table);

    /// <summary>A column of the source model, its table as the source names it, as the target model names the column.</summary>
    public Identifier Forward(TableRef table, Identifier column) => _columns.Forward((table, column)).Column;

    /// <summary>The operations no statement is written for, with the tables each is about.</summary>
    public IReadOnlyList<(Type Operation, OperationEffect.NotWritten Effect)> NotWritten => _notWritten;

    private readonly List<(Type Operation, OperationEffect.NotWritten Effect)> _notWritten = [];

    /// <summary>
    /// The kernel's own answer for an operation, which <see cref="SchemaDialect" /> gives and a
    /// provider's dialect overrides: EF Core Relational's operations.
    /// </summary>
    /// <remarks>
    /// What a provider's generator writes for an operation decides, and that is not the kernel's
    /// to know: a provider's dialect says it, held against its generator there (#116). One answer
    /// here is a reading and no fact of EF Core Relational's, <see cref="ComputationChanged" />.
    /// </remarks>
    internal static OperationEffect EffectOf(MigrationOperation operation, ISchemaDialect dialect)
    {
        switch (operation)
        {
            case RenameColumnOperation rename:
                return One(new BaseChange.ColumnRenamed(Table(rename.Schema, rename.Table), dialect.Identifier(rename.Name), dialect.Identifier(rename.NewName)));

            // The kernel's cautious reading, for a provider nobody measured: see ComputationChanged.
            case AlterColumnOperation alter when ComputationChanged(alter):
                return One(new BaseChange.ColumnDropped(Table(alter.Schema, alter.Table), dialect.Identifier(alter.Name)));

            case AlterColumnOperation alter:
                return One(new BaseChange.ColumnAltered(Table(alter.Schema, alter.Table), dialect.Identifier(alter.Name), Altered(alter)));

            case DropColumnOperation drop:
                return One(new BaseChange.ColumnDropped(Table(drop.Schema, drop.Table), dialect.Identifier(drop.Name)));

            case RenameTableOperation rename:
                // The differ sets both: the table as the target has it, a null schema being the default one.
                var from = Table(rename.Schema, rename.Name);
                var to   = Table(rename.NewSchema, rename.NewName ?? rename.Name);
                List<BaseChange> changes = [];
                if (!Equals(from.Name, to.Name)) changes.Add(new BaseChange.TableRenamed(from, to));
                if (!Equals(from.Schema, to.Schema)) changes.Add(new BaseChange.TableMoved(from, to));
                return new OperationEffect.Changes([.. changes]);

            case DropTableOperation drop:
                return One(new BaseChange.TableDropped(Table(drop.Schema, drop.Name)));

            // Another name and another type are both a drop and a create in EF Core: the create is
            // harmless, and the drop is one whatever takes the name after it.
            case DropSequenceOperation drop:
                return One(new BaseChange.BaseObjectChanged(Sequence(drop.Schema, drop.Name), null));

            case RenameSequenceOperation rename:
                return One(new BaseChange.BaseObjectChanged(Sequence(rename.Schema, rename.Name), Sequence(rename.NewSchema, rename.NewName ?? rename.Name)));

            case AlterSequenceOperation alter:
                return One(new BaseChange.BaseObjectChanged(Sequence(alter.Schema, alter.Name), Sequence(alter.Schema, alter.Name)));

            case RestartSequenceOperation restart:
                return One(new BaseChange.BaseObjectChanged(Sequence(restart.Schema, restart.Name), Sequence(restart.Schema, restart.Name)));

            // EF Core's differ writes none, and another package's may.
            case DropSchemaOperation drop:
                return One(new BaseChange.BaseObjectChanged(new BaseObject(BaseObjectKinds.Schema, new SchemaScope.Database(), dialect.Identifier(drop.Name)), null));

            default:
                return Harmless.Contains(operation.GetType().FullName!) ? new OperationEffect.Changes([]) : new OperationEffect.Unknown();
        }

        OperationEffect One(BaseChange change) => new OperationEffect.Changes([change]);

        TableRef Table(string? schema, string name) => new(schema is null ? null : dialect.Identifier(schema), dialect.Identifier(name));

        BaseObject Sequence(string? schema, string name) => new(BaseObjectKinds.Sequence, new SchemaScope.Schema(schema is null ? null : dialect.Identifier(schema)), dialect.Identifier(name));
    }

    /// <summary>What a list of operations changes, in the names the source has.</summary>
    /// <param name="operations">The operations, in the order they run.</param>
    /// <param name="dialect">Says what each operation does.</param>
    /// <param name="sqlite">Whether the provider is SQLite's, which rebuilds a table for most changes of it.</param>
    public static BaseChanges Of(IReadOnlyList<MigrationOperation> operations, ISchemaDialect dialect, bool sqlite)
    {
        List<BaseChange> changes = [];
        List<Type> unknown = [];
        List<(TableRef Table, TableRef? Was)> rebuilt = [];
        var result = new BaseChanges(changes, unknown, dialect.DefaultSchema);

        for (var at = 0; at < operations.Count; at++)
        {
            var operation = operations[at];
            List<BaseChange> its = [];
            result._byOperation.Add(its);

            // What an operation does is the dialect's to say: the provider's package knows what
            // its generator writes (#116).
            switch (dialect.EffectOf(operation) ?? throw new InvalidOperationException(SchemaKitStrings.EffectOfReturnedNull(dialect.GetType())))
            {
                case OperationEffect.Changes described:
                    // All of an operation's changes are read before one of them moves a name: a
                    // rename that is a move too has the table as it was in both.
                    foreach (var change in described.List.Select(result.AsTheSourceNamesIt).OfType<BaseChange>().ToList())
                    {
                        result.Follow(change, at);
                        changes.Add(change);
                        its.Add(change);
                    }

                    break;

                case OperationEffect.NotWritten nothing:
                    result._notWritten.Add((operation.GetType(), nothing));
                    break;

                case OperationEffect.Unknown:
                    if (!unknown.Contains(operation.GetType())) unknown.Add(operation.GetType());
                    break;
            }

            // SQLite has no ALTER for most changes of a table: its provider creates the table again
            // and copies the rows. Whatever was attached to the old table is not on the new one.
            if (sqlite && RebuiltOnSqlite(operation) is var (schema, name))
            {
                var table = Table(schema, name);
                rebuilt.Add((table, result._tables.Source(table)));
                if (result.AsTheSourceNamesIt(new BaseChange.TableRebuilt(table)) is { } change) changes.Add(change);
            }
        }

        // A table that is new under a name another one gave up is no table of the source's, and
        // keeps the name the operation has for it.
        foreach (var (table, was) in rebuilt)
            result._rebuilt.Add(was is null ? table : result.Forward(was));

        var distinct = changes.Distinct().ToList();
        changes.Clear();
        changes.AddRange(distinct);

        return result;

        TableRef Table(string? schema, string name) => new(schema is null ? null : dialect.Identifier(schema), dialect.Identifier(name));
    }

    /// <summary>
    /// A change as its operation names it, told in the source's names, or null for a change of
    /// something the source does not have: what is new under a name that something of the
    /// source's gave up before.
    /// </summary>
    private BaseChange? AsTheSourceNamesIt(BaseChange change)
    {
        return change switch
        {
            BaseChange.ColumnRenamed renamed     => Column(renamed.Table, renamed.From) is var (table, from) ? new BaseChange.ColumnRenamed(table, from, renamed.To) : null,
            BaseChange.ColumnAltered altered     => Column(altered.Table, altered.Column) is var (table, column) ? new BaseChange.ColumnAltered(table, column, altered.What) : null,
            BaseChange.ColumnDropped dropped     => Column(dropped.Table, dropped.Column) is var (table, column) ? new BaseChange.ColumnDropped(table, column) : null,
            BaseChange.TableRenamed renamed      => _tables.Source(renamed.From) is { } from ? new BaseChange.TableRenamed(from, renamed.To) : null,
            BaseChange.TableMoved moved          => _tables.Source(moved.From) is { } from ? new BaseChange.TableMoved(from, moved.To) : null,
            BaseChange.TableDropped dropped      => _tables.Source(dropped.Table) is { } table ? new BaseChange.TableDropped(table) : null,
            BaseChange.TableRebuilt rebuilt      => _tables.Source(rebuilt.Table) is { } table ? new BaseChange.TableRebuilt(table) : null,
            BaseChange.BaseObjectChanged changed => Object(changed),
        };

        (TableRef Table, Identifier Column)? Column(TableRef table, Identifier column)
            => _tables.Source(table) is { } was && _columns.Source((was, column)) is { Column: not null } found ? found : null;

        // What is altered where it is stays that under the source's name for it.
        BaseChange? Object(BaseChange.BaseObjectChanged changed)
        {
            var now = changed.From.In(_unsaid);
            if (_objects.Source(now) is not { } was) return null;
            if (was.Equals(now)) return changed;

            return new BaseChange.BaseObjectChanged(was, changed.From.Equals(changed.To) ? was : changed.To);
        }
    }

    /// <summary>Keeps what a change, told in the source's names, does to them.</summary>
    /// <param name="change">The change.</param>
    /// <param name="at">The place of its operation.</param>
    private void Follow(BaseChange change, int at)
    {
        switch (change)
        {
            case BaseChange.ColumnRenamed renamed:
                _columns.Rename((renamed.Table, renamed.From), (renamed.Table, renamed.To));
                break;
            case BaseChange.ColumnDropped dropped:
                _columns.Drop((dropped.Table, dropped.Column));
                break;
            case BaseChange.TableRenamed renamed:
                _tables.Rename(renamed.From, renamed.To);
                break;
            case BaseChange.TableMoved moved:
                _tables.Rename(moved.From, moved.To);
                break;
            case BaseChange.TableDropped dropped:
                _tables.Drop(dropped.Table);
                break;
            case BaseChange.BaseObjectChanged { To: { } to } moved when !to.Equals(moved.From):
                _objects.Rename(moved.From.In(_unsaid), to.In(_unsaid));
                break;
            case BaseChange.BaseObjectChanged { To: null } gone:
                _dropped.TryAdd(gone.From.In(_unsaid), at);
                _objects.Drop(gone.From.In(_unsaid));
                break;
        }
    }

    /// <summary>What the names of one kind of thing stand for while a list of operations runs.</summary>
    /// <remarks>
    /// A name is one thing's at a time, and a rename to one that is still held is refused by the
    /// database. EF Core pairs two tables and two columns by their names first, so a property that
    /// takes another's column is that column, and writes no such rename but one: where one model
    /// states the schema the other leaves unsaid, <c>public</c> or <c>dbo</c>, a table can be
    /// renamed onto one that only leaves its name later. Such a list does not run.
    /// </remarks>
    private sealed class Names<T> where T : notnull
    {
        private readonly Dictionary<T, T> _now = [];
        private readonly Dictionary<T, T> _was = [];
        private readonly HashSet<T> _left = [];

        /// <summary>What the source calls the thing that is under a name now; nothing for one the source does not have.</summary>
        public T? Source(T now)
        {
            if (_was.TryGetValue(now, out var was)) return was;

            return _left.Contains(now) ? default : now;
        }

        /// <summary>What a thing of the source is called after the operations walked so far.</summary>
        public T Forward(T source) => _now.GetValueOrDefault(source, source);

        public void Rename(T source, T to)
        {
            Leave(source);
            _now[source] = to;
            if (to.Equals(source)) _left.Remove(source);
            else _was[to] = source;
        }

        public void Drop(T source) => Leave(source);

        private void Leave(T source)
        {
            var now = Forward(source);
            if (now.Equals(source)) _left.Add(source);
            else if (_was.TryGetValue(now, out var holder) && holder.Equals(source)) _was.Remove(now);
        }
    }

    /// <summary>
    /// What the operation changed about the column, read from its two sides. What the list has no
    /// flag for is <see cref="ColumnAlteration.Other" />, beside the flags of what it has one for
    /// (issue 408): said as the default alone, a change of SQL Server's SPARSE with a default was
    /// answered by the default's row, and the server refused the migration.
    /// </summary>
    /// <remarks>
    /// Everything an operation holds about a column is compared, and a test reads the properties
    /// from EF Core's type, so one it gains fails there until it is compared here.
    /// </remarks>
    internal static ColumnAlteration Altered(AlterColumnOperation alter)
    {
        var old = alter.OldColumn;
        ColumnAlteration what = 0;

        if (alter.ClrType != old.ClrType || alter.ColumnType != old.ColumnType || alter.MaxLength != old.MaxLength
            || alter.Precision != old.Precision || alter.Scale != old.Scale || alter.IsUnicode != old.IsUnicode
            || alter.IsFixedLength != old.IsFixedLength)
            what |= ColumnAlteration.Type;
        if (alter.IsNullable != old.IsNullable) what |= alter.IsNullable ? ColumnAlteration.BecomesNullable : ColumnAlteration.BecomesRequired;
        if (!Same(alter.DefaultValue, old.DefaultValue) || alter.DefaultValueSql != old.DefaultValueSql) what |= ColumnAlteration.Default;
        if (alter.Collation != old.Collation) what |= ColumnAlteration.Collation;
        if (alter.Comment != old.Comment || alter.IsRowVersion != old.IsRowVersion || ComputationChanged(alter) || !SameAnnotations(alter, old))
            what |= ColumnAlteration.Other;

        return what == 0 ? ColumnAlteration.Other : what;

        // An array, as a default of byte[] is, equals another by what it holds.
        static bool Same(object? one, object? other) => StructuralComparisons.StructuralEqualityComparer.Equals(one, other);

        // By name and value and in any order, as EF Core's differ compares them.
        static bool SameAnnotations(ColumnOperation one, ColumnOperation other)
        {
            var before = other.GetAnnotations().ToDictionary(annotation => annotation.Name, annotation => annotation.Value, StringComparer.Ordinal);
            var now    = one.GetAnnotations().ToList();
            return now.Count == before.Count && now.All(annotation => before.TryGetValue(annotation.Name, out var value) && Same(annotation.Value, value));
        }
    }

    /// <summary>
    /// Whether the alter changes the column's computation, or whether a computed column is
    /// stored. The kernel's own dialect says a dropped column for it: its cautious reading for a
    /// provider nobody measured, and no provider's rule (decided 2026-12-04 with #377).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both answers are a guess about such a provider, and they differ in how they fail. Said as
    /// a dropped column where the provider alters the column in place, a contributor answers
    /// that its object is lost or has to be out of the way, and the migration fails on a name
    /// that is taken or rebuilds an object that did not need it. Said as an alteration where the
    /// provider drops the column, a contributor that takes an alteration as harmless leaves a
    /// migration that applies and a database without the object: PostgreSQL drops an index and
    /// an exclusion constraint with a column without a word (#80; 5.x's issue 184). So the
    /// answer that fails loudly is the one given.
    /// </para>
    /// <para>
    /// It is measured against the three providers the kernel's tests have, which all replace
    /// the column: Npgsql and SQL Server write <c>DROP COLUMN</c> and <c>ADD</c>, SQLite
    /// rebuilds the table. Npgsql's and SQL Server's packages do not rest on it: each dialect
    /// says its generator's whole rule itself, and is held against the generator there.
    /// </para>
    /// </remarks>
    internal static bool ComputationChanged(AlterColumnOperation alter)
        => alter.ComputedColumnSql != alter.OldColumn.ComputedColumnSql
           || alter.IsStored != alter.OldColumn.IsStored;

    /// <summary>
    /// The table SQLite's provider rebuilds for the operation, or null when it does not. Held
    /// against the provider's own generator by a test: this is the kernel's copy of a rule that is
    /// not its own.
    /// </summary>
    internal static (string? Schema, string Table)? RebuiltOnSqlite(MigrationOperation operation) => operation switch
    {
        AlterTableOperation alter => (alter.Schema, alter.Name),

        AlterColumnOperation
            or DropColumnOperation
            or AddForeignKeyOperation
            or DropForeignKeyOperation
            or AddPrimaryKeyOperation
            or DropPrimaryKeyOperation
            or AddUniqueConstraintOperation
            or DropUniqueConstraintOperation
            or AddCheckConstraintOperation
            or DropCheckConstraintOperation
            when operation is ITableMigrationOperation on => (on.Schema, on.Table),

        _ => null,
    };

    /// <summary>The changes that touch what a descriptor of the source side depends on.</summary>
    /// <param name="descriptor">The descriptor.</param>
    /// <param name="unsaid">The schema an object without one is in, in the source's model.</param>
    public IEnumerable<BaseChange> Touching(ISchemaDescriptor descriptor, Identifier? unsaid) => Changes.Where(change => change switch
    {
        BaseChange.ColumnRenamed renamed => Reads(descriptor, renamed.Table, renamed.From),
        BaseChange.ColumnAltered altered => Reads(descriptor, altered.Table, altered.Column),
        BaseChange.ColumnDropped dropped => Reads(descriptor, dropped.Table, dropped.Column),
        BaseChange.TableRenamed renamed  => IsOn(descriptor, renamed.From),
        BaseChange.TableMoved moved      => IsOn(descriptor, moved.From),
        BaseChange.TableDropped dropped  => IsOn(descriptor, dropped.Table),
        BaseChange.TableRebuilt rebuilt  => IsOn(descriptor, rebuilt.Table),
        BaseChange.BaseObjectChanged changed => Needs(descriptor, unsaid).Contains(changed.From.In(_unsaid)),
    });

    /// <summary>
    /// Whether an operation is about a table an object is on, or about an object of EF Core's it
    /// needs, whatever it changes there.
    /// </summary>
    /// <param name="at">The place of the operation.</param>
    /// <param name="descriptor">A descriptor, as the model it is of names what it reads.</param>
    /// <param name="ofTheTarget">Whether that model is the target, and not the source.</param>
    /// <param name="unsaid">The schema an object without one is in, in that model.</param>
    public bool IsUnder(int at, ISchemaDescriptor descriptor, bool ofTheTarget, Identifier? unsaid)
    {
        return _byOperation[at].Any(change => change switch
        {
            BaseChange.TableRenamed renamed      => IsOn(descriptor, ofTheTarget ? renamed.To : renamed.From),
            BaseChange.TableMoved moved          => IsOn(descriptor, ofTheTarget ? moved.To : moved.From),
            BaseChange.ColumnRenamed renamed     => OnTheTable(renamed.Table),
            BaseChange.ColumnAltered altered     => OnTheTable(altered.Table),
            BaseChange.ColumnDropped dropped     => OnTheTable(dropped.Table),
            BaseChange.TableDropped dropped      => OnTheTable(dropped.Table),
            BaseChange.TableRebuilt rebuilt      => OnTheTable(rebuilt.Table),
            BaseChange.BaseObjectChanged changed => (ofTheTarget ? changed.To : changed.From) is { } about && Needs(descriptor, unsaid).Contains(about.In(_unsaid)),
        });

        bool OnTheTable(TableRef table) => IsOn(descriptor, ofTheTarget ? Forward(table) : table);
    }

    private static IEnumerable<BaseObject> Needs(ISchemaDescriptor descriptor, Identifier? unsaid)
        => DeclaredObjects.NeededBaseObjects(descriptor).Select(needed => needed.In(unsaid));

    /// <summary>The place of the first operation that drops an object a descriptor of the source side needs, or null.</summary>
    /// <param name="descriptor">The descriptor.</param>
    /// <param name="unsaid">The schema an object without one is in, in the source's model.</param>
    public int? DropOfWhatItNeeds(ISchemaDescriptor descriptor, Identifier? unsaid)
        => Needs(descriptor, unsaid).Where(_dropped.ContainsKey).Select(needed => (int?)_dropped[needed]).Min();

    /// <summary>The object of those an operation is about that a descriptor needs, or null.</summary>
    /// <param name="descriptor">A descriptor of either side.</param>
    /// <param name="objects">What the operation is about, as it names it.</param>
    /// <param name="unsaid">The schema an object without one is in, in the descriptor's model.</param>
    public BaseObject? NeededOf(ISchemaDescriptor descriptor, IEnumerable<BaseObject> objects, Identifier? unsaid)
    {
        var about = objects.Select(item => item.In(_unsaid)).ToHashSet();
        return Needs(descriptor, unsaid).FirstOrDefault(about.Contains);
    }

    private static bool Reads(ISchemaDescriptor descriptor, TableRef table, Identifier column) => descriptor.Dependencies.Any(dependency => dependency switch
    {
        Dependency.Column read      => read.Table.Equals(table) && read.Name.Equals(column),
        Dependency.WholeTable whole => whole.Ref.Equals(table),
        Dependency.SchemaObject     => false,
        Dependency.OnBaseObject     => false,
    });

    private static bool IsOn(ISchemaDescriptor descriptor, TableRef table) => TablesOf(descriptor).Contains(table);

    /// <summary>
    /// The tables an object is on: the table it is scoped to, and every table it reads. One answer
    /// for what an operation touches, for the refusal of an operation the provider does not write
    /// (#105) and for the refusal of a create on a table SQLite rebuilds (#145). The planner read
    /// the dependencies alone there, so an object of a table that reads no column of it, a trigger
    /// that calls a function and nothing else, escaped both refusals (#341).
    /// </summary>
    public static IEnumerable<TableRef> TablesOf(ISchemaDescriptor descriptor)
        => (descriptor.Scope is SchemaScope.Table scope ? [scope.Ref] : Enumerable.Empty<TableRef>())
            .Concat(descriptor.Dependencies.Select(dependency => dependency switch
            {
                Dependency.Column read      => read.Table,
                Dependency.WholeTable whole => whole.Ref,
                Dependency.SchemaObject     => null,
                Dependency.OnBaseObject     => null,
            }).OfType<TableRef>())
            .Distinct();
}
