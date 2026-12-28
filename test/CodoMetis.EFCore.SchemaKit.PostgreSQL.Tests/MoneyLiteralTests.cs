using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public readonly record struct Balance(decimal Value);

public sealed class Purse
{
    public int Id { get; set; }
    public decimal Cash { get; set; }
    public decimal? Owed { get; set; }
    public Balance Rest { get; set; }
    public decimal[] Coins { get; set; } = [];
    public decimal Exact { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>
/// A negative amount compared with a <c>money</c> column (issue 687). Npgsql's mapping writes
/// <c>-5.5::money</c>, and a cast binds closer than the sign: PostgreSQL looks for the negation of a
/// money, which it does not have. EF Core's query for the lambda has the same literal and fails too.
/// </summary>
[TestClass]
public sealed class MoneyLiteralTests
{
    private static ModelOf Context(Action<ModelBuilder>? declare = null, string? connection = null)
        => Leaving.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Purse>(purses =>
            {
                purses.ToTable("purses").Property(x => x.Id).ValueGeneratedNever();
                purses.Property(x => x.Cash).HasColumnType("money");
                purses.Property(x => x.Owed).HasColumnType("money");
                purses.Property(x => x.Rest).HasConversion(v => v.Value, v => new Balance(v)).HasColumnType("money");
                purses.Property(x => x.Coins).HasColumnType("money[]");
            });
            declare?.Invoke(modelBuilder);
        });

