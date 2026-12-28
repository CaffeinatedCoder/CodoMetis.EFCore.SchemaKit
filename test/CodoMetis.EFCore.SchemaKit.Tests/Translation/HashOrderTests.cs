using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Linq.Expressions;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// A collection that hands out its parts by their hash codes is another text in each process, since .NET seeds a string's anew (#771). What is stored is
/// that text, so the next <c>migrations add</c> dropped an index nobody changed and created it again, and <c>Migrate()</c> threw in one run and not in the next.
/// </summary>
/// <remarks>
/// One process has one seed. <see cref="Seeded" /> stands for the others: a collection that goes by hash codes orders the same strings otherwise under each of its
/// seeds, and one that keeps the order it was filled in does not. Two real processes were asked on the issue.
/// </remarks>
[TestClass]
public sealed class HashOrderTests
{
    private static readonly string[] Keys = ["alpha", "beta", "gamma", "delta", "epsilon"];

    private sealed class Seeded(int seed) : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => string.Equals(x, y, StringComparison.Ordinal);
        public int GetHashCode(string value) => value.Aggregate(17, (hash, character) => unchecked(hash * seed + character));
    }

    public sealed class Holding<T>
    {
        public int Id { get; set; }
        public T C { get; set; } = default!;
    }

    public sealed record Labels(ImmutableHashSet<string> Value);

    /// <summary>The condition an index over the comparison is stored with.</summary>
    private static string Stored<T>(Provider provider, T value, bool marked, Action<PropertyBuilder<T>>? configure = null, Expression<Func<Holding<T>, bool>>? where = null)
    {
        var row = Expression.Parameter(typeof(Holding<T>), "x");
        // By hand, since C# has no == for a T: what it writes for two objects of a class.
        Expression comparison = where?.Body ?? Expression.Equal(Expression.Property(row, nameof(Holding<T>.C)), Expression.Constant(value, typeof(T)));
        if (marked) comparison = Expression.Call(typeof(CodoMetis.EFCore.SchemaKit.Sql), nameof(CodoMetis.EFCore.SchemaKit.Sql.Unchecked), [typeof(bool)], comparison);
        var condition = Expression.Lambda<Func<Holding<T>, bool>>(comparison, where?.Parameters[0] ?? row);

        using var context = Leaving.Context(
            options => _ = provider == Provider.Npgsql ? options.UseNpgsql("Host=nowhere", o => o.UseSchemaKit()) : options.UseSqlServer("Server=nowhere", o => o.UseSchemaKit()),
            modelBuilder =>
            {
                var holding = modelBuilder.Entity<Holding<T>>().ToTable("holding");
                var property = holding.Property(x => x.C);
                if (typeof(T).IsAssignableTo(typeof(IDictionary<string, string>)) && configure is null) property.HasColumnType("hstore");
                configure?.Invoke(property);
                if (provider == Provider.Npgsql) holding.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: "ix")]);
                else holding.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: condition, name: "ix")]);
            });
        var declared = context.GetServiceOf<IDesignTimeModel>().Model.FindEntityType(typeof(Holding<T>))!.GetAnnotations().Single(annotation => annotation.Name.StartsWith("CodoMetis:", StringComparison.Ordinal));
        using var json = JsonDocument.Parse((string)declared.Value!);
        return json.RootElement.GetProperty("where").ToString();
    }

    private static string Answer(Func<string> stored)
    {
        try
        {
            return stored();
        }
        catch (NotSupportedException refused)
        {
            return "refused: " + refused.Message;
        }
    }

    private static string Refused(Func<string> stored) => Assert.ThrowsExactly<NotSupportedException>(() => stored()).Message;

    private static KeyValuePair<string, string>[] Pairs => [.. Keys.Select(key => KeyValuePair.Create(key, key[..1]))];

    /// <summary>Each kind of collection beside a property that holds it, filled alike under a comparer.</summary>
    private static IEnumerable<(string Name, bool Refused, Func<IEqualityComparer<string>, Func<bool, string>> Ask)> Collections()
    {
        foreach (var provider in new[] { Provider.Npgsql, Provider.SqlServer })
        {
            yield return ($"{provider}, ICollection of an ImmutableHashSet", true, by => marked => Stored<ICollection<string>>(provider, Keys.ToImmutableHashSet(by), marked));
            yield return ($"{provider}, IEnumerable of a FrozenSet", true, by => marked => Stored<IEnumerable<string>>(provider, Keys.ToFrozenSet(by), marked));
            yield return ($"{provider}, ICollection of a HashSet", false, by => marked => Stored<ICollection<string>>(provider, Keys.ToHashSet(by), marked));
            yield return ($"{provider}, ICollection of a List", false, _ => marked => Stored<ICollection<string>>(provider, Keys.ToList(), marked));
        }

        // Which has the pair on its list: every set is refused on PostgreSQL ahead of the marker for its type, and every one is a JSON text on SQL Server.
        yield return ("SqlServer, ImmutableHashSet", true, by => marked => Stored(Provider.SqlServer, Keys.ToImmutableHashSet(by), marked));
        yield return ("SqlServer, ISet of an ImmutableHashSet", true, by => marked => Stored<ISet<string>>(Provider.SqlServer, Keys.ToImmutableHashSet(by), marked));
        yield return ("Npgsql, ImmutableHashSet", true, by => marked => Stored(Provider.Npgsql, Keys.ToImmutableHashSet(by), marked));
        yield return ("Npgsql, ImmutableDictionary", true, by => marked => Stored(Provider.Npgsql, Pairs.ToImmutableDictionary(by), marked));
        yield return ("Npgsql, Dictionary", false, by => marked => Stored(Provider.Npgsql, new Dictionary<string, string>(Pairs, by), marked));
        // The member a converter stores is what the mapping is handed, for the member compared by itself too.
        yield return ("Npgsql, the member of a value object over an ImmutableHashSet", true, by => marked =>
        {
            var set = Keys.ToImmutableHashSet(by);
            return Stored<Labels>(Provider.Npgsql, new Labels(set), marked, property => property.HasConversion(v => v.Value, v => new Labels(v)), where: x => x.C.Value == set);
        });
        yield return ("Npgsql, a value object over an ImmutableHashSet", true, by => marked => Stored<Labels>(Provider.Npgsql, new Labels(Keys.ToImmutableHashSet(by)), marked, property => property.HasConversion(v => v.Value, v => new Labels(v))));
    }

    /// <summary>
    /// Whatever the hash codes are, a declaration is one text or is refused, inside <c>Sql.Unchecked</c> too. With the refusal taken out each of the refused ones is
    /// several texts.
    /// </summary>
    [TestMethod]
    public void A_condition_is_one_text_whatever_the_hash_codes_are_or_is_refused()
    {
        List<string> wrong = [];
        foreach (var (name, refused, ask) in Collections())
        foreach (var marked in new[] { false, true })
        {
            var answers = new[] { 31, 37, 41, 43, -53 }.Select(seed => Answer(() => ask(new Seeded(seed))(marked))).Distinct().ToList();
            if (answers.Count != 1) wrong.Add($"{name}, {(marked ? "marked" : "unmarked")}, has {answers.Count} texts:\n  {string.Join("\n  ", answers)}");
            else if (answers[0].StartsWith("refused: ", StringComparison.Ordinal) != refused || refused && !answers[0].Contains("hands out what it holds by hash codes", StringComparison.Ordinal)) wrong.Add($"{name}, {(marked ? "marked" : "unmarked")}: {answers[0]}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
    }

    /// <summary>The premise of the seeds: they order the collections that go by hash codes, and no other.</summary>
    [TestMethod]
    public void The_seeds_order_what_goes_by_hash_codes()
    {
        Assert.IsGreaterThan(1, Orders(by => Keys.ToImmutableHashSet(by)));
        Assert.IsGreaterThan(1, Orders(by => Keys.ToFrozenSet(by)));
        Assert.IsGreaterThan(1, Orders(by => Pairs.ToImmutableDictionary(by).Keys));
        Assert.AreEqual(1, Orders(by => Keys.ToHashSet(by)));

        static int Orders(Func<IEqualityComparer<string>, IEnumerable<string>> filled) => new[] { 31, 37, 41, 43, -53 }.Select(seed => string.Join(",", filled(new Seeded(seed)))).Distinct().Count();
    }

    [TestMethod]
    public void The_message_names_the_column_the_reason_and_both_ways_out()
    {
        var pairs = Refused(() => Stored(Provider.Npgsql, Pairs.ToImmutableDictionary(), marked: true));
        StringAssert.Contains(pairs, "'C' on Holding is compared with an ImmutableDictionary<String, String>, which hands out what it holds by hash codes. Those of a String are others in each process");
        StringAssert.Contains(pairs, "Sql.Unchecked changes nothing about that. Use a Dictionary<String, String> for the value");
        StringAssert.Contains(pairs, "a copy has the order of what it was copied from. Or write the comparison as SQL with the property's path, Sql.Raw<bool>(\"{C} = …\").");
        StringAssert.Contains(Refused(() => Stored<ICollection<string>>(Provider.SqlServer, Keys.ToImmutableHashSet(), marked: false)), "Use a List<String> for the value");

        // A frozen set is a class of .NET's own for its size and its elements, which nobody can write.
        StringAssert.Contains(Refused(() => Stored<ICollection<Uri>>(Provider.SqlServer, Keys.Select(key => new Uri("https://" + key)).ToFrozenSet(), marked: false)), "is compared with a FrozenSet<Uri>");
    }

    /// <summary>What has one order in every process is taken as it was: a hash code that is the value's own, one part or none, and a frozen set of texts.</summary>
    [TestMethod]
    public void What_has_one_order_in_every_process_is_taken()
    {
        StringAssert.Contains(Stored<ICollection<int>>(Provider.Npgsql, new[] { 50000, 7, 3 }.ToImmutableHashSet(), marked: false), "ARRAY[3,7,50000]::integer[]");
        StringAssert.Contains(Stored<ICollection<Guid?>>(Provider.Npgsql, new Guid?[] { Guid.Empty, new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11) }.ToImmutableHashSet(), marked: false), "::uuid[]");
        StringAssert.Contains(Stored<ICollection<DayOfWeek>>(Provider.SqlServer, new[] { DayOfWeek.Friday, DayOfWeek.Monday }.ToFrozenSet(), marked: false), "[1,5]");
        StringAssert.Contains(Stored(Provider.Npgsql, ImmutableDictionary<string, string>.Empty, marked: true), "HSTORE ''");
        StringAssert.Contains(Stored(Provider.Npgsql, ImmutableDictionary<string, string>.Empty.Add("a", "1"), marked: true), "=>");
        StringAssert.Contains(Stored<ICollection<string>>(Provider.Npgsql, ImmutableHashSet.Create("a"), marked: false), "ARRAY['a']::text[]");
        foreach (var comparer in new[] { null, StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase })
            StringAssert.Contains(Stored<ICollection<string>>(Provider.Npgsql, Keys.ToFrozenSet(comparer), marked: false), "::text[]");
        Refused(() => Stored<ICollection<string>>(Provider.Npgsql, Keys.ToFrozenSet(StringComparer.InvariantCulture), marked: false));
    }

    /// <summary>
    /// Behind a converter the model states the text is the converter's to make, and one that puts the parts in order is right. So nothing is
    /// refused there, whatever the converter does.
    /// </summary>
    [TestMethod]
    public void A_converter_the_model_states_is_not_judged()
        => StringAssert.Contains(
            Stored<ImmutableHashSet<string>>(Provider.SqlServer, Keys.ToImmutableHashSet(), marked: false, property => property.HasMaxLength(100).HasConversion(v => string.Join(',', v.Order(StringComparer.Ordinal)), v => v.Split(',', StringSplitOptions.None).ToImmutableHashSet())),
            "N'alpha,beta,delta,epsilon,gamma'");

    /// <summary>
    /// Every set and dictionary of the base library, which nobody has to have thought of: it goes by hash codes and is on the kernel's list, or is one of
    /// these. One a later .NET brings fails here until somebody has asked two processes about it.
    /// </summary>
    [TestMethod]
    public void Every_set_and_dictionary_of_the_base_library_is_on_the_list_or_has_a_reason()
    {
        Dictionary<string, string> others = new()
        {
            ["HashSet`1"] = "As it was filled in.", ["Dictionary`2"] = "As it was filled in.", ["OrderedDictionary`2"] = "As it was filled in.",
            ["SortedSet`1"] = "In the order of the values.", ["SortedDictionary`2"] = "In the order of the keys.", ["SortedList`2"] = "In the order of the keys.",
            ["ImmutableSortedSet`1"] = "In the order of the values.", ["ImmutableSortedDictionary`2"] = "In the order of the keys.",
            ["TreeSet`1"] = "A SortedSet inside a SortedDictionary.", ["ReadOnlySet`1"] = "What it is around decides, and it does not say.", ["ReadOnlyDictionary`2"] = "No provider maps it.",
            ["ConcurrentDictionary`2"] = "By hash codes, and no provider maps it.", ["FrozenDictionary`2"] = "By hash codes, and no provider maps it.",
        };
        var found = new[] { typeof(HashSet<>), typeof(Dictionary<,>), typeof(SortedSet<>), typeof(ImmutableHashSet<>), typeof(FrozenSet<>), typeof(System.Collections.Concurrent.ConcurrentDictionary<,>), typeof(System.Collections.ObjectModel.ReadOnlySet<>) }
            .Select(type => type.Assembly).Distinct().SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type is { IsGenericTypeDefinition: true, IsInterface: false, IsNested: false } && type.Namespace!.StartsWith("System.Collections", StringComparison.Ordinal)
                           && type.GetInterfaces().Any(one => one.IsGenericType && one.GetGenericTypeDefinition() is var of && (of == typeof(ISet<>) || of == typeof(IReadOnlySet<>) || of == typeof(IDictionary<,>) || of == typeof(IReadOnlyDictionary<,>))))
            .ToList();

        Assert.AreEqual(string.Join("\n", others.Keys.Order(StringComparer.Ordinal)), string.Join("\n", found.Where(type => !HashOrder.IsByHashCode(type)).Select(type => type.Name).Order(StringComparer.Ordinal)));
        Assert.HasCount(3, found.Where(HashOrder.IsByHashCode).ToList());
    }

    /// <summary>The hash codes .NET 11 has for a value of each type that is taken, written out: were one of them seeded, this fails in the next process.</summary>
    [TestMethod]
    public void The_types_that_are_taken_have_the_hash_codes_written_out()
    {
        (object Value, int Code)[] rows =
        [
            ((byte)7, 7), ((sbyte)-7, -7), ((short)-7, -7), ((ushort)7, 7), (7, 7), (7u, 7), (1L << 40, 256), (1ul << 40, 256), ((nint)7, 7), ((nuint)7, 7), ('x', 7864440), (true, 1), (0.1, -1507852285), (0.1f, 1036831949),
            (12.5m, 65661), (new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11), 202312719), (new DateOnly(2026, 1, 2), 739617), (new TimeOnly(3, 4, 5), -1219149671),
            (new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), -1637267157), (new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(1)), 1009570083), (new TimeSpan(1, 2, 3), -1424705656), (DayOfWeek.Friday, 5),
        ];
        foreach (var (value, code) in rows)
        {
            Assert.AreEqual(code, value.GetHashCode(), value.GetType().Name);
            Assert.IsTrue(HashOrder.IsHashedAlike(value.GetType()), value.GetType().Name);
        }

        var asked = rows.Select(row => row.Value.GetType()).ToHashSet();
        var taken = typeof(object).Assembly.GetExportedTypes().Where(type => type is { IsValueType: true, IsEnum: false, ContainsGenericParameters: false } && HashOrder.IsHashedAlike(type)).ToList();
        CollectionAssert.AreEquivalent(taken, asked.Where(type => !type.IsEnum).ToList(), "A type that is taken has its row.");
        foreach (var seeded in new[] { typeof(string), typeof(Uri), typeof(System.Numerics.BigInteger), typeof(System.Net.IPAddress), typeof((int, int)) }) Assert.IsFalse(HashOrder.IsHashedAlike(seeded), seeded.Name);
    }
}
