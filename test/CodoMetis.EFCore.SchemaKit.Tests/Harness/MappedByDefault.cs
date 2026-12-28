using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq.Expressions;
using System.Net;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// What a provider maps where a model states no store type (#715): the ordinary property, which nobody thinks of as a pair of two types.
/// The value grid is made of the store types a provider knows by name, and an array has none there, so a <c>List&lt;string&gt;</c> with nothing
/// configured was refused as something nobody had measured.
/// </summary>
internal static class MappedByDefault
{
    /// <summary>Which C# type an ordinary model may have a property of: every public one of the base library's assemblies with a value of its own, and the provider's.</summary>
    private static IEnumerable<Type> Candidates(IEnumerable<Type> ofTheProvider)
        => new[] { typeof(object), typeof(Uri), typeof(IPAddress), typeof(PhysicalAddress), typeof(BigInteger), typeof(JsonDocument) }.SelectMany(type => type.Assembly.GetExportedTypes()).Concat(ofTheProvider)
            .Where(type => !type.ContainsGenericParameters && !type.IsAbstract && !type.IsByRefLike && !type.IsPointer && type != typeof(void) && type != typeof(IPAddressCollection) && type != typeof(JsonElement.ArrayEnumerator) && (!type.IsEnum || type == typeof(DayOfWeek) || type.Assembly == typeof(MappedByDefault).Assembly))
            .Concat([typeof(byte[]), typeof(Dictionary<string, string>), typeof(ImmutableDictionary<string, string>)]).Distinct();

