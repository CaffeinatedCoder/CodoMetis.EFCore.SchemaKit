namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// The order declared objects are dropped and created in, phase by phase: one place for the
/// planner, which writes a migration in it, and for <see cref="DeclaredObjects.RequireOrder" />,
/// which asks whether a model can be created from nothing (#341). Before #341 the two split the
/// phases and sorted them each on its own, and agreed because the split was copied by hand.
/// </summary>
/// <remarks>
/// Three things decide, in this order: what an object needs, its contributor's placement, and what
/// the contributor says of its own objects (<c>OrderOf</c>, #406). The rest is the model's order.
/// </remarks>
internal static class PlanOrder
{
    /// <summary>
    /// The creates: what tables are made of, in the order given; then what is attached to them, by
    /// placement and otherwise in the order given. Within each, an object is created after what it
    /// needs (<see cref="DeclaredObjects.DependenciesFirst" />).
    /// </summary>
    /// <param name="creates">The objects to create, in the model's order.</param>
    /// <param name="created">Every object of the model the creates are in, for what they need.</param>
    public static (List<DeclaredObject> BeforeTables, List<DeclaredObject> AfterTables) Creates(IReadOnlyList<DeclaredObject> creates, List<DeclaredObject> created)
        => (DeclaredObjects.DependenciesFirst(OwnOrder([.. creates.Where(IsBeforeTables)], OrderOf), created),
            DeclaredObjects.DependenciesFirst(OwnOrder([.. creates.Where(o => !IsBeforeTables(o)).Select((o, at) => (o, at)).OrderBy(x => x.o.Contributor.Placement.Rank).ThenBy(x => x.at).Select(x => x.o)], OrderOf), created));

    /// <summary>
    /// The drops: what is attached to tables, the latest placement first and otherwise the other way
    /// round from the order given, before EF Core's operations; what tables are made of, the other
    /// way round from the order given, after them. Within each, an object is dropped before what it
    /// needs (<see cref="DeclaredObjects.DependentsFirst" />).
    /// </summary>
    /// <param name="drops">The objects to drop, in the model's order.</param>
    public static (List<DeclaredObject> AttachedToTables, List<DeclaredObject> MadeBeforeTables) Drops(IReadOnlyList<DeclaredObject> drops)
        => (DeclaredObjects.DependentsFirst(OwnOrder([.. drops.Where(o => !IsBeforeTables(o)).Select((o, at) => (o, at)).OrderByDescending(x => x.o.Contributor.Placement.Rank).ThenByDescending(x => x.at).Select(x => x.o)], DropOrderOf)),
            DeclaredObjects.DependentsFirst(OwnOrder([.. drops.Where(IsBeforeTables).Reverse()], DropOrderOf)));

    private static int OrderOf(DeclaredObject create) => create.Contributor.OrderOf(create.Descriptor);

    // The other way round, and of the object as the database has it. Not negated: the smallest
    // number has no positive one.
    private static int DropOrderOf(DeclaredObject drop) => ~drop.Contributor.OrderOf(drop.Before);

    /// <summary>
    /// Puts each contributor's own objects in the order it says, in the places its objects have: a
    /// number orders the objects of one contributor and says nothing about another's, so nobody
    /// else's object moves for it, and where no contributor says one the list is as it was.
    /// </summary>
    private static List<DeclaredObject> OwnOrder(List<DeclaredObject> objects, Func<DeclaredObject, int> order)
    {
        var own = objects.GroupBy(item => item.Contributor, ReferenceEqualityComparer.Instance)
            .ToDictionary(items => items.Key!, items => new Queue<DeclaredObject>(items.OrderBy(order)), ReferenceEqualityComparer.Instance);

        return [.. objects.Select(item => own[item.Contributor].Dequeue())];
    }

    private static bool IsBeforeTables(DeclaredObject declared) => declared.Contributor.Placement.IsBeforeTables;
}
