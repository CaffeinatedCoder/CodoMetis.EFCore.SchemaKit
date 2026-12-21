using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>A declaration as what the database will hold, with the contributor that renders it.</summary>
/// <param name="Contributor">The contributor of the declaration's owner.</param>
/// <param name="Descriptor">What is compared: for the source side, the object as it is after EF Core's operations.</param>
/// <param name="EntityType">The entity type the declaration is on, or null for a declaration of the model (#445), which is on none.</param>
/// <param name="Declaration">The declaration.</param>
internal sealed record DeclaredObject(ISchemaContributor Contributor, ISchemaDescriptor Descriptor, IReadOnlyEntityType? EntityType, ISchemaObject Declaration)
{
    /// <summary>
    /// The table of those the declaration lands on that this object is in, or null for a
    /// declaration of the model: one object, in no table.
    /// </summary>
    public StoreObjectIdentifier? Table { get; init; }

    /// <summary>Whether the declaration is the model's own, and on no entity type.</summary>
    public bool OfTheModel => EntityType is null;

    /// <summary>Where a message says the declaration is: <c>on Thing</c>, or <c>of the model</c>.</summary>
    public string Place => EntityType is { } entityType ? $"on {entityType.ShortName()}" : "of the model";

    /// <summary>What declares the object, at the beginning of a sentence: the entity type, or <c>The model</c>.</summary>
    public string Declaring => EntityType?.ShortName() ?? "The model";

    /// <summary>Whether a name the declaration states has the table's name behind it: a copy whose name is taken beyond its table.</summary>
    public bool Suffixed { get; init; }

    /// <summary>The object as the database has it before EF Core's operations, which is what a drop names.</summary>
    public ISchemaDescriptor Before { get; init; } = Descriptor;

    /// <summary>What EF Core's operations do to the object: of the contributor's answers, the one that asks most.</summary>
    public Impact Impact { get; init; } = new Impact.Unaffected();

    /// <summary>
    /// Equal descriptors of one contributor. Two contributors may share a descriptor type, and
    /// an equal descriptor of another's is another object: it is rendered by other statements.
    /// </summary>
    public bool EqualTo(DeclaredObject other) => SameKindAs(other) && Descriptor.Equals(other.Descriptor);

    public bool SameObjectAs(DeclaredObject other)
        => SameKindAs(other) && Descriptor.Scope.Equals(other.Descriptor.Scope) && Descriptor.Name.Equals(other.Descriptor.Name);

    public bool SameButForTheNameAs(DeclaredObject other)
        => SameKindAs(other) && Descriptor.WithName(other.Descriptor.Name).Equals(other.Descriptor);

    // A contributor never sees another's descriptors, so two of different owners are never one.
    private bool SameKindAs(DeclaredObject other)
        => ReferenceEquals(Contributor, other.Contributor) && Descriptor.GetType() == other.Descriptor.GetType();
}

/// <summary>
/// The declarations of a model as the objects the database holds for them: each through its
/// contributor and the kernel's resolver, one object for each table the declaration lands on.
/// </summary>
/// <remarks>
/// <para>
/// One reading for everything that asks what a model declares: the planner, for both sides of a
/// diff, and the verifier, for the context's own model. Read twice by two implementations, a
/// model would be one set of objects to the migration and another to what checks the database
/// against it.
/// </para>
/// <para>
/// What it needs is resolved when the first declaration is met. A context that declares nothing
/// never builds a dialect, which reads the design-time model.
/// </para>
/// </remarks>
internal sealed class DeclaredObjects(IServiceProvider services)
{
    private SchemaContributorRegistry Registry => field ??= services.GetRequiredService<SchemaContributorRegistry>();

    private SchemaResolverFactory Resolvers => field ??= services.GetRequiredService<SchemaResolverFactory>();

    // Readers of an earlier package's annotations. They are made without the dialect, so asking
    // for them builds nothing a context without declarations must not build.
    private IReadOnlyList<ILegacyDeclarationSource> Legacy => field ??= OneReaderForEachAnnotation([.. services.GetServices<ILegacyDeclarationSource>()]);

