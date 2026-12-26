using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// The planner: what the declarations of two models amount to, as statements among the inner
/// differ's operations.
/// </summary>
/// <remarks>
/// <para>
/// Both sides are read the same way: each declaration through its contributor, each descriptor
/// through the kernel's resolver. Equal descriptors are the same object and produce nothing, which
/// is what makes a snapshot diff empty; nothing here compares SQL text.
/// </para>
/// <para>
/// What it needs is resolved when the first declaration is met. A context that declares nothing gets
/// an empty plan and never builds a dialect, which reads the design-time model.
/// </para>
/// <para>
/// The inner differ's operations are read, never changed: each is a <see cref="BaseChange" /> or
/// harmless (<see cref="BaseChanges" />), and the contributor of every object that depends on what
/// one changes is asked <c>ImpactOf</c>. That is how an object both models declare unchanged is
/// created again when the database loses it, and taken out of the way of an operation that cannot
/// run while it exists.
/// </para>
/// <para>
/// An object that follows EF Core's renames is compared as it will be after them: its declaration
/// is resolved again under the names the target gives the table and its columns. That is what
/// keeps a rename of a table or a column from rebuilding what reads it. A drop is written for the
/// object as it is before EF Core's operations, since drops run before them.
/// </para>
/// </remarks>
internal sealed class SchemaOperationPlanner(IServiceProvider services) : ISchemaOperationPlanner
{
    private DeclaredObjects Declared => field ??= new DeclaredObjects(services);

    private SchemaResolverFactory Resolvers => field ??= services.GetRequiredService<SchemaResolverFactory>();

    private ISchemaDialect Dialect => field ??= services.GetRequiredService<ISchemaDialect>();

    private bool IsSqlite => services.GetRequiredService<IDatabaseProvider>().Name == "Microsoft.EntityFrameworkCore.Sqlite";

