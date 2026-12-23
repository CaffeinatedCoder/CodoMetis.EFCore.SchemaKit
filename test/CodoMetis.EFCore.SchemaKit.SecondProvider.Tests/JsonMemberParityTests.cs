using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Sqlite;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// A member of a JSON document on a second and a third provider (issue 208): the contract's
/// <c>ISchemaDialect.JsonMember</c> is given a container, the names, a kind and a store type, and
/// a dialect written against the public contract alone turns that into what its provider's
/// queries write. PostgreSQL's operators, SQL Server's <c>JSON_VALUE</c> and SQLite's path are
/// three spellings of one shape.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class JsonMemberParityTests
{
    public sealed class Place
    {
        public string City { get; set; } = "";
        public int Zip { get; set; }
    }

    public sealed class Prefs
    {
        public int Rank { get; set; }
        public string Theme { get; set; } = "";
        public long Big { get; set; }
        public decimal Price { get; set; }
        public Guid Key { get; set; }
        public Place Address { get; set; } = new();
    }

    public sealed class Holder
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public Prefs Prefs { get; set; } = new();
    }

    internal static Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<Holder> Holders(ModelBuilder modelBuilder)
    {
        var holders = modelBuilder.Entity<Holder>().ToTable("Holders");
        holders.ComplexProperty(x => x.Prefs, prefs => prefs.ToJson());
        return holders;
    }

    private sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Holders(modelBuilder);
    }

    private static readonly string[] Paths = ["Prefs.Rank", "Prefs.Theme", "Prefs.Big", "Prefs.Address.City", "Prefs.Address.Zip"];

    private sealed class OnSqlite : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Holders(modelBuilder).DeclareProbe([.. Paths.Select(path => new ProbeSqliteIndex(new KeyTarget.Column(path)) { Name = "IX_" + path.Replace(".", "_") })]);
    }

    private sealed class OnSqlServer : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Holders(modelBuilder).DeclareProbe(
        [
            Filtered("IX_rank", "{Prefs.Rank} > 5"),
            Filtered("IX_theme", "{Prefs.Theme} = N'dark'"),
            Filtered("IX_big", "{Prefs.Big} > CAST(5 AS bigint)"),
            Filtered("IX_price", "{Prefs.Price} > 5.5"),
            Filtered("IX_city", "{Prefs.Address.City} = N'a'"),
            Filtered("IX_zip", "{Prefs.Address.Zip} > 5"),
        ]);

        private static ProbeIndex Filtered(string name, string filter)
            => new(["Name"]) { Name = name, Where = new Predicate(SqlTemplate.FromPlaceholders(filter)) };
    }

    private static string After(string sql, string keyword) => sql[(sql.IndexOf(keyword, StringComparison.Ordinal) + keyword.Length)..].Trim();

    private static string Ordered<TValue>(DbContext context, Expression<Func<Holder, TValue>> key, string alias)
        => After(context.Set<Holder>().OrderBy(key).Select(x => x.Id).ToQueryString(), "ORDER BY ").Replace(alias, "");

    private static string Filtered(DbContext context, Expression<Func<Holder, bool>> condition, string alias)
        => After(context.Set<Holder>().Where(condition).Select(x => x.Id).ToQueryString(), "WHERE ").Replace(alias, "");

    /// <summary>On SQLite a member is a key as the query orders by it: the name, or the path from the document's root.</summary>
    [TestMethod]
    public void On_SQLite_a_member_is_written_as_the_query_writes_it()
    {
        using var bare = Contexts.Sqlite<Bare>();
        using var context = Contexts.Sqlite<OnSqlite>();
        var statements = bare.DiffTo(context).OfType<SqlOperation>().Select(o => o.Sql).ToList();

        string Key(string path)
            => After(statements.Single(sql => sql.Contains($"\"IX_{path.Replace(".", "_")}\"", StringComparison.Ordinal)), "ON \"Holders\" ").TrimEnd(';')[1..^1];

        Assert.AreEqual(Ordered(bare, x => x.Prefs.Rank, "\"h\"."), Key("Prefs.Rank"));
        Assert.AreEqual(Ordered(bare, x => x.Prefs.Theme, "\"h\"."), Key("Prefs.Theme"));
        Assert.AreEqual(Ordered(bare, x => x.Prefs.Big, "\"h\"."), Key("Prefs.Big"));
        Assert.AreEqual(Ordered(bare, x => x.Prefs.Address.City, "\"h\"."), Key("Prefs.Address.City"));
        Assert.AreEqual(Ordered(bare, x => x.Prefs.Address.Zip, "\"h\"."), Key("Prefs.Address.Zip"));
    }

    /// <summary>
    /// On SQL Server a member in a condition is what the query's condition reads, the path's
    /// literal included: the dialect writes it as the non-Unicode literal the query has (#343).
    /// SQL Server takes no function in a filtered index's
    /// condition, so this says what the dialect can write, not that such an index can be built.
    /// </summary>
    [TestMethod]
    public void On_SQL_Server_a_member_is_written_as_the_query_writes_it_with_the_paths_literal()
    {
        using var bare = Contexts.SqlServer<Bare>();
        using var context = Contexts.SqlServer<OnSqlServer>();

        // The statement is inside EXEC(N'…'), where every quote is doubled.
        var statements = bare.DiffTo(context).OfType<SqlOperation>().Select(o => o.Sql.Replace("''", "'")).ToList();

        // What stands behind WHERE, without the end of the EXEC around it, and with the path's
        // literal as the query has it.
        string Condition(string index)
        {
            var condition = After(statements.Single(sql => sql.Contains($"[{index}]", StringComparison.Ordinal)), "WHERE ").TrimEnd(';').Trim();
            return condition[..^"')".Length];
        }

        // In a template the resolver puts a member into parentheses of its own, which the query
        // does not need where the member is one operand: the same expression to the parser.
        static string Parenthesized(string query, string op)
        {
            var at = query.LastIndexOf(op, StringComparison.Ordinal);
            return $"({query[..at]}){query[at..]}";
        }

        Assert.AreEqual(Parenthesized(Filtered(bare, x => x.Prefs.Rank > 5, "[h]."), " > "), Condition("IX_rank"));
        Assert.AreEqual(Parenthesized(Filtered(bare, x => x.Prefs.Theme == "dark", "[h]."), " = "), Condition("IX_theme"));
        Assert.AreEqual(Parenthesized(Filtered(bare, x => x.Prefs.Big > 5, "[h]."), " > "), Condition("IX_big"));
        Assert.AreEqual(Parenthesized(Filtered(bare, x => x.Prefs.Price > 5.5m, "[h]."), " > "), Condition("IX_price"));
        Assert.AreEqual(Parenthesized(Filtered(bare, x => x.Prefs.Address.City == "a", "[h]."), " = "), Condition("IX_city"));
        Assert.AreEqual(Parenthesized(Filtered(bare, x => x.Prefs.Address.Zip > 5, "[h]."), " > "), Condition("IX_zip"));
    }

    public sealed class Flagged
    {
        public int Id { get; set; }
        public bool Column { get; set; }
        public Flags Flags { get; set; } = new();
    }

    public sealed class Flags
    {
        public bool Number { get; set; }
        public bool? NumberOrNone { get; set; }
    }

    private static void Stored(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<Flagged> flagged)
    {
        flagged.Property(x => x.Column).HasConversion<int>();
        flagged.ComplexProperty(x => x.Flags, flags =>
        {
            flags.ToJson();
            flags.Property(x => x.Number).HasConversion<int>();
            flags.Property(x => x.NumberOrNone).HasConversion<int?>();
        });
    }

    private sealed class FlaggedRows(DbContextOptions<FlaggedRows> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => Stored(modelBuilder.Entity<Flagged>());
    }

    /// <summary>
    /// A flag of a document that is stored as a number is negated as "not what true is stored as"
    /// by the queries of both providers, where a column is compared with what false is (issue 586):
    /// the kernel's rule, and no database's.
    /// </summary>
    [TestMethod]
    public void A_negated_flag_of_a_document_is_negated_as_the_queries_of_both_providers_negate_it()
    {
        Expression<Func<Flagged, bool>>[] conditions =
        [
            x => !x.Column, x => x.Flags.Number, x => !x.Flags.Number, x => x.Flags.Number == false, x => x.Flags.Number != true, x => !x.Flags.NumberOrNone!.Value,
            x => !x.Flags.Number && x.Id > 1,
        ];

        using var server = new FlaggedRows(new DbContextOptionsBuilder<FlaggedRows>().UseSqlServer(Contexts.OfflineSqlServer).Options);
        using var sqlite = new FlaggedRows(new DbContextOptionsBuilder<FlaggedRows>().UseSqlite(Contexts.OfflineSqlite).Options);
        foreach (var condition in conditions)
        {
            // What a member is in SQL is the dialect's to write, and the test above has it: here it is its path.
            Assert.AreEqual(
                Plain(System.Text.RegularExpressions.Regex.Replace(After(server.Set<Flagged>().Where(condition).ToQueryString(), "WHERE "), @"CAST\(JSON_VALUE\(\[f\]\.\[Flags\], '\$\.(\w+)'\) AS int\)", "{Flags.$1}").Replace("[f].", "")),
                Plain(Columns(Bound.Where(condition, Stored), "[$1]")), condition.ToString());
            Assert.AreEqual(
                Plain(System.Text.RegularExpressions.Regex.Replace(After(sqlite.Set<Flagged>().Where(condition).ToQueryString(), "WHERE "), @"""f""\.""Flags"" ->> '(\w+)'", "{Flags.$1}").Replace("\"f\".", "")),
                Plain(Columns(Bound.Where(condition, Stored, ProbeSqliteSpelling.Instance), "\"$1\"")), condition.ToString());
        }

        static string Columns(string template, string column) => System.Text.RegularExpressions.Regex.Replace(template, @"\{(\w+)\}", column);

        // The kernel puts parentheses around a group and a comparison with its null test.
        static string Plain(string sql) => sql.StartsWith('(') && sql.EndsWith(')') ? sql[1..^1] : sql;
    }

    /// <summary>
    /// A column type stated for a member is in the snapshot on these providers too (issue 553):
    /// the member is the query's expression on both sides, and the diff between them is empty.
    /// </summary>
    [TestMethod]
    public void A_member_with_a_stated_column_type_is_the_querys_on_the_model_and_on_its_snapshot()
    {
        using var server = Contexts.SqlServer<StatedMemberModels.StatedOnSqlServer>();
        using var sqlite = Contexts.Sqlite<StatedMemberModels.StatedOnSqlite>();

        var rank = Ordered(server, x => x.Prefs.Rank, "[h].");
        StringAssert.Contains(rank, "AS bigint)");
        foreach (var (context, members) in new (DbContext, string[])[]
                 {
                     (server, [rank, Ordered(server, x => x.Prefs.Price, "[h].")]),
                     (sqlite, [Ordered(sqlite, x => x.Prefs.Rank, "\"h\".")]),
                 })
        {
            var differ = context.GetService<IMigrationsModelDiffer>();
            var snapshot = context.Snapshot();
            foreach (var model in new[] { context.Relational(), snapshot })
            {
                var statements = differ.GetDifferences(null, model).OfType<SqlOperation>().Select(o => o.Sql.Replace("''", "'")).ToList();
                foreach (var member in members)
                    Assert.IsTrue(statements.Exists(sql => sql.Contains(member, StringComparison.Ordinal)), $"{member} in {string.Join("\n", statements)}");
            }

            Assert.IsEmpty(differ.GetDifferences(snapshot, context.Relational()));
            Assert.IsEmpty(differ.GetDifferences(context.Relational(), snapshot));
        }
    }

    /// <summary>
    /// A long as a decimal is <c>decimal(20,0)</c> to SQL Server's queries and <c>decimal</c> to the
    /// snapshot, as it is on PostgreSQL (issue 553): refused with the type to state, which is taken.
    /// </summary>
    [TestMethod]
    public void On_SQL_Server_a_member_whose_type_the_snapshot_does_not_keep_is_refused_with_the_type_to_state()
    {
        Refused<StatedMemberModels.BigAsADecimal, StatedMemberModels.BigAsTheWholeDecimal>("decimal(20,0)", part => Ordered(part, x => x.Prefs.Big, "[h]."));
    }

    /// <summary>
    /// EF Core writes <c>HasPrecision(12, 0)</c> into the snapshot as <c>HasPrecision(12)</c>, and a
    /// decimal with a precision alone has a scale of 2 on SQL Server: the snapshot would keep two
    /// decimal places the model has not.
    /// </summary>
    [TestMethod]
    public void On_SQL_Server_a_member_with_a_scale_of_0_is_refused_with_the_type_to_state()
        => Refused<StatedMemberModels.PriceWithNoScale, StatedMemberModels.PriceWithNoScaleStated>("decimal(12,0)", part => Ordered(part, x => x.Prefs.Price, "[h]."));

    private static void Refused<TPart, TWhole>(string type, Func<DbContext, string> query) where TPart : ITestModel where TWhole : ITestModel
    {
        using var part = Contexts.SqlServer<TPart>();
        var differ = part.GetService<IMigrationsModelDiffer>();
        var finding = (SchemaDiagnostic.JsonMemberTypeNotKept)Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(null, part.Relational())).Diagnostics.Single();

        StringAssert.Contains(query(part), $"AS {finding.StoreType})", "the query");
        Assert.AreEqual(type, finding.StoreType);

        using var whole = Contexts.SqlServer<TWhole>();
        Assert.IsEmpty(whole.GetService<IMigrationsModelDiffer>().GetDifferences(whole.Snapshot(), whole.Relational()));
        Assert.IsEmpty(whole.GetService<IMigrationsModelDiffer>().GetDifferences(whole.Relational(), whole.Snapshot()));
    }

    /// <summary>Without a dialect of its own a provider has the kernel's, which has no answer for a member.</summary>
    [TestMethod]
    public void The_kernels_own_dialect_writes_no_member()
    {
        using var bare = Contexts.Sqlite<Bare>(dialect: false);
        using var context = Contexts.Sqlite<OnSqlite>(dialect: false);

        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => bare.DiffTo(context));
        StringAssert.Contains(refusal.Message, "no SchemaKit package for this provider says it");
    }
}
