using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Marked = CodoMetis.EFCore.SchemaKit.Sql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// A cast to an interface around what a lambda reads from the entity, and one to <c>object</c> by hand in a concatenation, are refused where the
/// lambda is written and taken inside <c>Sql.Unchecked</c> (#763).
/// </summary>
[TestClass]
public sealed class CastTests
{
    public interface IArchivable
    {
        string Tag { get; }
        int? Rank { get; }
    }

    public class Volume : IArchivable
    {
        public int Id { get; set; }
        public string Tag { get; set; } = "";
        public string? Note { get; set; }
        public int? Rank { get; set; }
        public double? Ratio { get; set; }
        public DayOfWeek Day { get; set; }
        public List<int> Pages { get; set; } = [];
        public string[] Words { get; set; } = [];
        public byte[] Hash { get; set; } = [];
    }

    public sealed class Atlas : Volume
    {
        public int Scale { get; set; }
    }

    private static readonly SqlSpelling[] Spellings = [PgSchema.Spelling, SqlServerSchema.Spelling];

    private static string Taken(LambdaExpression lambda, SqlSpelling spelling)
        => lambda is Expression<Func<Volume, bool>> condition ? Predicate.Of(condition, spelling).Template.ToString() : KeyTarget.Of(lambda, spelling).ToString();

    private static LambdaExpression Condition(Expression<Func<Volume, bool>> condition) => condition;
    private static LambdaExpression Key<T>(Expression<Func<Volume, T>> key) => key;

    private static readonly List<int> Lines = [1];

