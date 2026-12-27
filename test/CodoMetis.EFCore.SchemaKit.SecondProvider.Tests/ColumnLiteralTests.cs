using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// The literal the provider's mapping writes for a value compared with a column, as the spelling has
/// the last word on it (#665), through the public contract alone.
/// </summary>
[TestClass]
public sealed class ColumnLiteralTests
{
    public sealed class SlotDoc
    {
        public DateOnly On { get; set; }
    }

    public readonly record struct Price(decimal Amount);

    public enum Kind { Low, High = 7 }

    public readonly record struct Rank(Kind Value);

    /// <summary>With an own == with a text, which is written as the stored number.</summary>
    public readonly record struct Order(int Value)
    {
        public static bool operator ==(Order order, string text) => order.Value.ToString() == text;
        public static bool operator !=(Order order, string text) => !(order == text);
    }

    public sealed class Slot
    {
        public int Id { get; set; }
        public DateOnly On { get; set; }
        public DateOnly? Until { get; set; }
        public Price Price { get; set; }
        public Rank Rank { get; set; }
        public Order Order { get; set; }
        public bool Late { get; set; }
        public bool? Lost { get; set; }
        public string? Label { get; set; }
        public string? Other { get; set; }
        public string Tag { get; set; } = "";
        public SlotDoc Doc { get; set; } = new();
    }

    /// <summary>The probe's spelling with a word on the mapping's literals.</summary>
    private sealed class LastWord(Func<object, string, string, string> write) : SqlSpelling("SQL Server")
    {
        private static ProbeSqlServerSpelling Inner => ProbeSqlServerSpelling.Instance;

        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => Inner.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => Inner.Members;
        public override IReadOnlySet<Type> LiteralTypes => Inner.LiteralTypes;
        public override string Literal(object value) => Inner.Literal(value);
        public override string ColumnLiteral(object value, string storeType, string literal) => write(value, storeType, literal);
        public override string ConcatenationOperand(SpelledOperand operand) => Inner.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => Inner.Concatenation(left, right);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => Inner.Coalesce(operands);
        public override string Condition(string value, bool negated) => Inner.Condition(value, negated);
        public override string UnlessTrue(string comparison) => Inner.UnlessTrue(comparison);
    }

    private static void WithoutTheDocument(EntityTypeBuilder<Slot> slots)
    {
        Columns(slots);
        slots.Ignore(x => x.Doc);
    }

    private static void Columns(EntityTypeBuilder<Slot> slots)
    {
        slots.Property(x => x.Price).HasConversion(v => v.Amount, v => new Price(v)).HasColumnType("decimal(9,2)");
        slots.Property(x => x.Rank).HasConversion(v => v.Value, v => new Rank(v));
        slots.Property(x => x.Order).HasConversion(v => v.Value, v => new Order(v));
        slots.Property(x => x.Late).HasConversion(v => v ? 1 : -1, v => v == 1);
        slots.Property(x => x.Lost).HasConversion<int>();
        slots.Property(x => x.Label).HasColumnType("varchar(20)");
        slots.Property(x => x.Other).HasColumnType("VARCHAR(20)");
        slots.Property(x => x.Tag).HasColumnType("varchar(50)");
    }

    private static readonly DateOnly Day = new(2026, 1, 2);

    [TestMethod]
    public void A_spelling_that_says_nothing_has_the_literal_of_the_mapping()
    {
        Assert.AreEqual("{On} = '2026-01-02'", Bound.Where<Slot>(x => x.On == Day, WithoutTheDocument));
        Assert.AreEqual("{Until} > '2026-01-02'", Bound.Where<Slot>(x => x.Until > Day, WithoutTheDocument));
    }

    /// <summary>It is asked for a column alone: a document holds the text the provider writes, which the literal has to be.</summary>
    [TestMethod]
    public void A_spelling_has_the_last_word_on_the_literal_beside_a_column_and_not_beside_a_member_of_a_document()
    {
        var spelling = new LastWord((_, storeType, literal) => $"CAST({literal} AS {storeType})");

        Assert.AreEqual("{On} = CAST('2026-01-02' AS date)", Bound.Where<Slot>(x => x.On == Day, WithoutTheDocument, spelling));
        Assert.AreEqual("{Until} > CAST('2026-01-02' AS date)", Bound.Where<Slot>(x => x.Until > Day, WithoutTheDocument, spelling));
        Assert.AreEqual("{Doc.On} = '2026-01-02'", Bound.Where<Slot>(x => x.Doc.On == Day, slots =>
        {
            Columns(slots);
            slots.ComplexProperty(x => x.Doc, doc => doc.ToJson());
        }, spelling));
    }

    /// <summary>A stored flag by itself is a value beside a column too, and is written as its comparison with true or false is.</summary>
    [TestMethod]
    public void A_spelling_has_the_last_word_on_a_flag_by_itself()
    {
        var spelling = new LastWord((_, _, literal) => $"<{literal}>");

        Assert.AreEqual("{Late} = <1>", Bound.Where<Slot>(x => x.Late, WithoutTheDocument, spelling));
        Assert.AreEqual("{Late} = <1>", Bound.Where<Slot>(x => x.Late == true, WithoutTheDocument, spelling));
        Assert.AreEqual("{Late} = <-1>", Bound.Where<Slot>(x => !x.Late, WithoutTheDocument, spelling));
        Assert.AreEqual("({Lost} <> <1> OR {Lost} IS NULL)", Bound.Where<Slot>(x => !x.Lost!.Value, WithoutTheDocument, spelling));
    }

