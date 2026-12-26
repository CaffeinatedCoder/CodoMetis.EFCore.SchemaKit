using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

public sealed class Counter
{
    public int Id { get; set; }
    public TimeSpan Closes { get; set; }
}

/// <summary>
/// Records of what SQL Server has beside a <c>time</c> for the values PostgreSQL's package puts right or refuses
/// (#686). The provider's mapping drops the sign and the days here too, and nothing of this package changes it.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerTimeLiteralLiveTests
{
    private static ModelOf Context(string connection, Expression<Func<Counter, bool>>? where = null)
        => Leaving.Context(options => options.UseSqlServer(connection, o => o.UseSchemaKit()), modelBuilder => modelBuilder.Entity<Counter>(counters =>
        {
            counters.ToTable("Counters").Property(x => x.Id).ValueGeneratedNever();
            if (where is not null) counters.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: where, name: "IX_probe")]);
        }));

    [TestMethod]
    public void A_filter_with_a_value_outside_the_day_covers_the_rows_of_its_time_of_day()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(database.ConnectionString)) tables.Database.EnsureCreated();
        List<Counter> rows = [new() { Id = 1 }, new() { Id = 2, Closes = new(2, 3, 4) }, new() { Id = 3, Closes = new(5, 0, 0) }];
        using (var context = Context(database.ConnectionString))
        {
            context.AddRange(rows);
            context.SaveChanges();
        }

        foreach (var (value, literal, covered) in new[]
                 {
                     (TimeSpan.FromDays(1), "'00:00:00'", 1), (-new TimeSpan(1, 2, 3, 4), "'02:03:04'", 2), (-new TimeSpan(2, 3, 4), "'02:03:04'", 2),
                 })
        {
            using var context = Context(database.ConnectionString, x => x.Closes == value);
            var create = context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>().Single().Sql;
            StringAssert.Contains(create, $"[Closes] = {literal.Replace("'", "''")}");
            database.Execute(create);

            // C# finds the value in no row, and the column takes it in none.
            Assert.IsFalse(rows.Any(row => row.Closes == value));
            CollectionAssert.AreEqual(new[] { covered.ToString() }, database.Column($"SELECT CAST(Id AS varchar(9)) FROM Counters WHERE [Closes] = {literal}"));
            using (var saving = Context(database.ConnectionString))
            {
                saving.Add(new Counter { Id = 9, Closes = value });
                Assert.Throws<Exception>(() => saving.SaveChanges(), $"{value} was saved.");
            }

            database.Execute("DROP INDEX IX_probe ON Counters");
        }
    }
}