    /// <summary>
    /// Every place one stands, and each kind of type: an interface nothing has a query for, the five of a collection and <c>Enum</c>, which have one,
    /// and <c>ValueType</c>. The null test and the joined text compare no references and are refused with the rest.
    /// </summary>
    [TestMethod]
    public void A_cast_to_an_interface_is_refused_wherever_it_stands_and_taken_in_the_marker()
    {
        LambdaExpression[] lambdas =
        [
            Condition(x => (IComparable)x.Id == (IComparable)5), Condition(x => (IComparable)x.Tag != (IComparable)x.Note!), Condition(x => (IFormattable)(ISpanFormattable)x.Id == null), Condition(x => (object)(IComparable)x.Id == (object)5),
            Condition(x => (ValueType)x.Id == (ValueType)5), Condition(x => ((IComparable?)x.Rank ?? 5) == (IComparable)5), Condition(x => ((IComparable?)x.Ratio ?? 0.1) == (IComparable)0.1), Condition(x => (IComparable?)x.Rank != null),
            Condition(x => x.Tag + (IComparable)x.Id == "a5"), Condition(x => x.Id > 1 && !((IComparable)x.Tag == null)), Condition(x => (IComparable)Marked.Unchecked(x.Id) == (IComparable)5),
            Condition(x => (IEnumerable<int>)x.Pages == Lines), Condition(x => (ICollection<int>)x.Pages == null), Condition(x => (IList<string>)x.Words == null), Condition(x => (IReadOnlyCollection<byte>)x.Hash == null), Condition(x => (IReadOnlyList<int>)x.Pages == null),
            Condition(x => ((Enum?)(DayOfWeek?)x.Day ?? x.Day) == null),
            Key(x => (IComparable)x.Id), Key(x => (ValueType)x.Id), Key(x => (Enum)x.Day), Key(x => (IEnumerable<char>)x.Tag), Key(x => (IComparable?)x.Rank ?? 5), Key(x => x.Tag + (IComparable)x.Id),
        ];

        foreach (var lambda in lambdas)
        foreach (var spelling in Spellings)
        {
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Taken(lambda, spelling), lambda.ToString()).Message, "Two values under such a cast are two references to C#", lambda.ToString());
            Assert.IsNotNull(Taken(lambda.InMarker(), spelling), lambda.ToString());
        }
    }

    /// <summary>A tree built by hand may hold one node inside the marker and beside it, and the one beside it is refused.</summary>
    [TestMethod]
    public void One_node_inside_the_marker_and_beside_it_is_refused_for_the_one_beside_it()
    {
        var x = Expression.Parameter(typeof(Volume), "x");
        // Around SQL written by hand, since a member inside is a node of its own already.
        var cast = Expression.Convert(Expression.Call(typeof(Marked), nameof(Marked.Raw), [typeof(int)], Expression.Constant("{Id}")), typeof(IComparable));
        var test = Expression.Equal(cast, Expression.Constant(null, typeof(IComparable)));
        var marked = Expression.Equal(Expression.Call(typeof(Marked), nameof(Marked.Unchecked), [typeof(IComparable)], cast), Expression.Constant(null, typeof(IComparable)));
        foreach (var both in new[] { Expression.AndAlso(marked, test), Expression.AndAlso(test, marked) })
            Assert.ThrowsExactly<NotSupportedException>(() => Taken(Expression.Lambda<Func<Volume, bool>>(both, x), PgSchema.Spelling));
        Assert.IsNotNull(Taken(Expression.Lambda<Func<Volume, bool>>(marked, x), PgSchema.Spelling));
    }

    /// <summary>What a consumer gets by either way out is one declaration, and the one a former version stored, which left the cast out.</summary>
    [TestMethod]
    public void Without_the_cast_and_in_the_marker_it_is_one_text()
    {
        (LambdaExpression Cast, LambdaExpression Without, string Text)[] rows =
        [
            (Condition(x => (IComparable)x.Id == (IComparable)5), Condition(x => x.Id == 5), "{Id} = 5"),
            (Condition(x => (IComparable?)x.Rank != null), Condition(x => x.Rank != null), "{Rank} IS NOT NULL"),
            (Condition(x => ((IComparable?)x.Note ?? x.Tag) == (IComparable)"a"), Condition(x => (x.Note ?? x.Tag) == "a"), "coalesce({Note}, {Tag}) = 'a'"),
            (Condition(x => x.Tag + (object?)x.Note == "ab"), Condition(x => x.Tag + x.Note == "ab"), "({Tag} || coalesce({Note}, '')) = 'ab'"),
            (Condition(x => (object)(x.Tag + x.Note) + "a" == "ab"), Condition(x => x.Tag + x.Note + "a" == "ab"), "(({Tag} || coalesce({Note}, '')) || 'a') = 'ab'"),
        ];

        foreach (var (cast, without, text) in rows)
        {
            Assert.AreEqual(text, Bound(cast.InMarker()), cast.ToString());
            Assert.AreEqual(text, Bound(without), without.ToString());
        }

        static string Bound(LambdaExpression condition) => LambdaTranslator.Predicate(condition, PgSchema.Spelling);
    }

    /// <summary>A cast to <c>object</c> of a class, of an operand and of two joined as one. Of a value it is the tree the compiler writes by itself.</summary>
    [TestMethod]
    public void A_cast_to_object_by_hand_is_refused_in_a_concatenation_alone()
    {
        LambdaExpression[] refused =
        [
            Key(x => (object)x.Tag + "1"), Key(x => x.Tag + (object?)x.Note), Key(x => (object)(x.Tag + x.Note) + "1"), Key(x => x.Tag + (object)(x.Tag + (x.Note + "a"))), Key(x => x.Tag + (object)x.Words), Key(x => x.Tag + (object)(x.Note ?? x.Tag)),
            Key(x => (x.Tag + (object?)x.Note).Length), Key(x => x.Note ?? x.Tag + (object?)x.Note), Condition(x => x.Tag + (object?)x.Note == "ab"), Key(x => (object)Marked.Unchecked(x.Tag) + "1"), Key(x => x.Tag + (object)(object)x.Id), Key(x => x.Tag + (object)(string)x.Tag), Key(x => x.Tag.Replace("a", x.Tag + (object)x.Tag)),
        ];
        LambdaExpression[] taken =
        [
            Key(x => x.Tag + (object)x.Id), Key(x => x.Tag + x.Id), Key(x => x.Tag + (object)"a"), Key(x => x.Tag + x.Words), Key(x => (object)x.Tag), Key(x => (object?)x.Note ?? x.Tag), Key(x => (object)(x.Tag + x.Note)),
            Condition(x => (object)x.Id == (object)5), Condition(x => (object?)x.Note == null), Condition(x => (object)(x.Tag + x.Note) == (object)"ab"), Key(x => x.Tag + ((object?)x.Note ?? x.Tag)), Key(x => Marked.Unchecked((object)x.Tag) + "1"),
        ];

        foreach (var spelling in Spellings)
        {
            foreach (var lambda in refused)
            {
                StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Taken(lambda, spelling), lambda.ToString()).Message, "converts what a + joins to object. ", lambda.ToString());
                Assert.IsNotNull(Taken(lambda.InMarker(), spelling), lambda.ToString());
            }

            foreach (var lambda in taken) Assert.IsNotNull(Taken(lambda, spelling), lambda.ToString());
        }
    }

    public abstract class Entity<TKey>
    {
        public TKey Id { get; set; } = default!;
        public TKey? Parent { get; set; }
        public TKey Field = default!;
        public List<TKey> Many { get; set; } = [];
        public string Code { get; set; } = "";
    }

    public sealed class Keyed<TKey> : Entity<TKey>;

    private static LambdaExpression[] Joined<T, TKey>() where T : Entity<TKey> => [.. OfAny<T, TKey>(), .. Plain<T, TKey>()];
    private static LambdaExpression[] Constrained<T, TKey>() where T : Entity<TKey> where TKey : notnull, IEquatable<TKey> => [Of<T>(x => x.Code + x.Id), Of<T>(x => x.Id + "-" + x.Code)];
    private static LambdaExpression[] OfAClass<T, TKey>() where T : Entity<TKey> where TKey : class => [Of<T>(x => x.Code + x.Id), Of<T>(x => x.Code + (object)x.Id)];
    private static LambdaExpression[] OfAny<T, TKey>() where T : Entity<TKey> => [Of<T>(x => x.Code + (x.Parent ?? x.Id)), Of<T>(x => x.Code + Marked.Raw<TKey>("{Id}")), Of<T>(x => x.Code + Marked.Unchecked(x.Id)), .. ToItself<T, TKey>()];
    private static LambdaExpression[] ToItself<T, TKey>() where T : Entity<TKey> => [Of<T>(x => x.Code + (TKey)x.Parent!), Of<T>(x => (TKey?)x.Id + x.Code), Of<T>(x => x.Code + (x.Parent ?? (TKey)x.Id)), Of<T>(x => x.Code + (TKey)(x.Parent ?? x.Id)!)];
    private static LambdaExpression WithAFallback<T, TKey>(TKey fallback) where T : Entity<TKey> => Of<T>(x => x.Code + (x.Id ?? fallback));
    private static LambdaExpression OfAnElement<T, TKey>() where T : Entity<TKey> => Of<T>(x => x.Code + x.Many[0]);
    private static LambdaExpression[] Plain<T, TKey>() where T : Entity<TKey> => [Of<T>(x => x.Code + x.Id), Of<T>(x => x.Id + "-" + x.Code), Of<T>(x => x.Code + x.Field)];
    private static LambdaExpression Of<T>(Expression<Func<T, string>> key) => key;

    /// <summary>
    /// The compiler writes a conversion to <c>object</c> around what is declared as a type parameter, for a class as for a value, and the tree does not
    /// say who wrote it. So it is taken, by hand too, and configuration code written once for several types of keys works for a text.
    /// </summary>
    [TestMethod]
    public void What_is_declared_as_a_type_parameter_is_joined_without_a_cast_by_hand()
    {
        var joined = Joined<Keyed<string>, string>();
        Assert.IsTrue(joined.All(one => one.ToString().Contains(", Object)", StringComparison.Ordinal)), "The premise: the compiler converts each.");
        LambdaExpression[] byHand = [Of<Keyed<string>>(x => x.Code + (object)x.Id), Of<Keyed<string>>(x => x.Code + (object)Marked.Raw<string>("{Id}"))];
        LambdaExpression[] taken =
        [
            .. joined, .. Joined<Keyed<byte[]>, byte[]>(), .. Joined<Keyed<Uri>, Uri>(), .. Plain<Keyed<int>, int>(), .. Constrained<Keyed<string>, string>(), .. OfAClass<Keyed<string>, string>(), .. byHand, WithAFallback<Keyed<string>, string>("a"),
        ];
        foreach (var spelling in Spellings)
        foreach (var lambda in taken)
            Assert.IsNotNull(KeyTarget.Of(lambda, spelling).ToString(), lambda.ToString());

        Assert.AreEqual("({Code} || coalesce({Id}, ''))", LambdaTranslator.Expression(Plain<Keyed<string>, string>()[0], PgSchema.Spelling));
        // A cast to the type parameter itself does nothing, and nobody cast to object there.
        CollectionAssert.AreEqual(
            new[] { "({Code} || coalesce({Parent}, ''))", "(coalesce({Id}, '') || {Code})", "({Code} || coalesce(coalesce({Parent}, {Id}), ''))", "({Code} || coalesce(coalesce({Parent}, {Id}), ''))" },
            ToItself<Keyed<string>, string>().Select(one => LambdaTranslator.Expression(one, PgSchema.Spelling)).ToArray());
        Assert.AreEqual("({Code} || coalesce({Parent}, '')) = 'a1'", LambdaTranslator.Predicate(JoinsItself<Keyed<string>, string>(), PgSchema.Spelling));
        Assert.AreEqual("({Code} || coalesce({Id}, '')) = 'a1'", LambdaTranslator.Predicate(Joins<Keyed<string>, string>(), PgSchema.Spelling));

        // What is a class beside one, and a member of such an entity that is none, is as anywhere else.
        foreach (var lambda in new[] { Of<Keyed<string>>(x => x.Code + (object)(x.Parent ?? x.Code)), Of<Keyed<string>>(x => x.Id + (object)x.Code), Of<Keyed<string>>(x => (object)(x.Code + x.Id) + "a"), Of<Keyed<string>>(x => x.Code + (object)x.Code.ToLower()) })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => KeyTarget.Of(lambda, PgSchema.Spelling), lambda.ToString()).Message, "converts what a + joins to object. ");

        // An element has no translation, and no cast to take off.
        StringAssert.DoesNotMatch(Assert.ThrowsExactly<NotSupportedException>(() => KeyTarget.Of(OfAnElement<Keyed<string>, string>(), PgSchema.Spelling)).Message, new("Take the cast off"));

        static Expression<Func<T, bool>> Joins<T, TKey>() where T : Entity<TKey> => x => x.Code + x.Id == "a1";
        static Expression<Func<T, bool>> JoinsItself<T, TKey>() where T : Entity<TKey> => x => x.Code + (TKey)x.Parent! == "a1";
    }

    /// <summary>Both checks refuse these, and the one that knows the conversion says it.</summary>
    [TestMethod]
    public void A_conversion_refused_for_itself_keeps_its_words()
    {
        foreach (var lambda in new[] { Condition(x => (Enum)x.Day == (Enum)DayOfWeek.Monday), Condition(x => (IComparable)(int)x.Ratio! == (IComparable)5), Key(x => (IComparable)(int)x.Ratio!), Key(x => x.Tag + (IComparable)(int)x.Ratio!) })
            Assert.DoesNotContain("Take the cast off", Assert.ThrowsExactly<NotSupportedException>(() => Taken(lambda, PgSchema.Spelling), lambda.ToString()).Message, lambda.ToString());

        // The marker does not take a comparison under Enum either.
        Assert.ThrowsExactly<NotSupportedException>(() => Taken(Condition(x => Marked.Unchecked((Enum)x.Day == (Enum)DayOfWeek.Monday)), PgSchema.Spelling));
    }

    /// <summary>
    /// None of these is a cast of what is read: a lambda over an interface (#316), a step to a derived type (#85), a value C# has cast already, and one
    /// beside a reference that is an interface to C#, which has no conversion in its tree.
    /// </summary>
    [TestMethod]
    public void What_is_no_cast_of_the_entity_is_taken()
    {
        IComparable held = 5;
        IComparable text = "a";
        foreach (var spelling in Spellings)
        {
            Assert.IsNotNull(Predicate.Of<IArchivable>(x => x.Tag == "a" && x.Rank != null, spelling));
#pragma warning disable CS0252, CS0253 // References are what C# compares there, and what the row is about.
            LambdaExpression[] taken =
            [
                Condition(x => ((Atlas)x).Scale == 5), Condition(x => (x as Atlas)!.Scale == 5), Condition(x => (object)x.Id == held), Condition(x => x.Tag == text), Condition(x => (x.Note ?? text) == null), Key(x => x.Rank ?? held), Key(x => x.Tag + (IComparable)5),
            ];
#pragma warning restore CS0252, CS0253
            foreach (var lambda in taken) Assert.IsNotNull(Taken(lambda, spelling), lambda.ToString());
        }

        // A member of the interface itself has no translation, in the marker as little.
        foreach (var lambda in new[] { Condition(x => ((IArchivable)x).Tag == "a"), Condition(x => ((IComparable)x.Id).CompareTo(5) == 0) })
        foreach (var one in new[] { lambda, lambda.InMarker() })
            Assert.DoesNotContain("Take the cast off", Assert.ThrowsExactly<NotSupportedException>(() => Taken(one, PgSchema.Spelling), one.ToString()).Message);
    }
}