    public SchemaOperationPlan Plan(IRelationalModel? source, IRelationalModel? target, IReadOnlyList<MigrationOperation> inner)
    {
        var (declaredFrom, declaredTo) = (Declared.Of(source), Declared.Of(target));
        if (declaredFrom.IsEmpty && declaredTo.IsEmpty) return new SchemaOperationPlan(inner);

        // What the consumer's model declares has to be something the database can hold and a
        // migration can be made of, and everything that is not is refused at once (#44): a name
        // taken twice fails at apply in the middle of a migration, and so does a create of what
        // needs something the model does not have, or it lands on a leftover nobody tracks. Only
        // that model is held to it, wherever it stands, by the method the verifier asks (#289).
        // A snapshot that holds any of it describes a database that exists, or one that never
        // did, and either way the way off it is a diff, Down included.
        var from = OfASide(declaredFrom, source);
        var to   = OfASide(declaredTo, target);

        // What an operation of a type nobody has looked at does to these objects is not known.
        var changes = BaseChanges.Of(inner, Dialect, IsSqlite);
        if (changes.Unknown.Count > 0)
            throw new InvalidOperationException(SchemaKitStrings.UnknownOperation(changes.Unknown[0]));

        // An operation the provider writes nothing for leaves its table as it was, and an object
        // on that table would be compared, created or kept as if it had run (#105).
        var (fromUnsaid, toUnsaid) = (UnsaidIn(source), UnsaidIn(target));
        foreach (var (operation, nothing) in changes.NotWritten)
        {
            foreach (var declared in from.Select(source => (Object: source, source.Descriptor, Unsaid: fromUnsaid)).Concat(to.Select(target => (Object: target, target.Descriptor, Unsaid: toUnsaid))))
            {
                // And one about a sequence, for an object that needs it (#383).
                if (changes.NeededOf(declared.Descriptor, nothing.Objects, declared.Unsaid) is { } needed)
                    throw new InvalidOperationException(SchemaKitStrings.OperationNotWritten(Named(declared.Object), needed, operation, nothing.WayOut));
                if (TablesOf(declared.Descriptor).FirstOrDefault(nothing.Tables.Contains) is { } table)
                    throw new InvalidOperationException(SchemaKitStrings.OperationNotWritten(Named(declared.Object), table, operation, nothing.WayOut));
            }
        }

        // What the provider leaves out of an operation under a declared object, right behind it: the
        // statements after it, EF Core's own among them, name the table as if it had been written (#544).
        Dictionary<int, IReadOnlyList<MigrationOperation>> completions = [];
        for (var at = 0; at < inner.Count; at++)
        {
            if (!from.Any(source => changes.IsUnder(at, source.Descriptor, ofTheTarget: false, fromUnsaid))
                && !to.Any(target => changes.IsUnder(at, target.Descriptor, ofTheTarget: true, toUnsaid))) continue;

            var completion = new SchemaSql(Dialect);
            Dialect.Complete(inner[at], completion);
            if (completion.Operations.Count > 0) completions.Add(at, completion.Operations);
        }

        // The source side as EF Core's operations leave it, which is what the target is compared with.
        from = [.. from.Select(source => AfterOperations(source, changes, fromUnsaid))];

        // The order statements are written in is the order of the models, whatever the matching
        // below takes out of the two lists.
        List<DeclaredObject> sourceOrder = [.. from];
        List<DeclaredObject> targetOrder = [.. to];

        // Equal descriptors are the same object: nothing to do, unless an operation of EF Core's does something to it.
        var same = Pair(from, to, (s, t) => s.EqualTo(t));

        // What is left on both sides and is the same object by name, or the same but for its name,
        // changed. How it gets from the one to the other is the contributor's answer.
        var changed = Pair(from, to, (s, t) => s.SameObjectAs(t));
        changed.AddRange(Pair(from, to, (s, t) => s.SameButForTheNameAs(t)));

        // What an earlier package declared and the consumer's model has nothing in place of is not
        // dropped until the model says so (#479). Down leads to the snapshot and creates it.
        if (from.Any(gone => gone.OfAnEarlierPackage) && source is not null && target is not null && Declared.IsOwn(target))
            LegacyDrops.Require(from, targetOrder, source, target, changes);

        var inPlace = new SchemaSql(Dialect);
        var inPlaceBeforeTables = new SchemaSql(Dialect);
        List<(DeclaredObject Was, DeclaredObject Becomes, SchemaSql Statements)> inPlaceChanges = [];
        HashSet<DeclaredObject> dropped = new(from, ReferenceEqualityComparer.Instance);
        HashSet<DeclaredObject> created = new(to, ReferenceEqualityComparer.Instance);

        foreach (var (was, becomes) in same)
        {
            switch (Decided(was))
            {
                case Impact.RebuildAround:
                    dropped.Add(was);
                    created.Add(becomes);
                    break;

                // The database drops it with the operation, so there is nothing to drop, and the
                // target declares it, so it is created again.
                case Impact.Lost:
                    created.Add(becomes);
                    break;
            }
        }

        foreach (var (was, becomes) in changed)
        {
            // An operation that takes the object away, or cannot run while it is there, decides
            // before the contributor is asked how to get from the one to the other: statements
            // in place would be written for an object that is gone by the time they run.
            switch (Decided(was))
            {
                case Impact.RebuildAround:
                    dropped.Add(was);
                    created.Add(becomes);
                    continue;

                case Impact.Lost:
                    created.Add(becomes);
                    continue;
            }

            // The answer's statements are kept only if the change stays in place: the planner can
            // still turn it into a rebuild below, and then they must not reach the migration.
            var statements = new SchemaSql(Dialect) { Subject = Subject(becomes, becomes.Descriptor) };
            switch (was.Contributor.Plan(was.Descriptor, becomes.Descriptor, statements))
            {
                case SchemaChange.None:
                    break;

                case SchemaChange.InPlace:
                    inPlaceChanges.Add((was, becomes, statements));
                    break;

                case SchemaChange.Rebuild:
                    // What tables are made of is created before them and dropped after them, so it
                    // cannot be taken away and put back around them.
                    if (was.Contributor.Placement.IsBeforeTables)
                        throw new InvalidOperationException(SchemaKitStrings.RebuildBeforeTables(was.Contributor.GetType(), becomes.Descriptor.Name));

                    dropped.Add(was);
                    created.Add(becomes);
                    break;
            }
        }

        // A change in place runs where its placement puts it, where a name it gives up or takes may
        // be held by something else; such a change is rebuilt instead (#99).
        if (inPlaceChanges.Count > 0)
            KeepInPlace(inPlaceChanges, sourceOrder, dropped, created, target!, inPlace, inPlaceBeforeTables);

        // An object that stays is neither dropped nor created, so nothing orders it around what it
        // needs: refused while what it needs is dropped, created again or taken away (#384).
        RefuseWhatStaysWhileWhatItNeedsDoesNot(
            [.. same, .. changed], sourceOrder, targetOrder, dropped, created,
            goesEarly: source => changes.DropOfWhatItNeeds(source.Before, fromUnsaid) is not null);

        List<DeclaredObject> drops = [.. sourceOrder.Where(dropped.Contains)];
        List<DeclaredObject> creates = [.. targetOrder.Where(created.Contains)];

        // SQLite's generator moves a table rebuild to the end of the migration, behind every
        // statement written after the operation it stands for. A create on such a table runs on
        // the old table, which the rebuild then drops, and the object with it: the migration
        // applies and the database lacks what the model declares, or the create meets the object
        // that is still there and fails at apply (#145). Neither is left to happen: until the
        // generator places such a create behind the rebuild (#115), it is refused here. Only
        // SQLite's operations are read as rebuilds, so nothing is asked of another provider.
        RefuseCreatesARebuildWouldLose(AttachedToTables(creates), changes);

        var before = new SchemaSql(Dialect);
        var after  = new SchemaSql(Dialect);

        // Ahead of everything: what the dialect ensures of what a created object needs, an
        // extension for one. One statement for each, however many objects need it, and whether one
        // is needed at all is the dialect's answer for the model the migration leads to. That
        // everything needed comes from somewhere was asked of the context's own model above; a
        // snapshot is read as it is.
        //
        // An object that stays can come to need one too: a column's type changes, the database
        // rebuilds the object's index under the new type, and the operator class it then needs is
        // an extension's (#81). So what a target object depends on and its source did not counts
        // as well, though nothing is created.
        var neededNow = creates.SelectMany(create => DeclaredObjects.NeededBaseObjects(create.Descriptor))
            .Concat(same.Concat(changed).SelectMany(pair => DeclaredObjects.NeededBaseObjects(pair.Target.Descriptor).Except(DeclaredObjects.NeededBaseObjects(pair.Source.Before))))
            .Distinct();
        foreach (var needed in neededNow.Where(needed => Dialect.SourceOf(needed, target!) is BaseObjectSource.Ensured))
        {
            before.Subject = needed.ToString();
            Dialect.Ensure(needed, target!.Model, before);
        }

        // Before EF Core's operations: what is attached to tables goes, the latest placement first.
        // Within each phase an object that needs another is dropped before it and created after
        // it, whatever the placement and the model's order say (#115).
        var (dropsAttached, dropsMadeBefore) = PlanOrder.Drops(drops);
        var (createsBefore, createsAfter) = PlanOrder.Creates(creates, created: targetOrder);

        foreach (var drop in dropsAttached)
            drop.Contributor.Drop(drop.Before, For(before, drop, drop.Before));

        // Among them, ahead of the first that uses it: what tables are made of, created and then
        // changed. A schema that holds a declared object from now on is ensured there too.
        var made = new SchemaSql(Dialect);
        foreach (var create in createsBefore)
            create.Contributor.Create(create.Descriptor, For(made, create, create.Descriptor));
        made.Append(inPlaceBeforeTables);

        var point = PointBeforeTables(inner);
        var changedBefore = inPlaceChanges.Where(change => IsMadeBeforeTables(change.Was)).Select(change => change.Becomes);
        if (createsBefore.Concat(changedBefore).FirstOrDefault() is { } first)
            RefuseWhatIsMadeAheadOfWhatItMayNeed(first, inner, point);

        // And ahead of the drop of what it needs, the drop of an object EF Core's differ would
        // otherwise leave holding on to a sequence that goes (#383).
        var early = DropsAheadOfWhatTheyNeed(dropsMadeBefore, changes, inner, fromUnsaid);

        var schemas = NewSchemas(sourceOrder, source, targetOrder, target, inner);

        // After them: changes in place, then creates by placement, then what tables were made of.
        foreach (var create in createsAfter)
            create.Contributor.Create(create.Descriptor, For(after, create, create.Descriptor));
        foreach (var drop in dropsMadeBefore.Where(drop => !early.ContainsKey(drop)))
            drop.Contributor.Drop(drop.Descriptor, For(after, drop, drop.Descriptor));

        List<MigrationOperation> operations = [.. before.Operations];
        for (var at = 0; at <= inner.Count; at++)
        {
            foreach (var drop in dropsMadeBefore.Where(drop => early.TryGetValue(drop, out var ahead) && ahead == at))
            {
                var gone = new SchemaSql(Dialect);
                drop.Contributor.Drop(drop.Descriptor, For(gone, drop, drop.Descriptor));
                operations.AddRange(gone.Operations);
            }

            if (at == point)
            {
                operations.AddRange(schemas);
                operations.AddRange(made.Operations);
            }

            if (at < inner.Count) operations.Add(inner[at]);
            if (completions.TryGetValue(at, out var rest)) operations.AddRange(rest);
        }

        operations.AddRange(inPlace.Operations);
        operations.AddRange(after.Operations);

        // Nothing added: the inner differ's own list, as a context that declares nothing gets it.
        return new SchemaOperationPlan(operations.Count == inner.Count ? inner : operations);
    }

