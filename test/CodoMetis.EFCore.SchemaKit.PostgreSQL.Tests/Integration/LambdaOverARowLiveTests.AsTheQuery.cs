using System.Diagnostics;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// Records of the page whose reason is EF Core's own query (#715, #729): over the same rows it answers as
/// the index and the guard do, and C# answers otherwise. Each is asked of the three. One that fails for the
/// query alone says that the object is a defect now, and no difference a consumer has everywhere.
/// </summary>
public sealed partial class LambdaOverARowLiveTests
{
    private interface IRow
    {
        int Id { get; set; }
    }

    /// <param name="InCSharp">The rows the lambda is true of, over the rows as EF Core reads them back. Null for SQL by hand, which C# cannot run.</param>
    /// <param name="OnlyAGuard">An index takes no such member of a document (<c>SK4002</c>), and a trigger does.</param>
    private sealed record Asked<T>(string Cause, Expression<Func<T, bool>> Condition, string? InCSharp, string InTheDatabase, bool OnlyAGuard)
    {
        /// <summary>A sentence of the page: the database is true of other rows than C#.</summary>
        public static Asked<T> Differs(string cause, Expression<Func<T, bool>> condition, string inCSharp, string inTheDatabase, bool onlyAGuard = false)
        {
            Assert.AreNotEqual(inCSharp, inTheDatabase, cause);
            return new(cause, condition, inCSharp, inTheDatabase, onlyAGuard);
        }

        /// <summary>What the page says to write, or a control: the two agree.</summary>
        public static Asked<T> Agrees(string cause, Expression<Func<T, bool>> condition, string rows, bool onlyAGuard = false) => new(cause, condition, rows, rows, onlyAGuard);

        /// <summary>What the page says to write as SQL, and the rows it says that covers.</summary>
        public static Asked<T> ByHand(string cause, Expression<Func<T, bool>> condition, string rows) => new(cause, condition, null, rows, false);
    }

    /// <summary>One entity type in a table, with one declaration or none: a model for each context, not for its type.</summary>
    private sealed class Of<T>(string connection, Action<ModelBuilder, EntityTypeBuilder<T>> model, Func<PgSchema<T>, IPgDeclaration<T>>? declare = null) : DbContext
        where T : class, IRow
    {
        public const string Name = "x_probe";

        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql(connection, o => o.UseSchemaKit())
                .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
                .ReplaceService<IModelCacheKeyFactory, PerContext>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // What a guard calls.
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            var entity = modelBuilder.Entity<T>();
            entity.ToTable("rows").Property(x => x.Id).ValueGeneratedNever();
            model(modelBuilder, entity);
            if (declare is not null) entity.DeclarePostgres(pg => [declare(pg)]);
        }

        public List<string> Statements() => this.GetService<IMigrationsModelDiffer>().GetDifferences(null, this.Relational()).Sql();

