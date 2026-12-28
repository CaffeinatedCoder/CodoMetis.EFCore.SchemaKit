using System.Collections;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// Which values may hand out their parts in another order in each process (#771). What is stored of a value is the text its mapping writes, so
/// one of these is another declaration at each build: the next migration drops an object nobody changed and creates it again, and
/// <c>Migrate()</c> throws for pending changes in one run and not in the next.
/// </summary>
/// <remarks>
/// It is decided by the collection's type and that of its elements or keys. A type's own hash code cannot be judged, so one that is not known is taken for
/// one that moves. Nothing can be told of what was filled from such a collection or reads it as it goes, a list or a query, which has its order (#773).
/// </remarks>
internal static class HashOrder
{
    // The collections of the base library that order their parts by hash codes and that a provider maps. A HashSet and a Dictionary hand them out as
    // they were filled in.
    private static readonly FrozenSet<Type> ByHashCode = new[] { typeof(ImmutableHashSet<>), typeof(ImmutableDictionary<,>), typeof(FrozenSet<>) }.ToFrozenSet();

    // Of these the hash code is made of the value alone. .NET seeds a string's anew in each process, and with it that of whatever holds one, and
    // HashCode.Combine's. The rest is taken for such a type: a BigInteger's is its own up to a size and seeded beyond it.
    private static readonly FrozenSet<Type> HashedAlike =
        new[] { typeof(decimal), typeof(Guid), typeof(DateOnly), typeof(TimeOnly), typeof(DateTime), typeof(DateTimeOffset), typeof(TimeSpan) }.ToFrozenSet();

    /// <summary>The collection to name where a value has no order that is known to last, and the type to use in its place; null for any other value.</summary>
    /// <param name="value">The value as the provider's mapping is handed it, behind a converter the model states.</param>
    /// <param name="mapping">What writes the value. Where it writes each element by a mapping of its own, as a list in a JSON text, each is asked too.</param>
    public static (Type Collection, Type Ordered)? Of(object? value, CoreTypeMapping? mapping = null)
    {
        if (value is null) return null;
        if (Listed(value.GetType()) is { } collection && !HasOneOrder(value, collection)) return (collection, Ordered(value));
        if (Inside(value) is { } set) return Of(set, mapping);

        return value is IEnumerable parts && mapping?.ElementTypeMapping is { } elements
            ? parts.Cast<object?>().Select(part => Of(part, elements)).FirstOrDefault(found => found is not null)
            : null;
    }

    /// <summary>Whether a collection's type is one that orders by hash codes, for the test that looks for one nobody has written down.</summary>
    internal static bool IsByHashCode(Type definition) => Listed(definition) is not null;

    /// <summary>Whether a value of the type has the same hash code in every process.</summary>
    internal static bool IsHashedAlike(Type type)
        => Nullable.GetUnderlyingType(type) is { } underlying ? IsHashedAlike(underlying) : type.IsPrimitive || type.IsEnum || HashedAlike.Contains(type);

    // The type on the list that a type is, derives from or is nested in: a frozen set is a class of .NET's own for its size, a builder is the collection while it
    // is filled, and the keys and the values of an ImmutableDictionary are iterators inside it.
    private static Type? Listed(Type type)
    {
        for (var one = type; one is not null; one = one.BaseType)
            for (var outer = one; outer is { IsGenericType: true }; outer = outer.DeclaringType)
                if (outer.GetGenericTypeDefinition() is var definition && ByHashCode.Contains(definition))
                    return definition.MakeGenericType(one.GetGenericArguments()[..definition.GetGenericArguments().Length]);

        return null;
    }

    private static bool HasOneOrder(object value, Type collection)
    {
        // One part has one order.
        if (!((IEnumerable)value).Cast<object?>().Skip(1).Any()) return true;

        var comparer = (value.GetType().GetProperty("KeyComparer") ?? value.GetType().GetProperty("Comparer"))?.GetValue(value);

        // A frozen set has a hash code of its own for a text that is compared by its characters, and .NET seeds none of it. It has none for a null, and none that
        // passes over the case of a letter outside ASCII: there it asks the comparer, whose hash codes are seeded.
        if (value is FrozenSet<string?> texts && StringComparer.IsWellKnownOrdinalComparer(comparer as IEqualityComparer<string?>, out var ignoresCase))
            return texts.All(text => text is not null && (!ignoresCase || Ascii.IsValid(text)));

        // The default comparer asks the value for its hash code. Another one may make any of it. The keys of a dictionary do not say which it has.
        var hashed = collection.GetGenericArguments()[0];
        return IsHashedAlike(hashed) && (comparer is null || comparer.Equals(typeof(EqualityComparer<>).MakeGenericType(hashed).GetProperty(nameof(EqualityComparer<object>.Default))!.GetValue(null)));
    }

    // A ReadOnlySet hands out what the set it is around does. That one is a member for a class derived from it, and so part of its API.
    private static object? Inside(object value)
    {
        for (var type = value.GetType(); type is not null; type = type.BaseType)
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ReadOnlySet<>))
                return type.GetProperty("Set", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value);

        return null;
    }

    private static Type Ordered(object value)
    {
        var element = value.GetType().GetInterfaces().First(one => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IEnumerable<>)).GetGenericArguments()[0];
        return element.IsGenericType && element.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
            ? typeof(Dictionary<,>).MakeGenericType(element.GetGenericArguments())
            : typeof(List<>).MakeGenericType(element);
    }
}
