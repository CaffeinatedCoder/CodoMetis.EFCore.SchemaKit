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
/// The planner: what the declarations of two models amount to, as statements around the inner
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
        var from = Declared.Of(source);
        var to   = Declared.Of(target);
        if (from.Count == 0 && to.Count == 0) return SchemaOperationPlan.Empty;

        // What the consumer's model declares has to be something the database can hold: a name
        // taken twice fails at apply, in the middle of a migration. Only that model is held to it,
        // wherever it stands. A snapshot that holds a collision describes a database that exists,
        // or one that never did, and either way the way off it is a diff, Down included.
        if (to.Count > 0 && Declared.IsOwn(target!))
            NameClaims.Require([.. to.Select(t => (t.Contributor, t.Descriptor, t.EntityType, t.Declaration))], target!, Dialect);
        else if (from.Count > 0 && Declared.IsOwn(source!))
            NameClaims.Require([.. from.Select(s => (s.Contributor, s.Descriptor, s.EntityType, s.Declaration))], source!, Dialect);

        // What an operation of a type nobody has looked at does to these objects is not known.
        var changes = BaseChanges.Of(inner, Dialect, IsSqlite);
        if (changes.Unknown.Count > 0)
            throw new InvalidOperationException(SchemaKitStrings.UnknownOperation(changes.Unknown[0]));

        // An operation the provider writes nothing for leaves its table as it was, and an object
        // on that table would be compared, created or kept as if it had run (#105).
        foreach (var (operation, nothing) in changes.NotWritten)
        {
            foreach (var declared in from.Select(source => (Object: source, source.Descriptor)).Concat(to.Select(target => (Object: target, target.Descriptor))))
            {
                if (TablesOf(declared.Descriptor).FirstOrDefault(nothing.Tables.Contains) is { } table)
                    throw new InvalidOperationException(SchemaKitStrings.OperationNotWritten(Named(declared.Object), table, operation, nothing.WayOut));
            }
        }

        // The source side as EF Core's operations leave it, which is what the target is compared with.
        from = [.. from.Select(source => AfterOperations(source, changes))];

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

        var inPlace = new SchemaSql(Dialect);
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

        // A change in place runs after EF Core's operations, where a name it gives up or takes may
        // be held by something else; such a change is rebuilt instead (#99).
        if (inPlaceChanges.Count > 0)
            KeepInPlace(inPlaceChanges, sourceOrder, dropped, created, target!, inPlace);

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

        // Ahead of everything: the extensions what is created depends on. One statement for each,
        // however many objects need it, and whether one is needed at all is the dialect's answer
        // for the model the migration leads to. A dependency left unanswered here is an object
        // whose creation fails at apply, or on the one database that lacks the extension.
        //
        // An object that stays can come to need one too: a column's type changes, the database
        // rebuilds the object's index under the new type, and the operator class it then needs is
        // an extension's (#81). So what a target object depends on and its source did not counts
        // as well, though nothing is created.
        var needed = creates.SelectMany(create => Extensions(create.Descriptor))
            .Concat(same.Concat(changed).SelectMany(pair => Extensions(pair.Target.Descriptor).Except(Extensions(pair.Source.Before))))
            .Distinct();
        foreach (var extension in needed)
        {
            before.Subject = SchemaKitStrings.TheExtension(extension.Name);
            Dialect.EnsureExtension(extension, target!.Model, before);
        }

        // What the consumer's model says an object needs has to be there to need: a dependency
        // on an object nothing declares would be a create that fails at apply, or one on a
        // leftover of the database nobody tracks.
        if (to.Count > 0 && Declared.IsOwn(target!))
            RequireDependencies(targetOrder);

        // Before EF Core's operations: what is attached to tables goes first, the latest placement
        // first, then what tables are made of is created. Within each, an object that needs
        // another is dropped before it and created after it, whatever the placement and the
        // model's order say (#115).
        foreach (var drop in DependentsFirst([.. AttachedToTables(drops).OrderByDescending(d => d.Contributor.Placement.Rank).ThenByDescending(drops.IndexOf)]))
            drop.Contributor.Drop(drop.Before, For(before, drop, drop.Before));
        foreach (var create in DependenciesFirst([.. MadeBeforeTables(creates)], created: targetOrder))
            create.Contributor.Create(create.Descriptor, For(before, create, create.Descriptor));

        // After them: changes in place, then creates by placement, then what tables were made of.
        foreach (var create in DependenciesFirst([.. AttachedToTables(creates).OrderBy(c => c.Contributor.Placement.Rank).ThenBy(creates.IndexOf)], created: targetOrder))
            create.Contributor.Create(create.Descriptor, For(after, create, create.Descriptor));
        foreach (var drop in DependentsFirst([.. MadeBeforeTables(drops).Reverse()]))
            drop.Contributor.Drop(drop.Descriptor, For(after, drop, drop.Descriptor));

        return new SchemaOperationPlan(before.Operations, [.. inPlace.Operations, .. after.Operations]);
    }

    private static bool Is(DeclaredObject candidate, ISchemaDescriptor descriptor, Dependency.SchemaObject needed)
        => string.Equals(candidate.Declaration.Owner, needed.Owner, StringComparison.Ordinal)
           && descriptor.Scope.Equals(needed.Scope)
           && descriptor.Name.Equals(needed.Name);

    private static IEnumerable<Dependency.SchemaObject> Needs(ISchemaDescriptor descriptor) => descriptor.Dependencies.OfType<Dependency.SchemaObject>();

    // What a statement is for, as the migration says it of one that runs outside a transaction:
    // the object by the name the database has for it, which a declaration without a name lacks.
    private static string Subject(DeclaredObject resolved, ISchemaDescriptor descriptor)
        => SchemaKitStrings.TheObject(resolved.Declaration.Owner, descriptor.Name, resolved.EntityType.ShortName());

    private static SchemaSql For(SchemaSql sql, DeclaredObject resolved, ISchemaDescriptor descriptor)
    {
        sql.Subject = Subject(resolved, descriptor);
        return sql;
    }

    private static string Named(DeclaredObject resolved) => $"{DeclarationCodec.Describe(resolved.Declaration)} on {resolved.EntityType.ShortName()}";

    /// <summary>Every object of the consumer's model that another one says it needs is declared in it.</summary>
    private static void RequireDependencies(List<DeclaredObject> targets)
    {
        foreach (var target in targets)
        {
            foreach (var needed in Needs(target.Descriptor))
            {
                if (!targets.Any(candidate => Is(candidate, candidate.Descriptor, needed)))
                    throw new InvalidOperationException(SchemaKitStrings.DependsOnAnUndeclaredObject(Named(target), needed.Owner, needed.Name));
            }
        }
    }

    /// <summary>
    /// The creates of one phase, each after the creates of what it needs; otherwise in the order
    /// given. What is created before the tables cannot wait for what is created after them: a
    /// dependency that asks for it is refused.
    /// </summary>
    private static List<DeclaredObject> DependenciesFirst(List<DeclaredObject> creates, List<DeclaredObject> created)
    {
        foreach (var create in creates.Where(create => create.Contributor.Placement.IsBeforeTables))
        {
            foreach (var needed in Needs(create.Descriptor))
            {
                if (created.FirstOrDefault(candidate => Is(candidate, candidate.Descriptor, needed)) is { } later && !later.Contributor.Placement.IsBeforeTables)
                    throw new InvalidOperationException(SchemaKitStrings.NeedsWhatIsCreatedLater(Named(create), Named(later)));
            }
        }

        return InOrder(creates, (item, other) => Needs(item.Descriptor).Any(needed => Is(other, other.Descriptor, needed)));
    }

    /// <summary>The drops of one phase, each before the drops of what it needs, as the database has them before the migration.</summary>
    private static List<DeclaredObject> DependentsFirst(List<DeclaredObject> drops)
        => InOrder(drops, (item, other) => Needs(other.Before).Any(needed => Is(item, item.Before, needed)));

    /// <summary>
    /// The items with each one behind those it <paramref name="waitsFor" />, and otherwise in the
    /// order given: of the items that wait for nothing left, the first goes next. When every item
    /// left waits for another, they need each other in a circle, and no order creates them.
    /// </summary>
    private static List<DeclaredObject> InOrder(List<DeclaredObject> items, Func<DeclaredObject, DeclaredObject, bool> waitsFor)
    {
        List<DeclaredObject> left = [.. items];
        List<DeclaredObject> ordered = [];

        while (left.Count > 0)
        {
            var next = left.FirstOrDefault(item => !left.Any(other => !ReferenceEquals(other, item) && waitsFor(item, other)));
            if (next is null)
                throw new InvalidOperationException(SchemaKitStrings.DependencyCycle([.. left.Select(Named)]));

            ordered.Add(next);
            left.Remove(next);
        }

        return ordered;
    }

    // What an object is attached to is what it says it reads, here as wherever the planner asks
    // what an operation does to an object.
    private static IEnumerable<TableRef> TablesOf(ISchemaDescriptor descriptor) => descriptor.Dependencies
        .Select(dependency => dependency switch
        {
            Dependency.Column column    => column.Table,
            Dependency.WholeTable whole => whole.Ref,
            _                           => null,
        })
        .OfType<TableRef>();

    private static void RefuseCreatesARebuildWouldLose(IEnumerable<DeclaredObject> creates, BaseChanges changes)
    {
        HashSet<TableRef> rebuilt = [.. changes.Changes.OfType<BaseChange.TableRebuilt>().Select(rebuild => rebuild.Table)];
        if (rebuilt.Count == 0) return;

        foreach (var create in creates)
        {
            if (TablesOf(create.Descriptor).FirstOrDefault(rebuilt.Contains) is { } table)
                throw new InvalidOperationException(SchemaKitStrings.CreateOnARebuiltTable(
                    create.EntityType.ShortName(), DeclarationCodec.Describe(create.Declaration), table));
        }
    }

    /// <summary>
    /// Writes the changes in place whose names are free when they run, in the order they run, and
    /// makes each of the others a rebuild (#99).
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
    /// drops are not looked at here. The general answer is a ledger over the ordered actions (#115).
    /// </para>
    /// </remarks>
    private void KeepInPlace(
        List<(DeclaredObject Was, DeclaredObject Becomes, SchemaSql Statements)> changes,
        List<DeclaredObject> sources,
        HashSet<DeclaredObject> dropped,
        HashSet<DeclaredObject> created,
        IRelationalModel target,
        SchemaSql inPlace)
    {
        List<NameClaims.Taken>? held = null;
        foreach (var (was, becomes, statements) in changes)
        {
            List<NameClaims.Taken> gives = [.. Claims(was)];
            List<NameClaims.Taken> takes = [.. NameClaims.Of(becomes.Contributor, becomes.Descriptor, becomes.EntityType, becomes.Declaration, party: was)];

            // A change that names nothing anew holds what it held: nothing to compare.
            if (gives.Select(taken => taken.Claim).ToHashSet().SetEquals(takes.Select(taken => taken.Claim)))
            {
                inPlace.Append(statements);
                continue;
            }

            held ??= Held(sources, dropped, target);
            if (gives.Concat(takes).Any(claim => held.Any(other => NameClaims.Collide(claim, other, Dialect))))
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
        => NameClaims.Of(source.Contributor, source.Descriptor, source.EntityType, source.Declaration, party: source);

    /// <summary>
    /// An object of the source side as EF Core's operations leave it. The contributor is asked
    /// about each change that touches what the object depends on, with the object as it is now;
    /// the answer that asks most is kept. When the object follows every rename that touches it,
    /// its declaration is resolved again under the new names.
    /// </summary>
    private DeclaredObject AfterOperations(DeclaredObject source, BaseChanges changes)
    {
        Impact worst = new Impact.Unaffected();
        var renamed = false;
        var follows = true;

        foreach (var change in changes.Touching(source.Descriptor))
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
        if (!renamed || !follows)
            return source with { Impact = worst };

        var resolver = Resolvers.Create(source.EntityType, source.Table, source.Declaration, changes, source.Suffixed);
        return source with { Descriptor = source.Contributor.Resolve(source.Declaration, resolver), Before = source.Descriptor, Impact = worst };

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

    private static IEnumerable<DeclaredObject> MadeBeforeTables(IEnumerable<DeclaredObject> objects) => objects.Where(o => o.Contributor.Placement.IsBeforeTables);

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

    private static IEnumerable<SqlName> Extensions(ISchemaDescriptor descriptor)
        => descriptor.Dependencies.OfType<Dependency.Extension>().Select(extension => extension.Name);
}

/// <summary>
/// How the kernel reads a contributor's declarations without knowing their type.
/// <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> implements it, and the registry takes
/// no contributor that does not derive from that class.
/// </summary>
internal interface IDeclarationSource
{
    IReadOnlyList<ISchemaObject> Declarations(IReadOnlyEntityType entityType);
}
