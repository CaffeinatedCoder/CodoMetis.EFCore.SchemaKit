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
/// EF Core renames a table before it adds, renames or alters a column of it, and a column before
/// it alters it, and names the table and the column in those operations as the target model has
/// them. A descriptor of the source side names both as they were, so its tables and columns are
/// carried forward through the renames (<see cref="Forward(TableRef)" />) before they are compared.
/// </para>
/// <para>
/// What EF Core drops stands ahead of the rename and names its table as the source has it: a
/// column, and the keys and constraints SQLite's provider rebuilds a table for. A change written
/// for such an operation is carried forward to the name the table ends with, so every change
/// names its table as the target has it (issues 193 and 516). Measured on Npgsql, SQL Server and
/// SQLite, and held by a test that fails when EF Core sorts otherwise.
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

    private readonly Dictionary<TableRef, TableRef> _renamed = [];
    private readonly Dictionary<(TableRef Table, Identifier Column), Identifier> _renamedColumns = [];
    private readonly Dictionary<BaseObject, BaseObject> _moved = [];
    private readonly Dictionary<BaseObject, int> _dropped = [];

    // An operation names a schema only where the model has one, so one it leaves unsaid is the
    // schema the database puts an object without one in.
    private readonly Identifier? _unsaid;

    private BaseChanges(List<BaseChange> changes, List<Type> unknown, Identifier? unsaid)
    {
        _unsaid = unsaid;
        Changes = changes;
        Unknown = unknown;
    }

    public IReadOnlyList<BaseChange> Changes { get; }

    /// <summary>The types of the operations <see cref="Known" /> does not hold, each once.</summary>
    public IReadOnlyList<Type> Unknown { get; }

    /// <summary>A table of the source model as the target model names it.</summary>
    public TableRef Forward(TableRef table) => _renamed.GetValueOrDefault(table, table);

    /// <summary>A column of a table, the table as the target names it, as the target model names the column.</summary>
    public Identifier Forward(TableRef table, Identifier column) => _renamedColumns.GetValueOrDefault((table, column), column);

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

    public static BaseChanges Of(IReadOnlyList<MigrationOperation> operations, ISchemaDialect dialect, bool sqlite)
    {
        List<BaseChange> changes = [];
        List<Type> unknown = [];
        var result = new BaseChanges(changes, unknown, dialect.DefaultSchema);

        for (var at = 0; at < operations.Count; at++)
        {
            var operation = operations[at];

            // What an operation does is the dialect's to say: the provider's package knows what
            // its generator writes (#116).
            switch (dialect.EffectOf(operation) ?? throw new InvalidOperationException(SchemaKitStrings.EffectOfReturnedNull(dialect.GetType())))
            {
                case OperationEffect.Changes described:
                    foreach (var change in described.List)
                    {
                        switch (change)
                        {
                            case BaseChange.ColumnRenamed renamed:
                                result._renamedColumns[(renamed.Table, renamed.From)] = renamed.To;
                                break;
                            case BaseChange.TableRenamed renamed:
                                result._renamed[renamed.From] = renamed.To;
                                Carry(renamed.From, renamed.To);
                                break;
                            case BaseChange.TableMoved moved:
                                result._renamed[moved.From] = moved.To;
                                Carry(moved.From, moved.To);
                                break;
                            case BaseChange.BaseObjectChanged { To: { } to } moved when !to.Equals(moved.From):
                                result._moved[moved.From.In(result._unsaid)] = to.In(result._unsaid);
                                break;
                            case BaseChange.BaseObjectChanged { To: null } gone:
                                result._dropped.TryAdd(gone.From.In(result._unsaid), at);
                                break;
                        }

                        changes.Add(change);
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
            if (sqlite && RebuiltOnSqlite(operation) is var (schema, table))
            {
                BaseChange rebuilt = new BaseChange.TableRebuilt(Table(schema, table));
                if (!changes.Contains(rebuilt)) changes.Add(rebuilt);
            }
        }

        var distinct = changes.Distinct().ToList();
        changes.Clear();
        changes.AddRange(distinct);

        return result;

        TableRef Table(string? schema, string name) => new(schema is null ? null : dialect.Identifier(schema), dialect.Identifier(name));

        // An operation that stands ahead of the rename or the move of its table names the table as
        // the source has it, and EF Core puts what it drops there: keys and constraints, for which
        // SQLite's provider rebuilds the table, and columns. Every other change names its table as
        // the target has it, and so do these two, or the objects on a table that is renamed in the
        // same migration would not hear of the rebuild (#193) or of the dropped column (#516): a
        // descriptor's table is carried forward before it is compared, and the two never met. So
        // what was written for the table until here is given the name it has from here on; a
        // change whose operation stands behind the rename has that name already.
        void Carry(TableRef from, TableRef to)
        {
            for (var i = 0; i < changes.Count; i++)
            {
                changes[i] = changes[i] switch
                {
                    BaseChange.TableRebuilt rebuilt when rebuilt.Table.Equals(from)  => new BaseChange.TableRebuilt(to),
                    BaseChange.ColumnDropped dropped when dropped.Table.Equals(from) => dropped with { Table = to },
                    var other                                                        => other,
                };
            }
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
        BaseChange.ColumnAltered altered => ReadsAsRenamed(descriptor, altered.Table, altered.Column),
        BaseChange.ColumnDropped dropped => ReadsAsRenamed(descriptor, dropped.Table, dropped.Column),
        BaseChange.TableRenamed renamed  => IsOn(descriptor, renamed.To),
        BaseChange.TableMoved moved      => IsOn(descriptor, moved.To),
        BaseChange.TableDropped dropped  => IsOn(descriptor, dropped.Table),
        BaseChange.TableRebuilt rebuilt  => IsOn(descriptor, rebuilt.Table),

        // EF Core moves a sequence first and names it as the target has it in what follows, an
        // alteration or a restart. A drop and a move name it as the source has it.
        BaseChange.BaseObjectChanged changed => Needs(descriptor, unsaid).Any(needed
            => (changed.From.Equals(changed.To) ? _moved.GetValueOrDefault(needed, needed) : needed).Equals(changed.From.In(_unsaid))),
    });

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

    private bool Reads(ISchemaDescriptor descriptor, TableRef table, Identifier column) => descriptor.Dependencies.Any(dependency => dependency switch
    {
        Dependency.Column read      => Forward(read.Table).Equals(table) && read.Name.Equals(column),
        Dependency.WholeTable whole => Forward(whole.Ref).Equals(table),
        Dependency.SchemaObject     => false,
        Dependency.OnBaseObject     => false,
    });

    /// <summary>For an operation that comes after a rename of the column and names it as the target has it.</summary>
    private bool ReadsAsRenamed(ISchemaDescriptor descriptor, TableRef table, Identifier column) => descriptor.Dependencies.Any(dependency => dependency switch
    {
        Dependency.Column read      => Forward(read.Table).Equals(table) && Forward(table, read.Name).Equals(column),
        Dependency.WholeTable whole => Forward(whole.Ref).Equals(table),
        Dependency.SchemaObject     => false,
        Dependency.OnBaseObject     => false,
    });

    private bool IsOn(ISchemaDescriptor descriptor, TableRef table) => TablesOf(descriptor).Any(on => Forward(on).Equals(table));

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
