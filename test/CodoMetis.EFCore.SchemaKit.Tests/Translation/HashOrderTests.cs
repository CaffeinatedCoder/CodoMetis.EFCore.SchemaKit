using System.Collections;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Diagnostics;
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
/// seeds, and one that keeps the order it was filled in does not. <see cref="What_is_taken_is_one_text_in_real_processes_and_what_is_refused_moves" /> starts real ones, which
/// is what a frozen set needs: it has a hash code of its own for most texts and asks no comparer.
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

    /// <summary>EF Core maps no converter to a set on SQL Server, and one to a sequence.</summary>
    public sealed record Names(IEnumerable<string> Value);

    public sealed record Boxes(IEnumerable<ImmutableHashSet<string>> Value);

    public sealed record Bags(ImmutableDictionary<string, string>[] Value);

    /// <summary>The condition an index over the comparison is stored with.</summary>
    private static string Stored<T>(Provider provider, T value, bool marked, Action<PropertyBuilder<T>>? configure = null, Expression<Func<Holding<T>, bool>>? where = null, Action<EntityTypeBuilder<Holding<T>>>? map = null)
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
                // Property() makes a primitive collection a property without elements again.
                if (map is not null)
                {
                    map(holding);
                }
                else
                {
                    var property = holding.Property(x => x.C);
                    if (typeof(T).IsAssignableTo(typeof(IDictionary<string, string>)) && configure is null) property.HasColumnType("hstore");
                    configure?.Invoke(property);
                }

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

    /// <summary>A comparison with a value that is filled under a comparer: whether it is refused, the text it is stored as, and the order of the value itself.</summary>
    private sealed record Row(string Name, bool Refused, Func<IEqualityComparer<string>, bool, string> Stored, Func<IEqualityComparer<string>, string> Order);

    private static Row Of<T>(Provider provider, string name, bool refused, Func<IEqualityComparer<string>, T> filled, Action<PropertyBuilder<T>>? configure = null)
        => new($"{provider}, {name}", refused, (by, marked) => HashOrderTests.Stored(provider, filled(by), marked, configure), by => InOrder(filled(by)));

    private static string InOrder(object? value) => value switch
    {
        null => "null",
        string text => text,
        Labels labels => InOrder(labels.Value),
        Names names => InOrder(names.Value),
        Boxes boxes => InOrder(boxes.Value),
        Bags bags => InOrder(bags.Value),
        IEnumerable parts => $"[{string.Join(",", parts.Cast<object?>().Select(InOrder))}]",
        _ => value.ToString()!,
    };

    private static readonly string[] German = ["rot", "grün", "blau", "gelb", "weiß", "schwarz", "türkis", "grau", "beige", "braun", "orange", "violett", "rosé", "ocker"];

    private static IReadOnlyList<Row> Collections()
    {
        List<Row> rows = [];
        foreach (var provider in new[] { Provider.Npgsql, Provider.SqlServer })
            rows.AddRange(
            [
                Of<ICollection<string>>(provider, "ICollection of an ImmutableHashSet", true, by => Keys.ToImmutableHashSet(by)),
                Of<IEnumerable<string>>(provider, "IEnumerable of a FrozenSet", true, by => Keys.ToFrozenSet(by)),
                Of<ICollection<string>>(provider, "ICollection of a HashSet", false, by => Keys.ToHashSet(by)),
                Of<ICollection<string>>(provider, "ICollection of a List", false, _ => Keys.ToList()),

                // A frozen set's own hash code for a text, and where it has none.
                Of<ICollection<string>>(provider, "FrozenSet, Ordinal", false, _ => German.ToFrozenSet(StringComparer.Ordinal)),
                Of<ICollection<string>>(provider, "FrozenSet, the default comparer", false, _ => German.ToFrozenSet()),
                Of<ICollection<string>>(provider, "FrozenSet, OrdinalIgnoreCase over ASCII", false, _ => Keys.ToFrozenSet(StringComparer.OrdinalIgnoreCase)),
                Of<ICollection<string>>(provider, "FrozenSet, OrdinalIgnoreCase over more than ASCII", true, _ => German.ToFrozenSet(StringComparer.OrdinalIgnoreCase)),
                Of<ICollection<string?>>(provider, "FrozenSet, Ordinal with a null", true, _ => Keys.Append(null).ToFrozenSet(StringComparer.Ordinal)),
                Of<ICollection<string?>>(provider, "FrozenSet, OrdinalIgnoreCase with a null", true, _ => Keys.Append(null).ToFrozenSet(StringComparer.OrdinalIgnoreCase)),

                // What is the collection itself by another name.
                Of<ICollection<string>>(provider, "ImmutableHashSet.Builder", true, by => Keys.ToImmutableHashSet(by).ToBuilder()),
                Of<IReadOnlyCollection<string>>(provider, "ReadOnlySet around an ImmutableHashSet", true, by => new ReadOnlySet<string>(Keys.ToImmutableHashSet(by))),
                Of<IReadOnlyCollection<string>>(provider, "ReadOnlySet around a ReadOnlySet around an ImmutableHashSet", true, by => new ReadOnlySet<string>(new ReadOnlySet<string>(Keys.ToImmutableHashSet(by)))),
                Of<IReadOnlyCollection<string>>(provider, "ReadOnlySet around a HashSet", false, by => new ReadOnlySet<string>(Keys.ToHashSet(by))),
                Of<IEnumerable<string>>(provider, "the keys of an ImmutableDictionary", true, by => Pairs.ToImmutableDictionary(by).Keys),
                Of<IEnumerable<string>>(provider, "the values of an ImmutableDictionary", true, by => Pairs.ToImmutableDictionary(by).Values),

                // What the model's converter makes is what the mapping writes. SQL Server's makes a JSON text of that behind it.
                Of(provider, "a value object over an ImmutableHashSet as a sequence", true, by => new Names(Keys.ToImmutableHashSet(by)), property => property.HasConversion(v => v.Value, v => new Names(v))),
                Of(provider, "a value object over a List as a sequence", false, _ => new Names(Keys.ToList()), property => property.HasConversion(v => v.Value, v => new Names(v))),

                // A type the model states is no converter of its own: the provider's writes the set as it is handed it.
                Of<ICollection<string>>(provider, "ICollection of an ImmutableHashSet, HasConversion<string>()", true, by => Keys.ToImmutableHashSet(by), property => property.HasConversion<string>().HasMaxLength(200)),
                Of<ICollection<string>>(provider, "ICollection of a List, HasConversion<string>()", false, _ => Keys.ToList(), property => property.HasConversion<string>().HasMaxLength(200)),
            ]);

        rows.AddRange(
        [
            // Which has the pair on its list: every set is refused on PostgreSQL ahead of the marker for its type, and every one is a JSON text on SQL Server.
            Of(Provider.SqlServer, "ImmutableHashSet", true, by => Keys.ToImmutableHashSet(by)),
            Of<ISet<string>>(Provider.SqlServer, "ISet of an ImmutableHashSet", true, by => Keys.ToImmutableHashSet(by)),
            Of(Provider.Npgsql, "ImmutableHashSet", true, by => Keys.ToImmutableHashSet(by)),
            Of(Provider.Npgsql, "ImmutableDictionary", true, by => Pairs.ToImmutableDictionary(by)),
            Of(Provider.Npgsql, "Dictionary", false, by => new Dictionary<string, string>(Pairs, by)),
            Of(Provider.Npgsql, "ImmutableDictionary.Builder in a jsonb", true, by => Pairs.ToImmutableDictionary(by).ToBuilder(), property => property.HasColumnType("jsonb")),

            Of(Provider.Npgsql, "a value object over an ImmutableHashSet", true, by => new Labels(Keys.ToImmutableHashSet(by)), property => property.HasConversion(v => v.Value, v => new Labels(v))),

            // The member a converter stores, compared by itself. SQL Server's converter behind the model's leaves no member to name.
            new("Npgsql, the member of a value object over an ImmutableHashSet", true, (by, marked) =>
            {
                var set = Keys.ToImmutableHashSet(by);
                return Stored<Labels>(Provider.Npgsql, new Labels(set), marked, property => property.HasConversion(v => v.Value, v => new Labels(v)), where: x => x.C.Value == set);
            }, by => InOrder(Keys.ToImmutableHashSet(by))),

            // A collection inside a collection, written by the mapping of the elements: a JSON text on SQL Server, an array of pairs on PostgreSQL.
            Of<List<ImmutableHashSet<string>>>(Provider.SqlServer, "List of an ImmutableHashSet", true, by => [Keys.ToImmutableHashSet(by)]),
            Of<IReadOnlyCollection<string>[]>(Provider.SqlServer, "array of an IReadOnlyCollection, the second an ImmutableHashSet", true, by => [Keys, Keys.ToImmutableHashSet(by)]),
            Of<List<List<ImmutableHashSet<string>>>>(Provider.SqlServer, "List of a List of an ImmutableHashSet", true, by => [[], [Keys.ToImmutableHashSet(by)]]),
            Of<IReadOnlyCollection<string>[]>(Provider.SqlServer, "array of an IReadOnlyCollection, each a List or a HashSet", false, by => [Keys, Keys.ToHashSet(by)]),
            Of<ICollection<ImmutableHashSet<string>>>(Provider.SqlServer, "ImmutableHashSet with one part, an ImmutableHashSet", true, by => ImmutableHashSet.Create(Keys.ToImmutableHashSet(by))),
            Of<List<List<string>>>(Provider.SqlServer, "List of a List", false, _ => [[.. Keys], []]),
            Of<ImmutableDictionary<string, string>[]>(Provider.Npgsql, "array of an ImmutableDictionary", true, by => [Pairs.ToImmutableDictionary(by)], property => property.HasColumnType("hstore[]")),
            Of(Provider.SqlServer, "a value object over an IEnumerable of an ImmutableHashSet", true, by => new Boxes([Keys.ToImmutableHashSet(by)]), property => property.HasConversion(v => v.Value, v => new Boxes(v))),
            new("Npgsql, the member of a value object over an array of an ImmutableDictionary", true, (by, marked) =>
            {
                ImmutableDictionary<string, string>[] bags = [Pairs.ToImmutableDictionary(by)];
                return Stored<Bags>(Provider.Npgsql, new Bags(bags), marked, property => property.HasColumnType("hstore[]").HasConversion(v => v.Value, v => new Bags(v)), where: x => x.C.Value == bags);
            }, by => InOrder(Pairs.ToImmutableDictionary(by))),
        ]);
        return rows;
    }

    /// <summary>
    /// Whatever the hash codes are, a declaration is one text or is refused, inside <c>Sql.Unchecked</c> too. With the refusal taken out each of the refused ones is
    /// several texts.
    /// </summary>
    [TestMethod]
    public void A_condition_is_one_text_whatever_the_hash_codes_are_or_is_refused()
    {
        List<string> wrong = [];
        foreach (var row in Collections())
        foreach (var marked in new[] { false, true })
        {
            var name = $"{row.Name}, {(marked ? "marked" : "unmarked")}";
            var answers = new[] { 31, 37, 41, 43, -53 }.Select(seed => Answer(() => row.Stored(new Seeded(seed), marked))).Distinct().ToList();
            if (answers.Count != 1) wrong.Add($"{name}, has {answers.Count} texts:\n  {string.Join("\n  ", answers)}");
            else if (IsRefused(answers[0]) != row.Refused) wrong.Add($"{name}: {answers[0]}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
    }

    private static bool IsRefused(string answer)
        => answer.StartsWith("refused: ", StringComparison.Ordinal) && (answer.Contains("in the order of hash codes", StringComparison.Ordinal) ? true : throw new AssertFailedException(answer));

    /// <summary>
    /// The same in processes that were started for it, each with a seed of .NET's own: what is taken is one text in them all, and what is refused is in several orders. So it is for frozen sets of
    /// texts made at random, of which the rule takes those that .NET has a hash code of its own for.
    /// </summary>
    [TestMethod]
    public void What_is_taken_is_one_text_in_real_processes_and_what_is_refused_moves()
    {
        const int processes = 6;
        var started = Enumerable.Range(0, processes).Select(_ => Process.Start(new ProcessStartInfo("dotnet", ["exec", typeof(HashOrderTests).Assembly.Location, InAnotherProcess])
            { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8, UseShellExecute = false })!).ToList();
        var said = started.Select(process => (Output: process.StandardOutput.ReadToEndAsync(), Error: process.StandardError.ReadToEndAsync())).ToList();
        foreach (var (process, (output, error)) in started.Zip(said))
        {
            process.WaitForExit();
            Assert.AreEqual(0, process.ExitCode, error.Result + output.Result);
            process.Dispose();
        }

        var answers = said.Select(one => JsonSerializer.Deserialize<Dictionary<string, OneProcess>>(one.Output.Result)!).ToList();
        List<string> wrong = [];
        foreach (var name in answers[0].Keys)
        {
            var texts = answers.Select(answer => answer[name]).ToList();
            var taken = texts.Select(text => text.Text).Distinct().ToList();
            if (taken.Count != 1) wrong.Add($"{name} is {taken.Count} texts:\n  {string.Join("\n  ", taken)}");
            // A set at random may have one order, and is refused all the same.
            if (taken is [null] && !name.StartsWith(AtRandom, StringComparison.Ordinal) && texts.Select(text => text.Order).Distinct().Count() == 1) wrong.Add($"{name} is refused and has one order: {texts[0].Order}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));

        // The premise: sets at random are taken and refused, and of those that are refused some move.
        var random = answers[0].Keys.Where(name => name.StartsWith(AtRandom, StringComparison.Ordinal)).ToList();
        Assert.IsGreaterThan(100, random.Count(name => answers[0][name].Text is not null));
        Assert.IsGreaterThan(10, random.Count(name => answers[0][name].Text is null && answers.Select(answer => answer[name].Order).Distinct().Count() > 1));
    }

    /// <summary>What one process says of a row: the text it is stored as, null where it is refused, and the order of the value.</summary>
    internal sealed record OneProcess(string? Text, string Order);

    /// <summary>The argument this assembly is started with, by <see cref="Program" />.</summary>
    internal const string InAnotherProcess = "hash-order";

    private const string AtRandom = "at random, ";

    /// <summary>Every row, and the frozen sets at random, as this process has them.</summary>
    internal static string AsThisProcessHasThem()
    {
        // A comparer whose hash codes .NET seeds, and that a frozen set has none of its own for.
        var by = StringComparer.InvariantCulture;
        Dictionary<string, OneProcess> answers = [];
        foreach (var row in Collections())
        {
            var answer = Answer(() => row.Stored(by, true));
            answers.Add(row.Name, new(IsRefused(answer) ? null : answer, row.Order(by)));
        }

        // The seed is the test's, so that each process has the same sets.
        var random = new Random(771);
        const string letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123456789-_./ äöüßéñ日本łš";
        for (var number = 0; number < 600; number++)
        {
            var ascii = number % 2 == 0;
            var texts = Enumerable.Range(0, 2 + random.Next(number % 20 == 0 ? 200 : 14))
                .Select(_ => new string([.. Enumerable.Range(0, 1 + random.Next(12)).Select(_ => letters[random.Next(ascii ? 50 : letters.Length)])])).Cast<string?>().ToList();
            if (number % 10 == 9) texts.Add(null);
            var comparer = number % 4 < 2 ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
            var set = texts.ToFrozenSet(comparer);
            answers.Add($"{AtRandom}{number}", new(HashOrder.Of(set) is null ? InOrder(set) : null, InOrder(set)));
        }

        return JsonSerializer.Serialize(answers);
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
        StringAssert.Contains(pairs, "'C' on Holding is compared with what an ImmutableDictionary<String, String> holds, in the order of hash codes. Those are not known to be the same in every process: .NET makes a string's anew in each.");
        StringAssert.Contains(pairs, "Sql.Unchecked changes nothing about that. Use a Dictionary<String, String> in its place");
        StringAssert.Contains(pairs, "a copy has the order of what it was copied from. Or write the comparison as SQL with the property's path, Sql.Raw<bool>(\"{C} = …\").");

        // The collection is named, and what is used in the place of the value: a frozen set is a class of .NET's own for its size, and a builder, the keys of a
        // dictionary and an element are none of the names a consumer wrote.
        Names("a FrozenSet<Uri>", "List<Uri>", () => Stored<ICollection<Uri>>(Provider.SqlServer, Keys.Select(key => new Uri("https://" + key)).ToFrozenSet(), marked: false));
        Names("an ImmutableHashSet<String>", "List<String>", () => Stored<ICollection<string>>(Provider.SqlServer, Keys.ToImmutableHashSet().ToBuilder(), marked: false));
        Names("an ImmutableHashSet<String>", "List<String>", () => Stored<IReadOnlyCollection<string>>(Provider.SqlServer, new ReadOnlySet<string>(Keys.ToImmutableHashSet()), marked: false));
        Names("an ImmutableHashSet<String>", "List<String>", () => Stored<List<ImmutableHashSet<string>>>(Provider.SqlServer, [Keys.ToImmutableHashSet()], marked: false));
        Names("an ImmutableDictionary<String, Int32>", "List<Int32>", () => Stored(Provider.SqlServer, Keys.ToImmutableDictionary(key => key, key => key.Length).Values, marked: false));

        static void Names(string collection, string inItsPlace, Func<string> stored)
            => StringAssert.Matches(Refused(stored), new System.Text.RegularExpressions.Regex($"is compared with what {System.Text.RegularExpressions.Regex.Escape(collection)} holds.*Use a {System.Text.RegularExpressions.Regex.Escape(inItsPlace)} in its place"));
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
        StringAssert.Contains(Stored<ICollection<string>>(Provider.Npgsql, ImmutableHashSet.Create("a").ToBuilder(), marked: false), "ARRAY['a']::text[]");
        StringAssert.Contains(Stored<ICollection<string?>>(Provider.Npgsql, new string?[] { null }.ToFrozenSet(), marked: false), "ARRAY[NULL]::text[]");
        StringAssert.Contains(Stored(Provider.SqlServer, new[] { 50000, 7, 3 }.ToImmutableDictionary(key => key).Keys, marked: false), "[3,7,50000]");
        Refused(() => Stored<ICollection<string>>(Provider.Npgsql, Keys.ToFrozenSet(StringComparer.InvariantCulture), marked: false));
    }

    private sealed class ByItsText : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x == y;
        public int GetHashCode(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture).GetHashCode();
    }

    /// <summary>
    /// What is not known is refused, though it may have one order: the hash code of a type of the consumer's own, and what a comparer of their own makes of a number.
    /// </summary>
    [TestMethod]
    public void A_hash_code_nobody_here_knows_is_refused()
    {
        Refused(() => Stored<ICollection<int>>(Provider.Npgsql, new[] { 50000, 7, 3 }.ToImmutableHashSet(new ByItsText()), marked: false));
        Refused(() => Stored<ICollection<int>>(Provider.Npgsql, new[] { 50000, 7, 3 }.ToFrozenSet(new ByItsText()), marked: false));
        Refused(() => Stored<ICollection<int>>(Provider.Npgsql, new[] { 50000, 7, 3 }.ToImmutableHashSet(EqualityComparer<int>.Create((x, y) => x == y, new ByItsText().GetHashCode)), marked: false));
        Assert.IsNotNull(HashOrder.Of(new[] { new Number(50000), new Number(7) }.ToImmutableHashSet()));
    }

    private readonly record struct Number(int Value);

    /// <summary>What a set is named by where it is nested in a generic type, whose name has no backtick to cut it at (#778).</summary>
    [TestMethod]
    public void A_type_inside_a_generic_one_is_named_in_a_message()
    {
        var set = Pairs.ToImmutableDictionary().ToBuilder();
        var message = Refused(() => Stored<ImmutableDictionary<string, string>.Builder?>(Provider.Npgsql, set, marked: false, property => property.HasColumnType("jsonb"), where: x => x.C == x.C));
        StringAssert.Contains(message, "is an ImmutableDictionary<String, String>.Builder in C#");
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

    /// <summary>So it is where the model states one for the elements alone.</summary>
    [TestMethod]
    public void A_converter_the_model_states_for_the_elements_is_not_judged()
        => StringAssert.Contains(
            Stored<List<ImmutableHashSet<string>>>(Provider.SqlServer, [Keys.ToImmutableHashSet()], marked: false, map: holding => holding.PrimitiveCollection(x => x.C).ElementType().HasConversion(
                new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<ImmutableHashSet<string>, string>(v => string.Join(',', v.Order(StringComparer.Ordinal)), v => v.Split(',', StringSplitOptions.None).ToImmutableHashSet()))),
            "alpha,beta,delta,epsilon,gamma");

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
            ["TreeSet`1"] = "A SortedSet inside a SortedDictionary.", ["ReadOnlySet`1"] = "The set it is around is asked.",
            ["ImmutableSortedSet`1.Builder"] = "In the order of the values.", ["ImmutableSortedDictionary`2.Builder"] = "In the order of the keys.",
            // Npgsql writes any class into a jsonb, inside Sql.Unchecked alone. These are not refused there, which is #773's to decide.
            ["ReadOnlyDictionary`2"] = "What it is around decides (#773).",
            ["ConcurrentDictionary`2"] = "By hash codes: one order for texts under an ordinal comparer, and another in each process under a comparer of a culture or for a Uri (#773).",
            ["FrozenDictionary`2"] = "As a FrozenSet of its keys (#773).",
        };
        var found = new[] { typeof(HashSet<>), typeof(Dictionary<,>), typeof(SortedSet<>), typeof(ImmutableHashSet<>), typeof(FrozenSet<>), typeof(System.Collections.Concurrent.ConcurrentDictionary<,>), typeof(System.Collections.ObjectModel.ReadOnlySet<>) }
            .Select(type => type.Assembly).Distinct().SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type is { IsGenericTypeDefinition: true, IsInterface: false } && type.Namespace!.StartsWith("System.Collections", StringComparison.Ordinal)
                           && type.GetInterfaces().Any(one => one.IsGenericType && one.GetGenericTypeDefinition() is var of && (of == typeof(ISet<>) || of == typeof(IReadOnlySet<>) || of == typeof(IDictionary<,>) || of == typeof(IReadOnlyDictionary<,>))))
            .ToList();

        Assert.AreEqual(string.Join("\n", others.Keys.Order(StringComparer.Ordinal)), string.Join("\n", found.Where(type => !HashOrder.IsByHashCode(type)).Select(Name).Order(StringComparer.Ordinal)));
        CollectionAssert.AreEquivalent(new[] { "ImmutableHashSet`1", "ImmutableHashSet`1.Builder", "ImmutableDictionary`2", "ImmutableDictionary`2.Builder", "FrozenSet`1" }, found.Where(HashOrder.IsByHashCode).Select(Name).ToList());

        static string Name(Type type) => type.DeclaringType is { } outer ? $"{outer.Name}.{type.Name}" : type.Name;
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
