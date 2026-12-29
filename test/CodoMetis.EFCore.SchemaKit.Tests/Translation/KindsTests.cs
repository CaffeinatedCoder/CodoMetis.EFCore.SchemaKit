using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// Every lambda of <see cref="KindsFamily" /> that is taken is one the database takes, and is true of the
/// rows C# says (#623). SQLite compares and joins any two things without an error, so it shows without
/// a server what is answered otherwise; PostgreSQL has the word on what is no SQL at all.
/// </summary>
[TestClass]
public sealed partial class KindsTests
{
    // SQLite stores a decimal, a date and a time as text, so one beside another type of its kind is another text.
    [GeneratedRegex(@"x\.(?<Name>\w+)")]
    private static partial Regex Property();

    // PostgreSQL's cast, and a NaN or an infinity, which SQLite has no literal for.
    [GeneratedRegex("::|NaN|Infinity")]
    private static partial Regex NotForSqlite();

    // Its mapping writes a decimal as a text too, '5.0', beside whatever is no decimal.
    [GeneratedRegex(@"'\d+\.\d+'")]
    private static partial Regex DecimalAsText();

    private static bool IsBesideWhatSqliteStoresAsText(KindsFamily.Answer answer)
        => answer.ComparesReferences && Property().Matches(answer.Lambda).Select(match => match.Groups["Name"].Value).Distinct().ToList() is var names
           && ((names.Count > 1 && names.Exists(name => name is nameof(KindRow.Dec) or nameof(KindRow.Date) or nameof(KindRow.Day) or nameof(KindRow.At)))
               || (names is not [nameof(KindRow.Dec)] && DecimalAsText().IsMatch(answer.Sql)));

    private static void AssertRight(List<KindsFamily.Answer> answers)
    {
        Console.WriteLine($"{answers.Count} taken, {answers.Count(answer => answer.ComparesReferences)} under object");
        Assert.IsGreaterThan(1500, answers.Count, "Nearly everything is refused.");
        Assert.IsGreaterThan(800, answers.Count(answer => !answer.ComparesReferences && answer.InCSharp is not (null or "")), "Too few of them say something.");
        Assert.IsGreaterThan(100, answers.Count(answer => answer.ComparesReferences && answer.InCSharp is not (null or "")), "Too few of those under object say something.");

        // A text of two characters is no char, and beside one stored as its number it would be read as the number (#626).
        foreach (var refused in new[] { "x => (object)x.ChN == (object)\"65\"", "x => (object)\"65\" != (object)x.ChN" })
        {
            Assert.IsTrue(KindsFamily.Holds(refused), refused);
            Assert.IsFalse(answers.Exists(answer => answer.Lambda == refused), refused);
        }

        var wrong = answers.Where(answer => !answer.IsRight).ToList();
        Assert.IsEmpty(wrong, $"{wrong.Count} of {answers.Count}:\n" + string.Join("\n", wrong.Take(15)));
    }

    [TestMethod]
    public void What_is_taken_of_any_two_kinds_is_true_of_the_rows_CSharp_says_on_SQLite()
        => AssertRight([.. KindsFamily.Ask(KindsFamily.Options().UseSqlite("Data Source=:memory:").Options, sql => !NotForSqlite().IsMatch(sql))
            .Where(answer => !IsBesideWhatSqliteStoresAsText(answer))]);

    /// <summary>
    /// A comparison of which one side alone is an <c>object</c>, by the types C# gives the two, is refused outside the marker
    /// (#798), and nothing else of the family is refused there that is taken inside.
    /// </summary>
    [TestMethod]
    public void Of_the_family_what_the_marker_lifts_is_a_comparison_with_one_side_alone_cast_to_object()
    {
        var family = KindsFamily.InsideAndOutsideTheMarker();
        var lifted = family.Where(asked => asked.Inside is null && asked.Outside is not null).ToList();
        Assert.IsGreaterThan(90, lifted.Count);
        foreach (var asked in lifted) StringAssert.Contains(asked.Outside!, "casts one side alone to object", asked.Text);
        CollectionAssert.AreEquivalent(family.Where(asked => asked.Inside is null && OnOneSide(asked.Lambda.Body)).Select(asked => asked.Text).ToList(), lifted.Select(asked => asked.Text).ToList());

        // The family has no variable, so a side that is an object was cast.
        static bool OnOneSide(System.Linq.Expressions.Expression node)
            => node is System.Linq.Expressions.BinaryExpression { NodeType: System.Linq.Expressions.ExpressionType.Equal or System.Linq.Expressions.ExpressionType.NotEqual } comparison
               && (comparison.Left.Type == typeof(object)) != (comparison.Right.Type == typeof(object)) && !comparison.Left.Type.IsValueType && !comparison.Right.Type.IsValueType;
    }

