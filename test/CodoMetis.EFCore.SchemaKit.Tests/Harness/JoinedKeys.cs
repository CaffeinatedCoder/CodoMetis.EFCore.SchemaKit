using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>What the grids of keys over a concatenation hold one to: EF Core's own query, and the key without the package's casts.</summary>
internal static class JoinedKeys
{
    /// <summary>The key as EF Core's query orders by it, without the table's alias, and null where EF Core throws.</summary>
    public static string? InTheQuery<TEntity>(DbContext context, Expression<Func<TEntity, string>> key) where TEntity : class
    {
        string sql;
        try { sql = context.Set<TEntity>().OrderBy(key).Select(_ => 1).ToQueryString(); }
        catch (Exception none) when (none is InvalidCastException or InvalidOperationException or ArgumentException) { return null; }

        const string by = "ORDER BY ";
        var alias = char.ToLowerInvariant(typeof(TEntity).Name[0]) + ".";
        var at    = sql.IndexOf(by, StringComparison.Ordinal);
        return at < 0 ? null : sql[(at + by.Length)..].Replace(alias, "", StringComparison.Ordinal);
    }

    /// <summary>PostgreSQL's spelling as it joins operands without a cast that is there for their types.</summary>
    internal sealed class WithoutACast() : SqlSpelling("PostgreSQL")
    {
        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => PgSchema.Spelling.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => PgSchema.Spelling.Members;
        public override IReadOnlySet<Type> LiteralTypes => PgSchema.Spelling.LiteralTypes;
        public override string Literal(object value) => PgSchema.Spelling.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => PgSchema.Spelling.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => PgSchema.Spelling.Concatenation(left, right);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => PgSchema.Spelling.Coalesce(operands);
        public override string Condition(string value, bool negated) => PgSchema.Spelling.Condition(value, negated);
        public override string UnlessTrue(string comparison) => PgSchema.Spelling.UnlessTrue(comparison);
    }

    /// <summary>PostgreSQL's spelling as one that is not told what EF Core's query casts: what every key was written as before (issues 747 and 757).</summary>
    internal sealed class WithoutTheCastOfTheQuery() : SqlSpelling("PostgreSQL")
    {
        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => PgSchema.Spelling.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => PgSchema.Spelling.Members;
        public override IReadOnlySet<Type> LiteralTypes => PgSchema.Spelling.LiteralTypes;
        public override string Literal(object value) => PgSchema.Spelling.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => PgSchema.Spelling.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => PgSchema.Spelling.Concatenation(left, right);
        public override string Concatenation(IReadOnlyList<SpelledOperand> operands) => PgSchema.Spelling.Concatenation([.. operands.Select(operand => operand with { IsCastInTheQuery = false })]);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => PgSchema.Spelling.Coalesce(operands);
        public override string Condition(string value, bool negated) => PgSchema.Spelling.Condition(value, negated);
        public override string UnlessTrue(string comparison) => PgSchema.Spelling.UnlessTrue(comparison);
    }
}