    /// <summary>
    /// Every collection of one type of element the base library has, and a consumer's own: nobody has written them down, so that one nobody thought of is
    /// asked as well. Which of them a provider maps is the provider's to say.
    /// </summary>
    private static readonly Type[] Collections =
    [
        .. new[] { typeof(List<>), typeof(HashSet<>), typeof(Collection<>), typeof(ObservableCollection<>), typeof(LinkedList<>), typeof(ImmutableList<>) }.Select(type => type.Assembly).Distinct()
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type.Namespace is "System.Collections.Generic" or "System.Collections.ObjectModel" or "System.Collections.Immutable" && type.IsGenericTypeDefinition && !type.IsNested && type.GetGenericArguments().Length == 1
                           && type.GetInterfaces().Prepend(type).Any(one => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IEnumerable<>))),
        typeof(OwnList<>), typeof(OwnCollection<>),
    ];

    /// <summary>Two lists of a consumer's own.</summary>
    public sealed class OwnList<T> : List<T>;

    public sealed class OwnCollection<T> : Collection<T>;

    /// <summary>
    /// Whether EF Core tracks an entity with a value of the type, which it has to before it saves one: it throws for a collection that is no list, and
    /// then no row of a consumer's holds one.
    /// </summary>
    public static bool IsTracked(Type type, Func<Action<ModelBuilder>, DbContext> context)
    {
        var held = type.IsValueType && Nullable.GetUnderlyingType(type) is null ? typeof(Nullable<>).MakeGenericType(type) : type;
        var row = (IRowOf)Activator.CreateInstance(typeof(RowOf<>).MakeGenericType(held))!;
        // Made ahead of the question: a type the harness has no value of is no type EF Core refuses.
        var one = row.WithAValue();
        using var built = context(modelBuilder => row.Configure(modelBuilder, asKey: true, (_, _) => { }));
        try
        {
            built.Add(one);
            built.ChangeTracker.DetectChanges();
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or MissingMethodException)
        {
            return false;
        }
    }

    /// <summary>Each type with the store type it has by itself: a scalar, its array, one whose elements can be null, and every collection of those two.</summary>
    public static IReadOnlyList<(Type Type, string Store)> Of(DbContext context, IEnumerable<Type> ofTheProvider)
    {
        var source = context.GetService<IRelationalTypeMappingSource>();
        List<(Type, string)> all = [];
        foreach (var scalar in Candidates(ofTheProvider).Where(type => Mapped(type) is not null))
        {
            Type[] elements = scalar.IsValueType ? [scalar, typeof(Nullable<>).MakeGenericType(scalar)] : [scalar];
            foreach (var type in elements.SelectMany(element => Collections.Select(collection => collection.MakeGenericType(element)).Prepend(element.MakeArrayType())).Prepend(scalar))
                if (Mapped(type) is { } store && !all.Exists(one => one.Item1 == type)) all.Add((type, store));
        }

        return all;

        string? Mapped(Type type)
        {
            try
            {
                return source.FindMapping(type)?.StoreType;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public interface IRowOf
    {
        void Configure(ModelBuilder modelBuilder, bool asKey, Action<EntityTypeBuilder, LambdaExpression> declare);

        /// <summary>A row with a value of the type.</summary>
        object WithAValue();
    }

    public sealed class RowOf<T> : IRowOf
    {
        public int Id { get; set; }
        public T C { get; set; } = default!;
        public T P { get; set; } = default!;

        // A ?? of two columns stands for every place: it takes any type, and asks of each whether its pair is measured. A provider
        // without a key that is an expression is asked with a value.
        void IRowOf.Configure(ModelBuilder modelBuilder, bool asKey, Action<EntityTypeBuilder, LambdaExpression> declare)
        {
            var row = modelBuilder.Entity<RowOf<T>>();
            row.Property(x => x.Id).ValueGeneratedNever();
            row.Property(x => x.C).IsRequired(false);
            row.Property(x => x.P).IsRequired(false);
            var x = Expression.Parameter(typeof(RowOf<T>), "x");
            var c = Expression.Property(x, nameof(C));

            // A type without an == is in no condition a consumer can write.
            if (!asKey && typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) is { IsPrimitive: false, IsEnum: false } type && type.GetMethod("op_Equality", [type, type]) is null) return;

            declare(row, asKey ? Expression.Lambda(Expression.Coalesce(c, Expression.Property(x, nameof(P))), x) : Expression.Lambda<Func<RowOf<T>, bool>>(Expression.Equal(c, Expression.Constant(ValueOf(), typeof(T))), x));
        }

        object IRowOf.WithAValue() => new RowOf<T> { Id = 1, C = (T)ValueOf() };

        private static object ValueOf()
        {
            var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (type.IsInterface) type = Held(type);
            return type == typeof(string) ? "a" : type == typeof(Uri) ? new Uri("https://a.example/") : type == typeof(PhysicalAddress) ? PhysicalAddress.None : type == typeof(IPAddress) ? IPAddress.Any
                 : type == typeof(JsonDocument) ? JsonDocument.Parse("1")
                 : type == typeof(DateTime) || type == typeof(DateTimeOffset) || type.IsValueType ? Activator.CreateInstance(type)!
                 : type.IsArray ? Array.CreateInstance(type.GetElementType()!, 1)
                 : type.IsGenericType && type.GetField("Empty") is { IsStatic: true } empty ? empty.GetValue(null)!
                 : type.IsGenericType && type.GetProperty("Empty", type) is { } none ? none.GetValue(null)!
                 : Activator.CreateInstance(type)!;
        }

        // An interface holds a list where that is one, and otherwise the first that is.
        private static Type Held(Type type)
            => new[] { typeof(List<>), typeof(HashSet<>), typeof(ImmutableList<>), typeof(ImmutableHashSet<>), typeof(ImmutableQueue<>), typeof(ImmutableStack<>) }
                .Select(held => held.MakeGenericType(type.GetGenericArguments())).First(type.IsAssignableFrom);
    }

    /// <summary>What refuses a key over two columns of each type, by the type; a type that is taken is not in it.</summary>
    /// <param name="types">The types.</param>
    /// <param name="context">A context wired as a consumer wires one.</param>
    /// <param name="asKey">Whether a key is declared, and not a condition.</param>
    /// <param name="declare">Declares an index on the key, or with the condition.</param>
    public static IReadOnlyDictionary<(Type Type, string Store), string> Refused(IReadOnlyList<(Type Type, string Store)> types, Func<Action<ModelBuilder>, DbContext> context, bool asKey, Action<EntityTypeBuilder, LambdaExpression> declare)
    {
        ConcurrentDictionary<(Type, string), string> refused = [];
        Parallel.ForEach(types, pair =>
        {
            var held = pair.Type.IsValueType && Nullable.GetUnderlyingType(pair.Type) is null ? typeof(Nullable<>).MakeGenericType(pair.Type) : pair.Type;
            var row = (IRowOf)Activator.CreateInstance(typeof(RowOf<>).MakeGenericType(held))!;
            try
            {
                using var built = context(modelBuilder => row.Configure(modelBuilder, asKey, declare));
                _ = built.Model;
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException)
            {
                // What no model has without a declaration either is not mapped by itself, whatever the mapping source says of it.
                if (IsInAModel(row, context)) refused[pair] = e.Message;
            }
        });
        return refused;
    }

    private static bool IsInAModel(IRowOf row, Func<Action<ModelBuilder>, DbContext> context)
    {
        try
        {
            using var built = context(modelBuilder => row.Configure(modelBuilder, asKey: true, (_, _) => { }));
            return built.Model is not null;
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Holds that what a provider maps by itself is taken, or refused for a reason somebody has written down, and that no reason is left over.</summary>
    /// <param name="notMeasured">Each type that is refused, by itself and for its arrays and lists.</param>
    public static void Hold(
        IReadOnlyList<(Type Type, string Store)> types, IReadOnlyDictionary<(Type Type, string Store), string> refused, IReadOnlyList<(string What, Func<Type, string, bool> Is, string Reason)> notMeasured)
    {
        List<string> wrong =
        [
            .. refused.Where(pair => !notMeasured.Any(left => left.Is(pair.Key.Type, pair.Key.Store))).Select(pair => $"{NameOf(pair.Key.Type)} in {pair.Key.Store} is refused, and nothing says why: {pair.Value}"),
            .. refused.Where(pair => !pair.Value.Contains("Sql.Unchecked(…)", StringComparison.Ordinal)).Select(pair => $"{NameOf(pair.Key.Type)} in {pair.Key.Store} is refused for something else than its pair: {pair.Value}"),
            .. notMeasured.Where(left => !refused.Keys.Any(pair => left.Is(pair.Type, pair.Store))).Select(left => $"{left.What} is on the list, and nothing of it is refused."),
            .. notMeasured.SelectMany(left => types.Where(pair => left.Is(pair.Type, pair.Store) && !refused.ContainsKey(pair)).Select(pair => $"{NameOf(pair.Type)} in {pair.Store} is on the list as {left.What}, and is taken.")),
        ];
        Assert.AreEqual(0, wrong.Count, string.Join("\n", wrong.Order(StringComparer.Ordinal)));
        Assert.IsGreaterThan(100, types.Count - refused.Count, "The premise: the ordinary types were asked.");
    }

    /// <summary>A type as C# writes it, <c>List&lt;String&gt;</c>.</summary>
    public static string NameOf(Type type)
        => Nullable.GetUnderlyingType(type) is { } underlying ? NameOf(underlying) + "?"
         : type.IsArray ? NameOf(type.GetElementType()!) + "[]"
         : type.IsGenericType ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(NameOf))}>"
         : type.Name;
}