    private static string Guard(Expression<Func<Purse, bool>> condition, string note = "text")
    {
        using var context = Context(modelBuilder =>
        {
            modelBuilder.Entity<Purse>().Property(x => x.Note).HasColumnType(note);
            modelBuilder.Entity<Purse>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: condition.InMarker())]);
        });
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single(sql => sql.StartsWith("CREATE TRIGGER", StringComparison.Ordinal));
    }

    [TestMethod]
    public void A_negative_amount_is_cast_with_its_sign()
    {
        StringAssert.Contains(Guard(x => x.Cash > -5.5m), "WHEN (OLD.\"Cash\" > (-5.5)::money)");
        StringAssert.Contains(Guard(x => x.Owed == -5m), "WHEN (OLD.\"Owed\" = (-5.0)::money)");
        StringAssert.Contains(Guard(x => x.Rest == new Balance(-5.5m)), "WHEN (OLD.\"Rest\" = (-5.5)::money)");
        StringAssert.Contains(Guard(x => x.Coins == new[] { -5.5m, 5.5m, -1m }), "WHEN (OLD.\"Coins\" = ARRAY[(-5.5)::money,5.5::money,(-1.0)::money]::money[])");
    }

    /// <summary>What the server reads as it is meant keeps the literal EF Core's query has.</summary>
    [TestMethod]
    public void Every_other_literal_is_untouched()
    {
        StringAssert.Contains(Guard(x => x.Cash > 5.5m), "WHEN (OLD.\"Cash\" > 5.5::money)");
        StringAssert.Contains(Guard(x => x.Cash > 0m), "WHEN (OLD.\"Cash\" > 0.0::money)");
        StringAssert.Contains(Guard(x => x.Exact > -5.5m), "WHEN (OLD.\"Exact\" > -5.5)");
        StringAssert.Contains(Guard(x => x.Note == "-5.5::money"), "WHEN (OLD.\"Note\" = '-5.5::money')");
        // A text in a domain whose name begins like the type's.
        StringAssert.Contains(Guard(x => x.Note == "-5.5::money", note: "money_note"), "WHEN (OLD.\"Note\" = '-5.5::money')");
    }

    /// <summary>
    /// Beside the member of a value object and behind a <c>??</c> the package wrote a plain number, for which a money has no
    /// operator (issue 690). It is the text the mapping has beside the property, <c>5.0::money</c> for 5.
    /// </summary>
    [TestMethod]
    public void An_amount_beside_a_member_or_behind_a_fallback_is_a_money_too()
    {
        foreach (var amount in new[] { 0m, 5m, 5.5m, -5.5m, 1.10m })
        {
            var beside = Guard(x => x.Cash > amount);
            var literal = beside[(beside.IndexOf("> ", StringComparison.Ordinal) + 2)..beside.IndexOf(") EXECUTE", StringComparison.Ordinal)];
            StringAssert.EndsWith(literal, "::money");
            StringAssert.Contains(Guard(x => x.Rest.Value > amount), $"WHEN (OLD.\"Rest\" > {literal})");
            StringAssert.Contains(Guard(x => amount != x.Rest.Value), $"WHEN ({literal} <> OLD.\"Rest\")");
            StringAssert.Contains(Guard(x => (x.Owed ?? amount) > 5.5m), $"WHEN (coalesce(OLD.\"Owed\", {literal}) > 5.5::money)");
            StringAssert.Contains(Guard(x => (x.Owed ?? x.Cash) > amount), $"WHEN (coalesce(OLD.\"Owed\", OLD.\"Cash\") > {literal})");
        }
    }

    /// <summary>
    /// An amount the column cuts is refused before it is written as a money (issue 696): cast first, <c>1.234::money</c> is 1.23 to
    /// the server, and the guard would keep the rows that hold that. As a plain number it was rejected.
    /// </summary>
    [TestMethod]
    public void An_amount_the_column_cuts_is_refused_on_every_route_and_not_cast()
    {
        foreach (var (condition, path) in new (Expression<Func<Purse, bool>>, string)[]
                 {
                     (x => x.Cash == 1.234m, "Cash"), (x => x.Rest == new Balance(1.234m), "Rest"), (x => x.Rest.Value == 1.234m, "Rest.Value"), (x => 1.234m < x.Rest.Value, "Rest.Value"),
                     (x => (x.Owed ?? 1.234m) == 1m, "Owed"), (x => (x.Owed ?? 1m) == 1.234m, "Owed"), (x => (x.Owed ?? x.Cash) > 1.234m, "Owed"), (x => x.Coins == new[] { 1m, 1.234m }, "Coins"),
                 })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Guard(condition), condition.ToString()).Message, $"'{path}' on Purse cannot be written as that column stores it: a column of the type 'money");
        Assert.ThrowsExactly<NotSupportedException>(() => Guard(x => x.Rest.Value < decimal.MaxValue));
    }

    /// <summary>A domain's name does not say what it is over, and a ?? of a money and a numeric has no type of its columns: both stay as they were.</summary>
    [TestMethod]
    public void An_amount_beside_a_domain_or_beside_two_types_is_untouched()
    {
        using var context = Context(modelBuilder =>
        {
            modelBuilder.Entity<Purse>().Property(x => x.Rest).HasColumnType("cash_amount");
            modelBuilder.Entity<Purse>().DeclarePostgres(pg => [pg.DeleteGuard("rc_domain", when: x => Sql.Unchecked(x.Rest.Value > 5.5m)), pg.DeleteGuard("rc_two", when: x => (x.Owed ?? x.Exact) > 5.5m)]);
        });
        var written = string.Join("\n", context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql());
        StringAssert.Contains(written, "WHEN (OLD.\"Rest\" > 5.5)");
        StringAssert.Contains(written, "WHEN (coalesce(OLD.\"Owed\", OLD.\"Exact\") > 5.5)");
    }

    /// <summary>A record: when it fails, Npgsql casts the amount with its sign, and nothing is left to write here.</summary>
    [TestMethod]
    public void EF_Cores_query_has_the_sign_ahead_of_the_cast()
    {
        using var context = Context();
        StringAssert.EndsWith(context.Set<Purse>().Where(x => x.Cash > -5.5m).ToQueryString(), "\"Cash\" > -5.5::money");
    }

    /// <summary>The guard keeps the rows its lambda is true of, and the literal as it was is no statement the server takes.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_guard_with_a_negative_amount_keeps_the_rows_its_lambda_is_true_of()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        decimal[] amounts = [-6m, -5.5m, -5.49m, 0m, 5.5m];
        List<Purse> rows = [.. amounts.Select((amount, at) => new Purse { Id = at + 1, Cash = amount, Owed = at == 3 ? null : amount, Rest = new Balance(amount), Coins = [amount] })];
        using (var context = Context(connection: database.ConnectionString))
        {
            context.AddRange(rows);
            context.SaveChanges();
        }

        using var connection = database.Open();
        foreach (var condition in new Expression<Func<Purse, bool>>[] { x => x.Cash > -5.5m, x => x.Cash == -5.5m, x => x.Owed != -5.5m, x => x.Owed <= -5.5m, x => x.Rest == new Balance(-5.5m), x => x.Cash > 5m,
                     x => x.Rest.Value > -5.5m, x => x.Rest.Value == 5.5m, x => x.Rest.Value != 0m, x => (x.Owed ?? -5.5m) == -5.5m, x => (x.Owed ?? 5m) >= 5m })
        {
            var create = Guard(condition);
            using var transaction = connection.BeginTransaction();
            connection.Execute(create);
            var kept = rows.Where(row => IsKept(transaction, row.Id)).Select(row => row.Id);
            Assert.AreEqual(string.Join(",", rows.Where(condition.Compile()).Select(row => row.Id)), string.Join(",", kept), create);
        }

        // C# compares two arrays by reference: the row is the one whose elements are the lambda's.
        using (var transaction = connection.BeginTransaction())
        {
            connection.Execute(Guard(x => x.Coins == new[] { -5.5m }));
            Assert.AreEqual("2", string.Join(",", rows.Where(row => IsKept(transaction, row.Id)).Select(row => row.Id)));
        }

        Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(Guard(x => x.Cash > -5.5m).Replace("(-5.5)::", "-5.5::"))).SqlState);

        bool IsKept(NpgsqlTransaction transaction, int id)
        {
            transaction.Save("before");
            try
            {
                connection.Execute($"DELETE FROM purses WHERE \"Id\" = {id}");
                return false;
            }
            catch (PostgresException refused) when (refused.SqlState == PostgresErrorCodes.CheckViolation)
            {
                transaction.Rollback("before");
                return true;
            }
        }
    }

    /// <summary>A record: no index takes an amount in its condition, whatever its sign, since a number is cast to money by the session's settings.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void An_index_takes_no_amount_in_its_condition()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        using var connection = database.Open();

        foreach (var condition in new Expression<Func<Purse, bool>>[] { x => x.Cash > -5.5m, x => x.Cash > 5.5m })
        {
            using var context = Context(modelBuilder => modelBuilder.Entity<Purse>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: "ix")]));
            var create = context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single(sql => sql.StartsWith("CREATE INDEX", StringComparison.Ordinal));
            Assert.AreEqual("42P17", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(create), create).SqlState);
        }
    }
}
