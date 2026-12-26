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

    public sealed class Slot
    {
        public int Id { get; set; }
        public DateOnly On { get; set; }
        public DateOnly? Until { get; set; }
        public Price Price { get; set; }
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

    private static void Columns(EntityTypeBuilder<Slot> slots)
    {
        slots.Ignore(x => x.Doc);
        slots.Property(x => x.Price).HasConversion(v => v.Amount, v => new Price(v)).HasColumnType("decimal(9,2)");
    }

    private static readonly DateOnly Day = new(2026, 1, 2);

    [TestMethod]
    public void A_spelling_that_says_nothing_has_the_literal_of_the_mapping()
    {
        Assert.AreEqual("{On} = '2026-01-02'", Bound.Where<Slot>(x => x.On == Day, Columns));
        Assert.AreEqual("{Until} > '2026-01-02'", Bound.Where<Slot>(x => x.Until > Day, Columns));
    }

    /// <summary>It is asked for a column alone: a document holds the text the provider writes, which the literal has to be.</summary>
    [TestMethod]
    public void A_spelling_has_the_last_word_on_the_literal_beside_a_column_and_not_beside_a_member_of_a_document()
    {
        var spelling = new LastWord((_, storeType, literal) => $"CAST({literal} AS {storeType})");

        Assert.AreEqual("{On} = CAST('2026-01-02' AS date)", Bound.Where<Slot>(x => x.On == Day, Columns, spelling));
        Assert.AreEqual("{Until} > CAST('2026-01-02' AS date)", Bound.Where<Slot>(x => x.Until > Day, Columns, spelling));
        Assert.AreEqual("{Doc.On} = '2026-01-02'", Bound.Where<Slot>(x => x.Doc.On == Day, slots =>
        {
            slots.Ignore(x => x.Price);
            slots.ComplexProperty(x => x.Doc, doc => doc.ToJson());
        }, spelling));
    }

    /// <summary>The value is the one the column stores, and never a consumer's own type, which no spelling knows.</summary>
    [TestMethod]
    public void A_spelling_is_handed_the_value_the_column_stores_with_the_store_type_and_the_literal()
    {
        (Expression<Func<Slot, bool>> Condition, (object, string, string) Expected)[] rows =
        [
            (x => x.On == Day, (Day, "date", "'2026-01-02'")),
            (x => x.Until == Day, (Day, "date", "'2026-01-02'")),
            (x => x.Price == new Price(-5.5m), (-5.5m, "decimal(9,2)", "-5.5")),
        ];

        foreach (var (condition, expected) in rows)
        {
            List<(object, string, string)> asked = [];
            Bound.Where(condition, Columns, new LastWord((value, storeType, literal) =>
            {
                asked.Add((value, storeType, literal));
                return literal;
            }));

            Assert.AreEqual(expected, asked.Distinct().Single());
        }
    }

    /// <summary>A value the column cannot hold is refused when the model is built, in the spelling's words.</summary>
    [TestMethod]
    public void A_spelling_refuses_a_value_the_column_cannot_hold()
    {
        var spelling = new LastWord((value, storeType, _) => throw new NotSupportedException($"No {storeType} holds {value}."));

        Assert.AreEqual("No decimal(9,2) holds 7.", Assert.ThrowsExactly<NotSupportedException>(() => Bound.Where<Slot>(x => x.Price == new Price(7m), Columns, spelling)).Message);
    }
}