    /// <summary>
    /// The objects of one side of a diff, each once. One object under two declarations pairs once:
    /// the other copy is left over and dropped while the model still declares it (#337). In the
    /// consumer's model that is a finding among the others. A snapshot holds it after a merge that
    /// kept both of two branches' declarations of one index, each under its own key; two of the
    /// model's are read there as the one object they are (#445).
    /// </summary>
    private List<DeclaredObject> OfASide(DeclaredModel declared, IRelationalModel? model)
    {
        if (declared.IsEmpty) return [];
        if (!Declared.IsOwn(model!)) return DeclaredObjects.EachOnce(declared.Objects);

        Declared.RequireSound(declared, model!);
        return [.. declared.Objects];
    }

    /// <summary>
    /// Where what tables are made of is created and changed: ahead of the first operation that uses
    /// it, a table created or a column added or altered, and otherwise behind them all (#115).
    /// </summary>
    /// <remarks>
    /// EF Core sorts a migration: its drops first, then the schemas, the renames and moves, the
    /// change of the database, which creates the extensions a model declares, and the new
    /// sequences, and behind them the altered and added columns and the new tables. So at this
    /// point everything of EF Core's that such an object can need is there
    /// (<c>EF_Cores_differ_puts_what_a_type_can_need_ahead_of_what_uses_it</c>). Until #115 it was
    /// created ahead of every operation, where its schema was missing (#318), and changed behind
    /// every one, where a table that already named it by its new name was created before it had it.
    /// </remarks>
    private static int PointBeforeTables(IReadOnlyList<MigrationOperation> inner)
    {
        for (var at = 0; at < inner.Count; at++)
            if (inner[at] is CreateTableOperation or AddColumnOperation or AlterColumnOperation) return at;

        return inner.Count;
    }

