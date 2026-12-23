using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Legacy5x;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;
using Lease = Legacy5x.Lease;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>
/// The rows of <c>docs/moving-from-complexindexes-5x.md</c> no other test held (#73, #10): what the
/// first migration after the move is for a 5.x call the fixtures do not have. Each snapshot is
/// written here in 5.x's form, none was scaffolded by it.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class GuideRowTests
{
    private const string Constraints = "CustomExclusion:Constraints";

    /// <summary>The first migration after the move, and its Down.</summary>
    private static (List<string> Up, List<string> Down) Moved<TModel>(Action<ModelBuilder> snapshot)
        where TModel : ITestModel
    {
        using var plain = LegacyFixture.Context<TModel>();
        var builder = new ModelBuilder(plain.GetService<Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure.IConventionSetBuilder>().CreateConventionSet());
        snapshot(builder);
        builder.HasAnnotation("CustomIndex:RenderingVersion", 3);
        var stored = builder.FinalizeModel();
        using var context = LegacyFixture.Confirmed<TModel>(now => LegacyFixture.Prepare(now, stored));
        var differ = context.GetService<IMigrationsModelDiffer>();
        var (source, model) = (LegacyFixture.Prepare(context, stored), context.Relational());
        return (differ.GetDifferences(source, model).Shape(), differ.GetDifferences(model, source).Shape());
    }

    private static void NoOperations<TModel>(Action<ModelBuilder> snapshot)
        where TModel : ITestModel
    {
        var (up, down) = Moved<TModel>(snapshot);
        Assert.AreEqual("", string.Join("\n", up), "Up");
        Assert.AreEqual("", string.Join("\n", down), "Down");
    }

    // ── WithColumn(x => x.Column, "op") ──

    public sealed class AdjacentFirst : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Slot>().DeclarePostgres(pg => [pg.Exclusion(pg.WithUncheckedOperator(x => x.During, "-|-"))]);
    }

    public sealed class NotEqualSecond : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Slot>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During).WithUncheckedOperator(x => x.Id, "<>"))]);
    }

    /// <summary>5.x's <c>WithColumn(column, operator)</c> with an operator of its own is <c>WithUncheckedOperator</c>, first or after another element.</summary>
    [TestMethod]
    public void An_element_with_any_other_operator_is_no_operations()
    {
        NoOperations<AdjacentFirst>(source => source.Entity<Slot>().HasAnnotation(Constraints, """[{"parts":[{"path":"During","op":"-|-"}]}]"""));
        NoOperations<NotEqualSecond>(source => source.Entity<Slot>().HasAnnotation(Constraints, """[{"parts":[{"path":"During","op":"&&"},{"path":"Id","op":"<>"}]}]"""));
    }

    // ── UseBtreeGist() ──

    public sealed class WithTheExtension : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasPostgresExtension("btree_gist");
            NotEqualSecond.Build(modelBuilder);
        }
    }

    /// <summary>
    /// 5.x's <c>UseBtreeGist()</c> was Npgsql's own <c>HasPostgresExtension("btree_gist")</c>. Kept,
    /// the migration is empty. Left out, EF Core sees an extension the model gives up, and the
    /// operation it writes has no SQL: Npgsql drops no extension.
    /// </summary>
    [TestMethod]
    public void The_extension_5x_declared_is_Npgsqls_and_left_out_it_is_not_dropped()
    {
        static void Snapshot(ModelBuilder source)
        {
            source.HasPostgresExtension("btree_gist");
            source.Entity<Slot>().HasAnnotation(Constraints, """[{"parts":[{"path":"During","op":"&&"},{"path":"Id","op":"<>"}]}]""");
        }

        NoOperations<WithTheExtension>(Snapshot);

        CollectionAssert.AreEqual(new[] { "AlterDatabaseOperation" }, Moved<NotEqualSecond>(Snapshot).Up);

        using var context = LegacyFixture.Context<NotEqualSecond>();
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(LegacyFixture.DiffFrom<NotEqualSecond>(Snapshot), context.GetService<IDesignTimeModel>().Model);
        Assert.IsEmpty(commands, string.Join("\n", commands.Select(command => command.CommandText)));
    }

    // ── A condition 5.x took as SQL or wrote for a lambda ──

    public sealed class Reading
    {
        public int Id { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
        public string? Tag { get; set; }
        public string? Note { get; set; }
        public float Ratio { get; set; }
        public int Count { get; set; }
    }

    // What 5.x wrote for (x.Tag ?? x.Note ?? "none") == "none": operand by operand.
    private const string ShownOf5x = "coalesce({Tag}, coalesce({Note}, 'none')) = 'none'";

    private static void Declare(
        ModelBuilder modelBuilder,
        System.Linq.Expressions.Expression<Func<Reading, bool>> tag,
        System.Linq.Expressions.Expression<Func<Reading, bool>> ratio,
        System.Linq.Expressions.Expression<Func<Reading, bool>> count,
        System.Linq.Expressions.Expression<Func<Reading, bool>> shown)
        => modelBuilder.Entity<Reading>().ToTable("readings").DeclarePostgres(pg =>
        [
            pg.Exclusion(pg.Overlaps(x => x.During), where: tag, name: "ex_tag"),
            pg.Exclusion(pg.Overlaps(x => x.During), where: ratio, name: "ex_ratio"),
            pg.Exclusion(pg.Overlaps(x => x.During), where: count, name: "ex_count"),
            pg.Exclusion(pg.Overlaps(x => x.During), where: shown, name: "ex_shown"),
        ]);

    public sealed class KeptAsSql : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, x => Sql.Raw<bool>("{Tag} <> 'blocked'"), x => Sql.Raw<bool>("{Ratio} = 0.1"), x => Sql.Raw<bool>("{Count} = 5"), x => Sql.Raw<bool>(ShownOf5x));
    }

    public sealed class AsLambdas : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, x => x.Tag != "blocked", x => x.Ratio == 0.1f, x => x.Count == 5L, x => (x.Tag ?? x.Note ?? "none") == "none");
    }

    public sealed class TagWithItsNullTest : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, x => x.Tag != null && x.Tag != "blocked", x => Sql.Raw<bool>("{Ratio} = 0.1"), x => Sql.Raw<bool>("{Count} = 5"), x => Sql.Raw<bool>(ShownOf5x));
    }

    private static void ReadingsOf5x(ModelBuilder source)
        => source.Entity<Reading>().ToTable("readings").HasAnnotation(Constraints, $$"""
            [{"parts":[{"path":"During","op":"&&"}],"filter":"{Tag} <> 'blocked'","name":"ex_tag"},
             {"parts":[{"path":"During","op":"&&"}],"filter":"{Ratio} = 0.1","name":"ex_ratio"},
             {"parts":[{"path":"During","op":"&&"}],"filter":"{Count} = 5","name":"ex_count"},
             {"parts":[{"path":"During","op":"&&"}],"filter":"{{ShownOf5x}}","name":"ex_shown"}]
            """);

    /// <summary>Whatever the condition is, the text 5.x stored in <c>Sql.Raw</c> is the same constraint.</summary>
    [TestMethod]
    public void A_condition_of_5x_kept_as_SQL_is_no_operations()
        => NoOperations<KeptAsSql>(ReadingsOf5x);

    // ── What EF Core leaves out of a query, or casts in one (#548) ──

    public sealed class Trip
    {
        public int Id { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
        public string Code { get; set; } = "";
        public int? Seats { get; set; }
        public decimal? Price { get; set; }
        public bool Open { get; set; }
    }

    // What 5.x wrote for each lambda, as it stood, and the condition here.
    private static readonly (string Name, System.Linq.Expressions.Expression<Func<Trip, bool>> Lambda, string Of5x, string Here)[] Shortened =
    [
        ("ex_code",   x => (x.Code ?? "none") == "none",          "coalesce({Code}, 'none') = 'none'",                                              "\"Code\" = 'none'"),
        ("ex_seats",  x => x.Seats != null && !(x.Seats > 5),     "({Seats} IS NOT NULL AND CASE WHEN {Seats} > 5 THEN FALSE ELSE TRUE END)",        "(\"Seats\" IS NOT NULL AND \"Seats\" <= 5)"),
        ("ex_open",   x => x.Open && x.Code != null,              "({Open} AND {Code} IS NOT NULL)",                                                "\"Open\""),
        ("ex_price",  x => (x.Price ?? 5m) > 6m,                  "coalesce({Price}, 5) > 6",                                                       "coalesce(\"Price\", 5.0) > 6.0"),
        ("ex_length", x => x.Code.Length > 5L,                    "length({Code}) > 5",                                                             "CAST(length(\"Code\") AS bigint) > 5"),
    ];

    private static void TripsOf5x(ModelBuilder source)
        => source.Entity<Trip>().ToTable("trips").HasAnnotation(
            Constraints, "[" + string.Join(",", Shortened.Select(row => $$"""{"parts":[{"path":"During","op":"&&"}],"filter":"{{row.Of5x}}","name":"{{row.Name}}"}""")) + "]");

    public sealed class TripsAsLambdas : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Trip>().ToTable("trips").DeclarePostgres(pg => [.. Shortened.Select(row => pg.Exclusion(pg.Overlaps(x => x.During), where: row.Lambda, name: row.Name))]);
    }

    public sealed class TripsKeptAsSql : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Trip>().ToTable("trips").DeclarePostgres(pg => [.. Shortened.Select(row => pg.Exclusion(pg.Overlaps(x => x.During), where: x => Sql.Raw<bool>(row.Of5x), name: row.Name))]);
    }

    /// <summary>
    /// The lambdas EF Core shortens, or casts, before it writes a query, which 5.x wrote as they
    /// stood: each constraint is dropped and created with the condition the query has. With 5.x's
    /// text in <c>Sql.Raw</c> none is touched.
    /// </summary>
    [TestMethod]
    public void A_condition_that_EF_Core_shortens_is_rebuilt()
    {
        NoOperations<TripsKeptAsSql>(TripsOf5x);

        CollectionAssert.AreEquivalent(
            Shortened.Select(row => $"ALTER TABLE trips DROP CONSTRAINT {row.Name};")
                .Concat(Shortened.Select(row => $"ALTER TABLE trips ADD CONSTRAINT {row.Name} EXCLUDE USING gist (\"During\" WITH &&) WHERE ({row.Here});")).ToArray(),
            Moved<TripsAsLambdas>(TripsOf5x).Up);
    }

    /// <summary>
    /// The four conditions whose lambda is another text here than 5.x's: a comparison that can be
    /// null keeps its null rows, a float is the double it is (#127), a widened column is cast
    /// (#125), and a <c>??</c> inside a <c>??</c> is one <c>coalesce</c> (#519). Each constraint is
    /// dropped and created with the lambda's condition.
    /// </summary>
    [TestMethod]
    public void A_condition_whose_lambda_is_another_text_here_is_rebuilt()
    {
        CollectionAssert.AreEquivalent(
            new[]
            {
                "ALTER TABLE readings DROP CONSTRAINT ex_tag;",
                "ALTER TABLE readings DROP CONSTRAINT ex_ratio;",
                "ALTER TABLE readings DROP CONSTRAINT ex_count;",
                "ALTER TABLE readings DROP CONSTRAINT ex_shown;",
                """ALTER TABLE readings ADD CONSTRAINT ex_shown EXCLUDE USING gist ("During" WITH &&) WHERE (coalesce("Tag", "Note", 'none') = 'none');""",
                """ALTER TABLE readings ADD CONSTRAINT ex_tag EXCLUDE USING gist ("During" WITH &&) WHERE (("Tag" <> 'blocked' OR "Tag" IS NULL));""",
                """ALTER TABLE readings ADD CONSTRAINT ex_ratio EXCLUDE USING gist ("During" WITH &&) WHERE ("Ratio" = 0.10000000149011612);""",
                """ALTER TABLE readings ADD CONSTRAINT ex_count EXCLUDE USING gist ("During" WITH &&) WHERE (CAST("Count" AS bigint) = 5);""",
            },
            Moved<AsLambdas>(ReadingsOf5x).Up);

        CollectionAssert.AreEqual(
            new[]
            {
                "ALTER TABLE readings DROP CONSTRAINT ex_tag;",
                """ALTER TABLE readings ADD CONSTRAINT ex_tag EXCLUDE USING gist ("During" WITH &&) WHERE (("Tag" IS NOT NULL AND "Tag" <> 'blocked'));""",
            },
            Moved<TagWithItsNullTest>(ReadingsOf5x).Up);
    }

    // ── HasStorageParameter, for the parameters the fixture does not have ──

    public sealed class Sheet
    {
        public int Id { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
        public string[] Tags { get; set; } = [];
        public DateOnly Day { get; set; }
    }

    public sealed class WithStorageParameters : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Sheet>().ToTable("sheets").DeclarePostgres(pg =>
            [
                pg.Gist(x => x.During, buffering: GistBuffering.On),
                pg.Gin(x => x.Tags, fastUpdate: false, pendingListLimit: 256),
                pg.Brin(x => x.Day, autosummarize: true),
            ]);
    }

    [TestMethod]
    public void The_storage_parameters_of_GiST_GIN_and_BRIN_are_no_operations()
        => NoOperations<WithStorageParameters>(source => source.Entity<Sheet>().ToTable("sheets").HasAnnotation("CustomIndex:CompositeIndexes", """
            [{"paths":["During"],"unique":false,"props":{"Npgsql:IndexMethod":"gist","Npgsql:StorageParameter:buffering":"on"}},
             {"paths":["Tags"],"unique":false,"props":{"Npgsql:IndexMethod":"gin","Npgsql:StorageParameter:fastupdate":false,"Npgsql:StorageParameter:gin_pending_list_limit":256}},
             {"paths":["Day"],"unique":false,"props":{"Npgsql:IndexMethod":"brin","Npgsql:StorageParameter:autosummarize":true}}]
            """));

    // ── WithExpression, moved to a lambda ──

    public sealed class LowerCaseColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Column(modelBuilder);
            modelBuilder.Entity<Lease>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.Code.ToLower()).Overlaps(x => x.Term.Span), name: "ex_lease")]);
        }

        public static void Column(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Lease>(lease =>
            {
                lease.ToTable("leases").ComplexProperty(x => x.Term);
                lease.Property(x => x.Code).HasColumnName("code");
            });
    }

    /// <summary>
    /// Npgsql writes a lower-case name bare, and so does the lambda. SQL written with the name in
    /// quotes is the same expression to PostgreSQL and another text to the diff.
    /// </summary>
    [TestMethod]
    public void An_expression_as_a_lambda_is_no_operations_when_the_text_is_the_same()
    {
        static Action<ModelBuilder> Of5x(string expression) => source =>
        {
            LowerCaseColumn.Column(source);
            source.Entity<Lease>().HasAnnotation(Constraints, "[{\"parts\":[{\"expr\":" + System.Text.Json.JsonSerializer.Serialize(expression) + ",\"op\":\"=\"},{\"path\":\"Term.Span\",\"op\":\"&&\"}],\"name\":\"ex_lease\"}]");
        };

        NoOperations<LowerCaseColumn>(Of5x("lower(code)"));

        var up = Moved<LowerCaseColumn>(Of5x("lower(\"code\")")).Up.Where(sql => !sql.Contains("EXTENSION", StringComparison.Ordinal)).ToList();
        Assert.HasCount(2, up);
        Assert.AreEqual("ALTER TABLE leases DROP CONSTRAINT ex_lease;", up[0]);
        StringAssert.Contains(up[1], "EXCLUDE USING gist ((lower(code)) WITH =");
    }

    // ── AddComplexIndex, called by a convention ──

    public sealed class IndexedByALoop : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Reading>().ToTable("readings");
            foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => e.FindProperty("Tag") is not null).ToList())
                modelBuilder.Entity(entityType.ClrType).DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Tag"))])]);
        }
    }

    /// <summary>An index a loop over the entity types added with 5.x's <c>AddComplexIndex</c>, declared by a loop here.</summary>
    [TestMethod]
    public void An_index_a_convention_added_is_no_operations_when_a_loop_declares_it()
        => NoOperations<IndexedByALoop>(source => source.Entity<Reading>().ToTable("readings").HasAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["Tag"],"unique":false}]"""));

    // ── A default name over 63 bytes, which 5.x took before 5.5.0 ──

    [TestMethod]
    public void A_default_name_PostgreSQL_would_cut_is_dropped_by_the_name_it_was_created_by()
    {
        var table = new string('s', 55);

        var moved = Moved<MovedModels.SlotAlone>(source => source.Entity<Slot>()
            .ToTable(table).HasAnnotation(Constraints, """[{"parts":[{"path":"During","op":"&&"}]}]"""));

        // The server cuts the 65 bytes to the 63 it cut them to when 5.x created the constraint.
        CollectionAssert.Contains(moved.Up, $"ALTER TABLE {table} DROP CONSTRAINT \"EX_{table}_During\";");
    }

    // ── What a registration that was missed gives ──

    public sealed class NotRegistered(DbContextOptions<NotRegistered> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => MovedModels.NothingDeclared.Build(modelBuilder);
    }

    private static IReadOnlyList<string> Diff(Action<DbContextOptionsBuilder<NotRegistered>> register)
    {
        var options = new DbContextOptionsBuilder<NotRegistered>().ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        register(options);
        using var context = new NotRegistered(options.Options);
        return context.GetService<IMigrationsModelDiffer>().GetDifferences(LegacyFixture.Snapshot(context), context.Relational()).Shape();
    }

    /// <summary>
    /// A record: without <c>UseSchemaKit()</c> nothing of SchemaKit runs, so nothing can say that
    /// the snapshot holds 5.x's constraints and the model declares none. The control is the same
    /// model with the call, whose first migration drops each of the five.
    /// </summary>
    [TestMethod]
    public void Without_UseSchemaKit_a_model_that_declares_nothing_does_not_see_5xs_constraints()
    {
        CollectionAssert.AreEqual(Array.Empty<string>(), Diff(options => options.UseNpgsql(Contexts.Offline)).ToList());

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit())));
        Assert.HasCount(5, ConfirmedDrops.Objects(refused.Message));
    }

    /// <summary>With the kernel's call alone, after <c>UseNpgsql</c>, the same model is refused at the first diff.</summary>
    [TestMethod]
    public void With_the_kernels_call_alone_5xs_snapshot_is_refused()
        => StringAssert.Contains(
            Assert.ThrowsExactly<InvalidOperationException>(() => Diff(options => options.UseNpgsql(Contexts.Offline).UseSchemaKit())).Message,
            "call UseSchemaKit() on the options builder of UseNpgsql");
}