    // One annotation has one reader, as one owner has one contributor. Two would each read the
    // same objects out of a snapshot: one copy pairs with what the model declares, and the other
    // is left over where the diff starts, so it is dropped while the model still declares it,
    // and the next diff is empty (#108). A reader says its annotation only once it is made, so
    // this is asked here and not where the reader is added.
    private static IReadOnlyList<ILegacyDeclarationSource> OneReaderForEachAnnotation(IReadOnlyList<ILegacyDeclarationSource> readers)
    {
        // An annotation of an entity type and one of a property are two annotations, whatever their names.
        Dictionary<(bool, string), ILegacyDeclarationSource> byAnnotation = [];
        foreach (var reader in readers)
        {
            if (!byAnnotation.TryAdd((reader.OnProperties, reader.Annotation), reader))
                throw new InvalidOperationException(SchemaKitStrings.TwoReadersForOneAnnotation(
                    reader.Annotation, byAnnotation[(reader.OnProperties, reader.Annotation)].GetType(), reader.GetType()));
        }

        return readers;
    }

    /// <summary>
    /// Whether the model is the one the consumer writes: the context's own design-time model, told
    /// by reference. Where a model stands in a diff does not say it. EF Core's scaffolder asks for
    /// Down as <c>GetDifferences(model, snapshot)</c> whenever Up is not empty, and
    /// <c>migrations remove</c> asks <c>HasDifferences</c> of two snapshots (#98). So what holds a
    /// consumer's model is asked of this one model wherever it stands, and every other model, a
    /// snapshot or a migration's target model, is only read.
    /// </summary>
    /// <remarks>
    /// Asked when a declaration or an earlier package's annotation is met, and not before: a
    /// context that declares nothing does not have its model resolved here.
    /// </remarks>
    public bool IsOwn(IRelationalModel model) => ReferenceEquals(model.Model, Own);

    private IModel Own => field ??= services.GetRequiredService<IDesignTimeModel>().Model;

    private ISchemaDialect Dialect => field ??= services.GetRequiredService<ISchemaDialect>();

    /// <summary>
    /// What the consumer's own model is held to before anything is made of it or said about it:
    /// no name taken twice, what each contributor says of its objects in the model as a whole,
    /// nothing needed that the model does not declare, and an order to create it in. The planner
    /// asks it of that model on whichever side of a diff it stands, and the verifier asks it
    /// before it reads a database.
    /// </summary>
    /// <remarks>
    /// One method for both readers (#289). Asked by one and not by the other, a model no
    /// migration can be made of would be verified: under a name its declaration shares with an
    /// index of EF Core's own, that index would be taken for the declared one, and the report
    /// would be clean for a database that holds none of it; two objects that need each other
    /// were found where a database held them, and the report was clean.
    /// </remarks>
    public void RequireSound(IReadOnlyList<DeclaredObject> objects, IRelationalModel model)
    {
        RequireEachOnce(objects);
        RequireOneForEachName(objects);
        RequireFindings(objects, model);
        RequireDependencies(objects);
        RequireBaseObjects(objects, model);
        RequireOrder(objects);
    }

    /// <summary>
    /// Every finding about the model, at once, in one <see cref="SchemaValidationException" />:
    /// each name taken twice where the database keeps a name once, between two declared objects
    /// or between one and an object of EF Core's own (<c>SK1001</c>), each two names the database
    /// may take for one, which only it can say (<c>SK1002</c>), and behind them what each
    /// contributor finds in its own objects of the model as a whole (<c>Check</c>, #400, #411).
    /// </summary>
    /// <remarks>
    /// A contributor is asked once, with every object of its owner in the order of the model, and
    /// the contributors in the order their first objects are met. One without an object here is
    /// not asked: it has nothing in the model to hold.
    /// </remarks>
    public void RequireFindings(IReadOnlyList<DeclaredObject> objects, IRelationalModel model)
    {
        var findings = NameClaims.Findings([.. objects.Select(o => (o.Contributor, o.Descriptor, o.Place, o.Declaration))], model, Dialect);

        foreach (var owned in objects.GroupBy(item => item.Contributor, ReferenceEqualityComparer.Instance))
        {
            var contributor = (ISchemaContributor)owned.Key!;
            findings.AddRange(contributor.Check(new SchemaCheck<ISchemaObject, ISchemaDescriptor>(
                [.. owned.Select(item => new CheckedObject<ISchemaObject, ISchemaDescriptor>(
                    item.Declaration, item.Descriptor, TableOf(item, model), NameClaims.Describe(item.Declaration, item.Descriptor, item.Place)))],
                model)));
        }

        if (findings.Count > 0) throw new SchemaValidationException(findings);
    }