    private static void RefuseWhatIsMadeAheadOfWhatItMayNeed(DeclaredObject made, IReadOnlyList<MigrationOperation> inner, int point)
    {
        var late = inner.Skip(point).FirstOrDefault(operation
            => operation is EnsureSchemaOperation or AlterDatabaseOperation or CreateSequenceOperation or RenameSequenceOperation);
        if (late is not null)
            throw new InvalidOperationException(SchemaKitStrings.MadeBeforeWhatItMayNeed(Named(made), inner[point].GetType(), late.GetType()));
    }

    /// <summary>
    /// The drops of what tables are made of that cannot wait for the end, each with the place of
    /// the operation it goes ahead of: EF Core drops a sequence behind the tables and columns it
    /// drops and alters, so there an object that needs the sequence is used by nothing any more.
    /// </summary>
    /// <remarks>
    /// Refused instead, such a drop would refuse the migration that brings the object and its
    /// sequence together, since EF Core scaffolds a migration's Down with it.
    /// </remarks>
    private static Dictionary<DeclaredObject, int> DropsAheadOfWhatTheyNeed(
        List<DeclaredObject> drops, BaseChanges changes, IReadOnlyList<MigrationOperation> inner, Identifier? unsaid)
    {
        Dictionary<DeclaredObject, int> early = new(ReferenceEqualityComparer.Instance);

        // An object stands ahead of what it needs, so what it needs is placed before it here, and
        // it goes no later than that.
        foreach (var drop in drops.AsEnumerable().Reverse())
        {
            var needed = DeclaredObjects.Needs(drop.Before)
                .SelectMany(need => early.Where(other => DeclaredObjects.Is(other.Key, other.Key.Before, need)).Select(other => (int?)other.Value));
            if (needed.Append(changes.DropOfWhatItNeeds(drop.Before, unsaid)).Min() is not { } at) continue;

            if (inner.Skip(at).FirstOrDefault(operation => operation is DropTableOperation or DropColumnOperation or AlterColumnOperation) is { } user)
                throw new InvalidOperationException(SchemaKitStrings.DroppedBeforeWhatUsesIt(Named(drop), inner[at].GetType(), user.GetType()));

            early.Add(drop, at);
        }

        return early;
    }

