using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public readonly record struct Epoch(ulong Value);

public sealed class Trace
{
    public int Id { get; set; }
    public ulong Full { get; set; }
    public ulong? MaybeFull { get; set; }
    public Epoch Epoch { get; set; }
    public uint Xid { get; set; }
    public uint? MaybeXid { get; set; }
    public uint Command { get; set; }
    public uint? MaybeCommand { get; set; }
    public uint Oid { get; set; }
    public uint[] Xids { get; set; } = [];
    public ulong[] Fulls { get; set; } = [];
}

/// <summary>
/// A number compared with an <c>xid8</c>, a <c>cid</c> or an <c>xid</c> column (issue 701). PostgreSQL has no operator for
/// a number beside the first two, and beside an xid one for an integer alone.
/// </summary>
[TestClass]
public sealed class TransactionIdLiteralTests
{
    private static ModelOf Context(Action<ModelBuilder>? declare = null, string? connection = null)
        => Leaving.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            modelBuilder.Entity<Trace>(traces =>
            {
                traces.ToTable("traces").Property(x => x.Id).ValueGeneratedNever();
                foreach (var name in new[] { nameof(Trace.Full), nameof(Trace.MaybeFull) }) traces.Property(name).HasColumnType("xid8");
                traces.Property(x => x.Epoch).HasConversion(v => v.Value, v => new Epoch(v)).HasColumnType("xid8");
                foreach (var name in new[] { nameof(Trace.Xid), nameof(Trace.MaybeXid) }) traces.Property(name).HasColumnType("xid");
                foreach (var name in new[] { nameof(Trace.Command), nameof(Trace.MaybeCommand) }) traces.Property(name).HasColumnType("cid");
                traces.Property(x => x.Oid).HasColumnType("oid");
                traces.Property(x => x.Xids).HasColumnType("xid[]");
                traces.Property(x => x.Fulls).HasColumnType("xid8[]");
            });
            declare?.Invoke(modelBuilder);
        });

    private static string Index(Expression<Func<Trace, bool>> condition)
    {
        using var context = Context(modelBuilder => modelBuilder.Entity<Trace>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition.InMarker(), name: "probe")]));
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single(sql => sql.StartsWith("CREATE INDEX", StringComparison.Ordinal));
    }

    private static string Where(Expression<Func<Trace, bool>> condition) => Index(condition)["CREATE INDEX probe ON traces (\"Id\") WHERE ".Length..^1];

    [TestMethod]
    public void A_number_is_written_as_the_columns_type()
    {
        Assert.AreEqual("\"Full\" = '5'::xid8", Where(x => x.Full == 5));
        Assert.AreEqual("\"Full\" < '18446744073709551615'::xid8", Where(x => x.Full < ulong.MaxValue));
        Assert.AreEqual("(\"MaybeFull\" <> '5'::xid8 OR \"MaybeFull\" IS NULL)", Where(x => x.MaybeFull != 5));
        Assert.AreEqual("\"Epoch\" = '5'::xid8", Where(x => x.Epoch == new Epoch(5)));
        Assert.AreEqual("\"Epoch\" = '5'::xid8", Where(x => x.Epoch.Value == 5));
        Assert.AreEqual("coalesce(\"MaybeFull\", '5'::xid8) = '7'::xid8", Where(x => (x.MaybeFull ?? 5) == 7));
        Assert.AreEqual("\"Command\" = '5'::cid", Where(x => x.Command == 5));
        Assert.AreEqual("coalesce(\"MaybeCommand\", '5'::cid) = '7'::cid", Where(x => (x.MaybeCommand ?? 5) == 7));
        Assert.AreEqual("\"Xid\" = '4294967295'::xid", Where(x => x.Xid == uint.MaxValue));
        Assert.AreEqual("\"Xid\" = '2147483648'::xid", Where(x => x.Xid == 2147483648));
        Assert.AreEqual("\"Xids\" = ARRAY['5'::xid,'4294967295'::xid]::xid[]", Where(x => x.Xids == new[] { 5u, uint.MaxValue }));
        Assert.AreEqual("\"Fulls\" = ARRAY['5'::xid8]::xid8[]", Where(x => x.Fulls == new[] { 5ul }));
    }

    /// <summary>
    /// An xid is compared with an integer by an operator of their own, which the query of EF Core has. That text
    /// applied before, and a cast in it would build the index again and take it away from the query. Behind a <c>??</c>
    /// PostgreSQL has no type for the two.
    /// </summary>
    [TestMethod]
    public void A_number_an_integer_holds_stays_beside_an_xid()
    {
        Assert.AreEqual("\"Xid\" = 5", Where(x => x.Xid == 5));
        Assert.AreEqual("\"Xid\" = 2147483647", Where(x => x.Xid == int.MaxValue));
        Assert.AreEqual("coalesce(\"MaybeXid\", '5'::xid) = 7", Where(x => (x.MaybeXid ?? 5) == 7));
        Assert.AreEqual("coalesce(\"MaybeXid\", '4294967295'::xid) = '4294967295'::xid", Where(x => (x.MaybeXid ?? uint.MaxValue) == uint.MaxValue));
        Assert.AreEqual("\"Oid\" = 4294967295", Where(x => x.Oid == uint.MaxValue));

        using var context = Context();
        StringAssert.EndsWith(context.Set<Trace>().Where(x => x.Xid == 5).ToQueryString(), "\"Xid\" = 5");
    }

    /// <summary>Each index applies and holds the rows its lambda is true of, and the one over an xid serves EF Core's query.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void An_index_over_a_transactions_id_holds_the_rows_its_lambda_is_true_of()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        ulong[] numbers = [0, 5, 7, int.MaxValue, 2147483648, uint.MaxValue];
        List<Trace> rows = [.. numbers.Select((number, at) => new Trace
        {
            Id = at + 1, Full = number, MaybeFull = at == 2 ? null : number, Epoch = new Epoch(number), Xid = (uint)number, MaybeXid = at == 2 ? null : (uint)number,
            Command = (uint)number, MaybeCommand = at == 2 ? null : (uint)number, Xids = [(uint)number], Fulls = [number],
        })];
        using (var context = Context(connection: database.ConnectionString))
        {
            context.AddRange(rows);
            context.SaveChanges();
        }

        using var connection = database.Open();
        foreach (var number in numbers.Select(number => (uint)number))
        foreach (var condition in new Expression<Func<Trace, bool>>[]
                 {
                     x => x.Full == number, x => x.Full < number, x => x.MaybeFull != number, x => x.Epoch.Value == number, x => (x.MaybeFull ?? number) == number, x => x.Xid == number, x => x.MaybeXid != number,
                     x => (x.MaybeXid ?? number) == number, x => (x.MaybeXid ?? 5) != number, x => x.Command == number, x => (x.MaybeCommand ?? number) == number,
                 })
        {
            var create = Index(condition);
            connection.Execute(create);
            var stored = connection.Column("SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = 'probe'::regclass").Single();
            connection.Execute("DROP INDEX probe");
            Assert.AreEqual(string.Join(",", rows.Where(condition.Compile()).Select(row => row.Id)), string.Join(",", connection.Column($"SELECT \"Id\"::text FROM traces WHERE {stored} ORDER BY traces.\"Id\"")), create);
        }

        foreach (var condition in new Expression<Func<Trace, bool>>[] { x => x.Xids == new[] { 5u }, x => x.Fulls == new[] { 5ul } })
        {
            connection.Execute(Index(condition));
            connection.Execute("DROP INDEX probe");
            Assert.AreEqual("2", string.Join(",", connection.Column($"SELECT \"Id\"::text FROM traces WHERE {Where(condition)}")));
        }

        // As a key too, for the method that has a class for the types.
        using (var hashed = Context(modelBuilder => modelBuilder.Entity<Trace>().DeclarePostgres(pg => [pg.Hash(x => x.MaybeXid ?? 5, name: "hash_xid"), pg.Hash(x => x.MaybeCommand ?? 5, name: "hash_cid")])))
            foreach (var create in hashed.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(hashed)).Sql().Where(sql => sql.StartsWith("CREATE INDEX", StringComparison.Ordinal)))
                connection.Execute(create);
        CollectionAssert.AreEquivalent(new[] { "hash_cid", "hash_xid" }, connection.Column("SELECT indexname::text FROM pg_indexes WHERE indexname LIKE 'hash%'").ToArray());

        connection.Execute(Index(x => x.Xid == 5));
        connection.Execute("SET enable_seqscan = off");
        using (var context = Context())
            Assert.IsTrue(connection.Column("EXPLAIN " + context.Set<Trace>().Where(x => x.Xid == 5).ToQueryString()).Any(line => line.Contains("probe", StringComparison.Ordinal)));

        // The premise: with the cast it would not.
        connection.Execute("DROP INDEX probe");
        connection.Execute(Index(x => x.Xid == 5).Replace("= 5", "= '5'::xid"));
        using (var context = Context())
            Assert.IsFalse(connection.Column("EXPLAIN " + context.Set<Trace>().Where(x => x.Xid == 5).ToQueryString()).Any(line => line.Contains("probe", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A record: an xid and a cid have no order, and a cid has an <c>=</c> and no <c>&lt;&gt;</c>. Such a condition is the
    /// server's to reject (#560).
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void An_operator_an_xid_or_a_cid_does_not_have_is_the_servers_to_reject()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        using var connection = database.Open();
        foreach (var condition in new Expression<Func<Trace, bool>>[] { x => x.Xid < 5, x => x.Xid > uint.MaxValue, x => x.Command < 5, x => x.Command != 5, x => x.MaybeCommand != 5 })
            Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(Index(condition))).SqlState);
    }

    /// <summary>
    /// A record: C# widens a <c>uint</c> that is compared with a <c>long</c> or a <c>ulong</c>, the widening is written as
    /// EF Core's query writes it, and PostgreSQL has no cast from an xid or a cid to either type (#719). The query is
    /// rejected with the same code, so no other text is written. An oid has the cast to a <c>bigint</c> and none to the
    /// <c>numeric</c> a <c>ulong</c> is. A <c>uint</c> in the lambda is the way round it.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void An_xid_or_a_cid_compared_with_a_wider_number_is_the_servers_to_reject()
    {
        long five = 5;
        ulong wide = 5;
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        using var connection = database.Open();
        using var context = Context(connection: database.ConnectionString);
        foreach (var (condition, written) in new (Expression<Func<Trace, bool>>, string)[]
                 {
                     (x => x.Xid == five, "CAST(\"Xid\" AS bigint) = 5"), (x => x.Xid == 5L, "CAST(\"Xid\" AS bigint) = 5"), (x => x.Xid > five, "CAST(\"Xid\" AS bigint) > 5"),
                     (x => x.MaybeXid != five, "(CAST(\"MaybeXid\" AS bigint) <> 5 OR \"MaybeXid\" IS NULL)"), (x => x.Command == five, "CAST(\"Command\" AS bigint) = 5"),
                     (x => x.Xid == wide, "CAST(\"Xid\" AS numeric(20,0)) = 5.0"), (x => x.Xid == 5UL, "CAST(\"Xid\" AS numeric(20,0)) = 5.0"), (x => x.Command == wide, "CAST(\"Command\" AS numeric(20,0)) = 5.0"),
                     (x => x.Oid == wide, "CAST(\"Oid\" AS numeric(20,0)) = 5.0"),
                 })
        {
            Assert.AreEqual(written, Where(condition));
            Assert.AreEqual("42846", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(Index(condition))).SqlState, written);
            Assert.AreEqual("42846", Assert.ThrowsExactly<PostgresException>(() => context.Set<Trace>().Where(condition).ToList()).SqlState, $"EF Core's query, {written}");
        }

        context.AddRange(new Trace { Id = 1, Xid = 5, Command = 5, Oid = 5 }, new Trace { Id = 2, Xid = 6, Command = 6, Oid = 6 });
        context.SaveChanges();
        uint narrow = 5;
        foreach (var condition in new Expression<Func<Trace, bool>>[] { x => x.Xid == narrow, x => x.Command == narrow, x => x.Oid == narrow, x => x.Oid == five })
        {
            connection.Execute(Index(condition));
            connection.Execute("DROP INDEX probe");
            Assert.AreEqual("1", string.Join(",", connection.Column($"SELECT \"Id\"::text FROM traces WHERE {Where(condition)}")));
            Assert.AreEqual(1, context.Set<Trace>().Where(condition).Select(row => row.Id).Single(), $"EF Core's query, {Where(condition)}");
        }
    }
}