    // The relational table an object landed on; none for a declaration of the model.
    private static ITable? TableOf(DeclaredObject item, IRelationalModel model)
        => item.Table is { StoreObjectType: StoreObjectType.Table } table
            ? model.FindTable(table.Name, table.Schema) ?? throw new System.Diagnostics.UnreachableException($"No table '{table.DisplayName()}' in the model it was landed on.")
            : null;

    /// <summary>Every object of the consumer's model that another one says it needs is declared in it.</summary>
    public static void RequireDependencies(IReadOnlyList<DeclaredObject> objects)
    {
        foreach (var target in objects)
        {
            foreach (var needed in Needs(target.Descriptor))
            {
                if (!objects.Any(candidate => Is(candidate, candidate.Descriptor, needed)))
                    throw new InvalidOperationException(SchemaKitStrings.DependsOnAnUndeclaredObject(Named(target), needed.Owner, needed.Name));
            }
        }
    }

    /// <summary>
    /// Everything of EF Core's or the provider's that an object of the consumer's model says it
    /// needs comes from somewhere, as the dialect says (#383): a sequence the model does not have
    /// is a create that fails at apply or one on a leftover, and a kind the dialect does not know
    /// is a dependency nobody follows.
    /// </summary>
    public void RequireBaseObjects(IReadOnlyList<DeclaredObject> objects, IRelationalModel model)
    {
        foreach (var target in objects)
        {
            foreach (var needed in NeededBaseObjects(target.Descriptor))
            {
                // The schema of a declared object is ensured by the migration that creates the
                // object (#115), whatever the dialect knows of EF Core's own.
                if (ReferenceEquals(needed.Kind, BaseObjectKinds.Schema)
                    && objects.Any(item => SchemaOf(item.Descriptor, NameClaims.DefaultSchemaOf(model, Dialect)) == needed.Name.Name))
                    continue;

                if (Dialect.SourceOf(needed, model) is BaseObjectSource.None)
                    throw new InvalidOperationException(SchemaKitStrings.NeedsWhatNothingBrings(Named(target), needed));
            }
        }
    }

    /// <summary>
    /// The schema an object of a schema is in, or null: an object of the database is in none, and
    /// one of a table is in its table's, which is EF Core's to create.
    /// </summary>
    /// <param name="descriptor">The object.</param>
    /// <param name="unsaid">The schema an object without one is in, in the object's model.</param>
    public static string? SchemaOf(ISchemaDescriptor descriptor, Identifier? unsaid)
        => descriptor.Scope is SchemaScope.Schema scope ? (scope.Name ?? unsaid)?.Name : null;

    public static IEnumerable<BaseObject> NeededBaseObjects(ISchemaDescriptor descriptor)
        => descriptor.Dependencies.OfType<Dependency.OnBaseObject>().Select(dependency => dependency.Object);

    /// <summary>
    /// The objects can be created from nothing: none needs another in a circle, and none created
    /// before the tables needs one created after them. Asked through the ordering the planner
    /// writes the creates of a migration in, as it orders the creates of one that builds the
    /// whole model, so the refusal is the planner's, in its words.
    /// </summary>
    public static void RequireOrder(IReadOnlyList<DeclaredObject> objects)
    {
        List<DeclaredObject> all = [.. objects];
        _ = PlanOrder.Creates(all, created: all);
    }

    /// <summary>
    /// The creates of one phase, each after the creates of what it needs; otherwise in the order
    /// given. What is created before the tables cannot wait for what is created after them: a
    /// dependency that asks for it is refused.
    /// </summary>
    public static List<DeclaredObject> DependenciesFirst(List<DeclaredObject> creates, List<DeclaredObject> created)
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
    public static List<DeclaredObject> DependentsFirst(List<DeclaredObject> drops)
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

    /// <summary>Whether an object, under a descriptor of its own, is the one another object says it needs: by its owner, its scope and its name.</summary>
    public static bool Is(DeclaredObject candidate, ISchemaDescriptor descriptor, Dependency.SchemaObject needed)
        => string.Equals(candidate.Declaration.Owner, needed.Owner, StringComparison.Ordinal)
           && descriptor.Scope.Equals(needed.Scope)
           && descriptor.Name.Equals(needed.Name);

