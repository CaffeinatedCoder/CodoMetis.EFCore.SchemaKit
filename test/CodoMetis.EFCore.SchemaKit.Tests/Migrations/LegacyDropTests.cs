using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>An earlier package's format with a name for each object: <c>Column=ux_name; Other=ux_other</c>.</summary>
public sealed class OldNamedGuardsReader : LegacyDeclarationReader<TestGuard>
{
    public const string Name = "Old:NamedGuards";

    public override string Annotation => Name;

    protected override IEnumerable<TestGuard> Read(IReadOnlyEntityType entityType, string value)
        => value.Split("; ").Select(guard => guard.Split('=')).Select(guard => (TestGuard)new TestGuard.Unique([new GuardKey(guard[0])]) { Name = guard[1] });
}

/// <summary>
/// What an earlier package declared is not dropped by the first migration after the move unless
/// something of its name is in its place or the model lets it go (#479). The rule is the kernel's,
/// so it is asked here of a reader nobody ships, on the three providers; what the packages read
/// of 5.x is <c>LegacyDropGridTests</c>.
/// </summary>
[TestClass]
public sealed class LegacyDropTests
{
    public class Pet
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Tag { get; set; } = "";
        public List<Ball> Balls { get; set; } = [];
    }

    public sealed class Puppy : Pet
    {
        public string Trick { get; set; } = "";
    }

    /// <summary>What a pet owns, in a table of its own. Its name is ahead of its owner's, as EF Core orders entity types.</summary>
    public sealed class Ball
    {
        public int Id { get; set; }
        public string Label { get; set; } = "";
    }

    public sealed class Plant
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class Note<T>
    {
        public int Id { get; set; }
        public string Text { get; set; } = "";
        public T? Of { get; set; }
    }

    /// <summary>A generic class inside a generic one.</summary>
    public static class Shelf<TRoom>
    {
        public sealed class Box<TContent>
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
        }
    }

    /// <summary>The class a consumer has for the pets' table after a rewrite.</summary>
    public sealed class Companion
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Tag { get; set; } = "";
    }

    /// <summary>What C# has in front of a class of this one's, where nothing is in scope.</summary>
    private const string Here = "global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.LegacyDropTests";

    private static Action<DbContextOptionsBuilder<ModelOf>> On(Provider provider) => options =>
        ServicesExtension.Add(options.UseProvider(provider), "legacy drops", services => services
            .AddSchemaContributor<TestGuardContributor>()
            .AddSchemaContributor<LooseGuardContributor>()
            .AddLegacyDeclarationReader<OldNamedGuardsReader>()).UseSchemaKit();

    private static void Pets(ModelBuilder modelBuilder) => modelBuilder.Entity<Pet>().ToTable("pets").Ignore(x => x.Balls);

    private static Action<ModelBuilder> And(Action<ModelBuilder> first, Action<ModelBuilder> second) => modelBuilder => { first(modelBuilder); second(modelBuilder); };

    private static Action<ModelBuilder> Held(string guards = "Name=ux_pet_name") => And(Pets, m => m.Entity<Pet>().HasAnnotation(OldNamedGuardsReader.Name, guards));

    private static IReadOnlyList<Leaving.Answer> Ask(Provider provider, Action<ModelBuilder> was, Action<ModelBuilder> now, Action<ModelOf>? arrange = null)
    {
        using var context = Leaving.Context(On(provider), now);
        arrange?.Invoke(context);
        return Leaving.Ask(context, Leaving.Written(On(provider), was));
    }

    // On SQLite a create on a table the migration rebuilds is refused, Down's too (#145): not what is asked here.
    private static void Answered(Provider provider, Leaving.Answer answer)
    {
        if (provider == Provider.Sqlite && answer is { Way: "Down", Refusal: { } rebuilt } && rebuilt.Message.Contains("issues/145", StringComparison.Ordinal)) return;
        Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
    }

    /// <summary>The refusal of Up, which has to be this one, with Down and what <c>migrations remove</c> asks still answered.</summary>
    private static string Refused(Provider provider, Action<ModelBuilder> was, Action<ModelBuilder> now, Action<ModelOf>? arrange = null)
    {
        var answers = Ask(provider, was, now, arrange);
        Assert.IsNotNull(answers[0].Refusal, $"Up was scaffolded:\n{string.Join("\n", answers[0].Shape)}");
        Assert.IsTrue(ConfirmedDrops.Is(answers[0].Refusal!), answers[0].Refusal!.ToString());
        foreach (var answer in answers.Skip(1)) Answered(provider, answer);
        return answers[0].Refusal!.Message;
    }

    private static IReadOnlyList<MigrationOperation> Up(Provider provider, Action<ModelBuilder> was, Action<ModelBuilder> now)
    {
        var answers = Ask(provider, was, now);
        foreach (var answer in answers) Answered(provider, answer);
        return answers[0].Operations;
    }

    private static List<string> Statements(IEnumerable<MigrationOperation> operations) => [.. operations.OfType<SqlOperation>().Select(operation => operation.Sql)];

    /// <summary>What the message prints, followed: the migration then drops exactly the objects the message names.</summary>
    private static void Followed(Provider provider, Action<ModelBuilder> was, Action<ModelBuilder> now, string message)
        => Assert.HasCount(
            ConfirmedDrops.Objects(message).Count,
            Statements(Up(provider, was, ConfirmedDrops.With(now, ConfirmedDrops.Lines(message)))).Where(sql => sql.StartsWith("DROP INDEX ", StringComparison.Ordinal)));

    // ── The message ──

    [TestMethod]
    public void The_message_names_every_object_at_once_with_the_lines_that_let_them_go()
        => Assert.AreEqual(
            """
            This migration would drop what an earlier package declared, and the model has nothing in its place:
              'ux_pet_name' on the table 'pets' (Test.Guard unique)
              'ux_pet_tag' on the table 'pets' (Test.Guard unique)
              'ux_plant' on the table 'garden.plants' (Test.Guard unique)
            A replacement is something of the same name on the same table, declared with SchemaKit or an index or a key of EF Core's. If an object was forgotten, declare it. If it is meant to go, or its replacement has another name, confirm the drop at the end of OnModelCreating, with 'using CodoMetis.EFCore.SchemaKit;' in the file:
              modelBuilder.Entity<global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.LegacyDropTests.Pet>().AcknowledgeLegacyDrop("ux_pet_name", "ux_pet_tag");
              modelBuilder.Entity<global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.LegacyDropTests.Plant>().AcknowledgeLegacyDrop("ux_plant");
            The call can be deleted once the migration is there.
            """.ReplaceLineEndings("\n"),
            Refused(
                Provider.Npgsql,
                And(Held("Name=ux_pet_name; Tag=ux_pet_tag"), m => m.Entity<Plant>().ToTable("plants", "garden").HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_plant")),
                And(Pets, m => m.Entity<Plant>().ToTable("plants", "garden"))));

    /// <summary>A name is printed as a C# literal: a quote, a backslash and a line break do not end it.</summary>
    [TestMethod]
    [DataRow("ux_\"a\\b", """AcknowledgeLegacyDrop("ux_\"a\\b");""")]
    [DataRow("ux_a\r\nb", """AcknowledgeLegacyDrop("ux_a\r\nb");""")]
    public void A_name_is_printed_as_a_literal(string name, string line)
    {
        var message = Refused(Provider.Npgsql, Held($"Name={name}"), Pets);

        StringAssert.Contains(message, line);
        Followed(Provider.Npgsql, Held($"Name={name}"), Pets, message);
    }

    /// <summary><c>HasPendingModelChanges()</c> asks the same diff: it throws the refusal and does not answer.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Whether_there_are_differences_is_refused_with_the_same_message(Provider provider)
    {
        using var context = Leaving.Context(On(provider), Pets);
        var snapshot = Leaving.Prepared(context, Leaving.Written(On(provider), Held()));

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetServiceOf<IMigrationsModelDiffer>().HasDifferences(snapshot, Leaving.Own(context)));
        Assert.AreEqual(Refused(provider, Held(), Pets), refused.Message);
    }

    /// <summary>
    /// Between two snapshots nobody can confirm anything: <c>migrations remove</c> asks of the last
    /// migration's model and the snapshot, and a project may hold two that differ in the object.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Between_two_snapshots_nothing_is_refused(Provider provider)
    {
        using var context = Leaving.Context(On(provider), Pets);
        IRelationalModel Snapshot(Action<ModelBuilder> model) => Leaving.Prepared(context, Leaving.Written(On(provider), model));

        Assert.HasCount(1, Statements(context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(Snapshot(Held()), Snapshot(Pets))));
    }

    // ── What is in its place ──

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_index_or_a_key_of_EF_Cores_with_its_name_on_its_table_is_in_its_place(Provider provider)
    {
        Up(provider, Held(), And(Pets, m => m.Entity<Pet>().HasIndex(x => x.Tag).HasDatabaseName("ux_pet_name")));
        Up(provider, Held(), And(Pets, m => m.Entity<Pet>().HasAlternateKey(x => x.Name).HasName("ux_pet_name")));
    }

    /// <summary>Something declared here in its place: the same object over another column, which the planner pairs, and another owner's under its name, which it does not.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Something_declared_with_its_name_on_its_table_is_in_its_place(Provider provider)
    {
        Up(provider, Held(), And(Pets, m => m.Entity<Pet>().Metadata.Declare([new TestGuard.Unique([new GuardKey("Tag")]) { Name = "ux_pet_name" }])));
        Assert.HasCount(2, Statements(Up(provider, Held(), And(Pets, m => m.Entity<Pet>().Metadata.Declare([new LooseGuard("Tag") { Name = "ux_pet_name" }])))));
    }

    /// <summary>The control for the two above: each of these leaves the table without an object of that name.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Something_else_is_not_in_its_place(Provider provider)
    {
        (string What, Action<ModelBuilder> Model)[] others =
        [
            ("the same columns under another name", m => m.Entity<Pet>().HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_pet")),
            ("the name in another case", m => m.Entity<Pet>().HasIndex(x => x.Name).HasDatabaseName("UX_pet_name")),
            ("a check constraint of the name", m => m.Entity<Pet>().ToTable(t => t.HasCheckConstraint("ux_pet_name", "1 = 1"))),
            ("an index of the name on another table", m => m.Entity<Plant>().ToTable("plants").HasIndex(x => x.Name).HasDatabaseName("ux_pet_name")),
            ("a declaration of the name on another table", m => m.Entity<Plant>().ToTable("plants").Metadata.Declare([new TestGuard.Unique([new GuardKey("Name")]) { Name = "ux_pet_name" }])),
        ];

        foreach (var (what, model) in others)
            Assert.AreEqual(("ux_pet_name", "pets"), ConfirmedDrops.Objects(Refused(provider, Held(), And(Pets, model))).Single(), what);
    }

    /// <summary>One of two that goes while the other stays, beside an index of EF Core's over its columns that was there all along.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void One_forgotten_beside_a_native_index_over_its_columns_is_refused(Provider provider)
    {
        var tables = And(Pets, m => m.Entity<Pet>().HasIndex(x => x.Name).HasDatabaseName("ix_native"));
        var message = Refused(
            provider,
            And(Held("Name=ux_pet_name; Tag=ux_pet_tag"), tables),
            And(tables, m => m.Entity<Pet>().Metadata.Declare([new TestGuard.Unique([new GuardKey("Tag")]) { Name = "ux_pet_tag" }])));

        Assert.AreEqual(("ux_pet_name", "pets"), ConfirmedDrops.Objects(message).Single());
    }

    // ── The table and its columns ──

    /// <summary>
    /// A renamed table is the same table, also for an object that does not follow the rename and is
    /// dropped under the old name: looked for under that name, the table would be gone and the
    /// object with it.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true), DataRow(Provider.Sqlite, true)]
    public void A_renamed_table_keeps_what_is_on_it(Provider provider, bool rebuiltAround)
    {
        static void Renamed(ModelBuilder modelBuilder) => modelBuilder.Entity<Pet>().ToTable("companions").Ignore(x => x.Balls);
        Action<ModelOf>? arrange = rebuiltAround
            ? context => ((TestGuardContributor)context.GetServiceOf<SchemaContributorRegistry>().Find("Test.Guard")!).ImpactOverride = _ => new Impact.RebuildAround()
            : null;

        Assert.AreEqual(("ux_pet_name", "companions"), ConfirmedDrops.Objects(Refused(provider, Held(), Renamed, arrange)).Single());
        Up(provider, Held(), And(Renamed, m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name")));
        Up(provider, Held(), And(Renamed, m => m.Entity<Pet>().HasIndex(x => x.Name).HasDatabaseName("ux_pet_name")));
    }

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_dropped_table_takes_what_is_on_it_along(Provider provider)
    {
        static void Plants(ModelBuilder modelBuilder) => modelBuilder.Entity<Plant>().ToTable("plants");

        Assert.IsTrue(Up(provider, And(Held(), Plants), Plants).OfType<DropTableOperation>().Any());

        // Another entity type under its name is EF Core's same table, which keeps the object: the other table is dropped.
        static void Reused(ModelBuilder modelBuilder) => modelBuilder.Entity<Plant>().ToTable("pets");
        Assert.AreEqual(("ux_pet_name", "pets"), ConfirmedDrops.Objects(Refused(provider, And(Held(), Plants), Reused)).Single());
        Assert.AreEqual("plants", Up(provider, And(Held(), Plants), And(Reused, m => m.Entity<Plant>().AcknowledgeLegacyDrop("ux_pet_name"))).OfType<DropTableOperation>().Single().Name);
    }

    /// <summary>A dropped column takes the object with it and leaves a table that no longer has it.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_dropped_column_does_not_answer_for_the_object(Provider provider)
    {
        var without = And(Pets, m => m.Entity<Pet>().Ignore(x => x.Tag));

        Assert.AreEqual(("ux_pet_tag", "pets"), ConfirmedDrops.Objects(Refused(provider, Held("Tag=ux_pet_tag"), without)).Single());
        Up(provider, Held("Tag=ux_pet_tag"), And(without, m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_tag")));
    }

    /// <summary>
    /// EF Core writes nothing for a table that is excluded from migrations, before or from now on:
    /// it stays in the database when the model leaves it, and the drop of the object would be the
    /// whole migration. The way out is the message's: the table mapped as it was for one migration
    /// more, with the drop confirmed or the object declared, and then the change.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_table_excluded_from_migrations_stays_when_the_model_leaves_it(Provider provider)
    {
        static void Plants(ModelBuilder modelBuilder) => modelBuilder.Entity<Plant>().ToTable("plants");
        static Action<ModelBuilder> At(string table, bool excluded) => And(Plants, m => m.Entity<Pet>().Ignore(x => x.Balls).ToTable(table, t => { if (excluded) t.ExcludeFromMigrations(); }));
        const string gone = "Entity(\"CodoMetis.EFCore.SchemaKit.Tests.Migrations.LegacyDropTests+Pet\")";
        (string What, bool Excluded, Action<ModelBuilder> Now, string Entity)[] shapes =
        [
            ("the entity type is gone", true, Plants, gone),
            ("the table is renamed", true, At("companions", excluded: true), $"Entity<{Here}.Pet>()"),
            ("renamed and no longer excluded", true, At("companions", excluded: false), $"Entity<{Here}.Pet>()"),
            ("renamed and excluded in one step", false, At("companions", excluded: true), $"Entity<{Here}.Pet>()"),
            ("mapped to a view", true, And(Plants, m => m.Entity<Pet>().Ignore(x => x.Balls).ToView("pets")), $"Entity<{Here}.Pet>()"),
            ("mapped to a query", true, And(Plants, m => m.Entity<Pet>().Ignore(x => x.Balls).ToSqlQuery("SELECT 1")), $"Entity<{Here}.Pet>()"),
        ];

        foreach (var (what, excluded, now, entity) in shapes)
        {
            var before = At("pets", excluded);
            var held = And(before, m => m.Entity<Pet>().HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_pet_name"));

            var message = Refused(provider, held, now);
            Assert.AreEqual(("ux_pet_name", "pets"), ConfirmedDrops.Objects(message).Single(), what);
            Assert.AreEqual(entity, ConfirmedDrops.Lines(message).Single().Entity, what);
            StringAssert.Contains(message, "The model no longer has 'pets', and the migration does not drop what the database has under that name", what);

            // Mapped as it was, with the line; then the change, which asks nothing any more.
            Followed(provider, held, before, message);
            Assert.IsEmpty(Statements(Up(provider, before, now)), what);

            // Or with the object declared: from there it is an object of SchemaKit's.
            var declared = And(before, m => m.Entity<Pet>().Metadata.Declare([new TestGuard.Unique([new GuardKey("Name")]) { Name = "ux_pet_name" }]));
            Assert.IsEmpty(Up(provider, held, declared), what);
            Up(provider, declared, now);
        }
    }

    /// <summary>The control: a table EF Core drops is no table that stays, whatever takes its place in the model.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_table_that_becomes_a_view_is_dropped_with_what_is_on_it(Provider provider)
        => Assert.AreEqual("pets", Up(provider, Held(), m => m.Entity<Pet>().Ignore(x => x.Balls).ToView("pets")).OfType<DropTableOperation>().Single().Name);

    /// <summary>One message for both: a line for each entity type, and the table that stays named once.</summary>
    [TestMethod]
    public void A_table_that_stays_is_named_beside_the_ones_the_model_has()
    {
        static void Elsewhere(ModelBuilder modelBuilder) => modelBuilder.Entity<Plant>().ToTable("plants", t => t.ExcludeFromMigrations());

        var message = Refused(
            Provider.Npgsql,
            And(And(Held(), Elsewhere), m => m.Entity<Plant>().HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_plant; Id=ux_plant_id")),
            Pets);

        CollectionAssert.AreEquivalent(new[] { ("ux_pet_name", "pets"), ("ux_plant", "plants"), ("ux_plant_id", "plants") }, ConfirmedDrops.Objects(message).ToList());
        StringAssert.EndsWith(
            message,
            """
              modelBuilder.Entity<global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.LegacyDropTests.Pet>().AcknowledgeLegacyDrop("ux_pet_name");
              modelBuilder.Entity("CodoMetis.EFCore.SchemaKit.Tests.Migrations.LegacyDropTests+Plant").AcknowledgeLegacyDrop("ux_plant", "ux_plant_id");
            The call can be deleted once the migration is there.
            The model no longer has 'plants', and the migration does not drop what the database has under that name: EF Core writes nothing for a table that is or was excluded from migrations. Map it again as the last migration has it, declare the object or confirm its drop, and take the table out of the model in the migration after that one.
            """.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// An index or a key of EF Core's on a table that is excluded from migrations in one of the two
    /// models is created by nobody, so it is in nobody's place. What is declared here is created
    /// there, and is.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, true, true), DataRow(Provider.SqlServer, true, true), DataRow(Provider.Sqlite, true, true)]
    [DataRow(Provider.Npgsql, false, true), DataRow(Provider.SqlServer, false, true), DataRow(Provider.Sqlite, false, true)]
    [DataRow(Provider.Npgsql, true, false), DataRow(Provider.SqlServer, true, false), DataRow(Provider.Sqlite, true, false)]
    public void On_a_table_excluded_from_migrations_only_a_declaration_is_in_its_place(Provider provider, bool before, bool now)
    {
        static Action<ModelBuilder> Table(bool excluded) => m => m.Entity<Pet>().Ignore(x => x.Balls).ToTable("pets", t => { if (excluded) t.ExcludeFromMigrations(); });
        var held = And(Table(before), m => m.Entity<Pet>().HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_pet_name"));

        foreach (var native in new Action<ModelBuilder>[]
                 {
                     m => m.Entity<Pet>().HasIndex(x => x.Name).HasDatabaseName("ux_pet_name"),
                     m => m.Entity<Pet>().HasAlternateKey(x => x.Name).HasName("ux_pet_name"),
                 })
        {
            var message = Refused(provider, held, And(Table(now), native));
            StringAssert.Contains(message, $"which no migration creates, since the table {(now ? "is" : "was")} excluded from migrations");
            Followed(provider, held, And(Table(now), native), message);

            // The premise: once it is let go, the drop is all there is.
            Assert.HasCount(1, Up(provider, held, And(And(Table(now), native), m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name"))));
        }

        // A drop and a create.
        Assert.HasCount(2, Statements(Up(provider, held, And(Table(now), m => m.Entity<Pet>().Metadata.Declare([new LooseGuard("Tag") { Name = "ux_pet_name" }])))));
    }

    // ── Whose table it is ──

    /// <summary>
    /// Two tables of one name in two schemas are two: neither what is in the place of the one's
    /// object nor what is said of it answers for the other's, and one that is dropped takes nothing
    /// of the other's along. SQLite has no schemas.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Two_tables_of_one_name_in_two_schemas_are_two(Provider provider)
    {
        static void Inside(ModelBuilder modelBuilder) => modelBuilder.Entity<Plant>().ToTable("pets", "garden");
        static void Outside(ModelBuilder modelBuilder) => modelBuilder.Entity<Pet>().Ignore(x => x.Balls).ToTable("pets", "house");
        var both = And(Inside, Outside);
        var ofTheGarden = And(both, m => m.Entity<Plant>().HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_name"));
        var ofBoth = And(ofTheGarden, m => m.Entity<Pet>().HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_name"));

        Action<ModelBuilder>[] ofTheHouse =
        [
            m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_name"),
            m => m.Entity<Pet>().HasIndex(x => x.Name).HasDatabaseName("ux_name"),
            m => m.Entity<Pet>().Metadata.Declare([new LooseGuard("Tag") { Name = "ux_name" }]),
        ];
        foreach (var answer in ofTheHouse)
            Assert.AreEqual(("ux_name", "garden.pets"), ConfirmedDrops.Objects(Refused(provider, ofBoth, And(both, answer))).Single());

        // The garden's was excluded from migrations, which says nothing of EF Core's index in the house.
        static void Excluded(ModelBuilder modelBuilder) => modelBuilder.Entity<Plant>().ToTable("pets", "garden", t => t.ExcludeFromMigrations());
        Up(
            provider,
            And(And(Excluded, Outside), m => m.Entity<Pet>().HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_name")),
            And(And(Excluded, Outside), m => m.Entity<Pet>().HasIndex(x => x.Name).HasDatabaseName("ux_name")));

        // The house's table goes and the garden's stays, and the other way round.
        Assert.AreEqual(("ux_name", "garden.pets"), ConfirmedDrops.Objects(Refused(provider, ofBoth, Inside)).Single());
        Assert.AreEqual(("ux_name", "house.pets"), ConfirmedDrops.Objects(Refused(provider, ofBoth, Outside)).Single());
        Assert.AreEqual("garden", Up(provider, ofTheGarden, Outside).OfType<DropTableOperation>().Single().Schema);
    }

    /// <summary>A table of an owned type has no <c>EntityTypeBuilder</c>: its owner says it, and the message says so.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_owner_speaks_for_the_table_of_an_owned_type(Provider provider)
    {
        static void Owned(ModelBuilder modelBuilder) => modelBuilder.Entity<Pet>().ToTable("pets").OwnsMany(x => x.Balls, balls => balls.ToTable("balls"));
        var held = And(Owned, m => m.Entity<Pet>().OwnsMany(x => x.Balls, balls => balls.HasAnnotation(OldNamedGuardsReader.Name, "Label=ux_ball")));

        var message = Refused(provider, held, Owned);
        Assert.AreEqual(("ux_ball", "balls"), ConfirmedDrops.Objects(message).Single());
        Assert.AreEqual($"Entity<{Here}.Pet>()", ConfirmedDrops.Lines(message).Single().Entity);
        Followed(provider, held, Owned, message);
    }

    /// <summary>The second table of an entity that is split over two.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_entity_type_speaks_for_each_table_it_is_split_over(Provider provider)
    {
        static void Split(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Pet>().ToTable("pets").Ignore(x => x.Balls).SplitToTable("pet_tags", tags => tags.Property(x => x.Tag));
        var held = And(Split, m => m.Entity<Pet>().HasAnnotation(OldNamedGuardsReader.Name, "Tag=ux_pet_tag"));

        var message = Refused(provider, held, Split);
        Assert.AreEqual(("ux_pet_tag", "pet_tags"), ConfirmedDrops.Objects(message).Single());
        Followed(provider, held, Split, message);
    }

    /// <summary>A type without a class of its own, such as a join table's, is named as the model names it.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_shared_type_is_named_by_its_name(Provider provider)
    {
        static void Shared(ModelBuilder modelBuilder) => modelBuilder.SharedTypeEntity<Dictionary<string, object>>("PetPlant", pair =>
        {
            pair.ToTable("pet_plants");
            pair.Property<int>("Id");
            pair.Property<string>("Note").IsRequired();
        });
        var held = And(Shared, m => m.Entity("PetPlant").HasAnnotation(OldNamedGuardsReader.Name, "Note=ux_note"));

        var message = Refused(provider, held, Shared);
        Assert.AreEqual("Entity(\"PetPlant\")", ConfirmedDrops.Lines(message).Single().Entity);
        Followed(provider, held, Shared, message);
    }

    /// <summary>A generic class is named as C# writes it: the model's name for it is no type to <c>Entity(…)</c> until the class is in the model.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_generic_type_is_named_as_CSharp_writes_it(Provider provider)
    {
        static void Notes(ModelBuilder modelBuilder) => modelBuilder.Entity<Note<List<int>>>().ToTable("notes").Ignore(x => x.Of);
        var held = And(Notes, m => m.Entity<Note<List<int>>>().HasAnnotation(OldNamedGuardsReader.Name, "Text=ux_note"));

        var message = Refused(provider, held, Notes);
        Assert.AreEqual($"Entity<{Here}.Note<global::System.Collections.Generic.List<int>>>()", ConfirmedDrops.Lines(message).Single().Entity);
        Followed(provider, held, Notes, message);

        // As the line is compiled, ahead of everything else the model says of the class.
        Up(provider, held, And(m => m.Entity<Note<List<int>>>().AcknowledgeLegacyDrop("ux_note"), Notes));
    }

    /// <summary>The class that declared it is gone and another has the table: the line is for the one the model has.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_line_is_for_the_entity_type_that_has_the_table_now(Provider provider)
    {
        static void Rewritten(ModelBuilder modelBuilder) => modelBuilder.Entity<Companion>().ToTable("pets");

        var message = Refused(provider, Held(), Rewritten);
        Assert.AreEqual($"Entity<{Here}.Companion>()", ConfirmedDrops.Lines(message).Single().Entity);
        Followed(provider, Held(), Rewritten, message);
    }

    /// <summary>In a TPC hierarchy the root speaks for the copies, and a derived type for its own table alone.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_derived_type_speaks_for_its_own_table_alone(Provider provider)
    {
        static void Tables(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Pet>().UseTpcMappingStrategy().ToTable("pets").Ignore(x => x.Balls).Property(x => x.Id).ValueGeneratedNever();
            modelBuilder.Entity<Puppy>().ToTable("puppies");
        }
        var held = And(Tables, m => m.Entity<Pet>().HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_pet_name"));

        var message = Refused(provider, held, Tables);
        var objects = ConfirmedDrops.Objects(message);
        CollectionAssert.AreEquivalent(new[] { "pets", "puppies" }, objects.Select(gone => gone.Table).ToList());
        Assert.AreEqual($"Entity<{Here}.Pet>()", ConfirmedDrops.Lines(message).Single().Entity);
        Followed(provider, held, Tables, message);

        var names = objects.Select(gone => gone.Name).Distinct().ToArray();
        var left = Refused(provider, held, And(Tables, m => m.Entity<Puppy>().AcknowledgeLegacyDrop(names)));
        Assert.AreEqual("pets", ConfirmedDrops.Objects(left).Single().Table);
    }

    /// <summary>
    /// Two entity types of one short name, each with an object of one name (#680): a line for each,
    /// which names its class in full. By the short name the two lines were one text, and pasted they
    /// did not compile, or named one of the two classes twice.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Two_entity_types_of_one_short_name_have_a_line_each(Provider provider)
    {
        static void Accounts(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Sales.Account>().ToTable("sales_accounts").Ignore(x => x.Terms);
            modelBuilder.Entity<Purchasing.Account>().ToTable("purchasing_accounts").Ignore(x => x.Terms);
        }
        var held = And(Accounts, m =>
        {
            m.Entity<Sales.Account>().HasAnnotation(OldNamedGuardsReader.Name, "Holder=ix_h");
            m.Entity<Purchasing.Account>().HasAnnotation(OldNamedGuardsReader.Name, "Holder=ix_h");
        });

        var message = Refused(provider, held, Accounts);
        StringAssert.Contains(
            message,
            """
              modelBuilder.Entity<global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.Purchasing.Account>().AcknowledgeLegacyDrop("ix_h");
              modelBuilder.Entity<global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales.Account>().AcknowledgeLegacyDrop("ix_h");

            """.ReplaceLineEndings("\n"));
        Followed(provider, held, Accounts, message);
        StringAssert.Contains(Leaving.MigrationsAdd(On(provider), Leaving.Written(On(provider), held), ConfirmedDrops.With(Accounts, ConfirmedDrops.Lines(message))), "DROP INDEX");

        // Each line lets its own class's go and leaves the other's to be said.
        foreach (var line in ConfirmedDrops.Lines(message))
        {
            var table = line.Entity.Contains(".Sales.", StringComparison.Ordinal) ? "purchasing_accounts" : "sales_accounts";
            Assert.AreEqual(("ix_h", table), ConfirmedDrops.Objects(Refused(provider, held, ConfirmedDrops.With(Accounts, [line]))).Single());
        }
    }

    /// <summary>
    /// Every shape of a class compiles where the line is pasted, with no <c>using</c> for it: its full
    /// name is C#'s and not EF Core's. <see cref="ConfirmedDrops.With" />
    /// compiles what it pastes, in every test that follows a message.
    /// </summary>
    [TestMethod]
    public void The_line_names_a_class_of_every_shape_as_CSharp_writes_its_full_name()
    {
        List<string> wrong = [];
        Shape<Sales.Account>("global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.Sales.Account", "Holder", account => account.Ignore(x => x.Terms));
        Shape<Plant>($"{Here}.Plant");
        Shape<PetOfNoNamespace>("global::PetOfNoNamespace");
        Shape<Note<int>>($"{Here}.Note<int>", "Text", note => note.Ignore(x => x.Of));
        Shape<Note<int?>>($"{Here}.Note<int?>", "Text", note => note.Ignore(x => x.Of));
        Shape<Note<string[]>>($"{Here}.Note<string[]>", "Text", note => note.Ignore(x => x.Of));
        Shape<Note<(int, Provider)>>($"{Here}.Note<global::System.ValueTuple<int, global::{typeof(Provider).FullName}>>", "Text", note => note.Ignore(x => x.Of));
        Shape<Note<Dictionary<PetOfNoNamespace, Plant>>>($"{Here}.Note<global::System.Collections.Generic.Dictionary<global::PetOfNoNamespace, {Here}.Plant>>", "Text", note => note.Ignore(x => x.Of));
        Shape<Shelf<int>.Box<Plant>>($"{Here}.Shelf<int>.Box<{Here}.Plant>");

        // EF Core's name of a generic class in no namespace begins with a dot.
        Shape<NoteOfNoNamespace<int>>("global::NoteOfNoNamespace<int>", configure: note => note.Ignore(x => x.Of));
        Shape<ShelfOfNoNamespace.Box<int>>("global::ShelfOfNoNamespace.Box<int>", configure: box => box.Ignore(x => x.Of));
        Shape<ShelfOfNoNamespace<int>.Tray>("global::ShelfOfNoNamespace<int>.Tray", configure: tray => tray.Ignore(x => x.Of));
        Shape<Note<NoteOfNoNamespace<int>>>($"{Here}.Note<global::NoteOfNoNamespace<int>>", "Text", note => note.Ignore(x => x.Of));

        // An array of arrays, a type that is no keyword of its own, and a nullable one inside another.
        Shape<Note<int?[][,]>>($"{Here}.Note<int?[][,]>", "Text", note => note.Ignore(x => x.Of));
        Shape<Note<nint>>($"{Here}.Note<global::System.IntPtr>", "Text", note => note.Ignore(x => x.Of));
        Shape<Note<dynamic>>($"{Here}.Note<object>", "Text", note => note.Ignore(x => x.Of));

        // A reserved word is a name with an @ in front alone.
        Shape<@event.Ticket>("global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.@event.Ticket");
        Shape<@event.@class>("global::CodoMetis.EFCore.SchemaKit.Tests.Migrations.@event.@class");

        Assert.IsEmpty(wrong, string.Join("\n\n", wrong));

        void Shape<T>(string name, string column = "Name", Action<EntityTypeBuilder<T>>? configure = null) where T : class
        {
            void Table(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<T>().ToTable("shapes");
                configure?.Invoke(modelBuilder.Entity<T>());
            }
            var held = And(Table, m => m.Entity<T>().HasAnnotation(OldNamedGuardsReader.Name, $"{column}=ux_shape"));

            var message = Refused(Provider.Npgsql, held, Table);
            try
            {
                Followed(Provider.Npgsql, held, Table, message);
                Assert.AreEqual($"Entity<{name}>()", ConfirmedDrops.Lines(message).Single().Entity);
            }
            catch (AssertFailedException failed)
            {
                wrong.Add($"{typeof(T)}: {failed.Message}");
            }
        }
    }

    /// <summary>
    /// The line is pasted into a file with a namespace of its own, and something nearer there may have
    /// the first part of the class's name: a class, a namespace, or a namespace with a class of the
    /// same name in it, which without <c>global::</c> the line let go and put into the model. In each
    /// place the line drops the one index and leaves the entity types of the model as they were.
    /// </summary>
    [TestMethod]
    public void The_line_names_its_class_wherever_it_is_pasted()
    {
        List<string> wrong = [];
        In<Inventory.Warehouse>("Inventory.Data");
        In<Billing.Account>("Contoso.Billing.Data");
        In<Billing.Account>("Fabrikam.Data");
        In<Note<List<int>>>("Fab.System.Data", "Text", note => note.Ignore(x => x.Of));
        Assert.IsEmpty(wrong, string.Join("\n\n", wrong));

        void In<T>(string place, string column = "Name", Action<EntityTypeBuilder<T>>? configure = null) where T : class
        {
            void Table(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<T>().ToTable("shapes");
                configure?.Invoke(modelBuilder.Entity<T>());
            }
            var held = And(Table, m => m.Entity<T>().HasAnnotation(OldNamedGuardsReader.Name, $"{column}=ux_shape"));
            var lines = ConfirmedDrops.Lines(Refused(Provider.Npgsql, held, Table));

            try
            {
                using var pasted = Leaving.Context(On(Provider.Npgsql), ConfirmedDrops.With(Table, lines, place));
                Assert.AreEqual(typeof(T), pasted.Model.GetEntityTypes().Single().ClrType);
                var up = Leaving.Ask(pasted, Leaving.Written(On(Provider.Npgsql), held))[0];
                Assert.IsNull(up.Refusal, up.Refusal?.Message);
                StringAssert.StartsWith(up.Shape.Single(), "DROP INDEX ");
            }
            catch (Exception refused)
            {
                wrong.Add($"{typeof(T)} in {place}: {refused.Message}");
            }
        }
    }

    /// <summary>The words that get an <c>@</c> are the ones the compiler reserves.</summary>
    [TestMethod]
    public void The_reserved_words_are_the_compilers()
        => CollectionAssert.AreEquivalent(
            SyntaxFacts.GetReservedKeywordKinds().Select(SyntaxFacts.GetText).Where(word => !word.StartsWith("__", StringComparison.Ordinal)).ToList(),
            CSharpTypeName.Reserved.ToList());

    /// <summary>
    /// A name is printed as a literal the compiler reads back as the name, whatever it holds. 5.x stored
    /// names as JSON, which writes every character by its code where it has to.
    /// </summary>
    [TestMethod]
    public void A_literal_is_read_back_as_the_text_it_was()
    {
        var text = string.Concat(Enumerable.Range(0, char.MaxValue + 1).Select(code => (char)code).Where(c => !char.IsSurrogate(c)));
        var printed = SchemaKitStrings.Quoted(text);

        var assembly = Snapshots.Compiled($"public static class Printed {{ public const string Text = {printed}; }}", out var errors);
        Assert.IsNotNull(assembly, errors);
        Assert.IsTrue((string)assembly.GetType("Printed")!.GetField("Text")!.GetRawConstantValue()! == text, "The literal is another text.");
        Assert.IsFalse(printed.AsSpan().ContainsAny("\r\n\u0085\u2028\u2029"), "The literal is on more than one line.");
    }

    /// <summary>One class of two entity types is no name for either: each is named as the model names it.</summary>
    [TestMethod]
    public void A_class_two_shared_types_have_is_not_what_the_line_names()
    {
        static void Shared(ModelBuilder modelBuilder)
        {
            modelBuilder.SharedTypeEntity<Plant>("Indoor").ToTable("indoor");
            modelBuilder.SharedTypeEntity<Plant>("Outdoor").ToTable("outdoor");
        }
        var held = And(Shared, m => { foreach (var name in new[] { "Indoor", "Outdoor" }) m.SharedTypeEntity<Plant>(name).HasAnnotation(OldNamedGuardsReader.Name, "Name=ux_plant"); });

        var message = Refused(Provider.Npgsql, held, Shared);
        CollectionAssert.AreEqual(new[] { "Entity(\"Indoor\")", "Entity(\"Outdoor\")" }, ConfirmedDrops.Lines(message).Select(line => line.Entity).ToList());
        Followed(Provider.Npgsql, held, Shared, message);
    }

    // ── The call ──

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Each_call_adds_its_names_and_a_name_that_is_not_there_lets_nothing_go(Provider provider)
    {
        const string two = "Name=ux_pet_name; Tag=ux_pet_tag";

        Assert.HasCount(2, Statements(Up(provider, Held(two), And(Pets, m =>
        {
            m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name");
            m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_tag", "ux_nobody");
        }))));

        Assert.AreEqual("ux_pet_name", ConfirmedDrops.Objects(Refused(provider, Held(), And(Pets, m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_nmae", "UX_PET_NAME")))).Single().Name);

        // Said of another table: that one is not the object's.
        Assert.AreEqual("ux_pet_name", ConfirmedDrops.Objects(Refused(provider, Held(), And(Pets, m => m.Entity<Plant>().ToTable("plants").AcknowledgeLegacyDrop("ux_pet_name")))).Single().Name);
    }

    /// <summary>
    /// The call is no part of the model: the snapshot written with it is the one written without it,
    /// so there is nothing to diff when it is deleted.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_call_is_not_written_into_the_snapshot(Provider provider)
    {
        using var with = Leaving.Context(On(provider), And(Pets, m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name")));
        using var without = Leaving.Context(On(provider), Pets);

        Assert.AreEqual(Snapshots.Written(without).Code, Snapshots.Written(with).Code);
    }

    /// <summary>
    /// Left in the model it does nothing from the second migration on, the drop of an object
    /// declared here under the same name included: that one is a declaration taken out, with the
    /// call and without it.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Left_in_the_model_the_call_does_nothing_once_the_snapshot_is_SchemaKits(Provider provider)
    {
        var letGo = And(Pets, m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name"));
        var declared = And(letGo, m => m.Entity<Pet>().Metadata.Declare([new TestGuard.Unique([new GuardKey("Name")]) { Name = "ux_pet_name" }]));

        Assert.IsEmpty(Up(provider, letGo, letGo));
        Assert.HasCount(1, Statements(Up(provider, declared, letGo)));
        Assert.HasCount(1, Statements(Up(provider, declared, Pets)));
    }

    /// <summary>Said in one context's model, it is not said in another's of the same entity types.</summary>
    [TestMethod]
    public void The_call_is_of_the_model_it_was_made_on()
    {
        Up(Provider.Npgsql, Held(), And(Pets, m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name")));
        Refused(Provider.Npgsql, Held(), Pets);
    }

    /// <summary>
    /// EF Core's own scaffolder: a migration with the call and none without it. And <c>Migrate()</c> at an
    /// application's start stops with the refusal. Npgsql's connects before it asks: <c>LegacyHandoverLiveTests</c> has that one.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Migrations_add_and_Migrate_say_the_same(Provider provider)
    {
        IModel Snapshot() => Leaving.Written(On(provider), Held());

        Assert.IsTrue(ConfirmedDrops.Is(Assert.ThrowsExactly<InvalidOperationException>(() => Leaving.MigrationsAdd(On(provider), Snapshot(), Pets))));
        StringAssert.Contains(Leaving.MigrationsAdd(On(provider), Snapshot(), And(Pets, m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name"))), "DROP INDEX");

        if (provider == Provider.Npgsql) return;
        using var starting = Leaving.Context(On(provider), Pets, Snapshot());
        Assert.IsTrue(ConfirmedDrops.Is(Assert.ThrowsExactly<InvalidOperationException>(starting.Database.Migrate)));
    }

    [TestMethod]
    public void A_call_without_a_name_is_refused_where_it_is_written()
    {
        static void Call(params string[] names)
        {
            using var context = Leaving.Context(On(Provider.Npgsql), And(Pets, m => m.Entity<Pet>().AcknowledgeLegacyDrop(names)));
            _ = context.Model;
        }

        StringAssert.Contains(Assert.ThrowsExactly<ArgumentException>(() => Call()).Message, "Name the objects");
        Assert.ThrowsExactly<ArgumentException>(() => Call("ux_pet_name", " "));
        Assert.ThrowsExactly<ArgumentNullException>(() => Call([null!]));
    }

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Without_UseSchemaKit_the_call_is_refused_where_it_is_written(Provider provider)
    {
        using var context = Leaving.Context(options => options.UseProvider(provider), And(Pets, m => m.Entity<Pet>().AcknowledgeLegacyDrop("ux_pet_name")));

        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model).Message, "AcknowledgeLegacyDrop() was called on a context whose options have no UseSchemaKit()");
    }
}