    /// <summary>
    /// Which types a database keeps apart, each beside each under <c>object</c>: two of one kind are
    /// taken, and two of different kinds are refused, whatever SQLite would make of the pair.
    /// </summary>
    [TestMethod]
    public void Two_types_stand_beside_each_other_under_object_when_they_are_of_one_kind()
    {
        string[][] kinds =
        [
            [nameof(KindRow.Str), nameof(KindRow.Chr)], [nameof(KindRow.Int), nameof(KindRow.Short), nameof(KindRow.Long), nameof(KindRow.NUint), nameof(KindRow.Dec), nameof(KindRow.Dbl)], [nameof(KindRow.Bool)], [nameof(KindRow.Guid)],
            [nameof(KindRow.Date), nameof(KindRow.Day), nameof(KindRow.At)], [nameof(KindRow.Clock)], [nameof(KindRow.Span)],
        ];
        var row = Expression.Parameter(typeof(KindRow), "x");
        var names = kinds.SelectMany((kind, i) => kind.Select(name => (Name: name, Kind: i))).ToList();
        List<string> wrong = [];
        foreach (var (left, kind) in names)
        foreach (var (right, other) in names)
        foreach (var body in new[] { Expression.Equal(Boxed(left), Boxed(right)), Expression.Equal(Expression.Coalesce(Boxed(left), Boxed(right)), Boxed(left)) })
        {
            var refused = false;
            try
            {
                Predicate.Of(Expression.Lambda<Func<KindRow, bool>>(body, row), Shipped.Spelling);
            }
            catch (NotSupportedException)
            {
                refused = true;
            }

            if (refused != (kind != other)) wrong.Add($"{body} is {(refused ? "refused" : "taken")}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong.Take(20)));

        Expression Boxed(string name) => Expression.Convert(Expression.Property(row, name), typeof(object));
    }

    /// <summary>A property of any type a provider maps, for a text to stand beside.</summary>
    private sealed class Holding<T>
    {
        public T Value { get; set; } = default!;
    }

    /// <summary>
    /// A text under <c>object</c> beside a property of a type that is none (#636, decided by the maintainer on
    /// 2026-12-27): PostgreSQL reads <c>'A'</c> as the byte 65 and <c>'127.0.0.1'</c> as the address, and the
    /// condition was true of a row C# leaves out. Refused where it is written, compared either way round, as
    /// the fallback of a <c>??</c> in a condition and in a key, and behind one. A text is taken beside a text,
    /// beside an <c>object</c>, which says nothing, and beside SQL written by hand.
    /// </summary>
    [TestMethod]
    [DataRow(typeof(byte[]), true)]
    [DataRow(typeof(System.Net.IPAddress), true)]
    [DataRow(typeof(System.Net.NetworkInformation.PhysicalAddress), true)]
    [DataRow(typeof(int[]), true)]
    [DataRow(typeof(string[]), true)]
    [DataRow(typeof(IList<string>), true)]
    [DataRow(typeof(Dictionary<string, string>), true)]
    [DataRow(typeof(System.Collections.BitArray), true)]
    [DataRow(typeof(System.Numerics.BigInteger), true)]
    [DataRow(typeof(System.Numerics.BigInteger?), true)]
    [DataRow(typeof(NpgsqlTypes.NpgsqlRange<int>), true)]
    [DataRow(typeof(NpgsqlTypes.NpgsqlPoint?), true)]
    [DataRow(typeof(System.Text.Json.JsonDocument), true)]
    [DataRow(typeof(StoredTag), true)]
    [DataRow(typeof(string), false)]
    [DataRow(typeof(char), false)]
    [DataRow(typeof(object), false)]
    public void A_text_under_object_beside_a_type_that_is_no_text_is_refused_where_it_is_written(Type type, bool isRefused)
    {
        var x = Expression.Parameter(typeof(Holding<>).MakeGenericType(type), "x");
        var column = Expression.Convert(Expression.Property(x, "Value"), typeof(object));
        foreach (var value in new object[] { "A", 'A' })
        {
            var text = Expression.Constant(value, typeof(object));
            foreach (var body in new Expression[]
                     {
                         Expression.Equal(column, text), Expression.NotEqual(text, column), Expression.Equal(Expression.Coalesce(column, text), text), Expression.Equal(Expression.Coalesce(column, column), text),
                         Expression.Equal(Expression.Coalesce(column, Expression.Constant(null)), text), Expression.Coalesce(column, text),
                     })
            {
                var lambda = Expression.Lambda(body, x);
                var refused = RefusalOf(() => _ = UnboundLambda.Of(lambda, Shipped.Spelling, body.Type == typeof(bool)));
                Assert.AreEqual(isRefused, refused is not null, $"{lambda} over {type}: {refused}");
                if (isRefused) StringAssert.Contains(refused, "puts the text \"A\" beside a ", lambda.ToString());
            }
        }

        // A null is of every type, and SQL written by hand is the consumer's own word.
        Assert.IsNull(RefusalOf(() => _ = UnboundLambda.Of(Expression.Lambda(Expression.Equal(column, Expression.Constant(null)), x), Shipped.Spelling, isPredicate: true)));
        var byHand = Expression.Convert(Expression.Call(typeof(CodoMetis.EFCore.SchemaKit.Sql), nameof(CodoMetis.EFCore.SchemaKit.Sql.Raw), [typeof(string)], Expression.Constant("'A'")), typeof(object));
        Assert.IsNull(RefusalOf(() => _ = UnboundLambda.Of(Expression.Lambda(Expression.Equal(column, byHand), x), Shipped.Spelling, isPredicate: true)));

        static string? RefusalOf(Action asked)
        {
            try
            {
                asked();
                return null;
            }
            catch (NotSupportedException refused)
            {
                return refused.Message;
            }
        }
    }

    /// <summary>
    /// A <c>??</c> with a text among its operands is a text whatever C# makes of the whole, an interface or an
    /// <c>object</c>, and is taken as it was; and so is SQL written by hand, whatever its type says.
    /// </summary>
    [TestMethod]
    public void A_text_behind_an_interface_is_a_text()
    {
        (Expression<Func<KindRow, bool>> Lambda, string Bound)[] rows =
        [
            (x => ((IEnumerable<char>?)x.NStr ?? x.Str) == (IEnumerable<char>)"a", "coalesce({NStr}, {Str}) = 'a'"),
            (x => ((IComparable?)x.NStr ?? x.Str) == (IComparable)"a", "coalesce({NStr}, {Str}) = 'a'"),
            (x => ((object?)x.NStr ?? x.Bytes) == (object)"A", "coalesce({NStr}, {Bytes}) = 'A'"),
            (x => (object)CodoMetis.EFCore.SchemaKit.Sql.Raw<byte[]>("{Bytes}") == (object)"A", "({Bytes}) = 'A'"),
            (x => (object)(int)CodoMetis.EFCore.SchemaKit.Sql.Raw<char>("{Chr}") == (object)"A", "({Chr}) = 'A'"),
        ];
        foreach (var (lambda, bound) in rows) Assert.AreEqual(bound, LambdaTranslator.Predicate(lambda, Shipped.Spelling).Replace("\uFDD0", "").Replace("\uFDD1", ""), lambda.ToString());
    }

    [TestMethod]
    [TestCategory("Integration")]
    public void What_is_taken_of_any_two_kinds_is_true_of_the_rows_CSharp_says_on_PostgreSQL()
    {
        using var server = PostgresServer.Open();
        var name = $"sk_{Guid.NewGuid():N}";
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString();
            AssertRight(KindsFamily.Ask(KindsFamily.Options().UseNpgsql(connection).Options, _ => true));
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }
}