    public static IEnumerable<Dependency.SchemaObject> Needs(ISchemaDescriptor descriptor) => descriptor.Dependencies.OfType<Dependency.SchemaObject>();

    /// <summary>What a message calls an object: its declaration, and the entity type it is on or the model.</summary>
    public static string Named(DeclaredObject resolved) => $"{DeclarationCodec.Describe(resolved.Declaration)} {resolved.Place}";

    /// <summary>
    /// Refuses a model that declares one object twice: two declarations of one contributor that
    /// resolve to equal descriptors in one table, or, of the model, in none. On an entity type the
    /// consumer's own model cannot (a repeated declaration and a name taken twice are refused
    /// before), a snapshot can, after a merge or a hand edit, and the planner pairs one copy and
    /// drops the other (#337). Nothing is replaced silently: one of the two is deleted from the
    /// snapshot, by hand.
    /// </summary>
    /// <remarks>
    /// Of the model the consumer's own model can (#445): the store keeps a schema as written, so a
    /// declaration that leaves its schema unsaid and one that names the schema it is then in are
    /// two keys, and the resolver puts both in that schema. Refused here and not as a name taken
    /// twice (<c>SK1001</c>), as the maintainer decided on 2026-12-21: the way out is to take one
    /// of them out, not to rename one.
    /// </remarks>
    public static void RequireEachOnce(IReadOnlyList<DeclaredObject> objects)
    {
        for (var i = 0; i < objects.Count; i++)
            for (var j = i + 1; j < objects.Count; j++)
                if (objects[i].EqualTo(objects[j]) && objects[i].Table == objects[j].Table)
                    throw new InvalidOperationException(objects[i].OfTheModel
                        ? SchemaKitStrings.ModelDeclaredTwice(Named(objects[i]), Named(objects[j]), objects[i].Descriptor.Name)
                        : SchemaKitStrings.DeclaredTwice(Named(objects[i]), Named(objects[j]), objects[i].Descriptor.Name));
    }

    /// <summary>
    /// One side of a diff with each object once: <see cref="RequireEachOnce" /> for the context's
    /// own model, and for any other the same, but for two declarations of the model that are one
    /// object, which are read as that one object.
    /// </summary>
    /// <remarks>
    /// A snapshot that holds such a pair is read, as the maintainer decided on 2026-12-21 (#445):
    /// it describes one object of the database under two annotations, as after a merge that kept
    /// both of two branches' spellings of its schema. Read as two, the one left over after the
    /// pairing would be dropped while the model still declares the object, so the second is
    /// passed over: it is the first, and nothing is lost by it. A pair of declarations on a table
    /// is refused in a snapshot as before (#337).
    /// </remarks>
    public List<DeclaredObject> EachOnce(List<DeclaredObject> objects, IRelationalModel? model)
    {
        if (objects.Count == 0 || IsOwn(model!))
        {
            RequireEachOnce(objects);
            return objects;
        }

        List<DeclaredObject> once = [];
        foreach (var item in objects)
        {
            if (item.OfTheModel && once.Any(earlier => earlier.OfTheModel && earlier.EqualTo(item))) continue;
            once.Add(item);
        }

        RequireEachOnce(once);
        return once;
    }

    /// <summary>
    /// Refuses two objects of the model of one contributor under one scope and name that are not
    /// one object: two overloads of a function, or two objects of a kind the database keeps once
    /// under a name.
    /// </summary>
    /// <remarks>
    /// The planner pairs an object of the source with one of the target by its scope and its name,
    /// and a dependency names an object by the same two: neither carries a signature. Two such
    /// objects would be paired with each other's counterparts, or one would be dropped while the
    /// model declares it. Decided by the maintainer on 2026-12-21 (#445): refused at the diff,
    /// with no signature in the contract. Asked of the context's own model alone; a snapshot that
    /// holds two is read, and the planner pairs each with what is left of the same name.
    /// </remarks>
    public static void RequireOneForEachName(IReadOnlyList<DeclaredObject> objects)
    {
        for (var i = 0; i < objects.Count; i++)
            for (var j = i + 1; j < objects.Count; j++)
                if (objects[i].OfTheModel && objects[j].OfTheModel && objects[i].SameObjectAs(objects[j]) && !objects[i].EqualTo(objects[j]))
                    throw new InvalidOperationException(SchemaKitStrings.OneNameForTwoObjectsOfTheModel(
                        Named(objects[i]), Named(objects[j]), objects[i].Declaration.Owner, objects[i].Descriptor.Name));
    }

