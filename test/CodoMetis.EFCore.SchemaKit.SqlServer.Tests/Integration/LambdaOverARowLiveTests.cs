using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.OverARow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// The rows a condition the package's spelling writes is true of on SQL Server, beside the rows its
/// lambda is true of in C# (issues 549, 550 and 518): the table of the PostgreSQL package's twin.
/// Most of it is no filter SQL Server takes, so the condition is asked in a query.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class LambdaOverARowLiveTests
{
    private sealed class Lines(string connection) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlServer(connection);

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Line>(lines =>
        {
            lines.ToTable("lines");
            LedgerLines.Configure(lines);
        });
    }

    private static string InTheDatabase(LiveDatabase database, SqlConnection connection, RowCase row)
    {
        using var context = new Lines(database.ConnectionString);
        connection.Execute("TRUNCATE TABLE lines");
        for (var i = 0; i < row.Rows.Length; i++) row.Rows[i].Id = i + 1;
        context.AddRange(row.Rows);
        context.SaveChanges();

        return string.Join(",", connection.Column($"SELECT [Id] FROM [lines] WHERE {Spelled.Condition(row.Condition, LedgerLines.Configure)} ORDER BY [Id]"));
    }

    [TestMethod]
    public void A_condition_is_true_of_the_rows_its_lambda_is_true_of()
    {
        using var database = new LiveDatabase();
        using (var context = new Lines(database.ConnectionString)) context.Database.EnsureCreated();
        using var connection = database.Open();

        List<string> differ = [];
        foreach (var row in LedgerLines.Alike)
            if (InTheDatabase(database, connection, row) is var found && found != row.InCSharp)
                differ.Add($"{row}: true of {row.InCSharp} in C#, and of {found} on the server");

        Assert.IsEmpty(differ, string.Join("\n", differ));
    }

    private static readonly Guid FromTheLastGroup = new("00000000-0000-0000-0000-000000000001");

    /// <summary>A row of bytes (#702).</summary>
    private sealed class Token
    {
        public int Id { get; set; }
        public byte[] Hash { get; set; } = [];
    }

    private sealed class Tokens(string connection, bool declared) : DbContext
    {
        public static readonly byte[] One = [1];

        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlServer(connection, o => o.UseSchemaKit()).EnableServiceProviderCaching(false);

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Token>(token =>
        {
            token.ToTable("tokens").Property(x => x.Id).ValueGeneratedNever();
            token.Property(x => x.Hash).HasColumnType("varbinary(8)");
            if (declared) token.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: x => x.Hash == One, name: "IX_tokens_one")]);
        });
    }

    /// <summary>A record of the page (#702): SQL Server passes over zeros at the end of bytes, in the filter of an index too.</summary>
    [TestMethod]
    public void Zeros_at_the_end_of_bytes_are_passed_over()
    {
        using var database = new LiveDatabase();
        using (var context = new Tokens(database.ConnectionString, declared: true))
        {
            context.Database.EnsureCreated();
            context.AddRange(new Token { Id = 1, Hash = [1] }, new Token { Id = 2, Hash = [1, 0] }, new Token { Id = 3, Hash = [1, 0, 0] }, new Token { Id = 4, Hash = [2] });
            context.SaveChanges();
        }

        using var connection = database.Open();
        var filter = connection.Column("SELECT filter_definition FROM sys.indexes WHERE name = 'IX_tokens_one'").Single();
        Assert.AreEqual("1,2,3", string.Join(",", connection.Column($"SELECT [Id] FROM [tokens] WHERE {filter} ORDER BY [Id]")));
        Assert.AreEqual("3", connection.Column("SELECT CONVERT(nvarchar(20), p.rows) FROM sys.partitions p JOIN sys.indexes i ON i.object_id = p.object_id AND i.index_id = p.index_id WHERE i.name = 'IX_tokens_one'").Single());
    }

    /// <summary>
    /// Records, each a sentence of a page (#551): the condition is the one EF Core's query has, and
    /// SQL Server answers it otherwise than C#.
    /// </summary>
    [TestMethod]
    public void Where_SQL_Server_answers_otherwise_than_CSharp()
    {
        (string Cause, RowCase Row, string InTheDatabase)[] records =
        [
            ("a text is compared by the collation, which passes over case", new(x => x.Code == "Active", new Line { Code = "ACTIVE" }, new Line { Code = "Active" }), "1,2"),
            ("trailing blanks are passed over", new(x => x.Code == "Active", new Line { Code = "Active " }, new Line { Code = "Active" }), "1,2"),
            ("Trim takes off blanks alone", new(x => x.Code.Trim() == "ab", new Line { Code = "\tab" }, new Line { Code = "ab" }), "2"),
            ("Length does not count trailing blanks", new(x => x.Code.Length == 1, new Line { Code = "a " }, new Line { Code = "a" }), "1,2"),
            ("a Guid is ordered from its last group (#708)", new(x => x.Key < FromTheLastGroup, new Line { Key = new Guid("00000001-0000-0000-0000-000000000000") }, new Line()), "1,2"),
            ("Replace passes over case", new(x => x.Code.Replace("A", "b") == "bb", new Line { Code = "ab" }, new Line { Code = "Ab" }), "1,2"),
        ];

        using var database = new LiveDatabase("SQL_Latin1_General_CP1_CI_AS");
        using (var context = new Lines(database.ConnectionString)) context.Database.EnsureCreated();
        using var connection = database.Open();

        foreach (var (cause, row, expected) in records)
        {
            Assert.AreNotEqual(expected, row.InCSharp, cause);
            Assert.AreEqual(expected, InTheDatabase(database, connection, row), cause);
        }
    }

    /// <summary>
    /// A record, and a sentence of the page (#696): a varchar holds the letters of its code page, and the server takes the nearest one it
    /// has for any other, in a row it stores and in the literal alike. The code page is the collation's, so nothing is refused.
    /// </summary>
    [TestMethod]
    public void A_letter_the_code_page_of_a_varchar_lacks_is_compared_as_another_one()
    {
        static void Configure(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<Line> lines)
        {
            LedgerLines.Configure(lines);
            lines.Property(x => x.Code).HasColumnType("varchar(20)");
        }

        foreach (var (collation, inTheDatabase) in new[] { ("SQL_Latin1_General_CP1_CI_AS", "1,2"), ("Polish_100_CI_AS", "2") })
        {
            using var database = new LiveDatabase(collation);
            using (var context = new Lines(database.ConnectionString)) context.Database.EnsureCreated();
            using var connection = database.Open();
            connection.Execute("ALTER TABLE lines ALTER COLUMN [Code] varchar(20) NOT NULL");

            var row = new RowCase(x => x.Code == "\u0142", new Line { Code = "l" }, new Line { Code = "\u0142" });
            Assert.AreEqual("2", row.InCSharp);
            using (var context = new Lines(database.ConnectionString))
            {
                for (var i = 0; i < row.Rows.Length; i++) row.Rows[i].Id = i + 1;
                context.AddRange(row.Rows);
                context.SaveChanges();
            }

            var condition = Spelled.Condition<Line>(row.Condition, Configure);
            Assert.AreEqual("[Code] = '\u0142'", condition);
            Assert.AreEqual(inTheDatabase, string.Join(",", connection.Column($"SELECT [Id] FROM [lines] WHERE {condition} ORDER BY [Id]")), collation);
            Assert.AreEqual(collation.StartsWith("Polish", StringComparison.Ordinal) ? "\u0142" : "l", connection.Column("SELECT CAST([Code] AS nvarchar(20)) FROM [lines] WHERE [Id] = 2").Single(), collation);
        }
    }

    /// <summary>What the page says of a collation that tells case apart (#551): it does, and a trailing blank is passed over all the same.</summary>
    [TestMethod]
    [DataRow("Latin1_General_100_CS_AS")]
    [DataRow("Latin1_General_100_BIN2")]
    public void A_collation_that_tells_case_apart_still_passes_over_a_trailing_blank(string collation)
    {
        using var database = new LiveDatabase(collation);
        using (var context = new Lines(database.ConnectionString)) context.Database.EnsureCreated();
        using var connection = database.Open();

        Assert.AreEqual("2", InTheDatabase(database, connection, new(x => x.Code == "Active", new Line { Code = "ACTIVE" }, new Line { Code = "Active" })));
        Assert.AreEqual("1,2", InTheDatabase(database, connection, new(x => x.Code == "Active", new Line { Code = "Active " }, new Line { Code = "Active" })));
    }

    /// <summary>A record: the text of a Guid is in capitals here, which only a collation that tells case apart shows (#573).</summary>
    [TestMethod]
    public void The_text_of_a_Guid_is_in_capitals()
    {
        using var database = new LiveDatabase("Latin1_General_100_CS_AS");
        using (var context = new Lines(database.ConnectionString)) context.Database.EnsureCreated();
        using var connection = database.Open();

        var row = LedgerLines.Alike.Single(one => one.ToString().Contains("0a0b0c0d", StringComparison.Ordinal));
        Assert.AreEqual("1", row.InCSharp);
        Assert.AreEqual("", InTheDatabase(database, connection, row));
    }
}
