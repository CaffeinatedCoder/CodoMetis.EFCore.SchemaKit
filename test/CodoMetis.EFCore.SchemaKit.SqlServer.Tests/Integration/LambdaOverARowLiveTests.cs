using System.Data.SqlTypes;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.OverARow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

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

    /// <summary>A row of a table whose column holds a null the model says nothing of, or a text for one.</summary>
    private sealed class Person
    {
        public int Id { get; set; }
        public string? Nick { get; set; }
    }

    private sealed class NullAsBlank() : ValueConverter<string?, string?>(v => v ?? "", v => v == "" ? null : v, convertsNulls: true);

    private sealed class People(string connection, Action<EntityTypeBuilder<Person>> model, Expression<Func<Person, bool>>? where = null) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseSqlServer(connection, o => o.UseSchemaKit()).EnableServiceProviderCaching(false).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Person>(person =>
        {
            person.ToTable("people").Property(x => x.Id).ValueGeneratedNever();
            person.Property(x => x.Nick).HasMaxLength(50);
            model(person);
            if (where is not null) person.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: where, name: "IX_people")]);
        });

        public string Rows(Expression<Func<Person, bool>> condition) => string.Join(",", Set<Person>().Where(condition).Select(x => x.Id).ToList().Order());

        public string InCSharp(Expression<Func<Person, bool>> condition) => string.Join(",", Set<Person>().AsNoTracking().AsEnumerable().Where(condition.Compile()).Select(x => x.Id).Order());
    }

    /// <summary>The rows the declared index covers, by the filter the server holds.</summary>
    private static string Covered(LiveDatabase database, Action<EntityTypeBuilder<Person>> model, Expression<Func<Person, bool>> condition)
    {
        using var context = new People(database.ConnectionString, model, condition);
        database.Execute(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Sql().Single(sql => sql.Contains("IX_people", StringComparison.Ordinal)));
        var filter = database.Column("SELECT filter_definition FROM sys.indexes WHERE name = 'IX_people'").Single();
        database.Execute("DROP INDEX [IX_people] ON [people]");
        return string.Join(",", database.Column($"SELECT [Id] FROM [people] WHERE {filter} ORDER BY [Id]"));
    }

    /// <summary>A record of the page (#739): a converter that converts nulls leaves none in the column, and a null test asks the column. EF Core's query answers alike.</summary>
    [TestMethod]
    public void With_a_converter_that_converts_nulls_no_row_is_null()
    {
        static void Model(EntityTypeBuilder<Person> person) => person.Property(x => x.Nick).HasConversion(new NullAsBlank());

        using var database = new LiveDatabase();
        using var context = new People(database.ConnectionString, Model);
        context.Database.EnsureCreated();
        context.AddRange(new Person { Id = 1, Nick = "a" }, new Person { Id = 2 }, new Person { Id = 3, Nick = "b" });
        context.SaveChanges();

        foreach (var (condition, inCSharp, inTheDatabase) in new (Expression<Func<Person, bool>>, string, string)[] { (x => x.Nick == null, "2", ""), (x => x.Nick != null, "1,3", "1,2,3"), (x => x.Nick == "a", "1", "1") })
        {
            Assert.AreEqual(inCSharp, context.InCSharp(condition), condition.ToString());
            Assert.AreEqual(inTheDatabase, context.Rows(condition), condition.ToString());
            Assert.AreEqual(inTheDatabase, Covered(database, Model, condition), condition.ToString());
        }

        Assert.AreEqual("2", Covered(database, Model, x => Sql.Raw<bool>("{Nick} = ''")));
    }

    /// <summary>
    /// A record of the page (#736): for a table somebody else makes, the condition is written for the column the model says.
    /// The row with a null it says there is none of is left out, in EF Core's query too, which cannot read that row.
    /// </summary>
    [TestMethod]
    public void On_a_table_excluded_from_migrations_the_condition_is_the_models_and_not_the_tables()
    {
        static void Model(EntityTypeBuilder<Person> person)
        {
            person.ToTable("people", table => table.ExcludeFromMigrations());
            person.Property(x => x.Nick).IsRequired();
        }

        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE [people] ([Id] int PRIMARY KEY, [Nick] nvarchar(50) NULL); INSERT INTO [people] VALUES (1, N'a'), (2, N'b'), (3, NULL)");
        using var context = new People(database.ConnectionString, Model);

        Assert.AreEqual("2", Covered(database, Model, x => x.Nick != "a"));
        Assert.AreEqual("2", context.Rows(x => x.Nick != "a"));
        Assert.ThrowsExactly<SqlNullValueException>(() => context.Set<Person>().ToList());
    }

    /// <summary>
    /// A record of the page (#722): <c>LOWER</c> and <c>UPPER</c> go by the collation, and a Turkish one has its own small letter for I.
    /// EF Core's query answers alike.
    /// </summary>
    [TestMethod]
    public void ToLower_and_ToUpper_follow_the_collation()
    {
        foreach (var (collation, lower, upper) in new[] { ("Turkish_100_CS_AS", "", ""), ("Latin1_General_100_CS_AS", "1", "2") })
        {
            using var database = new LiveDatabase(collation);
            using var context = new Lines(database.ConnectionString);
            context.Database.EnsureCreated();
            using var connection = database.Open();

            foreach (var (row, inTheDatabase) in new[]
                     {
                         (new RowCase(x => x.Code.ToLower() == "title", new Line { Code = "TITLE" }, new Line { Code = "x" }), lower),
                         (new RowCase(x => x.Code.ToUpper() == "TITLE", new Line { Code = "x" }, new Line { Code = "title" }), upper),
                     })
            {
                Assert.AreNotEqual("", row.InCSharp);
                Assert.AreEqual(inTheDatabase, InTheDatabase(database, connection, row), $"{row} under {collation}");
                Assert.AreEqual(inTheDatabase, string.Join(",", context.Set<Line>().Where(row.Condition).Select(x => x.Id)), $"EF Core's query, {row} under {collation}");
            }
        }
    }

    /// <summary>A row with a <c>char</c> and a text as they are and through a converter.</summary>
    private sealed class Graded
    {
        public int Id { get; set; }
        public char Plain { get; set; }
        public char Number { get; set; }
        public char Next { get; set; }
        public char Digit { get; set; }
        public string Text { get; set; } = "";
        public string Prefixed { get; set; } = "";
        public GradedDocument Document { get; set; } = new();
    }

    private sealed class GradedDocument
    {
        public char Letter { get; set; }
    }

    private sealed class Grades(string connection, Action<EntityTypeBuilder<Graded>> model) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlServer(connection);

        protected override void OnModelCreating(ModelBuilder modelBuilder) => model(modelBuilder.Entity<Graded>());
    }

    /// <summary>
    /// A comparison of which one side alone is cast to <c>object</c> is refused (#798, #801, #807): EF Core's query finds the rows C#
    /// says or the object's, by the column's converter and by what the value is held as. With both sides cast, with none, and beside a
    /// variable that is an <c>object</c>, it finds the object's.
    /// </summary>
    [TestMethod]
    public void A_cast_to_object_on_one_side_is_refused_and_what_is_taken_finds_the_rows_of_EF_Cores_query()
    {
        static void Model(EntityTypeBuilder<Graded> graded)
        {
            graded.ToTable("graded").Property(x => x.Id).ValueGeneratedNever();
            graded.Property(x => x.Number).HasConversion<int>();
            graded.Property(x => x.Next).HasConversion(v => (char)(v + 1), v => (char)(v - 1));
            graded.Property(x => x.Digit).HasConversion(v => (decimal)(v - '0'), v => (char)((int)v + '0')).HasPrecision(18, 2);
            graded.Property(x => x.Prefixed).HasConversion(v => "p" + v, v => v.Substring(1));
            graded.ComplexProperty(x => x.Document, document => document.ToJson().Property(x => x.Letter).HasConversion<int>());
        }

        var text = "A";
        object boxed = "A";
        IEnumerable<char> chars = "A";
#pragma warning disable CS0252, CS0253 // Two references are compared on purpose. The compiler warns of a variable that is an object, and not of a cast by hand.
        (Expression<Func<Graded, bool>> Lambda, bool IsRefused, string Rows)[] rows =
        [
            // The query finds what C# says, and the object would not.
            (x => (object)x.Number == "A", true, ""), (x => (object)x.Number != "A", true, "1,2"), (x => (object)x.Number != text, true, "1,2"), (x => (object)x.Next != text, true, "1,2"), (x => (object)x.Digit != "5", true, "1,2"), (x => (object)x.Document.Letter != "A", true, "1,2"),
            (x => (object)x.Prefixed == "A", true, ""), (x => (object)x.Prefixed != text, true, "1,2"), (x => x.Prefixed != (object)"A", true, "1,2"), (x => x.Prefixed != (object)text, true, "1,2"),
            (x => (object)x.Number != chars, true, "1,2"), (x => (object)x.Plain != chars, true, "1,2"), (x => (object)x.Text != chars, true, "1,2"), (x => (object)x.Prefixed != chars, true, "1,2"),

            // It finds the object's, which is the price of one rule.
            (x => (object)x.Plain == "A", true, "1"), (x => (object)x.Plain != text, true, "2"), (x => (object)x.Text != "A", true, "2"), (x => x.Text != (object)text, true, "2"),

            (x => (object)x.Number != (object)"A", false, "2"), (x => (object)x.Number == (object)text, false, "1"), (x => (object)x.Next != (object)"A", false, "2"), (x => (object)x.Plain != (object)"A", false, "2"),
            (x => (object)x.Text != (object)"A", false, "2"), (x => (object)x.Prefixed != (object)text, false, "2"), (x => x.Prefixed != boxed, false, "2"), (x => x.Text != boxed, false, "2"), (x => x.Prefixed != "A", false, "2"), (x => x.Number != 'A', false, "2"),
            (x => (object?)x.Text != null, false, "1,2"),
        ];
#pragma warning restore CS0252, CS0253

        using var database = new LiveDatabase();
        using var context = new Grades(database.ConnectionString, Model);
        context.Database.EnsureCreated();
        context.AddRange(new Graded { Id = 1, Plain = 'A', Number = 'A', Next = 'A', Digit = '5', Text = "A", Prefixed = "A", Document = { Letter = 'A' } }, new Graded { Id = 2, Plain = 'B', Number = 'B', Next = 'B', Digit = '6', Text = "B", Prefixed = "B", Document = { Letter = 'B' } });
        context.SaveChanges();
        using var connection = database.Open();
        foreach (var (lambda, isRefused, found) in rows)
        {
            Assert.AreEqual(found, string.Join(",", context.Set<Graded>().Where(lambda).Select(x => x.Id).OrderBy(id => id)), $"EF Core's query, {lambda}");
            if (isRefused)
                StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Spelled.Condition(lambda, Model), lambda.ToString()).Message, "casts one side alone to object", lambda.ToString());
            else
                Assert.AreEqual(found, string.Join(",", connection.Column($"SELECT [Id] FROM [graded] WHERE {Spelled.Condition(lambda, Model)} ORDER BY [Id]")), lambda.ToString());
        }
    }

    /// <summary>A row of numbers and a char, each stored through a converter of EF Core's (#749, #784).</summary>
    private sealed class Parcel
    {
        public int Id { get; set; }
        public double Ratio { get; set; }
        public float Share { get; set; }
        public decimal Exact { get; set; }
        public char Grade { get; set; }
        public string Code { get; set; } = "";
    }

    private sealed class Parcels(string connection, Expression<Func<Parcel, bool>>? where = null) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseSqlServer(connection, o => o.UseSchemaKit()).EnableServiceProviderCaching(false).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Parcel>(parcel =>
        {
            parcel.ToTable("parcels").Property(x => x.Id).ValueGeneratedNever();
            parcel.Property(x => x.Ratio).HasConversion<decimal>().HasColumnType("decimal(18,2)");
            parcel.Property(x => x.Share).HasConversion<decimal>().HasColumnType("decimal(18,2)");
            parcel.Property(x => x.Exact).HasColumnType("decimal(18,2)");
            parcel.Property(x => x.Grade).HasConversion<byte>();
            parcel.Property(x => x.Code).HasConversion<int>();
            if (where is not null) parcel.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: where, name: "IX_parcels")]);
        });
    }

    /// <summary>
    /// Records of the page: a double and a float stored as a decimal (#749), whose exact value has more digits than the column, and a char stored
    /// as a byte and a string stored as a number (#784). The query with the value as a constant answers as the index does. With the value in a variable it does so for
    /// the last two alone: for the first two it answers as C# does.
    /// </summary>
    [TestMethod]
    public void A_property_stored_as_another_number_is_compared_as_what_is_stored()
    {
        var (tenth, share, barred, padded) = (0.1, 0.1f, '\u0142', "007");
        (Expression<Func<Parcel, bool>> Condition, string InCSharp, string Covered, string Queried)[] records =
        [
            (x => x.Ratio == 0.1, "1", "", ""),
            (x => x.Ratio == tenth, "1", "", "1"),
            (x => x.Ratio != 0.1, "2,3", "1,2,3", "1,2,3"),
            (x => x.Ratio != tenth, "2,3", "1,2,3", "2,3"),
            (x => x.Share == 0.1f, "1", "", ""),
            (x => x.Share == share, "1", "", "1"),
            (x => x.Ratio == 0.5, "2", "2", "2"),
            (x => x.Exact == 0.1m, "1", "1", "1"),
            (x => x.Grade == '\u0142', "", "1", "1"),
            (x => x.Grade == barred, "", "1", "1"),
            (x => x.Grade != '\u0142', "1,2,3", "2,3", "2,3"),
            (x => x.Grade != barred, "1,2,3", "2,3", "2,3"),
            (x => x.Code == "007", "", "1", "1"),
            (x => x.Code == padded, "", "1", "1"),
            (x => x.Code == "7", "1", "1", "1"),
        ];

        using var database = new LiveDatabase();
        using (var context = new Parcels(database.ConnectionString))
        {
            context.Database.EnsureCreated();
            context.AddRange(
                new Parcel { Id = 1, Ratio = 0.1, Share = 0.1f, Exact = 0.1m, Grade = 'B', Code = "7" }, new Parcel { Id = 2, Ratio = 0.5, Share = 0.5f, Exact = 0.5m, Grade = 'a', Code = "8" },
                new Parcel { Id = 3, Ratio = 2, Share = 2, Exact = 2, Grade = 'z', Code = "9" });
            context.SaveChanges();
        }

        List<string> differ = [];
        foreach (var (condition, inCSharp, covered, queried) in records)
        {
            using var context = new Parcels(database.ConnectionString, condition);
            database.Execute(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Sql().Single(sql => sql.Contains("IX_parcels", StringComparison.Ordinal)));
            var filter = database.Column("SELECT filter_definition FROM sys.indexes WHERE name = 'IX_parcels'").Single();
            if (condition == records[0].Condition) Assert.AreEqual("([Ratio]=(0.1000000000000000055511151231))", filter, "The value as the page has it.");
            var held = string.Join(",", database.Column($"SELECT [Id] FROM [parcels] WHERE {filter} ORDER BY [Id]"));
            // The index holds as many rows as its filter finds.
            var rows = database.Column("SELECT CONVERT(nvarchar(20), p.rows) FROM sys.partitions p JOIN sys.indexes i ON i.object_id = p.object_id AND i.index_id = p.index_id WHERE i.name = 'IX_parcels'").Single();
            database.Execute("DROP INDEX [IX_parcels] ON [parcels]");

            var found = (string.Join(",", context.Set<Parcel>().AsNoTracking().AsEnumerable().Where(condition.Compile()).Select(x => x.Id).Order()), held, string.Join(",", context.Set<Parcel>().Where(condition).Select(x => x.Id).ToList().Order()));
            if (found != (inCSharp, covered, queried) || rows != held.Split(',', StringSplitOptions.RemoveEmptyEntries).Length.ToString()) differ.Add($"{condition.Body} as {filter}, {rows} rows: C#, the index and the query are {found}, and not {(inCSharp, covered, queried)}");
        }

        Assert.IsEmpty(differ, string.Join("\n", differ));
    }
}