    /// <summary>The value is the one the column stores: of a value object what its converter writes, and of its member too.</summary>
    [TestMethod]
    public void A_spelling_is_handed_the_value_the_column_stores_with_the_store_type_and_the_literal()
    {
        (Expression<Func<Slot, bool>> Condition, (object, string, string) Expected)[] rows =
        [
            (x => x.On == Day, (Day, "date", "'2026-01-02'")),
            (x => x.Until == Day, (Day, "date", "'2026-01-02'")),
            (x => x.Price == new Price(-5.5m), (-5.5m, "decimal(9,2)", "-5.5")),
            (x => x.Rank == new Rank(Kind.High), (7, "int", "7")),
            (x => x.Rank.Value == Kind.High, (7, "int", "7")),
            (x => x.Order == "5", (5, "int", "5")),
            (x => x.Late, (1, "int", "1")),
            (x => x.Order.Value == 5, (5, "int", "5")),
            (x => 5 < x.Order.Value, (5, "int", "5")),
        ];

        foreach (var (condition, expected) in rows)
        {
            List<(object, string, string)> asked = [];
            Bound.Where(condition, WithoutTheDocument, new LastWord((value, storeType, literal) =>
            {
                asked.Add((value, storeType, literal));
                return literal;
            }));

            Assert.AreEqual(expected, asked.Distinct().Single());
        }
    }

    /// <summary>A value the column cannot hold is refused when the model is built, in the spelling's words behind the property's name.</summary>
    [TestMethod]
    public void A_spelling_refuses_a_value_the_column_cannot_hold()
    {
        var spelling = new LastWord((value, storeType, _) => throw new NotSupportedException($"No {storeType} holds {value}."));

        Assert.AreEqual("A value compared with 'Price' on Slot cannot be written as that column stores it: No decimal(9,2) holds 7.", Assert.ThrowsExactly<NotSupportedException>(() => Bound.Where<Slot>(x => x.Price == new Price(7m), WithoutTheDocument, spelling)).Message);
    }

    /// <summary>
    /// What the spelling wrote itself is handed to it too (#690): the value beside the member a converter stores, and in and
    /// beside a <c>??</c> whose columns have one store type. One that says nothing keeps what it wrote.
    /// </summary>
    [TestMethod]
    public void A_spelling_has_the_last_word_on_its_own_literal_beside_a_member_and_beside_a_fallback()
    {
        var spelling = new LastWord((value, storeType, literal) => $"<{value} {storeType} {literal}>");
        (Expression<Func<Slot, bool>> Condition, string Said, string Nothing)[] rows =
        [
            (x => x.Order.Value == 5, "{Order.Value} = <5 int 5>", "{Order.Value} = 5"),
            (x => 5 < x.Order.Value, "<5 int 5> < {Order.Value}", "5 < {Order.Value}"),
            (x => (x.Label ?? "a") == "b", "COALESCE({Label}, <a varchar(20) N'a'>) = <b varchar(20) N'b'>", "COALESCE({Label}, N'a') = N'b'"),
            (x => (x.Label ?? x.Other ?? "a") == "b", "COALESCE({Label}, {Other}, <a varchar(20) N'a'>) = <b varchar(20) N'b'>", "COALESCE({Label}, {Other}, N'a') = N'b'"),
        ];

        foreach (var (condition, said, nothing) in rows)
        {
            Assert.AreEqual(said, Bound.Where(condition, WithoutTheDocument, spelling));
            Assert.AreEqual(nothing, Bound.Where(condition, WithoutTheDocument));
        }
    }

    /// <summary>No column says the type of an argument, of what a function makes, or of a ?? over two types, and it is not asked.</summary>
    [TestMethod]
    public void A_spelling_is_not_asked_where_no_one_column_says_a_type()
    {
        var spelling = new LastWord((_, _, literal) => $"<{literal}>");

        Assert.AreEqual("LOWER({Label}) = N'a'", Bound.Where<Slot>(x => x.Label!.ToLower() == "a", WithoutTheDocument, spelling));
        Assert.AreEqual("COALESCE({Label}, {Tag}) = N'b'", Bound.Where<Slot>(x => (x.Label ?? x.Tag) == "b", WithoutTheDocument, spelling));
        Assert.AreEqual("COALESCE({Label}, {Other}, {Tag}) = N'b'", Bound.Where<Slot>(x => (x.Label ?? x.Other ?? x.Tag) == "b", WithoutTheDocument, spelling));
    }

    /// <summary>A refusal of a fallback names the property whose column it stands beside.</summary>
    [TestMethod]
    public void A_refused_fallback_names_its_property()
    {
        var spelling = new LastWord((value, storeType, literal) => value is "a" ? throw new NotSupportedException($"No {storeType} holds {value}.") : literal);

        Assert.AreEqual("A value compared with 'Label' on Slot cannot be written as that column stores it: No varchar(20) holds a.", Assert.ThrowsExactly<NotSupportedException>(() => Bound.Where<Slot>(x => (x.Label ?? "a") == "b", WithoutTheDocument, spelling)).Message);
    }
}
