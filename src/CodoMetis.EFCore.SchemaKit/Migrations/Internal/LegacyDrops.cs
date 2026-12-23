using System.Runtime.CompilerServices;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// An object an earlier package declared goes with the first migration after the move when the
/// model declares nothing in its place. Its declaration had to be deleted with that package, so a
/// replacement that was forgotten and an object that is meant to go are one diff: the migration is
/// refused until the model says which it is (#479).
/// </summary>
/// <remarks>
/// <para>
/// In its place is something of its name on its table, declared here or an index or a key of EF
/// Core's. Over the same columns is not enough: a unique index that was forgotten beside an index
/// EF Core had there all along would pass. A table that is dropped takes what is on it along, and
/// nothing is asked about that; a dropped column does not answer for an object, since a
/// constraint whose condition read it is gone from a table that stays.
/// </para>
/// <para>
/// Not a finding: the model is one the database can hold, and it is the way there that is refused
/// (#44).
/// </para>
/// </remarks>
internal static class LegacyDrops
{
    // Beside the model and not on it, as the owners a context has are: on it, the snapshot would
    // hold it. Keyed by the model being configured, which is the design-time model afterwards.
    private static readonly ConditionalWeakTable<IReadOnlyModel, Dictionary<string, HashSet<string>>> Acknowledged = [];

    /// <summary>Keeps that the objects of these names may go from the entity type's tables.</summary>
    public static void Acknowledge(IReadOnlyEntityType entityType, IEnumerable<string> names)
    {
        var all = Acknowledged.GetOrCreateValue(entityType.Model);
        if (!all.TryGetValue(entityType.Name, out var known)) all.Add(entityType.Name, known = new HashSet<string>(StringComparer.Ordinal));
        known.UnionWith(names);
    }

    /// <summary>Refuses the drop of every object of an earlier package that nothing replaces and nothing acknowledges, all at once.</summary>
    /// <param name="unpaired">The source's objects the target has no counterpart of.</param>
    /// <param name="declared">Every object the target declares.</param>
    /// <param name="own">The target: the context's own model.</param>
    /// <param name="changes">What EF Core's operations do to the tables.</param>
    public static void Require(IEnumerable<DeclaredObject> unpaired, IReadOnlyList<DeclaredObject> declared, IRelationalModel own, BaseChanges changes)
    {
        List<(string Object, string Name, IReadOnlyEntityType On)> refused = [];
        foreach (var item in unpaired.Where(item => item.OfAnEarlierPackage))
        {
            // Followed through EF Core's renames by the table itself: the descriptor keeps the old
            // name where the object does not follow a rename. A table that is dropped is not in the
            // model: EF Core tells tables by their names first, so one whose name another entity
            // type takes stays, and what is on it with it.
            var now = changes.Forward(Ref(item.Table!.Value));
            if (own.FindTable(now.Name.Name, now.Schema?.Name) is not { } table) continue;

            // As the database has it, which is the name the drop is written with.
            var name = item.Before.Name.Name.Name;
            if (table.Indexes.Any(index => index.Name == name) || table.UniqueConstraints.Any(key => key.Name == name)) continue;
            if (declared.Any(other => other.Table is { } on && Ref(on).Equals(now) && other.Descriptor.Name.Name.Name == name)) continue;

            var on = own.Model.GetEntityTypes().Where(type => !type.IsOwned() && Covers(type, now)).ToList();
            if (on.Any(type => IsAcknowledged(type, name))) continue;

            refused.Add((
                SchemaKitStrings.AnObjectThatGoes(name, now, item.Declaration.Owner, item.Declaration.Kind),
                name,
                on.FirstOrDefault(type => type.Name == item.EntityType!.Name) ?? on[0]));
        }

        if (refused.Count == 0) return;

        var lines = refused
            .GroupBy(item => item.On)
            .Select(on => SchemaKitStrings.AcknowledgingLine(EntityOf(on.Key), [.. on.Select(item => item.Name).Distinct(StringComparer.Ordinal)]));
        throw new InvalidOperationException(SchemaKitStrings.LegacyObjectsGoWithNothingInTheirPlace([.. refused.Select(item => item.Object)], [.. lines]));
    }

    private static bool IsAcknowledged(IReadOnlyEntityType type, string name)
        => Acknowledged.TryGetValue(type.Model, out var all) && all.TryGetValue(type.Name, out var names) && names.Contains(name);

    /// <summary>
    /// Whether the entity type speaks for the table: every one a declaration on it can land on, and
    /// those of the types it owns, which have no <c>EntityTypeBuilder</c> to say it on.
    /// </summary>
    private static bool Covers(IReadOnlyEntityType type, TableRef table)
        => Landings.Of(type).Select(landing => landing.Table).Concat(Landings.Fragments(type)).Any(on => Ref(on).Equals(table))
           || type.GetNavigations().Any(navigation => navigation.ForeignKey.IsOwnership && !navigation.IsOnDependent && Covers(navigation.TargetEntityType, table));

    private static TableRef Ref(StoreObjectIdentifier table) => new(table.Schema is null ? null : new Identifier(table.Schema), new Identifier(table.Name));

    // The type's own name where Entity<…>() takes it, and the model's name for it otherwise: a
    // shared type, such as a join table, has no class of its own.
    private static string EntityOf(IReadOnlyEntityType type)
        => type.HasSharedClrType || type.ClrType.IsGenericType || type.IsPropertyBag
            ? $"Entity({SchemaKitStrings.Quoted(type.Name)})"
            : $"Entity<{type.ShortName()}>()";
}
