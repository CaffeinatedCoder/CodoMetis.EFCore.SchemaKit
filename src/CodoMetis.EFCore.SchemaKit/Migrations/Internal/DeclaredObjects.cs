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

    /// <summary>
    /// Where a message says the declaration is: <c>on Shop.Thing</c>, by the full name EF Core has for
    /// the entity type, or <c>of the model</c>. Two entity types can share a short name, and two objects
    /// of one name on them were one in every list that is distinct by the description (#676).
    /// </summary>
    public string Place => EntityType is { } entityType ? $"on {entityType.Name}" : "of the model";

    /// <summary>What declares the object, at the beginning of a sentence: the entity type, or <c>The model</c>.</summary>
    public string Declaring => EntityType?.ShortName() ?? "The model";

    /// <summary>What a finding calls the object: its owner, its kind, its name and where it is declared.</summary>
    public string Description => $"{Declaration.Owner} {Declaration.Kind} '{Descriptor.Name}' {Place}";

    /// <summary>Whether a name the declaration states has the table's name behind it: a copy whose name is taken beyond its table.</summary>
    public bool Suffixed { get; init; }

    /// <summary>
    /// The name the object has in the database where that is no name the declaration resolves to: a
    /// copy of an object 5.x declared, whose name 5.x shortened (<see cref="LegacyCopyNames" />).
    /// </summary>
    public Identifier? Shortened { get; init; }

    /// <summary>The object under <see cref="Shortened" />, where there is one, also when its declaration was resolved again.</summary>
    public ISchemaDescriptor UnderItsName(ISchemaDescriptor resolved)
        => Shortened is { } name ? resolved.WithName(resolved.Name with { Name = name }) : resolved;

    /// <summary>Whether an earlier package declared it: read out of that package's annotation, which only a snapshot holds.</summary>
    public bool OfAnEarlierPackage { get; init; }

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
/// What a model declares, as it was read: the objects, and, of the context's own model alone, what
/// was refused in reading it.
/// </summary>
internal sealed class DeclaredModel
{
    /// <summary>The objects the database holds for the declarations.</summary>
    public List<DeclaredObject> Objects { get; init; } = [];

    /// <summary>The findings of the reading. Of any model but the context's own there are none: what cannot be read there is thrown.</summary>
    public List<SchemaDiagnostic> Findings { get; } = [];