        /// <summary>The statement that creates the declaration.</summary>
        public string Statement() => Statements().Single(sql => sql.Contains(Name, StringComparison.Ordinal));
    }

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }

    private static string Ids(IEnumerable<int> ids) => string.Join(",", ids.Order());

    /// <summary>
    /// Saves the rows and asks each condition of C#, of an index, of a delete guard and of EF Core's query. The query has the
    /// values as the lambda does, as constants, which is how a condition is written.
    /// </summary>
    /// <param name="table">The table as somebody else made it, with its rows, for one the model excludes from migrations.</param>
    private static void Hold<T>(LiveDatabase database, Action<ModelBuilder, EntityTypeBuilder<T>> model, T[] rows, Asked<T>[] records, string? table = null)
        where T : class, IRow
    {
        using (var context = new Of<T>(database.ConnectionString, model))
        {
            if (table is null) context.Database.EnsureCreated();
            else
            {
                foreach (var sql in context.Statements().Prepend(table)) database.Execute(sql);
                // The table may have brought a type, and Npgsql keeps the ones it read first.
                using var made = database.Open();
                made.ReloadTypes();
            }

            for (var i = 0; i < rows.Length; i++) rows[i].Id = i + 1;
            context.AddRange(rows);
            context.SaveChanges();
        }

        using var connection = database.Open();
        using var reader = new Of<T>(database.ConnectionString, model);
        var ids = connection.Column("SELECT \"Id\"::text FROM rows ORDER BY \"Id\"").Select(int.Parse).ToList();

        List<string> differ = [];
        foreach (var (cause, condition, inCSharp, inTheDatabase, onlyAGuard) in records)
        {
            void Expect(string expected, string found, string where)
            {
                if (found != expected) differ.Add($"{cause}: {condition.Body}\n  {where}: {{{found}}}, and not {{{expected}}}");
            }

            if (inCSharp is not null)
            {
                Expect(inCSharp, Ids(reader.Set<T>().AsNoTracking().AsEnumerable().Where(condition.Compile()).Select(x => x.Id)), "C#");
                Expect(inTheDatabase, Ids(reader.Set<T>().Where(condition).Select(x => x.Id)), "EF Core's query");
            }

            if (!onlyAGuard) Expect(inTheDatabase, CoveredByAnIndex(condition), "the index");
            Expect(inTheDatabase, KeptByAGuard(condition), "the guard");
        }

        Assert.IsEmpty(differ, string.Join("\n", differ));

        string CoveredByAnIndex(Expression<Func<T, bool>> condition)
        {
            using var context = new Of<T>(database.ConnectionString, model, pg => pg.BTree(x => x.Id, where: condition, name: Of<T>.Name));
            connection.Execute(context.Statement());
            var stored = connection.Column($"SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = '{Of<T>.Name}'::regclass").Single();
            connection.Execute($"DROP INDEX {Of<T>.Name}");
            return Ids(connection.Column($"SELECT \"Id\"::text FROM rows WHERE {stored}").Select(int.Parse));
        }

        string KeptByAGuard(Expression<Func<T, bool>> condition)
        {
            using var context = new Of<T>(database.ConnectionString, model, pg => pg.DeleteGuard(Of<T>.Name, when: condition));
            connection.Execute(context.Statement());
            var kept = Ids(ids.Where(IsKept));
            connection.Execute($"DROP TRIGGER {Of<T>.Name} ON rows");
            return kept;
        }

        bool IsKept(int id)
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                connection.Execute($"DELETE FROM rows WHERE \"Id\" = {id}");
                return false;
            }
            catch (PostgresException refused) when (refused is { SqlState: PostgresErrorCodes.CheckViolation, ConstraintName: Of<T>.Name })
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Whether a unique index over the key takes the two rows, which EF Core's query, over the two without the index, has to
    /// agree with: it finds no pair with one key exactly when both are taken.
    /// </summary>
    private static bool TakesBoth<T, TKey>(LiveDatabase database, Action<ModelBuilder, EntityTypeBuilder<T>> model, Expression<Func<T, TKey>> key, T first, T second)
        where T : class, IRow
    {
        (first.Id, second.Id) = (1, 2);
        using var context = new Of<T>(database.ConnectionString, model, pg => pg.Unique(key, name: Of<T>.Name));
        context.Database.EnsureCreated();
        database.Execute("TRUNCATE rows");
        context.AddRange(first, second);

        var taken = true;
        try
        {
            context.SaveChanges();
        }
        catch (DbUpdateException refused) when (refused.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: Of<T>.Name })
        {
            taken = false;
            database.Execute($"DROP INDEX {Of<T>.Name}");
            context.SaveChanges();
        }

        var alike = context.Set<T>().Join(context.Set<T>(), key, key, (x, y) => new { X = x.Id, Y = y.Id }).Count(pair => pair.X < pair.Y);
        Assert.AreEqual(taken ? 0 : 1, alike, $"EF Core's query over {key}");
        return taken;
    }

    private sealed class Clinic : IRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    /// <summary>
    /// A record of the page (#722): <c>lower</c> and <c>upper</c> go by the locale of the database, and in one made with the
    /// locale C they know the letters of ASCII alone. A column with a collation that knows more is right there.
    /// </summary>
    [TestMethod]
    public void ToLower_and_ToUpper_know_the_letters_the_locale_of_the_database_knows()
    {
        const string OnlyAscii = "TEMPLATE template0 ENCODING 'UTF8' LOCALE 'C'";
        static void AsTheDatabase(ModelBuilder _, EntityTypeBuilder<Clinic> clinic) { }
        static void WithACollation(ModelBuilder _, EntityTypeBuilder<Clinic> clinic) => clinic.Property(x => x.Name).UseCollation("und-x-icu");

        using (var database = new LiveDatabase(OnlyAscii))
            Hold(database, AsTheDatabase, [new() { Name = "ÄRZTE" }, new() { Name = "ärzte" }, new() { Name = "x" }],
            [
                Asked<Clinic>.Differs("lower leaves a letter outside ASCII", x => x.Name.ToLower() == "ärzte", "1,2", "2"),
                Asked<Clinic>.Differs("upper leaves it too", x => x.Name.ToUpper() == "ÄRZTE", "1,2", "1"),
            ]);

        using (var database = new LiveDatabase(OnlyAscii))
            Hold(database, WithACollation, [new() { Name = "ÄRZTE" }, new() { Name = "ärzte" }, new() { Name = "x" }, new() { Name = "straße" }],
            [
                Asked<Clinic>.Agrees("with a collation of ICU's the letters are known", x => x.Name.ToLower() == "ärzte", "1,2"),
                Asked<Clinic>.Agrees("in both directions", x => x.Name.ToUpper() == "ÄRZTE", "1,2"),
                Asked<Clinic>.Differs("ICU has two capitals for one letter, and C# leaves it", x => x.Name.ToUpper() == "STRASSE", "", "4"),
            ]);

        // The index a consumer writes for "no two of one name, whatever its case".
        using (var database = new LiveDatabase(OnlyAscii))
            Assert.IsTrue(TakesBoth(database, AsTheDatabase, x => x.Name.ToLower(), new Clinic { Name = "ÄRZTE" }, new Clinic { Name = "ärzte" }));
        using (var database = new LiveDatabase(OnlyAscii))
            Assert.IsFalse(TakesBoth(database, WithACollation, x => x.Name.ToLower(), new Clinic { Name = "ÄRZTE" }, new Clinic { Name = "ärzte" }));
    }

    private sealed class Part : IRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Handle { get; set; } = "";
    }

    /// <summary>
    /// A record of the page (#733): PostgreSQL makes a text of a <c>character(n)</c> for a function, and leaves the blanks
    /// off that EF Core reads, and <c>citext</c> has a <c>replace</c> of its own that passes over case. With the value in a
    /// variable, which it sends as one of the column's type, EF Core's query answers as C# does for two of them,
    /// ToUpper and Substring.
    /// </summary>
    [TestMethod]
    public void A_string_method_reads_a_character_n_without_its_blanks_and_replaces_in_a_citext_whatever_the_case()
    {
        using var database = new LiveDatabase();
        Hold(database, (model, part) =>
        {
            model.HasPostgresExtension("citext");
            part.Property(x => x.Code).HasColumnType("character(5)");
            part.Property(x => x.Handle).HasColumnType("citext");
        }, [new() { Code = "abc", Handle = "ABC" }, new() { Code = "abcde", Handle = "abc" }, new() { Code = "ABC", Handle = "xyz" }],
        [
            Asked<Part>.Differs("Length does not count the blanks", x => x.Code.Length == 5, "1,2,3", "2"),
            Asked<Part>.Differs("so it is the length of what was saved", x => x.Code.Length == 3, "", "1,3"),
            Asked<Part>.Differs("ToUpper has none", x => x.Code.ToUpper() == "ABC  ", "1,3", ""),
            Asked<Part>.Differs("nor ToLower", x => x.Code.ToLower() == "abc  ", "1,3", ""),
            Asked<Part>.Differs("Substring ends before them", x => x.Code.Substring(3) == "  ", "1,3", ""),
            Asked<Part>.Differs("Replace finds none", x => x.Code.Replace(" ", "-") == "abc--", "1", ""),
            Asked<Part>.Agrees("Trim takes them off in C# too", x => x.Code.Trim() == "abc", "1"),
            Asked<Part>.Agrees("and what is behind it agrees", x => x.Code.Trim().Length == 3, "1,3"),
            Asked<Part>.Agrees("a method among them", x => x.Code.Trim().ToUpper() == "ABC", "1,3"),

            Asked<Part>.Differs("Replace takes an A for an a", x => x.Handle.Replace("a", "z") == "zBC", "", "1"),
            Asked<Part>.Differs("so the text is not as it was", x => x.Handle.Replace("a", "z") == "ABC", "1", ""),
            Asked<Part>.ByHand("as a text it is", x => Sql.Raw<string>("{Handle}::text").Replace("a", "z") == "ABC", "1"),
            Asked<Part>.Agrees("ToLower is C#'s", x => x.Handle.ToLower() == "abc", "1,2"),
            Asked<Part>.Agrees("and so is Length", x => x.Handle.Length == 3, "1,2,3"),
        ]);
    }

    private sealed class Doc
    {
        public decimal Cash { get; set; }
        public decimal Coins { get; set; }
        public DateTime Day { get; set; }
        public TimeOnly At { get; set; }
        public TimeSpan Took { get; set; }
    }

    private sealed class Paper : IRow
    {
        public int Id { get; set; }
        public Doc Doc { get; set; } = new();
    }

    private static readonly DateTime Noon = new(2026, 1, 2, 12, 0, 0);
    private static readonly TimeOnly FinerThanATime = new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234567));
    private static readonly TimeOnly WholeMicroseconds = new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234570));
    private static readonly TimeSpan FinerThanAnInterval = new TimeSpan(1, 2, 3).Add(TimeSpan.FromTicks(1234567));

    /// <summary>
    /// A record of the page (#726, #732): a member of a document is compared as the type the model gives it, and EF Core
    /// does not cut it to that type when it writes the document, but for a date and an interval, which it writes as such.
    /// </summary>
    [TestMethod]
    public void A_member_of_a_document_is_compared_as_the_type_it_is_given()
    {
        static void Stated(ModelBuilder _, EntityTypeBuilder<Paper> paper) => paper.ComplexProperty(x => x.Doc, doc =>
        {
            doc.ToJson();
            doc.Property(x => x.Cash).HasPrecision(10, 2);
            doc.Property(x => x.Coins).HasColumnType("money");
            doc.Property(x => x.Day).HasColumnType("date");
        });

        static void NotStated(ModelBuilder _, EntityTypeBuilder<Paper> paper) => paper.ComplexProperty(x => x.Doc, doc =>
        {
            doc.ToJson();
            doc.Property(x => x.Day).HasColumnType("date");
        });

        static Paper[] Rows() =>
        [
            new() { Doc = new() { Cash = 1.234m, Coins = 1.234m, Day = Noon, At = FinerThanATime, Took = FinerThanAnInterval } },
            new() { Doc = new() { Cash = 1.23m, Coins = 1.23m, Day = Noon.Date, At = new(9, 0, 0), Took = new TimeSpan(1, 2, 3).Add(TimeSpan.FromTicks(1234560)) } },
        ];

        using (var database = new LiveDatabase())
        {
            Hold(database, Stated, Rows(),
            [
                Asked<Paper>.Differs("a member finer than its type is cut when it is read", x => x.Doc.Cash == 1.23m, "2", "1,2"),
                Asked<Paper>.Differs("and is not the value it has", x => x.Doc.Cash == 1.234m, "1", ""),
                Asked<Paper>.Differs("a value beside money is cut too", x => x.Doc.Coins == 1.234m, "1", "1,2", onlyAGuard: true),
                Asked<Paper>.Differs("a moment beside a date is its day", x => x.Doc.Day == Noon, "", "1,2", onlyAGuard: true),
                Asked<Paper>.Differs("a TimeOnly keeps seven digits in a document and is compared by six", x => x.Doc.At == WholeMicroseconds, "", "1", onlyAGuard: true),
                Asked<Paper>.Differs("a TimeSpan beside an interval is cut to six", x => x.Doc.Took == FinerThanAnInterval, "", "1,2", onlyAGuard: true),
            ]);

            // The document has the whole value: nothing cut it when it was saved.
            using var connection = database.Open();
            CollectionAssert.AreEqual(new[] { "1.234|02:03:04.1234567" }, connection.Column("SELECT (\"Doc\" ->> 'Cash') || '|' || (\"Doc\" ->> 'At') FROM rows WHERE \"Id\" = 1"));
        }

        using (var database = new LiveDatabase())
            Hold(database, NotStated, Rows(),
            [
                Asked<Paper>.Agrees("without a precision the member is compared whole", x => x.Doc.Cash == 1.23m, "2"),
                Asked<Paper>.Agrees("whatever its digits", x => x.Doc.Cash == 1.234m, "1"),
            ]);

        static Paper Of(decimal cash) => new() { Doc = new() { Cash = cash, Day = Noon } };
        using (var database = new LiveDatabase())
            Assert.IsFalse(TakesBoth(database, Stated, x => x.Doc.Cash, Of(1.231m), Of(1.234m)));
        using (var database = new LiveDatabase())
            Assert.IsTrue(TakesBoth(database, NotStated, x => x.Doc.Cash, Of(1.231m), Of(1.234m)));
    }

    private sealed class Order : IRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
    }

    /// <summary>
    /// A record of the page (#736): for a table somebody else makes, the condition is written for the column the model
    /// says. With the value in a variable, which it sends as a text, EF Core's query over the citext answers as C# does.
    /// </summary>
    [TestMethod]
    public void On_a_table_excluded_from_migrations_the_condition_is_the_models_and_not_the_tables()
    {
        static void Excluded(ModelBuilder _, EntityTypeBuilder<Order> order) => order.ToTable("rows", table => table.ExcludeFromMigrations());
        static void Nullable(ModelBuilder model, EntityTypeBuilder<Order> order)
        {
            Excluded(model, order);
            order.Property(x => x.Code).IsRequired(false);
        }

        static string Table(string type, string rows) => $"CREATE TABLE rows (\"Id\" integer PRIMARY KEY, \"Code\" {type} NULL); INSERT INTO rows VALUES {rows}";
        const string WithNull = "(1, 'a'), (2, 'b'), (3, NULL)";

        using (var database = new LiveDatabase())
            Hold(database, Excluded, [], [Asked<Order>.Differs("a citext passes over case", x => x.Code == "a", "1", "1,2")], "CREATE EXTENSION citext; " + Table("citext", "(1, 'a'), (2, 'A')"));
        using (var database = new LiveDatabase())
            Hold(database, Excluded, [], [Asked<Order>.Differs("a character(5) is read back with blanks", x => x.Code == "a", "", "1")], Table("character(5)", "(1, 'a'), (2, 'b')"));

        // The model says no row has a null, so the condition says nothing of one, and EF Core cannot read such a row.
        using (var database = new LiveDatabase())
        {
            Hold(database, Excluded, [], [Asked<Order>.ByHand("a null the model does not know of is left out", x => x.Code != "a", "2")], Table("text", WithNull));
            using var context = new Of<Order>(database.ConnectionString, Excluded);
            Assert.AreEqual("2", Ids(context.Set<Order>().Where(x => x.Code != "a").Select(x => x.Id)), "EF Core's query");
            Assert.ThrowsExactly<InvalidCastException>(() => context.Set<Order>().ToList());
        }

        using (var database = new LiveDatabase())
            Hold(database, Nullable, [], [Asked<Order>.Agrees("one it knows of is there, as in C#", x => x.Code != "a", "2,3")], Table("text", WithNull));
    }

    private sealed class Tag : IRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
    }

    /// <summary>
    /// A record of the page (#738): under a collation that is not deterministic, PostgreSQL 18 replaces whatever the
    /// collation takes for the text, and 16 has no <c>replace</c> there: a table with rows gets no such index, and one without takes no row.
    /// </summary>
    [TestMethod]
    public void Under_a_collation_that_is_not_deterministic_Replace_passes_over_case_or_fails()
    {
        static void AnyCase(ModelBuilder model, EntityTypeBuilder<Tag> tag)
        {
            model.HasCollation("any_case", locale: "und-u-ks-level2", provider: "icu", deterministic: false);
            tag.Property(x => x.Code).UseCollation("any_case");
        }

        Asked<Tag>[] replaced =
        [
            Asked<Tag>.Differs("Replace takes an a for an A", x => x.Code.Replace("A", "b") == "bb", "2", "1,2"),
            Asked<Tag>.Differs("also where nothing is compared as a text", x => x.Code.Replace("A", "").Length == 1, "2,3", "1,2,3"),
        ];

        using var database = new LiveDatabase();
        using var connection = database.Open();
        var takesIt = connection.PostgreSqlVersion.Major >= 18;
        Hold(database, AnyCase, [new() { Code = "ab" }, new() { Code = "Ab" }, new() { Code = "x" }],
        [
            Asked<Tag>.ByHand("in the collation C it is C#'s", x => Sql.Raw<string>("{Code} COLLATE \"C\"").Replace("A", "b") == "bb", "2"),
            .. takesIt ? replaced : [],
        ]);
        if (takesIt) return;

        foreach (var record in replaced)
        {
            using var context = new Of<Tag>(database.ConnectionString, AnyCase, pg => pg.BTree(x => x.Id, where: record.Condition, name: Of<Tag>.Name));
            Assert.AreEqual(PostgresErrorCodes.FeatureNotSupported, Assert.ThrowsExactly<PostgresException>(() => connection.Execute(context.Statement())).SqlState, record.Cause);
            Assert.AreEqual(PostgresErrorCodes.FeatureNotSupported, Assert.ThrowsExactly<PostgresException>(() => context.Set<Tag>().Where(record.Condition).ToList()).SqlState, record.Cause);
        }

        // In an empty table the index is created, and no row can be saved from then on.
        connection.Execute("TRUNCATE rows");
        using var empty = new Of<Tag>(database.ConnectionString, AnyCase, pg => pg.BTree(x => x.Id, where: replaced[0].Condition, name: Of<Tag>.Name));
        connection.Execute(empty.Statement());
        empty.Add(new Tag { Id = 1, Code = "x" });
        Assert.AreEqual(PostgresErrorCodes.FeatureNotSupported, ((PostgresException)Assert.ThrowsExactly<DbUpdateException>(() => empty.SaveChanges()).InnerException!).SqlState);
    }

    private sealed class Person : IRow
    {
        public int Id { get; set; }
        public string? Nick { get; set; }
    }

    private sealed class NullAsBlank() : ValueConverter<string?, string?>(v => v ?? "", v => v == "" ? null : v, convertsNulls: true);

    /// <summary>A record of the page (#739): a converter that converts nulls leaves none in the column, and a null test asks the column.</summary>
    [TestMethod]
    public void With_a_converter_that_converts_nulls_no_row_is_null()
    {
        using var database = new LiveDatabase();
        Hold(database, (_, person) => person.Property(x => x.Nick).HasConversion(new NullAsBlank()), [new() { Nick = "a" }, new(), new() { Nick = "b" }],
        [
            Asked<Person>.Differs("the null is a text", x => x.Nick == null, "2", ""),
            Asked<Person>.Differs("so every row has one", x => x.Nick != null, "1,3", "1,2,3"),
            Asked<Person>.Agrees("a value is found as it is", x => x.Nick == "a", "1"),
            Asked<Person>.ByHand("what the column holds for a null is SQL", x => Sql.Raw<bool>("{Nick} = ''"), "2"),
        ]);
    }

    private sealed class Reading : IRow
    {
        public int Id { get; set; }
        public double Ratio { get; set; }
        public double Whole { get; set; }
        public float Share { get; set; }
        public decimal Exact { get; set; }
    }

    /// <summary>
    /// A record of the page (#749): the converter makes of 0.1 the decimal a double exactly is, with 28 digits, and the column holds
    /// fewer, also without a scale. EF Core's query finds no row either, with the value as a constant and in a variable.
    /// </summary>
    [TestMethod]
    public void A_double_stored_as_a_decimal_is_compared_with_more_digits_than_its_column_holds()
    {
        static void Model(ModelBuilder _, EntityTypeBuilder<Reading> reading)
        {
            reading.Property(x => x.Ratio).HasConversion<decimal>().HasColumnType("numeric(10,2)");
            reading.Property(x => x.Whole).HasConversion<decimal>().HasColumnType("numeric");
            reading.Property(x => x.Share).HasConversion<decimal>().HasColumnType("numeric(10,2)");
            reading.Property(x => x.Exact).HasColumnType("numeric(10,2)");
        }

        var (tenth, share) = (0.1, 0.1f);
        using var database = new LiveDatabase();
        Hold(database, Model, [new() { Ratio = 0.1, Whole = 0.1, Share = 0.1f, Exact = 0.1m }, new() { Ratio = 0.5, Whole = 0.5, Share = 0.5f, Exact = 0.5m }],
        [
            Asked<Reading>.Differs("a double has more digits than the column", x => x.Ratio == 0.1, "1", ""),
            Asked<Reading>.Differs("in a variable too", x => x.Ratio == tenth, "1", ""),
            Asked<Reading>.Differs("so != is true for the row", x => x.Ratio != 0.1, "2", "1,2"),
            Asked<Reading>.Differs("in a variable too", x => x.Ratio != tenth, "2", "1,2"),
            Asked<Reading>.Differs("a numeric without a scale holds 17 of them", x => x.Whole == 0.1, "1", ""),
            Asked<Reading>.Differs("in a variable too", x => x.Whole == tenth, "1", ""),
            Asked<Reading>.Differs("a float is another number as well", x => x.Share == 0.1f, "1", ""),
            Asked<Reading>.Differs("in a variable too", x => x.Share == share, "1", ""),
            Asked<Reading>.Agrees("one a double holds exactly is found", x => x.Ratio == 0.5, "2"),
            Asked<Reading>.Agrees("a decimal has its digits", x => x.Exact == 0.1m, "1"),
        ]);

        // The value as the page has it.
        using var context = new Of<Reading>(database.ConnectionString, Model, pg => pg.DeleteGuard(Of<Reading>.Name, when: x => x.Ratio == 0.1));
        Assert.Contains("\"Ratio\" = 0.1000000000000000055511151231", context.Statement());
    }

    private sealed class Offer : IRow
    {
        public int Id { get; set; }
        public int? First { get; set; }
        public int? Second { get; set; }
        public int? Third { get; set; }
    }

    /// <summary>
    /// A record of the PostgreSQL package's README (#759): a <c>??</c> under a nullable's <c>Value</c> inside a <c>??</c> is written nested,
    /// and EF Core's query has one list of the three. The rows are the same, and PostgreSQL uses the index for no such query, as a key or
    /// as a condition. It uses one over the lambda without the <c>Value</c>.
    /// </summary>
    [TestMethod]
    public void A_coalesce_under_a_nullables_Value_covers_the_rows_and_its_index_is_used_for_no_query()
    {
        static void Model(ModelBuilder _, EntityTypeBuilder<Offer> offer) { }

        Expression<Func<Offer, bool>> nested = x => (x.First ?? (x.Second ?? x.Third)!.Value) == 5, flat = x => (x.First ?? x.Second ?? x.Third) == 5;
        using var database = new LiveDatabase();
        Hold(database, Model, [new() { First = 5 }, new() { Second = 5 }, new() { Second = 6, Third = 5 }, new() { Third = 5 }, new() { First = 6, Third = 5 }],
            [Asked<Offer>.Agrees("nested, the rows are C#'s", nested, "1,2,4"), Asked<Offer>.Agrees("and in one list", flat, "1,2,4")]);

        Assert.IsFalse(IsUsed(pg => pg.BTree(x => x.First ?? (x.Second ?? x.Third)!.Value, name: Of<Offer>.Name), rows => rows.OrderBy(x => x.First ?? (x.Second ?? x.Third)!.Value)), "a nested key");
        Assert.IsTrue(IsUsed(pg => pg.BTree(x => x.First ?? x.Second ?? x.Third, name: Of<Offer>.Name), rows => rows.OrderBy(x => x.First ?? x.Second ?? x.Third)), "a key in one list");
        Assert.IsFalse(IsUsed(pg => pg.BTree(x => x.Id, where: nested, name: Of<Offer>.Name), rows => rows.Where(nested)), "a nested condition");
        Assert.IsTrue(IsUsed(pg => pg.BTree(x => x.Id, where: flat, name: Of<Offer>.Name), rows => rows.Where(flat)), "a condition in one list");

        // Whether the server takes the index for EF Core's query where it may read the table in no other way.
        bool IsUsed(Func<PgSchema<Offer>, IPgDeclaration<Offer>> declare, Func<IQueryable<Offer>, IQueryable<Offer>> query)
        {
            using var context = new Of<Offer>(database.ConnectionString, Model, declare);
            using var connection = database.Open();
            connection.Execute(context.Statement());
            connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off");
            var plan = string.Join("\n", connection.Column("EXPLAIN " + query(context.Set<Offer>()).Select(x => x.Id).ToQueryString()));
            connection.Execute($"DROP INDEX {Of<Offer>.Name}");
            return plan.Contains($" using {Of<Offer>.Name} ", StringComparison.Ordinal);
        }
    }

    private sealed class Voyage : IRow
    {
        public int Id { get; set; }
        public DateOnly Day { get; set; }
        public DateTime Closed { get; set; }
        public DateTime Due { get; set; }
    }

    /// <summary>
    /// A record of the page (#780): C# compiles no comparison of a DateOnly with a DateTime, and by <c>object</c> on both sides it compares two references.
    /// PostgreSQL compares the date as its midnight. No value stands in the lambda, so EF Core's query has one form.
    /// </summary>
    [TestMethod]
    public void A_DateOnly_beside_a_DateTime_under_object_is_compared_as_its_midnight()
    {
        var day = new DateTime(2026, 1, 2);
        using var database = new LiveDatabase();
        Hold(database, (_, voyage) =>
        {
            voyage.Property(x => x.Closed).HasColumnType("timestamp without time zone");
            voyage.Property(x => x.Due).HasColumnType("date");
        }, [new() { Day = new(2026, 1, 2), Closed = day, Due = day }, new() { Day = new(2026, 1, 2), Closed = day.AddHours(3), Due = day }, new() { Day = new(2026, 1, 3), Closed = day, Due = day }],
        [
            Asked<Voyage>.Differs("equal at midnight", x => (object)x.Day == (object)x.Closed, "", "1"),
            Asked<Voyage>.Differs("so != leaves that row out", x => (object)x.Day != (object)x.Closed, "1,2,3", "2,3"),
            Asked<Voyage>.Differs("in two date columns it is the day", x => (object)x.Day == (object)x.Due, "", "1,2"),
            Asked<Voyage>.ByHand("the day of a moment is SQL", x => Sql.Raw<bool>("{Closed}::date = {Day}"), "1,2"),
        ]);
    }

    private sealed class Parcel : IRow
    {
        public int Id { get; set; }
        public char Grade { get; set; }
        public string Code { get; set; } = "";
        public char Letter { get; set; }
        public string Text { get; set; } = "";
    }

    /// <summary>
    /// A record of the page (#784): what EF Core's converter leaves of the value is what is compared, in the query as well, with a constant and with a
    /// variable. A <c>ł</c> is 322, and 66 as a byte, which is <c>B</c>. Without the converter the two are what C# says.
    /// </summary>
    [TestMethod]
    public void A_char_stored_as_a_byte_and_a_string_stored_as_a_number_are_compared_as_what_is_stored()
    {
        var (barred, padded) = ('\u0142', "007");
        using var database = new LiveDatabase();
        Hold(database, (_, parcel) =>
        {
            parcel.Property(x => x.Grade).HasConversion<byte>();
            parcel.Property(x => x.Code).HasConversion<int>();
        }, [new() { Grade = 'B', Code = "7", Letter = 'B', Text = "7" }, new() { Grade = 'a', Code = "8", Letter = 'a', Text = "8" }, new() { Grade = 'z', Code = "9", Letter = 'z', Text = "9" }],
        [
            Asked<Parcel>.Differs("the letter is cut to a byte", x => x.Grade == '\u0142', "", "1"),
            Asked<Parcel>.Differs("in a variable too", x => x.Grade == barred, "", "1"),
            Asked<Parcel>.Differs("so != leaves out the row with the other letter", x => x.Grade != '\u0142', "1,2,3", "2,3"),
            Asked<Parcel>.Differs("in a variable too", x => x.Grade != barred, "1,2,3", "2,3"),
            Asked<Parcel>.Differs("a number has no zeros in front", x => x.Code == "007", "", "1"),
            Asked<Parcel>.Differs("in a variable too", x => x.Code == padded, "", "1"),
            Asked<Parcel>.Agrees("a text that is read back as it is", x => x.Code == "7", "1"),
            Asked<Parcel>.Agrees("a char in its own column", x => x.Letter != '\u0142', "1,2,3"),
            Asked<Parcel>.Agrees("a string in its own column", x => x.Text == "007", ""),
        ]);
    }

    private sealed class Visit : IRow
    {
        public int Id { get; set; }
        public DateTime At { get; set; }
    }

    private const string LegacyTimestamps = "legacy-timestamps", Held = "held in Europe/Berlin";

    private static void AsAMoment(ModelBuilder _, EntityTypeBuilder<Visit> visit) => visit.Property(x => x.At).HasColumnType("timestamp with time zone");

    /// <summary>
    /// A record of the page (#735). Npgsql reads its switch once, when it is loaded, and the difference shows only where
    /// the machine is not in UTC, so it is asked in a process of its own, in Berlin.
    /// </summary>
    [TestMethod]
    public void With_Npgsqls_legacy_timestamps_a_DateTime_without_a_kind_is_written_as_UTC()
    {
        PostgresServer.Open().Dispose();

        // Without the switch the model is refused.
        using (var context = new Of<Visit>("Host=localhost", AsAMoment, pg => pg.DeleteGuard(Of<Visit>.Name, when: x => x.At > new DateTime(2026, 1, 2))))
            Assert.ThrowsExactly<NotSupportedException>(context.Statement);

        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(typeof(LambdaOverARowLiveTests).Assembly.Location);
        start.ArgumentList.Add(LegacyTimestamps);
        start.Environment["TZ"] = "Europe/Berlin";
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.AreEqual(0, process.ExitCode, output + error.Result);
        Assert.Contains(Held, output);
    }

    /// <summary>What <c>dotnet exec</c> of this assembly runs. The test host does not call it.</summary>
    private static int Main(string[] args)
    {
        if (args is not [LegacyTimestamps]) return 64;

        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        Assert.AreEqual(TimeSpan.FromHours(1), TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 1, 2)));
        using var database = new LiveDatabase();
        static DateTime Utc(int day, int hour, int minute) => new(2026, 1, day, hour, minute, 0, DateTimeKind.Utc);
        Hold(database, AsAMoment, [new() { At = Utc(1, 23, 30) }, new() { At = Utc(2, 0, 30) }, new() { At = Utc(1, 12, 0) }],
        [
            Asked<Visit>.Differs("the first is read back as 00:30 on the second", x => x.At > new DateTime(2026, 1, 2), "1,2", "2"),
            Asked<Visit>.Agrees("a local moment is written with its offset", x => x.At > new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Local), "1,2"),
        ]);
        // The offset is the one of the machine the migration is scaffolded on.
        using (var context = new Of<Visit>("Host=localhost", AsAMoment, pg => pg.DeleteGuard(Of<Visit>.Name, when: x => x.At > new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Local))))
            Assert.Contains("'2026-01-02T00:00:00+01:00'", context.Statement());
        Console.WriteLine(Held);
        return 0;
    }
}
