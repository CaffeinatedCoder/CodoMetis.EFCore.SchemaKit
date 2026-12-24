using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Sqlite;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// Why the kernel refuses a char compared with a number for every provider (issue 619). PostgreSQL has
/// no operator for the two. SQLite takes the statement and compares a text with a number, so an
/// index would cover other rows than the lambda says, without an error.
/// </summary>
[TestClass]
public sealed class CharBesideNumberTests
{
    public sealed class Mark
    {
        public int Id { get; set; }
        public char Grade { get; set; }
        public int Count { get; set; }
    }

    private sealed class Marks(string connection) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite(connection);

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Mark>().ToTable("marks").Property(x => x.Id).ValueGeneratedNever();
    }

    private static readonly (Expression<Func<Mark, bool>> Lambda, string Written, string Code)[] Conditions =
    [
        (x => x.Grade == x.Count, "\"Grade\" = \"Count\"", "unicode(\"Grade\") = \"Count\""),
        (x => x.Grade != x.Count, "\"Grade\" <> \"Count\"", "unicode(\"Grade\") <> \"Count\""),
        (x => x.Grade > x.Count, "\"Grade\" > \"Count\"", "unicode(\"Grade\") > \"Count\""),
        (x => x.Count >= x.Grade, "\"Count\" >= \"Grade\"", "\"Count\" >= unicode(\"Grade\")"),
    ];

    [TestMethod]
    public void SQLite_compares_the_character_and_CSharp_the_code()
    {
        using var database = new SqliteDatabase();
        using var context = new Marks(database.ConnectionString);
        context.Database.EnsureCreated();
        List<Mark> rows = [new() { Id = 1, Grade = 'A', Count = 65 }, new() { Id = 2, Grade = '5', Count = 5 }, new() { Id = 3, Grade = 'A', Count = 5 }, new() { Id = 4, Grade = '5', Count = 53 }];
        context.AddRange(rows);
        context.SaveChanges();

        foreach (var (lambda, written, code) in Conditions)
        {
            var says = rows.Where(lambda.Compile()).Select(row => row.Id.ToString()).ToList();

            // The premise: the text is the one EF Core's query has, and SQLite makes an index with it.
            StringAssert.EndsWith(context.Set<Mark>().Where(lambda).ToQueryString().Replace("\"m\".", ""), "WHERE " + written);
            database.Execute($"CREATE INDEX ix_marks ON marks (\"Id\") WHERE {written}; DROP INDEX ix_marks;");

            CollectionAssert.AreNotEqual(says, True(written), lambda.ToString());
            CollectionAssert.AreEqual(says, True(code), "The way out, over the character's code.");
        }

        List<string> True(string condition) => database.Column($"SELECT CAST(\"Id\" AS TEXT) FROM marks WHERE {condition} ORDER BY \"Id\"");
    }

    [TestMethod]
    public void The_comparison_is_refused_where_it_is_written_whatever_the_spelling()
    {
        foreach (var spelling in new SqlSpelling[] { ProbeSqliteSpelling.Instance, ProbeSqlServerSpelling.Instance })
        foreach (var (lambda, _, _) in Conditions)
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Predicate.Of(lambda, spelling), lambda.ToString()).Message, "compares a char with a number");
    }
}
