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
        public int? Count { get; set; }
        public long Total { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public DateTime? Until { get; set; }
        public DateTime? Next { get; set; }
        public SpanDoc Doc { get; set; } = new();
    }

    /// <summary>The probe's spelling, which is told of every two operands and answers by <paramref name="why" />.</summary>
    private sealed class Judge(Func<SpelledOperand, SpelledOperand, IReadOnlyList<SpelledOperand>, string?> why) : SqlSpelling("SQL Server")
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
        public override string? WhyNotCompared(SpelledOperand left, SpelledOperand right, IReadOnlyList<SpelledOperand> others) => why(left, right, others);
    }

    private static void Columns(EntityTypeBuilder<Span> spans)
    {
        spans.Property(x => x.To).HasColumnType("datetime");
        spans.ComplexProperty(x => x.Doc, doc => doc.ToJson());
    }

    private static readonly DateTime Day = new(2026, 1, 2);

    /// <summary>A spelling that never heard of the question refuses nothing: the probes' two write what they wrote, and what the member says by itself is null.</summary>
    [TestMethod]
    public void A_spelling_that_says_nothing_compares_any_two_columns()
    {
        Assert.AreEqual("{From} > {To}", Bound.Where<Span>(x => x.From > x.To, Columns));
        Assert.AreEqual("COALESCE({Until}, {To}) = {From}", Bound.Where<Span>(x => (x.Until ?? x.To) == x.From, Columns));

        SpelledOperand from = new("{From}", typeof(DateTime), CanBeNull: false, HasDefaultStoreType: true, "datetime2"), to = new("{To}", typeof(DateTime), CanBeNull: false, HasDefaultStoreType: false, "datetime");
        foreach (var spelling in new SqlSpelling[] { ProbeSqlServerSpelling.Instance, Sqlite.ProbeSqliteSpelling.Instance })
            Assert.IsNull(spelling.WhyNotCompared(from, to, []));
    }

    /// <summary>
    /// It is asked for each two that both read the entity, with what each is stored as: the sides of a
    /// comparison, and every two operands of a <c>??</c>. Not for a value or a null test, and not for an operand that is
    /// left out of the SQL. A lambda is bound twice, the second time to see that no convention changed the
    /// model behind the first (<c>SchemaKitBindingCheckConvention</c>), so each is asked for once in either.
    /// </summary>
    [TestMethod]
    public void It_is_asked_of_each_two_columns_and_of_no_value()
    {
        List<string> asked = [];
        var judge = new Judge((left, right, _) =>
        {
            asked.Add($"{Said(left)} | {Said(right)}");
            return null;
        });

        Bound.Where<Span>(x => x.From > x.To, Columns, judge);
        AssertAsked("{From} datetime2 | {To} datetime");

        Bound.Where<Span>(x => (x.Until ?? x.Next ?? x.To) == x.From, Columns, judge);
        // One over several store types is asked about by each of its columns, with what it is compared with.
        AssertAsked("{Until} datetime2 | {Next} datetime2", "{Until} datetime2 | {To} datetime", "{Until} datetime2 | {From} datetime2",
            "{Next} datetime2 | {To} datetime", "{Next} datetime2 | {From} datetime2", "{To} datetime | {From} datetime2");

        // What stands behind an operand that cannot be null is no part of the SQL, and neither is one twice.
        Bound.Where<Span>(x => ((DateTime?)x.From ?? x.To) == x.From && (x.Until ?? x.Until ?? x.To) == x.From, Columns, judge);
        AssertAsked("{From} datetime2 | {From} datetime2", "{Until} datetime2 | {To} datetime", "{Until} datetime2 | {From} datetime2", "{To} datetime | {From} datetime2");

        // SQL written by hand says nothing, and the column behind it is asked about all the same, on either side (#758).
        Bound.Where<Span>(x => x.From > (Sql.Raw<DateTime?>("{Until}") ?? x.To), Columns, judge);
        AssertAsked("{From} datetime2 | ({Until}) nothing said", "{From} datetime2 | {To} datetime", "({Until}) nothing said | {To} datetime");

        // Under object a column is the column it is. An interface is refused outside Sql.Unchecked, and says nothing inside it (#763).
        Bound.Where<Span>(x => (object)x.From == (object)x.To, Columns, judge);
        AssertAsked("{From} datetime2 | {To} datetime");
        Bound.Where<Span>(x => Sql.Unchecked((IComparable)x.From == (IComparable)x.To), Columns, judge);
        AssertAsked("{From} nothing said | {To} nothing said");
        Bound.Where<Span>(x => ((object?)x.Until ?? x.Next) == (object)x.Doc.In, Columns, judge);
        AssertAsked("{Until} datetime2 | {Next} datetime2", "ISNULL({Until}, {Next}) datetime2 | {Doc.In} member of datetime2");

        // A cast that makes another value is written, and what it makes has no store type.
        Bound.Where<Span>(x => x.Id == x.Total, Columns, judge);
        AssertAsked("CAST({Id} AS bigint) nothing said | {Total} bigint");

        // One whose columns have one store type is asked about as a whole, and a value in it is nobody's column.
        Bound.Where<Span>(x => (x.Count ?? 5) == x.Id && (x.Until ?? x.Next) == x.From, Columns, judge);
        AssertAsked("ISNULL({Count}, 5) int | {Id} int", "{Until} datetime2 | {Next} datetime2", "ISNULL({Until}, {Next}) datetime2 | {From} datetime2");

        Bound.Where<Span>(x => x.Doc.In < x.From, Columns, judge);
        AssertAsked("{Doc.In} member of datetime2 | {From} datetime2");

        Bound.Where<Span>(x => x.From > Day && x.Until != null && x.Id == 5, Columns, judge);
        Assert.IsEmpty(asked);

        static string Said(SpelledOperand operand) => $"{operand.Sql} {operand.StoreType ?? (operand.MemberStoreType is { } member ? "member of " + member : "nothing said")}";

        void AssertAsked(params string[] once)
        {
            Assert.AreEqual(string.Join("\n", once.Concat(once)), string.Join("\n", asked));
            asked.Clear();
        }
    }

    /// <summary>
    /// With each two it is told every other column that stands there, on either side and in a <c>??</c> behind a nullable's <c>Value</c>, and never a
    /// value: advice about two of three columns is wrong for the third (#758). SQL written by hand is told as it was written.
    /// </summary>
    [TestMethod]
    public void It_is_told_the_others_that_stand_beside_the_two()
    {
        AssertTold(x => (x.Until ?? x.To) == x.From, "{Until}, {To} beside {From}; {Until}, {From} beside {To}; {To}, {From} beside {Until}");
        AssertTold(x => x.From > (Sql.Raw<DateTime?>("{Until}") ?? x.To), "{From}, ({Until}) beside {To}; {From}, {To} beside ({Until}); ({Until}), {To} beside {From}");
        AssertTold(x => (x.Until ?? (Sql.Raw<DateTime?>("{Next}") ?? x.Next)!.Value) == x.To,
            "{Until}, ({Next}) beside {Next}, {To}; {Until}, {Next} beside ({Next}), {To}; {Until}, {To} beside ({Next}), {Next}; ({Next}), {Next} beside {Until}, {To}; ({Next}), {To} beside {Until}, {Next}; {Next}, {To} beside {Until}, ({Next})");
        AssertTold(x => (x.Count ?? Sql.Raw<int?>("1") ?? 5) == x.Id, "{Count}, (1) beside {Id}; {Count}, {Id} beside (1); (1), {Id} beside {Count}");
        AssertTold(x => (x.Count ?? Sql.Raw<int?>("1") ?? x.Id) == 5, "{Count}, (1) beside {Id}; {Count}, {Id} beside (1); (1), {Id} beside {Count}");
        AssertTold(x => x.From > x.To, "{From}, {To} beside ");

        static void AssertTold(System.Linq.Expressions.Expression<Func<Span, bool>> lambda, string expected)
        {
            List<string> told = [];
            Bound.Where(lambda, Columns, new Judge((left, right, others) =>
            {
                told.Add($"{left.Sql}, {right.Sql} beside {string.Join(", ", others.Select(other => other.Sql))}");
                return null;
            }));
            Assert.AreEqual($"{expected}; {expected}", string.Join("; ", told));
        }
    }

    /// <summary>What it answers is the end of the refusal, behind the lambda and the entity type.</summary>
    [TestMethod]
    public void Its_answer_is_the_reason_of_the_refusal()
    {
        var refused = Assert.ThrowsExactly<NotSupportedException>(() => Bound.Where<Span>(
            x => x.From > x.To, Columns, new Judge((left, right, _) => left.StoreType == right.StoreType ? null : $"{left.Sql} is a {left.StoreType}. Say otherwise.")));
        Assert.AreEqual("'(x.From > x.To)' on Span puts two columns beside each other that the database does not compare as C# does. {From} is a datetime2. Say otherwise.", refused.Message);
    }
}
