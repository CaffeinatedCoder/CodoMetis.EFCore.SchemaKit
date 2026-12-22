using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// Conditions nobody thought of, up to four levels deep, each true of the rows C# says it is true
/// of. The sweep compares a text with EF Core's query and stops at two constructs; this asks what
/// the steps of issue 548 do to each other where they meet, with C# as the oracle.
/// </summary>
/// <remarks>From the review of pull request 570, which ran 60,000. The seed is fixed, so a failure comes back.</remarks>
[TestClass]
public sealed partial class RandomConditionTests
{
    public sealed class Mix
    {
        public int Id { get; set; }
        public int? A { get; set; }
        public int? B { get; set; }
        public int Always { get; set; }
        public string? S { get; set; }
        public string? U { get; set; }
        public string Text { get; set; } = "";
        public bool Flag { get; set; }
        public bool? Maybe { get; set; }
    }

    private sealed class Mixes(DbContextOptions<Mixes> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Mix>().ToTable("mix");
    }

    private const int Conditions = 4000;

    [TestMethod]
    public void A_random_condition_is_true_of_the_rows_CSharp_says()
    {
        using var context = new Mixes(new DbContextOptionsBuilder<Mixes>().UseSqlite("Data Source=:memory:").ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options);
        context.Database.OpenConnection();
        context.Database.EnsureCreated();
        var rows = Rows();
        context.AddRange(rows);
        context.SaveChanges();

        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Mix))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        var connection = context.Database.GetDbConnection();
        var random = new RandomCondition(new Random(570));
        List<string> wrong = [];

        for (var (taken, tried) = (0, 0); taken < Conditions; tried++)
        {
            Assert.IsLessThan(Conditions * 10, tried, "Nearly every condition is refused.");
            var condition = random.Next(depth: 4);

            string sql;
            try
            {
                sql = LambdaTranslator.Predicate(condition, Shipped.Spelling, facts);
            }
            catch (NotSupportedException)
            {
                continue;
            }

            taken++;
            var says = condition.Compile(preferInterpretation: true);
            var expected = rows.Where(says).Select(row => row.Id).ToHashSet();

            HashSet<int> selected = [];
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT \"Id\" FROM mix WHERE {Path().Replace(sql, "\"$1\"")}";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                selected.Add(reader.GetInt32(0));

            if (!expected.SetEquals(selected))
                wrong.Add($"{condition}\n    {sql}\n    {expected.Except(selected).Count()} rows missing, {selected.Except(expected).Count()} too many");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} of {Conditions} conditions select other rows than C# does:\n\n" + string.Join("\n", wrong.OrderBy(one => one.Length).Take(10)));
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Path();

    /// <summary>Every combination of a few values, null among them where there is one.</summary>
    private static List<Mix> Rows()
    {
        var id = 0;
        return
        [
            .. from a in new int?[] { null, 5, 6 }
               from b in new int?[] { null, 5 }
               from always in new[] { 5, 6 }
               from s in new[] { null, "a", "b" }
               from u in new[] { null, "a" }
               from text in new[] { "a", "b" }
               from flag in new[] { true, false }
               from maybe in new bool?[] { null, true, false }
               select new Mix { Id = ++id, A = a, B = b, Always = always, S = s, U = u, Text = text, Flag = flag, Maybe = maybe },
        ];
    }

    private sealed class RandomCondition(Random random)
    {
        private static readonly MethodInfo Concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;

        private readonly ParameterExpression _row = Expression.Parameter(typeof(Mix), "x");

        public Expression<Func<Mix, bool>> Next(int depth) => Expression.Lambda<Func<Mix, bool>>(Condition(depth), _row);

        private T Pick<T>(params T[] of) => of[random.Next(of.Length)];

        private MemberExpression Property(string name) => Expression.Property(_row, name);

        private Expression Condition(int depth) => depth == 0 ? Atom() : random.Next(8) switch
        {
            0   => Atom(),
            1   => Expression.Not(Condition(depth - 1)),
            < 5 => Expression.AndAlso(Condition(depth - 1), Condition(depth - 1)),
            _   => Expression.OrElse(Condition(depth - 1), Condition(depth - 1)),
        };

        private Expression Atom() => random.Next(12) switch
        {
            0   => Property(nameof(Mix.Flag)),
            1   => Expression.Property(Property(nameof(Mix.Maybe)), "HasValue"),
            2   => Expression.MakeBinary(Equality(), Property(nameof(Mix.Maybe)), Expression.Constant(Pick<bool?>(true, false, null), typeof(bool?))),
            3   => Expression.Property(Property(Pick(nameof(Mix.A), nameof(Mix.B))), "HasValue"),
            < 6 => Expression.MakeBinary(Equality(), Number(1), Expression.Constant(null, typeof(int?))),
            < 8 => Expression.MakeBinary(Equality(), Text(1), Expression.Constant(null, typeof(string))),
            < 10 => Expression.MakeBinary(Pick(ExpressionType.Equal, ExpressionType.NotEqual, ExpressionType.LessThan, ExpressionType.GreaterThanOrEqual), Number(1), Number(1)),
            _   => Expression.MakeBinary(Equality(), Text(1), Text(1)),
        };

        private ExpressionType Equality() => Pick(ExpressionType.Equal, ExpressionType.NotEqual);

        private Expression Number(int depth) => depth > 0 && random.Next(3) == 0
            ? Expression.Coalesce(Number(depth - 1), Number(depth - 1))
            : random.Next(12) switch
            {
                < 4 => Property(nameof(Mix.A)),
                < 7 => Property(nameof(Mix.B)),
                < 9 => Expression.Convert(Property(nameof(Mix.Always)), typeof(int?)),
                9   => Expression.Constant(null, typeof(int?)),
                _   => Expression.Constant(Pick(5, 6), typeof(int?)),
            };

        private Expression Text(int depth) => depth > 0 && random.Next(3) == 0
            ? random.Next(4) == 0
                ? Expression.Add(Text(depth - 1), Text(depth - 1), Concat)
                : Expression.Coalesce(Text(depth - 1), Text(depth - 1))
            : random.Next(12) switch
            {
                < 4 => Property(nameof(Mix.S)),
                < 7 => Property(nameof(Mix.U)),
                < 9 => Property(nameof(Mix.Text)),
                9   => Expression.Constant(null, typeof(string)),
                _   => Expression.Constant(Pick("a", "b"), typeof(string)),
            };
    }
}
