using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A character beside the member of a value object that stores one (#690). C# compares the two as numbers, so the
/// character has a way of its own to the spelling, and the spelling is asked there as beside any other member. On
/// PostgreSQL, since the other providers store a <c>char</c> through a converter and no path ends at it.
/// </summary>
[TestClass]
public sealed class ColumnLiteralOfACharTests
{
    public readonly record struct Mark(char Value);

    public sealed class Exam
    {
        public int Id { get; set; }
        public Mark Mark { get; set; }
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

    private static string Where(Expression<Func<Exam, bool>> condition)
    {
        using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), modelBuilder => modelBuilder.Entity<Exam>(exams =>
        {
            exams.Property(x => x.Mark).HasConversion(v => v.Value, v => new Mark(v));
            exams.DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = "ix", Where = Predicate.Of(condition, new Marking()) }]);
        }));
        return Leaving.Own(context).Model.FindEntityType(typeof(Exam))!.FindDeclaration<PgIndex>("ix")!.Where!.Template.ToString();
    }

    [TestMethod]
    public void A_character_on_either_side_of_the_member_is_the_spellings_to_write()
    {
        Assert.AreEqual("{Mark.Value} = <Char character(1) 'A'>", Where(x => x.Mark.Value == 'A'));
        Assert.AreEqual("<Char character(1) 'A'> <> {Mark.Value}", Where(x => 'A' != x.Mark.Value));
    }
}