    /// <summary>
    /// The owners of the declarations a finding was made of instead of an object. What is asked
    /// about the objects of such an owner as a whole would be answered from a part of them.
    /// </summary>
    public HashSet<string> LeftOut { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether the model declares nothing: no object, and nothing refused.</summary>
    public bool IsEmpty => Objects.Count == 0 && Findings.Count == 0;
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
    /// What the consumer's own model is held to before anything is made of it or said about it,
    /// every finding at once in one <see cref="SchemaValidationException" /> (#44): what was refused
    /// in reading it, no object declared twice and no two under one name, no name taken twice,
    /// what each contributor says of its objects in the model as a whole, nothing needed that the
    /// model does not have, and an order to create it in. The planner asks it of that model on
    /// whichever side of a diff it stands, and the verifier asks it before it reads a database.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One method for both readers (#289). Asked by one and not by the other, a model no
    /// migration can be made of would be verified: under a name its declaration shares with an
    /// index of EF Core's own, that index would be taken for the declared one, and the report
    /// would be clean for a database that holds none of it; two objects that need each other
    /// were found where a database held them, and the report was clean.
    /// </para>
    /// <para>
    /// No finding is a consequence of another, or a consumer would look for a second mistake
    /// where there is one. So the second of two declarations of one object is left out of what
    /// follows; two objects under one name are not compared by that name again, and neither
    /// stands for what the other needs; and a declaration that was refused in reading is no
    /// object, so nothing is said to be missing that may be one, and its contributor is not asked
    /// about a model it would see a part of.
    /// </para>
    /// </remarks>
    public void RequireSound(DeclaredModel declared, IRelationalModel model)
    {
        List<SchemaDiagnostic> findings = [.. declared.Findings];

        var objects = EachOnce(declared.Objects, findings);
        OneForEachName(objects, findings);
        findings.AddRange(NameClaims.Findings(objects, model, Dialect));
        Checked(objects, model, declared.LeftOut, findings);
        Written(objects, findings);
        Needed(objects, model, declared, findings);
        Ordered(objects, findings);

        if (findings.Count > 0) throw new SchemaValidationException(findings);
    }

    /// <summary>
    /// What each contributor finds in its own objects of the model as a whole (<c>Check</c>, #400,
    /// #411).
    /// </summary>
    /// <remarks>
    /// A contributor is asked once, with every object of its owner in the order of the model, and
    /// the contributors in the order their first objects are met. One without an object here is
    /// not asked: it has nothing in the model to hold. Nor is one of whose declarations one was
    /// refused in reading: it is promised every object of its owner.
    /// </remarks>
    private static void Checked(List<DeclaredObject> objects, IRelationalModel model, HashSet<string> leftOut, List<SchemaDiagnostic> findings)
    {
        foreach (var owned in objects.GroupBy(item => item.Contributor, ReferenceEqualityComparer.Instance))
        {
            var contributor = (ISchemaContributor)owned.Key!;
            if (leftOut.Contains(contributor.Owner)) continue;

            findings.AddRange(contributor.Check(new SchemaCheck<ISchemaObject, ISchemaDescriptor>(
                [.. owned.Select(item => new CheckedObject<ISchemaObject, ISchemaDescriptor>(item.Declaration, item.Descriptor, TableOf(item, model), item.Description))],
                model)));
        }
    }

    /// <summary>
    /// What a dialect or a contributor said against a part of the statements that create the
    /// objects (#545): a name the database would shorten (<c>SK1010</c>), and what a package has a
    /// kind of its own for. Each object's create is written once, for nobody.
    /// </summary>
    /// <remarks>
    /// The statement is where every such value ends up. A descriptor shows the kernel its name, its
    /// scope and what it depends on, and a collation or an operator class in a field of the package's
    /// own is none of these. The values themselves are not refused where they are made: there
    /// nobody knows whose they are, and the way back of every migration creates a snapshot's object.
    /// <para>
    /// Whose they are is said here (#652). A name that is too long and a member the snapshot does not
    /// keep are one thing to fix, and one finding with every object that has it. Any other is a
    /// finding of each object, which <see cref="SchemaDiagnostic.SaidOf" /> puts into it: a member an
    /// index reads twice is one mistake, and two indexes that read it are two.
    /// </para>
    /// <para>
    /// A member is its entity type's, and is told by the entity type itself, whatever the finding calls
    /// that: each entity type has a member to fix.
    /// </para>
    /// </remarks>
    private void Written(List<DeclaredObject> objects, List<SchemaDiagnostic> findings)
    {
        OrderedDictionary<string, (SchemaDiagnostic.NameTooLong Finding, List<DeclaredObject> By)> names = new(StringComparer.Ordinal);
        OrderedDictionary<(IReadOnlyEntityType? Of, SchemaDiagnostic.JsonMemberTypeNotKept Member), List<DeclaredObject>> members = [];
        List<SchemaDiagnostic> others = [];
        foreach (var item in objects)
        {
            SchemaSql sql = new(Dialect);
            item.Contributor.Create(item.Descriptor, sql);

            List<SchemaDiagnostic> ofIt = [];
            foreach (var finding in sql.Findings)
            {
                switch (finding)
                {
                    // The kernel's own two, which nobody else can make.
                    case SchemaDiagnostic.NameTooLong name:
                        if (!names.TryGetValue(name.Name, out var used)) names.Add(name.Name, used = (name, []));
                        used.By.Add(item);
                        break;

                    case SchemaDiagnostic.JsonMemberTypeNotKept member:
                        if (!members.TryGetValue((item.EntityType, member), out var readers)) members.Add((item.EntityType, member), readers = []);
                        readers.Add(item);
                        break;

                    default:
                        var said = ContributorAnswers.OfItsOwn(
                            item.Contributor,
                            finding.SaidOf(item.Description, item.Table?.DisplayName() ?? "") ?? throw new InvalidOperationException(SchemaKitStrings.SaidOfReturnedNull(finding.GetType())));
                        if (!ofIt.Contains(said)) ofIt.Add(said);
                        break;
                }
            }

            others.AddRange(ofIt);
        }

        findings.AddRange(names.Values.Select(used => used.Finding.By(Descriptions(used.By))));
        findings.AddRange(members.Select(member => member.Key.Member.By(Descriptions(member.Value))));
        findings.AddRange(others);
    }

    // The relational table an object landed on; none for a declaration of the model.
    private static ITable? TableOf(DeclaredObject item, IRelationalModel model)
        => item.Table is { StoreObjectType: StoreObjectType.Table } table
            ? model.FindTable(table.Name, table.Schema) ?? throw new System.Diagnostics.UnreachableException($"No table '{table.DisplayName()}' in the model it was landed on.")
            : null;

    /// <summary>
    /// What objects of the consumer's model say they need and the model does not have
    /// (<c>SK1005</c>), a finding for each missing thing with everything that needs it: another
    /// declared object, and an object of EF Core's or the provider's that comes from nowhere, as
    /// the dialect says (#383). A sequence the model does not have is a create that fails at apply
    /// or one on a leftover, and a kind the dialect does not know is a dependency nobody follows.
    /// </summary>
    private void Needed(List<DeclaredObject> objects, IRelationalModel model, DeclaredModel declared, List<SchemaDiagnostic> findings)
    {
        // By the dependency itself, which compares by the object it names and not by what it says
        // about how to declare it.
        OrderedDictionary<Dependency.SchemaObject, List<DeclaredObject>> undeclared = [];
        foreach (var target in objects)
            foreach (var needed in Needs(target.Descriptor))
                if (!declared.LeftOut.Contains(needed.Owner) && !objects.Any(candidate => Is(candidate, candidate.Descriptor, needed)))
                    Add(undeclared, needed, target);

        foreach (var (needed, by) in undeclared)
        {
            var neededBy = Descriptions(by);
            var declaredWith = by.SelectMany(target => Needs(target.Descriptor)).Where(needed.Equals).Select(need => need.DeclaredWith.Value).FirstOrDefault(code => code is not null);
            findings.Add(new SchemaDiagnostic.MissingDependency(
                needed.Owner, needed.Name.ToString(), neededBy, SchemaKitStrings.DependsOnAnUndeclaredObject(neededBy, needed.Owner, needed.Name, declaredWith)));
        }

        var unsaid = NameClaims.DefaultSchemaOf(model, Dialect);
        OrderedDictionary<BaseObject, List<DeclaredObject>> missing = [];
        foreach (var target in objects)
        {
            foreach (var needed in NeededBaseObjects(target.Descriptor))
            {
                // The schema of a declared object is ensured by the migration that creates the
                // object (#115), whatever the dialect knows of EF Core's own. One that was refused
                // in reading may be what is in it.
                if (ReferenceEquals(needed.Kind, BaseObjectKinds.Schema)
                    && (declared.LeftOut.Count > 0 || objects.Any(item => SchemaOf(item.Descriptor, unsaid) == needed.Name.Name)))
                    continue;

                if (Dialect.SourceOf(needed, model) is BaseObjectSource.None) Add(missing, needed.In(unsaid), target);
            }
        }

        foreach (var (needed, by) in missing)
        {
            var neededBy = Descriptions(by);
            findings.Add(new SchemaDiagnostic.MissingDependency(
                needed.Kind.Name, needed.QualifiedName, neededBy, SchemaKitStrings.NeedsWhatNothingBrings(neededBy, needed)));
        }

        static void Add<TNeeded>(OrderedDictionary<TNeeded, List<DeclaredObject>> found, TNeeded needed, DeclaredObject by) where TNeeded : notnull
        {
            if (!found.TryGetValue(needed, out var all)) found.Add(needed, all = []);
            all.Add(by);
        }
    }

    // A declaration that lands in several tables of a hierarchy is several objects, which may
    // have one description: named once.
    private static ValueList<string> Descriptions(IEnumerable<DeclaredObject> objects) => [.. objects.Select(item => item.Description).Distinct(StringComparer.Ordinal)];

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
    /// What no order creates from nothing (<c>SK1006</c>): an object created before the tables that
    /// needs one created after them, and each circle of objects that need each other. By the
    /// phases the planner writes the creates of a migration in, as for one that builds the whole
    /// model.
    /// </summary>
    /// <remarks>
    /// A circle through both phases has the first in it, so circles are looked for within a phase.
    /// </remarks>
    private static void Ordered(List<DeclaredObject> objects, List<SchemaDiagnostic> findings)
    {
        foreach (var (early, late) in NeedsWhatIsLater(objects, objects))
            findings.Add(new SchemaDiagnostic.NoCreationOrder([early.Description, late.Description], SchemaKitStrings.NeedsWhatIsCreatedLater(early.Description, late.Description)));

        foreach (var phase in objects.GroupBy(item => item.Contributor.Placement.IsBeforeTables).OrderByDescending(phase => phase.Key))
        {
            // Two objects of the model under one name are a finding already, and which of the
            // two a dependency means is not known: an overload of a function that calls itself
            // is no circle.
            foreach (var circle in Circles([.. phase], (item, other) => !OneNameForTwo(item, other) && NeedsIt(item, other)))
            {
                var members = Descriptions(circle);
                findings.Add(new SchemaDiagnostic.NoCreationOrder(members, SchemaKitStrings.DependencyCycle(members)));
            }
        }
    }

    /// <summary>Each circle among the items: those that need one another, directly or through others. An item that only waits for a circle is in none.</summary>
    private static IEnumerable<List<DeclaredObject>> Circles(List<DeclaredObject> items, Func<DeclaredObject, DeclaredObject, bool> waitsFor)
    {
        var left = Ordering(items, waitsFor).Left;
        while (left.Count > 0)
        {
            var reached = Reached(left[0]);
            List<DeclaredObject> circle = [.. left.Where(item => reached.Contains(item) && Reached(item).Contains(left[0]))];
            if (circle.Count > 0) yield return circle;

            // The rest: an item is in one circle at most, and the first may be in none.
            left = [.. left.Skip(1).Where(item => !circle.Contains(item, ReferenceEqualityComparer.Instance))];
        }

        HashSet<DeclaredObject> Reached(DeclaredObject from)
        {
            HashSet<DeclaredObject> reached = new(ReferenceEqualityComparer.Instance);
            Stack<DeclaredObject> open = new([from]);
            while (open.TryPop(out var item))
                foreach (var next in items.Where(other => !ReferenceEquals(other, item) && waitsFor(item, other)))
                    if (reached.Add(next)) open.Push(next);

            return reached;
        }
    }

    private static IEnumerable<(DeclaredObject Early, DeclaredObject Late)> NeedsWhatIsLater(IEnumerable<DeclaredObject> creates, List<DeclaredObject> created)
        => from early in creates
           where early.Contributor.Placement.IsBeforeTables
           from late in created
           where !late.Contributor.Placement.IsBeforeTables && NeedsIt(early, late)
           select (early, late);

    /// <summary>Whether an object needs another, as the two are after the migration.</summary>
    private static bool NeedsIt(DeclaredObject item, DeclaredObject other) => Needs(item.Descriptor).Any(needed => Is(other, other.Descriptor, needed));

    /// <summary>
    /// The creates of one phase, each after the creates of what it needs; otherwise in the order
    /// given. What is created before the tables cannot wait for what is created after them: a
    /// dependency that asks for it is refused.
    /// </summary>
    public static List<DeclaredObject> DependenciesFirst(List<DeclaredObject> creates, List<DeclaredObject> created)
    {
        foreach (var (early, late) in NeedsWhatIsLater(creates, created))
            throw new InvalidOperationException(SchemaKitStrings.NeedsWhatIsCreatedLater(Named(early), Named(late)));

        return InOrder(creates, NeedsIt);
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
        var (ordered, left) = Ordering(items, waitsFor);
        return left.Count == 0 ? ordered : throw new InvalidOperationException(SchemaKitStrings.DependencyCycle([.. left.Select(Named)]));
    }

    /// <summary>The items in that order, and those left over: a circle, and what waits for one.</summary>
    private static (List<DeclaredObject> Ordered, List<DeclaredObject> Left) Ordering(List<DeclaredObject> items, Func<DeclaredObject, DeclaredObject, bool> waitsFor)
    {
        List<DeclaredObject> left = [.. items];
        List<DeclaredObject> ordered = [];

        while (left.FirstOrDefault(item => !left.Any(other => !ReferenceEquals(other, item) && waitsFor(item, other))) is { } next)
        {
            ordered.Add(next);
            left.Remove(next);
        }

        return (ordered, left);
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
    /// The objects of the consumer's own model with each once: two declarations of one contributor
    /// that resolve to equal descriptors in one table, or, of the model, in none, are one object
    /// declared twice (<c>SK1003</c>), and the first stands for both.
    /// </summary>
    /// <remarks>
    /// Of the model (#445): the store keeps a schema as written, so a declaration that leaves its
    /// schema unsaid and one that names the schema it is then in are two keys, and the resolver
    /// puts both in that schema. Of a table: two without a name that differ in what the database
    /// does not keep. No name taken twice (<c>SK1001</c>), as the maintainer decided on
    /// 2026-12-21: the way out is to take one of them out, not to rename one.
    /// </remarks>
    private static List<DeclaredObject> EachOnce(List<DeclaredObject> objects, List<SchemaDiagnostic> findings)
    {
        List<DeclaredObject> once = [];
        HashSet<(IReadOnlyEntityType?, ISchemaObject, ISchemaObject)> found = [];
        foreach (var item in objects)
        {
            if (once.FirstOrDefault(earlier => IsOneObject(earlier, item)) is not { } first)
            {
                once.Add(item);
                continue;
            }

            // One pair of one entity type, in however many tables of a hierarchy it lands.
            if (found.Add((item.EntityType, first.Declaration, item.Declaration)))
                findings.Add(new SchemaDiagnostic.DeclaredTwice(item.Descriptor.Name.ToString(), Named(first), Named(item)));
        }

        return once;
    }

    private static bool IsOneObject(DeclaredObject first, DeclaredObject second) => first.EqualTo(second) && first.Table == second.Table;

    /// <summary>
    /// The objects of a model that is not the consumer's own, such as a snapshot, with each once.
    /// Two declarations of the model that are one object are read as that one object; two on a
    /// table are refused.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A snapshot holds two on a table after a merge or a hand edit, and the planner would pair
    /// one copy and drop the other (#337). Nothing is replaced silently: one of the two is deleted
    /// from the snapshot, by hand.
    /// </para>
    /// <para>
    /// One that holds two of the model is read, as the maintainer decided on 2026-12-21 (#445):
    /// it describes one object of the database under two annotations, as after a merge that kept
    /// both of two branches' spellings of its schema. Read as two, the one left over after the
    /// pairing would be dropped while the model still declares the object, so the second is
    /// passed over: it is the first, and nothing is lost by it.
    /// </para>
    /// </remarks>
    public static List<DeclaredObject> EachOnce(List<DeclaredObject> objects)
    {
        List<DeclaredObject> once = [];
        foreach (var item in objects)
        {
            if (once.FirstOrDefault(earlier => IsOneObject(earlier, item)) is not { } first)
                once.Add(item);
            else if (!item.OfTheModel)
                throw new InvalidOperationException(SchemaKitStrings.DeclaredTwice(Named(first), Named(item), first.Descriptor.Name));
        }

        return once;
    }

    /// <summary>
    /// Two objects of the model of one contributor under one scope and name that are not one
    /// object (<c>SK1004</c>): two overloads of a function, or two objects of a kind the database
    /// keeps once under a name.
    /// </summary>
    /// <remarks>
    /// The planner pairs an object of the source with one of the target by its scope and its name,
    /// and a dependency names an object by the same two: neither carries a signature. Two such
    /// objects would be paired with each other's counterparts, or one would be dropped while the
    /// model declares it. Decided by the maintainer on 2026-12-21 (#445): refused at the diff,
    /// with no signature in the contract. Asked of the context's own model alone; a snapshot that
    /// holds two is read, and the planner pairs each with what is left of the same name.
    /// </remarks>
    private static void OneForEachName(List<DeclaredObject> objects, List<SchemaDiagnostic> findings)
    {
        for (var i = 0; i < objects.Count; i++)
        {
            // Each against the first of its name: three overloads are two findings, not three.
            if (objects.Take(i).FirstOrDefault(earlier => OneNameForTwo(earlier, objects[i])) is { } first)
                findings.Add(new SchemaDiagnostic.OneNameForTwoObjects(first.Descriptor.Name.ToString(), first.Declaration.Owner, Named(first), Named(objects[i])));
        }
    }

    /// <summary>Whether two objects are two of the model under one name, which is one finding (<c>SK1004</c>) and never a second one.</summary>
    public static bool OneNameForTwo(DeclaredObject first, DeclaredObject second)
        => first.OfTheModel && second.OfTheModel && first.SameObjectAs(second) && !first.EqualTo(second);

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
    /// <exception cref="Refusal">There is no one table for the declaration, or it belongs on a base type.</exception>
    private IEnumerable<DeclaredObject> Land(ISchemaContributor contributor, IReadOnlyEntityType entityType, ISchemaObject declaration, bool own)
    {
        var landings = Landings.Of(entityType);

        // A declaration nothing lands would produce nothing, without an error.
        if (landings.Count == 0)
            throw NoTable(SchemaKitStrings.DeclaredOnUnmappedType(entityType.Name, DeclarationCodec.Describe(declaration)), entityType, declaration, []);

        // An entity split over tables: the declaration is in the one that has its columns.
        if (landings is [{ IsCopy: false }] && Landings.Fragments(entityType) is { Count: > 1 } fragments)
        {
            var (table, split) = InItsFragment(contributor, entityType, declaration, fragments, own);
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
            throw OfTheBaseType(SchemaKitStrings.ReadsAnInheritedColumn(entityType.Name, DeclarationCodec.Describe(declaration), path, owner.Name), entityType, declaration, owner, missing);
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
    /// That last is asked of the context's own model alone (#545): 5.x built such an index in the
    /// entity type's main table, which is the first, and refused in its snapshot the index could
    /// neither be dropped nor declared.
    /// </summary>
    private (StoreObjectIdentifier Table, ISchemaDescriptor Descriptor) InItsFragment(
        ISchemaContributor contributor, IReadOnlyEntityType entityType, ISchemaObject declaration, IReadOnlyList<StoreObjectIdentifier> fragments, bool own)
    {
        List<(StoreObjectIdentifier Table, ISchemaDescriptor Descriptor)> fits = [];
        (InvalidOperationException Refused, string Path, StoreObjectIdentifier Table)? first = null;

        foreach (var table in fragments)
        {
            try
            {
                fits.Add((table, contributor.Resolve(declaration, Resolvers.Create(entityType, table, declaration))));
            }
            catch (InvalidOperationException missing) when (MissingColumn.PathOf(missing) is { } path)
            {
                first ??= (missing, path, table);
            }
        }

        ValueList<string> names = [.. fragments.Select(table => table.DisplayName())];
        var tables = string.Join(", ", names);
        if (fits.Count == 0)
            throw NoTable(SchemaKitStrings.ReadsColumnsOfSeveralFragments(entityType.Name, DeclarationCodec.Describe(declaration), tables), entityType, declaration, names, first);

        if (own && fits.Count > 1 && fits[0].Descriptor.Dependencies.Any(dependency => dependency is Dependency.WholeTable))
            throw NoTable(SchemaKitStrings.HandWrittenSqlOnASplitEntity(entityType.Name, DeclarationCodec.Describe(declaration), tables), entityType, declaration, names);

        return fits[0];
    }

    /// <summary>
    /// A declaration for which there is no object, with the finding it is in the context's own
    /// model. In any other model it is thrown on with its text, as what cannot be read there is.
    /// </summary>
    private sealed class Refusal(string text, SchemaDiagnostic finding, Exception? inner = null) : Exception(text, inner)
    {
        public SchemaDiagnostic Finding { get; } = finding;
    }

    private static Refusal NoTable(string text, IReadOnlyEntityType entityType, ISchemaObject declaration, ValueList<string> tables,
        (InvalidOperationException Refused, string Path, StoreObjectIdentifier Table)? missing = null)
        => new(text, new SchemaDiagnostic.NoSingleTable(
            entityType.Name, DeclarationCodec.Describe(declaration), tables,
            // A finding has no inner exception, so which path has no column is in its message: the
            // resolver's sentence, with the entity type under the name the rest of the message has.
            missing is { } column ? $"{text} {SchemaKitStrings.PathHasNoColumn(entityType.Name, column.Path, column.Table.DisplayName())}" : text), missing?.Refused);

    private static Refusal OfTheBaseType(string text, IReadOnlyEntityType entityType, ISchemaObject declaration, IReadOnlyEntityType baseType, Exception? inner = null)
        => new(text, new SchemaDiagnostic.BelongsToBaseType(entityType.Name, DeclarationCodec.Describe(declaration), baseType.Name, text), inner);

    /// <summary>The declaration's objects, or in the context's own model the finding in their place.</summary>
    private void Read(DeclaredModel read, IRelationalModel model, ISchemaContributor contributor, IReadOnlyEntityType entityType, ISchemaObject declaration, bool ofAnEarlierPackage = false)
    {
        try
        {
            // Only in the consumer's own model: a snapshot that holds such a declaration, from
            // an earlier version or from 5.x, describes an object that exists, and refusing
            // it would leave no way to migrate off it, nor back to it.
            if (TableOwner(entityType) is { } owner && IsOwn(model))
                throw OfTheBaseType(
                    SchemaKitStrings.DeclaredOnDerivedTypeOfSharedTable(entityType.Name, DeclarationCodec.Describe(declaration), owner.Name),
                    entityType, declaration, owner);

            // All of them or none: a copy refused in one table leaves no object in another.
            List<DeclaredObject> landed = [.. Land(contributor, entityType, declaration, IsOwn(model)).Select(item => item with { OfAnEarlierPackage = ofAnEarlierPackage })];
            read.Objects.AddRange(landed);
        }
        catch (Refusal refused)
        {
            if (!IsOwn(model)) throw new InvalidOperationException(refused.Message, refused.InnerException);

            read.Findings.Add(refused.Finding);
            read.LeftOut.Add(contributor.Owner);
        }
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
    /// entity types, each in the order of its owners and of their annotation keys. What the
    /// context's own model declares and has no object is a finding beside them, for
    /// <see cref="RequireSound" />.
    /// </summary>
    public DeclaredModel Of(IRelationalModel? model)
    {
        DeclaredModel read = new();
        if (model is null) return read;

        List<DeclaredObject> copies = [];

        // A declaration of the model's own: an object of a schema or of the database, on no
        // entity type and in no table, so one object wherever the model's tables are (#445).
        read.Objects.AddRange(OfTheModel(model.Model));

        foreach (var entityType in model.Model.GetEntityTypes())
        {
            // What 5.x declared. In the consumer's own model it is nobody's: nothing renders the
            // old format, with a reader or without one. In any other model it describes objects
            // the database has, and what nothing here reads is not passed over.
            List<string> legacy = [.. LegacyFormats.DeclaredIn(entityType)];
            if (legacy.Count > 0 && !IsOwn(model)) LegacyFormats.RequireRead(entityType, Legacy);

            var owners = entityType.GetAnnotations()
                .Select(annotation => DeclarationCodec.OwnerOf(annotation.Name))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal);

            foreach (var owner in owners)
            {
                var contributor = OnAnEntityType(entityType, owner);

                foreach (var declaration in ((IDeclarationSource)contributor).Declarations(entityType))
                    Read(read, model, contributor, entityType, declaration);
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

                // 5.x let a declaration on a type without a table through and wrote nothing for it:
                // a type mapped to a view or to a query. The database has no object to be read. In
                // the consumer's own model the annotation is a finding all the same, below.
                if (LegacyFormats.IsOf5x(reader.Annotation) && Landings.Of(entityType).Count == 0) continue;

                // Nothing renders the old format from a model, and nothing writes it any more.
                if (IsOwn(model))
                {
                    legacy.Add(reader.Annotation);
                    read.LeftOut.Add(reader.Owner);
                    continue;
                }

                var contributor = OnAnEntityType(entityType, reader.Owner);

                foreach (var (path, property, value) in found)
                foreach (var declaration in reader.Read(entityType, path, property, value))
                {
                    var before = read.Objects.Count;
                    Read(read, model, contributor, entityType, declaration, ofAnEarlierPackage: true);

                    // 5.x gave each copy a name of its own, and shortened one that was too long: a
                    // default name where there are several tables, and a stated one in every table
                    // but the declaring type's own, the one table below an abstract root too.
                    if (LegacyFormats.IsOf5x(reader.Annotation)
                        && (read.Objects.Count - before > 1 || read.Objects.Skip(before).Any(item => item.Suffixed)))
                        copies.AddRange(read.Objects.Skip(before));
                }
            }

            if (legacy.Count > 0 && IsOwn(model))
                read.Findings.AddRange(legacy.Distinct(StringComparer.Ordinal).Select(annotation => new SchemaDiagnostic.LegacyAnnotation(
                    entityType.Name, annotation, SchemaKitStrings.LegacyAnnotationInTheModel(entityType.Name, annotation))));
        }

        // Not asked for nothing: a context that declares nothing never builds the dialect.
        if (copies.Count > 0) LegacyCopyNames.Shorten(copies, read.Objects, model, Dialect);
        return read;
    }
}