    /// <summary>
    /// The schemas that hold a declared object from now on and held nothing before, each as EF
    /// Core's own operation (#115). EF Core ensures the schemas of its own objects alone, so an
    /// object of the model in a schema no table is in was created in a schema nobody had made.
    /// </summary>
    /// <remarks>
    /// EF Core's rule for a table, applied to what is declared: a schema of the target that the
    /// source has nothing in, whichever of the two put it there. The one an object without a schema
    /// is in is the database's own and is not created; one EF Core ensures in the same migration is
    /// not ensured twice; and none is dropped, as EF Core drops none. The operation asks whether
    /// the schema is there, so one that is, by hand or by another context, is passed over.
    /// </remarks>
    private List<EnsureSchemaOperation> NewSchemas(
        List<DeclaredObject> sources, IRelationalModel? source, List<DeclaredObject> targets, IRelationalModel? target, IReadOnlyList<MigrationOperation> inner)
    {
        if (target is null || targets.Count == 0) return [];

        HashSet<string?> there =
        [
            null,
            Dialect.DefaultSchema?.Name,
            .. inner.OfType<EnsureSchemaOperation>().Select(ensure => ensure.Name),
            .. sources.Select(item => DeclaredObjects.SchemaOf(item.Before, UnsaidIn(source))),
            .. source?.Tables.Where(table => !table.IsExcludedFromMigrations).Select(table => table.Schema) ?? [],
            .. source?.Sequences.Select(sequence => sequence.Schema) ?? [],
        ];

        return [.. targets.Select(item => DeclaredObjects.SchemaOf(item.Descriptor, UnsaidIn(target)))
            .Where(there.Add)
            .Select(schema => new EnsureSchemaOperation { Name = schema! })];
    }

    // What a statement is for, as the migration says it of one that runs outside a transaction:
    // the object by the name the database has for it, which a declaration without a name lacks.
    // The text is written into the migration (StatementStamp), so it is no description: it has the
    // entity type's short name, as every migration scaffolded before #676 has it.
    private static string Subject(DeclaredObject resolved, ISchemaDescriptor descriptor)
        => SchemaKitStrings.TheObject(
            resolved.Declaration.Owner, descriptor.Name, resolved.EntityType is { } entityType ? $"on {entityType.ShortName()}" : resolved.Place);

    private static SchemaSql For(SchemaSql sql, DeclaredObject resolved, ISchemaDescriptor descriptor)
    {
        sql.Subject = Subject(resolved, descriptor);
        return sql;
    }

    private static string Named(DeclaredObject resolved) => DeclaredObjects.Named(resolved);

    private static IEnumerable<TableRef> TablesOf(ISchemaDescriptor descriptor) => BaseChanges.TablesOf(descriptor);

