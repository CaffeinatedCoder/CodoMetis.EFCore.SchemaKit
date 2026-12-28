using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// The two spellings of this project against EF Core's own queries (issue 184): a second
/// provider's package spells a lambda through the public contract, and what comes out is that
/// database's SQL, not PostgreSQL's.
/// </summary>
[TestClass]
public sealed class SpellingParityTests
{
    public sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? Tag { get; set; }
        public string? Alias { get; set; }
        public string? Nick { get; set; }
        public string Code { get; set; } = "";
        public bool Active { get; set; }
        public int Rank { get; set; }
        public int? Score { get; set; }
        public long Total { get; set; }

        [System.ComponentModel.DataAnnotations.MaxLength(20)]
        public string? Short { get; set; }
    }

    private sealed class Rows(DbContextOptions<Rows> options) : DbContext(options)
    {
        public DbSet<Row> Set => Set<Row>();
    }

    private static readonly Expression<Func<Row, bool>>[] Conditions =
    [
        x => x.Active,
        x => !x.Active,
        x => x.Active == true,
        x => x.Name == "a",
        x => x.Tag != "blocked",
        x => x.Name.ToLower() == "a",
        x => x.Name.ToUpper() == "A",
        x => x.Name.Trim() == "a",
        x => x.Name.Replace("a", "b") == "b",
        x => x.Name.Substring(1, 2) == "b",
        x => x.Name.Length > 3,
        x => x.Name + x.Tag == "ab",
        x => (x.Tag ?? "none") == "none",

        // A ?? inside a ??, on the right, on the left and on both sides, and its null test over
        // every operand in one group; a concatenation inside a concatenation (issue 519).
        x => (x.Tag ?? x.Alias ?? "none") == "none",
        x => ((x.Tag ?? x.Alias) ?? "none") == "none",
        x => ((x.Tag ?? x.Alias) ?? (x.Nick ?? "none")) == "none",
        x => (x.Tag ?? x.Alias ?? x.Nick) != "a",
        x => ((x.Tag ?? x.Alias) ?? x.Nick) == null,
        x => x.Name + (x.Code + x.Tag) == "abc",
        x => (x.Name + x.Code) + (x.Tag + "x") == "abcx",
        x => !(x.Score < 5),
        x => !(x.Rank < 5),
        x => !(x.Tag == null),
        x => !(x.Rank > 1 && x.Active),
        x => !(x.Rank > 1 || !x.Active),
        x => !!(x.Rank > 1),
        x => x.Rank > 1 && x.Active,
        x => x.Rank > 1 || !x.Active,

        // What a query shortens before it writes it (issue 548): a ?? that ends early, a null test
        // that settles its column for what follows, one of what cannot be null; and a computed
        // operand that is cast.
        x => (x.Name ?? "none") == "none",
        x => (x.Tag ?? x.Name ?? "none") == "none",
        x => x.Score != null && !(x.Score > 5),
        x => x.Score == null || !(x.Score > 5),
        x => x.Tag != null && x.Tag != x.Name,
        x => x.Tag != null && x.Name + x.Tag == "ab",
        x => !(x.Tag == null) && (x.Tag ?? "none") == "a",
        x => x.Active && x.Name != null,
        x => x.Name == null || x.Rank > 1,
        x => x.Name.Length > x.Total,
        x => (x.Score ?? 0) > x.Total,

        // Operands that are not all stored as their type is by itself, a string made an object, and
        // a null test where a value stands (issues 535, 537 and 565).
        x => (x.Short ?? "none") == "none",
        x => (x.Tag ?? x.Short ?? x.Name) == "none",
        x => x.Name + x.Short == "ab",
        x => x.Name + (object)x.Code == "ab",
        x => x.Active == x.Score.HasValue,
    ];

    private static readonly Expression<Func<Row, object?>>[] Keys =
    [
        x => x.Name.ToLower(),
        x => x.Name.ToUpper(),
        x => x.Name.Trim(),
        x => x.Name.Length,
        x => x.Name + x.Tag,
        x => x.Tag ?? "none",

        // A ?? inside a ??, on the right, on the left and on both sides: one COALESCE in
        // SQLite's queries; and a concatenation inside a concatenation (issue 519).
        x => x.Tag ?? x.Alias ?? "none",
        x => (x.Tag ?? x.Alias) ?? "none",
        x => (x.Tag ?? x.Alias) ?? (x.Nick ?? "none"),
        x => x.Name + (x.Code + x.Tag),
        x => (x.Name + x.Code) + (x.Tag + "x"),

        // A ?? that ends early, whole and by a computed operand (issue 548).
        x => x.Tag ?? x.Name ?? "none",
        x => (x.Name + x.Tag) ?? x.Alias,
        x => x.Tag ?? x.Tag ?? "none",
        x => x.Short ?? "none",
        x => x.Name + (object)x.Code,
    ];

    /// <summary>
    /// Each condition as the SQL Server spelling of this project writes it is what EF Core's query
    /// writes for the same lambda, but for the parentheses the kernel puts around a group and the
    /// line breaks EF Core puts into a CASE. That is the reason a spelling is a provider's: an
    /// index serves a query whose expression matches it.
    /// </summary>
    [TestMethod]
    public void A_condition_is_spelled_as_SQL_Servers_queries_spell_it()
    {
        using var context = new Rows(new DbContextOptionsBuilder<Rows>().UseSqlServer(Contexts.OfflineSqlServer).Options);

        foreach (var condition in Conditions)
        {
            var query = context.Set.Where(condition).ToQueryString();
            var theirs = Unqualified(query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..], @"\[\w+\]\.");
            var ours = Regex.Replace(Bound.Where(condition.InMarker()), @"\{(\w+)\}", "[$1]");

            Assert.AreEqual(theirs, WithoutOuterParentheses(ours), condition.ToString());
        }
    }

    /// <summary>The same on SQLite, for an expression: what a query selects is what an index's key is.</summary>
    [TestMethod]
    public void An_expression_is_spelled_as_SQLites_queries_spell_it()
    {
        using var context = new Rows(new DbContextOptionsBuilder<Rows>().UseSqlite(Contexts.OfflineSqlite).Options);

        foreach (var key in Keys)
        {
            // The lambda as the declaration takes it: without the boxing a common element type needs.
            var typed = Expression.Lambda(key.Body is UnaryExpression { NodeType: ExpressionType.Convert } boxed ? boxed.Operand : key.Body, key.Parameters);

            var query = context.Set.Select(key).ToQueryString();
            var theirs = Unqualified(Regex.Match(query, @"SELECT (.*?)\s+FROM ", RegexOptions.Singleline).Groups[1].Value, "\"\\w+\"\\.");
            var ours = Regex.Replace(((KeyTarget.Template)KeyOf(typed.InMarker())).Sql.ToString(), @"\{(\w+)\}", "\"$1\"");

            Assert.AreEqual(theirs, ours, key.ToString());
        }
    }

    private static KeyTarget KeyOf(LambdaExpression key)
        => (KeyTarget)typeof(Bound).GetMethod(nameof(Bound.Key))!.MakeGenericMethod(typeof(Row), key.ReturnType).Invoke(null, [key])!;

    private static string Unqualified(string sql, string alias)
        => Regex.Replace(Regex.Replace(sql, alias, ""), @"\s+", " ").Trim();

    // The kernel writes a group of AND or OR, and a compensated comparison, in parentheses.
    private static string WithoutOuterParentheses(string sql)
    {
        if (!sql.StartsWith('(') || !sql.EndsWith(')'))
            return sql;

        var depth = 0;
        for (var i = 0; i < sql.Length - 1; i++)
        {
            depth += sql[i] switch { '(' => 1, ')' => -1, _ => 0 };
            if (depth == 0) return sql;
        }

        return sql[1..^1];
    }

    /// <summary>
    /// Whether a negation stays around what cannot be null is the spelling's to say (#412), and
    /// one that says nothing keeps it, as SQLite's of this project does: what a package's
    /// spelling wrote before the member was there is what it writes with it.
    /// </summary>
    [TestMethod]
    public void A_spelling_that_does_not_say_keeps_the_negation_of_what_cannot_be_null()
    {
        Assert.IsTrue(Sqlite.ProbeSqliteSpelling.Instance.KeepsNegation);
        Assert.AreEqual("NOT ({Rank} > 1)", Bound.Where<Row>(x => !(x.Rank > 1), spelling: Sqlite.ProbeSqliteSpelling.Instance));
        Assert.AreEqual("NOT ({Tag} IS NULL)", Bound.Where<Row>(x => !(x.Tag == null), spelling: Sqlite.ProbeSqliteSpelling.Instance));

        // What can be null is pushed down for every spelling.
        Assert.AreEqual("({Score} <> 1 OR {Score} IS NULL)", Bound.Where<Row>(x => !(x.Score == 1), spelling: Sqlite.ProbeSqliteSpelling.Instance));
        Assert.AreEqual("CASE WHEN {Score} > 1 THEN 0 ELSE 1 END", Bound.Where<Row>(x => !(x.Score > 1), spelling: Sqlite.ProbeSqliteSpelling.Instance));

        Assert.IsFalse(SqlServer.ProbeSqlServerSpelling.Instance.KeepsNegation);
        Assert.AreEqual("{Rank} <= 1", Bound.Where<Row>(x => !(x.Rank > 1)));
    }

    public enum RowState { Draft, Final }

    public readonly record struct RowLevel(RowState Value);

    public readonly record struct RowFlag(bool Value);

    /// <summary>Value objects behind converters that store their one member; one can be null.</summary>
    public sealed class Wrapped
    {
        public int Id { get; set; }
        public RowLevel Level { get; set; }
        public RowLevel? Second { get; set; }
        public RowFlag Done { get; set; }
    }

    private static void Converted(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<Wrapped> wrapped)
    {
        wrapped.Property(x => x.Level).HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<RowLevel, RowState>(level => level.Value, state => new RowLevel(state)));
        wrapped.Property(x => x.Second).HasConversion(level => level!.Value.Value, state => new RowLevel(state));
        wrapped.Property(x => x.Done).HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<RowFlag, bool>(flag => flag.Value, value => new RowFlag(value)));
    }

    private sealed class WrappedRows(DbContextOptions<WrappedRows> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => Converted(modelBuilder.Entity<Wrapped>());
    }

    /// <summary>
    /// A member that is its property's whole column (issues 261, 262 and 271) is the kernel's to
    /// read and the provider's mapping's to write, on this database as on PostgreSQL. EF Core has
    /// no query for the member, so each is held against the query for the same comparison on the
    /// property: an enum as the number the column stores, the member of a struct that can be null
    /// with its null test, and a boolean member by itself compared with what true is, as this
    /// database's queries compare one.
    /// </summary>
    [TestMethod]
    public void A_member_a_converter_stores_is_written_as_SQL_Servers_queries_write_the_property()
    {
        using var context = new WrappedRows(new DbContextOptionsBuilder<WrappedRows>().UseSqlServer(Contexts.OfflineSqlServer).Options);
        (Expression<Func<Wrapped, bool>> Member, Expression<Func<Wrapped, bool>> Property)[] rows =
        [
            (x => x.Level.Value == RowState.Final, x => x.Level == new RowLevel(RowState.Final)),
            (x => x.Second!.Value.Value != RowState.Final, x => x.Second != new RowLevel(RowState.Final)),
            (x => x.Done.Value, x => x.Done == new RowFlag(true)),
            (x => !x.Done.Value, x => x.Done == new RowFlag(false)),

            // Negated, a member that cannot be null is compared by the complement, and one that
            // can be keeps its null rows (#412).
            (x => !(x.Level.Value == RowState.Final), x => x.Level != new RowLevel(RowState.Final)),
            (x => !(x.Second!.Value.Value == RowState.Final), x => x.Second != new RowLevel(RowState.Final)),
            (x => !!x.Done.Value, x => x.Done == new RowFlag(true)),
        ];

        foreach (var (member, property) in rows)
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => context.Set<Wrapped>().Where(member).ToQueryString(), member.ToString());

            var query = context.Set<Wrapped>().Where(property).ToQueryString();
            var theirs = Unqualified(query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..], @"\[\w+\]\.");
            var ours = Regex.Replace(Bound.Where(member, Converted), @"\{(\w+)\.Value\}", "[$1]");

            Assert.AreEqual(theirs, WithoutOuterParentheses(ours), member.ToString());
        }
    }

    /// <summary>
    /// SQL written by hand (issue 220) is a condition as it stands, also where the database has no
    /// boolean that is one: a flag beside it is compared with what true is, and the SQL is not.
    /// </summary>
    [TestMethod]
    public void A_condition_written_by_hand_is_not_the_spellings_to_turn_into_one()
    {
        Assert.AreEqual("({Active} = CAST(1 AS bit) AND ([Rank] % 2 = 0))", Bound.Where<Row>(x => x.Active && Sql.Raw<bool>("[Rank] % 2 = 0")));
        Assert.AreEqual("({Active} = CAST(1 AS bit) AND NOT ([Rank] % 2 = 0))", Bound.Where<Row>(x => x.Active && !Sql.Raw<bool>("[Rank] % 2 = 0")));
        Assert.AreEqual("[Rank] % 2 = 0", Bound.Where<Row>(x => Sql.Raw<bool>("[Rank] % 2 = 0")));
    }
}