    /// <summary>
    /// The base type whose table the entity type shares, the topmost one, or null when its table is
    /// its own. An object is attached to a table, not to the rows of one type in it: declared on a
    /// derived type, an exclusion constraint or a unique index would hold among its siblings' rows
    /// too, and the database would refuse writes the model allows.
    /// </summary>
    private static IReadOnlyEntityType? TableOwner(IReadOnlyEntityType entityType)
    {
        if (StoreObjectIdentifier.Create(entityType, StoreObjectType.Table) is not { } table) return null;

        IReadOnlyEntityType? owner = null;
        for (var type = entityType.BaseType; type is not null; type = type.BaseType)
        {
            if (StoreObjectIdentifier.Create(type, StoreObjectType.Table) is { } shared && shared.Equals(table)) owner = type;
        }

        return owner;
    }

    /// <summary>
    /// The declaration as an object in each table it lands on (#118): one, unless its type is
    /// mapped with TPC and types derived from it have tables. The same on both sides of a diff, so
    /// a derived type that is added gets its copy by the next migration, and one that goes loses it.
    /// </summary>
    private IEnumerable<DeclaredObject> Land(ISchemaContributor contributor, IReadOnlyEntityType entityType, ISchemaObject declaration)
    {
        var landings = Landings.Of(entityType);

        // A declaration nothing lands would produce nothing, without an error.
        if (landings.Count == 0)
            throw new InvalidOperationException(SchemaKitStrings.DeclaredOnUnmappedType(entityType.ShortName(), DeclarationCodec.Describe(declaration)));

        // An entity split over tables: the declaration is in the one that has its columns.
        if (landings is [{ IsCopy: false }] && Landings.Fragments(entityType) is { Count: > 1 } fragments)
        {
            var (table, split) = InItsFragment(contributor, entityType, declaration, fragments);
            yield return new DeclaredObject(contributor, split, entityType, declaration) { Table = table };
            yield break;
        }

        foreach (var landing in landings)
        {
            var descriptor = ResolveIn(contributor, entityType, landing.Table, declaration);

            // A copy's name is the declaration's, and where a name is taken beyond its table two
            // objects cannot have it. Whether it is, the contributor's claims say, of the object as
            // resolved: one whose scope is wider than the table, a schema or the database. Then the
            // copy is resolved again with its table's name behind the name. A name the kernel
            // builds has the table in it already.
            var suffixed = landing.IsCopy && declaration.Name is not null && contributor.Claims(descriptor).Any(claim => claim.Scope is not SchemaScope.Table);
            if (suffixed)
                descriptor = contributor.Resolve(declaration, Resolvers.Create(entityType, landing.Table, declaration, suffixed: true));

            yield return new DeclaredObject(contributor, descriptor, entityType, declaration) { Table = landing.Table, Suffixed = suffixed };
        }
    }

    /// <summary>
    /// The declaration resolved in one table. A path without a column there is refused by the
    /// resolver; where the property is one the type inherits and the base type's table has it, the
    /// refusal names that type. An object there would hold among the rows of every type of the
    /// hierarchy, so it is the base type's to declare, as in a shared table (#82).
    /// </summary>
    private ISchemaDescriptor ResolveIn(ISchemaContributor contributor, IReadOnlyEntityType entityType, StoreObjectIdentifier table, ISchemaObject declaration)
    {
        try
        {
            return contributor.Resolve(declaration, Resolvers.Create(entityType, table, declaration));
        }
        catch (InvalidOperationException missing) when (MissingColumn.PathOf(missing) is { } path && InheritedFrom(entityType, path) is { } owner)
        {
            throw new InvalidOperationException(
                SchemaKitStrings.ReadsAnInheritedColumn(entityType.ShortName(), DeclarationCodec.Describe(declaration), path, owner.ShortName()), missing);
        }
    }

    /// <summary>The base type that declares the path's property and has a column for it in a table of its own, or null.</summary>
    private static IReadOnlyEntityType? InheritedFrom(IReadOnlyEntityType entityType, string path)
    {
        var root = path.Split('.')[0];
        var declaring = (IReadOnlyEntityType?)(entityType.FindProperty(root)?.DeclaringType ?? entityType.FindComplexProperty(root)?.DeclaringType);

        return declaring is not null && declaring != entityType && StoreObjectIdentifier.Create(declaring, StoreObjectType.Table) is not null ? declaring : null;
    }