    /// <summary>
    /// Refuses a plan in which a declared object stays while a declared object it needs does not
    /// (#384): every such object at once, and those that need one of them, to any depth.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An object stays when it is on both sides and neither dropped nor created: equal, changed in
    /// place, or changed with nothing to do. Its drop and its create are what the planner orders
    /// around what it needs (<see cref="DeclaredObjects.DependentsFirst" />,
    /// <see cref="DeclaredObjects.DependenciesFirst" />), so an object that has neither is not
    /// ordered at all.
    /// </para>
    /// <para>
    /// Both sides' edges count. What it needs as the database has it, read from <c>Before</c> as a
    /// drop is, must not be dropped (to be created again or not) nor taken away by an operation of
    /// EF Core's (<see cref="Impact.Lost" />): the object would be left on what is gone, or the
    /// drop would fail while it holds on. What it needs afterwards must not be created after the
    /// tables: a change in place runs ahead of those creates, and the object as it stays was made
    /// on the object before it. One created before the tables exists when a change in place runs,
    /// and is not refused. So a need that disappears in the diff is refused when what it named is
    /// dropped, and a need that appears when what it names is created after the tables. The
    /// mirror of the exemption holds too: what tables are made of is dropped after the changes in
    /// place, so a need the object no longer has afterwards, on such an object dropped and not
    /// lost, is given up before the drop runs and is not refused. Where the target still names
    /// it, which only a snapshot can hold, it is.
    /// </para>
    /// <para>
    /// A change in place of what is needed, a rename included, keeps it: the contributor said the
    /// object is the one it was. An object that needs it by its name differs with the name, so its
    /// own contributor is asked how it gets from the one to the other.
    /// </para>
    /// <para>
    /// An object that needs one refused here is refused with it: rebuilding the one, which is the
    /// way out today and the planner's own answer later, is what it then stays around.
    /// </para>
    /// </remarks>
    private static void RefuseWhatStaysWhileWhatItNeedsDoesNot(
        List<(DeclaredObject Source, DeclaredObject Target)> pairs,
        List<DeclaredObject> sources,
        List<DeclaredObject> targets,
        HashSet<DeclaredObject> dropped,
        HashSet<DeclaredObject> created,
        Func<DeclaredObject, bool> goesEarly)
    {
        var staying = pairs.Where(pair => !dropped.Contains(pair.Source) && !created.Contains(pair.Target)).ToList();
        if (staying.Count == 0) return;

        HashSet<DeclaredObject> gone = new(sources.Where(source => dropped.Contains(source) || source.Impact is Impact.Lost), ReferenceEqualityComparer.Instance);
        HashSet<DeclaredObject> made = new(targets.Where(target => created.Contains(target) && !target.Contributor.Placement.IsBeforeTables), ReferenceEqualityComparer.Instance);
        HashSet<DeclaredObject> refused = new(ReferenceEqualityComparer.Instance);
        List<string> stale = [];

        for (var found = true; found;)
        {
            found = false;
            foreach (var pair in staying.ToList())
            {
                if (Stale(pair) is not { } needed) continue;

                stale.Add(SchemaKitStrings.StaysWhileItNeeds(Named(pair.Target), Named(needed.Object), needed.What));
                staying.Remove(pair);
                refused.Add(pair.Source);
                refused.Add(pair.Target);
                gone.Add(pair.Source);
                made.Add(pair.Target);
                found = true;
            }
        }

        if (stale.Count > 0)
            throw new InvalidOperationException(SchemaKitStrings.StaysWhileWhatItNeedsDoesNot([.. stale.Distinct()]));

        (DeclaredObject Object, string What)? Stale((DeclaredObject Source, DeclaredObject Target) pair)
        {
            foreach (var need in DeclaredObjects.Needs(pair.Source.Before))
            {
                if (sources.FirstOrDefault(source => gone.Contains(source) && DeclaredObjects.Is(source, source.Before, need) && !DroppedAfterTheChange(source, pair.Target)) is { } source)
                    return (source, refused.Contains(source) ? "which stays too and is named here"
                        : source.Impact is Impact.Lost ? "which an operation of EF Core's in the migration takes away"
                        : "which the migration drops");
            }

            foreach (var need in DeclaredObjects.Needs(pair.Target.Descriptor))
            {
                if (targets.FirstOrDefault(target => made.Contains(target) && DeclaredObjects.Is(target, target.Descriptor, need)) is { } target)
                    return (target, refused.Contains(target) ? "which stays too and is named here" : "which the migration creates after the tables");
            }

            return null;
        }

        // What tables are made of is dropped after the changes in place: a need the object no
        // longer has afterwards is given up by its change before the drop runs. Not when the
        // target still names it, nor when an operation of EF Core's takes it away first, nor when
        // it goes ahead of a sequence it needs and so ahead of the change.
        bool DroppedAfterTheChange(DeclaredObject source, DeclaredObject target)
            => source.Contributor.Placement.IsBeforeTables
               && source.Impact is not Impact.Lost
               && !refused.Contains(source)
               && !goesEarly(source)
               && !DeclaredObjects.Needs(target.Descriptor).Any(need => DeclaredObjects.Is(source, source.Before, need));
    }

    private static void RefuseCreatesARebuildWouldLose(IEnumerable<DeclaredObject> creates, BaseChanges changes)
    {
        if (changes.Rebuilt.Count == 0) return;

        foreach (var create in creates)
        {
            if (TablesOf(create.Descriptor).FirstOrDefault(changes.Rebuilt.Contains) is { } table)
                throw new InvalidOperationException(SchemaKitStrings.CreateOnARebuiltTable(
                    create.Declaring, DeclarationCodec.Describe(create.Declaration), table));
        }
    }

