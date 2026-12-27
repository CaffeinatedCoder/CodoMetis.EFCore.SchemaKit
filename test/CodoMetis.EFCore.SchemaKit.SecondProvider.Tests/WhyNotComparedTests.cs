using System.Reflection;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>Two columns the provider's spelling says are not compared as C# compares them (#731), through the public contract alone.</summary>
[TestClass]
public sealed class WhyNotComparedTests
{
    public sealed class SpanDoc
    {
        public DateTime In { get; set; }
    }

    public sealed class Span
    {
        public int Id { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public DateTime? Until { get; set; }
        public DateTime? Next { get; set; }
        public SpanDoc Doc { get; set; } = new();
    }

    /// <summary>The probe's spelling, which is told of every two operands and answers by <paramref name="why" />.</summary>
    private sealed class Judge(Func<SpelledOperand, SpelledOperand, string?> why) : SqlSpelling("SQL Server")
    {
        private static ProbeSqlServerSpelling Inner => ProbeSqlServerSpelling.Instance;

        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => Inner.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => Inner.Members;
        public override IReadOnlySet<Type> LiteralTypes => Inner.LiteralTypes;
        public override string Literal(object value) => Inner.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => Inner.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => Inner.Concatenation(left, right);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => Inner.Coalesce(operands);
        public override string Condition(string value, bool negated) => Inner.Condition(value, negated);
        public override string UnlessTrue(string comparison) => Inner.UnlessTrue(comparison);
        public override string? WhyNotCompared(SpelledOperand left, SpelledOperand right) => why(left, right);
    }

    private static void Columns(EntityTypeBuilder<Span> spans)
    {
        spans.Property(x => x.To).HasColumnType("datetime");
        spans.ComplexProperty(x => x.Doc, doc => doc.ToJson());
    }

    private static readonly DateTime Day = new(2026, 1, 2);

    /// <summary>A spelling that never heard of the question refuses nothing.</summary>
    [TestMethod]
    public void A_spelling_that_says_nothing_compares_any_two_columns()
        => Assert.AreEqual("{From} > {To}", Bound.Where<Span>(x => x.From > x.To, Columns));

    /// <summary>
    /// It is asked for each two that both read the entity, with what each is stored as: the sides of a
    /// comparison, and every two operands of a <c>??</c>. Not for a value or a null test.
    /// </summary>
    [TestMethod]
    public void It_is_asked_of_each_two_columns_and_of_no_value()
    {
        List<string> asked = [];
        var judge = new Judge((left, right) =>
        {
            asked.Add($"{left.Sql} {left.StoreType ?? "member of " + left.MemberStoreType} | {right.Sql} {right.StoreType ?? "member of " + right.MemberStoreType}");
            return null;
        });

        Bound.Where<Span>(x => x.From > x.To, Columns, judge);
        CollectionAssert.AreEqual(new[] { "{From} datetime2 | {To} datetime" }, asked.Distinct().ToList());

        asked.Clear();
        Bound.Where<Span>(x => (x.Until ?? x.Next ?? x.To) == Day, Columns, judge);
        CollectionAssert.AreEqual(new[] { "{Until} datetime2 | {Next} datetime2", "{Until} datetime2 | {To} datetime", "{Next} datetime2 | {To} datetime" }, asked.Distinct().ToList());

        asked.Clear();
        Bound.Where<Span>(x => x.Doc.In < x.From, Columns, judge);
        CollectionAssert.AreEqual(new[] { "{Doc.In} member of datetime2 | {From} datetime2" }, asked.Distinct().ToList());

        asked.Clear();
        Bound.Where<Span>(x => x.From > Day && x.Until != null && x.Id == 5, Columns, judge);
        Assert.IsEmpty(asked);
    }

    /// <summary>What it answers is the end of the refusal, behind the lambda.</summary>
    [TestMethod]
    public void Its_answer_is_the_reason_of_the_refusal()
    {
        var refused = Assert.ThrowsExactly<NotSupportedException>(() => Bound.Where<Span>(
            x => x.From > x.To, Columns, new Judge((left, right) => left.StoreType == right.StoreType ? null : $"{left.Sql} is a {left.StoreType}. Say otherwise.")));
        Assert.AreEqual("'(x.From > x.To)' puts two columns beside each other that the database does not compare as C# does. {From} is a datetime2. Say otherwise.", refused.Message);
    }
}
