using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// Which operand of a key EF Core's query casts to a text (issue 757), <see cref="SpelledOperand.IsCastInTheQuery" />, held to the query itself: every
/// group C# has for two to four operands, strings of three kinds of column, classes, a literal and one operand that is cast. EF Core gives what
/// is boxed the type mapping of what it is joined to, group by group, and nothing but its own text says how.
/// </summary>
[TestClass]
public sealed class CastInTheQueryTests
{
    private static readonly MethodInfo Concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(object), typeof(object)])!;

    private static readonly (string Name, Expression Operand)[] Operands =
    [
        .. new[] { "T", "V", "B", "Ip", "Four", "Data", "Tags" }.Select(name => (name, ArrayKeyGridLiveTests.Of(name))), ("1", Expression.Constant("1")),
        ("(object)(T + T)", Group("T", "T")), ("(object)(B + T)", Group("B", "T")),
    ];

    // Two joined that the lambda converts as one: the first is a text already, and the second the query casts as one, which a key is not told of (#781).
    private static Expression Group(string left, string right) => Expression.Convert(Expression.Add(ArrayKeyGridLiveTests.Of(left), ArrayKeyGridLiveTests.Of(right), Concat), typeof(object));

    /// <summary>What the query casts beside a text.</summary>
    private static readonly (string Name, Expression Operand)[] Cast =
    [
        ("(object)S", Expression.Convert(ArrayKeyGridLiveTests.Of("S"), typeof(object))), ("(object)Jd", Expression.Convert(ArrayKeyGridLiveTests.Of("Jd"), typeof(object))), ("I", ArrayKeyGridLiveTests.Of("I")),
        ("(object)x", Expression.Convert(Expression.Constant("x"), typeof(object))), ("(object)(I + B)", Expression.Convert(Expression.Add(Expression.Convert(ArrayKeyGridLiveTests.Of("I"), typeof(object)), ArrayKeyGridLiveTests.Of("B"), Concat), typeof(object))),
    ];

    /// <summary>Every tree of so many operands with <paramref name="casts" /> of the ones that are cast in it. A <c>+</c> has a string on one side.</summary>
    private static IEnumerable<(string Name, Expression Tree)> Trees(int operands, int casts)
    {
        if (operands == 1) return casts == 0 ? Operands : Cast;

        return from left in Enumerable.Range(1, operands - 1)
               from castOnTheLeft in Enumerable.Range(0, casts + 1)
               where castOnTheLeft <= left && casts - castOnTheLeft <= operands - left
               from a in Trees(left, castOnTheLeft)
               from b in Trees(operands - left, casts - castOnTheLeft)
               where a.Tree.Type == typeof(string) || b.Tree.Type == typeof(string)
               select ($"({a.Name} + {b.Name})", (Expression)Expression.Add(AnObject(a.Tree), AnObject(b.Tree), Concat));

        static Expression AnObject(Expression operand) => operand.Type.IsValueType ? Expression.Convert(operand, typeof(object)) : operand;
    }

    /// <summary>PostgreSQL's spelling, which remembers what it was handed last.</summary>
    private sealed class Listening() : SqlSpelling("PostgreSQL")
    {
        public IReadOnlyList<SpelledOperand> Told { get; private set; } = [];

        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => PgSchema.Spelling.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => PgSchema.Spelling.Members;
        public override IReadOnlySet<Type> LiteralTypes => PgSchema.Spelling.LiteralTypes;
        public override string Literal(object value) => PgSchema.Spelling.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => PgSchema.Spelling.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => PgSchema.Spelling.Concatenation(left, right);

        public override string Concatenation(IReadOnlyList<SpelledOperand> operands)
        {
            Told = operands;
            return "";
        }

        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => PgSchema.Spelling.Coalesce(operands);
        public override string Condition(string value, bool negated) => PgSchema.Spelling.Condition(value, negated);
        public override string UnlessTrue(string comparison) => PgSchema.Spelling.UnlessTrue(comparison);
    }

    [TestMethod]
    public void What_the_query_casts_to_a_text_is_told_so_in_every_group()
    {
        // A context for a few hundred queries each: EF Core keeps every one it translated.
        var context = new ArrayKeyGridLiveTests.Crates();
        try
        {
            var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ArrayKeyGridLiveTests.Crate))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
            List<string> wrong = [];
            var (asked, casts, asOne, at) = (0, 0, 0, 0);

            // Of four every fifth.
            foreach (var (name, tree) in Trees(2, 1).Concat(Trees(3, 1)).Concat(Trees(4, 1).Where(_ => at++ % 5 == 0)))
            {
                if (asked++ % 500 == 499)
                {
                    context.Dispose();
                    context = new ArrayKeyGridLiveTests.Crates();
                }

                var key = Expression.Lambda<Func<ArrayKeyGridLiveTests.Crate, string>>(tree, ArrayKeyGridLiveTests.X);
                if (JoinedKeys.InTheQuery(context, key) is not { } query) continue;

                var spelling = new Listening();
                _ = UnboundLambda.Of(key.InMarker(), spelling, isPredicate: false).Translate(facts);
                var isCastAsOne = query.Contains("CAST(\"B\" || \"T\" AS ", StringComparison.Ordinal);
                if (isCastAsOne) asOne++;
                var (told, isCast) = (spelling.Told.Count(operand => operand.IsCastInTheQuery), isCastAsOne ? 0 : Regex.Count(query, @"::text(?!\[)"));
                if (isCast > 0) casts++;
                if (told != isCast) wrong.Add($"{name}: told {told}, and the query has {query.Trim()}");
            }

            Assert.IsEmpty(wrong, $"{wrong.Count} of {asked}:\n{string.Join("\n", wrong.Take(40))}");
            Assert.IsGreaterThan(4000, asked);
            Assert.IsGreaterThan(1500, casts);
            Assert.IsGreaterThan(1000, asked - casts);
            Assert.IsGreaterThan(400, asOne);
        }
        finally
        {
            context.Dispose();
        }
    }
}