    /// <summary>
    /// Writes the changes in place whose names are free when they run, in the order they run, and
    /// makes each of the others a rebuild (#99). What tables are made of is changed ahead of the
    /// tables and so ahead of the rest (#115).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A change in place runs after EF Core's operations and before the creates. When it renames an
    /// object, the name it gives up and the name it takes are compared, through the claims and the
    /// namespace rules of <see cref="NameClaims" />, with what holds a name at that moment: EF Core's
    /// objects as the target has them, since all of EF Core's operations have run; every declared
    /// object of the source as EF Core's operations leave it, but for those dropped before them or
    /// lost with them (what tables are made of is dropped last, so it is still there); and the
    /// changes in place written before this one, under their new names. A name EF Core takes is the
    /// failure of #99: <c>CREATE INDEX</c> under the name a constraint gives up runs while the
    /// constraint still holds it. A name another rename still holds is the same failure among
    /// declarations, which is how two constraints on two tables of one schema swapping names
    /// failed.
    /// </para>
    /// <para>
    /// A change that collides is rebuilt: the drop frees the old name before EF Core's operations,
    /// the create takes the new one after them and after every change in place, and the create
    /// ensures its extensions like any other. No temporary name is used. A name EF Core gives up is
    /// no collision: its operation has run, which is why a rename into the name of an index EF Core
    /// drops or renames in the same migration stays a rename, as the server confirms.
    /// </para>
    /// <para>
    /// This is a point fix. It reasons about one moment, the changes in place, with everything else
    /// in its phase as a whole: a name an object's create takes against EF Core's operations, a
    /// <c>BeforeTables</c> create against an <c>EnsureSchema</c>, and an order among creates or among
    /// drops are not looked at here. The general answer is a ledger over the ordered actions, which
    /// was left out of #115 on purpose (decided 2026-12-21): its answers are the ones given here but
    /// for one, a rename of what tables are made of whose old name EF Core takes behind it, which is
    /// refused by name though it could run. It comes with the first object that needs it.
    /// </para>
    /// </remarks>
    private void KeepInPlace(
        List<(DeclaredObject Was, DeclaredObject Becomes, SchemaSql Statements)> changes,
        List<DeclaredObject> sources,
        HashSet<DeclaredObject> dropped,
        HashSet<DeclaredObject> created,
        IRelationalModel target,
        SchemaSql attached,
        SchemaSql madeBefore)
    {
        List<NameClaims.Taken>? held = null;
        foreach (var (was, becomes, statements) in changes.OrderBy(change => IsMadeBeforeTables(change.Was) ? 0 : 1))
        {
            var inPlace = IsMadeBeforeTables(was) ? madeBefore : attached;

            List<NameClaims.Taken> gives = [.. Claims(was)];
            List<NameClaims.Taken> takes = [.. NameClaims.Of(becomes.Contributor, becomes.Descriptor, becomes.Description, party: was)];

            // A change that names nothing anew holds what it held: nothing to compare.
            if (gives.Select(taken => taken.Claim).ToHashSet().SetEquals(takes.Select(taken => taken.Claim)))
            {
                inPlace.Append(statements);
                continue;
            }

            held ??= Held(sources, dropped, target);
            var defaultSchema = NameClaims.DefaultSchemaOf(target, Dialect);
            if (gives.Concat(takes).Any(claim => held.Any(other => NameClaims.MayCollide(claim, other, defaultSchema, Dialect))))
            {
                if (was.Contributor.Placement.IsBeforeTables)
                    throw new InvalidOperationException(SchemaKitStrings.RenameBeforeTablesCollides(was.Contributor.GetType(), was.Descriptor.Name, becomes.Descriptor.Name));

                dropped.Add(was);
                created.Add(becomes);
                held.RemoveAll(taken => ReferenceEquals(taken.Party, was));
                continue;
            }

            inPlace.Append(statements);
            held.RemoveAll(taken => ReferenceEquals(taken.Party, was));
            held.AddRange(takes);
        }
    }

    /// <summary>What holds a name when the changes in place begin: EF Core's objects as the target has them, and the declared objects still there.</summary>
    private List<NameClaims.Taken> Held(List<DeclaredObject> sources, HashSet<DeclaredObject> dropped, IRelationalModel target)
    {
        List<NameClaims.Taken> held = [.. NameClaims.OfTheModel(target, Dialect)];
        foreach (var source in sources)
        {
            // Gone with an operation of EF Core's, or dropped before them. What tables are made of
            // is dropped after everything else, so it holds its name throughout.
            if (source.Impact is Impact.Lost) continue;
            if (dropped.Contains(source) && !source.Contributor.Placement.IsBeforeTables) continue;

            held.AddRange(Claims(source));
        }

        return held;
    }

