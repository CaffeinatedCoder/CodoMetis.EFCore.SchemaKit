using System.Reflection;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;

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

    public sealed class Slot
    {
        public int Id { get; set; }
        public DateOnly On { get; set; }
        public DateOnly? Until { get; set; }
        public SlotDoc Doc { get; set; } = new();
    }

    /// <summary>The probe's spelling with a word on the mapping's literals.</summary>
    private sealed class LastWord() : SqlSpelling("SQL Server")
    {
        private static ProbeSqlServerSpelling Inner => ProbeSqlServerSpelling.Instance;

        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => Inner.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => Inner.Members;
        public override IReadOnlySet<Type> LiteralTypes => Inner.LiteralTypes;
        public override string Literal(object value) => Inner.Literal(value);
        public override string ColumnLiteral(string literal) => $"CAST({literal} AS date)";
        public override string ConcatenationOperand(SpelledOperand operand) => Inner.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => Inner.Concatenation(left, right);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => Inner.Coalesce(operands);
        public override string Condition(string value, bool negated) => Inner.Condition(value, negated);
        public override string UnlessTrue(string comparison) => Inner.UnlessTrue(comparison);
    }

    private static readonly DateOnly Day = new(2026, 1, 2);

    [TestMethod]
    public void A_spelling_that_says_nothing_has_the_literal_of_the_mapping()
    {
        Assert.AreEqual("{On} = '2026-01-02'", Bound.Where<Slot>(x => x.On == Day, slots => slots.Ignore(x => x.Doc)));
        Assert.AreEqual("{Until} > '2026-01-02'", Bound.Where<Slot>(x => x.Until > Day, slots => slots.Ignore(x => x.Doc)));
    }

    /// <summary>It is asked for a column alone: a document holds the text the provider writes, which the literal has to be.</summary>
    [TestMethod]
    public void A_spelling_has_the_last_word_on_the_literal_beside_a_column_and_not_beside_a_member_of_a_document()
    {
        var spelling = new LastWord();

        Assert.AreEqual("{On} = CAST('2026-01-02' AS date)", Bound.Where<Slot>(x => x.On == Day, slots => slots.Ignore(x => x.Doc), spelling));
        Assert.AreEqual("{Until} > CAST('2026-01-02' AS date)", Bound.Where<Slot>(x => x.Until > Day, slots => slots.Ignore(x => x.Doc), spelling));
        Assert.AreEqual("{Doc.On} = '2026-01-02'", Bound.Where<Slot>(x => x.Doc.On == Day, slots => slots.ComplexProperty(x => x.Doc, doc => doc.ToJson()), spelling));
    }
}
