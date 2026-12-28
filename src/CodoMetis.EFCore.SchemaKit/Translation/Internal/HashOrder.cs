using System.Collections;
using System.Collections.Frozen;
using System.Collections.Immutable;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// Which values hand out their parts in another order in each process (#771). What is stored of a value is the text its mapping writes, so
/// one of these is another declaration at each build: the next migration drops an object nobody changed and creates it again, and
/// <c>Migrate()</c> throws for pending changes in one run and not in the next.
/// </summary>
/// <remarks>
/// It is decided by two types, the collection's and that of its elements or keys, and both were measured over several processes. Nothing can be told of a list
/// that was filled from one of these, which has its order.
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

    /// <summary>The type to name where a value has no order that lasts, and the type of its elements or keys; null for any other value.</summary>
    /// <param name="value">The value as the provider's mapping is handed it, behind a converter the model states.</param>
    public static (Type Collection, Type Hashed)? Of(object? value)
    {
        // One part has one order.
        if (value is null or ICollection { Count: < 2 }) return null;

        // A frozen set has a hash code of its own for a text that is compared by its characters, and that is the same everywhere.
        if (value is FrozenSet<string> texts && StringComparer.IsWellKnownOrdinalComparer(texts.Comparer!, out _)) return null;

        for (var type = value.GetType(); type is not null; type = type.BaseType)
            if (type.IsGenericType && ByHashCode.Contains(type.GetGenericTypeDefinition()))
                return type.GetGenericArguments()[0] is var hashed && IsHashedAlike(hashed) ? null : (type, hashed);

        return null;
    }

    /// <summary>Whether a collection's type is one that orders by hash codes, for the test that looks for one nobody has written down.</summary>
    internal static bool IsByHashCode(Type definition) => ByHashCode.Contains(definition);

    /// <summary>Whether a value of the type has the same hash code in every process.</summary>
    internal static bool IsHashedAlike(Type type)
        => Nullable.GetUnderlyingType(type) is { } underlying ? IsHashedAlike(underlying) : type.IsPrimitive || type.IsEnum || HashedAlike.Contains(type);
}