    /// <summary>What an object of the source takes as EF Core's operations leave it: under the new names of its table and columns, and its own name still.</summary>
    private static IEnumerable<NameClaims.Taken> Claims(DeclaredObject source)
        => NameClaims.Of(source.Contributor, source.Descriptor, source.Description, party: source);

    /// <summary>
    /// An object of the source side as EF Core's operations leave it. The contributor is asked
    /// about each change that touches what the object depends on, with the object as it is now;
    /// the answer that asks most is kept. When the object follows every rename that touches it,
    /// its declaration is resolved again under the new names.
    /// </summary>
    private DeclaredObject AfterOperations(DeclaredObject source, BaseChanges changes, Identifier? unsaid)
    {
        Impact worst = new Impact.Unaffected();
        var renamed = false;
        var follows = true;

        foreach (var change in changes.Touching(source.Descriptor, unsaid))
        {
            var impact = source.Contributor.ImpactOf(source.Descriptor, change);
            if (Weight(impact) > Weight(worst)) worst = impact;

            if (change is BaseChange.ColumnRenamed or BaseChange.TableRenamed or BaseChange.TableMoved)
            {
                renamed = true;
                follows &= impact is Impact.Follows;
            }
        }

        // An answer other than Follows to a rename says the object stays as it was, under the old
        // names: then it is compared as it was, and the difference is the contributor's to plan.
        // A declaration of the model is resolved without a table, so the renames of EF Core's
        // operations reach nothing it is resolved from, and it is compared as it is (#445).
        if (!renamed || !follows || source is not { EntityType: { } entityType, Table: { } table })
            return source with { Impact = worst };

        var resolver = Resolvers.Create(entityType, table, source.Declaration, changes, source.Suffixed);
        return source with { Descriptor = source.UnderItsName(source.Contributor.Resolve(source.Declaration, resolver)), Before = source.Descriptor, Impact = worst };

        static int Weight(Impact impact) => impact switch
        {
            Impact.Unaffected    => 0,
            Impact.Follows       => 1,
            Impact.Lost          => 2,
            Impact.RebuildAround => 3,
        };
    }

    /// <summary>The impact that decides the fate of an object that is on both sides.</summary>
    private static Impact Decided(DeclaredObject source)
    {
        // What tables are made of is created before them and dropped after them, so it cannot be
        // taken out of the way of an operation on one.
        if (source.Impact is Impact.RebuildAround && source.Contributor.Placement.IsBeforeTables)
            throw new InvalidOperationException(SchemaKitStrings.RebuildAroundBeforeTables(source.Contributor.GetType(), source.Descriptor.Name));

        return source.Impact;
    }

    private static IEnumerable<DeclaredObject> AttachedToTables(IEnumerable<DeclaredObject> objects) => objects.Where(o => !o.Contributor.Placement.IsBeforeTables);

    private static bool IsMadeBeforeTables(DeclaredObject declared) => declared.Contributor.Placement.IsBeforeTables;

    /// <summary>
    /// Takes the pairs for which <paramref name="match" /> holds out of both lists: each target with
    /// the first source that matches it, so that two equal declarations pair one to one.
    /// </summary>
    private static List<(DeclaredObject Source, DeclaredObject Target)> Pair(List<DeclaredObject> sources, List<DeclaredObject> targets, Func<DeclaredObject, DeclaredObject, bool> match)
    {
        List<(DeclaredObject, DeclaredObject)> pairs = [];
        foreach (var target in targets.ToList())
        {
            var index = sources.FindIndex(source => match(source, target));
            if (index < 0) continue;

            pairs.Add((sources[index], target));
            sources.RemoveAt(index);
            targets.Remove(target);
        }

        return pairs;
    }

    // The schema an object of the model without one is in: none for no model.
    private Identifier? UnsaidIn(IRelationalModel? model) => model is null ? null : NameClaims.DefaultSchemaOf(model, Dialect);
}

/// <summary>
/// How the kernel reads a contributor's declarations without knowing their type.
/// <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> and
/// <see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" /> implement it, and the registry
/// takes no contributor that does not derive from one of them.
/// </summary>
internal interface IDeclarationSource
{
    /// <summary>Whether the contributor's declarations are the model's, and on no entity type.</summary>
    bool OfTheModel { get; }

    IReadOnlyList<ISchemaObject> Declarations(IReadOnlyEntityType entityType);

    /// <summary>The contributor's declarations of the model, for a contributor that is <see cref="OfTheModel" />.</summary>
    IReadOnlyList<ISchemaObject> Declarations(IReadOnlyModel model);
}