    /// <summary>
    /// The one table of a split entity's that has a column for every path the declaration reads
    /// (#118). None: the declaration reads columns of more than one table, and an object is in
    /// one. More than one: it reads the key's columns alone, which every table repeats, and is in
    /// the first; unless it holds SQL written by hand, where nothing says which table is meant.
    /// </summary>
    private (StoreObjectIdentifier Table, ISchemaDescriptor Descriptor) InItsFragment(
        ISchemaContributor contributor, IReadOnlyEntityType entityType, ISchemaObject declaration, IReadOnlyList<StoreObjectIdentifier> fragments)
    {
        List<(StoreObjectIdentifier Table, ISchemaDescriptor Descriptor)> fits = [];
        InvalidOperationException? first = null;

        foreach (var table in fragments)
        {
            try
            {
                fits.Add((table, contributor.Resolve(declaration, Resolvers.Create(entityType, table, declaration))));
            }
            catch (InvalidOperationException missing) when (MissingColumn.PathOf(missing) is not null)
            {
                first ??= missing;
            }
        }

        var tables = string.Join(", ", fragments.Select(table => table.Name));
        if (fits.Count == 0)
            throw new InvalidOperationException(SchemaKitStrings.ReadsColumnsOfSeveralFragments(entityType.ShortName(), DeclarationCodec.Describe(declaration), tables), first);

        if (fits.Count > 1 && fits[0].Descriptor.Dependencies.Any(dependency => dependency is Dependency.WholeTable))
            throw new InvalidOperationException(SchemaKitStrings.HandWrittenSqlOnASplitEntity(entityType.ShortName(), DeclarationCodec.Describe(declaration), tables));

        return fits[0];
    }

    /// <summary>
    /// The contributor of a declaration on an entity type. A declaration nothing renders would be
    /// left out of every migration, in silence. One whose contributor is the model's would be
    /// resolved in the entity type's table, which a declaration of the model is not in: only a
    /// hand edit puts it there, since <c>Declare</c> refuses it (#444), and it is refused before
    /// anything resolves it.
    /// </summary>
    private ISchemaContributor OnAnEntityType(IReadOnlyEntityType entityType, string owner)
    {
        var contributor = Registry.Find(owner)
                          ?? throw new InvalidOperationException(SchemaKitStrings.NoContributorForOwner(entityType.ShortName(), owner));

        return ((IDeclarationSource)contributor).OfTheModel
            ? throw new InvalidOperationException(SchemaKitStrings.ModelOwnerAnnotationOnAnEntityType(entityType.ShortName(), owner))
            : contributor;
    }

    /// <summary>
    /// Every declaration of the model's own, each as one object in no table (#445), in the order
    /// of their owners and of their annotation keys, as on an entity type.
    /// </summary>
    /// <remarks>
    /// Every annotation of the model under a name of a declaration's form is one, whoever wrote it
    /// and whatever it holds, as on an entity type (decided 2026-12-21, #443): an owner without a
    /// contributor is refused, and a value that does not parse is refused by the store's reader.
    /// </remarks>
    private IEnumerable<DeclaredObject> OfTheModel(IReadOnlyModel model)
    {
        List<(string Owner, ISchemaContributor Contributor)> owners = [];
        foreach (var annotation in model.GetAnnotations().OrderBy(annotation => annotation.Name, StringComparer.Ordinal))
        {
            if (DeclarationCodec.OwnerOf(annotation.Name) is not { } owner || owners.Any(known => known.Owner == owner)) continue;

            var contributor = Registry.Find(owner)
                              ?? throw new InvalidOperationException(SchemaKitStrings.NoContributorForOwner("The model", owner));

            // An owner whose contributor resolves in a table, on the model: only a hand edit puts
            // it there, since Declare refuses it (#444), and it has no table to be resolved in.
            if (!((IDeclarationSource)contributor).OfTheModel)
                throw new InvalidOperationException(SchemaKitStrings.TableOwnerAnnotationOnTheModel(annotation.Name, owner));

            owners.Add((owner, contributor));
        }

        foreach (var (_, contributor) in owners.OrderBy(known => known.Owner, StringComparer.Ordinal))
        {
            foreach (var declaration in ((IDeclarationSource)contributor).Declarations(model))
            {
                // A column by a property path is resolved in the table of an entity type, and a
                // declaration of the model is on none. Declare and Redeclare refuse one where it is
                // written; a value edited by hand can still hold one, and nothing could write the
                // statement its contributor is handed it for. Refused before anything resolves it,
                // on either side of a diff, as the place of an owner is (#444).
                if (DeclarationCodec.ColumnOf(declaration) is { } path)
                    throw new InvalidOperationException(SchemaKitStrings.StoredColumnOnTheModel(DeclarationCodec.Describe(declaration), path));

                yield return new DeclaredObject(contributor, contributor.Resolve(declaration, Resolvers.Create(model, declaration)), EntityType: null, declaration);
            }
        }
    }

