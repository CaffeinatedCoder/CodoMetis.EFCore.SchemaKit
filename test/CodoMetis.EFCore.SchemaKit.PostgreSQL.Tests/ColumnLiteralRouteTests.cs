using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// Where the translator asks <see cref="SqlSpelling.ColumnLiteral" /> and where it does not, for the values that have a
/// way of their own to the literal (#690). On PostgreSQL, since the other providers store a <c>char</c> through a
/// converter and no path ends at it; what is asked beside the rest is <c>ColumnLiteralTests</c> of the second provider.
/// </summary>
[TestClass]
public sealed class ColumnLiteralRouteTests
{
    public readonly record struct Mark(char Value);

    public sealed class Exam
    {
        public int Id { get; set; }
        public Mark Mark { get; set; }
        public float Score { get; set; }
        public float? Bonus { get; set; }
        public int? Points { get; set; }
        public string Code { get; set; } = "";
    }

    private sealed class Marking() : SqlSpelling("PostgreSQL")
    {
        private static SqlSpelling Package => PgSchema.Spelling;

        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => Package.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => Package.Members;
        public override IReadOnlySet<Type> LiteralTypes => Package.LiteralTypes;
        public override string Literal(object value) => Package.Literal(value);
        public override string ColumnLiteral(object value, string storeType, string literal) => $"<{value.GetType().Name} {storeType} {literal}>";
        public override string ConcatenationOperand(SpelledOperand operand) => Package.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => Package.Concatenation(left, right);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => Package.Coalesce(operands);
        public override string Condition(string value, bool negated) => Package.Condition(value, negated);
        public override string UnlessTrue(string comparison) => Package.UnlessTrue(comparison);
    }

    private static PgIndex.BTree Declared(PgIndex.BTree index)
    {
        using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), modelBuilder => modelBuilder.Entity<Exam>(exams =>
        {
            exams.Property(x => x.Mark).HasConversion(v => v.Value, v => new Mark(v));
            exams.DeclarePostgresUnchecked([index]);
        }));
        return (PgIndex.BTree)Leaving.Own(context).Model.FindEntityType(typeof(Exam))!.FindDeclaration<PgIndex>("ix")!;
    }

    private static string Where(Expression<Func<Exam, bool>> condition)
        => Declared(new([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = "ix", Where = Predicate.Of(condition, new Marking()) }).Where!.Template.ToString();

    private static string Key<TValue>(Expression<Func<Exam, TValue>> key)
        => ((KeyTarget.Template)Declared(new([new BTreeKey(KeyTarget.Of(key, new Marking()))]) { Name = "ix" }).Keys[0].Target).Sql.ToString();

    [TestMethod]
    public void A_character_on_either_side_of_the_member_is_the_spellings_to_write()
    {
        Assert.AreEqual("{Mark.Value} = <Char character(1) 'A'>", Where(x => x.Mark.Value == 'A'));
        Assert.AreEqual("<Char character(1) 'A'> <> {Mark.Value}", Where(x => 'A' != x.Mark.Value));
    }

    /// <summary>A finite float has the spelling's literal beside the property itself too, where any other value has the mapping's (#127).</summary>
    [TestMethod]
    public void A_finite_float_is_the_spellings_to_write()
    {
        Assert.AreEqual("{Score} = <Single real 0.10000000149011612>", Where(x => x.Score == 0.1f));
        Assert.AreEqual("<Single real 0.10000000149011612> < {Score}", Where(x => 0.1f < x.Score));
        Assert.AreEqual("coalesce({Bonus}, <Single real 0.5>) = <Single real 1>", Where(x => (x.Bonus ?? 0.5f) == 1f));
    }

    /// <summary>0.5 is no value an int's column stores: the ?? is a double in C# alone.</summary>
    [TestMethod]
    public void A_value_of_another_type_than_the_columns_is_not_asked_about()
    {
        Assert.AreEqual("coalesce({Points}, <Int32 integer 5>) = <Int32 integer 7>", Where(x => (x.Points ?? 5) == 7));
        Assert.AreEqual("coalesce({Points}, 0.5) = 1.5", Where(x => (x.Points ?? 0.5) == 1.5));
    }

    /// <summary>A key's concatenation is there for EF Core's query, whose text the fallback has (#518). By itself, and in a condition, the fallback is asked about.</summary>
    [TestMethod]
    public void Inside_a_concatenation_of_a_key_it_is_not_asked()
    {
        Assert.AreEqual("({Code} || coalesce({Points}, 5))", Key(x => x.Code + (x.Points ?? 5)));
        Assert.AreEqual("coalesce({Points}, <Int32 integer 5>)", Key(x => x.Points ?? 5));
        Assert.AreEqual("({Code} || coalesce({Points}, <Int32 integer 5>)) = 'a5'", Where(x => x.Code + (x.Points ?? 5) == "a5"));
    }
}