    /// <summary>
    /// Every declaration of a model as a descriptor: first the model's own, then those of its
    /// entity types, each in the order of its owners and of their annotation keys.
    /// </summary>
    public List<DeclaredObject> Of(IRelationalModel? model)
    {
        List<DeclaredObject> resolved = [];
        if (model is null) return resolved;

        // A declaration of the model's own: an object of a schema or of the database, on no
        // entity type and in no table, so one object wherever the model's tables are (#445).
        resolved.AddRange(OfTheModel(model.Model));

        foreach (var entityType in model.Model.GetEntityTypes())
        {
            // What 5.x declared. In the consumer's own model it is nobody's: nothing renders the
            // old format, with a reader or without one. In any other model it describes objects
            // the database has, and what nothing here reads is not passed over.
            if (LegacyFormats.DeclaredIn(entityType) is { } legacy)
            {
                if (IsOwn(model))
                    throw new InvalidOperationException(SchemaKitStrings.LegacyAnnotationInTheModel(entityType.ShortName(), legacy));

                LegacyFormats.RequireRead(entityType, Legacy);
            }

            var owners = entityType.GetAnnotations()
                .Select(annotation => DeclarationCodec.OwnerOf(annotation.Name))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal);

            foreach (var owner in owners)
            {
                var contributor = OnAnEntityType(entityType, owner);

                foreach (var declaration in ((IDeclarationSource)contributor).Declarations(entityType))
                {
                    // Only in the consumer's own model: a snapshot that holds such a declaration, from
                    // an earlier version or from 5.x, describes an object that exists, and refusing
                    // it would leave no way to migrate off it, nor back to it.
                    if (TableOwner(entityType) is { } tableOwner && IsOwn(model))
                        throw new InvalidOperationException(SchemaKitStrings.DeclaredOnDerivedTypeOfSharedTable(
                            entityType.ShortName(), DeclarationCodec.Describe(declaration), tableOwner.ShortName()));

                    resolved.AddRange(Land(contributor, entityType, declaration));
                }
            }

            // What an earlier package wrote, in a model that is not the consumer's own: the
            // snapshot of a project that moved here still describes its objects in that package's
            // format, and they are in the database. Read into declarations, they are resolved like
            // any other, so the model that declares the same objects differs from the snapshot in
            // nothing, whichever of the two the diff starts from.
            foreach (var reader in Legacy)
            {
                // On the entity type, or on each of its properties that carries it.
                List<(string? Path, IReadOnlyProperty? Property, object? Value)> found = reader.OnProperties
                    ? [.. ILegacyDeclarationSource.Marked(entityType, reader.Annotation).Select(marked => ((string?)marked.Path, (IReadOnlyProperty?)marked.Property, marked.Value))]
                    : entityType.FindAnnotation(reader.Annotation) is { } annotation ? [(null, null, annotation.Value)] : [];
                if (found.Count == 0) continue;

                // Nothing renders the old format from a model, and nothing writes it any more.
                if (IsOwn(model))
                    throw new InvalidOperationException(SchemaKitStrings.LegacyAnnotationInTheModel(entityType.ShortName(), reader.Annotation));

                var contributor = OnAnEntityType(entityType, reader.Owner);

                foreach (var (path, property, value) in found)
                foreach (var declaration in reader.Read(entityType, path, property, value))
                    resolved.AddRange(Land(contributor, entityType, declaration));
            }
        }

        return resolved;
    }
}
